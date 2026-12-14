# Optional after full removal. This task only starts the installed vendor driver at sign-in.
$ErrorActionPreference='Stop'
$tn='AibookTuner4-BOE-Start'
if((Get-CimInstance Win32_ComputerSystem).SystemSKUNumber -ne 'aibook 15-MTL' -or (Get-CimInstance Win32_BIOS).SMBIOSBIOSVersion -ne 'R07BB09'){throw 'Unsupported SKU/BIOS'}
if(!([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators'))){
    $launch=Start-Process -FilePath (Get-Process -Id $PID).Path -WindowStyle Hidden -Verb RunAs -ArgumentList "-NoProfile -File `"$PSCommandPath`"" -PassThru -Wait
    if($launch.ExitCode){throw 'Registration failed'}
    return
}
if((Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Services\BOEKernelService' -Name ImagePath) -ne '\??\C:\Program Files\Thunderobot\Thunderobot_Control_Centre\BOEKernelDriver\BOEIOportdrv.sys'){throw 'Driver mismatch'}
if(Get-ScheduledTask -TaskName $tn -ErrorAction Ignore){return}
$id=[Security.Principal.WindowsIdentity]::GetCurrent().Name
$act=New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\sc.exe" -Argument 'start BOEKernelService'
$trig=New-ScheduledTaskTrigger -AtLogOn -User $id
$st=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 1)
$principal=New-ScheduledTaskPrincipal -UserId $id -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName $tn -Description '雷神 aibook 15 调度，仅在登录时启动原厂 BOEKernelService。' -Action $act -Trigger $trig -Settings $st -Principal $principal |Out-Null

if((Get-CimInstance Win32_SystemDriver -Filter "Name='BOEKernelService'").State -ne 'Running'){Start-ScheduledTask -TaskName $tn}
