# 交接文档：SystemMonitor 面板启动 RustingStrata 引擎即 `exit code 5`

> 编写：2026-12-18 19:25 ｜ 修订①：19:45（并入 r52 审核） ｜ **修订②：20:03（并入 r53 验收 + r54 三处修复）**
> 项目根目录：`C:\Users\Administrator\WorkBuddy\2026-10-25-00-16-28\system-monitor`
> 当前包：`release-r54`（含全部已列修复，**根因未除**：拦截仍在成段出现）

---

## 0. 一句话结论（TL;DR）

**在 SystemMonitor 面板里点「加载所选 (serve)」→ `RustingStrata` 进程 120~750 ms 内以退出码 `5` 死掉、一行日志都没写。**

已证实**问题不在引擎**：同一份 exe、同一组参数、同一段 `ProcessStartInfo`，从 bash / PowerShell / 独立复刻程序启动都正常（11 秒加载完模型）。
**在面板里连 `cmd.exe /c echo` 都会以 `code 5` 在 ~130 ms 退出**——凡「面板进程创建的子进程」都会被瞬间终止。
故障**间歇成段**：18:05–18:58、19:55 正常；15:20–17:23、18:36、19:05–19:15、19:43、**20:02–20:03** 失败。

**截至 20:03 的进度**：

- ✅ 启动诊断（`strata-launch.log`）+ 重试逻辑打磨完：真实存活时间、阈值 2.5s、6 次尝试 + 退避 3/5/8/15/30s（累计 61s）、MTP 降级不占重试次数、取消语义正确、CS0197 已清。
- ✅ 好时段实测（19:55，r53）：从面板点加载 → 11.5 s `loaded Qwen4-35B-A3B-UD-IQ4_XS`，`/v1/models` 正常。
- ❌ 坏时段实测（20:02–20:03，r54）：6 次尝试按 3/5/8/15/30s 正好走完，**全灭**（134/120/123/132/476/121 ms，全 code 5、0 行）。拦截段可长达 40+ 分钟，重试救不了。
- 📋 **唯一未解**：谁在杀面板的子进程（最大嫌疑：亚信 OfficeScan 的行为/程序管控）。

---

## 1. 当前运行状态（截至 20:03）

- **面板正在跑 `release-r54\SystemMonitor.exe`**（PID 19204，20:00 由实测启动）。
  - 界面：红条「`RustingStrata 进程已退出（code 5，存活 121ms，输出 0 行），详见 strata-launch.log`」，engine=False。
- 引擎**未运行**；`127.0.0.1:8086` 无监听。
- 桌面快捷方式 `SystemMonitor.exe.lnk`：**已不存在**（19:52 之后被移走/删除；用户 Desktop 与 Public Desktop 均未找到）——目前没有快捷方式要改；若重建请指向 `release-r54`。
- 引擎 exe 完好：`%LOCALAPPDATA%\Programs\RustingStrata\rustingstrata.exe`（34,848,256 B，`--version` → `1.8.6`）；同目录 `rustingstrata.exe.old`（34,245,120 B，旧版备份，勿动）。
- 源码未提交（HEAD = `ac099c9 … 出包 r49`）：
  ```
  M  src/SystemMonitor.Core/Diagnostics/AppLog.cs
  M  src/SystemMonitor/Services/EngineControlService.cs
  ?? src/SystemMonitor.Core/Engines/EngineStartup.cs
  ?? src/SystemMonitor.Tests/EngineStartupTests.cs
  ?? HANDOFF-20261218-engine-exit5.md
  ```
