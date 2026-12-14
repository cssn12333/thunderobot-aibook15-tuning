param(
    [ValidateSet('desktop_perf', 'stockfan_aggressive')]
    [string]$Mode = 'desktop_perf',
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$coreDir   = $PSScriptRoot
$acFile    = Join-Path $coreDir 'ac_mode.txt'
$ovFile    = Join-Path $coreDir 'override_mode.txt'
$stateFile = Join-Path $coreDir 'daemon_state.json'
$logFile   = Join-Path $coreDir 'auto_daemon.log'
$startPs1  = Join-Path $coreDir 'run_start_auto.ps1'

$titleMap = @{
    desktop_perf        = '插电模式 1：峰值性能版（瞬时4.8G满爆发 + 长载4.0G/3.2G最大多核甜点 + 72/90W + 5300不封顶）'
    stockfan_aggressive = '插电模式 2：均衡静音日用版（LP-E不启动 + 常转低噪<3500RPM微风 + 短爆发4.8G + 长载3.4G/2.7G + 40/55W）'
}
$Host.UI.RawUI.WindowTitle = "雷神 aibook 15 - $($titleMap[$Mode])"

if ($DryRun) {
    Write-Host "[DryRun OK] run_ac_mode.ps1 Mode=$Mode Dir=$coreDir"
    exit 0
}

[IO.File]::WriteAllText($acFile, "$Mode`r`n", [Text.UTF8Encoding]::new($false))
if (Test-Path -LiteralPath $ovFile) {
    Remove-Item -LiteralPath $ovFile -Force -ErrorAction SilentlyContinue
}

Write-Host '================================================================' -ForegroundColor Cyan
Write-Host ("  正在切换 -> {0}" -f $titleMap[$Mode]) -ForegroundColor Cyan
Write-Host '================================================================' -ForegroundColor Cyan

# 检测后台守护是否已在运行，且版本与磁盘上的 auto_opt_daemon.ps1 一致
$daemonAlive   = $false
$daemonCurrent = $false
$daemonScript  = Join-Path $coreDir 'auto_opt_daemon.ps1'
$diskMtime     = if (Test-Path -LiteralPath $daemonScript) { (Get-Item -LiteralPath $daemonScript).LastWriteTimeUtc.ToString('o') } else { '' }
if (Test-Path -LiteralPath $stateFile) {
    try {
        $st = Get-Content -LiteralPath $stateFile -Raw -Encoding utf8 | ConvertFrom-Json
        if ($st -and $st.daemon_pid) {
            $gp = Get-Process -Id ([int]$st.daemon_pid) -ErrorAction SilentlyContinue
            if ($gp -and $gp.Name -eq 'pwsh') {
                $daemonAlive = $true
                if ($st.script_mtime -and $st.script_mtime -eq $diskMtime) {
                    $daemonCurrent = $true
                }
            }
        }
    } catch {}
}

if ($daemonAlive -and $daemonCurrent) {
    Write-Host '  后台新版管理员守护运行中，等待 7 秒自动无感切换（无需管理员弹窗）...' -ForegroundColor Yellow
    Start-Sleep -Seconds 7
    if (Test-Path -LiteralPath $logFile) {
        Write-Host "`n  最近守护日志：" -ForegroundColor DarkCyan
        Get-Content -LiteralPath $logFile -Tail 4 -Encoding utf8 | ForEach-Object { Write-Host "    $_" }
    }
    Write-Host ("`n[完成] 已保存插电偏好 = {0}（离电仍自动切 H-EARtH 120Hz，插电自动保持本模式）。" -f $Mode) -ForegroundColor Green
    Write-Host ''
    [void](Read-Host '按回车键关闭窗口')
} else {
    if ($daemonAlive) {
        Write-Host '  检测到后台运行的是旧版守护进程，即将弹出管理员授权重启并加载新版引擎...' -ForegroundColor Yellow
    } else {
        Write-Host '  检测到后台守护尚未运行，即将拉起管理员授权启动守护并应用本模式...' -ForegroundColor Yellow
    }
    & $startPs1
}
