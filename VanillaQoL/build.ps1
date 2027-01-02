param([string]$GameDir='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition',[switch]$Candidate)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$g=$GameDir
$m="$g\Stronghold Crusader Definitive Edition_Data\Managed"
$v='.'
$entries=@{}
# Only loader files verified against BepInEx_win_x64_5.4.23.5.zip,
# SHA256 82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4.
$stage="$PWD/$v/obj/VerifiedCore"; [void][IO.Directory]::CreateDirectory($stage)
foreach($line in Get-Content "$v/loader.sha256"){
    $hash,$file=$line.Split(' ')
    if((Get-FileHash "$g/$file").Hash -ne $hash){throw "Unexpected loader file: $file"}
    $entries[$file]="$g/$file"
    if($file.StartsWith("BepInEx/core/")){[IO.File]::WriteAllBytes((Join-Path $stage (Split-Path $file -Leaf)),[IO.File]::ReadAllBytes("$g/$file"))}
}
$c=$stage

if ($entries.Count -ne 16) {throw 'Loader manifest incomplete'}
if (Get-ChildItem src -Recurse -Filter *.cs | Select-String 'Newtonsoft|JsonUtility|System.Text.Json|OnDestroy\(|OnDisable\(|StartCoroutine\(') {throw 'Review runtime dependencies and lifetime'}
dotnet build VanillaQoL.csproj -c Release --nologo "-p:GameDir=$g" "-p:Core=$stage" -v:q
if($LASTEXITCODE){throw 'Build failed'}
$exe="$PWD\$v\obj\Check.exe"; & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$exe" "/r:$c\MonoMod.Utils.dll" "/r:$c\Mono.Cecil.dll" "/r:$c\0Harmony.dll" "$PWD\$v\Check.cs"; if(!$LASTEXITCODE){& $exe "$PWD\$v\bin\Release\net481\VanillaQoL.dll" "$m" "$c"}
if($LASTEXITCODE){throw 'Offline checks failed'}
$dll="$PWD\bin\Release\net481\VanillaQoL.dll"
Add-Type -Path "$c/Mono.Cecil.dll"
$mod=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll)
try {
    $allowed=@('mscorlib','System','System.Core','System.Xml','UnityEngine.GridModule','UnityEngine.TilemapModule','UnityEngine.TextCoreFontEngineModule','BepInEx','MonoMod.RuntimeDetour','Assembly-CSharp',
        'Noesis.NoesisGUI','MonoMod.Utils','Mono.Cecil','0Harmony','UnityEngine.CoreModule',
        'com.rlabrecque.steamworks.net','UnityEngine.InputLegacyModule','UnityEngine.AudioModule','UnityEngine.ImageConversionModule','UnityEngine.IMGUIModule')
    foreach($ref in $mod.MainModule.AssemblyReferences){
        if($ref.Name -notin $allowed){throw "Unexpected dependency $ref"}
    }
    $attrs=$mod.MainModule.GetType('VanillaQoL.Plugin').CustomAttributes
    if ($attrs.AttributeType.Name -contains 'BepInDependency') {throw 'VanillaQoL must not require another plugin'}
    $conflicts=@($attrs | Where-Object {$_.AttributeType.Name -eq 'BepInIncompatibility'} | ForEach-Object {$_.ConstructorArguments[0].Value})
    if(Compare-Object @('000shcdese','APIShared_Serp','SerpsMods_Serp') $conflicts){throw 'Conflict declaration mismatch'}
    $meta=Get-Content info.json -Raw | ConvertFrom-Json
    if ($meta.Dependencies -or $meta.SoftDependencies) {throw 'VanillaQoL must have an independent manifest'}
    $id=($attrs | Where-Object {$_.AttributeType.Name -eq 'BepInPlugin'}).ConstructorArguments
    if($id[0].Value -ne $meta.GUID -or $id[2].Value -ne $meta.Version -or $meta.NetworkMode -ne 0){throw 'Manifest mismatch'}
} finally {$mod.Dispose()}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$folder='BepInEx/plugins/VanillaQoL_Serp'
$entries["$folder/VanillaQoL.dll"]=$dll
foreach($file in 'info.json','BepInEx-LICENSE.txt','Anleitung.txt'){$entries["$folder/$file"]="$PWD/$file"}
$entries["$folder/APIShared-LICENSE.txt"]="$PWD/../APIShared/LICENSE"
$images=(Resolve-Path '../CastlePlanner/BepInEx/plugins/CastlePlanner_Serp/BlueprintImages').Path
foreach($image in Get-ChildItem -LiteralPath $images -File -Recurse){
    if($image.Extension -notin '.tsv','.png'){continue}
    $name=[IO.Path]::GetRelativePath($images,$image.FullName).Replace('\','/')
    $entries["$folder/BlueprintImages/$name"]=$image.FullName
}
$temp="$PWD/obj/package.tmp"
$stream=[IO.File]::Open($temp,'Create','ReadWrite','None')
try {
    $zip=New-Object IO.Compression.ZipArchive($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
    try {
        foreach($key in $entries.Keys | Sort-Object){
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$entries[$key],$key)
        }
    } finally {$zip.Dispose()}
} finally {$stream.Dispose()}
$zip=[IO.Compression.ZipFile]::OpenRead($temp)
try {
    if($zip.Entries.Count -ne $entries.Count){throw 'Unexpected file count'}
    foreach($key in $entries.Keys){
        $stream=$zip.GetEntry($key).Open()
        try {
            if((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $entries[$key]).Hash){throw "Hash mismatch: $key"}
        } finally {$stream.Dispose()}
    }
} finally {$zip.Dispose()}
$destination=if($Candidate){"$PWD/obj/VanillaQoL.candidate.zip"}else{"$PWD/VanillaQoL.zip"}
[IO.File]::Move($temp,$destination,$true)
Get-FileHash $destination | Format-List