- 包沿革（都在 `system-monitor\` 下）：

  | 包 | 大小 (B) | SHA256 | 说明 |
  |---|---|---|---|
  | r51 | 164,966,409 | `762dc275…46d258` | 小墨诊断版（重试判定 bug） |
  | r52 | 164,971,017 | `a8e9b636…fee4b5` | 接手人：重试修复 |
  | r53 | 164,971,017 | `cd05f9b6…96d3f68` | 接手人加取消语义；**小墨代发**（19:54） |
  | **r54** | **164,971,529** | **`ae640fdd38e2faba474e74ba09f4cb80b175c1def4424ee04ce5c7210c2acca1`** | **小墨改完三处**（20:00）；当前最新 |

---

## 2. 环境

- Windows 11，主机名 `FANGMY`，管理员账户（High 完整性）
- GPU：RTX 3080 Laptop 16G（sm_86）；CUDA 正常
- 模型：`E:\Strata-Models\Qwen4-35B-A3B\Qwen4-35B-A3B-UD-IQ4_XS-00001-of-00002.gguf`
- 引擎：`rustingstrata 1.8.6`（Rust 原生），`--addr 127.0.0.1:8086`
- 机器上装了 **亚信安全防毒墙网络版（OfficeScan Client）**：`C:\Program Files\Asiainfo Security\OfficeScan Client`
  - 服务 `tmlisten` 运行中；`tmccsf` 停止；进程 `PccNTMon` / `TmListen` / `NTRtScan` / `MalDetect` 等
- 面板：.NET 8 WPF，`PublishSingleFile` + `self-contained`（约 165 MB），`app.manifest` 声明 `requireAdministrator`。

### 面板启动引擎时的完整参数（写死，勿改）

```
exe:  C:\Users\Administrator\AppData\Local\Programs\RustingStrata\rustingstrata.exe
cwd:  E:\Strata-Models
args: serve --gpu --model "E:\Strata-Models\Qwen4-35B-A3B\Qwen4-35B-A3B-UD-IQ4_XS-00001-of-00002.gguf"
      --ctx 524288 --kv q8 --mtp 1 --threads 4 --addr 127.0.0.1:8086
      --alias "Qwen4-35B-A3B-UD-IQ4_XS"
      --usage-log "C:\Users\Administrator\AppData\Local\SystemMonitor\logs\strata-usage.jsonl"
