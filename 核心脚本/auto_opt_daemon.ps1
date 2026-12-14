<#
.SYNOPSIS
    雷神 aibook 15 全自动后台静默优化引擎 (AC 插电安静+秒BOOST <-> DC 离电极致省电 + 临时 MaxPerf 支持)
.DESCRIPTION
    由 Windows 计划任务 Thunderobot_AutoOpt_Daemon 以最高管理员权限开机无窗口常驻，每 5 秒纯内存检测供电状态：
      【插电 AC 默认模式】
        1. 屏幕刷新率自动恢复当前屏幕最高原生刷新率（外接4K=144 Hz / 内置2.8K=120 Hz）；
        2. EC 自动切至 Geek 满血功耗底座 + smart_quiet 积极压温防拉风箱曲线（仅≤52°C冷机停转、平时微风常排、75°C->3000转、84°C->4000转、94°C满排5300转）；
        3. CPU 自动启用 smart_perf（取消单核限频直冲 4.8G / 短突发优先大核 / EPP=28% / 放开功耗墙 PL1=75W PL2=90W / 双NVMe+ASPM温和节能），平时低温静音、重载满血释放；
        4. 前台全 22 核开放；全部轻量常驻后台托管至 LP-E 核 (0x300000) 并恢复常规功耗调度。
      【插电临时 MaxPerf 模式（通过 管理与还原.bat 开启，拔电或切回自动后解除）】
        - 自动保持 cool_performance 强冷曲线 + ac_max_perf (78W/90W) + 94°C 自动瞬时 5571 RPM 满转，不被守护覆盖。
      【离电 DC H-EARtH 三阶最佳能耗模式】
        1. 屏幕刷新率保持丝滑 120 Hz（兼容内置 2.8K 120Hz 与外接高刷屏，不再降 60 Hz）；
        2. EC 自动切至 Quiet + ultra_silent 微风清凉曲线（仅≤52°C/机身≤34°C冰凉停转，日常温热即1800-2400 RPM微风排热告别机身积热）；
        3. CPU 启用 H-EARtH 三阶调度 + 全平台深层节能：LP-E 低功耗岛 (Containment=1) + 8×E 核 (≤2.5 GHz) + 甜点 P 核 (≤3.3 GHz) + 18/28W + 双 NVMe PS4 深度休眠 + RTD3 + USB 聚合 + 视频节能 + S0ix 睡眠断网 + 一拔电即触发无变暗 Windows 11 节能模式；
        4. 轻量高频后台锁在 LP-E (0x300000) 并自动加装内核级 EcoQoS（效率模式）+ 忽略 1ms 时钟唤醒，前台保持全 22 核开放交由 Intel Thread Director 最优分工。
#>
[CmdletBinding()]
param(
    [string]$AcFanProfile = 'smart_quiet',
    [string]$DcFanProfile = 'ultra_silent',
    [string]$CpuProfile   = 'smart_perf',
    [int]$AcRefreshHz     = 144,
    [int]$DcRefreshHz     = 120,
    [int]$IntervalSec     = 5,
    [switch]$RunOnce
)

$ErrorActionPreference = 'Continue'
$script:RootDir    = $PSScriptRoot
$script:LogPath    = Join-Path $script:RootDir 'auto_daemon.log'
$script:StateFile  = Join-Path $script:RootDir 'daemon_state.json'
$script:ModeFlag   = Join-Path $script:RootDir 'override_mode.txt'
$script:AcModeFile = Join-Path $script:RootDir 'ac_mode.txt'
$script:FanScript  = Join-Path $script:RootDir '雷神风扇曲线控制_v2.ps1'
$script:CpuScript  = Join-Path $script:RootDir '雷神CPU能效优化.ps1'
$script:LpeConfig  = Join-Path $script:RootDir 'lpe_offload.json'
$script:FanConfig  = Join-Path $script:RootDir 'fan_profiles.json'

