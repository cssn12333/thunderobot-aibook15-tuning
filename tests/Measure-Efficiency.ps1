#requires -Version 7.0
# This utility measures the current settings and never changes the power plan or the EC.
[CmdletBinding()]
param([switch]$RunLoad,[ValidateSet('Daily','Battery','Parallel','Reading','Host','Pool','Full','Pacing')][string]$Suite='Daily',
      [ValidateRange(1,6)][int]$Rounds=1)
$ErrorActionPreference='Stop'
if(-not $RunLoad){
    Write-Host '没有启动负载。用 -RunLoad 测当前档位，-Suite 只决定工作量，不切换模式。'
    return
}
if(-not $IsWindows -or -not [Environment]::Is64BitProcess -or [Environment]::ProcessorCount -ne 22 -or
    (Get-CimInstance Win32_Processor).Name -notmatch '155H' -or
    (Get-CimInstance Win32_ComputerSystem).SystemSKUNumber -ne 'aibook 15-MTL'){
    throw '逻辑核心分类仅适用于本机 155H。'
}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$exe=Join-Path $env:TEMP ('Efficiency-'+[guid]::NewGuid().ToString('N')+'.exe')
try{
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 "/out:$exe" "$src\Meter.cs" "$PSScriptRoot\CoreMeter.cs" "$PSScriptRoot\EnergyWork.cs" "$PSScriptRoot\Pacing.cs" "$PSScriptRoot\LPFrequency.cs" "$PSScriptRoot\ClassFrequency.cs" "$PSScriptRoot\MeasureEfficiency.cs"
    if($LASTEXITCODE){throw '测试编译失败'}
    & $exe $Suite $Rounds |ConvertFrom-Csv
    if($LASTEXITCODE){throw '测试数据缺失，结果不可比较'}
}finally{
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
