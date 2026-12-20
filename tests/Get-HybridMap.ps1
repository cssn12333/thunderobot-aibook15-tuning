#Requires -Version 7.0
# On demand, read-only. This script never starts the laptop controller.
[CmdletBinding()]
param(
    [ValidateRange(1,120)][int]$Samples=9,
    [ValidateRange(50,2000)][int]$IntervalMs=250,
    [switch]$Summary
)
$ErrorActionPreference='Stop'
if(!$IsWindows -or [IntPtr]::Size -ne 8){throw '请用 Windows 64 位 PowerShell 7 运行。'}
if(-not ('Aibook.Diagnostics.HybridMap' -as [type])){
    Add-Type -Path (Join-Path $PSScriptRoot 'HybridMap.cs')
}
. (Join-Path $PSScriptRoot 'BootCapability.ps1')
$rows=[Aibook.Diagnostics.HybridMap]::Sample($Samples,$IntervalMs)
$boot=Read-ProcessorBootMap -Rows $rows
$view=@(foreach($row in $rows){
    $cap=$null
    $top=$null
    if($null -ne $boot){
        $cap=$boot.Values["$($row.Group)/$($row.Logical)"]
        if($null -ne $boot.Top){$top=$cap -eq $boot.Top -and $row.Efficiency -eq $boot.FastClass}
    }
    [pscustomobject]@{
        Group=$row.Group
        LP=$row.Logical
        Core=$row.Core
        Efficiency=$row.Efficiency
        L3Mapped=$row.L3Mapped
        CacheIndex=$row.LastCacheIndex
        BootCapability=$cap
        TopCapability=$top
        Rank=$row.Rank
        RankMin=$row.MinRank
        RankMax=$row.MaxRank
        RankActive=if($row.ActiveCount -gt 0){$row.ActiveMaxRank}else{$null}
        ParkedPct=[math]::Round(100*$row.ParkedCount/$row.Observations,1)
        Allocated=$row.Allocated
    }
})
if(!$Summary){$view;return}
$physical=@(foreach($item in $view |Group-Object -Property Group,Core){
    $first=$item.Group[0]
    $lp=($item.Group.LP |Sort-Object) -join '/'
    [pscustomobject]@{
        组=$first.Group
        逻辑处理器=$lp
        类别=$first.Efficiency
        最高档=if($first.TopCapability){'★'}elseif($null -eq $first.TopCapability){'?'}else{''}
        开机能力=$first.BootCapability
        调度等级=(($item.Group.Rank|Sort-Object -Unique) -join '/')
        L3映射=if($null -eq $first.L3Mapped){'?'}elseif($first.L3Mapped){'有'}else{'无'}
        缓存索引=$first.CacheIndex
    }
})
'本机物理核心分布    共 {0} 颗物理核心，{1} 个逻辑处理器' -f $physical.Count,$view.Count
$best=@($physical|Where-Object 最高档 -eq '★')
if($best.Count){
    '同一性能类别内的开机最高档    '+(($best |ForEach-Object {"组 $($_.组) · $($_.逻辑处理器)"}) -join '，')
}else{
    '当前日志或能力分档不足，无法可靠判定优选核。'
}
$physical|Format-Table -AutoSize
'每行对应一个物理核心。带斜杠的逻辑处理器共享同一物理核心。'
'开机能力是系统事件 55 的原始数值。调度等级可能轮换，不能用来判定芯片物理设计。'
'无 L3 映射只表示系统没有报告该逻辑处理器位于所列 L3 中。'