```

`ProcessStartInfo`：`UseShellExecute=false`、`CreateNoWindow=true`、`RedirectStandardOutput/Error=true`、UTF-8；移除 6 个代理环境变量（`HTTPS_PROXY/HTTP_PROXY/ALL_PROXY` 及小写）。

---

## 3. 症状（用户看到的）

1. 「模型引擎」页选 `Qwen4-35B-A3B-UD-IQ4_XS` → 点「加载所选 (serve)」→ 「确认切换」。
2. 坏时段：先自动重试（界面「进程早退…Ns 后重试（n/6）…」），6 次都失败后红条：
   **`RustingStrata 进程已退出（code 5，存活 xxx ms，输出 0 行），详见 strata-launch.log`**
   （r49/r51 旧文案是 `...（code 5），详见日志目录`）
3. `strata-serve.log` 那一轮**无新增**。

---

## 4. 如何复现

启动 `release-r54\SystemMonitor.exe` →「模型引擎」→ 点「加载所选」→「确认切换」。

> 面板可能缩在托盘（`MainWindowHandle=0`）：先起第二实例唤出，或从 bash 新起一个实例。
> 现成真实鼠标点击器：`%LOCALAPPDATA%\Temp\clicker\clicker.exe`（源码同目录 `Program.cs`；20:02 已更新为自动导航：有 `EngGo` 点 EngGo、有 `BackBtn` 先返回，然后再点 `StrataLoadBtn` → `ConfirmOk`）。

### 看哪几个日志

- `%LOCALAPPDATA%\SystemMonitor\logs\strata-launch.log` ← **最关键**
  - 坏时段样本（20:02，r54）：
    ```
    [20:02:03.601] Launch 开始 exe=...\rustingstrata.exe workDir=E:\Strata-Models 管理员=True
    [20:02:03.624] Start() 返回 OK PID=48124 启动耗时=5ms
    [20:02:03.759] Exited PID=48124 code=5 存活=134ms
    [20:02:06.789] ... Exited PID=22420 code=5 存活=120ms
    [20:02:11.943] ... 存活=123ms
    [20:02:20.105] ... 存活=132ms
    [20:02:35.518] ... 存活=476ms
    [20:03:05.799] ... 存活=121ms
    ```
    （间隔正是 3 / 5 / 8 / 15 / 30 秒）
  - 好时段样本（19:55，r53）：
    ```
    [19:55:06.505] Launch 开始 exe=...\rustingstrata.exe ...
    [19:55:06.664] Start() 返回 OK PID=17968 启动耗时=143ms
    [19:55:06.807] stderr: listening on http://127.0.0.1:8086/
    [19:55:08.729] stderr: cuda device 0: NVIDIA GeForce RTX 3080 Laptop GPU, sm_86
    ...
    [19:55:21.169] stderr: loaded Qwen4-35B-A3B-UD-IQ4_XS
    ```
- `%LOCALAPPDATA%\SystemMonitor\logs\systemmonitor-20261218.log`（每次尝试 / 重试 / 报错）
- `%LOCALAPPDATA%\SystemMonitor\logs\strata-serve.log`（引擎输出；坏时段无新增）
- `SYSMON_DIAG=1` 时多 `diag-cmd-probe.log`

### 决定性对照：`SYSMON_DIAG=1`

设 `SYSMON_DIAG=1` 起面板，点加载时先用同一个 `Launch()` 起 `cmd.exe /c echo PANEL-CONTROL-PROBE-OK`：
- 好时段：cmd `code=0`，`diag-cmd-probe.log` 多一行 `PANEL-CONTROL-PROBE-OK`。
- 坏时段：cmd 也 `code=5`、~130 ms 死，`diag-cmd-probe.log` **无新增**（连 Main 都没跑到）。

### 另一条对照：同参数、别的父进程 —— 始终正常

同一坏时段从 bash / `%TEMP%\replica\replica.exe` / PowerShell(High) 起同样参数：`listening on` → `cuda device 0` → `warm-up` → `loaded` 约 11 秒全通。
→ **只有「父进程 = SystemMonitor.exe」时才会被杀。**

---

## 5. 已确证的事实（带证据）

| 事实 | 证据 |
|---|---|
| 失败时子进程真创建了（有 PID） | `strata-launch.log`：`Start() 返回 OK PID=… 启动耗时=5ms` |
| 极快死亡、零输出 | `Exited PID=… code=5 存活=120~750ms`；输出 0 行 |
| code 5 不是引擎返回的码 | 引擎自身错误实测全是 `1` 或 `101`（端口占 1 / 模型缺 1 / 非法 addr 1 / 非法 ctx 101 / usage-log 被锁 1），且都有报错输出 |
| 连 `cmd.exe` 也被以 5 结束 | `SYSMON_DIAG=1`：`对照 cmd.exe 已退出 code=5`，echo 没写出来 |
| 与引擎文件、参数、模型、权限级别无关 | 同参数从 bash / replica / PowerShell / 独立 WinExe 全部成功（均 High 完整性）；面板失败 |
| 拦截成段出现 | 成功：18:05:45、18:19:13、18:32:09、18:34:05、18:43:00、18:58:22、**19:55:06**。失败：15:20、16:56、17:06、17:08、17:23、18:36、19:05、19:11、19:13、19:15、19:43、**20:02–20:03** |
| 面板 `Start()` 不抛异常 | 返回 OK + PID，之后才在 100~750ms 内以 5 退出 |
| 19:55 好时段引擎完整加载 | 11.5 s 到 `loaded`；`/v1/models` 返回 512K 模型；显存 14.6GB；`engine=True` |

---

## 6. 已排除项

- ❌ 端口 8086 被占 / 模型缺失 / `--usage-log` 被锁 / `--mtp` 不支持（都 exit 1 或 101 且有日志）
- ❌ E: 是网络盘（本地 NTFS）
- ❌ CUDA / 显存不足（引擎没跑到那步；单独跑可正常加载）
- ❌ Defender / AppLocker / CodeIntegrity（失败时段无相关事件）
- ❌ 权限 / 完整性级别（bash / PowerShell / 面板同为 High）
- ❌ 面板自己 `taskkill` / `Process.Kill`（全仓 grep 只有 `StopCoreAsync` 一处，只在用户点「停止」时调用）
- ❌ 程序内定时器 / 看门狗（已 grep 全仓）

---

## 7. 源码现状与历次改动（全部未提交）

### 7.1 文件一览

| 文件 | 内容 |
|---|---|
| `src/SystemMonitor.Core/Diagnostics/AppLog.cs` | +22 行：`LaunchTrace(string)` 写 `strata-launch.log`（毫秒时间戳） |
| `src/SystemMonitor.Core/Engines/EngineStartup.cs`（新） | 纯函数：`IsEarlyExit`（阈值常量 `EarlyExitMaxMilliseconds=2500`）、`IsMtpError`、`CanDropMtp`、`RetryDelaySeconds`（3/5/8/15/30/60） |
| `src/SystemMonitor.Tests/EngineStartupTests.cs`（新） | 16 个用例；`dotnet test` 现 **47/47** 通过 |
| `src/SystemMonitor/Services/EngineControlService.cs` | 诊断轨迹、`DiagControlProbe`（`SYSMON_DIAG=1` 才跑）、`IsElevated`、`WaitReadyAsync` 重写（linked CTS + `watch.Exited→Cancel`）、`StartAsync` 6 次尝试循环、`ProcCounters` + `EngineProcess : Process` |

**当前 `StartAsync` 流程**（要点）：
1. `mtpAttempted = SupportsMtp(gguf)`；`SYSMON_DIAG=1` 时先跑 cmd 对照。
2. `for attempt = 1..6`：
   - `LaunchStrata(gguf, mtpAttempted)` → `WaitReadyAsync(240, child)`（`watch.Exited` → 立即取消）；`ready || !child.HasExited` → break；
   - 等输出流排空（`WaitForExitAsync` 带 2s token；`_cts` 取消则抛 OCE 并透传）；
   - `code / detail（存活 ms、输出 0 行）`；
   - `attempt == 1 && mtpAttempted && CanDropMtp(code, MtpError)` → 关 MTP，`attempt--`（不占重试次数）→ continue；
   - `attempt < 6 && child.SilentEarlyExit` → `wait = RetryDelaySeconds(attempt)`（3/5/8/15/30）→「早退…Ns 后重试（n/6）」→ delay → continue；
   - 否则 `LastError = "…进程已退出（detail）…"` → break。
3. 未 ready → `LastError`（或「启动超时」）→ `AppLog.Error` + `SetLastAction(false)`。
4. `_cts.IsCancellationRequested` → `LastError="引擎启动已取消"`（走 `catch (OperationCanceledException)`）。

### 7.2 r54 改掉的三处（19:58–20:00 小墨改）

1. **重试窗口拉长**：`EarlyExitRetryLimit` 3 → **6**；等待由「3s、8s 固定」改为 `EngineStartup.RetryDelaySeconds(retry)`：**3 / 5 / 8 / 15 / 30** 秒（累计 61s）；UI 文案「早退重试 n/6」。
2. **CS0197 清零**：`Lines` / `MtpError` 移入独立普通类 `ProcCounters`（`Process` 派生自 `Component`→`MarshalByRefObject`，字段直接放 Process 子类上被 `Interlocked.Increment(ref …)` 引用会报 CS0197）。`EngineProcess` 保留转发属性 `Lines` / `MtpError`。`-t:Rebuild` 后警告只剩原有 `CA1416×16 / CS4014×4 / CS8622×4`，**无 CS0197**。
3. **早退阈值放宽**：`< 1000` → `< EarlyExitMaxMilliseconds`（**2500**）。样本 424 / 476 / 737ms 已接近旧阈值；引擎真正加载 ~11s，「2.5s 内 code 5 + 0 行输出」仍是强特征。测试边界改为 2499→true、2500→false（另 737→true）；新增 `RetryBackoffGrows`。

### 7.3 r52 / r53（接手人）回顾

- r52：修掉「存活时间算成 2.0s → 永不重试」（改用 `ExitTime-StartTime`）；`WaitReadyAsync` 用 CTS 取消；MTP 降级收紧为 code 1/101 + `missing tensor … attn_q.weight`；`WaitForExitAsync` 等流排空（小墨单独验：.NET 8、3000 行、先退出后调用，40/40 完整）。
- r53：取消语义补全（`_cts.IsCancellationRequested` 检查、OCE 分流、外层 `catch (OperationCanceledException)`）；MTP 降级用 `attempt--` 不占重试次数；文案微调。
- **注意**：r52/r53 均未处理 §7.4 三处；且两次都没实跑就交付（r53 的包由小墨代发）。

### 7.4 实测记录

- **19:43（r52，坏时段）**：3 次尝试 737 / 133 / 424ms 全灭（「不重试」已修好，窗口太短）。
- **19:55（r53，好时段）**：真实点击 → 11.5 秒 `loaded`；`/v1/models` 正常。**但 19:55:44 探测显示引擎已停止**（非小墨操作；日志无 stop 记录、也无 code 5 报错），此后 engine=False。
- **20:02–20:03（r54，坏时段）**：6 次尝试按 3/5/8/15/30s 正好走完（134/120/123/132/476/121ms，全 0 行），最终红条；`/v1/models` 空。
- **结论**：r54 新退避工作正常，但拦截段持续时仍救不回；**好时段下 r54 尚未复测**（r53 已验证同一条 happy path，r54 差异只在阈值/重试计数/CS0197）。

---

## 8. 待办（按优先级）

1. **【根因，唯一卡点】查谁在杀面板的子进程**
   - 最大嫌疑：**亚信安全 OfficeScan** 的「程序管控 / 行为监控 / 实时扫描」。
     - 已查无果：`ConnLog\Conn_20261218.log`（只有 `RealtimeScan Enable` 心跳：15:57/16:33/16:38/18:20/18:25/18:34/19:04，与失败不严格对齐）、`Log/`、`FLog/`（空）、`HLog/`、`AMSI/`
     - 未查：`AOSHTML/`、`oscex.cert`、`tmpolicy.ptn`、`WRSCommon.js`、`report/`、管理端策略
     - 值得试：给 `SystemMonitor.exe`、`rustingstrata.exe` 加信任/白名单；或用 ETW / Procmon 在坏时段抓 `TerminateProcess` 调用方
   - 备选（未验证）：换拉起方式（WMI `Win32_Process.Create` / 计划任务 / 签名中间程序转发）。
2. **好时段下复测 r54**：像 19:55 那样窗口过了，从 r54 面板点加载，确认 happy path（应 11s `loaded`）。
3. 若重建桌面快捷方式 → 指向 `release-r54`；代码仍未 git commit。
4. （可选）重试再拉长意义不大：拦截段可 >40 分钟，再长也是赌；根因才是解。

---

## 9. 关键路径速查

| 用途 | 路径 |
|---|---|
| 项目根 | `C:\Users\Administrator\WorkBuddy\2026-10-25-00-16-28\system-monitor` |
| 源码 | `src\SystemMonitor\Services\EngineControlService.cs` |
| 纯函数 | `src\SystemMonitor.Core\Engines\EngineStartup.cs` |
| 单测 | `src\SystemMonitor.Tests\EngineStartupTests.cs`（47 用例全过） |
| 日志组件 | `src\SystemMonitor.Core\Diagnostics\AppLog.cs` |
| 启动轨迹 | `%LOCALAPPDATA%\SystemMonitor\logs\strata-launch.log` |
| 面板日志 | `%LOCALAPPDATA%\SystemMonitor\logs\systemmonitor-20261218.log` |
| 引擎输出 | `%LOCALAPPDATA%\SystemMonitor\logs\strata-serve.log` |
| 引擎 | `%LOCALAPPDATA%\Programs\RustingStrata\rustingstrata.exe`（1.8.6，34,848,256 B） |
| 模型 | `E:\Strata-Models\Qwen4-35B-A3B\Qwen4-35B-A3B-UD-IQ4_XS-00001-of-00002.gguf` |
| **当前包** | **`release-r54\SystemMonitor.exe`**（164,971,529 B，SHA256 `ae640fdd…c2acca1`） |
| 点击器 | `%LOCALAPPDATA%\Temp\clicker\clicker.exe`（自动 BackBtn/EngGo 导航 + 真实鼠标） |
| 独立复刻启动器 | `%LOCALAPPDATA%\Temp\replica\replica.exe` |
| 令牌/Job 诊断 | `%LOCALAPPDATA%\Temp\tokdiag\tokdiag.csproj`（中途作废，未跑完） |

### 构建 / 测试 / 发布

```bash
cd /c/Users/Administrator/WorkBuddy/2026-10-25-00-16-28/system-monitor

