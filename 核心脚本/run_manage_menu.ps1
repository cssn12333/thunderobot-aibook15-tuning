$ErrorActionPreference = 'Continue'
$Host.UI.RawUI.WindowTitle = '雷神 aibook 15 - 全自动守护管理与还原'
$coreDir   = $PSScriptRoot
$flagPath  = Join-Path $coreDir 'override_mode.txt'
$acFile    = Join-Path $coreDir 'ac_mode.txt'
$mgrScript = Join-Path $coreDir 'manage_auto_daemon.ps1'
$pwshExe   = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\pwsh.exe'
if (-not (Test-Path -LiteralPath $pwshExe)) { $pwshExe = 'pwsh.exe' }

Write-Host '================================================================' -ForegroundColor Cyan
Write-Host '  雷神 aibook 15 全自动性能/风扇/续航守护 管理菜单' -ForegroundColor Cyan
Write-Host '================================================================' -ForegroundColor Cyan
Write-Host '  [1] 插电模式 1：主机性能版 (自定义低噪曲线 + 75/90W + LP-E后台分流)'
Write-Host '  [2] 插电模式 2：常转微风不封顶+LP-E零负载 (1800/2000常转 + 满载5300 + 75/90W + 空闲P核休眠)'
Write-Host '  [3] 临时极限跑分模式 (78/90W + 5300强冷 + 94C 5571满转保护)'
Write-Host '  [4] 重装或立即重启 开机静默全自动守护 (管理员)'
Write-Host '  [5] 彻底卸载开机守护 并一键还原原厂默认 (管理员)'
Write-Host '  [0] 退出'
Write-Host '================================================================' -ForegroundColor Cyan

$choice = (Read-Host '请输入数字并回车 [0-5]').Trim()

switch ($choice) {
    '1' {
        [IO.File]::WriteAllText($acFile, "desktop_perf`r`n", [Text.UTF8Encoding]::new($false))
        if (Test-Path -LiteralPath $flagPath) { Remove-Item -LiteralPath $flagPath -Force -ErrorAction SilentlyContinue }
        Write-Host '已切换至【插电模式 1：主机性能版】，后台守护将在 5 秒内自动接管。' -ForegroundColor Green
        Start-Sleep -Seconds 3
    }
    '2' {
        [IO.File]::WriteAllText($acFile, "stockfan_aggressive`r`n", [Text.UTF8Encoding]::new($false))
        if (Test-Path -LiteralPath $flagPath) { Remove-Item -LiteralPath $flagPath -Force -ErrorAction SilentlyContinue }
        Write-Host '已切换至【插电模式 2：常转微风不封顶+空闲P核休眠+LP-E零负载】，后台守护将在 5 秒内自动接管。' -ForegroundColor Green
        Start-Sleep -Seconds 3
    }
    '3' {
        [IO.File]::WriteAllText($flagPath, "maxperf`r`n", [Text.UTF8Encoding]::new($false))
        Write-Host '已下发临时极限满血模式指令，后台守护将在 5 秒内自动切至 78/90W 强冷（拔电或选 [1]/[2] 自动恢复）。' -ForegroundColor Yellow
        Start-Sleep -Seconds 4
    }
    '4' {
        if (Test-Path -LiteralPath $flagPath) { Remove-Item -LiteralPath $flagPath -Force -ErrorAction SilentlyContinue }
        Start-Process -FilePath $pwshExe -Verb RunAs -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-NoExit','-File',$mgrScript,'-Action','Install')
    }
    '5' {
        Start-Process -FilePath $pwshExe -Verb RunAs -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-NoExit','-File',$mgrScript,'-Action','Uninstall')
    }
    default {
        Write-Host '已退出。'
    }
}
