#requires -Version 7.0
# Test the actual Device transaction code. Substitute an isolated byte array
# for the entire native adapter, including addresses and hardware imports.
$ErrorActionPreference='Stop'
$src=Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$stub=Join-Path $env:TEMP ('AibookDeviceTest-'+[guid]::NewGuid().ToString('N'))
$dev=Get-Content -LiteralPath "$src\Device.cs" -Raw
$i=$dev.IndexOf('    const string Dll=')
$j=$dev.IndexOf('    public sealed class DriverUnavailable')
if($i -lt 0 -or $j -le $i){throw 'Unexpected Device.cs layout'}
$mock=@"
    const ulong Ec=0, Control=1, Table=2, Power=3;
    static bool Verified=true;
    public static byte[,] mem=new byte[4,256];
    public static int writes;
    public static int failAt;
    static int ReadByteAt(ulong addr,ulong zero,byte offset){return mem[addr,offset];}
    static byte WriteByteAt(byte value,ulong addr,ulong zero,byte offset){
        writes++;
        if(failAt==writes)return 0;
        mem[addr,offset]=value;
        return 1;
    }
"@
$code=$dev.Substring(0,$i)+$mock+[Environment]::NewLine+$dev.Substring($j)
if($code -match 'DllImport|hwinterface|PhysicalAddress|0xFE0B|0xFEDC'){throw 'Adapter not isolated'}
try{
    [IO.File]::WriteAllText("$stub.cs",$code)
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$stub.exe" "$stub.cs" "$PSScriptRoot\PowerIOTests.cs"
    if($LASTEXITCODE){throw 'I/O test compilation failed'}
    & "$stub.exe"
    if($LASTEXITCODE){throw 'I/O tests failed'}
}finally{
    foreach($file in "$stub.exe","$stub.cs"){
        if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
    }
}
