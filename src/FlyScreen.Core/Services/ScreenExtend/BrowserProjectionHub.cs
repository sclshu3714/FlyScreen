using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using FlyScreen.Services.Clipboard;
using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>浏览器投影会话：安全密码、短期 token、多观众最新帧。</summary>
public sealed class BrowserProjectionHub
{
    public const string PeerName = "浏览器";
    public const int DefaultPort = 15157;

    /// <summary>解析本机浏览器投影监听口；无效值回退默认口。</summary>
    public static int ResolvePort(FlyScreen.Models.AppSettings? settings)
    {
        var port = settings?.BrowserPort ?? 0;
        return port is > 0 and <= 65535 ? port : DefaultPort;
    }

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, Viewer> _viewers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _tokens = new(StringComparer.Ordinal);
    private string _securityKey = "";
    private bool _publish;
    private bool _remoteControl;
    private bool _audioSync;
    private bool _clipboardAllowed;
    private int _failCount;
    private long _failUntilMs;
    private byte[]? _lastFrame;
    private int _lastW;
    private int _lastH;
    private ScreenExtendVideoCodec _lastCodec;
    private long _lastTs;
    private long _statTick;
    private long _statBytes;
    private int _statFrames;

    public bool IsPublishing
    {
        get { lock (_gate) return _publish; }
    }

    public bool RemoteControl
    {
        get { lock (_gate) return _remoteControl; }
    }

    public bool AudioSync
    {
        get { lock (_gate) return _audioSync; }
    }

    public event Action<ScreenExtendInputPayload>? InputReceived;
    public event Action<ClipboardInlineData>? ClipboardFromBrowser;
    public event Action<string>? StatusMessage;
    /// <summary>已打包的 FSV1 帧或声音，供中继节点转发。</summary>
    public event Action<byte[]>? PackedMedia;
    public event Action<string>? ClipboardText;
    /// <summary>状态 / 统计 / hello 等控制 JSON，供中继节点转发。旧观众忽略。</summary>
    public event Action<string>? ControlJson;

    public bool PreferJpeg { get; private set; }

    public void RequestJpeg()
    {
        PreferJpeg = true;
        try { StatusMessage?.Invoke("浏览器投影：观众端不支持 H.264，改用 JPEG"); } catch { /* ignore */ }
    }

    public void Configure(string securityKey, bool remoteControl, bool audioSync, bool clipboardAllowed)
    {
        lock (_gate)
        {
            _securityKey = securityKey ?? "";
            _remoteControl = remoteControl;
            _audioSync = audioSync;
            _clipboardAllowed = clipboardAllowed && remoteControl;
            _publish = true;
            PreferJpeg = false;
            _statTick = 0;
            _statBytes = 0;
            _statFrames = 0;
        }
    }

    /// <summary>会话中途开关声音 / 回控 / 剪贴板，不重置 token。</summary>
    public void SetFeatures(bool remoteControl, bool audioSync, bool clipboardAllowed)
    {
        lock (_gate)
        {
            if (!_publish) return;
            _remoteControl = remoteControl;
            _audioSync = audioSync;
            _clipboardAllowed = clipboardAllowed && remoteControl;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _publish = false;
            _tokens.Clear();
            _lastFrame = null;
        }

        foreach (var v in _viewers.Values)
            v.Close("投影已停止");
        _viewers.Clear();
    }

    public bool TryAuth(string? password, out string token, out string error)
    {
        token = "";
        error = "";
        var now = Environment.TickCount64;
        lock (_gate)
        {
            if (!_publish)
            {
                error = "浏览器投影未开启";
                return false;
            }

            if (now < _failUntilMs)
            {
                error = "尝试过多，请稍后再试";
                return false;
            }
        }

        if (!PasswordMatches(password))
        {
            lock (_gate)
            {
                _failCount++;
                if (_failCount >= 5)
                {
                    _failUntilMs = now + 30_000;
                    _failCount = 0;
                }
            }

            error = "安全密码不正确";
            return false;
        }

        lock (_gate) _failCount = 0;
        token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _tokens[token] = now + 12 * 60 * 60 * 1000;
        return true;
    }

    public bool TokenValid(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        if (!_tokens.TryGetValue(token, out var exp)) return false;
        if (Environment.TickCount64 <= exp) return true;
        _tokens.TryRemove(token, out _);
        return false;
    }

    public Viewer AddViewer(string? remote)
    {
        var viewer = new Viewer(Guid.NewGuid().ToString("N"), remote ?? "");
        _viewers[viewer.Id] = viewer;
        PublishStatus($"浏览器投影：观众已接入 {viewer.Remote}（{_viewers.Count}）");
        if (_lastFrame != null)
            viewer.Offer(PackFrame(_lastFrame, _lastW, _lastH, _lastCodec, _lastTs));
        return viewer;
    }

