$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$exe = Join-Path $env:TEMP ("AibookTransitions-" + [guid]::NewGuid().ToString() + '.exe')
try {
    & $compiler /nologo /noconfig /r:System.dll /target:exe /platform:x64 /codepage:65001 "/out:$exe" "$src\Policy.cs" "$src\Meter.cs" "$src\Heat.cs" "$src\Thermal.cs" "$PSScriptRoot\TransitionTests.cs"
    if ($LASTEXITCODE) {throw 'Compilation failed'}
    & $exe
    if ($LASTEXITCODE) {throw 'Test failure'}
} finally {
    if (Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
