# 02. Core Ultra 7 155H 异构调度、H-EARtH 能效模型与全平台深层节能

本文总结了 Intel Core Ultra 7 155H（Meteor Lake-H，`6P + 8E + 2LP-E = 16C / 22T`）在 Windows 11 下的真实核心拓扑、电源方案底层陷阱、插电双模式设计、离电 H-EARtH 三阶能效实测数据、隐藏平台功耗漏点修复，以及硬件降压可行性调研结果。

---

## 一、Windows 11 下的 Meteor Lake-H 核心拓扑与电源 Overlay 陷阱

### 1. 系统仅暴露 2 个能效类（而非 3 类）
通过 `GetLogicalProcessorInformationEx` 实测确认，Windows 11 将 155H 划分为：
- **Efficiency Class 1（`PROCFREQMAX1` / `PERFEPP1` / `CPMINCORES1` / `CPMAXCORES1`）**：6 颗 Redwood Cove **P 核**（`CPU 0, 1, 10..19`，12 线程）
- **Efficiency Class 0（`PROCFREQMAX` / `PERFEPP` / `CPMINCORES` / `CPMAXCORES`）**：8 颗 Intel 4 **E 核**（`CPU 2..9`） + 2 颗 SoC Tile **LP-E 核**（`CPU 20, 21`），共 10 核 10 线程
- **关键推论**：在 Class 0 内部，Windows 停放逻辑按序优先停放末端的 2 颗 LP-E 核，因此 **`CPMAXCORES = 80` + `HETEROCONTAINMENTPOLICY = 0`** 可以精准停放 `CPU 20, 21`（LP-E）同时保留全部 8 颗 Intel 4 E 核！

### 2. 突破 Windows 11 原生「平衡」方案的 Overlay 屏蔽
Windows 11 原生平衡方案（`381b4222-...`）会强制挂接电源滑块 Overlay（`961cc777-...`），导致通过 `powercfg` 写入的 `PROCFREQMAX1`、`PERFEPP` 等参数被静默覆盖。
- **正确解法**：从高性能基座（`8c5e7fda-...`）克隆创建独立电源方案 **`雷神CPU能效优化`**，解除 Overlay（`PowerGetEffectiveOverlayScheme = 00000000`）；
- **避坑要点**：绝对不能直接沿用高性能基座的默认参数！高性能基座默认将 `PROCTHROTTLEMIN2=100%`、`PERFEPP2=0%`、`HETEROINCREASETHRESHOLD=254`，会导致轻载时 P 核锁死高频空烧 50W。本项目在创建方案时将所有基础升降频、休眠与异构参数完整同步回平衡基座，再按场景精准覆写。

---

## 二、插电（AC）双模式与动态「短爆发不限频 <-> 长载多核甜点」引擎

插电两个模式均结合 **`MCHBAR 0xFEDC593C` 实时 5 秒均功监测** 与 Win32 `PowrProf.dll` (`PowerWriteACValueIndex` + `PowerSetActiveScheme`) 毫秒级无感切频，实现 **短突发/单核 100% 不限频直冲 `4.8 GHz`**，同时在持续多核满载超过 `10 秒` 时自动切入电压-频率甜点区（避开高压悬崖与 `102°C` 降频墙），负载结束 5 秒内自动解锁回 `4.8 GHz`；守护每 15 秒自动校正 `MCHBAR PL1/PL2` 防止睡眠唤醒漂移。