    public void RemoveViewer(Viewer viewer)
    {
        _viewers.TryRemove(viewer.Id, out _);
        viewer.Close("已断开");
        PublishStatus($"浏览器投影：观众已离开（{_viewers.Count}）");
    }

    public IReadOnlyList<(string Id, string Remote)> ListViewers()
        => _viewers.Values.Select(v => (v.Id, v.Remote)).ToList();

    public void Kick(string id)
    {
        if (_viewers.TryRemove(id, out var v))
        {
            v.Close("主机已断开该观众");
            PublishStatus("浏览器投影：已踢下线一名观众");
        }
    }

    public void OfferFrame(ReadOnlyMemory<byte> body, int width, int height, long capturedUnixMs,
        ScreenExtendVideoCodec codec)
    {
        if (!IsPublishing || body.Length == 0) return;
        var packed = PackFrame(body.ToArray(), width, height, codec, capturedUnixMs);
        lock (_gate)
        {
            _lastFrame = body.ToArray();
            _lastW = width;
            _lastH = height;
            _lastCodec = codec;
            _lastTs = capturedUnixMs;
        }

        foreach (var v in _viewers.Values)
            v.Offer(packed);
        NoteFrameStats(packed.Length, width, height, codec);
        try { PackedMedia?.Invoke(packed); } catch { /* ignore */ }
    }

