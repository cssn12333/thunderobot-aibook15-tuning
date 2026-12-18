#requires -Version 7.0
# Keep the production message loop. Exclude startup/registration, actual plans,
# the driver, and real telemetry. The hidden test window uses unique IPC names.
$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$stub=Join-Path $env:TEMP ('AibookAutomatic-'+[guid]::NewGuid().ToString('N'))
$program=Get-Content -LiteralPath "$src\App.cs" -Raw
$imports=$program.IndexOf('internal static class Install {')
$loop=$program.IndexOf('internal sealed partial class PanelWindow:Form {')
if($imports -lt 0 -or $loop -le $imports){throw 'Unexpected control loop layout'}
if((Get-ChildItem -LiteralPath $src -Filter '*.cs' -File |Select-String -Pattern 'NotifyIcon|Shell_NotifyIcon|BalloonTip')){throw 'Unexpected notification-area code'}
if((Get-ChildItem -LiteralPath $src -Filter '*.cs' -File |Select-String -Pattern 'SetThreadAffinityMask|ProcessorAffinity|SetProcessAffinityMask|SetProcessDefaultCpuSets|SetThreadSelectedCpuSets|SetThreadIdealProcessor')){throw 'Unexpected application-specific processor binding'}
try{
    [IO.File]::WriteAllText("$stub.cs",$program.Substring(0,$imports)+$program.Substring($loop))
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$stub.exe" "$stub.cs" "$src\Panel.cs" "$src\Policy.cs" "$src\Meter.cs" "$PSScriptRoot\AutomaticTests.cs"
    if($LASTEXITCODE){throw 'Automatic test compilation failed'}
    & "$stub.exe"
    if($LASTEXITCODE){throw 'Automatic test failed'}
}finally{
    foreach($file in "$stub.exe","$stub.cs"){
        if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
    }
}
