# AGENTS.md — system-monitor

> 项目上下文单一来源。新会话/新 Agent 先读本文件 + PRODUCT.md + GLOSSARY.md + HANDOFF.md 即可开工。

## 项目结构（现状）

```
system-monitor/
├── src/
│   ├── SystemMonitor/                 # WPF 主程序（导航壳）
│   │   ├── Views/                     # HomePage / MonitorView / EngineView
│   │   ├── Services/                  # EngineControlService / MetricsService
│   │   ├── Controls/                  # Sparkline / RingGauge（自绘）
│   │   ├── Hub.cs                     # 进程内服务枢纽 + 60s 历史 + Tick/Toast/Navigate
│   │   ├── MainWindow.xaml(.cs)       # 导航壳 + 顶栏 + toast + 托盘/自启/诊断
│   │   ├── GlobalUsings.cs            # WPF/WinForms 重名类型别名（勿删）
│   │   └── app.manifest               # requireAdministrator
│   ├── SystemMonitor.Core/
│   │   ├── Sensors/                   # SensorService（LHM+NVML，含设备级显存）/ SensorSnapshot
│   │   ├── Engines/                   # 纯逻辑：StrataLogParser/OllamaJson/CallHelpProvider/VramGate/EngineState
│   │   └── Diagnostics/AppLog.cs
│   ├── SystemMonitor.Probe/           # 控制台探针（历史可行性闸门）
│   └── SystemMonitor.Tests/           # xUnit，只跑纯逻辑（net8.0）
├── dist-release/SystemMonitor.exe     # 单文件发布产物
├── PRODUCT.md / PLAN.md / GLOSSARY.md / HANDOFF.md
```

## 构建与运行

```bash
dotnet build src/SystemMonitor.sln -c Release
dotnet test src/SystemMonitor.Tests -c Release
dotnet publish src/SystemMonitor -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
# 真机启动（隐藏控制台父进程会继承最小化→缩托盘，必须 Normal）：
powershell Start-Process -WindowStyle Normal <exe>
```

## 技术栈与关键依赖

- .NET 8 / C# 12 / WPF + WinForms（托盘）
- LibreHardwareMonitorLib；NVML 直接 P/Invoke（nvml.dll）
- 引擎：**只有 rustingstrata.exe（:8086）**，官方 CLI + HTTP API。
  r49（2026-12-18）起 Ollama 已从本机卸载，双引擎互斥那套代码全部删除。
- 权限：requireAdministrator；单实例 `Local\SystemMonitor-SingleInstance`

## 硬性纪律

1. **只走官方接口**：NVML + LHM + 引擎官方 CLI/HTTP。禁止逆向/读写 Armoury Crate、引擎进程内存。
2. **写操作只有一处**：EngineControlService 的引擎进程起停。不写硬件（无风扇/功耗/模式写入）。
3. **采集只读 + 重入锁**：LHM/NVML 非线程安全，Collect 并发会 native AV；MainWindow._collecting 锁勿删。
4. **清代理**：起引擎子进程前移除 HTTP(S)_PROXY/ALL_PROXY（含小写）。
5. **NVML 已修口径别回退**：nvmlClockType GRAPHICS=0/SM=1/MEM=2/VIDEO=3；<100MHz 判休眠噪声；负载<5% 判空闲。
6. **降级**：任何读数读不到 → null → 界面 "--"；引擎起失败明确报错不崩；硬件不可用不影响引擎控制。
7. **RustingStrata 启动参数**（r48，2026-12-18 起）：
   `rustingstrata.exe serve --gpu --model "E:\Strata-Models\<模型>\<首片>.gguf" --ctx 524288 --kv q8 --mtp 1 --threads 4 --addr 127.0.0.1:8086 --alias <名字> --usage-log <jsonl>`
   停止 `taskkill /F /IM rustingstrata.exe`（没有 stop 子命令）。
   - `--addr` **只写 host:port**，带 `http://` 会报 `os error 11001` 秒退。
   - `--mtp 1` 在裁剪过 MTP 层的量化上会拒绝加载（`missing tensor blk.NN.attn_q.weight`）→ 代码里 `SupportsMtp()` + 失败自动重试。
   - 552K/1M 上下文能跑但性能悬崖（1M 时只剩 20/10240 专家在 GPU，decode 掉到 35.5 tok/s），默认锁 512K。
8. 测试纪律：红在前；CI 只跑纯逻辑；引擎起停真机测。
9. 提交信息中文，先写 `.commit_msg.txt` 再 `git commit -F`（主人环境约定）。

## UI 真机实测要点

- PowerShell 5.1 读无 BOM 的 .ps1 按 ANSI → 中文脚本必须加 UTF-8 BOM。
- **`.bat` 中文乱码的真解（r43 实测，别再试 BOM）**：给 cmd 加 UTF-8 BOM 会让首行 `@echo off` 变成 `锘緻echo` 直接报错；`UTF-8 无BOM + chcp 65001` 也会在文件较大时崩——**chcp 换码页本身造成 cmd 的字节偏移**，报 `'端口' 不是内部或外部命令` / `此时不应有 &`。正解：**文件存 GBK 编码 + 完全不写 chcp**（本机 ACP/OEMCP 均为 936），且**行尾必须 CRLF**（Python `open('w')` 默认转成裸 LF，cmd 也会报错）。等待别用 `timeout /t`（PATH 里的 GNU timeout 会遮蔽它），用 `ping -n N 127.0.0.1 >nul`。
- UIAutomation 找窗口要挑 ClassName=="Window"（同进程还有输入法顶层窗口）。
- 分段按钮（Ollama/Strata）UIA Name 为空，按按钮索引 3/4 调用；其余按钮有中文名。
- 截屏用 System.Drawing CopyFromScreen；抢前台用 SetWindowPos TOPMOST 临时置顶。

## 参考实现（读源码用，勿抄许可证不兼容的代码）

- LibreHardwareMonitor：https://github.com/LibreHardwareMonitor/LibreHardwareMonitor
- 视觉原型：WorkBuddy `2026-10-05-18-56-27/推理面板-UI示意.html` + `推理控制面板方案.md` §十一
