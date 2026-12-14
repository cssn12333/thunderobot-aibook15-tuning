#requires -Version 7.0
# Explicit opt-in. Only the disposable worker is pinned. RAPL covers all work
# in the package / IA domain, not the target core in isolation.
[CmdletBinding()]
param([switch]$RunLoad,[ValidateRange(500,10000)][int]$Milliseconds=1100)
$ErrorActionPreference='Stop'
if(-not $RunLoad){
    Write-Host 'No load started. Use -RunLoad for two reverse-order single-thread passes in the current profile.'
    return
}
if(-not $IsWindows -or -not [Environment]::Is64BitProcess -or [Environment]::ProcessorCount -ne 22 -or
   (Get-CimInstance Win32_Processor).Name -notmatch '155H' -or
   (Get-CimInstance Win32_ComputerSystem).SystemSKUNumber -ne 'aibook 15-MTL'){
    throw 'This logical CPU map is specific to the aibook 15-MTL with 22 threads on a 155H.'
}
if(-not ('LPFrequency' -as [type])){Add-Type -Path "$PSScriptRoot\LPFrequency.cs"}
if(-not ('Lab' -as [type])){
    $meter=Join-Path (Split-Path -Parent $PSScriptRoot) 'src\Meter.cs'
    Add-Type -Path @($meter,"$PSScriptRoot\CoreMeter.cs","$PSScriptRoot\Lab.cs")
}
# One LP per physical core. Interleave types to reduce thermal-order bias.
$targets=[int[]]@(10,2,0,20,12,4,14,5,16,6,18,21,3,7,8,9)
$invariant=[Globalization.CultureInfo]::InvariantCulture
[Lab]::FloatWork=$false
foreach($pass in 1,2){
    if($pass -eq 2){[array]::Reverse($targets)}
    $plan=(powercfg.exe /getactivescheme) -join ' '
    if($LASTEXITCODE -ne 0){throw 'Cannot query active power scheme.'}
    foreach($lp in $targets){
        $kind=if($lp -in 10,12){'Favored-P'}elseif($lp -ge 20){'LP-E'}elseif($lp -in 2..9){'E'}else{'P'}
        $freq=[LPFrequency]::new($lp)
        try{
            [Lab]::Start([int[]]@($lp),$false)
            Start-Sleep -Milliseconds 230
            $freq.Begin()
            $v=[Lab]::Measure($Milliseconds).Split(',')
            $mhz=$freq.ReadMHz()
        }finally{
            [Lab]::Stop()
            $freq.Dispose()
        }
        $s=[double]::Parse($v[0],$invariant)
        $rate=[double]::Parse($v[1],$invariant)
        $pkg=[double]::Parse($v[3],$invariant)
        $ia=[double]::Parse($v[4],$invariant)
        $issues=@(
            if([int]$v[8]){'Affinity failed'}
            if([int]$v[6] -ne $lp){'Unexpected CPU'}
            if($mhz -le 0){'Frequency meter unavailable'}
            if($rate -le 0){'No throughput'}
            if($pkg -le 0){'Package meter unavailable'}
            if($ia -le 0){'IA meter unavailable'}
        )
        [pscustomobject]@{
            Time=Get-Date -Format o
            Scheme=$plan
            Pass=$pass
            CoreType=$kind
            TargetLP=$lp
            WindowsActualMHz=if($mhz -gt 0){$mhz}
            MostSampledLP=[int]$v[6]
            FavoredSamplePercent=[double]::Parse($v[7],$invariant)
            Seconds=$s
            MillionIterationsPerSec=$rate
            PackageWatts=if($pkg -gt 0){$pkg}
            IAWatts=if($ia -gt 0){$ia}
            PackageJoules=if($pkg -gt 0){[math]::Round($pkg*$s,3)}
            IAJoules=if($ia -gt 0){[math]::Round($ia*$s,3)}
            PackageJoulesPerMillion=if($pkg -gt 0 -and $rate -gt 0){[math]::Round($pkg/$rate,6)}
            IAJoulesPerMillion=if($ia -gt 0 -and $rate -gt 0){[math]::Round($ia/$rate,6)}
            BusyPercent=[double]::Parse($v[5],$invariant)
            AffinityErrors=[int]$v[8]
            Issues=$issues -join '; '
        }
    }
}
