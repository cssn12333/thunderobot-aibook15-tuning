<#
.SYNOPSIS
    雷神 aibook 15 (Ultra 7 155H / ITE IT5571E EC) 原生全温区风扇曲线控制器 v2
.DESCRIPTION
    基于已逆向验证的 BOE EC RAM 架构（0xFE0B0000-0xFE0B0FFF）：
      - 0xFE0B0800..0x881 : 10档(Level 0..9) x 13字节四传感器滞回调速表，支持 0 RPM 停转与 1800-5300+ RPM 独立双风扇控制
      - 0xFE0B0B00        : 官方命令门铃 (1=切换散热模式, 2=强制满转)
      - 0xFE0B0B01        : 散热模式参数 (0=均衡, 1=性能, 2=狂暴, 3=安静)，回读 0xFE0B04F8
      - 0xFE0B0B02        : 强制满转参数 (1=开 5571 RPM, 0=关)，回读 0xFE0B045A
      - 0xFE0B0200..03    : 四路平滑温度 (S0=CPUT, S1=CPUS, S2=WLAS, S3=CHIS)
      - 0xFE0B0210..13    : 四路当前各自计算档位 (EC取最大值执行)
      - 0xFE0B021D / 0x1F : 当前生效的 Fan2 / Fan1 目标转速 (x100 RPM)
      - 0xFE0B0298/99     : Fan1 实时 RPM (大端16位)
      - 0xFE0B02F8/F9     : Fan2 实时 RPM (大端16位)
.EXAMPLE
    pwsh -NoProfile -File .\雷神风扇曲线控制_v2.ps1 -Action Status
    pwsh -NoProfile -File .\雷神风扇曲线控制_v2.ps1 -Action Apply -Profile balanced_quiet
    pwsh -NoProfile -File .\雷神风扇曲线控制_v2.ps1 -Action Watch -Profile balanced_quiet -TurboTemp 95 -TurboExitTemp 86
    pwsh -NoProfile -File .\雷神风扇曲线控制_v2.ps1 -Action FullSpeed -Enable $true
    pwsh -NoProfile -File .\雷神风扇曲线控制_v2.ps1 -Action SetMode -Mode Geek
    pwsh -NoProfile -File .\雷神风扇曲线控制_v2.ps1 -Action Restore
#>
[CmdletBinding()]
param(
    [ValidateSet('Status', 'Apply', 'Watch', 'FullSpeed', 'SetMode', 'Backup', 'Restore', 'ListProfiles')]
    [string]$Action = 'Status',

    [string]$Profile = 'balanced_quiet',

    [ValidateSet('Balance', 'Performance', 'Geek', 'Quiet')]
    [string]$Mode = 'Geek',

    [bool]$Enable = $true,

    [int]$TurboTemp = 95,
    [int]$TurboExitTemp = 86,
    [int]$IntervalSec = 3,
    [switch]$RestoreOnExit,

    [switch]$ForceReload,

    [string]$ProfilePath = (Join-Path $PSScriptRoot 'fan_profiles.json'),
    [string]$BackupPath  = (Join-Path $PSScriptRoot 'ec_curve_v2_backup.json')
)

$ErrorActionPreference = 'Stop'

$script:DllPath = 'C:\Program Files\Thunderobot\Thunderobot_Control_Centre\BOEKernelDriver\hwinterface.dll'
if (-not (Test-Path -LiteralPath $script:DllPath)) {
    throw "找不到 hwinterface.dll：$($script:DllPath)"
}

