param([string]$Package="$PSScriptRoot/../../VanillaQoL/obj/VanillaQoL.candidate.zip",
      [string]$GameDir='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition')
$ErrorActionPreference='Stop'
Add-Type -Path "$GameDir/BepInEx/core/Mono.Cecil.dll"
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$managed="$GameDir/Stronghold Crusader Definitive Edition_Data/Managed"
$built="$root/VanillaQoL/bin/Release/net481/VanillaQoL"
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path $Package))
try{
    $zipDlls=@($zip.Entries.FullName)
    $stream=$zip.GetEntry('BepInEx/plugins/VanillaQoL_Serp/VanillaQoL.dll').Open()
    try{if((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash "$built.dll").Hash){throw 'ZIP contains a different build'}}
    finally{$stream.Dispose()}
}finally{$zip.Dispose()}
$resolver=[Mono.Cecil.DefaultAssemblyResolver]::new()
$resolver.AddSearchDirectory($managed)
$parameters=[Mono.Cecil.ReaderParameters]::new()
$parameters.AssemblyResolver=$resolver
$parameters.ReadSymbols=$true
$assembly=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$built.dll",$parameters)
try{
    foreach($reference in $assembly.MainModule.AssemblyReferences){
        if(!(Test-Path -LiteralPath "$managed/$($reference.Name).dll") -and !$zipDlls.Contains("BepInEx/core/$($reference.Name).dll")){throw "Unavailable runtime assembly $reference"}
    }
    $count=0
    foreach($reference in $assembly.MainModule.GetMemberReferences()){
        if($reference.DeclaringType.Scope.Name -ne 'Assembly-CSharp'){continue}
        $definition=$reference.Resolve()
        if(!$definition -or !$definition.IsPublic){throw "Inaccessible member $reference"}
        $count++
    }
    foreach($reference in $assembly.MainModule.GetTypeReferences()){
        if($reference.Scope.Name -ne 'Assembly-CSharp'){continue}
        $definition=$reference.Resolve()
        if(!$definition -or !($definition.IsPublic -or $definition.IsNestedPublic)){throw "Inaccessible type $reference"}
    }
    if(!$count){throw 'Missing game references'}
    Write-Host "PASS DLL equals packaged DLL, matching symbols, $count public game members"
}finally{$assembly.Dispose();$resolver.Dispose()}
$stream=[IO.File]::OpenRead("$built.pdb")
$provider=[Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream($stream)
try{
    $reader=$provider.GetMetadataReader()
    $sources=@{}
    foreach($handle in $reader.Documents){
        $doc=$reader.GetDocument($handle)
        $file=$reader.GetString($doc.Name)
        if($reader.GetGuid($doc.HashAlgorithm) -ne [guid]'8829d00f-11b8-4213-878b-770e8597ac16'){throw "Expected SHA256 $file"}
        $hash=[Convert]::ToHexString($reader.GetBlobBytes($doc.Hash))
        if($hash -ne (Get-FileHash -LiteralPath $file).Hash){throw "Source changed $file"}
        $sources[$file]=$hash
    }
    [xml]$project=Get-Content -Raw "$root/VanillaQoL/VanillaQoL.csproj"
    foreach($item in $project.Project.ItemGroup.Compile){
        if(!$item.Include){continue}
        foreach($file in Resolve-Path "$root/VanillaQoL/$($item.Include)"){
            if(!$sources.ContainsKey($file.Path)){throw "Missing source $file"}
        }
    }
    Write-Host "PASS $($sources.Count) source SHA256 values including generated sources"
}finally{$provider.Dispose();$stream.Dispose()}
