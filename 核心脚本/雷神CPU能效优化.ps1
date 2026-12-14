<#
.SYNOPSIS
    雷神 aibook 15 (Core Ultra 7 155H) 零风险 CPU 等效降压 / 能效优化工具
.DESCRIPTION
    通过两条已在本机实测验证的无风险路径避开 Meteor Lake-H V/F 曲线高电压末端区：
      1) 独立无 Overlay 电源方案（克隆自高性能基座并同步“平衡”方案的休眠/息屏/ASPM/待机最低频率 5%），
         解除 Windows 11 电源滑块 Overlay 对 PROCFREQMAX1（P核）、PROCFREQMAX（E/LP-E核）与 PERFEPP 的屏蔽；
      2) 通过雷神官方驱动 hwinterface.dll 写入未锁定的 MCHBAR 功耗墙（0xFEDC59A0 PL1 / 0xFEDC59A4 PL2），
         仅修改低 16 位功耗字段与使能位，绝不触碰 bit31 锁定标志，随时一键还原原厂设置。
.EXAMPLE
    pwsh -NoProfile -File .\雷神CPU能效优化.ps1 -Action Status
    pwsh -NoProfile -File .\雷神CPU能效优化.ps1 -Action ListProfiles
    pwsh -NoProfile -File .\雷神CPU能效优化.ps1 -Action Apply -Profile daily_cool
    pwsh -NoProfile -File .\雷神CPU能效优化.ps1 -Action Watch -Profile daily_cool
    pwsh -NoProfile -File .\雷神CPU能效优化.ps1 -Action Restore
    pwsh -NoProfile -File .\雷神CPU能效优化.ps1 -Action Uninstall
#>
[CmdletBinding()]
param(
    [ValidateSet('Status', 'Apply', 'Watch', 'Restore', 'Uninstall', 'ListProfiles')]
    [string]$Action = 'Status',

    [string]$Profile = 'smart_perf',

    [switch]$SkipPL,

    [switch]$UseDcPL,

    [int]$IntervalSec = 5,

    [switch]$RestoreOnExit,

    [string]$ProfilePath = (Join-Path $PSScriptRoot 'cpu_profiles.json'),
    [string]$StatePath   = (Join-Path $PSScriptRoot 'cpu_opt_state.json')
)

$ErrorActionPreference = 'Stop'

$script:BalancedGuid = '381b4222-f694-41f0-9685-ff5bb260df2e'
$script:HighPerfGuid = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
$script:SchemeName   = '雷神CPU能效优化'
$script:DllPath      = 'C:\Program Files\Thunderobot\Thunderobot_Control_Centre\BOEKernelDriver\hwinterface.dll'
$script:MchBase5900  = [uint64]::Parse('FEDC5900', 'HexNumber')
$script:EcBase200    = [uint64]::Parse('FE0B0200', 'HexNumber')

