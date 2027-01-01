using System.Collections.Concurrent;
using System.Threading.Channels;
using FlyScreen.Services;
using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

public enum ScreenExtendRole
{
    None,
    Host,
    Sink
}

/// <summary>
/// 电脑扩展屏会话：Offer/Accept/Stop + 帧转发；穿边排除查询。
/// Host 单路；Sink 可多路并发（播放器多 Tab）。
/// </summary>
public sealed class ScreenExtendService : IDisposable
{
    private sealed class SinkSession
    {
        public required string Peer;
        /// <summary>经中继时的原始主机名；直连时为空。</summary>
        public string? SourceHostPeer;
        public Guid SessionId;
        public bool AudioSync;
        public bool RemoteControl;
        public bool AudioSyncAllowed;
        public bool RemoteControlAllowed;
        public bool PrivacyHostShield;
        public int PreferredWidth;
        public int PreferredHeight;
        public int Fps;
        public int JpegQuality;
        public bool CropBlackBars;
        public int FrameSeq;
        public int LastAudioSeq;
        public int AudioSeqGaps;
        public int AudioSeqGapsLogged;
        /// <summary>统计窗口起点（Environment.TickCount64）；0 表示尚未开始。</summary>
        public long StatStartTick;
        public long StatBytes;
        public int StatFrames;
        public double LastKbps;
        public double LastFps;
        public int LastWidth;
        public int LastHeight;
        public string LastCodec = "";
        /// <summary>对端 Host 上报的 CPU 占用率（-1=未上报）。</summary>
        public double RemoteCpuPercent = -1;
        /// <summary>对端 Host 上报的内存占用率（-1=未上报）。</summary>
        public double RemoteMemPercent = -1;
        /// <summary>对端 Host 上报的 GPU 占用率（-1=未上报/对端无计数器）。</summary>
        public double RemoteGpuPercent = -1;
    }

    /// <summary>操作机透明中继：上游 Host ↔ 本机 ↔ 下游 Sink（不全屏、不采集）。</summary>
    private sealed class RelaySession
    {
        public required string UpstreamHost;
        public Guid UpstreamSessionId;
        public required string DownstreamSink;
        public Guid DownstreamSessionId;
        public bool AudioSync;
        public bool RemoteControl;
    }

    private readonly ConnectionManager _connections;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ScreenExtendHostRequestResultPayload>>
        _hostRequestWait = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<RelayForwardHostRequestResultPayload>>
        _forwardHostRequestWait = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ScreenExtendFeatureResponsePayload>>
        _featureRequestWait = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SinkSession> _sinks = new(StringComparer.OrdinalIgnoreCase);
    private RelaySession? _relay;
    /// <summary>下游 Accept 载荷；null 表示拒绝/失败（须回传上游协商结果，不可只用 bool）。</summary>
    private TaskCompletionSource<ScreenExtendAcceptPayload?>? _relayDownstreamAccept;
    private Guid _relayPendingDownstreamSid;
    private string? _activeSinkPeer;
    private string? _hostPeer;
    private Guid _hostSessionId;
    private bool _hostAudioSync;
    private bool _hostRemoteControl;
    private bool _hostAudioSyncAllowed;
    private bool _hostRemoteControlAllowed;
    private bool _hostPrivacyShield;
    private int _hostPreferredWidth = 1920;
    private int _hostPreferredHeight = 1080;
    private int _hostFps = 12;
    private int _hostJpegQuality;
    private bool _hostCropBlackBars;
    /// <summary>Host 会话期间每 2s 上报一次本机 CPU（供播放器「系统性能」）。</summary>
    private Timer? _hostStatsTimer;
    private ScreenExtendVideoCodec _hostVideoCodec = ScreenExtendVideoCodec.Jpeg;
    private int _frameSeq;
    private int _sinkDropLogs;
    private int _audioSeq;
    private int _audioSendLoop;
    private readonly Channel<(byte[] Pcm, int SampleRate, int Channels, long CapturedUnixMs)> _audioOut =
        Channel.CreateUnbounded<(byte[] Pcm, int SampleRate, int Channels, long CapturedUnixMs)>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
    private bool _disposed;

    // 回控注入：收包线程只入队；移动只保留最新坐标，避免 UAC/管道慢注入时堆积数秒延迟
    private readonly object _reverseInjectGate = new();
    private ScreenExtendInputPayload? _pendingReverseMove;
    private readonly Queue<ScreenExtendInputPayload> _pendingReverseOther = new();
    private int _reverseInjectQueued;