$script:MaskLpe     = [IntPtr]0x300000   # CPU 20, 21 (2x LP-E on SoC Tile)
$script:MaskEOnly   = [IntPtr]0x0003FC   # CPU 2..9   (8x Intel 4 E-cores on Compute Tile)
$script:MaskCompute = [IntPtr]0x0FFFFF   # CPU 0..19  (6P+8E Compute Tile ONLY, 0% LP-E)
$script:MaskAll     = [IntPtr]0x3FFFFF   # CPU 0..21  (All 22 threads)

$script:ProtectedNames = @(
    'System','Idle','Registry','smss','csrss','wininit','services','lsass',
    'winlogon','dwm','audiodg','svchost','MsMpEng','MpDefenderCoreService',
    'SecurityHealthService','LsaIso','Memory Compression','NisSrv'
)

function Write-DaemonLog {
    param([string]$Msg)
    $line = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Msg
    try {
        if ((Test-Path -LiteralPath $script:LogPath) -and ((Get-Item -LiteralPath $script:LogPath).Length -gt 153600)) {
            $tail = Get-Content -LiteralPath $script:LogPath -Tail 200 -Encoding utf8
            [IO.File]::WriteAllLines($script:LogPath, $tail, [Text.UTF8Encoding]::new($false))
        }
        [IO.File]::AppendAllText($script:LogPath, $line + "`r`n", [Text.UTF8Encoding]::new($false))
    } catch {}
}

if (-not ('AutoOptNative3' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class AutoOptNative3 {
    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    struct TOKEN_PRIVILEGES {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_POWER_THROTTLING_STATE {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODEW {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("kernel32.dll")]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessInformation(IntPtr hProcess, int ProcessInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE ProcessInformation, uint ProcessInformationSize);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool LookupPrivilegeValue(string lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, bool DisableAllPrivileges,
        ref TOKEN_PRIVILEGES NewState, uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettingsW(string deviceName, int modeNum, ref DEVMODEW devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsExW(string deviceName, ref DEVMODEW devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    const string DLL = @"C:\Program Files\Thunderobot\Thunderobot_Control_Centre\BOEKernelDriver\hwinterface.dll";
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetHwPhysicalAddressByOffset(ulong lowpart, ulong highpart, byte offset);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SetHwPhysicalAddressByOffset(byte value, ulong lowpart, ulong highpart, byte offset);

    public static bool IsOnAc() {
        SYSTEM_POWER_STATUS s;
        if (GetSystemPowerStatus(out s)) return s.ACLineStatus == 1;
        return true;
    }

    public static int GetBatteryPct() {
        SYSTEM_POWER_STATUS s;
        if (GetSystemPowerStatus(out s)) return s.BatteryLifePercent;
        return -1;
    }

    public static int GetPrimaryRefreshHz() {
        DEVMODEW cur = new DEVMODEW(); cur.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODEW));
        if (EnumDisplaySettingsW(null, -1, ref cur)) return (int)cur.dmDisplayFrequency;
        return -1;
    }

    // 智能刷新率切换：pickHighest=true 取当前屏最高原生刷新率(如4K=144Hz/2.8K=120Hz)；否则优先取 targetHz，找不到则取 <= targetHz 的最高刷新率
    public static string SetSmartRefreshHz(uint targetHz, bool pickHighest) {
        DEVMODEW cur = new DEVMODEW(); cur.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODEW));
        if (!EnumDisplaySettingsW(null, -1, ref cur)) return "enum_fail";

        uint best = 0;
        DEVMODEW cand = new DEVMODEW(); cand.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODEW));
        for (int i = 0; EnumDisplaySettingsW(null, i, ref cand); i++) {
            if (cand.dmPelsWidth == cur.dmPelsWidth &&
                cand.dmPelsHeight == cur.dmPelsHeight &&
                cand.dmBitsPerPel == cur.dmBitsPerPel) {
                uint f = cand.dmDisplayFrequency;
                if (pickHighest) {
                    if (f > best) best = f;
                } else {
                    if (f == targetHz) { best = f; break; }
                    if (f < targetHz && f > best) best = f;
                }
            }
        }
        if (best == 0) return "unsupported(" + targetHz + "Hz)";
        if (cur.dmDisplayFrequency == best) return "unchanged(" + best + "Hz)";

        cur.dmDisplayFrequency = best;
        cur.dmFields = 0x00400000; // DM_DISPLAYFREQUENCY
        int rc = ChangeDisplaySettingsExW(null, ref cur, IntPtr.Zero, 0x00000001, IntPtr.Zero);
        return rc == 0 ? ("ok->" + best + "Hz") : ("err=" + rc);
    }

    // Win11 内核级 EcoQoS (效率模式 0x1) + 忽略高频时钟精度请求 (IGNORE_TIMER_RESOLUTION 0x4)
    public static bool SetProcessEcoQoS(int pid, bool enable) {
        IntPtr h = OpenProcess(0x0200, false, pid); // PROCESS_SET_INFORMATION
        if (h == IntPtr.Zero) return false;
        try {
            uint sz = (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE));
            PROCESS_POWER_THROTTLING_STATE st = new PROCESS_POWER_THROTTLING_STATE {
                Version = 1,
                ControlMask = 0x5, // EXECUTION_SPEED | IGNORE_TIMER_RESOLUTION
                StateMask = enable ? 0x5u : 0x0u
            };
            if (SetProcessInformation(h, 4, ref st, sz)) return true;
            // 回退仅设 EcoQoS (0x1)
            st.ControlMask = 0x1;
            st.StateMask = enable ? 0x1u : 0x0u;
            return SetProcessInformation(h, 4, ref st, sz);
        } finally {
            CloseHandle(h);
        }
    }

    public static bool EnableSeDebugPrivilege() {
        IntPtr hToken;
        if (!OpenProcessToken(GetCurrentProcess(), 0x0028, out hToken)) return false;
        try {
            LUID luid;
            if (!LookupPrivilegeValue(null, "SeDebugPrivilege", out luid)) return false;
            TOKEN_PRIVILEGES tp = new TOKEN_PRIVILEGES {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = 0x00000002
            };
            return AdjustTokenPrivileges(hToken, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        } finally {
            CloseHandle(hToken);
        }
    }
}
'@
}

