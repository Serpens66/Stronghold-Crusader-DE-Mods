[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[A-Za-z][A-Za-z0-9_]*$')][string]$Suite,
      [Parameter(Mandatory)][string]$ApiSharedDir)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../ApiSharedRepository/RepositoryProcess.Common.ps1')
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$folder=Join-Path $root "Testmods/$Suite"
$project=Join-Path $folder "$Suite.csproj"
$manifest=[IO.File]::ReadAllText((Join-Path $folder 'suite.json')) | ConvertFrom-Json
$info=[IO.File]::ReadAllText((Join-Path $folder 'info.json')) | ConvertFrom-Json
if ($manifest.kind -ne 'api' -or $manifest.guid -cne $info.GUID -or $manifest.guid -notmatch '^[A-Za-z0-9_]+$') {
    throw 'Invalid standalone test manifest.'
}
$game='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition'
$ms='C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
$lock=[Threading.Mutex]::new($false,"Local\SHCDE.Module.$Suite")
$held=$false
try {
    try { $held=$lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held=$true }
    if (!$held) { throw "Build in progress: $Suite" }
    $output=Join-Path $folder "obj/TestPackage/$($manifest.guid)"
    $stamp=Join-Path $folder 'obj/TestPackage/verified.txt'
    if (Test-Path -LiteralPath $stamp) { [IO.File]::WriteAllText($stamp,'') }
    $flags=@($project,"/p:GameDir=$game",'/t:Rebuild','/p:Configuration=Release','/p:UseSharedCompilation=false',
        '/p:ImportDirectoryBuildTargets=false',"/p:ApiSharedDir=$ApiSharedDir","/p:OutputPath=$output/",
        '/p:AppendTargetFrameworkToOutputPath=false','/nologo','/verbosity:quiet','/clp:ErrorsOnly')
    if ([IO.File]::ReadAllText($project) -match '<Project Sdk=') {
        & dotnet msbuild @flags /restore /p:NuGetAudit=false
    } else { & $ms @flags }
    if ($LASTEXITCODE) { throw "Build failed: $Suite" }
    Copy-Item -LiteralPath (Join-Path $folder 'info.json') -Destination $output -Force
    $assembly=Join-Path $output "$Suite.dll"
    & (Join-Path $root 'Testmods/InGameTestFramework/verify.ps1') -GameDir $game -ApiSharedDir $ApiSharedDir -AssemblyPath $assembly -Standalone
    [IO.File]::WriteAllText($stamp,(Get-ApiRepositoryHash $assembly).ToUpperInvariant())
    Write-Host "Verified $Suite"
} finally {
    if ($held) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
