namespace SystemMonitor.Core.Engines;

/// <summary>
/// 本地 GGUF 落地模型文件命名工具。
/// 分包 gguf 命名形如 <c>xxx-00001-of-00002.gguf</c>，引擎只需 --model 指向首片
/// 即会自动串起其余分片，因此扫描时只列首片、展示时去掉分包尾巴、体积按全部分片合计。
/// </summary>
public static class StrataModelNaming
{
    private const string ShardTailPattern = @"-(\d+)-of-(\d+)$";

    /// <summary>
    /// 这个 gguf 是不是「能单独加载的模型」。
    /// 排除 mmproj（视觉投影器）：它必须配合主模型用 --mmproj 挂载，本身不能 serve。
    /// 本机 RustingStrata 甚至不支持 --mmproj，这种文件留着只会污染模型列表
    /// （2026-12-20 模型管理里凭空多出一个「mmproj-F16 0.8GB」，点了根本加载不了）。
    /// </summary>
    public static bool IsLoadableModel(string fileNameWithoutExtension)
        => !System.Text.RegularExpressions.Regex.IsMatch(
            fileNameWithoutExtension, @"(^|[-_.])mmproj", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>分包命名形如 xxx-00001-of-00002；单文件返回 true，首片也返回 true，其余分片返回 false。</summary>
    public static bool IsFirstShardOrSingle(string nameWithoutExt)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            nameWithoutExt, ShardTailPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return true;              // 非分包
        return int.Parse(m.Groups[1].Value) == 1; // 只留首片
    }

    /// <summary>去掉分包的 -00001-of-00002 尾巴，得到干净名字用于展示与 family/quant 拆解。</summary>
    public static string StripShardSuffix(string nameWithoutExt)
        => System.Text.RegularExpressions.Regex.Replace(
            nameWithoutExt, @"-\d+-of-\d+$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>首片路径推导同组其余分片路径（文件不存在则跳过）。非分包只返回自身。</summary>
    public static IEnumerable<string> ShardSiblings(string firstShardPath)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            System.IO.Path.GetFileNameWithoutExtension(firstShardPath), ShardTailPattern,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) { yield return firstShardPath; yield break; }

        var dir = System.IO.Path.GetDirectoryName(firstShardPath)!;
        var stem = System.Text.RegularExpressions.Regex.Replace(
            System.IO.Path.GetFileNameWithoutExtension(firstShardPath), @"-\d+-of-\d+$", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var width = m.Groups[1].Value.Length;      // 分片号位数（00001 → 5）
        var tailWidth = m.Groups[2].Value.Length;  // 总片数位数（00002 → 5）
        var total = int.Parse(m.Groups[2].Value);
        for (int i = 1; i <= total; i++)
        {
            var p = System.IO.Path.Combine(dir,
                $"{stem}-{i.ToString().PadLeft(width, '0')}-of-{total.ToString().PadLeft(tailWidth, '0')}.gguf");
            if (System.IO.File.Exists(p)) yield return p;
        }
    }
}
