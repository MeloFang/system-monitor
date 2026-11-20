namespace SystemMonitor.Core.Engines;

/// <summary>X99 上 Strata 服务的状态快照（通过 ssh mello systemctl --user 查询）。</summary>
public sealed class X99StrataInfo
{
    /// <summary>用户级单元是否 active（running）。</summary>
    public bool Active { get; set; }
    /// <summary>systemctl is-active 原文：active / inactive / activating / failed。</summary>
    public string State { get; set; } = "unknown";
    /// <summary>模型显示名与量化档。</summary>
    public string Model { get; set; } = "Qwen3.8-Flash-Next";
    public string Quant { get; set; } = "UD-Q4_K_XL";
    /// <summary>模型文件总大小（4 分片，约 104 GiB）。</summary>
    public string Size { get; set; } = "104 GB";
    public string Endpoint { get; set; } = "http://mello.local:8080/v1";
    /// <summary>是否落地（模型目录与 systemd 单元存在）。</summary>
    public bool Installed { get; set; }
}
