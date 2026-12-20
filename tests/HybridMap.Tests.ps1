#Requires -Version 7.0
# In-memory fixtures only. No event logs, processor probes or hardware writes.
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BootCapability.ps1')
if(-not ('Aibook.Diagnostics.HybridMap' -as [type])){
    Add-Type -Path (Join-Path $PSScriptRoot 'HybridMap.cs')
}
function Assert-Topology([bool]$Condition,[string]$Name){
    if(!$Condition){throw "FAIL $Name"}
    "PASS $Name"
}
$now=[datetime]::UtcNow
$topology=@(foreach($i in 0..5){
    [pscustomobject]@{Group=0;Logical=$i;Core=[math]::Floor($i/2);Efficiency=if($i -ge 4){0}else{1}}
})
$events=@(foreach($i in 0..5){
    [pscustomobject]@{Group='0';Number="$i";Capability=@(310,310,330,330,90,90)[$i];RecordId=120+$i;TimeCreated=$now}
})
function Get-FixtureResult {Get-ProcessorBootMap -Rows $topology -Records $events -BootId 50 -BootTime $now}
$ok=Get-FixtureResult
Assert-Topology ($ok.Top -eq 330 -and $ok.Values['0/2'] -eq 330) 'highest physical pair'
$events[2].Capability=310
Assert-Topology ($null -eq (Get-FixtureResult)) 'inconsistent SMT siblings'
$events[3].Capability=310
Assert-Topology ($null -eq (Get-FixtureResult).Top) 'one performance tier'
$events[2].Capability=330;$events[3].Capability=330
$events[5].RecordId=49
Assert-Topology ($null -eq (Get-FixtureResult)) 'previous boot'
$events[5].RecordId=125;$events[5].TimeCreated=$now.AddSeconds(-181)
Assert-Topology ($null -eq (Get-FixtureResult)) 'stale event'
$events[5].TimeCreated=$now;$events[3].Number='2'
Assert-Topology ($null -eq (Get-FixtureResult)) 'duplicate LP'
$events[3].Number='3'
Assert-Topology ($null -eq (Get-ProcessorBootMap $topology $events[0..4] 50 $now)) 'partial boot records'
$events[0].Capability='invalid'
Assert-Topology ($null -eq (Get-FixtureResult)) 'missing capability'
$events[0].Capability=310
$events[0].Group='1'
Assert-Topology ($null -eq (Get-FixtureResult)) 'unexpected group'
$events[0].Group='0'
$topology[4].Group=1;$topology[5].Group=1
$events[4].Group='1';$events[5].Group='1'
Assert-Topology ((Get-FixtureResult).Values['1/4'] -eq 90) 'second group'

[byte[]]$sets=[byte[]]::new(32*4)
foreach($i in 0..3){
    $p=32*$i
    $sets[$p]=32;$sets[$p+14]=$i;$sets[$p+15]=[math]::Floor($i/2)
    $sets[$p+18]=1;$sets[$p+20]=if($i -lt 2){2}else{3}
}
$sets[19]=1
[byte[]]$cache=[byte[]]::new(56)
$cache[0]=2;$cache[4]=56;$cache[8]=3;$cache[40]=3
function Get-DecodedMap {[Aibook.Diagnostics.HybridMap]::Decode($sets,$cache)}
$cpu=Get-DecodedMap
Assert-Topology ($cpu.Count -eq 4 -and $cpu[0].Parked -and $cpu[3].Rank -eq 3) 'CPU Sets layout'
Assert-Topology ($cpu[1].L3Mapped -eq $true -and $cpu[2].L3Mapped -eq $false) 'cache membership'
$cache[38]=2
Assert-Topology ($null -eq (Get-DecodedMap)[1].L3Mapped) 'truncated cache data'
$sets[14]=1
$rejected=$false
try{$null=Get-DecodedMap}catch{$rejected=$true}
Assert-Topology $rejected 'repeated logical processor rejected'
$sets[14]=0;$sets[0]=0
$rejected=$false
try{$null=Get-DecodedMap}catch{$rejected=$true}
Assert-Topology $rejected 'bad record size rejected'
