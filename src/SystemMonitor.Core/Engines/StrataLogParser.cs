using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SystemMonitor.Core.Engines;

/// <summary>
/// 解析 Strata engine.log 的 serve 行，例：
/// strata serve: session 0: prompt 35 tokens = 0 reused + 35 read in 885 ms (39.5 tok/s), 700 generated in 25256 ms (27.7 tok/s), drafts accepted 0 of 0 (length)
/// </summary>
public static class StrataLogParser
{
    private static readonly Regex ServeLine = new(
        @"prompt (\d+) tokens = (\d+) reused \+ (\d+) read in ([\d.]+) ms \(([\d.]+) tok/s\), (\d+) generated in ([\d.]+) ms \(([\d.]+) tok/s\)",
        RegexOptions.Compiled);

    public static StrataServeMetrics? TryParseServeLine(string line)
    {
        var m = ServeLine.Match(line);
        if (!m.Success) return null;
        double D(int i) => double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        int I(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        return new StrataServeMetrics(I(1), I(2), I(3), D(4), D(5), I(6), D(7), D(8));
    }

    // ---------- RustingStrata（r48，2026-12-18 起第二引擎换回 Strata）----------
    // serve 的 stdout 每个请求一行 done：
    // [08:46:35] done: key=open model=Qwen4-35B-A3B prompt=30 tok (0 cached) -> 64 tok in 1.04 s, decode 61.8 tok/s, prefill 32.6 tok/s, expert hit rate 86.3%, MTP drafts accepted 27/37 (73.0%), finish=length
    // 注意：这条行里的 1.04 s 是 decode 总耗时，不是 token 数，别把 " in " 后面当 token。
    private static readonly Regex StrataDoneLine = new(
        @"done:.*?prompt=(\d+)\s*tok\s*\((\d+)\s*cached\).*?->\s*(\d+)\s*tok\s*in\s*([\d.]+)\s*s,\s*decode\s*([\d.]+)\s*tok/s,\s*prefill\s*([\d.]+)\s*tok/s",
        RegexOptions.Compiled);

    /// <summary>RustingStrata serve 的 done 行 → 统一指标记录。</summary>
    public static StrataServeMetrics? TryParseStrataDoneLine(string line)
    {
        var m = StrataDoneLine.Match(line);
        if (!m.Success) return null;
        double D(int i) => double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        int I(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        var promptTok = I(1);
        var cached = I(2);
        var gen = I(3);
        var genSec = D(4);
        var decodeTps = D(5);
        var prefillTps = D(6);
        return new StrataServeMetrics(
            PromptTokens: promptTok,
            Reused: cached,
            Read: Math.Max(promptTok - cached, 0),
            PromptMs: prefillTps > 0 ? promptTok / prefillTps * 1000 : 0,
            PromptTokPerSec: prefillTps,
            Generated: gen,
            GenMs: genSec * 1000,
            GenTokPerSec: decodeTps);
    }

    // serve 启动行：settings: ctx 524288, kv q8, chunk 4096 (calibration), mtp 1 (flag), threads 4 (calibration), cache-ram 4096 MB
    private static readonly Regex StrataSettingsCtx = new(@"settings:\s*ctx\s+(\d+)", RegexOptions.Compiled);

    /// <summary>RustingStrata 启动行 → 实际起的上下文容量。</summary>
    public static int? TryParseStrataSettingsCtx(string line)
    {
        var m = StrataSettingsCtx.Match(line);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// 解析 RustingStrata <c>--usage-log</c> 的一行 JSON（每请求一行，比解析 stdout 稳）：
    /// {"at":…,"cached_tokens":0,"completion_tokens":160,"decode_ms":3621.58,"finish":"length",
    ///  "key":"","model":"Qwen4-35B-A3B","prefill_ms":1558.71,"prompt_tokens":36,"system_tokens":13}
    /// 坏行/半行返回 null，不抛异常。
    /// </summary>
    public static StrataServeMetrics? TryParseUsageLine(string jsonLine)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!TryInt(root, "prompt_tokens", out var prompt)) return null;
            if (!TryInt(root, "completion_tokens", out var gen)) return null;
            TryInt(root, "cached_tokens", out var cached);
            TryNum(root, "prefill_ms", out var prefillMs);
            TryNum(root, "decode_ms", out var decodeMs);
            return new StrataServeMetrics(
                PromptTokens: prompt,
                Reused: cached,
                Read: Math.Max(prompt - cached, 0),
                PromptMs: prefillMs,
                PromptTokPerSec: prefillMs > 0 ? prompt / prefillMs * 1000 : 0,
                Generated: gen,
                GenMs: decodeMs,
                GenTokPerSec: decodeMs > 0 ? gen / decodeMs * 1000 : 0);
        }
        catch { return null; }
    }

