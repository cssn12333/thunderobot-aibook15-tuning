<#
.SYNOPSIS
    雷神 aibook 15 一键协同控制（EC 风扇曲线 + CPU 性能/能效释放 + 插电 LP-E 分流 / 离电纯 E 核自动切换）
.EXAMPLE
    # 插电智能按需释放（默认推荐：smart_quiet 温和曲线 + smart_perf 54/72W + 插电LP-E后台分流 / 离电自动纯E核关闭LP-E）
    pwsh -NoProfile -File .\一键开启日常优化.ps1 -Action Apply -Scene SmartPerf

    # 后台全自动守护（插拔电源自动在“插电LP-E分流”与“离电纯E核关LP-E”之间无缝切换 + 睡眠补刷风扇与功耗墙）
    pwsh -NoProfile -File .\一键开启日常优化.ps1 -Action Watch -Scene SmartPerf

    # 手动强制离电纯 E 核模式（关闭 LP-E） / 查看状态 / 一键全部还原原厂
    pwsh -NoProfile -File .\一键开启日常优化.ps1 -Action BatteryEOnly
    pwsh -NoProfile -File .\一键开启日常优化.ps1 -Action Status
    pwsh -NoProfile -File .\一键开启日常优化.ps1 -Action Restore
#>
[CmdletBinding()]
param(
    [ValidateSet('Apply', 'Status', 'Watch', 'BatteryEOnly', 'Restore')]
    [string]$Action = 'Apply',

    [ValidateSet('SmartPerf', 'MaxPerf', 'DailyQuiet', 'UltraQuiet', 'Custom')]
    [string]$Scene = 'SmartPerf',

    [string]$FanProfile = '',
    [string]$CpuProfile = '',
    [switch]$SkipLpeOffload,
    [int]$TurboTemp = 94,
    [int]$TurboExitTemp = 85,
    [int]$IntervalSec = 5
)

$ErrorActionPreference = 'Stop'
$fanScript = Join-Path $PSScriptRoot '雷神风扇曲线控制_v2.ps1'
$cpuScript = Join-Path $PSScriptRoot '雷神CPU能效优化.ps1'
$lpeScript = Join-Path $PSScriptRoot '雷神LPE后台分流.ps1'

if (-not ('WinPowerLine' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class WinPowerLine {
    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }
    [DllImport("kernel32.dll")]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

    public static bool IsOnAc() {
        SYSTEM_POWER_STATUS s;
        if (GetSystemPowerStatus(out s)) return s.ACLineStatus == 1;
        return true;
    }
}
'@
}

switch ($Scene) {
    'SmartPerf' {
        if (-not $FanProfile) { $FanProfile = 'smart_quiet' }
        if (-not $CpuProfile) { $CpuProfile = 'smart_perf' }
    }
    'MaxPerf' {
        if (-not $FanProfile) { $FanProfile = 'cool_performance' }
        if (-not $CpuProfile) { $CpuProfile = 'ac_max_perf' }
    }
    'DailyQuiet' {
        if (-not $FanProfile) { $FanProfile = 'balanced_quiet' }
        if (-not $CpuProfile) { $CpuProfile = 'daily_cool' }
    }
    'UltraQuiet' {
        if (-not $FanProfile) { $FanProfile = 'ultra_silent' }
        if (-not $CpuProfile) { $CpuProfile = 'quiet_cool' }
    }
    'Custom' {
        if (-not $FanProfile) { $FanProfile = 'smart_quiet' }
        if (-not $CpuProfile) { $CpuProfile = 'smart_perf' }
    }
}