| 维度 | 插电模式 1：峰值性能版 (`desktop_perf`) | 插电模式 2：均衡静音日用版 (`stockfan_aggressive`) |
|---|---|---|
| **风扇策略** | `smart_quiet`（`≤54°C` 停转、日常 `1800–3100 RPM`，重载取消封顶直冲 **`5300/5300 RPM`**） | **`quiet_continuous` 常转静音微风**（**永不停转**：`1800/2000` 起底，**`≤92°C` 全程压在 `< 3500 RPM` 安静区**，极端高热保留 `5300` 安全上限） |
| **功耗墙 (`PL1 / PL2`)** | **`PL1 = 72W / PL2 = 90W`**（5s 漂移守卫） | **`PL1 = 40W / PL2 = 55W`**（`PL2` 落在 `50–60W`，5s 漂移守卫防 EC/IPF 覆写） |
| **短突发 / 单核爆发** | **完全不限频 (`4.8 GHz / 3.8 GHz`)** | **完全不限频 (`4.8 GHz / 3.8 GHz`)** |
| **长载多核动态限频** | 连续 `10s` `PkgW ≥ 50W` → **`P ≤ 4.0 GHz / E ≤ 3.2 GHz`**（回落 `≤ 36W` 秒解锁） | 连续 `10s` `PkgW ≥ 34W` → **`P ≤ 3.4 GHz / E ≤ 2.7 GHz`**（回落 `≤ 24W` 秒解锁） |
| **调度与 EPP / 停放** | `SCHED=5` / `SHORTSCHED=2` / `EPP=25%` / 常驻 1 颗 P 核 (`17%`) | `SCHED=5` / `SHORTSCHED=2` / `EPP=32%` / **空闲 P 核 `0%` 休眠** |
| **LP-E 策略** | 轻量无界面后台服务固定到 LP-E (`0x300000`) | **LP-E 彻底不启动**：`HETEROCONTAINMENT=0` + `CPMAXCORES=80%` 停放 LP-E + 全进程锁在 6P+8E (`0x0FFFFF`) |
| **适用人群** | 插电追求峰值性能与最大持续多核吞吐（剪辑/编译/重度计算） | 插电均衡日用，要求风扇低速常转降温且安静 (`<3500 RPM`)、不启 LP-E、瞬时丝滑且多核不拉胯 |

---

## 三、离电（DC）H-EARtH 三阶最佳能耗架构

笔记本续航看的是完成任务烧掉的**总能量（焦耳 `J` / 瓦时 `Wh`）**：
$$E_{\text{total}} = \int \bigl(P_{\text{core}}(t) + P_{\text{uncore/SoC}}(t) + P_{\text{platform}}\bigr)\,dt$$

此前我们尝试过“离电强行停放全部 P 核、前台全锁 8×E 核”的直觉方案，但在本机通过 `MCHBAR` 真实能耗计数器（`0xFEDC593C`，精度 `1/16384 J`）叠加 `+7W` 平台底座实测后，发现了**显著的 H-EARtH（Energy-Aware Race to Halt）效应**：
- **单核突发（`1T` 固定工作量）**：硬锁 `LP-E (2.4G)` 耗 **`21.3 J`**，硬锁 `E 核 (2.4G)` 耗 **`16.4 J`**，而放行到甜点 **`P 核 (3.5G)`** 仅耗 **`11.2 J`**（耗时缩短、整机省电 **`32%`**！）；而不限频冲 `4.8G` 虽总能相近（`11.3 J`），瞬时功率却暴涨 `+50%` 易引风扇与电池压降。
- **并行中载（`4T` 固定工作量）**：`4×E 核 (2.4–2.6G)` 仅耗 **`28.3–28.6 J`**，显著优于 `4×P 核 (3.0G)` 的 `31.0 J`。

因此最终离电方案重构为 **H-EARtH 三阶协同**：
1. **第一阶（极轻载 / 待机 / 视频 / 后台）**：开启 **`HETEROCONTAINMENT = 1`**（LP-E 低功耗岛），常驻后台继续驻留 `LP-E (0x300000)` 并自动加装 Win11 内核级 **`EcoQoS + IGNORE_TIMER_RESOLUTION`**，让 Compute Tile（6P+8E+Ring+L3）完整断电休眠；空闲时 P 核实测负载 **`0%`**。
2. **第二阶（持续多线程并行）**：8× Intel 4 E 核甜点限频 **`≤ 2.5 GHz`（`EPP=75%`）**，切掉 `3.0–3.8 GHz` 高压悬崖。
3. **第三阶（单核突发 / 重度 JS / AVX）**：全部前台进程保持 22 核开放交给 Intel Thread Director（`SCHED=5/5, HETEROPOLICY=4`），按需秒唤醒甜点 **`P 核 ≤ 3.3 GHz`（`EPP=65%`）**快算快睡，算完立刻回落 `0%` 断电停放；配合 **`PL1=18W / PL2=28W`** 与内置 2.8K / 外接屏 **`120 Hz`** 高刷保流畅。