    public ScreenExtendService(ConnectionManager connections)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _connections.MessageReceived += OnPeerMessage;
        _connections.PeerLinkChanged += OnPeerLinkChanged;
        BrowserHub.InputReceived += OnBrowserInput;
        BrowserHub.ClipboardFromBrowser += OnBrowserClipboard;
        BrowserHub.StatusMessage += Publish;
    }

    /// <summary>浏览器观众会话。网页网关把画面和回控接到这里。</summary>
    public BrowserProjectionHub BrowserHub { get; } = new();

    public bool IsBrowserHost
    {
        get
        {
            lock (_gate)
                return _hostPeer != null
                       && string.Equals(_hostPeer, BrowserProjectionHub.PeerName, StringComparison.Ordinal);
        }
    }

    /// <summary>Host 优先，否则为当前激活 Sink。</summary>
    public ScreenExtendRole Role { get; private set; }
    public string? Peer { get; private set; }
    public Guid SessionId { get; private set; }
    public bool IsActive => Role != ScreenExtendRole.None && !string.IsNullOrEmpty(Peer);
    /// <summary>本机正在作投影媒体中继（透明转发）。</summary>
    public bool IsRelaying
    {
        get { lock (_gate) return _relay != null; }
    }

    /// <summary>读取当前中继上下游对端（显示名/peer id）。</summary>
    public bool TryGetRelayPeers(out string upstreamHost, out string downstreamSink)
    {
        lock (_gate)
        {
            if (_relay == null)
            {
                upstreamHost = "";
                downstreamSink = "";
                return false;
            }

            upstreamHost = _relay.UpstreamHost;
            downstreamSink = _relay.DownstreamSink;
            return true;
        }
    }

    public Func<string, ScreenExtendOfferPayload, bool>? ShouldAcceptOffer { get; set; }
    public Func<(int Width, int Height, int ScalePercent)>? GetSinkDisplayInfo { get; set; }
    public Func<(int Width, int Height)>? GetSinkDisplaySize { get; set; }
    /// <summary>从机本机可解码编码。缺省仅 JPEG。</summary>
    public Func<ScreenExtendVideoCodecFlags>? GetSinkVideoCodecs { get; set; }
    /// <summary>主机本机可发送编码。缺省仅 JPEG。</summary>
    public Func<ScreenExtendVideoCodecFlags>? GetHostVideoCodecs { get; set; }

    public int PeerSinkWidth { get; private set; }
    public int PeerSinkHeight { get; private set; }
    public int PeerSinkScalePercent { get; private set; }

    public bool AudioSync { get; private set; }
    public bool RemoteControl { get; private set; }
    /// <summary>Host 会话协商后的发送编码。</summary>
    public ScreenExtendVideoCodec HostVideoCodec => _hostVideoCodec;

    public event Action? HostSessionReady;
    /// <summary>从机侧：某路会话已建立（peer）。</summary>
    public event Action<string>? SinkSessionReady;
    /// <summary>某路结束；peer 为空表示 Host 结束或全部清空。</summary>
    public event Action<string?>? SessionEnded;
    /// <summary>本机投影媒体中继建立或拆除（不全屏；供标题栏「正在中继」刷新）。</summary>
    public event Action? RelayChanged;
    /// <summary>从机收到一帧（载荷、宽、高、采集 UTC ms、peer、编码）。</summary>
    public event Action<ReadOnlyMemory<byte>, int, int, long, string, ScreenExtendVideoCodec>? FrameReceived;
    /// <summary>从机收到一块 PCM（含 peer 与采集 UTC 毫秒；旧包为 0）。</summary>
    public event Action<byte[], int, int, string, long>? AudioReceived;
    public event Action<ScreenExtendInputPayload>? ReverseInputReceived;
    public event Action<string>? StatusMessage;
    public event Action<string>? UserNotice;
    /// <summary>Host 侧：从机申请开启功能（peer, payload）。UI 应弹 Toast 并写入 Inbox。</summary>
    public event Action<string, ScreenExtendFeatureRequestPayload>? FeatureRequestReceived;
    /// <summary>任意侧会话状态变更（peer, state）；Sink 菜单与 Host 本地态共用。</summary>
    public event Action<string, ScreenExtendSessionStatePayload>? SessionStateChanged;
    /// <summary>声音同步开关变化后触发，供 AudioBridge 启停采集/播放。</summary>
    public event Action? AudioSyncChanged;
    /// <summary>远程控制开关变化后触发，供播放器附接/拆除键鼠捕获。</summary>
    public event Action? RemoteControlChanged;

    /// <summary>
    /// 投影回控剪贴板到达。参数：内联数据、是否来自从机（播放器）。
    /// 与穿边 <c>ClipboardInlineAnnounce</c> 无关。
    /// </summary>
    public event Action<Clipboard.ClipboardInlineData, bool>? ProjectionClipboardReceived;
    /// <summary>Host 隐私屏保开关变化（智能菜单热更）；参数为是否开启。</summary>
    public event Action<bool>? PrivacyHostShieldChanged;

    public Func<string, ScreenExtendHostRequestPayload, CancellationToken,
        Task<(bool Ok, string? Error)>>? OnHostRequestAsync { get; set; }

    /// <summary>
    /// Host 侧应用画面热更（分辨率/帧率/画质/去黑边）。
    /// 由 AppHost/Controller 设置 display 并 NotifyHostSessionReady；返回失败则 Ack 失败。
    /// </summary>
    public Func<ScreenExtendSettingsUpdatePayload, CancellationToken,
        Task<(bool Ok, string? Error)>>? OnApplySettingsAsync { get; set; }

    public IReadOnlyList<string> GetSinkPeers()
    {
        lock (_gate)
            return _sinks.Keys.ToList();
    }

    /// <summary>
    /// 从机侧用于设备管理「投影中」的对端名：媒体 peer + 可选 SourceHostPeer（经中继时为真实主机）。
    /// </summary>
    public IReadOnlyList<string> GetSinkProjectingPeers()
    {
        lock (_gate)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in _sinks.Values)
            {
                var peer = (s.Peer ?? "").Trim();
                if (peer.Length > 0) set.Add(peer);
                var source = (s.SourceHostPeer ?? "").Trim();
                if (source.Length > 0) set.Add(source);
            }

            return set.ToList();
        }
    }

    public bool IsSinkPeer(string? peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return false;
        lock (_gate)
            return TryFindSink_NoLock(peer, out _);
    }

    private bool TryFindSink_NoLock(string peer, out SinkSession sink)
    {
        if (_sinks.TryGetValue(peer, out sink!))
            return true;
        foreach (var s in _sinks.Values)
        {
            if (string.Equals(s.SourceHostPeer, peer, StringComparison.OrdinalIgnoreCase))
            {
                sink = s;
                return true;
            }
        }

        sink = null!;
        return false;
    }

    /// <summary>
    /// 读取某路投影的实时链路统计（播放端口径：收帧速率 / 帧率 / 画面尺寸 / 对端上报 CPU）。
    /// 数据按需折算，不额外起线程。
    /// </summary>
    public bool TryGetSinkStats(string peer, out ProjectionSinkStats stats)
    {
        if (string.IsNullOrWhiteSpace(peer))
        {
            stats = default!;
            return false;
        }

        lock (_gate)
        {
            if (!TryFindSink_NoLock(peer, out var s))
            {
                stats = default!;
                return false;
            }

            var now = Environment.TickCount64;
            if (s.StatStartTick == 0) s.StatStartTick = now;
            var elapsed = now - s.StatStartTick;
            if (elapsed >= 400)
            {
                var sec = elapsed / 1000.0;
                s.LastKbps = s.StatBytes * 8 / 1000.0 / sec;
                s.LastFps = s.StatFrames / sec;
                s.StatBytes = 0;
                s.StatFrames = 0;
                s.StatStartTick = now;
            }

            stats = new ProjectionSinkStats(
                Peer: s.Peer,
                SourceHostPeer: s.SourceHostPeer,
                SessionId: s.SessionId,
                Kbps: s.LastKbps,
                Fps: s.LastFps,
                TargetFps: s.Fps,
                Width: s.LastWidth,
                Height: s.LastHeight,
                CodecName: s.LastCodec,
                RemoteControl: s.RemoteControl,
                AudioSync: s.AudioSync,
                RemoteCpuPercent: s.RemoteCpuPercent,
                RemoteMemPercent: s.RemoteMemPercent,
                RemoteGpuPercent: s.RemoteGpuPercent,
                IsRelay: !string.IsNullOrWhiteSpace(s.SourceHostPeer));
            return true;
        }
    }

    public bool TryGetSinkSession(string peer, out bool audioSync, out bool remoteControl)
    {        lock (_gate)
        {
            if (_sinks.TryGetValue(peer, out var s))
            {
                audioSync = s.AudioSync;
                remoteControl = s.RemoteControl;
                return true;
            }
        }

        audioSync = false;
        remoteControl = false;
        return false;
    }

    /// <summary>读取某从机 Tab 的会话画面/功能状态（供智能菜单）。</summary>
    public bool TryGetSinkSessionState(string peer, out ScreenExtendSessionStatePayload state)
    {
        lock (_gate)
        {
            if (_sinks.TryGetValue(peer, out var s))
            {
                state = SnapshotSinkState_NoLock(s);
                return true;
            }
        }

        state = new ScreenExtendSessionStatePayload();
        return false;
    }

    /// <summary>Host 侧当前会话快照。</summary>
    public bool TryGetHostSessionState(out ScreenExtendSessionStatePayload state)
    {
        lock (_gate)
        {
            if (_hostPeer == null)
            {
                state = new ScreenExtendSessionStatePayload();
                return false;
            }

            state = SnapshotHostState_NoLock();
            return true;
        }
    }

    /// <summary>Host 在开投或热更前写入本机画面参数，便于 SessionState 广播。</summary>
    public void SetHostDisplayState(int width, int height, int fps, int jpegQuality, bool cropBlackBars)
    {
        lock (_gate)
        {
            if (width > 0) _hostPreferredWidth = width;
            if (height > 0) _hostPreferredHeight = height;
            if (fps > 0) _hostFps = fps;
            _hostJpegQuality = jpegQuality;
            _hostCropBlackBars = cropBlackBars;
        }
    }

    /// <summary>播放器切换激活 Tab。</summary>
    public void SetActiveSinkPeer(string? peer)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(peer) || !_sinks.ContainsKey(peer))
                return;
            _activeSinkPeer = peer;
            SyncPublic_NoLock();
        }
    }

    public void NotifyHostSessionReady()
    {
        if (Role != ScreenExtendRole.Host) return;
        try { HostSessionReady?.Invoke(); } catch { /* ignore */ }
    }

    /// <summary>
    /// Sink：向 Host 发送画面/已授权功能热更。
    /// 未授权开启声音/回控请改用 <see cref="RequestFeatureAsync"/>。
    /// </summary>
    public async Task<(bool Ok, string? Error)> SendSettingsUpdateAsync(
        string peer, ScreenExtendSettingsUpdatePayload update, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(peer) || update == null)
            return (false, "参数无效");

        Guid sid;
        bool audioAllowed, rcAllowed, audioOn, rcOn;
        lock (_gate)
        {
            if (!_sinks.TryGetValue(peer, out var s))
                return (false, "投影会话不存在");
            sid = s.SessionId;
            audioAllowed = s.AudioSyncAllowed;
            rcAllowed = s.RemoteControlAllowed;
            audioOn = s.AudioSync;
            rcOn = s.RemoteControl;
        }

        var flags = (ScreenExtendSettingsFlags)update.Flags;
        if ((flags & ScreenExtendSettingsFlags.AudioSync) != 0
            && update.AudioSync && !audioOn && !audioAllowed)
            return (false, "需要向对端申请同步声音");
        if ((flags & ScreenExtendSettingsFlags.RemoteControl) != 0
            && update.RemoteControl && !rcOn && !rcAllowed)
            return (false, "需要向对端申请远程控制");

        if (string.IsNullOrWhiteSpace(update.SessionId))
            update.SessionId = sid.ToString("D");

        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendSettingsUpdate,
                MessageCodec.JsonBytes(update)).ConfigureAwait(false);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>Sink：申请开启同步声音或远程控制，等待 Host 回复（最多 60s）。</summary>
    public async Task<(bool Ok, string? Error)> RequestFeatureAsync(
        string peer, int feature, string? message = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(peer))
            return (false, "未指定对端");
        if (feature is not (ScreenExtendFeatureKind.AudioSync or ScreenExtendFeatureKind.RemoteControl))
            return (false, "未知功能");

        Guid sid;
        lock (_gate)
        {
            if (!_sinks.TryGetValue(peer, out var s))
                return (false, "投影会话不存在");
            // 已开或已授权：无需申请
            if (feature == ScreenExtendFeatureKind.AudioSync && (s.AudioSync || s.AudioSyncAllowed))
                return (true, null);
            if (feature == ScreenExtendFeatureKind.RemoteControl && (s.RemoteControl || s.RemoteControlAllowed))
                return (true, null);
            sid = s.SessionId;
        }

        var req = new ScreenExtendFeatureRequestPayload
        {
            RequestId = Guid.NewGuid().ToString("N"),
            SessionId = sid.ToString("D"),
            Feature = feature,
            Message = message ?? (feature == ScreenExtendFeatureKind.AudioSync
                ? "申请同步声音"
                : "申请远程控制")
        };

        var tcs = new TaskCompletionSource<ScreenExtendFeatureResponsePayload>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _featureRequestWait[req.RequestId] = tcs;
        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendFeatureRequest,
                MessageCodec.JsonBytes(req)).ConfigureAwait(false);

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(60), ct))
                .ConfigureAwait(false);
            if (completed != tcs.Task)
                return (false, "对端未响应申请");

            var resp = await tcs.Task.ConfigureAwait(false);
            if (!resp.Accepted)
                return (false, string.IsNullOrWhiteSpace(resp.Reason) ? "对端已拒绝" : resp.Reason);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            _featureRequestWait.TryRemove(req.RequestId, out _);
        }
    }

    /// <summary>Host：同意或拒绝功能申请；同意后会话内立即启用。</summary>
    public async Task<(bool Ok, string? Error)> RespondFeatureAsync(
        string peer, string requestId, string sessionId, int feature, bool accepted,
        string? reason = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(peer) || string.IsNullOrWhiteSpace(requestId))
            return (false, "参数无效");

        if (accepted)
        {
            var (ok, err) = await ApplyFeatureEnableAsHostAsync(peer, sessionId, feature, ct)
                .ConfigureAwait(false);
            if (!ok) return (false, err);
        }

        var resp = new ScreenExtendFeatureResponsePayload
        {
            RequestId = requestId,
            SessionId = sessionId,
            Feature = feature,
            Accepted = accepted,
            Reason = reason
        };
        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendFeatureResponse,
                MessageCodec.JsonBytes(resp)).ConfigureAwait(false);
            if (accepted)
                await PushHostSessionStateAsync(peer).ConfigureAwait(false);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 投影会话期间从穿边拓扑摘除的对端。
    /// Host：仅排除当前推流目标（Sink）；本机仍可穿到布局中其它电脑。
    /// Sink：本机全屏收流，不向任何对端发起穿边。
    /// </summary>
    public bool IsExcludedFromEdgeCross(string? peerName)
    {
        if (!IsActive || string.IsNullOrWhiteSpace(peerName)) return false;
        if (Role == ScreenExtendRole.Sink)
            return true;
        return string.Equals(peerName, Peer, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 是否整机暂停 EasyMouse 贴边切换。
    /// 仅从机全屏收流时暂停；主机即使开了远程回控也只靠
    /// <see cref="IsExcludedFromEdgeCross"/> 摘除 Sink，避免误伤与其它布局机的穿边。
    /// </summary>
    public bool ShouldPauseLocalEasyMouse
    {
        get
        {
            lock (_gate)
                return _sinks.Count > 0;
        }
    }

    public bool CanSendReverseInput
    {
        get
        {
            lock (_gate)
            {
                if (_hostPeer != null) return false;
                if (string.IsNullOrEmpty(_activeSinkPeer)) return false;
                return _sinks.TryGetValue(_activeSinkPeer, out var s) && s.RemoteControl;
            }
        }
    }

    public Task SendReverseMoveAsync(double nx, double ny)
    {
        if (!TryBeginReverse(out var peer, out var sid)) return Task.CompletedTask;
        return ScreenExtendReverseInput.SendMoveAsync(_connections, peer, sid, nx, ny);
    }

    public Task SendReverseButtonAsync(double nx, double ny, int button, bool down)
    {
        if (!TryBeginReverse(out var peer, out var sid)) return Task.CompletedTask;
        return ScreenExtendReverseInput.SendButtonAsync(_connections, peer, sid, nx, ny, button, down);
    }

    public Task SendReverseWheelAsync(double nx, double ny, int delta, bool horizontal)
    {
        if (!TryBeginReverse(out var peer, out var sid)) return Task.CompletedTask;
        return ScreenExtendReverseInput.SendWheelAsync(_connections, peer, sid, nx, ny, delta, horizontal);
    }

    public Task SendReverseKeyAsync(ushort virtualKey, bool down, bool extended = false, string? text = null)
    {
        if (!TryBeginReverse(out var peer, out var sid)) return Task.CompletedTask;
        return ScreenExtendReverseInput.SendKeyAsync(_connections, peer, sid, virtualKey, down, extended, text);
    }

    /// <summary>
    /// 投影回控剪贴板：从机粘贴前推给主机，或主机复制后回传从机。
    /// </summary>
    public async Task SendProjectionClipboardAsync(Clipboard.ClipboardInlineData data, bool fromSink)
    {
        if (data == null || data.IsEmpty) return;
        string? peer;
        Guid sid;
        var browserOnly = false;
        lock (_gate)
        {
            if (fromSink)
            {
                if (_hostPeer != null
                    || string.IsNullOrEmpty(_activeSinkPeer)
                    || !_sinks.TryGetValue(_activeSinkPeer, out var s)
                    || !s.RemoteControl)
                    return;
                peer = _activeSinkPeer;
                sid = s.SessionId;
            }
            else
            {
                if (_hostPeer == null || !_hostRemoteControl) return;
                peer = _hostPeer;
                sid = _hostSessionId;
                browserOnly = string.Equals(_hostPeer, BrowserProjectionHub.PeerName, StringComparison.Ordinal);
            }
        }

        if (!fromSink)
            BrowserHub.OfferClipboard(data);

        if (browserOnly) return;

        try
        {
            var packed = data.Pack();
            if (packed.Length == 0) return;
            var payload = MessageCodec.JsonBytes(new ScreenExtendClipboardPayload
            {
                SessionId = sid.ToString("D"),
                FromSink = fromSink,
                PackedInlineBase64 = Convert.ToBase64String(packed)
            });
            await _connections.SendToAsync(peer, MessageType.ScreenExtendClipboard, payload)
                .ConfigureAwait(false);
        }
        catch
        {
            /* 剪贴板同步失败不拆会话 */
        }
    }

    /// <summary>
    /// 关闭回控/卸捕获时补发 KeyUp：会话仍在即可发，不要求 RemoteControl 仍为 true。
    /// </summary>
    public Task SendReverseKeyReleaseAsync(ushort virtualKey, bool extended = false)
    {
        if (!TryBeginReverseRelease(out var peer, out var sid)) return Task.CompletedTask;
        return ScreenExtendReverseInput.SendKeyAsync(_connections, peer, sid, virtualKey, down: false, extended, text: null);
    }

    private bool TryBeginReverse(out string peer, out Guid sid)
    {
        lock (_gate)
        {
            if (_hostPeer != null
                || string.IsNullOrEmpty(_activeSinkPeer)
                || !_sinks.TryGetValue(_activeSinkPeer, out var s)
                || !s.RemoteControl)
            {
                peer = "";
                sid = Guid.Empty;
                return false;
            }

            peer = _activeSinkPeer;
            sid = s.SessionId;
            return true;
        }
    }

    private bool TryBeginReverseRelease(out string peer, out Guid sid)
    {
        lock (_gate)
        {
            if (_hostPeer != null
                || string.IsNullOrEmpty(_activeSinkPeer)
                || !_sinks.TryGetValue(_activeSinkPeer, out var s))
            {
                peer = "";
                sid = Guid.Empty;
                return false;
            }

            peer = _activeSinkPeer;
            sid = s.SessionId;
            return true;
        }
    }

    public async Task<(bool Ok, string? Error)> RequestPeerBecomeHostAsync(
        string remotePeer,
        string? sinkPeer = null,
        int preferredWidth = 1920,
        int preferredHeight = 1080,
        int fps = 12,
        bool audioSync = false,
        bool remoteControl = true,
        int jpegQuality = 0,
        string? relayPeer = null,
        bool privacyHostShield = false,
        int privacyHostShieldStyle = 0,
        TimeSpan? timeout = null,
        CancellationToken ct = default,
        bool allowRelayNodeForward = true)
    {
        if (string.IsNullOrWhiteSpace(remotePeer))
            return (false, "未指定远程电脑");

        privacyHostShieldStyle = PrivacyHostShieldStyles.Clamp(privacyHostShieldStyle);

        // 经中继节点代注册的设备：本机常无直连/信令隧道，改由布局中继节点代发 HostRequest
        if (!_connections.IsPeerReachable(remotePeer))
        {
            if (allowRelayNodeForward)
            {
                var node = _connections.FindRelayNodeForServicePeer(remotePeer);
                if (!string.IsNullOrWhiteSpace(node) && _connections.IsPeerReachable(node))
                {
                    return await RequestPeerBecomeHostViaRelayNodeAsync(
                        node!, remotePeer, sinkPeer, preferredWidth, preferredHeight, fps,
                        audioSync, remoteControl, jpegQuality, relayPeer, privacyHostShield,
                        privacyHostShieldStyle, timeout, ct).ConfigureAwait(false);
                }
            }

            return (false, "远程电脑未连接");
        }

        lock (_gate)
        {
            if (_hostPeer != null)
                return (false, ScreenExtendConflict.DescribeLocalBusy(ScreenExtendRole.Host, _hostPeer));
            if (_relay != null)
                return (false, "本机正在中继投影，请先结束");
        }

        var sink = string.IsNullOrWhiteSpace(sinkPeer)
            ? LocalPeerIdentity.MachineName
            : sinkPeer.Trim();
        var relay = string.IsNullOrWhiteSpace(relayPeer) ? null : relayPeer.Trim();
        if (relay != null
            && string.Equals(relay, sink, StringComparison.OrdinalIgnoreCase))
            relay = null; // Sink 即中继机 → 直连

        var requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<ScreenExtendHostRequestResultPayload>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _hostRequestWait[requestId] = tcs;

        TaskCompletionSource<bool>? sinkReady = null;
        Action<string>? onSinkReady = null;
        var localIsSink = string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase)
                          && relay == null;
        if (localIsSink)
        {
            // 同对端已有从机：替换该路；其它从机保留（多 Tab）
            if (IsSinkPeer(remotePeer))
            {
                try { await StopSessionAsync(remotePeer, "reproject").ConfigureAwait(false); }
                catch { /* ignore */ }
            }

            sinkReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            onSinkReady = peer =>
            {
                if (string.Equals(peer, remotePeer, StringComparison.OrdinalIgnoreCase))
                    sinkReady.TrySetResult(true);
            };
            SinkSessionReady += onSinkReady;
        }

        try
        {
            var req = new ScreenExtendHostRequestPayload
            {
                RequestId = requestId,
                SinkPeer = sink,
                RelayPeer = relay,
                PreferredWidth = preferredWidth,
                PreferredHeight = preferredHeight,
                Fps = fps,
                JpegQuality = jpegQuality,
                AudioSync = audioSync,
                RemoteControl = remoteControl,
                PrivacyHostShield = privacyHostShield,
                PrivacyHostShieldStyle = privacyHostShieldStyle,
                Stop = false
            };
            if (!await _connections.SendToAsync(remotePeer, MessageType.ScreenExtendHostRequest,
                    MessageCodec.JsonBytes(req)).ConfigureAwait(false))
                return (false, "无法向远程发送投影请求（控制连接不可用）");

            var resultTask = tcs.Task;
            var delayTask = Task.Delay(timeout ?? TimeSpan.FromSeconds(25), CancellationToken.None);
            var completed = await Task.WhenAny(resultTask, delayTask).ConfigureAwait(false);
            if (completed != resultTask)
                return (false, "等待远程开始投影超时（请确认对端已更新并支持远程投影）");

            var result = await resultTask.ConfigureAwait(false);
            if (!result.Ok)
                return (false, string.IsNullOrWhiteSpace(result.Error) ? "远程拒绝投影" : result.Error);

            if (sinkReady != null)
            {
                if (sinkReady.Task.IsCompletedSuccessfully
                    || await WaitTaskNoCancelAsync(sinkReady.Task, TimeSpan.FromSeconds(15)).ConfigureAwait(false))
                    return (true, null);

                return (false, "远程已应答，但本机未收到投影画面会话");
            }

            return (true, null);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            return (false, "等待远程开始投影超时（请确认对端已更新并支持远程投影）");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            _hostRequestWait.TryRemove(requestId, out _);
            if (onSinkReady != null)
                SinkSessionReady -= onSinkReady;
        }
    }

    /// <summary>
    /// 本机无法直连代注册 Host 时，请布局中继节点代发 HostRequest（节点侧可局域网连通）。
    /// </summary>
    private async Task<(bool Ok, string? Error)> RequestPeerBecomeHostViaRelayNodeAsync(
        string nodePeer,
        string remotePeer,
        string? sinkPeer,
        int preferredWidth,
        int preferredHeight,
        int fps,
        bool audioSync,
        bool remoteControl,
        int jpegQuality,
        string? relayPeer,
        bool privacyHostShield,
        int privacyHostShieldStyle,
        TimeSpan? timeout,
        CancellationToken ct)
    {
        privacyHostShieldStyle = PrivacyHostShieldStyles.Clamp(privacyHostShieldStyle);
        lock (_gate)
        {
            if (_hostPeer != null)
                return (false, ScreenExtendConflict.DescribeLocalBusy(ScreenExtendRole.Host, _hostPeer));
            if (_relay != null)
                return (false, "本机正在中继投影，请先结束");
        }

        var sink = string.IsNullOrWhiteSpace(sinkPeer)
            ? LocalPeerIdentity.MachineName
            : sinkPeer.Trim();
        var relay = string.IsNullOrWhiteSpace(relayPeer) ? null : relayPeer.Trim();
        if (relay != null
            && string.Equals(relay, sink, StringComparison.OrdinalIgnoreCase))
            relay = null;

        // Host 在节点侧代注册，通常打不到操作机；「经本机中继」或投到本机时，媒体改经节点转发
        var localMachine = LocalPeerIdentity.MachineName;
        var localIsSink = string.Equals(sink, localMachine, StringComparison.OrdinalIgnoreCase);
        var localWasRelay = relay != null
            && string.Equals(relay, localMachine, StringComparison.OrdinalIgnoreCase);
        if (localIsSink || localWasRelay)
            relay = nodePeer.Trim();
        if (relay != null
            && string.Equals(relay, sink, StringComparison.OrdinalIgnoreCase))
            relay = null;

        var requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<RelayForwardHostRequestResultPayload>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _forwardHostRequestWait[requestId] = tcs;

        TaskCompletionSource<bool>? sinkReady = null;
        Action<string>? onSinkReady = null;
        // 投到本机时画面经节点到达，Sink 会话 peer 为节点机名
        if (localIsSink)
        {
            var expectPeer = relay ?? remotePeer;
            sinkReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            onSinkReady = peer =>
            {
                if (string.Equals(peer, expectPeer, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(peer, nodePeer, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(peer, remotePeer, StringComparison.OrdinalIgnoreCase))
                    sinkReady.TrySetResult(true);
            };
            SinkSessionReady += onSinkReady;
        }

        try
        {
            StatusMessage?.Invoke($"经中继节点「{nodePeer}」代连 {remotePeer}…");
            var fwd = new RelayForwardHostRequestPayload
            {
                RequestId = requestId,
                TargetPeer = remotePeer.Trim(),
                SinkPeer = sink,
                RelayPeer = relay,
                PreferredWidth = preferredWidth,
                PreferredHeight = preferredHeight,
                Fps = fps,
                JpegQuality = jpegQuality,
                AudioSync = audioSync,
                RemoteControl = remoteControl,
                PrivacyHostShield = privacyHostShield,
                PrivacyHostShieldStyle = privacyHostShieldStyle
            };
            if (!await _connections.SendToAsync(nodePeer, MessageType.RelayForwardHostRequest,
                    MessageCodec.JsonBytes(fwd)).ConfigureAwait(false))
                return (false, $"无法经中继节点「{nodePeer}」代发投影请求");

            var resultTask = tcs.Task;
            var delayTask = Task.Delay(timeout ?? TimeSpan.FromSeconds(30), CancellationToken.None);
            var completed = await Task.WhenAny(resultTask, delayTask).ConfigureAwait(false);
            if (completed != resultTask)
                return (false, "等待中继节点代发投影超时");

            var result = await resultTask.ConfigureAwait(false);
            if (!result.Ok)
                return (false, string.IsNullOrWhiteSpace(result.Error) ? "中继节点代发投影失败" : result.Error);

            if (sinkReady != null)
            {
                if (sinkReady.Task.IsCompletedSuccessfully
                    || await WaitTaskNoCancelAsync(sinkReady.Task, TimeSpan.FromSeconds(15)).ConfigureAwait(false))
                    return (true, null);

                return (false, "远程已应答，但本机未收到投影画面会话");
            }

            return (true, null);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            return (false, "等待中继节点代发投影超时");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            _forwardHostRequestWait.TryRemove(requestId, out _);
            if (onSinkReady != null)
                SinkSessionReady -= onSinkReady;
        }
    }

    private static async Task<bool> WaitTaskNoCancelAsync(Task task, TimeSpan timeout)
    {
        if (task.IsCompletedSuccessfully) return true;
        if (task.IsCompleted) return task.IsCompletedSuccessfully;
        var delay = Task.Delay(timeout, CancellationToken.None);
        var done = await Task.WhenAny(task, delay).ConfigureAwait(false);
        return done == task && task.IsCompletedSuccessfully;
    }

    public async Task RequestPeerEndHostAsync(string remotePeer, string? sinkPeer = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(remotePeer) || !_connections.IsPeerReachable(remotePeer))
            return;
        var req = new ScreenExtendHostRequestPayload
        {
            RequestId = Guid.NewGuid().ToString("N"),
            SinkPeer = string.IsNullOrWhiteSpace(sinkPeer)
                ? LocalPeerIdentity.MachineName
                : sinkPeer.Trim(),
            Stop = true
        };
        try
        {
            await _connections.SendToAsync(remotePeer, MessageType.ScreenExtendHostRequest,
                MessageCodec.JsonBytes(req)).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// 本机作浏览器投影 Host。不向对端发 Offer。
    /// 若已在向电脑投影，则把浏览器观众挂到同一路采集。
    /// </summary>
    public (bool Ok, string? Error) StartBrowserHost(
        int preferredWidth = 1920, int preferredHeight = 1080, int fps = 12,
        bool audioSync = false, bool remoteControl = false, string? securityKey = null)
    {
        if (string.IsNullOrWhiteSpace(securityKey))
            return (false, "请先设置安全密码，浏览器观看必须输入安全密码");

        var attached = false;
        lock (_gate)
        {
            if (_relay != null)
                return (false, "本机正在中继投影，请先结束");
            if (_sinks.Count > 0)
                return (false, ScreenExtendConflict.DescribeLocalBusy(ScreenExtendRole.Sink, _activeSinkPeer));
            if (_hostPeer != null
                && !string.Equals(_hostPeer, BrowserProjectionHub.PeerName, StringComparison.Ordinal))
            {
                attached = true;
            }
            else if (_hostPeer != null)
            {
                return (true, null);
            }
            else
            {
                _hostPeer = BrowserProjectionHub.PeerName;
                _hostSessionId = Guid.NewGuid();
                _hostAudioSync = audioSync;
                _hostRemoteControl = remoteControl;
                _hostAudioSyncAllowed = audioSync;
                _hostRemoteControlAllowed = remoteControl;
                _hostPrivacyShield = false;
                _hostPreferredWidth = preferredWidth > 0 ? preferredWidth : 1920;
                _hostPreferredHeight = preferredHeight > 0 ? preferredHeight : 1080;
                _hostFps = fps > 0 ? fps : 12;
                _hostVideoCodec = PickBrowserCodec_NoLock();
                _frameSeq = 0;
                _audioSeq = 0;
                StartHostStatsTimer_NoLock();
                SyncPublic_NoLock();
            }
        }

        BrowserHub.Configure(securityKey, attached ? RemoteControl || remoteControl : remoteControl,
            attached ? AudioSync || audioSync : audioSync, remoteControl || (attached && RemoteControl));

        if (!attached)
        {
            Publish($"投影：浏览器投影已开启（{_hostVideoCodec}）");
            try { HostSessionReady?.Invoke(); } catch { /* ignore */ }
            _ = WatchFirstHostFrameAsync(SessionId);
        }
        else
        {
            Publish("投影：浏览器观众已挂到当前采集");
        }

        return (true, null);
    }

    public void SetHostVideoCodec(ScreenExtendVideoCodec codec)
    {
        lock (_gate) _hostVideoCodec = codec;
    }

    /// <summary>浏览器不支持 H.264 时，仅浏览器独占会话改回 JPEG 并重拉采集。</summary>
    public void SwitchBrowserHostToJpeg()
    {
        if (!IsBrowserHost) return;
        BrowserHub.RequestJpeg();
        SetHostVideoCodec(ScreenExtendVideoCodec.Jpeg);
        NotifyHostSessionReady();
    }

    private ScreenExtendVideoCodec PickBrowserCodec_NoLock()
    {
        if (BrowserHub.PreferJpeg) return ScreenExtendVideoCodec.Jpeg;
        try
        {
            var caps = GetHostVideoCodecs?.Invoke() ?? ScreenExtendVideoCodecFlags.Jpeg;
            if ((caps & ScreenExtendVideoCodecFlags.H264) != 0)
                return ScreenExtendVideoCodec.H264;
        }
        catch { /* jpeg */ }

        return ScreenExtendVideoCodec.Jpeg;
    }

    public void AcceptBrowserInput(ScreenExtendInputPayload input)
        => OnBrowserInput(input);

    /// <summary>浏览器观众改画面或已授权功能。无对端会话，直接在主机侧热更。</summary>
    public async Task<(bool Ok, string? Error)> ApplyBrowserSettingsAsync(
        ScreenExtendSettingsUpdatePayload update, CancellationToken ct = default)
    {
        if (update == null)
            return (false, "参数无效");
        if (!BrowserHub.IsPublishing)
            return (false, "浏览器投影未开启");

        Guid sid;
        lock (_gate)
        {
            if (_hostPeer == null)
                return (false, "本机不是投影主机");
            sid = _hostSessionId;
        }

        if (string.IsNullOrWhiteSpace(update.SessionId))
            update.SessionId = sid.ToString("D");

        var flags = (ScreenExtendSettingsFlags)update.Flags;
        var (ok, error) = await ApplySettingsAsHostAsync(
            BrowserProjectionHub.PeerName, update, flags, ct).ConfigureAwait(false);
        if (ok)
        {
            BrowserHub.SetFeatures(RemoteControl, AudioSync, RemoteControl);
            try { SessionStateChanged?.Invoke(BrowserProjectionHub.PeerName, SnapshotHostStateSafe()); }
            catch { /* ignore */ }
        }

        return (ok, error);
    }

    private ScreenExtendSessionStatePayload SnapshotHostStateSafe()
    {
        lock (_gate) return SnapshotHostState_NoLock();
    }

    private void OnBrowserInput(ScreenExtendInputPayload input)
    {
        if (input == null) return;
        lock (_gate)
        {
            if (_hostPeer == null || !_hostRemoteControl) return;
            input.SessionId = _hostSessionId.ToString("D");
        }

        EnqueueReverseInput(input);
    }

    private void OnBrowserClipboard(FlyScreen.Services.Clipboard.ClipboardInlineData data)
    {
        if (data == null || data.IsEmpty) return;
        lock (_gate)
        {
            if (_hostPeer == null || !_hostRemoteControl) return;
        }

        try { ProjectionClipboardReceived?.Invoke(data, true); } catch { /* ignore */ }
    }

    public async Task<(bool Ok, string? Error)> StartHostAsync(string peer,
        int preferredWidth = 1920, int preferredHeight = 1080, int fps = 12,
        bool audioSync = false,
        bool remoteControl = false,
        CancellationToken ct = default,
        bool waitForAccept = false,
        string? finalSinkPeer = null)
    {
        if (string.IsNullOrWhiteSpace(peer))
            return (false, "未指定对端");
        lock (_gate)
        {
            if (_relay != null)
                return (false, "本机正在中继投影，请先结束");
            if (_hostPeer != null || _sinks.Count > 0)
                return (false, ScreenExtendConflict.DescribeLocalBusy(
                    _hostPeer != null ? ScreenExtendRole.Host : ScreenExtendRole.Sink,
                    _hostPeer ?? _activeSinkPeer));
        }

        var finalSink = string.IsNullOrWhiteSpace(finalSinkPeer) ? null : finalSinkPeer.Trim();
        if (finalSink != null
            && string.Equals(finalSink, peer, StringComparison.OrdinalIgnoreCase))
            finalSink = null;

        // 看对端自身 Caps，勿用 PeerSupports/Intersect（手机无 Sink 会把电脑 Sink 交掉）
        // 中继机（peer）须能收 Offer；最终 Sink 由中继再校验
        if (!_connections.PeerAdvertises(peer, PeerCaps.ScreenExtendSink)
            && !ScreenExtendTargets.IsEligiblePeer(_connections, peer)
            && finalSink == null)
            return (false, "对端不支持投影接收");
        if (finalSink != null
            && !_connections.PeerAdvertises(peer, PeerCaps.ScreenExtendSink)
            && !ScreenExtendTargets.IsEligiblePeer(_connections, peer))
        {
            // 中继机至少要能处理 Offer（有 ScreenExtend 能力的桌面端均可）
            var info = _connections.GetPeerRemoteInfo(peer);
            var dc = info?.DeviceClass;
            if (string.Equals(dc, PeerDeviceClass.Phone, StringComparison.OrdinalIgnoreCase)
                || string.Equals(dc, PeerDeviceClass.Tablet, StringComparison.OrdinalIgnoreCase))
                return (false, "中继端不支持投影转发");
        }
        if (!_connections.IsPeerReachable(peer))
            return (false, "对端未连接");

        var sessionId = Guid.NewGuid();
        lock (_gate)
        {
            if (_relay != null || _hostPeer != null || _sinks.Count > 0)
                return (false, ScreenExtendConflict.DescribeLocalBusy(
                    _hostPeer != null ? ScreenExtendRole.Host : ScreenExtendRole.Sink,
                    _hostPeer ?? _activeSinkPeer));
            _hostPeer = peer;
            _hostSessionId = sessionId;
            _hostAudioSync = audioSync;
            _hostRemoteControl = remoteControl;
            // 开投时勾选即视为已授权，会话内可直接开关
            _hostAudioSyncAllowed = audioSync;
            _hostRemoteControlAllowed = remoteControl;
            // 隐私屏由 HostRequest / 智能菜单另设；开投时先清
            _hostPrivacyShield = false;
            _hostPreferredWidth = preferredWidth > 0 ? preferredWidth : 1920;
            _hostPreferredHeight = preferredHeight > 0 ? preferredHeight : 1080;
            _hostFps = fps > 0 ? fps : 12;
            _hostVideoCodec = ScreenExtendVideoCodec.Jpeg;
            _frameSeq = 0;
            _audioSeq = 0;
            StartHostStatsTimer_NoLock();
            SyncPublic_NoLock();
        }

        var hostCaps = ScreenExtendVideoCodecFlags.Jpeg;
        try
        {
            var caps = GetHostVideoCodecs?.Invoke() ?? ScreenExtendVideoCodecFlags.Jpeg;
            if (caps == ScreenExtendVideoCodecFlags.None)
                caps = ScreenExtendVideoCodecFlags.Jpeg;
            hostCaps = caps | ScreenExtendVideoCodecFlags.Jpeg;
        }
        catch { /* jpeg only */ }

        var offer = new ScreenExtendOfferPayload
        {
            SessionId = sessionId.ToString("D"),
            PreferredWidth = preferredWidth,
            PreferredHeight = preferredHeight,
            Fps = fps,
            JpegQuality = _hostJpegQuality,
            AudioSync = audioSync,
            RemoteControl = remoteControl,
            CropBlackBars = _hostCropBlackBars,
            VideoCodecs = (int)hostCaps,
            FinalSinkPeer = finalSink
        };

        TaskCompletionSource<bool>? acceptTcs = null;
        Action? onHostReady = null;
        if (waitForAccept)
        {
            acceptTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            onHostReady = () => acceptTcs.TrySetResult(true);
            HostSessionReady += onHostReady;
        }

        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendOffer,
                MessageCodec.JsonBytes(offer)).ConfigureAwait(false);
            Publish($"投影：已向 {peer} 发起");

            if (acceptTcs != null)
            {
                if (!await WaitTaskNoCancelAsync(acceptTcs.Task, TimeSpan.FromSeconds(15)).ConfigureAwait(false))
                {
                    ClearHostLocal();
                    return (false, "对端未接受投影会话");
                }
            }

            return (true, null);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            ClearHostLocal();
            return (false, "对端未接受投影会话");
        }
        catch (Exception ex)
        {
            ClearHostLocal();
            return (false, ex.Message);
        }
        finally
        {
            if (onHostReady != null)
                HostSessionReady -= onHostReady;
        }
    }

    /// <summary>停止指定从机一路；若 peer 为空或为本机 Host 对端则停 Host。</summary>
    public async Task StopSessionAsync(string? peer, string reason = "stopped", CancellationToken ct = default)
    {
        string? targetPeer;
        Guid sid;
        var isHost = false;
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(peer)
                && _hostPeer != null
                && string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase))
            {
                isHost = true;
                targetPeer = _hostPeer;
                sid = _hostSessionId;
            }
            else if (!string.IsNullOrWhiteSpace(peer)
                     && TryFindSink_NoLock(peer, out var sink))
            {
                targetPeer = sink.Peer;
                sid = sink.SessionId;
            }
            else if (_hostPeer != null && string.IsNullOrWhiteSpace(peer))
            {
                isHost = true;
                targetPeer = _hostPeer;
                sid = _hostSessionId;
            }
            else
                return;
        }

        if (!string.Equals(targetPeer, BrowserProjectionHub.PeerName, StringComparison.Ordinal))
            await SendStopAsync(targetPeer!, sid, reason).ConfigureAwait(false);

        if (isHost)
            EndHostLocal(targetPeer!, reason);
        else
            EndSinkLocal(targetPeer!, reason);
    }

    /// <summary>停止全部（Host + 所有 Sink + 中继）。</summary>
    public async Task StopAsync(string reason = "stopped", CancellationToken ct = default)
    {
        if (IsRelaying)
            await TearDownRelayAsync(reason).ConfigureAwait(false);

        List<(string Peer, Guid Sid, bool Host)> targets;
        lock (_gate)
        {
            targets = new List<(string, Guid, bool)>();
            if (_hostPeer != null)
                targets.Add((_hostPeer, _hostSessionId, true));
            foreach (var s in _sinks.Values)
                targets.Add((s.Peer, s.SessionId, false));
        }

        if (targets.Count == 0) return;

        foreach (var t in targets)
        {
            if (string.Equals(t.Peer, BrowserProjectionHub.PeerName, StringComparison.Ordinal))
                continue;
            try { await SendStopAsync(t.Peer, t.Sid, reason).ConfigureAwait(false); }
            catch { /* ignore */ }
        }

        List<string> endedPeers;
        lock (_gate)
        {
            endedPeers = _sinks.Keys.ToList();
            if (_hostPeer != null)
                endedPeers.Insert(0, _hostPeer);
            ResetAll_NoLock();
        }

        BrowserHub.Stop();

        if (endedPeers.Count == 0)
        {
            FinishSession(null, reason);
            return;
        }

        foreach (var p in endedPeers)
            FinishSession(p, reason);
    }

    private async Task SendStopAsync(string peer, Guid sid, string reason)
    {
        try
        {
            var stop = new ScreenExtendStopPayload { SessionId = sid.ToString("D"), Reason = reason };
            var bytes = MessageCodec.JsonBytes(stop);
            await _connections.SendToAsync(peer, MessageType.ScreenExtendStop, bytes).ConfigureAwait(false);
            await _connections.SendOnBulkAsync(peer, MessageType.ScreenExtendStop, bytes).ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }

    public Task SendFrameAsync(ReadOnlyMemory<byte> jpeg, int width, int height, CancellationToken ct = default)
        => SendFrameAsync(jpeg, width, height, capturedUnixMs: 0, ScreenExtendVideoCodec.Jpeg, ct);

    public Task SendFrameAsync(ReadOnlyMemory<byte> body, int width, int height, long capturedUnixMs,
        CancellationToken ct = default)
        => SendFrameAsync(body, width, height, capturedUnixMs, ScreenExtendVideoCodec.Jpeg, ct);

    public Task SendFrameAsync(ReadOnlyMemory<byte> body, int width, int height, long capturedUnixMs,
        ScreenExtendVideoCodec codec, CancellationToken ct = default)
    {
        string? peer;
        Guid sid;
        int seq;
        var browserOnly = false;
        lock (_gate)
        {
            if (_hostPeer == null) return Task.CompletedTask;
            peer = _hostPeer;
            sid = _hostSessionId;
            seq = ++_frameSeq;
            browserOnly = string.Equals(_hostPeer, BrowserProjectionHub.PeerName, StringComparison.Ordinal);
        }

        if (BrowserHub.IsPublishing)
            BrowserHub.OfferFrame(body, width, height, capturedUnixMs, codec);

        if (browserOnly)
        {
            if (seq == 1)
            {
                var key = codec == ScreenExtendVideoCodec.H264
                          && ScreenExtendFrameCodec.IsH264KeyAccessUnit(body.Span);
                Publish($"投影：已送出首帧 {width}x{height}（{codec}，{body.Length} B"
                        + (codec == ScreenExtendVideoCodec.H264 ? (key ? "，关键帧" : "，非关键帧") : "")
                        + $"）→ {peer}");
            }

            return Task.CompletedTask;
        }

        var payload = ScreenExtendFrameCodec.Encode(sid, width, height, seq, body.Span, capturedUnixMs, codec);
        try
        {
            var sent = _connections.SendLatest(peer!, MessageType.ScreenExtendFrame, payload);
            if (seq == 1)
            {
                var key = codec == ScreenExtendVideoCodec.H264
                          && ScreenExtendFrameCodec.IsH264KeyAccessUnit(body.Span);
                Publish($"投影：已送出首帧 {width}x{height}（{codec}，{body.Length} B"
                        + (codec == ScreenExtendVideoCodec.H264 ? (key ? "，关键帧" : "，非关键帧") : "")
                        + (sent ? "" : "，发送失败") + $"）→ {peer}");
            }
            else if (!sent && seq <= 3)
                Publish($"投影：向 {peer} 发送画面失败（链路不可用）");
        }
        catch
        {
            // ignore
        }

        return Task.CompletedTask;
    }

    public void PostAudio(byte[] pcm, int sampleRate, int channels)
    {
        if (pcm.Length == 0 || sampleRate <= 0 || channels <= 0) return;
        // 采集线程只入队。并发发送会让后一包先到，对端按序号丢掉前一包，听感就是杂音。
        _audioOut.Writer.TryWrite((pcm, sampleRate, channels, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        EnsureAudioSendLoop();
    }

    private void EnsureAudioSendLoop()
    {
        if (Interlocked.CompareExchange(ref _audioSendLoop, 1, 0) != 0) return;
        _ = Task.Run(AudioSendLoopAsync);
    }

    private async Task AudioSendLoopAsync()
    {
        try
        {
            while (await _audioOut.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_audioOut.Reader.TryRead(out var item))
                    await SendAudioAsync(item.Pcm, item.SampleRate, item.Channels, item.CapturedUnixMs)
                        .ConfigureAwait(false);
            }
        }
        catch
        {
            // ignore
        }
        finally
        {
            Interlocked.Exchange(ref _audioSendLoop, 0);
            if (_audioOut.Reader.TryPeek(out _))
                EnsureAudioSendLoop();
        }
    }

    private async Task SendAudioAsync(byte[] pcm, int sampleRate, int channels, long capturedUnixMs)
    {
        try
        {
            string? peer;
            Guid sid;
            int seq;
            var browserOnly = false;
            lock (_gate)
            {
                if (_hostPeer == null || !_hostAudioSync) return;
                peer = _hostPeer;
                sid = _hostSessionId;
                seq = ++_audioSeq;
                browserOnly = string.Equals(_hostPeer, BrowserProjectionHub.PeerName, StringComparison.Ordinal);
            }

            BrowserHub.OfferAudio(pcm, sampleRate, channels);
            if (browserOnly) return;

            // 带时间戳的头只发给已宣告独立声音通道的对端；旧端仍收 28 字节头。
            var captured = _connections.PeerAdvertisesAudioChannel(peer!)
                ? (capturedUnixMs > 0 ? capturedUnixMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                : 0;
            var payload = ScreenExtendAudioCodec.Encode(sid, sampleRate, channels, seq, pcm, captured);
            while (true)
            {
                lock (_gate)
                {
                    if (_hostPeer == null || !_hostAudioSync) return;
                    if (!string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase)) return;
                    if (_hostSessionId != sid) return;
                }

                if (await _connections.SendToAsync(peer!, MessageType.ScreenExtendAudio, payload)
                        .ConfigureAwait(false))
                    return;
                await Task.Delay(50).ConfigureAwait(false);
            }
        }
        catch
        {
            // ignore
        }
    }

    private void OnPeerMessage(string peer, NetMessage msg)
    {
        switch (msg.Type)
        {
            case MessageType.ScreenExtendOffer:
                _ = HandleOfferAsync(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendAccept:
                HandleAccept(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendReject:
                HandleReject(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendStop:
                HandleStop(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendFrame:
                HandleFrame(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendAudio:
                HandleAudio(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendInput:
                HandleReverseInput(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendHostRequest:
                _ = HandleHostRequestAsync(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendHostRequestResult:
                HandleHostRequestResult(msg.Payload);
                break;
            case MessageType.ScreenExtendSettingsUpdate:
                _ = HandleSettingsUpdateAsync(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendSettingsAck:
                HandleSettingsAck(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendFeatureRequest:
                HandleFeatureRequest(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendFeatureResponse:
                HandleFeatureResponse(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendSessionState:
                HandleSessionState(peer, msg.Payload);
                break;
            case MessageType.ScreenExtendClipboard:
                HandleProjectionClipboard(peer, msg.Payload);
                break;
            case MessageType.RelayForwardHostRequest:
                _ = HandleRelayForwardHostRequestAsync(peer, msg.Payload);
                break;
            case MessageType.RelayForwardHostRequestResult:
                HandleRelayForwardHostRequestResult(msg.Payload);
                break;
        }
    }

    private async Task HandleRelayForwardHostRequestAsync(string fromOperator, byte[] payload)
    {
        var req = MessageCodec.DecodeJson<RelayForwardHostRequestPayload>(payload);
        if (req == null || string.IsNullOrWhiteSpace(req.RequestId)
            || string.IsNullOrWhiteSpace(req.TargetPeer))
            return;

        var target = req.TargetPeer.Trim();
        string? error = null;
        var ok = false;
        try
        {
            try { await _connections.EnsureAdHocPeerAsync(target).ConfigureAwait(false); }
            catch { /* ignore */ }

            if (!_connections.IsPeerReachable(target))
            {
                error = $"中继节点无法连通「{target}」";
            }
            else
            {
                var (hostOk, hostErr) = await RequestPeerBecomeHostAsync(
                    target,
                    req.SinkPeer,
                    preferredWidth: req.PreferredWidth,
                    preferredHeight: req.PreferredHeight,
                    fps: req.Fps,
                    audioSync: req.AudioSync,
                    remoteControl: req.RemoteControl,
                    jpegQuality: req.JpegQuality,
                    relayPeer: req.RelayPeer,
                    privacyHostShield: req.PrivacyHostShield,
                    privacyHostShieldStyle: req.PrivacyHostShieldStyle,
                    timeout: TimeSpan.FromSeconds(25),
                    allowRelayNodeForward: false).ConfigureAwait(false);
                ok = hostOk;
                error = hostErr;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        try
        {
            await _connections.SendToAsync(fromOperator, MessageType.RelayForwardHostRequestResult,
                MessageCodec.JsonBytes(new RelayForwardHostRequestResultPayload
                {
                    RequestId = req.RequestId,
                    Ok = ok,
                    Error = error
                })).ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }

    private void HandleRelayForwardHostRequestResult(byte[] payload)
    {
        var result = MessageCodec.DecodeJson<RelayForwardHostRequestResultPayload>(payload);
        if (result == null || string.IsNullOrWhiteSpace(result.RequestId)) return;
        if (_forwardHostRequestWait.TryRemove(result.RequestId, out var tcs))
            tcs.TrySetResult(result);
    }

    private async Task HandleHostRequestAsync(string fromPeer, byte[] payload)
    {
        var req = MessageCodec.DecodeJson<ScreenExtendHostRequestPayload>(payload);
        if (req == null) return;

        var requestId = string.IsNullOrWhiteSpace(req.RequestId)
            ? Guid.NewGuid().ToString("N")
            : req.RequestId;
        bool ok;
        string? error;
        try
        {
            if (req.Stop)
            {
                if (_hostPeer != null)
                    await StopAsync("remote-project-stop").ConfigureAwait(false);
                ok = true;
                error = null;
            }
            else if (OnHostRequestAsync == null)
            {
                ok = false;
                error = "对端不支持远程投影（请升级玄鸟）";
            }
            else
            {
                (ok, error) = await OnHostRequestAsync(fromPeer, req, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            ok = false;
            error = ex.Message;
        }

        try
        {
            var result = new ScreenExtendHostRequestResultPayload
            {
                RequestId = requestId,
                Ok = ok,
                Error = error
            };
            await _connections.SendToAsync(fromPeer, MessageType.ScreenExtendHostRequestResult,
                MessageCodec.JsonBytes(result)).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }

        if (ok && !req.Stop)
            Publish($"远程投影：已按 {fromPeer} 请求向 {(string.IsNullOrWhiteSpace(req.SinkPeer) ? fromPeer : req.SinkPeer)} 推流");
        else if (!ok)
            Publish($"远程投影请求失败：{error}");
    }

    private void HandleHostRequestResult(byte[] payload)
    {
        var result = MessageCodec.DecodeJson<ScreenExtendHostRequestResultPayload>(payload);
        if (result == null || string.IsNullOrWhiteSpace(result.RequestId)) return;
        if (_hostRequestWait.TryRemove(result.RequestId, out var tcs))
            tcs.TrySetResult(result);
    }

    private async Task HandleOfferAsync(string peer, byte[] payload)
    {
        var offer = MessageCodec.DecodeJson<ScreenExtendOfferPayload>(payload);
        if (offer == null || !Guid.TryParse(offer.SessionId, out var sid))
            return;

        var finalSink = (offer.FinalSinkPeer ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(finalSink)
            && !string.Equals(finalSink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            await HandleRelayOfferAsync(peer, offer, sid, finalSink).ConfigureAwait(false);
            return;
        }

        string? hostBusyPeer;
        lock (_gate)
        {
            if (_relay != null)
            {
                hostBusyPeer = _relay.UpstreamHost;
            }
            else
            {
                hostBusyPeer = _hostPeer;
                // 同对端已有 Sink：替换该路
                if (hostBusyPeer == null && _sinks.ContainsKey(peer))
                {
                    _sinks.Remove(peer);
                    if (string.Equals(_activeSinkPeer, peer, StringComparison.OrdinalIgnoreCase))
                        _activeSinkPeer = _sinks.Keys.FirstOrDefault();
                    SyncPublic_NoLock();
                }
            }
        }

        if (hostBusyPeer != null)
        {
            var notice = ScreenExtendConflict.DescribeLocalRejectOffer(
                peer, ScreenExtendRole.Host, hostBusyPeer);
            Publish(notice);
            NotifyUser(notice);
            await RejectAsync(peer, offer.SessionId, ScreenExtendConflict.ReasonBusyHost).ConfigureAwait(false);
            return;
        }

        var accept = ShouldAcceptOffer?.Invoke(peer, offer) ?? true;
        if (!accept)
        {
            await RejectAsync(peer, offer.SessionId, ScreenExtendConflict.ReasonDeclined).ConfigureAwait(false);
            return;
        }

        var enrolled = false;
        lock (_gate)
        {
            if (_hostPeer != null)
                hostBusyPeer = _hostPeer;
            else
            {
                _sinks[peer] = new SinkSession
                {
                    Peer = peer,
                    SourceHostPeer = string.IsNullOrWhiteSpace(offer.SourceHostPeer)
                        ? null
                        : offer.SourceHostPeer.Trim(),
                    SessionId = sid,
                    AudioSync = offer.AudioSync,
                    RemoteControl = offer.RemoteControl,
                    AudioSyncAllowed = offer.AudioSync,
                    RemoteControlAllowed = offer.RemoteControl,
                    PreferredWidth = offer.PreferredWidth,
                    PreferredHeight = offer.PreferredHeight,
                    Fps = offer.Fps > 0 ? offer.Fps : 12,
                    JpegQuality = offer.JpegQuality,
                    CropBlackBars = offer.CropBlackBars,
                    FrameSeq = 0
                };
                _activeSinkPeer ??= peer;
                _sinkDropLogs = 0;
                SyncPublic_NoLock();
                enrolled = true;
            }
        }

        if (!enrolled)
        {
            var notice = ScreenExtendConflict.DescribeLocalRejectOffer(
                peer, ScreenExtendRole.Host, hostBusyPeer);
            Publish(notice);
            NotifyUser(notice);
            await RejectAsync(peer, offer.SessionId, ScreenExtendConflict.ReasonBusyHost).ConfigureAwait(false);
            return;
        }

        var sinkW = offer.PreferredWidth;
        var sinkH = offer.PreferredHeight;
        var sinkScale = 0;
        try
        {
            var info = GetSinkDisplayInfo?.Invoke();
            if (info is { Width: > 0, Height: > 0 })
            {
                sinkW = info.Value.Width;
                sinkH = info.Value.Height;
                sinkScale = info.Value.ScalePercent;
            }
            else
            {
                var size = GetSinkDisplaySize?.Invoke();
                if (size is { Width: > 0, Height: > 0 })
                {
                    sinkW = size.Value.Width;
                    sinkH = size.Value.Height;
                }
            }
        }
        catch { /* keep offer preferred */ }

        var sinkCaps = ScreenExtendVideoCodecFlags.Jpeg;
        try
        {
            var caps = GetSinkVideoCodecs?.Invoke() ?? ScreenExtendVideoCodecFlags.Jpeg;
            if (caps == ScreenExtendVideoCodecFlags.None)
                caps = ScreenExtendVideoCodecFlags.Jpeg;
            sinkCaps = caps | ScreenExtendVideoCodecFlags.Jpeg;
        }
        catch { /* jpeg only */ }

        var hostCaps = (ScreenExtendVideoCodecFlags)offer.VideoCodecs;
        if (hostCaps == ScreenExtendVideoCodecFlags.None)
            hostCaps = ScreenExtendVideoCodecFlags.Jpeg;
        var negotiated = hostCaps & sinkCaps;
        if (negotiated == ScreenExtendVideoCodecFlags.None)
            negotiated = ScreenExtendVideoCodecFlags.Jpeg;

        var acc = new ScreenExtendAcceptPayload
        {
            SessionId = offer.SessionId,
            SinkWidth = sinkW,
            SinkHeight = sinkH,
            SinkScalePercent = sinkScale,
            VideoCodecs = (int)negotiated
        };
        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendAccept,
                MessageCodec.JsonBytes(acc)).ConfigureAwait(false);
            Publish($"投影：已接受来自 {peer}（本机 {sinkW}x{sinkH}）");
            try { SinkSessionReady?.Invoke(peer); } catch { /* ignore */ }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _sinks.Remove(peer);
                if (string.Equals(_activeSinkPeer, peer, StringComparison.OrdinalIgnoreCase))
                    _activeSinkPeer = _sinks.Keys.FirstOrDefault();
                SyncPublic_NoLock();
            }

            Publish($"投影接受失败：{ex.Message}");
        }
    }

    private async Task RejectAsync(string peer, string sessionId, string reason)
    {
        var rej = new ScreenExtendRejectPayload { SessionId = sessionId, Reason = reason };
        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendReject,
                MessageCodec.JsonBytes(rej)).ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// 本机作透明中继：先向 FinalSink Offer，Accept 后再 Accept 上游 Host；帧/声/回控双向转发。
    /// </summary>
    private async Task HandleRelayOfferAsync(
        string upstreamHost, ScreenExtendOfferPayload offer, Guid upstreamSid, string finalSink)
    {
        lock (_gate)
        {
            if (_relay != null || _hostPeer != null || _sinks.Count > 0)
            {
                _ = RejectAsync(upstreamHost, offer.SessionId, ScreenExtendConflict.ReasonBusyHost);
                return;
            }
        }

        if (!_connections.IsPeerReachable(finalSink))
        {
            try { await _connections.EnsureAdHocPeerAsync(finalSink).ConfigureAwait(false); }
            catch { /* ignore */ }
        }
        if (!_connections.IsPeerReachable(finalSink))
        {
            await RejectAsync(upstreamHost, offer.SessionId, "relay-sink-unreachable").ConfigureAwait(false);
            Publish($"投影中继失败：接收端「{finalSink}」未连接");
            return;
        }

        if (!_connections.PeerAdvertises(finalSink, PeerCaps.ScreenExtendSink)
            && !ScreenExtendTargets.IsEligiblePeer(_connections, finalSink))
        {
            await RejectAsync(upstreamHost, offer.SessionId, "relay-sink-ineligible").ConfigureAwait(false);
            return;
        }

        var downstreamSid = Guid.NewGuid();
        var acceptTcs = new TaskCompletionSource<ScreenExtendAcceptPayload?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_relay != null || _hostPeer != null || _sinks.Count > 0)
            {
                _ = RejectAsync(upstreamHost, offer.SessionId, ScreenExtendConflict.ReasonBusyHost);
                return;
            }
            _relayDownstreamAccept = acceptTcs;
            _relayPendingDownstreamSid = downstreamSid;
        }

        var downOffer = new ScreenExtendOfferPayload
        {
            SessionId = downstreamSid.ToString("D"),
            PreferredWidth = offer.PreferredWidth,
            PreferredHeight = offer.PreferredHeight,
            Fps = offer.Fps,
            JpegQuality = offer.JpegQuality,
            AudioSync = offer.AudioSync,
            RemoteControl = offer.RemoteControl,
            CropBlackBars = offer.CropBlackBars,
            VideoCodecs = offer.VideoCodecs,
            // 不再带 FinalSink：下游为真实从机；带上原始主机供设备列表「投影中」
            SourceHostPeer = upstreamHost
        };

        try
        {
            await _connections.SendToAsync(finalSink, MessageType.ScreenExtendOffer,
                MessageCodec.JsonBytes(downOffer)).ConfigureAwait(false);
            Publish($"投影中继：已向 {finalSink} 转发来自 {upstreamHost} 的会话");

            if (!await WaitTaskNoCancelAsync(acceptTcs.Task, TimeSpan.FromSeconds(15)).ConfigureAwait(false)
                || acceptTcs.Task.Result == null)
            {
                ClearRelayPending_NoLock();
                await RejectAsync(upstreamHost, offer.SessionId, "relay-sink-timeout").ConfigureAwait(false);
                try
                {
                    await SendStopAsync(finalSink, downstreamSid, "relay-timeout").ConfigureAwait(false);
                }
                catch { /* ignore */ }
                Publish($"投影中继失败：{finalSink} 未接受");
                return;
            }

            var downAcc = acceptTcs.Task.Result!;

            // 下游已 Accept：建立中继态并 Accept 上游（不进 Sink UI）
            lock (_gate)
            {
                _relay = new RelaySession
                {
                    UpstreamHost = upstreamHost,
                    UpstreamSessionId = upstreamSid,
                    DownstreamSink = finalSink,
                    DownstreamSessionId = downstreamSid,
                    AudioSync = offer.AudioSync,
                    RemoteControl = offer.RemoteControl
                };
                _relayDownstreamAccept = null;
                _relayPendingDownstreamSid = Guid.Empty;
            }

            // 必须用最终 Sink 协商结果回上游：操作机能力 ≠ 手机（常仅 JPEG）
            var sinkW = downAcc.SinkWidth > 0 ? downAcc.SinkWidth : offer.PreferredWidth;
            var sinkH = downAcc.SinkHeight > 0 ? downAcc.SinkHeight : offer.PreferredHeight;
            var sinkScale = downAcc.SinkScalePercent > 0 ? downAcc.SinkScalePercent : 0;

            var hostCaps = (ScreenExtendVideoCodecFlags)offer.VideoCodecs;
            if (hostCaps == ScreenExtendVideoCodecFlags.None)
                hostCaps = ScreenExtendVideoCodecFlags.Jpeg;
            var sinkCaps = (ScreenExtendVideoCodecFlags)downAcc.VideoCodecs;
            if (sinkCaps == ScreenExtendVideoCodecFlags.None)
                sinkCaps = ScreenExtendVideoCodecFlags.Jpeg;
            var negotiated = hostCaps & sinkCaps;
            if (negotiated == ScreenExtendVideoCodecFlags.None)
                negotiated = ScreenExtendVideoCodecFlags.Jpeg;

            var acc = new ScreenExtendAcceptPayload
            {
                SessionId = offer.SessionId,
                SinkWidth = sinkW,
                SinkHeight = sinkH,
                SinkScalePercent = sinkScale,
                VideoCodecs = (int)negotiated
            };
            await _connections.SendToAsync(upstreamHost, MessageType.ScreenExtendAccept,
                MessageCodec.JsonBytes(acc)).ConfigureAwait(false);
            Publish($"投影中继：{upstreamHost} → 本机 → {finalSink}");
            try { RelayChanged?.Invoke(); } catch { /* ignore */ }
        }
        catch (Exception ex)
        {
            ClearRelayPending_NoLock();
            try { await RejectAsync(upstreamHost, offer.SessionId, "relay-error").ConfigureAwait(false); }
            catch { /* ignore */ }
            Publish($"投影中继失败：{ex.Message}");
        }
    }

    private void ClearRelayPending_NoLock()
    {
        lock (_gate)
        {
            _relayDownstreamAccept = null;
            _relayPendingDownstreamSid = Guid.Empty;
        }
    }

    private async Task TearDownRelayAsync(string reason, string? fromPeer = null)
    {
        RelaySession? relay;
        lock (_gate)
        {
            relay = _relay;
            _relay = null;
            _relayDownstreamAccept = null;
            _relayPendingDownstreamSid = Guid.Empty;
        }
        if (relay == null) return;

        try
        {
            if (!string.Equals(fromPeer, relay.UpstreamHost, StringComparison.OrdinalIgnoreCase))
                await SendStopAsync(relay.UpstreamHost, relay.UpstreamSessionId, reason).ConfigureAwait(false);
        }
        catch { /* ignore */ }
        try
        {
            if (!string.Equals(fromPeer, relay.DownstreamSink, StringComparison.OrdinalIgnoreCase))
                await SendStopAsync(relay.DownstreamSink, relay.DownstreamSessionId, reason).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        Publish($"投影中继已结束（{reason}）：{relay.UpstreamHost} ↔ {relay.DownstreamSink}");
        try { RelayChanged?.Invoke(); } catch { /* ignore */ }
        FinishSession(null, "relay-" + reason);
    }

    private void HandleAccept(string peer, byte[] payload)
    {
        var acc = MessageCodec.DecodeJson<ScreenExtendAcceptPayload>(payload);
        if (acc == null || !Guid.TryParse(acc.SessionId, out var sid)) return;

        // 中继：下游 Sink Accept（保留协商载荷供回传上游）
        TaskCompletionSource<ScreenExtendAcceptPayload?>? relayTcs = null;
        lock (_gate)
        {
            if (_relayDownstreamAccept != null
                && _relayPendingDownstreamSid == sid
                && (_relay == null
                    || string.Equals(_relay.DownstreamSink, peer, StringComparison.OrdinalIgnoreCase)))
            {
                relayTcs = _relayDownstreamAccept;
            }
        }
        if (relayTcs != null)
        {
            relayTcs.TrySetResult(acc);
            return;
        }

        lock (_gate)
        {
            if (_hostPeer == null || _hostSessionId != sid) return;
            if (!string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase)) return;
        }

        if (acc.SinkWidth > 0 && acc.SinkHeight > 0)
        {
            PeerSinkWidth = acc.SinkWidth;
            PeerSinkHeight = acc.SinkHeight;
            if (acc.SinkScalePercent > 0)
                PeerSinkScalePercent = acc.SinkScalePercent;
        }

        var sinkCaps = (ScreenExtendVideoCodecFlags)acc.VideoCodecs;
        if (sinkCaps == ScreenExtendVideoCodecFlags.None)
            sinkCaps = ScreenExtendVideoCodecFlags.Jpeg;
        var codec = (sinkCaps & ScreenExtendVideoCodecFlags.H264) != 0
            ? ScreenExtendVideoCodec.H264
            : ScreenExtendVideoCodec.Jpeg;
        lock (_gate)
            _hostVideoCodec = codec;

        Publish($"投影：{peer} 已接受（{PeerSinkWidth}x{PeerSinkHeight}"
                + (PeerSinkScalePercent > 0 ? $" @{PeerSinkScalePercent}%" : "")
                + $"，{codec}），开始推流");
        try { HostSessionReady?.Invoke(); } catch { /* ignore */ }
        _ = PushHostSessionStateAsync(peer);
        _ = WatchFirstHostFrameAsync(sid);
    }

    private async Task WatchFirstHostFrameAsync(Guid sid)
    {
        try
        {
            await Task.Delay(2000).ConfigureAwait(false);
            lock (_gate)
            {
                if (_hostPeer == null || _hostSessionId != sid || _frameSeq > 0)
                    return;
            }

            Publish("投影：2秒内未采集到可发送画面");
        }
        catch
        {
            // ignore
        }
    }

    private void HandleReject(string peer, byte[] payload)
    {
        var rej = MessageCodec.DecodeJson<ScreenExtendRejectPayload>(payload);
        if (rej == null || !Guid.TryParse(rej.SessionId, out var sid)) return;

        // 中继：下游拒绝
        TaskCompletionSource<ScreenExtendAcceptPayload?>? relayTcs = null;
        lock (_gate)
        {
            if (_relayDownstreamAccept != null && _relayPendingDownstreamSid == sid)
                relayTcs = _relayDownstreamAccept;
        }
        if (relayTcs != null)
        {
            relayTcs.TrySetResult(null);
            Publish($"投影中继：{peer} 拒绝接收（{rej.Reason}）");
            return;
        }

        lock (_gate)
        {
            if (_hostPeer == null || _hostSessionId != sid) return;
        }

        var notice = ScreenExtendConflict.DescribeRemoteReject(peer, rej.Reason);
        Publish(notice);
        NotifyUser(notice);
        EndHostLocal(peer, "rejected");
    }

    private void NotifyUser(string message)
    {
        try { UserNotice?.Invoke(message); } catch { /* ignore */ }
    }

    private void HandleStop(string peer, byte[] payload)
    {
        var stop = MessageCodec.DecodeJson<ScreenExtendStopPayload>(payload);
        if (stop == null || !Guid.TryParse(stop.SessionId, out var sid)) return;

        RelaySession? relayHit = null;
        lock (_gate)
        {
            if (_relay != null
                && ((string.Equals(_relay.UpstreamHost, peer, StringComparison.OrdinalIgnoreCase)
                     && _relay.UpstreamSessionId == sid)
                    || (string.Equals(_relay.DownstreamSink, peer, StringComparison.OrdinalIgnoreCase)
                        && _relay.DownstreamSessionId == sid)))
            {
                relayHit = _relay;
            }
        }
        if (relayHit != null)
        {
            _ = TearDownRelayAsync(stop.Reason ?? "remote-stop", peer);
            return;
        }

        var asHost = false;
        var asSink = false;
        lock (_gate)
        {
            if (_hostPeer != null
                && _hostSessionId == sid
                && string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase))
            {
                ResetHost_NoLock();
                SyncPublic_NoLock();
                asHost = true;
            }
            else if (_sinks.TryGetValue(peer, out var sink) && sink.SessionId == sid)
            {
                _sinks.Remove(peer);
                if (string.Equals(_activeSinkPeer, peer, StringComparison.OrdinalIgnoreCase))
                    _activeSinkPeer = _sinks.Keys.FirstOrDefault();
                SyncPublic_NoLock();
                asSink = true;
            }
        }

        if (!asHost && !asSink) return;
        Publish($"投影已结束：{stop.Reason}");
        FinishSession(peer, "remote-stop");
    }

    private void HandleFrame(string peer, byte[] payload)
    {
        // 中继：上游帧 → 下游
        RelaySession? relay;
        lock (_gate) relay = _relay;
        if (relay != null
            && string.Equals(relay.UpstreamHost, peer, StringComparison.OrdinalIgnoreCase))
        {
            if (!ScreenExtendFrameCodec.TryDecode(payload, out var usid, out var w, out var h, out var seq,
                    out var capturedUnixMs, out var body, out var codec))
                return;
            if (usid != relay.UpstreamSessionId || body.Length == 0) return;
            try
            {
                var fwd = ScreenExtendFrameCodec.Encode(
                    relay.DownstreamSessionId, w, h, seq, body, capturedUnixMs, codec);
                _ = _connections.SendLatest(relay.DownstreamSink, MessageType.ScreenExtendFrame, fwd);
            }
            catch { /* ignore */ }
            return;
        }

        SinkSession? session;
        var missingSink = false;
        lock (_gate)
        {
            if (!_sinks.TryGetValue(peer, out session))
                missingSink = true;
        }

        if (missingSink)
        {
            PublishSinkDropOnce($"投影：收到画面但未找到从机会话（{peer}）");
            return;
        }

        if (!ScreenExtendFrameCodec.TryDecode(payload, out var sid, out var w2, out var h2, out var seq2,
                out var capturedUnixMs2, out var body2, out var codec2))
        {
            PublishSinkDropOnce($"投影：画面帧解码失败（{peer}，{payload.Length} B）");
            return;
        }

        if (session == null || sid != session.SessionId || body2.Length == 0)
        {
            PublishSinkDropOnce($"投影：画面会话不匹配（{peer}）");
            return;
        }

        var first = false;
        lock (_gate)
        {
            if (!_sinks.TryGetValue(peer, out session)) return;
            if (session.FrameSeq == 0) first = true;
            session.FrameSeq = seq2;
            // 实时统计：按 500ms 窗口折算码率/帧率，供播放器信号面板读取
            var nowTick = Environment.TickCount64;
            if (session.StatStartTick == 0) session.StatStartTick = nowTick;
            session.StatBytes += payload.Length;
            session.StatFrames++;
            session.LastWidth = w2;
            session.LastHeight = h2;
            session.LastCodec = codec2.ToString();
        }

        if (first)
            Publish($"投影：正在接收 {peer} 画面 {w2}x{h2}（{codec2}）");

        try { FrameReceived?.Invoke(body2.ToArray(), w2, h2, capturedUnixMs2, peer, codec2); }
        catch { /* ignore */ }
    }

    private void HandleAudio(string peer, byte[] payload)
    {
        RelaySession? relay;
        lock (_gate) relay = _relay;
        if (relay != null
            && relay.AudioSync
            && string.Equals(relay.UpstreamHost, peer, StringComparison.OrdinalIgnoreCase))
        {
            if (!ScreenExtendAudioCodec.TryDecode(payload, out var usid, out var rate, out var channels, out var seq,
                    out var pcm, out var captured))
                return;
            if (usid != relay.UpstreamSessionId || pcm.Length == 0) return;
            try
            {
                var fwdCaptured = captured > 0 && _connections.PeerAdvertisesAudioChannel(relay.DownstreamSink)
                    ? captured
                    : 0;
                var fwd = ScreenExtendAudioCodec.Encode(relay.DownstreamSessionId, rate, channels, seq, pcm, fwdCaptured);
                _ = _connections.SendToAsync(relay.DownstreamSink, MessageType.ScreenExtendAudio, fwd);
            }
            catch { /* ignore */ }
            return;
        }

        SinkSession? session;
        lock (_gate)
        {
            if (!_sinks.TryGetValue(peer, out session) || !session.AudioSync) return;
        }

        if (!ScreenExtendAudioCodec.TryDecode(payload, out var sid, out var rate2, out var channels2, out var seq2,
                out var pcm2, out var captured2))
            return;
        if (sid != session.SessionId || pcm2.Length == 0) return;
        lock (_gate)
        {
            if (!_sinks.TryGetValue(peer, out session) || !session.AudioSync) return;
            if (sid != session.SessionId) return;
            if (ScreenExtendAudioCodec.IsStaleOrDuplicate(session.LastAudioSeq, seq2))
                return;
            if (session.LastAudioSeq > 0 && seq2 > session.LastAudioSeq + 1)
            {
                var gap = seq2 - session.LastAudioSeq - 1;
                session.AudioSeqGaps += gap;
                if (session.AudioSeqGapsLogged < 8)
                {
                    session.AudioSeqGapsLogged++;
                    AppLog.Warn($"投影声音：序号跳过 {session.LastAudioSeq}→{seq2}（缺 {gap} 包，累计缺 {session.AudioSeqGaps}）");
                }
            }

            var first = session.LastAudioSeq == 0;
            session.LastAudioSeq = seq2;
            if (first)
                AppLog.Info($"投影声音：首包 {pcm2.Length} 字节 {rate2}Hz {channels2}ch seq={seq2}");
        }

        try { AudioReceived?.Invoke(pcm2.ToArray(), rate2, channels2, peer, captured2); } catch { /* ignore */ }
    }

    private void HandleProjectionClipboard(string peer, byte[] payload)
    {
        var msg = MessageCodec.DecodeJson<ScreenExtendClipboardPayload>(payload);
        if (msg == null || string.IsNullOrWhiteSpace(msg.PackedInlineBase64)) return;
        if (!Guid.TryParse(msg.SessionId, out var sid)) return;

        // 中继：按 FromSink 方向转发
        RelaySession? relay;
        lock (_gate) relay = _relay;
        if (relay != null && relay.RemoteControl)
        {
            try
            {
                if (msg.FromSink
                    && string.Equals(relay.DownstreamSink, peer, StringComparison.OrdinalIgnoreCase)
                    && sid == relay.DownstreamSessionId)
                {
                    msg.SessionId = relay.UpstreamSessionId.ToString("D");
                    _ = _connections.SendToAsync(relay.UpstreamHost, MessageType.ScreenExtendClipboard,
                        MessageCodec.JsonBytes(msg));
                    return;
                }

                if (!msg.FromSink
                    && string.Equals(relay.UpstreamHost, peer, StringComparison.OrdinalIgnoreCase)
                    && sid == relay.UpstreamSessionId)
                {
                    msg.SessionId = relay.DownstreamSessionId.ToString("D");
                    _ = _connections.SendToAsync(relay.DownstreamSink, MessageType.ScreenExtendClipboard,
                        MessageCodec.JsonBytes(msg));
                    return;
                }
            }
            catch { /* ignore */ }
        }

        lock (_gate)
        {
            if (msg.FromSink)
            {
                // 播放器 → 主机
                if (_hostPeer == null || !_hostRemoteControl) return;
                if (_hostSessionId != sid) return;
                if (!string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase)) return;
            }
            else
            {
                // 主机 → 播放器
                if (_hostPeer != null) return;
                if (string.IsNullOrEmpty(_activeSinkPeer)
                    || !_sinks.TryGetValue(_activeSinkPeer, out var s)
                    || !s.RemoteControl
                    || s.SessionId != sid) return;
                if (!string.Equals(_activeSinkPeer, peer, StringComparison.OrdinalIgnoreCase)) return;
            }
        }

        try
        {
            var blob = Convert.FromBase64String(msg.PackedInlineBase64);
            var data = Clipboard.ClipboardInlineData.Unpack(blob);
            if (data.IsEmpty) return;
            ProjectionClipboardReceived?.Invoke(data, msg.FromSink);
        }
        catch
        {
            /* ignore corrupt */
        }
    }

    private void HandleReverseInput(string peer, byte[] payload)
    {
        var input = MessageCodec.DecodeJson<ScreenExtendInputPayload>(payload);
        if (input == null || !Guid.TryParse(input.SessionId, out var sid)) return;

        // 中继：下游回控 → 上游
        RelaySession? relay;
        lock (_gate) relay = _relay;
        if (relay != null
            && relay.RemoteControl
            && string.Equals(relay.DownstreamSink, peer, StringComparison.OrdinalIgnoreCase)
            && sid == relay.DownstreamSessionId)
        {
            try
            {
                input.SessionId = relay.UpstreamSessionId.ToString("D");
                _ = _connections.SendToAsync(relay.UpstreamHost, MessageType.ScreenExtendInput,
                    MessageCodec.JsonBytes(input));
            }
            catch { /* ignore */ }
            return;
        }

        lock (_gate)
        {
            if (_hostPeer == null || !_hostRemoteControl) return;
            if (_hostSessionId != sid) return;
            if (!string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase)) return;
        }

        // 切勿在 RecvLoop 上同步注入：安全桌面管道注入慢时会把绝对坐标堆成数秒「拖影」
        EnqueueReverseInput(input);
    }

    private void EnqueueReverseInput(ScreenExtendInputPayload input)
    {
        lock (_reverseInjectGate)
        {
            if (input.Kind == ScreenExtendInputPayload.KindMove)
                _pendingReverseMove = input; // 只保留最新
            else
                _pendingReverseOther.Enqueue(input);
        }

        if (Interlocked.CompareExchange(ref _reverseInjectQueued, 1, 0) != 0)
            return;
        ThreadPool.UnsafeQueueUserWorkItem(static s => ((ScreenExtendService)s!).DrainReverseInput(), this);
    }

    private void DrainReverseInput()
    {
        try
        {
            while (true)
            {
                ScreenExtendInputPayload? move = null;
                List<ScreenExtendInputPayload>? others = null;
                lock (_reverseInjectGate)
                {
                    move = _pendingReverseMove;
                    _pendingReverseMove = null;
                    if (_pendingReverseOther.Count > 0)
                    {
                        others = new List<ScreenExtendInputPayload>(_pendingReverseOther.Count);
                        while (_pendingReverseOther.Count > 0)
                            others.Add(_pendingReverseOther.Dequeue());
                    }
                }

                if (move == null && (others == null || others.Count == 0))
                {
                    Interlocked.Exchange(ref _reverseInjectQueued, 0);
                    // 双检，防止清空标志与入队竞态丢事件
                    lock (_reverseInjectGate)
                    {
                        if (_pendingReverseMove != null || _pendingReverseOther.Count > 0)
                        {
                            if (Interlocked.CompareExchange(ref _reverseInjectQueued, 1, 0) == 0)
                                continue;
                        }
                    }

                    return;
                }

                // 先落到最新坐标，再处理点击/滚轮/按键，保证落点正确
                if (move != null)
                {
                    try { ReverseInputReceived?.Invoke(move); }
                    catch { /* ignore */ }
                }

                if (others != null)
                {
                    foreach (var item in others)
                    {
                        try { ReverseInputReceived?.Invoke(item); }
                        catch { /* ignore */ }
                    }
                }
            }
        }
        catch
        {
            Interlocked.Exchange(ref _reverseInjectQueued, 0);
        }
    }

    private void OnPeerLinkChanged(string peer, bool outbound, bool inbound)
    {
        if (outbound || inbound) return;

        RelaySession? relayHit = null;
        lock (_gate)
        {
            if (_relay != null
                && (string.Equals(_relay.UpstreamHost, peer, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(_relay.DownstreamSink, peer, StringComparison.OrdinalIgnoreCase)))
                relayHit = _relay;
        }
        if (relayHit != null)
        {
            Publish($"投影中继：对端 {peer} 断开");
            _ = TearDownRelayAsync("disconnect", peer);
            return;
        }

        var endHost = false;
        var endSink = false;
        lock (_gate)
        {
            if (_hostPeer != null
                && !string.Equals(_hostPeer, BrowserProjectionHub.PeerName, StringComparison.Ordinal)
                && string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase))
            {
                ResetHost_NoLock();
                SyncPublic_NoLock();
                endHost = true;
            }
            else if (_sinks.ContainsKey(peer))
            {
                _sinks.Remove(peer);
                if (string.Equals(_activeSinkPeer, peer, StringComparison.OrdinalIgnoreCase))
                    _activeSinkPeer = _sinks.Keys.FirstOrDefault();
                SyncPublic_NoLock();
                endSink = true;
            }
        }

        if (!endHost && !endSink) return;
        Publish($"投影：对端 {peer} 断开");
        FinishSession(peer, "disconnect");
    }

    private void ClearHostLocal()
    {
        lock (_gate)
        {
            ResetHost_NoLock();
            SyncPublic_NoLock();
        }

        BrowserHub.Stop();
    }

    private void EndHostLocal(string peer, string reason)
    {
        lock (_gate)
        {
            ResetHost_NoLock();
            SyncPublic_NoLock();
        }

        BrowserHub.Stop();
        FinishSession(peer, reason);
    }

    private void EndSinkLocal(string peer, string reason)
    {
        lock (_gate)
        {
            _sinks.Remove(peer);
            if (string.Equals(_activeSinkPeer, peer, StringComparison.OrdinalIgnoreCase))
                _activeSinkPeer = _sinks.Keys.FirstOrDefault();
            SyncPublic_NoLock();
        }

        FinishSession(peer, reason);
    }

    private void FinishSession(string? peer, string reason)
    {
        try { SessionEnded?.Invoke(peer); } catch { /* ignore */ }
        Publish($"投影会话结束（{reason}）" + (string.IsNullOrEmpty(peer) ? "" : $" · {peer}"));
        // 清临时保活并拆除非持久链路，避免 MaintainLoop 经信令/中继重建控制/bulk 管道
        _ = ReleaseProjectionLinksAsync(peer);
    }

    private async Task ReleaseProjectionLinksAsync(string? peer)
    {
        try
        {
            await _connections.ReleaseAdHocPeerAsync(peer).ConfigureAwait(false);
            if (!IsActive)
                await _connections.DropNonPersistentPeersAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    private void SyncPublic_NoLock()
    {
        if (_hostPeer != null)
        {
            Role = ScreenExtendRole.Host;
            Peer = _hostPeer;
            SessionId = _hostSessionId;
            AudioSync = _hostAudioSync;
            RemoteControl = _hostRemoteControl;
            return;
        }

        if (_sinks.Count > 0)
        {
            Role = ScreenExtendRole.Sink;
            if (string.IsNullOrEmpty(_activeSinkPeer) || !_sinks.ContainsKey(_activeSinkPeer))
                _activeSinkPeer = _sinks.Keys.First();
            var s = _sinks[_activeSinkPeer!];
            Peer = s.Peer;
            SessionId = s.SessionId;
            AudioSync = s.AudioSync;
            RemoteControl = s.RemoteControl;
            return;
        }

        Role = ScreenExtendRole.None;
        Peer = null;
        SessionId = Guid.Empty;
        AudioSync = false;
        RemoteControl = false;
    }

    private void ResetHost_NoLock()
    {
        StopHostStatsTimer_NoLock();
        _hostPeer = null;
        _hostSessionId = Guid.Empty;
        _hostAudioSync = false;
        _hostRemoteControl = false;
        _hostAudioSyncAllowed = false;
        _hostRemoteControlAllowed = false;
        _hostPrivacyShield = false;
        _hostPreferredWidth = 1920;
        _hostPreferredHeight = 1080;
        _hostFps = 12;
        _hostJpegQuality = 0;
        _hostCropBlackBars = false;
        _hostVideoCodec = ScreenExtendVideoCodec.Jpeg;
        _frameSeq = 0;
        _audioSeq = 0;
        PeerSinkWidth = 0;
        PeerSinkHeight = 0;
        PeerSinkScalePercent = 0;
    }

    private void ResetAll_NoLock()
    {
        ResetHost_NoLock();
        _sinks.Clear();
        _activeSinkPeer = null;
        SyncPublic_NoLock();
    }

    private void Publish(string msg)
    {
        try { StatusMessage?.Invoke(msg); } catch { /* ignore */ }
    }

    private void PublishSinkDropOnce(string msg)
    {
        if (Interlocked.Exchange(ref _sinkDropLogs, 1) != 0)
            return;
        Publish(msg);
    }

    /// <summary>Host 会话建立后启动统计上报（幂等）。</summary>
    private void StartHostStatsTimer_NoLock()
    {
        _hostStatsTimer ??= new Timer(_ =>
        {
            string? peer;
            lock (_gate) peer = _hostPeer;
            if (!string.IsNullOrWhiteSpace(peer))
                _ = PushHostSessionStateAsync(peer!);
        }, null, 2000, 2000);
    }

    private void StopHostStatsTimer_NoLock()
    {
        _hostStatsTimer?.Dispose();
        _hostStatsTimer = null;
    }

    private ScreenExtendSessionStatePayload SnapshotHostState_NoLock() => new()
    {
        SessionId = _hostSessionId.ToString("D"),
        PreferredWidth = _hostPreferredWidth,
        PreferredHeight = _hostPreferredHeight,
        Fps = _hostFps,
        JpegQuality = _hostJpegQuality,
        CropBlackBars = _hostCropBlackBars,
        AudioSync = _hostAudioSync,
        RemoteControl = _hostRemoteControl,
        AudioSyncAllowed = _hostAudioSyncAllowed,
        RemoteControlAllowed = _hostRemoteControlAllowed,
        PrivacyHostShield = _hostPrivacyShield,
        CpuPercent = FlyScreen.Services.Diagnostics.SystemLoad.CpuPercent(),
        MemPercent = FlyScreen.Services.Diagnostics.SystemLoad.MemoryPercent(),
        GpuPercent = FlyScreen.Services.Diagnostics.SystemLoad.GpuPercent()
    };

    private static ScreenExtendSessionStatePayload SnapshotSinkState_NoLock(SinkSession s) => new()
    {
        SessionId = s.SessionId.ToString("D"),
        PreferredWidth = s.PreferredWidth,
        PreferredHeight = s.PreferredHeight,
        Fps = s.Fps,
        JpegQuality = s.JpegQuality,
        CropBlackBars = s.CropBlackBars,
        AudioSync = s.AudioSync,
        RemoteControl = s.RemoteControl,
        AudioSyncAllowed = s.AudioSyncAllowed,
        RemoteControlAllowed = s.RemoteControlAllowed,
        PrivacyHostShield = s.PrivacyHostShield
    };

    /// <summary>Host 侧同步隐私屏状态并可选推送给 Sink（供智能菜单勾选）。</summary>
    public void SetHostPrivacyShieldState(bool on, bool pushToPeer = true)
    {
        string? peer;
        lock (_gate)
        {
            if (_hostPeer == null) return;
            _hostPrivacyShield = on;
            peer = pushToPeer ? _hostPeer : null;
        }
        if (peer != null)
            _ = PushHostSessionStateAsync(peer);
    }

    private async Task PushHostSessionStateAsync(string peer)
    {
        ScreenExtendSessionStatePayload state;
        lock (_gate)
        {
            if (_hostPeer == null
                || !string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase))
                return;
            state = SnapshotHostState_NoLock();
        }

        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendSessionState,
                MessageCodec.JsonBytes(state)).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        try { SessionStateChanged?.Invoke(peer, state); } catch { /* ignore */ }
    }

    private async Task HandleSettingsUpdateAsync(string peer, byte[] payload)
    {
        var update = MessageCodec.DecodeJson<ScreenExtendSettingsUpdatePayload>(payload);
        if (update == null || !Guid.TryParse(update.SessionId, out var sid))
            return;

        // 操作机中继：从机 → 上游 Host（智能菜单热更）
        if (TryForwardRelayJson(peer, sid, MessageType.ScreenExtendSettingsUpdate, update,
                downstreamToUpstream: true, setSessionId: id => update.SessionId = id))
            return;

        // 仅 Host 处理来自从机的热更
        bool isHost;
        lock (_gate)
        {
            isHost = _hostPeer != null
                     && _hostSessionId == sid
                     && string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase);
        }

        if (!isHost)
            return;

        var flags = (ScreenExtendSettingsFlags)update.Flags;
        var (ok, error) = await ApplySettingsAsHostAsync(peer, update, flags, CancellationToken.None)
            .ConfigureAwait(false);

        try
        {
            await _connections.SendToAsync(peer, MessageType.ScreenExtendSettingsAck,
                MessageCodec.JsonBytes(new ScreenExtendSettingsAckPayload
                {
                    SessionId = update.SessionId,
                    Ok = ok,
                    Error = error
                })).ConfigureAwait(false);
        }
        catch { /* ignore */ }

        if (ok)
            await PushHostSessionStateAsync(peer).ConfigureAwait(false);
    }

    private async Task<(bool Ok, string? Error)> ApplySettingsAsHostAsync(
        string peer, ScreenExtendSettingsUpdatePayload update, ScreenExtendSettingsFlags flags,
        CancellationToken ct)
    {
        var needCaptureRestart = (flags & (ScreenExtendSettingsFlags.Size
            | ScreenExtendSettingsFlags.Fps
            | ScreenExtendSettingsFlags.JpegQuality
            | ScreenExtendSettingsFlags.CropBlackBars)) != 0;

        var audioChanged = false;
        var rcChanged = false;
        var privacyChanged = false;
        var privacyOn = false;

        lock (_gate)
        {
            if (_hostPeer == null) return (false, "本机不是投影主机");

            if ((flags & ScreenExtendSettingsFlags.Size) != 0)
            {
                if (update.PreferredWidth > 0) _hostPreferredWidth = update.PreferredWidth;
                if (update.PreferredHeight > 0) _hostPreferredHeight = update.PreferredHeight;
            }

            if ((flags & ScreenExtendSettingsFlags.Fps) != 0 && update.Fps > 0)
                _hostFps = update.Fps;

            if ((flags & ScreenExtendSettingsFlags.JpegQuality) != 0)
                _hostJpegQuality = update.JpegQuality;

            if ((flags & ScreenExtendSettingsFlags.CropBlackBars) != 0)
                _hostCropBlackBars = update.CropBlackBars;

            if ((flags & ScreenExtendSettingsFlags.AudioSync) != 0)
            {
                if (update.AudioSync && !_hostAudioSync && !_hostAudioSyncAllowed)
                    return (false, "未授权同步声音，请先申请");
                if (_hostAudioSync != update.AudioSync)
                {
                    _hostAudioSync = update.AudioSync;
                    if (update.AudioSync) _hostAudioSyncAllowed = true;
                    audioChanged = true;
                }
            }

            if ((flags & ScreenExtendSettingsFlags.RemoteControl) != 0)
            {
                if (update.RemoteControl && !_hostRemoteControl && !_hostRemoteControlAllowed)
                    return (false, "未授权远程控制，请先申请");
                if (_hostRemoteControl != update.RemoteControl)
                {
                    _hostRemoteControl = update.RemoteControl;
                    if (update.RemoteControl) _hostRemoteControlAllowed = true;
                    rcChanged = true;
                }
            }

            if ((flags & ScreenExtendSettingsFlags.PrivacyHostShield) != 0)
            {
                if (_hostPrivacyShield != update.PrivacyHostShield)
                {
                    _hostPrivacyShield = update.PrivacyHostShield;
                    privacyOn = update.PrivacyHostShield;
                    privacyChanged = true;
                }
            }

            SyncPublic_NoLock();
        }

        if (needCaptureRestart && OnApplySettingsAsync != null)
        {
            try
            {
                var (ok, err) = await OnApplySettingsAsync(update, ct).ConfigureAwait(false);
                if (!ok) return (false, err ?? "应用画面设置失败");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }
        else if (needCaptureRestart)
        {
            try { HostSessionReady?.Invoke(); } catch { /* ignore */ }
        }

        if (audioChanged)
        {
            try { AudioSyncChanged?.Invoke(); } catch { /* ignore */ }
        }

        if (rcChanged)
        {
            try { RemoteControlChanged?.Invoke(); } catch { /* ignore */ }
        }

        if (privacyChanged)
        {
            try { PrivacyHostShieldChanged?.Invoke(privacyOn); } catch { /* ignore */ }
        }

        Publish($"投影：已应用来自 {peer} 的中途设置");
        return (true, null);
    }

    private async Task<(bool Ok, string? Error)> ApplyFeatureEnableAsHostAsync(
        string peer, string sessionId, int feature, CancellationToken ct)
    {
        if (!Guid.TryParse(sessionId, out var sid))
            return (false, "会话无效");

        var audioChanged = false;
        var rcChanged = false;
        lock (_gate)
        {
            if (_hostPeer == null || _hostSessionId != sid
                || !string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase))
                return (false, "投影会话不匹配");

            if (feature == ScreenExtendFeatureKind.AudioSync)
            {
                _hostAudioSyncAllowed = true;
                if (!_hostAudioSync)
                {
                    _hostAudioSync = true;
                    audioChanged = true;
                }
            }
            else if (feature == ScreenExtendFeatureKind.RemoteControl)
            {
                _hostRemoteControlAllowed = true;
                if (!_hostRemoteControl)
                {
                    _hostRemoteControl = true;
                    rcChanged = true;
                }
            }
            else
                return (false, "未知功能");

            SyncPublic_NoLock();
        }

        if (audioChanged)
        {
            try { AudioSyncChanged?.Invoke(); } catch { /* ignore */ }
        }

        if (rcChanged)
        {
            try { RemoteControlChanged?.Invoke(); } catch { /* ignore */ }
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return (true, null);
    }

    /// <summary>
    /// 操作机透明中继：把控制面 JSON（设置/申请/状态）在 UpstreamHost ↔ DownstreamSink 间改写 SessionId 后转发。
    /// </summary>
    private bool TryForwardRelayJson<T>(
        string peer, Guid sid, MessageType type, T payload,
        bool downstreamToUpstream, Action<string> setSessionId) where T : class
    {
        string nextPeer;
        Guid nextSid;
        lock (_gate)
        {
            if (_relay == null) return false;
            if (downstreamToUpstream)
            {
                if (!string.Equals(_relay.DownstreamSink, peer, StringComparison.OrdinalIgnoreCase)
                    || sid != _relay.DownstreamSessionId)
                    return false;
                nextPeer = _relay.UpstreamHost;
                nextSid = _relay.UpstreamSessionId;
            }
            else
            {
                if (!string.Equals(_relay.UpstreamHost, peer, StringComparison.OrdinalIgnoreCase)
                    || sid != _relay.UpstreamSessionId)
                    return false;
                nextPeer = _relay.DownstreamSink;
                nextSid = _relay.DownstreamSessionId;
            }
        }

        try
        {
            setSessionId(nextSid.ToString("D"));
            _ = _connections.SendToAsync(nextPeer, type, MessageCodec.JsonBytes(payload));
            return true;
        }
        catch
        {
            return true; // 已识别为中继跳，勿再本地处理
        }
    }

    private void HandleSettingsAck(string peer, byte[] payload)
    {
        var ack = MessageCodec.DecodeJson<ScreenExtendSettingsAckPayload>(payload);
        if (ack == null) return;
        if (Guid.TryParse(ack.SessionId, out var sid)
            && TryForwardRelayJson(peer, sid, MessageType.ScreenExtendSettingsAck, ack,
                downstreamToUpstream: false, setSessionId: id => ack.SessionId = id))
            return;
        if (!ack.Ok && !string.IsNullOrWhiteSpace(ack.Error))
            NotifyUser($"投影设置未生效：{ack.Error}");
    }

    private void HandleFeatureRequest(string peer, byte[] payload)
    {
        var req = MessageCodec.DecodeJson<ScreenExtendFeatureRequestPayload>(payload);
        if (req == null || string.IsNullOrWhiteSpace(req.RequestId)) return;

        if (Guid.TryParse(req.SessionId, out var reqSid)
            && TryForwardRelayJson(peer, reqSid, MessageType.ScreenExtendFeatureRequest, req,
                downstreamToUpstream: true, setSessionId: id => req.SessionId = id))
            return;

        lock (_gate)
        {
            if (_hostPeer == null
                || !string.Equals(_hostPeer, peer, StringComparison.OrdinalIgnoreCase))
                return;
            if (Guid.TryParse(req.SessionId, out var sid) && sid != _hostSessionId)
                return;
        }

        try { FeatureRequestReceived?.Invoke(peer, req); } catch { /* ignore */ }
    }

    private void HandleFeatureResponse(string peer, byte[] payload)
    {
        var resp = MessageCodec.DecodeJson<ScreenExtendFeatureResponsePayload>(payload);
        if (resp == null || string.IsNullOrWhiteSpace(resp.RequestId)) return;

        if (Guid.TryParse(resp.SessionId, out var respSid)
            && TryForwardRelayJson(peer, respSid, MessageType.ScreenExtendFeatureResponse, resp,
                downstreamToUpstream: false, setSessionId: id => resp.SessionId = id))
            return;

        if (_featureRequestWait.TryRemove(resp.RequestId, out var tcs))
            tcs.TrySetResult(resp);

        // 同意后本地 Sink 状态也会经 SessionState 刷新；此处先行乐观更新
        if (resp.Accepted)
        {
            var audioChanged = false;
            var rcChanged = false;
            lock (_gate)
            {
                if (_sinks.TryGetValue(peer, out var s))
                {
                    if (resp.Feature == ScreenExtendFeatureKind.AudioSync)
                    {
                        s.AudioSyncAllowed = true;
                        if (!s.AudioSync)
                        {
                            s.AudioSync = true;
                            audioChanged = true;
                        }
                    }
                    else if (resp.Feature == ScreenExtendFeatureKind.RemoteControl)
                    {
                        s.RemoteControlAllowed = true;
                        if (!s.RemoteControl)
                        {
                            s.RemoteControl = true;
                            rcChanged = true;
                        }
                    }

                    SyncPublic_NoLock();
                }
            }

            if (audioChanged)
            {
                try { AudioSyncChanged?.Invoke(); } catch { /* ignore */ }
            }

            if (rcChanged)
            {
                try { RemoteControlChanged?.Invoke(); } catch { /* ignore */ }
            }
        }
    }

    private void HandleSessionState(string peer, byte[] payload)
    {
        var state = MessageCodec.DecodeJson<ScreenExtendSessionStatePayload>(payload);
        if (state == null) return;

        if (Guid.TryParse(state.SessionId, out var stateSid)
            && TryForwardRelayJson(peer, stateSid, MessageType.ScreenExtendSessionState, state,
                downstreamToUpstream: false, setSessionId: id => state.SessionId = id))
            return;

        var audioChanged = false;
        var rcChanged = false;
        lock (_gate)
        {
            if (!_sinks.TryGetValue(peer, out var s)) return;
            if (Guid.TryParse(state.SessionId, out var sid) && sid != s.SessionId) return;

            if (s.PreferredWidth != state.PreferredWidth) s.PreferredWidth = state.PreferredWidth;
            if (s.PreferredHeight != state.PreferredHeight) s.PreferredHeight = state.PreferredHeight;
            if (state.Fps > 0) s.Fps = state.Fps;
            s.JpegQuality = state.JpegQuality;
            s.CropBlackBars = state.CropBlackBars;
            s.AudioSyncAllowed = state.AudioSyncAllowed;
            s.RemoteControlAllowed = state.RemoteControlAllowed;

            if (s.AudioSync != state.AudioSync)
            {
                s.AudioSync = state.AudioSync;
                audioChanged = true;
            }

            if (s.RemoteControl != state.RemoteControl)
            {
                s.RemoteControl = state.RemoteControl;
                rcChanged = true;
            }

            s.PrivacyHostShield = state.PrivacyHostShield;
            if (state.CpuPercent >= 0) s.RemoteCpuPercent = state.CpuPercent;
            if (state.MemPercent >= 0) s.RemoteMemPercent = state.MemPercent;
            if (state.GpuPercent >= 0) s.RemoteGpuPercent = state.GpuPercent;

            SyncPublic_NoLock();
        }

        try { SessionStateChanged?.Invoke(peer, state); } catch { /* ignore */ }

        if (audioChanged)
        {
            try { AudioSyncChanged?.Invoke(); } catch { /* ignore */ }
        }

        if (rcChanged)
        {
            try { RemoteControlChanged?.Invoke(); } catch { /* ignore */ }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (IsActive || GetSinkPeers().Count > 0)
                StopAsync("dispose").GetAwaiter().GetResult();
        }
        catch { /* ignore */ }

        BrowserHub.InputReceived -= OnBrowserInput;
        BrowserHub.ClipboardFromBrowser -= OnBrowserClipboard;
        BrowserHub.StatusMessage -= Publish;
        BrowserHub.Stop();
        _connections.MessageReceived -= OnPeerMessage;
        _connections.PeerLinkChanged -= OnPeerLinkChanged;
        lock (_gate)
            ResetAll_NoLock();
    }
}