if (-not ('ThunderCpuHw' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ThunderCpuHw {
    const string DLL = @"C:\Program Files\Thunderobot\Thunderobot_Control_Centre\BOEKernelDriver\hwinterface.dll";
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetHwPhysicalAddressByOffset(ulong lowpart, ulong highpart, byte offset);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SetHwPhysicalAddressByOffset(byte value, ulong lowpart, ulong highpart, byte offset);
    [DllImport("powrprof.dll")]
    public static extern uint PowerGetEffectiveOverlayScheme(out Guid effectiveOverlayGuid);

    public static bool TryRead32(ulong baseAddr, byte off, out uint value) {
        value = 0;
        for (int i = 0; i < 4; i++) {
            int b = GetHwPhysicalAddressByOffset(baseAddr, 0, (byte)(off + i));
            if (b < 0) return false;
            value |= ((uint)(b & 0xFF)) << (8 * i);
        }
        return true;
    }

    public static bool TryWrite16(ulong baseAddr, byte off, ushort value) {
        if (SetHwPhysicalAddressByOffset((byte)(value & 0xFF), baseAddr, 0, off) == 0) return false;
        if (SetHwPhysicalAddressByOffset((byte)((value >> 8) & 0xFF), baseAddr, 0, (byte)(off + 1)) == 0) return false;
        return true;
    }
}
'@
}

function Load-Profiles {
    if (-not (Test-Path -LiteralPath $ProfilePath)) {
        throw "找不到预设文件：$ProfilePath"
    }
    return (Get-Content -LiteralPath $ProfilePath -Raw -Encoding utf8 | ConvertFrom-Json)
}

function Load-State {
    if (Test-Path -LiteralPath $StatePath) {
        try { return (Get-Content -LiteralPath $StatePath -Raw -Encoding utf8 | ConvertFrom-Json) } catch {}
    }
    return $null
}

function Save-State {
    param([hashtable]$Data)
    $Data | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $StatePath -Encoding utf8NoBOM
}

function Get-ActiveSchemeGuid {
    $out = (& powercfg /getactivescheme) -join ' '
    $m = [regex]::Match($out, '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})')
    if (-not $m.Success) { throw "无法解析当前电源方案 GUID：$out" }
    return $m.Groups[1].Value.ToLowerInvariant()
}

function Get-PowerSettingAcDc {
    param([string]$SchemeGuid, [string]$SubGroup, [string]$Setting)
    $lines = & powercfg /qh $SchemeGuid $SubGroup $Setting 2>$null
    $ac = $null; $dc = $null
    foreach ($ln in $lines) {
        if ($ln -match '交流.*0x([0-9a-fA-F]+)' -or $ln -match 'Current AC Power Setting Index:\s*0x([0-9a-fA-F]+)') {
            $ac = [Convert]::ToInt32($Matches[1], 16)
        } elseif ($ln -match '直流.*0x([0-9a-fA-F]+)' -or $ln -match 'Current DC Power Setting Index:\s*0x([0-9a-fA-F]+)') {
            $dc = [Convert]::ToInt32($Matches[1], 16)
        }
    }
    return @{ AC = $ac; DC = $dc }
}

function Find-CustomSchemeGuid {
    $regRoot = 'HKLM:\SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes'
    $state = Load-State
    if (Test-Path -LiteralPath $regRoot) {
        $items = Get-ChildItem -LiteralPath $regRoot -ErrorAction SilentlyContinue
        if ($state -and $state.custom_scheme_guid) {
            $g = $state.custom_scheme_guid.ToLowerInvariant()
            if ($items | Where-Object { $_.PSChildName.ToLowerInvariant() -eq $g }) {
                return $g
            }
        }
        foreach ($it in $items) {
            $fn = (Get-ItemProperty -LiteralPath $it.PSPath -Name FriendlyName -ErrorAction SilentlyContinue).FriendlyName
            if ($fn -eq $script:SchemeName) {
                return $it.PSChildName.ToLowerInvariant()
            }
        }
    }
    return $null
}

function Ensure-CustomScheme {
    $existing = Find-CustomSchemeGuid
    if ($existing) { return $existing }

    $dupOut = (& powercfg /duplicatescheme $script:HighPerfGuid 2>&1) -join ' '
    $m = [regex]::Match($dupOut, '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})')
    if (-not $m.Success) {
        throw "创建独立电源方案失败：$dupOut"
    }
    $guid = $m.Groups[1].Value.ToLowerInvariant()
    & powercfg /changename $guid $script:SchemeName "无 Overlay 独立能效方案：精确控制 P/E 核频率上限与 EPP，息屏/休眠与原厂平衡一致" | Out-Null

    # 同步原厂“平衡”方案的息屏、休眠、PCIe 节能设置，避免高性能基座阻止待机或增加电池待机耗电
    $syncItems = @(
        @{ Sub = 'SUB_VIDEO';      Set = 'VIDEOIDLE' },
        @{ Sub = 'SUB_SLEEP';      Set = 'STANDBYIDLE' },
        @{ Sub = 'SUB_SLEEP';      Set = 'HIBERNATEIDLE' },
        @{ Sub = 'SUB_PCIEXPRESS'; Set = 'ASPM' }
    )
    foreach ($item in $syncItems) {
        $vals = Get-PowerSettingAcDc -SchemeGuid $script:BalancedGuid -SubGroup $item.Sub -Setting $item.Set
        if ($null -ne $vals.AC) { & powercfg /setacvalueindex $guid $item.Sub $item.Set $vals.AC 2>$null | Out-Null }
        if ($null -ne $vals.DC) { & powercfg /setdcvalueindex $guid $item.Sub $item.Set $vals.DC 2>$null | Out-Null }
    }
    return $guid
}

function Read-MchPL {
    if (-not (Test-Path -LiteralPath $script:DllPath)) { return $null }
    [uint32]$lo = 0; [uint32]$hi = 0
    if (-not [ThunderCpuHw]::TryRead32($script:MchBase5900, 0xA0, [ref]$lo)) { return $null }
    if (-not [ThunderCpuHw]::TryRead32($script:MchBase5900, 0xA4, [ref]$hi)) { return $null }
    return [pscustomobject]@{
        RawLo   = $lo
        RawHi   = $hi
        PL1W    = [Math]::Round((($lo -band 0x7FFF) / 8.0), 1)
        PL1En   = (($lo -shr 15) -band 1) -eq 1
        PL2W    = [Math]::Round((($hi -band 0x7FFF) / 8.0), 1)
        PL2En   = (($hi -shr 15) -band 1) -eq 1
        Locked  = (($hi -shr 31) -band 1) -eq 1
    }
}

function Write-MchPL {
    param([int]$PL1W, [int]$PL2W)
    if ($PL1W -lt 15 -or $PL1W -gt 85 -or $PL2W -lt 15 -or $PL2W -gt 95 -or $PL1W -gt $PL2W) {
        throw "功耗墙参数超出安全范围 (要求 15<=PL1<=PL2<=95 且 PL1<=85)：PL1=$PL1W W, PL2=$PL2W W"
    }
    $cur = Read-MchPL
    if (-not $cur) { return $null }
    if ($cur.Locked) { throw "MCHBAR RAPL 已被锁定 (LOCK=1)，无法写入" }

    $v1 = [uint16](0x8000 -bor ($PL1W * 8))
    $v2 = [uint16](0x8000 -bor ($PL2W * 8))
    if (-not [ThunderCpuHw]::TryWrite16($script:MchBase5900, 0xA0, $v1)) { throw "写入 PL1 失败" }
    if (-not [ThunderCpuHw]::TryWrite16($script:MchBase5900, 0xA4, $v2)) { throw "写入 PL2 失败" }

    $rb = Read-MchPL
    if ([Math]::Abs($rb.PL1W - $PL1W) -gt 0.2 -or [Math]::Abs($rb.PL2W - $PL2W) -gt 0.2) {
        throw ("PL1/PL2 回读校验失败：目标 {0}/{1}W，实际 {2}/{3}W" -f $PL1W, $PL2W, $rb.PL1W, $rb.PL2W)
    }
    return $rb
}

function Read-LivePowerAndEc {
    $res = [ordered]@{ PkgW = $null; IaW = $null; CpuTemp = $null; Fan1RPM = $null; Fan2RPM = $null }
    if (-not (Test-Path -LiteralPath $script:DllPath)) { return [pscustomobject]$res }
    [uint32]$p1 = 0; [uint32]$i1 = 0; [uint32]$p2 = 0; [uint32]$i2 = 0
    if ([ThunderCpuHw]::TryRead32($script:MchBase5900, 0x3C, [ref]$p1) -and
        [ThunderCpuHw]::TryRead32($script:MchBase5900, 0x28, [ref]$i1)) {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        Start-Sleep -Milliseconds 600
        if ([ThunderCpuHw]::TryRead32($script:MchBase5900, 0x3C, [ref]$p2) -and
            [ThunderCpuHw]::TryRead32($script:MchBase5900, 0x28, [ref]$i2)) {
            $dt = $sw.Elapsed.TotalSeconds
            $dp = if ($p2 -ge $p1) { [uint64]($p2 - $p1) } else { [uint64]0x100000000 + $p2 - $p1 }
            $di = if ($i2 -ge $i1) { [uint64]($i2 - $i1) } else { [uint64]0x100000000 + $i2 - $i1 }
            $res.PkgW = [Math]::Round(($dp / 16384.0) / $dt, 1)
            $res.IaW  = [Math]::Round(($di / 16384.0) / $dt, 1)
        }
    }
    $ct = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($script:EcBase200, 0, 0)
    $f1h = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($script:EcBase200, 0, 0x98)
    $f1l = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($script:EcBase200, 0, 0x99)
    $f2h = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($script:EcBase200, 0, 0xF8)
    $f2l = [ThunderCpuHw]::GetHwPhysicalAddressByOffset($script:EcBase200, 0, 0xF9)
    if ($ct -ge 0 -and $f1h -ge 0) {
        $res.CpuTemp = $ct
        $res.Fan1RPM = ($f1h -shl 8) -bor $f1l
        $res.Fan2RPM = ($f2h -shl 8) -bor $f2l
    }
    return [pscustomobject]$res
}

function Show-Status {
    $activeGuid = Get-ActiveSchemeGuid
    $schemeLine = (& powercfg /getactivescheme) -join ''
    $eff = [Guid]::Empty
    [ThunderCpuHw]::PowerGetEffectiveOverlayScheme([ref]$eff) | Out-Null
    $ovText = if ($eff -eq [Guid]::Empty) { '无 (独立控制已生效)' } else { "$eff (Overlay 生效中，会覆盖频率/EPP)" }

    $pFreq = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting PROCFREQMAX1
    $eFreq = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting PROCFREQMAX
    $pEpp  = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting PERFEPP1
    $eEpp  = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting PERFEPP
    $pMin  = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting PROCTHROTTLEMIN1
    $cpP   = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting CPMINCORES1
    $hCont = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting HETEROCONTAINMENTPOLICY
    $sPol  = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting SCHEDPOLICY
    $ssPol = Get-PowerSettingAcDc -SchemeGuid $activeGuid -SubGroup SUB_PROCESSOR -Setting SHORTSCHEDPOLICY
    $pl    = Read-MchPL
    $live  = Read-LivePowerAndEc

    $c = Get-Counter '\Processor Information(0,0)\Actual Frequency','\Processor Information(0,2)\Actual Frequency' -ErrorAction SilentlyContinue
    $p0Now = if ($c) { [Math]::Round($c.CounterSamples[0].CookedValue, 0) } else { '-' }
    $e2Now = if ($c) { [Math]::Round($c.CounterSamples[1].CookedValue, 0) } else { '-' }

    $state = Load-State
    $profTag = if ($state -and $state.active_profile -and $activeGuid -eq $state.custom_scheme_guid) { $state.active_profile } else { '原厂/自定义' }

    Write-Host "`n=== 雷神 aibook 15 CPU 性能与能效实时状态 ===" -ForegroundColor Cyan
    Write-Host ("  当前预设   : {0}" -f $profTag)
    Write-Host ("  电源方案   : {0}" -f $schemeLine.Trim())
    Write-Host ("  电源Overlay: {0}" -f $ovText)
    Write-Host ("  频率上限   : P核 AC={0} / DC={1} MHz | E/LP-E核 AC={2} / DC={3} MHz (0=不限)" -f $pFreq.AC, $pFreq.DC, $eFreq.AC, $eFreq.DC)
    Write-Host ("  调度与EPP  : EPP(P) AC={0}%/DC={1}% (E DC={2}%) | 最小唤醒 AC={3}%/DC={4}% | LP-E遏制 AC={5}/DC={6} | 长/短线程 AC={7}/{8}, DC={9}/{10}" -f `
        $pEpp.AC, $pEpp.DC, $eEpp.DC, $cpP.AC, $cpP.DC, $hCont.AC, $hCont.DC, $sPol.AC, $ssPol.AC, $sPol.DC, $ssPol.DC)
    if ($pl) {
        Write-Host ("  硬件功耗墙 : PL1={0:F1} W (en={1}) | PL2={2:F1} W (en={3}) | LOCK={4}" -f $pl.PL1W, $pl.PL1En, $pl.PL2W, $pl.PL2En, $(if($pl.Locked){1}else{0}))
    } else {
        Write-Host "  硬件功耗墙 : 未读取（BOEKernelService 驱动未启动）" -ForegroundColor Yellow
    }
    if ($null -ne $live.PkgW) {
        Write-Host ("  实时遥测   : 封装功耗={0:F1} W (核心={1:F1} W) | P0={2} MHz / E2={3} MHz | CPU={4}°C | 风扇={5}/{6} RPM" -f `
            $live.PkgW, $live.IaW, $p0Now, $e2Now, $live.CpuTemp, $live.Fan1RPM, $live.Fan2RPM)
    } else {
        Write-Host ("  实时频率   : P0={0} MHz / E2={1} MHz" -f $p0Now, $e2Now)
    }
}

