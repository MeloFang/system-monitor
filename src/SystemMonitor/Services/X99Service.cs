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
    private readonly CancellationTokenSource _cts = new();

    public X99Snapshot Latest { get; private set; } = new();
    public bool Online { get; private set; }
    public readonly List<double> HistCpu = new(), HistMem = new(), HistGpu = new();

    /// <summary>远程模型列表与活跃状态；拉取失败保留旧值（离线时不清空）。</summary>
    public X99ModelSnapshot? Models { get; private set; }
    /// <summary>正在启动的远程模型名；null = 空闲。UI 侧据此显示 busy 态。</summary>
    public string? BusyModel { get; private set; }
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
        Changed?.Invoke();
    }

    /// <summary>拉远程模型面板的 /api/models；失败只保留旧值，不影响硬件监控。</summary>
    private async Task PollModelsAsync()
    {
        try
        {
            var json = await _http.GetStringAsync(ModelApi);
            var snap = X99ModelParser.Parse(json);
            if (snap is not null) Models = snap;
        }
        catch { /* 模型面板离线：保留旧列表，UI 显示 -- */ }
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
        LastError = null;
        Changed?.Invoke();
        try
        {
            var json = await _http.GetStringAsync(SwitchApi + Uri.EscapeDataString(name));
            var (ok, msg) = X99ModelParser.ParseSwitch(json);
            if (!ok) LastError = string.IsNullOrEmpty(msg) ? "远程启动失败" : msg;
            // 面板切换后需数秒就绪：立即拉一次状态，UI 会随后续 5s 轮询收敛。
            await PollModelsAsync();
            return (ok, msg);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return (false, ex.Message);
        }
        finally
        {
            BusyModel = null;
            Changed?.Invoke();
        }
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
    }
}