$script:EcoQosMap = @{}

function Get-OverrideMode {
    if (Test-Path -LiteralPath $script:ModeFlag) {
        try {
            $txt = (Get-Content -LiteralPath $script:ModeFlag -Raw -Encoding utf8).Trim().ToLowerInvariant()
            if ($txt -eq 'maxperf') { return 'maxperf' }
        } catch {}
    }
    return 'auto'
}

function Clear-OverrideMode {
    if (Test-Path -LiteralPath $script:ModeFlag) {
        Remove-Item -LiteralPath $script:ModeFlag -Force -ErrorAction SilentlyContinue
    }
}

function Ensure-BoeDriverRunning {
    try {
        $q = (& sc.exe query BOEKernelService 2>&1) -join ' '
        if ($q -match 'RUNNING') { return $true }
        & sc.exe start BOEKernelService 2>&1 | Out-Null
        Start-Sleep -Milliseconds 1200
        $q2 = (& sc.exe query BOEKernelService 2>&1) -join ' '
        if ($q2 -match 'RUNNING') {
            Write-DaemonLog "已自动启动 BOEKernelService 驱动"
            return $true
        }
    } catch {}
    return $false
}

function Get-OffloadSets {
    $cfg = Get-Content -LiteralPath $script:LpeConfig -Raw -Encoding utf8 | ConvertFrom-Json
    $off = @{}; $deny = @{}
    foreach ($n in $cfg.offload_processes) { $off[$n.ToLowerInvariant()] = $true }
    foreach ($n in $cfg.never_offload) { $deny[$n.ToLowerInvariant()] = $true }
    return @{ Offload = $off; Deny = $deny }
}

function Get-AcModePref {
    if (Test-Path -LiteralPath $script:AcModeFile) {
        try {
            $txt = (Get-Content -LiteralPath $script:AcModeFile -Raw -Encoding utf8).Trim().ToLowerInvariant()
            if ($txt -eq 'stockfan_aggressive') { return 'stockfan_aggressive' }
        } catch {}
    }
    return 'desktop_perf'
}