function Apply-CpuProfile {
    param([string]$ProfileName, [switch]$Quiet)
    $cfg = Load-Profiles
    $p = $cfg.profiles.$ProfileName
    if (-not $p) {
        $avail = ($cfg.profiles.PSObject.Properties.Name) -join ', '
        throw "找不到预设 '$ProfileName'，可选：$avail"
    }

    $state = Load-State
    $origPl1 = 70; $origPl2 = 80
    if ($state -and $state.factory_pl1_w -and $state.factory_pl2_w) {
        $origPl1 = [int]$state.factory_pl1_w
        $origPl2 = [int]$state.factory_pl2_w
    } else {
        $curPl = Read-MchPL
        if ($curPl) {
            $origPl1 = [int][Math]::Round($curPl.PL1W)
            $origPl2 = [int][Math]::Round($curPl.PL2W)
        }
    }

    $guid = Ensure-CustomScheme

    # 配置无 Overlay 独立电源方案（先恢复与“平衡”一致的降频/异构调度基座，避免高性能基座让轻载卡满频！）
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMIN  5   | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMIN1 5   | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMIN2 5   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMIN  5   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMIN1 5   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMIN2 5   | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMAX  100 | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMAX1 100 | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMAX2 100 | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMAX  100 | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMAX1 100 | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCTHROTTLEMAX2 100 | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFBOOSTMODE    2   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFBOOSTMODE    2   | Out-Null

    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCFREQMAX1 ([int]$p.p_max_mhz_ac) | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCFREQMAX2 ([int]$p.p_max_mhz_ac) | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PROCFREQMAX  ([int]$p.e_max_mhz_ac) | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCFREQMAX1 ([int]$p.p_max_mhz_dc) | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCFREQMAX2 ([int]$p.p_max_mhz_dc) | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PROCFREQMAX  ([int]$p.e_max_mhz_dc) | Out-Null

    $eppPDc = if ($null -ne $p.epp_p_dc) { [int]$p.epp_p_dc } else { [int]$p.epp_dc }
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFEPP  ([int]$p.epp_ac) | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFEPP1 ([int]$p.epp_ac) | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFEPP2 ([int]$p.epp_ac) | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFEPP  ([int]$p.epp_dc) | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFEPP1 $eppPDc          | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFEPP2 $eppPDc          | Out-Null

    # 动态升降频与异构响应三档策略：aggressive_ramp(极限跑分) / snappy_boost(插电大核优先快响应) / 默认温和平衡
    $agg = ($p.aggressive_ramp -eq $true)
    $snappy = ($p.snappy_boost -eq $true)
    if ($agg) {
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFINCTHRESHOLD        30  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFDECTHRESHOLD        10  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFINCPOL              2   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFDECPOL              1   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFBOOSTPOL            100 | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFCHECK               15  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR CPOVERUTIL              60  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR SOFTPARKLATENCY         10  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETEROINCREASETHRESHOLD 254 | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETERODECREASETHRESHOLD 254 | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETERODECREASETIME      3   | Out-Null
    } elseif ($snappy) {
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFINCTHRESHOLD        45  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFDECTHRESHOLD        18  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFINCPOL              0   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFDECPOL              0   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFBOOSTPOL            85  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFCHECK               15  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR CPOVERUTIL              75  | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR SOFTPARKLATENCY         100 | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETEROINCREASETHRESHOLD 0   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETERODECREASETHRESHOLD 2   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETERODECREASETIME      1   | Out-Null
    } else {
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFINCTHRESHOLD        60   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFDECTHRESHOLD        20   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFINCPOL              0    | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFDECPOL              0    | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFBOOSTPOL            60   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR PERFCHECK               30   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR CPOVERUTIL              85   | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR SOFTPARKLATENCY         1000 | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETEROINCREASETHRESHOLD 0    | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETERODECREASETHRESHOLD 2    | Out-Null
        & powercfg /setacvalueindex $guid SUB_PROCESSOR HETERODECREASETIME      1    | Out-Null
    }

    # 核心停放、LP-E 遏制区域与异构线程调度策略
    $cpEAc    = if ($null -ne $p.cp_min_cores_e_ac) { [int]$p.cp_min_cores_e_ac } elseif ($null -ne $p.cp_min_cores_ac) { [int]$p.cp_min_cores_ac } else { 15 }
    $cpPAc    = if ($null -ne $p.cp_min_cores_p_ac) { [int]$p.cp_min_cores_p_ac } elseif ($null -ne $p.cp_min_cores_ac) { [int]$p.cp_min_cores_ac } else { 0 }
    $cpMaxEAc = if ($null -ne $p.cp_max_cores_e_ac) { [int]$p.cp_max_cores_e_ac } else { 100 }
    $cpDc     = if ($null -ne $p.cp_min_cores_dc) { [int]$p.cp_min_cores_dc } else { 5 }
    $hcAc     = if ($null -ne $p.hetero_containment_ac) { [int]$p.hetero_containment_ac } else { 1 }
    $hcDc     = if ($null -ne $p.hetero_containment_dc) { [int]$p.hetero_containment_dc } else { 1 }
    $spAc     = if ($null -ne $p.sched_policy_ac) { [int]$p.sched_policy_ac } else { 5 }
    $sspAc    = if ($null -ne $p.short_sched_policy_ac) { [int]$p.short_sched_policy_ac } else { 5 }

    & powercfg /setacvalueindex $guid SUB_PROCESSOR CPMINCORES  $cpEAc    | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR CPMINCORES1 $cpPAc    | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR CPMAXCORES  $cpMaxEAc | Out-Null   # 80%=停放2颗LP-E仅保留8颗Intel 4 E核; 100%=全开
    & powercfg /setacvalueindex $guid SUB_PROCESSOR CPMAXCORES1 100       | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPMINCORES  0      | Out-Null   # 空闲允许全部 E 核停放省电
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPMINCORES1 0      | Out-Null   # 空闲允许 6 颗 P 核 100% 断电停放(0W)
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPMAXCORES  100    | Out-Null   # 开放 2x LP-E + 8x E-core 完整阶梯
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPMAXCORES1 100    | Out-Null   # 开放 P 核按需唤醒，用于甜点频段快算快睡(H-EARtH)
    & powercfg /setacvalueindex $guid SUB_PROCESSOR HETEROCONTAINMENTPOLICY $hcAc | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR HETEROCONTAINMENTPOLICY $hcDc | Out-Null   # 离电开启 LP-E 低功耗岛(1)，极轻载让 Compute Tile 休眠
    & powercfg /setacvalueindex $guid SUB_PROCESSOR SCHEDPOLICY      $spAc  | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR SHORTSCHEDPOLICY $sspAc | Out-Null

    # 离电 (DC) H-EARtH 三阶最佳能耗模式：
    #   极轻载/待机 -> 2x LP-E 遏制岛 (Compute Tile 断电休眠)
    #   并行中载    -> 8x Intel 4 E 核 (<=2.5 GHz 甜点电压区)
    #   突发单核/AVX -> 甜点 P 核 (<=3.3 GHz 快算快睡，缩短整机底座耗电时间后立刻回落0%停放)
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR SCHEDPOLICY             5    | Out-Null   # Intel Thread Director 硬件自动分工 (Class 0-3)
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR SHORTSCHEDPOLICY        5    | Out-Null   # 短线程同样由硬件自动分级：极轻留 LP-E，真突发秒放行甜点 P 核
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR HETEROPOLICY            4    | Out-Null   # 启用硬件 Thread Director 节能策略
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFINCTHRESHOLD        70   | Out-Null   # 兼顾快算快睡与防误拉频
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFDECTHRESHOLD        25   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFINCPOL              0    | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFDECPOL              0    | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFBOOSTPOL            60   | Out-Null   # 允许甜点 P 核顺利跑到 3.3G 而不是卡在低频拖延
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR PERFCHECK               30   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPINCREASETIME          2    | Out-Null   # 需要大核时 2 周期即唤醒，算完 1 周期立刻停放
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPDECREASETIME          1    | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPCONCURRENCY           80   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPOVERUTIL              80   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR CPHEADROOM              40   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR SOFTPARKLATENCY         50   | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR MODULEUNPARKPOLICY      2    | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR HETEROINCREASETHRESHOLD 0    | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR HETERODECREASETHRESHOLD 2    | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR HETERODECREASETIME      1    | Out-Null
    & powercfg /setacvalueindex $guid SUB_PROCESSOR SYSCOOLPOL              1    | Out-Null   # 主动散热优先
    & powercfg /setdcvalueindex $guid SUB_PROCESSOR SYSCOOLPOL              1    | Out-Null   # 离电同样配合微风主动排热压温
    & powercfg /setdcvalueindex $guid 44f3beca-a7c0-460e-9df2-bb8b99e0cba6 3619c3f2-afb2-4afc-b0e9-e7fef372de36 0 2>$null | Out-Null # Intel核显最大续航
    & powercfg /setdcvalueindex $guid 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 2 2>$null | Out-Null # Wi-Fi中等节能
    & powercfg /setdcvalueindex $guid 02f815b5-a5cf-4c84-bf20-649d1f75d3d8 4c793e7d-a264-42e1-87d3-7a0d2f523ccd 0 2>$null | Out-Null # JS计时器最大节能

    # === 全平台隐藏硬件节能项补齐（修复高性能基座遗留的 NVMe/ASPM/RTD3/USB/视频/S0ix/省电模式漏点）===
    # 1. 双 NVMe SSD 深度休眠 (PS4) + CPU 深度封装休眠 (PC8/PC10) 解锁
    & powercfg /setacvalueindex $guid SUB_DISK d639518a-e56d-4345-8af2-b9f32fb26109 100  2>$null | Out-Null # Primary NVMe Idle Timeout (100ms)
    & powercfg /setdcvalueindex $guid SUB_DISK d639518a-e56d-4345-8af2-b9f32fb26109 50   2>$null | Out-Null # Primary NVMe Idle Timeout DC (50ms)
    & powercfg /setacvalueindex $guid SUB_DISK d3d55efd-c1ff-424e-9dc3-441be7833010 1000 2>$null | Out-Null # Secondary NVMe Idle Timeout (1000ms)
    & powercfg /setdcvalueindex $guid SUB_DISK d3d55efd-c1ff-424e-9dc3-441be7833010 500  2>$null | Out-Null # Secondary NVMe Idle Timeout DC (500ms)
    & powercfg /setacvalueindex $guid SUB_DISK fc95af4d-40e7-4b6d-835a-56d131dbc80e 15   2>$null | Out-Null # Primary NVMe Latency Tolerance AC (15ms)
    & powercfg /setdcvalueindex $guid SUB_DISK fc95af4d-40e7-4b6d-835a-56d131dbc80e 50   2>$null | Out-Null # Primary NVMe Latency Tolerance DC (50ms -> 解锁 PS4!)
    & powercfg /setacvalueindex $guid SUB_DISK dbc9e238-6de9-49e3-92cd-8c2b4946b472 50   2>$null | Out-Null # Secondary NVMe Latency Tolerance AC (50ms -> 解决副盘 0ms 永不休眠!)
    & powercfg /setdcvalueindex $guid SUB_DISK dbc9e238-6de9-49e3-92cd-8c2b4946b472 100  2>$null | Out-Null # Secondary NVMe Latency Tolerance DC (100ms -> 副盘进 PS4 + 解锁 PC8/PC10!)
    & powercfg /setacvalueindex $guid SUB_DISK 0b2d69d7-a2a1-449c-9680-f91c70521c60 1    2>$null | Out-Null # AHCI HIPM/DIPM
    & powercfg /setdcvalueindex $guid SUB_DISK 0b2d69d7-a2a1-449c-9680-f91c70521c60 1    2>$null | Out-Null
    & powercfg /setacvalueindex $guid SUB_DISK dab60367-53fe-4fbc-825e-521d069d2456 100  2>$null | Out-Null # AHCI Adaptive
    & powercfg /setdcvalueindex $guid SUB_DISK dab60367-53fe-4fbc-825e-521d069d2456 100  2>$null | Out-Null

    # 2. PCIe 链路状态电源管理 (ASPM)：插电中等节能降机身待机温度，离电最大节能
    & powercfg /setacvalueindex $guid SUB_PCIEXPRESS ASPM 1 2>$null | Out-Null
    & powercfg /setdcvalueindex $guid SUB_PCIEXPRESS ASPM 2 2>$null | Out-Null

    # 3. 设备空闲策略 (RTD3) + USB 中断合并 + 视频播放节能优先
    & powercfg /setacvalueindex $guid SUB_NONE 4faab71a-92e5-4726-b531-224559672d19 0 2>$null | Out-Null # DEVICEIDLE AC=性能
    & powercfg /setdcvalueindex $guid SUB_NONE 4faab71a-92e5-4726-b531-224559672d19 1 2>$null | Out-Null # DEVICEIDLE DC=节能(RTD3/D3cold)
    & powercfg /setacvalueindex $guid 2a737441-1930-4402-8d77-b2bebba308a3 498c044a-201b-4631-a522-5c744ed4e678 1 2>$null | Out-Null
    & powercfg /setdcvalueindex $guid 2a737441-1930-4402-8d77-b2bebba308a3 498c044a-201b-4631-a522-5c744ed4e678 0 2>$null | Out-Null # USB IOC=0 合并中断
    & powercfg /setacvalueindex $guid 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-10d5-4653-9214-273f204e2392 1 2>$null | Out-Null # USB 选择性暂停
    & powercfg /setdcvalueindex $guid 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-10d5-4653-9214-273f204e2392 1 2>$null | Out-Null
    & powercfg /setacvalueindex $guid 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4 0 2>$null | Out-Null # 播放视频 AC=质量
    & powercfg /setdcvalueindex $guid 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4 2 2>$null | Out-Null # 播放视频 DC=优化节能
    & powercfg /setdcvalueindex $guid 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 03680956-93bc-4294-bba6-4e0f09bb717f 0 2>$null | Out-Null # 共享媒体允许睡眠
    & powercfg /setdcvalueindex $guid 8619b916-e502-4484-9b86-0005d6f29642 82011705-fb95-4d46-8d35-4042b1d20def 1 2>$null | Out-Null # 用户状态预测=平衡

    # 4. 现代待机 (S0ix) 离电断网防偷跑（合盖不发烫、不过夜狂掉电）
    & powercfg /setacvalueindex $guid SUB_NONE f15576e8-98b7-4186-b944-eafa664402d9 1 2>$null | Out-Null # AC 保持待机连网
    & powercfg /setdcvalueindex $guid SUB_NONE f15576e8-98b7-4186-b944-eafa664402d9 0 2>$null | Out-Null # DC 待机彻底断网

    # 5. Windows 11 离电自动「无变暗」节能模式（一拔电 100% 立即触发，不降低屏幕亮度！）
    & powercfg /setacvalueindex $guid de830923-a562-41af-a086-e3a2c6bad2da 13d09884-f74e-474a-a852-b6bde8ad03a8 100 2>$null | Out-Null # ESBRIGHTNESS=100% 不自动调暗
    & powercfg /setdcvalueindex $guid de830923-a562-41af-a086-e3a2c6bad2da 13d09884-f74e-474a-a852-b6bde8ad03a8 100 2>$null | Out-Null
    & powercfg /setdcvalueindex $guid de830923-a562-41af-a086-e3a2c6bad2da 5c5bb349-ad29-4ee2-9d0b-2b25270f7a81 1   2>$null | Out-Null # ESPOLICY=1 主动节能
    & powercfg /setdcvalueindex $guid de830923-a562-41af-a086-e3a2c6bad2da e69653ca-cf7f-4f05-aa73-cb833fa90ad4 100 2>$null | Out-Null # ESBATTTHRESHOLD=100% 一拔电即触发

    & powercfg /setactive $guid | Out-Null

    $plResult = $null
    if (-not $SkipPL) {
        $targetPl1 = if ($UseDcPL -and $null -ne $p.pl1_w_dc) { [int]$p.pl1_w_dc } elseif ($UseDcPL) { 18 } else { [int]$p.pl1_w }
        $targetPl2 = if ($UseDcPL -and $null -ne $p.pl2_w_dc) { [int]$p.pl2_w_dc } elseif ($UseDcPL) { 28 } else { [int]$p.pl2_w }
        $plResult = Write-MchPL -PL1W $targetPl1 -PL2W $targetPl2
        if (-not $plResult -and -not $Quiet) {
            Write-Host "提示：BOEKernelService 驱动未运行，已应用电源方案频率上限与 EPP，跳过 MCHBAR 功耗墙写入。" -ForegroundColor Yellow
        }
    }

    Save-State @{
        custom_scheme_guid = $guid
        active_profile     = $ProfileName
        factory_pl1_w      = $origPl1
        factory_pl2_w      = $origPl2
        applied_at         = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
    }

    if (-not $Quiet) {
        $plStr = if ($plResult) { "PL1=$($plResult.PL1W)W / PL2=$($plResult.PL2W)W (回读校验通过)" } else { "未修改" }
        Write-Host ("[已生效] 预设={0} ({1}) | P核<={2}MHz, E核<={3}MHz, EPP={4}% | 功耗墙={5}" -f `
            $ProfileName, $p.label, $p.p_max_mhz_ac, $p.e_max_mhz_ac, $p.epp_ac, $plStr) -ForegroundColor Green
    }
}

function Restore-Factory {
    param([switch]$DeleteCustomScheme)
    $state = Load-State
    & powercfg /setactive $script:BalancedGuid | Out-Null

    $pl1 = if ($state -and $state.factory_pl1_w) { [int]$state.factory_pl1_w } else { 70 }
    $pl2 = if ($state -and $state.factory_pl2_w) { [int]$state.factory_pl2_w } else { 80 }
    $plRestored = $null
    try { $plRestored = Write-MchPL -PL1W $pl1 -PL2W $pl2 } catch {}

    if ($DeleteCustomScheme) {
        $custom = Find-CustomSchemeGuid
        if ($custom) {
            & powercfg /delete $custom 2>$null | Out-Null
            Write-Host "[已卸载] 已删除独立电源方案 $custom" -ForegroundColor Yellow
        }
        if (Test-Path -LiteralPath $StatePath) { Remove-Item -LiteralPath $StatePath -Force }
    } elseif ($state) {
        Save-State @{
            custom_scheme_guid = $state.custom_scheme_guid
            active_profile     = 'stock'
            factory_pl1_w      = $pl1
            factory_pl2_w      = $pl2
            applied_at         = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
        }
    }

    $plMsg = if ($plRestored) { "PL1=$($plRestored.PL1W)W / PL2=$($plRestored.PL2W)W" } else { "驱动未运行，跳过 MCHBAR" }
    Write-Host "[已还原] 已切回原厂“平衡”电源方案 ($($script:BalancedGuid)) | 功耗墙：$plMsg" -ForegroundColor Green
}

switch ($Action) {
    'ListProfiles' {
        $cfg = Load-Profiles
        Write-Host "`n=== 可用 CPU 能效优化预设 ($ProfilePath) ===" -ForegroundColor Cyan
        foreach ($prop in $cfg.profiles.PSObject.Properties) {
            $k = $prop.Name; $v = $prop.Value
            Write-Host ("  - {0,-18} | {1}" -f $k, $v.label) -ForegroundColor Yellow
            Write-Host ("    P核上限: AC {0} / DC {1} MHz | E核上限: AC {2} / DC {3} MHz | EPP: AC {4}% / DC {5}% | PL1/PL2: {6}W / {7}W" -f `
                $v.p_max_mhz_ac, $v.p_max_mhz_dc, $v.e_max_mhz_ac, $v.e_max_mhz_dc, $v.epp_ac, $v.epp_dc, $v.pl1_w, $v.pl2_w)
            Write-Host ("    说明: {0}" -f $v.description)
        }
    }
    'Status' {
        Show-Status
    }
    'Apply' {
        Apply-CpuProfile -ProfileName $Profile
        Show-Status
    }
    'Watch' {
        $cfg = Load-Profiles
        $p = $cfg.profiles.$Profile
        if (-not $p) { throw "找不到预设 '$Profile'" }
        Apply-CpuProfile -ProfileName $Profile
        Write-Host ("进入 CPU 能效守护模式：预设={0}，检测间隔={1}s（睡眠唤醒或切换控制中心模式后自动补刷 PL1/PL2；按 Ctrl+C 退出）" -f $Profile, $IntervalSec) -ForegroundColor Cyan
        try {
            while ($true) {
                Start-Sleep -Seconds $IntervalSec
                if (-not $SkipPL) {
                    $cur = Read-MchPL
                    if ($cur -and (-not $cur.Locked)) {
                        if ([Math]::Abs($cur.PL1W - [int]$p.pl1_w) -gt 0.5 -or [Math]::Abs($cur.PL2W - [int]$p.pl2_w) -gt 0.5) {
                            $rb = Write-MchPL -PL1W ([int]$p.pl1_w) -PL2W ([int]$p.pl2_w)
                            Write-Host ("[{0}] 检测到功耗墙被重置 ({1}/{2}W)，已自动补刷为 {3}/{4}W" -f `
                                (Get-Date -Format 'HH:mm:ss'), $cur.PL1W, $cur.PL2W, $rb.PL1W, $rb.PL2W) -ForegroundColor Yellow
                        }
                    }
                }
            }
        } finally {
            if ($RestoreOnExit) {
                Restore-Factory
            }
        }
    }
    'Restore' {
        Restore-Factory
        Show-Status
    }
    'Uninstall' {
        Restore-Factory -DeleteCustomScheme
        Show-Status
    }
}
