using SystemMonitor.Core.Engines;
using Xunit;

namespace SystemMonitor.Tests;

public class EngineLogicTests
{
    private const string RealServeLine =
        "strata serve: session 0: prompt 35 tokens = 0 reused + 35 read in 885 ms (39.5 tok/s), 700 generated in 25256 ms (27.7 tok/s), drafts accepted 0 of 0 (length)";

    [Fact]
    public void StrataLogParser_Parses_Real_Serve_Line()
    {
        var m = StrataLogParser.TryParseServeLine(RealServeLine);
        Assert.NotNull(m);
        Assert.Equal(35, m!.PromptTokens);
        Assert.Equal(0, m.Reused);
        Assert.Equal(35, m.Read);
        Assert.Equal(885, m.PromptMs);
        Assert.Equal(39.5, m.PromptTokPerSec);
        Assert.Equal(700, m.Generated);
        Assert.Equal(25256, m.GenMs);
        Assert.Equal(27.7, m.GenTokPerSec);
    }

    [Fact]
    public void StrataLogParser_Ignores_NonServe_Lines()
    {
        Assert.Null(StrataLogParser.TryParseServeLine("strata-q36: hybrid experts: 108122 of 1608848 batch entries on the GPU"));
        Assert.Null(StrataLogParser.TryParseServeLine(""));
    }

    // 2026-12-18 从 RustingStrata 1.8.6 实抓的 serve 输出（--usage-log 同源）
    private const string RealRustingDoneLine =
        "[08:46:35] done: key=open model=Qwen4-35B-A3B prompt=30 tok (0 cached) -> 64 tok in 1.04 s, decode 61.8 tok/s, prefill 32.6 tok/s, expert hit rate 86.3%, MTP drafts accepted 27/37 (73.0%), finish=length";

    [Fact]
    public void StrataLogParser_Parses_RustingStrata_Done_Line()
    {
        var m = StrataLogParser.TryParseStrataDoneLine(RealRustingDoneLine);
        Assert.NotNull(m);
        Assert.Equal(30, m!.PromptTokens);
        Assert.Equal(0, m.Reused);
        Assert.Equal(30, m.Read);
        Assert.Equal(32.6, m.PromptTokPerSec, 1);
        Assert.Equal(64, m.Generated);
        Assert.Equal(61.8, m.GenTokPerSec, 1);
        Assert.Equal(1.04, m.GenMs / 1000, 2);
        Assert.True(m.GenStable);
    }

    [Fact]
    public void StrataLogParser_Rusting_Done_Line_Reads_Cached_Tokens()
    {
        const string line =
            "[09:10:02] done: key=open model=Qwen4-35B-A3B prompt=1024 tok (992 cached) -> 200 tok in 2.5 s, decode 80.0 tok/s, prefill 1500.0 tok/s, expert hit rate 97.0%, finish=stop";
        var m = StrataLogParser.TryParseStrataDoneLine(line);
        Assert.NotNull(m);
        Assert.Equal(1024, m!.PromptTokens);
        Assert.Equal(992, m.Reused);
        Assert.Equal(32, m.Read);
        Assert.Equal(96.9, m.CacheHit, 0);   // 992/1024
        Assert.Equal(80.0, m.GenTokPerSec, 1);
        // 缓存足够多时 prompt 速度只按「实际重算」算，但 PromptTokPerSec 取引擎自报值
        Assert.Equal(1500.0, m.PromptTokPerSec, 1);
    }

    [Fact]
    public void StrataLogParser_Rusting_Ignores_Other_Lines()
    {
        Assert.Null(StrataLogParser.TryParseStrataDoneLine("[08:46:10] loaded Qwen4-35B-A3B"));
        Assert.Null(StrataLogParser.TryParseStrataDoneLine(
            "[08:46:33] request 2: POST /v1/chat/completions key=open model=Qwen4-35B-A3B prompt=30 tok stream=false tools=0"));
        Assert.Null(StrataLogParser.TryParseStrataDoneLine(""));
    }

