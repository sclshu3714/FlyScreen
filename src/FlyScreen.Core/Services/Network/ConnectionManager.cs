using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using FlyScreen.Models;
using FlyScreen.Services.Network.Relay;
using FlyScreen.Services.Network.Topology;
using FlyScreen.Services.Network.Wol;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.Services.Network;

/// <summary>
/// 双向连接管理：本机监听 + 主动连出。任意方向可用即可收发；
/// 出入站都通则标记「双向已连接」，并做心跳保活与断线重连。
/// </summary>
public sealed class ConnectionManager : IAsyncDisposable
{
    private readonly AppSettings _settings;
    private readonly DiscoveryService _discovery = new();
    /// <summary>
    /// 键 = 对端 PeerId（<c>dev:{deviceId}</c>，旧端没有设备 Id 才退回机器名）。
    /// 同名同 IP 的两台机器各自一条链路，互不覆盖。
    /// </summary>
    private readonly ConcurrentDictionary<string, PeerLink> _links = new(StringComparer.OrdinalIgnoreCase);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _bindIp = "0.0.0.0";
    /// <summary>UDP/握手宣告用的具体 IPv4；「自动」监听时与 <see cref="_bindIp"/>（0.0.0.0）分离，避免出站误绑物理网卡。</summary>
    private string _announceIp = "0.0.0.0";
    private readonly ConcurrentDictionary<string, long> _layoutJoinUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> _keyMismatchNotice = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> _connectFailNotice = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>布局出站连续失败次数；达到 <see cref="MaxOutboundAttempts"/> 后暂停自动拨号，直至手动重试/刷新。</summary>
    private readonly ConcurrentDictionary<string, int> _outboundFailCount = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>进入「暂停自动拨号」的时刻（TickCount64）；用于冷却后自动解除，避免对端恢复后永久卡死。</summary>
    private readonly ConcurrentDictionary<string, long> _outboundPauseAt = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>设备管理直接投影等临时保活对端（不进布局/绑定）。</summary>
    private readonly ConcurrentDictionary<string, byte> _adHocPeers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _outboundBusy = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _bulkBusy = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _mediaBusy = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _audioBusy = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>维持循环对每个布局对端最近一次主动拨号的时刻（TickCount64），用于节流。</summary>
    private readonly ConcurrentDictionary<string, long> _maintainDialAt = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>发现表看到对端后解除「暂停自动拨号」的时刻，限制为每对端 60 秒一次。</summary>
    private readonly ConcurrentDictionary<string, long> _discoveryResumeAt = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>对端最近一次 ScreenLockState；缺省未知。</summary>
    private readonly ConcurrentDictionary<string, bool> _peerScreenLocked = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>对端最近一次 ActivityState（空闲秒数 + 接收时刻 TickCount64）。</summary>
    private readonly ConcurrentDictionary<string, (double IdleSeconds, long ReceivedTick)> _peerIdle =
        new(StringComparer.OrdinalIgnoreCase);
    private long _lastDialTick;

    /// <summary>布局内对端自动出站最多尝试次数；失败后需点卡片重试或「刷新连接」。</summary>
    public const int MaxOutboundAttempts = 3;

    /// <summary>维持循环对同一对端的首次主动拨号间隔（毫秒）。</summary>
    public const int MaintainDialIntervalMs = 6000;

    /// <summary>维持循环重拨的最大退避间隔（毫秒）。连续失败按 2 的幂退避到此上限。</summary>
    public const int MaintainDialMaxBackoffMs = 120_000;

    /// <summary>按连续失败次数计算重拨退避：6s → 12s → 24s → 48s → 96s → 120s 封顶。</summary>
    private static long BackoffForFailures(int failures)
    {
        if (failures <= 1) return MaintainDialIntervalMs;
        var shift = Math.Min(failures - 1, 5);
        return Math.Min((long)MaintainDialIntervalMs << shift, MaintainDialMaxBackoffMs);
    }

    public string LocalMachine => LocalPeerIdentity.MachineName;
    public DiscoveryService Discovery => _discovery;
    public string BindIp => _bindIp;
    /// <summary>UDP/握手宣告用的本机 IPv4（自动监听时为优选物理网卡，非 VPN）。</summary>
    public string LocalAnnounceIp => AdvertisedLocalIp;

    public event Action<string, bool, bool>? PeerLinkChanged;
    public event Action<string, NetMessage>? MessageReceived;
    /// <summary>对端中途更新了身份/Caps（如安装工具后 PeerInfo）。</summary>
    public event Action<string>? PeerInfoUpdated;
    /// <summary>连接配置服务行状态/设备列表变化（代注册成功或中继节点取消等）。</summary>
    public event Action? ConnectionEndpointsChanged;
    public event Action<string>? StatusMessage;
    /// <summary>入站握手密钥正确，且对端请求加入布局。返回 false 则拒绝连接。</summary>
    public Func<string, bool>? TryAcceptLayoutJoin;

    public RelaySessionHub RelayHub { get; } = new();
    public RelayNodeProxyHub RelayNodeProxy { get; } = new();

    private readonly ConcurrentDictionary<string, TaskCompletionSource<RelayNodeRegisterReplyPayload>>
        _relayNodeRegisterWaits = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<RelayNodeWakeReplyPayload>>
        _relayNodeWakeWaits = new(StringComparer.Ordinal);
    private int _viaNodeRetryBusy;

    public ConnectionManager(AppSettings settings)
    {
        _settings = settings;
        RelayHub.AttachSettings(settings);
        RelayHub.FilterDiscoveredDevices = FilterServiceDiscoveredDevices;
        _discovery.AttachSettings(settings);
        _discovery.PeerDialRequested += OnPeerDialRequested;
        _discovery.PeersUpdated += OnDiscoveryPeersUpdated;
        RelayNodeProxy.PeerDevicesChanged += OnRelayNodeProxiedDevicesChanged;

        // 中继拓扑上报数据源（网卡/广播域由发现服务提供，对端可达性由本机链路提供）
        NetworkTopologyCollector.LanEpochsProvider = CollectLocalLanEpochs;
        NetworkTopologyCollector.PeersProvider = BuildTopologyPeers;
        NetworkTopologyCollector.RolesProvider = BuildTopologyRoles;
    }

