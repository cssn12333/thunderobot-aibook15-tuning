<#
.SYNOPSIS
    雷神 aibook 15 (Core Ultra 7 155H) LP-E 后台分流与离电纯 E 核锁定工具
.DESCRIPTION
    Core Ultra 7 155H 核心拓扑与掩码：
      - 0x300000 : CPU 20, 21       — SoC Tile 2 颗 LP-E 核（插电时当专属后台协处理器，隔离聊天/代理/同步/远控）
      - 0x0003FC : CPU 2..9         — Compute Tile 8 颗 Intel 4 E 核（实测纯算力能效比最高，离电时关闭 LP-E 全锁于此）
      - 0x0FFFFF : CPU 0..19        — Compute Tile 6P+8E（共享 24MB L3，适合锁定吃延迟的前台游戏）
      - 0x3FFFFF : CPU 0..21        — 全 22 逻辑核心（默认）

    本工具支持：
      - Offload    : 插电模式——先将曾被锁在 E 核的前台进程恢复全 22 核，再把名单后台进程迁入 LP-E (0x300000)
      - LockEOnly  : 离电纯 E 核模式——清空 LP-E (0x300000) 占用，将所有可访问用户进程锁到 8 颗 E 核 (0x0003FC)，让 LP-E 彻底停放
      - Watch      : 轻量守护，持续维护名单进程分流到 LP-E
      - PinCompute : 将指定前台游戏/重度程序锁定在 Compute Tile (0x0FFFFF, 6P+8E)
      - Status     : 查看已隔离到 LP-E / 纯 E 核 / Compute Tile 的进程，并采样三类核心实时负载
      - Restore    : 一键恢复所有被修改亲和性的进程回到全 22 线程 (0x3FFFFF)
.EXAMPLE
    pwsh -NoProfile -File .\雷神LPE后台分流.ps1 -Action Offload
    pwsh -NoProfile -File .\雷神LPE后台分流.ps1 -Action LockEOnly
    pwsh -NoProfile -File .\雷神LPE后台分流.ps1 -Action Status
    pwsh -NoProfile -File .\雷神LPE后台分流.ps1 -Action Restore
#>
[CmdletBinding()]
param(
    [ValidateSet('Offload', 'LockEOnly', 'Status', 'Watch', 'PinCompute', 'Restore')]
    [string]$Action = 'Status',

    [string[]]$ProcessName,
    [int]$IntervalSec = 10,
    [switch]$Quiet,
    [string]$ConfigPath = (Join-Path $PSScriptRoot 'lpe_offload.json')
)

$ErrorActionPreference = 'Stop'

$script:MaskLpe     = [IntPtr]0x300000   # CPU 20, 21 (2x LP-E on SoC Tile)
$script:MaskEOnly   = [IntPtr]0x0003FC   # CPU 2..9   (8x Intel 4 E-cores on Compute Tile)
$script:MaskCompute = [IntPtr]0x0FFFFF   # CPU 0..19  (6P + 8E on Compute Tile)
$script:MaskAll     = [IntPtr]0x3FFFFF   # CPU 0..21  (All 22 logical CPUs)

function Load-Config {
    if (-not (Test-Path -LiteralPath $ConfigPath)) {
        throw "找不到 LP-E 分流配置文件：$ConfigPath"
    }
    return (Get-Content -LiteralPath $ConfigPath -Raw -Encoding utf8 | ConvertFrom-Json)
}