    [Fact]
    public void StrataLogParser_Reads_Model_Id_From_V1_Models()
    {
        // 12-18 真机返回：--alias 优先于文件名
        const string real =
            """{"data":[{"created":1797555595,"id":"Qwen4-35B-A3B-UD-IQ4_XS","meta":{"n_ctx":524288,"n_ctx_train":1048576},"object":"model","owned_by":"strata"}],"object":"list"}""";
        Assert.Equal("Qwen4-35B-A3B-UD-IQ4_XS", StrataLogParser.TryParseFirstModelId(real));
        Assert.Null(StrataLogParser.TryParseFirstModelId("""{"data":[]}"""));
        Assert.Null(StrataLogParser.TryParseFirstModelId("not json"));
        Assert.Null(StrataLogParser.TryParseFirstModelId("""{"error":{"message":"Loading model"}}"""));
    }

    [Fact]
    public void StrataLogParser_Reads_Rusting_Settings_Ctx()
    {
        Assert.Equal(524288, StrataLogParser.TryParseStrataSettingsCtx(
            "[08:46:07] settings: ctx 524288, kv q8, chunk 4096 (calibration), mtp 1 (flag), short 32 (calibration), threads 4 (flag), cache-ram 4096 MB"));
        Assert.Null(StrataLogParser.TryParseStrataSettingsCtx("[08:46:10] loaded Qwen4-35B-A3B"));
    }

    // 2026-12-18 09:00 真机抓的 --usage-log 一行（512K / KV q8 / MTP 1 / threads 4）
    private const string RealUsageLine =
        """{"at":1797555615,"cached_tokens":0,"completion_tokens":160,"decode_ms":3621.5807,"finish":"length","key":"","model":"Qwen4-35B-A3B-UD-IQ4_XS","prefill_ms":1558.7149,"prompt_tokens":36,"system_tokens":13}""";

    [Fact]
    public void StrataLogParser_Parses_Usage_Log_Line()
    {
        var m = StrataLogParser.TryParseUsageLine(RealUsageLine);
        Assert.NotNull(m);
        Assert.Equal(36, m!.PromptTokens);
        Assert.Equal(0, m.Reused);
        Assert.Equal(36, m.Read);
        Assert.Equal(160, m.Generated);
        // 160 tok / 3621.58 ms ≈ 44.2 tok/s，与 serve 自己算的一致
        Assert.Equal(44.2, m.GenTokPerSec, 1);
        Assert.Equal(3621.6, m.GenMs, 0);
        Assert.Equal(23.1, m.PromptTokPerSec, 1);
        Assert.True(m.GenStable);
        Assert.True(m.PromptStable);
    }

    [Fact]
    public void StrataLogParser_Usage_Log_Handles_Cache_And_Bad_Lines()
    {
        var cached = StrataLogParser.TryParseUsageLine(
            """{"cached_tokens":1024,"completion_tokens":50,"decode_ms":500,"prefill_ms":800,"prompt_tokens":1088}""");
        Assert.NotNull(cached);
        Assert.Equal(1088, cached!.PromptTokens);
        Assert.Equal(1024, cached.Reused);
        Assert.Equal(64, cached.Read);
        Assert.Equal(94.1, cached.CacheHit, 1);
        Assert.Equal(100.0, cached.GenTokPerSec, 1);

        Assert.Null(StrataLogParser.TryParseUsageLine(""));
        Assert.Null(StrataLogParser.TryParseUsageLine("not json"));
        Assert.Null(StrataLogParser.TryParseUsageLine("""{"cached_tokens":5}"""));
        // decode_ms 为 0 或缺失时不能除零变成 Infinity，速率退回 0
        var zero = StrataLogParser.TryParseUsageLine("""{"prompt_tokens":5,"completion_tokens":1,"decode_ms":0}""");
        Assert.NotNull(zero);
        Assert.Equal(0, zero!.GenTokPerSec);
    }

    [Fact]
    public void CacheHit_Is_Reused_Over_Total()
    {
        var m = new StrataServeMetrics(40, 30, 10, 100, 40, 100, 1000, 25);
        Assert.Equal(75, m.CacheHit);
    }

