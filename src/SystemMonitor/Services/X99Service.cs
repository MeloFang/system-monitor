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

    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
    private readonly CancellationTokenSource _cts = new();

    public X99Snapshot Latest { get; private set; } = new();
    public bool Online { get; private set; }
    public readonly List<double> HistCpu = new(), HistMem = new(), HistGpu = new();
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
        Changed?.Invoke();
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
