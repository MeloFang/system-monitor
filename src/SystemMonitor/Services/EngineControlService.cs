using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using SystemMonitor.Core.Diagnostics;
using SystemMonitor.Core.Engines;

namespace SystemMonitor.Services;

/// <summary>
/// RustingStrata 起停/加载/PID 跟踪。
/// r49（2026-12-18）：Ollama 已从本机卸载，单引擎后不再需要互斥切换、显存回落校验、
/// 双 Runtime 字典、「先停另一个」的分支。全部耗时操作在后台线程；
/// Changed 事件在后台线程触发，UI 侧自行 Dispatcher marshal。
/// </summary>
public sealed class EngineControlService : IDisposable
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    // 装在 LOCALAPPDATA\Programs\RustingStrata（llama.cpp 已于 2026-12-18 整目录删除）。
    public static readonly string StrataExePath = Path.Combine(LocalAppData, @"Programs\RustingStrata\rustingstrata.exe");
    public const string StrataModelsDir = @"E:\Strata-Models";

    // RustingStrata 自带 `--usage-log`：每个请求追加一行 JSON（token 数、prefill/decode 毫秒、finish）。
    // 比尾读 stdout 文本可靠得多 —— stdout 只有启动行和 done 行，没有逐字速度。
    public static readonly string UsageLogPath = Path.Combine(LocalAppData, @"SystemMonitor\logs\strata-usage.jsonl");

    /// <summary>
    /// 默认启动参数（与 E:\Strata-Models\启动Qwen4-Strata-512K.bat 对齐）。
    /// <para>2026-12-21 复测后从 <c>q8</c> 改为 <c>q4</c>：512K ctx 下 KV 从 5440 MB 降到 2880 MB，
    /// 省出的 2.5 GB 让上卡专家从 2120 涨到 3618（+70%），命中率 70% → 85%，
    /// 热态 decode 60.9 → 76.5 tok/s（+25.6%）。同一提示词对照见 abl-q4.log / abl-mtp1.log。</para>
    /// </summary>
    public const int DefaultCtx = 524288;
    public const string DefaultKv = "q4";

    /// <summary>
    /// MTP 每步草稿数。2026-12-21 实测 <c>1</c> 比校准文件里的 <c>0</c> 快约 8%
    /// （59.6 vs 55.0 tok/s，接受率 74–80%），故钉死为 1，不跟随校准、也不开放调节。
    /// </summary>
    public const int MtpDrafts = 1;

    /// <summary>
    /// 早退（疑似被外部拦截）时的最大尝试次数，含首次。
    /// 6 次 + 退避 3/5/8/15/30s（共等 61s）—— 实测拦截成段出现，短则几秒、长到 40 分钟以上；
    /// 这里只能熬过短窗口，真正的解法仍是找到拦截源。
    /// </summary>
    private const int EarlyExitRetryLimit = 6;

    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
    private readonly string _statePath;
    private readonly CancellationTokenSource _cts = new();

    /// <summary>显存读数（由 MainWindow 注入）。单引擎后只用来记基线与展示，不再做互斥校验。</summary>
    private readonly Func<double?>? _vramUsed;

    private Process? _child;
    private bool _running;
    private int? _pid;
    private DateTime? _since;
    private string? _model;

    public EngineState State { get; private set; }

    /// <summary>engine-state.json 的位置。UI 改完 <see cref="State"/> 的字段后自己存盘用。</summary>
    public string StatePath => _statePath;
    public bool IsBusy { get; private set; }
    public string? BusyText { get; private set; }
    public string? LastError { get; private set; }
    public string? LastWarning { get; private set; }

    /// <summary>
    /// 上次起停/加载操作的常驻结果：成功/失败、目标模型、原因、时间。
    /// UI 在摘要条下常驻显示，避免只靠几秒就消失的 toast。
    /// </summary>
    public sealed record LastAction(bool Ok, string Model, string Detail, DateTime At);
    public LastAction? LastActionResult { get; private set; }

    public void SetLastAction(bool ok, string model, string detail)
    {
        LastActionResult = new LastAction(ok, model, detail, DateTime.Now);
        if (!ok) LastError = detail;
        Changed?.Invoke();
    }

    public event Action? Changed;

    public EngineControlService(string statePath, Func<double?> vramUsed)
    {
        _statePath = statePath;
        _vramUsed = vramUsed;
        State = EngineState.Load(statePath);
        _ = Task.Run(ProbeLoopAsync);
    }

    public EngineStatus Status() => new(_running, _pid, _since, _model);

    // ---------- 探测 ----------

    private async Task ProbeLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await ProbeAsync();
                if (!_running && _vramUsed?.Invoke() is { } baseUsed)
                {
                    if (State.VramBaseline is null || Math.Abs(State.VramBaseline.Value - baseUsed) > 0.05)
                    {
                        State.VramBaseline = baseUsed;
                        State.Save(_statePath);
                    }
                }
                Changed?.Invoke();
            }
            catch (Exception ex) { AppLog.Error("引擎探测循环异常", ex); }
            await Task.Delay(2000, _cts.Token).ContinueWith(_ => { });
        }
    }

    private async Task ProbeAsync(CancellationToken token = default)
    {
        bool up;
        string? model = null;
        try
        {
            using var m = await _http.GetAsync(EngineInfo.Endpoint + "/v1/models", token);
            up = m.IsSuccessStatusCode;
            // 模型名以引擎自报的 /v1/models 为准（--alias 或 gguf 文件名），
            // 不要拿 state.json 里的 StrataFamily/Quant 拼 —— 模型删了或改名后会显示成幽灵项。
            if (up)
            {
                var body = await m.Content.ReadAsStringAsync();
                model = StrataLogParser.TryParseFirstModelId(body)
                        ?? (State.StrataFamily is null ? null : $"{State.StrataFamily} {State.StrataQuant}".Trim());
            }
        }
        catch { up = false; }

        if (up != _running)
        {
            _running = up;
            if (!up) { _child = null; _pid = null; _since = null; }
            else if (_child is { } c && !c.HasExited) { _pid = c.Id; _since = c.StartTime; }
            AppLog.Info($"引擎探测: {EngineInfo.DisplayName} {(up ? "运行中" : "已停止")}");
        }
        if (up && model is not null) _model = model;
        if (up && _pid is null && _child is { } c2 && !c2.HasExited) _pid = c2.Id;
    }

    /// <summary>
    /// 这份 GGUF 是否保留了 MTP/NextN 层（RustingStrata 的 <c>--mtp 1</c> 靠它做投机解码）。
    /// 实测：Qwen4-35B-A3B、qwythos-9b 有，+34%/35%；heretic 的 i1-Q4_K_M 被裁过，
    /// 加 MTP 会直接报 <c>missing tensor blk.32.attn_q.weight</c> 拒绝加载。
    /// 文件名判断只能覆盖已知坏样本，其余交给启动失败自动降级（见 StartAsync）。
    /// </summary>
    private static bool SupportsMtp(string gguf)
    {
        var name = Path.GetFileNameWithoutExtension(gguf);
        if (name.Contains("heretic", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Contains("abliterated", StringComparison.OrdinalIgnoreCase)
            && name.Contains("i1-", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private async Task<bool> WaitReadyAsync(int timeoutSec, Process watch)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        stop.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        void OnExit(object? sender, EventArgs args)
        {
            try { stop.Cancel(); } catch (ObjectDisposedException) { }
        }
        watch.Exited += OnExit;
        try
        {
            var sw = Stopwatch.StartNew();
            while (!stop.IsCancellationRequested && !watch.HasExited)
            {
                await ProbeAsync(stop.Token);
                if (watch.HasExited || stop.IsCancellationRequested) break;
                if (_running) return true;
                BusyText = $"等待 {EngineInfo.DisplayName} 就绪… {sw.Elapsed.TotalSeconds:0}s / {timeoutSec}s";
                Changed?.Invoke();
                await Task.Delay(1000, stop.Token);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { watch.Exited -= OnExit; }
        return false;
    }

    /// <summary>
    /// 重启引擎前等显存回落，避免旧进程还没退干净就加载新模型 —— 35B 要 10GB+，
    /// 叠着旧实例会直接 OOM。等不到只告警不阻塞（VramGate 口径：基线 + 500MB）。
    /// </summary>
    private async Task WaitVramReleasedAsync()
    {
        if (_vramUsed is null) return;
        var baseline = State.VramBaseline ?? _vramUsed() ?? 1.5;
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < 10)
        {
            if (VramGate.Released(_vramUsed(), baseline)) return;
            await Task.Delay(500);
        }
        LastWarning = $"显存 10s 内未回落到基线+500MB（{baseline:0.0}+0.5 GB），仍继续启动";
        AppLog.Warn(LastWarning);
    }

    // ---------- 起停 ----------

    public async Task<bool> StartAsync(string? model = null, bool silent = false)
    {
        if (IsBusy) return false;
        IsBusy = true; LastError = null; LastWarning = null;
        BusyText = $"正在启动 {EngineInfo.DisplayName}…"; Changed?.Invoke();
        try
        {
            var gguf = FindGguf(model) ?? DefaultStrataGguf();
            if (gguf is null) { LastError = @"E:\Strata-Models 下没有 .gguf 模型"; return false; }

            // 参数取自 2026-12-18 实测最优点
            //（512K / KV q8 / MTP 1 / threads 4 → 122.9 tok/s，比 llama.cpp 128K 的 44.6 快 2.0×）。
            // --mtp 1 只在 GGUF 保留 MTP/NextN 层时有效；裁剪过的量化会直接拒绝加载，
            // 所以先按文件名判断，万一还是被拒，下面自动去掉 MTP 重试一次。
            var mtpAttempted = SupportsMtp(gguf);
            // 诊断对照：只有显式设 SYSMON_DIAG=1 才额外起一个 cmd.exe。
            // 2026-12-18 排查 exit code 5 时，它证明了「面板创建的任何子进程都可能被以 5 结束」，
            // 从而把引擎自身排除掉。默认关闭，避免每次加载多一个进程。
            if (Environment.GetEnvironmentVariable("SYSMON_DIAG") == "1") DiagControlProbe();
            _model = model ?? $"{State.StrataFamily} {State.StrataQuant}".Trim();
            var ready = false;
            for (int attempt = 1; attempt <= EarlyExitRetryLimit; attempt++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                BusyText = $"等待 {EngineInfo.DisplayName} 就绪（早退重试 {attempt}/{EarlyExitRetryLimit}）…";
                Changed?.Invoke();
                var child = LaunchStrata(gguf, mtpAttempted);
                _child = child; _since = DateTime.Now;
                ready = await WaitReadyAsync(240, child);
                if (_cts.IsCancellationRequested) throw new OperationCanceledException(_cts.Token);
                if (ready || !child.HasExited) break;

                // 等两条异步输出流读取结束，避免漏掉最后一条错误。
                using var drain = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                drain.CancelAfter(TimeSpan.FromSeconds(2));
                try { await child.WaitForExitAsync(drain.Token); }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    throw new OperationCanceledException(_cts.Token);
                }
                catch (OperationCanceledException)
                {
                    LastError = $"进程已退出（code {child.ExitCode}），日志未读完，停止重试";
                    break;
                }
                var code = child.ExitCode;
                var detail = $"code {code}，存活 {child.DurationText}，输出 {child.Lines} 行";
                AppLog.Info($"引擎第 {attempt} 次启动退出：{detail}");
                if (attempt == 1 && mtpAttempted && EngineStartup.CanDropMtp(code, child.MtpError))
                {
                    mtpAttempted = false;
                    AppLog.Warn("检测到缺少注意力张量，关闭 MTP 重试一次");
                    attempt--;
                    continue;
                }
                if (attempt < EarlyExitRetryLimit && child.SilentEarlyExit)
                {
                    var retry = attempt;
                    var wait = EngineStartup.RetryDelaySeconds(retry);
                    BusyText = $"进程早退（{detail}），{wait}s 后重试（{retry}/{EarlyExitRetryLimit}）…";
                    AppLog.Warn(BusyText);
                    Changed?.Invoke();
                    await Task.Delay(TimeSpan.FromSeconds(wait), _cts.Token);
                    continue;
                }
                LastError = $"{EngineInfo.DisplayName} 进程已退出（{detail}），详见 strata-launch.log";
                break;
            }

            if (!ready)
            {
                LastError = string.IsNullOrWhiteSpace(LastError)
                    ? $"{EngineInfo.DisplayName} 启动超时，详见日志目录"
                    : LastError;
                AppLog.Error(LastError, null);
                SetLastAction(false, _model ?? model ?? "", LastError);
                return false;
            }
            State.VramBaseline = null;   // 模型起来后基线要重算，见探测循环
            State.Save(_statePath);
            if (!silent) AppLog.Info($"引擎已启动: {EngineInfo.DisplayName} · {_model}");
            SetLastAction(true, _model ?? model ?? "", $"已就绪 · {EngineInfo.Endpoint}");
            return true;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            LastError = "引擎启动已取消";
            AppLog.Info(LastError);
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AppLog.Error("启动引擎失败", ex);
            return false;
        }
        finally
        {
            IsBusy = false; BusyText = null; Changed?.Invoke();
        }
    }

    public async Task StopAsync()
    {
        if (IsBusy) return;
        IsBusy = true; BusyText = $"正在停止 {EngineInfo.DisplayName}…"; Changed?.Invoke();
        try
        {
            await StopCoreAsync();
            BusyText = "等待显存回落…"; Changed?.Invoke();
            await WaitVramReleasedAsync();
            State.Save(_statePath);
        }
        catch (Exception ex) { LastError = ex.Message; AppLog.Error("停止引擎失败", ex); }
        finally { IsBusy = false; BusyText = null; Changed?.Invoke(); }
    }

    private async Task StopCoreAsync()
    {
        try
        {
            // RustingStrata 没有 stop 子命令，直接杀进程（进程名是 rustingstrata.exe）
            RunHidden("taskkill.exe", "/F /IM rustingstrata.exe");
            // 程序自己起的实例兜底（若存在且还活着）
            if (_child is { HasExited: false } c) c.Kill(entireProcessTree: true);
        }
        catch (Exception ex) { AppLog.Warn("停止引擎失败，回退等待端口关闭", ex); }

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < 10)
        {
            await ProbeAsync();
            if (!_running) break;
            await Task.Delay(500);
        }
        _child = null; _running = false; _pid = null; _since = null;
    }

    // ---------- 模型 ----------

    public static List<StrataModelInfo> ListStrataModels()
    {
        // gguf 可平铺在 models 目录，也可放在各自子目录里（如 Qwen4-35B-A3B/）。
        // 递归扫描，兼容子目录；分包 gguf（-00001-of-00002）只列第 1 片，
        // RustingStrata 同样只需 --model 指向首片即会自动串起其余分片。
        var list = new List<StrataModelInfo>();
        try
        {
            foreach (var gguf in Directory.GetFiles(StrataModelsDir, "*.gguf", SearchOption.AllDirectories))
            {
                var name = Path.GetFileNameWithoutExtension(gguf);
                // mmproj 是视觉投影器，不能单独加载（本机 RustingStrata 也不支持 --mmproj），
                // 别当模型列出来 —— 否则列表里凭空多一个点了没反应的条目。
                if (!StrataModelNaming.IsLoadableModel(name)) continue;
                if (!StrataModelNaming.IsFirstShardOrSingle(name)) continue; // 跳过分包的第 2..N 片
                // family = 去掉量化后缀的文件名；quant = 尾部量化标记（如 IQ4_XS / Q4_K_M）
                var baseName = StrataModelNaming.StripShardSuffix(name);
                var parts = baseName.Split('.');
                var quant = parts.Length > 1 ? parts[^1] : "GGUF";
                var family = parts.Length > 1 ? string.Join('.', parts[..^1]) : baseName;
                list.Add(new StrataModelInfo(family, quant, gguf));
            }
        }
        catch { }
        return list;
    }

    public static string? FindGguf(string? display)
    {
        if (display is null) return null;
        var models = ListStrataModels();
        if (models.Count == 0) return null;
        // 完整文件名匹配（无扩展）
        var byFile = models.FirstOrDefault(m =>
            string.Equals(Path.GetFileNameWithoutExtension(m.GgufPath), display, StringComparison.OrdinalIgnoreCase));
        if (byFile is not null) return byFile.GgufPath;
        // display 格式 "family quant"
        foreach (var m in models)
            if (string.Equals(m.Display, display, StringComparison.OrdinalIgnoreCase)
                || string.Equals($"{m.Family} {m.Quant}", display, StringComparison.OrdinalIgnoreCase))
                return m.GgufPath;
        // 兜底：display 只有 family（quant 为空/旧值）时按 family 找；
        // 或旧状态 family 不匹配时取唯一模型，避免"有模型却加载不了"。
        var famOnly = display.TrimEnd();
        var byFamily = models.FirstOrDefault(m => string.Equals(m.Family, famOnly, StringComparison.OrdinalIgnoreCase));
        if (byFamily is not null) return byFamily.GgufPath;
        if (models.Count == 1) return models[0].GgufPath;
        return null;
    }

    public static string? DefaultStrataGguf()
    {
        var saved = EngineState.Load(Path.Combine(AppLog.LogDirectory, "engine-state.json"));
        if (saved.StrataFamily is not null)
            return FindGguf($"{saved.StrataFamily} {saved.StrataQuant}");
        return ListStrataModels().FirstOrDefault()?.GgufPath;
    }

    public async Task<bool> LoadStrataAsync(string family, string quant)
    {
        // family/quant 由单个 gguf 文件名拆出；quant 为空（QUANT 未选中）时直接按 family 定位
        var display = string.IsNullOrWhiteSpace(quant) ? family.Trim() : $"{family} {quant}";
        var ggufPath = FindGguf(display);
        if (ggufPath is null)
        {
            var alt = ListStrataModels().FirstOrDefault(m => m.Family == family)
                      ?? ListStrataModels().FirstOrDefault();
            if (alt is not null)
            {
                display = Path.GetFileNameWithoutExtension(alt.GgufPath);
                family = alt.Family; quant = alt.Quant; ggufPath = alt.GgufPath;
            }
        }
        if (ggufPath is null) { LastError = @"E:\Strata-Models 下没有 .gguf 模型"; return false; }
        State.StrataFamily = family; State.StrataQuant = quant; State.Save(_statePath);
        if (_running)
        {
            IsBusy = true; BusyText = "重启 RustingStrata 以加载所选模型…"; Changed?.Invoke();
            try
            {
                await StopCoreAsync();
                BusyText = "等待显存回落…"; Changed?.Invoke();
                await WaitVramReleasedAsync();
            }
            finally { IsBusy = false; Changed?.Invoke(); }
        }
        return await StartAsync(display);
    }

    // ---------- 进程 ----------

    /// <summary>
    /// 子进程的输出计数与错误标记。放独立的普通类：
    /// <c>Process</c> 派生自 <c>Component</c>（MarshalByRefObject，引用封送类），
    /// 字段留在 Process 子类上做 <c>Interlocked.Increment(ref ...)</c> 会触发 CS0197 警告。
    /// </summary>
    private sealed class ProcCounters
    {
        public int Lines;
        public volatile bool MtpError;
    }

    private sealed class EngineProcess : Process
    {
        public readonly ProcCounters Counters = new();

        public int Lines => System.Threading.Volatile.Read(ref Counters.Lines);

        public bool MtpError
        {
            get => Counters.MtpError;
            set => Counters.MtpError = value;
        }

        // Windows 在进程句柄上保存创建和退出时间，不受探活或回调延迟影响。
        public string DurationText
        {
            get { try { return $"{(ExitTime - StartTime).TotalMilliseconds:0}ms"; } catch { return "未知"; } }
        }
        public bool SilentEarlyExit
        {
            get { try { return EngineStartup.IsEarlyExit(ExitCode, StartTime, ExitTime, Lines != 0); } catch { return false; } }
        }
    }

    /// <summary>
    /// 诊断对照（设 SYSMON_DIAG=1 才启用）：用同一个 Launch 起一个 cmd.exe。
    /// 2026-12-18 用它确认过：面板在某种状态下连 cmd.exe 都会被以 5 结束，
    /// 所以「启动引擎失败」并不总是引擎的问题，可能是环境层拦子进程。
    /// </summary>
    private static void DiagControlProbe()
    {
        try
        {
            var p = Launch(
                @"C:\Windows\System32\cmd.exe",
                "/c echo PANEL-CONTROL-PROBE-OK",
                Path.GetTempPath(),
                "diag-cmd-probe.log");
            if (p.WaitForExit(8000))
                AppLog.LaunchTrace($"对照 cmd.exe 已退出 code={p.ExitCode}");
            else
            {
                AppLog.LaunchTrace("对照 cmd.exe 8s 未退出（存活）");
                try { p.Kill(); } catch { }
            }
        }
        catch (Exception ex)
        {
            AppLog.LaunchTrace($"对照 cmd.exe 异常 {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>按 2026-12-21 实测最优点拼参数起 RustingStrata serve。</summary>
    /// <param name="withMtp">
    /// 本次尝试是否需要带 MTP（GGUF 缺 MTP/NextN 层时由 <see cref="SupportsMtp"/> 判为 false）。
    /// 档位固定为 <see cref="MtpDrafts"/>；为 false 时不写任何 <c>--mtp</c>。
    /// </param>
    private static EngineProcess LaunchStrata(string gguf, bool withMtp)
    {
        // --mtp 是可选值参数：裸 --mtp 等价于 --mtp 1。这里统一写成带值的形态，避免歧义。
        var mtpArg = withMtp ? $" --mtp {MtpDrafts}" : "";
        var args = $"serve --gpu --model \"{gguf}\" --ctx {DefaultCtx} --kv {DefaultKv}" +
                   mtpArg +
                   " --threads 4" +
                   $" --addr {EngineInfo.ListenAddr}" +
                   $" --alias \"{StrataModelNaming.StripShardSuffix(Path.GetFileNameWithoutExtension(gguf))}\"" +
                   $" --usage-log \"{UsageLogPath}\"";
        Directory.CreateDirectory(Path.GetDirectoryName(UsageLogPath)!);
        return Launch(StrataExePath, args, StrataModelsDir, "strata-serve.log");
    }

    private static EngineProcess Launch(string exe, string args, string workDir, string logName)
    {
        // 子进程「起没起来、活了多久、退出码是多少」单独落盘。
        // 2026-12-18 排查 exit code 5 时，strata-serve.log 一行都没有 = 完全没有证据，
        // 只能靠反复试探。这份日志把「进程创建」这一环单独记录，避免再瞎猜。
        void D(string m) => AppLog.LaunchTrace(m);

        D($"Launch 开始 exe={exe} workDir={workDir} 管理员={IsElevated()}");

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // 清代理：本机沙盒代理会把引擎下载/连接 502 挡死
        foreach (var k in new[] { "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "https_proxy", "http_proxy", "all_proxy" })
            psi.EnvironmentVariables.Remove(k);

        var logPath = Path.Combine(AppLog.LogDirectory, logName);
        var child = new EngineProcess { StartInfo = psi, EnableRaisingEvents = true };
        var writer = TextWriter.Synchronized(new StreamWriter(logPath, append: true, Encoding.UTF8) { AutoFlush = true });
        var streams = 2;
        var t0 = DateTime.Now;
        void Receive(string? line, bool stderr)
        {
            try
            {
                if (line is null)
                {
                    if (Interlocked.Decrement(ref streams) == 0) writer.Dispose();
                    return;
                }
                Interlocked.Increment(ref child.Counters.Lines);
                if (EngineStartup.IsMtpError(line)) child.MtpError = true;
                writer.WriteLine(line);
                if (stderr) D($"stderr: {line}");
            }
            catch (IOException ex) { D($"日志写入失败: {ex.Message}"); }
        }
        child.OutputDataReceived += (_, e) => Receive(e.Data, false);
        child.ErrorDataReceived += (_, e) => Receive(e.Data, true);
        child.Exited += (_, _) => D($"Exited PID={child.Id} code={child.ExitCode} 存活={child.DurationText}");
        try
        {
            child.Start();
        }
        catch (Exception ex)
        {
            writer.Dispose();
            child.Dispose();
            D($"!!! child.Start() 抛异常: {ex.GetType().Name}: {ex.Message}");
            throw;
        }
        D($"Start() 返回 OK PID={child.Id} 启动耗时={(DateTime.Now - t0).TotalMilliseconds:0}ms");
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        AppLog.Info($"引擎子进程已起: {exe} {args} → PID {child.Id}，日志 {logPath}");
        return child;
    }

    /// <summary>诊断用：判定当前进程是否管理员。</summary>
    private static bool IsElevated()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            var p = new System.Security.Principal.WindowsPrincipal(id);
            return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private static void RunHidden(string exe, string args, string? workDir = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            WorkingDirectory = workDir ?? Path.GetTempPath(),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi);
        p?.WaitForExit(15000);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
    }
}
