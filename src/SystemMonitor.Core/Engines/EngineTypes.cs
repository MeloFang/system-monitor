namespace SystemMonitor.Core.Engines;

/// <summary>
/// 本机唯一的推理引擎：RustingStrata（纯 Rust GGUF 引擎，MoE 专家可落 CPU）。
/// r49（2026-12-18）：Ollama 已从本机卸载，原先「Ollama / Strata 双引擎互斥切换」的
/// 整套模型（EngineKind、分段标签、切换按钮、显存互斥等待）随之删除，本文件只留单引擎常量。
/// </summary>
public static class EngineInfo
{
    /// <summary>给 HTTP 客户端用的基址（带协议头）。</summary>
    public const string Endpoint = "http://127.0.0.1:8086";

    /// <summary>
    /// RustingStrata 的 <c>--addr</c> 只要 host:port，不能带 http:// 前缀
    /// （带前缀会报 os error 11001「不知道这样的主机」）。其余地方一律用 <see cref="Endpoint"/>。
    /// </summary>
    public const string ListenAddr = "127.0.0.1:8086";

    public const string DisplayName = "RustingStrata";
}

/// <summary>引擎某一时刻的运行状态（探测所得，外部启动的进程 Pid 可能为 null）。</summary>
public sealed record EngineStatus(
    bool Running,
    int? Pid,
    DateTime? Since,
    string? Model);

/// <summary>本地 GGUF 落地模型：models 目录下一个 .gguf（或一组分包）就是一个模型。</summary>
public sealed record StrataModelInfo(string Family, string Quant, string GgufPath)
{
    public string Display => $"{Family} {Quant}";

    /// <summary>列表显示用：完整文件名（去掉 .gguf），避免 family/quant 两段拼起来被截断。</summary>
    public string FileName => System.IO.Path.GetFileNameWithoutExtension(GgufPath);

    /// <summary>界面展示名：分包模型去掉 -00001-of-00002 尾巴，单文件等同 FileName。</summary>
    public string Label => StrataModelNaming.StripShardSuffix(FileName);

    /// <summary>右侧体积标签，读不到就留空（不抛异常）。分包模型按全部分片合计。</summary>
    public string SizeText
    {
        get
        {
            try
            {
                long total = 0;
                foreach (var p in StrataModelNaming.ShardSiblings(GgufPath))
                    total += new System.IO.FileInfo(p).Length;
                return $"{total / 1073741824.0:0.0} GB";
            }
            catch { return ""; }
        }
    }
}

/// <summary>引擎日志一行 serve 记录的解析结果。</summary>
public sealed record StrataServeMetrics(
    int PromptTokens, int Reused, int Read,
    double PromptMs, double PromptTokPerSec,
    int Generated, double GenMs, double GenTokPerSec)
{
    public double CacheHit => Reused + Read > 0 ? (double)Reused / (Reused + Read) * 100 : 0;

    // 小样本（如 1 token/1ms）会算出失真的瞬时尖峰，展示只采纳稳定样本
    public bool GenStable => Generated >= 32;
    public bool PromptStable => PromptTokens >= 32;
}
