using System.Collections.Concurrent;
using FlyScreen.Models;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.Services.Network;

/// <summary>
/// 布局同步：添加 → 并集合并；移除 → 权威替换并踢出；最多 4 台。
/// 向对端推送时按连通性裁剪：只同步本机与对端（及双方皆可达的第三方），
/// 不通的设备留成空位；<b>绝对格位保持一致</b>，对端卡片位置与发起方相同。
/// </summary>
public sealed class LayoutSyncHelper
{
    private readonly AppSettings _settings;
    private readonly ConnectionManager _connections;
    private int _applyingRemoteLayout;
    private readonly ConcurrentDictionary<string, long> _lastSendToPeerTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _peerPushRetry = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxPeerPushRetries = 6;
    // 按来源单调的修订号：各机器时钟不同，跨机比较会误丢包
    private readonly ConcurrentDictionary<string, long> _lastIncomingRevision = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastBroadcastFingerprint;

    public event Action<string>? LayoutSyncedFromPeer;
    public event Action<string>? StatusMessage;
    /// <summary>本机被踢出布局后触发（UI 刷新）。</summary>
    public event Action? KickedFromLayout;

    public LayoutSyncHelper(AppSettings settings, ConnectionManager connections)
    {
        _settings = settings;
        _connections = connections;
        _connections.PeerLinkChanged += OnPeerLinkChanged;
        _connections.MessageReceived += OnMessageReceived;
        _connections.TryAcceptLayoutJoin = TryAcceptLayoutJoin;
    }

    public void Detach()
    {
        _connections.PeerLinkChanged -= OnPeerLinkChanged;
        _connections.MessageReceived -= OnMessageReceived;
        if (_connections.TryAcceptLayoutJoin == TryAcceptLayoutJoin)
            _connections.TryAcceptLayoutJoin = null;
    }

    /// <summary>权威替换广播（移除电脑后）。</summary>
    public Task BroadcastAsync() => BroadcastCoreAsync(LayoutSyncModes.Replace);

    public Task BroadcastReplaceAsync() => BroadcastCoreAsync(LayoutSyncModes.Replace);

    /// <summary>并集广播（添加电脑后，对端合并集群）。</summary>
    public Task BroadcastMergeAsync() => BroadcastCoreAsync(LayoutSyncModes.Merge);

    private async Task BroadcastCoreAsync(int mode)
    {
        if (Volatile.Read(ref _applyingRemoteLayout) != 0) return;

        // 布局内容未变化（例如只改了主题/语言再点应用）：不升修订、不写盘、不惊动整组
        var fingerprint = BuildFingerprint(mode);
        if (string.Equals(fingerprint, _lastBroadcastFingerprint, StringComparison.Ordinal))
        {
            StatusMessage?.Invoke("电脑布局未变化，跳过同步");
            return;
        }

        _settings.LayoutRevision = NextRevision();
        _settings.EnsureLocalMachineSlot();
        _settings.Save();

        // 先刷新本机 Caps（如手机新宣告 LayoutSync），再按对端宣告过滤推送
        try { await _connections.BroadcastLocalPeerInfoAsync().ConfigureAwait(false); }
        catch { /* ignore */ }

        var sent = 0;
        foreach (var peer in _connections.ListLivePeerNames())
        {
            if (!ShouldSyncWithPeer(peer)) continue;
            var payload = MessageCodec.JsonBytes(BuildPayloadForPeer(mode, peer));
            if (await _connections.SendToAsync(peer, MessageType.LayoutSync, payload).ConfigureAwait(false))
                sent++;
        }

        // 只有真有对端收到才算「已同步」：否则记了指纹后，用户再点应用只会得到
        // 「电脑布局未变化，跳过同步」，这一次布局永远补不过去（链路刚恢复时尤其明显）
        if (sent > 0)
            _lastBroadcastFingerprint = fingerprint;

        StatusMessage?.Invoke(sent == 0
            ? "布局已保存（无已连接且在布局中的对端可同步）"
            : mode == LayoutSyncModes.Merge
                ? "布局已合并同步到其他电脑"
                : "布局已同步到其他电脑");
    }

