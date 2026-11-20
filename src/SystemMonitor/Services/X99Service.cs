using System.Diagnostics;
using System.Net.Http;
using SystemMonitor.Core.Diagnostics;
using SystemMonitor.Core.Engines;

namespace SystemMonitor.Services;

/// <summary>
/// X99（mello）远程监控服务。5s 轮询 http://mello.local:8077/（仅 HTML，无 JSON）。
/// HttpClient UseProxy=false（mDNS/系统代理会挡死局域网）。失败保留旧值并置 Online=false。
/// Changed 在后台线程触发，UI 侧自行 Dispatcher marshal。
/// </summary>
public sealed class X99Service : IDisposable
{
    public const string Url = "http://mello.local:8077/";
    /// <summary>远程 llama 模型管理面板（与服务端口发现页同一台机器）。</summary>
    public const string ModelApi = "http://mello.local:8888/api/models";
    public const string SwitchApi = "http://mello.local:8888/api/switch/";

    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
    /// <summary>切换接口实测要 8s 才返回；轮询仍 3s，切换单独用长超时。</summary>
    private readonly HttpClient _switchHttp = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(90) };
    private readonly CancellationTokenSource _cts = new();

    public X99Snapshot Latest { get; private set; } = new();
    public bool Online { get; private set; }
    public readonly List<double> HistCpu = new(), HistMem = new(), HistGpu = new();

    /// <summary>远程模型列表与活跃状态；拉取失败保留旧值（离线时不清空）。</summary>
    public X99ModelSnapshot? Models { get; private set; }
    /// <summary>正在启动的远程模型名；null = 空闲。UI 侧据此显示 busy 态。</summary>
    public string? BusyModel { get; private set; }
    /// <summary>启动阶段文案：切换请求中 / 等待模型就绪（可能数十秒）。</summary>
    public string? BusyStage { get; private set; }

    /// <summary>X99 上的 Strata（Qwen3.8-Flash-Next 125B）状态；通过 ssh mello 查询 systemd 用户单元。</summary>
    public X99StrataInfo Strata { get; private set; } = new();
    /// <summary>Strata 正在启停中（systemd start/stop 返回快，但模型加载要几分钟）。</summary>
    public string? StrataBusy { get; private set; }

    public string? LastError { get; private set; }
    public event Action? Changed;

    public X99Service()
    {
        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            await PollAsync();
            try { await Task.Delay(5000, _cts.Token); } catch { }
        }
    }

    private async Task PollAsync()
    {
        try
        {
            var html = await _http.GetStringAsync(Url);
            var snap = X99HtmlParser.Parse(html);
            if (snap.Online)
            {
                Latest = snap;
                Online = true;
                Push(HistCpu, snap.CpuPct);
                Push(HistMem, snap.MemPct);
                Push(HistGpu, snap.GpuUtil);
            }
            else
            {
                Online = false;
                Latest = new X99Snapshot();
            }
        }
        catch
        {
            Online = false;
            Latest = new X99Snapshot();
        }
        await PollModelsAsync();
        PollStrata();
        Changed?.Invoke();
    }

    /// <summary>拉远程模型面板的 /api/models；失败只保留旧值，不影响硬件监控。</summary>
    private async Task PollModelsAsync()
    {
        try
        {
            var json = await _http.GetStringAsync(ModelApi);
            var snap = X99ModelParser.Parse(json);
            if (snap is not null)
            {
                await ProbeRunningPortsAsync(snap);
                Models = snap;
            }
        }
        catch { /* 模型面板离线：保留旧列表，UI 显示 -- */ }
    }

    /// <summary>
    /// 实测每个唯一端口的 /v1/models，把"真的在服务"的模型标为 Running。
    /// llama list 只看 systemd 单元，手工起的进程（如 :8083）它不认——这里补上。
    /// </summary>
    private async Task ProbeRunningPortsAsync(X99ModelSnapshot snap)
    {
        var ports = snap.Models.Select(m => m.Port).Distinct().ToArray();
        var tasks = ports.Select(async port =>
        {
            try
            {
                var json = await _http.GetStringAsync($"http://mello.local:{port}/v1/models");
                return (Port: port, ModelId: X99ModelParser.ParseRunningModelId(json));
            }
            catch { return (Port: port, ModelId: (string?)null); }
        }).ToArray();
        var results = await Task.WhenAll(tasks);
        foreach (var r in results)
        {
            if (r.ModelId is null) continue;
            foreach (var m in snap.Models.Where(m => m.Port == r.Port))
            {
                if (X99ModelParser.MatchesModel(r.ModelId, m))
                {
                    m.Running = true;
                    m.RunningModelId = r.ModelId;
                }
            }
        }
    }

    /// <summary>
    /// 启动/切换远程模型：GET /api/switch/{name}。远程无停止接口，启动另一个会互斥切掉旧的。
    /// 返回 (成功, 消息)；失败写 LastError，不改本地列表（下轮轮询会带回真实状态）。
    /// </summary>
    public async Task<(bool Ok, string Message)> SwitchModelAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || BusyModel is not null)
            return (false, BusyModel is null ? "模型名为空" : $"正在启动 {BusyModel}");
        BusyModel = name;
        BusyStage = "发送切换请求…";
        LastError = null;
        Changed?.Invoke();
        try
        {
            // 自动互斥：Strata 占着 8080 时先停它，再启 llama 模型。
            if (Strata.Active)
            {
                BusyStage = "停止 Strata 释放 8080…";
                Changed?.Invoke();
                var stopped = await Task.Run(() => Ssh("systemctl --user stop strata-serve 2>/dev/null && echo ok"));
                if (stopped != "ok") return (false, "无法停止 Strata（8080 仍被占用）");
                PollStrata();
                BusyStage = "发送切换请求…";
                Changed?.Invoke();
            }
            // 用长超时客户端：实测 /api/switch 返回要 8s，3s 轮询客户端必然误判失败。
            var json = await _switchHttp.GetStringAsync(SwitchApi + Uri.EscapeDataString(name));
            var (ok, msg) = X99ModelParser.ParseSwitch(json);
            if (!ok)
            {
                LastError = string.IsNullOrEmpty(msg) ? "远程启动失败" : msg;
                return (false, msg);
            }

            // 接口返回 success 时模型仍在加载（/v1/models 会回 503 Loading model）。
            // 每 3s 拉一次 /api/models，最多等 90s，直到目标模型 active=true。
            BusyStage = "模型加载中，等待就绪…";
            Changed?.Invoke();
            for (var waited = 0; waited < 90; waited += 3)
            {
                await Task.Delay(3000, _cts.Token);
                await PollModelsAsync();
                if (Models?.Active?.Name == name)
                {
                    BusyStage = null;
                    Changed?.Invoke();
                    return (true, "模型已就绪");
                }
            }
            BusyStage = null;
            LastError = "远程返回成功，但 90 秒内模型未就绪；请看 X99 日志";
            Changed?.Invoke();
            return (false, LastError);
        }
        catch (OperationCanceledException) { return (false, "已取消"); }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return (false, ex.Message);
        }
        finally
        {
            BusyModel = null;
            BusyStage = null;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// 在 X99 上执行只读查询命令（ssh mello，免密）。返回 stdout；失败返回 null。
    /// 统一短超时，避免 SSH 卡住拖垮 UI 轮询（后台线程调用）。
    /// </summary>
    private static string? Ssh(string remoteCommand)
    {
        try
        {
            var psi = new ProcessStartInfo("ssh")
            {
                ArgumentList = { "mello", remoteCommand },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return null;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(8000)) { p.Kill(); return null; }
            var output = outTask.GetAwaiter().GetResult().Trim();
            return p.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch { return null; }
    }

    /// <summary>轮询 Strata 用户单元状态（只读 is-active；不触碰正在运行的模型）。</summary>
    private void PollStrata()
    {
        var state = Ssh("systemctl --user is-active strata-serve 2>/dev/null") ?? "unknown";
        var installed = Ssh("test -f /home/mello/.config/systemd/user/strata-serve.service && echo yes") == "yes";
        Strata = new X99StrataInfo
        {
            State = state,
            Active = state == "active",
            Installed = installed || Strata.Installed,
        };
    }

    /// <summary>
    /// 启动 X99 的 Strata（systemd 用户单元），并自动停掉 llama 的当前模型以释放 8080。
    /// 返回 (成功, 消息)；只发命令，模型加载由远程 systemd 负责。
    /// </summary>
    public async Task<(bool Ok, string Message)> StartStrataAsync()
    {
        if (StrataBusy is not null) return (false, $"Strata 正在{StrataBusy}");
        StrataBusy = "启动";
        Changed?.Invoke();
        try
        {
            // 自动互斥：停掉 llama 当前活跃模型（systemd 系统单元），释放 8080。
            var active = Models?.Active;
            if (active is not null)
            {
                var stop = await Task.Run(() => Ssh($"sudo systemctl stop llama-{active.Name}.service 2>/dev/null && echo ok"));
                if (stop != "ok") return (false, $"无法停止 llama 模型 {active.Name}（8080 仍被占用）");
            }
            var start = await Task.Run(() => Ssh("systemctl --user start strata-serve 2>&1 && echo ok"));
            if (start is null || !start.Contains("ok")) return (false, "启动 strata-serve 失败，请看 /tmp/strata-serve.log");
            PollStrata();
            return (true, "strata-serve 已启动，模型加载需数分钟");
        }
        catch (Exception ex) { return (false, ex.Message); }
        finally { StrataBusy = null; Changed?.Invoke(); }
    }

    /// <summary>停止 X99 的 Strata（systemd 用户单元）。</summary>
    public async Task<(bool Ok, string Message)> StopStrataAsync()
    {
        if (StrataBusy is not null) return (false, $"Strata 正在{StrataBusy}");
        StrataBusy = "停止";
        Changed?.Invoke();
        try
        {
            var stop = await Task.Run(() => Ssh("systemctl --user stop strata-serve 2>&1 && echo ok"));
            if (stop is null || !stop.Contains("ok")) return (false, "停止 strata-serve 失败");
            PollStrata();
            return (true, "strata-serve 已停止，8080 已释放");
        }
        catch (Exception ex) { return (false, ex.Message); }
        finally { StrataBusy = null; Changed?.Invoke(); }
    }

    private static void Push(List<double> buf, double? v)
    {
        buf.Add(v ?? 0);
        if (buf.Count > 60) buf.RemoveAt(0);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
        _switchHttp.Dispose();
    }
}
