using System.Globalization;
using System.Text.Json;

namespace SystemMonitor.Core.Engines;

/// <summary>
/// X99 远程 llama 模型管理器的一条模型记录（/api/models）。
/// Active = 面板配置认为的活跃（只看 systemd 单元）；Running = 端口实测真的在跑（含手工起的进程）。
/// </summary>
public sealed record X99ModelInfo(string Name, string Port, string Alias, string Context, bool Active)
{
    /// <summary>OpenAI 兼容基址；模型服务在远程机的 port 上，经 mDNS 名访问。</summary>
    public string Endpoint => $"http://mello.local:{Port}/v1";
    /// <summary>端口实测在运行（llama list 不认手工起的进程，这个才反映真实状态）。</summary>
    public bool Running { get; set; }
    /// <summary>实测端口返回的模型 id（GGUF 路径），用于确认是不是本模型。</summary>
    public string? RunningModelId { get; set; }
}

/// <summary>X99 远程模型管理快照：模型列表 + 设备级显存。</summary>
public sealed class X99ModelSnapshot
{
    public List<X99ModelInfo> Models { get; set; } = new();
    public double? VramUsedMb { get; set; }
    public double? VramTotalMb { get; set; }
    public double? VramPct { get; set; }
    /// <summary>配置认为的活跃模型（systemd 单元）。</summary>
    public X99ModelInfo? Active => Models.FirstOrDefault(m => m.Active);
    /// <summary>端口实测真正在跑的模型（含手工进程）；没有则回落配置 Active。</summary>
    public X99ModelInfo? Running => Models.FirstOrDefault(m => m.Running) ?? Active;
}

/// <summary>
/// 解析 X99 上 llama 模型管理面板的 /api/models JSON。
/// 纯逻辑、无网络；解析失败返回 null，由服务层保留旧值并降级。
/// </summary>
public static class X99ModelParser
{
    public static X99ModelSnapshot? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var result = new X99ModelSnapshot();
            if (root.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in models.EnumerateArray())
                {
                    if (m.ValueKind != JsonValueKind.Object) continue;
                    var name = Str(m, "name");
                    if (name.Length == 0) continue;
                    result.Models.Add(new X99ModelInfo(
                        name, Str(m, "port"), Str(m, "alias"), Str(m, "context"),
                        m.TryGetProperty("active", out var a) && (a.ValueKind == JsonValueKind.True)));
                }
            }

            if (root.TryGetProperty("vram", out var v) && v.ValueKind == JsonValueKind.Object)
            {
                result.VramUsedMb = Num(v, "used");
                result.VramTotalMb = Num(v, "total");
                result.VramPct = Num(v, "pct");
            }
            return result.Models.Count == 0 ? null : result;
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>
    /// 从 OpenAI 兼容 /v1/models 里取第一个模型 id（通常是 GGUF 路径）。
    /// 用于实测端口是否真的在服务，以及服务的是哪个模型。
    /// </summary>
    public static string? ParseRunningModelId(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                foreach (var m in data.EnumerateArray())
                    if (m.ValueKind == JsonValueKind.Object)
                    {
                        var id = Str(m, "id");
                        if (id.Length > 0) return id;
                    }
            if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
                return null; // 503 Loading model：端口活着但还没就绪
            return null;
        }
        catch { return null; }
    }

    /// <summary>把实测模型 id（GGUF 路径）与配置名匹配：路径中含同名目录/文件即视为该模型。</summary>
    public static bool MatchesModel(string? modelId, X99ModelInfo model)
    {
        if (string.IsNullOrEmpty(modelId)) return false;
        var id = modelId.Replace('\\', '/');
        var name = model.Name.Replace('-', '_');
        var alias = model.Alias.Replace('-', '_');
        var norm = id.Replace('-', '_');
        if (norm.Contains(name, StringComparison.OrdinalIgnoreCase)) return true;
        if (alias.Length > 0 && norm.Contains(alias, StringComparison.OrdinalIgnoreCase)) return true;
        // qwen35a3b ↔ Qwen3.8-35B-A3B：用别名兜底
        if (model.Name.StartsWith("qwen35a3b", StringComparison.OrdinalIgnoreCase)
            && norm.Contains("35b-a3b", StringComparison.OrdinalIgnoreCase)) return true;
        if (model.Name.StartsWith("huihui-qwen36", StringComparison.OrdinalIgnoreCase)
            && norm.Contains("qwen3.6-27b", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>解析 /api/switch/{name} 的返回体；缺 success 字段时按 false 处理。</summary>
    public static (bool Success, string Message) ParseSwitch(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (false, "空响应");
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (false, "响应格式异常");
            bool ok = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
            var msg = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString() ?? "" : "";
            return (ok, msg);
        }
        catch (JsonException) { return (false, "响应解析失败"); }
    }

    private static string Str(JsonElement e, string key)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double? Num(JsonElement e, string key)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
            ? d : null;
}
