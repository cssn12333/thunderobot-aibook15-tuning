#requires -Version 7.0
# Read the known BOE R07BB09 SSDT layout from the Windows ACPI cache.
# Do not execute AML, open the vendor driver or read/write EC registers.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$path='HKLM:\HARDWARE\ACPI\SSDB\INSYDE\BoeTable\00001000'
if(!(Test-Path -LiteralPath $path)){throw '未找到匹配的 BOE ACPI 表。此检查只适用于已核对的固件布局。'}
[byte[]]$data=Get-ItemPropertyValue -LiteralPath $path -Name '00000000'
# ASCII preserves byte offsets. Decode the actual _STR buffers as UTF-16LE below.
$table=[Text.Encoding]::ASCII.GetString($data)
if($data.Length -lt 36 -or $table.Substring(0,4) -cne 'SSDT' -or
   [BitConverter]::ToUInt32($data,4) -ne $data.Length -or $table.Substring(10,14) -cne 'INSYDEBoeTable' -or
   ((($data | Measure-Object -Sum).Sum % 256) -ne 0)){throw 'ACPI 表头、长度或校验和不匹配。'}
$rows=foreach($n in 1..4){
    $name="SEN$n"
    $matchesFound=[regex]::Matches($table,$name+'\x08_HID\x0dINTC1062\x00\x08_UID\x0d([A-Z0-9_]{4})\x00\x08_STR\x11')
    if($matchesFound.Count -ne 1){throw "$name 标识布局不匹配。"}
    $m=$matchesFound[0]
    $uid=$m.Groups[1].Value
    # DeviceOp, a two-byte PkgLength, and a one-byte Buffer PkgLength.
    $i=$m.Index
    $b=$i+$m.Length
    if($i -lt 4 -or $data[$i-4] -ne 0x5b -or $data[$i-3] -ne 0x82 -or
       ($data[$i-2] -band 0xf0) -ne 0x40 -or $b+3 -ge $data.Length){throw "$name 设备布局不匹配。"}
    $end=$i-2+($data[$i-2] -band 15)+16*$data[$i-1]
    $size=$data[$b+2]
    if($end -gt $data.Length -or $data[$b] -ne $size+3 -or $data[$b] -gt 63 -or $data[$b+1] -ne 0x0a -or
       $size -lt 4 -or $size%2 -or $b+3+$size -ge $end){throw "$name 描述缓冲区不匹配。"}
    $description=[Text.Encoding]::Unicode.GetString($data,$b+3,$size)
    if($description -cnotmatch '^[ -~]+\x00\z'){throw "$name 描述格式不匹配。"}
    $device=$table.Substring($i,$end-$i)
    if($device -cnotmatch ('_TMP\x08[\s\S]{1,140}EC0_'+$uid+'\x0a\x0a')){throw "$name 温度字段引用不匹配。"}
    [pscustomobject]@{Device=$name;UID=$uid;Description=$description.TrimEnd([char]0);ECField="EC0.$uid"}
}
$rows
