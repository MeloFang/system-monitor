namespace SystemMonitor.Core.Engines;

public enum EngineKind { Ollama, Strata }

public static class EngineInfo
{
    public const string OllamaEndpoint = "http://127.0.0.1:11434";
    // r43: 端口与 E:\llama.cpp\启动Qwen4-35B.bat 统一到 8086 ——
    // 同一台机器只跑一个 35B，端口不再分两轨，OpenCode qwen4 provider 无需切换即可命中。
    public const string StrataEndpoint = "http://127.0.0.1:8086";

    public static string Endpoint(EngineKind kind) => kind == EngineKind.Ollama ? OllamaEndpoint : StrataEndpoint;
    public static string DisplayName(EngineKind kind) => kind == EngineKind.Ollama ? "Ollama" : "llama.cpp";
}

/// <summary>某引擎某一时刻的运行状态（探测所得，外部启动的进程 Pid 可能为 null）。</summary>
public sealed record EngineStatus(
    EngineKind Kind,
    bool Running,
    int? Pid,
    DateTime? Since,
    string? Model);

/// <summary>llama.cpp 落地模型：models 目录下一个 .gguf 就是一个模型。</summary>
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

public sealed record OllamaModelInfo(string Name, long SizeBytes)
{
    public string SizeText => $"{SizeBytes / 1073741824.0:0.0} GB";
}

/// <summary>Strata engine.log 一行 serve 记录的解析结果。</summary>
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
