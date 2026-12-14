# Run manually in PowerShell 7. This exercises the CPU in the current mode.
# No power settings are changed. Without -RunLoad no load will start.
param([switch]$RunLoad)
$ErrorActionPreference='Stop'
if (-not $RunLoad) { Write-Host 'Use -RunLoad to run one short single / sustained / recovery pass in the active profile.';return }
if (-not ('MeasureLoad' -as [type])){
    $meter = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\Meter.cs'
    Add-Type -Path @($meter,"$PSScriptRoot\Load.cs")
}
$block=0
foreach($threads in (@(0,1)+@(22)*13+@(0,0,1,1))){
    $block++
    $values=[MeasureLoad]::Run($threads,4000).Split(',')
    [pscustomobject]@{
        Time=(Get-Date -Format HH:mm:ss)
        Block=$block
        Threads=$threads
        MillionIterationsPerSec=$values[1]
        PackageWatts=$values[2]
        BusyPercent=$values[3]
    }
}
