using System.Globalization;
using System.Text.RegularExpressions;

namespace SystemMonitor.Core.Engines;

public sealed class X99Disk
{
    public string Label { get; set; } = "--";
    public string Mount { get; set; } = "";
    public double? Pct { get; set; }
    public string Cap { get; set; } = "--";
}

public sealed class X99Port
{
    public string Name { get; set; } = "--";
    public string Desc { get; set; } = "";
    public string Port { get; set; } = "";
    public bool Up { get; set; }
}

public sealed class X99Container
{
    public string Name { get; set; } = "--";
    public string Status { get; set; } = "";
}

public sealed class X99Group
{
    public string Name { get; set; } = "--";
    public string Count { get; set; } = "";
}

/// <summary>一张显卡。字段全可空 → UI 显示 "--"（AMD 读不到的风扇/温度就是 null）。</summary>
public sealed class X99Gpu
{
    public int Index { get; set; }
    /// <summary>卡片标题原文，如「GPU 1 ｜ Radeon RX 7900 XTX 24G」。</summary>
    public string Title { get; set; } = "--";
    /// <summary>型号名（去掉「GPU n ｜ 」前缀）。</summary>
    public string Name { get; set; } = "--";
    /// <summary>NVIDIA / AMD，来自卡片右上角小标签。</summary>
    public string Vendor { get; set; } = "";
    public double? Util { get; set; }
    public string Vram { get; set; } = "--";
    public double? VramPct { get; set; }
    public string Temp { get; set; } = "--";
    public string Power { get; set; } = "--";
    public string Fan { get; set; } = "--";

    /// <summary>风扇读数是否有效（0 RPM 的 AMD 卡要显示「停转」而不是「0 RPM」）。</summary>
    public bool FanIdle => Fan.Contains("0 RPM") || Fan.Trim().StartsWith("0%");
    public bool IsAmd => Vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase);
}

/// <summary>X99（mello）远程监控快照。全字段可空 → UI "--"。</summary>
public sealed class X99Snapshot
{
    public bool Online { get; set; }
    public string Host { get; set; } = "--";
    public string Uptime { get; set; } = "--";
    public List<string> Alerts { get; set; } = new();
    public double? CpuPct { get; set; }
    public string CpuLoad { get; set; } = "--";
    public string CpuCores { get; set; } = "--";
    public double? MemPct { get; set; }
    public string MemUsedTotal { get; set; } = "--";
    public string Swap { get; set; } = "--";

    /// <summary>本机全部显卡（NVIDIA 在前、AMD 在后，与 x99mon 的 index 一致）。</summary>
    public List<X99Gpu> Gpus { get; set; } = new();

    // ---- 兼容旧视图的单卡快捷属性：取 0 号卡 ----
    private X99Gpu? First => Gpus.Count > 0 ? Gpus[0] : null;
    public double? GpuUtil => First?.Util;
    public string GpuName => First?.Name ?? "--";
    public string GpuVram => First?.Vram ?? "--";
    public double? GpuVramPct => First?.VramPct;
    public string GpuTemp => First?.Temp ?? "--";
    public string GpuPower => First?.Power ?? "--";
    public string GpuFan => First?.Fan ?? "--";
    public int GpuCount => Gpus.Count;

    public List<X99Disk> Disks { get; set; } = new();
    public List<X99Port> Services { get; set; } = new();
    public string DockerSummary { get; set; } = "--";
    public List<X99Group> DockerGroups { get; set; } = new();
    public List<X99Container> Containers { get; set; } = new();
    public int? Xid { get; set; }
    public int? Oom { get; set; }
}

/// <summary>
/// 解析 x99mon（http://mello.local:8077/）现有 HTML。锚点已对真实页面实测。
/// 纯逻辑、无网络；解析失败返回空快照（Online=false），调用方保留旧值。
/// </summary>
public static class X99HtmlParser
{
    private static string Strip(string s) => Regex.Replace(s, "<[^>]+>", "").Trim();

