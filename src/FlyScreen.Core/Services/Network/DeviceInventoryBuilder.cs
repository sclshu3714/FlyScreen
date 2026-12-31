using System.Net;
using System.Net.Sockets;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;

namespace FlyScreen.Services.Network;

/// <summary>
/// 聚合发现表 + 布局槽位 + 中转扫描/历史绑定 → 设备管理全量清单。
/// 类型由本机路径身份决定：PhysicalLan=本地；VirtualOverlay=远程/组网；Signaling=服务。
/// </summary>
public static class DeviceInventoryBuilder
{
    public static List<DeviceInventoryItem> Build(
        IEnumerable<DiscoveredPeer> peers,
        IReadOnlyList<MachineSlot> slots,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        IReadOnlyList<RemoteBinding>? bindings,
        string localMachineName,
        string? projectingPeerName = null,
        string? localDisplayIp = null,
        PeerPathContext? pathContext = null,
        DeviceLedger? ledger = null)
        => Build(peers, slots, endpoints, bindings, localMachineName,
            string.IsNullOrWhiteSpace(projectingPeerName)
                ? null
                : new[] { projectingPeerName.Trim() },
            localDisplayIp,
            pathContext,
            ledger);

    public static List<DeviceInventoryItem> Build(
        IEnumerable<DiscoveredPeer> peers,
        IReadOnlyList<MachineSlot> slots,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        IReadOnlyList<RemoteBinding>? bindings,
        string localMachineName,
        IEnumerable<string>? projectingPeerNames,
        string? localDisplayIp = null,
        PeerPathContext? pathContext = null,
        DeviceLedger? ledger = null)
    {
        var paths = pathContext ?? PeerPathContext.Empty;
        SignalingServerIdentity.SyncEndpoints(endpoints);
        var peerList = (peers as IReadOnlyList<DiscoveredPeer> ?? peers?.ToList() ?? [])
            .Where(p => !SignalingServerIdentity.IsServerPeer(p.MachineName, p.DeviceId))
            .ToList();
        var projecting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (projectingPeerNames != null)
        {
            foreach (var n in projectingPeerNames)
            {
                var t = (n ?? "").Trim();
                if (t.Length > 0) projecting.Add(t);
            }
        }

        var localIp = (localDisplayIp ?? "").Trim();
        var heardWired = AcceptLocalDisplayIp(paths.HeardLocalWired);
        var heardWireless = AcceptLocalDisplayIp(paths.HeardLocalWireless);
        // 本机地址以实测为准：TCP 本地端点，或发现收包口的单播 IP。
        // 宣告网卡是多虚拟网卡机器上的猜测值，可能落到 199.x 之类的虚拟口。
        var liveLocal = AcceptLiveLocalDisplayIp(paths.LiveLocalAddress, paths);
        if (liveLocal.Length > 0)
            localIp = liveLocal;
        else if (heardWired.Length > 0)
            localIp = heardWired;
        else if (heardWireless.Length > 0)
            localIp = heardWireless;
        // 没有实测、且宣告值根本不是本机任一网卡地址时，退回本机可用网卡，避免显示虚拟/别人的 IP
        else if (IsUnusableDisplayHost(localIp) || !IsOwnNicAddress(localIp))
            localIp = PickFallbackLocalIp() ?? localIp;
        var list = new List<DeviceInventoryItem>();
        var peerByName = peerList
            .Where(p => !string.IsNullOrWhiteSpace(p.MachineName))
            .GroupBy(p => p.MachineName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.LastSeenUtc).First(), StringComparer.OrdinalIgnoreCase);