function Sync-ProcessAffinity {
    param([hashtable]$Sets, [bool]$OnAc, [switch]$NoLpe)
    $movedLpe = 0; $movedCompute = 0; $unlocked = 0; $ecoChanged = 0
    $lpeItems = @()
    $computeOnlyCount = 0
    $wantEco = (-not $OnAc)
    $seenPids = @{}

    foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {
        $seenPids[$p.Id] = $true
        $nm = $p.Name.ToLowerInvariant()
        $isLpeBg = $Sets.Offload.ContainsKey($nm) -and (-not $Sets.Deny.ContainsKey($nm))
        if ((-not $isLpeBg) -and ($p.Name -in $script:ProtectedNames)) { continue }

        try {
            $cur = $p.ProcessorAffinity.ToInt64()
            if ($OnAc -and $NoLpe) {
                # 插电模式2（激进调度+原厂风扇+LP-E零负载）：全进程锁在 6P+8E 算力芯片 (0x0FFFFF)，彻底清空 LP-E
                if ($cur -ne $script:MaskCompute.ToInt64()) {
                    $p.ProcessorAffinity = $script:MaskCompute
                    $movedCompute++
                }
                $computeOnlyCount++
                if ($script:EcoQosMap.ContainsKey($p.Id) -and $script:EcoQosMap[$p.Id]) {
                    [void][AutoOptNative3]::SetProcessEcoQoS($p.Id, $false)
                    $script:EcoQosMap.Remove($p.Id)
                    $ecoChanged++
                }
            } elseif ($isLpeBg) {
                if ($cur -ne $script:MaskLpe.ToInt64()) {
                    $p.ProcessorAffinity = $script:MaskLpe
                    $movedLpe++
                }
                # 离电时自动给 LP-E 后台加装 Win11 EcoQoS + 忽略 1ms 时钟唤醒；插电自动恢复
                if ((-not $script:EcoQosMap.ContainsKey($p.Id)) -or ($script:EcoQosMap[$p.Id] -ne $wantEco)) {
                    if ([AutoOptNative3]::SetProcessEcoQoS($p.Id, $wantEco)) {
                        $script:EcoQosMap[$p.Id] = $wantEco
                        $ecoChanged++
                    }
                }
                $cpuVal = 0.0; try { if ($null -ne $p.CPU) { $cpuVal = [Math]::Round([double]$p.CPU, 1) } } catch {}
                $lpeItems += [pscustomobject]@{
                    Name = $p.Name
                    Pid  = $p.Id
                    CpuS = $cpuVal
                    MB   = [Math]::Round($p.WorkingSet64 / 1MB, 0)
                    Eco  = $wantEco
                }
            } else {
                # 插电模式1 & 离电 H-EARtH：前台进程恢复全 22 核开放给 Thread Director 自由调度
                if ($cur -eq $script:MaskEOnly.ToInt64() -or $cur -eq $script:MaskLpe.ToInt64() -or $cur -eq $script:MaskCompute.ToInt64()) {
                    $p.ProcessorAffinity = $script:MaskAll
                    $unlocked++
                }
                if ($script:EcoQosMap.ContainsKey($p.Id) -and $script:EcoQosMap[$p.Id]) {
                    [void][AutoOptNative3]::SetProcessEcoQoS($p.Id, $false)
                    $script:EcoQosMap.Remove($p.Id)
                }
            }
        } catch {}
    }

    # 清理已退出进程的 EcoQoS 跟踪表
    foreach ($oldPid in @($script:EcoQosMap.Keys)) {
        if (-not $seenPids.ContainsKey($oldPid)) { $script:EcoQosMap.Remove($oldPid) }
    }

    return @{
        MovedLpe     = $movedLpe
        MovedCompute = $movedCompute
        Unlocked     = $unlocked
        EcoChanged   = $ecoChanged
        LpeList      = ($lpeItems | Sort-Object CpuS -Descending)
        EOnlyCount   = $computeOnlyCount
    }
}