    [Fact]
    public void VramGate_Baseline_Plus_500MB()
    {
        Assert.True(VramGate.Released(1.8, 1.3));
        Assert.False(VramGate.Released(1.81, 1.3));
        Assert.False(VramGate.Released(null, 1.3));
    }

    [Fact]
    public void CallHelp_Endpoints_Start_With_http()
    {
        // r49: 单引擎，调用助手只服务 RustingStrata；端点走 EngineInfo 常量（12-18 起沿用 8086）
        var st = CallHelpProvider.For("Qwen4-35B-A3B");
        Assert.Contains(st, s => s.Body == EngineInfo.Endpoint + "/v1");
        Assert.All(st.Where(s => s.Title is "curl" or "Python（openai SDK）"), s => Assert.Contains(EngineInfo.Endpoint, s.Body));
    }

    [Fact]
    public void CallHelp_Gui_Client_Needs_V1_Base()
    {
        // 图形客户端按「地址+/models」取列表：必须给 /v1 基址，否则根地址返回聊天页
        var st = CallHelpProvider.For("Qwen4-35B-A3B");
        Assert.Contains(st, s => s.Title.Contains("Cherry Studio") && s.Body.Contains(EngineInfo.Endpoint + "/v1"));
        Assert.Contains(st, s => s.Title.Contains("Cherry Studio") && s.Body.Contains("Qwen4-35B-A3B"));
    }

    [Fact]
    public void EngineInfo_ListenAddr_Has_No_Scheme()
    {
        // --addr 只能写 host:port，带 http:// 会报 os error 11001 秒退
        Assert.DoesNotContain("://", EngineInfo.ListenAddr);
        Assert.StartsWith("http://", EngineInfo.Endpoint);
        // 两者端口必须一致，否则面板探测不到引擎
        Assert.EndsWith(EngineInfo.ListenAddr, EngineInfo.Endpoint);
    }

    [Fact]
    public void Small_Samples_Are_Not_Stable()
    {
        var spike = new StrataServeMetrics(11, 0, 11, 194, 56.7, 1, 1, 890.6);
        Assert.False(spike.GenStable);
        Assert.False(spike.PromptStable);
        var real = new StrataServeMetrics(35, 0, 35, 885, 39.5, 700, 25256, 27.7);
        Assert.True(real.GenStable);
        Assert.True(real.PromptStable);
    }

    [Fact]
    public void Context_Cells_And_Pct()
    {
        Assert.Equal(131072, StrataLogParser.TryParseContextCells("strata-q36: context 131072 cells, prompt chunk 2048, MTP block loaded, 2.04 GiB of VRAM free"));
        Assert.Null(StrataLogParser.TryParseContextCells("strata serve: session 0: prompt 35 tokens"));
        var m = new StrataServeMetrics(35, 0, 35, 885, 39.5, 700, 25256, 27.7);
        Assert.Equal(0.6, StrataLogParser.ContextPct(m, 131072)!.Value, 1);
        Assert.Null(StrataLogParser.ContextPct(null, 131072));
        Assert.Null(StrataLogParser.ContextPct(m, null));
    }

