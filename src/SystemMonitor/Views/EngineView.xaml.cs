using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SystemMonitor.Core.Diagnostics;
using SystemMonitor.Core.Engines;
using SystemMonitor.Services;

namespace SystemMonitor.Views;

public partial class EngineView : UserControl
{
    private List<StrataModelInfo> _strataModels = new();
    private string _helpKey = "";
    private bool _esPulse;
    private bool _busyPulse;

    public EngineView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            Hub.Tick += Refresh;
            // 首次加载的刷新必须自己兜住异常：这里抛出去会走 DispatcherUnhandledException
            // 全局弹窗「程序出现未处理的错误」，一次资源键打错就整页不可用。
            try
            {
                await RefreshListsAsync();
                Refresh();
            }
            catch (Exception ex)
            {
                AppLog.Error("引擎页初始化刷新失败", ex);
                Hub.Toast("引擎页加载失败：" + ex.Message, "warn", null);
            }
            UiAnim.Enter(this);
        };
        Unloaded += (_, _) => Hub.Tick -= Refresh;
    }

    // ---------- 顶栏 ----------

    private async void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!Hub.Engines.Status().Running) return;
        var model = Hub.Engines.Status().Model;
        await Hub.Engines.StopAsync();
        Hub.Toast($"{EngineInfo.DisplayName} 已停止 · 显存释放中", "warn", async () =>
        {
            var ok = await Hub.Engines.StartAsync(model, silent: true);
            Hub.Toast(ok ? $"已恢复 {EngineInfo.DisplayName}" : Hub.Engines.LastError ?? "恢复失败",
                ok ? "ok" : "warn", null);
        });
        Refresh();
    }

    // ---------- 模型 ----------

    private Task RefreshListsAsync()
    {
        _strataModels = EngineControlService.ListStrataModels();

        // 一个 gguf 就是一个模型，单列表直选（不再分 family/quant 两级）
        StrataModelList.ItemsSource = _strataModels;
        var saved = Hub.Engines.State.StrataFamily;
        var picked = _strataModels.FirstOrDefault(m =>
                         string.Equals(m.FileName, saved, StringComparison.OrdinalIgnoreCase)
                         || string.Equals(m.Label, saved, StringComparison.OrdinalIgnoreCase))
                     ?? _strataModels.LastOrDefault();   // 默认选最新落的模型
        StrataModelList.SelectedItem = picked;
        RefreshMtpTabs();
        return Task.CompletedTask;
    }

    // ---------- MTP 档位 ----------

    /// <summary>
    /// 把 <see cref="EngineState.MtpDrafts"/> 刷到分段控件上：选中项用 Strata 强调色，其余走 Faint。
    /// null 与 0 必须区分显示 —— null 是「跟随校准」，0 是「强制关闭」。
    /// </summary>
    private void RefreshMtpTabs()
    {
        var cur = Hub.Engines.State.MtpDrafts;
        var on = (Brush)FindResource("Strata");
        var onBg = (Brush)FindResource("StrataSoft");
        var off = (Brush)FindResource("Faint");
        // 未选中态就是"无底色"：直接用 Brushes.Transparent。
        // 千万别 FindResource("Transparent") —— Transparent 是 WPF 内置颜色名而不是资源键，
        // 键不存在会抛 ResourceReferenceKeyNotFoundException，把整个 UI 线程带崩。
        var offBg = Brushes.Transparent;

        void Paint(Button b, bool active)
        {
            if (b is null) return;
            b.Foreground = active ? on : off;
            b.Background = active ? onBg : offBg;
            b.BorderBrush = active ? on : Brushes.Transparent;
        }

        Paint(MtpAutoBtn, cur is null);
        Paint(MtpOffBtn, cur == 0);
        Paint(Mtp1Btn, cur == 1);
        Paint(Mtp2Btn, cur == 2);
        Paint(Mtp4Btn, cur == 4);

        if (MtpHint is null) return;
        MtpHint.Text = cur is null
            ? "不传 --mtp，由 strata calibrate 的产出决定（当前校准文件里是 mtp 0）。"
            : cur == 0
                ? "强制关闭 MTP。显存最省、deterministic 最好，但 decode 会慢一截。"
                : $"强制 --mtp {cur}：每步投 {cur} 个草稿。档位越高越吃显存，接受率低时反而更慢。";
    }

    private void MtpBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        Hub.Engines.State.MtpDrafts = tag switch
        {
            "auto" => null,
            _ => int.TryParse(tag, out var n) ? n : null,
        };
        Hub.Engines.State.Save(Hub.Engines.StatePath);
        RefreshMtpTabs();
    }

    private StrataModelInfo? SelectedStrataModel => StrataModelList.SelectedItem as StrataModelInfo;

    private void StrataModelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 单选即目标，按钮永远指向选中项；无额外联动
        if (ResultTitle is not null) ResultTitle.Text = "";
        if (ResultDetail is not null) ResultDetail.Text = "";
        ResultBar.Visibility = Visibility.Collapsed;
    }

    private async void StrataLoadBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedStrataModel is not { } m || Hub.Engines.IsBusy) return;
        var running = Hub.Engines.Status().Running;
        if (!await Hub.Confirm("加载 RustingStrata 模型", $"{m.FileName}{(running ? "（将重启引擎）" : "")}。")) return;
        var ok = await Hub.Engines.LoadStrataAsync(m.FileName, "");
        Hub.Toast(ok ? $"RustingStrata 已加载 {m.FileName}" : Hub.Engines.LastError ?? "加载失败", ok ? "ok" : "warn", null);
        Refresh();
    }

    // ---------- 复制 ----------

    private void EsCopy_Click(object sender, RoutedEventArgs e) => CopyText(EsUrl.Text, (Button)sender);

    private void CopyHelp_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is string body) CopyText(body, (Button)sender);
    }

    private static async void CopyText(string text, Button btn)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            var oldFg = btn.Foreground;
            var oldBd = btn.BorderBrush;
            btn.Content = "✓ 已复制";
            btn.Foreground = (Brush)btn.FindResource("Ok");
            btn.BorderBrush = (Brush)btn.FindResource("Ok");
            await Task.Delay(1400);
            btn.Content = "复制";
            btn.Foreground = oldFg;
            btn.BorderBrush = oldBd;
        }
        catch { }
    }

    // ---------- 刷新 ----------

    private void Refresh()
    {
        var e = Hub.Engines;
        var st = e.Status();
        var busy = e.IsBusy;

        HeadSub.Text = st.Running
            ? $"当前在跑 · {EngineInfo.DisplayName} · {EngineInfo.Endpoint}"
            : $"未运行 · {EngineInfo.Endpoint}";

        StopBtn.IsEnabled = !busy && st.Running;
        StrataLoadBtn.IsEnabled = !busy;

        // 启动/加载进度条：琥珀呼吸点 + 实时文案
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            BusyLabel.Text = e.BusyText ?? "进行中…";
            if (!_busyPulse) { UiAnim.Pulse(BusyDot, (DropShadowEffect)FindResource("GlowWarn")); _busyPulse = true; }
        }
        else if (_busyPulse) { UiAnim.StopPulse(BusyDot); _busyPulse = false; }

        // 上次操作结果常驻显示，不再只靠几秒就消失的 toast
        var last = e.LastActionResult;
        ResultBar.Visibility = last is null ? Visibility.Collapsed : Visibility.Visible;
        if (last is not null)
        {
            ResultTitle.Text = $"{(last.Ok ? "✓" : "✕")} 上次操作 · {EngineInfo.DisplayName} · {last.Model}";
            ResultTitle.Foreground = (Brush)FindResource(last.Ok ? "Ok" : "Danger");
            ResultDetail.Text = last.Detail;
            ResultTime.Text = last.At.ToString("HH:mm:ss");
        }

        EsDot.Fill = (Brush)FindResource(st.Running ? "Ok" : "Faint");
        if (st.Running && !_esPulse) { UiAnim.Pulse(EsDot, (DropShadowEffect)FindResource("GlowOk")); _esPulse = true; }
        if (!st.Running && _esPulse) { UiAnim.StopPulse(EsDot); _esPulse = false; }
        EsName.Text = EngineInfo.DisplayName;
        EsState.Text = busy ? e.BusyText ?? "进行中…"
            : st.Running ? $"运行中 · PID {(st.Pid is null ? "外部" : st.Pid)} · {(st.Since is null ? "--" : FmtUp(DateTime.Now - st.Since.Value))}"
            : "已停止";
        EsState.Foreground = (Brush)FindResource(busy ? "Warn" : "Faint");
        EsModel.Text = st.Model ?? "--";
        var tok = Hub.Metrics.StableGenTok;
        EsTok.Text = st.Running && tok is not null ? $"{tok:0} tok/s" : "--";
        EsUrl.Text = EngineInfo.Endpoint;

        var m = Hub.Metrics.StrataLatest;
        MTok.Text = Hub.Metrics.StableGenTok is null ? "--" : $"{Hub.Metrics.StableGenTok:0.0} tok/s";
        MPrompt.Text = Hub.Metrics.StablePromptTok is null ? "--" : $"{Hub.Metrics.StablePromptTok:0.0} tok/s";
        MCache.Text = m is null ? "--" : $"{m.CacheHit:0}%";
        MCtx.Text = Hub.Metrics.StrataContextPct is null ? "--" : $"{Hub.Metrics.StrataContextPct:0.0}%";

        BigTokVal.Text = tok is null ? "--" : $"{tok:0} tok/s";
        TokSpark.Values = Hub.Hist.StrataTok.ToArray();

        var helpKey = st.Model ?? "";
        if (helpKey != _helpKey)
        {
            _helpKey = helpKey;
            HelpList.Tag = (Brush)FindResource("Strata");
            HelpList.ItemsSource = CallHelpProvider.For(st.Model);
        }
    }

    private static string FmtUp(TimeSpan t)
        => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
}