    /// <summary>布局内容指纹（不含修订号）：模式 + 行列 + 本机槽位序列。</summary>
    private string BuildFingerprint(int mode)
    {
        var names = string.Join(',', _settings.MachineSlots.Select(s => (s ?? "").Trim()));
        return mode.ToString(System.Globalization.CultureInfo.InvariantCulture)
               + "|" + (_settings.TwoRow ? "1" : "0")
               + "|" + names;
    }

    public async Task SendToPeerAsync(string peer)
    {
        if (Volatile.Read(ref _applyingRemoteLayout) != 0) return;
        if (_settings.LayoutRevision <= 0) return;
        if (!ShouldSyncWithPeer(peer))
        {
            // 链路刚建立时对端 Caps / 可达性可能还没落地，这里直接放弃就等于这次布局推送
            // 彻底丢了（之后只有改布局内容才会再触发）。短期退避重试几次。
            RetryPeerPushLater(peer);
            return;
        }

        _peerPushRetry.TryRemove(peer, out _);

        // 防抖：出入站各触发一次 PeerLinkChanged 时不要连发
        var now = Environment.TickCount64;
        if (_lastSendToPeerTick.TryGetValue(peer, out var last) && now - last < 800)
            return;
        _lastSendToPeerTick[peer] = now;

        // 新链路推送权威布局（Replace）：避免对端旧 Merge 把已移除机器加回来
        var payload = MessageCodec.JsonBytes(BuildPayloadForPeer(LayoutSyncModes.Replace, peer));
        await _connections.SendToAsync(peer, MessageType.LayoutSync, payload).ConfigureAwait(false);
    }