---

## 四、全平台隐藏功耗漏点排查与修复（实机 `powercfg /qh` 审计）

克隆自高性能基座后，我们通过逐项扫描所有隐藏子组，发现了 **5 组实际造成 `2–5 W` 偷电的硬件项**并已在 `雷神CPU能效优化.ps1` 中自动修复：

1. **双 1 TB NVMe 深度休眠解锁（最大收益）**：本机双盘（`SSSTC CL6` + `HYV1TBX3 Pro`）原先的 `Secondary NVMe Latency Tolerance = 0 ms`、`Primary = 10 ms`，导致副盘永不进 `PS3/PS4`、主盘被挡在 `PS4`（5 mW）外，并阻塞 CPU 进深度封装休眠 `PC8/PC10`。已改为 DC `50ms / 100ms`、空闲超时 `50ms / 500ms`（AC 亦设温和 `15ms / 50ms` + `ASPM=1` 降低待机机身温热）。
2. **设备空闲策略与 USB/视频节能**：修复 `DEVICEIDLE = 1`（启用音频/控制器 `RTD3/D3cold`）、`USB Setting IOC on all TDs = 0`（合并 USB 中断减少唤醒）、`播放视频时 = 2`（优先走低功耗 SoC 媒体引擎）。
3. **现代待机 `S0ix` 断网防偷跑**：离电 `CONNECTIVITYINSTANDBY = 0`，根治合盖放包里发烫与一夜掉电 10–15%。
4. **Windows 11 无变暗自动节能模式**：`ESBRIGHTNESS = 100%`（**绝不自动调暗屏幕**）+ `ESPOLICY = 1` + `ESBATTTHRESHOLD = 100%`（一拔电立即冻结 Windows Update、云盘同步、UWP 后台与透明特效）。
5. **内核级 `EcoQoS` + 屏蔽 1ms 时钟请求**：实机 `NtQueryTimerResolution` 检测到常驻后台把全局时钟精度拉死在 `1.000 ms`（1000 次/秒唤醒）；守护在离电时自动对 LP-E 后台调用 Win32 `SetProcessInformation(ProcessPowerThrottling)` 写入 `0x5 (EXECUTION_SPEED | IGNORE_TIMER_RESOLUTION)`，插电自动还原。

---

## 五、附：CPU 硬件降压可行性调研结论（供后来者避坑）

经实机只读探测 MSR、PCI ECAM、16 MB BIOS ROM 导出、HII IFR 解析与 PEI 固件 `PeiCpuPolicyUpdate` 反汇编核实：
1. **传统软件 FIVR 降压（`MSR 0x150` / ThrottleStop / XTU）不可行**：`MSR 0x194 = 0x00100000`（`OC_BINS = 0` 且 `OC_LOCK = 1`），非 HX 版 Meteor Lake-H 硬件熔丝已关闭 OC Mailbox，BIOS 中超频菜单亦在编译期被移除。
2. **UEFI NVRAM `CpuSetup` VR 参数**：`IA AC/DC Loadline`、`VMAX`、`IA CEP` 虽保留在 PEI 流程中，但 Meteor Lake 含片上 DLVR 且雷神无官方救砖 BIOS 包，调参过激有无法 POST 需拆机清 CMOS / 编程器风险，收益亦有限（约 3–6°C），因此本项目坚持采用**零变砖风险的软硬协同能效与甜点限频方案**。
