using System.Text.Json;

namespace SystemMonitor.Core.Engines;

/// <summary>
/// engine-state.json：上次加载的模型 / 显存基线。
/// r49：Ollama 卸载后 <c>Active</c> / <c>OllamaModel</c> 字段作废 —— 只剩一个引擎，
/// 「哪个是活跃引擎」不再有歧义。旧 json 里这两个键会被自然忽略，不需迁移。
/// </summary>
public sealed class EngineState
{
    public string? StrataFamily { get; set; }
    public string? StrataQuant { get; set; }
    public double? VramBaseline { get; set; }

    /// <summary>
    /// MTP 投机解码档位（每步草稿数）。三态，null 与 0 语义不同：
    /// <list type="bullet">
    /// <item><c>null</c>（默认）：启动时不传 <c>--mtp</c>，让引擎读 <c>strata calibrate</c>
    ///   写下的校准文件自行决定。这是 2026-12-21 之前的行为，保留为默认。</item>
    /// <item><c>0</c>：显式传 <c>--mtp 0</c>，强制关闭。</item>
    /// <item><c>N&gt;0</c>：显式传 <c>--mtp N</c>，强制该档位。</item>
    /// </list>
    /// 为什么要有这个字段：r56 之前 <c>LaunchStrata</c> 把 <c>--mtp 1</c> 硬编码在参数里，
    /// 命令行优先于校准文件，导致 calibrate 选出的 <c>mtp=0</c> 永远被静默覆盖。
    /// </summary>
    public int? MtpDrafts { get; set; }

    public static EngineState Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<EngineState>(File.ReadAllText(path)) ?? new EngineState();
        }
        catch { }
        return new EngineState();
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
