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
}
