[CmdletBinding()]
param([Parameter(Mandatory)][string]$Groups, [string]$ApiSharedDir)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$framework=Join-Path $root 'Testmods/InGameTestFramework'
$api=Join-Path $root 'APIShared/BepInEx/plugins/APIShared_Serp'
if ($ApiSharedDir) { $api=$ApiSharedDir }
$game='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition'
$ms='C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
foreach ($name in $Groups.Split(',')) {
    if ($name -notmatch '^[a-zA-Z][a-zA-Z0-9_]*$') { throw "Invalid group $name" }
    $folder=Join-Path $root "Testmods/$name"
    $project=Join-Path $folder "$name.csproj"
    $lock=[Threading.Mutex]::new($false,"Local\SHCDE.Module.$name")
    $held=$false
    try {
        try { $held=$lock.WaitOne(120000) } catch [Threading.AbandonedMutexException] { $held=$true }
        if (!$held) { throw "Build in progress: $name" }
        if ($name -eq 'InGameTestFramework') {
            & (Join-Path $framework 'build.ps1') -NoInstall -ApiSharedDir $api
            continue
        }
        $sources=Get-ChildItem (Join-Path $folder 'src') -Filter *.cs -Recurse
        if (!$sources -or ($sources | Select-String 'Newtonsoft|System\.Text\.Json|JavaScriptSerializer|JsonUtility|DataContractJsonSerializer|void (OnDestroy|OnDisable|OnApplicationQuit|FixedUpdate|LateUpdate)\(|StartCoroutine')) { throw "Check runtime source in $name" }
        & $ms $project /p:Configuration=Debug /p:UseSharedCompilation=false /p:ImportDirectoryBuildTargets=false "/p:ApiSharedDir=$api" /nologo /verbosity:quiet /clp:ErrorsOnly
        if ($LASTEXITCODE) {throw "Build failed: $name"}
        & (Join-Path $framework 'verify.ps1') -GameDir $game -ApiSharedDir $api -AssemblyPath (Join-Path $folder "obj/module/$name.dll")
        Write-Host "Verified $name"
    } finally {
        if ($held) { $lock.ReleaseMutex() }
        $lock.Dispose()
    }
}
