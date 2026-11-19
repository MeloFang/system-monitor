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
