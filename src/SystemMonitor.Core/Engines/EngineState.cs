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

    // r58 删除了 MtpDrafts 字段：--mtp 与 --kv 已固定为实测最优解（MTP 1 / KV q4），不再可配。
    // 旧 engine-state.json 里的 "MtpDrafts": null 会被 JsonSerializer 当作未知键忽略，无需迁移。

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