    private static double? Pct(string s)
    {
        var m = Regex.Match(s, @"(\d+(?:\.\d+)?)\s*%");
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static X99Snapshot Parse(string html)
    {
        var s = new X99Snapshot();
        if (string.IsNullOrWhiteSpace(html)) return s;
        s.Online = true;

        var host = Regex.Match(html, @"<div class=""h"">([^<]+)</div>");
        if (host.Success) s.Host = Strip(host.Groups[1].Value);
        var up = Regex.Match(html, @"<div class=""m"">([^<]+)</div>");
        if (up.Success)
        {
            var t = Strip(up.Groups[1].Value);
            var um = Regex.Match(t, @"已运行\s*([^｜|]+)");
            s.Uptime = um.Success ? um.Groups[1].Value.Trim() : t;
        }

        foreach (Match a in Regex.Matches(html, @"<div class=""alert"">.*?<div>([^<]+)</div>", RegexOptions.Singleline))
            s.Alerts.Add(Strip(a.Groups[1].Value));

        var cpu = Regex.Match(html, @"<div class=""k"">CPU 占用</div><div class=""v"">([^<]*)</div><div class=""s"">([^<]+)</div>", RegexOptions.Singleline);
        if (cpu.Success)
        {
            s.CpuPct = Pct(cpu.Groups[1].Value);
            var parts = Strip(cpu.Groups[2].Value).Split('｜', '|');
            if (parts.Length > 0) s.CpuLoad = parts[0].Trim();
            if (parts.Length > 1) s.CpuCores = parts[1].Trim();
        }

        var mem = Regex.Match(html, @"<div class=""k"">内存</div><div class=""v"">([^<]*)</div><div class=""s"">([^<]+)</div>", RegexOptions.Singleline);
        if (mem.Success)
        {
            s.MemPct = Pct(mem.Groups[1].Value);
            var parts = Strip(mem.Groups[2].Value).Split('｜', '|');
            if (parts.Length > 0) s.MemUsedTotal = parts[0].Trim();
            if (parts.Length > 1) s.Swap = parts[1].Replace("Swap", "").Trim();
        }

        foreach (Match d in Regex.Matches(html, @"<div class=""k"">(磁盘 · [^<]+)</div><div class=""v"">(.*?)</div>.*?<div class=""s"">([^<]+)</div>", RegexOptions.Singleline))
        {
            var disk = new X99Disk { Label = Strip(d.Groups[1].Value), Pct = Pct(d.Groups[2].Value) };
            var cap = Strip(d.Groups[3].Value);
            var ci = cap.IndexOfAny(new[] { '｜', '|' });
            if (ci >= 0) { disk.Cap = cap[..ci].Trim(); disk.Mount = cap[(ci + 1)..].Trim(); }
            else disk.Cap = cap;
            s.Disks.Add(disk);
        }

        // GPU 卡片：x99mon 一张卡一个 .card，可能两卡也可能没有。按 card 切块逐块解析，
        // 不用跨卡贪婪正则 —— 某张卡缺 .s 时就不会把下一张卡的数据吞进来。
        foreach (var chunk in html.Split("<div class=\"card\">", StringSplitOptions.RemoveEmptyEntries))
        {
            // .k 里除了 GPU 名还塞了 <span class="sd">· NVIDIA</span>，得先剥掉再当标题。
            var km = Regex.Match(chunk, @"<div class=""k"">(.*?)</div>", RegexOptions.Singleline);
            if (!km.Success) continue;
            var kblock = km.Groups[1].Value;
            if (!kblock.TrimStart().StartsWith("GPU")) continue;

            var gpu = new X99Gpu();

            var sd = Regex.Match(kblock, @"<span class=""sd""[^>]*>([^<]*)</span>");
            if (sd.Success) gpu.Vendor = Strip(sd.Groups[1].Value).TrimStart('·', ' ');
            gpu.Title = Strip(Regex.Replace(kblock, @"<span class=""sd""[^>]*>[^<]*</span>", ""));

            var idx = Regex.Match(gpu.Title, @"GPU\s*(\d+)");
            if (idx.Success && int.TryParse(idx.Groups[1].Value, out var gi)) gpu.Index = gi;
            var parts = gpu.Title.Split('｜', '|');
            gpu.Name = parts.Length > 1 ? parts[1].Trim() : gpu.Title.Trim();

            // .v 里可能夹着 <span class="vs">利用率</span>，不能只取 [^<]*。
            var v = Regex.Match(chunk, @"<div class=""v"">(.*?)</div>", RegexOptions.Singleline);
            if (v.Success) gpu.Util = Pct(Strip(v.Groups[1].Value));

            var sub = Regex.Match(chunk, @"<div class=""s"">([^<]*)</div>");
            if (!sub.Success) { s.Gpus.Add(gpu); continue; }

            var gs = Strip(sub.Groups[1].Value);
            var vm = Regex.Match(gs, @"(\d+)\s*/\s*(\d+)\s*MiB");
            if (vm.Success)
            {
                gpu.Vram = $"{vm.Groups[1].Value}/{vm.Groups[2].Value} MiB";
                if (double.TryParse(vm.Groups[1].Value, out var u) && double.TryParse(vm.Groups[2].Value, out var t) && t > 0)
                    gpu.VramPct = u / t * 100;
            }
            var tm = Regex.Match(gs, @"([\d.]+)\s*°C"); if (tm.Success) gpu.Temp = tm.Groups[1].Value + "°C";
            var pm = Regex.Match(gs, @"([\d.]+)\s*W"); if (pm.Success) gpu.Power = pm.Groups[1].Value + " W";
            var fm = Regex.Match(gs, @"风扇\s*([^·]+)"); if (fm.Success) gpu.Fan = fm.Groups[1].Value.Trim();

            s.Gpus.Add(gpu);
        }

        foreach (Match sv in Regex.Matches(html, @"<div class=""row""><span>([^<]+)<span class=""sd"">([^<]*)</span></span><span><span class=""m""[^>]*>([^<]+)</span>\s*<span class=""(up|down)"">([^<]+)</span></span></div>", RegexOptions.Singleline))
            s.Services.Add(new X99Port { Name = Strip(sv.Groups[1].Value), Desc = Strip(sv.Groups[2].Value), Port = Strip(sv.Groups[3].Value), Up = sv.Groups[4].Value == "up" });

        var dk = Regex.Match(html, @"<div class=""dksum"">([^<]+)</div>");
        if (dk.Success) s.DockerSummary = Strip(dk.Groups[1].Value);
        foreach (Match g in Regex.Matches(html, @"<div class=""row dkg""><span>([^<]+)</span><span class=""up"">([^<]+)</span></div>"))
            s.DockerGroups.Add(new X99Group { Name = Strip(g.Groups[1].Value), Count = Strip(g.Groups[2].Value) });
        foreach (Match c in Regex.Matches(html, @"<div class=""row""><span>([^<]+)</span><span class=""up"">([^<]+)</span></div>"))
            s.Containers.Add(new X99Container { Name = Strip(c.Groups[1].Value), Status = Strip(c.Groups[2].Value) });

        var k = Regex.Match(html, @"Xid\s*(\d+)\s*｜\s*OOM\s*(\d+)");
        if (k.Success)
        {
            if (int.TryParse(k.Groups[1].Value, out var x)) s.Xid = x;
            if (int.TryParse(k.Groups[2].Value, out var o)) s.Oom = o;
        }
        return s;
    }
}
