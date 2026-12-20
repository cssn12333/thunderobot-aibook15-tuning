@echo off
chcp 65001 >nul
pwsh.exe -NoLogo -NoProfile -File "%~dp0Get-HybridMap.ps1" -Summary
pause
