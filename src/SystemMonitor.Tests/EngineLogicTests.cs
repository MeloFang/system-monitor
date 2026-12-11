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

    [Fact]
    public void CacheHit_Is_Reused_Over_Total()
    {
        var m = new StrataServeMetrics(40, 30, 10, 100, 40, 100, 1000, 25);
        Assert.Equal(75, m.CacheHit);
    }

    [Fact]
    public void OllamaJson_Parses_Tags_Ps_Done()
    {
        var tags = OllamaJson.ParseTags("""{"models":[{"name":"gpt-oss:20b","size":14173388800}]}""");
        Assert.Single(tags);
        Assert.Equal("gpt-oss:20b", tags[0].Name);
        Assert.Equal("13.2 GB", tags[0].SizeText);

        var (model, vram) = OllamaJson.ParsePs("""{"models":[{"name":"gpt-oss:20b","size_vram":12025908428}]}""");
        Assert.Equal("gpt-oss:20b", model);
        Assert.Equal(11.2, vram!.Value, 1);

        var (tok, ptok) = OllamaJson.ParseDone("""{"eval_count":700,"eval_duration":25256000000,"prompt_eval_count":35,"prompt_eval_duration":885000000}""");
        Assert.Equal(27.7, tok!.Value, 1);
        Assert.Equal(39.5, ptok!.Value, 1);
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
        var ol = CallHelpProvider.For(EngineKind.Ollama, "gpt-oss:20b");
        Assert.Contains(ol, s => s.Body == "http://127.0.0.1:11434/v1");
        Assert.All(ol.Where(s => s.Title is "curl" or "Python（openai SDK）"), s => Assert.Contains("http://127.0.0.1:11434", s.Body));

        // r30: 第二引擎换成 llama.cpp（CUDA），端点走 EngineInfo 常量，不再写死 8080
        var st = CallHelpProvider.For(EngineKind.Strata, "qwen36");
        Assert.Contains(st, s => s.Body == EngineInfo.StrataEndpoint + "/v1");
        Assert.All(st.Where(s => s.Title is "curl" or "Python（openai SDK）"), s => Assert.Contains(EngineInfo.StrataEndpoint, s.Body));
    }

    [Fact]
    public void CallHelp_Gui_Client_Needs_V1_Base()
    {
        // 图形客户端按「地址+/models」取列表：必须给 /v1 基址，否则根地址 404
        var ol = CallHelpProvider.For(EngineKind.Ollama, "qwen3.5:9b");
        var gui = ol.First(s => s.Title.Contains("Cherry Studio"));
        Assert.Contains("http://127.0.0.1:11434/v1", gui.Body);
        Assert.Contains("404", gui.Body);
        Assert.Contains("qwen3.5:9b", gui.Body);
        var st = CallHelpProvider.For(EngineKind.Strata, "qwen36");
        Assert.Contains(st, s => s.Title.Contains("Cherry Studio") && s.Body.Contains(EngineInfo.StrataEndpoint + "/v1"));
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
            var s = new EngineState { Active = "ollama", OllamaModel = "gpt-oss:20b", VramBaseline = 1.3 };
            s.Save(path);
            var loaded = EngineState.Load(path);
            Assert.Equal("ollama", loaded.Active);
            Assert.Equal("gpt-oss:20b", loaded.OllamaModel);
            Assert.Equal(1.3, loaded.VramBaseline);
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