    /// <summary>物理/无线广播域世代（供中继拓扑上报）。</summary>
    private IReadOnlyList<string> CollectLocalLanEpochs()
    {
        try
        {
            _discovery.EnsureLocalLanEpochs();
            return _discovery.GetLocalPhysicalLanEpochIds();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>本机实测到的对端路径：仅报具备数据面证据且当前可达的布局对端。</summary>
    private IReadOnlyList<RelayPeerReachability> BuildTopologyPeers()
    {
        var list = new List<RelayPeerReachability>();
        try
        {
            var ctx = BuildPeerPathContext();
            var byName = _discovery.GetPeers()
                .Where(p => !string.IsNullOrWhiteSpace(p.MachineName))
                .GroupBy(p => p.MachineName.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var name in LayoutPeers())
            {
                var key = (name ?? "").Trim();
                if (key.Length == 0 || !IsPeerReachable(key)) continue;

                var physical = ctx.PhysicalLanPeers.Contains(key);
                var overlay = ctx.VirtualOverlayPeers.Contains(key);
                if (!physical && !overlay) continue;

                byName.TryGetValue(key, out var peer);
                list.Add(new RelayPeerReachability
                {
                    PeerName = key,
                    Path = physical ? "lan" : "overlay",
                    Host = FirstNonEmpty(peer?.ObservedIp, peer?.Ip),
                    RttMs = null,
                    State = "ok",
                    LastOkAt = DateTimeOffset.UtcNow
                });
            }
        }
        catch
        {
            // 拓扑上报失败不影响连接
        }

        return list;
    }

    private static string? FirstNonEmpty(string? first, string? second)
        => !string.IsNullOrWhiteSpace(first) ? first : (!string.IsNullOrWhiteSpace(second) ? second : null);

    /// <summary>
    /// 本机是否请求作为中继节点：以本机级开关为准；
    /// 兼容旧版逐行勾选（WPF 仍在用行内复选框）。
    /// </summary>
    private bool RelayNodeRequested
    {
        get
        {
            if (_settings.ActAsRelayNode) return true;
            var list = _settings.ConnectionEndpoints;
            return list != null && list.Any(e => e.ActAsRelayNode);
        }
    }

    /// <summary>本机是否作为某信令服务的中继节点（供管理页拓扑标识）。</summary>
    private RelayRolesInfo? BuildTopologyRoles()
    {
        try
        {
            var endpoints = _settings.ConnectionEndpoints;
            if (!RelayNodeRequested) return null;
            if (endpoints is null || endpoints.Count == 0) return null;
            var ep = endpoints.FirstOrDefault(e =>
                e.Kind == ConnectionEndpoint.KindRelay
                && e.State == ConnectionEndpoint.StateConnected);
            if (ep is null) return null;
            return new RelayRolesInfo
            {
                RelayNode = true,
                ServiceAddress = (ep.Address ?? "").Trim()
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>为本机视角构建设备路径快照（本地 / 组网 / 服务判定）。</summary>
    public PeerPathContext BuildPeerPathContext()
    {
        SignalingServerIdentity.SyncEndpoints(_settings.ConnectionEndpoints);
        _discovery.EnsureLocalLanEpochs();
        var heard = _discovery.GetLocallyHeardEpochs();
        var physical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var overlay = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var peer in _discovery.GetPeers())
        {
            var name = (peer.MachineName ?? "").Trim();
            if (name.Length == 0) continue;
            if (HasPhysicalLanControlLink(name)
                || PeerNetworkPaths.HasPhysicalLanEvidence(peer, heard))
                physical.Add(name);

            if (PeerNetworkPaths.HasVirtualOverlayEvidence(peer)
                || peer.Origin == DiscoveryOrigin.Virtual
                || peer.AlternateOrigin == DiscoveryOrigin.Virtual)
                overlay.Add(name);
        }

        foreach (var link in _links.Values)
        {
            if (HasPhysicalLanControlLink(link.PeerIdKey) || HasPhysicalLanControlLink(link.Name))
                physical.Add(link.Name);
            else if (HasOverlayControlLink(link.Name))
                overlay.Add(link.Name);
        }

        var relayDirect = CollectRelayDirectPeers(physical);
        var (livePeers, liveDeviceIds, liveLocal, liveLocals) = CollectLiveLinkAddresses();
        var (heardWired, heardWireless) = _discovery.GetHeardLocalMediumIpv4s();

        return new PeerPathContext
        {
            PhysicalLanPeers = physical,
            VirtualOverlayPeers = overlay,
            RelayDirectPeers = relayDirect,
            LocallyHeardEpochs = heard,
            LivePeerAddresses = livePeers,
            LivePeerDeviceIds = liveDeviceIds,
            LiveLocalAddress = liveLocal,
            LiveLocalAddresses = liveLocals,
            HeardLocalWired = heardWired,
            HeardLocalWireless = heardWireless
        };
    }

    /// <summary>控制面 socket 落在虚拟局域网（Tailscale / 蒲公英等）。跨网或经信令的连接不是虚拟通道。</summary>
    private bool HasOverlayControlLink(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return false;
        if (!TryGetLink(peerName, out var link) || !link.ControlAlive)
            return false;

        foreach (var session in LinkSessions(link))
        {
            if (session == null) continue;
            var ip = session.PeerIp;
            if (string.IsNullOrWhiteSpace(ip))
                continue;
            if (PeerNetworkPaths.IsOverlayIp(ip) || NicService.IsTailscaleCgNat(ip))
                return true;
        }

        return false;
    }

    /// <summary>TCP 本地端点在物理口，且对端落在同一介质网段：有线只认有线网，无线只认无线网。</summary>
    private static bool IsPhysicalLanSession(PeerSession session)
    {
        var localIp = NicService.NormalizeIpv4(session.LocalIp);
        var peerIp = NicService.NormalizeIpv4(session.PeerIp);
        if (PeerNetworkPaths.IsOverlayIp(peerIp) || NicService.IsOverlayLocalIpv4(localIp))
            return false;
        // 连到本机旁边的信令服务，不等于对端电脑就在这个局域网
        if (SignalingServerIdentity.IsServerHost(peerIp))
            return false;

        var medium = NicService.MediumOfLocalIp(localIp);
        if (medium != NicService.LocalMedium.None)
            return NicService.IsOnLocalMediumSubnet(peerIp, medium);

        // 可用口枚举漏掉真实局域网卡时，仍以这条 TCP 实际用到的本机地址和同网段对端为准
        return NicService.IsLanPathLocalIpv4(localIp)
               && NicService.IsOnLocalNicSubnet(localIp, peerIp);
    }

    /// <summary>
    /// 布局内中继节点宣告可达、且本机没有局域网直达的对端：记为「中继」通道。
    /// </summary>
    private HashSet<string> CollectRelayDirectPeers(HashSet<string> physical)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in LayoutPeers())
        {
            if (!IsPeerReachable(name)) continue;
            var info = GetPeerRemoteInfo(name);
            if (info is not { IsRelayNode: true, ReachablePeers: { Length: > 0 } reach })
                continue;
            foreach (var raw in reach)
            {
                var peer = (raw ?? "").Trim();
                if (peer.Length == 0) continue;
                if (string.Equals(peer, LocalMachine, StringComparison.OrdinalIgnoreCase)) continue;
                if (physical.Contains(peer)) continue;
                set.Add(peer);
            }
        }

        return set;
    }

    /// <summary>
    /// 已建立 TCP 链路的实测地址与对端设备 Id：设备管理列表用它，而不是对端自报的网卡 IP
    /// 或本机猜测的宣告网卡。物理局域网 socket 优先；中继节点地址/回环不算「对端真实地址」。
    /// </summary>
    private (Dictionary<string, string> Peers, Dictionary<string, string> DeviceIds, string Local,
        Dictionary<string, string> Locals)
        CollectLiveLinkAddresses()
    {
        var peers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var deviceIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var locals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var physicalLocal = "";
        var anyLocal = "";

        foreach (var link in _links.Values)
        {
            var name = link.Name.Trim();
            if (!link.ControlAlive || name.Length == 0) continue;

            PeerSession? best = null;
            foreach (var session in LinkSessions(link))
            {
                if (session is not { IsAlive: true, Authenticated: true }) continue;
                if (IsRelayStylePeerIp(session.PeerIp)
                    || IsRelayEndpointHost(session.PeerIp)
                    || SignalingServerIdentity.IsServerHost(session.PeerIp))
                    continue;
                if (IsPhysicalLanSession(session))
                {
                    best = session;
                    break;
                }

                best ??= session;
            }

            if (best is null) continue;
            // 身份键（dev:{id}）优先，同时保留名字键供旧调用方按名字读；
            // 同名两台各自写自己的身份键，名字键只留最先出现的那条。
            var peerKey = link.PeerIdKey;
            var peerIp = NicService.NormalizeIpv4(best.PeerIp);
            peers[peerKey] = peerIp;
            if (!peers.ContainsKey(name)) peers[name] = peerIp;

            var deviceId = (best.RemoteInfo?.DeviceId ?? "").Trim();
            if (deviceId.Length > 0)
            {
                deviceIds[peerKey] = deviceId;
                if (!deviceIds.ContainsKey(name)) deviceIds[name] = deviceId;
            }

            var local = NicService.NormalizeIpv4(best.LocalIp);
            if (local.Length == 0 || local == "0.0.0.0" || local.StartsWith("127.", StringComparison.Ordinal))
                continue;
            locals[peerKey] = local;
            if (!locals.ContainsKey(name)) locals[name] = local;
            if (anyLocal.Length == 0) anyLocal = local;
            if (physicalLocal.Length == 0
                && (NicService.IsPhysicalLocalIpv4(local)
                    || (NicService.IsLanPathLocalIpv4(local)
                        && NicService.IsOnLocalNicSubnet(local, NicService.NormalizeIpv4(best.PeerIp)))))
                physicalLocal = local;
        }

        return (peers, deviceIds, physicalLocal.Length > 0 ? physicalLocal : anyLocal, locals);
    }

    /// <summary>该 IP 是否就是某个中继/信令服务端点（中继转发场景下 socket 对端是节点，不是设备）。</summary>
    private bool IsRelayEndpointHost(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if (string.Equals(HostPart(ep.Address), ip, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string HostPart(string? address)
    {
        var text = (address ?? "").Trim();
        if (text.Length == 0 || text == "—") return "";
        var colon = text.LastIndexOf(':');
        return colon > 0 && text.IndexOf(':') == colon ? text[..colon] : text;
    }

    /// <summary>控制面 TCP 对端 socket 是否落在本机物理网卡（真实包路径）。</summary>
    public bool HasPhysicalLanControlLink(string peerName) => ObservedPeerLanIp(peerName) is not null;

    /// <summary>
    /// 与该设备之间链路实测到的物理局域网地址（任一方向的 socket 端点）。
    /// 这是不依赖设备自报网卡选择、也不需要 STUN 就能拿到的真实 IP。
    /// </summary>
    private string? ObservedPeerLanIp(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return null;
        if (!TryGetLink(peerName, out var link) || !link.ControlAlive)
            return null;

        foreach (var session in LinkSessions(link))
        {
            if (session == null) continue;
            if (IsPhysicalLanSession(session))
                return session.PeerIp.Trim();
        }

        return null;
    }

    /// <summary>
    /// 代注册时给服务端补一条「节点实测」候选：节点与该设备 TCP 连接的来源地址。
    /// 设备自报的网卡可能选错（虚拟网卡/多网卡），实测地址才是局域网内真正可达的那个。
    /// </summary>
    private List<RelayAddressCandidate>? WithProxyObservedCandidate(
        List<RelayAddressCandidate>? candidates, string peerName)
    {
        var observed = ObservedPeerLanIp(peerName);
        if (observed is null) return candidates;

        List<RelayAddressCandidate> list = candidates is null ? [] : [.. candidates];
        list.RemoveAll(c => string.Equals(HostPart(c.Address), observed, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, new RelayAddressCandidate
        {
            Kind = RelayAddressKinds.ProxyObserved,
            Address = observed,
            Priority = -1
        });
        return list;
    }

    /// <summary>本机与该对端控制面 TCP 实际使用的本地 IPv4。</summary>
    private string? LocalIpTowardPeer(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return null;
        if (!TryGetLink(peerName, out var link) || !link.ControlAlive)
            return null;

        string? any = null;
        foreach (var session in LinkSessions(link))
        {
            if (session is not { IsAlive: true, Authenticated: true }) continue;
            var local = (session.LocalIp ?? "").Trim();
            if (local.Length == 0 || local == "0.0.0.0" || local.StartsWith("127.", StringComparison.Ordinal))
                continue;
            if (IsPhysicalLanSession(session) && NicService.IsPhysicalLocalIpv4(local))
                return local;
            any ??= local;
        }

        return any;
    }

    private string? TryGetLinkPeerIp(string peerName)
    {
        if (!TryGetLink(peerName, out var link) || !link.ControlAlive)
            return null;
        foreach (var session in LinkSessions(link))
        {
            if (session is not { IsAlive: true }) continue;
            var ip = (session.PeerIp ?? "").Trim();
            if (ip.Length > 0) return ip;
        }

        return null;
    }

    private List<RelayDiscoveredDevice> FilterServiceDiscoveredDevices(
        IReadOnlyList<RelayDiscoveredDevice> devices)
    {
        // 设备管理按通道分行：同网设备若仍注册信令，服务快照要留着，才能同时显示本地与服务。
        return (devices ?? [])
            .Where(d => d != null && !string.IsNullOrWhiteSpace(d.Name))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>监听与维护循环是否已在运行（未 Stop）。</summary>
    public bool IsRunning => _cts != null && _listener != null;

    /// <summary>
    /// 偏好网卡当前 IP 与运行中宣告/绑定 IP 是否不一致（换 Wi‑Fi / DHCP 后常见）。
    /// 为 true 时应 <see cref="StartAsync"/> 重绑，不能只 Refresh/Reconnect。
    /// </summary>
    public bool NeedsListenRebind()
    {
        if (!IsListening) return true;
        var nic = NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp);
        if (nic == null || string.IsNullOrWhiteSpace(nic.IPv4)) return false;

        var wantAny = NicService.IsAutomatic(nic);
        var listeningAny = string.IsNullOrWhiteSpace(_bindIp) || _bindIp == "0.0.0.0";
        if (wantAny) return !listeningAny;
        if (listeningAny) return true;
        return !string.Equals(_bindIp, nic.IPv4, StringComparison.OrdinalIgnoreCase);
    }

    public async Task StartAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _outboundFailCount.Clear();
        _outboundPauseAt.Clear();
        _cts = new CancellationTokenSource();

        LocalPeerIdentity.SetMachineNameOverride(
            string.IsNullOrWhiteSpace(_settings.MachineNameOverride) ? null : _settings.MachineNameOverride);
        // 握手宣告设备 Id：机器名/IP 可能重复，跨端区分同名设备靠它
        try { LocalPeerIdentity.SetDeviceId(_settings.EnsureRelayDeviceId()); }
        catch { /* ignore */ }

        var nic = NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp);
        _bindIp = nic?.IPv4 ?? "0.0.0.0";
        if (nic != null)
        {
            _settings.PreferredLocalIp = nic.IPv4;
            _settings.PreferredNicId = nic.Id;
        }

        // Android 绑定单个 Wi‑Fi IP 时，宣告地址和真实出口经常不一致，入站会全部丢。监听所有接口。
        var listenAny = _bindIp == "0.0.0.0" || OperatingSystem.IsAndroid();
        var localEp = listenAny
            ? new IPEndPoint(IPAddress.Any, _settings.TcpPort)
            : new IPEndPoint(IPAddress.Parse(_bindIp), _settings.TcpPort);

        _listener = new TcpListener(localEp);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        try
        {
            _listener.Start();
        }
        catch (SocketException ex)
        {
            try { _listener.Stop(); } catch { /* ignore */ }
            _listener = null;
            // 端口被占时仍继续 UDP 发现，避免主程序“看起来没起来”、对端设备管理空白。
            try
            {
                AppLog.Error($"TCP {_settings.TcpPort} 监听失败（{ex.SocketErrorCode}）：{ex.Message}");
            }
            catch { /* ignore */ }
        }

        _discovery.AnnounceTcpPort = _settings.TcpPort;
        // TCP：自动时保持 _bindIp=0.0.0.0（出站不绑死 LAN，Tailscale 才能通）。
        // UDP 发现：宣告 IP 用物理网卡；bindAny 收包 + 全网卡（含 Tailscale）逐口广播，
        // 并对连接配置中的远程地址周期单播探测。
        _announceIp = _bindIp;
        var announceMask = nic?.SubnetMask;
        if (_announceIp == "0.0.0.0")
        {
            var announceNic = NicService.PickAnnounceNic();
            _announceIp = announceNic?.IPv4 ?? "0.0.0.0";
            announceMask = announceNic?.SubnetMask;
        }
        else if (string.IsNullOrWhiteSpace(announceMask) || announceMask == "0.0.0.0")
        {
            announceMask = NicService.FindByIpv4(_announceIp)?.SubnetMask ?? announceMask;
        }

        // 选中/沿用的地址若落在虚拟网卡（vEthernet、WSL、Hyper‑V、VPN 等）上，
        // 只把它留给 TCP 出站，UDP 宣告地址回退到物理网卡——否则对端拿到的是不可回连的 172.x。
        var announceNicInfo = NicService.ListIpv4Nics()
            .FirstOrDefault(n => string.Equals(n.IPv4, _announceIp, StringComparison.OrdinalIgnoreCase));
        if (announceNicInfo != null && !NicService.IsLanIdentityNic(announceNicInfo))
        {
            var fallbackNic = NicService.PickAnnounceNic();
            if (fallbackNic != null && fallbackNic.IPv4 != "0.0.0.0")
            {
                _announceIp = fallbackNic.IPv4;
                announceMask = fallbackNic.SubnetMask;
            }
        }

        try
        {
            var discoveryBindAny = OperatingSystem.IsAndroid()
                                   || listenAny
                                   || string.Equals(_announceIp, "0.0.0.0", StringComparison.Ordinal);
            _discovery.Start(_announceIp, _settings.UdpPort, announceMask, discoveryBindAny,
                announceAllUsable: true);
            RefreshDiscoveryProbeHosts();
        }
        catch (SocketException ex)
        {
            StatusMessage?.Invoke(
                $"UDP 发现端口 {_settings.UdpPort} 绑定失败（{ex.SocketErrorCode}）。" +
                "请退出同机其它玄鸟实例，或在网络设置中更换发现端口后点「应用」。");
        }

        var ct = _cts.Token;
        // 外层吞掉残留异常，避免 Task 未观察故障在调试器里刷成「崩溃」
        _ = Task.Run(async () =>
        {
            try { await AcceptLoopAsync(ct).ConfigureAwait(false); }
            catch { /* AcceptLoop 内已处理 */ }
        });
        _ = Task.Run(async () =>
        {
            try { await MaintainLoopAsync(ct).ConfigureAwait(false); }
            catch { /* MaintainLoop 内已处理 */ }
        });
        if (_listener != null)
        {
            StatusMessage?.Invoke(listenAny
                ? Helpers.Localization.Loc.T("Status.ListeningAll", _settings.TcpPort)
                : Helpers.Localization.Loc.T("Status.ListeningBound", _bindIp, _settings.TcpPort));
        }
        else
        {
            StatusMessage?.Invoke($"TCP {_settings.TcpPort} 监听失败，局域网发现仍继续");
        }

        RelayHub.AttachSettings(_settings);
        RelayHub.SetLocalAcceptDial(DialLocalListenerAsync);
        var relayCt = _cts.Token;
        _ = EnsureAllRelayEndpointsAsync(relayCt);
    }

    /// <summary>启动时直连注册；失败则等布局内中继节点通告后再代注册。</summary>
    private async Task EnsureAllRelayEndpointsAsync(CancellationToken ct)
    {
        try
        {
            await RelayHub.StartAllConfiguredAsync(_settings, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch { /* 启动期失败不阻断 */ }

        // 已勾选「作为中继节点」且注册成功：主动通告布局对端（握手可能早于注册完成）
        _settings.EnsureCollections();
        if (RelayNodeRequested && (_settings.ConnectionEndpoints ?? []).Any(e =>
                e.Kind == ConnectionEndpoint.KindRelay
                && e.State == ConnectionEndpoint.StateConnected
                && !string.IsNullOrWhiteSpace(e.Address)))
        {
            try { await BroadcastLocalPeerInfoAsync().ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        await RetryFailedRelayViaNodesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>服务类型连接配置：WebSocket hello 注册并拉取房间设备（⚡ 测试）。</summary>
    public async Task<RelayConnectResult> ConnectRelayEndpointAsync(ConnectionEndpoint ep, CancellationToken ct = default)
    {
        if (ep.Kind == ConnectionEndpoint.KindDisabled)
            return new RelayConnectResult(false, Helpers.Localization.Loc.T("Net.Status.Disabled"), null, []);

        _settings.EnsureCollections();
        using var linked = _cts != null
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token)
            : null;
        var token = linked?.Token ?? ct;
        var result = await RelayHub.EnsureAsync(ep, _settings, token).ConfigureAwait(false);
        if (!result.Ok)
        {
            var via = await TryRegisterViaRelayNodeAsync(ep, token).ConfigureAwait(false);
            if (via != null)
                result = via;
        }

        if (result.Ok && RelayNodeRequested)
            _ = BroadcastLocalPeerInfoAsync();

        try { _settings.Save(); } catch { /* ignore */ }
        return result;
    }

    /// <summary>放弃该连接配置上的信令注册。服务端随 WebSocket 断开把本机标为离线。</summary>
    public Task ReleaseRelayEndpointAsync(string endpointId)
        => RelayHub.ReleaseAsync(endpointId);

    /// <summary>勾选/取消「作为中继节点」后通告布局对端；取消时释放代注册并通知对端清状态。</summary>
    public void NotifyRelayNodeOptionChanged()
    {
        _settings.EnsureCollections();
        if (!RelayNodeRequested)
        {
            var targets = (_settings.ConnectionEndpoints ?? [])
                .Where(e => e.Kind == ConnectionEndpoint.KindRelay)
                .ToList();
            foreach (var ep in targets)
                _ = RevokeRelayNodeAsync(ep);
            _ = BroadcastLocalPeerInfoAsync();
        }
        else
        {
            _ = BroadcastLocalPeerInfoAsync();
        }
    }

    /// <summary>兼容旧调用：行内复选框勾选后由调用方写好 ep.ActAsRelayNode。</summary>
    public void NotifyRelayNodeOptionChanged(ConnectionEndpoint ep) => NotifyRelayNodeOptionChanged();

    private async Task RevokeRelayNodeAsync(ConnectionEndpoint ep)
    {
        var serviceAddress = (ep.Address ?? "").Trim();
        IReadOnlyList<(string PeerName, string ClientEndpointId)> revoked = [];
        try
        {
            revoked = string.IsNullOrWhiteSpace(serviceAddress)
                ? []
                : await RelayNodeProxy.ReleaseForServiceAsync(serviceAddress).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        var message = Helpers.Localization.Loc.T("Net.Status.RelayNodeCancelled");
        foreach (var (peerName, endpointId) in revoked)
        {
            var reply = new RelayNodeRegisterReplyPayload
            {
                EndpointId = endpointId,
                Ok = false,
                Message = message,
                Devices = []
            };
            try
            {
                await SendToAsync(peerName, MessageType.RelayNodeRegisterReply, MessageCodec.JsonBytes(reply))
                    .ConfigureAwait(false);
            }
            catch { /* ignore */ }
        }

        try { await BroadcastLocalPeerInfoAsync().ConfigureAwait(false); }
        catch { /* ignore */ }
    }

    private void RaiseConnectionEndpointsChanged()
    {
        try { ConnectionEndpointsChanged?.Invoke(); } catch { /* ignore */ }
    }

    private string AdvertisedLocalIp
        => _bindIp == "0.0.0.0" || string.IsNullOrWhiteSpace(_bindIp) ? _announceIp : _bindIp;

    public async Task StopAsync()
    {
        // 先取消 CTS 唤醒 AcceptTcpClientAsync(ct)，再 Stop 监听兜底；
        // 避免仅靠 listener.Stop() 触发 SocketException 在调试器里像未处理异常。
        var listener = _listener;
        _listener = null;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { listener?.Stop(); } catch { /* ignore */ }
        _discovery.Stop();
        RelayHub.StopAll();
        try { await RelayNodeProxy.ReleaseAllAsync().ConfigureAwait(false); }
        catch { /* ignore */ }

        await DropAllPeerLinksAsync().ConfigureAwait(false);
        _adHocPeers.Clear();

        _cts = null;
    }

    /// <summary>断开全部对端链路（保留发现/监听）。被踢出布局时使用。</summary>
    public async Task DropAllPeerLinksAsync()
    {
        foreach (var link in _links.Values.ToArray())
        {
            try { await link.DisposeAsync().ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        _links.Clear();
    }

    /// <summary>
    /// 按「PeerId 或显示名」取链路。<b>PeerId 精确命中</b>（同名多台只有它分得开）；
    /// 只给机器名时取控制面活着、最近活跃的那一条，保持旧行为。
    /// </summary>
    private bool TryGetLink(string? peerIdOrName, out PeerLink link)
    {
        var key = (peerIdOrName ?? "").Trim();
        if (key.Length > 0 && _links.TryGetValue(key, out var direct))
        {
            link = direct;
            return true;
        }

        PeerLink? best = null;
        if (key.Length > 0)
        {
            foreach (var candidate in _links.Values)
            {
                if (!string.Equals(candidate.Name, key, StringComparison.OrdinalIgnoreCase)) continue;
                if (best is null) { best = candidate; continue; }
                if (candidate.ControlAlive && !best.ControlAlive) best = candidate;
                else if (candidate.ControlAlive == best.ControlAlive && candidate.LastActivityUtc > best.LastActivityUtc)
                    best = candidate;
            }
        }

        link = best!;
        return best is not null;
    }

    /// <summary>
    /// 拨号前解析该对端已知的设备 Id：布局槽位绑定 → 发现表宣告 → 现有同名链路。
    /// 拿不到才返回空串（对端是旧版本、从未宣告设备 Id）。
    /// </summary>
    private string ResolveKnownDeviceId(string peerName)
    {
        var name = (peerName ?? "").Trim();
        if (name.Length == 0) return "";
        if (PeerId.IsDeviceKey(name)) return PeerId.DeviceIdOf(name);

        _settings.EnsureLocalMachineSlot();
        var index = _settings.FindSlotIndex(name);
        if (index >= 0)
        {
            var slotId = PeerId.DeviceIdOf(_settings.SlotPeerId(index));
            var localId = (_settings.RelayDeviceId ?? "").Trim();
            // 对端格若误绑本机 Id，绝不能按这个 Id 去建链，否则会先连到「自己」再合并
            if (slotId.Length > 0
                && (localId.Length == 0
                    || !string.Equals(slotId, localId, StringComparison.OrdinalIgnoreCase)))
                return slotId;
        }

        var peer = _discovery.GetPeers().FirstOrDefault(p =>
            string.Equals((p.MachineName ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
        var fromDiscovery = (peer?.DeviceId ?? "").Trim().ToLowerInvariant();
        if (fromDiscovery.Length > 0) return fromDiscovery;

        foreach (var candidate in _links.Values)
        {
            if (!string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            var id = candidate.DeviceId.ToLowerInvariant();
            if (id.Length > 0) return id;
        }

        return "";
    }

    /// <summary>
    /// 取/建某个对端的链路。有设备 Id 用 <c>dev:</c> 键；双方都没有设备 Id（旧端）时沿用同名旧链路，
    /// 不会把同一台机器因为不同发现路径拆成两条。
    /// </summary>
    private PeerLink GetOrAddLink(string name, string? deviceId)
    {
        var peerName = (name ?? "").Trim();
        // 调用方可能直接传身份键（布局/配置侧），链路里仍要留显示名
        if (PeerId.IsDeviceKey(peerName)) peerName = DisplayNameOf(peerName);
        var key = PeerId.For(deviceId, peerName);
        if (_links.TryGetValue(key, out var existing))
        {
            existing.Rename(peerName);
            return existing;
        }

        // 名字键找不到时，复用已升级成 dev: 的同名链路；设备键找不到时，复用尚未升级的同名链路。
        // 否则投影通道会登记到另一条 PeerLink 上，保活看不到正在收流的旧套接字，新连接就会把它顶掉。
        {
            var wantId = PeerId.IsDeviceKey(key) ? PeerId.DeviceIdOf(key) : "";
            PeerLink? only = null;
            var count = 0;
            foreach (var candidate in _links.Values)
            {
                if (!string.Equals(candidate.Name, peerName, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(candidate.Name, key, StringComparison.OrdinalIgnoreCase))
                    continue;
                var id = candidate.DeviceId;
                if (wantId.Length > 0 && id.Length > 0
                    && !string.Equals(id, wantId, StringComparison.OrdinalIgnoreCase))
                    continue;
                only = candidate;
                if (++count > 1) break;
            }

            if (count == 1 && only is not null)
            {
                only.Rename(peerName);
                return only;
            }
        }

        var link = _links.GetOrAdd(key, _ => new PeerLink(key, peerName));
        link.Rename(peerName);
        return link;
    }

    /// <summary>拿到设备 Id 后把「按名字登记」的链路升级为 <c>dev:</c> 键，避免同名两台共用一条。</summary>
    private void PromoteLink(PeerLink link)
    {
        var deviceId = link.DeviceId;
        if (deviceId.Length == 0) return;
        var target = PeerId.For(deviceId, link.Name);
        if (string.Equals(target, link.PeerIdKey, StringComparison.OrdinalIgnoreCase)) return;

        if (_links.TryGetValue(target, out var occupied) && !ReferenceEquals(occupied, link))
        {
            // 目标键已被同设备 Id 的链路占用：会话必须并过去（或关掉）。
            // 旧实现只把链路从字典摘掉、会话留在游离对象里继续收包，
            // 每 2ms 一轮「入站→出站→合并」就把内存和句柄一路推高。
            occupied.Rename(link.Name);
            occupied.UpdateRemoteInfo(link.RemoteInfo);
            if (_links.TryRemove(link.PeerIdKey, out var detached))
                _ = MergeSessionsAsync(detached, occupied);
            return;
        }

        if (_links.TryRemove(link.PeerIdKey, out _))
        {
            link.Rebind(target);
            _links[target] = link;
        }
    }

    /// <summary>
    /// 合并两条同一设备的链路登记：会话交给接管方，接管方已有同槽活会话就关掉来源那条。
    /// 绝不允许会话脱离链路表继续收包（那是内存与句柄泄漏的直接来源）。
    /// </summary>
    private async Task MergeSessionsAsync(PeerLink source, PeerLink target)
    {
        try
        {
            var sessions = await source.DetachSessionsAsync().ConfigureAwait(false);
            var moved = 0;
            for (var i = 0; i < sessions.Length; i++)
            {
                var session = sessions[i];
                if (session is null) continue;
                if (await target.AdoptAsync(i, session).ConfigureAwait(false))
                    moved++;
                else
                    await session.DisposeAsync().ConfigureAwait(false);
            }

            AppLog.Info($"链路已合并 {source.Name}：{source.PeerIdKey} → {target.PeerIdKey}，接管 {moved} 条会话");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"链路合并失败 {source.Name}：{ex.Message}");
        }
    }

    private bool RemoveLink(string? peerIdOrName)
    {
        if (!TryGetLink(peerIdOrName, out var link)) return false;
        return _links.TryRemove(link.PeerIdKey, out _);
    }

    /// <summary>链路表按显示名取（同名多条时给全部，供拓扑/清理按名字遍历）。</summary>
    private List<PeerLink> LinksNamed(string name)
    {
        var key = (name ?? "").Trim();
        if (key.Length == 0) return [];
        return _links.Values
            .Where(l => string.Equals(l.Name, key, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    /// 身份键对应的显示名：布局槽位 → 发现表 → 已建链路 → 原样返回。
    /// 布局与托盘里传 PeerId，卡片上仍要显示机器名。
    /// </summary>
    public string DisplayNameOf(string? peerIdOrName)
    {
        var key = (peerIdOrName ?? "").Trim();
        if (key.Length == 0) return "";
        if (!PeerId.IsDeviceKey(key))
        {
            if (TryGetLink(key, out var named)) return named.Name;
            return key;
        }

        var deviceId = PeerId.DeviceIdOf(key);
        _settings.EnsureLocalMachineSlot();
        var index = _settings.FindSlotIndex(key);
        if (index >= 0)
        {
            var slotName = (_settings.MachineSlots[index] ?? "").Trim();
            // 脏数据可能把身份键写进了显示名：不能把 dev:{id} 再当机器名返回
            if (slotName.Length > 0 && !PeerId.IsDeviceKey(slotName)) return slotName;
        }

        var peer = _discovery.GetPeers().FirstOrDefault(p =>
            string.Equals((p.DeviceId ?? "").Trim(), deviceId, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(peer?.MachineName)) return peer!.MachineName.Trim();

        if (TryGetLink(key, out var link)
            && !string.IsNullOrWhiteSpace(link.Name)
            && !PeerId.IsDeviceKey(link.Name))
            return link.Name;
        return key;
    }

    /// <summary>
    /// 机器名与 <c>dev:{id}</c> 是否同一对端。穿边控制态必须用这个比，不能只做字符串相等。
    /// </summary>
    public bool SamePeerIdentity(string? a, string? b)
        => PeerIdentity.SameResolved(
            a, b,
            ResolveDeviceIdForIdentity(a),
            ResolveDeviceIdForIdentity(b),
            DisplayNameOf(a),
            DisplayNameOf(b));

    /// <summary>把机器名或身份键解析成设备 Id；解析不到返回空串。</summary>
    public string ResolveDeviceIdForIdentity(string? peerIdOrName)
    {
        var key = (peerIdOrName ?? "").Trim();
        if (key.Length == 0) return "";

        if (LocalPeerIdentity.MatchesLocal(key))
            return (LocalPeerIdentity.DeviceId ?? "").Trim().ToLowerInvariant();

        if (PeerId.IsDeviceKey(key))
            return PeerId.DeviceIdOf(key);

        if (TryGetLink(key, out var link))
        {
            var fromHs = (link.RemoteInfo?.DeviceId ?? "").Trim().ToLowerInvariant();
            if (fromHs.Length > 0) return fromHs;
        }

        foreach (var kv in _links)
        {
            if (!string.Equals(kv.Value.Name, key, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                continue;
            if (PeerId.IsDeviceKey(kv.Key))
                return PeerId.DeviceIdOf(kv.Key);
            var id = (kv.Value.RemoteInfo?.DeviceId ?? "").Trim().ToLowerInvariant();
            if (id.Length > 0) return id;
        }

        _settings.EnsureLocalMachineSlot();
        var slot = _settings.FindSlotIndex(key);
        if (slot >= 0)
        {
            var peerId = _settings.SlotPeerId(slot);
            if (PeerId.IsDeviceKey(peerId))
                return PeerId.DeviceIdOf(peerId);
        }

        var disc = _discovery.GetPeers().FirstOrDefault(p =>
            string.Equals((p.MachineName ?? "").Trim(), key, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(disc?.DeviceId))
            return disc!.DeviceId!.Trim().ToLowerInvariant();

        return "";
    }

    /// <summary>电脑布局槽位中的对端（不含远程绑定 / 临时会话）。标题栏投影只用这些。</summary>
    public IEnumerable<string> LayoutPeers()
    {
        _settings.EnsureLocalMachineSlot();
        return (_settings.MachineSlots ?? [])
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Where(m => !string.Equals(m, LocalMachine, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 布局里每个对端格的身份键（不含本机格）。同名两台在这里是两个不同的 PeerId，
    /// 连接状态、穿边目标、投影都按它定位，不能退回机器名。
    /// </summary>
    public IReadOnlyList<string> LayoutPeerIds()
    {
        _settings.EnsureLocalMachineSlot();
        var list = new List<string>();
        var slots = _settings.MachineSlots ?? [];
        for (var i = 0; i < slots.Count; i++)
        {
            var name = (slots[i] ?? "").Trim();
            if (name.Length == 0) continue;
            if (string.Equals(name, LocalMachine, StringComparison.OrdinalIgnoreCase)) continue;
            var id = _settings.SlotPeerId(i);
            if (id.Length == 0) continue;
            if (!list.Contains(id, StringComparer.OrdinalIgnoreCase)) list.Add(id);
        }

        return list;
    }

    /// <summary>是否已在电脑布局槽位中（不含本机）。名字与 PeerId 都认。</summary>
    public bool IsLayoutPeer(string? peerName)
    {
        var key = (peerName ?? "").Trim();
        if (key.Length == 0) return false;
        _settings.EnsureLocalMachineSlot();
        var index = _settings.FindSlotIndex(key);
        if (index >= 0)
        {
            var slotName = (_settings.MachineSlots[index] ?? "").Trim();
            return !string.Equals(slotName, LocalMachine, StringComparison.OrdinalIgnoreCase);
        }

        return LayoutPeers().Any(n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<PeerConnectionStatus> GetLayoutPeerStatuses()
        => LayoutPeers().Select(GetPeerStatus).ToList();

    public IEnumerable<string> ConfiguredPeers()
    {
        _settings.EnsureLocalMachineSlot();
        // 布局槽位 + 远程绑定 + 临时投影保活对端
        var names = LayoutPeers().ToList();

        foreach (var b in _settings.RemoteBindings ?? [])
        {
            if (string.IsNullOrWhiteSpace(b.BoundLocalDeviceId) || string.IsNullOrWhiteSpace(b.RemoteName))
                continue;
            var n = b.RemoteName.Trim();
            if (string.Equals(n, LocalMachine, StringComparison.OrdinalIgnoreCase))
                continue;
            names.Add(n);
        }

        foreach (var n in _adHocPeers.Keys)
        {
            if (string.Equals(n, LocalMachine, StringComparison.OrdinalIgnoreCase))
                continue;
            names.Add(n);
        }

        return names.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 查找可为 <paramref name="peerName"/>（信令/代注册设备）代发控制面请求的布局中继节点。
    /// 本机经该节点代注册、或节点服务行设备列表含该对端时命中。
    /// </summary>
    public string? FindRelayNodeForServicePeer(string peerName)
    {
        var key = (peerName ?? "").Trim();
        if (key.Length == 0) return null;

        _settings.EnsureCollections();
        var endpoints = (_settings.ConnectionEndpoints ?? [])
            .Where(e => e.Kind == ConnectionEndpoint.KindRelay
                        && !string.IsNullOrWhiteSpace(e.Address)
                        && e.DiscoveredDevices?.Any(d =>
                            string.Equals((d.Name ?? "").Trim(), key, StringComparison.OrdinalIgnoreCase)) == true)
            .ToList();
        if (endpoints.Count == 0) return null;

        foreach (var ep in endpoints)
        {
            foreach (var name in LayoutPeers())
            {
                if (!IsPeerReachable(name)) continue;
                var info = GetPeerRemoteInfo(name);
                if (info is not { IsRelayNode: true }) continue;
                if (!RelayNodeProxyHub.SameServiceAddress(info.RelayServiceAddress, ep.Address))
                    continue;
                return name;
            }
        }

        // 未在设备列表命中时：任意已连通、宣告为同服务中继节点的布局对端
        foreach (var ep in endpoints)
        {
            foreach (var name in LayoutPeers())
            {
                if (!IsPeerReachable(name)) continue;
                var info = GetPeerRemoteInfo(name);
                if (info is not { IsRelayNode: true }) continue;
                if (RelayNodeProxyHub.SameServiceAddress(info.RelayServiceAddress, ep.Address))
                    return name;
            }
        }

        return null;
    }

    /// <summary>设备管理直接投影：把对端纳入保活并尝试建连（不写布局/绑定）。</summary>
    public async Task EnsureAdHocPeerAsync(string peerName, CancellationToken ct = default)
    {
        var name = (peerName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)
            || string.Equals(name, LocalMachine, StringComparison.OrdinalIgnoreCase))
            return;

        _adHocPeers[name] = 0;
        if (!IsRunning)
            await StartAsync().ConfigureAwait(false);
        var token = ct;
        if (_cts != null)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            token = linked.Token;
            await EnsureOutboundAsync(name, token).ConfigureAwait(false);
            await EnsureOutboundBulkAsync(name, token).ConfigureAwait(false);
            await EnsureOutboundMediaAsync(name, token).ConfigureAwait(false);
            await EnsureOutboundAudioAsync(name, token).ConfigureAwait(false);
            return;
        }

        await EnsureOutboundAsync(name, token).ConfigureAwait(false);
        await EnsureOutboundBulkAsync(name, token).ConfigureAwait(false);
        await EnsureOutboundMediaAsync(name, token).ConfigureAwait(false);
        await EnsureOutboundAudioAsync(name, token).ConfigureAwait(false);
    }

    public void RemoveAdHocPeer(string? peerName)
    {
        var name = (peerName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        _adHocPeers.TryRemove(name, out _);
    }

    /// <summary>
    /// 结束临时投影保活：移出 AdHoc；若对端不在布局/远程绑定中则断开链路，
    /// 避免 MaintainLoop 经信令/中继再次拨回。
    /// </summary>
    public async Task ReleaseAdHocPeerAsync(string? peerName)
    {
        var name = (peerName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        _adHocPeers.TryRemove(name, out _);
        if (IsPersistentlyConfiguredPeer(name)) return;
        await DropPeerAsync(name).ConfigureAwait(false);
    }

    /// <summary>
    /// 拆除所有非布局/非绑定对端（含残留 AdHoc），用于投影会话全部结束后清场。
    /// </summary>
    public async Task DropNonPersistentPeersAsync()
    {
        foreach (var n in _adHocPeers.Keys.ToArray())
            _adHocPeers.TryRemove(n, out _);

        foreach (var link in _links.Values.ToArray())
        {
            var key = link.PeerIdKey;
            if (IsPersistentlyConfiguredPeer(key)) continue;
            await DropPeerAsync(key).ConfigureAwait(false);
        }
    }

    /// <summary>布局槽位或远程绑定中的对端（不含 AdHoc）。</summary>
    public bool IsPersistentlyConfiguredPeer(string? peerName)
    {
        var name = (peerName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)
            || string.Equals(name, LocalMachine, StringComparison.OrdinalIgnoreCase))
            return false;

        _settings.EnsureLocalMachineSlot();
        // 槽位身份优先（同名两台各占一格，按名字会把另一台也当布局对端）
        if (_settings.FindSlotIndex(name) >= 0)
            return true;

        if ((_settings.MachineSlots ?? [])
            .Any(m => string.Equals((m ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)))
            return true;

        foreach (var b in _settings.RemoteBindings ?? [])
        {
            if (string.IsNullOrWhiteSpace(b.BoundLocalDeviceId) || string.IsNullOrWhiteSpace(b.RemoteName))
                continue;
            if (string.Equals(b.RemoteName.Trim(), name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public bool IsAdHocPeer(string? peerName)
    {
        var name = (peerName ?? "").Trim();
        return !string.IsNullOrWhiteSpace(name) && _adHocPeers.ContainsKey(name);
    }

    /// <summary>
    /// 远程/中转来源不可进电脑布局，也不可作主窗「投影」目标（那些走设备管理投影）。
    /// </summary>
    public bool IsLayoutIneligiblePeer(string? peerName)
    {
        var name = (peerName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)) return true;
        if (string.Equals(name, LocalMachine, StringComparison.OrdinalIgnoreCase))
            return false;

        // 已在设备管理里绑定的远程/中转名：主窗投影不得选用
        foreach (var b in _settings.RemoteBindings ?? [])
        {
            if (!string.IsNullOrWhiteSpace(b.RemoteName)
                && string.Equals(b.RemoteName.Trim(), name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        var ctx = BuildPeerPathContext();
        foreach (var p in _discovery.GetPeers())
        {
            if (!string.Equals(p.MachineName, name, StringComparison.OrdinalIgnoreCase))
                continue;
            // 只要本机真实看到局域网通道，就可以进布局（即使同时还有远程/信令）
            if (ctx.PhysicalLanPeers.Contains(name)
                || PeerNetworkPaths.HasPhysicalLanEvidence(p, ctx.LocallyHeardEpochs)
                || p.HasRecentPhysicalArrival
                || PeerNetworkPaths.IsDirectPhysicalLanHost(p.ObservedIp)
                || PeerNetworkPaths.IsDirectPhysicalLanHost(p.Ip))
                return false;
            if (p.Origin is DiscoveryOrigin.Remote or DiscoveryOrigin.Virtual
                or DiscoveryOrigin.Service or DiscoveryOrigin.RelayNode)
                return true;
            if (MatchesRemoteConfiguredEndpoint(name, p.Ip, p.ObservedIp))
                return true;
        }

        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRemote && ep.Kind != ConnectionEndpoint.KindRelay)
                continue;
            if (!string.IsNullOrWhiteSpace(ep.VerifiedPeerName)
                && string.Equals(ep.VerifiedPeerName, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private bool MatchesRemoteConfiguredEndpoint(string name, string? ip, string? observedIp)
    {
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRemote)
                continue;
            if (!string.IsNullOrWhiteSpace(ep.VerifiedPeerName)
                && string.Equals(ep.VerifiedPeerName, name, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(ip)
                && !string.IsNullOrWhiteSpace(ep.Address)
                && ep.Address.Contains(ip, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(observedIp)
                && !string.IsNullOrWhiteSpace(ep.Address)
                && ep.Address.Contains(observedIp, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public bool IsPeerReachable(string name)
        => TryGetLink(name, out var link) && link.ControlAlive;

    /// <summary>本机与对端 Caps 交集；对端未宣告（旧端）时等同本机 Caps。</summary>
    public string[] GetEffectiveCaps(string peerName)
    {
        if (!TryGetLink(peerName, out var link))
            return LocalPeerIdentity.Caps;
        return LocalPeerIdentity.IntersectCaps(link.RemoteInfo.Caps);
    }

    public bool PeerSupports(string peerName, string cap)
        => GetEffectiveCaps(peerName)
            .Contains(cap, StringComparer.OrdinalIgnoreCase);

    /// <summary>对端握手宣告的能力（不要用 Intersect：本机缺某能力时会把对端能力误判为无）。</summary>
    public bool PeerAdvertises(string peerName, string cap)
    {
        var info = GetPeerRemoteInfo(peerName);
        if (info?.Caps is not { Length: > 0 } caps) return false;
        return caps.Contains(cap, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>当前控制面仍存活的对端显示名（同名只留一条，供 UI 列表用）。</summary>
    public IReadOnlyList<string> ListLivePeerNames()
    {
        var list = new List<string>();
        foreach (var link in _links.Values)
        {
            if (!link.ControlAlive) continue;
            var name = link.Name.Trim();
            if (name.Length == 0) continue;
            if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name);
        }

        return list;
    }

    /// <summary>当前控制面仍存活的对端身份键（同名两台各一条）。</summary>
    public IReadOnlyList<string> ListLivePeerIds()
    {
        var list = new List<string>();
        foreach (var link in _links.Values)
        {
            if (!link.ControlAlive) continue;
            if (link.PeerIdKey.Length == 0) continue;
            list.Add(link.PeerIdKey);
        }

        return list;
    }

    /// <summary>
    /// 直接传输目标：设备管理全量清单中除去本机的所有设备（含局域网 / 远程配置 / 信令服务 / 中继节点发现）。
    /// 不要求当前已建连；发起传输前请 <see cref="EnsureAdHocPeerAsync"/>。
    /// </summary>
    public IReadOnlyList<DirectTransferPeerInfo> ListDirectTransferPeers()
    {
        _settings.EnsureCollections();
        _settings.EnsureLocalMachineSlot();
        var local = LocalMachine;
        var slots = new List<MachineSlot>();
        var names = _settings.MachineSlots ?? [];
        for (var i = 0; i < names.Count; i++)
        {
            var n = (names[i] ?? "").Trim();
            if (n.Length == 0) continue;
            slots.Add(new MachineSlot
            {
                Index = i,
                Name = n,
                DeviceId = _settings.SlotPeerId(i),
                Enabled = true,
                IsLocal = string.Equals(n, local, StringComparison.OrdinalIgnoreCase)
            });
        }

        var items = DeviceInventoryBuilder.Build(
            Discovery.GetPeers(),
            slots,
            _settings.ConnectionEndpoints,
            _settings.RemoteBindings,
            local,
            projectingPeerNames: null,
            LocalAnnounceIp,
            BuildPeerPathContext());

        var byName = new Dictionary<string, DirectTransferPeerInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item.IsLocalMachine) continue;
            var name = (item.Name ?? "").Trim();
            if (name.Length == 0) continue;
            if (string.Equals(name, local, StringComparison.OrdinalIgnoreCase)) continue;

            var reachable = IsPeerReachable(name);
            var next = new DirectTransferPeerInfo(name, item.IsOnline || reachable, item.KindLabel, reachable);
            if (!byName.TryGetValue(name, out var existing)
                || (next.Reachable && !existing.Reachable)
                || (next.Online && !existing.Online))
                byName[name] = next;
        }

        foreach (var name in ListLivePeerNames())
        {
            var n = (name ?? "").Trim();
            if (n.Length == 0) continue;
            if (string.Equals(n, local, StringComparison.OrdinalIgnoreCase)) continue;
            if (byName.ContainsKey(n)) continue;
            byName[n] = new DirectTransferPeerInfo(n, true, "已连接", true);
        }

        return byName.Values
            .OrderByDescending(p => p.Reachable)
            .ThenByDescending(p => p.Online)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>为直传等临时会话建连（局域网 / 信令 / 中继节点路径），最多等待 <paramref name="timeoutMs"/>。</summary>
    public async Task<bool> EnsurePeerReachableAsync(
        string peerName,
        int timeoutMs = 12000,
        CancellationToken ct = default)
    {
        var name = (peerName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)
            || string.Equals(name, LocalMachine, StringComparison.OrdinalIgnoreCase))
            return false;

        if (IsPeerReachable(name))
        {
            await EnsureOutboundBulkAsync(name, ct).ConfigureAwait(false);
            await EnsureOutboundMediaAsync(name, ct).ConfigureAwait(false);
            await EnsureOutboundAudioAsync(name, ct).ConfigureAwait(false);
            return true;
        }

        await EnsureAdHocPeerAsync(name, ct).ConfigureAwait(false);
        var deadline = Environment.TickCount64 + Math.Max(500, timeoutMs);
        while (Environment.TickCount64 < deadline)
        {
            if (ct.IsCancellationRequested) return false;
            if (IsPeerReachable(name))
            {
                await EnsureOutboundBulkAsync(name, ct).ConfigureAwait(false);
                await EnsureOutboundMediaAsync(name, ct).ConfigureAwait(false);
                await EnsureOutboundAudioAsync(name, ct).ConfigureAwait(false);
                return true;
            }

            try { await Task.Delay(120, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return false; }
        }

        return IsPeerReachable(name);
    }

    /// <summary>
    /// 本机当前可直连投影的对端（写入握手 / PeerInfo 的 ReachablePeers）。
    /// 不含本机；须控制面可达且 <see cref="ScreenExtendTargets.IsEligiblePeer"/>。
    /// </summary>
    public string[] GetLocalReachableProjectionPeers()
    {
        var self = LocalMachine;
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ListLivePeerNames())
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (string.Equals(name, self, StringComparison.OrdinalIgnoreCase)) continue;
            if (!IsPeerReachable(name)) continue;
            if (!ScreenExtendTargets.IsEligiblePeer(this, name)) continue;
            set.Add(name.Trim());
        }

        return set.ToArray();
    }

    private HandshakePayload AttachReachablePeers(HandshakePayload payload)
    {
        try { payload.ReachablePeers = GetLocalReachableProjectionPeers(); }
        catch { payload.ReachablePeers ??= []; }
        AttachRelayNodeAds(payload);
        return payload;
    }

    private void AttachRelayNodeAds(HandshakePayload payload)
    {
        try
        {
            _settings.EnsureCollections();
            var epochs = _discovery.GetLocalPhysicalLanEpochIds();
            if (epochs.Count > 0)
                payload.LanEpochIds = epochs;

            var ep = RelayNodeRequested ? (_settings.ConnectionEndpoints ?? [])
                .Where(e => e.State == ConnectionEndpoint.StateConnected
                            && e.Kind == ConnectionEndpoint.KindRelay
                            && !string.IsNullOrWhiteSpace(e.Address))
                .OrderBy(e => e.LastRttMs ?? int.MaxValue)
                .FirstOrDefault() : null;
            if (ep == null)
            {
                payload.IsRelayNode = false;
                payload.RelayServiceAddress = null;
                return;
            }

            payload.IsRelayNode = true;
            payload.RelayServiceAddress = ep.Address.Trim();
        }
        catch
        {
            payload.IsRelayNode = false;
            payload.RelayServiceAddress = null;
        }
    }

    /// <summary>连通变化后广播邻居表（供对端过滤投影 Sink）。</summary>
    public void ScheduleReachablePeersBroadcast()
    {
        _ = BroadcastLocalPeerInfoAsync();
        // 连通/网卡变化时让中继侧拓扑立即补一帧（角色与可达性都可能变了）
        try { RelayHub.RequestTopologyFlush(); } catch { /* ignore */ }
    }

    /// <summary>边缘切换要求对端可达且双方均具备 EdgeMouse。</summary>
    public bool IsPeerEdgeMouseCapable(string peerName)
        => IsPeerReachable(peerName) && PeerSupports(peerName, PeerCaps.EdgeMouse);

    /// <summary>
    /// 对端是手机/平板（触摸设备）：没有鼠标光标，也没有「边缘回流」的概念，
    /// 穿边进入后只能靠人眼猜测虚拟光标位置才能推出边，故穿边进出要单独对待。
    /// </summary>
    public bool IsMobilePeer(string peerName)
    {
        var dc = GetPeerRemoteInfo(peerName)?.DeviceClass;
        return string.Equals(dc, PeerDeviceClass.Phone, StringComparison.OrdinalIgnoreCase)
               || string.Equals(dc, PeerDeviceClass.Tablet, StringComparison.OrdinalIgnoreCase);
    }

    public PeerRemoteInfo? GetPeerRemoteInfo(string peerName)
        => TryGetLink(peerName, out var link) ? link.RemoteInfo : null;

    public bool IsBulkAlive(string peerName)
        => TryGetLink(peerName, out var link) && link.BulkAlive;

    public bool IsMediaAlive(string peerName)
        => TryGetLink(peerName, out var link) && link.MediaAlive;

    public bool PeerSupportsFileResume(string peerName)
    {
        var info = GetPeerRemoteInfo(peerName);
        return info is { Caps.Length: > 0 }
               && info.Caps.Contains(PeerCaps.FileResume, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>文件正文当前能否发出：有大块通道，或旧端只能走控制面。</summary>
    public bool IsFileChannelAlive(string peerName)
    {
        if (!TryGetLink(peerName, out var link)) return false;
        if (link.BulkAlive) return true;
        return link.ControlAlive && !RemoteAdvertisesBulk(link.RemoteInfo);
    }

    private static PeerSession?[] LinkSessions(PeerLink link)
        => [link.Inbound, link.Outbound, link.InboundBulk, link.OutboundBulk, link.InboundMedia, link.OutboundMedia,
            link.InboundAudio, link.OutboundAudio];

    /// <summary>对端是否锁屏；null 表示尚未收到 ScreenLockState。</summary>
    public bool? GetPeerScreenLocked(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return null;
        return _peerScreenLocked.TryGetValue(peerName.Trim(), out var locked) ? locked : null;
    }

    public void SetPeerScreenLocked(string peerName, bool locked)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return;
        _peerScreenLocked[peerName.Trim()] = locked;
    }

    /// <summary>对端最近一次使用状态；<c>null</c> 表示从未收到（旧端 / 未采样）。过期由调用方判定。</summary>
    public PeerIdleSample? GetPeerIdle(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return null;
        if (!_peerIdle.TryGetValue(peerName.Trim(), out var sample)) return null;

        var ageMs = Environment.TickCount64 - sample.ReceivedTick;
        if (ageMs < 0) ageMs = 0;
        return new PeerIdleSample(TimeSpan.FromSeconds(sample.IdleSeconds), TimeSpan.FromMilliseconds(ageMs));
    }

    /// <summary>查询对端出入站连接状态（诊断用）。<paramref name="name"/> 可传 PeerId 或显示名。</summary>
    public PeerConnectionStatus GetPeerStatus(string name)
    {
        var outbound = false;
        var inbound = false;
        var display = (name ?? "").Trim();
        var peerId = display;
        var ip = "";
        if (TryGetLink(name, out var link))
        {
            outbound = link.Outbound is { IsAlive: true };
            inbound = link.Inbound is { IsAlive: true };
            peerId = link.PeerIdKey;
            display = link.Name;
            // 已建连的实测地址优先：同名多台各自只认自己那条链路，发现表按名字取会串到第一台
            // 经信令中继转发的链路，socket 对端是中继节点而不是设备本身，不能当设备地址展示
            ip = IsRelayEndpointHost(link.RemoteIp) ? "" : link.RemoteIp;
        }

        if (ip.Length == 0) ip = _discovery.FindIp(display);
        return new PeerConnectionStatus(display, outbound, inbound, ip, peerId);
    }

    public IReadOnlyList<PeerConnectionStatus> GetConfiguredPeerStatuses()
        => ConfiguredPeers().Select(GetPeerStatus).ToList();

    public bool IsListening => _listener != null;

    public async Task<bool> SendToAsync(string peerName, MessageType type, byte[]? payload = null)
    {
        if (!TryGetLink(peerName, out var link))
            return false;

        // 投影画面走媒体通道，声音走声音通道；文件正文只走大块通道。
        // 对端已宣告对应能力时，不回退到控制通道。旧端未宣告 AudioChannel 时，声音仍走媒体通道。
        try
        {
            if (AudioMessageTypes.IsAudio(type))
            {
                if (RemoteAdvertisesAudio(link.RemoteInfo))
                {
                    if (!link.AudioAlive)
                    {
                        var audioCt = _cts?.Token ?? CancellationToken.None;
                        await EnsureOutboundAudioAsync(peerName, audioCt).ConfigureAwait(false);
                    }

                    if (!link.AudioAlive)
                        return false;

                    await link.SendAudioAsync(type, payload).ConfigureAwait(false);
                    return true;
                }

                if (link.MediaAlive)
                {
                    await link.SendMediaAsync(type, payload).ConfigureAwait(false);
                    return true;
                }

                if (RemoteAdvertisesMedia(link.RemoteInfo))
                    return false;
                if (link.BulkAlive)
                {
                    await link.SendBulkAsync(type, payload).ConfigureAwait(false);
                    return true;
                }

                return false;
            }

            if (MediaMessageTypes.IsMedia(type))
            {
                if (link.MediaAlive)
                {
                    await link.SendMediaAsync(type, payload).ConfigureAwait(false);
                    return true;
                }

                if (RemoteAdvertisesMedia(link.RemoteInfo))
                    return false;
                if (link.BulkAlive)
                {
                    await link.SendBulkAsync(type, payload).ConfigureAwait(false);
                    return true;
                }

                if (RemoteAdvertisesBulk(link.RemoteInfo) || !link.ControlAlive)
                    return false;
                await link.SendAsync(type, payload).ConfigureAwait(false);
                return true;
            }

            var useBulk = PreferBulkChannel(link, type);
            if (useBulk)
            {
                await link.SendBulkAsync(type, payload).ConfigureAwait(false);
                return true;
            }

            if (BulkMessageTypes.IsBulk(type) && RemoteAdvertisesBulk(link.RemoteInfo))
                return false;
            if (!link.ControlAlive)
                return false;
            await link.SendAsync(type, payload).ConfigureAwait(false);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>投影帧：队列里只留最新一张，避免停投影的信令被一长串旧画面挡住。</summary>
    public bool SendLatest(string peerName, MessageType type, byte[]? payload = null)
    {
        if (!TryGetLink(peerName, out var link))
            return false;

        try
        {
            if (MediaMessageTypes.IsMedia(type) && link.MediaAlive)
                return link.SendLatestMedia(type, payload);

            if (MediaMessageTypes.IsMedia(type) && RemoteAdvertisesMedia(link.RemoteInfo))
                return false;

            var useBulk = PreferBulkChannel(link, type) || (MediaMessageTypes.IsMedia(type) && link.BulkAlive);
            if (useBulk)
                link.SendLatestBulk(type, payload);
            else if (link.ControlAlive && !RemoteAdvertisesBulk(link.RemoteInfo))
                link.SendLatest(type, payload);
            else
                return false;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>控制面不可用时，把同一条信令写到 bulk，接收端两条连接都会分发。</summary>
    public async Task<bool> SendOnBulkAsync(string peerName, MessageType type, byte[]? payload = null)
    {
        if (!TryGetLink(peerName, out var link) || !link.BulkAlive)
            return false;

        try
        {
            await link.SendBulkAsync(type, payload).ConfigureAwait(false);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// 大帧是否走 bulk。仅有出站 bulk、无入站 bulk 时，远程投影大帧常「发得出收不到」，
    /// 此时若有控制面（尤其对端连入的入站控制）则回退控制面回写。
    /// </summary>
    private static bool PreferBulkChannel(PeerLink link, MessageType type)
    {
        if (!BulkMessageTypes.IsBulk(type) && !MediaMessageTypes.IsMedia(type))
            return false;
        return link.BulkAlive;
    }

    private static bool RemoteAdvertisesMedia(PeerRemoteInfo info)
        => info.Caps.Length > 0
           && info.Caps.Contains(PeerCaps.MediaChannel, StringComparer.OrdinalIgnoreCase);

    private static bool RemoteAdvertisesAudio(PeerRemoteInfo info)
        => info.Caps.Length > 0
           && info.Caps.Contains(PeerCaps.AudioChannel, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 对端已宣告独立通道且该通道已接通时，丢掉走错轨的画面/声音。
    /// 声音通道尚未接通时，仍收媒体通道上的声音，兼容尚未封死回退的旧发送端。
    /// </summary>
    private bool DropCrossTrackAv(PeerSession session, MessageType type)
    {
        var isAudio = AudioMessageTypes.IsAudio(type);
        var isMedia = MediaMessageTypes.IsMedia(type);
        if (!isAudio && !isMedia) return false;

        TryGetLink(session.PeerName, out var link);
        var info = link?.RemoteInfo ?? session.RemoteInfo;

        if (isAudio)
        {
            if (session.IsAudioChannel) return false;
            if (RemoteAdvertisesAudio(info) && link is { AudioAlive: true })
                return true;
            return false;
        }

        if (session.IsMediaChannel) return false;
        if (session.IsAudioChannel) return true;
        return RemoteAdvertisesMedia(info) && link is { MediaAlive: true };
    }

    /// <summary>对端已宣告独立声音通道时，声音包可带采集时间戳。</summary>
    public bool PeerAdvertisesAudioChannel(string peerName)
    {
        var info = GetPeerRemoteInfo(peerName);
        return info != null && RemoteAdvertisesAudio(info);
    }

    /// <summary>
    /// 对端是否显式宣告 BulkTransfer（旧端 Caps 为空时 Intersect 会误判为本机全能力，故不可用 PeerSupports）。
    /// </summary>
    private static bool RemoteAdvertisesBulk(PeerRemoteInfo info)
        => info.Caps.Length > 0
           && info.Caps.Contains(PeerCaps.BulkTransfer, StringComparer.OrdinalIgnoreCase);

    public async Task BroadcastAsync(MessageType type, byte[]? payload = null, string? requiredCap = null)
    {
        foreach (var link in _links.Values.ToArray())
        {
            var key = link.PeerIdKey;
            if (requiredCap != null && !PeerSupports(key, requiredCap))
                continue;
            await SendToAsync(key, type, payload).ConfigureAwait(false);
        }
    }

    /// <summary>向已连接对端广播本机最新 Platform/DeviceClass/Caps/ReachablePeers（工具安装后无需重连）。</summary>
    public Task BroadcastLocalPeerInfoAsync()
    {
        var payload = AttachReachablePeers(LocalPeerIdentity.Enrich(new HandshakePayload
        {
            MachineName = LocalMachine,
            LocalIp = AdvertisedLocalIp,
            IsReply = false
        }));
        // 不带密钥：仅身份/能力刷新
        payload.SecurityKey = "";
        return BroadcastAsync(MessageType.PeerInfo, MessageCodec.JsonBytes(payload));
    }

    /// <summary>随后约 45 秒内，连向该电脑的握手会请求对方把本机加入布局。</summary>
    public void ArmLayoutJoin(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return;
        _layoutJoinUntil[peerName.Trim()] = Environment.TickCount64 + 45_000;
    }

    public void ClearLayoutJoin(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return;
        _layoutJoinUntil.TryRemove(peerName.Trim(), out _);
    }

    /// <summary>
    /// 手动刷新连接：已「双向已连接」（出站与入站控制面都活着）的对端原样保留，
    /// 不重拨、不重新请求布局加入，避免把正在用的链路打断；只补未连接/单向连接的对端。
    /// </summary>
    public async Task<LayoutRefreshResult> ReconnectNowAsync()
    {
        if (_cts == null) return new LayoutRefreshResult(0, 0);

        var skipped = 0;
        var retried = 0;
        foreach (var peer in ConfiguredPeers())
        {
            if (IsDualLinkConnected(peer))
            {
                skipped++;
                continue;
            }

            retried++;
            ClearOutboundPause(peer);
            // 刷新/重连时重新请求对端把本机加入布局（仅 45 秒，避免被移除的电脑后台一直加回）
            ArmLayoutJoin(peer);
            await EnsureOutboundAsync(peer, _cts.Token).ConfigureAwait(false);
            await EnsureOutboundBulkAsync(peer, _cts.Token).ConfigureAwait(false);
            await EnsureOutboundMediaAsync(peer, _cts.Token).ConfigureAwait(false);
            await EnsureOutboundAudioAsync(peer, _cts.Token).ConfigureAwait(false);
        }

        return new LayoutRefreshResult(skipped, retried);
    }

    /// <summary>出站与入站控制面都活着，即卡片上的「双向已连接」。</summary>
    public bool IsDualLinkConnected(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return false;
        return TryGetLink(peerName, out var link)
               && link.Outbound is { IsAlive: true, Authenticated: true }
               && link.Inbound is { IsAlive: true, Authenticated: true };
    }

    /// <summary>
    /// 维持循环的拨号节流：同一对端在 <see cref="MaintainDialIntervalMs"/> 内只允许主动拨一次。
    /// 用于把「链路被对端新连接顶掉后立即重拨」限制在可接受频率。
    /// </summary>
    private bool TryClaimMaintainDial(string peerName)
    {
        var key = (peerName ?? "").Trim();
        if (key.Length == 0) return false;
        var now = Environment.TickCount64;
        // 连续失败越多，允许下一次主动拨号的时间越晚：把「每秒级重拨」压成指数退避，
        // 避免对端不在线时整天反复拨号（每次拨号都会做一轮 Java 侧网络查询与握手资源申请）。
        var interval = BackoffForFailures(_outboundFailCount.TryGetValue(key, out var fails) ? fails : 0);
        while (true)
        {
            if (!_maintainDialAt.TryGetValue(key, out var last))
            {
                if (_maintainDialAt.TryAdd(key, now)) return true;
                continue;
            }
            if (now - last < interval) return false;
            if (_maintainDialAt.TryUpdate(key, now, last)) return true;
        }
    }

    /// <summary>布局出站是否因连续失败已暂停自动重试。</summary>
    public bool IsOutboundPaused(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return false;
        return _outboundFailCount.TryGetValue(peerName.Trim(), out var n) && n >= MaxOutboundAttempts;
    }

    public void ClearOutboundPause(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return;
        _outboundFailCount.TryRemove(peerName.Trim(), out _);
        _outboundPauseAt.TryRemove(peerName.Trim(), out _);
        _maintainDialAt.TryRemove(peerName.Trim(), out _);
    }

    /// <summary>
    /// 网络环境变化（Wi‑Fi 开关/换网/应用回到前台）时恢复所有布局对端的自动拨号。
    /// 「暂停」只在明确的环境变化或用户操作时解除，不再靠定时冷却自动解除。
    /// </summary>
    public void ResumeAllOutboundRetries()
    {
        foreach (var peer in ConfiguredPeers())
            ClearOutboundPause(peer);
        Interlocked.Exchange(ref _lastDialTick, 0);
    }

    /// <summary>是否存在已认证的控制面链路（剪贴板/文件同步等旁路功能据此决定是否工作）。</summary>
    public bool AnyControlAlive
    {
        get
        {
            foreach (var link in _links.Values)
            {
                if (link.ControlAlive) return true;
            }
            return false;
        }
    }

    /// <summary>手动重试单个布局对端：清零失败计数后最多再拨 <see cref="MaxOutboundAttempts"/> 次。</summary>
    public async Task RetryOutboundAsync(string peerName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return;
        peerName = peerName.Trim();
        ClearOutboundPause(peerName);
        ArmLayoutJoin(peerName);
        if (_cts == null) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        await EnsureOutboundAsync(peerName, linked.Token).ConfigureAwait(false);
        await EnsureOutboundBulkAsync(peerName, linked.Token).ConfigureAwait(false);
        await EnsureOutboundMediaAsync(peerName, linked.Token).ConfigureAwait(false);
        await EnsureOutboundAudioAsync(peerName, linked.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// 不断开现有有效链路：剪去已不在布局中的对端，并为布局内对端补出站/bulk。
    /// 端口、网卡、密钥变更须改用 <see cref="StartAsync"/>（会先 Stop）。
    /// </summary>
    public async Task RefreshConfiguredPeersAsync()
    {
        if (!IsRunning)
        {
            await StartAsync().ConfigureAwait(false);
            return;
        }

        await PruneUnconfiguredLinksAsync().ConfigureAwait(false);
        await ReconnectNowAsync().ConfigureAwait(false);
    }

    /// <summary>把连接配置中的远程/中转地址同步为发现周期/突发的单播探测目标（带来源标记）。</summary>
    public void RefreshDiscoveryProbeHosts()
    {
        _settings.EnsureCollections();
        SignalingServerIdentity.SyncEndpoints(_settings.ConnectionEndpoints);
        var tcpPort = _settings.TcpPort > 0 ? _settings.TcpPort : 15155;
        var targets = new List<(string Host, int Origin)>();
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind == ConnectionEndpoint.KindDisabled) continue;
            if (string.IsNullOrWhiteSpace(ep.Address)) continue;
            var raw = ep.Address.Trim();
            // wss/ws 中转：无 UDP host 可探，跳过（靠后续客户端 WS 发现）
            if (raw.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!ConnectionEndpointProbe.TryParseHostPort(raw, out var host, out _, tcpPort))
                continue;

            var origin = ep.Kind == ConnectionEndpoint.KindRelay
                ? DiscoveryOrigin.Service
                : DiscoveryOrigin.Remote;
            targets.Add((host, origin));
        }

        _discovery.SetProbeTargets(targets);
    }

    /// <summary>
    /// 设备管理「刷新发现」：全网卡（含 Tailscale）突发 UDP 广播，
    /// 并对连接配置中的远程/中转地址单播宣告 + 短握手学入发现表。
    /// 发现来源写入 Origin：局域网=本地，远程配置=远程，中转=服务。
    /// </summary>
    public async Task RefreshDiscoveryProbeAsync(CancellationToken ct = default)
    {
        _settings.EnsureCollections();
        var tcpPort = _settings.TcpPort > 0 ? _settings.TcpPort : 15155;
        RefreshDiscoveryProbeHosts();
        var hostList = new List<string>();
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind == ConnectionEndpoint.KindDisabled) continue;
            if (string.IsNullOrWhiteSpace(ep.Address)) continue;
            var raw = ep.Address.Trim();
            if (raw.Contains("://", StringComparison.Ordinal)) continue;
            if (!ConnectionEndpointProbe.TryParseHostPort(raw, out var host, out _, tcpPort))
                continue;
            hostList.Add(host);
        }

        if (_discovery.UdpPort <= 0)
            _discovery.AnnounceTcpPort = tcpPort;

        await _discovery.BurstProbeAsync(hostList, includeOverlayNics: true, ct).ConfigureAwait(false);

        var announceIp = AdvertisedLocalIp;
        var key = _settings.SecurityKey ?? "";
        // Tailscale/跨网：与出站探测一致给足超时
        var timeout = TimeSpan.FromSeconds(15);
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ct.IsCancellationRequested) break;
            if (ep.Kind == ConnectionEndpoint.KindDisabled) continue;
            if (string.IsNullOrWhiteSpace(ep.Address)) continue;
            var raw = ep.Address.Trim();
            if (raw.Contains("://", StringComparison.Ordinal)) continue;
            if (!ConnectionEndpointProbe.TryParseHostPort(raw, out var host, out var port, tcpPort))
                continue;

            var result = await DiscoveryIdentityProbe.ProbeAsync(
                    host, port, announceIp, key, timeout, ct)
                .ConfigureAwait(false);
            if (!result.Ok) continue;

            var origin = ep.Kind == ConnectionEndpoint.KindRelay
                ? DiscoveryOrigin.Service
                : DiscoveryOrigin.Remote;
            // 信令服务是服务端：ProbeOnly 只证明入口可达，服务名不得写入发现表/设备管理
            var signalingServer = ep.Kind == ConnectionEndpoint.KindRelay
                || SignalingServerIdentity.IsHandshakeServer(result.Platform, result.DeviceClass);
            if (signalingServer)
            {
                SignalingServerIdentity.RememberServerName(result.MachineName);
                SignalingServerIdentity.RememberServerHost(host);
            }
            else
            {
                DiscoveryIdentityProbe.Remember(_discovery, result, host, port, origin);
            }

            if (!string.IsNullOrWhiteSpace(result.MachineName))
                ep.VerifiedPeerName = result.MachineName!;
            if (result.RttMs is int ms)
                ep.LastRttMs = ms;
            ep.State = ConnectionEndpoint.StateConnected;
            ep.LastError = "";
        }

        SignalingServerIdentity.SyncEndpoints(_settings.ConnectionEndpoints);

        // UDP 单边可达兜底：对端能收到我们的广播、我们收不到它的宣告时，
        // UDP 发现永远为空。这里对本网段 ARP 邻居补一次 TCP 短握手（ProbeOnly），
        // 成功的对端经 RememberPeer 进入发现表，设备管理即可列出。
        if (!ct.IsCancellationRequested)
            await ProbeLanNeighborsAsync(tcpPort, ct).ConfigureAwait(false);

        try { _settings.Save(); } catch { /* ignore */ }
        _discovery.FlushPeersUpdated();
    }

    /// <summary>对本机各网段 ARP 邻居做 TCP 15155 ProbeOnly 短握手，学入发现表（Origin=局域网）。</summary>
    private async Task ProbeLanNeighborsAsync(int tcpPort, CancellationToken ct)
    {
        IReadOnlyList<string> candidates;
        try { candidates = LanNeighborScanner.Collect(); }
        catch { return; }
        if (candidates.Count == 0) return;

        var announceIp = AdvertisedLocalIp;
        var key = _settings.SecurityKey ?? "";
        var timeout = TimeSpan.FromMilliseconds(1200);
        using var gate = new SemaphoreSlim(24);

        var tasks = new List<Task>(candidates.Count);
        foreach (var ip in candidates)
        {
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    await gate.WaitAsync(ct).ConfigureAwait(false);
                }
                catch
                {
                    return;
                }

                try
                {
                    var result = await DiscoveryIdentityProbe
                        .ProbeAsync(ip, tcpPort, announceIp, key, timeout, ct)
                        .ConfigureAwait(false);
                    if (result.Ok && !string.IsNullOrWhiteSpace(result.MachineName))
                    {
                        // 邻居上若是信令服务探测口，回报的是服务名，不能当局域网电脑
                        if (SignalingServerIdentity.IsHandshakeServer(result.Platform, result.DeviceClass)
                            || SignalingServerIdentity.IsServerName(result.MachineName))
                        {
                            SignalingServerIdentity.RememberServerName(result.MachineName);
                            return;
                        }

                        // 对端宣告的 LocalIp 可能是它自己选错的虚拟网卡（如 WSL 172.x），
                        // 这里以「我们实测可达的邻居 IP」为主路径，避免列表与出站都指向不可达地址。
                        _discovery.RememberPeer(
                            result.MachineName!.Trim(), ip, tcpPort, ip,
                            stickySeconds: 180, origin: DiscoveryOrigin.Lan,
                            physicalArrival: true);
                    }
                }
                catch
                {
                    // 邻居不可达/拒绝属正常，忽略
                }
                finally
                {
                    gate.Release();
                }
            }, ct));
        }

        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch { /* 忽略取消/单点异常 */ }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var listener = _listener;
            if (listener == null) break;

            try
            {
                // 带 ct：Stop 时先 Cancel，优先 OCE 退出；Stop() 兜底仍可能 SocketException（已捕获）
                var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || !ReferenceEquals(_listener, listener))
                {
                    try { client.Dispose(); } catch { /* ignore */ }
                    break;
                }

                var session = new PeerSession(client, isOutbound: false);
                WireSession(session);
                // 等待对端发 Handshake；超时丢弃（不用 ct，避免取消异常）
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(5000).ConfigureAwait(false);
                        if (!session.Authenticated)
                            await session.DisposeAsync().ConfigureAwait(false);
                    }
                    catch { /* ignore */ }
                });
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                // Stop()/重绑时 Accept 会抛；务必退出旧循环，勿在已替换的 listener 上空转
                if (ct.IsCancellationRequested || _listener == null || !ReferenceEquals(_listener, listener))
                    break;
                try { await Task.Delay(200, CancellationToken.None).ConfigureAwait(false); }
                catch { break; }
            }
            catch (InvalidOperationException)
            {
                if (_listener == null || !ReferenceEquals(_listener, listener)) break;
                try { await Task.Delay(200, CancellationToken.None).ConfigureAwait(false); }
                catch { break; }
            }
            catch
            {
                if (ct.IsCancellationRequested || _listener == null || !ReferenceEquals(_listener, listener))
                    break;
                try { await Task.Delay(200, CancellationToken.None).ConfigureAwait(false); }
                catch { break; }
            }
        }
    }

    private async Task MaintainLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PruneUnconfiguredLinksAsync().ConfigureAwait(false);

                // 心跳不能排在拨号后面：信令/中继失败要等十余秒，控制面空闲阈值也是 12 秒，
                // 一次多余的出站会把已通的投影链路拆掉。
                foreach (var kv in _links.ToArray())
                    await kv.Value.HeartbeatAsync(ct).ConfigureAwait(false);

                foreach (var peer in ConfiguredPeers())
                {
                    // 双向已连通（本端出站、对端入站都活着）时不再主动拨。
                    // 两端都跑本循环时，2 秒一次的互相拨号会互顶会话（SetInbound/SetOutbound 会
                    // Dispose 掉对方那条链路），形成「刚连上就被对面新连接替换」的重建风暴。
                    if (IsDualLinkConnected(peer))
                    {
                        // 控制面已双向连通时仍补大块/画面/声音通道，避免辅助通道掉线后无人回拨。
                        var auxName = peer;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await EnsureOutboundBulkAsync(auxName, ct).ConfigureAwait(false);
                                await EnsureOutboundMediaAsync(auxName, ct).ConfigureAwait(false);
                                await EnsureOutboundAudioAsync(auxName, ct).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) { /* stopping */ }
                            catch { /* ignore */ }
                        }, ct);
                        continue;
                    }
                    if (IsOutboundPaused(peer))
                    {
                        // 真暂停：连续失败达到上限后不再自动拨，只有
                        // ①用户点卡片重试/「刷新连接」 ②对端入站握手成功 ③网络变化后恢复监听
                        // 才会重新尝试。原来这里「冷却 30 秒自动解除」，实测让暂停形同虚设：
                        // 对端整天不在线时一天要拨 7000+ 次，白烧 CPU 与 JNI 引用。
                        continue;
                    }
                    // 同一对端的最小拨号间隔：把「链路被对面顶掉 → 立刻重拨」限制到可接受频率，
                    // 避免 2 秒节拍把单次重建放大成持续风暴（内存与 CPU 陡增的主因）。
                    if (!TryClaimMaintainDial(peer))
                        continue;
                    var name = peer;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await EnsureOutboundAsync(name, ct).ConfigureAwait(false);
                            await EnsureOutboundBulkAsync(name, ct).ConfigureAwait(false);
                            await EnsureOutboundMediaAsync(name, ct).ConfigureAwait(false);
                            await EnsureOutboundAudioAsync(name, ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) { /* stopping */ }
                        catch { /* ignore */ }
                    }, ct);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { /* ignore */ }

            await Task.Delay(2000, ct).ConfigureAwait(false);
        }
    }

    /// <summary>断开并移除已不在布局中的对端链路。</summary>
    public async Task DropPeerAsync(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName)) return;
        ClearLayoutJoin(peerName);
        ClearOutboundPause(peerName);
        try { await RelayNodeProxy.ReleasePeerAsync(peerName).ConfigureAwait(false); }
        catch { /* ignore */ }
        if (!TryGetLink(peerName, out var link)) return;
        if (!_links.TryRemove(link.PeerIdKey, out var removed)) return;
        try { await removed.DisposeAsync().ConfigureAwait(false); }
        catch { /* ignore */ }
        PeerLinkChanged?.Invoke(peerName, false, false);
    }

    /// <summary>清理已不在布局中的对端链路。</summary>
    public async Task PruneUnconfiguredLinksAsync()
    {
        var allowed = new HashSet<string>(ConfiguredPeers(), StringComparer.OrdinalIgnoreCase);
        foreach (var link in _links.Values.ToArray())
        {
            var key = link.PeerIdKey;
            if (allowed.Contains(key) || allowed.Contains(link.Name)) continue;
            // 对端以 AdHocConnect 入站时本机不一定写入 AdHoc；存活链路留给投影结束时 DropNonPersistent
            if (link.AnyAlive)
                continue;
            await DropPeerAsync(key).ConfigureAwait(false);
        }
    }

    private async Task EnsureOutboundAsync(string peerName, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        // 拨号前先把已知设备 Id 解析出来：入站握手是按 dev:{id} 登记链路的，
        // 这里若仍按机器名建键，两条登记各持半条链路，就成了「入站→回拨→入站」的死循环。
        var knownDeviceId = ResolveKnownDeviceId(peerName);
        var link = GetOrAddLink(peerName, knownDeviceId);
        // 已有本端出站则不必再拨。
        // 信令/中继回环入站：复用管道，勿再开第二条抢 WebSocket。
        // 局域网入站：即使对端也在中继房间，仍必须 TCP 回拨，否则布局卡在「仅入站/仅出站」。
        if (link.Outbound is { IsAlive: true, Authenticated: true })
        {
            // 误把 Relay 进程当成设备的假 P2P：拆掉后重拨，否则投影/热更会挂在死链上
            if (IsBogusRelayMasquerade(link.RemoteInfo))
            {
                await DropPeerAsync(peerName).ConfigureAwait(false);
                link = GetOrAddLink(peerName, knownDeviceId);
            }
            else
                return;
        }
        // 短路未命中：上一条出站已死或未认证。显式摘除并留痕，
        // 否则"每轮重建"在日志里只剩「已出站连接」，看不出旧链路为何被判失效。
        if (link.Outbound is { } staleOutbound)
        {
            AppLog.Debug(
                $"出站链路失效 {peerName}：alive={staleOutbound.IsAlive} auth={staleOutbound.Authenticated} " +
                $"最后收包={(DateTime.UtcNow - staleOutbound.LastRecvUtc).TotalSeconds:F1}s 前");
            await link.RemoveSessionAsync(staleOutbound).ConfigureAwait(false);
        }
        var signalingOnly = IsSignalingOnlyPeer(peerName, out var relayClient, out var relayDevice);
        if (signalingOnly
            && link.Inbound is { IsAlive: true, Authenticated: true } inboundCtl
            && IsRelayStylePeerIp(inboundCtl.PeerIp))
            return;
        // 有局域网入站时优先回拨，勿走信令开第二管
        if (signalingOnly && HasUsableLanInbound(link))
            signalingOnly = false;
        if (!_outboundBusy.TryAdd(peerName, 0))
            return;

        try
        {
            if (signalingOnly)
            {
                if (relayClient == null || relayDevice == null)
                    (relayClient, relayDevice) = await ResolveSignalingPeerAsync(peerName, ct)
                        .ConfigureAwait(false);

                var ok = await ConnectViaSignalingAsync(link, peerName, relayClient, relayDevice, PeerChannel.Control, ct)
                    .ConfigureAwait(false);
                if (!ok)
                    NoteOutboundFailure(peerName, SignalingFailDetail(relayDevice));
                return;
            }

            List<(string Ip, int Port)> targets;
            try
            {
                targets = await GetConnectTargetsAsync(peerName, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (targets.Count == 0)
            {
                // 设备管理「来自服务」常仅有信令房间条目、发现表无 LAN 地址 → 回落信令
                (relayClient, relayDevice) = await ResolveSignalingPeerAsync(peerName, ct)
                    .ConfigureAwait(false);
                if (relayClient != null || relayDevice != null
                    || IsListedInRelayEndpointSnapshot(peerName))
                {
                    var viaSig = await ConnectViaSignalingAsync(
                            link, peerName, relayClient, relayDevice, PeerChannel.Control, ct)
                        .ConfigureAwait(false);
                    if (!viaSig)
                        NoteOutboundFailure(peerName, SignalingFailDetail(relayDevice));
                    return;
                }

                NoteOutboundFailure(peerName, "局域网未发现地址");
                await AskPeerToDialAsync().ConfigureAwait(false);
                return;
            }

            var nic = _settings.SameSubnetOnly
                ? NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp)
                : null;
            var inboundPeerIp = link.Inbound is { IsAlive: true, PeerIp: var pip } ? pip : null;
            var tried = new List<string>();
            foreach (var (ip, port) in targets)
            {
                if (ct.IsCancellationRequested) return;
                // 已有入站证明可达的对端 IP：不受 SameSubnetOnly 误拦
                var knownReachable = !string.IsNullOrWhiteSpace(inboundPeerIp)
                    && string.Equals(inboundPeerIp, ip, StringComparison.OrdinalIgnoreCase);
                if (nic != null && !knownReachable && !NicService.SameSubnet(nic.IPv4, nic.SubnetMask, ip))
                    continue;
                tried.Add($"{ip}:{port}");
                if (await TryOutboundHandshakeAsync(link, peerName, ip, port, PeerChannel.Control, ct).ConfigureAwait(false))
                    return;
            }

            // 局域网候选失败：服务/代注册设备再试信令中继
            (relayClient, relayDevice) = await ResolveSignalingPeerAsync(peerName, ct)
                .ConfigureAwait(false);
            if (relayClient != null || relayDevice != null)
            {
                if (await ConnectViaSignalingAsync(link, peerName, relayClient, relayDevice, PeerChannel.Control, ct)
                        .ConfigureAwait(false))
                    return;
            }

            if (tried.Count == 0)
            {
                await AskPeerToDialAsync().ConfigureAwait(false);
                return;
            }
            NoteOutboundFailure(peerName, string.Join("、", tried));
            await AskPeerToDialAsync().ConfigureAwait(false);
        }
        finally
        {
            _outboundBusy.TryRemove(peerName, out _);
        }
    }

    /// <summary>
    /// 在控制面已连通且对端宣告 BulkTransfer 时，建立第二条 TCP（对端宣告端口）专传文件/剪贴板分块。
    /// </summary>
    private async Task EnsureOutboundBulkAsync(string peerName, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        if (!TryGetLink(peerName, out var link) || !link.ControlAlive)
            return;
        if (!RemoteAdvertisesBulk(link.RemoteInfo))
            return;
        // 与控制面相同：局域网入站仍回拨；仅中继回环入站可跳过
        if (link.OutboundBulk is { IsAlive: true, Authenticated: true })
            return;
        var signalingOnly = IsSignalingOnlyPeer(peerName, out var relayClient, out var relayDevice);
        if (signalingOnly
            && link.InboundBulk is { IsAlive: true, Authenticated: true } inboundBulk
            && IsRelayStylePeerIp(inboundBulk.PeerIp))
            return;
        if (signalingOnly && HasUsableLanInboundBulk(link))
            signalingOnly = false;
        if (!_bulkBusy.TryAdd(peerName, 0))
            return;

        try
        {
            if (signalingOnly)
            {
                await ConnectViaSignalingAsync(link, peerName, relayClient!, relayDevice!, PeerChannel.Bulk, ct)
                    .ConfigureAwait(false);
                return;
            }

            List<(string Ip, int Port)> targets;
            try
            {
                targets = await GetConnectTargetsAsync(peerName, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var nic = _settings.SameSubnetOnly
                ? NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp)
                : null;
            var inboundPeerIp = link.InboundBulk is { IsAlive: true, PeerIp: var bip } ? bip
                : link.Inbound is { IsAlive: true, PeerIp: var cip } ? cip : null;
            foreach (var (ip, port) in targets)
            {
                if (ct.IsCancellationRequested) return;
                var knownReachable = !string.IsNullOrWhiteSpace(inboundPeerIp)
                    && string.Equals(inboundPeerIp, ip, StringComparison.OrdinalIgnoreCase);
                if (nic != null && !knownReachable && !NicService.SameSubnet(nic.IPv4, nic.SubnetMask, ip))
                    continue;
                if (await TryOutboundHandshakeAsync(link, peerName, ip, port, PeerChannel.Bulk, ct).ConfigureAwait(false))
                    return;
            }
        }
        finally
        {
            _bulkBusy.TryRemove(peerName, out _);
        }
    }

    /// <summary>
    /// 控制面已连通且对端宣告 AudioChannel 时，建立独立 TCP 专传这一路投影的声音。
    /// </summary>
    private async Task EnsureOutboundAudioAsync(string peerName, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        if (!TryGetLink(peerName, out var link) || !link.ControlAlive)
            return;
        if (!RemoteAdvertisesAudio(link.RemoteInfo))
            return;
        if (link.OutboundAudio is { IsAlive: true, Authenticated: true })
            return;
        var signalingOnly = IsSignalingOnlyPeer(peerName, out var relayClient, out var relayDevice);
        if (signalingOnly
            && link.InboundAudio is { IsAlive: true, Authenticated: true } inboundAudio
            && IsRelayStylePeerIp(inboundAudio.PeerIp))
            return;
        if (signalingOnly && HasUsableLanInboundAudio(link))
            signalingOnly = false;
        if (!_audioBusy.TryAdd(peerName, 0))
            return;

        try
        {
            if (signalingOnly)
            {
                await ConnectViaSignalingAsync(link, peerName, relayClient!, relayDevice!, PeerChannel.Audio, ct)
                    .ConfigureAwait(false);
                return;
            }

            List<(string Ip, int Port)> targets;
            try
            {
                targets = await GetConnectTargetsAsync(peerName, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var nic = _settings.SameSubnetOnly
                ? NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp)
                : null;
            var inboundPeerIp = link.InboundAudio is { IsAlive: true, PeerIp: var aip } ? aip
                : link.InboundMedia is { IsAlive: true, PeerIp: var mip } ? mip
                : link.Inbound is { IsAlive: true, PeerIp: var cip } ? cip : null;
            foreach (var (ip, port) in targets)
            {
                if (ct.IsCancellationRequested) return;
                var knownReachable = !string.IsNullOrWhiteSpace(inboundPeerIp)
                    && string.Equals(inboundPeerIp, ip, StringComparison.OrdinalIgnoreCase);
                if (nic != null && !knownReachable && !NicService.SameSubnet(nic.IPv4, nic.SubnetMask, ip))
                    continue;
                if (await TryOutboundHandshakeAsync(link, peerName, ip, port, PeerChannel.Audio, ct).ConfigureAwait(false))
                    return;
            }
        }
        finally
        {
            _audioBusy.TryRemove(peerName, out _);
        }
    }

    /// <summary>
    /// 控制面已连通且对端宣告 MediaChannel 时，建立独立 TCP 专传这一路投影的画面。
    /// </summary>
    private async Task EnsureOutboundMediaAsync(string peerName, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;

        if (!TryGetLink(peerName, out var link) || !link.ControlAlive)
            return;
        if (!RemoteAdvertisesMedia(link.RemoteInfo))
            return;
        if (link.OutboundMedia is { IsAlive: true, Authenticated: true })
            return;
        var signalingOnly = IsSignalingOnlyPeer(peerName, out var relayClient, out var relayDevice);
        if (signalingOnly
            && link.InboundMedia is { IsAlive: true, Authenticated: true } inboundMedia
            && IsRelayStylePeerIp(inboundMedia.PeerIp))
            return;
        if (signalingOnly && HasUsableLanInboundMedia(link))
            signalingOnly = false;
        if (!_mediaBusy.TryAdd(peerName, 0))
            return;

        try
        {
            if (signalingOnly)
            {
                await ConnectViaSignalingAsync(link, peerName, relayClient!, relayDevice!, PeerChannel.Media, ct)
                    .ConfigureAwait(false);
                return;
            }

            List<(string Ip, int Port)> targets;
            try
            {
                targets = await GetConnectTargetsAsync(peerName, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var nic = _settings.SameSubnetOnly
                ? NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp)
                : null;
            var inboundPeerIp = link.InboundMedia is { IsAlive: true, PeerIp: var mip } ? mip
                : link.Inbound is { IsAlive: true, PeerIp: var cip } ? cip : null;
            foreach (var (ip, port) in targets)
            {
                if (ct.IsCancellationRequested) return;
                var knownReachable = !string.IsNullOrWhiteSpace(inboundPeerIp)
                    && string.Equals(inboundPeerIp, ip, StringComparison.OrdinalIgnoreCase);
                if (nic != null && !knownReachable && !NicService.SameSubnet(nic.IPv4, nic.SubnetMask, ip))
                    continue;
                if (await TryOutboundHandshakeAsync(link, peerName, ip, port, PeerChannel.Media, ct).ConfigureAwait(false))
                    return;
            }
        }
        finally
        {
            _mediaBusy.TryRemove(peerName, out _);
        }
    }

    /// <summary>
    /// 信令服务发现的设备：不走局域网发现，也不走远程配置拨号。先按登记候选做 P2P，失败再开中继。
    /// 代注册设备常仅在房间列表；须先查信令，勿被误标的 Lan Origin 挡掉。
    /// </summary>
    private bool IsSignalingOnlyPeer(string peerName, out RelayClient? client, out RelayDiscoveredDevice? device)
    {
        client = null;
        device = null;
        var ctx = BuildPeerPathContext();
        // 本地 / 中继 / 远程通道优先于信令：有直连证据时不得把对端当成「只能走信令」
        if (ctx.PhysicalLanPeers.Contains(peerName)
            || ctx.RelayDirectPeers.Contains(peerName)
            || ctx.VirtualOverlayPeers.Contains(peerName)
            || HasPhysicalLanControlLink(peerName)
            || HasOverlayControlLink(peerName))
            return false;

        var origin = FindDiscoveryOrigin(peerName);
        if (origin == DiscoveryOrigin.Lan)
            return false;
        if (origin is DiscoveryOrigin.Remote or DiscoveryOrigin.Virtual or DiscoveryOrigin.RelayNode)
            return false;

        if (RelayHub.TryFindDevice(peerName, out client, out device))
            return true;

        if (origin == DiscoveryOrigin.Service)
            return true;

        // 仅出现在连接配置 DiscoveredDevices 时也走信令
        return IsListedInRelayEndpointSnapshot(peerName);
    }

    /// <summary>连接配置里仍挂着的房间设备快照（可能比 live 字典多一拍）。</summary>
    private bool IsListedInRelayEndpointSnapshot(string peerName)
    {
        var key = (peerName ?? "").Trim();
        if (key.Length == 0) return false;
        foreach (var ep in _settings.ConnectionEndpoints?.ToArray() ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if ((ep.DiscoveredDevices?.ToArray() ?? Array.Empty<RelayDiscoveredDevice>()).Any(d =>
                    string.Equals((d.Name ?? "").Trim(), key, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        return false;
    }

    /// <summary>解析信令客户端与房间设备；必要时 Ensure 对应服务配置。</summary>
    private async Task<(RelayClient? Client, RelayDiscoveredDevice? Device)> ResolveSignalingPeerAsync(
        string peerName, CancellationToken ct)
    {
        if (RelayHub.TryFindDevice(peerName, out var client, out var device))
            return (client, device);

        var key = (peerName ?? "").Trim();
        // 快照遍历：服务行列表会在 UI/发现线程上被替换或改写，
        // 直接枚举会抛「Collection was modified」，被上层 catch 后表现为随机拨号失败。
        var endpoints = _settings.ConnectionEndpoints?.ToArray() ?? Array.Empty<ConnectionEndpoint>();
        foreach (var ep in endpoints)
        {
            if (ct.IsCancellationRequested) break;
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if (string.IsNullOrWhiteSpace(ep.Address)) continue;

            var snap = (ep.DiscoveredDevices?.ToArray() ?? Array.Empty<RelayDiscoveredDevice>())
                .FirstOrDefault(d =>
                    string.Equals((d.Name ?? "").Trim(), key, StringComparison.OrdinalIgnoreCase));
            var knownClient = RelayHub.TryGetClient(ep.Id, out _);
            // 快照或已有 WS：值得 Ensure；否则跳过无关服务行
            if (snap == null && !knownClient && ep.State != ConnectionEndpoint.StateConnected)
                continue;

            try
            {
                await RelayHub.EnsureAsync(ep, _settings, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // 继续试其它服务行
            }

            if (RelayHub.TryFindDevice(key, out client, out device))
                return (client, device);

            if (snap != null && RelayHub.TryGetClient(ep.Id, out client))
                return (client, snap);
        }

        return (null, null);
    }

    private int? FindDiscoveryOrigin(string peerName)
    {
        foreach (var peer in _discovery.GetPeers())
        {
            if (string.Equals(peer.MachineName, peerName, StringComparison.OrdinalIgnoreCase))
                return peer.Origin;
        }

        return null;
    }

    private static string SignalingFailDetail(RelayDiscoveredDevice? device)
    {
        if (device == null) return "信令服务未登记该设备";
        if (!device.Online) return "对端未在信令服务在线";
        return "P2P 与中继均未打通";
    }

    private async Task<bool> ConnectViaSignalingAsync(
        PeerLink link,
        string peerName,
        RelayClient? client,
        RelayDiscoveredDevice? device,
        int channel,
        CancellationToken ct)
    {
        if (client != null && !client.IsConnected)
        {
            var ep = (_settings.ConnectionEndpoints ?? []).FirstOrDefault(e =>
                string.Equals(e.Id, client.EndpointId, StringComparison.Ordinal));
            if (ep != null)
            {
                try { await RelayHub.EnsureAsync(ep, _settings, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return false; }
                catch { /* 候选仍可试 */ }
            }
        }

        var aux = channel != PeerChannel.Control;
        var controlViaRelay = aux
                              && link.Outbound is { IsAlive: true, PeerIp: var controlIp }
                              && IPAddress.TryParse(controlIp, out var controlAddr)
                              && IPAddress.IsLoopback(controlAddr);
        if (!controlViaRelay)
        {
            if (!aux)
                StatusMessage?.Invoke($"正在通过信令连接 {peerName}");

            foreach (var (ip, port) in EnumerateSignalingP2PTargets(peerName, client, device))
            {
                if (ct.IsCancellationRequested) return false;
                if (await TryOutboundHandshakeAsync(
                        link, peerName, ip, port, channel, ct,
                        connectTimeout: TimeSpan.FromSeconds(3),
                        rememberPeer: false).ConfigureAwait(false))
                    return true;
            }
        }

        if (client == null || device == null || string.IsNullOrWhiteSpace(device.Id) || !device.Online)
            return false;

        if (!aux)
            StatusMessage?.Invoke($"P2P 未通，正在通过中继连接 {peerName}");

        TcpClient? tunnel;
        try
        {
            tunnel = await client.OpenOutboundTunnelAsync(device.Id, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        if (tunnel == null)
        {
            if (!aux)
                StatusMessage?.Invoke($"中继隧道未就绪（对端未加入或信令超时）→ {peerName}");
            return false;
        }

        var ok = await TryOutboundHandshakeAsync(
            link, peerName, "中继", 0, channel, ct,
            connectTimeout: TimeSpan.FromSeconds(8),
            rememberPeer: false,
            connected: tunnel).ConfigureAwait(false);
        if (!ok && !aux)
            StatusMessage?.Invoke($"中继已接通但握手失败 → {peerName}（请确认双方密钥一致、对端在线）");
        return ok;
    }

    private IEnumerable<(string Ip, int Port)> EnumerateSignalingP2PTargets(
        string peerName, RelayClient? client, RelayDiscoveredDevice? device)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (client != null && device != null && !string.IsNullOrWhiteSpace(device.Id))
        {
            foreach (var target in client.ListP2PTargets(device.Id))
            {
                if (seen.Add($"{target.Ip}:{target.Port}"))
                    yield return target;
            }
        }

        foreach (var peer in _discovery.GetPeers())
        {
            if (!string.Equals(peer.MachineName, peerName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (peer.Origin != DiscoveryOrigin.Service) continue;
            if (peer.TcpPort is <= 0 or RelayClient.DefaultEdgePort) continue;
            if (!IPAddress.TryParse(peer.Ip, out var addr) || IPAddress.IsLoopback(addr)) continue;
            if (seen.Add($"{peer.Ip}:{peer.TcpPort}"))
                yield return (peer.Ip, peer.TcpPort);
        }
    }

    private async Task<TcpClient?> DialLocalListenerAsync(CancellationToken ct)
    {
        var port = _settings.TcpPort > 0 ? _settings.TcpPort : 15155;
        var listenAny = string.IsNullOrWhiteSpace(_bindIp) || _bindIp == "0.0.0.0";
        var addr = listenAny ? IPAddress.Loopback : IPAddress.Parse(_bindIp);
        var client = new TcpClient { NoDelay = true };
        if (!await ConnectWithTimeoutAsync(client, addr, port, TimeSpan.FromSeconds(3), ct).ConfigureAwait(false))
        {
            try { client.Dispose(); } catch { /* ignore */ }
            return null;
        }

        return client;
    }

    private bool IsLocalSocket(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip, out var addr))
            return false;
        if (IPAddress.IsLoopback(addr)) return true;
        return !string.IsNullOrWhiteSpace(_bindIp)
               && _bindIp != "0.0.0.0"
               && string.Equals(_bindIp, addr.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>中继管道入站常见回环/本机地址；局域网入站则为对端真实 IPv4。</summary>
    private bool IsRelayStylePeerIp(string? ip)
        => string.IsNullOrWhiteSpace(ip)
           || IsLocalSocket(ip)
           || !DiscoveryService.IsUsableLanIpv4(ip);

    private static bool HasUsableLanInbound(PeerLink link)
        => link.Inbound is { IsAlive: true, Authenticated: true, PeerIp: var ip }
           && DiscoveryService.IsUsableLanIpv4(ip);

    private static bool HasUsableLanInboundBulk(PeerLink link)
        => link.InboundBulk is { IsAlive: true, Authenticated: true, PeerIp: var ip }
           && DiscoveryService.IsUsableLanIpv4(ip);

    private static bool HasUsableLanInboundMedia(PeerLink link)
        => link.InboundMedia is { IsAlive: true, Authenticated: true, PeerIp: var ip }
           && DiscoveryService.IsUsableLanIpv4(ip);

    private static bool HasUsableLanInboundAudio(PeerLink link)
        => link.InboundAudio is { IsAlive: true, Authenticated: true, PeerIp: var ip }
           && DiscoveryService.IsUsableLanIpv4(ip);

    /// <summary>
    /// 连到一个候选地址并完成握手。先挂上应答等待再发送，避免局域网回包快于订阅而丢掉 HandshakeAck。
    /// </summary>
    private async Task<bool> TryOutboundHandshakeAsync(
        PeerLink link, string peerName, string ip, int port, int channel, CancellationToken ct,
        TimeSpan? connectTimeout = null, bool rememberPeer = true, TcpClient? connected = null)
    {
        TcpClient? client = connected;
        PeerSession? session = null;
        try
        {
            var timeout = connectTimeout ?? OutboundConnectTimeout(ip);
            if (client == null)
            {
                if (!IPAddress.TryParse(ip, out var address))
                    return false;

                var connectedOk = false;
                foreach (var localIp in OutboundLocalBindIps(ip))
                {
                    client = new TcpClient(address.AddressFamily) { NoDelay = true };
                    try
                    {
                        if (address.AddressFamily == AddressFamily.InterNetwork)
                            BindOutbound(client, ip, localIp);
                    }
                    catch
                    {
                        try { client.Dispose(); } catch { /* ignore */ }
                        client = null;
                        continue;
                    }

                    if (await ConnectWithTimeoutAsync(client, address, port, timeout, ct).ConfigureAwait(false))
                    {
                        connectedOk = true;
                        break;
                    }

                    try { client.Dispose(); } catch { /* ignore */ }
                    client = null;
                }

                if (!connectedOk || client == null)
                    return false;
            }

            session = new PeerSession(client, isOutbound: true);
            client = null;
            WireSession(session);

            var layoutJoin = channel == PeerChannel.Control && IsLayoutJoinArmed(peerName);
            // 控制面与辅助通道均可带 AdHoc：对端不在布局时靠此建临时链（投影）
            var adHoc = !layoutJoin && IsAdHocPeer(peerName);
            var hs = MessageCodec.EncodeJson(MessageType.Handshake, AttachReachablePeers(LocalPeerIdentity.Enrich(new HandshakePayload
            {
                MachineName = LocalMachine,
                SecurityKey = _settings.SecurityKey,
                LocalIp = AdvertisedLocalIp,
                Channel = channel,
                RequestLayoutJoin = layoutJoin,
                AdHocConnect = adHoc
            })));
            // Tailscale/VPN 握手回包也可能慢于局域网的 3s
            var ackTimeout = timeout > TimeSpan.FromSeconds(5)
                ? TimeSpan.FromSeconds(8)
                : TimeSpan.FromSeconds(3);
            var ackWait = WaitMessageAsync(session, MessageType.HandshakeAck, ackTimeout, ct);
            await session.SendRawAsync(hs).ConfigureAwait(false);
            var ackMsg = await ackWait.ConfigureAwait(false);
            if (ackMsg == null)
            {
                UnwireSession(session);
                await session.DisposeAsync().ConfigureAwait(false);
                session = null;
                return false;
            }

            var ack = MessageCodec.DecodeJson<HandshakePayload>(ackMsg.Value.Payload);
            if (!TryAcceptAck(peerName, ack, out var failStatus))
            {
                if (failStatus != null)
                    StatusMessage?.Invoke(failStatus);
                UnwireSession(session);
                await session.DisposeAsync().ConfigureAwait(false);
                session = null;
                return false;
            }

            var remote = PeerRemoteInfo.FromHandshake(ack!);
            if (channel == PeerChannel.Bulk)
            {
                session.SetPeerIdentity(peerName, remote, isBulkChannel: true);
                if (!await link.SetOutboundBulkAsync(session).ConfigureAwait(false))
                {
                    UnwireSession(session);
                    await session.DisposeAsync().ConfigureAwait(false);
                    session = null;
                    return true;
                }

                link.UpdateRemoteInfo(remote);
                PromoteLink(link);
                session = null;
                StatusMessage?.Invoke($"已建立文件传输通道 → {peerName}");
                return true;
            }

            if (channel == PeerChannel.Audio)
            {
                session.SetPeerIdentity(peerName, remote, isAudioChannel: true);
                if (!await link.SetOutboundAudioAsync(session).ConfigureAwait(false))
                {
                    UnwireSession(session);
                    await session.DisposeAsync().ConfigureAwait(false);
                    session = null;
                    return true;
                }

                link.UpdateRemoteInfo(remote);
                PromoteLink(link);
                session = null;
                StatusMessage?.Invoke($"已建立投影声音通道 → {peerName}");
                return true;
            }

            if (channel == PeerChannel.Media)
            {
                session.SetPeerIdentity(peerName, remote, isMediaChannel: true);
                if (!await link.SetOutboundMediaAsync(session).ConfigureAwait(false))
                {
                    UnwireSession(session);
                    await session.DisposeAsync().ConfigureAwait(false);
                    session = null;
                    return true;
                }

                link.UpdateRemoteInfo(remote);
                PromoteLink(link);
                session = null;
                StatusMessage?.Invoke($"已建立投影画面通道 → {peerName}");
                return true;
            }

            ClearLayoutJoin(peerName);
            // 连上即清零失败计数，避免卡在「已暂停自动连接」
            ClearOutboundPause(peerName);
            session.SetPeerIdentity(peerName, remote);
            if (!await link.SetOutboundAsync(session).ConfigureAwait(false))
            {
                UnwireSession(session);
                await session.DisposeAsync().ConfigureAwait(false);
                session = null;
                return true;
            }
            link.UpdateRemoteInfo(remote);
            _discovery.NotePeerDeviceClass(peerName, remote.DeviceClass, remote.Platform);
            // 对端宣告了设备 Id：把链路从「按名字」升级成 dev: 键，同名两台从此各自一条
            PromoteLink(link);
            if (rememberPeer)
                RememberPeerAddress(peerName, ip, ack!.LocalIp, remote.DeviceId);
            AbsorbPeerLanEpochs(peerName, remote.LanEpochIds);
            session = null;
            NotifyLink(peerName, link);
            StatusMessage?.Invoke(rememberPeer
                ? $"已出站连接 {peerName} ({ip}) · {remote}"
                : ip == "中继"
                    ? $"已通过中继连接 {peerName} · {remote}"
                    : $"已通过 P2P 连接 {peerName} ({ip}) · {remote}");
            if (remote.IsRelayNode)
                ScheduleRetryFailedRelayViaNodes();
            if (RemoteAdvertisesBulk(remote))
                _ = EnsureOutboundBulkAsync(peerName, ct);
            if (RemoteAdvertisesMedia(remote))
                _ = EnsureOutboundMediaAsync(peerName, ct);
            if (RemoteAdvertisesAudio(remote))
                _ = EnsureOutboundAudioAsync(peerName, ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (session != null)
            {
                try
                {
                    UnwireSession(session);
                    await session.DisposeAsync().ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }
            else
            {
                try { client?.Dispose(); } catch { /* ignore */ }
            }
        }
    }

    private void BindOutbound(TcpClient client, string? targetIp = null, string? localIp = null)
    {
        var bindIp = localIp;
        if (string.IsNullOrWhiteSpace(bindIp))
        {
            // Android / 自动监听：交给系统选路（否则绑死 LAN 后连 Tailscale 100.x 必挂）。
            if (_bindIp == "0.0.0.0" || OperatingSystem.IsAndroid())
                return;
            bindIp = _bindIp;
        }

        // 目标不在该网卡网段时也不强绑（跨网段 VPN / 双栈）
        if (!string.IsNullOrWhiteSpace(targetIp))
        {
            var nic = NicService.FindByIpv4(bindIp)
                      ?? NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp);
            var mask = nic?.SubnetMask;
            if (string.IsNullOrWhiteSpace(mask) || string.IsNullOrWhiteSpace(bindIp)
                || !NicService.SameSubnet(bindIp, mask, targetIp))
                return;
        }

        client.Client.Bind(new IPEndPoint(IPAddress.Parse(bindIp), 0));
    }

    /// <summary>
    /// 出站本地口：指定网卡时仍用该口；自动监听且目标在本机物理网段时，先有线后无线。
    /// 目标不在物理网段（蒲公英 / Tailscale）时不绑，交给系统选路。
    /// </summary>
    private IReadOnlyList<string?> OutboundLocalBindIps(string? targetIp)
    {
        if (OperatingSystem.IsAndroid())
            return [null];

        if (_bindIp != "0.0.0.0" && !string.IsNullOrWhiteSpace(_bindIp))
            return [_bindIp];

        if (string.IsNullOrWhiteSpace(targetIp))
            return [null];

        var wired = new List<string>();
        var wireless = new List<string>();
        foreach (var nic in NicService.ListUsableIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.IPv4) || string.IsNullOrWhiteSpace(nic.SubnetMask))
                continue;
            if (!NicService.SameSubnet(nic.IPv4, nic.SubnetMask, targetIp))
                continue;
            var medium = NicService.MediumOfNic(nic);
            if (medium == NicService.LocalMedium.Wired) wired.Add(nic.IPv4);
            else if (medium == NicService.LocalMedium.Wireless) wireless.Add(nic.IPv4);
        }

        if (wired.Count == 0 && wireless.Count == 0)
            return [null];

        var list = new List<string?>(wired.Count + wireless.Count);
        list.AddRange(wired);
        list.AddRange(wireless);
        return list;
    }

    /// <summary>同网段 3s；Tailscale/VPN/跨网段与探针一致 15s。</summary>
    private TimeSpan OutboundConnectTimeout(string targetIp)
    {
        var nic = NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp);
        if (nic != null
            && !NicService.IsAutomatic(nic)
            && !string.IsNullOrWhiteSpace(nic.IPv4)
            && nic.IPv4 != "0.0.0.0"
            && NicService.SameSubnet(nic.IPv4, nic.SubnetMask, targetIp))
            return TimeSpan.FromSeconds(3);
        return TimeSpan.FromSeconds(15);
    }

    private async Task<List<(string Ip, int Port)>> GetConnectTargetsAsync(string peerName, CancellationToken ct)
    {
        var list = new List<(string Ip, int Port)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var defaultPort = _settings.TcpPort > 0 ? _settings.TcpPort : 15155;

        void Add(string? ip, int port)
        {
            if (string.IsNullOrWhiteSpace(ip) || port <= 0) return;
            var key = $"{ip}:{port}";
            if (!seen.Add(key)) return;
            list.Add((ip, port));
        }

        async Task AddHostAsync(string? hostOrIp, int port)
        {
            if (string.IsNullOrWhiteSpace(hostOrIp) || port <= 0) return;
            if (IPAddress.TryParse(hostOrIp, out _))
            {
                Add(hostOrIp, port);
                return;
            }

            // 配置里写的是主机名时才解析；解析失败不阻塞其它候选
            var resolved = await NicService.ResolveHostAsync(hostOrIp, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(resolved))
                Add(resolved, port);
        }

        // 已有会话对端 IP 优先（回拨时最准，避免发现表旧地址抢先失败）
        if (TryGetLink(peerName, out var link))
        {
            foreach (var known in new[]
                     {
                         link.Inbound?.PeerIp, link.Outbound?.PeerIp,
                         link.InboundBulk?.PeerIp, link.OutboundBulk?.PeerIp,
                         link.InboundMedia?.PeerIp, link.OutboundMedia?.PeerIp,
                         link.InboundAudio?.PeerIp, link.OutboundAudio?.PeerIp
                     })
            {
                if (DiscoveryService.IsUsableLanIpv4(known))
                    Add(known, defaultPort);
            }
        }

        // 用户验证过的远程地址（Tailscale 等）；发现到的局域网 IP 可能 SYN 通不了仍要回退
        foreach (var t in EnumerateConfiguredEndpointTargets(peerName))
            await AddHostAsync(t.Host, t.Port).ConfigureAwait(false);

        if (_discovery.TryGetConnectTargets(peerName, defaultPort, out var found))
        {
            foreach (var t in found)
                Add(t.Ip, t.Port);
        }

        // 发现表 FindIp 兜底（与 TryGetConnectTargets 同源，防止漏收）
        var discIp = _discovery.FindIp(peerName);
        if (!string.IsNullOrWhiteSpace(discIp))
            Add(discIp, defaultPort);

        // 切勿把 Windows 计算机名拿去 DNS（会「不知道这样的主机」刷屏）；仅 FQDN 才回退解析
        if (list.Count == 0 && LooksLikeDnsHost(peerName))
        {
            var dns = await NicService.ResolveHostAsync(peerName, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(dns))
                Add(dns, defaultPort);
        }

        // 通道优先级：有线本地 → 无线本地 → 中继/节点实测 → 远程/虚拟网 → 其它
        list.Sort((a, b) => ConnectTargetRank(a.Ip).CompareTo(ConnectTargetRank(b.Ip)));
        return list;
    }

    /// <summary>
    /// 出站候选排序：有线本地 1，无线本地 2，中继/节点实测 3，远程/组网 4，未知 7。
    /// 网段数字重合但邻居未解析的地址不得排在本地前面。有线与无线可能同网也可能分网。
    /// </summary>
    private int ConnectTargetRank(string? ip)
    {
        if (PeerNetworkPaths.IsDirectPhysicalLanHost(ip)
            || PeerNetworkPaths.IsPhysicalLanHost(ip) && HasPhysicalLanControlLinkByIp(ip))
        {
            var medium = LanNeighborScanner.MediumOfResolvedNeighbor(ip);
            if (medium == NicService.LocalMedium.None)
                medium = NicService.MediumOfPeerOnLocalSubnet(ip);
            var channel = NicService.ToLocalChannel(medium);
            return channel > 0 ? channel : DeviceChannelKind.WiredLocal;
        }
        if (IsRelayNodeAddress(ip))
            return DeviceChannelKind.Relay;
        if (NicService.IsTailscaleCgNat(ip) || PeerNetworkPaths.IsOverlayIp(ip))
            return DeviceChannelKind.Remote;
        if (!string.IsNullOrWhiteSpace(ip) && DiscoveryService.IsUsableLanIpv4(ip))
            return DeviceChannelKind.Remote;
        return DeviceChannelKind.Other;
    }

    private bool HasPhysicalLanControlLinkByIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        foreach (var link in _links.Values)
        {
            foreach (var session in LinkSessions(link))
            {
                if (session != null
                    && string.Equals(session.PeerIp, ip, StringComparison.OrdinalIgnoreCase)
                    && IsPhysicalLanSession(session))
                    return true;
            }
        }

        return false;
    }

    private bool IsRelayNodeAddress(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        foreach (var name in LayoutPeers())
        {
            var info = GetPeerRemoteInfo(name);
            if (info is not { IsRelayNode: true }) continue;
            if (!TryGetLink(name, out var link)) continue;
            foreach (var session in new[] { link.Inbound, link.Outbound })
            {
                if (session != null
                    && string.Equals(session.PeerIp, ip, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    /// <summary>含点且非纯 IP → 才可能是 DNS 主机名；NetBIOS 计算机名不含点。</summary>
    private static bool LooksLikeDnsHost(string? host)
        => !string.IsNullOrWhiteSpace(host)
           && host.Contains('.')
           && !IPAddress.TryParse(host, out _);

    private IEnumerable<(string Host, int Port)> EnumerateConfiguredEndpointTargets(string peerName)
    {
        foreach (var b in _settings.RemoteBindings ?? [])
        {
            if (!string.Equals(b.RemoteName, peerName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (TryParseConnectEndpoint(b.Endpoint, out var host, out var port))
                yield return (host, port);

            // 绑定 Endpoint 为空时，仍用 EndpointId 找回已测通的连接配置地址
            if (string.IsNullOrWhiteSpace(b.EndpointId))
                continue;
            var byId = (_settings.ConnectionEndpoints ?? [])
                .FirstOrDefault(e => string.Equals(e.Id, b.EndpointId, StringComparison.OrdinalIgnoreCase));
            if (byId != null && TryParseConnectEndpoint(byId.Address, out host, out port))
                yield return (host, port);
        }

        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRemote)
                continue;
            if (!string.Equals(ep.VerifiedPeerName, peerName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (TryParseConnectEndpoint(ep.Address, out var host, out var port))
                yield return (host, port);
        }
    }

    private bool TryParseConnectEndpoint(string? raw, out string host, out int port)
    {
        host = "";
        port = _settings.TcpPort > 0 ? _settings.TcpPort : 15155;
        if (string.IsNullOrWhiteSpace(raw) || raw.Trim() is "—" or "-")
            return false;
        if (!ConnectionEndpointProbe.TryParseHostPort(raw.Trim(), out host, out port, port))
            return false;
        // Tailscale 100.x / 公网等：不能只用 IsUsableLanIpv4
        return IPAddress.TryParse(host, out _) || !string.IsNullOrWhiteSpace(host);
    }

    private bool TryAcceptAck(string peerName, HandshakePayload? ack, out string? failStatus)
    {
        failStatus = null;
        if (ack == null)
        {
            failStatus = $"与 {peerName} 握手无响应";
            return false;
        }

        // 信令 P2P 候选可能落到 Relay/其它进程：必须核对自报机器名，否则会「假连通」
        // （Caps 空、Platform=relay），随后投影请求超时、Tab 浮层热更无效。
        var ackName = (ack.MachineName ?? "").Trim();
        if (ackName.Length > 0
            && !string.Equals(ackName, peerName, StringComparison.OrdinalIgnoreCase))
        {
            failStatus = null; // 静默试下一候选，避免刷屏
            return false;
        }

        if (IsBogusRelayMasquerade(PeerRemoteInfo.FromHandshake(ack)))
        {
            failStatus = null;
            return false;
        }

        if (ack.RejectReason == "full")
        {
            failStatus = $"{peerName} 的电脑布局已满，无法自动添加";
            return false;
        }

        if (ack.RejectReason == "layout")
        {
            failStatus = $"{peerName} 的布局中没有本机，连接被拒绝";
            return false;
        }

        if (ack.RejectReason == "key" || !ValidateKey(ack.SecurityKey))
        {
            ReportKeyMismatch(peerName);
            return false;
        }

        return true;
    }

    /// <summary>握手身份是中继进程本身（非真实电脑），不能当设备链路用。</summary>
    private static bool IsBogusRelayMasquerade(PeerRemoteInfo? info)
        => info != null
           && string.Equals(info.Platform, "relay", StringComparison.OrdinalIgnoreCase)
           && string.Equals(info.DeviceClass, "Relay", StringComparison.OrdinalIgnoreCase)
           && info.Caps.Length == 0;

    private void OnPeerDialRequested(string name, string ip, int port)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(ip))
            return;
        if (!ConfiguredPeers().Contains(name, StringComparer.OrdinalIgnoreCase))
            return;
        var ct = _cts?.Token ?? CancellationToken.None;
        if (ct.IsCancellationRequested)
            return;
        // 对端主动请求拨号：受节流约束后再解除暂停。
        // 对端若在自激重连，会每 2 秒发一次 DialRequest；已暂停时必须直接忽略，
        // 否则「连续失败自动暂停」会被对端的高频请求一直抵消（重启拨号风暴）。
        if (IsOutboundPaused(name))
            return;
        if (!TryClaimMaintainDial(name))
            return;
        _ = EnsureOutboundAsync(name, ct);
    }

    /// <summary>发现表里看到新对端（每对端最多每 60 秒解除一次暂停），让「暂停」能自愈又不至于变成风暴。</summary>
    private void OnDiscoveryPeersUpdated(IReadOnlyList<DiscoveredPeer> peers)
    {
        try
        {
            if (peers == null || peers.Count == 0) return;
            var configured = ConfiguredPeers().ToList();
            if (configured.Count == 0) return;

            var now = Environment.TickCount64;
            foreach (var p in peers)
            {
                if (p == null) continue;
                var name = (p.MachineName ?? "").Trim();
                var devId = (p.DeviceId ?? "").Trim();
                string? hit = null;
                foreach (var peer in configured)
                {
                    if (name.Length > 0 && string.Equals(peer, name, StringComparison.OrdinalIgnoreCase))
                    {
                        hit = peer;
                        break;
                    }
                    if (devId.Length > 0
                        && string.Equals(peer, devId, StringComparison.OrdinalIgnoreCase))
                    {
                        hit = peer;
                        break;
                    }
                }
                if (hit == null || !IsOutboundPaused(hit)) continue;

                var key = hit.Trim();
                var allowed = false;
                while (true)
                {
                    if (!_discoveryResumeAt.TryGetValue(key, out var last))
                    {
                        if (_discoveryResumeAt.TryAdd(key, now)) { allowed = true; break; }
                        continue;
                    }
                    if (now - last < 60_000) break;
                    if (_discoveryResumeAt.TryUpdate(key, now, last)) { allowed = true; break; }
                }
                if (!allowed) continue;
                // 只解除失败暂停，保留拨号节流时刻：恢复后仍按 6s 起步的退避拨号
                _outboundFailCount.TryRemove(key, out _);
                _outboundPauseAt.TryRemove(key, out _);
            }
        }
        catch
        {
            // 发现回调不能影响拨号主流程
        }
    }

    private async Task AskPeerToDialAsync()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastDialTick) < 8000)
            return;
        Interlocked.Exchange(ref _lastDialTick, now);
        try
        {
            await _discovery.RequestDialAsync(AdvertisedLocalIp, _settings.TcpPort).ConfigureAwait(false);
        }
        catch
        {
            // 发现口未就绪
        }
    }

    private void NoteOutboundFailure(string peerName, string detail)
    {
        // 该对端已经有存活链路（对端主动入站/中继等）时，出站拨号失败不代表断连，不计入暂停
        if (TryGetLink(peerName, out var linked) && linked.ControlAlive)
            return;
        var n = _outboundFailCount.AddOrUpdate(peerName, 1, (_, c) => c + 1);
        ReportConnectFailed(peerName, detail);
        if (n == MaxOutboundAttempts)
        {
            _outboundPauseAt[peerName.Trim()] = Environment.TickCount64;
            StatusMessage?.Invoke(string.Format(
                Helpers.Localization.Loc.T("Status.ConnectPaused"), peerName, MaxOutboundAttempts));
        }
    }

    private void ReportConnectFailed(string peerName, string detail)
    {
        var now = Environment.TickCount64;
        if (_connectFailNotice.TryGetValue(peerName, out var last) && now - last < 8000)
            return;
        _connectFailNotice[peerName] = now;
        StatusMessage?.Invoke($"无法连接 {peerName}（{detail}）");
    }

    /// <summary>
    /// 带超时的 TCP 连接；超时或取消时关闭 socket 并返回 false，不向外抛 OCE。
    /// </summary>
    private static async Task<bool> ConnectWithTimeoutAsync(
        TcpClient client, IPAddress address, int port, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            var connectTask = client.ConnectAsync(address, port);
            var delayTask = Task.Delay(timeout, ct);
            var completed = await Task.WhenAny(connectTask, delayTask).ConfigureAwait(false);

            if (completed != connectTask)
            {
                // 超时或外部取消：关掉 socket，让 ConnectAsync 尽快结束。
                // 不 await 失败任务，避免 HostUnreachable 等在调试器里刷一阶异常栈。
                try { client.Close(); } catch { /* ignore */ }
                ObserveConnectFault(connectTask);
                return false;
            }

            await connectTask.ConfigureAwait(false);
            return client.Connected;
        }
        catch (OperationCanceledException)
        {
            try { client.Close(); } catch { /* ignore */ }
            return false;
        }
        catch (SocketException)
        {
            try { client.Close(); } catch { /* ignore */ }
            return false;
        }
        catch
        {
            try { client.Close(); } catch { /* ignore */ }
            return false;
        }
    }

    private static void ObserveConnectFault(Task connectTask)
    {
        if (connectTask.IsCompleted)
        {
            _ = connectTask.Exception;
            return;
        }

        _ = connectTask.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void WireSession(PeerSession session)
    {
        session.MessageReceived += OnSessionMessage;
        session.Disconnected += OnSessionDisconnected;
    }

    private void UnwireSession(PeerSession session)
    {
        session.MessageReceived -= OnSessionMessage;
        session.Disconnected -= OnSessionDisconnected;
    }

    private async void OnSessionMessage(PeerSession session, NetMessage msg)
    {
        try
        {
            switch (msg.Type)
            {
                case MessageType.Handshake when !session.IsOutbound:
                    await CompleteInboundHandshakeAsync(session, msg).ConfigureAwait(false);
                    return;
                case MessageType.Heartbeat:
                    await session.SendAsync(MessageType.HeartbeatAck).ConfigureAwait(false);
                    return;
                case MessageType.HeartbeatAck:
                case MessageType.HandshakeAck:
                    return;
            }

            if (!session.Authenticated || string.IsNullOrEmpty(session.PeerName))
                return;

            if (DropCrossTrackAv(session, msg.Type))
                return;

            if (msg.Type == MessageType.PeerInfo)
            {
                ApplyPeerInfoUpdate(session.PeerName, msg);
                return;
            }

            if (msg.Type == MessageType.RelayNodeRegisterRequest)
            {
                await HandleRelayNodeRegisterRequestAsync(session.PeerName, msg).ConfigureAwait(false);
                return;
            }

            if (msg.Type == MessageType.RelayNodeRegisterReply)
            {
                HandleRelayNodeRegisterReply(msg);
                return;
            }

            if (msg.Type == MessageType.RelayNodeWakeRequest)
            {
                await HandleRelayNodeWakeRequestAsync(session.PeerName, msg).ConfigureAwait(false);
                return;
            }

            if (msg.Type == MessageType.RelayNodeWakeReply)
            {
                HandleRelayNodeWakeReply(msg);
                return;
            }

            if (msg.Type == MessageType.ScreenLockState)
            {
                ApplyScreenLockState(session.PeerName, msg);
                return;
            }

            if (msg.Type == MessageType.ActivityState)
            {
                ApplyActivityState(session.PeerName, msg);
                return;
            }

            MessageReceived?.Invoke(session.PeerName, msg);
        }
        catch
        {
            // ignore
        }
    }

    private void ApplyScreenLockState(string peerName, NetMessage msg)
    {
        var p = MessageCodec.DecodeJson<ScreenLockStatePayload>(msg.Payload);
        if (p == null) return;
        // 会话名与载荷 MachineName 都记一份，避免布局槽位名与对端自报名不一致时「仍锁屏」误判
        _peerScreenLocked[peerName.Trim()] = p.Locked;
        if (!string.IsNullOrWhiteSpace(p.MachineName))
            _peerScreenLocked[p.MachineName.Trim()] = p.Locked;
    }

    private void ApplyActivityState(string peerName, NetMessage msg)
    {
        var p = MessageCodec.DecodeJson<ActivityStatePayload>(msg.Payload);
        if (p == null) return;

        var idle = p.IdleSeconds < 0 ? 0 : p.IdleSeconds;
        var sample = (IdleSeconds: (double)idle, ReceivedTick: Environment.TickCount64);
        // 同 ApplyScreenLockState：会话名 + 自报名各记一份
        _peerIdle[peerName.Trim()] = sample;
        _peerScreenLocked[peerName.Trim()] = p.Locked;
        if (string.IsNullOrWhiteSpace(p.MachineName)) return;

        _peerIdle[p.MachineName.Trim()] = sample;
        _peerScreenLocked[p.MachineName.Trim()] = p.Locked;
    }

    private void ApplyPeerInfoUpdate(string peerName, NetMessage msg)
    {
        var hs = MessageCodec.DecodeJson<HandshakePayload>(msg.Payload);
        if (hs == null) return;
        if (!TryGetLink(peerName, out var link)) return;

        // 保留已有字段，避免对端发残缺包把 Caps 清空
        var prev = link.RemoteInfo;
        var next = PeerRemoteInfo.FromHandshake(hs);
        if (next.Caps.Length == 0 && prev.Caps.Length > 0)
            next = ClonePeerInfo(next, prev, keepCaps: true, keepReachable: true);
        else if (string.IsNullOrWhiteSpace(next.Platform) || string.IsNullOrWhiteSpace(next.DeviceClass))
            next = ClonePeerInfo(next, prev, keepCaps: next.Caps.Length == 0, keepReachable: true);
        else if (next.ReachablePeers == null && prev.ReachablePeers != null)
            next = ClonePeerInfo(next, prev, keepCaps: false, keepReachable: true);

        var becameRelayNode = next.IsRelayNode
                              && (!prev.IsRelayNode
                                  || !RelayNodeProxyHub.SameServiceAddress(
                                      prev.RelayServiceAddress, next.RelayServiceAddress));
        var lostRelayNode = prev.IsRelayNode && !next.IsRelayNode;
        link.UpdateRemoteInfo(next);
        PromoteLink(link);
        AbsorbPeerLanEpochs(peerName, next.LanEpochIds);
        LearnPeerMac(peerName, next.Mac);
        try { PeerInfoUpdated?.Invoke(peerName); } catch { /* ignore */ }
        // 对端中途勾选「作为中继节点」：本机直连已超时的服务行自动改走代注册
        if (becameRelayNode || (next.IsRelayNode && HasFailedRelayEndpointFor(next.RelayServiceAddress)))
            ScheduleRetryFailedRelayViaNodes();
        // 对端取消中继节点：清掉经该节点代注册的服务行（文案 + 设备管理）
        if (lostRelayNode)
            ClearViaRelayRegistrationsFor(prev.RelayServiceAddress);
    }

    /// <summary>把对端宣告的 MAC 学到对应的远程行：唤醒时无需再 ARP 或手填。</summary>
    private void LearnPeerMac(string peerName, string? mac)
    {
        var normalized = MagicPacket.Normalize(mac);
        if (normalized is null) return;
        var name = (peerName ?? "").Trim();
        if (name.Length == 0) return;

        _settings.EnsureCollections();
        var changed = false;
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRemote) continue;
            var matches = string.Equals((ep.VerifiedPeerName ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)
                          || string.Equals((ep.DisplayName ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase);
            if (!matches) continue;
            if (string.Equals(ep.Mac, normalized, StringComparison.OrdinalIgnoreCase)) continue;
            ep.Mac = normalized;
            changed = true;
        }

        if (!changed) return;
        try { _settings.Save(); } catch { /* ignore */ }
        AppLog.Info($"唤醒：已学习对端 {name} 的 MAC {normalized}");
    }

    private void AbsorbPeerLanEpochs(string peerName, IEnumerable<string>? epochs)
    {
        var list = (epochs ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (list.Count == 0) return;
        // 仅当控制面 socket 在物理网时，才把对端 epoch 记入「本机听过」
        if (HasPhysicalLanControlLink(peerName))
            _discovery.AbsorbLanEpochs(list);
        _discovery.MergePeerLanEpochs(peerName, list);
    }

    private static PeerRemoteInfo ClonePeerInfo(
        PeerRemoteInfo next, PeerRemoteInfo prev, bool keepCaps, bool keepReachable)
    {
        // 完整包以 next 为准；残缺刷新（无 ReachablePeers）保留已有中继通告，避免误清
        var keepRelayAd = !next.IsRelayNode
                          && string.IsNullOrWhiteSpace(next.RelayServiceAddress)
                          && next.ReachablePeers == null
                          && keepReachable
                          && prev.IsRelayNode;
        var isNode = next.IsRelayNode || keepRelayAd;
        var relayAddr = next.IsRelayNode
            ? (next.RelayServiceAddress ?? prev.RelayServiceAddress)
            : keepRelayAd
                ? prev.RelayServiceAddress
                : null;

        return new PeerRemoteInfo
        {
            ProtocolVersion = next.ProtocolVersion > 0 ? next.ProtocolVersion : prev.ProtocolVersion,
            Platform = string.IsNullOrWhiteSpace(next.Platform) ? prev.Platform : next.Platform,
            DeviceClass = string.IsNullOrWhiteSpace(next.DeviceClass) ? prev.DeviceClass : next.DeviceClass,
            Caps = keepCaps && prev.Caps.Length > 0 ? prev.Caps : next.Caps,
            AppVersion = string.IsNullOrWhiteSpace(next.AppVersion) ? prev.AppVersion : next.AppVersion,
            ReachablePeers = keepReachable && next.ReachablePeers == null
                ? prev.ReachablePeers
                : next.ReachablePeers,
            IsRelayNode = isNode,
            RelayServiceAddress = relayAddr,
            LanEpochIds = next.LanEpochIds is { Length: > 0 } ? next.LanEpochIds : prev.LanEpochIds,
            Mac = string.IsNullOrWhiteSpace(next.Mac) ? prev.Mac : next.Mac
        };
    }

    private void ScheduleRetryFailedRelayViaNodes()
    {
        var ct = _cts?.Token ?? CancellationToken.None;
        if (ct.IsCancellationRequested) return;
        _ = RetryFailedRelayViaNodesAsync(ct);
    }

    private bool HasFailedRelayEndpointFor(string? serviceAddress)
    {
        if (string.IsNullOrWhiteSpace(serviceAddress)) return false;
        _settings.EnsureCollections();
        return (_settings.ConnectionEndpoints ?? []).Any(e =>
            e.Kind == ConnectionEndpoint.KindRelay
            && e.State != ConnectionEndpoint.StateConnected
            && !string.IsNullOrWhiteSpace(e.Address)
            && RelayNodeProxyHub.SameServiceAddress(e.Address, serviceAddress));
    }

    /// <summary>
    /// 直连信令失败后，布局内中继节点一旦通告 IsRelayNode，自动经节点代注册。
    /// </summary>
    private async Task RetryFailedRelayViaNodesAsync(CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _viaNodeRetryBusy, 1, 0) != 0)
            return;
        try
        {
            // 等 PeerInfo/握手写完 RemoteInfo，并给布局连通一点时间
            try { await Task.Delay(400, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            _settings.EnsureCollections();
            var failed = (_settings.ConnectionEndpoints ?? [])
                .Where(e => e.Kind == ConnectionEndpoint.KindRelay
                            && e.State != ConnectionEndpoint.StateConnected
                            && !e.RegisteredViaRelayNode
                            && !string.IsNullOrWhiteSpace(e.Address))
                .ToList();
            if (failed.Count == 0) return;

            var anyOk = false;
            foreach (var ep in failed)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    var via = await TryRegisterViaRelayNodeAsync(ep, ct).ConfigureAwait(false);
                    if (via is { Ok: true })
                    {
                        anyOk = true;
                        StatusMessage?.Invoke($"{ep.Address}: {via.Message}");
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch { /* 单行失败不阻断 */ }
            }

            if (anyOk)
            {
                try { _settings.Save(); } catch { /* ignore */ }
                RaiseConnectionEndpointsChanged();
            }
        }
        finally
        {
            Interlocked.Exchange(ref _viaNodeRetryBusy, 0);
        }
    }

    /// <summary>清除经指定信令服务代注册的本机服务行（节点取消或对端通告失效）。</summary>
    private void ClearViaRelayRegistrationsFor(string? serviceAddress)
    {
        if (string.IsNullOrWhiteSpace(serviceAddress)) return;
        _settings.EnsureCollections();
        var message = Helpers.Localization.Loc.T("Net.Status.RelayNodeCancelled");
        var changed = false;
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if (!ep.RegisteredViaRelayNode) continue;
            if (!RelayNodeProxyHub.SameServiceAddress(ep.Address, serviceAddress)) continue;

            ep.ClearVerification();
            ep.LastError = message;
            ep.LastRttMs = null;
            ep.State = ConnectionEndpoint.StateError;
            changed = true;
        }

        if (!changed) return;
        try { _settings.Save(); } catch { /* ignore */ }
        RaiseConnectionEndpointsChanged();
        StatusMessage?.Invoke(message);
    }

    private async Task<RelayConnectResult?> TryRegisterViaRelayNodeAsync(
        ConnectionEndpoint ep, CancellationToken ct)
    {
        var serviceAddress = (ep.Address ?? "").Trim();
        if (serviceAddress.Length == 0) return null;

        var nodes = LayoutPeers()
            .Where(IsPeerReachable)
            .Select(name => (Name: name, Info: GetPeerRemoteInfo(name)))
            .Where(x => x.Info is { IsRelayNode: true }
                        && RelayNodeProxyHub.SameServiceAddress(x.Info.RelayServiceAddress, serviceAddress))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (nodes.Count == 0) return null;

        var node = nodes[0].Name;
        var endpointId = string.IsNullOrWhiteSpace(ep.Id) ? Guid.NewGuid().ToString("N") : ep.Id;
        var roomKey = string.IsNullOrWhiteSpace(_settings.SecurityKey)
            ? "default"
            : _settings.SecurityKey.Trim();
        var deviceId = _settings.EnsureRelayDeviceId();
        var tcpPort = _settings.TcpPort > 0 ? _settings.TcpPort : 15155;
        // 代注册上报「连中继节点时用的那块网卡」；没有实测再退回路由探测
        var pathLocal = LocalIpTowardPeer(node)
                        ?? NicService.TryGetLocalIpv4UsedToReach(
                            TryGetLinkPeerIp(node), _settings.TcpPort);
        var candidates = RelayClient.CollectLocalCandidates(tcpPort, pathLocal);

        var wait = new TaskCompletionSource<RelayNodeRegisterReplyPayload>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _relayNodeRegisterWaits[endpointId] = wait;

        var req = new RelayNodeRegisterRequestPayload
        {
            EndpointId = endpointId,
            ServiceAddress = serviceAddress,
            DeviceId = deviceId,
            MachineName = LocalMachine,
            RoomKey = roomKey,
            TcpPort = tcpPort,
            Candidates = candidates.Count > 0 ? candidates : null,
            Macs = Wol.WolSelfCheck.LocalPhysicalMacs() is { Count: > 0 } localMacs ? localMacs : null
        };

        try
        {
            if (!await SendToAsync(node, MessageType.RelayNodeRegisterRequest, MessageCodec.JsonBytes(req))
                    .ConfigureAwait(false))
                return null;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            await using var reg = timeout.Token.Register(() => wait.TrySetCanceled(timeout.Token));
            RelayNodeRegisterReplyPayload reply;
            try
            {
                reply = await wait.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return RelayConnectResult.Fail("经中继节点注册超时");
            }

            if (!reply.Ok)
                return RelayConnectResult.Fail(string.IsNullOrWhiteSpace(reply.Message)
                    ? "经中继节点注册失败"
                    : reply.Message);

            var room = (reply.Devices ?? [])
                .Where(d => !string.IsNullOrWhiteSpace(d.Name))
                .Where(d => !string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase))
                .Select(RelayClient.ToDiscoveredDevice)
                .ToList();
            var devices = FilterServiceDiscoveredDevices(room);

            var result = new RelayConnectResult(true, "已注册（经中继节点）", reply.RttMs, devices);
            ep.LastError = "";
            ep.LastRttMs = result.RttMs;
            ep.VerifiedPeerName = "";
            ep.DiscoveredDevices = devices;
            ep.ApplyRoomSnapshot(room);
            ep.RegisteredViaRelayNode = true;
            ep.State = ConnectionEndpoint.StateConnected;
            RaiseConnectionEndpointsChanged();
            return result;
        }
        finally
        {
            _relayNodeRegisterWaits.TryRemove(endpointId, out _);
        }
    }

    private async Task HandleRelayNodeRegisterRequestAsync(string peerName, NetMessage msg)
    {
        var req = MessageCodec.DecodeJson<RelayNodeRegisterRequestPayload>(msg.Payload);
        if (req == null || string.IsNullOrWhiteSpace(req.EndpointId))
            return;

        async Task ReplyAsync(bool ok, string message, int? rtt, List<RelayDeviceDto>? devices)
        {
            var reply = new RelayNodeRegisterReplyPayload
            {
                EndpointId = req.EndpointId,
                Ok = ok,
                Message = message,
                RttMs = rtt,
                Devices = devices
            };
            await SendToAsync(peerName, MessageType.RelayNodeRegisterReply, MessageCodec.JsonBytes(reply))
                .ConfigureAwait(false);
        }

        if (!IsLayoutPeer(peerName) || !IsPeerReachable(peerName))
        {
            await ReplyAsync(false, "仅接受布局内已连通对端", null, null).ConfigureAwait(false);
            return;
        }

        _settings.EnsureCollections();
        var localEp = (_settings.ConnectionEndpoints ?? [])
            .FirstOrDefault(e => RelayNodeRequested
                                 && e.State == ConnectionEndpoint.StateConnected
                                 && e.Kind == ConnectionEndpoint.KindRelay
                                 && RelayNodeProxyHub.SameServiceAddress(e.Address, req.ServiceAddress));
        if (localEp == null)
        {
            await ReplyAsync(false, "本机未作为该服务的中继节点", null, null).ConfigureAwait(false);
            return;
        }

        var roomKey = string.IsNullOrWhiteSpace(req.RoomKey)
            ? (string.IsNullOrWhiteSpace(_settings.SecurityKey) ? "default" : _settings.SecurityKey.Trim())
            : req.RoomKey.Trim();
        var machineName = string.IsNullOrWhiteSpace(req.MachineName) ? peerName : req.MachineName.Trim();
        var deviceId = (req.DeviceId ?? "").Trim();
        if (deviceId.Length == 0)
        {
            await ReplyAsync(false, "缺少设备 Id", null, null).ConfigureAwait(false);
            return;
        }

        var tcpPort = req.TcpPort is > 0 and <= 65535 ? req.TcpPort : (_settings.TcpPort > 0 ? _settings.TcpPort : 15155);
        // 对端平台未知时留空而不是套用节点自身平台（否则中继侧把 Android 显示成 Windows）
        var peerPlatform = GetPeerRemoteInfo(peerName)?.Platform?.Trim();
        var wakeMacs = Wol.WolSender.NormalizeMacs(req.Macs);
        if (wakeMacs.Count == 0)
        {
            var discovered = _discovery.GetPeers()
                .FirstOrDefault(p => string.Equals(p.MachineName, peerName, StringComparison.OrdinalIgnoreCase));
            wakeMacs = Wol.WolSender.NormalizeMacs(discovered?.Macs);
        }

        var ct = _cts?.Token ?? CancellationToken.None;
        try
        {
            var dialCandidates = WithProxyObservedCandidate(req.Candidates, peerName);
            var result = await RelayNodeProxy.EnsureForPeerAsync(
                peerName,
                localEp.Address.Trim(),
                deviceId,
                roomKey,
                machineName,
                peerPlatform,
                tcpPort,
                dialCandidates,
                req.EndpointId,
                _settings.EnsureRelayDeviceId(),
                LocalMachine,
                dialCt => DialProxiedPeerAsync(peerName, dialCandidates, tcpPort, dialCt),
                ct,
                wakeMacs).ConfigureAwait(false);

            List<RelayDeviceDto>? dtos = null;
            if (result.Ok)
                dtos = RelayNodeProxyHub.ToWireDevices(result.Devices);

            await ReplyAsync(result.Ok, result.Message, result.RttMs, dtos).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await ReplyAsync(false, ex.Message, null, null).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 中继节点收到 relay.open 时拨被代注册对端的局域网 TCP（勿拨本机监听）。
    /// 优先发现表 / 已有会话，再试 hello 候选地址。
    /// </summary>
    private async Task<TcpClient?> DialProxiedPeerAsync(
        string peerName,
        List<RelayAddressCandidate>? candidates,
        int tcpPort,
        CancellationToken ct)
    {
        var port = tcpPort is > 0 and <= 65535 ? tcpPort : (_settings.TcpPort > 0 ? _settings.TcpPort : 15155);
        var targets = new List<(string Ip, int Port)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? ip, int p)
        {
            if (string.IsNullOrWhiteSpace(ip) || p <= 0) return;
            if (!IPAddress.TryParse(ip, out var addr) || IPAddress.IsLoopback(addr)) return;
            if (!DiscoveryService.IsUsableLanIpv4(ip) && !LooksLikeDnsHost(ip)) return;
            var key = $"{ip}:{p}";
            if (!seen.Add(key)) return;
            targets.Add((ip, p));
        }

        foreach (var t in await GetConnectTargetsAsync(peerName, ct).ConfigureAwait(false))
            Add(t.Ip, t.Port > 0 ? t.Port : port);

        if (candidates != null)
        {
            foreach (var c in candidates.OrderBy(x => x.Priority))
            {
                var addr = (c.Address ?? "").Trim();
                if (addr.Length == 0) continue;
                if (IPAddress.TryParse(addr, out _))
                    Add(addr, port);
                else if (LooksLikeDnsHost(addr))
                {
                    var resolved = await NicService.ResolveHostAsync(addr, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(resolved))
                        Add(resolved, port);
                }
            }
        }

        foreach (var (ip, p) in targets)
        {
            ct.ThrowIfCancellationRequested();
            if (!IPAddress.TryParse(ip, out var address)) continue;
            foreach (var localIp in OutboundLocalBindIps(ip))
            {
                var client = new TcpClient(address.AddressFamily) { NoDelay = true };
                try
                {
                    if (address.AddressFamily == AddressFamily.InterNetwork)
                        BindOutbound(client, ip, localIp);
                }
                catch
                {
                    try { client.Dispose(); } catch { /* ignore */ }
                    continue;
                }

                if (await ConnectWithTimeoutAsync(client, address, p, TimeSpan.FromSeconds(3), ct).ConfigureAwait(false))
                    return client;
                try { client.Dispose(); } catch { /* ignore */ }
            }
        }

        return null;
    }

    private void OnRelayNodeProxiedDevicesChanged(
        string peerName, string clientEndpointId, RelayConnectResult snapshot)
    {
        if (string.IsNullOrWhiteSpace(peerName) || string.IsNullOrWhiteSpace(clientEndpointId))
            return;
        if (!snapshot.Ok) return;

        var reply = new RelayNodeRegisterReplyPayload
        {
            EndpointId = clientEndpointId,
            Ok = true,
            Message = snapshot.Message,
            RttMs = snapshot.RttMs,
            Devices = RelayNodeProxyHub.ToWireDevices(snapshot.Devices)
        };
        _ = SendToAsync(peerName, MessageType.RelayNodeRegisterReply, MessageCodec.JsonBytes(reply));
    }

    private void HandleRelayNodeRegisterReply(NetMessage msg)
    {
        var reply = MessageCodec.DecodeJson<RelayNodeRegisterReplyPayload>(msg.Payload);
        if (reply == null || string.IsNullOrWhiteSpace(reply.EndpointId)) return;
        if (_relayNodeRegisterWaits.TryGetValue(reply.EndpointId, out var wait))
            wait.TrySetResult(reply);

        // 代注册长连接后续推送：刷新本机服务行设备列表（按本机网段过滤）
        ApplyViaRelayNodeDeviceList(reply);
    }

    /// <summary>
    /// 唤醒设备管理里的一行（历史台账行同样适用）。
    /// 同网段必须先由本机直发魔术包：服务行经信令代发成功并不等于目标机所在局域网收到了包。
    /// 台账 MAC 优先，其次 ARP 反查；有连接配置时再叠加端点唤醒。
    /// </summary>
    public async Task<WolWakeResult> WakeInventoryDeviceAsync(
        Models.DeviceInventoryItem item,
        CancellationToken ct = default)
    {
        if (item is null) return WolWakeResult.Fail("缺少设备信息");
        if (item.IsLocalMachine) return WolWakeResult.Fail("不能唤醒本机");

        var host = item.WakeHost?.ToString();
        var macs = Wol.WolSender.NormalizeMacs(item.Macs);
        if (macs.Count == 0 && !string.IsNullOrWhiteSpace(host))
        {
            var arp = await Wol.WolArp.ResolveMacAsync(host, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(arp))
                macs.Add(arp);
        }

        var targetOnLocalLan = !string.IsNullOrWhiteSpace(host)
            && NicService.IsOnLocalPhysicalSubnet(host);

        Wol.WolSendResult? local = null;
        if (macs.Count > 0)
        {
            local = await Wol.WolSender.SendAsync(macs, host, ct: ct).ConfigureAwait(false);
            if (local.Ok)
                AppLog.Info($"唤醒：本机广播 → {item.Name} · {string.Join(",", macs)} · {local.Sent} 包");
        }

        var endpointId = (item.EndpointId ?? "").Trim();
        if (endpointId.Length == 0)
            endpointId = FindRelayEndpointIdForWake(item) ?? "";

        if (endpointId.Length > 0)
        {
            var result = await WakeEndpointAsync(endpointId, item.Name, ct, macs)
                .ConfigureAwait(false);
            if (result.Ok) return result;
            // 同网段：本机广播已发出仍算成功。跨网段本机广播到不了目标局域网，不能把失败说成成功。
            if (local is { Ok: true } && targetOnLocalLan)
            {
                return WolWakeResult.Success(
                    string.Format(Helpers.Localization.Loc.T("Net.WakeSent"), item.Name, local.Sent), local.Sent);
            }

            return result;
        }

        if (macs.Count == 0)
            return WolWakeResult.Fail("没有 MAC 地址：请先让该设备在线一次，或在其连接配置里填 MAC");

        return local is { Ok: true }
            ? WolWakeResult.Success(
                string.Format(Helpers.Localization.Loc.T("Net.WakeSent"), item.Name, local.Sent), local.Sent)
            : WolWakeResult.Fail(local?.Error ?? "魔术包发送失败");
    }

    /// <summary>历史行丢了 EndpointId 时，用仍在线的信令服务行把唤醒交给中继代发。</summary>
    private string? FindRelayEndpointIdForWake(Models.DeviceInventoryItem item)
    {
        _settings.EnsureCollections();
        var name = (item.Name ?? "").Trim();
        var deviceId = (item.DeviceId ?? "").Trim();
        ConnectionEndpoint? fallback = null;
        foreach (var ep in _settings.ConnectionEndpoints ?? [])
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if (ep.State != ConnectionEndpoint.StateConnected) continue;
            fallback ??= ep;
            var known = ep.KnownDevices.Concat(ep.DiscoveredDevices ?? []);
            if (known.Any(d =>
                    (deviceId.Length > 0 && string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase))
                    || (name.Length > 0 && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase))))
                return ep.Id;
        }

        return item.Kind == Models.DeviceInventoryItem.KindService ? fallback?.Id : null;
    }

    /// <summary>
    /// 唤醒连接配置行对应的电脑：
    /// 远程行=本机在自己广播域直发；服务行=优先让直连信令代发，代注册行由中继节点转给信令服务代发，
    /// 两者都不可用时回退本机广播（同网段仍可成功）。
    /// </summary>
    public async Task<WolWakeResult> WakeEndpointAsync(
        string endpointId,
        string? deviceName = null,
        CancellationToken ct = default,
        IReadOnlyList<string>? extraMacs = null)
    {
        if (string.IsNullOrWhiteSpace(endpointId))
            return WolWakeResult.Fail("缺少连接配置 Id");

        _settings.EnsureCollections();
        var ep = (_settings.ConnectionEndpoints ?? [])
            .FirstOrDefault(e => string.Equals(e.Id, endpointId, StringComparison.Ordinal));
        if (ep is null)
            return WolWakeResult.Fail("连接配置已不存在");
        if (ep.Kind == ConnectionEndpoint.KindDisabled)
            return WolWakeResult.Fail(Helpers.Localization.Loc.T("Net.Status.Disabled"));

        using var linked = _cts != null
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token)
            : null;
        var token = linked?.Token ?? ct;

        return ep.Kind == ConnectionEndpoint.KindRelay
            ? await WakeRelayEndpointAsync(ep, deviceName, token, extraMacs).ConfigureAwait(false)
            : await WakeRemoteEndpointAsync(ep, deviceName, token, extraMacs).ConfigureAwait(false);
    }

    private async Task<WolWakeResult> WakeRemoteEndpointAsync(
        ConnectionEndpoint ep,
        string? deviceName,
        CancellationToken ct,
        IReadOnlyList<string>? extraMacs = null)
    {
        var label = DescribeWakeTarget(ep, deviceName);
        var macs = Wol.WolSender.NormalizeMacs(extraMacs);
        if (MagicPacket.Normalize(ep.Mac) is string known &&
            !macs.Contains(known, StringComparer.OrdinalIgnoreCase))
            macs.Add(known);

        if (macs.Count == 0)
        {
            // 同网段兜底：睡眠网卡多数仍应答 ARP，能反查就不必让用户手填
            var arp = await WolArp.ResolveMacAsync(ep.Address, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(arp))
            {
                macs.Add(arp);
                ep.Mac = arp;
                try { _settings.Save(); } catch { /* ignore */ }
                StatusMessage?.Invoke($"已从 ARP 学到 {label} 的 MAC：{arp}");
            }
        }

        if (macs.Count == 0)
            return WolWakeResult.Fail($"没有 {label} 的 MAC：请先让对端在线一次，或在 MAC 里手填");

        StatusMessage?.Invoke($"正在唤醒 {label}…");
        var send = await WolSender.SendAsync(macs, ep.Address, ct: ct).ConfigureAwait(false);
        if (!send.Ok)
        {
            StatusMessage?.Invoke($"唤醒 {label} 失败：{send.Error}");
            return WolWakeResult.Fail(send.Error ?? "魔术包发送失败");
        }

        AppLog.Info($"唤醒：本机广播 → {label} · {string.Join(",", macs)} · {send.Sent} 包");
        StatusMessage?.Invoke($"已发送 {send.Sent} 个魔术包 → {label}，等待上线…");

        var peerName = string.IsNullOrWhiteSpace(deviceName) ? ep.VerifiedPeerName : deviceName;
        var online = await WaitWakeOnlineAsync(ep, peerName, ct).ConfigureAwait(false);
        return online
            ? WolWakeResult.Success($"已唤醒 {label}，对端已重新上线", send.Sent)
            : WolWakeResult.Success($"已发送 {send.Sent} 个魔术包 → {label}，90 秒内未上线（请检查 BIOS/网卡 WOL 与快速启动）", send.Sent);
    }

    private async Task<WolWakeResult> WakeRelayEndpointAsync(
        ConnectionEndpoint ep,
        string? deviceName,
        CancellationToken ct,
        IReadOnlyList<string>? extraMacs = null)
    {
        var target = ep.ResolveWakeTarget(deviceName);
        var macs = Wol.WolSender.NormalizeMacs(extraMacs);
        if (target is not null)
        {
            foreach (var mac in target.Macs)
            {
                var normalized = MagicPacket.Normalize(mac);
                if (normalized is not null && !macs.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    macs.Add(normalized);
            }
        }

        if (macs.Count == 0 && MagicPacket.Normalize(ep.Mac) is string own) macs.Add(own);

        if (target is null && macs.Count == 0)
            return WolWakeResult.Fail("该服务还没有缓存到设备 MAC：请让目标机上线一次后重试");

        var label = DescribeWakeTarget(ep, target?.Name ?? deviceName);
        var deviceId = target?.Id ?? "";
        string? relayError = null;

        // 换网后 WS 可能已断：先重连再代发，避免误走本机广播
        if (!RelayHub.TryGetClient(ep.Id, out var existing) || existing is not { IsConnected: true })
        {
            try
            {
                using var ensureCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                ensureCts.CancelAfter(TimeSpan.FromSeconds(8));
                var ensured = await RelayHub.EnsureAsync(ep, _settings, ensureCts.Token).ConfigureAwait(false);
                if (!ensured.Ok)
                    relayError = string.IsNullOrWhiteSpace(ensured.Message) ? "信令未连接" : ensured.Message;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException)
            {
                relayError = "信令连接超时";
            }
            catch (Exception ex)
            {
                relayError = ex.Message;
            }
        }

        // 1) 直连信令：本机 WS 直接请服务端在其广播域代发（跨网段主路径）
        if (RelayHub.TryGetClient(ep.Id, out var client) && client is { IsConnected: true })
        {
            StatusMessage?.Invoke($"正在经信令服务唤醒 {label}…");
            var viaRelay = await client!.SendWakeAsync(deviceId, macs, TimeSpan.FromSeconds(12), ct)
                .ConfigureAwait(false);
            if (viaRelay.Ok)
                return await FinishRelayWakeAsync(ep, label, viaRelay, ct).ConfigureAwait(false);
            relayError = viaRelay.Message;
            if (!ep.RegisteredViaRelayNode && macs.Count == 0)
                return viaRelay;
        }

        // 2) 经中继节点代注册：本机没有直连 WS，只能请节点用它持有的代注册会话代发
        if (ep.RegisteredViaRelayNode)
        {
            var node = FindRelayNodeForEndpoint(ep);
            if (string.IsNullOrWhiteSpace(node))
                return WolWakeResult.Fail("没有在线中继节点可代发唤醒（请确认节点机在线）");

            StatusMessage?.Invoke($"正在经中继节点「{node}」转发唤醒 {label}…");
            var requestId = Guid.NewGuid().ToString("N");
            var wait = new TaskCompletionSource<RelayNodeWakeReplyPayload>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _relayNodeWakeWaits[requestId] = wait;
            try
            {
                var req = new RelayNodeWakeRequestPayload
                {
                    RequestId = requestId,
                    EndpointId = ep.Id,
                    ServiceAddress = (ep.Address ?? "").Trim(),
                    DeviceId = deviceId,
                    DeviceName = target?.Name ?? (deviceName ?? ""),
                    Macs = macs.Count > 0 ? macs : null
                };
                if (!await SendToAsync(node, MessageType.RelayNodeWakeRequest, MessageCodec.JsonBytes(req))
                        .ConfigureAwait(false))
                    return WolWakeResult.Fail($"无法经中继节点「{node}」发送唤醒请求");

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                await using var reg = timeout.Token.Register(() => wait.TrySetCanceled(timeout.Token))
                    .ConfigureAwait(false);
                RelayNodeWakeReplyPayload reply;
                try
                {
                    reply = await wait.Task.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return WolWakeResult.Fail("经中继节点唤醒超时");
                }

                if (!reply.Ok)
                    return WolWakeResult.Fail(string.IsNullOrWhiteSpace(reply.Message) ? "中继节点未能发出唤醒包" : reply.Message);

                var relayed = WolWakeResult.Success(
                    string.IsNullOrWhiteSpace(reply.Message) ? $"已由中继节点代发 {reply.Sent} 个魔术包" : reply.Message,
                    reply.Sent);
                return await FinishRelayWakeAsync(ep, label, relayed, ct).ConfigureAwait(false);
            }
            finally
            {
                _relayNodeWakeWaits.TryRemove(requestId, out _);
            }
        }

        // 3) 兜底：仅当目标仍在本机物理网段时才本机广播。跨网后本机广播到不了信令局域网。
        var unicast = target?.CandidateAddresses.FirstOrDefault() ?? ep.Address;
        var host = WolSender.ResolveUnicast(unicast)?.ToString();
        if (string.IsNullOrWhiteSpace(host) || !NicService.IsOnLocalPhysicalSubnet(host))
        {
            return WolWakeResult.Fail(
                string.IsNullOrWhiteSpace(relayError)
                    ? "信令不可用，且目标不在本机局域网，无法代发唤醒"
                    : relayError);
        }

        StatusMessage?.Invoke($"信令不可用，改由本机广播唤醒 {label}…");
        var local = await WolSender.SendAsync(macs, unicast, ct: ct).ConfigureAwait(false);
        if (!local.Ok) return WolWakeResult.Fail(local.Error ?? "魔术包发送失败");
        return await FinishRelayWakeAsync(
            ep, label, WolWakeResult.Success($"已由本机发出 {local.Sent} 个魔术包", local.Sent), ct)
            .ConfigureAwait(false);
    }

    private async Task<WolWakeResult> FinishRelayWakeAsync(
        ConnectionEndpoint ep,
        string label,
        WolWakeResult sent,
        CancellationToken ct)
    {
        AppLog.Info($"唤醒：{label} · {sent.Message} · {sent.Sent} 包");
        StatusMessage?.Invoke($"{sent.Message} → {label}，等待上线…");
        var online = await WaitWakeOnlineAsync(ep, null, ct).ConfigureAwait(false);
        return online
            ? WolWakeResult.Success($"已唤醒 {label}，设备已重新注册", sent.Sent)
            : WolWakeResult.Success($"{sent.Message} → {label}，90 秒内未上线（请检查目标机 WOL 设置与网络）", sent.Sent);
    }

    /// <summary>唤醒后轮询：远程行看对端是否可达，服务行看是否重新出现在设备列表。</summary>
    private async Task<bool> WaitWakeOnlineAsync(ConnectionEndpoint ep, string? peerName, CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(90);
        var deadline = DateTime.UtcNow + timeout;
        var name = (peerName ?? "").Trim();
        while (DateTime.UtcNow < deadline)
        {
            try { await Task.Delay(2000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return false; }

            if (ep.Kind == ConnectionEndpoint.KindRelay)
            {
                var devices = ep.DiscoveredDevices;
                if (devices is { Count: > 0 }
                    && devices.Any(d => d.Online
                        && (name.Length == 0 || string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase))))
                    return true;
                continue;
            }

            if (name.Length > 0)
            {
                try
                {
                    if (IsPeerReachable(name)) return true;
                    await EnsureAdHocPeerAsync(name, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return false; }
                catch { /* 单次失败继续等 */ }
            }
        }

        return false;
    }

    /// <summary>找可为该服务行代发唤醒的在线中继节点（优先本机走过的那台）。</summary>
    private string? FindRelayNodeForEndpoint(ConnectionEndpoint ep)
    {
        var serviceAddress = (ep.Address ?? "").Trim();
        if (serviceAddress.Length == 0) return null;
        foreach (var name in LayoutPeers())
        {
            if (!IsPeerReachable(name)) continue;
            var info = GetPeerRemoteInfo(name);
            if (info is not { IsRelayNode: true }) continue;
            if (RelayNodeProxyHub.SameServiceAddress(info.RelayServiceAddress, serviceAddress))
                return name;
        }

        return null;
    }

    private static string DescribeWakeTarget(ConnectionEndpoint ep, string? deviceName)
    {
        var name = (deviceName ?? "").Trim();
        if (name.Length > 0) return name;
        if (!string.IsNullOrWhiteSpace(ep.VerifiedPeerName)) return ep.VerifiedPeerName.Trim();
        if (!string.IsNullOrWhiteSpace(ep.DisplayName)) return ep.DisplayName.Trim();
        return string.IsNullOrWhiteSpace(ep.Address) ? "目标电脑" : ep.Address.Trim();
    }

    /// <summary>中继节点侧：收到请求方（代注册对端）的唤醒请求，用自己的代注册会话请信令服务代发。</summary>
    private async Task HandleRelayNodeWakeRequestAsync(string peerName, NetMessage msg)
    {
        var req = MessageCodec.DecodeJson<RelayNodeWakeRequestPayload>(msg.Payload);
        if (req == null || string.IsNullOrWhiteSpace(req.RequestId)) return;

        async Task ReplyAsync(WolWakeResult result)
        {
            var reply = new RelayNodeWakeReplyPayload
            {
                RequestId = req.RequestId,
                Ok = result.Ok,
                Sent = result.Sent,
                Message = result.Message
            };
            try
            {
                await SendToAsync(peerName, MessageType.RelayNodeWakeReply, MessageCodec.JsonBytes(reply))
                    .ConfigureAwait(false);
            }
            catch { /* ignore */ }
        }

        if (!IsLayoutPeer(peerName) || !IsPeerReachable(peerName))
        {
            await ReplyAsync(WolWakeResult.Fail("仅接受布局内已连通对端")).ConfigureAwait(false);
            return;
        }

        _settings.EnsureCollections();
        var serviceAddress = (req.ServiceAddress ?? "").Trim();
        var localEp = (_settings.ConnectionEndpoints ?? [])
            .FirstOrDefault(e => e.Kind == ConnectionEndpoint.KindRelay
                                 && e.State == ConnectionEndpoint.StateConnected
                                 && RelayNodeProxyHub.SameServiceAddress(e.Address, serviceAddress));
        if (localEp is null)
        {
            await ReplyAsync(WolWakeResult.Fail("本机未注册该信令服务，无法代发唤醒")).ConfigureAwait(false);
            return;
        }

        var macs = (req.Macs ?? [])
            .Select(MagicPacket.Normalize)
            .Where(m => m is not null)
            .Select(m => m!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // 本机缓存里可能没有 MAC（别人先看到过该设备）：带 deviceId 时让服务端按网卡快照兜底
        if (macs.Count == 0 && string.IsNullOrWhiteSpace(req.DeviceId))
        {
            await ReplyAsync(WolWakeResult.Fail("请求里没有目标 MAC")).ConfigureAwait(false);
            return;
        }

        WolWakeResult result;
        if (!RelayHub.TryGetClient(localEp.Id, out var client) || client is not { IsConnected: true })
        {
            try { await RelayHub.EnsureAsync(localEp, _settings, _cts?.Token ?? CancellationToken.None).ConfigureAwait(false); }
            catch { /* 下面再按是否连上分流 */ }
        }

        if (RelayHub.TryGetClient(localEp.Id, out client) && client is { IsConnected: true })
        {
            result = await client!.SendWakeAsync(req.DeviceId ?? "", macs, TimeSpan.FromSeconds(12),
                _cts?.Token ?? CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            result = await RelayNodeProxy.WakeForPeerAsync(
                peerName, serviceAddress, req.DeviceId ?? "", macs, TimeSpan.FromSeconds(12),
                _cts?.Token ?? CancellationToken.None).ConfigureAwait(false);
        }

        await ReplyAsync(result).ConfigureAwait(false);
    }

    private void HandleRelayNodeWakeReply(NetMessage msg)
    {
        var reply = MessageCodec.DecodeJson<RelayNodeWakeReplyPayload>(msg.Payload);
        if (reply == null || string.IsNullOrWhiteSpace(reply.RequestId)) return;
        if (_relayNodeWakeWaits.TryRemove(reply.RequestId, out var wait))
            wait.TrySetResult(reply);
    }

    private void ApplyViaRelayNodeDeviceList(RelayNodeRegisterReplyPayload reply)
    {
        _settings.EnsureCollections();
        var ep = (_settings.ConnectionEndpoints ?? [])
            .FirstOrDefault(e => string.Equals(e.Id, reply.EndpointId, StringComparison.Ordinal));
        if (ep == null || ep.Kind != ConnectionEndpoint.KindRelay)
            return;

        if (!reply.Ok)
        {
            if (!ep.RegisteredViaRelayNode)
            {
                // 勿动直连已注册行；仅刷新尚未成功的错误文案
                if (ep.State != ConnectionEndpoint.StateConnected)
                {
                    if (!string.IsNullOrWhiteSpace(reply.Message))
                        ep.LastError = reply.Message;
                    ep.State = ConnectionEndpoint.StateError;
                    RaiseConnectionEndpointsChanged();
                }
                return;
            }

            // 中继节点取消：清「中继注册」文案与设备管理中的服务设备
            ep.ClearVerification();
            ep.LastError = string.IsNullOrWhiteSpace(reply.Message)
                ? Helpers.Localization.Loc.T("Net.Status.RelayNodeCancelled")
                : reply.Message;
            ep.LastRttMs = null;
            ep.State = ConnectionEndpoint.StateError;
            try { _settings.Save(); } catch { /* ignore */ }
            RaiseConnectionEndpointsChanged();
            return;
        }

        var deviceId = _settings.EnsureRelayDeviceId();
        var room = (reply.Devices ?? [])
            .Where(d => !string.IsNullOrWhiteSpace(d.Name))
            .Where(d => !string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase))
            .Select(RelayClient.ToDiscoveredDevice)
            .ToList();
        var devices = FilterServiceDiscoveredDevices(room);

        ep.LastError = "";
        if (reply.RttMs is int ms) ep.LastRttMs = ms;
        ep.DiscoveredDevices = devices;
        ep.ApplyRoomSnapshot(room);
        ep.RegisteredViaRelayNode = true;
        ep.State = ConnectionEndpoint.StateConnected;
        RaiseConnectionEndpointsChanged();
    }

    private async Task CompleteInboundHandshakeAsync(PeerSession session, NetMessage msg)
    {
        if (session.Authenticated) return;

        var hs = MessageCodec.DecodeJson<HandshakePayload>(msg.Payload);
        if (hs == null || string.IsNullOrWhiteSpace(hs.MachineName))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (!ValidateKey(hs.SecurityKey))
        {
            ReportKeyMismatch(hs.MachineName);
            await SendHandshakeRejectAsync(session, "key").ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (SignalingServerIdentity.IsHandshakeServer(hs.Platform, hs.DeviceClass)
            || SignalingServerIdentity.IsServerName(hs.MachineName))
        {
            SignalingServerIdentity.RememberServerName(hs.MachineName);
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        _discovery.NotePeerDeviceClass(hs.MachineName, hs.DeviceClass, hs.Platform);

        // 刷新发现 / 连接配置探测：只回身份，不建链、不占布局
        if (hs.ProbeOnly && hs.Channel == PeerChannel.Control)
        {
            var probeAck = MessageCodec.EncodeJson(MessageType.HandshakeAck, LocalPeerIdentity.Enrich(new HandshakePayload
            {
                MachineName = LocalMachine,
                SecurityKey = _settings.SecurityKey,
                LocalIp = AdvertisedLocalIp,
                Channel = PeerChannel.Control,
                IsReply = true,
                ProbeOnly = true
            }));
            await session.SendRawAndWaitAsync(probeAck).ConfigureAwait(false);
            RememberPeerAddress(hs.MachineName, session.PeerIp, hs.LocalIp, hs.DeviceId);
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        // 中继管道从本机回环接入，对端真实地址不在同网段时仍应完成握手
        if (_settings.SameSubnetOnly && !IsLocalSocket(session.PeerIp))
        {
            var nic = NicService.ResolvePreferred(_settings.PreferredNicId, _settings.PreferredLocalIp);
            if (nic != null && !string.IsNullOrEmpty(hs.LocalIp) &&
                !NicService.SameSubnet(nic.IPv4, nic.SubnetMask, hs.LocalIp))
            {
                await session.DisposeAsync().ConfigureAwait(false);
                return;
            }
        }

        var isBulk = hs.Channel == PeerChannel.Bulk;
        var isMedia = hs.Channel == PeerChannel.Media;
        var isAudio = hs.Channel == PeerChannel.Audio;
        var isAux = isBulk || isMedia || isAudio;

        // 不论是否加入布局，只要握手合法就先把对端地址学进发现表：
        // 多网卡/虚拟网卡导致 UDP 单向可达时，设备管理仍能列出真实存在的电脑。
        RememberPeerAddress(hs.MachineName, session.PeerIp, hs.LocalIp, hs.DeviceId);

        // 布局成员 / 临时投影保活 / 布局加入请求；禁止无关主机入站占槽
        // bulk 不得触发布局加入；临时投影不写布局
        // AdHocConnect：仅放行本次握手，不写入 _adHocPeers（保活由发起方 EnsureAdHoc 负责），
        // 否则停投后本机 MaintainLoop 仍会经中继拨回对端。
        var configured = ConfiguredPeers().Contains(hs.MachineName, StringComparer.OrdinalIgnoreCase);
        // 本机已把对端标成临时投影：对端回拨不必再带 AdHocConnect，否则信令发现的电脑会被判成未授权。
        var alreadyAdHoc = IsAdHocPeer(hs.MachineName);
        if (!configured && (hs.AdHocConnect || alreadyAdHoc))
        {
            configured = true;
            if (!isAux && hs.AdHocConnect && !alreadyAdHoc)
                StatusMessage?.Invoke($"已接受临时连接 ← {hs.MachineName}（投影/直连，不进布局）");
        }
        if (!configured && !isAux && hs.RequestLayoutJoin && TryAcceptLayoutJoin != null)
        {
            if (TryAcceptLayoutJoin(hs.MachineName))
                configured = true;
            else
            {
                await SendHandshakeRejectAsync(session, "full").ConfigureAwait(false);
                await session.DisposeAsync().ConfigureAwait(false);
                return;
            }
        }
        if (!configured)
        {
            StatusMessage?.Invoke($"未授权主机尝试连接: {hs.MachineName}");
            await SendHandshakeRejectAsync(session, "layout").ConfigureAwait(false);
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        // bulk / media 入站：本机也须具备对应能力（否则对端不应发该 Channel）
        if (isBulk && !LocalPeerIdentity.Caps.Contains(PeerCaps.BulkTransfer, StringComparer.OrdinalIgnoreCase))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (isMedia && !LocalPeerIdentity.Caps.Contains(PeerCaps.MediaChannel, StringComparer.OrdinalIgnoreCase))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        if (isAudio && !LocalPeerIdentity.Caps.Contains(PeerCaps.AudioChannel, StringComparer.OrdinalIgnoreCase))
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        var link = GetOrAddLink(hs.MachineName, hs.DeviceId);
        // 先确认同向槽位空闲再应答。先应答再丢弃会让对端以为连上了，马上又发现套接字被关，投影通道就会反复重建。
        var occupied = isAudio ? link.InboundAudio
            : isMedia ? link.InboundMedia
            : isBulk ? link.InboundBulk
            : link.Inbound;
        if (occupied is { IsAlive: true, Authenticated: true })
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return;
        }

        var ackChannel = isAudio ? PeerChannel.Audio
            : isMedia ? PeerChannel.Media
            : isBulk ? PeerChannel.Bulk
            : PeerChannel.Control;
        var ack = MessageCodec.EncodeJson(MessageType.HandshakeAck, AttachReachablePeers(LocalPeerIdentity.Enrich(new HandshakePayload
        {
            MachineName = LocalMachine,
            SecurityKey = _settings.SecurityKey,
            LocalIp = AdvertisedLocalIp,
            Channel = ackChannel,
            IsReply = true
        })));
        await session.SendRawAsync(ack).ConfigureAwait(false);
        var remote = PeerRemoteInfo.FromHandshake(hs);
        session.SetPeerIdentity(hs.MachineName, remote, isBulkChannel: isBulk, isMediaChannel: isMedia,
            isAudioChannel: isAudio);
        if (isBulk)
        {
            if (!await link.SetInboundBulkAsync(session).ConfigureAwait(false))
            {
                UnwireSession(session);
                await session.DisposeAsync().ConfigureAwait(false);
                return;
            }

            link.UpdateRemoteInfo(remote);
            PromoteLink(link);
            RememberPeerAddress(hs.MachineName, session.PeerIp, hs.LocalIp, hs.DeviceId);
            StatusMessage?.Invoke($"已接受文件传输通道 ← {hs.MachineName}");
        }
        else if (isMedia)
        {
            if (!await link.SetInboundMediaAsync(session).ConfigureAwait(false))
            {
                UnwireSession(session);
                await session.DisposeAsync().ConfigureAwait(false);
                return;
            }

            link.UpdateRemoteInfo(remote);
            PromoteLink(link);
            RememberPeerAddress(hs.MachineName, session.PeerIp, hs.LocalIp, hs.DeviceId);
            StatusMessage?.Invoke($"已接受投影画面通道 ← {hs.MachineName}");
        }
        else if (isAudio)
        {
            if (!await link.SetInboundAudioAsync(session).ConfigureAwait(false))
            {
                UnwireSession(session);
                await session.DisposeAsync().ConfigureAwait(false);
                return;
            }

            link.UpdateRemoteInfo(remote);
            PromoteLink(link);
            RememberPeerAddress(hs.MachineName, session.PeerIp, hs.LocalIp, hs.DeviceId);
            StatusMessage?.Invoke($"已接受投影声音通道 ← {hs.MachineName}");
        }
        else
        {
            if (!await link.SetInboundAsync(session).ConfigureAwait(false))
            {
                UnwireSession(session);
                await session.DisposeAsync().ConfigureAwait(false);
                return;
            }

            link.UpdateRemoteInfo(remote);
            PromoteLink(link);
            // 对端已主动连上：解除该对端的自动拨号暂停，否则会一直显示暂停且不再回拨
            ClearOutboundPause(hs.MachineName);
            RememberPeerAddress(hs.MachineName, session.PeerIp, hs.LocalIp, hs.DeviceId);
            AbsorbPeerLanEpochs(hs.MachineName, remote.LanEpochIds);
            NotifyLink(hs.MachineName, link);
            StatusMessage?.Invoke(string.Format(
                Helpers.Localization.Loc.T("Status.Inbound"), hs.MachineName) + $" · {remote}");

            // 立刻尝试回拨，缩短「仅入站」窗口（MaintainLoop 最多再等 ~2s）
            var reverseCt = _cts?.Token ?? CancellationToken.None;
            _ = EnsureOutboundAsync(hs.MachineName, reverseCt);
            if (remote.IsRelayNode)
                ScheduleRetryFailedRelayViaNodes();
            if (RemoteAdvertisesBulk(remote))
                _ = EnsureOutboundBulkAsync(hs.MachineName, reverseCt);
            if (RemoteAdvertisesMedia(remote))
                _ = EnsureOutboundMediaAsync(hs.MachineName, reverseCt);
            if (RemoteAdvertisesAudio(remote))
                _ = EnsureOutboundAudioAsync(hs.MachineName, reverseCt);
        }
    }

    private async void OnSessionDisconnected(PeerSession session, Exception? ex)
    {
        if (!session.IsBulkChannel && !session.IsMediaChannel && !session.IsAudioChannel)
        {
            var dir = session.IsOutbound ? "出站" : "入站";
            var peer = string.IsNullOrWhiteSpace(session.PeerName) ? session.PeerIp : session.PeerName;
            var reason = ex == null ? "对端关闭或正常收尾" : $"{ex.GetType().Name}: {ex.Message}";
            AppLog.Info($"控制会话断开 {peer} {dir}：{reason}");
        }

        UnwireSession(session);
        var sessionKey = !string.IsNullOrEmpty(session.PeerIdKey) ? session.PeerIdKey : session.PeerName;
        if (!TryGetLink(sessionKey, out var link) && !string.IsNullOrEmpty(session.PeerName))
            TryGetLink(session.PeerName, out link);
        if (link != null)
        {
            await link.RemoveSessionAsync(session).ConfigureAwait(false);
            NotifyLink(sessionKey, link);
            if (!link.ControlAlive)
            {
                try { await RelayNodeProxy.ReleasePeerAsync(sessionKey).ConfigureAwait(false); }
                catch { /* ignore */ }
            }
        }

        await session.DisposeAsync().ConfigureAwait(false);
    }

    private void NotifyLink(string name, PeerLink link)
    {
        var outbound = link.Outbound is { IsAlive: true };
        var inbound = link.Inbound is { IsAlive: true };
        // 事件必须带上显示名：布局卡片按机器名匹配，链路键是 dev:{id} 时用键发布会一条都刷不到，
        // 表现就是「实际已双向连通，卡片却一直显示未连接」。这里只读链路自带的名字，不回调可能加锁的解析。
        var display = (link.Name ?? "").Trim();
        if (display.Length == 0)
            display = PeerId.IsDeviceKey(name) ? PeerId.DeviceIdOf(name) : name;
        if (string.IsNullOrWhiteSpace(display)) display = name;

        if (outbound || inbound)
        {
            ClearOutboundPause(name);
            if (!string.Equals(display, name, StringComparison.OrdinalIgnoreCase))
                ClearOutboundPause(display);
        }

        PeerLinkChanged?.Invoke(display, outbound, inbound);
        // 仍按原键发一次：部分订阅方（同步/传输）按身份键登记
        if (!string.Equals(display, name, StringComparison.OrdinalIgnoreCase))
            PeerLinkChanged?.Invoke(name, outbound, inbound);
        // 邻居变化后刷新 ReachablePeers，供对端投影 Sink 过滤
        ScheduleReachablePeersBroadcast();
    }

    private bool IsLayoutJoinArmed(string peerName)
    {
        if (!_layoutJoinUntil.TryGetValue(peerName, out var until)) return false;
        if (Environment.TickCount64 <= until) return true;
        _layoutJoinUntil.TryRemove(peerName, out _);
        return false;
    }

    private void ReportKeyMismatch(string peerName)
    {
        var now = Environment.TickCount64;
        if (_keyMismatchNotice.TryGetValue(peerName, out var last) && now - last < 8000)
            return;
        _keyMismatchNotice[peerName] = now;
        StatusMessage?.Invoke($"与 {peerName} 的安全密钥不一致，无法连接");
    }

    private static async Task SendHandshakeRejectAsync(PeerSession session, string reason)
    {
        var reject = MessageCodec.EncodeJson(MessageType.HandshakeAck, new HandshakePayload
        {
            MachineName = LocalPeerIdentity.MachineName,
            RejectReason = reason,
            IsReply = true
        });
        try { await session.SendRawAndWaitAsync(reject).ConfigureAwait(false); }
        catch { /* 对端已断开 */ }
    }

    private bool ValidateKey(string? key)
        => !string.IsNullOrEmpty(key) &&
           string.Equals(key.Trim(), _settings.SecurityKey.Trim(), StringComparison.Ordinal);

    private void RememberPeerAddress(string peerName, string? socketIp, string? advertisedIp, string? deviceId = null)
    {
        if (SignalingServerIdentity.IsServerName(peerName))
            return;
        var observed = DiscoveryService.IsUsableLanIpv4(socketIp) ? socketIp : null;
        var advertised = DiscoveryService.IsUsableLanIpv4(advertisedIp) ? advertisedIp : observed;
        if (string.IsNullOrWhiteSpace(advertised)) return;

        // 对端可能把虚拟网卡（vEthernet / WSL / VPN 等 172.x）当成自己的宣告地址。
        // 实测来源地址在本机物理网段、而它自报的地址不在时，以实测地址为主路径。
        if (!string.IsNullOrWhiteSpace(observed)
            && !string.Equals(observed, advertised, StringComparison.OrdinalIgnoreCase)
            && PeerNetworkPaths.IsPeerDirectPhysicalLanHost(observed)
            && !PeerNetworkPaths.IsPeerDirectPhysicalLanHost(advertised))
        {
            advertised = observed;
        }

        PeerSession? physicalSession = null;
        if (TryGetLink(peerName, out var live))
        {
            physicalSession = LinkSessions(live)
                .FirstOrDefault(s => s != null && IsPhysicalLanSession(s));
        }

        // 物理到达只认实测 socket：对端自报的局域网地址即使还在 ARP 表里，
        // 也不能把组网入站改记成本地，否则设备管理会在「无线本地」和「服务/虚拟」之间来回跳。
        var socketIsOverlay = PeerNetworkPaths.IsOverlayIp(observed);
        if (socketIsOverlay
            && !string.IsNullOrWhiteSpace(observed)
            && !string.Equals(observed, advertised, StringComparison.OrdinalIgnoreCase))
        {
            advertised = observed;
        }

        var physical = physicalSession != null
                       || (!socketIsOverlay && PeerNetworkPaths.IsPeerDirectPhysicalLanHost(observed));
        var origin = physical
            ? DiscoveryOrigin.Lan
            : DiscoveryService.ClassifyNonLanOrigin(observed ?? advertised, NicService.PacketArrivalKind.Unknown);
        var localArrival = NicService.PacketArrivalKind.Unknown;
        if (physicalSession != null)
        {
            var medium = NicService.MediumOfLocalIp(physicalSession.LocalIp);
            localArrival = medium == NicService.LocalMedium.Wireless
                ? NicService.PacketArrivalKind.Wireless
                : medium == NicService.LocalMedium.Wired
                    ? NicService.PacketArrivalKind.Wired
                    : NicService.PacketArrivalKind.Unknown;
        }

        // 组网握手被布局拒绝时也要留下对端，避免 8 秒 prune 后从设备管理消失
        var stickySeconds = !physical && (socketIsOverlay || origin == DiscoveryOrigin.Virtual) ? 60 : 0;
        _discovery.RememberPeer(peerName, advertised!, _settings.TcpPort, observed,
            stickySeconds: stickySeconds, origin: origin, physicalArrival: physical, localArrival: localArrival,
            deviceId: deviceId);
    }

    private static async Task<NetMessage?> WaitMessageAsync(
        PeerSession session, MessageType type, TimeSpan timeout, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<NetMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Handler(PeerSession s, NetMessage m)
        {
            if (m.Type == type)
                tcs.TrySetResult(m);
        }

        session.MessageReceived += Handler;
        try
        {
            // 用 WhenAny 代替 CancelAfter，避免调试器刷 TaskCanceledException
            var delayTask = Task.Delay(timeout, ct);
            var completed = await Task.WhenAny(tcs.Task, delayTask).ConfigureAwait(false);
            if (completed == tcs.Task && tcs.Task.IsCompletedSuccessfully)
                return tcs.Task.Result;
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            session.MessageReceived -= Handler;
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private sealed class PeerLink
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private string _name;

        /// <summary>链路键（PeerId）：<c>dev:{deviceId}</c>，旧端回退机器名。</summary>
        public string PeerIdKey { get; private set; }

        /// <summary>显示名（机器名）。同名多台时可以相同，不参与判重。</summary>
        public string Name => _name;

        /// <summary>对端宣告的设备 Id；未认证/旧端为空。</summary>
        public string DeviceId => (RemoteInfo?.DeviceId ?? "").Trim();

        public PeerSession? Outbound { get; private set; }
        public PeerSession? Inbound { get; private set; }
        public PeerSession? OutboundBulk { get; private set; }
        public PeerSession? InboundBulk { get; private set; }
        public PeerSession? OutboundMedia { get; private set; }
        public PeerSession? InboundMedia { get; private set; }
        public PeerSession? OutboundAudio { get; private set; }
        public PeerSession? InboundAudio { get; private set; }
        public PeerRemoteInfo RemoteInfo { get; private set; } = new();
        public bool AnyAlive => ControlAlive || BulkAlive || MediaAlive || AudioAlive;
        public bool ControlAlive => Outbound is { IsAlive: true } || Inbound is { IsAlive: true };
        public bool BulkAlive => OutboundBulk is { IsAlive: true } || InboundBulk is { IsAlive: true };
        public bool MediaAlive => OutboundMedia is { IsAlive: true } || InboundMedia is { IsAlive: true };
        public bool AudioAlive => OutboundAudio is { IsAlive: true } || InboundAudio is { IsAlive: true };

        /// <summary>
        /// 对端实测 IP（socket 对端端点，握手后即已知）。同名多台各取自己这条链路，
        /// 不读发现表——发现表按名字索引，同名时永远只会返回第一台。
        /// </summary>
        public string RemoteIp
        {
            get
            {
                var ip = Outbound is { IsAlive: true } o ? o.PeerIp : "";
                if (string.IsNullOrEmpty(ip) && Inbound is { IsAlive: true } i) ip = i.PeerIp;
                if (string.IsNullOrEmpty(ip)) ip = Outbound?.PeerIp ?? Inbound?.PeerIp ?? "";
                if (string.IsNullOrEmpty(ip)) ip = OutboundBulk?.PeerIp ?? InboundBulk?.PeerIp ?? "";
                if (string.IsNullOrEmpty(ip)) ip = OutboundMedia?.PeerIp ?? InboundMedia?.PeerIp ?? "";
                if (string.IsNullOrEmpty(ip)) ip = OutboundAudio?.PeerIp ?? InboundAudio?.PeerIp ?? "";
                return ip ?? "";
            }
        }

        /// <summary>最近一次收到对端消息的时间，用于「同名多条链路」时挑最活跃的一条。</summary>
        public DateTime LastActivityUtc
        {
            get
            {
                var a = Outbound?.LastRecvUtc ?? DateTime.MinValue;
                var b = Inbound?.LastRecvUtc ?? DateTime.MinValue;
                var c = OutboundBulk?.LastRecvUtc ?? DateTime.MinValue;
                var d = InboundBulk?.LastRecvUtc ?? DateTime.MinValue;
                var e = OutboundMedia?.LastRecvUtc ?? DateTime.MinValue;
                var f = InboundMedia?.LastRecvUtc ?? DateTime.MinValue;
                var g = OutboundAudio?.LastRecvUtc ?? DateTime.MinValue;
                var h = InboundAudio?.LastRecvUtc ?? DateTime.MinValue;
                var ab = a > b ? a : b;
                var cd = c > d ? c : d;
                var ef = e > f ? e : f;
                var gh = g > h ? g : h;
                var bulkOrCtrl = ab > cd ? ab : cd;
                var mediaOrAux = bulkOrCtrl > ef ? bulkOrCtrl : ef;
                return mediaOrAux > gh ? mediaOrAux : gh;
            }
        }

        public PeerLink(string peerIdKey, string name)
        {
            PeerIdKey = peerIdKey;
            _name = name;
        }

        public void Rename(string name)
        {
            var v = (name ?? "").Trim();
            if (v.Length > 0) _name = v;
        }

        /// <summary>升级链路键（按名字登记 → <c>dev:</c>）。</summary>
        public void Rebind(string peerIdKey) => PeerIdKey = peerIdKey;

        public void UpdateRemoteInfo(PeerRemoteInfo info) => RemoteInfo = info;

        public Task<bool> SetOutboundAsync(PeerSession session)
            => SetLiveSlotAsync(() => Outbound, s => Outbound = s, session);

        public Task<bool> SetInboundAsync(PeerSession session)
            => SetLiveSlotAsync(() => Inbound, s => Inbound = s, session);

        public Task<bool> SetOutboundBulkAsync(PeerSession session)
            => SetLiveSlotAsync(() => OutboundBulk, s => OutboundBulk = s, session);

        public Task<bool> SetInboundBulkAsync(PeerSession session)
            => SetLiveSlotAsync(() => InboundBulk, s => InboundBulk = s, session);

        public Task<bool> SetOutboundMediaAsync(PeerSession session)
            => SetLiveSlotAsync(() => OutboundMedia, s => OutboundMedia = s, session);

        public Task<bool> SetInboundMediaAsync(PeerSession session)
            => SetLiveSlotAsync(() => InboundMedia, s => InboundMedia = s, session);

        public Task<bool> SetOutboundAudioAsync(PeerSession session)
            => SetLiveSlotAsync(() => OutboundAudio, s => OutboundAudio = s, session);

        public Task<bool> SetInboundAudioAsync(PeerSession session)
            => SetLiveSlotAsync(() => InboundAudio, s => InboundAudio = s, session);

        /// <summary>
        /// 槽里已有仍在跑的认证会话时保留旧连接。对端周期性重拨若把活套接字 Dispose 掉，
        /// 画面和声音会一起断续。半死连接由心跳超时拆掉后再接受新连接。
        /// </summary>
        private async Task<bool> SetLiveSlotAsync(
            Func<PeerSession?> get, Action<PeerSession?> set, PeerSession session)
        {
            PeerSession? stale = null;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var existing = get();
                if (ReferenceEquals(existing, session))
                    return true;
                if (existing is { IsAlive: true, Authenticated: true })
                    return false;
                stale = existing;
                set(session);
            }
            finally { _gate.Release(); }

            if (stale != null)
                await stale.DisposeAsync().ConfigureAwait(false);
            return true;
        }

        public async Task RemoveSessionAsync(PeerSession session)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (ReferenceEquals(Outbound, session)) Outbound = null;
                if (ReferenceEquals(Inbound, session)) Inbound = null;
                if (ReferenceEquals(OutboundBulk, session)) OutboundBulk = null;
                if (ReferenceEquals(InboundBulk, session)) InboundBulk = null;
                if (ReferenceEquals(OutboundMedia, session)) OutboundMedia = null;
                if (ReferenceEquals(InboundMedia, session)) InboundMedia = null;
                if (ReferenceEquals(OutboundAudio, session)) OutboundAudio = null;
                if (ReferenceEquals(InboundAudio, session)) InboundAudio = null;
            }
            finally { _gate.Release(); }
        }

        /// <summary>摘走全部会话并清空本链路，由调用方负责接管或关闭（合并链路时用）。</summary>
        public async Task<PeerSession?[]> DetachSessionsAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var all = new[]
                {
                    Outbound, Inbound, OutboundBulk, InboundBulk, OutboundMedia, InboundMedia,
                    OutboundAudio, InboundAudio
                };
                Outbound = null;
                Inbound = null;
                OutboundBulk = null;
                InboundBulk = null;
                OutboundMedia = null;
                InboundMedia = null;
                OutboundAudio = null;
                InboundAudio = null;
                return all;
            }
            finally { _gate.Release(); }
        }

        /// <summary>
        /// 按槽位接管会话（0 出站 / 1 入站 / 2 出站 bulk / 3 入站 bulk / 4 出站画面 / 5 入站画面 / 6 出站声音 / 7 入站声音）。
        /// 该槽已有活会话时返回 false，由调用方把这条多余的会话关掉。
        /// </summary>
        public async Task<bool> AdoptAsync(int slot, PeerSession session)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                switch (slot)
                {
                    case 0 when Outbound is null || !Outbound.IsAlive:
                        Outbound = session;
                        return true;
                    case 1 when Inbound is null || !Inbound.IsAlive:
                        Inbound = session;
                        return true;
                    case 2 when OutboundBulk is null || !OutboundBulk.IsAlive:
                        OutboundBulk = session;
                        return true;
                    case 3 when InboundBulk is null || !InboundBulk.IsAlive:
                        InboundBulk = session;
                        return true;
                    case 4 when OutboundMedia is null || !OutboundMedia.IsAlive:
                        OutboundMedia = session;
                        return true;
                    case 5 when InboundMedia is null || !InboundMedia.IsAlive:
                        InboundMedia = session;
                        return true;
                    case 6 when OutboundAudio is null || !OutboundAudio.IsAlive:
                        OutboundAudio = session;
                        return true;
                    case 7 when InboundAudio is null || !InboundAudio.IsAlive:
                        InboundAudio = session;
                        return true;
                    default:
                        return false;
                }
            }
            finally { _gate.Release(); }
        }

        public async Task SendAsync(MessageType type, byte[]? payload)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            PeerSession? primary;
            PeerSession? secondary;
            try
            {
                var a = Outbound is { IsAlive: true } ? Outbound : null;
                var b = Inbound is { IsAlive: true } ? Inbound : null;
                if (a != null && b != null)
                {
                    if (a.LastRecvUtc >= b.LastRecvUtc) { primary = a; secondary = b; }
                    else { primary = b; secondary = a; }
                }
                else
                {
                    primary = a ?? b;
                    secondary = null;
                }
            }
            finally { _gate.Release(); }

            if (primary == null)
                throw new IOException("无可用连接");

            try
            {
                await primary.SendAsync(type, payload).ConfigureAwait(false);
            }
            catch (Exception) when (secondary != null)
            {
                await secondary.SendAsync(type, payload).ConfigureAwait(false);
            }
        }

        public async Task SendBulkAsync(MessageType type, byte[]? payload)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            PeerSession? primary;
            PeerSession? secondary;
            try
            {
                var a = OutboundBulk is { IsAlive: true } ? OutboundBulk : null;
                var b = InboundBulk is { IsAlive: true } ? InboundBulk : null;
                if (a != null && b != null)
                {
                    if (a.LastRecvUtc >= b.LastRecvUtc) { primary = a; secondary = b; }
                    else { primary = b; secondary = a; }
                }
                else
                {
                    primary = a ?? b;
                    secondary = null;
                }
            }
            finally { _gate.Release(); }

            if (primary == null)
                throw new IOException("无可用文件传输连接");

            try
            {
                await primary.SendAsync(type, payload).ConfigureAwait(false);
            }
            catch (Exception) when (secondary != null)
            {
                await secondary.SendAsync(type, payload).ConfigureAwait(false);
            }
        }

        public async Task SendMediaAsync(MessageType type, byte[]? payload)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            PeerSession? primary;
            PeerSession? secondary;
            try
            {
                var a = OutboundMedia is { IsAlive: true } ? OutboundMedia : null;
                var b = InboundMedia is { IsAlive: true } ? InboundMedia : null;
                if (a != null && b != null)
                {
                    if (a.LastRecvUtc >= b.LastRecvUtc) { primary = a; secondary = b; }
                    else { primary = b; secondary = a; }
                }
                else
                {
                    primary = a ?? b;
                    secondary = null;
                }
            }
            finally { _gate.Release(); }

            if (primary == null)
                throw new IOException("无可用投影画面通道");

            try
            {
                await primary.SendAsync(type, payload).ConfigureAwait(false);
            }
            catch (Exception) when (secondary != null)
            {
                await secondary.SendAsync(type, payload).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 声音写到所有已认证声音套接字。只写入站时，入站假活会把包吞掉；对端按序号丢掉重复包。
        /// </summary>
        public async Task SendAudioAsync(MessageType type, byte[]? payload)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            PeerSession? outbound;
            PeerSession? inbound;
            try
            {
                outbound = OutboundAudio is { IsAlive: true, Authenticated: true } ? OutboundAudio : null;
                inbound = InboundAudio is { IsAlive: true, Authenticated: true } ? InboundAudio : null;
            }
            finally { _gate.Release(); }

            if (outbound == null && inbound == null)
                throw new IOException("无可用投影声音通道");

            var sent = false;
            Exception? last = null;
            if (outbound != null)
            {
                try
                {
                    await outbound.SendAsync(type, payload).ConfigureAwait(false);
                    sent = true;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }

            if (inbound != null && !ReferenceEquals(outbound, inbound))
            {
                try
                {
                    await inbound.SendAsync(type, payload).ConfigureAwait(false);
                    sent = true;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }

            if (!sent)
                throw last ?? new IOException("无可用投影声音通道");
        }

        public void SendLatest(MessageType type, byte[]? payload)
            => SendLatestOn(Outbound, Inbound, type, payload);

        public void SendLatestBulk(MessageType type, byte[]? payload)
            => SendLatestOn(OutboundBulk, InboundBulk, type, payload);

        /// <summary>
        /// 投影画面发到所有已认证媒体通道。只写入站时，入站套接字假活会把帧吞掉，对端播放器一直等待。
        /// 双通道都活着时对端可能收到重复帧，从机槽位只留最新/未取走的关键帧。
        /// </summary>
        public bool SendLatestMedia(MessageType type, byte[]? payload)
        {
            var outbound = OutboundMedia is { IsAlive: true, Authenticated: true } ? OutboundMedia : null;
            var inbound = InboundMedia is { IsAlive: true, Authenticated: true } ? InboundMedia : null;
            if (outbound == null && inbound == null)
                return false;

            outbound?.SendLatest(type, payload);
            if (inbound != null && !ReferenceEquals(outbound, inbound))
                inbound.SendLatest(type, payload);
            return true;
        }

        private static void SendLatestOn(PeerSession? outbound, PeerSession? inbound, MessageType type, byte[]? payload)
        {
            var a = outbound is { IsAlive: true } ? outbound : null;
            var b = inbound is { IsAlive: true } ? inbound : null;
            // 优先入站回写：远程影子投影常见「仅对端连入本机」，出站 bulk 虽 Alive 但大帧发不出
            var primary = b ?? a;
            primary?.SendLatest(type, payload);
        }

        public async Task HeartbeatAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            PeerSession?[] sessions;
            try
            {
                sessions =
                [
                    Outbound, Inbound, OutboundBulk, InboundBulk, OutboundMedia, InboundMedia,
                    OutboundAudio, InboundAudio
                ];
            }
            finally { _gate.Release(); }

            var auxAlive = OutboundBulk is { IsAlive: true, Authenticated: true }
                           || InboundBulk is { IsAlive: true, Authenticated: true }
                           || OutboundMedia is { IsAlive: true, Authenticated: true }
                           || InboundMedia is { IsAlive: true, Authenticated: true }
                           || OutboundAudio is { IsAlive: true, Authenticated: true }
                           || InboundAudio is { IsAlive: true, Authenticated: true };
            foreach (var s in sessions)
            {
                if (s is not { IsAlive: true, Authenticated: true }) continue;

                // 画面、声音或文件还在辅助通道上时，控制面暂时没有新包也不能拆。
                if (!s.IsBulkChannel && !s.IsMediaChannel && !s.IsAudioChannel && auxAlive)
                    continue;

                // 大块/画面/声音传输中心跳可能排在分块之后；用收发活动时间 + 更宽超时。
                // 控制面仍只看收包：本机一直在发不能掩盖对端已不再回话。
                var paced = s.IsPacedChannel;
                var idleLimitSec = paced ? 90 : 12;
                var lastActivity = paced && s.LastSendUtc > s.LastRecvUtc
                    ? s.LastSendUtc
                    : s.LastRecvUtc;
                if ((DateTime.UtcNow - lastActivity).TotalSeconds > idleLimitSec)
                {
                    await s.DisposeAsync().ConfigureAwait(false);
                    continue;
                }

                try { await s.SendAsync(MessageType.Heartbeat).ConfigureAwait(false); }
                catch { /* ignore */ }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Outbound != null) await Outbound.DisposeAsync().ConfigureAwait(false);
                if (Inbound != null) await Inbound.DisposeAsync().ConfigureAwait(false);
                if (OutboundBulk != null) await OutboundBulk.DisposeAsync().ConfigureAwait(false);
                if (InboundBulk != null) await InboundBulk.DisposeAsync().ConfigureAwait(false);
                if (OutboundMedia != null) await OutboundMedia.DisposeAsync().ConfigureAwait(false);
                if (InboundMedia != null) await InboundMedia.DisposeAsync().ConfigureAwait(false);
                if (OutboundAudio != null) await OutboundAudio.DisposeAsync().ConfigureAwait(false);
                if (InboundAudio != null) await InboundAudio.DisposeAsync().ConfigureAwait(false);
                Outbound = null;
                Inbound = null;
                OutboundBulk = null;
                InboundBulk = null;
                OutboundMedia = null;
                InboundMedia = null;
                OutboundAudio = null;
                InboundAudio = null;
            }
            finally { _gate.Release(); }
        }
    }
}