    /// <summary>对端 Caps/可达性尚未就绪时的短期退避重试（次数有限，避免无边界自旋）。</summary>
    private void RetryPeerPushLater(string peer)
    {
        var n = _peerPushRetry.AddOrUpdate(peer, 1, (_, old) => old + 1);
        if (n > MaxPeerPushRetries)
        {
            _peerPushRetry.TryRemove(peer, out _);
            return;
        }

        _ = Task.Delay(600).ContinueWith(
            _ => SendToPeerAsync(peer),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// 仅向布局内、已连通且对端宣告 LayoutSync 的成员同步。
    /// 用 PeerAdvertises（勿用 PeerSupports/交集）：否则本机缺 LayoutSync 时会误判对端也不支持。
    /// </summary>
    private bool ShouldSyncWithPeer(string peer)
    {
        if (string.IsNullOrWhiteSpace(peer) || IsLocalName(peer)) return false;
        if (!_connections.IsPeerReachable(peer)) return false;
        if (!_connections.PeerAdvertises(peer, PeerCaps.LayoutSync)) return false;
        if (_connections.IsLayoutIneligiblePeer(peer)) return false;
        // 须在本机电脑布局中：设备管理里未入布局的发现项/临时投影不同步布局
        return LayoutSlotMerge.ContainsName(_settings.MachineSlots, peer);
    }

    private LayoutSyncPayload BuildPayloadForPeer(int mode, string peer)
    {
        var slots = LayoutSlotMerge.FilterForPeer(
            _settings.MachineSlots,
            LocalPeerIdentity.MachineName,
            peer,
            name => IsMutuallyReachableThirdParty(peer, name));
        return new LayoutSyncPayload
        {
            SourceMachine = LocalPeerIdentity.MachineName,
            MachineSlots = slots,
            // 身份列跟着名字同索引发出：同名两台在对端各占一格，不会被名字吞并
            MachineSlotDeviceIds = _settings.ProjectSlotIds(slots),
            TwoRow = _settings.TwoRow,
            Revision = _settings.LayoutRevision,
            Mode = mode
        };
    }

    /// <summary>
    /// 写入槽位并重算身份列。对端带来的 Id 参与补齐，本机原有绑定尽量原位保留。
    /// </summary>
    private void ApplySlots(List<string> names, LayoutSyncPayload? sync = null)
    {
        var oldNames = _settings.MachineSlots ?? [];
        var oldIds = _settings.MachineSlotIds ?? [];
        _settings.MachineSlotIds = AppSettings.ReconcileSlotIds(
            oldNames, oldIds, names, sync?.MachineSlots, sync?.MachineSlotDeviceIds);
        _settings.MachineSlots = names;
        _settings.EnsureLocalMachineSlot();
    }

    /// <summary>
    /// 第三方机器仅在「本机可达 + 对端宣告可达 + 本机布局内 + 非远程」时随布局同步，
    /// 避免把星型拓扑另一侧的不通设备推给对端。
    /// </summary>
    private bool IsMutuallyReachableThirdParty(string targetPeer, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (IsLocalName(name)) return false;
        if (string.Equals(name, targetPeer, StringComparison.OrdinalIgnoreCase)) return false;
        if (!LayoutSlotMerge.ContainsName(_settings.MachineSlots, name)) return false;
        if (_connections.IsLayoutIneligiblePeer(name)) return false;
        if (!_connections.IsPeerReachable(name)) return false;

        var info = _connections.GetPeerRemoteInfo(targetPeer);
        var reach = info?.ReachablePeers;
        if (reach is not { Length: > 0 })
            return false;
        return reach.Any(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsAcceptableIncomingName(string name, string source)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (IsLocalName(name)) return true;
        if (string.Equals(name, source, StringComparison.OrdinalIgnoreCase)) return true;
        if (_connections.IsLayoutIneligiblePeer(name)) return false;
        // 只接受本机已连通的设备；不通的不因对端布局而写入
        return _connections.IsPeerReachable(name);
    }

    /// <summary>对端刚把本机加入布局并请求回加。密钥已在握手里核对过。</summary>
    private bool TryAcceptLayoutJoin(string peerName)
    {
        if (string.IsNullOrWhiteSpace(peerName) || IsLocalName(peerName))
            return false;
        // 远程/中转不可进入电脑布局（投影走临时连接）
        if (_connections.IsLayoutIneligiblePeer(peerName))
        {
            StatusMessage?.Invoke($"无法添加 {peerName}：远程设备不能加入电脑布局，请使用投影");
            return false;
        }
        if (LayoutSlotMerge.ContainsName(_settings.MachineSlots, peerName))
            return true;
        if (!LayoutSlotMerge.TryMerge(_settings.MachineSlots, [peerName], out var merged))
        {
            StatusMessage?.Invoke($"无法添加 {peerName}：布局已满（最多 {LayoutSlotMerge.MaxSlots} 台）");
            return false;
        }

        ApplySlots(merged);
        _settings.LayoutRevision = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _settings.Save();
        StatusMessage?.Invoke($"已自动添加 {peerName}");
        try { LayoutSyncedFromPeer?.Invoke(peerName); } catch { /* ignore */ }
        return true;
    }

    private void OnMessageReceived(string peer, NetMessage msg)
    {
        if (msg.Type != MessageType.LayoutSync) return;
        HandleIncoming(peer, msg.Payload);
    }

    private void HandleIncoming(string peer, byte[] payload)
    {
        var sync = MessageCodec.DecodeJson<LayoutSyncPayload>(payload);
        if (sync == null) return;
        if (IsLocalName(sync.SourceMachine))
            return;

        var mode = sync.Mode;
        if (mode == LayoutSyncModes.MergeReject)
        {
            HandleMergeReject(peer, sync);
            return;
        }

        if (sync.MachineSlots == null || sync.MachineSlots.Count == 0)
            return;

        var source = string.IsNullOrWhiteSpace(sync.SourceMachine) ? peer : sync.SourceMachine!;

        // 同来源单调去重：旧包不得把已移除的设备加回，但带新成员的 Merge 允许重放
        if (sync.Revision > 0 && _lastIncomingRevision.TryGetValue(source, out var seen)
            && sync.Revision <= seen)
        {
            var bringsNewName = mode == LayoutSyncModes.Merge
                                && LayoutSlotMerge.NonEmptyNames(sync.MachineSlots)
                                    .Any(n => !LayoutSlotMerge.ContainsName(_settings.MachineSlots, n));
            if (!bringsNewName) return;
        }

        if (Interlocked.CompareExchange(ref _applyingRemoteLayout, 1, 0) != 0)
            return;

        var needRebroadcastMerge = false;
        var slotsChanged = false;
        string? status = null;

        try
        {
            if (sync.Revision > 0)
                _lastIncomingRevision[source] = sync.Revision;

            // 保留绝对格位：不可接受的名字留成空位，而不是把后面的名字整体前移
            var remoteSlots = LayoutSlotMerge.PadTo4(
                sync.MachineSlots.Select(n => IsAcceptableIncomingName(n, source) ? n : ""));
            var accepted = LayoutSlotMerge.NonEmptyNames(remoteSlots).ToList();

            if (mode == LayoutSyncModes.Merge)
            {
                if (accepted.Count == 0)
                    return;

                // 并集包只负责「把新设备加进来」，不携带顺序权威：
                // 发送方按互通性裁剪后会把第三方裁成空位，若照它重排，位置调整会被对端的
                // 裁剪包洗回去（表现就是「改了位置过一会儿又跳回原来的格子」）。
                // 顺序调整走 Replace（用户在界面上显式拖动的那一端为准）。
                if (LayoutSlotMerge.SameSet(_settings.MachineSlots, remoteSlots))
                    return;

                if (!LayoutSlotMerge.TryMerge(_settings.MachineSlots, accepted, out _))
                {
                    _ = SendMergeRejectAsync(peer);
                    status = $"合并布局失败（将超过 {LayoutSlotMerge.MaxSlots} 台）← {sync.SourceMachine}";
                    return;
                }

                // 对端格位为准，本机其它已连通成员填剩余空位
                var ordered = LayoutSlotMerge.ApplyAbsoluteOrder(
                    _settings.MachineSlots, remoteSlots, keepIfNotInRemote: _ => true);

                if (LayoutSlotMerge.SameSlots(ordered, _settings.MachineSlots))
                {
                    return;
                }

                var expandedBeyondRemote = LayoutSlotMerge.CountUnique(ordered)
                                           > LayoutSlotMerge.CountUnique(remoteSlots);
                ApplySlots(ordered, sync);
                // 行/列视图（1×4 还是 2×2）是本机显示偏好，不跟对端同步
                _settings.LayoutRevision = NextRevision();
                _settings.Save();
                needRebroadcastMerge = expandedBeyondRemote;
                slotsChanged = true;
                status = $"已合并布局 ← {DisplayName(sync, peer)}";
            }
            else
            {
                // Replace：对端视角的权威布局（含绝对格位）。
                // 底线：格位上有谁是本机用户的决定，任何同步都不得自动移除设备。
                var local = LocalPeerIdentity.MachineName;
                if (!LayoutSlotMerge.ContainsName(remoteSlots, local))
                {
                    // 对端布局里没有本机：只说明这次同步不成立，本机布局一个字都不改
                    status = $"{DisplayName(sync, peer)} 的布局中没有本机，已忽略本次布局（本机设备不会被自动移除）";
                }
                else
                {
                    // 只按对端顺序重排 + 把对端带来的设备补进空位；本机已有设备一律保留
                    var ordered = LayoutSlotMerge.ApplyAbsoluteOrder(
                        _settings.MachineSlots,
                        remoteSlots,
                        keepIfNotInRemote: _ => true);

                    if (LayoutSlotMerge.SameSlots(ordered, _settings.MachineSlots))
                        return;

                    ApplySlots(ordered, sync);
                    // 行/列视图（1×4 还是 2×2）是本机显示偏好，不跟对端同步
                    _settings.LayoutRevision = NextRevision();
                    _settings.Save();
                    slotsChanged = true;
                    status = $"已同步布局 ← {DisplayName(sync, peer)}";
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _applyingRemoteLayout, 0);
        }

        if (!string.IsNullOrEmpty(status))
            StatusMessage?.Invoke(status);

        if (slotsChanged)
        {
            try { LayoutSyncedFromPeer?.Invoke(DisplayName(sync!, peer)); } catch { /* ignore */ }
            // 去掉已不在布局中的链路；新成员由 MaintainLoop 自动出站，无需整网重启
            _ = _connections.PruneUnconfiguredLinksAsync();
        }

        if (needRebroadcastMerge)
            _ = BroadcastMergeAsync();
    }

    private void HandleMergeReject(string peer, LayoutSyncPayload sync)
    {
        var rejector = string.IsNullOrWhiteSpace(sync.SourceMachine) ? peer : sync.SourceMachine;
        if (IsLocalName(rejector)) return;
        if (!LayoutSlotMerge.ContainsName(_settings.MachineSlots, rejector)) return;

        // 合并被拒（会超过 4 台）只提示，不自动清空该设备的格位：
        // 从布局里删设备只能由用户主动「移除」来完成，任何同步路径都不许代替用户做决定。
        StatusMessage?.Invoke(
            $"{rejector} 合并布局被拒绝（对方布局满 {LayoutSlotMerge.MaxSlots} 台），本机布局保持不变");
        AppLog.Warn($"布局合并被拒绝（{rejector}）：本机布局保持不变，未做自动移除");
    }

    private async Task SendMergeRejectAsync(string peer)
    {
        try
        {
            if (!_connections.IsPeerReachable(peer)) return;
            var rejectSlots = LayoutSlotMerge.FilterForPeer(
                _settings.MachineSlots,
                LocalPeerIdentity.MachineName,
                peer,
                name => IsMutuallyReachableThirdParty(peer, name));
            var payload = MessageCodec.JsonBytes(new LayoutSyncPayload
            {
                SourceMachine = LocalPeerIdentity.MachineName,
                MachineSlots = rejectSlots,
                MachineSlotDeviceIds = _settings.ProjectSlotIds(rejectSlots),
                TwoRow = _settings.TwoRow,
                Revision = _settings.LayoutRevision,
                Mode = LayoutSyncModes.MergeReject
            });
            await _connections.SendToAsync(peer, MessageType.LayoutSync, payload).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>本机修订号单调递增：绝不低于已达成值，且随时钟推进。</summary>
    private long NextRevision() => Math.Max(
        _settings.LayoutRevision + 1,
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    private void OnPeerLinkChanged(string name, bool outbound, bool inbound)
    {
        if (!(outbound || inbound)) return;
        if (Volatile.Read(ref _applyingRemoteLayout) != 0) return;

        // 手机在电脑布局中连通后：把对端电脑写回本机布局，才能主窗「投影到电脑」
        EnsureMobileHasLayoutComputer(name);

        // 仅当对端仍在本机布局中才推送，避免已移除机器的幽灵链路触发同步
        if (!LayoutSlotMerge.ContainsName(_settings.MachineSlots, name)) return;
        _ = SendToPeerAsync(name);
    }

    /// <summary>
    /// 手机/平板作为布局成员时，电脑侧加入并建链后本机槽位可能还没有电脑名；
    /// 连通后自动回加可接收投影的局域网电脑（不含远程/中转）。
    /// </summary>
    private void EnsureMobileHasLayoutComputer(string name)
    {
        if (!IsMobileClient()) return;
        if (string.IsNullOrWhiteSpace(name) || IsLocalName(name)) return;
        if (_connections.IsLayoutIneligiblePeer(name)) return;
        if (!ScreenExtendTargets.IsEligiblePeer(_connections, name)) return;
        if (LayoutSlotMerge.ContainsName(_settings.MachineSlots, name)) return;
        TryAcceptLayoutJoin(name);
    }

    private static bool IsMobileClient()
        => string.Equals(LocalPeerIdentity.DeviceClass, PeerDeviceClass.Phone, StringComparison.OrdinalIgnoreCase)
           || string.Equals(LocalPeerIdentity.DeviceClass, PeerDeviceClass.Tablet, StringComparison.OrdinalIgnoreCase);

    private static string DisplayName(LayoutSyncPayload sync, string peer)
        => string.IsNullOrWhiteSpace(sync.SourceMachine) ? peer : sync.SourceMachine;

    private static bool IsLocalName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (string.Equals(name, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
            return true;
        var env = Environment.MachineName;
        return !LocalPeerIdentity.IsBogusMachineName(env)
               && string.Equals(name, env, StringComparison.OrdinalIgnoreCase);
    }
}