function Export-DaemonState {
    param([bool]$OnAc, [string]$ModeTag, [string]$FanProf, [string]$CpuProf, [hashtable]$SyncResult)
    try {
        $obj = [ordered]@{
            updated_at     = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
            daemon_pid     = $PID
            power_state    = $(if ($OnAc) { 'AC' } else { 'DC' })
            mode           = $ModeTag
            ac_pref        = (Get-AcModePref)
            refresh_hz     = [AutoOptNative3]::GetPrimaryRefreshHz()
            battery_pct    = [AutoOptNative3]::GetBatteryPct()
            fan_profile    = $FanProf
            cpu_profile    = $CpuProf
            e_only_count   = [int]$SyncResult.EOnlyCount
            lpe_count      = @($SyncResult.LpeList).Count
            lpe_processes  = @($SyncResult.LpeList)
        }
        $json = $obj | ConvertTo-Json -Depth 5
        [IO.File]::WriteAllText($script:StateFile, $json, [Text.UTF8Encoding]::new($false))
    } catch {}
}

function Apply-AcMode {
    param([hashtable]$Sets, [string]$AcPref = 'desktop_perf', [string]$Override = 'auto')
    $isMax      = ($Override -eq 'maxperf')
    $isStockAgg = (-not $isMax) -and ($AcPref -eq 'stockfan_aggressive')

    $wantFan = if ($isMax) { 'cool_performance' } elseif ($isStockAgg) { 'stock_perf' } else { $AcFanProfile }
    $wantCpu = if ($isMax) { 'ac_max_perf' } elseif ($isStockAgg) { 'ac_aggressive_nolpe' } else { $CpuProfile }
    $modeTag = if ($isMax) { 'AC_MaxPerf' } elseif ($isStockAgg) { 'AC_StockFan_QuietBurst' } else { 'AC_DesktopPerf' }

    $drvOk = Ensure-BoeDriverRunning
    try {
        if ($drvOk) {
            if ($isStockAgg) {
                # 原厂安静风扇模式：强制重载 EC ROM 原厂 Performance 风扇曲线(1800起转/3600-4000封顶)，绝不覆盖自定义表
                & $script:FanScript -Action SetMode -Mode Performance -ForceReload | Out-Null
            } else {
                & $script:FanScript -Action Apply -Profile $wantFan | Out-Null
            }
        }
    } catch { Write-DaemonLog "应用插电风扇策略失败: $($_.Exception.Message)" }
    try {
        & $script:CpuScript -Action Apply -Profile $wantCpu | Out-Null
    } catch { Write-DaemonLog "应用插电 CPU 方案失败: $($_.Exception.Message)" }

    Start-Sleep -Milliseconds 600
    $hzRes = [AutoOptNative3]::SetSmartRefreshHz([uint32]$AcRefreshHz, $true)
    $r = Sync-ProcessAffinity -Sets $Sets -OnAc $true -NoLpe:$isStockAgg
    Export-DaemonState -OnAc $true -ModeTag $modeTag -FanProf $wantFan -CpuProf $wantCpu -SyncResult $r
    if ($isStockAgg) {
        Write-DaemonLog ("已切换 [{0}] | 刷新率={1} | 风扇=原厂Performance(ROM不覆盖,安静) | CPU={2}(空闲P核0%休眠) | 全进程锁6P+8E={3}个(LP-E零负载)" -f $modeTag, $hzRes, $wantCpu, $r.EOnlyCount)
    } else {
        Write-DaemonLog ("已切换 [{0}] | 刷新率={1} | 风扇={2} | CPU={3} | 前台解锁={4} | 后台驻LP-E={5}个(EcoQoS已还原)" -f $modeTag, $hzRes, $wantFan, $wantCpu, $r.Unlocked, @($r.LpeList).Count)
    }
    [GC]::Collect()
}

