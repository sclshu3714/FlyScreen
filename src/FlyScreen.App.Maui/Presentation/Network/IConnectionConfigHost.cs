using FlyScreen.Models;

namespace FlyScreen.AppMaui.Presentation.Network;

/// <summary>
/// 连接配置页对端宿主的依赖：页视图模型只依赖这里，
/// 探针、中继注册、设备清单刷新等具体实现留在各端，端可自由替换而不改 VM。
/// </summary>
public interface IConnectionConfigHost
{
    AppSettings Settings { get; }

    IReadOnlyList<NicInfo> LoadNics();

    NicInfo? ResolvePreferredNic(IReadOnlyList<NicInfo> nics);

    void SelectNic(NicInfo? nic);

    /// <summary>本机级「作为中继节点」开关落到连接管理（广播/注册）。</summary>
    /// <summary>落盘（端决定写到哪，VM 不直接碰文件系统）。</summary>
    void Save(AppSettings settings);

    void ApplyRelayNode(bool enabled);

    void ReleaseRelayEndpoint(string endpointId);

    Task TestEndpointAsync(ConnectionEndpoint endpoint, bool updateStatusBar);

    /// <summary>唤醒该行对应的电脑（本机广播 / 信令服务代发 / 中继节点转发）。</summary>
    Task WakeEndpointAsync(ConnectionEndpoint endpoint, bool updateStatusBar);

    void RefreshDiscovery();

    void RefreshDiscoveryProbeHosts();

    int ReadTcpPort();

    void ApplyPorts(int tcpPort, int udpPort, int browserPort);

    void SetStatus(string text);

    /// <summary>回到 UI 线程执行（去重移除行等）。</summary>
    void Post(Action action);
}
