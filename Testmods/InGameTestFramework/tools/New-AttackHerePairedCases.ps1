[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('building', 'cancel', 'stop', 'host-control')]
    [string[]]$Cases = @('building', 'cancel', 'stop')
)

$ErrorActionPreference = 'Stop'
$templates = Join-Path $PSScriptRoot '../../AttackHereAcceptance/scenarios'
$output = (Resolve-Path -LiteralPath $OutputDirectory).Path
$utf8 = [Text.UTF8Encoding]::new($false)
foreach ($exercise in $Cases) {
    foreach ($role in 'host', 'client') {
        $template = Join-Path $templates "MP-attack-here-auto-$role.json"
        $scenario = Get-Content -Raw -Encoding utf8 -LiteralPath $template | ConvertFrom-Json
        $attack = @($scenario.steps | Where-Object { $_.id -ceq 'attack' -and $_.do -ceq 'AttackHere.MpAttack' })
        if ($attack.Count -ne 1 -or $attack[0].args.Count -ne 8 -or $attack[0].args[7] -cne 'paired') {
            throw "Could not find the paired Attack Here step in $template"
        }
        $scenario.series = "MP-attack-here-$exercise"
        $attack[0].args += $exercise
        if ($exercise -cin @('stop', 'host-control')) {
            $arm = @($scenario.steps | Where-Object { $_.id -ceq 'arm' -and $_.do -ceq 'AttackHere.ArmPairedFixture' })
            if ($arm.Count -ne 1 -or $arm[0].args.Count -ne 1) { throw "Unexpected fixture arm step in $template" }
            $arm[0].args += $exercise
        }
        if ($exercise -ceq 'host-control') {
            if ($role -ceq 'host') {
                $scenario.relay += [pscustomobject]@{from='client'; step='fixture'; checkpoint='client-fixture'}
                $scenario.steps = @(foreach ($step in $scenario.steps) {
                    if ($step.id -ceq 'attack') {
                        [pscustomobject]@{id='client-fixture'; do='Paired.WaitCheckpoint'; args=@('client-fixture'); timeoutMs=60000; stopOnFail=$true}
                    }
                    $step
                    if ($step.id -ceq 'host-control-settings') {
                        [pscustomobject]@{id='host-control-disabled'; do='ExpectModSetting'; args=$step.args; stopOnFail=$true}
                    }
                })
            } else {
                $scenario.relay = @($scenario.relay | Where-Object { $_.checkpoint -cne 'host-fixture' })
                $scenario.steps = @($scenario.steps | Where-Object { $_.id -cnotin @('host-fixture', 'client-features', 'attack-here-fix') })
            }
        }
        $path = Join-Path $output "$($scenario.series)-$role.json"
        $json = [regex]::Replace(($scenario | ConvertTo-Json -Depth 20), '\r?\n', "`r`n") + "`r`n"
        $stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
        try {
            $bytes = $utf8.GetBytes($json)
            $stream.Write($bytes, 0, $bytes.Length)
        }
        finally { $stream.Dispose() }
        Write-Output $path
    }
}
