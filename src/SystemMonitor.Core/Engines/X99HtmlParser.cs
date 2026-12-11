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

/// <summary>主板 SuperIO 上一路风扇（机箱/CPU 风扇）。</summary>
public sealed class X99Fan
{
    public int Ch { get; set; }
    public int? PwmPct { get; set; }

    private int _rpm;
    public int Rpm
    {
        get => _rpm;
        set
        {
            _rpm = value;
            // 计算属性会被 WPF 反复求值（每次布局/滚动都读），放在 set 里算一次。
            RpmPct = Math.Min(100.0, value / 2200.0 * 100.0);
            Noisy = value >= 1200;
        }
    }

    /// <summary>转速占比（按 2200 RPM 满量程估算），给进度条用。</summary>
    public double RpmPct { get; private set; }
    /// <summary>明显偏吵（≥1200 RPM），UI 用它换色。</summary>
    public bool Noisy { get; private set; }

    public string Channel => "风扇 fan" + Ch.ToString(CultureInfo.InvariantCulture);
    public string RpmText => Rpm > 0 ? Rpm.ToString(CultureInfo.InvariantCulture) + " RPM" : "停转";
    public string DutyText => PwmPct is null ? "占空比 --" : "占空比 " + PwmPct.Value.ToString(CultureInfo.InvariantCulture) + "%";
}

/// <summary>主板 SuperIO 摘要：CPU 温度 + 真在转的风扇。</summary>
public sealed class X99Board
{
    public string Chip { get; set; } = "";
    public int? CpuTemp { get; set; }
    public int? SysTemp { get; set; }
    public List<X99Fan> Fans { get; set; } = new();

    public int MaxRpm => Fans.Count == 0 ? 0 : Fans.Max(f => f.Rpm);
    public bool HasFan => Fans.Count > 0;
    /// <summary>风扇在高速转但 CPU 很凉 → BIOS 曲线起步点太高，就是噪音源。</summary>
    public bool IsNoiseSuspect => MaxRpm >= 1200 && CpuTemp is >= 0 and <= 40;
    public string CpuTempText => CpuTemp is null ? "--" : CpuTemp.Value + "°C";
    public string SysTempText => SysTemp is null ? "--" : SysTemp.Value + "°C";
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

    /// <summary>主板 SuperIO 摘要（CPU 温度 + 机箱风扇）。null = 没驱动/旧版采集脚本。</summary>
    public X99Board? Board { get; set; }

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

        // 主板：CPU 温度卡 + 每路风扇一张卡。跟 GPU 卡长得像，但 .k 是「主板 · CPU 温度」
        // 或「风扇 fanN」，所以单独扫，不能混进上面的 GPU 分支。
        // .v 里夹着 <span class="vs">°C</span>，必须用 (.*?) 而不是 [^<]*，
        // 否则连后面的 </div> 都匹配不上，整块解析静默失败。
        var bm = Regex.Match(html, @"<div class=""k"">主板 · CPU 温度(?:<span class=""sd""[^>]*>([^<]*)</span>)?</div>\s*<div class=""v"">(.*?)</div>\s*<div class=""s"">([^<]+)</div>", RegexOptions.Singleline);
        if (bm.Success)
        {
            var board = new X99Board { Chip = Strip(bm.Groups[1].Value) };
            // Strip 之后是「20°C」，直接 int.TryParse 会失败，先抠数字。
            var ctm = Regex.Match(Strip(bm.Groups[2].Value), @"(-?\d+)");
            board.CpuTemp = ctm.Success ? int.Parse(ctm.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            // 「机箱内温 14°C ｜ SuperIO nct6798」
            var st = Regex.Match(Strip(bm.Groups[3].Value), @"机箱内温\s*(-?\d+)\s*°C");
            if (st.Success && int.TryParse(st.Groups[1].Value, out var sv)) board.SysTemp = sv;

            foreach (Match fm in Regex.Matches(html,
                @"<div class=""k"">风扇 fan(\d+)</div><div class=""v"">(\d+)<span class=""vs""> RPM</span></div>.*?<div class=""s"">占空比\s*(\d+)%</div>",
                RegexOptions.Singleline))
            {
                board.Fans.Add(new X99Fan
                {
                    Ch = int.Parse(fm.Groups[1].Value, CultureInfo.InvariantCulture),
                    Rpm = int.Parse(fm.Groups[2].Value, CultureInfo.InvariantCulture),
                    PwmPct = int.TryParse(fm.Groups[3].Value, out var pw) ? pw : null,
                });
            }
            // 转速高的排前面，扫一眼就看到最吵的那路
            board.Fans.Sort((a, b) => b.Rpm.CompareTo(a.Rpm));
            s.Board = board;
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
