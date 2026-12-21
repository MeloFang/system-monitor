# HANDOFF.md — system-monitor 续接文档

> 任何人/任何会话接手本项目，先读这份 + PRODUCT.md。每完成一个阶段必须更新本文。

## 这程序是什么

Windows 桌面 exe（WPF，管理员，单实例，托盘）：**硬件监控 + 本地模型引擎控制枢纽**。
首页三卡 → 硬件监控视图（圆环三卡 + GPU 显存行 + CPU/GPU 并排曲线）/ 模型引擎视图（**单引擎 RustingStrata**：摘要条、停止、模型加载、指标、调用助手；**加载先弹模态确认面板，点确认才执行**）。**首页第三卡「远程监控」→ X99 第四视图**（mello：CPU/内存/GPU 环+曲线、磁盘、服务端口、Docker、内核事件；5s 轮询 http://mello.local:8077/，UseProxy=false，离线降级 "--"；**内含远程模型引擎卡**：5s 拉 mello:8888 `/api/models`，点「启动」走模态确认 → `/api/switch/{name}`，互斥切换、busy 态、toast）。

> r49（2026-12-18）：本机 Ollama 已卸载，引擎页从「Ollama / Strata 双栏互斥切换」改为单引擎，`EngineKind` 及相关的 Ollama 代码/资源全部删除。详见「做到哪一步」最后一节。

**明确不做**：模型拉取、风扇/性能模式/灯效（历史已删）、Python/浏览器/HTTP 代理（网页方案作废）。

## 做到哪一步

- 2026-10-25：纯监控 v1.0.17 发布（托盘/自启/诊断/圆环界面）。
- 2026-11-11：方案反转拍板（exe 为主界面），方案文档 + 交互原型定稿（WorkBuddy `推理控制面板方案.md` / `推理面板-UI示意.html`）。
- **2026-11-12：P1–P5 实施完成，真机实测通过**：
  - 导航三视图、首页实时摘要 ✓（截屏验证）
  - NVML 设备级显存 ✓（14.6GB→0.2GB 回落可见）
  - Ollama 启动/模型列表(10 项)/点选加载 gpt-oss:20b（/api/ps 读回）/停止/撤销 ✓
  - 切换互斥（起 Strata 前 Ollama 已停）✓；Strata launch/stop 闭环 ✓
  - 复制按钮 → 剪贴板整串端点 ✓；Strata engine.log 指标解析 ✓
  - 单测 10/10 绿（r10 增加 tok/s 稳定样本阈值用例）；编译 0 错误
  - 修复：1s Timer 重入并发 Collect 致 LHM native AV 崩溃 → 重入锁