    [Fact]
    public void X99HtmlParser_Parses_Real_Anchors()
    {
        const string html = """
        <div class="hd"><div class="h">mello</div><div class="m">11:45:54 ｜ 已运行 4 小时 3 分 ｜ 5s 刷新</div></div>
        <div class="alert"><div class="t">告警 1 条</div><div>· Swap 已用 2917 MiB，内存吃紧了</div></div>
        <div class="card"><div class="k">CPU 占用</div><div class="v">52%</div><div class="s">19.90 / 14.86 / 9.55 ｜ 36 核</div></div>
        <div class="card"><div class="k">内存</div><div class="v">69%</div><div class="s">83.8 / 121.4 GiB ｜ Swap 2.85 GiB</div></div>
        <div class="card"><div class="k">磁盘 · 模型盘</div><div class="v">11% <span class="vs">已用</span></div><div class="s">可用 811 / 916 GiB ｜ /mnt/models</div></div>
        <div class="card"><div class="k">GPU 0 ｜ Tesla PG500-216</div><div class="v">99% <span class="vs">利用率</span></div><div class="s">显存 30643/32768 MiB · 74°C · 156.3 W · 风扇 —</div></div>
        <div class="row"><span>qwen35b<span class="sd">35B 聊天模型</span></span><span><span class="m" style="color:#8b949e">:8080</span> <span class="up">在线</span></span></div>
        <div class="dksum">共 18 个，运行中 18 个，全部正常</div>
        <div class="row dkg"><span>Dify（docker 项目）</span><span class="up">15 个</span></div>
        <div class="row"><span>comfyui</span><span class="up">Up 4 hours (healthy)</span></div>
        <div class="card"><div class="s" style="margin-top:0">Xid 0 ｜ OOM 0</div></div>
        """;
        var s = X99HtmlParser.Parse(html);
        Assert.True(s.Online);
        Assert.Equal("mello", s.Host);
        Assert.Equal("4 小时 3 分", s.Uptime);
        Assert.Single(s.Alerts);
        Assert.Equal(52, s.CpuPct);
        Assert.Equal("36 核", s.CpuCores);
        Assert.Equal(69, s.MemPct);
        Assert.Equal("2.85 GiB", s.Swap);
        Assert.Single(s.Disks);
        Assert.Equal("/mnt/models", s.Disks[0].Mount);
        Assert.Equal(11, s.Disks[0].Pct);
        Assert.Equal(99, s.GpuUtil);
        Assert.Equal(93.5, s.GpuVramPct!.Value, 1);
        Assert.Equal("74°C", s.GpuTemp);
        Assert.Single(s.Services);
        Assert.True(s.Services[0].Up);
        Assert.Equal(":8080", s.Services[0].Port);
        Assert.Single(s.DockerGroups);
        Assert.Single(s.Containers);
        Assert.Equal(0, s.Xid);
        Assert.Equal(0, s.Oom);
    }

    [Fact]
    public void X99HtmlParser_Parses_Dual_Gpu_Cards()
    {
        // 2026-12-10 从 mello:8077 实抓的卡片形态：V100（NVIDIA，风扇不可读）+ 7900XTX（AMD，风扇 0 RPM）。
        const string html = """
        <div class="hd"><div class="h">mello</div><div class="m">13:41:45 ｜ 已运行 5 小时 1 分 ｜ 5s 刷新</div></div>
        <div class="card"><div class="k">CPU 占用</div><div class="v">1%</div><div class="s">1.26 / 0.59 / 0.37 ｜ 36 核</div></div>
        <div class="card"><div class="k">内存</div><div class="v">4%</div><div class="s">4.7 / 121.4 GiB ｜ Swap 0.00 GiB</div></div>
        <div class="card"><div class="k">GPU 0 ｜ Tesla V100 32G (PG500-216)<span class="sd" style="margin-left:8px">· NVIDIA</span></div><div class="v">0% <span class="vs">利用率</span></div><div style="height:8px;background:rgba(255,255,255,.12)"><div style="width:0%"></div></div><div class="s">17/32768 MiB · 34°C · 28.2 W · 风扇 —</div></div>
        <div class="card"><div class="k">GPU 1 ｜ Radeon RX 7900 XTX 24G<span class="sd" style="margin-left:8px">· AMD</span></div><div class="v">0% <span class="vs">利用率</span></div><div style="height:8px;background:rgba(255,255,255,.12)"><div style="width:0%"></div></div><div class="s">223/24560 MiB · 21°C · 12.0 W · 风扇 0 RPM</div></div>
        """;
        var s = X99HtmlParser.Parse(html);

        Assert.Equal(2, s.GpuCount);
        Assert.Equal("Tesla V100 32G (PG500-216)", s.Gpus[0].Name);
        Assert.Equal("NVIDIA", s.Gpus[0].Vendor);
        Assert.Equal("17/32768 MiB", s.Gpus[0].Vram);
        Assert.Equal("—", s.Gpus[0].Fan);

        Assert.Equal(1, s.Gpus[1].Index);
        Assert.Equal("Radeon RX 7900 XTX 24G", s.Gpus[1].Name);
        Assert.Equal("AMD", s.Gpus[1].Vendor);
        Assert.True(s.Gpus[1].IsAmd);
        Assert.Equal("0 RPM", s.Gpus[1].Fan);
        Assert.True(s.Gpus[1].FanIdle);
        Assert.Equal("21°C", s.Gpus[1].Temp);
        Assert.Equal(12.0, s.Gpus[1].Power is { } p ? double.Parse(p.Replace(" W", "")) : -1, 1);

        // 兼容旧视图的单卡快捷属性取 0 号卡
        Assert.Equal("Tesla V100 32G (PG500-216)", s.GpuName);
    }

