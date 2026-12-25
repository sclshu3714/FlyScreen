using System.Globalization;
using FlyScreen.Models;

namespace FlyScreen.Services.Network;

/// <summary>
/// 高级「功能 / 行为」跨机同步（与 <see cref="LayoutSyncHelper"/> 对称）。
/// 以修改端为准推送给已连接对端；新链路补发当前修订。
/// </summary>
public sealed class BehaviorSyncHelper
{
    private readonly AppSettings _settings;
    private readonly ConnectionManager _connections;
    private int _applyingRemote;
    private string? _lastBroadcastFingerprint;

    public event Action<string>? BehaviorSyncedFromPeer;
    public event Action<string>? StatusMessage;

    public BehaviorSyncHelper(AppSettings settings, ConnectionManager connections)
    {
        _settings = settings;
        _connections = connections;
        _connections.PeerLinkChanged += OnPeerLinkChanged;
        _connections.MessageReceived += OnMessageReceived;
    }

    public void Detach()
    {
        _connections.PeerLinkChanged -= OnPeerLinkChanged;
        _connections.MessageReceived -= OnMessageReceived;
    }

    public async Task BroadcastAsync()
    {
        if (Volatile.Read(ref _applyingRemote) != 0) return;

        // 修订号严格递增且不依赖对端时钟：本机时间落后于对端时，若照抄墙上时钟，
        // 对端会一直以「修订不比本地新」丢弃本机推送（穿边模式就跟不过去）。
        // 组包时必须带上新修订，否则线上带的是上一轮的值，对端同样当旧包丢掉。
        var next = NextRevision(_settings.BehaviorRevision);
        var payload = BuildPayload(next);
        var fingerprint = Fingerprint(payload);
        if (string.Equals(fingerprint, _lastBroadcastFingerprint, StringComparison.Ordinal))
        {
            // 一个字段都没变：不升修订、不写盘、不惊动整组。
            // 只记日志不上状态栏——否则会盖掉刚刚成功的「布局已同步」提示，
            // 让人以为布局没同步（实际是这句后写的消息更晚到达状态栏）。
            AppLog.Info("功能与行为未变化，跳过同步");
            return;
        }

        _lastBroadcastFingerprint = fingerprint;
        _settings.BehaviorRevision = next;
        _settings.Save();

        var bytes = MessageCodec.JsonBytes(payload);
        // 功能/行为（含穿边模式）对手机也生效；勿要求 LayoutSync（Android 未宣告该能力）
        await _connections.BroadcastAsync(MessageType.BehaviorSync, bytes, requiredCap: null)
            .ConfigureAwait(false);
        StatusMessage?.Invoke("功能与行为已同步到已连接设备");
    }