    private static bool TryInt(JsonElement e, string name, out int value)
    {
        value = 0;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value);
    }

    private static bool TryNum(JsonElement e, string name, out double value)
    {
        value = 0;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out value);
    }

    /// <summary>
    /// 从 <c>GET /v1/models</c> 的返回里取第一个模型 id（引擎的 --alias 或 gguf 文件名）：
    /// {"data":[{"id":"Qwen4-35B-A3B-UD-IQ4_XS", …}],"object":"list"}
    /// 取不到返回 null，调用方退回 state.json 里的旧值。
    /// </summary>
    public static string? TryParseFirstModelId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var item in data.EnumerateArray())
                if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                    && id.GetString() is { Length: > 0 } s)
                    return s;
            return null;
        }
        catch { return null; }
    }

    // ---------- llama.cpp 日志（2026-11-23 起第二引擎换 llama.cpp）----------
    // 例：0.29.514.191 I slot print_timing: id 0 | task 102 | eval time = 1285.33 ms / 50 tokens ( 26.23 ms per token, 38.12 tokens per second)
    private static readonly Regex LlamaPromptEval = new(
        @"prompt eval time\s*=\s*([\d.]+)\s*ms\s*/\s*(\d+)\s*tokens\s*\(\s*[\d.]+\s*ms per token,\s*([\d.]+)\s*tokens per second\)",
        RegexOptions.Compiled);

    // 用负向断言排除 "prompt eval time"
    private static readonly Regex LlamaEval = new(
        @"(?<!prompt )eval time\s*=\s*([\d.]+)\s*ms\s*/\s*(\d+)\s*tokens\s*\(\s*[\d.]+\s*ms per token,\s*([\d.]+)\s*tokens per second\)",
        RegexOptions.Compiled);

    /// <summary>llama.cpp 的 prompt eval 行 → (tokens, tok/s)。</summary>
    public static (int Tok, double Tps)? TryParseLlamaPromptEval(string line)
    {
        var m = LlamaPromptEval.Match(line);
        if (!m.Success) return null;
        return (int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>llama.cpp 的生成 eval 行 → (tokens, tok/s)。</summary>
    public static (int Tok, double Tps)? TryParseLlamaEval(string line)
    {
        var m = LlamaEval.Match(line);
        if (!m.Success) return null;
        return (int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>把 llama.cpp 的 prompt/生成两行合并成统一的指标记录。</summary>
    public static StrataServeMetrics BuildLlamaMetrics(
        (int Tok, double Tps) prompt, (int Tok, double Tps) gen)
        => new(
            PromptTokens: prompt.Tok, Reused: 0, Read: prompt.Tok,
            PromptMs: prompt.Tps > 0 ? prompt.Tok / prompt.Tps * 1000 : 0, PromptTokPerSec: prompt.Tps,
            Generated: gen.Tok,
            GenMs: gen.Tps > 0 ? gen.Tok / gen.Tps * 1000 : 0, GenTokPerSec: gen.Tps);

    // llama.cpp 启动行：load_model: initializing, n_slots = 4, n_ctx_slot = 131072, kv_unified = 'true'
    private static readonly Regex LlamaCtxSlot = new(@"n_ctx_slot\s*=\s*(\d+)", RegexOptions.Compiled);

    public static int? TryParseLlamaContext(string line)
    {
        var m = LlamaCtxSlot.Match(line);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    private static readonly Regex ContextCells = new(@"context (\d+) cells", RegexOptions.Compiled);

    /// <summary>启动行「strata-q36: context 131072 cells, …」→ 上下文上限。</summary>
    public static int? TryParseContextCells(string line)
    {
        var m = ContextCells.Match(line);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>上下文占用估算（尽力口径）：末次 serve (prompt+generated)/max-context。</summary>
    public static double? ContextPct(StrataServeMetrics? m, int? maxContext)
        => m is not null && maxContext is > 0
            ? Math.Clamp((m.PromptTokens + m.Generated) / (double)maxContext.Value * 100, 0, 100)
            : null;
}
