Option Explicit
Dim fso, coreDir, pwshPath, scriptPath, shell, cmd
Set fso = CreateObject("Scripting.FileSystemObject")
coreDir = fso.GetParentFolderName(WScript.ScriptFullName)
scriptPath = coreDir & "\auto_opt_daemon.ps1"
Set shell = CreateObject("WScript.Shell")

pwshPath = shell.ExpandEnvironmentStrings("%LOCALAPPDATA%\Microsoft\WindowsApps\pwsh.exe")
If Not fso.FileExists(pwshPath) Then
    pwshPath = "pwsh.exe"
End If

cmd = """" & pwshPath & """ -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & scriptPath & """"
shell.Run cmd, 0, False