function Apply-LpeOffload {
    param([switch]$IsQuiet)
    $cfg = Load-Config
    $denySet = @{}
    foreach ($n in $cfg.never_offload) { $denySet[$n.ToLowerInvariant()] = $true }

    $targets = @()
    if ($ProcessName -and $ProcessName.Count -gt 0) {
        $targets = $ProcessName
    } else {
        $targets = $cfg.offload_processes
    }
    $targetSet = @{}
    foreach ($n in $targets) { $targetSet[$n.ToLowerInvariant()] = $true }

    # 若之前切过离电纯 E 核模式 (0x0003FC)，先把非后台名单进程恢复回全 22 核 (0x3FFFFF)
    $unlocked = 0
    if (-not ($ProcessName -and $ProcessName.Count -gt 0)) {
        foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {
            try {
                if ($p.ProcessorAffinity.ToInt64() -eq $script:MaskEOnly.ToInt64() -and
                    (-not $targetSet.ContainsKey($p.Name.ToLowerInvariant()))) {
                    $p.ProcessorAffinity = $script:MaskAll
                    $unlocked++
                }
            } catch {}
        }
    }

    $moved = @()
    $already = @()
    $denied = @()

    foreach ($name in $targets) {
        if ($denySet.ContainsKey($name.ToLowerInvariant())) { continue }
        $procs = Get-Process -Name $name -ErrorAction SilentlyContinue
        foreach ($p in $procs) {
            try {
                $cur = $p.ProcessorAffinity.ToInt64()
                if ($cur -eq $script:MaskLpe.ToInt64()) {
                    $already += $p
                    continue
                }
                $p.ProcessorAffinity = $script:MaskLpe
                $moved += $p
            } catch {
                $denied += $p
            }
        }
    }

    if (-not $IsQuiet) {
        Write-Host "`n=== 插电 LP-E 后台分流执行结果 (目标掩码 0x300000 = CPU 20, 21) ===" -ForegroundColor Cyan
        if ($unlocked -gt 0) {
            Write-Host ("  已将 {0} 个从离电纯 E 核模式切回的前台进程解锁回全 22 核 (0x3FFFFF)" -f $unlocked) -ForegroundColor Cyan
        }
        if ($moved.Count -gt 0) {
            Write-Host ("  新分流到 LP-E ({0} 个进程):" -f $moved.Count) -ForegroundColor Green
            $moved | Sort-Object CPU -Descending | ForEach-Object {
                Write-Host ("    [OK  ] {0,-26} PID={1,6} 累计CPU={2,6:F1}s  内存={3,4:F0}MB" -f $_.Name, $_.Id, $_.CPU, ($_.WorkingSet64/1MB))
            }
        }
        if ($already.Count -gt 0) {
            Write-Host ("  已在 LP-E 运行 ({0} 个进程): {1}" -f $already.Count, (($already | ForEach-Object { "$($_.Name)($($_.Id))" }) -join ', ')) -ForegroundColor DarkGreen
        }
        if ($denied.Count -gt 0) {
            Write-Host ("  需管理员权限跳过 ({0} 个进程): {1}" -f $denied.Count, (($denied | ForEach-Object { "$($_.Name)($($_.Id))" }) -join ', ')) -ForegroundColor Yellow
            Write-Host "    提示：若想把这些系统/提权后台进程也分流到 LP-E，以管理员身份运行本脚本即可。" -ForegroundColor DarkYellow
        }
        if ($moved.Count -eq 0 -and $already.Count -eq 0 -and $denied.Count -eq 0) {
            Write-Host "  当前没有运行中的名单后台进程（可在 lpe_offload.json 中添加你的常驻软件名）。" -ForegroundColor DarkGray
        }
    }
    return [pscustomobject]@{ Moved = $moved; Already = $already; Denied = $denied; Unlocked = $unlocked }
}

function Apply-LockEOnly {
    param([switch]$IsQuiet)
    # 离电关闭 LP-E：把所有可访问的用户进程以及曾被管理员分流到 LP-E (0x300000) 的后台服务，统一迁至 8 颗 Intel 4 E 核 (0x0003FC = CPU 2..9)
    $movedCount = 0
    $fromLpe = 0
    $already = 0
    $deniedLpe = @()
    $cfg = Load-Config
    $offloadSet = @{}
    foreach ($n in $cfg.offload_processes) { $offloadSet[$n.ToLowerInvariant()] = $true }
    $skipNames = @('System','Idle','Registry','smss','csrss','wininit','services','lsass','winlogon','dwm','audiodg','svchost','MsMpEng','MpDefenderCoreService','SecurityHealthService','LsaIso')
    foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {
        $isOffloadTarget = $offloadSet.ContainsKey($p.Name.ToLowerInvariant())
        if (($p.Name -in $skipNames) -and (-not $isOffloadTarget)) { continue }
        try {
            $cur = $p.ProcessorAffinity.ToInt64()
            if ($cur -eq $script:MaskEOnly.ToInt64()) {
                $already++
                continue
            }
            if ($cur -eq $script:MaskLpe.ToInt64()) { $fromLpe++ }
            $p.ProcessorAffinity = $script:MaskEOnly
            $movedCount++
        } catch {
            if ($isOffloadTarget) { $deniedLpe += $p }
        }
    }
    if (-not $IsQuiet) {
        Write-Host "`n=== 离电纯 E 核模式已生效 (目标掩码 0x0003FC = CPU 2..9, LP-E 彻底停放) ===" -ForegroundColor Cyan
        Write-Host ("  本次锁定到 8 颗 E 核: {0} 个进程（其中从 LP-E 迁出 {1} 个），已在 E 核: {2} 个" -f $movedCount, $fromLpe, $already) -ForegroundColor Green
        if ($deniedLpe.Count -gt 0) {
            Write-Host ("  需管理员权限迁出 LP-E ({0} 个系统服务): {1}" -f $deniedLpe.Count, (($deniedLpe | ForEach-Object { "$($_.Name)($($_.Id))" }) -join ', ')) -ForegroundColor Yellow
        }
        Write-Host "  提示：重新插电后运行 Offload 或 1_一键开启_智能插电优化_推荐.bat 即可自动解锁全核并重开 LP-E 后台分流。" -ForegroundColor DarkGray
    }
    return [pscustomobject]@{ MovedCount = $movedCount; FromLpe = $fromLpe; Already = $already; DeniedLpe = $deniedLpe }
}

