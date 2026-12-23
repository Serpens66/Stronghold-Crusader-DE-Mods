[CmdletBinding()]
param(
    [switch]$NoInstall,
    [string]$GameDir = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition',
    # Compile reference only; the testmod never ships APIShared. Defaults to the installed package.
    [string]$ApiSharedDir = ''
)
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$msbuild = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
if (-not $ApiSharedDir) { $ApiSharedDir = Join-Path $GameDir 'BepInEx/plugins/APIShared_Serp' }
Write-Host ('[{0:HH:mm:ss.fff}] InGameTestFramework build: current working sources, APIShared reference {1}.' -f [DateTime]::Now, $ApiSharedDir)
& (Join-Path $workspace 'Shared/Tools/Validation/Test-SharedBoundaries.ps1') -ModDirectory 'Testmods/InGameTestFramework' -ConsumerOnly
& (Join-Path $workspace 'Shared/Tools/Validation/Test-DependencyMetadata.ps1') -ProjectFiles (Join-Path $PSScriptRoot 'InGameTestFramework.csproj')
foreach ($file in Get-ChildItem -LiteralPath $PSScriptRoot -Recurse -File | Where-Object { $_.Extension -in '.cs','.csproj','.ps1','.bat','.json','.md' -and $_.FullName -notmatch '[\\/](bin|obj|BepInEx)[\\/]' }) {
    $text = [IO.File]::ReadAllText($file.FullName)
    if ($text -match '(?<!\r)\n' -or $text -match '\r(?!\n)') { throw "Non-CRLF file: $($file.FullName)" }
}
# Standalone test utility: compiles against installed/selected binaries, not the workspace SDK target.
& $msbuild (Join-Path $PSScriptRoot 'InGameTestFramework.csproj') /p:Configuration=Debug /p:UseSharedCompilation=false /p:ImportDirectoryBuildTargets=false ("/p:ApiSharedDir=" + $ApiSharedDir) ("/p:GameDir=" + $GameDir) /nologo /verbosity:minimal
if ($LASTEXITCODE -ne 0) { throw 'InGameTestFramework compilation failed.' }
$output = Join-Path $PSScriptRoot 'BepInEx/plugins/InGameTestFramework_Serp'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'info.json') -Destination $output
& (Join-Path $PSScriptRoot 'verify.ps1') -GameDir $GameDir -ApiSharedDir $ApiSharedDir -AssemblyPath (Join-Path $output 'InGameTestFramework.dll')
if (-not $NoInstall) {
    . (Join-Path $workspace 'Shared/Tools/Automation/Reservation.ps1')
    $mutex=[Threading.Mutex]::new($false,'Local\SHCDE.InGameTest.3024040')
    $held=$false
    try {
        try { $held=$mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held=$true }
        if (!$held) { throw 'Another test is running.' }
        Assert-TestReservation
        if (Get-Process 'Stronghold Crusader Definitive Edition' -ErrorAction SilentlyContinue) { throw 'Game active.' }
        if ((Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx/SerpAutomationRollback')) -or
            (Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx/SerpSeriesRollback'))) { throw 'Installation recovery pending.' }
        $target = Join-Path $GameDir 'BepInEx/plugins/InGameTestFramework_Serp'
        New-Item -ItemType Directory -Force -Path $target | Out-Null
        foreach ($name in 'InGameTestFramework.dll','InGameTestFramework.pdb','info.json') { Copy-Item -LiteralPath (Join-Path $output $name) -Destination $target -Force }
        Write-Host "Installed: $target"
    } finally {
        if ($held) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
}
Write-Host ('[{0:HH:mm:ss.fff}] InGameTestFramework build complete.' -f [DateTime]::Now)