switch ($Action) {
    'Status' {
        $acPref = 'desktop_perf'
        $acPrefFile = Join-Path $PSScriptRoot 'ac_mode.txt'
        if (Test-Path -LiteralPath $acPrefFile) {
            try { if ((Get-Content -LiteralPath $acPrefFile -Raw -Encoding utf8).Trim().ToLowerInvariant() -eq 'stockfan_aggressive') { $acPref = 'stockfan_aggressive' } } catch {}
        }
        $acTxt = if ([WinPowerLine]::IsOnAc()) {
            if ($acPref -eq 'stockfan_aggressive') { 'AC 插电中 [模式2: 均衡静音日用 | 45/58W | 短爆发4.8G/长载3.5G-2.8G | 常转<3500RPM | LP-E不启动]' }
            else { 'AC 插电中 [模式1: 峰值性能版 | 72/90W | 短爆发4.8G/长载4.0G-3.2G多核甜点 | 5300不封顶]' }
        } else {
            'DC 离电电池中 (H-EARtH全平台能效: LP-E岛+EcoQoS + E<=2.5G + P<=3.3G + 18/28W + 双NVMe PS4 + 120Hz + 微风清凉压温)'
        }
        $hz = (Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue | Where-Object { $_.CurrentRefreshRate -gt 0 } | Select-Object -First 1).CurrentRefreshRate
        Write-Host ("=== 当前供电状态: {0} | 屏幕刷新率: {1} Hz ===" -f $acTxt, $hz) -ForegroundColor Cyan
        $mgr = Join-Path $PSScriptRoot 'manage_auto_daemon.ps1'
        if (Test-Path -LiteralPath $mgr) { & $mgr -Action Status }
        & $fanScript -Action Status
        & $cpuScript -Action Status
        & $lpeScript -Action Status
    }
    'BatteryEOnly' {
        & $cpuScript -Action Apply -Profile $CpuProfile -SkipPL
        & $lpeScript -Action LockEOnly
    }
    'Apply' {
        $onAc = [WinPowerLine]::IsOnAc()
        if ($onAc) {
            & $fanScript -Action Apply -Profile $FanProfile
            & $cpuScript -Action Apply -Profile $CpuProfile
            if (-not $SkipLpeOffload) {
                & $lpeScript -Action Offload
            }
        } else {
            Write-Host "[检测到当前为离电状态] 自动应用 H-EARtH 三阶能效配置 (LP-E低功耗岛 + E<=2.5G + P<=3.3G + 18/28W)..." -ForegroundColor Yellow
            & $fanScript -Action Apply -Profile 'ultra_silent'
            & $cpuScript -Action Apply -Profile $CpuProfile -UseDcPL
            if (-not $SkipLpeOffload) {
                & $lpeScript -Action Offload
            }
        }
    }
    'Restore' {
        & $fanScript -Action Restore
        & $cpuScript -Action Restore
        & $lpeScript -Action Restore
    }
    'Watch' {
        $lastAc = [WinPowerLine]::IsOnAc()
        if ($lastAc) {
            & $fanScript -Action Apply -Profile $FanProfile
            & $cpuScript -Action Apply -Profile $CpuProfile
            if (-not $SkipLpeOffload) { & $lpeScript -Action Offload }
        } else {
            Write-Host "[启动时处于离电状态] 启用纯 E 核关闭 LP-E 守护..." -ForegroundColor Yellow
            & $cpuScript -Action Apply -Profile $CpuProfile -SkipPL
            if (-not $SkipLpeOffload) { & $lpeScript -Action LockEOnly }
        }

        $useTurbo = ($Scene -eq 'MaxPerf')
        Write-Host ("`n进入全栈协同守护（支持插拔电自动切换 LP-E / 纯 E 核）：场景={0} | 间隔={1}s | 当前={2}（Ctrl+C 退出）" -f `
            $Scene, $IntervalSec, $(if($lastAc){'AC插电->LP-E分流'}else{'DC离电->纯E核关LP-E'})) -ForegroundColor Cyan

        $fanCfg = Get-Content (Join-Path $PSScriptRoot 'fan_profiles.json') -Raw -Encoding utf8 | ConvertFrom-Json
        $cpuCfg = Get-Content (Join-Path $PSScriptRoot 'cpu_profiles.json') -Raw -Encoding utf8 | ConvertFrom-Json
        $fp = $fanCfg.profiles.$FanProfile
        $cp = $cpuCfg.profiles.$CpuProfile
        $expectedF1L0 = [int]$fp.levels[0].f1
        $expectedF1L9 = [int]$fp.levels[9].f1

        $b200  = [uint64]::Parse('FE0B0200', 'HexNumber')
        $b800  = [uint64]::Parse('FE0B0800', 'HexNumber')
        $bB00  = [uint64]::Parse('FE0B0B00', 'HexNumber')
        $m5900 = [uint64]::Parse('FEDC5900', 'HexNumber')
        $turboOn = $false
        $tick = 0

        try {
            while ($true) {
                Start-Sleep -Seconds $IntervalSec
                $tick++
                try {
                    $nowAc = [WinPowerLine]::IsOnAc()

                    # 0. 检测插拔电源瞬时切换：AC -> 启用 LP-E 后台分流 + 恢复全核；DC -> 关闭 LP-E 全部锁到 8 颗 E 核！
                    if ($nowAc -ne $lastAc) {
                        $lastAc = $nowAc
                        if ($nowAc) {
                            Write-Host ("[{0}] 检测到重新插电 (AC)：恢复全核释放 + 重启 LP-E 后台分流 + 补刷 {1}" -f (Get-Date -Format 'HH:mm:ss'), $FanProfile) -ForegroundColor Green
                            & $fanScript -Action Apply -Profile $FanProfile | Out-Null
                            & $cpuScript -Action Apply -Profile $CpuProfile | Out-Null
                            if (-not $SkipLpeOffload) { & $lpeScript -Action Offload -Quiet }
                        } else {
                            Write-Host ("[{0}] 检测到拔电离电 (DC)：关闭 LP-E，将进程统一锁定到 8 颗 Intel 4 E 核 (CPU 2..9)！" -f (Get-Date -Format 'HH:mm:ss')) -ForegroundColor Yellow
                            if ($turboOn) {
                                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(0, $bB00, 0, 2) | Out-Null
                                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
                                $turboOn = $false
                            }
                            if (-not $SkipLpeOffload) { & $lpeScript -Action LockEOnly -Quiet }
                        }
                        continue
                    }

                    if ($nowAc) {
                        # 插电态：守护 EC 曲线、高温爆发、功耗墙与新启动的 LP-E 后台名单
                        $curF1L0 = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($b800, 0, 2)
                        $curF1L9 = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($b800, 0, (9 * 13 + 2))
                        if ($curF1L0 -ge 0 -and ($curF1L0 -ne $expectedF1L0 -or $curF1L9 -ne $expectedF1L9)) {
                            Write-Host ("[{0}] 检测到 EC 风扇曲线被重置，自动补刷 {1}" -f (Get-Date -Format 'HH:mm:ss'), $FanProfile) -ForegroundColor Yellow
                            & $fanScript -Action Apply -Profile $FanProfile | Out-Null
                        }
                        if ($useTurbo) {
                            $cput = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($b200, 0, 0)
                            if (-not $turboOn -and $cput -ge $TurboTemp) {
                                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(1, $bB00, 0, 2) | Out-Null
                                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
                                $turboOn = $true
                                Write-Host ("[{0}] CPU={1}°C >= {2}°C，触发 5571 RPM 瞬时满转散热" -f (Get-Date -Format 'HH:mm:ss'), $cput, $TurboTemp) -ForegroundColor Magenta
                            } elseif ($turboOn -and $cput -le $TurboExitTemp) {
                                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(0, $bB00, 0, 2) | Out-Null
                                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
                                $turboOn = $false
                                Write-Host ("[{0}] CPU={1}°C <= {2}°C，退出满转回到自定义曲线" -f (Get-Date -Format 'HH:mm:ss'), $cput, $TurboExitTemp) -ForegroundColor Green
                            }
                        }
                        if (-not $SkipLpeOffload -and ($tick % 3 -eq 0)) {
                            & $lpeScript -Action Offload -Quiet
                        }
                    } else {
                        # 离电态：每 3 轮把新打开的程序也自动锁定在 8 颗 E 核，确保 LP-E 持续零唤醒停放
                        if (-not $SkipLpeOffload -and ($tick % 3 -eq 0)) {
                            & $lpeScript -Action LockEOnly -Quiet
                        }
                    }
                } catch {
                    Write-Host ("[{0}] 守护检测暂跳过: {1}" -f (Get-Date -Format 'HH:mm:ss'), $_.Exception.Message) -ForegroundColor DarkYellow
                }
            }
        } finally {
            if ($turboOn) {
                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(0, $bB00, 0, 2) | Out-Null
                [ThunderCpuHw]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
            }
        }
    }
}
