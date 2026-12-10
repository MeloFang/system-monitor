using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using SystemMonitor.Core.Diagnostics;
using SystemMonitor.Core.Engines;

namespace SystemMonitor.Services;

/// <summary>
/// 引擎起停/切换/互斥/PID 跟踪。单活跃引擎；切换 = 停当前 → 显存回落校验 → 起目标。
/// 全部耗时操作在后台线程；Changed 事件在后台线程触发，UI 侧自行 Dispatcher  marshal。
/// </summary>
public sealed class EngineControlService : IDisposable
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string OllamaExePath = Path.Combine(LocalAppData, @"Programs\Ollama\ollama.exe");
    // r30: 第二引擎从 Strata 换成 CUDA 版 llama.cpp（llama.app 装在 WindowsApps）
    public static readonly string StrataCmdPath = Path.Combine(LocalAppData, @"Microsoft\WindowsApps\llama.exe");
    public const string StrataModelsDir = @"E:\llama.cpp\models";
    // llama.cpp CUDA 运行时 DLL 所在目录（llama.exe 需要它在 PATH 才能找到 cublasLt64_13.dll）
    public const string CudaBinDir = @"C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.5\bin\x64";

    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
    private readonly Func<double?> _vramUsed;
    private readonly string _statePath;
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<EngineKind, Runtime> _rt = new()
    {
        [EngineKind.Ollama] = new Runtime(),
        [EngineKind.Strata] = new Runtime(),
    };

    private sealed class Runtime
    {
        public Process? Child;
        public bool Running;
        public int? Pid;
        public DateTime? Since;
        public string? Model;
    }

    public EngineState State { get; private set; }
    public bool IsBusy { get; private set; }
    public string? BusyText { get; private set; }
    /// <summary>当前正在起停/加载的引擎，供 UI 做「启动中」琥珀色反馈。</summary>
    public EngineKind? BusyKind { get; private set; }
    public string? LastError { get; private set; }
    public string? LastWarning { get; private set; }

    /// <summary>
    /// 上次起停/加载操作的常驻结果：成功/失败、目标模型、原因、时间。
    /// UI 在摘要条下常驻显示，避免只靠几秒就消失的 toast。
    /// </summary>
    public sealed record LastAction(bool Ok, string Engine, string Model, string Detail, DateTime At);
    public LastAction? LastActionResult { get; private set; }
    public void SetLastAction(bool ok, EngineKind kind, string model, string detail)
    {
        LastActionResult = new LastAction(ok, EngineInfo.DisplayName(kind), model, detail, DateTime.Now);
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

    public EngineStatus Status(EngineKind kind)
    {
        var r = _rt[kind];
        return new EngineStatus(kind, r.Running, r.Pid, r.Since, r.Model);
    }

    public EngineKind? Active
    {
        get
        {
            if (_rt[EngineKind.Ollama].Running && State.Active == "ollama") return EngineKind.Ollama;
            if (_rt[EngineKind.Strata].Running && State.Active == "strata") return EngineKind.Strata;
            if (_rt[EngineKind.Ollama].Running) return EngineKind.Ollama;
            if (_rt[EngineKind.Strata].Running) return EngineKind.Strata;
            return null;
        }
    }

    // ---------- 探测 ----------

    private async Task ProbeLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await ProbeAsync(EngineKind.Ollama);
                await ProbeAsync(EngineKind.Strata);
                if (!_rt[EngineKind.Ollama].Running && !_rt[EngineKind.Strata].Running && _vramUsed() is { } baseUsed)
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

    private async Task ProbeAsync(EngineKind kind)
    {
        var r = _rt[kind];
        bool up;
        string? model = null;
        try
        {
            if (kind == EngineKind.Ollama)
            {
                using var v = await _http.GetAsync(EngineInfo.OllamaEndpoint + "/api/version");
                up = v.IsSuccessStatusCode;
                if (up)
                {
                    using var ps = await _http.GetAsync(EngineInfo.OllamaEndpoint + "/api/ps");
                    if (ps.IsSuccessStatusCode)
                        (model, _) = OllamaJson.ParsePs(await ps.Content.ReadAsStringAsync());
                }
            }
            else
            {
                using var m = await _http.GetAsync(EngineInfo.StrataEndpoint + "/v1/models");
                up = m.IsSuccessStatusCode;
                if (up) model = State.StrataFamily is null ? null : $"{State.StrataFamily} {State.StrataQuant}";
            }
        }
        catch { up = false; }

        if (up != r.Running)
        {
            r.Running = up;
            if (!up) { r.Child = null; r.Pid = null; r.Since = null; }
            else if (r.Child is { } c && !c.HasExited) { r.Pid = c.Id; r.Since = c.StartTime; }
            AppLog.Info($"引擎探测: {EngineInfo.DisplayName(kind)} {(up ? "运行中" : "已停止")}");
        }
        if (up && model is not null) r.Model = model;
        if (up && r.Pid is null && r.Child is { } c2 && !c2.HasExited) r.Pid = c2.Id;
    }

    private async Task<bool> WaitReadyAsync(EngineKind kind, int timeoutSec)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < timeoutSec)
        {
            await ProbeAsync(kind);
            if (_rt[kind].Running) return true;
            // 显性化：每秒更新已等待时长，让用户明确知道"还在加载、没卡死"
            BusyText = $"等待 {EngineInfo.DisplayName(kind)} 就绪… {sw.Elapsed.TotalSeconds:0}s / {timeoutSec}s";
            Changed?.Invoke();
            await Task.Delay(1000);
        }
        return false;
    }

    private async Task WaitVramReleasedAsync()
    {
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

    public async Task<bool> StartAsync(EngineKind kind, string? model = null, bool silent = false)
    {
        if (IsBusy) return false;
        IsBusy = true; LastError = null; LastWarning = null;
        BusyKind = kind;
        BusyText = $"正在启动 {EngineInfo.DisplayName(kind)}…"; Changed?.Invoke();
        try
        {
            var other = kind == EngineKind.Ollama ? EngineKind.Strata : EngineKind.Ollama;
            if (_rt[other].Running)
            {
                BusyText = $"互斥：先停 {EngineInfo.DisplayName(other)}…"; Changed?.Invoke();
                await StopCoreAsync(other);
                BusyText = "等待显存回落…"; Changed?.Invoke();
                await WaitVramReleasedAsync();
            }

            Process child;
            if (kind == EngineKind.Ollama)
            {
                child = Launch(OllamaExePath, "serve", Path.GetDirectoryName(OllamaExePath)!, "ollama-serve.log",
                    ("OLLAMA_HOST", "127.0.0.1:11434"));
            }
            else
            {
                var gguf = FindGguf(model) ?? DefaultStrataGguf();
                if (gguf is null) { LastError = "E:\\llama.cpp\\models 下没有 .gguf 模型"; return false; }
                // r43: 与 E:\llama.cpp\启动Qwen4-35B.bat 完全对齐（端口 8086 / n-cpu-moe 20 /
                // lazy-mode + load-mode none / --parallel 1），保证「面板起」与「手点 bat 起」
                // 是同一个服务，OpenCode 的 qwen4 provider 无需改指向，两条入口不再互相踩。
                // 上下文按模型分档：Qwen4 走 bat 实测的 256K（15.1G 稳跑），其余模型回落 128K 保守档，
                // 避免 18.9G 的 heretic 在 256K KV cache 下爆 16G 显存。
                var ctx = gguf.Contains("Qwen4", StringComparison.OrdinalIgnoreCase) ? 262144 : 131072;
                var args = $"serve -m \"{gguf}\" -ngl 99 --n-cpu-moe 20 " +
                           "--lazy-mode on -ot per_layer_token_embd=CPU --load-mode none " +
                           $"-c {ctx} --parallel 1 -fa on " +
                           "--cache-type-k q8_0 --cache-type-v q8_0 --port 8086";
                child = Launch(StrataCmdPath, args, @"E:\llama.cpp", "llamacpp-serve.log",
                    ("PATH", CudaBinDir + ";" + Environment.GetEnvironmentVariable("PATH")));
            }
            var r = _rt[kind];
            r.Child = child; r.Since = DateTime.Now;
            r.Model = model ?? (kind == EngineKind.Ollama ? State.OllamaModel : $"{State.StrataFamily} {State.StrataQuant}");

            BusyText = kind == EngineKind.Strata
                ? $"等待 {EngineInfo.DisplayName(kind)} 就绪（首次加载可能数分钟）…"
                : $"等待 {EngineInfo.DisplayName(kind)} 就绪…"; Changed?.Invoke();
            if (!await WaitReadyAsync(kind, kind == EngineKind.Ollama ? 30 : 240))
            {
                LastError = $"{EngineInfo.DisplayName(kind)} 启动超时，详见日志目录";
                AppLog.Error(LastError, null);
                SetLastAction(false, kind, r.Model ?? model ?? "", LastError);
                return false;
            }
            State.Active = kind == EngineKind.Ollama ? "ollama" : "strata";
            State.Save(_statePath);
            if (!silent) AppLog.Info($"引擎已启动: {EngineInfo.DisplayName(kind)} · {r.Model}");
            SetLastAction(true, kind, r.Model ?? model ?? "", $"已就绪 · {EngineInfo.Endpoint(kind)}");
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AppLog.Error($"启动 {kind} 失败", ex);
            return false;
        }
        finally
        {
            IsBusy = false; BusyText = null; BusyKind = null; Changed?.Invoke();
        }
    }

    public async Task StopAsync(EngineKind kind)
    {
        if (IsBusy) return;
        IsBusy = true; BusyKind = kind; BusyText = $"正在停止 {EngineInfo.DisplayName(kind)}…"; Changed?.Invoke();
        try
        {
            await StopCoreAsync(kind);
            if (State.Active == (kind == EngineKind.Ollama ? "ollama" : "strata")) State.Active = null;
            State.Save(_statePath);
        }
        catch (Exception ex) { LastError = ex.Message; AppLog.Error($"停止 {kind} 失败", ex); }
        finally { IsBusy = false; BusyText = null; BusyKind = null; Changed?.Invoke(); }
    }

    private async Task StopCoreAsync(EngineKind kind)
    {
        var r = _rt[kind];
        try
        {
            if (kind == EngineKind.Ollama)
            {
                // 关键：Ollama 桌面托盘 app.exe 会守护 serve，kill 掉 serve 后 3 秒内自动重启。
                // 切换时必须先退守护，再杀 serve，否则互斥失效、两引擎同时占显存。
                RunHidden("taskkill.exe", "/F /IM \"ollama app.exe\"");
                RunHidden("taskkill.exe", "/F /IM ollama.exe");
            }
            else
            {
                // r30: llama.cpp 没有 stop 子命令，直接杀进程
                RunHidden("taskkill.exe", "/F /IM llama.exe");
            }
            // 程序自己起的实例兜底（若存在且还活着）
            if (r.Child is { HasExited: false } c) c.Kill(entireProcessTree: true);
        }
        catch (Exception ex) { AppLog.Warn($"停止 {kind} 失败，回退等待端口关闭", ex); }

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < 10)
        {
            await ProbeAsync(kind);
            if (!r.Running) break;
            await Task.Delay(500);
        }
        r.Child = null; r.Running = false; r.Pid = null; r.Since = null;
    }

    /// <summary>切换 = 启动目标（内部先停另一个 + 显存校验）。</summary>
    public Task<bool> SwitchAsync(EngineKind target) => StartAsync(target);

    // ---------- 模型 ----------

    public async Task<List<OllamaModelInfo>> ListOllamaModelsAsync()
    {
        try
        {
            using var r = await _http.GetAsync(EngineInfo.OllamaEndpoint + "/api/tags");
            return r.IsSuccessStatusCode ? OllamaJson.ParseTags(await r.Content.ReadAsStringAsync()) : new();
        }
        catch { return new(); }
    }

    public static List<StrataModelInfo> ListStrataModels()
    {
        // r30: llama.cpp 的 gguf 可平铺在 models 目录，也可放在各自子目录里（如 Qwen4-35B-A3B/）。
        // r42: 改为递归扫描，兼容子目录；分包 gguf（-00001-of-00002）只列第 1 片，
        //      因为 llama.cpp 只需 -m 指向首片即会自动串起其余分片，第 2 片单独列出会重复。
        var list = new List<StrataModelInfo>();
        try
        {
            foreach (var gguf in Directory.GetFiles(StrataModelsDir, "*.gguf", SearchOption.AllDirectories))
            {
                var name = Path.GetFileNameWithoutExtension(gguf);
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

    private static (string? Fam, string? Quant) ResolveStrataModel(string? display)
    {
        if (display is not null)
        {
            var i = display.IndexOf(' ');
            if (i > 0) return (display[..i], display[(i + 1)..]);
        }
        var saved = EngineState.Load(Path.Combine(AppLog.LogDirectory, "engine-state.json"));
        if (saved.StrataFamily is not null) return (saved.StrataFamily, saved.StrataQuant);
        var first = ListStrataModels().FirstOrDefault();
        return (first?.Family, first?.Quant);
    }

    /// <summary>Ollama 点选加载：未运行先启动；空 prompt 的 generate 只加载不产出。</summary>
    public async Task<bool> LoadOllamaModelAsync(string name)
    {
        if (!_rt[EngineKind.Ollama].Running && !await StartAsync(EngineKind.Ollama, name)) return false;
        IsBusy = true; BusyKind = EngineKind.Ollama; BusyText = $"加载模型 {name}…"; Changed?.Invoke();
        try
        {
            using var longHttp = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMinutes(3) };
            var body = JsonSerializer.Serialize(new { model = name, prompt = "", stream = false, keep_alive = "30m" });
            using var r = await longHttp.PostAsync(EngineInfo.OllamaEndpoint + "/api/generate",
                new StringContent(body, Encoding.UTF8, "application/json"));
            if (!r.IsSuccessStatusCode) { LastError = $"加载 {name} 失败: HTTP {(int)r.StatusCode}"; return false; }
            var (tok, ptok) = OllamaJson.ParseDone(await r.Content.ReadAsStringAsync());
            LastOllamaDone = (tok, ptok);
            _rt[EngineKind.Ollama].Model = name;
            State.OllamaModel = name; State.Active = "ollama"; State.Save(_statePath);
            return true;
        }
        catch (Exception ex) { LastError = ex.Message; AppLog.Error($"加载 {name} 失败", ex); return false; }
        finally { IsBusy = false; BusyText = null; BusyKind = null; Changed?.Invoke(); }
    }

    public (double? Tok, double? PromptTok)? LastOllamaDone { get; private set; }

    public async Task<bool> LoadStrataAsync(string family, string quant)
    {
        // r30: family/quant 由单个 gguf 文件名拆出；quant 为空（QUANT 未选中）时直接按 family 定位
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
        if (ggufPath is null) { LastError = "E:\\llama.cpp\\models 下没有 .gguf 模型"; return false; }
        State.StrataFamily = family; State.StrataQuant = quant; State.Save(_statePath);
        if (_rt[EngineKind.Strata].Running)
        {
            IsBusy = true; BusyKind = EngineKind.Strata; BusyText = "重启 llama.cpp 以加载所选模型…"; Changed?.Invoke();
            try { await StopCoreAsync(EngineKind.Strata); await WaitVramReleasedAsync(); }
            finally { IsBusy = false; BusyKind = null; Changed?.Invoke(); }
        }
        return await StartAsync(EngineKind.Strata, display);
    }

    // ---------- 进程 ----------

    private static Process Launch(string exe, string args, string workDir, string logName, params (string, string)[] env)
    {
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
        foreach (var (k, v) in env) psi.EnvironmentVariables[k] = v;

        var logPath = Path.Combine(AppLog.LogDirectory, logName);
        var child = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var writer = new StreamWriter(logPath, append: true, Encoding.UTF8) { AutoFlush = true };
        child.OutputDataReceived += (_, e) => { if (e.Data is not null) writer.WriteLine(e.Data); };
        child.ErrorDataReceived += (_, e) => { if (e.Data is not null) writer.WriteLine(e.Data); };
        child.Exited += (_, _) => { try { writer.Dispose(); } catch { } };
        child.Start();
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        AppLog.Info($"引擎子进程已起: {exe} {args} → PID {child.Id}，日志 {logPath}");
        return child;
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