    /// <summary>下一个修订号：至少比本地大 1，且不落后于墙上时钟。</summary>
    private static long NextRevision(long current)
        => Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), current + 1);


    /// <summary>广播内容指纹（不含修订号），用于「未变化不广播」。</summary>
    private static string Fingerprint(BehaviorSyncPayload p) => string.Join('|', new[]
    {
        p.WrapMouse.ToString(),
        p.ShareClipboard.ToString(),
        p.TransferFile.ToString(),
        p.HideMouseAtEdge.ToString(),
        p.DrawMouseCursor.ToString(),
        p.SameSubnetOnly.ToString(),
        p.ShowStatusMessages.ToString(),
        p.BlockScreenSaver.ToString(),
        p.MoveMouseRelatively.ToString(),
        p.BlockMouseAtCorners.ToString(),
        p.EasyMouse.ToString(),
        p.LockScreenInputHelper?.ToString() ?? "-",
        p.EdgeCrossMode.ToString(CultureInfo.InvariantCulture),
        p.SwitchHotkeyMode.ToString(CultureInfo.InvariantCulture),
        p.GameMode?.ToString(CultureInfo.InvariantCulture) ?? "-",
        ListFingerprint(p.GameModeAllowList),
        ListFingerprint(p.GameModeDenyList)
    });

    /// <summary>名单指纹：排序后拼接，避免仅顺序不同也触发整组广播。</summary>
    private static string ListFingerprint(List<string>? names)
            => names is null or { Count: 0 }
                ? "-"
                : string.Join(',', names.Where(n => !string.IsNullOrWhiteSpace(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

    public async Task SendToPeerAsync(string peer)
    {
        if (Volatile.Read(ref _applyingRemote) != 0) return;
        if (_settings.BehaviorRevision <= 0) return;
        if (!_connections.IsPeerReachable(peer)) return;

        var payload = MessageCodec.JsonBytes(BuildPayload());
        await _connections.SendToAsync(peer, MessageType.BehaviorSync, payload).ConfigureAwait(false);
    }

    private BehaviorSyncPayload BuildPayload() => BuildPayload(_settings.BehaviorRevision);

    private BehaviorSyncPayload BuildPayload(long revision) => new()
    {
        SourceMachine = LocalPeerIdentity.MachineName,
        Revision = revision,
        WrapMouse = _settings.WrapMouse,
        ShareClipboard = _settings.ShareClipboard,
        TransferFile = _settings.TransferFile,
        HideMouseAtEdge = _settings.HideMouseAtEdge,
        DrawMouseCursor = _settings.DrawMouseCursor,
        SameSubnetOnly = _settings.SameSubnetOnly,
        ShowStatusMessages = _settings.ShowStatusMessages,
        BlockScreenSaver = _settings.BlockScreenSaver,
        MoveMouseRelatively = _settings.MoveMouseRelatively,
        BlockMouseAtCorners = _settings.BlockMouseAtCorners,
        EasyMouse = _settings.EasyMouse,
        LockScreenInputHelper = _settings.LockScreenInputHelper,
        EdgeCrossMode = _settings.EdgeCrossMode is >= 0 and <= 3 ? _settings.EdgeCrossMode : 0,
        SwitchHotkeyMode = _settings.SwitchHotkeyMode is >= 0 and <= 2 ? _settings.SwitchHotkeyMode : 0,
        GameMode = _settings.GameMode is >= 0 and <= 2 ? _settings.GameMode : 0,
        GameModeAllowList = [.. _settings.GameModeAllowList],
        GameModeDenyList = [.. _settings.GameModeDenyList]
    };

    private void OnMessageReceived(string peer, NetMessage msg)
    {
        if (msg.Type != MessageType.BehaviorSync) return;
        HandleIncoming(peer, msg.Payload);
    }

    private void HandleIncoming(string peer, byte[] payload)
    {
        var sync = MessageCodec.DecodeJson<BehaviorSyncPayload>(payload);
        if (sync == null) return;
        if (string.Equals(sync.SourceMachine, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
            return;
        if (string.Equals(sync.SourceMachine, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            && !LocalPeerIdentity.IsBogusMachineName(Environment.MachineName))
            return;
        // 严格小于才丢弃：相等视为同一轮，按到达顺序收敛（否则时钟偏差会让两侧永久互丢）
        if (sync.Revision > 0 && sync.Revision < _settings.BehaviorRevision)
            return;
        // 内容与本地完全一致：只吸收修订号，不再重复「应用 + 落盘 + 通知 UI」。
        // 对端在重连/重复广播时会连发同内容的多份快照，原来每份都会触发一次
        // 设置写盘与界面重载（手机端表现为周期性掉帧、主线程被整表重建占住）。
        if (string.Equals(Fingerprint(sync), Fingerprint(BuildPayload(_settings.BehaviorRevision)), StringComparison.Ordinal))
        {
            if (sync.Revision > _settings.BehaviorRevision)
                _settings.BehaviorRevision = sync.Revision;
            return;
        }
        if (Interlocked.CompareExchange(ref _applyingRemote, 1, 0) != 0)
            return;

        try
        {
            ApplyPayload(sync);
            _settings.BehaviorRevision = sync.Revision > 0
                ? Math.Max(sync.Revision, _settings.BehaviorRevision)
                : NextRevision(_settings.BehaviorRevision);
            _settings.Save();

            var from = string.IsNullOrWhiteSpace(sync.SourceMachine) ? peer : sync.SourceMachine;
            StatusMessage?.Invoke($"已同步功能与行为 ← {from}");
            try { BehaviorSyncedFromPeer?.Invoke(from); } catch { /* ignore */ }
        }
        finally
        {
            Interlocked.Exchange(ref _applyingRemote, 0);
        }
    }

    private void ApplyPayload(BehaviorSyncPayload sync)
    {
        _settings.WrapMouse = sync.WrapMouse;
        _settings.ShareClipboard = sync.ShareClipboard;
        _settings.TransferFile = sync.TransferFile;
        _settings.HideMouseAtEdge = sync.HideMouseAtEdge;
        _settings.DrawMouseCursor = sync.DrawMouseCursor;
        _settings.SameSubnetOnly = sync.SameSubnetOnly;
        _settings.ShowStatusMessages = sync.ShowStatusMessages;
        _settings.BlockScreenSaver = sync.BlockScreenSaver;
        _settings.MoveMouseRelatively = sync.MoveMouseRelatively;
        _settings.BlockMouseAtCorners = sync.BlockMouseAtCorners;
        _settings.EasyMouse = sync.EasyMouse;
        if (sync.LockScreenInputHelper is { } lockHelper)
            _settings.LockScreenInputHelper = lockHelper;
        // 穿边模式 / 切换快捷键双向同步（手机端也能设，也会推给电脑）：
        // 手机端显示的就是本机收到的值，按「应用」只会把它原样写回，不会拿缺省值覆盖电脑。
        _settings.EdgeCrossMode = sync.EdgeCrossMode is >= 0 and <= 3 ? sync.EdgeCrossMode : 0;
        if (sync.SwitchHotkeyMode is >= 0 and <= 2)
        {
            if (sync.SwitchHotkeyMode == 2 && _settings.SwitchHotkeyMode is 0 or 1)
                _settings.SwitchHotkeyModeBeforeOff = _settings.SwitchHotkeyMode;
            else if (sync.SwitchHotkeyMode is 0 or 1)
                _settings.SwitchHotkeyModeBeforeOff = sync.SwitchHotkeyMode;
            _settings.SwitchHotkeyMode = sync.SwitchHotkeyMode;
        }

        // 游戏模式与名单：手机端也会改（只影响电脑端判定），必须双向同步。
        if (sync.GameMode is >= 0 and <= 2)
            _settings.GameMode = sync.GameMode.Value;
        if (sync.GameModeAllowList is { } allow)
            _settings.GameModeAllowList = FlyScreen.Services.Input.GameProcessNames.NormalizeList(allow);
        if (sync.GameModeDenyList is { } deny)
            _settings.GameModeDenyList = FlyScreen.Services.Input.GameProcessNames.NormalizeList(deny);
    }

    private void OnPeerLinkChanged(string name, bool outbound, bool inbound)
    {
        if (!(outbound || inbound)) return;
        if (Volatile.Read(ref _applyingRemote) != 0) return;
        _ = SendToPeerAsync(name);
    }
}
