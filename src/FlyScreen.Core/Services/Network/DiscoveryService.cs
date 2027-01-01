using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using FlyScreen.Models;

namespace FlyScreen.Services.Network;

public sealed class DiscoveredPeer
{
    public string MachineName { get; set; } = "";

    /// <summary>
    /// 对端设备唯一 Id（32 位 hex，发现包新增字段；旧端为空）。
    /// 机器名会重复（同名两台电脑），判重必须以它为准，其次 MAC，最后才用「名字 + IP」。
    /// </summary>
    public string DeviceId { get; set; } = "";

    /// <summary>对端宣告的 IPv4。</summary>
    public string Ip { get; set; } = "";
    /// <summary>实际收到 UDP 的来源 IPv4（回连优先用它）。</summary>
    public string ObservedIp { get; set; } = "";
    public int TcpPort { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    /// <summary>探测学入的条目在此之前不因 UDP 静默被 prune（Tailscale 无广播时保活）。</summary>
    public DateTime StickyUntilUtc { get; set; }

    /// <summary>
    /// 发现来源：0=局域网广播 1=连接配置「远程」探测 2=中转/信令服务宣告。
    /// 与 <see cref="Models.DeviceInventoryItem"/> 的 Kind 对齐。
    /// </summary>
    public int Origin { get; set; } = DiscoveryOrigin.Lan;

    /// <summary>
    /// 与主地址不同的另一条仍存活路径（如物理网与蒲公英并存）。
    /// 设备管理应拆成两行，而不是来回改写主地址。
    /// </summary>
    public string AlternateIp { get; set; } = "";
    public string AlternateObservedIp { get; set; } = "";
    public int AlternateTcpPort { get; set; }
    public int AlternateOrigin { get; set; } = DiscoveryOrigin.Lan;
    public DateTime AlternateLastSeenUtc { get; set; }

    /// <summary>
    /// 本机实际观测到的发现通道集合（可多条并存，不再用单一 Origin 互相覆盖）。
    /// 取值见 <see cref="Models.DeviceChannelKind"/>。
    /// </summary>
    public int[] Channels { get; set; } = [];

    /// <summary>对端在 UDP 宣告中携带的广播域世代 Id（旧端为空）。</summary>
    public List<string> LanEpochIds { get; set; } = [];

    /// <summary>最近一次在本机有线口收到该对端发现包的时间；虚拟网转发不得写入。</summary>
    public DateTime WiredLastSeenUtc { get; set; }

    /// <summary>最近一次在本机无线口收到该对端发现包的时间；虚拟网转发不得写入。</summary>
    public DateTime WirelessLastSeenUtc { get; set; }

    public bool HasRecentWiredArrival
        => WiredLastSeenUtc != default
           && (DateTime.UtcNow - WiredLastSeenUtc).TotalSeconds <= 8;

    public bool HasRecentWirelessArrival
        => WirelessLastSeenUtc != default
           && (DateTime.UtcNow - WirelessLastSeenUtc).TotalSeconds <= 8;

    /// <summary>有线或无线口发现仍在存活窗口内（与发现表 8s prune 对齐）。</summary>
    public bool HasRecentPhysicalArrival
        => HasRecentWiredArrival || HasRecentWirelessArrival;

    /// <summary>
    /// 对端宣告的物理网卡 MAC（仅在对端自检通过后随发现包带来）。
    /// 空 = 对端未告知可唤醒能力，界面不得提供可用唤醒入口。
    /// </summary>
    public List<string> Macs { get; set; } = [];

    /// <summary>握手得知的平台（android / windows 等）。发现包本身不带该字段。</summary>
    public string Platform { get; set; } = "";

    /// <summary>握手得知的设备类别：Phone / Tablet / Desktop。手机不得显示「有线本地」。</summary>
    public string DeviceClass { get; set; } = "";

    public bool IsMobileDevice
        => string.Equals(DeviceClass, PeerDeviceClass.Phone, StringComparison.OrdinalIgnoreCase)
           || string.Equals(DeviceClass, PeerDeviceClass.Tablet, StringComparison.OrdinalIgnoreCase)
           || string.Equals(Platform, PeerPlatform.Android, StringComparison.OrdinalIgnoreCase)
           || string.Equals(Platform, PeerPlatform.HarmonyOS, StringComparison.OrdinalIgnoreCase);
}

/// <summary>发现来源（写入 DiscoveredPeer.Origin）。</summary>
public static class DiscoveryOrigin
{
    public const int Lan = 0;
    public const int Remote = 1;
    public const int Service = 2;
    /// <summary>经中继节点直接发现（非信令房间列表）。</summary>
    public const int RelayNode = 3;
    /// <summary>虚拟局域网自动发现（Tailscale / 蒲公英等），不是连接配置里的真正远程。</summary>
    public const int Virtual = 4;

    public static int ToChannel(int origin) => origin switch
    {
        Remote => Models.DeviceChannelKind.Remote,
        Virtual => Models.DeviceChannelKind.Virtual,
        Service => Models.DeviceChannelKind.Signaling,
        RelayNode => Models.DeviceChannelKind.Relay,
        _ => Models.DeviceChannelKind.WiredLocal
    };

    public static int[] MergeChannels(IEnumerable<int>? existing, int origin)
        => MergeChannels(existing, origin, localChannel: 0);

    public static int[] MergeChannels(IEnumerable<int>? existing, int origin, int localChannel)
    {
        var set = new SortedSet<int>();
        if (existing != null)
        {
            foreach (var c in existing)
            {
                if (Models.DeviceChannelKind.IsKnown(c))
                    set.Add(c);
            }
        }

        if (origin == Lan)
        {
            if (Models.DeviceChannelKind.IsLocal(localChannel))
                set.Add(localChannel);
        }
        else
        {
            set.Add(ToChannel(origin));
        }

        return [.. set];
    }