    public void OfferAudio(byte[] pcm, int sampleRate, int channels)
    {
        if (!IsPublishing || !AudioSync || pcm.Length == 0) return;
        var packed = BrowserProjectionWire.Pack(BrowserProjectionWire.KindAudio, false, 0, 0,
            sampleRate, channels, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), pcm);
        foreach (var v in _viewers.Values)
            v.Offer(packed);
        try { PackedMedia?.Invoke(packed); } catch { /* ignore */ }
    }

    public void OfferClipboard(ClipboardInlineData data)
    {
        if (!IsPublishing || !_clipboardAllowed || data == null || data.IsEmpty) return;
        var text = data.Text ?? "";
        if (string.IsNullOrEmpty(text)) return;
        foreach (var v in _viewers.Values)
            v.OfferText(text);
        try { ClipboardText?.Invoke(text); } catch { /* ignore */ }
    }

    public void AcceptInput(ScreenExtendInputPayload input)
    {
        if (!IsPublishing || !RemoteControl || input == null) return;
        try { InputReceived?.Invoke(input); } catch { /* ignore */ }
    }

    public void AcceptClipboardText(string? text)
    {
        if (!IsPublishing || !_clipboardAllowed) return;
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            ClipboardFromBrowser?.Invoke(new ClipboardInlineData { Text = text });
        }
        catch { /* ignore */ }
    }

    public string HelloJson()
    {
        var remote = RemoteControl ? "true" : "false";
        var audio = AudioSync ? "true" : "false";
        bool clip;
        lock (_gate) clip = _clipboardAllowed;
        return "{\"type\":\"hello\",\"remoteControl\":" + remote
               + ",\"audio\":" + audio
               + ",\"clipboard\":" + (clip ? "true" : "false") + "}";
    }

    public void OfferJson(string json)
    {
        if (!IsPublishing || string.IsNullOrWhiteSpace(json)) return;
        foreach (var v in _viewers.Values)
            v.OfferJson(json);
        try { ControlJson?.Invoke(json); } catch { /* ignore */ }
    }

    /// <summary>按窗口折算当前送流码率与帧率，供网页信号面板。</summary>
    public (double Kbps, double Fps, int Width, int Height, string Codec) SnapshotSendStats()
    {
        lock (_gate)
        {
            var now = Environment.TickCount64;
            if (_statTick == 0) _statTick = now;
            var dt = Math.Max(1, now - _statTick);
            var kbps = _statBytes * 8.0 / dt;
            var fps = _statFrames * 1000.0 / dt;
            _statTick = now;
            _statBytes = 0;
            _statFrames = 0;
            return (kbps, fps, _lastW, _lastH, _lastCodec.ToString());
        }
    }

    private void NoteFrameStats(int packedBytes, int width, int height, ScreenExtendVideoCodec codec)
    {
        lock (_gate)
        {
            if (_statTick == 0) _statTick = Environment.TickCount64;
            _statBytes += packedBytes;
            _statFrames++;
            _lastW = width;
            _lastH = height;
            _lastCodec = codec;
        }
    }

    private bool PasswordMatches(string? password)
    {
        string key;
        lock (_gate) key = _securityKey;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(password ?? ""));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return CryptographicOperations.FixedTimeEquals(a, b) && !string.IsNullOrEmpty(key);
    }

    private static byte[] PackFrame(byte[] body, int width, int height, ScreenExtendVideoCodec codec, long ts)
    {
        var kind = codec == ScreenExtendVideoCodec.H264 ? BrowserProjectionWire.KindH264 : BrowserProjectionWire.KindJpeg;
        var key = codec != ScreenExtendVideoCodec.H264 || ScreenExtendFrameCodec.IsH264KeyAccessUnit(body);
        return BrowserProjectionWire.Pack(kind, key, width, height, 0, 0, ts, body);
    }

    private void PublishStatus(string msg)
    {
        try { StatusMessage?.Invoke(msg); } catch { /* ignore */ }
    }

    public sealed class Viewer
    {
        private const int MaxAudioPackets = 12;
        private const int MaxH264Packets = 16;

        private readonly object _gate = new();
        private byte[]? _latestJpeg;
        private readonly Queue<byte[]> _h264 = new();
        private bool _h264NeedKey;
        private readonly Queue<byte[]> _audio = new();
        private string? _text;
        private readonly Queue<string> _json = new();
        private TaskCompletionSource _pulse = NewPulse();

        public Viewer(string id, string remote)
        {
            Id = id;
            Remote = remote;
        }

        public string Id { get; }
        public string Remote { get; }
        public bool Closed { get; private set; }
        public string CloseReason { get; private set; } = "";

        public void Offer(byte[] packet)
        {
            lock (_gate)
            {
                if (Closed) return;
                if (IsAudioPacket(packet))
                {
                    _audio.Enqueue(packet);
                    while (_audio.Count > MaxAudioPackets)
                        _audio.Dequeue();
                }
                else if (IsH264Packet(packet))
                {
                    OfferH264_NoLock(packet);
                }
                else
                {
                    _latestJpeg = packet;
                }

                _pulse.TrySetResult();
            }
        }

        private void OfferH264_NoLock(byte[] packet)
        {
            _latestJpeg = null;
            _h264.Enqueue(packet);
            while (_h264.Count > MaxH264Packets)
            {
                _h264.Dequeue();
                _h264NeedKey = true;
            }

            if (!_h264NeedKey) return;
            while (_h264.Count > 0 && !IsKeyPacket(_h264.Peek()))
                _h264.Dequeue();
            if (_h264.Count > 0)
                _h264NeedKey = false;
        }

        public void OfferText(string text)
        {
            lock (_gate)
            {
                if (Closed) return;
                _text = text;
                _pulse.TrySetResult();
            }
        }

        public void OfferJson(string json)
        {
            lock (_gate)
            {
                if (Closed) return;
                _json.Enqueue(json);
                _pulse.TrySetResult();
            }
        }

        public void Close(string reason)
        {
            lock (_gate)
            {
                Closed = true;
                CloseReason = reason;
                _pulse.TrySetResult();
            }
        }

        public async Task<(byte[]? Binary, string? Text, string[] Json, bool Closed, string Reason)> WaitAsync(CancellationToken ct)
        {
            Task wait;
            lock (_gate)
            {
                if (HasPending_NoLock() || Closed)
                    return Take_NoLock();
                wait = _pulse.Task;
            }

            try { await wait.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return (null, null, [], true, "cancelled"); }

            lock (_gate) return Take_NoLock();
        }

        private bool HasPending_NoLock()
            => _h264.Count > 0 || _latestJpeg != null || _audio.Count > 0 || _text != null || _json.Count > 0;

        private (byte[]? Binary, string? Text, string[] Json, bool Closed, string Reason) Take_NoLock()
        {
            byte[]? bin = null;
            // 画面优先于声音。外网发送慢时若先抽 PCM，视频会被声音队列饿死。
            if (_h264.Count > 0)
                bin = _h264.Dequeue();
            else if (_latestJpeg != null)
            {
                bin = _latestJpeg;
                _latestJpeg = null;
            }
            else if (_audio.Count > 0)
                bin = _audio.Dequeue();

            var text = _text;
            var json = _json.Count == 0 ? [] : _json.ToArray();
            _text = null;
            _json.Clear();
            _pulse = NewPulse();
            return (bin, text, json, Closed, CloseReason);
        }

        private static bool IsAudioPacket(byte[] packet)
            => packet.Length > 4 && packet[4] == BrowserProjectionWire.KindAudio;

        private static bool IsH264Packet(byte[] packet)
            => packet.Length > 4 && packet[4] == BrowserProjectionWire.KindH264;

        private static bool IsKeyPacket(byte[] packet)
            => packet.Length > 5 && (packet[5] & 1) != 0;

        private static TaskCompletionSource NewPulse()
            => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
