using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SystemMonitor.Core.Engines;

namespace SystemMonitor.Views;

public partial class X99View : UserControl
{
    private X99Snapshot? _lastSnap;
    private bool _alertDismissed;
    private string _alertText = "";
    private bool _pulse;

    public X99View()
    {
        InitializeComponent();
        Loaded += (_, _) => { Hub.Tick += Refresh; Refresh(); UiAnim.Enter(this); };
        Unloaded += (_, _) => Hub.Tick -= Refresh;
    }

    private void AlertDismiss_Click(object sender, RoutedEventArgs e)
    {
        _alertDismissed = true;
        AlertBar.Visibility = Visibility.Collapsed;
    }

    /// <summary>远程模型启动：先模态确认（互斥切换会影响当前会话），再调 mello:8888 接口。</summary>
    private async void ModelStart_Click(object sender, RoutedEventArgs e)
    {
        var name = (sender as Button)?.Tag as string;
        if (string.IsNullOrWhiteSpace(name)) return;
        var svc = Hub.X99;
        var active = svc.Models?.Active?.Name;
        var detail = active is null
            ? $"在 X99（mello）上启动模型 {name}。\n端点 {svc.Models?.Models.FirstOrDefault(m => m.Name == name)?.Endpoint ?? "--"}"
            : $"X99 当前运行 {active}。启动 {name} 将先停止它（互斥切换，中断其现有会话）。";
        if (!await Hub.Confirm("启动远程模型", detail)) return;

        var (ok, msg) = await svc.SwitchModelAsync(name);
        Hub.Toast(ok ? $"X99 · {name} 已就绪" : $"启动失败：{msg}", ok ? "ok" : "warn", null);
        RefreshModels();
    }

    private async void StrataStart_Click(object sender, RoutedEventArgs e)
    {
        var st = Hub.X99.Strata;
        var cur = Hub.X99.Models?.Active?.Name;
        var detail = cur is null
            ? "在 X99 启动 Strata · Qwen3.8-Flash-Next 125B（systemd strata-serve）。"
            : $"X99 当前在跑 llama 模型 {cur}。启动 Strata 会先停掉它（两者共用 8080 端口），模型加载需数分钟。";
        if (!await Hub.Confirm("启动远程 Strata", detail)) return;
        var (ok, msg) = await Hub.X99.StartStrataAsync();
        Hub.Toast(ok ? msg : $"启动失败：{msg}", ok ? "ok" : "warn", null);
        RefreshModels();
    }

    private async void StrataStop_Click(object sender, RoutedEventArgs e)
    {
        if (!await Hub.Confirm("停止远程 Strata", "停止 X99 的 strata-serve，释放 8080 端口。")) return;
        var (ok, msg) = await Hub.X99.StopStrataAsync();
        Hub.Toast(ok ? msg : $"停止失败：{msg}", ok ? "warn" : "warn", null);
        RefreshModels();
    }

    private void RefreshModels()
    {
        var x = Hub.X99;
        var m = x.Models;
        if (m is null)
        {
            MModel.Text = "--";
            MEndpoint.Text = "--";
            MVram.Text = "--";
            MStatus.Text = x.Online ? "无数据" : "离线";
            MStatusBd.Background = (Brush)FindResource("Surface");
            MStatusBd.BorderBrush = (Brush)FindResource("Line2");
            MPd.Fill = (Brush)FindResource("Faint");
            MStatus.Foreground = (Brush)FindResource("Faint");
            ModelsList.ItemsSource = null;
            return;
        }

        var active = m.Running; // 端口实测优先（手工起的进程也算）
        // 启动中优先显示目标模型，让用户明确看到"正在启哪个"。
        MModel.Text = x.BusyModel ?? active?.Name ?? "无活跃模型";
        MEndpoint.Text = (m.Models.FirstOrDefault(mm => mm.Name == (x.BusyModel ?? active?.Name))?.Endpoint) ?? "--";
        MVram.Text = m.VramUsedMb is null ? "--"
            : $"{m.VramUsedMb:0}/{m.VramTotalMb:0} MB ({m.VramPct:0.0}%)";

        bool busy = x.BusyModel is not null;
        bool running = active is not null;
        MStatus.Text = busy ? (x.BusyStage ?? "启动中") : running ? "运行中" : "未运行";
        var brush = (Brush)FindResource(busy ? "Warn" : running ? "Ok" : "Faint");
        MStatus.Foreground = brush;
        MPd.Fill = brush;
        MStatusBd.Background = (Brush)FindResource(busy ? "Surface" : running ? "OkSoft" : "Surface");
        MStatusBd.BorderBrush = busy ? (Brush)FindResource("Warn") : running
            ? (Brush)FindResource("OkLine") : (Brush)FindResource("Line2");
        MHint.Text = x.LastError ?? (busy ? $"正在启动 {x.BusyModel}…" : "");
        ModelsList.ItemsSource = m.Models;

        var st = x.Strata;
        string state = x.StrataBusy ?? st.State;
        SStrataStatus.Text = state switch
        {
            "active" => "运行中",
            "activating" => "启动中",
            "inactive" => "未运行",
            "failed" => "失败",
            _ => state,
        };
        SStrataStatus.Foreground = (Brush)FindResource(state switch
        {
            "active" => "Ok", "activating" => "Warn", "failed" => "Danger", _ => "Faint"
        });
        SStrataHint.Text = st.Active
            ? $"{st.Endpoint} · 正在占用 8080"
            : st.Installed ? "systemd 单元 strata-serve · 与 llama 共用 8080" : "远程未安装 strata-serve";
        BtnStrataStart.IsEnabled = !st.Active && x.StrataBusy is null && st.Installed;
        BtnStrataStop.IsEnabled = st.Active && x.StrataBusy is null;
    }

