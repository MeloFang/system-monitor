using System.Globalization;
using System.Text.Json;

namespace SystemMonitor.Core.Engines;

/// <summary>X99 远程 llama 模型管理器的一条模型记录（/api/models）。</summary>
public sealed record X99ModelInfo(string Name, string Port, string Alias, string Context, bool Active)
{
    /// <summary>OpenAI 兼容基址；模型服务在远程机的 port 上，经 mDNS 名访问。</summary>
    public string Endpoint => $"http://mello.local:{Port}/v1";
}

/// <summary>X99 远程模型管理快照：模型列表 + 设备级显存。</summary>
public sealed class X99ModelSnapshot
{
    public List<X99ModelInfo> Models { get; set; } = new();
    public double? VramUsedMb { get; set; }
    public double? VramTotalMb { get; set; }
    public double? VramPct { get; set; }
    public X99ModelInfo? Active => Models.FirstOrDefault(m => m.Active);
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
