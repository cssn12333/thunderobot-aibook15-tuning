#requires -Version 7.0
# Read-only, on-demand observation of CPU-Z. Writes a new local CSV only.
[CmdletBinding()]
param([switch]$Observe,[ValidateRange(5,180)][int]$Seconds=45,[string]$OutputFile)
$ErrorActionPreference="Stop"
if(!$Observe){
    Write-Host '未开始采样。先自行打开 CPU-Z，再用 -Observe -Seconds 45 观察一次 Bench。'
    return
}
if(!$IsWindows -or ![Environment]::Is64BitProcess){throw '请使用 Windows 64 位 PowerShell 7。'}
if(!$OutputFile){$OutputFile=Join-Path (Get-Location).Path ("CPU-Z观察_"+(Get-Date -Format 'yyyyMMdd_HHmmss')+".csv")}
$target=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile)
if(Test-Path -LiteralPath $target){throw "已存在同名文件 $target"}
$compiler=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $env:TEMP ('AibookObservation-'+[Guid]::NewGuid().ToString('N')+'.exe')
try{
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 "/out:$exe" "$PSScriptRoot\CpuZObservation.cs"
    if($LASTEXITCODE){throw '观察工具编译失败'}
    & $exe $Seconds $target
    if($LASTEXITCODE){throw '未能完成本次观察，未修改 CPU-Z 或系统设置。'}
}finally{
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