function Apply-DcMode {
    param([hashtable]$Sets)
    Clear-OverrideMode
    $drvOk = Ensure-BoeDriverRunning
    try {
        if ($drvOk) { & $script:FanScript -Action Apply -Profile $DcFanProfile | Out-Null }
    } catch { Write-DaemonLog "应用离电风扇曲线失败: $($_.Exception.Message)" }
    try {
        if ($drvOk) {
            & $script:CpuScript -Action Apply -Profile $CpuProfile -UseDcPL | Out-Null
        } else {
            & $script:CpuScript -Action Apply -Profile $CpuProfile -SkipPL | Out-Null
        }
    } catch { Write-DaemonLog "应用离电 CPU 方案失败: $($_.Exception.Message)" }

    # 放在应用电源方案/节能模式之后，防止 Windows 节能模式或 Intel 核显把刷新率压回 60Hz
    Start-Sleep -Milliseconds 1500
    $hzRes = [AutoOptNative3]::SetSmartRefreshHz([uint32]$DcRefreshHz, $false)
    $r = Sync-ProcessAffinity -Sets $Sets -OnAc $false
    Export-DaemonState -OnAc $false -ModeTag 'DC_H-EARtH' -FanProf $DcFanProfile -CpuProf $CpuProfile -SyncResult $r
    Write-DaemonLog ("已切换 [DC H-EARtH全平台能效] | 刷新率={0} | 风扇={1}(52C微风常排压温) | P<=3.3G/E<=2.5G/LP-E岛=开/PL=18-28W/无变暗省电100% | 前台解锁={2} | 后台LP-E+EcoQoS={3}个 | 电量={4}%" -f $hzRes, $DcFanProfile, $r.Unlocked, @($r.LpeList).Count, [AutoOptNative3]::GetBatteryPct())
    [GC]::Collect()
}

$createdNew = $false
$mutex = New-Object System.Threading.Mutex($true, 'Global\Thunderobot_AutoOpt_Daemon_Mutex', [ref]$createdNew)
if (-not $createdNew) {
    Write-DaemonLog "已有守护实例在运行，本次自动退出。"
    exit 0
}

