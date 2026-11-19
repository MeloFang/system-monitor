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
        Hub.Toast(ok ? $"X99 正在加载 {name}" : $"启动失败：{msg}", ok ? "ok" : "warn", null);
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

        var active = m.Active;
        MModel.Text = active?.Name ?? "无活跃模型";
        MEndpoint.Text = active?.Endpoint ?? "--";
        MVram.Text = m.VramUsedMb is null ? "--"
            : $"{m.VramUsedMb:0}/{m.VramTotalMb:0} MB ({m.VramPct:0.0}%)";

        bool busy = x.BusyModel is not null;
        bool running = active is not null;
        MStatus.Text = busy ? "启动中" : running ? "运行中" : "未运行";
        var brush = (Brush)FindResource(busy ? "Warn" : running ? "Ok" : "Faint");
        MStatus.Foreground = brush;
        MPd.Fill = brush;
        MStatusBd.Background = (Brush)FindResource(busy ? "Surface" : running ? "OkSoft" : "Surface");
        MStatusBd.BorderBrush = busy ? (Brush)FindResource("Warn") : running
            ? new SolidColorBrush(Color.FromRgb(0x2b, 0x5c, 0x40)) : (Brush)FindResource("Line2");
        MHint.Text = x.LastError ?? (busy ? $"正在启动 {x.BusyModel}…" : "");
        ModelsList.ItemsSource = m.Models;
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
        XOnlineBd.BorderBrush = on ? new SolidColorBrush(Color.FromRgb(0x2b, 0x5c, 0x40)) : (Brush)FindResource("Line2");
        if (on && !_pulse) { UiAnim.Pulse(XOnlinePd, (DropShadowEffect)FindResource("GlowOk")); _pulse = true; }
        if (!on && _pulse) { UiAnim.StopPulse(XOnlinePd); _pulse = false; }

        XSub.Text = $"{s.Host} · E5-2686 v4 · 128GB · V100 · {s.Uptime}";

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

        GpuName.Text = s.GpuName;
        GpuRing.Value = s.GpuUtil ?? 0;
        GpuNum.Text = s.GpuUtil is null ? "--" : $"{s.GpuUtil:0}";
        GpuVram.Text = s.GpuVram;
        GpuVramBar.Value = s.GpuVramPct ?? 0;
        GpuTemp.Text = s.GpuTemp;
        GpuPower.Text = s.GpuPower;
        GpuFan.Text = s.GpuFan;
        GpuSparkVal.Text = s.GpuUtil is null ? "--" : $"{s.GpuUtil:0}%";
        GpuSpark.Values = x.HistGpu.ToArray();

        RefreshModels();

        XidVal.Text = s.Xid is null ? "--" : $"{s.Xid}";
        OomVal.Text = s.Oom is null ? "--" : $"{s.Oom}";
        DockerSummary.Text = s.DockerSummary;

        if (!ReferenceEquals(s, _lastSnap))
        {
            _lastSnap = s;
            DisksList.ItemsSource = s.Disks;
            ServicesList.ItemsSource = s.Services;
            DockerGroups.ItemsSource = s.DockerGroups;
            ContainersList.ItemsSource = s.Containers;
        }
    }
}