dotnet build src/SystemMonitor.sln -c Release --nologo -v q
dotnet test  src/SystemMonitor.Tests --nologo -v q        # 应 47 通过

# 发布前必须杀干净 SystemMonitor.exe（被占用会出坏包，r44 教训）
taskkill //F //IM SystemMonitor.exe
dotnet publish src/SystemMonitor/SystemMonitor.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -o release-rXX --nologo -v q
```

---

## 10. 踩过的坑 / 别再走

- **exe 被占用时 `publish -o 同目录` 会出坏包**（r44 启动即崩 `0xC0000409`）；一律新目录 + 先 taskkill。
- **`WaitForExitAsync` 在 .NET 8 确实等输出流排空**（真实鼠标测试：cmd 写 3000 行、先退出后调，40/40 完整）——不用再怀疑。
- **「缺 dll/runtimeconfig 的 .NET 探针」曾被误判**（17:07）；补齐的 `probe2` 才证明「死在 Main 之前」。
- PowerShell 沙箱拦：`Add-Type`、`Start-Process` 指向 shell、`[Diagnostics.Process]::Start`、PowerShell 里的 `cmd.exe`、从 bash 调 `powershell`。诊断工具就建 `.csproj`。
- git-bash 的 `/tmp` == `%LOCALAPPDATA%\Temp`。
- `strata-launch.log` 的「存活 ms」是 `ExitTime-StartTime` 真实值；别与历史值「已存活 2.0s」（被 2s 探活污染）混淆。
- `MainWindowHandle=0` = 面板缩托盘；先起第二实例唤出。面板可能停在 X99/其它子页：点击器会自动 `BackBtn`/`EngGo` 导航。
- 面板 `requireAdministrator`：`explorer.exe` 拉起可能弹 UAC；从 High 的 bash `./SystemMonitor.exe` 不弹。
- `release-r52\SystemMonitor.sys` 是 WinRing0 驱动（老版本目录本来就有，19:51 被手工拷入 r52）；r53/r54 publish 输出未带它——若需传感器驱动请确认是否随包拷贝（不影响引擎启动）。

---

## 11. 改动文件清单（便于 diff 审查）

| 文件 | 来源 | 变更 |
|---|---|---|
| `src/SystemMonitor.Core/Diagnostics/AppLog.cs` | r51 | +22 行 `LaunchTrace` |
| `src/SystemMonitor/Services/EngineControlService.cs` | r51→r54 | 诊断轨迹、`DiagControlProbe`、`IsElevated`、`WaitReadyAsync` 重写、6 次重试循环、`ProcCounters`/`EngineProcess` |
| `src/SystemMonitor.Core/Engines/EngineStartup.cs` | r52 新增 / r54 改 | 阈值 2500ms、`RetryDelaySeconds` |
| `src/SystemMonitor.Tests/EngineStartupTests.cs` | r52 新增 / r54 改 | 16 用例（总计 47） |
| 产物 | r54 | `release-r54\SystemMonitor.exe` 164,971,529 B，`ae640fdd…c2acca1` |

没改模型文件、没改引擎 exe、没改系统设置。

---

*任何不清楚的：直接对照 `strata-launch.log` 与 `systemmonitor-20261218.log` 时间线即可还原现场。*
