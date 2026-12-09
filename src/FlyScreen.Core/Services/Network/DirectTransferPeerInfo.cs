namespace FlyScreen.Services.Network;

/// <summary>直接传输目标设备（来自设备管理清单，不含本机）。</summary>
public sealed record DirectTransferPeerInfo(
    string Name,
    bool Online,
    string KindLabel,
    bool Reachable);
