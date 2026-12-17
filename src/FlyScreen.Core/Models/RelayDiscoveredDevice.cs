namespace FlyScreen.Models;

/// <summary>
/// 服务（FlyScreen.Relay）上注册/扫描到的设备（一对多）。仅本机配置缓存，不进 LayoutSync。
/// </summary>
public sealed class RelayDiscoveredDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Online { get; set; }
    public int? RttMs { get; set; }
    public int? TcpPort { get; set; }
    /// <summary>
    /// 信令服务看到的 WebSocket 源地址（host:port）。
    /// Docker/NAT 下常为 172.17.0.1:临时端口，不能当设备管理展示地址；展示请用 <see cref="Candidates"/>。
    /// </summary>
    public string? RemoteAddress { get; set; }

    /// <summary>
    /// 设备自报网卡地址（host:port，与管理页「设备 IP」同源，已排除 kind=relay）。
    /// 设备管理展示优先用此列表，勿用 <see cref="RemoteAddress"/>。
    /// </summary>
    public List<string> CandidateAddresses { get; set; } = [];

    /// <summary>
    /// 设备的物理/无线网卡 MAC（信令服务从 hello 的 topology.v1 网卡快照里带出）。
    /// 有了它，设备睡眠/关机后本机仍能对它发 WOL；旧服务不下发时为空。
    /// </summary>
    public List<string> Macs { get; set; } = [];
}