if (-not ('ThunderEcV2' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ThunderEcV2 {
    const string DLL = @"C:\Program Files\Thunderobot\Thunderobot_Control_Centre\BOEKernelDriver\hwinterface.dll";
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)]
    public static extern int GetHwPhysicalAddressByOffset(ulong lowpart, ulong highpart, byte offset);
    [DllImport(DLL, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SetHwPhysicalAddressByOffset(byte value, ulong lowpart, ulong highpart, byte offset);
}
'@
}

$script:Base200 = [uint64]::Parse('FE0B0200', 'HexNumber')
$script:Base400 = [uint64]::Parse('FE0B0400', 'HexNumber')
$script:Base800 = [uint64]::Parse('FE0B0800', 'HexNumber')
$script:BaseB00 = [uint64]::Parse('FE0B0B00', 'HexNumber')

$script:ModeToCode = @{ Balance = 0; Performance = 1; Geek = 2; Quiet = 3 }
$script:CodeToMode = @{ 0 = 'Balance(均衡)'; 1 = 'Performance(性能)'; 2 = 'Geek(狂暴)'; 3 = 'Quiet(安静)' }

function Read-EcByte {
    param([uint64]$Base, [int]$Offset)
    $val = [ThunderEcV2]::GetHwPhysicalAddressByOffset($Base, 0, [byte]$Offset)
    if ($val -lt 0) {
        throw ("EC 读取失败 (0x{0:X8}+0x{1:X2})，请确认 BOEKernelService 驱动已启动（可先打开一次雷神控制中心，或管理员运行 sc start BOEKernelService）。" -f $Base, $Offset)
    }
    return [byte]($val -band 0xFF)
}

function Write-EcByte {
    param([uint64]$Base, [int]$Offset, [int]$Value)
    $ok = [ThunderEcV2]::SetHwPhysicalAddressByOffset([byte]$Value, $Base, 0, [byte]$Offset)
    if (-not $ok) {
        throw ("EC 写入失败 (0x{0:X8}+0x{1:X2}=0x{2:X2})" -f $Base, $Offset, $Value)
    }
}

function Get-EcFanStatus {
    $s0 = Read-EcByte $script:Base200 0x00
    $s1 = Read-EcByte $script:Base200 0x01
    $s2 = Read-EcByte $script:Base200 0x02
    $s3 = Read-EcByte $script:Base200 0x03
    $l0 = Read-EcByte $script:Base200 0x10
    $l1 = Read-EcByte $script:Base200 0x11
    $l2 = Read-EcByte $script:Base200 0x12
    $l3 = Read-EcByte $script:Base200 0x13
    $tgtF2 = Read-EcByte $script:Base200 0x1D
    $tgtF1 = Read-EcByte $script:Base200 0x1F
    $f1 = (Read-EcByte $script:Base200 0x98) * 256 + (Read-EcByte $script:Base200 0x99)
    $f2 = (Read-EcByte $script:Base200 0xF8) * 256 + (Read-EcByte $script:Base200 0xF9)
    $modeCode = Read-EcByte $script:Base400 0xF8
    $fullSpd  = (Read-EcByte $script:Base400 0x5A) -eq 1
    $modeName = if ($script:CodeToMode.ContainsKey([int]$modeCode)) { $script:CodeToMode[[int]$modeCode] } else { "Unknown($modeCode)" }

    [pscustomobject]@{
        CPUT_S0     = [int]$s0
        CPUS_S1     = [int]$s1
        WLAS_S2     = [int]$s2
        CHIS_S3     = [int]$s3
        Levels      = @([int]$l0, [int]$l1, [int]$l2, [int]$l3)
        ActiveLevel = [int](@($l0,$l1,$l2,$l3) | Measure-Object -Maximum).Maximum
        TargetF1    = [int]$tgtF1 * 100
        TargetF2    = [int]$tgtF2 * 100
        Fan1RPM     = [int]$f1
        Fan2RPM     = [int]$f2
        ThermalMode = $modeName
        ModeCode    = [int]$modeCode
        FullSpeed   = $fullSpd
    }
}

function Get-EcCurveRawBytes {
    $bytes = New-Object byte[] 130
    for ($i = 0; $i -lt 130; $i++) {
        $bytes[$i] = Read-EcByte $script:Base800 $i
    }
    return ,$bytes
}

function Write-EcCurveRawBytes {
    param([byte[]]$Bytes)
    if ($Bytes.Length -ne 130) { throw "曲线表必须正好 130 字节（当前 $($Bytes.Length)）" }
    for ($i = 0; $i -lt 130; $i++) {
        Write-EcByte $script:Base800 $i $Bytes[$i]
    }
    # 回读校验
    for ($i = 0; $i -lt 130; $i++) {
        $rb = Read-EcByte $script:Base800 $i
        if ($rb -ne $Bytes[$i]) {
            throw ("校验失败 offset 0x{0:X2}: 写入 0x{1:X2} 读回 0x{2:X2}" -f $i, $Bytes[$i], $rb)
        }
    }
}

function Convert-ProfileToBytes {
    param($ProfileObj)
    if ($ProfileObj.levels.Count -ne 10) { throw "配置必须包含正好 10 个档位 (Level 0..9)" }
    $bytes = New-Object byte[] 130
    for ($r = 0; $r -lt 10; $r++) {
        $lv = $ProfileObj.levels[$r]
        if ([int]$lv.level -ne $r) { throw "档位序号不连续：期望 $r，实际 $($lv.level)" }
        $f2 = [int]$lv.f2; $f1 = [int]$lv.f1
        if ($f1 -lt 0 -or $f1 -gt 55 -or $f2 -lt 0 -or $f2 -gt 55) {
            throw "Level $r 转速超安全范围 (0..55)：F1=$f1 F2=$f2"
        }
        if ($r -ge 8 -and ($f1 -lt 35 -or $f2 -lt 35)) {
            throw "安全保护拒绝写入：高温兜底档 Level $r 转速过低 (F1=$f1, F2=$f2)，至少应 >= 35 (3500 RPM)"
        }
        if (($f1 -gt 0 -and $f1 -lt 18) -or ($f2 -gt 0 -and $f2 -lt 18)) {
            Write-Warning "Level $r 设定转速 F1=$f1 F2=$f2 低于 18 (1800 RPM)，本机风扇可能发生失速启停，建议设 0 或 >=18。"
        }
        $off = $r * 13
        $bytes[$off + 0]  = [byte]$r
        $bytes[$off + 1]  = [byte]$f2
        $bytes[$off + 2]  = [byte]$f1
        $bytes[$off + 3]  = [byte]$lv.up
        $bytes[$off + 4]  = [byte]$lv.dn
        $bytes[$off + 5]  = [byte]$lv.s0[0]; $bytes[$off + 6]  = [byte]$lv.s0[1]
        $bytes[$off + 7]  = [byte]$lv.s1[0]; $bytes[$off + 8]  = [byte]$lv.s1[1]
        $bytes[$off + 9]  = [byte]$lv.s2[0]; $bytes[$off + 10] = [byte]$lv.s2[1]
        $bytes[$off + 11] = [byte]$lv.s3[0]; $bytes[$off + 12] = [byte]$lv.s3[1]
    }
    return ,$bytes
}

function Show-EcFanStatus {
    $st = Get-EcFanStatus
    Write-Host "=== 雷神 aibook 15 EC 风扇实时状态 ===" -ForegroundColor Cyan
    Write-Host ("  四路温度 : CPUT(S0)={0,2}C | CPUS(S1)={1,2}C | WLAS(S2)={2,2}C | CHIS(S3)={3,2}C" -f $st.CPUT_S0, $st.CPUS_S1, $st.WLAS_S2, $st.CHIS_S3)
    Write-Host ("  四路档位 : L=[{0}] -> 当前生效 Level {1}" -f ($st.Levels -join ','), $st.ActiveLevel)
    Write-Host ("  风扇转速 : Fan1={0,4} RPM (目标 {1,4}) | Fan2={2,4} RPM (目标 {3,4})" -f $st.Fan1RPM, $st.TargetF1, $st.Fan2RPM, $st.TargetF2)
    Write-Host ("  模式状态 : 散热模式={0} | 强制满转={1}" -f $st.ThermalMode, $(if ($st.FullSpeed) { 'ON (5571 RPM)' } else { 'OFF' }))

    $raw = Get-EcCurveRawBytes
    Write-Host "`n=== 当前 EC RAM 10档曲线表 (0xFE0B0800..0x881) ===" -ForegroundColor Cyan
    Write-Host "  Lvl  Fan1  Fan2  [Up,Dn] |  CPUT(S0)   CPUS(S1)   WLAS(S2)   CHIS(S3)"
    for ($r = 0; $r -lt 10; $r++) {
        $o = $r * 13
        $mark = if ($r -eq $st.ActiveLevel) { '>' } else { ' ' }
        Write-Host ("{0} L{1}  {2,4}  {3,4}   [{4},{5}]   | {6,3}-{7,-3}C   {8,3}-{9,-3}C   {10,3}-{11,-3}C   {12,3}-{13,-3}C" -f `
            $mark, $raw[$o], ($raw[$o+2]*100), ($raw[$o+1]*100), $raw[$o+3], $raw[$o+4], `
            $raw[$o+5], $raw[$o+6], $raw[$o+7], $raw[$o+8], $raw[$o+9], $raw[$o+10], $raw[$o+11], $raw[$o+12])
    }
}

function Set-EcThermalMode {
    param(
        [ValidateSet('Balance','Performance','Geek','Quiet')][string]$ModeName,
        [switch]$ForceReload
    )
    $code = $script:ModeToCode[$ModeName]
    if ($ForceReload) {
        $cur = Read-EcByte $script:Base400 0xF8
        if ($cur -eq $code) {
            $tmpCode = if ($code -eq 2) { 1 } else { 2 }
            Write-EcByte $script:BaseB00 0x01 $tmpCode
            Write-EcByte $script:BaseB00 0x00 1
            Start-Sleep -Milliseconds 1200
        }
    }
    Write-EcByte $script:BaseB00 0x01 $code
    Write-EcByte $script:BaseB00 0x00 1
    # EC 及控制中心代理在切换散热模式后需要约 1.5-2.5 秒完成曲线表重载，等待稳定后再继续
    Start-Sleep -Milliseconds 2500
    $rb = Read-EcByte $script:Base400 0xF8
    Write-Host ("已切换散热模式 -> {0} (0x4F8回读={1}，EC已重载原厂曲线表)" -f $ModeName, $rb) -ForegroundColor Green
}

function Set-EcFullSpeed {
    param([bool]$On)
    Write-EcByte $script:BaseB00 0x02 $(if ($On) { 1 } else { 0 })
    Write-EcByte $script:BaseB00 0x00 2
    Start-Sleep -Milliseconds 300
    $rb = Read-EcByte $script:Base400 0x5A
    Write-Host ("强制满转 -> {0} (0x45A回读={1})" -f $(if ($On) { 'ON' } else { 'OFF' }), $rb) -ForegroundColor Yellow
}

function Save-EcCurveBackup {
    param([string]$Path = $BackupPath)
    $raw = Get-EcCurveRawBytes
    $st  = Get-EcFanStatus
    $obj = [pscustomobject]@{
        SavedAt  = (Get-Date -Format 'o')
        ModeCode = $st.ModeCode
        ModeName = $st.ThermalMode
        Bytes    = [int[]]$raw
    }
    $obj | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $Path -Encoding utf8NoBOM
    Write-Host "已备份当前 130 字节 EC 曲线表 -> $Path (模式=$($st.ThermalMode))" -ForegroundColor Green
}

function Restore-EcCurveBackup {
    param([string]$Path = $BackupPath)
    if (-not (Test-Path -LiteralPath $Path)) { throw "未找到备份文件：$Path" }
    $obj = Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json
    $codeToName = @{ 0 = 'Balance'; 1 = 'Performance'; 2 = 'Geek'; 3 = 'Quiet' }
    if ($null -ne $obj.ModeCode -and $codeToName.ContainsKey([int]$obj.ModeCode)) {
        $curMode = Read-EcByte $script:Base400 0xF8
        if ($curMode -ne [int]$obj.ModeCode) {
            Set-EcThermalMode -ModeName $codeToName[[int]$obj.ModeCode]
        }
    }
    $bytes = [byte[]]($obj.Bytes | ForEach-Object { [byte]$_ })
    Write-EcCurveRawBytes -Bytes $bytes
    Write-Host "已从备份恢复原厂散热模式与 130 字节曲线表 ($Path)" -ForegroundColor Green
}

function Get-ProfileConfig {
    if (-not (Test-Path -LiteralPath $ProfilePath)) { throw "找不到配置文件：$ProfilePath" }
    return (Get-Content -LiteralPath $ProfilePath -Raw -Encoding utf8 | ConvertFrom-Json)
}

function Apply-EcFanProfile {
    param([string]$ProfileName)
    $cfg = Get-ProfileConfig
    $pObj = $cfg.profiles.$ProfileName
    if (-not $pObj) {
        $avail = ($cfg.profiles.PSObject.Properties.Name) -join ', '
        throw "找不到预设 '$ProfileName'，可用预设：$avail"
    }
    if (-not (Test-Path -LiteralPath $BackupPath)) {
        Save-EcCurveBackup -Path $BackupPath
    }
    $switchedMode = $false
    if ($pObj.base_mode -and $script:ModeToCode.ContainsKey([string]$pObj.base_mode)) {
        $curMode = Read-EcByte $script:Base400 0xF8
        $wantMode = $script:ModeToCode[[string]$pObj.base_mode]
        if ($curMode -ne $wantMode) {
            Set-EcThermalMode -ModeName $pObj.base_mode
            $switchedMode = $true
        }
    }
    $bytes = Convert-ProfileToBytes -ProfileObj $pObj
    Write-EcCurveRawBytes -Bytes $bytes
    if ($switchedMode) {
        # 切换模式后二次延迟复检，防止控制中心延迟重载覆盖自定义曲线
        Start-Sleep -Milliseconds 1500
        $rbAfter = Get-EcCurveRawBytes
        $mismatch = $false
        for ($i = 0; $i -lt 130; $i++) { if ($rbAfter[$i] -ne $bytes[$i]) { $mismatch = $true; break } }
        if ($mismatch) {
            Write-EcCurveRawBytes -Bytes $bytes
        }
    }
    Write-Host ("已写入并校验预设 [{0}]：{1}" -f $ProfileName, $pObj.description) -ForegroundColor Green
    return ,$bytes
}

# 主入口（支持直接运行，也支持 dot-source 复用函数）
if ($MyInvocation.InvocationName -ne '.') {
    switch ($Action) {
        'ListProfiles' {
            $cfg = Get-ProfileConfig
            Write-Host "=== 可用预设 ($ProfilePath) ===" -ForegroundColor Cyan
            foreach ($prop in $cfg.profiles.PSObject.Properties) {
                Write-Host ("  - {0,-18} : {1}" -f $prop.Name, $prop.Value.description)
            }
        }
        'Status'    { Show-EcFanStatus }
        'Backup'    { Save-EcCurveBackup -Path $BackupPath }
        'Restore'   { Restore-EcCurveBackup -Path $BackupPath; Show-EcFanStatus }
        'SetMode'   { Set-EcThermalMode -ModeName $Mode -ForceReload:$ForceReload; Show-EcFanStatus }
        'FullSpeed' { Set-EcFullSpeed -On $Enable; Start-Sleep -Seconds 2; Show-EcFanStatus }
        'Apply'     {
            [void](Apply-EcFanProfile -ProfileName $Profile)
            Start-Sleep -Seconds 2
            Show-EcFanStatus
        }
        'Watch'     {
            $targetBytes = Apply-EcFanProfile -ProfileName $Profile
            Write-Host ("守护已启动：预设={0} | 轮询={1}s | 极速满转={2} | 按 Ctrl+C 退出" -f `
                $Profile, $IntervalSec, $(if ($TurboTemp -gt 0) { ">=${TurboTemp}C触发 / <=${TurboExitTemp}C退出" } else { "关闭" })) -ForegroundColor Cyan
            $hotHits = 0
            $turboActive = $false
            try {
                while ($true) {
                    Start-Sleep -Seconds $IntervalSec
                    # 1. 检测 EC 是否因休眠/切模式重置了 0xFE0B0800
                    $cur = Get-EcCurveRawBytes
                    $mismatch = $false
                    for ($i = 0; $i -lt 130; $i++) {
                        if ($cur[$i] -ne $targetBytes[$i]) { $mismatch = $true; break }
                    }
                    if ($mismatch) {
                        Write-EcCurveRawBytes -Bytes $targetBytes
                        Write-Host ("[{0}] 检测到 EC 曲线表被重置，已自动重刷 [{1}]" -f (Get-Date -Format 'HH:mm:ss'), $Profile) -ForegroundColor Yellow
                    }

                    # 2. 可选高温瞬时满转（绕过原生 120 RPM/s 缓升）
                    if ($TurboTemp -gt 0) {
                        $st = Get-EcFanStatus
                        if (-not $turboActive) {
                            if ($st.CPUT_S0 -ge $TurboTemp) {
                                $hotHits++
                                if ($hotHits -ge 3) {
                                    Set-EcFullSpeed -On $true
                                    $turboActive = $true
                                    Write-Host ("[{0}] CPU={1}C 连续达到 {2}C，已拉起 5571 RPM 瞬时满转" -f (Get-Date -Format 'HH:mm:ss'), $st.CPUT_S0, $TurboTemp) -ForegroundColor Red
                                }
                            } else {
                                $hotHits = 0
                            }
                        } else {
                            if ($st.CPUT_S0 -le $TurboExitTemp) {
                                Set-EcFullSpeed -On $false
                                $turboActive = $false
                                $hotHits = 0
                                Write-Host ("[{0}] CPU 降至 {1}C <= {2}C，已退出强制满转回归自定义曲线" -f (Get-Date -Format 'HH:mm:ss'), $st.CPUT_S0, $TurboExitTemp) -ForegroundColor Green
                            }
                        }
                    }
                }
            }
            finally {
                if ($turboActive) { Set-EcFullSpeed -On $false }
                if ($RestoreOnExit) { Restore-EcCurveBackup -Path $BackupPath }
                Write-Host "守护已退出。" -ForegroundColor Cyan
            }
        }
    }
}
