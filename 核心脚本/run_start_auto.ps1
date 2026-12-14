param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
$Host.UI.RawUI.WindowTitle = '雷神 aibook 15 - 一键启动全自动调度'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$pwshExe = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\pwsh.exe'
if (-not (Test-Path -LiteralPath $pwshExe)) { $pwshExe = 'pwsh.exe' }

if ($DryRun) {
    Write-Host "[DryRun OK] run_start_auto.ps1 loaded from $PSScriptRoot | Admin=$isAdmin"
    exit 0
}

if (-not $isAdmin) {
    Start-Process -FilePath $pwshExe -Verb RunAs -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',$PSCommandPath)
    exit 0
}

try {
    $flagPath = Join-Path $PSScriptRoot 'override_mode.txt'
    if (Test-Path -LiteralPath $flagPath) {
        Remove-Item -LiteralPath $flagPath -Force -ErrorAction SilentlyContinue
    }
    $mgr = Join-Path $PSScriptRoot 'manage_auto_daemon.ps1'
    & $mgr -Action Install
    Write-Host "`n[完成] 全自动调度已启动并设为开机静默自启（插电满血静音 / 离电 H-EARtH 120Hz 微风省电）。" -ForegroundColor Green
} catch {
    Write-Host ("`n[错误] 启动调度失败：{0}" -f $_.Exception.Message) -ForegroundColor Red
}
Write-Host ''
[void](Read-Host '按回车键关闭窗口')
