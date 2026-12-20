# Read the capability field only if this boot has a complete, consistent set
# of processor events. Ignore partial logs and older boots on every platform.
function Get-ProcessorBootMap {
    param([object[]]$Rows,[object[]]$Records,[long]$BootId,[datetime]$BootTime)

    if(!$Rows.Count -or $Rows.Count -ne $Records.Count){return $null}
    $expected=@{}
    foreach($row in $Rows){
        $key="$($row.Group)/$($row.Logical)"
        if($expected.ContainsKey($key)){return $null}
        $expected[$key]=$row
    }
    $values=@{}
    foreach($r in $Records){
        if($r.RecordId -le $BootId -or [Math]::Abs(($r.TimeCreated-$BootTime).TotalSeconds) -gt 180){return $null}
        $key="$($r.Group)/$($r.Number)"
        if(!$expected.ContainsKey($key) -or $values.ContainsKey($key)){return $null}
        $value=0
        if(![int]::TryParse([string]$r.Capability,[ref]$value) -or $value -le 0){return $null}
        $values[$key]=$value
    }
    $high=($Rows|Measure-Object -Property Efficiency -Maximum).Maximum
    $classValues=@()
    foreach($coreRows in $Rows | Group-Object -Property Group,Core){
        $one=@($coreRows.Group|ForEach-Object {$values["$($_.Group)/$($_.Logical)"]}|Sort-Object -Unique)
        if($one.Count -ne 1 -or @($coreRows.Group.Efficiency | Sort-Object -Unique).Count -ne 1){return $null}
        if($coreRows.Group[0].Efficiency -eq $high){$classValues+=$one[0]}
    }
    $levels=@($classValues | Sort-Object -Unique)
    [pscustomobject]@{Values=$values;FastClass=$high;Top=if($levels.Count -gt 1){$levels[-1]}else{$null}}
}
function Read-ProcessorBootMap {
    param([object[]]$Rows)
    try{
        $boot=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-General';Id=12} -MaxEvents 1 -ErrorAction Stop
        $events=Get-WinEvent -FilterHashtable @{LogName='System';ProviderName='Microsoft-Windows-Kernel-Processor-Power';Id=55} -MaxEvents $Rows.Count -ErrorAction Stop
        $records=@(foreach($evt in $events){
            $data=@{}
            foreach($entry in ([xml]$evt.ToXml()).Event.EventData.Data){$data[$entry.Name]=$entry.'#text'}
            [pscustomobject]@{Group=$data.Group;Number=$data.Number;Capability=$data.MaximumPerformancePercent;RecordId=$evt.RecordId;TimeCreated=$evt.TimeCreated}
        })
        Get-ProcessorBootMap -Rows $Rows -Records $records -BootId $boot.RecordId -BootTime $boot.TimeCreated
    }catch{
        Write-Verbose "本次开机未取得完整的能力事件。$($_.Exception.Message)"
        return $null
    }
}
