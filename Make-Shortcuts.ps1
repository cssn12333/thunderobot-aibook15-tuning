#requires -Version 7.0
# Run once on demand. Desktop links start the GUI executable directly, without a console.
[CmdletBinding()]
param([string]$Folder=(Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) '快捷脚本'))
$ErrorActionPreference='Stop'
if(!$IsWindows){throw '仅支持 Windows。'}
$program=Join-Path $PSScriptRoot 'Aibook.exe'
if(!(Test-Path -LiteralPath $program -PathType Leaf)){throw '请先构建 Aibook.exe。'}
$icons=Join-Path $PSScriptRoot 'icons'
$entries=@(
  @{Label='雷神_日常静音';Mode='daily';Hint='插电使用日常静音。拔电自动进入续航。'},
  @{Label='雷神_主机性能';Mode='host';Hint='插电使用主机性能。拔电自动进入续航。'}
)
$shell=New-Object -ComObject WScript.Shell
foreach($entry in $entries){
  $link=Join-Path $Folder ($entry.Label+'.lnk')
  if(Test-Path -LiteralPath $link){
    $old=$shell.CreateShortcut($link)
    if($old.TargetPath -ne $program -or $old.Arguments -ne $entry.Mode){throw "已有不同的快捷方式，保留原文件 $link"}
  }
}
$null=[IO.Directory]::CreateDirectory($Folder)
$null=[IO.Directory]::CreateDirectory($icons)
Add-Type -AssemblyName System.Drawing
function New-AibookEntryIcon([bool]$HostMode,[string]$Target){
    $sizes=16,20,24,32,40,48,64,128,256
    $data=[Collections.Generic.List[byte[]]]::new()
    foreach($n in $sizes){
        $bmp=[Drawing.Bitmap]::new($n,$n)
        $g=[Drawing.Graphics]::FromImage($bmp)
        $buffer=[IO.MemoryStream]::new()
        $path=[Drawing.Drawing2D.GraphicsPath]::new()
        $line=[Drawing.Pen]::new([Drawing.Color]::White,6)
        $bg=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($(if($HostMode){'#2454B5'}else{'#087C69'})))
        try{
            $g.SmoothingMode='AntiAlias'
            $g.ScaleTransform($n/100.0,$n/100.0)
            $path.AddArc(3,3,37,37,180,90)
            $path.AddArc(60,3,37,37,270,90)
            $path.AddArc(60,60,37,37,0,90)
            $path.AddArc(3,60,37,37,90,90)
            $path.CloseFigure()
            $g.FillPath($bg,$path)
            $path.Reset()
            $line.StartCap=$line.EndCap='Round'
            if($HostMode){
                $points=[Drawing.Point[]]@([Drawing.Point]::new(50,15),[Drawing.Point]::new(24,56),[Drawing.Point]::new(46,56),[Drawing.Point]::new(40,86),[Drawing.Point]::new(78,39),[Drawing.Point]::new(55,39),[Drawing.Point]::new(68,15))
                $g.FillPolygon([Drawing.Brushes]::White,$points)
            }else{
                $path.AddBezier(30,69,13,36,53,28,77,21)
                $path.AddBezier(77,21,80,54,69,81,38,72)
                $g.DrawPath($line,$path)
                $g.DrawBezier($line,23,81,32,63,49,51,58,46)
            }
            $bmp.Save($buffer,[Drawing.Imaging.ImageFormat]::Png)
            $data.Add($buffer.ToArray())
        }finally{$bg.Dispose();$line.Dispose();$path.Dispose();$g.Dispose();$bmp.Dispose();$buffer.Dispose()}
    }
    $stream=[IO.MemoryStream]::new()
    $writer=[IO.BinaryWriter]::new($stream)
    try{
        $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$data.Count)
        $offset=6+16*$data.Count
        for($i=0;$i -lt $data.Count;$i++){
            $side=[byte]($sizes[$i]%256)
            $writer.Write($side);$writer.Write($side);$writer.Write([uint16]0)
            $writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$data[$i].Length)
            $writer.Write([uint32]$offset);$offset+=$data[$i].Length
        }
        foreach($bytes in $data){$writer.Write($bytes)}
        $writer.Flush()
        if(!(Test-Path -LiteralPath $Target)){[IO.File]::WriteAllBytes($Target,$stream.ToArray())}
        $check=[Drawing.Icon]::new($Target,32,32);$check.Dispose()
    }finally{$writer.Dispose();$stream.Dispose()}
}
foreach($entry in $entries){
    $icon=Join-Path $icons ($entry.Mode+'.ico')
    New-AibookEntryIcon -HostMode ($entry.Mode -eq 'host') -Target $icon
    $path=Join-Path $Folder ($entry.Label+'.lnk')
    $link=$shell.CreateShortcut($path)
    $link.TargetPath=$program
    $link.Arguments=$entry.Mode
    $link.WorkingDirectory=$PSScriptRoot
    $link.Description=$entry.Hint
    $link.IconLocation=$icon+',0'
    $link.Save()
    $test=$shell.CreateShortcut($path)
    if($test.TargetPath -ne $program -or $test.Arguments -ne $entry.Mode -or $test.WorkingDirectory -ne $PSScriptRoot){throw "快捷方式校验失败 $path"}
    $path
}