    private void Refresh()
    {
        var x = Hub.X99;
        var s = x.Latest;
        bool on = x.Online;

        XOnlineTxt.Text = on ? "在线" : "离线";
        var oc = (Brush)FindResource(on ? "Ok" : "Faint");
        XOnlineTxt.Foreground = oc;
        XOnlinePd.Fill = oc;
        XOnlineBd.Background = (Brush)FindResource(on ? "OkSoft" : "Surface");
        XOnlineBd.BorderBrush = on ? (Brush)FindResource("OkLine") : (Brush)FindResource("Line2");
        if (on && !_pulse) { UiAnim.Pulse(XOnlinePd, (DropShadowEffect)FindResource("GlowOk")); _pulse = true; }
        if (!on && _pulse) { UiAnim.StopPulse(XOnlinePd); _pulse = false; }

        // 副标题按实况拼：CPU 型号 / 内存 / 显卡数量与型号，不再写死「128GB · V100」。
        XSub.Text = BuildSub(s);

        var alert = s.Alerts.Count > 0 ? string.Join(" · ", s.Alerts) : "";
        if (alert != _alertText) { _alertText = alert; _alertDismissed = false; }
        if (alert.Length > 0 && !_alertDismissed)
        {
            AlertText.Text = "⚠ " + alert;
            AlertBar.Visibility = Visibility.Visible;
        }
        else AlertBar.Visibility = Visibility.Collapsed;

        CpuRing.Value = s.CpuPct ?? 0;
        CpuNum.Text = s.CpuPct is null ? "--" : $"{s.CpuPct:0}";
        CpuLoad.Text = s.CpuLoad;
        CpuCores.Text = s.CpuCores;
        CpuSparkVal.Text = s.CpuPct is null ? "--" : $"{s.CpuPct:0}%";
        CpuSpark.Values = x.HistCpu.ToArray();

        MemRing.Value = s.MemPct ?? 0;
        MemNum.Text = s.MemPct is null ? "--" : $"{s.MemPct:0}";
        MemUsedTotal.Text = s.MemUsedTotal;
        Swap.Text = s.Swap;
        MemSparkVal.Text = s.MemPct is null ? "--" : $"{s.MemPct:0}%";
        MemSpark.Values = x.HistMem.ToArray();

        RefreshModels();

        XidVal.Text = s.Xid is null ? "--" : $"{s.Xid}";
        OomVal.Text = s.Oom is null ? "--" : $"{s.Oom}";
        DockerSummary.Text = s.DockerSummary;

        if (!ReferenceEquals(s, _lastSnap))
        {
            _lastSnap = s;
            GpusList.ItemsSource = s.Gpus;
            DisksList.ItemsSource = s.Disks;
            ServicesList.ItemsSource = s.Services;
            DockerGroups.ItemsSource = s.DockerGroups;
            ContainersList.ItemsSource = s.Containers;
        }

        // 主板：采集脚本没这版（或 nct6775 没加载）就整块收起来，别显示一张空卡。
        var b = s.Board;
        if (b is null || !b.HasFan)
        {
            BoardCard.Visibility = Visibility.Collapsed;
        }
        else
        {
            BoardCard.Visibility = Visibility.Visible;
            BoardChip.Text = string.IsNullOrWhiteSpace(b.Chip) ? "SuperIO" : $"SuperIO · {b.Chip}";
            BoardCpuTemp.Text = b.CpuTempText;
            BoardSysTemp.Text = b.SysTempText;
            BoardFansList.ItemsSource = b.Fans;
            BoardNoiseHint.Visibility = b.IsNoiseSuspect ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>页头副标题：主机 · CPU 型号 · 内存 · 显卡清单 · 运行时长。</summary>
    private static string BuildSub(X99Snapshot s)
    {
        var bits = new List<string> { s.Host };

        // CPU：x99mon 给的是「18 核」这种短串，前面补上型号更像个身份说明。
        if (!string.IsNullOrWhiteSpace(s.CpuCores) && s.CpuCores != "--")
            bits.Add($"E5-2686 v4 · {s.CpuCores}");
        else
            bits.Add("E5-2686 v4");

        // 内存总量从「已用/总量 GB」里拆出来，拿不到就退化成写死值。
        var mem = System.Text.RegularExpressions.Regex.Match(s.MemUsedTotal ?? "", @"(\d+(?:\.\d+)?)\s*/\s*(\d+(?:\.\d+)?)");
        bits.Add(mem.Success ? $"{(int)Math.Round(double.Parse(mem.Groups[2].Value))}GB" : "128GB");

        // 显卡：短名 + 显存，两张卡就写两张。
        if (s.Gpus.Count > 0)
            bits.Add(string.Join(" + ", s.Gpus.Select(g => ShortGpu(g.Name))));
        else
            bits.Add("无显卡");

        bits.Add(s.Uptime);
        return string.Join(" · ", bits.Where(b => !string.IsNullOrWhiteSpace(b)));
    }

    /// <summary>「Tesla V100 32G (PG500-216)」→「V100 32G」；AMD 卡保留「7900 XTX」。</summary>
    private static string ShortGpu(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "GPU";
        var n = System.Text.RegularExpressions.Regex.Replace(name, @"\s*\([^)]*\)", "").Trim();
        n = n.Replace("Tesla ", "").Replace("NVIDIA ", "").Replace("GeForce ", "");
        var m = System.Text.RegularExpressions.Regex.Match(n, @"(V100\s*\d*G|RTX\s*\d+\s*\w*|\d{4}\s*XTX?|A\d{4})");
        return m.Success ? m.Groups[1].Value.Trim() : n;
    }
}
