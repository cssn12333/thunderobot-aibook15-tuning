$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$files = (Get-ChildItem -LiteralPath "$PSScriptRoot\src" -Filter *.cs -File).FullName
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$PSScriptRoot\Aibook.exe" $files
if ($LASTEXITCODE) {throw '无法编译调度程序'}
