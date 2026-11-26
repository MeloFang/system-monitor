using System.IO;
using SystemMonitor.Core.Engines;

namespace SystemMonitor.Services;

/// <summary>
/// 实时指标（尽力实现）：Strata 尾读 *.engine.log 的 serve 行；Ollama 模型级显存靠 /api/ps（由 EngineControlService 探测），
/// tok/s 靠最近一次加载请求的 done 对象。读不到一律 null → 界面 "--"。
/// </summary>
public sealed class MetricsService
{
    private string? _logPath;
    private long _offset;

    public StrataServeMetrics? StrataLatest { get; private set; }
    public double? StableGenTok { get; private set; }
    public double? StablePromptTok { get; private set; }
    public int? StrataMaxContext { get; private set; }

    /// <summary>上下文占用估算：末次 serve 的 (prompt+generated)/max-context。无实时 telemetry，尽力口径。</summary>
    public double? StrataContextPct => StrataLogParser.ContextPct(StrataLatest, StrataMaxContext);
    public double? OllamaTok { get; set; }
    public double? OllamaPromptTok { get; set; }

    // llama.cpp 的 prompt 行先出现、生成行后出现，跨行拼接成一个记录
    private (int Tok, double Tps)? _pendingPrompt;

    /// <summary>UI 每秒调用：尾读 llama.cpp serve 日志（增量，FileShare.ReadWrite）。</summary>
    public void Tick()
    {
        try
        {
            // 2026-11-23：第二引擎已从 Strata 换 llama.cpp，日志在 SystemMonitor\logs\llamacpp-serve.log
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"SystemMonitor\logs");
            FileInfo? latest = null;
            if (Directory.Exists(dir))
            {
                var fi = new FileInfo(Path.Combine(dir, "llamacpp-serve.log"));
                if (fi.Exists) latest = fi;
            }
            if (latest is null) return;
            if (latest.FullName != _logPath) { _logPath = latest.FullName; _offset = 0; }
            if (latest.Length < _offset) _offset = 0;

            using var fs = new FileStream(latest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fs.Seek(_offset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                // llama.cpp：prompt eval 行先到，生成 eval 行后到，拼成一条记录
                if (StrataLogParser.TryParseLlamaPromptEval(line) is { } p) _pendingPrompt = p;
                if (StrataLogParser.TryParseLlamaEval(line) is { } g && _pendingPrompt is { } pp)
                {
                    var m = StrataLogParser.BuildLlamaMetrics(pp, g);
                    StrataLatest = m;
                    if (m.GenStable) StableGenTok = m.GenTokPerSec;
                    if (m.PromptStable) StablePromptTok = m.PromptTokPerSec;
                }
                if (StrataLogParser.TryParseLlamaContext(line) is { } ctx) StrataMaxContext = ctx;
                if (StrataLogParser.TryParseContextCells(line) is { } cells) StrataMaxContext = cells;
            }
            _offset = fs.Position;
        }
        catch { }
    }
}
