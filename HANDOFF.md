# HANDOFF.md — system-monitor 续接文档

> 任何人/任何会话接手本项目，先读这份 + PRODUCT.md。每完成一个阶段必须更新本文。

## 这程序是什么

Windows 桌面 exe（WPF，管理员，单实例，托盘）：**硬件监控 + 本地模型引擎控制枢纽**。
首页三卡 → 硬件监控视图（圆环三卡 + GPU 显存行 + CPU/GPU 并排曲线）/ 模型引擎视图（Ollama/Strata 合一：摘要条、分段启停、切换互斥、停止+撤销、模型加载、指标、调用助手；**所有切换/加载先弹模态确认面板，点确认才执行**）。**首页第三卡「远程监控」→ X99 第四视图**（mello：CPU/内存/GPU 环+曲线、磁盘、服务端口、Docker、内核事件；5s 轮询 http://mello.local:8077/，UseProxy=false，离线降级 "--"；**内含远程模型引擎卡**：5s 拉 mello:8888 `/api/models`，点「启动」走模态确认 → `/api/switch/{name}`，互斥切换、busy 态、toast）。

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

## 怎么接手

1. 读 PRODUCT.md / AGENTS.md / GLOSSARY.md / PLAN.md。
2. 构建/测试/发布命令见 AGENTS.md；真机启动必须 `Start-Process -WindowStyle Normal`。
3. UI 自动化脚本在 `C:\Users\Administrator\AppData\Local\Temp\sm-nav.ps1 / sm-e2e.ps1 / sm-e2e2.ps1 / sm-strata.ps1`（需 UTF-8 BOM；UIA 窗口挑 ClassName=Window）。
4. 引擎状态文件：`%LOCALAPPDATA%\SystemMonitor\logs\engine-state.json`；引擎子进程日志同目录 ollama-serve.log / strata-launch.log。

## 关键注意事项（踩过的坑）

- LHM/NVML 非线程安全 → 采集重入锁勿删。
- Strata 只认 `--family/--model/--data-dir`；裸 gguf `--model-path` 被拒。
- 起子进程清代理；HttpClient 用 UseProxy=false。
- PS 5.1 无 BOM 脚本中文乱码；隐藏控制台父进程启动 GUI 会被 Windows 降级最小化→缩托盘「消失」；自动化启动用 `Start-Process explorer.exe <exe>` 拿前台，或 EnumWindows 找 -25600 隐藏句柄恢复（强恢后 WPF 不重绘会黑屏，须正常启动）。
- 另一个 WorkBuddy 会话可能同时在调 Strata；真机测引擎前先探端口 8080/11434，避免互斥冲突。
- 上下文占用为估算口径：log 无实时 telemetry，用末次 serve (prompt+generated)/`context N cells` 上限；Ollama tok/s 仅加载请求 done 对象可得（无原生 live metrics）。
- 整页缩放用 **LayoutTransform** 勿改回 RenderTransform（scale<1 时设计格大于边框，RenderTransform 溢出被裁成 75% 内容）。
- 多显示器真机截屏：VirtualScreen 原点可能为负（副屏在左），裁剪矩形必须 `rect - VirtualScreen.Location`；PS 截图先 `SetProcessDPIAware`，用 WinForms SystemInformation（System.Drawing.SystemInformation 在本机 PS 解析不到）。
- 重启实例间隔 ≥2s：taskkill 后立即起新进程会撞单实例 Mutex（新实例弹「已在运行」卡死）；外部 ShowWindow 强恢隐藏窗口后 WPF automation peer 不复活，UIA 找不到控件，须正常启动。

## 目标机型

ASUS G533QS（5900HX + RTX 3080 Laptop 16GB + 32GB）。先做这一台，不承诺通用兼容。