    public static int Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Lan;
        raw = raw.Trim();
        if (raw.Equals("relaynode", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("relay-node", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("3", StringComparison.Ordinal))
            return RelayNode;
        if (raw.Equals("service", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("relay", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("2", StringComparison.Ordinal))
            return Service;
        if (raw.Equals("remote", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("1", StringComparison.Ordinal))
            return Remote;
        if (raw.Equals("virtual", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("overlay", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("4", StringComparison.Ordinal))
            return Virtual;
        if (raw.Equals("local", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("lan", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("0", StringComparison.Ordinal))
            return Lan;
        return Lan;
    }

    /// <summary>
    /// 合并来源：物理局域网优先；服务与远程并存时 Origin 记服务，通道数组另存全部路径。
    /// </summary>
    public static int Prefer(int existing, int incoming)
    {
        if (existing is not (Lan or Remote or Service or RelayNode or Virtual)) existing = Lan;
        if (incoming is not (Lan or Remote or Service or RelayNode or Virtual)) incoming = Lan;

        if (existing == RelayNode || incoming == RelayNode)
        {
            if (existing == Lan || incoming == Lan) return Lan;
            return RelayNode;
        }

        // 物理局域网优先：同机多通道时 Origin 仍记本地，通道数组另存全部路径
        if (existing == Lan || incoming == Lan)
            return Lan;

        // 服务宣告与远程/虚拟叠在一起时保留服务。真正路径由 Channels / 路径证据补齐。
        if ((existing == Service && incoming is Remote or Virtual)
            || (incoming == Service && existing is Remote or Virtual))
            return Service;

        if (existing == Remote || incoming == Remote)
            return Remote;

        if (existing == Virtual || incoming == Virtual)
            return Virtual;

        if (existing == Service || incoming == Service)
            return Service;

        return Lan;
    }
}

/// <summary>
/// UDP 广播自动发现局域网内的玄鸟实例；绑定到选定网卡。
/// </summary>
public sealed class DiscoveryService : IAsyncDisposable
{
    private readonly object _gate = new();
    private UdpClient? _udp;
    private bool _usePacketInfo = true;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private readonly Dictionary<string, DiscoveredPeer> _peers = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>握手学到的设备类别。发现键重建后仍要能认出手机，避免被标成有线本地。</summary>
    private readonly Dictionary<string, (string Class, string Platform)> _peerClassByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Class, string Platform)> _peerClassById = new(StringComparer.OrdinalIgnoreCase);
    private IPAddress? _subnetBroadcast;
    private bool _announceAllUsable;
    private string[] _probeHosts = [];
    /// <summary>探测目标 host/IP → 发现来源（远程/服务）。</summary>
    private Dictionary<string, int> _probeHostOrigins = new(StringComparer.OrdinalIgnoreCase);
    private int _probeHostTick;
    private AppSettings? _settings;
    private readonly object _notifyGate = new();
    private CancellationTokenSource? _notifyCts;
    /// <summary>发现合并窗口：多路发现先在后台收齐，再通知 UI，避免行闪现。</summary>
    public const int UiSettleMs = 450;
    /// <summary>本机在广播域内听过的对端 LanEpoch（epoch → 最后听到 UTC）。</summary>
    private readonly Dictionary<string, DateTime> _heardLanEpochs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan HeardEpochTtl = TimeSpan.FromMinutes(10);
    /// <summary>本机有线口最近收到对端发现的单播 IPv4 → 最后听到 UTC。</summary>
    private readonly Dictionary<string, DateTime> _heardLocalWiredIps = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>本机无线口最近收到对端发现的单播 IPv4 → 最后听到 UTC。</summary>
    private readonly Dictionary<string, DateTime> _heardLocalWirelessIps = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>发现约 2s 一轮；略长于对端 8s 存活，避免本机地址闪一下。</summary>
    private static readonly TimeSpan HeardLocalIpTtl = TimeSpan.FromSeconds(30);

    public string LocalMachine => LocalPeerIdentity.MachineName;
    public string BoundIp { get; private set; } = "";
    public int UdpPort { get; private set; }
    public int AnnounceTcpPort { get; set; } = 15155;

    public void AttachSettings(AppSettings? settings) => _settings = settings;

    public event Action<IReadOnlyList<DiscoveredPeer>>? PeersUpdated;

    /// <summary>收到 UDP 安全密钥同步包（密钥不同时无法走 TCP）。</summary>
    public event Action<SecurityKeySyncPayload>? SecurityKeySyncPacketReceived;

    /// <summary>对端请本机主动连过去（name, 优先 IP, tcp 端口）。</summary>
    public event Action<string, string, int>? PeerDialRequested;

    public const string DialRequestKind = "DialRequest";

    /// <param name="announceIp">发现包中宣告的本机 IPv4（对端用来回连）。</param>
    /// <param name="bindAny">true 时绑定 0.0.0.0（Android / 自动监听：可收齐各网卡广播）。</param>
    /// <param name="announceAllUsable">
    /// true 时从每块网卡各发一遍广播（含 Tailscale 等 overlay；避免绑 Any 时只从默认路由口发出）。
    /// </param>
    public void Start(string announceIp, int udpPort, string? subnetMask = null, bool bindAny = false,
        bool announceAllUsable = false)
    {
        Stop();
        _usePacketInfo = true;
        BoundIp = string.IsNullOrWhiteSpace(announceIp) ? "0.0.0.0" : announceIp;
        UdpPort = udpPort;
        // 默认局域网发现：始终按「全网卡」宣告（含 overlay）；参数保留兼容旧调用
        _announceAllUsable = true;
        _ = announceAllUsable;
        _subnetBroadcast = BoundIp == "0.0.0.0"
            ? null
            : TryComputeBroadcast(BoundIp, subnetMask);
        _cts = new CancellationTokenSource();

        // 发现一律绑定 0.0.0.0：多网卡 / 虚拟网卡 / VPN 是常态，绑定单块网卡 IP 会漏收
        // 其它网段的广播（对端广播走错网卡时尤其明显）。选卡只影响「宣告哪个地址」，不影响收包。
        _ = bindAny;
        var bindAddr = IPAddress.Any;
        // 先建未绑定套接字，再开 ReuseAddress，避免与同机另一实例（WPF/MAUI）争用 UDP 发现端口时直接崩
        var udp = new UdpClient();
        try
        {
            udp.ExclusiveAddressUse = false;
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        }
        catch
        {
            // ignore
        }

        try
        {
            udp.Client.Bind(new IPEndPoint(bindAddr, udpPort));
        }
        catch (SocketException ex)
        {
            // 绑定失败不再静默：明确记录，界面上表现为「收不到任何设备」
            try
            {
                AppLog.Warn(
                    $"UDP 发现端口 {udpPort} 绑定失败（{ex.SocketErrorCode}）：{ex.Message}");
            }
            catch { /* ignore */ }
            udp.Dispose();
            throw;
        }

        udp.EnableBroadcast = true;
        udp.MulticastLoopback = false;
        try
        {
            // 部分环境（含 WSL 桥接）需要显式允许广播
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
        }
        catch
        {
            // ignore
        }

        try
        {
            // 收包时带上接口索引，用来区分物理口直达和蒲公英等虚拟网转发
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
        }
        catch
        {
            // 部分平台不支持 PKTINFO，退回邻居表判定
        }

        EnsureLocalLanEpochs();

        _udp = udp;

        var ct = _cts.Token;
        _loop = Task.Run(async () =>
        {
            var announce = AnnounceLoopAsync(udp, ct);
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    byte[] buffer;
                    IPEndPoint remote;
                    NicService.PacketArrivalKind arrival;
                    var ifIndex = 0;
                    string? destIp = null;
                    try
                    {
                        // 不向接收传入 ct：停止时通过 Close() 解除阻塞
                        var packetBuffer = new byte[65535];
                        EndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);
                        if (_usePacketInfo)
                        {
                            try
                            {
                                var received = await udp.Client.ReceiveMessageFromAsync(
                                    packetBuffer, SocketFlags.None, remoteEp).ConfigureAwait(false);
                                remote = received.RemoteEndPoint as IPEndPoint
                                         ?? new IPEndPoint(IPAddress.Any, 0);
                                buffer = packetBuffer.AsSpan(0, received.ReceivedBytes).ToArray();
                                destIp = received.PacketInformation.Address?.ToString();
                                ifIndex = received.PacketInformation.Interface;
                                arrival = NicService.ClassifyPacketArrival(ifIndex, destIp);
                            }
                            catch (SocketException)
                            {
                                throw;
                            }
                            catch (ObjectDisposedException)
                            {
                                throw;
                            }
                            catch
                            {
                                // 平台不支持 PKTINFO 时退回普通收包，本地判定改走邻居表
                                _usePacketInfo = false;
                                var fallback = await udp.ReceiveAsync().ConfigureAwait(false);
                                buffer = fallback.Buffer;
                                remote = fallback.RemoteEndPoint;
                                arrival = NicService.PacketArrivalKind.Unknown;
                                ifIndex = 0;
                                destIp = null;
                            }
                        }
                        else
                        {
                            var fallback = await udp.ReceiveAsync().ConfigureAwait(false);
                            buffer = fallback.Buffer;
                            remote = fallback.RemoteEndPoint;
                            arrival = NicService.PacketArrivalKind.Unknown;
                            ifIndex = 0;
                            destIp = null;
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (SocketException)
                    {
                        if (ct.IsCancellationRequested) break;
                        await Task.Delay(200).ConfigureAwait(false);
                        continue;
                    }

                    if (ct.IsCancellationRequested) break;
                    HandlePacket(buffer, remote, arrival, ifIndex, destIp);
                }
            }
            finally
            {
                try { await announce.ConfigureAwait(false); } catch { /* ignore */ }
            }
        });
    }

    private async Task AnnounceLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var primaryPayload = BuildAnnouncePayload(BoundIp);

                // 子网限播优先；全播仅作回退（WSL/VPN 上 255.255.255.255 常 HostUnreachable）
                await TryAnnounceBroadcastAsync(udp, primaryPayload, UdpPort, _subnetBroadcast, BoundIp)
                    .ConfigureAwait(false);

                // 全网卡逐口宣告（物理 + Tailscale 等 overlay），避免只走默认路由口
                if (_announceAllUsable)
                    await AnnounceFromAllNicsAsync(ct).ConfigureAwait(false);

                // 连接配置探测地址：约每 6s 单播一次（Tailscale 通常不转发广播）
                if ((++_probeHostTick % 3) == 0)
                    await UnicastAnnounceToHostsAsync(_probeHosts, udp, ct).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested) break;
            }
            catch
            {
                // ignore transient send errors
            }

            Prune();

            try
            {
                await Task.Delay(2000, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            if (ct.IsCancellationRequested) break;
        }
    }

    private byte[] BuildAnnouncePayload(string announceIp)
    {
        var epochs = GetLocalPhysicalLanEpochIds();
        var macs = AdvertisedMacs();
        return JsonSerializer.SerializeToUtf8Bytes(new DiscoveryPacket
        {
            MachineName = LocalMachine,
            // 设备 Id 优先（同名两台电脑只能靠它区分）；未注入时对端退回用 MAC 判重
            DeviceId = LocalPeerIdentity.DeviceId ?? _settings?.EnsureRelayDeviceId(),
            TcpPort = AnnounceTcpPort,
            Ip = string.IsNullOrWhiteSpace(announceIp) || announceIp == "0.0.0.0"
                ? BoundIp
                : announceIp,
            LanEpochIds = epochs.Count > 0 ? epochs : null,
            Macs = macs.Count > 0 ? macs : null
        });
    }

    /// <summary>
    /// 本机可宣告的物理网卡 MAC：显式置位（帮助页检查/修复通过）或首次自检通过后带上。
    /// 自检只在进程内跑一次，结果不落盘，避免把「曾经好过」误当成现在可用。
    /// </summary>
    private List<string> AdvertisedMacs()
    {
        var settings = _settings;
        if (settings == null) return [];
        if (settings.WolAdvertised) return Wol.WolSelfCheck.LocalPhysicalMacs();
        _wolProbe ??= ProbeWolAsync();
        if (!_wolProbe.IsCompletedSuccessfully || !_wolProbe.Result) return [];
        return Wol.WolSelfCheck.LocalPhysicalMacs();
    }

    private Task<bool>? _wolProbe;

    private static async Task<bool> ProbeWolAsync()
    {
        try
        {
            var report = await Wol.WolSelfCheck.CheckAsync().ConfigureAwait(false);
            return report.AllOk;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>本机唤醒能力刚变更（检查/修复完成）：丢弃自检缓存并立即重播公告。</summary>
    public Task<bool> RefreshWakeAdvertiseAsync(CancellationToken ct = default)
    {
        _wolProbe = null;
        return AnnounceNowAsync(ct);
    }

    /// <summary>本机物理/无线口当前宣告的 LanEpoch 列表。</summary>
    public List<string> GetLocalPhysicalLanEpochIds()
    {
        EnsureLocalLanEpochs();
        var settings = _settings;
        if (settings?.LanEpochByNicId == null || settings.LanEpochByNicId.Count == 0)
            return [];

        var usable = NicService.ListUsableIpv4Nics();
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nic in usable)
        {
            if (string.IsNullOrWhiteSpace(nic.Id)) continue;
            if (!settings.LanEpochByNicId.TryGetValue(nic.Id, out var epoch)
                || string.IsNullOrWhiteSpace(epoch))
                continue;
            if (!seen.Add(epoch)) continue;
            ids.Add(epoch.Trim());
        }

        return ids;
    }

    /// <summary>本机曾在 UDP 广播域听到的 epoch（未过期）。</summary>
    public HashSet<string> GetLocallyHeardEpochs()
    {
        PruneHeardEpochs();
        lock (_gate)
            return new HashSet<string>(_heardLanEpochs.Keys, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>最近在本机有线/无线口收到对端发现时，该口自己的单播 IPv4。</summary>
    public (string Wired, string Wireless) GetHeardLocalMediumIpv4s()
    {
        PruneHeardLocalIps();
        lock (_gate)
            return (PickLatestHeardIp(_heardLocalWiredIps), PickLatestHeardIp(_heardLocalWirelessIps));
    }

    /// <summary>为每块可用物理/无线网卡确保持久化 LanEpochId。</summary>
    public void EnsureLocalLanEpochs()
    {
        var settings = _settings;
        if (settings == null) return;
        settings.EnsureCollections();
        var changed = false;
        foreach (var nic in NicService.ListUsableIpv4Nics())
        {
            if (string.IsNullOrWhiteSpace(nic.Id)) continue;
            if (settings.LanEpochByNicId.TryGetValue(nic.Id, out var existing)
                && !string.IsNullOrWhiteSpace(existing)
                && Guid.TryParse(existing, out _))
                continue;
            settings.LanEpochByNicId[nic.Id] = Guid.NewGuid().ToString("N");
            changed = true;
        }

        if (changed)
        {
            try { settings.Save(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>记录在本机广播域听到的 epoch（UDP / 握手均可）。</summary>
    public void AbsorbLanEpochs(IEnumerable<string>? epochs) => RememberHeardEpochs(epochs);

    /// <summary>把对端宣告的 LanEpoch 合并进已有发现条目（不改 IP）。</summary>
    public void MergePeerLanEpochs(string machineName, IEnumerable<string>? epochs)
    {
        machineName = (machineName ?? "").Trim();
        if (machineName.Length == 0) return;
        var list = NormalizeEpochList(epochs);
        if (list.Count == 0) return;
        lock (_gate)
        {
            // 同名两台机器：把 epoch 合并到该名下所有条目（谁在广播域里都算）
            foreach (var existing in _peers.Values
                         .Where(p => string.Equals(p.MachineName, machineName, StringComparison.OrdinalIgnoreCase))
                         .ToList())
            {
                if (MergePeerEpochs(existing, list))
                    RaisePeersUpdated();
            }
        }
    }

    private void RememberHeardEpochs(IEnumerable<string>? epochs)
    {
        if (epochs == null) return;
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            foreach (var raw in epochs)
            {
                var e = (raw ?? "").Trim();
                if (e.Length == 0) continue;
                _heardLanEpochs[e] = now;
            }
        }
    }

    private void PruneHeardEpochs()
    {
        var cutoff = DateTime.UtcNow - HeardEpochTtl;
        lock (_gate)
        {
            foreach (var key in _heardLanEpochs.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList())
                _heardLanEpochs.Remove(key);
        }
    }

    private void RememberHeardLocalArrival(
        int interfaceIndex,
        string? destinationIp,
        NicService.PacketArrivalKind arrival)
    {
        if (arrival == NicService.PacketArrivalKind.OverlayOrVirtual)
            return;
        if (!NicService.TryResolveArrivalLocalIpv4(
                interfaceIndex, destinationIp, out var localIp, out var resolved))
            return;
        var kind = NicService.IsLocalArrival(resolved) ? resolved : arrival;
        if (!NicService.IsLocalArrival(kind))
            return;
        if (!NicService.IsPhysicalLocalIpv4(localIp))
            return;

        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (kind == NicService.PacketArrivalKind.Wired)
                _heardLocalWiredIps[localIp] = now;
            else
                _heardLocalWirelessIps[localIp] = now;
        }
    }

    private void PruneHeardLocalIps()
    {
        var cutoff = DateTime.UtcNow - HeardLocalIpTtl;
        lock (_gate)
        {
            PruneHeardIpMap(_heardLocalWiredIps, cutoff);
            PruneHeardIpMap(_heardLocalWirelessIps, cutoff);
        }
    }

    private static void PruneHeardIpMap(Dictionary<string, DateTime> map, DateTime cutoff)
    {
        foreach (var key in map.Where(kv => kv.Value < cutoff).Select(kv => kv.Key).ToList())
            map.Remove(key);
    }

    private static string PickLatestHeardIp(Dictionary<string, DateTime> map)
    {
        var bestIp = "";
        var bestAt = DateTime.MinValue;
        foreach (var kv in map)
        {
            if (kv.Value < bestAt) continue;
            bestAt = kv.Value;
            bestIp = kv.Key;
        }

        return bestIp;
    }

    private Task AnnounceFromAllNicsAsync(CancellationToken ct)
        => AnnounceFromNicsAsync(NicService.ListAnnounceIpv4Nics(includeOverlay: true), ct);

    /// <summary>连接配置中的远程探测地址（周期单播 + 刷新突发共用）；默认来源=远程。</summary>
    public void SetProbeHosts(IEnumerable<string>? hosts)
        => SetProbeTargets((hosts ?? []).Select(h => (h, DiscoveryOrigin.Remote)));

    /// <summary>探测目标及来源（远程一对一 / 中转服务）。</summary>
    public void SetProbeTargets(IEnumerable<(string Host, int Origin)>? targets)
    {
        var list = new List<string>();
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hostRaw, originRaw) in targets ?? [])
        {
            var host = (hostRaw ?? "").Trim();
            if (string.IsNullOrWhiteSpace(host)) continue;
            var origin = originRaw is DiscoveryOrigin.Remote or DiscoveryOrigin.Service or DiscoveryOrigin.Virtual
                ? originRaw
                : DiscoveryOrigin.Remote;
            if (origin == DiscoveryOrigin.Service)
                SignalingServerIdentity.RememberServerHost(host);
            if (!map.ContainsKey(host))
                list.Add(host);
            map[host] = DiscoveryOrigin.Prefer(
                map.TryGetValue(host, out var old) ? old : origin,
                origin);
        }

        _probeHosts = list.ToArray();
        _probeHostOrigins = map;
    }

    /// <summary>
    /// 刷新发现：从全部网卡（可选含 Tailscale 等 overlay）突发广播，
    /// 并对连接配置中的探测地址单播宣告。
    /// </summary>
    public async Task BurstProbeAsync(
        IEnumerable<string>? unicastHosts,
        bool includeOverlayNics,
        CancellationToken ct = default)
    {
        if (UdpPort <= 0) return;

        if (unicastHosts != null)
        {
            // 合并探测目标，保留已通过 SetProbeTargets 设定的来源（勿全部降成远程）
            var merged = _probeHostOrigins
                .Select(kv => (kv.Key, kv.Value))
                .Concat(unicastHosts.Select(h =>
                {
                    var host = (h ?? "").Trim();
                    var origin = _probeHostOrigins.TryGetValue(host, out var o) ? o : DiscoveryOrigin.Remote;
                    return (host, origin);
                }));
            SetProbeTargets(merged);
        }

        await AnnounceFromNicsAsync(NicService.ListAnnounceIpv4Nics(includeOverlayNics), ct)
            .ConfigureAwait(false);

        // 主套接字再发一遍限播/全播（发现已 Start 时）
        var udp = _udp;
        if (udp != null)
        {
            try
            {
                var primary = BuildAnnouncePayload(BoundIp);
                await TryAnnounceBroadcastAsync(udp, primary, UdpPort, _subnetBroadcast, BoundIp)
                    .ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }
        }

        await UnicastAnnounceToHostsAsync(_probeHosts, udp, ct).ConfigureAwait(false);
    }

    private async Task UnicastAnnounceToHostsAsync(
        IReadOnlyList<string> hosts, UdpClient? udp, CancellationToken ct)
    {
        if (hosts.Count == 0 || UdpPort <= 0) return;

        foreach (var host in hosts)
        {
            if (ct.IsCancellationRequested) return;
            if (!IPAddress.TryParse(host, out var ip))
            {
                try
                {
                    var entry = await Dns.GetHostEntryAsync(host, ct).ConfigureAwait(false);
                    ip = entry.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (ip == null) continue;
                }
                catch
                {
                    continue;
                }
            }

            // 解析后的 IP 继承探测目标来源，便于收包时判定「远程/服务」
            if (_probeHostOrigins.TryGetValue(host, out var hostOrigin))
            {
                var ipText = ip.ToString();
                _probeHostOrigins[ipText] = DiscoveryOrigin.Prefer(
                    _probeHostOrigins.TryGetValue(ipText, out var old) ? old : hostOrigin,
                    hostOrigin);
            }

            try
            {
                var payload = BuildAnnouncePayload(
                    string.IsNullOrWhiteSpace(BoundIp) || BoundIp == "0.0.0.0"
                        ? (NicService.PickBestUsableNic()?.IPv4 ?? "0.0.0.0")
                        : BoundIp);
                if (udp != null)
                {
                    await udp.SendAsync(payload, payload.Length, new IPEndPoint(ip, UdpPort))
                        .ConfigureAwait(false);
                }
                else
                {
                    using var sock = new UdpClient();
                    sock.EnableBroadcast = true;
                    await sock.SendAsync(payload, payload.Length, new IPEndPoint(ip, UdpPort))
                        .ConfigureAwait(false);
                }
            }
            catch
            {
                // 单目标失败继续
            }
        }
    }

    private async Task AnnounceFromNicsAsync(IReadOnlyList<NicInfo> nics, CancellationToken ct)
    {
        foreach (var nic in nics)
        {
            if (ct.IsCancellationRequested) return;
            if (string.IsNullOrWhiteSpace(nic.IPv4) || nic.IPv4 == "0.0.0.0")
                continue;
            try
            {
                var local = new IPEndPoint(IPAddress.Parse(nic.IPv4), 0);
                using var sock = new UdpClient();
                try
                {
                    sock.ExclusiveAddressUse = false;
                    sock.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                }
                catch { /* ignore */ }

                sock.Client.Bind(local);
                sock.EnableBroadcast = true;
                try
                {
                    sock.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
                }
                catch { /* ignore */ }

                var payload = BuildAnnouncePayload(nic.IPv4);
                var subnet = TryComputeBroadcast(nic.IPv4, nic.SubnetMask);
                await TryAnnounceBroadcastAsync(sock, payload, UdpPort, subnet, nic.IPv4)
                    .ConfigureAwait(false);
            }
            catch
            {
                // 单口失败不影响其它口
            }
        }
    }

    private void HandlePacket(
        byte[] buffer,
        IPEndPoint remote,
        NicService.PacketArrivalKind arrival = NicService.PacketArrivalKind.Unknown,
        int interfaceIndex = 0,
        string? destinationIp = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(buffer);
            if (doc.RootElement.TryGetProperty("Kind", out var kindEl))
            {
                var kind = kindEl.GetString();
                if (string.Equals(kind, SecurityKeySyncPayloadKind, StringComparison.Ordinal))
                {
                    var sync = JsonSerializer.Deserialize<SecurityKeySyncPayload>(buffer);
                    if (sync == null || string.IsNullOrWhiteSpace(sync.SourceMachine)
                        || string.IsNullOrWhiteSpace(sync.SecurityKey))
                        return;
                    if (string.Equals(sync.SourceMachine, LocalMachine, StringComparison.OrdinalIgnoreCase))
                        return;
                    if (SignalingServerIdentity.IsServerName(sync.SourceMachine))
                        return;
                    var observed = ObservedIpv4(remote);
                    if (string.IsNullOrWhiteSpace(sync.Ip))
                        sync.Ip = observed ?? "";
                    var advertised = IsUsableLanIpv4(sync.Ip) ? sync.Ip! : (observed ?? "");
                    if (!string.IsNullOrWhiteSpace(advertised))
                    {
                        var sender = SenderIpv4(remote) ?? observed;
                        RememberHeardLocalArrival(interfaceIndex, destinationIp, arrival);
                        RememberPeer(sync.SourceMachine, advertised, sync.TcpPort, observed,
                            origin: ResolvePacketOrigin(null, sender, arrival),
                            localArrival: ResolveLocalArrival(arrival, sender));
                    }
                    try { SecurityKeySyncPacketReceived?.Invoke(sync); } catch { /* ignore */ }
                    return;
                }

                if (string.Equals(kind, DialRequestKind, StringComparison.Ordinal))
                {
                    var dial = JsonSerializer.Deserialize<DialRequestPayload>(buffer);
                    if (dial == null || string.IsNullOrWhiteSpace(dial.SourceMachine))
                        return;
                    if (string.Equals(dial.SourceMachine, LocalMachine, StringComparison.OrdinalIgnoreCase))
                        return;
                    if (SignalingServerIdentity.IsServerName(dial.SourceMachine))
                        return;
                    var observed = ObservedIpv4(remote);
                    var advertised = IsUsableLanIpv4(dial.Ip) ? dial.Ip! : (observed ?? "");
                    if (!string.IsNullOrWhiteSpace(advertised))
                    {
                        var sender = SenderIpv4(remote) ?? observed;
                        RememberHeardLocalArrival(interfaceIndex, destinationIp, arrival);
                        RememberPeer(dial.SourceMachine, advertised, dial.TcpPort, observed,
                            origin: ResolvePacketOrigin(null, sender, arrival),
                            localArrival: ResolveLocalArrival(arrival, sender));
                    }
                    var connectIp = OrderConnectIps(advertised, observed).FirstOrDefault() ?? "";
                    if (string.IsNullOrWhiteSpace(connectIp))
                        return;
                    try { PeerDialRequested?.Invoke(dial.SourceMachine, connectIp, dial.TcpPort); }
                    catch { /* ignore */ }
                    return;
                }
            }

            var pkt = JsonSerializer.Deserialize<DiscoveryPacket>(buffer);
            if (pkt == null || string.IsNullOrWhiteSpace(pkt.MachineName))
                return;

            var observedIp = ObservedIpv4(remote);
            var senderIp = SenderIpv4(remote);
            var ip = IsUsableLanIpv4(pkt.Ip) ? pkt.Ip : (observedIp ?? pkt.Ip);

            // 本机多网卡逐口宣告会带回 VPN/旁路 IP；一律忽略本机名，避免本机行地址被刷成 172.x
            if (string.Equals(pkt.MachineName, LocalMachine, StringComparison.OrdinalIgnoreCase))
                return;
            // 信令服务端不是客户端：即使出现在虚拟局域网发现包里也不入表
            if (SignalingServerIdentity.IsServerPeer(pkt.MachineName, pkt.DeviceId))
                return;

            var origin = ResolvePacketOrigin(pkt.Origin, senderIp, arrival);
            // 信令桥转发的发现包 Origin=service，来源地址就是服务端，先记下来再判本地到达
            if (origin == DiscoveryOrigin.Service)
                SignalingServerIdentity.RememberServerHost(senderIp ?? observedIp);
            var localArrival = ResolveLocalArrival(arrival, senderIp ?? observedIp);
            // 哪块物理口收到对端发现，本机当前 IP 就是该口单播地址
            RememberHeardLocalArrival(interfaceIndex, destinationIp, arrival);
            // 只把有线/无线局域网收到的 epoch 记成「本机广播域」；虚拟网转发的不得冒充同网
            if (NicService.IsLocalArrival(localArrival))
                RememberHeardEpochs(pkt.LanEpochIds);
            // 仅 IP/端口/来源等实质变化时通知，避免心跳刷 LastSeen 导致设备列表整表重绑闪烁
            UpsertPeer(
                pkt.MachineName,
                ip,
                pkt.TcpPort <= 0 ? 15155 : pkt.TcpPort,
                observedIp,
                origin,
                stickySeconds: 0,
                lanEpochIds: pkt.LanEpochIds,
                macs: pkt.Macs,
                deviceId: pkt.DeviceId,
                localArrival: localArrival);
        }
        catch
        {
            // ignore bad packets
        }
    }

    private int ResolvePacketOrigin(
        string? packetOrigin,
        string? senderIp,
        NicService.PacketArrivalKind arrival = NicService.PacketArrivalKind.Unknown)
    {
        // 仅信任中继桥自己打的 Origin=service；对端自称 local/remote 不能覆盖本机观测路径
        if (!string.IsNullOrWhiteSpace(packetOrigin))
        {
            var parsed = DiscoveryOrigin.Parse(packetOrigin);
            if (parsed == DiscoveryOrigin.Service)
                return DiscoveryOrigin.Service;
        }

        if (!string.IsNullOrWhiteSpace(senderIp)
            && _probeHostOrigins.TryGetValue(senderIp, out var byIp))
            return byIp;

        // 虚拟网 / 蒲公英口收到的包一律「虚拟」，哪怕源地址碰巧落在本机 WLAN 网段数字里
        if (arrival == NicService.PacketArrivalKind.OverlayOrVirtual)
            return DiscoveryOrigin.Virtual;

        if (NicService.IsLocalArrival(ResolveLocalArrival(arrival, senderIp)))
            return DiscoveryOrigin.Lan;

        // Tailscale / 蒲公英等虚拟网 → 虚拟；其它不在本机物理广播域直达 → 真正远程
        if (!string.IsNullOrWhiteSpace(senderIp)
            && (NicService.IsTailscaleCgNat(senderIp) || PeerNetworkPaths.IsOverlayIp(senderIp)))
            return DiscoveryOrigin.Virtual;

        if (!string.IsNullOrWhiteSpace(senderIp)
            && !PeerNetworkPaths.IsPeerDirectPhysicalLanHost(senderIp))
            return DiscoveryOrigin.Remote;

        return DiscoveryOrigin.Lan;
    }

    /// <summary>非物理局域网：overlay 口或组网地址记虚拟，其余记真正远程。</summary>
    internal static int ClassifyNonLanOrigin(
        string? ip,
        NicService.PacketArrivalKind arrival)
    {
        if (arrival == NicService.PacketArrivalKind.OverlayOrVirtual)
            return DiscoveryOrigin.Virtual;
        if (!string.IsNullOrWhiteSpace(ip)
            && (NicService.IsTailscaleCgNat(ip) || PeerNetworkPaths.IsOverlayIp(ip)))
            return DiscoveryOrigin.Virtual;
        return DiscoveryOrigin.Remote;
    }

    /// <summary>有线/无线口收到，或收包口未知但邻居表已证明对端在对应广播域。</summary>
    private static NicService.PacketArrivalKind ResolveLocalArrival(
        NicService.PacketArrivalKind arrival,
        string? senderIp)
    {
        if (arrival == NicService.PacketArrivalKind.OverlayOrVirtual)
            return NicService.PacketArrivalKind.OverlayOrVirtual;

        // 信令服务与本机同网时，它转发的发现包来源是服务端地址，不是对端自己在局域网出现
        if (SignalingServerIdentity.IsServerHost(senderIp))
            return NicService.PacketArrivalKind.Unknown;

        if (NicService.IsLocalArrival(arrival))
        {
            // 必须落在该口自己的网段，或该口邻居已解析。
            // 有线与无线可能同网：同网段时以实际收包口为准，不能把另一口排除掉。
            if (string.IsNullOrWhiteSpace(senderIp))
                return arrival;
            var medium = arrival == NicService.PacketArrivalKind.Wired
                ? NicService.LocalMedium.Wired
                : NicService.LocalMedium.Wireless;
            if (NicService.IsOnLocalMediumSubnet(senderIp, medium)
                || LanNeighborScanner.HasResolvedNeighborOn(senderIp, medium))
                return arrival;
            return NicService.PacketArrivalKind.Unknown;
        }

        var media = LanNeighborScanner.MediaOfResolvedNeighbor(senderIp);
        if (media.Count == 1)
        {
            return media[0] == NicService.LocalMedium.Wireless
                ? NicService.PacketArrivalKind.Wireless
                : NicService.PacketArrivalKind.Wired;
        }

        // 同网时邻居可能同时出现在有线口和无线口；收包口未知则不强行二选一
        return NicService.PacketArrivalKind.Unknown;
    }

    /// <summary>物理握手/邻居探测成功后，按邻居口或唯一匹配网段判定有线或无线。</summary>
    private static NicService.PacketArrivalKind InferPhysicalLocalArrival(string? ip)
    {
        if (SignalingServerIdentity.IsServerHost(ip))
            return NicService.PacketArrivalKind.Unknown;

        var resolved = ResolveLocalArrival(NicService.PacketArrivalKind.Unknown, ip);
        if (NicService.IsLocalArrival(resolved))
            return resolved;

        return NicService.MediumOfPeerOnLocalSubnet(ip) switch
        {
            NicService.LocalMedium.Wired => NicService.PacketArrivalKind.Wired,
            NicService.LocalMedium.Wireless => NicService.PacketArrivalKind.Wireless,
            _ => NicService.PacketArrivalKind.Unknown
        };
    }

    private static void MarkLocalArrival(DiscoveredPeer peer, NicService.PacketArrivalKind arrival, DateTime now)
    {
        if (arrival == NicService.PacketArrivalKind.Wired)
            peer.WiredLastSeenUtc = now;
        else if (arrival == NicService.PacketArrivalKind.Wireless)
            peer.WirelessLastSeenUtc = now;
    }

    public const string SecurityKeySyncPayloadKind = "SecurityKeySync";

    /// <summary>经发现口 UDP 广播（子网广播 + 全网广播）；发现未启动时返回 false。</summary>
    public Task<bool> TryBroadcastRawAsync(byte[] payload, CancellationToken ct = default)
        => TryBroadcastRawEverywhereAsync(payload, unicastHosts: null, ct);

    /// <summary>
    /// 立即重播一次发现包。本机唤醒能力就绪（自检通过 / 修复成功）后调用，
    /// 让其他设备立刻拿到本机 MAC，唤醒按钮无需等下一轮心跳。
    /// </summary>
    public Task<bool> AnnounceNowAsync(CancellationToken ct = default)
    {
        if (UdpPort <= 0) return Task.FromResult(false);
        try
        {
            return TryBroadcastRawAsync(BuildAnnouncePayload(BoundIp), ct);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// 全网卡（含 Tailscale）逐口广播 raw 包，并可选单播到指定主机。
    /// 用于安全密钥同步等：发送面与发现一致，业务侧自行限制目标范围。
    /// </summary>
    public async Task<bool> TryBroadcastRawEverywhereAsync(
        byte[] payload,
        IEnumerable<string>? unicastHosts,
        CancellationToken ct = default)
    {
        if (payload.Length == 0 || UdpPort <= 0)
            return false;

        var any = false;
        var udp = _udp;
        if (udp != null)
        {
            try
            {
                if (await TryAnnounceBroadcastAsync(udp, payload, UdpPort, _subnetBroadcast, BoundIp)
                        .ConfigureAwait(false))
                    any = true;
            }
            catch (ObjectDisposedException)
            {
                // fall through to per-nic
            }
            catch
            {
                // ignore
            }
        }

        if (await SendRawFromNicsAsync(payload, NicService.ListAnnounceIpv4Nics(includeOverlay: true), ct)
                .ConfigureAwait(false))
            any = true;

        var hosts = (unicastHosts ?? [])
            .Select(h => (h ?? "").Trim())
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (hosts.Count > 0
            && await UnicastRawToHostsAsync(payload, hosts, udp, ct).ConfigureAwait(false))
            any = true;

        return any;
    }

    private async Task<bool> SendRawFromNicsAsync(byte[] payload, IReadOnlyList<NicInfo> nics, CancellationToken ct)
    {
        var any = false;
        foreach (var nic in nics)
        {
            if (ct.IsCancellationRequested) break;
            if (string.IsNullOrWhiteSpace(nic.IPv4) || nic.IPv4 == "0.0.0.0")
                continue;
            try
            {
                var local = new IPEndPoint(IPAddress.Parse(nic.IPv4), 0);
                using var sock = new UdpClient();
                try
                {
                    sock.ExclusiveAddressUse = false;
                    sock.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                }
                catch { /* ignore */ }

                sock.Client.Bind(local);
                sock.EnableBroadcast = true;
                try
                {
                    sock.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
                }
                catch { /* ignore */ }

                var subnet = TryComputeBroadcast(nic.IPv4, nic.SubnetMask);
                if (await TryAnnounceBroadcastAsync(sock, payload, UdpPort, subnet, nic.IPv4)
                        .ConfigureAwait(false))
                    any = true;
            }
            catch
            {
                // 单口失败继续
            }
        }

        return any;
    }

    private async Task<bool> UnicastRawToHostsAsync(
        byte[] payload, IReadOnlyList<string> hosts, UdpClient? udp, CancellationToken ct)
    {
        var any = false;
        foreach (var host in hosts)
        {
            if (ct.IsCancellationRequested) break;
            if (!IPAddress.TryParse(host, out var ip))
            {
                try
                {
                    var entry = await Dns.GetHostEntryAsync(host, ct).ConfigureAwait(false);
                    ip = entry.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (ip == null) continue;
                }
                catch
                {
                    continue;
                }
            }

            try
            {
                if (udp != null)
                {
                    await udp.SendAsync(payload, payload.Length, new IPEndPoint(ip, UdpPort))
                        .ConfigureAwait(false);
                }
                else
                {
                    using var sock = new UdpClient();
                    await sock.SendAsync(payload, payload.Length, new IPEndPoint(ip, UdpPort))
                        .ConfigureAwait(false);
                }

                any = true;
            }
            catch
            {
                // continue
            }
        }

        return any;
    }

    private void Prune()
    {
        var removed = false;
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            var stale = new List<string>();
            foreach (var kv in _peers)
            {
                var p = kv.Value;
                if (p.StickyUntilUtc > now) continue;

                var primaryAlive = (now - p.LastSeenUtc).TotalSeconds <= 8;
                var alternateAlive = !string.IsNullOrWhiteSpace(p.AlternateIp)
                                     && (now - p.AlternateLastSeenUtc).TotalSeconds <= 8;
                if (!alternateAlive && !string.IsNullOrWhiteSpace(p.AlternateIp))
                {
                    p.AlternateIp = "";
                    p.AlternateObservedIp = "";
                    p.AlternateTcpPort = 0;
                    p.AlternateOrigin = DiscoveryOrigin.Lan;
                    p.AlternateLastSeenUtc = default;
                    removed = true;
                }

                if (!primaryAlive && alternateAlive)
                {
                    // 主路径过期、副路径仍在：提升副路径，避免整行消失后再以另一 IP 闪回
                    p.Ip = p.AlternateIp;
                    p.ObservedIp = p.AlternateObservedIp;
                    p.TcpPort = p.AlternateTcpPort > 0 ? p.AlternateTcpPort : p.TcpPort;
                    p.Origin = p.AlternateOrigin;
                    p.LastSeenUtc = p.AlternateLastSeenUtc;
                    p.AlternateIp = "";
                    p.AlternateObservedIp = "";
                    p.AlternateTcpPort = 0;
                    p.AlternateOrigin = DiscoveryOrigin.Lan;
                    p.AlternateLastSeenUtc = default;
                    removed = true;
                    continue;
                }

                if (!primaryAlive && !alternateAlive)
                    stale.Add(kv.Key);
            }

            foreach (var k in stale)
            {
                _peers.Remove(k);
                removed = true;
            }
        }

        PruneHeardLocalIps();

        if (removed)
            RaisePeersUpdated();
    }

    public IReadOnlyList<DiscoveredPeer> GetPeers()
    {
        lock (_gate)
            return _peers.Values
                .Where(p => !SignalingServerIdentity.IsServerPeer(p.MachineName, p.DeviceId))
                .OrderBy(p => p.MachineName)
                .ToList();
    }

    /// <summary>握手得到的平台/类别写回发现表，供设备管理区分手机与电脑。</summary>
    public void NotePeerDeviceClass(string? machineName, string? deviceClass, string? platform = null)
    {
        var name = (machineName ?? "").Trim();
        var cls = (deviceClass ?? "").Trim();
        var plat = (platform ?? "").Trim();
        if (name.Length == 0 || (cls.Length == 0 && plat.Length == 0))
            return;

        lock (_gate)
        {
            _peerClassByName.TryGetValue(name, out var prev);
            if (cls.Length == 0) cls = prev.Class ?? "";
            if (plat.Length == 0) plat = prev.Platform ?? "";
            _peerClassByName[name] = (cls, plat);

            foreach (var peer in _peers.Values)
            {
                if (!string.Equals(peer.MachineName, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (cls.Length > 0) peer.DeviceClass = cls;
                if (plat.Length > 0) peer.Platform = plat;
                var id = (peer.DeviceId ?? "").Trim();
                if (id.Length > 0)
                    _peerClassById[id] = (peer.DeviceClass, peer.Platform);
            }
        }
    }

    public string? FindIp(string machineName)
    {
        lock (_gate)
        {
            var p = LatestByNameLocked(machineName);
            if (p is null) return null;
            return OrderConnectIps(p.Ip, p.ObservedIp).FirstOrDefault();
        }
    }

    /// <summary>同名的多台机器时取最后见到的那条（连接/布局仍按名字语义工作）。</summary>
    private DiscoveredPeer? LatestByNameLocked(string machineName)
        => _peers.Values
            .Where(p => string.Equals(p.MachineName, machineName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.LastSeenUtc)
            .FirstOrDefault();

    /// <summary>出站候选：先 UDP 来源地址，再宣告地址；端口为对端宣告的 TCP 端口。</summary>
    public bool TryGetConnectTargets(string machineName, int fallbackTcpPort, out IReadOnlyList<(string Ip, int Port)> targets)
    {
        lock (_gate)
        {
            // 同名可能有多台机器：把所有同名条目的路径都并进候选，避免漏拨
            var sameName = _peers.Values
                .Where(x => string.Equals(x.MachineName, machineName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.LastSeenUtc)
                .ToList();
            if (sameName.Count == 0)
            {
                targets = [];
                return false;
            }

            var list = new List<(string Ip, int Port)>();
            void AddPath(string? ip, string? observed, int tcpPort)
            {
                var port = tcpPort > 0 ? tcpPort : fallbackTcpPort;
                foreach (var candidate in OrderConnectIps(ip, observed))
                {
                    if (list.Exists(t => string.Equals(t.Ip, candidate, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    list.Add((candidate, port));
                }
            }

            foreach (var p in sameName)
            {
                AddPath(p.Ip, p.ObservedIp, p.TcpPort);
                if (!string.IsNullOrWhiteSpace(p.AlternateIp)
                    && (DateTime.UtcNow - p.AlternateLastSeenUtc).TotalSeconds <= 8)
                    AddPath(p.AlternateIp, p.AlternateObservedIp, p.AlternateTcpPort);
            }

            targets = list;
            return targets.Count > 0;
        }
    }

    /// <summary>
    /// 从已建立的 TCP/握手学习对端地址（UDP 发现不对称时仍可补齐出站）。
    /// 各平台通用，不依赖特定虚拟化环境。
    /// </summary>
    public void RememberPeer(string machineName, string ip, int tcpPort = 0, string? observedIp = null,
        int stickySeconds = 0, int origin = DiscoveryOrigin.Lan, IEnumerable<string>? lanEpochIds = null,
        bool physicalArrival = false,
        NicService.PacketArrivalKind localArrival = NicService.PacketArrivalKind.Unknown,
        string? deviceId = null)
    {
        if (string.IsNullOrWhiteSpace(machineName) || string.IsNullOrWhiteSpace(ip))
            return;
        if (SignalingServerIdentity.IsServerPeer(machineName))
            return;
        if (!IsUsableLanIpv4(ip) && !IsUsableLanIpv4(observedIp))
            return;
        if (!IsUsableLanIpv4(ip))
            ip = observedIp!;

        if (!NicService.IsLocalArrival(localArrival) && physicalArrival)
            localArrival = InferPhysicalLocalArrival(observedIp ?? ip);

        if (origin == DiscoveryOrigin.Lan && !NicService.IsLocalArrival(localArrival)
            && !PeerNetworkPaths.IsPeerDirectPhysicalLanHost(observedIp)
            && !PeerNetworkPaths.IsPeerDirectPhysicalLanHost(ip))
            origin = ClassifyNonLanOrigin(observedIp ?? ip, localArrival);

        UpsertPeer(machineName, ip, tcpPort, observedIp, origin, stickySeconds, lanEpochIds,
            deviceId: deviceId, localArrival: localArrival);
    }

    /// <summary>
    /// 发现表键。机器名会重复（同名两台电脑、两处同名机器），绝不能当唯一键：
    /// 设备 Id → 首个 MAC → 名字|IP 逐级退化，保证同一台机器换 IP 时仍复用同一条。
    /// </summary>
    private static string PeerEntryKey(
        string machineName,
        string? deviceId,
        IReadOnlyList<string> macs,
        string ip)
    {
        var id = (deviceId ?? "").Trim();
        if (id.Length > 0) return "dev:" + id.ToLowerInvariant();
        if (macs is { Count: > 0 }) return "mac:" + macs[0].ToUpperInvariant();
        return "ip:" + (machineName ?? "").Trim().ToLowerInvariant() + "|" + (ip ?? "").Trim();
    }

    /// <summary>
    /// 找一个可被接管的「无身份」同名旧条目（没有设备 Id）。
    /// MAC 明确不同（双方都报了且无交集）时判定为另一台机器，不接管。
    /// </summary>
    /// <summary>同名且地址相同的已有条目视为同一台设备，避免 DeviceId / MAC 键不一致时拆成两行。</summary>
    private DiscoveredPeer? FindSameEndpointPeer(
        string machineName,
        string ip,
        string observedIp,
        IReadOnlyList<string> macs)
    {
        if (string.IsNullOrWhiteSpace(machineName)) return null;
        foreach (var p in _peers.Values)
        {
            if (!string.Equals(p.MachineName, machineName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (macs.Count > 0 && p.Macs is { Count: > 0 }
                && p.Macs.Intersect(macs, StringComparer.OrdinalIgnoreCase).Any())
                return p;
            if (PeerPathMatches(p.Ip, p.ObservedIp, ip, observedIp)
                || PeerPathMatches(p.AlternateIp, p.AlternateObservedIp, ip, observedIp))
                return p;
        }

        return null;
    }

    /// <summary>
    /// 同名且只有一台身份相容的已有条目：无设备 Id 的后到路径并入已识别设备，
    /// 避免服务候选 IP 再拆出一行。两台都有不同设备 Id 时不合并。
    /// </summary>
    private DiscoveredPeer? FindCompatibleSameNamePeer(
        string machineName,
        string deviceId,
        IReadOnlyList<string> macs)
    {
        if (string.IsNullOrWhiteSpace(machineName)) return null;
        DiscoveredPeer? hit = null;
        foreach (var p in _peers.Values)
        {
            if (!string.Equals(p.MachineName, machineName, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!PeerIdentityCompatible(p, deviceId, macs))
                continue;
            if (hit != null && !ReferenceEquals(hit, p))
                return null;
            hit = p;
        }

        return hit;
    }

    private static bool PeerIdentityCompatible(DiscoveredPeer peer, string deviceId, IReadOnlyList<string> macs)
    {
        var peerId = (peer.DeviceId ?? "").Trim();
        if (deviceId.Length > 0 && peerId.Length > 0
            && !string.Equals(deviceId, peerId, StringComparison.OrdinalIgnoreCase))
            return false;
        if (macs.Count > 0 && peer.Macs is { Count: > 0 }
            && !peer.Macs.Intersect(macs, StringComparer.OrdinalIgnoreCase).Any())
            return false;
        // 至少一边已经有稳定身份，才允许跨地址认成同一台
        return deviceId.Length > 0 || peerId.Length > 0
               || macs.Count > 0 || peer.Macs is { Count: > 0 };
    }

    private void ApplyRememberedClass(DiscoveredPeer peer)
    {
        var id = (peer.DeviceId ?? "").Trim();
        if (id.Length > 0 && _peerClassById.TryGetValue(id, out var byId))
        {
            if (string.IsNullOrWhiteSpace(peer.DeviceClass)) peer.DeviceClass = byId.Class;
            if (string.IsNullOrWhiteSpace(peer.Platform)) peer.Platform = byId.Platform;
        }

        var name = (peer.MachineName ?? "").Trim();
        if (name.Length > 0 && _peerClassByName.TryGetValue(name, out var byName))
        {
            if (string.IsNullOrWhiteSpace(peer.DeviceClass)) peer.DeviceClass = byName.Class;
            if (string.IsNullOrWhiteSpace(peer.Platform)) peer.Platform = byName.Platform;
        }
    }

    /// <summary>把同名、身份不冲突的无 Id 副条目并进当前这条，避免设备管理出现双行。</summary>
    private bool AbsorbCompatibleSameNamePeers(DiscoveredPeer keep)
    {
        var name = (keep.MachineName ?? "").Trim();
        if (name.Length == 0) return false;
        var keepId = (keep.DeviceId ?? "").Trim();
        if (keepId.Length == 0 && keep.Macs is not { Count: > 0 })
            return false;

        var removed = false;
        foreach (var kv in _peers.ToList())
        {
            var other = kv.Value;
            if (ReferenceEquals(other, keep)) continue;
            if (!string.Equals(other.MachineName, name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!PeerIdentityCompatible(other, keepId, keep.Macs ?? []))
                continue;
            var otherId = (other.DeviceId ?? "").Trim();
            if (otherId.Length > 0 && keepId.Length > 0)
                continue;
            if (string.IsNullOrWhiteSpace(keep.DeviceClass) && !string.IsNullOrWhiteSpace(other.DeviceClass))
                keep.DeviceClass = other.DeviceClass;
            if (string.IsNullOrWhiteSpace(keep.Platform) && !string.IsNullOrWhiteSpace(other.Platform))
                keep.Platform = other.Platform;
            if (keepId.Length == 0 && otherId.Length > 0)
                keep.DeviceId = otherId;
            _peers.Remove(kv.Key);
            removed = true;
        }

        return removed;
    }

    private DiscoveredPeer? FindAdoptableLegacyPeer(string machineName, IReadOnlyList<string> macs)
    {
        if (string.IsNullOrWhiteSpace(machineName)) return null;
        foreach (var p in _peers.Values)
        {
            if (!string.Equals(p.MachineName, machineName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(p.DeviceId)) continue;
            if (macs.Count > 0 && p.Macs is { Count: > 0 }
                && !p.Macs.Intersect(macs, StringComparer.OrdinalIgnoreCase).Any())
                continue;
            return p;
        }

        return null;
    }

    private void UpsertPeer(
        string machineName,
        string ip,
        int tcpPort,
        string? observedIp,
        int origin,
        int stickySeconds,
        IEnumerable<string>? lanEpochIds = null,
        IEnumerable<string>? macs = null,
        string? deviceId = null,
        NicService.PacketArrivalKind localArrival = NicService.PacketArrivalKind.Unknown)
    {
        var changed = false;
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            var stickyUntil = stickySeconds > 0 ? now.AddSeconds(stickySeconds) : DateTime.MinValue;
            if (SignalingServerIdentity.IsServerPeer(machineName, deviceId))
                return;
            var normOrigin = origin is DiscoveryOrigin.Remote or DiscoveryOrigin.Service
                or DiscoveryOrigin.RelayNode or DiscoveryOrigin.Virtual
                ? origin
                : DiscoveryOrigin.Lan;
            if (!NicService.IsLocalArrival(localArrival))
                localArrival = ResolveLocalArrival(localArrival, IsUsableLanIpv4(observedIp) ? observedIp : ip);
            var localChannel = NicService.ToLocalChannel(localArrival);
            if (normOrigin == DiscoveryOrigin.Lan
                && !NicService.IsLocalArrival(localArrival)
                && !PeerNetworkPaths.IsPeerDirectPhysicalLanHost(observedIp)
                && !PeerNetworkPaths.IsPeerDirectPhysicalLanHost(ip))
                normOrigin = ClassifyNonLanOrigin(observedIp ?? ip, localArrival);
            var nextPort = tcpPort > 0 ? tcpPort : AnnounceTcpPort;
            var nextObserved = IsUsableLanIpv4(observedIp) ? observedIp! : "";
            var epochList = NormalizeEpochList(lanEpochIds);
            var macList = Wol.WolSender.NormalizeMacs(macs);
            var normDeviceId = (deviceId ?? "").Trim().ToLowerInvariant();
            var key = PeerEntryKey(machineName, normDeviceId, macList, ip);

            if (!_peers.TryGetValue(key, out var existing))
            {
                // 身份信息刚齐全（旧端开始发设备 Id / MAC）：接管同名的旧「无身份」条目，
                // 否则同名两台里会多出一条永不刷新的副行。
                existing = FindAdoptableLegacyPeer(machineName, macList);
                // 同一台机器的局域网宣告和服务快照可能分别带 DeviceId / MAC，键对不上就会拆成两行。
                existing ??= FindSameEndpointPeer(machineName, ip, nextObserved, macList);
                // 握手/候选地址常常不带设备 Id，且 IP 已换成另一块网卡。同名且身份不冲突时仍是同一台。
                existing ??= FindCompatibleSameNamePeer(machineName, normDeviceId, macList);
                if (existing is not null)
                {
                    var oldKey = _peers.FirstOrDefault(kv => ReferenceEquals(kv.Value, existing)).Key;
                    if (!string.IsNullOrEmpty(oldKey) && !string.Equals(oldKey, key, StringComparison.OrdinalIgnoreCase))
                        _peers.Remove(oldKey);
                }
            }

            if (existing is null)
            {
                _peers[key] = new DiscoveredPeer
                {
                    MachineName = machineName,
                    DeviceId = normDeviceId,
                    Ip = ip,
                    ObservedIp = nextObserved,
                    TcpPort = nextPort,
                    LastSeenUtc = now,
                    StickyUntilUtc = stickyUntil,
                    Origin = normOrigin,
                    Channels = DiscoveryOrigin.MergeChannels(
                        null,
                        NicService.IsLocalArrival(localArrival) ? DiscoveryOrigin.Lan : normOrigin,
                        localChannel),
                    LanEpochIds = epochList,
                    Macs = macList,
                    WiredLastSeenUtc = localArrival == NicService.PacketArrivalKind.Wired ? now : default,
                    WirelessLastSeenUtc = localArrival == NicService.PacketArrivalKind.Wireless ? now : default
                };
                ApplyRememberedClass(_peers[key]);
                changed = true;
            }
            else
            {
                // 键可能刚升级（ip: → mac: / dev:），按新键重新挂上
                _peers[key] = existing;
                if (normDeviceId.Length > 0
                    && !string.Equals(existing.DeviceId, normDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    existing.DeviceId = normDeviceId;
                    changed = true;
                }

                ApplyRememberedClass(existing);
                if (AbsorbCompatibleSameNamePeers(existing))
                    changed = true;

                if (macList.Count > 0 && !macList.SequenceEqual(existing.Macs, StringComparer.OrdinalIgnoreCase))
                {
                    existing.Macs = macList;
                    changed = true;
                }

                if (stickyUntil > existing.StickyUntilUtc)
                    existing.StickyUntilUtc = stickyUntil;

                if (MergePeerEpochs(existing, epochList))
                    changed = true;

                if (NicService.IsLocalArrival(localArrival))
                    MarkLocalArrival(existing, localArrival, now);
                else if (DeviceChannelKind.HasLocal(existing.Channels))
                {
                    var kept = existing.Channels.Where(c =>
                        c != DeviceChannelKind.WiredLocal || existing.HasRecentWiredArrival).Where(c =>
                        c != DeviceChannelKind.WirelessLocal || existing.HasRecentWirelessArrival).ToArray();
                    if (kept.Length != existing.Channels.Length)
                    {
                        existing.Channels = kept;
                        if (!DeviceChannelKind.HasLocal(existing.Channels)
                            && existing.Origin == DiscoveryOrigin.Lan)
                            existing.Origin = DiscoveryOrigin.Remote;
                        changed = true;
                    }
                }

                if (PeerPathMatches(existing.Ip, existing.ObservedIp, ip, nextObserved))
                {
                    var port = tcpPort > 0 ? tcpPort : existing.TcpPort;
                    var observed = nextObserved.Length > 0 ? nextObserved : existing.ObservedIp;
                    var nextOrigin = DiscoveryOrigin.Prefer(existing.Origin, normOrigin);
                    changed = changed
                              || existing.TcpPort != port
                              || !string.Equals(existing.ObservedIp, observed, StringComparison.OrdinalIgnoreCase)
                              || existing.Origin != nextOrigin;
                    existing.LastSeenUtc = now;
                    existing.TcpPort = port;
                    existing.ObservedIp = observed;
                    existing.Origin = nextOrigin;
                    existing.Channels = DiscoveryOrigin.MergeChannels(
                        existing.Channels, NicService.IsLocalArrival(localArrival) ? DiscoveryOrigin.Lan : normOrigin, localChannel);
                }
                else if (PeerPathMatches(existing.AlternateIp, existing.AlternateObservedIp, ip, nextObserved))
                {
                    var port = tcpPort > 0 ? tcpPort : (existing.AlternateTcpPort > 0 ? existing.AlternateTcpPort : existing.TcpPort);
                    var observed = nextObserved.Length > 0 ? nextObserved : existing.AlternateObservedIp;
                    var nextOrigin = DiscoveryOrigin.Prefer(existing.AlternateOrigin, normOrigin);
                    changed = changed
                              || existing.AlternateTcpPort != port
                              || !string.Equals(existing.AlternateObservedIp, observed, StringComparison.OrdinalIgnoreCase)
                              || existing.AlternateOrigin != nextOrigin;
                    existing.AlternateLastSeenUtc = now;
                    existing.AlternateTcpPort = port;
                    existing.AlternateObservedIp = observed;
                    existing.AlternateOrigin = nextOrigin;
                    existing.Channels = DiscoveryOrigin.MergeChannels(
                        existing.Channels, NicService.IsLocalArrival(localArrival) ? DiscoveryOrigin.Lan : normOrigin, localChannel);
                    // 副路径刚见到：提升为主路径，旧主路径降为副路径（连接优先最新）
                    SwapPeerPaths(existing);
                    changed = true;
                }
                else if (string.IsNullOrWhiteSpace(existing.AlternateIp)
                         || (now - existing.AlternateLastSeenUtc).TotalSeconds > 8)
                {
                    // 主路径仍新鲜时保留为副路径，避免双通路来回覆盖成单 IP 闪烁
                    if (!string.IsNullOrWhiteSpace(existing.Ip)
                        && (now - existing.LastSeenUtc).TotalSeconds <= 8)
                    {
                        existing.AlternateIp = existing.Ip;
                        existing.AlternateObservedIp = existing.ObservedIp;
                        existing.AlternateTcpPort = existing.TcpPort;
                        existing.AlternateOrigin = existing.Origin;
                        existing.AlternateLastSeenUtc = existing.LastSeenUtc;
                    }

                    existing.Ip = ip;
                    existing.ObservedIp = nextObserved;
                    existing.TcpPort = nextPort;
                    existing.Origin = DiscoveryOrigin.Prefer(existing.Origin, normOrigin);
                    existing.Channels = DiscoveryOrigin.MergeChannels(
                        existing.Channels, NicService.IsLocalArrival(localArrival) ? DiscoveryOrigin.Lan : normOrigin, localChannel);
                    existing.LastSeenUtc = now;
                    changed = true;
                }
                else
                {
                    // 已有两条路径：用新观测替换较旧的那条
                    if (existing.LastSeenUtc >= existing.AlternateLastSeenUtc)
                    {
                        existing.AlternateIp = ip;
                        existing.AlternateObservedIp = nextObserved;
                        existing.AlternateTcpPort = nextPort;
                        existing.AlternateOrigin = normOrigin;
                        existing.AlternateLastSeenUtc = now;
                    }
                    else
                    {
                        existing.Ip = ip;
                        existing.ObservedIp = nextObserved;
                        existing.TcpPort = nextPort;
                        existing.Origin = DiscoveryOrigin.Prefer(existing.Origin, normOrigin);
                        existing.LastSeenUtc = now;
                    }

                    existing.Channels = DiscoveryOrigin.MergeChannels(
                        existing.Channels, NicService.IsLocalArrival(localArrival) ? DiscoveryOrigin.Lan : normOrigin, localChannel);

                    changed = true;
                }
            }
        }

        if (changed)
            RaisePeersUpdated();
    }

    private static List<string> NormalizeEpochList(IEnumerable<string>? epochs)
    {
        if (epochs == null) return [];
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in epochs)
        {
            var e = (raw ?? "").Trim();
            if (e.Length == 0 || !seen.Add(e)) continue;
            list.Add(e);
        }

        return list;
    }

    private static bool MergePeerEpochs(DiscoveredPeer peer, List<string> incoming)
    {
        if (incoming.Count == 0) return false;
        peer.LanEpochIds ??= [];
        var changed = false;
        var set = new HashSet<string>(peer.LanEpochIds, StringComparer.OrdinalIgnoreCase);
        foreach (var e in incoming)
        {
            if (!set.Add(e)) continue;
            peer.LanEpochIds.Add(e);
            changed = true;
        }

        return changed;
    }

    private static bool PeerPathMatches(string? ip, string? observed, string incomingIp, string incomingObserved)
    {
        if (string.Equals(ip, incomingIp, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(incomingObserved)
            && string.Equals(ip, incomingObserved, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrWhiteSpace(observed)
            && (string.Equals(observed, incomingIp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(observed, incomingObserved, StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    private static void SwapPeerPaths(DiscoveredPeer peer)
    {
        (peer.Ip, peer.AlternateIp) = (peer.AlternateIp, peer.Ip);
        (peer.ObservedIp, peer.AlternateObservedIp) = (peer.AlternateObservedIp, peer.ObservedIp);
        (peer.TcpPort, peer.AlternateTcpPort) = (peer.AlternateTcpPort, peer.TcpPort);
        (peer.Origin, peer.AlternateOrigin) = (peer.AlternateOrigin, peer.Origin);
        (peer.LastSeenUtc, peer.AlternateLastSeenUtc) = (peer.AlternateLastSeenUtc, peer.LastSeenUtc);
    }

    private void RaisePeersUpdated()
    {
        CancellationToken token;
        lock (_notifyGate)
        {
            try { _notifyCts?.Cancel(); } catch { /* ignore */ }
            try { _notifyCts?.Dispose(); } catch { /* ignore */ }
            _notifyCts = new CancellationTokenSource();
            token = _notifyCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(UiSettleMs, token).ConfigureAwait(false);
                if (token.IsCancellationRequested) return;
                PeersUpdated?.Invoke(GetPeers());
            }
            catch (OperationCanceledException)
            {
                // 窗口内又有新发现：等下一轮合并完成
            }
            catch
            {
                // ignore
            }
        }, token);
    }

    /// <summary>立刻把当前发现表推给订阅方（手动刷新发现后调用）。</summary>
    public void FlushPeersUpdated()
    {
        lock (_notifyGate)
        {
            try { _notifyCts?.Cancel(); } catch { /* ignore */ }
        }

        try { PeersUpdated?.Invoke(GetPeers()); }
        catch { /* ignore */ }
    }

    /// <summary>请名为 <paramref name="targetMachine"/> 的对端主动连回本机。未在布局中的实例会忽略。</summary>
    public async Task RequestDialAsync(string localIp, int tcpPort, CancellationToken ct = default)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new DialRequestPayload
        {
            Kind = DialRequestKind,
            SourceMachine = LocalMachine,
            Ip = localIp,
            TcpPort = tcpPort
        });
        await TryBroadcastRawAsync(payload, ct).ConfigureAwait(false);
    }

    /// <summary>回连顺序：实际收到包的来源地址优先，其次宣告地址。不可路由地址丢弃。</summary>
    public static List<string> OrderConnectIps(string? advertised, string? observed)
    {
        var list = new List<string>(2);
        Add(observed);
        Add(advertised);
        return list;

        void Add(string? ip)
        {
            if (!IsUsableLanIpv4(ip)) return;
            if (list.Exists(x => string.Equals(x, ip, StringComparison.OrdinalIgnoreCase)))
                return;
            list.Add(ip!);
        }
    }

    public static bool IsUsableLanIpv4(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (!IPAddress.TryParse(ip, out var addr)) return false;
        if (addr.AddressFamily != AddressFamily.InterNetwork) return false;
        if (IPAddress.IsLoopback(addr)) return false;
        var b = addr.GetAddressBytes();
        if (b[0] == 0 || b[0] >= 224) return false;
        if (b[0] == 169 && b[1] == 254) return false;
        return true;
    }

    private static string? ObservedIpv4(IPEndPoint remote)
    {
        var text = SenderIpv4(remote);
        return IsUsableLanIpv4(text) ? text : null;
    }

    /// <summary>UDP 来源 IPv4（含公网），用于匹配探测目标来源。</summary>
    private static string? SenderIpv4(IPEndPoint remote)
    {
        var a = remote.Address;
        if (a.AddressFamily == AddressFamily.InterNetworkV6 && a.IsIPv4MappedToIPv6)
            a = a.MapToIPv4();
        if (a.AddressFamily != AddressFamily.InterNetwork)
            return null;
        if (IPAddress.IsLoopback(a))
            return a.ToString();
        return a.ToString();
    }

    public void Stop()
    {
        var loop = _loop;
        var cts = _cts;
        var udp = _udp;

        _loop = null;
        _cts = null;
        _udp = null;
        _subnetBroadcast = null;

        try { cts?.Cancel(); } catch { /* ignore */ }

        try { udp?.Close(); } catch { /* ignore */ }
        try { udp?.Dispose(); } catch { /* ignore */ }

        try { cts?.Dispose(); } catch { /* ignore */ }

        try { loop?.Wait(TimeSpan.FromMilliseconds(500)); } catch { /* ignore */ }

        lock (_gate)
        {
            _heardLocalWiredIps.Clear();
            _heardLocalWirelessIps.Clear();
        }
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 子网限播优先；成功则不再发 255.255.255.255（虚拟/VPN/WSL 口上全播常 HostUnreachable，调试器会刷屏）。
    /// /32 点对点（广播地址=本机）无广播面，直接跳过（依赖探测单播）。
    /// </summary>
    private static async Task<bool> TryAnnounceBroadcastAsync(
        UdpClient sock, byte[] payload, int udpPort, IPAddress? subnetBroadcast, string? localIpv4)
    {
        if (subnetBroadcast != null && IsHostOnlyBroadcast(subnetBroadcast, localIpv4))
            return false;

        var sent = false;
        if (subnetBroadcast != null)
        {
            sent = await TrySendUdpAsync(sock, payload, new IPEndPoint(subnetBroadcast, udpPort))
                .ConfigureAwait(false);
        }

        if (!sent)
        {
            sent = await TrySendUdpAsync(sock, payload, new IPEndPoint(IPAddress.Broadcast, udpPort))
                .ConfigureAwait(false);
        }

        return sent;
    }

    private static async Task<bool> TrySendUdpAsync(UdpClient sock, byte[] payload, IPEndPoint ep)
    {
        try
        {
            await sock.SendAsync(payload, payload.Length, ep).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static bool IsHostOnlyBroadcast(IPAddress broadcast, string? localIpv4)
        => !string.IsNullOrWhiteSpace(localIpv4)
           && IPAddress.TryParse(localIpv4, out var local)
           && broadcast.Equals(local);

    private static IPAddress? TryComputeBroadcast(string ip, string? mask)
    {
        try
        {
            var ipBytes = IPAddress.Parse(ip).GetAddressBytes();
            var maskBytes = IPAddress.Parse(string.IsNullOrWhiteSpace(mask) ? "255.255.255.0" : mask)
                .GetAddressBytes();
            if (ipBytes.Length != 4 || maskBytes.Length != 4) return null;
            var b = new byte[4];
            for (var i = 0; i < 4; i++)
                b[i] = (byte)(ipBytes[i] | (byte)~maskBytes[i]);
            return new IPAddress(b);
        }
        catch
        {
            return null;
        }
    }

    private sealed class DiscoveryPacket
    {
        public string MachineName { get; set; } = "";
        /// <summary>设备唯一 Id（32 位 hex）；旧端忽略、旧包没有。</summary>
        public string? DeviceId { get; set; }
        public string Ip { get; set; } = "";
        public int TcpPort { get; set; }
        /// <summary>可选：local/lan | remote | service/relay。旧端忽略。</summary>
        public string? Origin { get; set; }
        /// <summary>本机物理/无线口广播域世代；旧端忽略。</summary>
        public List<string>? LanEpochIds { get; set; }

        /// <summary>
        /// 本机物理网卡 MAC（仅当本机 WOL 能力已就绪）：对端据此判断能否唤醒本机。
        /// 旧端忽略。
        /// </summary>
        public List<string>? Macs { get; set; }
    }
}
