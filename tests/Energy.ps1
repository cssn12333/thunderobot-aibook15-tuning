$ErrorActionPreference='Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$exe=Join-Path $env:TEMP ("AibookEnergy-" + [guid]::NewGuid().ToString() + '.exe')
try {
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$exe" "$src\Energy.cs" "$PSScriptRoot\EnergyTests.cs"
    if($LASTEXITCODE){throw 'Compilation failed'}
    & $exe
    if($LASTEXITCODE){throw 'Test failure'}
} finally {
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe}
}