try {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $dbgOk = [AutoOptNative3]::EnableSeDebugPrivilege()
    Write-DaemonLog ("=== 全自动优化引擎启动 PID={0} | Admin={1} | SeDebug={2} | 间隔={3}s ===" -f $PID, $isAdmin, $dbgOk, $IntervalSec)

    function Get-FanExpectMap {
        $cfg = Get-Content -LiteralPath $script:FanConfig -Raw -Encoding utf8 | ConvertFrom-Json
        $map = @{}
        foreach ($pn in @($AcFanProfile, $DcFanProfile, 'cool_performance')) {
            $pObj = $cfg.profiles.$pn
            if ($pObj) {
                $map[$pn] = @{
                    L0    = [int]$pObj.levels[0].f1
                    L9    = [int]$pObj.levels[9].f1
                    L1Up  = [int]$pObj.levels[1].up
                    L8S0U = [int]$pObj.levels[8].s0[1]
                }
            }
        }
        return $map
    }
    $fanCfgMtime = (Get-Item -LiteralPath $script:FanConfig).LastWriteTimeUtc
    $expMap = Get-FanExpectMap
    $b200 = [uint64]::Parse('FE0B0200', 'HexNumber')
    $b800 = [uint64]::Parse('FE0B0800', 'HexNumber')
    $bB00 = [uint64]::Parse('FE0B0B00', 'HexNumber')

    $sets = Get-OffloadSets
    $lastAc = [AutoOptNative3]::IsOnAc()
    $lastOv = Get-OverrideMode
    $lastAcPref = Get-AcModePref
    $turboOn = $false

    if ($lastAc) { Apply-AcMode -Sets $sets -AcPref $lastAcPref -Override $lastOv } else { Apply-DcMode -Sets $sets }
    if ($RunOnce) { exit 0 }

    $tick = 0
    while ($true) {
        Start-Sleep -Seconds $IntervalSec
        $tick++
        try {
            $nowAc = [AutoOptNative3]::IsOnAc()
            $nowOv = if ($nowAc) { Get-OverrideMode } else { 'auto' }
            $nowAcPref = Get-AcModePref

            # 1. 供电切换、插电模式切换或 MaxPerf 覆盖标志变更 -> 立即切换
            if (($nowAc -ne $lastAc) -or ($nowOv -ne $lastOv) -or ($nowAc -and ($nowAcPref -ne $lastAcPref))) {
                $prevAc = $lastAc
                $lastAc = $nowAc
                $lastOv = $nowOv
                $lastAcPref = $nowAcPref
                if ($turboOn) {
                    [AutoOptNative3]::SetHwPhysicalAddressByOffset(0, $bB00, 0, 2) | Out-Null
                    [AutoOptNative3]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
                    $turboOn = $false
                }
                $sets = Get-OffloadSets
                if ($nowAc) {
                    if (-not $prevAc) { Write-DaemonLog "检测到供电切换: DC -> AC (已插电, 偏好=$nowAcPref)" }
                    else { Write-DaemonLog "检测到插电模式变更 -> ac_pref=$nowAcPref / override=$nowOv" }
                    Apply-AcMode -Sets $sets -AcPref $nowAcPref -Override $nowOv
                } else {
                    Write-DaemonLog "检测到供电切换: AC -> DC (已离电)"
                    Apply-DcMode -Sets $sets
                }
                continue
            }

            # 2. MaxPerf 模式下 94°C 自动瞬时 5571 RPM 满转散热保护
            if ($nowAc -and $nowOv -eq 'maxperf') {
                $cput = [AutoOptNative3]::GetHwPhysicalAddressByOffset($b200, 0, 0)
                if ($cput -ge 0) {
                    if (-not $turboOn -and $cput -ge 94) {
                        [AutoOptNative3]::SetHwPhysicalAddressByOffset(1, $bB00, 0, 2) | Out-Null
                        [AutoOptNative3]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
                        $turboOn = $true
                        Write-DaemonLog "MaxPerf 高温保护: CPU=${cput}°C >= 94°C，触发 5571 RPM 满转"
                    } elseif ($turboOn -and $cput -le 85) {
                        [AutoOptNative3]::SetHwPhysicalAddressByOffset(0, $bB00, 0, 2) | Out-Null
                        [AutoOptNative3]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
                        $turboOn = $false
                        Write-DaemonLog "MaxPerf 高温退出: CPU=${cput}°C <= 85°C，退回强冷曲线"
                    }
                }
            }

            # 3. 每 15 秒：自动归队新进程 + 导出完整状态 + 睡眠唤醒/模式重置自愈
            if ($tick % 3 -eq 0) {
                $sets = Get-OffloadSets
                $isStockAgg = ($nowAc -and ($nowOv -ne 'maxperf') -and ($nowAcPref -eq 'stockfan_aggressive'))
                $r = Sync-ProcessAffinity -Sets $sets -OnAc $nowAc -NoLpe:$isStockAgg
                $wantFan = if (-not $nowAc) { $DcFanProfile } elseif ($nowOv -eq 'maxperf') { 'cool_performance' } elseif ($isStockAgg) { 'stock_perf' } else { $AcFanProfile }
                $wantCpu = if ($nowAc -and $nowOv -eq 'maxperf') { 'ac_max_perf' } elseif ($isStockAgg) { 'ac_aggressive_nolpe' } else { $CpuProfile }
                $modeTag = if (-not $nowAc) { 'DC_H-EARtH' } elseif ($nowOv -eq 'maxperf') { 'AC_MaxPerf' } elseif ($isStockAgg) { 'AC_StockFan_QuietBurst' } else { 'AC_DesktopPerf' }
                # 防止离电开启节能模式/换屏后刷新率被 Windows 或核显自动压回 60Hz
                if (-not $nowAc) {
                    $curHz = [AutoOptNative3]::GetPrimaryRefreshHz()
                    if ($curHz -gt 0 -and $curHz -lt $DcRefreshHz) {
                        $fixHz = [AutoOptNative3]::SetSmartRefreshHz([uint32]$DcRefreshHz, $false)
                        if ($fixHz -like 'ok->*') {
                            Write-DaemonLog "检测到离电刷新率掉至 ${curHz}Hz，已自动拉回 $fixHz"
                        }
                    }
                }
                Export-DaemonState -OnAc $nowAc -ModeTag $modeTag -FanProf $wantFan -CpuProf $wantCpu -SyncResult $r

                if ($r.MovedLpe -gt 0 -or $r.MovedCompute -gt 0 -or $r.Unlocked -gt 0 -or $r.EcoChanged -gt 0) {
                    Write-DaemonLog ("自动归队 ({0}): 新入LP-E={1}, 新锁6P+8E={2}, EcoQoS变更={3}, 解锁全核={4}" -f $modeTag, $r.MovedLpe, $r.MovedCompute, $r.EcoChanged, $r.Unlocked)
                }

                # 热重载 fan_profiles.json（仅在自定义风扇模式下自动刷新 EC；原厂风扇模式 stock_perf 不覆盖 EC 表）
                try {
                    $nowMtime = (Get-Item -LiteralPath $script:FanConfig).LastWriteTimeUtc
                    if ($nowMtime -ne $fanCfgMtime) {
                        $fanCfgMtime = $nowMtime
                        $expMap = Get-FanExpectMap
                        if ($wantFan -ne 'stock_perf' -and (Ensure-BoeDriverRunning)) {
                            & $script:FanScript -Action Apply -Profile $wantFan | Out-Null
                            Write-DaemonLog "检测到 fan_profiles.json 更新，已热重载并刷新风扇曲线 $wantFan"
                        }
                    }
                } catch {}

                # 检测驱动与 EC 曲线自愈（原厂风扇模式 stock_perf 仅保活驱动，绝不覆盖原厂 ROM 风扇曲线）
                $curL0 = [AutoOptNative3]::GetHwPhysicalAddressByOffset($b800, 0, 2)
                if ($curL0 -lt 0) {
                    if (Ensure-BoeDriverRunning) {
                        if ($wantFan -eq 'stock_perf') {
                            & $script:FanScript -Action SetMode -Mode Performance -ForceReload | Out-Null
                            Write-DaemonLog "睡眠/驱动恢复后已恢复原厂 Performance 安静风扇策略"
                        } else {
                            & $script:FanScript -Action Apply -Profile $wantFan | Out-Null
                            Write-DaemonLog "睡眠/驱动恢复后已自动补刷风扇曲线 $wantFan"
                        }
                    }
                } elseif ($wantFan -ne 'stock_perf' -and $expMap.ContainsKey($wantFan)) {
                    $curL9    = [AutoOptNative3]::GetHwPhysicalAddressByOffset($b800, 0, (9 * 13 + 2))
                    $curL1Up  = [AutoOptNative3]::GetHwPhysicalAddressByOffset($b800, 0, (1 * 13 + 3))
                    $curL8S0U = [AutoOptNative3]::GetHwPhysicalAddressByOffset($b800, 0, (8 * 13 + 6))
                    $exp = $expMap[$wantFan]
                    if ($curL0 -ne $exp.L0 -or $curL9 -ne $exp.L9 -or $curL1Up -ne $exp.L1Up -or $curL8S0U -ne $exp.L8S0U) {
                        Write-DaemonLog "检测到 EC 风扇曲线被重置，自动补刷 $wantFan"
                        & $script:FanScript -Action Apply -Profile $wantFan | Out-Null
                    }
                }
            }
        } catch {
            Write-DaemonLog "守护循环异常: $($_.Exception.Message)"
        }
    }
} finally {
    if ($turboOn) {
        try {
            [AutoOptNative3]::SetHwPhysicalAddressByOffset(0, $bB00, 0, 2) | Out-Null
            [AutoOptNative3]::SetHwPhysicalAddressByOffset(2, $bB00, 0, 0) | Out-Null
        } catch {}
    }
    try { $mutex.ReleaseMutex(); $mutex.Dispose() } catch {}
}
