using System.IO;
using SystemMonitor.Core.Engines;

namespace SystemMonitor.Services;

/// <summary>
/// 实时指标（尽力实现）：
/// · RustingStrata —— 优先读 `--usage-log` 的 JSONL（每个请求一行，字段稳），
///   读不到再退回尾读 serve stdout 的 done 行。
/// 读不到一律 null → 界面 "--"。
/// r49：Ollama 卸载后删除 OllamaTok / OllamaPromptTok 两条支路。
/// </summary>
public sealed class MetricsService
{
    private string? _logPath;
    private long _offset;

    private string? _usagePath;
    private long _usageOffset;

    public StrataServeMetrics? StrataLatest { get; private set; }
    public double? StableGenTok { get; private set; }
    public double? StablePromptTok { get; private set; }
    public int? StrataMaxContext { get; private set; }

    /// <summary>上下文占用估算：末次请求的 (prompt+generated)/max-context。无实时 telemetry，尽力口径。</summary>
    public double? StrataContextPct => StrataLogParser.ContextPct(StrataLatest, StrataMaxContext);

    // llama.cpp 的 prompt 行先出现、生成行后出现，跨行拼接（旧引擎留档，读不到不影响 Strata）
    private (int Tok, double Tps)? _pendingPrompt;

    /// <summary>UI 每秒调用。</summary>
    public void Tick()
    {
        TickStrataUsageLog();
        TickStrataStdout();
    }

    private static string LogDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"SystemMonitor\logs");

    /// <summary>
    /// RustingStrata 的 --usage-log：每请求一行 JSON
    /// {"at":…,"cached_tokens":0,"completion_tokens":64,"decode_ms":1035.8,"finish":"length",
    ///  "key":"","model":"Qwen4-35B-A3B","prefill_ms":921.1,"prompt_tokens":30,"system_tokens":13}
    /// </summary>
    private void TickStrataUsageLog()
    {
        try
        {
            var path = Path.Combine(LogDir, "strata-usage.jsonl");
            var fi = new FileInfo(path);
            if (!fi.Exists) return;
            if (fi.FullName != _usagePath) { _usagePath = fi.FullName; _usageOffset = 0; }
            if (fi.Length < _usageOffset) _usageOffset = 0;

            using var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fs.Seek(_usageOffset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                // 半行/坏行会被解析器吞掉，返回 null；断点只按已读字节推进，下次 Tick 不会重复读整文件
                if (StrataLogParser.TryParseUsageLine(line) is { } m) Apply(m);
            }
            _usageOffset = fs.Position;
        }
        catch { }
    }

    private void TickStrataStdout()
    {
        try
        {
            var fi = new FileInfo(Path.Combine(LogDir, "strata-serve.log"));
            if (!fi.Exists) return;
            if (fi.FullName != _logPath) { _logPath = fi.FullName; _offset = 0; }
            if (fi.Length < _offset) _offset = 0;

            using var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fs.Seek(_offset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (StrataLogParser.TryParseStrataSettingsCtx(line) is { } ctx) StrataMaxContext = ctx;
                if (StrataLogParser.TryParseStrataDoneLine(line) is { } m) Apply(m);
                // 旧 llama.cpp 日志格式（留档）：prompt 行先到、生成行后到
                if (StrataLogParser.TryParseLlamaPromptEval(line) is { } p) _pendingPrompt = p;
                if (StrataLogParser.TryParseLlamaEval(line) is { } g && _pendingPrompt is { } pp)
                {
                    Apply(StrataLogParser.BuildLlamaMetrics(pp, g));
                    _pendingPrompt = null;
                }
            }
            _offset = fs.Position;
        }
        catch { }
    }

    private void Apply(StrataServeMetrics m)
    {
        StrataLatest = m;
        if (m.GenStable) StableGenTok = m.GenTokPerSec;
        if (m.PromptStable) StablePromptTok = m.PromptTokPerSec;
    }
}
