namespace SystemMonitor.Core.Engines;

public static class EngineStartup
{
    /// <summary>
    /// 早退阈值：code 5 + 零输出 + 存活不足 2.5 秒。
    /// 引擎真正加载要 ~11 秒，任何 code 5 + 无输出的极短存活都属「创建子进程被外部拦下」，
    /// 与模型/参数无关；阈值放宽到 2.5s 是为了机器一忙（启动耗时能到 700ms+）时仍认得出。
    /// </summary>
    public const int EarlyExitMaxMilliseconds = 2500;

    public static bool IsEarlyExit(int code, DateTime start, DateTime exit, bool output) =>
        code == 5 && !output && (exit - start).TotalMilliseconds is >= 0 and < EarlyExitMaxMilliseconds;

    public static bool IsMtpError(string line) =>
        line.Contains("missing tensor", StringComparison.OrdinalIgnoreCase) &&
        line.Contains(".attn_q.weight", StringComparison.OrdinalIgnoreCase);

    public static bool CanDropMtp(int code, bool mtpError) => code is 1 or 101 && mtpError;

    /// <summary>
    /// 拼 <c>--mtp</c> 参数片段（含前导空格；不需要时返回空串）。
    /// <para><paramref name="withMtp"/> 为 false：本次尝试根本不带 MTP（例如 GGUF 被裁剪过）。</para>
    /// <para><paramref name="drafts"/> 为 null：不传该 flag，让引擎读 calibrate 的产出自行决定 ——
    /// 这是 2026-12-21 之前被硬编码 <c>--mtp 1</c> 静默覆盖掉的行为。</para>
    /// <para><paramref name="drafts"/> 为 0 或 N：显式写 <c>--mtp 0</c> / <c>--mtp N</c>。</para>
    /// </summary>
    public static string MtpArg(bool withMtp, int? drafts) =>
        !withMtp ? "" : drafts is { } n ? $" --mtp {n}" : "";

    /// <summary>
    /// 早退第 retry 次重试前的等待秒数（retry 从 1 起）。逐次拉长，
    /// 尽量熬过成段的拦截窗口（实测短则几秒、长可到 40 分钟以上）。
    /// </summary>
    public static int RetryDelaySeconds(int retry) => retry switch
    {
        <= 1 => 3,
        2 => 5,
        3 => 8,
        4 => 15,
        5 => 30,
        _ => 60,
    };
}
