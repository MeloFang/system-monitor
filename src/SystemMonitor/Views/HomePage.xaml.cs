using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SystemMonitor.Core.Engines;
using SystemMonitor.Core.Sensors;

namespace SystemMonitor.Views;

public partial class HomePage : UserControl
{
    private bool _monPulse, _engPulse, _x99Pulse, _busyPulse;

    public HomePage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Hub.Tick += Refresh;
            Refresh();
            UiAnim.Enter(CardMon, 0.05);
            UiAnim.Enter(CardEng, 0.14);
            UiAnim.Enter(CardX99, 0.23);
        };
        Unloaded += (_, _) => Hub.Tick -= Refresh;
    }

    private void MonitorCard_Click(object sender, RoutedEventArgs e) => Hub.Navigate("monitor");
    private void EngineCard_Click(object sender, RoutedEventArgs e) => Hub.Navigate("engine");
    private void X99Card_Click(object sender, RoutedEventArgs e) => Hub.Navigate("x99");

    private void Refresh()
    {
        var s = Hub.Latest;
        bool hw = Hub.Sensors.HardwareReady;
        MonStatus.Text = hw ? "采集中" : "数据不可用";
        var mc = (Brush)FindResource(hw ? "Ok" : "Warn");
        MonStatus.Foreground = mc;
        MonPd.Fill = mc;
        MonStatusBd.Background = (Brush)FindResource(hw ? "OkSoft" : "Surface");
        MonStatusBd.BorderBrush = hw ? new SolidColorBrush(Color.FromRgb(0x2b, 0x5c, 0x40)) : (Brush)FindResource("Line2");
        if (hw && !_monPulse) { UiAnim.Pulse(MonPd, (DropShadowEffect)FindResource("GlowOk")); _monPulse = true; }
        if (!hw && _monPulse) { UiAnim.StopPulse(MonPd); _monPulse = false; }

        HwGpuTemp.Text = s.GpuTemp is null ? "--" : $"{s.GpuTemp:0}";
        HwVram.Text = s.GpuMemUsed is null ? "--" : $"{s.GpuMemUsed:0.0}";
        HwGpuLoad.Text = s.GpuLoad is null ? "--" : $"{s.GpuLoad:0}";
        HwCpuTemp.Text = s.CpuTemp is null ? "--" : $"{s.CpuTemp:0}";

        var act = Hub.Engines.Active;
        var disp = act ?? EngineKind.Ollama;
        var st = Hub.Engines.Status(disp);
        var ec = (Brush)FindResource(disp == EngineKind.Ollama ? "Ollama" : "Strata");
        EngSub.Text = "ENGINE · " + EngineInfo.DisplayName(disp).ToUpperInvariant();
        var busy = Hub.Engines.IsBusy;
        var busyStop = Hub.Engines.BusyText?.Contains("停止") == true;
        EngStatus.Text = busy ? (busyStop ? "停止中" : "启动中") : st.Running ? "运行中" : "已停止";
        EngStatus.Foreground = busy ? (Brush)FindResource("Warn") : st.Running ? (Brush)FindResource("Ok") : (Brush)FindResource("Faint");
        EngPd.Fill = busy ? (Brush)FindResource("Warn") : st.Running ? (Brush)FindResource("Ok") : (Brush)FindResource("Faint");
        EngStatusBd.Background = busy ? new SolidColorBrush(Color.FromRgb(0x24, 0x1a, 0x08)) : st.Running ? (Brush)FindResource("OkSoft") : (Brush)FindResource("Surface");
        EngStatusBd.BorderBrush = busy ? (Brush)FindResource("Warn") : st.Running ? new SolidColorBrush(Color.FromRgb(0x2b, 0x5c, 0x40)) : (Brush)FindResource("Line2");
        if (busy && !_busyPulse) { UiAnim.Pulse(EngPd, (DropShadowEffect)FindResource("GlowWarn")); _busyPulse = true; }
        if (!busy && _busyPulse) { UiAnim.StopPulse(EngPd); _busyPulse = false; }
        if (!busy && st.Running && !_engPulse) { UiAnim.Pulse(EngPd, (DropShadowEffect)FindResource("GlowOk")); _engPulse = true; }
        if (!busy && !st.Running && _engPulse) { UiAnim.StopPulse(EngPd); _engPulse = false; }

        EngModel.Text = st.Running ? EngineInfo.DisplayName(disp) + " · " + (st.Model ?? "--") : "无活跃引擎";
        var tok = disp == EngineKind.Ollama ? Hub.Metrics.OllamaTok : Hub.Metrics.StableGenTok;
        EngTok.Text = st.Running && tok is not null ? $"{tok:0}" : "--";
        EngUrl.Text = EngineInfo.Endpoint(disp);
        EngIconBd.BorderBrush = ec;
        EngIconBd.Background = (Brush)FindResource(disp == EngineKind.Ollama ? "OllamaSoft" : "StrataSoft");
        EngIconBd.Effect = (DropShadowEffect)FindResource(disp == EngineKind.Ollama ? "GlowOllama" : "GlowStrata");
        EngGo.Foreground = ec;
        EngGoArr.Foreground = ec;

        var x = Hub.X99;
        var xs = x.Latest;
        bool xon = x.Online;
        X99Status.Text = xon ? "在线" : "离线";
        var xc = (Brush)FindResource(xon ? "Ok" : "Faint");
        X99Status.Foreground = xc;
        X99Pd.Fill = xc;
        X99StatusBd.Background = (Brush)FindResource(xon ? "OkSoft" : "Surface");
        X99StatusBd.BorderBrush = xon ? new SolidColorBrush(Color.FromRgb(0x2b, 0x5c, 0x40)) : (Brush)FindResource("Line2");
        if (xon && !_x99Pulse) { UiAnim.Pulse(X99Pd, (DropShadowEffect)FindResource("GlowOk")); _x99Pulse = true; }
        if (!xon && _x99Pulse) { UiAnim.StopPulse(X99Pd); _x99Pulse = false; }
        X99Cpu.Text = xs.CpuPct is null ? "--" : $"{xs.CpuPct:0}";
        X99Gpu.Text = xs.GpuUtil is null ? "--" : $"{xs.GpuUtil:0}";
        X99Mem.Text = xs.MemPct is null ? "--" : $"{xs.MemPct:0}";
    }
}