- **git：v1.1.0 已提交推送**（另一 agent，HEAD `57aae66`，tag v1.1.0 + GitHub Release 附 exe）。**r12–r26 增量（上下文占用估算、Strata 选中色、opencode --write 修正、切换确认面板、X99 第四视图+首页远程监控卡、恢复按钮+等比字体缩放、宽屏自适应+窗口状态记忆、启动中反馈+Ollama 一键启动+绿最小化点、图形客户端 /v1 助手段、桌面快捷方式+单实例唤出）未提交**，待主人要求。最新包在 **release-r26/SystemMonitor.exe**（桌面 `SystemMonitor.lnk` 指向它，发新包记得改 .lnk）。**注意 r19–r26 是框架依赖版**（exe 约 207KB + 同目录 12–13 个文件 / 11MB，需 .NET 8 桌面运行时）；最后一个**自包含单文件**是 **release-r18/SystemMonitor.exe**（68.7MB，v1.1.0 同款，GitHub Release 附的就是它）。`release/`、`dist-release/` 及旧 r* 包被系统句柄长锁或已归档，**勿覆盖/删除**，发新包一律新建目录。
- 2026-11-13 晚：顶栏最小化/关闭之间加恢复/最大化圆点按钮（双击顶栏同效；最大化拖顶栏=还原跟手）；整页等比字体缩放（480×680 基准，clamp 0.75–2.5，**LayoutTransform**，RenderTransform 缩小态溢出被裁已弃）。四态真机截屏 + 按钮往返/双击/拖拽验证通过，13/13 单测。
- 2026-11-14：宽屏自适应（设计宽 ≥720：首页/引擎四格单排、监控环左明细右、摘要条三列；窄窗不变）+ 窗口状态记忆 window-state.json（位置/大小/最大化/置顶，重启恢复）。真机窄宽截屏 + 重启记忆验证通过。
- 2026-11-15：启动中琥珀进度条（BusyKind/BusyText 全链路：进度条/分段点/摘要/顶栏徽标/首页 chip）；Ollama「一键启动 · serve + 加载模型」按钮（选中→上次→首个模型，确认面板把关）；最小化圆点改绿。真机一键全流程（确认→启动中→就绪→停止+撤销）验证通过。
- 2026-11-16：图形客户端（Cherry Studio 等）按「地址+/models」取列表 → Ollama/Strata 必须给 /v1 基址否则 404；调用助手两引擎加「图形客户端」段（/v1 + 协议/密钥/模型 ID 口径），单测 14/14；release-r25。主人密集用机时悬浮窗会被反复收托盘：验证用单条短脚本或单测，别抢前台。
- 2026-11-16：桌面 SystemMonitor.lnk；单实例第二实例改命名事件唤出主窗口（不再弹「已在运行」框）；双击=启动或唤出；真机验证同句柄恢复、进程数 1；release-r26。
- 视觉迭代包 r3–r11 与各轮反馈记录见方案 md §十二；`.gitignore` 已忽略 `release*/`，这些包不再计入未跟踪项。
- 2026-11-12 二轮视觉对齐：WPF 与原型 `推理面板-UI示意.html` 逐字对齐（色板/氛围背景/顶栏/辉光/动效/滚动条），三视图截屏比对通过。
- 2026-11-19：X99 远程模型引擎卡（r27）：`Core/Engines/X99ModelParser.cs` 解析 `/api/models` 与 switch 返回；`X99Service` 增 Models/BusyModel/SwitchModelAsync（UseProxy=false，失败保留旧值）；X99View 加当前模型/端点/显存/状态徽标 + 模型列表启动按钮 + 模态确认 + toast；**单测 16/16**。**最新包 release-r27/SystemMonitor.exe（自包含单文件 155MB，SHA256 3688EC40…）**，桌面 lnk 仍指 r26，切包需同步改。
- 2026-11-20：X99 远程引擎补全（r28）：① llama 面板 4 个模型全列 + 状态/端点/显存 + 启动（修 3s 超时 bug，改 90s 长超时 + 等就绪）；② **Strata 区**：X99 已装 Strata 0.2.13.1 与 Qwen3.8-Flash-Next 125B（104GB，4 分片在 `/mnt/comfyui/strata-data/models/`），通过 `ssh mello 'systemctl --user start/stop strata-serve'` 启停（sudo 免密），状态用 is-active；③ **自动互斥**：启 Strata 先 `sudo systemctl stop llama-{active}.service`，启 llama 先停 strata-serve（共用 8080）。SSH 地址 `mello.local=192.168.10.2`，`~/.ssh/config` 已有 Host mello。单测 17/17。包 release-r28（自包含 155MB，SHA256 be4076c3…）。
- 2026-11-20 续：X99 模型全量注册（`/etc/llama-models.conf` 追加 5 个 GGUF，备份 .bak-20261120；`llama list` 与面板现均 9 个模型，**X99 没装 Ollama**，全是 llama.cpp）。运行判据修复（r29）：llama list 只认 systemd 单元、不认手工进程 → X99ModelInfo 加 Running/RunningModelId，X99Service 每轮并发实测唯一端口 `/v1/models` 匹配模型路径，UI 用 Running 显示"运行中"与端点；单测 18/18。包 release-r29（SHA256 eee3551e…）。
- 待主人：验收下结论（30 分钟长跑已实质满足：连续运行 15h+、188MB 稳定、7 天无新崩溃记录）。
- **2026-12-10 r43：本地 llama.cpp 端口统一到 8086**。起因是 OpenCode 报 `ECONNREFUSED`——`opencode.json` 的 `qwen4` provider 指向 8086（bat 起的实例），而 SystemMonitor 引擎起在 8085，同一模型两条轨道互不相认；bat 窗口一关服务即死，于是拒连。改动：① `EngineInfo.StrataEndpoint` 8085→8086；② `EngineControlService` 启动参数与 bat 完全对齐（`--n-cpu-moe 20` / `--lazy-mode on -ot per_layer_token_embd=CPU` / `--load-mode none` / `--parallel 1` / 端口 8086），上下文按模型分档（Qwen4 → 256K，其余 → 128K 保守档，避免 18.9G heretic 配 256K KV 爆显存），去掉 `--reasoning off`；③ `opencode.json` 的 `llamacpp` provider 8085→8086。**现在两个 provider 都指向 8086，无论从 bat 还是面板起，OpenCode 都不用改指向**。包 **release-r43/SystemMonitor.exe**（自包含单文件 155MB），桌面 `SystemMonitor.exe.lnk` 已同步改指 r43。验证：单测 20/20 绿；bat 全链路零报错；8086 `{"status":"ok"}` / 显存 15151 MiB / `n_ctx_slot = 262144` / 短名 `Qwen4-35B-A3B` 发 chat 正常应答；面板日志 `引擎探测: llama.cpp 运行中`。
- **2026-12-10 r44/r45：X99 视图改为双卡（V100 + 7900XTX）**。X99 侧新装 RTX 7900XTX 24G 后，原来「单 GPU 一张卡」的写死布局作废。
  - **X99 采集端** `deploy/x99mon/monitor.py`：`collect_gpus()` 改为 NVIDIA（nvidia-smi）在前、AMD（sysfs）在后的合并列表，`index` 连续；每张卡统一带 `vendor` 字段（`nvidia`/`amd`）。新增 `NVIDIA_ALIASES` + `pretty_gpu_name()`，把 nvidia-smi 的 OEM 名 `Tesla PG500-216` 翻成 `Tesla V100 32G (PG500-216)`。AMD 卡名由启动参数 `--amd-name` 传入（systemd 单元里写死）。
  - **Windows 解析端** `X99HtmlParser.cs`：新增 `X99Gpu` 类，`X99Snapshot` 的 GPU 从 7 个标量改成 `List<X99Gpu> Gpus`；**保留同名快捷属性（GpuUtil/GpuName/…）取 0 号卡**做向后兼容。解析改为按 `<div class="card">` 切块逐张解析——原来整页正则贪婪匹配会把第二张卡的数据吞进第一张。
  - **UI** `X99View.xaml`：GPU 单卡 `Border` 换成 `ItemsControl + DataTemplate`（厂商徽标 + 圆环 + 明细）。副标题 `BuildSub()` 动态拼「主机 · CPU · 内存 · 显卡组合 · 运行时间」，不再硬编码。内存规格按 dmidecode 实测改 `128GB DDR3 1600 · 四通道 RDIMM`（**是 DDR3 不是 DDR4**，Samsung M393B4G70EMB-CK0）。
  - **单测**：新增 `X99HtmlParser_Parses_Dual_Gpu_Cards()`，用实抓双卡 HTML 断言 `GpuCount=2` 及各卡字段。**21/21 绿**。
  - **截图链**：`MainWindow.xaml.cs` 截图模式加「等 X99 上线」(`for i<40 && !Online`) + 第三档 `_tall`(1120×2800) 尺寸 + 内层 ScrollViewer 逐屏补拍 `{view}_tall_s{n}.png`。`tools/shot/Program.cs` 加置前/`[scrollTopPx]` 滚轮参数。
  - **包：release-r45/SystemMonitor.exe**（自包含单文件 155,183,301 B），桌面 `SystemMonitor.exe.lnk` 已指向 r45。**r44 是坏包**（发布时 exe 被占用，启动即崩 `0xC0000409`，日志无记录），一律用 r45。
  - 真机验证：X99 页副标题 `mello · E5-2686 v4 · 36 核 · 121GB · V100 32G + 7900 XTX · N 小时`；两张 GPU 卡各自独立渲染；四块盘（系统盘/模型盘/ComfyUI/Strata盘）正常。