function Pin-ToComputeTile {
    if (-not $ProcessName -or $ProcessName.Count -eq 0) {
        throw "PinCompute 需要通过 -ProcessName 指定至少一个进程名（不含 .exe），例如 -ProcessName chrome"
    }
    Write-Host "`n=== 前台进程锁定 Compute Tile (0x0FFFFF = 6P+8E, 避开无 L3 的 LP-E) ===" -ForegroundColor Cyan
    foreach ($name in $ProcessName) {
        $procs = Get-Process -Name $name -ErrorAction SilentlyContinue
        if (-not $procs) {
            Write-Host ("  [MISS] 未找到运行中的进程: {0}" -f $name) -ForegroundColor DarkGray
            continue
        }
        foreach ($p in $procs) {
            try {
                $p.ProcessorAffinity = $script:MaskCompute
                Write-Host ("  [OK  ] {0,-26} PID={1,6} -> 0x0FFFFF (6P+8E 专属)" -f $p.Name, $p.Id) -ForegroundColor Green
            } catch {
                Write-Host ("  [DENY] {0,-26} PID={1,6} (需要管理员权限)" -f $p.Name, $p.Id) -ForegroundColor Yellow
            }
        }
    }
}

function Restore-AllAffinity {
    $restored = @()
    foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {
        try {
            $m = $p.ProcessorAffinity.ToInt64()
            if ($m -eq $script:MaskLpe.ToInt64() -or $m -eq $script:MaskEOnly.ToInt64() -or $m -eq $script:MaskCompute.ToInt64()) {
                $p.ProcessorAffinity = $script:MaskAll
                $restored += $p
            }
        } catch {}
    }
    Write-Host ("`n[已恢复] 共将 {0} 个进程恢复为全 22 线程调度 (0x3FFFFF)" -f $restored.Count) -ForegroundColor Green
    if ($restored.Count -gt 0 -and $restored.Count -le 25) {
        $restored | ForEach-Object { Write-Host ("  - {0} (PID={1})" -f $_.Name, $_.Id) }
    }
}