        var slotByName = new Dictionary<string, (MachineSlot Slot, int Index)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            if (string.IsNullOrWhiteSpace(s.Name)) continue;
            slotByName[s.Name.Trim()] = (s, i);
        }

        // 槽位身份键 → 格位：同名两台各占一格，只能按 PeerId 命中，光看名字永远落到第一格
        var slotById = new Dictionary<string, (MachineSlot Slot, int Index)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, val) in slotByName)
        {
            var id = (val.Slot.DeviceId ?? "").Trim();
            if (id.Length > 0) slotById[id] = val;
        }

        var listedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(localMachineName))
            listedNames.Add(localMachineName);

        // —— 本机 + PhysicalLan 路径 + 布局槽位（无服务/远程排斥时）→ 本地 ——
        var localNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(localMachineName))
            localNames.Add(localMachineName);
        foreach (var (name, peer) in peerByName)
        {
            if (string.Equals(name, localMachineName, StringComparison.OrdinalIgnoreCase))
            {
                localNames.Add(name);
                continue;
            }

            if (SignalingServerIdentity.IsServerPeer(name, peer.DeviceId))
                continue;

            if (MatchesRemoteEndpoint(name, peer, endpoints))
                continue;

            var inService = IsServiceConfiguredPeer(name, peer, endpoints, paths);
            var pathKind = paths.Resolve(name, peer, inService);
            if (pathKind == PeerPathKind.PhysicalLan)
            {
                localNames.Add(name);
                continue;
            }

            if (pathKind is PeerPathKind.Signaling or PeerPathKind.VirtualOverlay)
                continue;
            if (inService || peer.Origin == DiscoveryOrigin.Service)
                continue;
            if (peer.Origin is DiscoveryOrigin.Remote or DiscoveryOrigin.Virtual || IsCrossNetworkPeer(peer))
                continue;

            if ((peer.Origin == DiscoveryOrigin.Lan || peer.AlternateOrigin == DiscoveryOrigin.Lan)
                && (PeerNetworkPaths.HasPhysicalLanEvidence(peer, paths.LocallyHeardEpochs)
                    || paths.PhysicalLanPeers.Contains(name)))
                localNames.Add(name);
        }
        foreach (var name in slotByName.Keys)
        {
            // 身份键不是机器名：脏槽位不得冒充一台「设备管理里没有」的设备
            if (PeerId.IsDeviceKey(name))
                continue;

            if (string.Equals(name, localMachineName, StringComparison.OrdinalIgnoreCase))
            {
                localNames.Add(name);
                continue;
            }

            if (SignalingServerIdentity.IsServerName(name))
                continue;

            if (peerByName.TryGetValue(name, out var p))
            {
                if (MatchesRemoteEndpoint(name, p, endpoints))
                    continue;
                var inService = IsServiceConfiguredPeer(name, p, endpoints, paths);
                var pathKind = paths.Resolve(name, p, inService);
                if (pathKind == PeerPathKind.PhysicalLan)
                {
                    localNames.Add(name);
                    continue;
                }

                if (pathKind is PeerPathKind.Signaling or PeerPathKind.VirtualOverlay)
                    continue;
                if (inService
                    || p.Origin == DiscoveryOrigin.Service
                    || p.Origin is DiscoveryOrigin.Remote or DiscoveryOrigin.Virtual
                    || IsCrossNetworkPeer(p))
                    continue;
            }
            else if (paths.PhysicalLanPeers.Contains(name))
            {
                localNames.Add(name);
            }
        }

        foreach (var name in localNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            peerByName.TryGetValue(name, out var peer);
            var isLocal = string.Equals(name, localMachineName, StringComparison.OrdinalIgnoreCase);
            // 槽位绑定的身份键（dev:{id}）是这台机器最稳的身份：发现包/服务快照缺 Id 时也要用它，
            // 否则同一台机器会同时出现「local:名字」与「dev:id」两行，台账也各记一条。
            var hasSlot = slotById.TryGetValue(PeerId.For(peer?.DeviceId, name), out var slotInfo);
            if (!hasSlot) hasSlot = slotByName.TryGetValue(name, out slotInfo);
            var slot = hasSlot ? slotInfo.Slot : null;
            var deviceId = ResolvePeerDeviceId(isLocal, peer, slot, name, paths);
            if (deviceId.Length == 0)
                deviceId = UniqueServiceDeviceId(name, endpoints);
            var nameKey = PeerId.For(deviceId, name);
            var inLayout = slot != null;
            var online = peer != null || (inLayout && (slot!.OutboundOk || slot.InboundOk || isLocal));
            if (isLocal) online = true;

            var address = "—";
            if (isLocal && !string.IsNullOrWhiteSpace(localIp) && localIp != "0.0.0.0")
            {
                var port = peer is { TcpPort: > 0 } ? peer.TcpPort : 15155;
                address = $"{localIp}:{port}";
            }
            // 连接配置端点的地址（信令服务/远程配置本身）不是这台设备的地址：
            // 代注册场景下它会被当成「设备 IP」漏进来，必须弃用后回退到槽位/实测地址。
            else if (peer != null && !string.IsNullOrWhiteSpace(peer.Ip) && !IsEndpointHost(peer.Ip, endpoints))
                address = peer.TcpPort > 0 ? $"{peer.Ip}:{peer.TcpPort}" : peer.Ip;
            else if (inLayout && !string.IsNullOrWhiteSpace(slot!.ResolvedIp)
                     && !IsEndpointHost(slot!.ResolvedIp, endpoints))
                address = slot.ResolvedIp;

            // 局域网对端同样以 socket 实测地址为准（对端自报的可能是它选错的虚拟网卡）
            if (!isLocal)
            {
                address = WithLiveHost(LiveHostOf(paths, nameKey, name), address);
                // 原地址（端点/不可用）被丢弃、只剩实测主机时，用对端宣告端口补齐
                if (peer is { TcpPort: > 0 }
                    && IPAddress.TryParse(address, out var liveIp)
                    && liveIp.AddressFamily == AddressFamily.InterNetwork)
                    address = $"{address}:{peer.TcpPort}";
            }

            var isProjecting = !isLocal && projecting.Contains(name);

            // 地址来源：本机与对端都用链路实测；无实测才回退自报值并标注
            var liveHost = isLocal ? "" : LiveHostOf(paths, nameKey, name);
            var addressSource = isLocal
                ? (string.IsNullOrWhiteSpace(paths.LiveLocalAddress)
                   && string.IsNullOrWhiteSpace(paths.HeardLocalWired)
                   && string.IsNullOrWhiteSpace(paths.HeardLocalWireless)
                    ? DeviceAddressSource.SelfReported
                    : DeviceAddressSource.Link)
                : (!string.IsNullOrWhiteSpace(liveHost)
                    ? DeviceAddressSource.Link
                    : DeviceAddressSource.SelfReported);
            var addressDisplay = address;
            if (isLocal)
                addressDisplay = FormatLocalMachineAddressDisplay(address, paths);

            var status = online ? "在线" : "离线";
            if (inLayout)
                status += $" · 已在布局：{slot!.PositionLabel}";
            else if (isLocal)
                status += " · 本机";
            else
                status += " · 未加入布局";
            if (isProjecting)
                status += " · 投影中";

            list.Add(new DeviceInventoryItem
            {
                Id = PeerItemId(name, deviceId, peer?.Macs is { Count: > 0 } m0 ? m0[0] : null, "local:", null),
                Name = isLocal ? $"{name}（本机）" : name,
                DeviceId = deviceId,
                Kind = DeviceInventoryItem.KindLocal,
                Address = address,
                AddressDisplay = addressDisplay,
                AddressSource = addressSource,
                StatusText = status,
                IsOnline = online,
                IsLocalMachine = isLocal,
                LayoutSlotIndex = inLayout ? slotInfo.Index : -1,
                LayoutPositionLabel = inLayout ? slot!.PositionLabel : "",
                IsProjecting = isProjecting,
                Macs = peer?.Macs is { Count: > 0 } peerMacs
                    ? [.. peerMacs]
                    : [],
                Peer = peer,
                // 布局同步会把别人电脑的布局带到本机：只有名字、本机没发现、也没连上（槽位未通）的槽位
                // 只是占位，不是本机发现的数据（不进台账、不在设备管理里列出）
                IsSlotOnly = !isLocal && peer == null && !online
            });
            listedNames.Add(name);
        }

        // 已列出的「名字+地址主机」，用于双通路并存时拆行，而不是来回改同一行 IP
        var listedPathKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 已列出的行身份键（设备 Id / MAC / 名字+IP）：判断「是不是同一台机器」只能靠这里
        var listedRowKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 已列出的设备 Id：服务快照里同名同 IP 的两台靠它分开，不会被名字去重吞掉
        var listedDeviceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in list)
        {
            listedPathKeys.Add(PathKey(item.Name, item.Address));
            listedRowKeys.Add(RowKey(item));
            if (item.DeviceId.Length > 0) listedDeviceIds.Add(item.DeviceId);
        }

        // —— 同名但确实是另一台机器：各自占一行 ——
        // 显示成同名同 IP 是允许的，但绝不能并成同一条数据：
        // 主行只代表该名字下最新的一条，其余按「设备 Id → MAC → 名字+IP」逐台列出。
        foreach (var peer in peerList)
        {
            var peerName = (peer.MachineName ?? "").Trim();
            if (peerName.Length == 0) continue;
            if (string.Equals(peerName, localMachineName, StringComparison.OrdinalIgnoreCase)) continue;
            if (SignalingServerIdentity.IsServerPeer(peerName, peer.DeviceId)) continue;
            if (peerByName.TryGetValue(peerName, out var primary) && ReferenceEquals(primary, peer)) continue;

            var rowKey = RowKey(peer);
            if (!listedRowKeys.Add(rowKey)) continue;

            var inService = IsServiceConfiguredPeer(peerName, peer, endpoints, paths);
            var peerPathKind = paths.Resolve(peerName, peer, inService);
            var kind = peerPathKind switch
            {
                PeerPathKind.PhysicalLan => DeviceInventoryItem.KindLocal,
                PeerPathKind.Signaling => DeviceInventoryItem.KindService,
                PeerPathKind.VirtualOverlay => DeviceInventoryItem.KindRemote,
                _ => inService || peer.Origin == DiscoveryOrigin.Service
                    ? DeviceInventoryItem.KindService
                    : DeviceInventoryItem.KindRemote
            };

            var host = !IsUnusableDisplayHost(peer.Ip) ? peer.Ip : peer.ObservedIp;
            var twinAddress = FormatPeerAddress(host, peer.TcpPort);
            var twinMacs = peer.Macs is { Count: > 0 } pm ? [.. pm] : new List<string>();
            var twinDeviceId = (peer.DeviceId ?? "").Trim().ToLowerInvariant();

            var twinHost = AddressHost(twinAddress);
            // 同名且地址相同的重复发现不另起一行；地址不同才是另一台当前设备。
            if (twinHost.Length > 0 && list.Any(i =>
                    !i.IsLocalMachine
                    && string.Equals(DisplayNameKey(i), peerName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(AddressHost(i.Address), twinHost, StringComparison.OrdinalIgnoreCase)))
                continue;

            // 服务候选 IP / 握手自报地址常常和局域网实测地址不同，但只要设备 Id 不冲突就是同一台。
            var twinProbe = new DeviceInventoryItem
            {
                Name = peerName,
                DeviceId = twinDeviceId,
                Address = twinAddress,
                Macs = twinMacs
            };
            if (list.Any(i => IsSameDevice(i, twinProbe) || IsIncompleteSameDevice(i, twinProbe, list)))
                continue;

            var twinStatus = "在线";
            if (twinMacs.Count > 0) twinStatus += $" · MAC {twinMacs[0]}";
            else if (twinDeviceId.Length >= 8) twinStatus += $" · ID {twinDeviceId[..8]}";

            // 同名第二台自己是否已在布局，同样按身份键查，不能借用第一台的格位
            var twinHasSlot = slotById.TryGetValue(PeerId.For(twinDeviceId, peerName), out var twinSlot);
            if (twinHasSlot)
                twinStatus += $" · 已在布局：{twinSlot!.Slot.PositionLabel}";
            else
                twinStatus += " · 未加入布局";

            list.Add(new DeviceInventoryItem
            {
                Id = PeerItemId(peerName, twinDeviceId, FirstMac(twinMacs), "peer:", twinAddress),
                Name = peerName,
                DeviceId = twinDeviceId,
                Kind = kind,
                Address = twinAddress,
                AddressSource = DeviceAddressSource.SelfReported,
                StatusText = twinStatus,
                IsOnline = true,
                LayoutSlotIndex = twinHasSlot ? twinSlot!.Index : -1,
                LayoutPositionLabel = twinHasSlot ? twinSlot!.Slot.PositionLabel : "",
                Macs = twinMacs,
                Peer = peer
            });
            if (twinDeviceId.Length > 0) listedDeviceIds.Add(twinDeviceId);
        }

        // —— 远程配置 / 服务 / 虚拟组网发现 ——
        foreach (var (name, peer) in peerByName.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (listedNames.Contains(name)) continue;
            if (SignalingServerIdentity.IsServerPeer(name, peer.DeviceId)) continue;

            var overlayHit = PeerNetworkPaths.HasVirtualOverlayEvidence(peer)
                             || peer.Origin == DiscoveryOrigin.Virtual
                             || peer.AlternateOrigin == DiscoveryOrigin.Virtual;
            // 旧配置若把虚拟局域网地址填进「远程」，仍按虚拟处理，远程只留给真正可直连的设备
            var remoteConfigured = !overlayHit
                                   && (MatchesRemoteEndpoint(name, peer, endpoints)
                                       || MatchesRemoteEndpointName(name, endpoints));
            var serviceConfigured = !remoteConfigured && IsServiceConfiguredPeer(name, peer, endpoints, paths);
            var pathKind = paths.Resolve(name, peer, serviceConfigured);
            if (pathKind == PeerPathKind.PhysicalLan)
                continue;

            var overlayVirtual = !remoteConfigured && !serviceConfigured
                                 && (pathKind == PeerPathKind.VirtualOverlay || overlayHit);
            var overlayRemote = overlayVirtual
                                || (!remoteConfigured && !serviceConfigured
                                    && (peer.Origin == DiscoveryOrigin.Remote
                                        || IsCrossNetworkPeer(peer)));
            if (!remoteConfigured && !serviceConfigured && !overlayRemote)
                continue;

            string address;
            if (serviceConfigured)
            {
                // 信令/中继快照里的候选地址，是对端自己上报的网卡列表，不是它与本机实际连通的地址：
                // 两台机器各自的路由器都用 192.168.31.0/24 时，那个「同网段」候选其实跨站不通。
                // 这里一律不猜，只等下方用链路实测地址覆盖；没有实测就显示「—」。
                address = "—";
            }
            else if ((IsUnusableDisplayHost(peer.Ip) || IsEndpointHost(peer.Ip, endpoints))
                     && (IsUnusableDisplayHost(peer.ObservedIp) || IsEndpointHost(peer.ObservedIp, endpoints)))
            {
                continue;
            }
            else
            {
                var host = !IsUnusableDisplayHost(peer.Ip) && !IsEndpointHost(peer.Ip, endpoints)
                    ? peer.Ip
                    : peer.ObservedIp;
                address = FormatPeerAddress(host, peer.TcpPort);
            }

            // 握手成功后以 TCP socket 实测的对端地址为准（保留原端口）
            var pathKeyId = PeerId.For(peer.DeviceId, name);
            address = WithLiveHost(LiveHostOf(paths, pathKeyId, name), address);
            // 除远程配置行本身，信令服务端点地址永远不能当设备地址展示
            if (!remoteConfigured && IsEndpointHost(address, endpoints))
                address = "—";

            var deviceId = LiveDeviceIdOf(paths, pathKeyId, name);
            if (deviceId.Length == 0) deviceId = (peer.DeviceId ?? "").Trim().ToLowerInvariant();
            // 有设备 Id 时以它做去重键：同一台机器双通路也只留一行（地址取最可信），
            // 同名同 IP 的两台机器则天然分开。
            var pathKey = deviceId.Length > 0 ? "dev:" + deviceId.ToLowerInvariant() : PathKey(name, address);
            if (!listedPathKeys.Add(pathKey)) continue;

            var path = new PeerPath(peer.Ip, peer.ObservedIp, peer.TcpPort, peer.Origin, peer);
            var addressSource = !string.IsNullOrWhiteSpace(LiveHostOf(paths, pathKeyId, name))
                ? DeviceAddressSource.Link
                : (address == "—" ? DeviceAddressSource.Unknown : DeviceAddressSource.SelfReported);
            DeviceInventoryItem item;
            if (remoteConfigured)
            {
                item = BuildNonLocalFromPath(
                    name, path, DeviceInventoryItem.KindRemote, "来自远程配置",
                    slots, bindings, endpoints, projecting, addressOverride: address,
                    deviceId: deviceId, addressSource: addressSource);
            }
            else if (serviceConfigured)
            {
                item = BuildNonLocalFromPath(
                    name, path, DeviceInventoryItem.KindService, "来自服务",
                    slots, bindings, endpoints, projecting, addressOverride: address,
                    deviceId: deviceId, addressSource: addressSource);
            }
            else if (overlayVirtual || overlayHit)
            {
                // 虚拟局域网自动发现：类型「虚拟」，仍属远程一类，不能加入电脑布局
                item = BuildNonLocalFromPath(
                    name, path, DeviceInventoryItem.KindRemote, "来自组网",
                    slots, bindings, endpoints, projecting, addressOverride: address,
                    deviceId: deviceId, addressSource: addressSource);
            }
            else
            {
                item = BuildNonLocalFromPath(
                    name, path, DeviceInventoryItem.KindRemote, "来自远程",
                    slots, bindings, endpoints, projecting, addressOverride: address,
                    deviceId: deviceId, addressSource: addressSource);
            }

            list.Add(item);
            listedNames.Add(name);
        }

        // 中转 DiscoveredDevices：仅兜底尚未列出的名字；不再拆闪烁的旁路本地行
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if (ep.State != ConnectionEndpoint.StateConnected) continue;
            var discovered = ep.DiscoveredDevices?.ToArray();
            if (discovered is not { Length: > 0 }) continue;

            foreach (var d in discovered)
            {
                if (string.IsNullOrWhiteSpace(d.Name)) continue;
                var key = d.Name.Trim();
                if (SignalingServerIdentity.IsServerPeer(key, d.Id)) continue;
                peerByName.TryGetValue(key, out var knownPeer);
                // 本机已有 PhysicalLan 路径：不进服务数据（勿用 RFC1918 数字重合）
                if (paths.ShouldOmitFromServiceList(key, knownPeer)) continue;
                if (MatchesRemoteEndpointName(key, endpoints)) continue;
                // 有设备 Id 按 Id 去重：同名同 IP 的两台机器是两条独立记录；旧端无 Id 才按名字
                var devId = (d.Id ?? "").Trim().ToLowerInvariant();
                if (devId.Length > 0 && listedDeviceIds.Contains(devId))
                    continue;
                // 同名行已由上面的服务/远程循环建过（那一刻可能还没拿到设备 Id）：
                // 把 Id 补给它、复用同一行，否则同一台机器会多出一条周期闪现的重复行。
                var sameName = list.Find(i =>
                    !i.IsLocalMachine
                    && string.Equals(i.Name, key, StringComparison.OrdinalIgnoreCase)
                    && (i.DeviceId.Length == 0
                        || devId.Length == 0
                        || string.Equals(i.DeviceId, devId, StringComparison.OrdinalIgnoreCase)));
                if (sameName != null)
                {
                    if (devId.Length > 0 && sameName.DeviceId.Length == 0)
                    {
                        sameName.DeviceId = devId;
                        sameName.Id = "dev:" + devId;
                        listedDeviceIds.Add(devId);
                        listedPathKeys.Add("dev:" + devId);
                    }

                    // 服务快照里的 MAC / 端点必须并进已有行，否则远程侧睡眠后没有唤醒入口
                    var relayMacs = Wol.WolSender.NormalizeMacs(d.Macs);
                    if (relayMacs.Count > 0)
                    {
                        var union = Wol.WolSender.NormalizeMacs(sameName.Macs.Concat(relayMacs));
                        if (union.Count != sameName.Macs.Count)
                            sameName.Macs = union;
                    }

                    if (string.IsNullOrWhiteSpace(sameName.EndpointId))
                        sameName.EndpointId = ep.Id;

                    continue;
                }

                if (devId.Length == 0 && listedNames.Contains(key))
                    continue;

                var liveHost = paths.LivePeerAddresses.GetValueOrDefault(key);
                // 候选地址来自中继快照里对端自报的网卡，不代表与本站可达；没有链路实测就留空
                var address = WithLiveHost(liveHost, "—");
                if (IsEndpointHost(address, endpoints))
                    address = "—";
                var addressSource = !string.IsNullOrWhiteSpace(liveHost)
                    ? DeviceAddressSource.Link
                    : (address == "—" ? DeviceAddressSource.Unknown : DeviceAddressSource.SelfReported);
                var pathKey = devId.Length > 0 ? "dev:" + devId : PathKey(key, address);
                if (!listedPathKeys.Add(pathKey)) continue;

                var bound = (bindings ?? Array.Empty<RemoteBinding>()).FirstOrDefault(b =>
                    string.Equals(b.EndpointId, ep.Id, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(b.RemoteName, key, StringComparison.OrdinalIgnoreCase));
                var isBound = bound != null && !string.IsNullOrWhiteSpace(bound.BoundLocalDeviceId);
                var isProjecting = projecting.Contains(key);

                var statusNew = d.Online ? "在线" : "离线";
                if (d.RttMs is int rtt) statusNew += $" · {rtt}ms";
                statusNew += " · 来自服务";
                statusNew += FormatProjectStatus(isProjecting, isBound, bound, slots);

                list.Add(new DeviceInventoryItem
                {
                    // 服务端下发的 d.Id 就是设备 DeviceId，直接当行主键：跨路径稳定、同名可区分
                    Id = devId.Length > 0 ? "dev:" + devId : "svc-dev:" + ep.Id + ":" + key,
                    Name = key,
                    DeviceId = devId,
                    Kind = DeviceInventoryItem.KindService,
                    Address = address,
                    AddressSource = addressSource,
                    StatusText = statusNew,
                    IsOnline = d.Online,
                    Macs = Wol.WolSender.NormalizeMacs(d.Macs),
                    IsBound = isBound,
                    IsProjecting = isProjecting,
                    BoundLocalDeviceId = bound?.BoundLocalDeviceId ?? "",
                    BoundPositionLabel = isBound
                        ? (slots.FirstOrDefault(s =>
                            string.Equals(s.Name, bound!.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))?.PositionLabel ?? "")
                        : "",
                    EndpointId = ep.Id,
                    RttMs = d.RttMs
                });
                listedNames.Add(key);
                if (devId.Length > 0) listedDeviceIds.Add(devId);
            }
        }

        // 历史影子绑定
        foreach (var b in bindings ?? Array.Empty<RemoteBinding>())
        {
            if (string.IsNullOrWhiteSpace(b.RemoteName) && string.IsNullOrWhiteSpace(b.Endpoint))
                continue;
            var name = string.IsNullOrWhiteSpace(b.RemoteName) ? b.Endpoint : b.RemoteName;
            if (SignalingServerIdentity.IsServerName(name)) continue;
            if (listedNames.Contains(name)) continue;
            if (list.Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)
                              && i.Kind != DeviceInventoryItem.KindLocal))
                continue;

            var bound = !string.IsNullOrWhiteSpace(b.BoundLocalDeviceId);
            var online = b.State is RemoteBinding.StateBound or RemoteBinding.StateProjecting;
            var isProjecting = projecting.Contains(name);
            var status = online ? "在线" : "离线";
            status += FormatProjectStatus(isProjecting, bound, bound ? b : null, slots);
            var shadowLiveHost = paths.LivePeerAddresses.GetValueOrDefault(name);
            var shadowDeviceId = (paths.LivePeerDeviceIds.GetValueOrDefault(name) ?? "").Trim().ToLowerInvariant();

            list.Add(new DeviceInventoryItem
            {
                Id = shadowDeviceId.Length > 0 ? "dev:" + shadowDeviceId : "remote:" + b.RemoteId,
                Name = name,
                DeviceId = shadowDeviceId,
                Kind = b.Mode == RemoteBinding.ModeRelay
                    ? DeviceInventoryItem.KindService
                    : DeviceInventoryItem.KindRemote,
                Address = WithLiveHost(
                    shadowLiveHost,
                    string.IsNullOrWhiteSpace(b.Endpoint) ? "—" : b.Endpoint),
                AddressSource = !string.IsNullOrWhiteSpace(shadowLiveHost)
                    ? DeviceAddressSource.Link
                    : DeviceAddressSource.SelfReported,
                StatusText = status,
                IsOnline = online,
                IsBound = bound,
                IsProjecting = isProjecting,
                BoundLocalDeviceId = b.BoundLocalDeviceId,
                BoundPositionLabel = bound
                    ? (slots.FirstOrDefault(s =>
                        string.Equals(s.Name, b.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))?.PositionLabel ?? "")
                    : "",
                EndpointId = b.EndpointId,
                RttMs = b.RttMs
            });
        }

        // 同一台设备只留一行，通道取并集（本地 + 远程 + 信令可同时存在）。
        var collapsed = CollapseSameDevice(list);
        collapsed = MergeIncompleteSameDevice(collapsed);
        ApplyDeviceChannels(collapsed, peerList, endpoints, paths, localMachineName);
        ApplyNameHints(collapsed);
        var merged = ledger is null ? collapsed : ledger.MergeInto(collapsed);
        merged = CollapseSameDevice(merged);
        merged = MergeIncompleteSameDevice(merged);
        merged.RemoveAll(i => SignalingServerIdentity.IsServerInventoryItem(i));
        ApplyDeviceChannels(merged, peerList, endpoints, paths, localMachineName);
        ApplyAddressDisplay(merged, paths);
        ApplyChannelRows(merged, peerList, paths, endpoints);
        // 台账会补进离线行：合并后再算一次，实时行与历史行同名也要能靠小字区分
        ApplyNameHints(merged);
        return merged;
    }

    /// <summary>历史页等没有完整发现上下文时，按行上已有通道/地址补拆行。</summary>
    public static void EnsureChannelRows(IEnumerable<DeviceInventoryItem>? items)
    {
        if (items is null) return;
        ApplyChannelRows(items as List<DeviceInventoryItem> ?? items.ToList(), [], PeerPathContext.Empty, null);
    }

    /// <summary>把一台设备拆成「一通道一行」：类型、地址、状态各占一格。</summary>
    internal static void ApplyChannelRows(
        List<DeviceInventoryItem> list,
        IReadOnlyList<DiscoveredPeer> peers,
        PeerPathContext paths,
        IReadOnlyList<ConnectionEndpoint>? endpoints = null)
    {
        foreach (var item in list)
        {
            var name = DisplayNameKey(item);
            var peer = item.Peer ?? peers.FirstOrDefault(p =>
                (!string.IsNullOrWhiteSpace(item.DeviceId)
                 && string.Equals(p.DeviceId, item.DeviceId, StringComparison.OrdinalIgnoreCase))
                || string.Equals(p.MachineName, name, StringComparison.OrdinalIgnoreCase));
            item.Peer ??= peer;

            var channels = item.IsLocalMachine
                ? LocalDisplayChannels(paths)
                : DeviceChannelKind.DisplayChannels(item.Kinds);
            var rows = new List<DeviceChannelRow>(channels.Length);
            foreach (var channel in channels)
            {
                var address = ResolveChannelAddress(item, peer, channel, paths, endpoints);
                var label = DeviceChannelKind.RowLabel(channel, item.IsLocalMachine, item.Kinds);
                rows.Add(new DeviceChannelRow
                {
                    Device = item,
                    Channel = channel,
                    KindLabel = label,
                    Kind = ChannelLegacyKind(channel),
                    Address = address,
                    AddressDisplay = FormatChannelAddressDisplay(item, channel, address, label),
                    StatusText = item.StatusText
                });
            }

            item.SetChannelRows(rows);
        }
    }

    private static int[] LocalDisplayChannels(PeerPathContext paths)
    {
        var (wired, wireless) = ResolveLocalDisplayIpv4s(paths);
        var list = new List<int>();
        if (!string.IsNullOrWhiteSpace(wired)) list.Add(DeviceChannelKind.WiredLocal);
        if (!string.IsNullOrWhiteSpace(wireless)) list.Add(DeviceChannelKind.WirelessLocal);
        return list.Count == 0 ? NicService.LocalChannelsOfThisMachine() : [.. list];
    }

    private static int ChannelLegacyKind(int channel) => channel switch
    {
        DeviceChannelKind.WiredLocal or DeviceChannelKind.WirelessLocal => DeviceInventoryItem.KindLocal,
        DeviceChannelKind.Remote or DeviceChannelKind.Virtual or DeviceChannelKind.Relay => DeviceInventoryItem.KindRemote,
        _ => DeviceInventoryItem.KindService
    };

    private static string ResolveChannelAddress(
        DeviceInventoryItem item,
        DiscoveredPeer? peer,
        int channel,
        PeerPathContext paths,
        IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        if (item.IsLocalMachine)
        {
            var port = TryExtractPort(item.Address) ?? 15155;
            var (wired, wireless) = ResolveLocalDisplayIpv4s(paths);
            if (channel == DeviceChannelKind.WiredLocal)
                return FormatPeerAddress(wired, port);
            if (channel == DeviceChannelKind.WirelessLocal)
                return FormatPeerAddress(wireless, port);
        }

        if (channel is DeviceChannelKind.Signaling or DeviceChannelKind.RelaySignaling)
        {
            // 服务地址只认本机到该设备的实测链路，不采用对端自报候选，也不借用虚拟网地址
            var live = LiveHostOf(paths, PeerId.For(item.DeviceId, DisplayNameKey(item)), DisplayNameKey(item));
            if (!string.IsNullOrWhiteSpace(live)
                && !IsUnusablePeerHost(live, endpoints)
                && !SignalingServerIdentity.IsServerHost(live)
                && !PeerNetworkPaths.IsPeerDirectPhysicalLanHost(live))
            {
                var livePort = peer is { TcpPort: > 0 } ? peer.TcpPort : (TryExtractPort(item.Address) ?? 15155);
                return FormatPeerAddress(live, livePort);
            }

            return "—";
        }

        var picked = PickPeerChannelHost(peer, channel, paths, DisplayNameKey(item), item.DeviceId, endpoints);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            var port = peer is { TcpPort: > 0 } ? peer.TcpPort : (TryExtractPort(item.Address) ?? 15155);
            if (channel == DeviceChannelKind.WirelessLocal && peer is { AlternateTcpPort: > 0 }
                && AddressHost(peer.AlternateIp) == picked)
                port = peer.AlternateTcpPort;
            return FormatPeerAddress(picked, port);
        }

        var fallback = string.IsNullOrWhiteSpace(item.Address) ? "—" : item.Address.Trim();
        if (IsUnusablePeerHost(fallback, endpoints))
            fallback = "—";
        var localFallbackHost = AddressHost(fallback);
        if (DeviceChannelKind.IsLocal(channel)
            && (PeerNetworkPaths.IsOverlayIp(localFallbackHost)
                || NicService.IsTailscaleCgNat(localFallbackHost)
                || SignalingServerIdentity.IsServerHost(localFallbackHost)
                || (!PeerNetworkPaths.IsPeerPhysicalLanHost(localFallbackHost)
                    && LanNeighborScanner.MediaOfResolvedNeighbor(localFallbackHost).Count == 0
                    && !IsLiveLanPeerHost(paths, DisplayNameKey(item), localFallbackHost))))
            return "—";
        if (channel == DeviceChannelKind.Virtual)
        {
            // 虚拟行只用对端自己的 overlay 地址，信令服务 IP / 物理局域网地址都不能冒充
            var overlay = peer == null ? "" : FirstOverlayHost(peer, endpoints);
            if (overlay.Length > 0)
            {
                var port = peer is { TcpPort: > 0 } ? peer.TcpPort : (TryExtractPort(item.Address) ?? 15155);
                return FormatPeerAddress(overlay, port);
            }

            if (fallback == "—"
                || IsUnusablePeerHost(fallback, endpoints)
                || (!PeerNetworkPaths.IsOverlayIp(fallback) && !NicService.IsTailscaleCgNat(fallback)))
                return "—";
        }

        if (channel is DeviceChannelKind.Signaling or DeviceChannelKind.RelaySignaling)
        {
            var overlay = peer == null ? "" : FirstOverlayHost(peer, endpoints);
            if (overlay.Length > 0)
            {
                var port = peer is { TcpPort: > 0 } ? peer.TcpPort : (TryExtractPort(item.Address) ?? 15155);
                return FormatPeerAddress(overlay, port);
            }

            var fallbackHost = AddressHost(fallback);
            if (fallbackHost.Length > 0 && PeerNetworkPaths.IsPeerDirectPhysicalLanHost(fallbackHost))
                return "—";
        }

        return fallback;
    }

    private static bool IsUnusablePeerHost(string? address, IReadOnlyList<ConnectionEndpoint>? endpoints)
        => SignalingServerIdentity.IsServerHost(address) || IsEndpointHost(address, endpoints);

    private static string FirstOverlayHost(DiscoveredPeer peer, IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        foreach (var raw in new[] { peer.Ip, peer.ObservedIp, peer.AlternateIp, peer.AlternateObservedIp })
        {
            var host = AddressHost(raw);
            if (host.Length == 0 || IsUnusablePeerHost(host, endpoints)) continue;
            if (PeerNetworkPaths.IsOverlayIp(host) || NicService.IsTailscaleCgNat(host))
                return host;
        }

        return "";
    }

    private static string PickPeerChannelHost(
        DiscoveredPeer? peer,
        int channel,
        PeerPathContext paths,
        string name,
        string? deviceId,
        IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        var candidates = new List<string>();
        void Add(string? ip)
        {
            var host = AddressHost(ip);
            if (host.Length == 0 || host == "—" || candidates.Contains(host, StringComparer.OrdinalIgnoreCase))
                return;
            if (IsUnusablePeerHost(host, endpoints))
                return;
            candidates.Add(host);
        }

        if (peer != null)
        {
            Add(peer.ObservedIp);
            Add(peer.Ip);
            Add(peer.AlternateObservedIp);
            Add(peer.AlternateIp);
        }

        if (paths.LivePeerAddresses.TryGetValue(name, out var live))
            Add(live);
        if (!string.IsNullOrWhiteSpace(deviceId)
            && paths.LivePeerAddresses.TryGetValue("dev:" + deviceId, out var liveId))
            Add(liveId);

        foreach (var host in candidates)
        {
            if (ChannelMatchesHost(peer, channel, host, paths, name, endpoints))
                return host;
        }

        return "";
    }

    private static bool ChannelMatchesHost(
        DiscoveredPeer? peer,
        int channel,
        string host,
        PeerPathContext paths,
        string name,
        IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        if (IsUnusablePeerHost(host, endpoints))
            return false;

        if (DeviceChannelKind.IsLocal(channel))
        {
            if (PeerNetworkPaths.IsOverlayIp(host) || NicService.IsTailscaleCgNat(host))
                return false;
            if (SignalingServerIdentity.IsServerHost(host))
                return false;
            var neighbor = LanNeighborScanner.MediaOfResolvedNeighbor(host);
            var liveLan = IsLiveLanPeerHost(paths, name, host);
            if (!PeerNetworkPaths.IsPeerPhysicalLanHost(host) && neighbor.Count == 0 && !liveLan)
                return false;

            var media = neighbor;
            var want = channel == DeviceChannelKind.WirelessLocal
                ? NicService.LocalMedium.Wireless
                : NicService.LocalMedium.Wired;
            if (peer is { IsMobileDevice: true })
                want = NicService.LocalMedium.Wireless;
            if (media.Contains(want)) return true;
            if (peer is { IsMobileDevice: true } && media.Count > 0) return true;
            if (peer != null)
            {
                if (channel == DeviceChannelKind.WiredLocal && peer is not { IsMobileDevice: true }
                    && peer.HasRecentWiredArrival
                    && PeerNetworkPaths.HasRecentPeerLanArrival(peer)
                    && (HostEquals(peer.ObservedIp, host) || HostEquals(peer.Ip, host)))
                    return true;
                if (channel == DeviceChannelKind.WirelessLocal
                    && (peer.HasRecentWirelessArrival
                        || (peer.IsMobileDevice && PeerNetworkPaths.HasRecentPeerLanArrival(peer)))
                    && (HostEquals(peer.ObservedIp, host) || HostEquals(peer.Ip, host)))
                    return true;
            }

            if (paths.LiveLocalAddresses.TryGetValue(name, out var liveLocal)
                && paths.LivePeerAddresses.TryGetValue(name, out var livePeer)
                && HostEquals(livePeer, host)
                && !PeerNetworkPaths.IsOverlayIp(livePeer)
                && LiveLocalChannel(liveLocal) == channel)
                return true;
            return media.Count == 0
                   && PeerNetworkPaths.HasRecentPeerLanArrival(peer)
                   && !PeerNetworkPaths.IsOverlayOnlyPeer(peer)
                   && PeerNetworkPaths.IsPeerPhysicalLanHost(host);
        }

        if (channel == DeviceChannelKind.Virtual)
            return PeerNetworkPaths.IsOverlayIp(host) || NicService.IsTailscaleCgNat(host);

        if (channel == DeviceChannelKind.Remote)
            return !PeerNetworkPaths.IsOverlayIp(host) && !NicService.IsTailscaleCgNat(host);

        if (channel is DeviceChannelKind.Signaling or DeviceChannelKind.RelaySignaling)
        {
            // 服务行不占用本地通道地址；同网 Wi-Fi 地址留给「无线本地」
            if (PeerNetworkPaths.IsPeerDirectPhysicalLanHost(host))
                return false;
            // 候选地址是对端自报网卡，不是本机与它的实测通路
            if (PeerNetworkPaths.IsOverlayIp(host) || NicService.IsTailscaleCgNat(host))
                return true;
            if (paths.LivePeerAddresses.TryGetValue(name, out var live)
                && HostEquals(live, host)
                && !SignalingServerIdentity.IsServerHost(live))
                return true;
            var peerId = (peer?.DeviceId ?? "").Trim();
            if (peerId.Length > 0
                && paths.LivePeerAddresses.TryGetValue("dev:" + peerId, out var liveId)
                && HostEquals(liveId, host)
                && !SignalingServerIdentity.IsServerHost(liveId))
                return true;
            return false;
        }

        return true;
    }

    private static bool HostEquals(string? a, string? b)
        => string.Equals(AddressHost(a), AddressHost(b), StringComparison.OrdinalIgnoreCase)
           && AddressHost(a).Length > 0;

    private static string FormatChannelAddressDisplay(
        DeviceInventoryItem item,
        int channel,
        string address,
        string rowLabel)
    {
        _ = item;
        _ = channel;
        _ = rowLabel;
        return string.IsNullOrWhiteSpace(address) || address == "—" ? "—" : address.Trim();
    }

    /// <summary>
    /// 地址列只展示 host:port。有线 / 无线属于类型列，不写进地址。
    /// <see cref="DeviceInventoryItem.Address"/> 仍保持规范 ip:port。
    /// </summary>
    private static void ApplyAddressDisplay(List<DeviceInventoryItem> list, PeerPathContext paths)
    {
        foreach (var item in list)
        {
            item.AddressDisplay = item.IsLocalMachine
                ? FormatLocalMachineAddressDisplay(item.Address, paths)
                : FormatPeerAddressDisplay(item);
        }
    }

    /// <summary>
    /// 组装本机展示地址。两口都在时分行给出有线与无线地址，不加介质前缀。
    /// </summary>
    internal static string FormatLocalMachineAddressDisplay(
        string? canonicalAddress,
        PeerPathContext? paths = null)
    {
        var port = TryExtractPort(canonicalAddress) ?? 15155;
        var (wired, wireless) = ResolveLocalDisplayIpv4s(paths ?? PeerPathContext.Empty);
        var wiredAddr = FormatPeerAddress(wired, port);
        var wirelessAddr = FormatPeerAddress(wireless, port);
        var hasWired = wiredAddr != "—";
        var hasWireless = wirelessAddr != "—";
        if (hasWired && hasWireless)
            return wiredAddr + "\n" + wirelessAddr;

        if (hasWired) return wiredAddr;
        if (hasWireless) return wirelessAddr;
        return string.IsNullOrWhiteSpace(canonicalAddress) ? "—" : canonicalAddress.Trim();
    }

    /// <summary>对端地址列只留规范 host:port，有线 / 无线不写进地址。</summary>
    internal static string FormatPeerAddressDisplay(DeviceInventoryItem item)
    {
        var address = string.IsNullOrWhiteSpace(item.Address) ? "—" : item.Address.Trim();
        return address;
    }

    /// <summary>按本机真实发现证据填写通道数组，并同步兼容 Kind。</summary>
    private static void ApplyDeviceChannels(
        List<DeviceInventoryItem> list,
        IReadOnlyList<DiscoveredPeer> peers,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        PeerPathContext paths,
        string localMachineName)
    {
        foreach (var item in list)
        {
            if (item.IsLocalMachine
                || string.Equals(DisplayNameKey(item), localMachineName, StringComparison.OrdinalIgnoreCase))
            {
                item.Kinds = LocalDisplayChannels(paths);
                continue;
            }

            var name = DisplayNameKey(item);
            var peer = ResolveChannelPeer(peers, item, name);
            item.Peer ??= peer;

            item.Kinds = CollectDeviceChannels(name, peer, item, endpoints, paths, peers);
        }
    }

    private static DiscoveredPeer? ResolveChannelPeer(
        IReadOnlyList<DiscoveredPeer> peers,
        DeviceInventoryItem item,
        string name)
    {
        var id = (item.DeviceId ?? "").Trim();
        DiscoveredPeer? byId = null;
        DiscoveredPeer? mobile = null;
        DiscoveredPeer? named = null;
        foreach (var peer in peers)
        {
            if (!string.Equals(peer.MachineName, name, StringComparison.OrdinalIgnoreCase)
                && (id.Length == 0
                    || !string.Equals(peer.DeviceId, id, StringComparison.OrdinalIgnoreCase)))
                continue;

            if (id.Length > 0
                && string.Equals(peer.DeviceId, id, StringComparison.OrdinalIgnoreCase))
                byId ??= peer;
            if (peer.IsMobileDevice)
                mobile ??= peer;
            if (string.Equals(peer.MachineName, name, StringComparison.OrdinalIgnoreCase))
                named ??= peer;
        }

        // 同名副条目可能还没握手类别；优先用已经认出手机的那条，避免以太网收包被标成有线本地。
        if (byId is { IsMobileDevice: true }) return byId;
        if (mobile != null && (id.Length == 0 || string.IsNullOrWhiteSpace(mobile.DeviceId)
                               || string.Equals(mobile.DeviceId, id, StringComparison.OrdinalIgnoreCase)))
            return mobile;
        return byId ?? named;
    }

    private static bool PeerGroupIsMobile(
        IReadOnlyList<DiscoveredPeer>? peers,
        DeviceInventoryItem item,
        string name,
        DiscoveredPeer? peer)
    {
        if (peer is { IsMobileDevice: true }) return true;
        if (peers == null) return false;
        var id = (item.DeviceId ?? "").Trim();
        foreach (var other in peers)
        {
            if (!other.IsMobileDevice) continue;
            if (id.Length > 0
                && string.Equals(other.DeviceId, id, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.Equals(other.MachineName, name, StringComparison.OrdinalIgnoreCase))
                continue;
            var otherId = (other.DeviceId ?? "").Trim();
            if (id.Length == 0 || otherId.Length == 0
                || string.Equals(otherId, id, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static int[] CollectDeviceChannels(
        string name,
        DiscoveredPeer? peer,
        DeviceInventoryItem item,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        PeerPathContext paths,
        IReadOnlyList<DiscoveredPeer>? peers = null)
    {
        var set = new SortedSet<int>();
        var mobile = PeerGroupIsMobile(peers, item, name, peer);

        var overlayOnly = (PeerNetworkPaths.IsOverlayOnlyPeer(peer)
                           || PeerNetworkPaths.MobileOverlayDefersPhysicalLan(peer))
                          && !paths.PhysicalLanPeers.Contains(name);
        var physical = paths.PhysicalLanPeers.Contains(name)
                       || (!overlayOnly
                           && (PeerNetworkPaths.HasPhysicalLanEvidence(peer, paths.LocallyHeardEpochs)
                               || PeerNetworkPaths.HasRecentPeerLanArrival(peer)
                               || PeerNetworkPaths.IsPeerDirectPhysicalLanHost(peer?.ObservedIp)
                               || PeerNetworkPaths.IsPeerDirectPhysicalLanHost(peer?.Ip)));
        if (physical)
        {
            paths.LivePeerAddresses.TryGetValue(name, out var livePeer);
            if (string.IsNullOrWhiteSpace(livePeer)
                && !string.IsNullOrWhiteSpace(item.DeviceId))
                paths.LivePeerAddresses.TryGetValue("dev:" + item.DeviceId, out livePeer);

            paths.LiveLocalAddresses.TryGetValue(name, out var liveLocal);
            if (string.IsNullOrWhiteSpace(liveLocal)
                && !string.IsNullOrWhiteSpace(item.DeviceId))
                paths.LiveLocalAddresses.TryGetValue("dev:" + item.DeviceId, out liveLocal);
            if (string.IsNullOrWhiteSpace(liveLocal)
                && paths.PhysicalLanPeers.Count == 1
                && paths.PhysicalLanPeers.Contains(name))
                liveLocal = paths.LiveLocalAddress;

            foreach (var channel in PeerNetworkPaths.CollectLocalChannels(peer, livePeer, liveLocal))
                set.Add(channel);

            if (peer?.Channels != null)
            {
                foreach (var channel in peer.Channels)
                {
                    if (DeviceChannelKind.IsLocal(channel))
                        set.Add(channel);
                }
            }
        }

        if (paths.RelayDirectPeers.Contains(name)
            || peer is { Origin: DiscoveryOrigin.RelayNode }
            || peer is { AlternateOrigin: DiscoveryOrigin.RelayNode }
            || DeviceChannelKind.Contains(peer?.Channels, DeviceChannelKind.Relay))
            set.Add(DeviceChannelKind.Relay);

        // 虚拟只来自虚拟局域网本身：overlay 地址或虚拟口发现。服务、远程、跨网连接都不能记成虚拟。
        var overlay = paths.VirtualOverlayPeers.Contains(name)
                      || PeerNetworkPaths.HasVirtualOverlayEvidence(peer)
                      || PeerNetworkPaths.IsOverlayIp(peer?.Ip)
                      || PeerNetworkPaths.IsOverlayIp(peer?.ObservedIp)
                      || PeerNetworkPaths.IsOverlayIp(peer?.AlternateIp)
                      || PeerNetworkPaths.IsOverlayIp(peer?.AlternateObservedIp);
        if (overlay)
            set.Add(DeviceChannelKind.Virtual);

        var remoteConfigured = peer != null && MatchesRemoteEndpoint(name, peer, endpoints)
                               || MatchesRemoteEndpointName(name, endpoints);
        var listedDirect = false;
        var listedViaNode = false;
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if (!RelayEndpointListsDevice(ep, name, item.DeviceId)) continue;
            if (ep.RegisteredViaRelayNode) listedViaNode = true;
            else listedDirect = true;
        }

        // 远程只来自远程配置。服务设备即使握手来源被标成 Remote，也不能改记成远程。
        if (remoteConfigured && !overlay)
            set.Add(DeviceChannelKind.Remote);
        else if (!overlay
                 && !listedDirect
                 && !listedViaNode
                 && (peer is { Origin: DiscoveryOrigin.Remote }
                     || peer is { AlternateOrigin: DiscoveryOrigin.Remote }))
            set.Add(DeviceChannelKind.Remote);

        // 服务只来自当前房间名单。KnownDevices 与发现来源会在对端取消注册后残留，不能再记成服务通道。
        if (listedDirect)
            set.Add(listedViaNode && !listedDirect
                ? DeviceChannelKind.RelaySignaling
                : DeviceChannelKind.Signaling);

        if (listedViaNode)
            set.Add(DeviceChannelKind.RelaySignaling);

        // 同网电脑若只在局域网出现，服务发现不另起一行。
        // 手机或已经走虚拟局域网的设备，本地 / 虚拟 / 服务按实际发现并存。
        var keepRemoteChannels = set.Contains(DeviceChannelKind.Virtual) || mobile;
        if (set.Any(DeviceChannelKind.IsLocal) && !keepRemoteChannels)
        {
            set.Remove(DeviceChannelKind.Signaling);
            set.Remove(DeviceChannelKind.RelaySignaling);
        }

        // 手机/平板没有有线口：即便收包落在本机以太网，也只记无线本地
        if (mobile && set.Remove(DeviceChannelKind.WiredLocal))
            set.Add(DeviceChannelKind.WirelessLocal);

        if (set.Count == 0)
            set.Add(item.IsHistorical
                ? DeviceChannelKind.FromLegacyKind(item.Kind)[0]
                : DeviceChannelKind.Other);

        return [.. set];
    }

    /// <summary>
    /// 同一台设备因发现键不一致被拆成多行时，只保留通路更好的那一行。
    /// 判定：设备 Id 相同、MAC 相交、或同名且地址主机相同。本地优先于远程，远程优先于服务。
    /// </summary>
    private static List<DeviceInventoryItem> CollapseSameDevice(List<DeviceInventoryItem> list)
    {
        if (list.Count <= 1) return list;

        var kept = new List<DeviceInventoryItem>(list.Count);
        foreach (var item in list)
        {
            var hit = -1;
            for (var i = 0; i < kept.Count; i++)
            {
                if (IsSameDevice(kept[i], item))
                {
                    hit = i;
                    break;
                }
            }

            if (hit < 0)
            {
                kept.Add(item);
                continue;
            }

            if (PreferDeviceRow(item, kept[hit]))
            {
                item.Kinds = DeviceChannelKind.Union(item.Kinds, kept[hit].Kinds);
                kept[hit] = item;
            }
            else
            {
                kept[hit].Kinds = DeviceChannelKind.Union(kept[hit].Kinds, item.Kinds);
            }
        }

        return kept;
    }

    /// <summary>
    /// 同名且最多只有一个设备 Id 时，把缺 Id 的候选地址行并回去。
    /// 两个不同设备 Id 的同名机器不能靠这条规则合并。
    /// </summary>
    private static List<DeviceInventoryItem> MergeIncompleteSameDevice(List<DeviceInventoryItem> list)
    {
        if (list.Count <= 1) return list;

        var kept = new List<DeviceInventoryItem>(list.Count);
        foreach (var item in list)
        {
            var hit = -1;
            for (var i = 0; i < kept.Count; i++)
            {
                if (!IsIncompleteSameDevice(kept[i], item, list))
                    continue;
                hit = i;
                break;
            }

            if (hit < 0)
            {
                kept.Add(item);
                continue;
            }

            if (PreferDeviceRow(item, kept[hit]))
            {
                item.Kinds = DeviceChannelKind.Union(item.Kinds, kept[hit].Kinds);
                if (string.IsNullOrWhiteSpace(item.DeviceId))
                    item.DeviceId = kept[hit].DeviceId;
                kept[hit] = item;
            }
            else
            {
                kept[hit].Kinds = DeviceChannelKind.Union(kept[hit].Kinds, item.Kinds);
                if (string.IsNullOrWhiteSpace(kept[hit].DeviceId))
                    kept[hit].DeviceId = item.DeviceId;
            }
        }

        return kept;
    }

    private static bool IsIncompleteSameDevice(
        DeviceInventoryItem a,
        DeviceInventoryItem b,
        IReadOnlyList<DeviceInventoryItem> scope)
    {
        if (a.IsLocalMachine || b.IsLocalMachine) return false;
        if (a.IsHistorical != b.IsHistorical) return false;

        var nameA = DisplayNameKey(a);
        var nameB = DisplayNameKey(b);
        if (nameA.Length == 0 || !string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase))
            return false;

        var idA = (a.DeviceId ?? "").Trim();
        var idB = (b.DeviceId ?? "").Trim();
        if (idA.Length > 0 && idB.Length > 0)
            return false;
        if (idA.Length == 0 && idB.Length == 0)
            return false;
        if (!MacsCompatible(a.Macs, b.Macs))
            return false;

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in scope)
        {
            if (row.IsHistorical != a.IsHistorical) continue;
            if (!string.Equals(DisplayNameKey(row), nameA, StringComparison.OrdinalIgnoreCase))
                continue;
            var id = (row.DeviceId ?? "").Trim();
            if (id.Length > 0) ids.Add(id);
        }

        return ids.Count <= 1;
    }

    private static bool MacsCompatible(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        if (a is not { Count: > 0 } || b is not { Count: > 0 }) return true;
        return a.Intersect(b, StringComparer.OrdinalIgnoreCase).Any();
    }

    private static bool IsSameDevice(DeviceInventoryItem a, DeviceInventoryItem b)
    {
        if (a.IsLocalMachine || b.IsLocalMachine)
            return a.IsLocalMachine && b.IsLocalMachine;

        // 历史行留给「历史设备」，不和当前发现行并掉
        if (a.IsHistorical != b.IsHistorical)
            return false;
        // 历史页仍按设备 Id 区分同名机器；设备管理的实时行才按同名同地址收成一台
        if (a.IsHistorical && b.IsHistorical)
        {
            var hidA = (a.DeviceId ?? "").Trim();
            var hidB = (b.DeviceId ?? "").Trim();
            if (hidA.Length > 0 && hidB.Length > 0)
                return string.Equals(hidA, hidB, StringComparison.OrdinalIgnoreCase);
            return MacsOverlap(a.Macs, b.Macs);
        }

        var idA = (a.DeviceId ?? "").Trim();
        var idB = (b.DeviceId ?? "").Trim();
        if (idA.Length > 0 && idB.Length > 0
            && string.Equals(idA, idB, StringComparison.OrdinalIgnoreCase))
            return true;

        if (MacsOverlap(a.Macs, b.Macs))
            return true;

        var nameA = DisplayNameKey(a);
        var nameB = DisplayNameKey(b);
        if (nameA.Length == 0 || !string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase))
            return false;

        var hostA = AddressHost(a.Address);
        var hostB = AddressHost(b.Address);
        // 同名且当前地址相同：就是设备管理里看到的重复行，合成一台。
        if (hostA.Length > 0 && hostB.Length > 0)
            return string.Equals(hostA, hostB, StringComparison.OrdinalIgnoreCase);

        // 同名且至少一边还没有设备 Id：按同一台当前设备合并
        return idA.Length == 0 || idB.Length == 0;
    }

    private static bool PreferDeviceRow(DeviceInventoryItem candidate, DeviceInventoryItem current)
    {
        var kindCmp = KindRank(candidate.Kind).CompareTo(KindRank(current.Kind));
        if (kindCmp != 0) return kindCmp < 0;
        if (candidate.IsOnline != current.IsOnline) return candidate.IsOnline;
        var candHost = AddressHost(candidate.Address).Length > 0;
        var curHost = AddressHost(current.Address).Length > 0;
        if (candHost != curHost) return candHost;
        return (candidate.DeviceId ?? "").Length > (current.DeviceId ?? "").Length;
    }

    private static int KindRank(int kind)
        => kind switch
        {
            DeviceInventoryItem.KindLocal => 0,
            DeviceInventoryItem.KindRemote => 1,
            DeviceInventoryItem.KindService => 2,
            _ => 3
        };

    private static string DisplayNameKey(DeviceInventoryItem item)
    {
        var name = (item.Name ?? "").Trim();
        const string localSuffix = "（本机）";
        if (name.EndsWith(localSuffix, StringComparison.Ordinal))
            name = name[..^localSuffix.Length];
        return name;
    }

    private static bool MacsOverlap(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        if (a is not { Count: > 0 } || b is not { Count: > 0 }) return false;
        return a.Intersect(b, StringComparer.OrdinalIgnoreCase).Any();
    }

    /// <summary>
    /// 同名多台时在名称下方标注 IP：显示名保持原样，只靠小字区分是哪一台。
    /// 只有同名组大于 1 才填，单台保持干净。
    /// </summary>
    private static void ApplyNameHints(List<DeviceInventoryItem> list)
    {
        // 设备管理只展示实时行。历史台账里的同名影子不能让唯一在线设备名称下冒出 IP。
        var liveCounts = CountDisplayNames(list, historical: false);
        var historyCounts = CountDisplayNames(list, historical: true);

        foreach (var item in list)
        {
            var name = (item.Name ?? "").Trim();
            var counts = item.IsHistorical ? historyCounts : liveCounts;
            if (item.IsSlotOnly || name.Length == 0 || !counts.TryGetValue(name, out var count) || count <= 1)
            {
                item.NameHint = "";
                continue;
            }

            // 有地址就标地址；没有地址（经中继、与本机尚无直连）时退回设备 Id / MAC 前缀，
            // 否则同名两台只靠名称完全无法区分。
            var hint = AddressHost(item.Address);
            if (hint.Length == 0)
            {
                var id = (item.DeviceId ?? "").Trim();
                if (id.Length >= 8)
                    hint = "#" + id[..8];
                else if (item.Macs is { Count: > 0 } && !string.IsNullOrWhiteSpace(item.Macs[0]))
                    hint = item.Macs[0].Trim().ToUpperInvariant();
            }

            item.NameHint = hint;
        }
    }

    private static Dictionary<string, int> CountDisplayNames(List<DeviceInventoryItem> list, bool historical)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in list)
        {
            if (item.IsSlotOnly || item.IsHistorical != historical) continue;
            var name = (item.Name ?? "").Trim();
            if (name.Length == 0) continue;
            counts[name] = counts.TryGetValue(name, out var count) ? count + 1 : 1;
        }

        return counts;
    }

    private static string FormatProjectStatus(
        bool isProjecting,
        bool isBound,
        RemoteBinding? bound,
        IReadOnlyList<MachineSlot> slots)
    {
        if (isProjecting)
            return " · 投影中";
        if (isBound && bound != null)
        {
            var pos = slots.FirstOrDefault(s =>
                string.Equals(s.Name, bound.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))?.PositionLabel;
            return string.IsNullOrEmpty(pos)
                ? $" · 已投影到：{bound.BoundLocalDeviceId}"
                : $" · 已投影到：{pos}";
        }

        return " · 未投影";
    }

    private readonly record struct PeerPath(
        string Ip,
        string ObservedIp,
        int TcpPort,
        int Origin,
        DiscoveredPeer PeerView);

    private static DeviceInventoryItem BuildNonLocalFromPath(
        string name,
        PeerPath path,
        int kind,
        string sourceHint,
        IReadOnlyList<MachineSlot> slots,
        IReadOnlyList<RemoteBinding>? bindings,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        HashSet<string> projectingPeerNames,
        string? addressOverride = null,
        string? deviceId = null,
        int addressSource = DeviceAddressSource.Unknown)
    {
        var address = !string.IsNullOrWhiteSpace(addressOverride)
            ? addressOverride!
            : FormatPeerAddress(path.Ip, path.TcpPort);
        var epId = FindEndpointId(name, kind, endpoints, path.PeerView);
        var bound = (bindings ?? Array.Empty<RemoteBinding>()).FirstOrDefault(b =>
            string.Equals(b.RemoteName, name, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(epId)
                || string.IsNullOrWhiteSpace(b.EndpointId)
                || string.Equals(b.EndpointId, epId, StringComparison.OrdinalIgnoreCase)));
        var isBound = bound != null && !string.IsNullOrWhiteSpace(bound.BoundLocalDeviceId);
        var isProjecting = projectingPeerNames.Contains(name);

        var status = "在线";
        status += $" · {sourceHint}";
        status += FormatProjectStatus(isProjecting, isBound, bound, slots);

        var macs = TryFindRelayDevice(name, endpoints, out var relayDevice) && relayDevice != null
            ? Wol.WolSender.NormalizeMacs(relayDevice.Macs)
            : [];
        // 局域网宣告里的 MAC 同样可唤醒；服务快照没带 MAC 时不能把历史行判成不可唤醒
        if (macs.Count == 0)
            macs = Wol.WolSender.NormalizeMacs(path.PeerView.Macs);

        return new DeviceInventoryItem
        {
            Id = PeerItemId(
                name,
                deviceId,
                path.PeerView.Macs is { Count: > 0 } pms ? pms[0] : null,
                kind == DeviceInventoryItem.KindService ? "svc-peer:" : "remote-peer:",
                address),
            Name = name,
            DeviceId = (deviceId ?? "").Trim().ToLowerInvariant(),
            Kind = kind,
            Address = address,
            AddressSource = addressSource,
            StatusText = status,
            IsOnline = true,
            Macs = macs,
            IsBound = isBound,
            IsProjecting = isProjecting,
            BoundLocalDeviceId = bound?.BoundLocalDeviceId ?? "",
            BoundPositionLabel = isBound
                ? (slots.FirstOrDefault(s =>
                    string.Equals(s.Name, bound!.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))?.PositionLabel ?? "")
                : "",
            EndpointId = epId,
            Peer = path.PeerView
        };
    }

    /// <summary>
    /// 用实测 IP 替换展示地址的主机部分、保留原端口。
    /// 实测来自握手后的 TCP socket，比「对端自报地址 / 中继快照 / 宣告网卡」可信。
    /// </summary>
    private static string WithLiveHost(string? liveHost, string? previous)
    {
        var host = (liveHost ?? "").Trim();
        var prev = (previous ?? "").Trim();
        if (host.Length == 0 || IsUnusableDisplayHost(host) || string.Equals(prev, host, StringComparison.OrdinalIgnoreCase))
            return prev;

        var colon = prev.LastIndexOf(':');
        if (colon > 0 && prev.IndexOf(':') == colon
            && int.TryParse(prev[(colon + 1)..], out var port) && port > 0)
            return host + prev[colon..];

        return host;
    }

    /// <summary>链路实测地址：先按 PeerId 键取（同名多台各一条），再退回名字键（旧端只写名字键）。</summary>
    private static string LiveHostOf(PeerPathContext paths, string peerIdKey, string name)
    {
        var ip = paths.LivePeerAddresses.GetValueOrDefault(peerIdKey);
        return string.IsNullOrWhiteSpace(ip) ? paths.LivePeerAddresses.GetValueOrDefault(name) ?? "" : ip;
    }

    /// <summary>链路实测设备 Id：同样先按 PeerId 键、再退回名字键。</summary>
    private static string LiveDeviceIdOf(PeerPathContext paths, string peerIdKey, string name)
    {
        var id = (paths.LivePeerDeviceIds.GetValueOrDefault(peerIdKey) ?? "").Trim();
        return id.Length > 0 ? id : (paths.LivePeerDeviceIds.GetValueOrDefault(name) ?? "").Trim();
    }

    /// <summary>
    /// 一台「本地」对端的稳定设备 Id：链路实测 → 发现包宣告 → 布局槽位绑定。
    /// 三条都没有（旧端）才返回空串，此时行键才退化到「名字+IP」。
    /// </summary>
    private static string ResolvePeerDeviceId(
        bool isLocal,
        DiscoveredPeer? peer,
        MachineSlot? slot,
        string name,
        PeerPathContext paths)
    {
        if (isLocal) return "";
        var id = LiveDeviceIdOf(paths, PeerId.For(peer?.DeviceId, name), name);
        if (id.Length == 0) id = (peer?.DeviceId ?? "").Trim().ToLowerInvariant();
        if (id.Length == 0) id = PeerId.DeviceIdOf(slot?.DeviceId);
        return id;
    }

    /// <summary>服务名单里该名字只有一台时，把设备 Id 补到本地/发现行，避免台账再拆出无 Id 影子。</summary>
    private static string UniqueServiceDeviceId(string name, IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        string found = "";
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            foreach (var device in (ep.DiscoveredDevices ?? []).Concat(ep.KnownDevices ?? []))
            {
                if (!string.Equals((device.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                    continue;
                var id = (device.Id ?? "").Trim().ToLowerInvariant();
                if (id.Length == 0) continue;
                if (found.Length > 0 && !string.Equals(found, id, StringComparison.OrdinalIgnoreCase))
                    return "";
                found = id;
            }
        }

        return found;
    }

    /// <summary>
    /// 地址主机是否就是信令服务端点本身。代注册场景里服务端点地址会被当成「设备 IP」漏进设备行，
    /// 端点地址不是任何设备的地址，必须弃用；只认中继端点，避免误伤把远程配置填成局域网 IP 的用法。
    /// </summary>
    private static bool IsEndpointHost(string? addressOrHost, IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        var host = AddressHost(addressOrHost);
        if (host.Length == 0) return false;
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            var epHost = AddressHost(ep.Address);
            if (epHost.Length > 0 && string.Equals(epHost, host, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string FormatPeerAddress(string? ip, int tcpPort)
    {
        if (string.IsNullOrWhiteSpace(ip) || IsUnusableDisplayHost(ip)) return "—";
        return tcpPort > 0 ? $"{ip}:{tcpPort}" : ip;
    }

    /// <summary>该 IPv4 是否就是本机某个网卡上的地址。</summary>
    private static bool IsOwnNicAddress(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        try
        {
            return NicService.FindByIpv4(ip.Trim()) is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 本机展示用有线/无线 IPv4。优先发现收包口，其次 TCP 本地端点，最后才枚举物理口。
    /// </summary>
    internal static (string Wired, string Wireless) ResolveLocalDisplayIpv4s(PeerPathContext? paths)
    {
        paths ??= PeerPathContext.Empty;
        var (enumWired, enumWireless) = NicService.LocalMediumIpv4s();
        var wired = AcceptLocalDisplayIp(paths.HeardLocalWired);
        var wireless = AcceptLocalDisplayIp(paths.HeardLocalWireless);

        ConsiderLiveLocal(paths.LiveLocalAddress, paths, enumWired, enumWireless, ref wired, ref wireless);
        if (paths.LiveLocalAddresses != null)
        {
            foreach (var ip in paths.LiveLocalAddresses.Values)
                ConsiderLiveLocal(ip, paths, enumWired, enumWireless, ref wired, ref wireless);
        }

        if (wired.Length == 0) wired = enumWired;
        if (wireless.Length == 0) wireless = enumWireless;
        return (wired, wireless);
    }

    private static void ConsiderLiveLocal(
        string? ip,
        PeerPathContext paths,
        string enumWired,
        string enumWireless,
        ref string wired,
        ref string wireless)
    {
        ip = AcceptLiveLocalDisplayIp(ip, paths);
        if (ip.Length == 0) return;

        var medium = NicService.MediumOfLocalIp(ip);
        if (medium == NicService.LocalMedium.None)
        {
            if (string.Equals(ip, enumWired, StringComparison.OrdinalIgnoreCase))
                medium = NicService.LocalMedium.Wired;
            else if (string.Equals(ip, enumWireless, StringComparison.OrdinalIgnoreCase))
                medium = NicService.LocalMedium.Wireless;
            else if (NicService.IsLanPathLocalIpv4(ip))
                medium = NicService.MediumOfPathNic(
                    NicService.FindByIpv4(ip) ?? new NicInfo { IPv4 = ip });
        }

        if (medium == NicService.LocalMedium.Wired && wired.Length == 0)
            wired = ip;
        else if (medium == NicService.LocalMedium.Wireless && wireless.Length == 0)
            wireless = ip;
    }

    private static string AcceptLocalDisplayIp(string? ip)
    {
        ip = NicService.NormalizeIpv4(ip);
        if (ip.Length == 0 || ip == "0.0.0.0") return "";
        if (NicService.LocalMediumAddressesForTests is not null)
            return ip;
        if (NicService.IsPhysicalLocalIpv4(ip) || NicService.MediumOfLocalIp(ip) != NicService.LocalMedium.None)
            return ip;
        return "";
    }

    /// <summary>TCP 实测本机地址：物理口直接用；枚举漏判时仍展示实际连上的单播地址。</summary>
    private static string AcceptLiveLocalDisplayIp(string? ip, PeerPathContext paths)
    {
        var accepted = AcceptLocalDisplayIp(ip);
        if (accepted.Length > 0) return accepted;

        ip = NicService.NormalizeIpv4(ip);
        if (ip.Length == 0 || ip == "0.0.0.0" || ip.StartsWith("127.", StringComparison.Ordinal))
            return "";
        if (NicService.IsOverlayLocalIpv4(ip) || PeerNetworkPaths.IsOverlayIp(ip) || NicService.IsTailscaleCgNat(ip))
            return "";
        if (NicService.LocalMediumAddressesForTests is not null)
            return ip;

        var sameLiveSubnet = false;
        foreach (var peerIp in paths.LivePeerAddresses.Values)
        {
            if (NicService.IsOnLocalNicSubnet(ip, peerIp))
            {
                sameLiveSubnet = true;
                break;
            }
        }

        if (NicService.IsLanPathLocalIpv4(ip))
        {
            var nic = NicService.FindByIpv4(ip);
            if (nic != null && NicService.IsLanIdentityNic(nic))
                return ip;
            // 名字像虚拟、但 TCP 对端就在该口网段：仍是实际通路
            return sameLiveSubnet ? ip : "";
        }

        if (!IPAddress.TryParse(ip, out var addr) || addr.AddressFamily != AddressFamily.InterNetwork)
            return "";
        var bytes = addr.GetAddressBytes();
        if (bytes[0] == 0 || bytes[0] >= 224 || (bytes[0] == 169 && bytes[1] == 254))
            return "";

        // 枚举完全看不到这块口时，仍展示 socket 本地端点，避免本机行变成「—」
        return ip;
    }

    private static int LiveLocalChannel(string? liveLocal)
    {
        var medium = NicService.MediumOfLocalIp(liveLocal);
        if (medium == NicService.LocalMedium.None)
        {
            var nic = NicService.FindByIpv4(liveLocal);
            if (nic != null)
                medium = NicService.MediumOfPathNic(nic);
        }

        return NicService.ToLocalChannel(medium);
    }

    private static bool IsLiveLanPeerHost(PeerPathContext paths, string name, string host)
    {
        if (!paths.LivePeerAddresses.TryGetValue(name, out var liveHost) || !HostEquals(liveHost, host))
            return false;
        if (PeerNetworkPaths.IsPeerPhysicalLanHost(liveHost)
            || LanNeighborScanner.MediaOfResolvedNeighbor(liveHost).Count > 0)
            return true;

        var liveLocal = "";
        if (paths.LiveLocalAddresses != null)
            paths.LiveLocalAddresses.TryGetValue(name, out liveLocal);
        if (string.IsNullOrWhiteSpace(liveLocal))
            liveLocal = paths.LiveLocalAddress;
        liveLocal = NicService.NormalizeIpv4(liveLocal);
        liveHost = NicService.NormalizeIpv4(liveHost);
        if (liveLocal.Length == 0 || liveHost.Length == 0)
            return false;
        if (PeerNetworkPaths.IsOverlayIp(liveHost) || NicService.IsOverlayLocalIpv4(liveLocal))
            return false;
        return NicService.IsOnLocalNicSubnet(liveLocal, liveHost)
               || (NicService.IsLanPathLocalIpv4(liveLocal)
                   && NicService.IsOnLocalPhysicalSubnet(liveHost));
    }

    /// <summary>没有链路实测时，用本机可用网卡地址作兜底展示。</summary>
    private static string? PickFallbackLocalIp()
    {
        try
        {
            var nic = NicService.PickBestUsableNic()
                      ?? NicService.ListAnnounceIpv4Nics(includeOverlay: false).FirstOrDefault();
            var ip = (nic?.IPv4 ?? "").Trim();
            return ip.Length > 0 && !IsUnusableDisplayHost(ip) ? ip : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>优先设备自报候选；绝不使用 RemoteAddress（Docker NAT 下常为 172.17.0.1）。</summary>
    private static string FormatRelayDeviceAddress(
        RelayDiscoveredDevice d,
        IReadOnlyList<ConnectionEndpoint>? endpoints = null)
    {
        var list = ListRelayDisplayAddresses(d, endpoints);
        return list.Count > 0 ? list[0] : "—";
    }

    /// <summary>按可用性排序的展示地址（仅 IPv4 候选）。</summary>
    private static List<string> ListRelayDisplayAddresses(
        RelayDiscoveredDevice d,
        IReadOnlyList<ConnectionEndpoint>? endpoints = null)
    {
        var fallbackPort = d.TcpPort is > 0 ? d.TcpPort.Value : 15155;
        var ranked = new List<(int Rank, string Address, string Host)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in d.CandidateAddresses ?? [])
        {
            var host = ExtractHost(raw);
            if (string.IsNullOrWhiteSpace(host) || IsUnusableDisplayHost(host))
                continue;
            // 服务端点自己的地址不是设备地址（代注册场景常被混进候选）
            if (IsEndpointHost(host, endpoints))
                continue;
            if (!seen.Add(host)) continue;
            var port = TryExtractPort(raw) is int p and > 0 ? p : fallbackPort;
            var addr = FormatPeerAddress(host, port);
            if (addr == "—") continue;
            ranked.Add((RankDisplayHost(host), addr, host));
        }

        return ranked
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Host, StringComparer.Ordinal)
            .Select(x => x.Address)
            .ToList();
    }

    private static bool TryFindRelayDevice(
        string name,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        out RelayDiscoveredDevice? device)
    {
        device = null;
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            var hit = ep.DiscoveredDevices?.FirstOrDefault(d =>
                string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
            hit ??= ep.KnownDevices?.FirstOrDefault(d =>
                string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
            if (hit == null) continue;
            device = hit;
            return true;
        }

        return false;
    }

    private static int RankDisplayHost(string host)
    {
        // 与本机任一网卡同网段优先（含蒲公英等虚拟口，便于展示当前组网 IP）
        if (NicService.IsOnLocalPhysicalSubnet(host) || IsOnAnyLocalIpv4Subnet(host))
            return 0;
        if (IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 10) return 2;
            if (b[0] == 192 && b[1] == 168) return 2;
            // 172.16/12 但排除 Docker 172.17（蒲公英等常在 172.16.x）
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31 && b[1] != 17) return 1;
            if (NicService.IsTailscaleCgNat(host)) return 1;
        }

        return 3;
    }

    private static bool IsOnAnyLocalIpv4Subnet(string? peerIp)
    {
        if (string.IsNullOrWhiteSpace(peerIp)
            || !IPAddress.TryParse(peerIp, out var peer)
            || peer.AddressFamily != AddressFamily.InterNetwork)
            return false;
        try
        {
            // 走 NicService 短缓存，避免每个候选地址都 GetAllNetworkInterfaces
            foreach (var nic in NicService.ListAnnounceIpv4Nics(includeOverlay: true))
            {
                if (string.IsNullOrWhiteSpace(nic.IPv4) || nic.IPv4 == "0.0.0.0")
                    continue;
                if (IsUnusableDisplayHost(nic.IPv4))
                    continue;
                if (SameIpv4Subnet(nic.IPv4, nic.SubnetMask, peerIp))
                    return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private static bool SameIpv4Subnet(string localIp, string mask, string peerIp)
    {
        if (!IPAddress.TryParse(localIp, out var a)
            || !IPAddress.TryParse(mask, out var m)
            || !IPAddress.TryParse(peerIp, out var b))
            return false;
        var ab = a.GetAddressBytes();
        var mb = m.GetAddressBytes();
        var bb = b.GetAddressBytes();
        if (ab.Length != 4 || mb.Length != 4 || bb.Length != 4) return false;
        for (var i = 0; i < 4; i++)
        {
            if ((ab[i] & mb[i]) != (bb[i] & mb[i]))
                return false;
        }

        return true;
    }

    /// <summary>环回 / APIPA / Docker bridge 172.17.0.0/16 等不可作设备管理地址。</summary>
    private static bool IsUnusableDisplayHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return true;
        if (!IPAddress.TryParse(host.Trim(), out var ip)) return true;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return true;
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b[0] == 0 || b[0] >= 224) return true;
        if (b[0] == 169 && b[1] == 254) return true;
        if (b[0] == 172 && b[1] == 17) return true;
        return false;
    }

    /// <summary>
    /// 对端不在本机物理/无线网段（含 Tailscale CGNAT、蒲公英等虚拟组网）→ 远程，而非本地。
    /// </summary>
    private static bool IsCrossNetworkPeer(DiscoveredPeer peer)
    {
        if (NicService.IsTailscaleCgNat(peer.Ip) || NicService.IsTailscaleCgNat(peer.ObservedIp))
            return true;
        var hasIp = !string.IsNullOrWhiteSpace(peer.Ip) || !string.IsNullOrWhiteSpace(peer.ObservedIp);
        if (!hasIp) return false;
        return !NicService.IsOnLocalPhysicalSubnet(peer.Ip)
               && !NicService.IsOnLocalPhysicalSubnet(peer.ObservedIp);
    }

    private static int? TryExtractPort(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var t = address.Trim();
        var colon = t.LastIndexOf(':');
        if (colon <= 0) return null;
        if (int.TryParse(t[(colon + 1)..], out var p) && p is > 0 and <= 65535)
            return p;
        return null;
    }

    private static string ExtractHost(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return "";
        var t = address.Trim();
        if (t.StartsWith('['))
        {
            var end = t.IndexOf(']');
            if (end > 1) return t[1..end];
        }

        var colon = t.LastIndexOf(':');
        if (colon > 0 && t.IndexOf(':') == colon
            && int.TryParse(t[(colon + 1)..], out _))
            return t[..colon];
        return t;
    }

    private static string AddressHost(string? address)
        => string.IsNullOrWhiteSpace(address) || address == "—"
            ? ""
            : ExtractHost(address);

    private static string PathKey(string name, string? address)
        => name.Trim() + "@" + AddressHost(address);

    /// <summary>
    /// 展示行 Id：有设备 Id 时统一用 <c>dev:{deviceId}</c>——同一台机器换发现路径不会多出一行，
    /// 同名同 IP 的两台机器也能区分；其次用 <c>mac:{MAC}</c>（旧端没有设备 Id 时最可靠的物理身份）；
    /// 两者都没有才回退「前缀 + 名字(:主机)」。
    /// </summary>
    private static string PeerItemId(
        string name,
        string? deviceId,
        string? mac,
        string fallbackPrefix,
        string? address)
    {
        var id = (deviceId ?? "").Trim();
        if (id.Length > 0)
            return "dev:" + id.ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(mac))
            return "mac:" + mac.Trim().ToUpperInvariant();
        var suffix = string.IsNullOrWhiteSpace(address) ? "" : ":" + AddressHost(address);
        return fallbackPrefix + name + suffix;
    }

    /// <summary>设备行的身份键：设备 Id → MAC → 名字+IP，与发现表的判重规则一致。</summary>
    private static string RowKey(DeviceInventoryItem item)
    {
        var id = (item.DeviceId ?? "").Trim();
        if (id.Length > 0) return "dev:" + id.ToLowerInvariant();
        if (item.Macs is { Count: > 0 }) return "mac:" + item.Macs[0].Trim().ToUpperInvariant();
        return "ip:" + (item.Name ?? "").Trim().ToLowerInvariant() + "|" + AddressHost(item.Address);
    }

    /// <summary>发现条目的身份键：与 <see cref="RowKey(DeviceInventoryItem)"/> 同构。</summary>
    private static string RowKey(DiscoveredPeer peer)
    {
        var id = (peer.DeviceId ?? "").Trim();
        if (id.Length > 0) return "dev:" + id.ToLowerInvariant();
        if (peer.Macs is { Count: > 0 }) return "mac:" + peer.Macs[0].Trim().ToUpperInvariant();
        var host = !IsUnusableDisplayHost(peer.Ip) ? peer.Ip : peer.ObservedIp;
        return "ip:" + (peer.MachineName ?? "").Trim().ToLowerInvariant() + "|" + AddressHost(host);
    }

    private static string? FirstMac(IReadOnlyList<string> macs)
        => macs is { Count: > 0 } && !string.IsNullOrWhiteSpace(macs[0]) ? macs[0] : null;

    private static string FindEndpointId(
        string name,
        int kind,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        DiscoveredPeer peer)
    {
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            var epIsRelay = ep.Kind == ConnectionEndpoint.KindRelay;
            var epIsRemote = ep.Kind == ConnectionEndpoint.KindRemote;
            if (kind == DeviceInventoryItem.KindRemote && !epIsRemote) continue;
            // 服务：中转行，或把中继 IP 填在「远程」行时也认
            if (kind == DeviceInventoryItem.KindService && !epIsRelay && !epIsRemote) continue;

            if (ep.DiscoveredDevices?.Any(d =>
                    string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) == true)
                return ep.Id;

            if (!string.IsNullOrWhiteSpace(ep.VerifiedPeerName)
                && string.Equals(ep.VerifiedPeerName, name, StringComparison.OrdinalIgnoreCase))
                return ep.Id;

            if (AddressMentionsHost(ep.Address, peer.ObservedIp)
                || AddressMentionsHost(ep.Address, peer.Ip))
                return ep.Id;
        }

        return "";
    }

    /// <summary>
    /// 该名字属于「服务」连接配置：已在服务设备列表中，或发现来源是服务且本机配了服务行。
    /// 本机已有 PhysicalLan 路径的不算服务。
    /// </summary>
    private static bool IsServiceConfiguredPeer(
        string name,
        DiscoveredPeer peer,
        IReadOnlyList<ConnectionEndpoint>? endpoints,
        PeerPathContext paths)
    {
        if (paths.ShouldOmitFromServiceList(name, peer))
            return false;

        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRelay) continue;
            if (RelayEndpointListsDevice(ep, name, peer.DeviceId))
                return true;
        }

        return false;
    }

    /// <summary>只认当前房间名单。历史 KnownDevices 在对端取消注册后仍可能标在线，不能当成服务通道。</summary>
    private static bool RelayEndpointListsDevice(ConnectionEndpoint ep, string name, string? deviceId)
    {
        var id = (deviceId ?? "").Trim();
        bool Hit(RelayDiscoveredDevice? device)
        {
            if (device == null) return false;
            if (!string.IsNullOrWhiteSpace(name)
                && string.Equals((device.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                return true;
            return id.Length > 0
                   && string.Equals((device.Id ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase);
        }

        return ep.DiscoveredDevices?.Any(Hit) == true;
    }

    private static bool MatchesRemoteEndpointName(string name, IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRemote) continue;
            if (!string.IsNullOrWhiteSpace(ep.VerifiedPeerName)
                && string.Equals(ep.VerifiedPeerName, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>是否命中「连接配置」里的远程行（按验证名或地址）。</summary>
    private static bool MatchesRemoteEndpoint(
        string name,
        DiscoveredPeer peer,
        IReadOnlyList<ConnectionEndpoint>? endpoints)
        => MatchesRemoteEndpoint(name, peer.Ip, peer.ObservedIp, endpoints)
           || MatchesRemoteEndpoint(name, peer.AlternateIp, peer.AlternateObservedIp, endpoints);

    private static bool MatchesRemoteEndpoint(
        string name,
        string? ip,
        string? observedIp,
        IReadOnlyList<ConnectionEndpoint>? endpoints)
    {
        foreach (var ep in endpoints ?? Array.Empty<ConnectionEndpoint>())
        {
            if (ep.Kind != ConnectionEndpoint.KindRemote)
                continue;
            if (!string.IsNullOrWhiteSpace(ep.VerifiedPeerName)
                && string.Equals(ep.VerifiedPeerName, name, StringComparison.OrdinalIgnoreCase))
                return true;
            if (AddressMentionsHost(ep.Address, ip)
                || AddressMentionsHost(ep.Address, observedIp))
                return true;
        }

        return false;
    }

    private static bool AddressMentionsHost(string? address, string? host)
    {
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(host)) return false;
        return address.Contains(host, StringComparison.OrdinalIgnoreCase);
    }
}
