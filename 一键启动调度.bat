@echo off
pushd "%~dp0"
set "PWSH=%LOCALAPPDATA%\Microsoft\WindowsApps\pwsh.exe"
if not exist "%PWSH%" set "PWSH=pwsh.exe"
"%PWSH%" -NoProfile -ExecutionPolicy Bypass -Command "$s = Get-ChildItem -LiteralPath (Get-Location) -Recurse -Filter 'run_start_auto.ps1' | Select-Object -First 1; if ($s) { & $s.FullName %* } else { Write-Host 'run_start_auto.ps1 not found'; pause }"
popd
