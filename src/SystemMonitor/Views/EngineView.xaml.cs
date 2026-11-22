using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SystemMonitor.Core.Engines;
using SystemMonitor.Services;

namespace SystemMonitor.Views;

public partial class EngineView : UserControl
{
    private EngineKind _pane = EngineKind.Ollama;
    private List<StrataModelInfo> _strataModels = new();
    private bool _suppressSel;
    private string _helpKey = "";
    private bool _esPulse;
    private bool _busyPulse;

    public EngineView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            _pane = Hub.Engines.Active ?? (Hub.Engines.State.Active == "strata" ? EngineKind.Strata : EngineKind.Ollama);
            Hub.Tick += Refresh;
            await RefreshListsAsync();
            Refresh();
            UiAnim.Enter(this);
        };
        Unloaded += (_, _) => Hub.Tick -= Refresh;
    }

    // ---------- 顶栏 ----------

    private void SegOllama_Click(object sender, RoutedEventArgs e) => SelectPane(EngineKind.Ollama);
    private void SegStrata_Click(object sender, RoutedEventArgs e) => SelectPane(EngineKind.Strata);

    private async void SelectPane(EngineKind kind)
    {
        _pane = kind;
        if (!Hub.Engines.Status(kind).Running && !Hub.Engines.IsBusy)
        {
            var other = kind == EngineKind.Ollama ? EngineKind.Strata : EngineKind.Ollama;
            var detail = Hub.Engines.Status(other).Running
                ? $"将停止 {EngineInfo.DisplayName(other)}（释放显存），再启动 {EngineInfo.DisplayName(kind)}。"
                : $"启动 {EngineInfo.DisplayName(kind)}。";
            if (!await Hub.Confirm("切换引擎", detail)) { Refresh(); return; }
            var ok = await Hub.Engines.StartAsync(kind);
            Hub.Toast(ok ? $"{EngineInfo.DisplayName(kind)} 已启动 · 显存加载中" : Hub.Engines.LastError ?? "启动失败",
                ok ? "ok" : "warn", null);
            await RefreshListsAsync();
        }
        Refresh();
    }

    private async void SwitchBtn_Click(object sender, RoutedEventArgs e)
    {
        var target = _pane == EngineKind.Ollama ? EngineKind.Strata : EngineKind.Ollama;
        var cur = Hub.Engines.Active;
        var detail = cur is null
            ? $"启动 {EngineInfo.DisplayName(target)}。"
            : $"先停止 {EngineInfo.DisplayName(cur.Value)}（释放显存），再启动 {EngineInfo.DisplayName(target)}。";
        if (!await Hub.Confirm("切换引擎", detail)) return;
        var ok = await Hub.Engines.SwitchAsync(target);
        if (ok)
        {
            _pane = target;
            Hub.Toast($"已切换到 {EngineInfo.DisplayName(target)}", "ok", null);
            await RefreshListsAsync();
        }
        Refresh();
    }

    private async void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        var act = Hub.Engines.Active;
        if (act is null) return;
        var kind = act.Value;
        var model = Hub.Engines.Status(kind).Model;
        await Hub.Engines.StopAsync(kind);
        Hub.Toast($"{EngineInfo.DisplayName(kind)} 已停止 · 显存释放中", "warn", async () =>
        {
            var ok = await Hub.Engines.StartAsync(kind, model, silent: true);
            Hub.Toast(ok ? $"已恢复 {EngineInfo.DisplayName(kind)}" : Hub.Engines.LastError ?? "恢复失败",
                ok ? "ok" : "warn", null);
        });
        Refresh();
    }

    // ---------- 模型 ----------

    private async Task RefreshListsAsync()
    {
        _strataModels = EngineControlService.ListStrataModels();

        _suppressSel = true;
        // 本地 Strata 列表先上屏，Ollama 列表走 HTTP 后补（避免空窗）
        var families = _strataModels.Select(m => m.Family).Distinct().ToList();
        FamList.ItemsSource = families;
        // 状态里存的 family 可能来自旧模型（如 qwen36/UD-Q4_K_XL），不在当前列表 → 回落第一项
        var saved = Hub.Engines.State.StrataFamily;
        var fam = saved is not null && families.Contains(saved) ? saved : families.FirstOrDefault();
        FamList.SelectedItem = fam;
        FillQuants(fam);

        var ollamaModels = await Hub.Engines.ListOllamaModelsAsync();
        ModelList.ItemsSource = ollamaModels;
        OllamaListHint.Text = ollamaModels.Count == 0 ? "引擎未运行或无本地模型 · 启动后可列模型" : "";
        var loaded = Hub.Engines.Status(EngineKind.Ollama).Model;
        if (loaded is not null)
            ModelList.SelectedItem = ollamaModels.FirstOrDefault(m => m.Name == loaded);
        _suppressSel = false;
    }

    private void FillQuants(string? family)
    {
        var quants = _strataModels.Where(m => m.Family == family).Select(m => m.Quant).ToList();
        QuantList.ItemsSource = quants;
        // 只在新列表里的旧 quant 才沿用，否则选第一项，确保按钮永远有目标
        var saved = Hub.Engines.State.StrataQuant;
        QuantList.SelectedItem = saved is not null && quants.Contains(saved) ? saved : quants.FirstOrDefault();
    }

    private void FamList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSel) return;
        FillQuants(FamList.SelectedItem as string);
    }

    private async void ModelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSel || ModelList.SelectedItem is not OllamaModelInfo m || Hub.Engines.IsBusy) return;
        var loaded = Hub.Engines.Status(EngineKind.Ollama).Model;
        if (m.Name == loaded) return;
        if (!await Hub.Confirm("切换模型", $"Ollama 加载 {m.Name}（当前：{loaded ?? "无"}）。"))
        {
            _suppressSel = true;
            ModelList.SelectedItem = ModelList.Items.OfType<OllamaModelInfo>().FirstOrDefault(x => x.Name == loaded);
            _suppressSel = false;
            return;
        }
        var ok = await Hub.Engines.LoadOllamaModelAsync(m.Name);
        Hub.Toast(ok ? $"已加载 {m.Name}" : Hub.Engines.LastError ?? $"加载 {m.Name} 失败", ok ? "ok" : "warn", null);
        Refresh();
    }

    /// <summary>Ollama 一键启动：未运行先 serve（互斥自动停 Strata），再加载 选中→上次→首个 模型。</summary>
    private async void OllamaQuickBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Hub.Engines.IsBusy) return;
        var name = (ModelList.SelectedItem as OllamaModelInfo)?.Name
            ?? Hub.Engines.State.OllamaModel
            ?? ModelList.Items.OfType<OllamaModelInfo>().FirstOrDefault()?.Name;
        if (name is null) { Hub.Toast("无本地模型 · 先手动 ollama pull 一个模型", "warn", null); return; }
        var running = Hub.Engines.Status(EngineKind.Ollama).Running;
        var other = Hub.Engines.Status(EngineKind.Strata).Running;
        var detail = (running ? $"Ollama 已在运行，将加载 {name}。" : $"启动 Ollama 并加载 {name}。")
            + (other ? " 先停止 llama.cpp（释放显存）。" : "");
        if (!await Hub.Confirm("一键启动 Ollama", detail)) return;
        var ok = await Hub.Engines.LoadOllamaModelAsync(name);
        Hub.Toast(ok ? $"Ollama 就绪 · 已加载 {name}" : Hub.Engines.LastError ?? "一键启动失败", ok ? "ok" : "warn", null);
        await RefreshListsAsync();
        Refresh();
    }

    private async void StrataLoadBtn_Click(object sender, RoutedEventArgs e)
    {
        if (FamList.SelectedItem is not string fam || QuantList.SelectedItem is not string quant || Hub.Engines.IsBusy) return;
        var running = Hub.Engines.Status(EngineKind.Strata).Running;
        if (!await Hub.Confirm("加载 llama.cpp 模型", $"{fam} {quant}{(running ? "（将重启 llama.cpp）" : "")}。")) return;
        var ok = await Hub.Engines.LoadStrataAsync(fam, quant);
        Hub.Toast(ok ? $"llama.cpp 已加载 {fam} {quant}" : Hub.Engines.LastError ?? "加载失败", ok ? "ok" : "warn", null);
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
        var act = e.Active;
        var st = e.Status(_pane);
        var busy = e.IsBusy;

        HeadSub.Text = act is null
            ? "无活跃引擎 · 点引擎名启动"
            : $"当前在跑 · {EngineInfo.DisplayName(act.Value)} · {EngineInfo.Endpoint(act.Value)}";

        SegOllamaDot.Fill = (Brush)FindResource(busy && e.BusyKind == EngineKind.Ollama ? "Warn" : e.Status(EngineKind.Ollama).Running ? "Ok" : "Faint");
        SegStrataDot.Fill = (Brush)FindResource(busy && e.BusyKind == EngineKind.Strata ? "Warn" : e.Status(EngineKind.Strata).Running ? "Ok" : "Faint");
        SegOllamaDot.Effect = busy && e.BusyKind == EngineKind.Ollama ? (DropShadowEffect)FindResource("GlowWarn")
            : e.Status(EngineKind.Ollama).Running ? (DropShadowEffect)FindResource("GlowOk") : null;
        SegStrataDot.Effect = busy && e.BusyKind == EngineKind.Strata ? (DropShadowEffect)FindResource("GlowWarn")
            : e.Status(EngineKind.Strata).Running ? (DropShadowEffect)FindResource("GlowOk") : null;
        StyleSeg(SegOllama, _pane == EngineKind.Ollama, "Ollama");
        StyleSeg(SegStrata, _pane == EngineKind.Strata, "Strata");
        SwitchBtn.IsEnabled = !busy;
        StopBtn.IsEnabled = !busy && act is not null;
        OllamaQuickBtn.IsEnabled = !busy;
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
            ResultTitle.Text = $"{(last.Ok ? "✓" : "✕")} 上次操作 · {last.Engine} · {last.Model}";
            ResultTitle.Foreground = (Brush)FindResource(last.Ok ? "Ok" : "Danger");
            ResultDetail.Text = last.Detail;
            ResultTime.Text = last.At.ToString("HH:mm:ss");
        }

        EsDot.Fill = (Brush)FindResource(st.Running ? "Ok" : "Faint");
        if (st.Running && !_esPulse) { UiAnim.Pulse(EsDot, (DropShadowEffect)FindResource("GlowOk")); _esPulse = true; }
        if (!st.Running && _esPulse) { UiAnim.StopPulse(EsDot); _esPulse = false; }
        EsName.Text = EngineInfo.DisplayName(_pane);
        EsName.Foreground = (Brush)FindResource(_pane == EngineKind.Ollama ? "Ollama" : "Strata");
        EsState.Text = busy ? e.BusyText ?? "进行中…"
            : st.Running ? $"运行中 · PID {(st.Pid is null ? "外部" : st.Pid)} · {(st.Since is null ? "--" : FmtUp(DateTime.Now - st.Since.Value))}"
            : "已停止 · 点上方引擎名启动";
        EsState.Foreground = (Brush)FindResource(busy ? "Warn" : "Faint");
        EsDesc.Text = _pane == EngineKind.Ollama ? "本地模型推理 · OpenAI 兼容 · 全显存驻留" : "本地模型推理 · OpenAI / Anthropic 兼容 · GPU+RAM";
        EsModel.Text = st.Model ?? "--";
        var tok = _pane == EngineKind.Ollama ? Hub.Metrics.OllamaTok : Hub.Metrics.StableGenTok;
        EsTok.Text = st.Running && tok is not null ? $"{tok:0} tok/s" : "--";
        EsUrl.Text = EngineInfo.Endpoint(_pane);

        OllamaPanel.Visibility = _pane == EngineKind.Ollama ? Visibility.Visible : Visibility.Collapsed;
        StrataPanel.Visibility = _pane == EngineKind.Strata ? Visibility.Visible : Visibility.Collapsed;

        if (_pane == EngineKind.Strata)
        {
            var m = Hub.Metrics.StrataLatest;
            MTok.Text = Hub.Metrics.StableGenTok is null ? "--" : $"{Hub.Metrics.StableGenTok:0.0} tok/s";
            MPrompt.Text = Hub.Metrics.StablePromptTok is null ? "--" : $"{Hub.Metrics.StablePromptTok:0.0} tok/s";
            MCache.Text = m is null ? "--" : $"{m.CacheHit:0}%";
            MCtx.Text = Hub.Metrics.StrataContextPct is null ? "--" : $"{Hub.Metrics.StrataContextPct:0.0}%";
        }
        else
        {
            MTok.Text = Hub.Metrics.OllamaTok is null ? "--" : $"{Hub.Metrics.OllamaTok:0.0} tok/s";
            MPrompt.Text = Hub.Metrics.OllamaPromptTok is null ? "--" : $"{Hub.Metrics.OllamaPromptTok:0.0} tok/s";
            MCache.Text = "--";
            MCtx.Text = "--";
        }

        var brush = (Brush)FindResource(_pane == EngineKind.Ollama ? "Ollama" : "Strata");
        MTok.Foreground = brush;
        MPrompt.Foreground = brush;
        MCache.Foreground = brush;
        MCtx.Foreground = brush;
        TokSpark.Stroke = brush;
        BigTokVal.Foreground = brush;
        BigTokVal.Text = tok is null ? "--" : $"{tok:0} tok/s";
        TokSpark.Max = _pane == EngineKind.Ollama ? 80 : 40;
        TokSpark.Values = (_pane == EngineKind.Ollama ? Hub.Hist.OllamaTok : Hub.Hist.StrataTok).ToArray();

        var helpKey = _pane + "|" + (st.Model ?? "");
        if (helpKey != _helpKey)
        {
            _helpKey = helpKey;
            HelpList.Tag = brush;
            HelpList.ItemsSource = CallHelpProvider.For(_pane, st.Model);
        }
    }

    private void StyleSeg(Button btn, bool active, string colorKey)
    {
        if (active)
        {
            btn.BorderBrush = (Brush)FindResource(colorKey);
            btn.Foreground = (Brush)FindResource(colorKey);
            btn.Background = (Brush)FindResource(colorKey == "Ollama" ? "OllamaSoft" : "StrataSoft");
        }
        else
        {
            btn.BorderBrush = (Brush)FindResource("Line2");
            btn.Foreground = (Brush)FindResource("Dim");
            btn.Background = (Brush)FindResource("Surface");
        }
    }

    private static string FmtUp(TimeSpan t)
        => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
}
