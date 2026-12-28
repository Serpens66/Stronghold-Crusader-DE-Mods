param([string]$GameDir='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition',[string]$Package="$PSScriptRoot/../../VanillaQoL/VanillaQoL.zip")
# Keep the published-package default while sharing the complete standalone and multiplayer audit.
& "$PSScriptRoot/../../VanillaQoL/CheckStandalone.ps1" -GameDir $GameDir -Package $Package
