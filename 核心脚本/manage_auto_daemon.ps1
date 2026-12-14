<#
.SYNOPSIS
    管理雷神 aibook 15 开机静默全自动守护计划任务 (Thunderobot_AutoOpt_Daemon)
.EXAMPLE
    pwsh -NoProfile -File .\manage_auto_daemon.ps1 -Action Install
    pwsh -NoProfile -File .\manage_auto_daemon.ps1 -Action Status
    pwsh -NoProfile -File .\manage_auto_daemon.ps1 -Action Uninstall
#>
[CmdletBinding()]
param(
    [ValidateSet('Install', 'Uninstall', 'Status')]
    [string]$Action = 'Status'
)

$ErrorActionPreference = 'Stop'
$taskName   = 'Thunderobot_AutoOpt_Daemon'
$coreDir    = $PSScriptRoot
$vbsPath    = Join-Path $coreDir 'launch_daemon_hidden.vbs'
$daemonPath = Join-Path $coreDir 'auto_opt_daemon.ps1'
$logPath    = Join-Path $coreDir 'auto_daemon.log'
$lpeScript  = Join-Path $coreDir '雷神LPE后台分流.ps1'

function Test-IsAdmin {
    return ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-RunningDaemonProcs {
    Get-CimInstance Win32_Process -Filter "Name='pwsh.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -like '*auto_opt_daemon.ps1*' }
}

function Stop-RunningDaemon {
    $stopped = @{}
    $procs = Get-RunningDaemonProcs
    foreach ($p in $procs) {
        try {
            Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue
            $stopped[$p.ProcessId] = $true
            Write-Host ("  已停止旧守护进程 PID={0}" -f $p.ProcessId) -ForegroundColor Yellow
        } catch {}
    }
    $statePath = Join-Path $coreDir 'daemon_state.json'
    if (Test-Path -LiteralPath $statePath) {
        try {
            $st = Get-Content -LiteralPath $statePath -Raw -Encoding utf8 | ConvertFrom-Json
            if ($st -and $st.daemon_pid -and (-not $stopped.ContainsKey([int]$st.daemon_pid))) {
                $gp = Get-Process -Id ([int]$st.daemon_pid) -ErrorAction SilentlyContinue
                if ($gp -and $gp.Name -eq 'pwsh') {
                    Stop-Process -Id $gp.Id -Force -ErrorAction SilentlyContinue
                    Write-Host ("  已停止旧守护进程 PID={0} (来自状态快照)" -f $gp.Id) -ForegroundColor Yellow
                }
            }
        } catch {}
    }
}

function Show-DaemonStatus {
    Write-Host "`n=== 雷神开机静默全自动守护任务状态 ===" -ForegroundColor Cyan
    $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    if ($task) {
        $info = Get-ScheduledTaskInfo -TaskName $taskName -ErrorAction SilentlyContinue
        Write-Host ("  计划任务   : 已注册 ({0}) | 状态={1} | 权限={2}" -f $taskName, $task.State, $task.Principal.RunLevel) -ForegroundColor Green
        if ($info) {
            Write-Host ("  最近触发   : {0} (返回码={1})" -f $info.LastRunTime, $info.LastTaskResult)
        }
    } else {
        Write-Host ("  计划任务   : 未安装 ({0})" -f $taskName) -ForegroundColor Yellow
    }

    $procs = @(Get-RunningDaemonProcs)
    if ($procs.Count -gt 0) {
        foreach ($p in $procs) {
            $gp = Get-Process -Id $p.ProcessId -ErrorAction SilentlyContinue
            $mb = if ($gp) { [Math]::Round($gp.WorkingSet64 / 1MB, 1) } else { 0 }
            Write-Host ("  后台进程   : 运行中 (PID={0}, 内存={1} MB)" -f $p.ProcessId, $mb) -ForegroundColor Green
        }
    } else {
        # 非管理员查看时 Win32_Process 会隐藏管理员进程的 CommandLine：优先从 daemon_state.json 读实时 PID，其次从日志读取
        $alive = $null
        $statePath = Join-Path $coreDir 'daemon_state.json'
        if (Test-Path -LiteralPath $statePath) {
            try {
                $st = Get-Content -LiteralPath $statePath -Raw -Encoding utf8 | ConvertFrom-Json
                if ($st -and $st.daemon_pid) {
                    $gp = Get-Process -Id ([int]$st.daemon_pid) -ErrorAction SilentlyContinue
                    if ($gp -and $gp.Name -eq 'pwsh') { $alive = $gp }
                }
            } catch {}
        }
        if (-not $alive -and (Test-Path -LiteralPath $logPath)) {
            $lastStart = (Get-Content -LiteralPath $logPath -Encoding utf8 | Select-String '(?:守护服务启动|全自动优化引擎启动) PID=(\d+)' | Select-Object -Last 1)
            if ($lastStart -and $lastStart.Matches.Count -gt 0) {
                $pidNum = [int]$lastStart.Matches[0].Groups[1].Value
                $gp = Get-Process -Id $pidNum -ErrorAction SilentlyContinue
                if ($gp -and $gp.Name -eq 'pwsh') { $alive = $gp }
            }
        }
        if ($alive) {
            Write-Host ("  后台进程   : 运行中 (PID={0}, 管理员无窗口模式, 内存={1} MB)" -f $alive.Id, [Math]::Round($alive.WorkingSet64 / 1MB, 1)) -ForegroundColor Green
        } else {
            Write-Host "  后台进程   : 未运行" -ForegroundColor Yellow
        }
    }

    $stateFile = Join-Path $coreDir 'daemon_state.json'
    if (Test-Path -LiteralPath $stateFile) {
        try {
            $st = Get-Content -LiteralPath $stateFile -Raw -Encoding utf8 | ConvertFrom-Json
            if ($st) {
                $pkgStr = if ($null -ne $st.live_pkg_w) { "$($st.live_pkg_w) W" } else { '-' }
                $sustStr = if ($st.sustained_cap_active -eq $true) { '已触发(长载多核甜点限频中)' } else { '未触发(短突发4.8G全放开)' }
                Write-Host ("  守护快照   : 模式={0} | 风扇={1} | 5s均功={2} | 动态限频={3} ({4})" -f $st.mode, $st.fan_profile, $pkgStr, $sustStr, $st.updated_at) -ForegroundColor Cyan
            }
        } catch {}
    }

    if (Test-Path -LiteralPath $logPath) {
        Write-Host "  最近日志   :" -ForegroundColor DarkCyan
        Get-Content -LiteralPath $logPath -Tail 8 -Encoding utf8 | ForEach-Object { Write-Host "    $_" }
    }
}

switch ($Action) {
    'Status' {
        Show-DaemonStatus
    }
    'Install' {
        if (-not (Test-IsAdmin)) {
            throw "安装开机管理员守护任务需要管理员权限！请通过 0_安装并启动_开机静默全自动守护.bat 运行。"
        }
        if (-not (Test-Path -LiteralPath $vbsPath) -or -not (Test-Path -LiteralPath $daemonPath)) {
            throw "找不到守护脚本：$vbsPath / $daemonPath"
        }

        Write-Host "=== 正在安装并启动开机静默全自动守护任务 ===" -ForegroundColor Cyan
        Stop-RunningDaemon
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue

        $userId = "$env:USERDOMAIN\$env:USERNAME"
        $act = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ("//B //NoLogo `"{0}`"" -f $vbsPath) -WorkingDirectory $coreDir
        $trg = New-ScheduledTaskTrigger -AtLogOn -User $userId
        $trg.Delay = 'PT5S'

        $pri = New-ScheduledTaskPrincipal -UserId $userId -LogonType Interactive -RunLevel Highest
        $set = New-ScheduledTaskSettingsSet `
            -AllowStartIfOnBatteries `
            -DontStopIfGoingOnBatteries `
            -StartWhenAvailable `
            -ExecutionTimeLimit ([TimeSpan]::Zero) `
            -MultipleInstances IgnoreNew `
            -RestartCount 3 `
            -RestartInterval (New-TimeSpan -Minutes 1)

        Register-ScheduledTask `
            -TaskName $taskName `
            -Action $act `
            -Trigger $trg `
            -Principal $pri `
            -Settings $set `
            -Description '雷神 aibook 15 自动检测插电/离电：插电启用 smart_quiet 风扇曲线 + smart_perf 54W + LP-E 后台分流；离电自动清空 LP-E 并将进程锁定至 8 颗 Intel 4 E 核。' | Out-Null

        Write-Host "  [OK] 计划任务已注册：登录自动以最高管理员权限无窗口运行（支持电池启动与持续运行）" -ForegroundColor Green

        Start-ScheduledTask -TaskName $taskName
        Write-Host "  [OK] 已触发立即启动，等待 5 秒验证后台运行与首次应用..." -ForegroundColor Cyan
        Start-Sleep -Seconds 5
        Show-DaemonStatus
    }
    'Uninstall' {
        if (-not (Test-IsAdmin)) {
            throw "卸载管理员守护任务需要管理员权限！请通过 管理与还原.bat 选 [3] 运行。"
        }
        Write-Host "=== 正在停止并卸载开机静默全自动守护任务 ===" -ForegroundColor Yellow
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
        Stop-RunningDaemon
        $flagPath = Join-Path $coreDir 'override_mode.txt'
        if (Test-Path -LiteralPath $flagPath) { Remove-Item -LiteralPath $flagPath -Force -ErrorAction SilentlyContinue }
        $stFile = Join-Path $coreDir 'daemon_state.json'
        if (Test-Path -LiteralPath $stFile) { Remove-Item -LiteralPath $stFile -Force -ErrorAction SilentlyContinue }

        # 恢复 144 Hz 屏幕刷新率（防止在离电 60 Hz 时卸载导致停留在 60 Hz）
        try {
            if (-not ('DispRestore144' -as [type])) {
                Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class DispRestore144 {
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
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettingsW(string deviceName, int modeNum, ref DEVMODEW devMode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsExW(string deviceName, ref DEVMODEW devMode, IntPtr hwnd, uint flags, IntPtr lParam);
    public static void RestoreMaxHz() {
        DEVMODEW cur = new DEVMODEW(); cur.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODEW));
        if (!EnumDisplaySettingsW(null, -1, ref cur)) return;
        uint best = cur.dmDisplayFrequency;
        DEVMODEW cand = new DEVMODEW(); cand.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODEW));
        for (int i = 0; EnumDisplaySettingsW(null, i, ref cand); i++) {
            if (cand.dmPelsWidth == cur.dmPelsWidth && cand.dmPelsHeight == cur.dmPelsHeight &&
                cand.dmBitsPerPel == cur.dmBitsPerPel && cand.dmDisplayFrequency > best) {
                best = cand.dmDisplayFrequency;
            }
        }
        if (cur.dmDisplayFrequency == best) return;
        cur.dmDisplayFrequency = best; cur.dmFields = 0x00400000;
        ChangeDisplaySettingsExW(null, ref cur, IntPtr.Zero, 0x00000001, IntPtr.Zero);
    }
}
'@
            }
            [DispRestore144]::RestoreMaxHz()
            Write-Host "  [OK] 已恢复屏幕至当前最高原生刷新率" -ForegroundColor Green
        } catch {}

        $allScript = Join-Path $coreDir '一键开启日常优化.ps1'
        if (Test-Path -LiteralPath $allScript) {
            & $allScript -Action Restore
        } elseif (Test-Path -LiteralPath $lpeScript) {
            & $lpeScript -Action Restore
        }
        Write-Host "[已卸载] 开机自启守护已移除，刷新率、风扇曲线、电源方案与全 22 核调度均已还原原厂。" -ForegroundColor Green
    }
}