- **2026-12-18 r48：第二引擎从 llama.cpp 换成 RustingStrata**。主人当天把 `E:\llama.cpp`（18G）与 `WindowsApps\llama.exe` 全删了，装 RustingStrata 1.8.6 到 `%LOCALAPPDATA%\Programs\RustingStrata\rustingstrata.exe`，模型搬到 `E:\Strata-Models\Qwen4-35B-A3B\`。面板原来的「启动引擎」直接失效（路径全不存在），本次同步：
  - `EngineTypes.cs`：`DisplayName(Strata)` → **RustingStrata**；新增 `StrataListenAddr = "127.0.0.1:8086"`（见下方坑）。
  - `EngineControlService.cs`：`StrataExePath` 指新 exe；`StrataModelsDir` → `E:\Strata-Models`；`LaunchStrata()` 拼 `serve --gpu --model … --ctx 524288 --kv q8 --mtp 1 --threads 4 --addr … --alias … --usage-log …`（12-18 实测最优点，122.9 tok/s，比 llama.cpp 128K 的 44.6 快 2.0×）；停止改 `taskkill /F /IM rustingstrata.exe`；删掉 `CudaBinDir`/PATH 注入（不再需要）。
  - **MTP 自动降级**：`SupportsMtp()` 按文件名排除已知被裁的量化（heretic / `i1-`+`abliterated`）；万一仍被拒（`missing tensor blk.NN.attn_q.weight`），`StartAsync` 检测到子进程退出去掉 `--mtp` 重起一次。`WaitReadyAsync` 新增 `watch` 参数，进程一死立刻返回，不再干等 240 秒。
  - **指标口径换了**：RustingStrata 的 stdout 只有启动行 + 每请求一行 `done:`（含 decode/prefill tok/s），没有逐字 tick。改用引擎自带的 `--usage-log`（每请求一行 JSON：`prompt_tokens` / `cached_tokens` / `completion_tokens` / `prefill_ms` / `decode_ms`），落 `%LOCALAPPDATA%\SystemMonitor\logs\strata-usage.jsonl`。`StrataLogParser.TryParseUsageLine()`（JSON）+ `TryParseStrataDoneLine()`（stdout 兜底）+ `TryParseStrataSettingsCtx()`（`settings: ctx 524288` → 上下文上限）。`MetricsService` 优先读 JSONL，读不到退回 stdout；llama.cpp 的两行拼接逻辑留作旧格式兼容。
  - `CallHelpProvider`：删掉 `strata connect opencode`（1.8.6 没这命令），补 Anthropic `/v1/messages`、opencode provider JSON、`usage.prompt_tokens_details.cached_tokens` / `timings.predicted_per_second` 说明。
  - UI 文案：分段标签 / 模型管理标题 / 确认框 / 空目录提示全部 llama.cpp → RustingStrata，副标题改「E:\Strata-Models · … · 512K / KV q8 / MTP」。
  - **单测 29/29 绿**（新增 5 个 RustingStrata 用例，用的是 12-18 真机抓的 done 行与 usage 行原文）。真机验证：8086 `n_ctx: 524288`，两轮请求 usage-log 正常追加（第二轮 `cached_tokens: 13` 走缓存路径）。
- **2026-12-18 r49：Ollama 彻底退出，引擎页改单引擎**。起因：主人当天把 Ollama 三个模型删光（`bge-m3` / `qwythos-9b:256k` / `pdurlej/qwythos-9b-claude-mythos-5-1m`，共释放约 7.5GB），Ollama 程序本身也已卸载（`%LOCALAPPDATA%\Programs\Ollama` 不存在、PATH 无、无进程、11434 无监听）。面板原先的「Ollama / RustingStrata 双栏互斥切换」整套失效，本次按「彻底删掉、改单引擎」重构：
  - **删掉的概念**：`EngineKind` 枚举整个删除；`EngineInfo.Endpoint(kind)` / `DisplayName(kind)` 改成单值 `EngineInfo.Endpoint` / `DisplayName` / `ListenAddr`。
  - **EngineControlService**：双 `Runtime` 字典 → 单组字段；删 `OllamaExePath`、`ListOllamaModelsAsync`、`LoadOllamaModelAsync`、`LastOllamaDone`、`Active` 属性、`SwitchAsync`、「先停另一个 + 互斥」分支、`StartAsync(kind,…)` 的 kind 参数（现为 `StartAsync(model, silent)`）、`StopAsync()` 无参。保留 `WaitVramReleasedAsync()`（重启前防 OOM，仍走 `VramGate`）。
  - **删除文件** `Core/Engines/OllamaJson.cs`（tags/ps/done 解析器，无调用方）。
  - **EngineState**：删 `Active` / `OllamaModel` 字段（旧 json 里这两个键被自然忽略，不需迁移；新增单测锁住这点）。
  - **UI**：`EngineView.xaml` 去掉分段标签（`SegOllama`/`SegStrata`）与「切换 ⇄」按钮，只留「停止」；Ollama 模型列表 / 一键启动整块删除；引擎色统一 Strata 淡靛。首页引擎卡、顶栏徽标、X99「启动」按钮改 `Ollama` → `Strata` 色。`App.xaml` 删 `Ollama`/`OllamaSoft`/`GlowOllama`/`BtnOllama`/`DarkList` 五个资源；`HomeCardX99` 悬停色改用 `Gpu`（原来借的是 Strata）。
  - **MetricsService**：删 `OllamaTok` / `OllamaPromptTok`；`History` 删 `OllamaTok` 曲线缓冲（sparkline 只用 `StrataTok`）。
  - `CallHelpProvider.For(kind, model)` → `For(model)`，只剩 RustingStrata 的七段（OpenAI /v1、图形客户端、Anthropic /v1/messages、curl、Python、opencode、Claude Code、usage 字段）。
  - **单测 31/31 绿**（删 2 个 Ollama 用例，新增 `EngineState_Ignores_Legacy_Ollama_Keys` / `EngineInfo_ListenAddr_Has_No_Scheme`）。
  - 真机验证（截图 `shots-r49/`）：引擎页宽/窄/长三档都只显示 RustingStrata；`/v1/models` 读到 `Qwen4-35B-A3B-UD-IQ4_XS`、`n_ctx=524288`；指标 44.2 tok/s 生成 / 26.2 tok/s 输入 / 41% 缓存命中；首页引擎卡显示「RUSTINGSTRATA 引擎 · 运行中」。
- **2026-12-18 r49 已打包**：`release-r49/SystemMonitor.exe`（自包含单文件 **155,164,357 B**，SHA256 `B52C5B03BD17DBD0A806B83BC46E66244B7924218738F91C963B8162498135A8`）。桌面 `SystemMonitor.exe.lnk` 已指向 r49。发布前确认无 SystemMonitor 进程占用（r44 坏包教训），产物试启动 12s 存活、日志正常、无新 crash 文件。
- 待主人：r48 未单独打包（其改动已包含在 r49 里）。

- **2026-12-21 r57：修引擎页 `Transparent` 资源键崩溃**。现象：进引擎页弹「程序出现未处理的错误，已被记录 / 未找到"Transparent"资源」，日志两条 `ERROR 未处理的 UI 线程异常`（`ResourceReferenceKeyNotFoundException` → 紧接着 `InvalidCastException` @ `EngineView.xaml.cs:75`）。
  - **根因**：`RefreshMtpTabs()` 里 `FindResource("Transparent")`。`Transparent` 是 WPF **内置颜色名/`Brushes.Transparent`**，不是资源键；`FindResource` 查整个资源字典找不到就抛 `ResourceReferenceKeyNotFoundException`。设计上未选中态本来就没底色（`SegTab` 样式默认 `Background=Transparent`），根本不需要去查资源。
  - **改动**：① `EngineView.xaml.cs` 的 `offBg` 与 `b.BorderBrush` 改用 `Brushes.Transparent`（`GlobalUsings.cs` 已有 `global using Brushes`），并加注释锁住这个坑；② `Loaded` 首次 `RefreshListsAsync()/Refresh()` 外面包 try/catch，出错只记日志 + toast，不再走全局「未处理错误」弹窗把整页打死；补 `using SystemMonitor.Core.Diagnostics;`。
  - **顺手全量校验**：脚本扫了全部 `.xaml` 的 `x:Key`（83 个）与全部 `.cs` 的 `FindResource("…")`，**除这两处外无其它找不到键的调用**。
  - 验证：编译 0 错误；`SYSMON_SHOT` 截图模式跑完 home/monitor/engine/x99 × 窄/宽/长三档共 16 张**无一异常中断**，`engine.png` 里 MTP 五个档位渲染正常（「跟随校准」Strata 高亮，其余 Faint 无底色）。
  - **包：`release-r57/SystemMonitor.exe`**（自包含单文件 **155,174,085 B**，SHA256 `9B2BC1BFE4B2EAFBD4066DFF1A60A67B71FFB41339D01E6D251D45C9A66F3D21`）。运行 PID 33420，启动日志正常、无新 crash 文件。桌面 `SystemMonitor.exe.lnk` 已改指 r57（这次 **ANSI×2 + UTF16×5 = 7 处**；发现 r55→r56 当时只换了 ANSI，UTF-16 段还停在 r55，本次一并补齐，备份 `.bak_r56`）。
  - **教训**：`.lnk` 改指必须 ANSI 与 UTF-16 两段都查（v55 那次漏了 UTF-16，指向其实是旧包）；WPF 里带名字的颜色当资源用之前，先确认 `App.xaml` 里真有这个 `x:Key`——内置色一律用 `Brushes.*`。

- **2026-12-21 r58：启动参数钉死为最优解 KV q4 + MTP 1，撤掉面板调参控件**（commit `6ac53c8`）。
  - **背景**：r56/r57 把 MTP 做成面板可调（跟随校准/关闭/1/2/4），但 12-21 同提示词 600 tok 六轮实测 `mtp 1` 比校准选出的 `mtp 0` 快约 8%（59.6 vs 55.0 tok/s）；且主人明确「不要做成可调控件，就用当前最优解，怕后面调错」。回退可配设计，改代码内常量。
  - **KV q8 → q4 实测收益**（同提示词 600 tok、六轮）：decode 60.9→**76.5 tok/s**（+25.6%）、专家命中 70.9%→**85.5%**（+14.6pt）、上卡专家 2120→3618/10496、KV 占用 5440→**2880 MB**（省 2.5GB）。
  - **改动**：`EngineControlService` 的 `DefaultKv` q8→q4、新增 `const MtpDrafts = 1`、`LaunchStrata` 去参改读常量；`EngineState` 删 `MtpDrafts` 字段（旧 json 该键按未知键忽略）；`EngineStartup` 删 `MtpArg`；`EngineView.xaml` 分段控件换成只读文案「启动参数固定：512K ctx · KV q4 · MTP 1 · 4 线程」；`EngineView.xaml.cs` 删 `RefreshMtpTabs` / `MtpBtn_Click`（r57 的 `Brushes.Transparent` 修复随控件一并移除）；单测移除 6 条 `MtpArg` 用例，回归 **48/48**。
  - 验证：build 0 error；test 48 passed；`SYSMON_SHOT` 四视图跑通、引擎页正常渲染（r56 崩过的页面）无未处理异常；引擎实测 `settings: kv q4 / mtp 1`。
  - **包：`release-r58/SystemMonitor.exe`**（自包含单文件 **155,173,573 B**，SHA256 `991B38E80A2D1F389B854C839778CB473F737B63E994002420CB1D8497F514D3`）。
  - **收尾补记（2026-12-21 22:27）**：r58 出包当时桌面 `.lnk` 只换了 ANSI×2，**UTF-16×5 仍停在 r57**（同一坑第二次复发）；已补齐为 ANSI×2 + UTF16×5 全指 r58，残留 r55/r56/r57 均为 0，文件大小 2370 字节不变。**以后改 `.lnk` 一律做版本全量核对，不要只做单编码替换。**
  - **Git**：`f783734`(r56)、`2ab0864`(r57)、`6ac53c8`(r58) 三个提交于 22:27 一并推送到 `origin/main`。

## 怎么接手

1. 读 PRODUCT.md / AGENTS.md / GLOSSARY.md / PLAN.md。
2. 构建/测试/发布命令见 AGENTS.md；真机启动必须 `Start-Process -WindowStyle Normal`。
3. UI 自动化脚本在 `C:\Users\Administrator\AppData\Local\Temp\sm-nav.ps1 / sm-e2e.ps1 / sm-e2e2.ps1 / sm-strata.ps1`（需 UTF-8 BOM；UIA 窗口挑 ClassName=Window）。
4. 引擎状态文件：`%LOCALAPPDATA%\SystemMonitor\logs\engine-state.json`；引擎子进程日志同目录 ollama-serve.log / **strata-serve.log**（+ strata-usage.jsonl 指标）。

## 关键注意事项（踩过的坑）

- LHM/NVML 非线程安全 → 采集重入锁勿删。
- **Strata 只认 `--model <gguf>`**（12-18 起是 RustingStrata 1.8.6，不是老的 Strata）：`serve --gpu --model <首片gguf> --ctx N --kv q8|f16 --mtp 1 --addr host:port`。老 Strata 的 `--family/--model/--data-dir` 已经不用了。
- **`--addr` 只能写 `host:port`，不能带 `http://`**：写 `--addr http://127.0.0.1:8086` 会报 `error: 不知道这样的主机 (os error 11001)` 并秒退。HTTP 客户端那边才要 `http://` 前缀，两者别混（代码里 `StrataEndpoint` 带协议头给客户端用，`StrataListenAddr` 给引擎用）。
- **`--mtp 1` 不是所有 GGUF 都吃得下**：被裁掉 MTP/NextN 层的量化（如 `…heretic.i1-Q4_K_M`）会报 `missing tensor blk.32.attn_q.weight` 直接拒绝加载。面板有自动去掉 MTP 重试的兜底，但手写命令行时要注意。
- **RustingStrata 的 stdout 没有逐字 tick**：只有启动行与每请求一行 `done: … decode X tok/s, prefill Y tok/s`。想要结构化数据用 `--usage-log <jsonl>`，别去正则那条 `in 1.04 s`（那是 decode 总耗时，不是 token 数）。
- 起子进程清代理；HttpClient 用 UseProxy=false。
- PS 5.1 无 BOM 脚本中文乱码；隐藏控制台父进程启动 GUI 会被 Windows 降级最小化→缩托盘「消失」；自动化启动用 `Start-Process explorer.exe <exe>` 拿前台，或 EnumWindows 找 -25600 隐藏句柄恢复（强恢后 WPF 不重绘会黑屏，须正常启动）。
- 另一个 WorkBuddy 会话可能同时在调 Strata；真机测引擎前先探端口 8080/11434，避免互斥冲突。
- 上下文占用为估算口径：log 无实时 telemetry，用末次 serve (prompt+generated)/`context N cells` 上限；Ollama tok/s 仅加载请求 done 对象可得（无原生 live metrics）。
- 整页缩放用 **LayoutTransform** 勿改回 RenderTransform（scale<1 时设计格大于边框，RenderTransform 溢出被裁成 75% 内容）。
- 多显示器真机截屏：VirtualScreen 原点可能为负（副屏在左），裁剪矩形必须 `rect - VirtualScreen.Location`；PS 截图先 `SetProcessDPIAware`，用 WinForms SystemInformation（System.Drawing.SystemInformation 在本机 PS 解析不到）。
- 重启实例间隔 ≥2s：taskkill 后立即起新进程会撞单实例 Mutex（新实例弹「已在运行」卡死）；外部 ShowWindow 强恢隐藏窗口后 WPF automation peer 不复活，UIA 找不到控件，须正常启动。
- **🔴 AMD 卡 sysfs 读不到指标 ≠ 权限问题，是 PCI runtime PM 把卡挂起了**（X99 侧 monitor.py 最大的坑）：空闲的 AMD 卡被内核 suspend 后，`gpu_busy_percent` / `temp1_input` / `power1_average` / `fan1_input` 全部返回 `Device or resource busy`（看着像读不到，实际是卡睡着了），而 `mem_info_vram_used/total` **不受影响**——所以典型症状是「显存能读、其它全是 --」。解法：读前把 `/sys/bus/pci/devices/<BDF>/power/control` 由 `auto` 写成 `on` 唤醒，读完写回 `auto`；该文件 root-only，要用 `sudo -n sh -c "echo on > ..."`（X99 的 mello 免密已配）。代码里是 `_wake_pci()` / `_release_pci()` / `_write_power_control()` + `_PCI_PM_CACHE` 策略缓存。
- **AMD 的 hwmon 不在 `device/` 下，在 `device/hwmon/hwmonX/` 下**：`temp1_input`(毫摄氏度) / `power1_average`(微瓦) / `fan1_input`(RPM) 都要拼这层路径，直接 `cat device/temp1_input` 会报 No such file。只有 `gpu_busy_percent`、`mem_info_vram_*` 在 `device/` 根下。
- **X99 虽是 headless，但跑着 `graphical.target` + tty2 的 gnome-shell 会话**（`/dev/dri/card1` 被 systemd/logind/gnome-shell 持有）→ AMD 卡**基本不会进入 runtime suspend**，`runtime_active_time` 涨得比墙钟还快。想让卡真省电得关桌面会话；否则 PCI 唤醒逻辑只是兜底，平时并不会被触发。验收该逻辑要用临时目录 mock sysfs（`_test_pm.py`），别指望真机自然挂起。
- **AMD 的 7900XTX 是 `boot_vga=1` 显示主设备**（`fbcon: amdgpudrmfb (fb0) is primary device`），未接显示器也占着 sysfs 节点，`nvidia-smi` 里看不到它。
- **发布新包时 exe 被占用会生成坏包**（r44 教训）：进程没退干净就 `dotnet publish` 到同目录，产物启动即崩 `0xC0000409` 且日志无任何记录（崩在 XAML 加载前）。发版前先 `Get-Process SystemMonitor | Stop-Process`，并一律发到**全新目录**。
- **`SystemMonitor.sys` 是程序运行时自动释放的 WinRing0.sys**（OpenLibSys，LHM 读 MSR 用），不是病毒也不是病毒残留，出现在 release 目录属正常。它有 CVE-2020-14979 历史（同款文件多款工具被滥用），介意的话可换 `LibreHardwareMonitorLib` 的 WinRing0 替代实现或只在需要读 CPU 温度时按需加载。

## 目标机型

ASUS G533QS（5900HX + RTX 3080 Laptop 16GB + 32GB）。先做这一台，不承诺通用兼容。