    [Fact]
    public void X99HtmlParser_Empty_Returns_Offline()
    {
        var s = X99HtmlParser.Parse("");
        Assert.False(s.Online);
        Assert.Null(s.CpuPct);
    }

    [Fact]
    public void EngineState_RoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"engine-state-test-{Guid.NewGuid():N}.json");
        try
        {
            var s = new EngineState { StrataFamily = "Qwen4-35B-A3B-UD-IQ4_XS", StrataQuant = "IQ4_XS", VramBaseline = 1.3 };
            s.Save(path);
            var loaded = EngineState.Load(path);
            Assert.Equal("Qwen4-35B-A3B-UD-IQ4_XS", loaded.StrataFamily);
            Assert.Equal("IQ4_XS", loaded.StrataQuant);
            Assert.Equal(1.3, loaded.VramBaseline);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EngineState_Ignores_Legacy_Ollama_Keys()
    {
        // 旧版 engine-state.json 里还有 {"Active":"ollama","OllamaModel":"gpt-oss:20b"}，
        // 单引擎后这两个字段作废，读了不能抛异常、也不能影响其它字段。
        var path = Path.Combine(Path.GetTempPath(), $"engine-state-legacy-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path,
                """{"Active":"ollama","OllamaModel":"gpt-oss:20b","StrataFamily":"Qwen4-35B-A3B","StrataQuant":"Q4_K_M","VramBaseline":1.1}""");
            var loaded = EngineState.Load(path);
            Assert.Equal("Qwen4-35B-A3B", loaded.StrataFamily);
            Assert.Equal("Q4_K_M", loaded.StrataQuant);
            Assert.Equal(1.1, loaded.VramBaseline);
        }
        finally { File.Delete(path); }
    }

    private const string X99ModelsJson =
        "{\"models\":[" +
        "{\"name\":\"qwen35a3b\",\"port\":\"8080\",\"alias\":\"qwen35a3b\",\"context\":\"131072\",\"active\":false}," +
        "{\"name\":\"gpt-oss-20b\",\"port\":\"8080\",\"alias\":\"gpt-oss-20b\",\"context\":\"32768\",\"active\":true}," +
        "{\"name\":\"bge-m3\",\"port\":\"8081\",\"alias\":\"bge-m3\",\"context\":\"8192\",\"active\":false}]," +
        "\"vram\":{\"used\":27307,\"total\":32768,\"util\":100,\"pct\":83.3}}";

    [Fact]
    public void X99ModelParser_Reads_Real_Models_Json()
    {
        var snap = X99ModelParser.Parse(X99ModelsJson);
        Assert.NotNull(snap);
        Assert.Equal(3, snap!.Models.Count);
        Assert.Equal("gpt-oss-20b", snap.Active?.Name);
        Assert.Equal("http://mello.local:8080/v1", snap.Active?.Endpoint);
        Assert.Equal("131072", snap.Models[0].Context);
        Assert.Equal(27307, snap.VramUsedMb);
        Assert.Equal(83.3, snap.VramPct);
    }

    [Fact]
    public void X99ModelParser_Handles_Empty_And_Switch_Results()
    {
        Assert.Null(X99ModelParser.Parse(""));
        Assert.Null(X99ModelParser.Parse("{\"models\":[]}"));
        var ok = X99ModelParser.ParseSwitch("{\"success\":true}");
        Assert.True(ok.Success);
        var fail = X99ModelParser.ParseSwitch("{\"success\":false,\"message\":\"端口占用\"}");
        Assert.False(fail.Success);
        Assert.Equal("端口占用", fail.Message);
    }

    [Fact]
    public void X99Strata_Defaults_Describe_Flash_Next()
    {
        var st = new X99StrataInfo();
        Assert.Equal("Qwen3.8-Flash-Next", st.Model);
        Assert.Equal("UD-Q4_K_XL", st.Quant);
        Assert.Equal("http://mello.local:8080/v1", st.Endpoint);
        Assert.False(st.Active);
        Assert.Equal("unknown", st.State);
        st.State = "active";
        st.Active = true;
        Assert.True(st.Active);
    }

    [Fact]
    public void X99ModelParser_Matches_Running_Model_By_Path()
    {
        var snap = X99ModelParser.Parse(X99ModelsJson)!;
        var qwen = snap.Models[0]; // qwen35a3b
        var id = "/models/qwen35a3b/Qwen3.8-35B-A3B-Q4_K_M.gguf";
        Assert.True(X99ModelParser.MatchesModel(id, qwen));

        var huihui = new X99ModelInfo("huihui-qwen36-27b", "8083", "huihui-qwen36-27b", "131072", false);
        Assert.True(X99ModelParser.MatchesModel(
            "/models/huihui-qwen36-27b-abliterated/Huihui-Qwen3.6-27B-abliterated-Q5_K.gguf", huihui));

        var parsed = X99ModelParser.ParseRunningModelId(
            "{\"data\":[{\"id\":\"/models/huihui-qwen36-27b-abliterated/Huihui-Qwen3.6-27B-abliterated-Q5_K.gguf\"}]}");
        Assert.NotNull(parsed);
        Assert.Null(X99ModelParser.ParseRunningModelId("{\"error\":{\"message\":\"Loading model\"}}"));
    }

    [Fact]
    public void StrataModelNaming_Handles_Sharded_Gguf()
    {
        // 分包首片与单文件都该列出；第 2..N 片必须跳过，否则列表重复。
        Assert.True(StrataModelNaming.IsFirstShardOrSingle("Qwen4-35B-A3B-UD-IQ4_XS-00001-of-00002"));
        Assert.False(StrataModelNaming.IsFirstShardOrSingle("Qwen4-35B-A3B-UD-IQ4_XS-00002-of-00002"));
        Assert.True(StrataModelNaming.IsFirstShardOrSingle("Qwen3.6-35B-A3B-uncensored-heretic.IQ4_XS"));

        // 展示名去掉分包尾巴，family/quant 才能正常拆解。
        Assert.Equal("Qwen4-35B-A3B-UD-IQ4_XS",
            StrataModelNaming.StripShardSuffix("Qwen4-35B-A3B-UD-IQ4_XS-00001-of-00002"));
        Assert.Equal("Qwen3.6-35B-A3B-uncensored-heretic.IQ4_XS",
            StrataModelNaming.StripShardSuffix("Qwen3.6-35B-A3B-uncensored-heretic.IQ4_XS"));
    }

    [Fact]
    public void StrataModelNaming_Excludes_Mmproj_From_Loadable_Models()
    {
        // 视觉投影器不能单独 serve，必须从模型列表里剔除。
        // 真机踩坑：Qwen4-35B-A3B/mmproj-F16.gguf 被当成独立模型列出来，
        // 显示「mmproj-F16 0.8GB」，点了根本加载不了（本机 RustingStrata 不支持 --mmproj）。
        Assert.False(StrataModelNaming.IsLoadableModel("mmproj-F16"));
        Assert.False(StrataModelNaming.IsLoadableModel("mmproj-f16"));
        Assert.False(StrataModelNaming.IsLoadableModel("Qwen4-mmproj-F16"));
        Assert.False(StrataModelNaming.IsLoadableModel("model.mmproj.F16"));

        // 正常模型（含分包、含 F16 量化名）不能被误伤。
        Assert.True(StrataModelNaming.IsLoadableModel("Qwen4-35B-A3B-UD-IQ4_XS"));
        Assert.True(StrataModelNaming.IsLoadableModel("Qwen4-35B-A3B-UD-IQ4_XS-00001-of-00002"));
        Assert.True(StrataModelNaming.IsLoadableModel("Qwen3.6-35B-A3B-uncensored-heretic.F16"));
    }

    [Fact]
    public void StrataModelNaming_ShardSiblings_Lists_All_Existing_Parts()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sysmon-shard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 造三片真实文件，外加一个同名但不同组的干扰项
            foreach (var i in new[] { 1, 2, 3 })
                File.WriteAllBytes(Path.Combine(dir, $"Big-Model-Q4_K_M-{i:00000}-of-00003.gguf"), new byte[] { (byte)i });
            File.WriteAllBytes(Path.Combine(dir, "Big-Model-Q4_K_M-00001-of-00009.gguf"), new byte[] { 9 });

            var first = Path.Combine(dir, "Big-Model-Q4_K_M-00001-of-00003.gguf");
            var siblings = StrataModelNaming.ShardSiblings(first).ToList();

            Assert.Equal(3, siblings.Count);
            Assert.Equal(first, siblings[0]);
            Assert.All(siblings, p => Assert.EndsWith("-of-00003.gguf", p));

            // 单文件模型只返回自身
            var single = Path.Combine(dir, "Solo-IQ4_XS.gguf");
            File.WriteAllBytes(single, new byte[] { 1 });
            Assert.Equal(new[] { single }, StrataModelNaming.ShardSiblings(single));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void X99HtmlParser_Reads_Board_Fans_And_Cpu_Temp()
    {
        // .v / .k 里都夹着 <span>，用 [^<]* 会整块解析失败 —— 这个用例专门锁住这点。
        const string html = """
            <div class="card"><div class="k">GPU 1 ｜ Radeon RX 7900 XTX 24G<span class="sd">· AMD</span></div>
            <div class="v">0 <span class="vs">利用率</span></div><div class="s">227/24560 MiB · 23°C · 3.0 W · 风扇 0 RPM</div></div>
            <div class="card"><div class="k">主板 · CPU 温度<span class="sd">nct6798</span></div>
            <div class="v">20<span class="vs">°C</span></div><div class="s">机箱内温 15°C ｜ SuperIO nct6798</div></div>
            <div class="card"><div class="k">风扇 fan2</div><div class="v">1546<span class="vs"> RPM</span></div>
            <div style="height:8px;background:rgba(255,255,255,.12)"><div style="width:70%"></div></div>
            <div class="s">占空比 68%</div></div>
            """;

        var s = X99HtmlParser.Parse(html);

        Assert.NotNull(s.Board);
        var b = s.Board!;
        Assert.Equal("nct6798", b.Chip);
        Assert.Equal(20, b.CpuTemp);
        Assert.Equal(15, b.SysTemp);
        Assert.Equal(1546, b.MaxRpm);
        Assert.True(b.HasFan);
        // CPU 才 20°C 风扇却 1546 RPM —— 该判成噪音源
        Assert.True(b.IsNoiseSuspect);

        var f = Assert.Single(b.Fans);
        Assert.Equal(2, f.Ch);
        Assert.Equal("1546 RPM", f.RpmText);
        Assert.Equal(68, f.PwmPct);
        Assert.True(f.Noisy);
    }

    [Fact]
    public void X99HtmlParser_Board_Is_Null_When_Section_Missing()
    {
        // 旧版采集脚本 / nct6775 没加载 —— 不能凭空造一块全 0 的主板卡。
        var s = X99HtmlParser.Parse("<div class=\"card\"><div class=\"k\">CPU 占用</div><div class=\"v\">5%</div><div class=\"s\">0.1</div></div>");
        Assert.Null(s.Board);
    }
}
