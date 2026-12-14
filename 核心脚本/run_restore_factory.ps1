param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
$Host.UI.RawUI.WindowTitle = '雷神 aibook 15 - 一键恢复原厂默认'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$pwshExe = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\pwsh.exe'
if (-not (Test-Path -LiteralPath $pwshExe)) { $pwshExe = 'pwsh.exe' }

if ($DryRun) {
    Write-Host "[DryRun OK] run_restore_factory.ps1 loaded from $PSScriptRoot | Admin=$isAdmin"
    exit 0
}

if (-not $isAdmin) {
    Start-Process -FilePath $pwshExe -Verb RunAs -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',$PSCommandPath)
    exit 0
}

try {
    $mgr = Join-Path $PSScriptRoot 'manage_auto_daemon.ps1'
    & $mgr -Action Uninstall

    # 额外清理可能残留的后台进程 EcoQoS 标记，确保彻底还原原厂状态
    if (-not ('EcoResetHelper' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class EcoResetHelper {
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessInformation(IntPtr h, int cls, ref PROCESS_POWER_THROTTLING_STATE st, uint sz);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);
    public static void Reset(int pid) {
        IntPtr h = OpenProcess(0x0200, false, pid);
        if (h == IntPtr.Zero) return;
        try {
            uint sz = (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE));
            var st = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = 0x5, StateMask = 0 };
            if (!SetProcessInformation(h, 4, ref st, sz)) {
                st.ControlMask = 0x1;
                SetProcessInformation(h, 4, ref st, sz);
            }
        } finally { CloseHandle(h); }
    }
}
'@
    }
    $lpeJson = Join-Path $PSScriptRoot 'lpe_offload.json'
    if (Test-Path -LiteralPath $lpeJson) {
        $cfg = Get-Content -LiteralPath $lpeJson -Raw -Encoding utf8 | ConvertFrom-Json
        $names = @($cfg.offload_processes | ForEach-Object { $_.ToLowerInvariant() })
        foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {
            if ($names -contains $p.Name.ToLowerInvariant()) {
                try { [EcoResetHelper]::Reset($p.Id) } catch {}
            }
        }
        Write-Host '  [OK] 已清除后台进程 EcoQoS 限速标记' -ForegroundColor Green
    }

    Write-Host "`n[完成] 已彻底恢复原厂默认（守护已停用卸载、风扇曲线/功耗墙/电源方案/刷新率/全22核调度均已还原）。" -ForegroundColor Green
    Write-Host '提示：以后想重新开启优化，直接双击「一键启动调度.bat」即可。' -ForegroundColor Cyan
} catch {
    Write-Host ("`n[错误] 恢复原厂失败：{0}" -f $_.Exception.Message) -ForegroundColor Red
}
Write-Host ''
[void](Read-Host '按回车键关闭窗口')
