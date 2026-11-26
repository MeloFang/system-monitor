using System.Globalization;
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