function Show-LpeStatus {
    $lpeList = @()
    $eOnlyCount = 0
    $compList = @()
    foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {
        try {
            $m = $p.ProcessorAffinity.ToInt64()
            if ($m -eq $script:MaskLpe.ToInt64()) { $lpeList += $p }
            elseif ($m -eq $script:MaskEOnly.ToInt64()) { $eOnlyCount++ }
            elseif ($m -eq $script:MaskCompute.ToInt64()) { $compList += $p }
        } catch {}
    }

    $counters = @(
        '\Processor Information(0,0)\% Processor Utility',
        '\Processor Information(0,10)\% Processor Utility',
        '\Processor Information(0,12)\% Processor Utility',
        '\Processor Information(0,2)\% Processor Utility',
        '\Processor Information(0,3)\% Processor Utility',
        '\Processor Information(0,20)\% Processor Utility',
        '\Processor Information(0,21)\% Processor Utility'
    )
    $s = (Get-Counter -Counter $counters -SampleInterval 1 -MaxSamples 2 -ErrorAction SilentlyContinue).CounterSamples | Select-Object -Last 7
    Write-Host "`n=== LP-E / E 核分流与负载实时状态 ===" -ForegroundColor Cyan
    if ($s -and $s.Count -eq 7) {
        $pAvg = [Math]::Round(($s[0].CookedValue + $s[1].CookedValue + $s[2].CookedValue) / 3.0, 1)
        $eAvg = [Math]::Round(($s[3].CookedValue + $s[4].CookedValue) / 2.0, 1)
        $lp20 = [Math]::Round($s[5].CookedValue, 1)
        $lp21 = [Math]::Round($s[6].CookedValue, 1)
        Write-Host ("  三类核实时负载 : P核抽样均载={0}% | E核抽样均载={1}% | LP-E(CPU20)={2}% / LP-E(CPU21)={3}%" -f $pAvg, $eAvg, $lp20, $lp21)
    }

    # 优先读取管理员守护导出的完整快照（包含普通权限看不到的 SYSTEM/提权服务）
    $stateFile = Join-Path $PSScriptRoot 'daemon_state.json'
    $usedSnapshot = $false
    if (Test-Path -LiteralPath $stateFile) {
        try {
            $st = Get-Content -LiteralPath $stateFile -Raw -Encoding utf8 | ConvertFrom-Json
            $ageSec = ([DateTime]::Now - [DateTime]::Parse($st.updated_at)).TotalSeconds
            if ($ageSec -lt 60) {
                $usedSnapshot = $true
                Write-Host ("  管理员守护完整快照 ({0} | 模式={1} | 刷新率={2}Hz):" -f $st.updated_at, $st.mode, $st.refresh_hz) -ForegroundColor DarkCyan
                Write-Host ("  已托管至 LP-E (0x300000) 的后台进程: {0} 个（含提权/系统服务）" -f $st.lpe_count) -ForegroundColor Yellow
                foreach ($it in @($st.lpe_processes)) {
                    Write-Host ("    - {0,-28} PID={1,6} 累计CPU={2,6:F1}s  内存={3,4:F0}MB" -f $it.Name, $it.Pid, $it.CpuS, $it.MB)
                }
                if ($st.e_only_count -gt 0) {
                    if ($st.power_state -eq 'AC') {
                        Write-Host ("  已锁 6P+8E 算力芯片 (0x0FFFFF, LP-E零负载) 的进程: {0} 个" -f $st.e_only_count) -ForegroundColor Green
                    } else {
                        Write-Host ("  当前锁定纯 E 核 (0x0003FC, CPU 2..9) 的前台进程: {0} 个 (离电省电模式)" -f $st.e_only_count) -ForegroundColor Green
                    }
                }
            }
        } catch {}
    }

    if (-not $usedSnapshot) {
        Write-Host ("  已隔离到 LP-E (0x300000) 的进程: {0} 个" -f $lpeList.Count) -ForegroundColor Yellow
        if ($lpeList.Count -gt 0) {
            $lpeList | Sort-Object CPU -Descending | ForEach-Object {
                Write-Host ("    - {0,-26} PID={1,6} 累计CPU={2,6:F1}s  内存={3,4:F0}MB" -f $_.Name, $_.Id, $_.CPU, ($_.WorkingSet64/1MB))
            }
        }
        if ($eOnlyCount -gt 0) {
            Write-Host ("  当前锁定纯 E 核 (0x0003FC, CPU 2..9) 的进程: {0} 个 (离电关闭 LP-E 模式)" -f $eOnlyCount) -ForegroundColor Green
        }
    }
    if ($compList.Count -gt 0 -and (-not ($usedSnapshot -and $st.power_state -eq 'AC' -and $st.e_only_count -gt 0))) {
        Write-Host ("  已锁定 Compute Tile (0x0FFFFF) 的前台进程: {0} 个" -f $compList.Count) -ForegroundColor Green
        if ($compList.Count -le 15) {
            $compList | ForEach-Object { Write-Host ("    - {0} (PID={1})" -f $_.Name, $_.Id) }
        }
    }
}

switch ($Action) {
    'Offload' {
        $r = Apply-LpeOffload -IsQuiet:$Quiet
        if (-not $Quiet) {
            Show-LpeStatus
        } elseif ($r.Moved.Count -gt 0 -or $r.Unlocked -gt 0) {
            Write-Host ("[{0}] 插电 LP-E 同步: 解锁前景 {1} 个, 新分流 LP-E: {2}" -f (Get-Date -Format 'HH:mm:ss'), $r.Unlocked, (($r.Moved | ForEach-Object { "$($_.Name)($($_.Id))" }) -join ', ')) -ForegroundColor Green
        }
    }
    'LockEOnly' {
        $r = Apply-LockEOnly -IsQuiet:$Quiet
        if (-not $Quiet) {
            Show-LpeStatus
        } elseif ($r.MovedCount -gt 0) {
            Write-Host ("[{0}] 离电纯 E 核同步: 新增锁定 {1} 个进程至 CPU 2..9 (从 LP-E 迁出 {2} 个)" -f (Get-Date -Format 'HH:mm:ss'), $r.MovedCount, $r.FromLpe) -ForegroundColor Cyan
        }
    }
    'Status'     { Show-LpeStatus }
    'PinCompute' { Pin-ToComputeTile }
    'Restore'    { Restore-AllAffinity }
    'Watch' {
        Apply-LpeOffload | Out-Null
        Write-Host ("`n进入 LP-E 后台分流守护模式（间隔 {0}s，新启动名单后台进程自动归入 CPU 20,21；按 Ctrl+C 退出）" -f $IntervalSec) -ForegroundColor Cyan
        while ($true) {
            Start-Sleep -Seconds $IntervalSec
            $r = Apply-LpeOffload -IsQuiet
            if ($r.Moved.Count -gt 0) {
                Write-Host ("[{0}] 新分流到 LP-E: {1}" -f (Get-Date -Format 'HH:mm:ss'), (($r.Moved | ForEach-Object { "$($_.Name)($($_.Id))" }) -join ', ')) -ForegroundColor Green
            }
        }
    }
}
