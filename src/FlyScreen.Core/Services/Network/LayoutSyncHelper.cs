using System.Collections.Concurrent;
using FlyScreen.Models;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.Services.Network;

/// <summary>
/// 布局同步：添加 → 并集合并；移除 → 权威替换并踢出；最多 4 台。
/// 向对端推送时按连通性裁剪：只同步本机与对端（及双方皆可达的第三方）的相对顺序，
/// 不通的设备不写入对端布局；绝对槽位不要求一致。
/// </summary>
public sealed class LayoutSyncHelper
{
    private readonly AppSettings _settings;
    private readonly ConnectionManager _connections;
    private int _applyingRemoteLayout;
    private readonly ConcurrentDictionary<string, long> _lastSendToPeerTick = new(StringComparer.OrdinalIgnoreCase);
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

        _lastBroadcastFingerprint = fingerprint;
        _settings.LayoutRevision = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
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
        if (!ShouldSyncWithPeer(peer)) return;

        // 防抖：出入站各触发一次 PeerLinkChanged 时不要连发
        var now = Environment.TickCount64;
        if (_lastSendToPeerTick.TryGetValue(peer, out var last) && now - last < 800)
            return;
        _lastSendToPeerTick[peer] = now;

        // 新链路推送权威布局（Replace）：避免对端旧 Merge 把已移除机器加回来
        var payload = MessageCodec.JsonBytes(BuildPayloadForPeer(LayoutSyncModes.Replace, peer));
        await _connections.SendToAsync(peer, MessageType.LayoutSync, payload).ConfigureAwait(false);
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
            TwoRow = _settings.TwoRow,
            Revision = _settings.LayoutRevision,
            Mode = mode
        };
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

        _settings.MachineSlots = merged;
        _settings.LayoutRevision = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _settings.EnsureLocalMachineSlot();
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

        // 本机修订更新：忽略对端更旧的 Merge/Replace（防止移除后又被旧包加回）
        if (sync.Revision > 0 && sync.Revision < _settings.LayoutRevision)
            return;

        // 同修订且非 Merge 扩大：忽略
        if (sync.Revision > 0 && sync.Revision == _settings.LayoutRevision
            && mode != LayoutSyncModes.Merge)
            return;

        if (Interlocked.CompareExchange(ref _applyingRemoteLayout, 1, 0) != 0)
            return;

        var needRebroadcastMerge = false;
        var kicked = false;
        var slotsChanged = false;
        string? status = null;

        try
        {
            var source = string.IsNullOrWhiteSpace(sync.SourceMachine) ? peer : sync.SourceMachine;
            var accepted = LayoutSlotMerge.NonEmptyNames(sync.MachineSlots)
                .Where(n => IsAcceptableIncomingName(n, source))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (mode == LayoutSyncModes.Merge)
            {
                if (accepted.Count == 0)
                    return;

                if (!LayoutSlotMerge.TryMerge(_settings.MachineSlots, accepted, out var merged))
                {
                    _ = SendMergeRejectAsync(peer);
                    status = $"合并布局失败（将超过 {LayoutSlotMerge.MaxSlots} 台）← {sync.SourceMachine}";
                    return;
                }

                // 只按对端给出的相对顺序调整共有设备；保留本机其它已连通成员
                var ordered = LayoutSlotMerge.ApplyRelativeOrder(
                    merged, accepted, keepIfNotInRemote: _ => true);

                if (LayoutSlotMerge.SameSequence(ordered, _settings.MachineSlots)
                    && (!sync.TwoRow || _settings.TwoRow))
                {
                    if (sync.Revision > _settings.LayoutRevision)
                        _settings.LayoutRevision = sync.Revision;
                    return;
                }

                var expandedBeyondRemote = LayoutSlotMerge.CountUnique(ordered)
                                           > LayoutSlotMerge.CountUnique(accepted);
                _settings.MachineSlots = ordered;
                if (sync.TwoRow) _settings.TwoRow = true;
                _settings.LayoutRevision = Math.Max(
                    sync.Revision + 1,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                _settings.EnsureLocalMachineSlot();
                _settings.Save();
                needRebroadcastMerge = expandedBeyondRemote;
                slotsChanged = true;
                status = $"已合并布局 ← {DisplayName(sync, peer)}";
            }
            else
            {
                // Replace：对端视角的权威相对顺序（同修订已在上方过滤）
                var remoteSlots = LayoutSlotMerge.Normalize(sync.MachineSlots);
                var local = LocalPeerIdentity.MachineName;
                if (!LayoutSlotMerge.ContainsName(remoteSlots, local))
                {
                    ApplyKickedSolo(local);
                    kicked = true;
                    slotsChanged = true;
                    status = $"已从布局中移除 ← {DisplayName(sync, peer)}";
                }
                else
                {
                    // 不通且不在本次同步集合中的陈旧项可清掉；已连通的其它布局成员保留
                    var ordered = LayoutSlotMerge.ApplyRelativeOrder(
                        _settings.MachineSlots,
                        accepted,
                        keepIfNotInRemote: n => IsLocalName(n) || _connections.IsPeerReachable(n));

                    if (LayoutSlotMerge.SameSequence(ordered, _settings.MachineSlots)
                        && sync.TwoRow == _settings.TwoRow)
                    {
                        if (sync.Revision > _settings.LayoutRevision)
                        {
                            _settings.LayoutRevision = sync.Revision;
                            _settings.Save();
                        }
                        return;
                    }

                    _settings.MachineSlots = ordered;
                    _settings.TwoRow = sync.TwoRow;
                    _settings.LayoutRevision = sync.Revision > 0
                        ? sync.Revision
                        : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    _settings.EnsureLocalMachineSlot();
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

        if (kicked)
        {
            try { KickedFromLayout?.Invoke(); } catch { /* ignore */ }
            try { LayoutSyncedFromPeer?.Invoke(DisplayName(sync, peer)); } catch { /* ignore */ }
            _ = DropLinksQuietAsync();
            return;
        }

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
        if (Interlocked.CompareExchange(ref _applyingRemoteLayout, 1, 0) != 0) return;

        try
        {
            var kept = LayoutSlotMerge.NonEmptyNames(_settings.MachineSlots)
                .Where(n => !string.Equals(n, rejector, StringComparison.OrdinalIgnoreCase))
                .ToList();
            while (kept.Count < LayoutSlotMerge.MaxSlots) kept.Add("");
            _settings.MachineSlots = kept;
            _settings.LayoutRevision = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _settings.EnsureLocalMachineSlot();
            _settings.Save();
            StatusMessage?.Invoke($"添加 {rejector} 失败：合并后将超过 {LayoutSlotMerge.MaxSlots} 台，已回滚");
        }
        finally
        {
            Interlocked.Exchange(ref _applyingRemoteLayout, 0);
        }

        try { LayoutSyncedFromPeer?.Invoke(rejector); } catch { /* ignore */ }
        _ = _connections.DropPeerAsync(rejector);
        _ = BroadcastReplaceAsync();
    }

    private async Task SendMergeRejectAsync(string peer)
    {
        try
        {
            if (!_connections.IsPeerReachable(peer)) return;
            var payload = MessageCodec.JsonBytes(new LayoutSyncPayload
            {
                SourceMachine = LocalPeerIdentity.MachineName,
                MachineSlots = LayoutSlotMerge.FilterForPeer(
                    _settings.MachineSlots,
                    LocalPeerIdentity.MachineName,
                    peer,
                    name => IsMutuallyReachableThirdParty(peer, name)),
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

    private void ApplyKickedSolo(string local)
    {
        _settings.MachineSlots = [local, "", "", ""];
        _settings.LayoutRevision = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _settings.Save();
    }

    private async Task DropLinksQuietAsync()
    {
        try
        {
            await _connections.DropAllPeerLinksAsync().ConfigureAwait(false);
            StatusMessage?.Invoke("已断开与布局中其他电脑的连接");
        }
        catch
        {
            // ignore
        }
    }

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
