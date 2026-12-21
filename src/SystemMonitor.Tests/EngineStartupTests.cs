using Xunit;
using SystemMonitor.Core.Engines;

public class EngineStartupTests
{
    [Theory]
    [InlineData(5, 137, false, true)]
    [InlineData(5, 737, false, true)]
    [InlineData(5, 2499, false, true)]
    [InlineData(5, 2500, false, false)]
    [InlineData(5, 125, true, false)]
    [InlineData(5, -1, false, false)]
    [InlineData(1, 125, false, false)]
    public void SilentEarlyExit(int code, int ms, bool output, bool expected)
    {
        var start = DateTime.UnixEpoch;
        Assert.Equal(expected, EngineStartup.IsEarlyExit(code, start, start.AddMilliseconds(ms), output));
    }

    [Theory]
    [InlineData(5, "missing tensor blk.32.attn_q.weight", false)]
    [InlineData(1, "missing tensor blk.32.attn_q.weight", true)]
    [InlineData(1, "address already in use", false)]
    public void MtpFallback(int code, string error, bool expected) =>
        Assert.Equal(expected, EngineStartup.CanDropMtp(code, EngineStartup.IsMtpError(error)));

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 5)]
    [InlineData(3, 8)]
    [InlineData(4, 15)]
    [InlineData(5, 30)]
    [InlineData(6, 60)]
    public void RetryBackoffGrows(int retry, int expectedSeconds) =>
        Assert.Equal(expectedSeconds, EngineStartup.RetryDelaySeconds(retry));

    // 2026-12-21 r56：--mtp 从硬编码 1 改成三态，null 必须「根本不传这个 flag」，
    // 否则 calibrate 选出的 mtp=0 又会被命令行无声覆盖。
    [Theory]
    [InlineData(false, null, "")]        // 模型不支持 MTP
    [InlineData(false, 1, "")]           // 不支持时即便指定了档位也不许带
    [InlineData(true, null, "")]         // 跟随校准：不传 flag
    [InlineData(true, 0, " --mtp 0")]    // 显式关闭
    [InlineData(true, 1, " --mtp 1")]
    [InlineData(true, 4, " --mtp 4")]
    public void MtpArg_Respects_Three_States(bool withMtp, int? drafts, string expected) =>
        Assert.Equal(expected, EngineStartup.MtpArg(withMtp, drafts));
}
