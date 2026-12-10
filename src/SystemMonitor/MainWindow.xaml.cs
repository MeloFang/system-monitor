using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SystemMonitor.Core.Diagnostics;
using SystemMonitor.Core.Engines;
using SystemMonitor.Core.Sensors;
using SystemMonitor.Services;
using Microsoft.Win32;

namespace SystemMonitor;

public partial class MainWindow : Window
{
    /// <summary>缩放前的设计宽度，供视图做宽屏自适应（≥720 切宽布局）。</summary>
    public static readonly DependencyProperty DesignWidthProperty =
        DependencyProperty.Register(nameof(DesignWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(480.0));

    public double DesignWidth
    {
        get => (double)GetValue(DesignWidthProperty);
        set => SetValue(DesignWidthProperty, value);
    }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _toastTimer = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private NotifyIcon? _tray;
    private bool _closing;
    private bool _initErrorShown;
    private bool _startMaximized;
    private bool _stateLoaded;
    private int _uiLogCount;
    private Action? _undo;
    private string? _lastEngineError, _lastEngineWarning;
    private int _collecting;
    private bool _hwPulse, _engPulse, _busyPulse;

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "system-monitor";

    // 截图模式：设 SYSMON_SHOT=<输出目录> 时，启动即进程内自渲染各页导出 PNG 后退出。
    // 只读环境变量，正常运行时为 null，对用户流程零影响。
    private readonly string? _shotDir = Environment.GetEnvironmentVariable("SYSMON_SHOT");

    public MainWindow()
    {
        InitializeComponent();
        LoadWindowState();

        Hub.Sensors = new SensorService();
        Hub.Metrics = new MetricsService();
        Hub.Engines = new EngineControlService(
            System.IO.Path.Combine(AppLog.LogDirectory, "engine-state.json"),
            () => Hub.Latest.GpuMemUsed);
        Hub.Engines.Changed += () => Dispatcher.BeginInvoke(OnEnginesChanged);
        Hub.X99 = new X99Service();
        Hub.X99.Changed += () => Dispatcher.BeginInvoke(() => Hub.RaiseTick());
        Hub.Toast = ShowToast;
        Hub.Navigate = Show;
        Hub.Confirm = ConfirmAsync;

        _timer.Tick += async (_, _) => await RefreshAsync();
        _toastTimer.Tick += (_, _) => ToastBox.Visibility = Visibility.Collapsed;
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveWindowState(); };
        LocationChanged += (_, _) => QueueSave();
        SizeChanged += (_, _) => QueueSave();

        Loaded += async (_, _) =>
        {
            Show("home");
            await RefreshAsync();
            _timer.Start();
            if (_startMaximized) WindowState = WindowState.Maximized;
            _stateLoaded = true;
            // 首帧 SizeChanged 常在 RootGrid 未完成测量前触发，会按旧尺寸算错缩放；
            // 布局稳定后按最终尺寸重算一次，消除「拖动边框后内容才显示全」。
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (WindowState == WindowState.Minimized) return;
                RootGrid.UpdateLayout();
                ApplyScale(FrameBorder.ActualWidth, FrameBorder.ActualHeight);
            }), DispatcherPriority.Loaded);

            if (!string.IsNullOrEmpty(_shotDir))
            {
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(600);
                // X99 页数据要等第一轮轮询（5s 周期 + 局域网 RTT）回来，否则抓到的是「离线」空壳。
                for (int i = 0; i < 40 && !Hub.X99.Online; i++) await Task.Delay(500);
                await Task.Delay(1200);   // 再等一轮，让曲线缓冲区攒够点
                await ShotAllAsync();
                Close();
                return;
            }
            if (!_initErrorShown && !Hub.Sensors.HardwareReady)
            {
                _initErrorShown = true;
                ShowInitError();
            }
        };
        Closed += (_, _) =>
        {
            _closing = true;
            SaveWindowState();
            _timer.Stop();
            Hub.Sensors.Dispose();
            Hub.Engines.Dispose();
            Hub.X99.Dispose();
            if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        };
        StateChanged += (_, _) =>
        {
            UpdateMaxBtn();
            QueueSave();
            if (WindowState == WindowState.Minimized && _tray is not null)
            {
                Hide();
                _tray.ShowBalloonTip(1500, AppName, "已最小化到托盘，双击图标恢复", ToolTipIcon.None);
            }
        };

        InitTray();
        UpdateMaxBtn();
    }

    // ---------- 等比缩放：窗口变大/变小时整页（含字体）随动 ----------

    private const double BaseW = 480, BaseH = 680;

    /// <summary>
    /// 按边框实际尺寸应用整页等比缩放。
    /// 由窗口尺寸变化（SizeChanged）与首次布局完成（Loaded 后）共同调用——
    /// 后者用于消除「拖动边框后部分内容才显示全」的首帧时序问题：
    /// 首帧 SizeChanged 常在 RootGrid 尚未完成测量时触发，算出旧值；布局稳定后再算一次才正确。
    /// </summary>
    private void ApplyScale(double frameW, double frameH)
    {
        // 边框 1px×2；以 480×680 为基准等比缩放，保证放大不稀疏、缩小不溢出
        double w = frameW - 2, h = frameH - 2;
        if (w < 10 || h < 10) return;
        double scale = Math.Clamp(Math.Min(w / BaseW, h / BaseH), 0.75, 2.5);
        RootGrid.Width = w / scale;
        RootGrid.Height = h / scale;
        // LayoutTransform 参与布局：缩放后恰好占满边框，避免 RenderTransform 溢出被裁
        RootGrid.LayoutTransform = new ScaleTransform(scale, scale);

        // 顶栏收起逻辑按“设计宽度”判断，与缩放后的视觉口径一致
        double dw = w / scale;
        DesignWidth = dw;
        ClockText.Visibility = dw < 760 ? Visibility.Collapsed : Visibility.Visible;
        // 胶囊与卡片的宽布局共用同一阈值，避免「顶栏已按宽显示、卡片仍挤在窄布局」的中间割裂态
        var chips = dw < WideFlagConverter.Threshold ? Visibility.Collapsed : Visibility.Visible;
        SensorChip.Visibility = chips;
        EngineBadge.Visibility = chips;
    }

    private void Frame_SizeChanged(object sender, SizeChangedEventArgs e)
        => ApplyScale(e.NewSize.Width, e.NewSize.Height);

    // ---------- 导航 ----------

    public void Show(string view)
    {
        NavHost.Content = view switch
        {
            "monitor" => new Views.MonitorView(),
            "engine" => new Views.EngineView(),
            "x99" => new Views.X99View(),
            _ => new Views.HomePage(),
        };
        BackBtn.Visibility = view == "home" ? Visibility.Collapsed : Visibility.Visible;
        Crumb.Text = view switch { "monitor" => "/ 硬件监控", "engine" => "/ 模型引擎", "x99" => "/ X99 远程", _ => "" };
    }

    private void Back_Click(object sender, RoutedEventArgs e) => Show("home");

    // ---------- 截图模式：进程内 RenderTargetBitmap 自渲染，不依赖桌面会话 ----------

    private async Task ShotAllAsync()
    {
        Directory.CreateDirectory(_shotDir!);
        // 直接改窗口尺寸（窗口可大于屏幕），再把 RootGrid 铺满窗口内容区并取消等比缩放，
        // 以「设计尺寸」1:1 渲染，精确验证窄/宽两种布局，且不会被父级裁剪。
        double savedW = Width, savedH = Height;
        var savedTransform = RootGrid.LayoutTransform;
        // 第三档是「高窗口」：窄窗要滚动才看得到的卡片（X99 双卡等）一次拍全，便于逐项验收。
        foreach (var (w, h, tag) in new[] { (480.0, 680.0, ""), (1120.0, 720.0, "_wide"),
                                            (1120.0, 2800.0, "_tall") })
        {
            Width = w;
            Height = h;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(300);
            RootGrid.UpdateLayout();

            RootGrid.LayoutTransform = Transform.Identity;
            double fw = FrameBorder.ActualWidth, fh = FrameBorder.ActualHeight;
            RootGrid.Width = fw;
            RootGrid.Height = fh;
            DesignWidth = fw;
            ClockText.Visibility = fw < 760 ? Visibility.Collapsed : Visibility.Visible;
            var chips = fw < WideFlagConverter.Threshold ? Visibility.Collapsed : Visibility.Visible;
            SensorChip.Visibility = chips;
            EngineBadge.Visibility = chips;
            RootGrid.UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);

            foreach (var (view, name) in new[]
            {
                ("home", "home"), ("monitor", "monitor"), ("engine", "engine"), ("x99", "x99"),
            })
            {
                Show(view);
                RootGrid.UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                await Task.Delay(1000); // 等入场动画（0.45s + 错峰延迟）播完再截
                // 截图须捕获稳态：清掉入场 opacity/位移与脉冲动画，避免抓到淡入中间帧
                FreezeAnimations(RootGrid);
                RootGrid.UpdateLayout();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                SaveVisual(RootGrid, Path.Combine(_shotDir!, name + tag + ".png"));

                // 视口内的页面要滚动才能看全：把内层 ScrollViewer 逐屏往下推，每屏补一张
                // {view}{tag}_s{n}.png。仅 _tall 档做，避免窄/宽档刷出一堆无用的滚动图。
                if (tag == "_tall" && FindScrollViewer(NavHost.Content as DependencyObject) is { } sv)
                {
                    double total = sv.ScrollableHeight;
                    for (int page = 1; page <= 4 && total > 0; page++)
                    {
                        sv.ScrollToVerticalOffset(Math.Min(page * fh * 0.9, total));
                        sv.UpdateLayout();
                        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                        await Task.Delay(700);
                        FreezeAnimations(RootGrid);
                        RootGrid.UpdateLayout();
                        SaveVisual(RootGrid, Path.Combine(_shotDir!, $"{name}{tag}_s{page}.png"));
                        if (sv.VerticalOffset >= total - 1) break;
                    }
                    sv.ScrollToVerticalOffset(0);
                }
            }
        }
        RootGrid.LayoutTransform = savedTransform;
        Width = savedW;
        Height = savedH;
    }

    /// <summary>截图专用：在子树里找第一个 ScrollViewer（各视图的内容容器就是它）。</summary>
    private static System.Windows.Controls.ScrollViewer? FindScrollViewer(DependencyObject? root)
    {
        if (root is null) return null;
        if (root is System.Windows.Controls.ScrollViewer sv) return sv;
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            if (FindScrollViewer(System.Windows.Media.VisualTreeHelper.GetChild(root, i)) is { } hit) return hit;
        }
        return null;
    }

    /// <summary>截图专用：递归清掉所有动画与入场 transform，把视觉树固定在稳态。</summary>
    private static void FreezeAnimations(DependencyObject root)
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.UIElement ue)
            {
                ue.BeginAnimation(UIElement.OpacityProperty, null);
                ue.Opacity = 1;
                if (ue.RenderTransform is System.Windows.Media.TranslateTransform tt)
                {
                    tt.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
                    tt.Y = 0;
                }
                ue.RenderTransform = ue.RenderTransform is System.Windows.Media.TranslateTransform
                    ? System.Windows.Media.Transform.Identity : ue.RenderTransform;
            }
            FreezeAnimations(child);
        }
    }


    private static void SaveVisual(FrameworkElement el, string path)
    {
        el.UpdateLayout();
        double w = el.ActualWidth > 0 ? el.ActualWidth : el.Width;
        double h = el.ActualHeight > 0 ? el.ActualHeight : el.Height;
        if (w <= 0 || h <= 0) return;
        // 2x 超采样，细节更清楚
        const double k = 2.0;
        var rtb = new RenderTargetBitmap((int)Math.Round(w * k), (int)Math.Round(h * k),
                                         96 * k, 96 * k, PixelFormats.Pbgra32);
        rtb.Render(el);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
        Console.WriteLine($"shot {path} {w:0}x{h:0}");
    }

    // ---------- 采集 ----------

    private async Task RefreshAsync()
    {
        // LHM/NVML 非线程安全：Collect 超 1s 时禁止 Timer 重入并发采集（曾致 native AV 崩溃）
        if (Interlocked.CompareExchange(ref _collecting, 1, 0) != 0) return;
        try
        {
            SensorSnapshot snap = await Task.Run(() => Hub.Sensors.Collect());
            Hub.Latest = snap;
            Hub.Metrics.Tick();
            if (Hub.Engines.LastOllamaDone is { } d)
            {
                Hub.Metrics.OllamaTok = d.Tok;
                Hub.Metrics.OllamaPromptTok = d.PromptTok;
            }
            Hub.Hist.Push(snap, Hub.Engines, Hub.Metrics);
            Hub.RaiseTick();

            ClockText.Text = DateTime.Now.ToString("HH:mm:ss");
            bool hw = Hub.Sensors.HardwareReady;
            SensorChipText.Text = hw ? "采集中" : "数据不可用";
            var chipColor = (Brush)FindResource(hw ? "Ok" : "Warn");
            SensorChipText.Foreground = chipColor;
            SensorPd.Fill = chipColor;
            if (hw && !_hwPulse) { UiAnim.Pulse(SensorPd, (DropShadowEffect)FindResource("GlowOk")); _hwPulse = true; }
            if (!hw && _hwPulse) { UiAnim.StopPulse(SensorPd); _hwPulse = false; }

            var act = Hub.Engines.Active;
            if (Hub.Engines.IsBusy)
            {
                // 启动/停止进行中：顶栏徽标琥珀呼吸，一眼可见「正在启动」
                EngineBadgeText.Text = Hub.Engines.BusyText?.Contains("停止") == true ? "停止中" : "启动中";
                EngineBadgeText.Foreground = (Brush)FindResource("Warn");
                EngineDot.Fill = (Brush)FindResource("Warn");
                if (_engPulse) { UiAnim.StopPulse(EngineDot); _engPulse = false; }
                if (!_busyPulse) { UiAnim.Pulse(EngineDot, (DropShadowEffect)FindResource("GlowWarn")); _busyPulse = true; }
            }
            else
            {
                if (_busyPulse) { UiAnim.StopPulse(EngineDot); _busyPulse = false; }
                EngineBadgeText.Text = act is null ? "无" : EngineInfo.DisplayName(act.Value);
                // 资源 key 用 "Strata"（色板里没有叫 llama.cpp 的资源）；显示名仍由 EngineInfo.DisplayName 给出
                EngineBadgeText.Foreground = (Brush)FindResource(act switch
                {
                    EngineKind.Ollama => "Ollama",
                    EngineKind.Strata => "Strata",
                    _ => "Text",
                });
                if (act is not null && !_engPulse) { UiAnim.Pulse(EngineDot, (DropShadowEffect)FindResource("GlowOk")); _engPulse = true; }
                if (act is null)
                {
                    if (_engPulse) { UiAnim.StopPulse(EngineDot); _engPulse = false; }
                    EngineDot.Fill = (Brush)FindResource("Faint");
                }
                else EngineDot.Fill = (Brush)FindResource("Ok");
            }

            if (++_uiLogCount % 30 == 1)
                AppLog.Info(string.Format(CultureInfo.InvariantCulture,
                    "UI输出: GpuTemp={0} GpuMemUsed={1} active={2}",
                    snap.GpuTemp, snap.GpuMemUsed, act));
        }
        catch (Exception ex)
        {
            AppLog.Error("RefreshAsync 失败", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _collecting, 0);
        }
    }

    private void OnEnginesChanged()
    {
        Hub.RaiseTick();
        if (Hub.Engines.LastError is { } err && err != _lastEngineError)
        {
            _lastEngineError = err;
            ShowToast(err, "warn", null);
        }
        if (Hub.Engines.LastWarning is { } warn && warn != _lastEngineWarning)
        {
            _lastEngineWarning = warn;
            ShowToast(warn, "warn", null);
        }
    }

    // ---------- toast ----------

    private void ShowToast(string msg, string kind, Action? undo)
    {
        ToastText.Text = msg;
        ToastDot.Fill = (Brush)FindResource(kind switch { "ok" => "Ok", "warn" => "Warn", _ => "Info" });
        _undo = undo;
        ToastUndo.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
        ToastBox.Visibility = Visibility.Visible;
        _toastTimer.Interval = TimeSpan.FromSeconds(undo is null ? 3.2 : 6);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void ToastUndo_Click(object sender, RoutedEventArgs e)
    {
        ToastBox.Visibility = Visibility.Collapsed;
        var u = _undo;
        _undo = null;
        u?.Invoke();
    }

    // ---------- 切换确认面板 ----------

    private TaskCompletionSource<bool>? _confirmTcs;

    public Task<bool> ConfirmAsync(string title, string detail)
    {
        ConfirmTitle.Text = title;
        ConfirmDetail.Text = detail;
        ConfirmBox.Visibility = Visibility.Visible;
        _confirmTcs = new TaskCompletionSource<bool>();
        return _confirmTcs.Task;
    }

    private void ConfirmOk_Click(object sender, RoutedEventArgs e)
    {
        ConfirmBox.Visibility = Visibility.Collapsed;
        _confirmTcs?.TrySetResult(true);
    }

    private void ConfirmCancel_Click(object sender, RoutedEventArgs e)
    {
        ConfirmBox.Visibility = Visibility.Collapsed;
        _confirmTcs?.TrySetResult(false);
    }

    // ---------- 托盘与开机自启 ----------

    private void InitTray()
    {
        _tray = new NotifyIcon { Visible = true, Text = AppName, Icon = LoadAppIcon() };

        var menu = new ContextMenuStrip();
        menu.Items.Add("显示面板", null, (_, _) => RestoreFromTray());
        var topItem = new ToolStripMenuItem("悬浮置顶") { Checked = Topmost };
        topItem.Click += (_, _) =>
        {
            Topmost = !Topmost;
            topItem.Checked = Topmost;
            QueueSave();
        };
        menu.Items.Add(topItem);
        var autoItem = new ToolStripMenuItem("开机自启") { Checked = IsAutoStartEnabled() };
        autoItem.Click += (_, _) =>
        {
            autoItem.Checked = !autoItem.Checked;
            SetAutoStart(autoItem.Checked);
        };
        menu.Items.Add(autoItem);

        var traceItem = new ToolStripMenuItem("记录读数到 CSV（压力测试用）") { Checked = AppLog.IsTracing };
        traceItem.Click += (_, _) => ToggleTrace(traceItem);
        menu.Items.Add(traceItem);

        menu.Items.Add("导出诊断报告", null, (_, _) => ExportDiagnostics());
        menu.Items.Add("打开日志目录", null, (_, _) => OpenLogDir());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => { _closing = true; Close(); });
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => RestoreFromTray();
    }

    public void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    // ---------- 诊断与异常收集 ----------

    private void ShowInitError()
    {
        try
        {
            System.Windows.MessageBox.Show(
                "传感器驱动初始化失败，温度/频率等可能显示为 --。\n\n" + (Hub.Sensors.InitError ?? "") +
                "\n\n常见解决：关闭 Windows「内核隔离/内存完整性」后重启，或将本程序加入杀毒软件(360/火鸦/Defender)白名单。\n\n日志目录：\n" + AppLog.LogDirectory +
                "\n\n可用托盘菜单「导出诊断报告」把报告发回给开发者。",
                "SystemMonitor", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch { }
    }

    private void ExportDiagnostics()
    {
        var path = AppLog.WriteDiagnosticReport(Hub.Sensors.DescribeStatus());
        if (path is null)
        {
            System.Windows.MessageBox.Show("导出诊断报告失败。", "SystemMonitor", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var r = System.Windows.MessageBox.Show(
            $"诊断报告已生成：\n{path}\n\n是否打开所在文件夹？",
            "SystemMonitor", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (r == MessageBoxResult.Yes) OpenFolder(path);
    }

    private static void ToggleTrace(ToolStripMenuItem item)
    {
        if (AppLog.IsTracing)
        {
            string? file = AppLog.StopTrace();
            item.Checked = false;
            System.Windows.MessageBox.Show("已停止记录读数。\n\nCSV 文件：\n" + file + "\n\n可用 Excel 打开查看整条曲线。",
                "SystemMonitor", MessageBoxButton.OK, MessageBoxImage.Information);
            if (file is not null) OpenFolder(file);
        }
        else
        {
            string? file = AppLog.StartTrace();
            item.Checked = file is not null;
            if (file is null)
            {
                System.Windows.MessageBox.Show("无法创建 CSV 文件，详见日志。", "SystemMonitor", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            System.Windows.MessageBox.Show("开始记录读数（每秒一行）。\n\nCSV 文件：\n" + file + "\n\n现在去跑 3DMark，跑完再点一次本菜单停止。",
                "SystemMonitor", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OpenLogDir()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppLog.LogDirectory) { UseShellExecute = true });
        }
        catch { }
    }

    private static void OpenFolder(string filePath)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("SystemMonitor.app.ico");
            if (stream is not null) return new Icon(stream);
        }
        catch { }
        return SystemIcons.Application;
    }

    private static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(AppName) is not null;
        }
        catch { return false; }
    }

    private static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
                key.SetValue(AppName, Environment.ProcessPath ?? "");
            else
                key.DeleteValue(AppName, false);
        }
        catch { }
    }

    // ---------- 窗口状态记忆 ----------

    private sealed class WindowStateDto
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Maximized { get; set; }
        public bool Topmost { get; set; }
    }

    private static string StatePath => System.IO.Path.Combine(AppLog.LogDirectory, "window-state.json");

    private void LoadWindowState()
    {
        try
        {
            if (!System.IO.File.Exists(StatePath)) return;
            var s = System.Text.Json.JsonSerializer.Deserialize<WindowStateDto>(System.IO.File.ReadAllText(StatePath));
            if (s is null || s.Width < 200 || s.Height < 200) return;
            double vx = SystemParameters.VirtualScreenLeft, vy = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
            Width = Math.Clamp(s.Width, 480, vw);
            Height = Math.Clamp(s.Height, 480, vh);
            Left = Math.Clamp(s.Left, vx, Math.Max(vx, vx + vw - Width));
            Top = Math.Clamp(s.Top, vy, Math.Max(vy, vy + vh - Height));
            Topmost = s.Topmost;
            _startMaximized = s.Maximized;
        }
        catch (Exception ex)
        {
            AppLog.Warn("读取窗口状态失败，使用默认", ex);
        }
    }

    private void QueueSave()
    {
        if (!_stateLoaded || _closing) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveWindowState()
    {
        try
        {
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (b.Width < 200 || b.Height < 200) return;
            var dto = new WindowStateDto
            {
                Left = b.Left,
                Top = b.Top,
                Width = b.Width,
                Height = b.Height,
                Maximized = WindowState == WindowState.Maximized,
                Topmost = Topmost,
            };
            System.IO.File.WriteAllText(StatePath, System.Text.Json.JsonSerializer.Serialize(dto));
        }
        catch (Exception ex)
        {
            AppLog.Warn("保存窗口状态失败", ex);
        }
    }

    // ---------- 窗口控制 ----------

    private void TitleBar_Drag(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // 双击顶栏 = 最大化/还原（Windows 惯例）
        if (e.ClickCount == 2) { ToggleMaximize(); return; }
        // 最大化时按住顶栏拖动 = 还原并跟手（解决“全屏后缩不回去”）
        if (WindowState == WindowState.Maximized)
        {
            var p = e.GetPosition(this);
            double ratio = p.X / Math.Max(1.0, ActualWidth);
            var sp = PointToScreen(p);
            WindowState = WindowState.Normal;
            Left = sp.X - RestoreBounds.Width * ratio;
            Top = sp.Y - 16;
        }
        DragMove();
    }

    private void Restore_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        UpdateMaxBtn();
    }

    private void UpdateMaxBtn()
    {
        bool max = WindowState == WindowState.Maximized;
        MaxBtn.ToolTip = max ? "还原窗口大小" : "最大化窗口";
        MaxBtn.Background = (Brush)FindResource(max ? "Info" : "Overlay");
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_tray is not null && !_closing)
        {
            Hide();
            _tray.ShowBalloonTip(1500, AppName, "仍在后台运行，双击托盘图标恢复", ToolTipIcon.None);
            return;
        }
        _closing = true;
        Close();
    }
}
