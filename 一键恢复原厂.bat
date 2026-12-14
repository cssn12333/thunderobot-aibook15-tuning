@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "PS7=%LOCALAPPDATA%\Microsoft\WindowsApps\pwsh.exe"
if not exist "%PS7%" set "PS7=pwsh.exe"
if not exist "Aibook.exe" (
  "%PS7%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build.ps1"
  if errorlevel 1 (
    pause
    popd
    exit /b 1
  )
)
start "" "%~dp0Aibook.exe" restore
popd
