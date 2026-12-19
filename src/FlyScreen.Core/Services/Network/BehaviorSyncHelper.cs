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

        var payload = BuildPayload();
        var fingerprint = Fingerprint(payload);
        if (string.Equals(fingerprint, _lastBroadcastFingerprint, StringComparison.Ordinal))
        {
            // 一个字段都没变：不要再升修订、不要写盘、不要惊动整组
            StatusMessage?.Invoke("功能与行为未变化，跳过同步");
            return;
        }

        _lastBroadcastFingerprint = fingerprint;
        _settings.BehaviorRevision = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _settings.Save();

        var bytes = MessageCodec.JsonBytes(payload);
        // 功能/行为（含穿边模式）对手机也生效；勿要求 LayoutSync（Android 未宣告该能力）
        await _connections.BroadcastAsync(MessageType.BehaviorSync, bytes, requiredCap: null)
            .ConfigureAwait(false);
        StatusMessage?.Invoke("功能与行为已同步到已连接设备");
    }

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
        p.SwitchHotkeyMode.ToString(CultureInfo.InvariantCulture)
    });

    public async Task SendToPeerAsync(string peer)
    {
        if (Volatile.Read(ref _applyingRemote) != 0) return;
        if (_settings.BehaviorRevision <= 0) return;
        if (!_connections.IsPeerReachable(peer)) return;

        var payload = MessageCodec.JsonBytes(BuildPayload());
        await _connections.SendToAsync(peer, MessageType.BehaviorSync, payload).ConfigureAwait(false);
    }

    private BehaviorSyncPayload BuildPayload() => new()
    {
        SourceMachine = LocalPeerIdentity.MachineName,
        Revision = _settings.BehaviorRevision,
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
        SwitchHotkeyMode = _settings.SwitchHotkeyMode is >= 0 and <= 2 ? _settings.SwitchHotkeyMode : 0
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
        if (sync.Revision > 0 && sync.Revision <= _settings.BehaviorRevision)
            return;
        if (Interlocked.CompareExchange(ref _applyingRemote, 1, 0) != 0)
            return;

        try
        {
            // 手机/平板没有穿边（无光标、无边缘）也没有切换机器快捷键：
            // 它们的「穿边模式 / 切换快捷键」是缺省值，不能反向覆盖桌面端的真实选择。
            var fromMobile = _connections.IsMobilePeer(peer);
            ApplyPayload(sync, fromMobile);
            _settings.BehaviorRevision = sync.Revision > 0
                ? sync.Revision
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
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

    private void ApplyPayload(BehaviorSyncPayload sync, bool fromMobile)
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
        if (!fromMobile)
        {
            // 桌面专属行为：手机端的缺省值不得覆盖（否则「设为快捷键模式」会被手机改回无障碍）
            _settings.EdgeCrossMode = sync.EdgeCrossMode is >= 0 and <= 3 ? sync.EdgeCrossMode : 0;
            if (sync.SwitchHotkeyMode is >= 0 and <= 2)
            {
                if (sync.SwitchHotkeyMode == 2 && _settings.SwitchHotkeyMode is 0 or 1)
                    _settings.SwitchHotkeyModeBeforeOff = _settings.SwitchHotkeyMode;
                else if (sync.SwitchHotkeyMode is 0 or 1)
                    _settings.SwitchHotkeyModeBeforeOff = sync.SwitchHotkeyMode;
                _settings.SwitchHotkeyMode = sync.SwitchHotkeyMode;
            }
        }
    }

    private void OnPeerLinkChanged(string name, bool outbound, bool inbound)
    {
        if (!(outbound || inbound)) return;
        if (Volatile.Read(ref _applyingRemote) != 0) return;
        _ = SendToPeerAsync(name);
    }
}
