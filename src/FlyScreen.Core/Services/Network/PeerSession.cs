using System.IO;
using System.Net.Sockets;
using System.Threading.Channels;
using FlyScreen.Services;

namespace FlyScreen.Services.Network;

/// <summary>
/// 单个 TCP 连接上的双向会话。读写分离，发送队列避免阻塞输入线程；收包只入队，处理另开派发循环。
/// </summary>
public sealed class PeerSession : IAsyncDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly Channel<OutItem> _sendQueue = Channel.CreateUnbounded<OutItem>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
        AllowSynchronousContinuations = false
    });
    private readonly object _latestGate = new();
    private byte[]? _latestFrame;
    private byte[]? _latestPayload;
    private MessageType _latestType;
    private bool _latestQueued;
    private readonly Channel<NetMessage> _recvDispatch = Channel.CreateUnbounded<NetMessage>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = true,
        AllowSynchronousContinuations = false
    });
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _sendLoop;
    private readonly Task _recvLoop;
    private readonly Task _recvDispatchLoop;
    private DateTime _lastRecvUtc = DateTime.UtcNow;
    private DateTime _lastSendUtc = DateTime.UtcNow;
    private int _framesSent;
    private int _disposed;

    public string PeerName { get; private set; } = "";
    /// <summary>对端身份键（<c>dev:{deviceId}</c>，旧端回退机器名）：同名两台靠它区分。</summary>
    public string PeerIdKey { get; private set; } = "";
    public string PeerIp { get; }
    /// <summary>本机在本次 TCP 连接上使用的 IPv4（socket 本地端点，即对端看到的我方地址）。</summary>
    public string LocalIp { get; }
    public bool IsOutbound { get; }
    public bool Authenticated { get; private set; }
    /// <summary>是否为大块传输通道（与控制面键鼠分离）。</summary>
    public bool IsBulkChannel { get; private set; }
    /// <summary>是否为投影画面通道。</summary>
    public bool IsMediaChannel { get; private set; }
    /// <summary>是否为投影声音通道。</summary>
    public bool IsAudioChannel { get; private set; }
    /// <summary>大块、画面或声音通道：发送要等队列空位，避免整段数据堆进内存。</summary>
    public bool IsPacedChannel => IsBulkChannel || IsMediaChannel || IsAudioChannel;
    private SemaphoreSlim? _queueSlots;
    private readonly Channel<OutItem> _interactiveQueue = Channel.CreateUnbounded<OutItem>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
        AllowSynchronousContinuations = false
    });
    private int _interactiveQueued;
    /// <summary>对端握手身份（认证后填写）。</summary>
    public PeerRemoteInfo RemoteInfo { get; private set; } = new();
    public DateTime LastRecvUtc => _lastRecvUtc;
    public DateTime LastSendUtc => _lastSendUtc;
    /// <summary>
    /// 以收发循环是否已收尾为准。<see cref="TcpClient.Connected"/> 在仍能收发时也可能为 false，
    /// 拿它判断会把正在投影的通道当成掉线并被新连接顶掉。
    /// </summary>
    public bool IsAlive => Volatile.Read(ref _disposed) == 0;

    public event Action<PeerSession, NetMessage>? MessageReceived;
    public event Action<PeerSession, Exception?>? Disconnected;

    public PeerSession(TcpClient client, bool isOutbound)
    {
        _client = client;
        _client.NoDelay = true;
        _client.ReceiveBufferSize = 1024 * 1024;
        _client.SendBufferSize = 1024 * 1024;
        _stream = client.GetStream();
        IsOutbound = isOutbound;
        PeerIp = NicService.NormalizeIpv4((client.Client.RemoteEndPoint as System.Net.IPEndPoint)?.Address.ToString());
        LocalIp = NicService.NormalizeIpv4((client.Client.LocalEndPoint as System.Net.IPEndPoint)?.Address.ToString());
        _sendLoop = Task.Run(SendLoopAsync);
        _recvLoop = Task.Run(RecvLoopAsync);
        _recvDispatchLoop = Task.Run(RecvDispatchLoopAsync);
    }

    public void SetPeerIdentity(string name, PeerRemoteInfo? remote = null, bool isBulkChannel = false,
        bool isMediaChannel = false, bool isAudioChannel = false)
    {
        PeerName = name;
        PeerIdKey = PeerId.For(remote?.DeviceId, name);
        Authenticated = true;
        IsBulkChannel = isBulkChannel;
        IsMediaChannel = isMediaChannel;
        IsAudioChannel = isAudioChannel;
        if (remote != null)
            RemoteInfo = remote;
        if (isMediaChannel)
        {
            try
            {
                _client.SendBufferSize = 256 * 1024;
                _client.ReceiveBufferSize = 256 * 1024;
            }
            catch { /* 已连接时部分系统不允许再改缓冲 */ }
            _queueSlots ??= new SemaphoreSlim(FileTransferLimits.MediaQueueFrames, FileTransferLimits.MediaQueueFrames);
        }
        else if (isAudioChannel)
        {
            _queueSlots ??= new SemaphoreSlim(FileTransferLimits.AudioQueueFrames, FileTransferLimits.AudioQueueFrames);
        }
        else if (isBulkChannel)
        {
            _queueSlots ??= new SemaphoreSlim(FileTransferLimits.BulkQueueFrames, FileTransferLimits.BulkQueueFrames);
        }
    }

    public async ValueTask SendAsync(MessageType type, byte[]? payload = null)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        var frame = MessageCodec.Encode(type, payload ?? []);
        var keepalive = type is MessageType.Heartbeat or MessageType.HeartbeatAck;
        await EnqueueAsync(
            OutItem.Raw(frame),
            interactive: keepalive || IsInteractiveFrame(type),
            waitSlot: !keepalive).ConfigureAwait(false);
    }

    private static bool IsInteractiveFrame(MessageType type)
    {
        if (BulkSendScope.Current == BulkSendClass.Interactive)
            return true;
        return type is MessageType.ClipboardInlineChunk or MessageType.ClipboardInlineComplete
            or MessageType.ClipboardImageChunk or MessageType.ClipboardImageComplete
            or MessageType.FileAccept or MessageType.FileProgressAck or MessageType.FileCompleteAck
            or MessageType.FileAbort
            or MessageType.ScreenExtendAudio;
    }

    private async Task EnqueueAsync(OutItem item, bool interactive, bool waitSlot = true)
    {
        var slots = waitSlot ? _queueSlots : null;
        if (slots != null)
        {
            try { await slots.WaitAsync(_cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            if (Volatile.Read(ref _disposed) != 0)
            {
                try { slots.Release(); } catch { /* ignore */ }
                return;
            }

            item.HoldsSlot = true;
        }

        var preferInteractive = interactive && IsPacedChannel;
        var queue = preferInteractive ? _interactiveQueue : _sendQueue;
        if (!queue.Writer.TryWrite(item))
        {
            if (item.HoldsSlot)
                slots?.Release();
            return;
        }

        if (preferInteractive)
            Interlocked.Increment(ref _interactiveQueued);
    }

    /// <summary>
    /// 同类型大帧只保留最新一份。发送循环还没写到时，后到的帧覆盖前一帧，避免投影画面在队列里越积越卡。
    /// </summary>
    public void SendLatest(MessageType type, byte[]? payload = null)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        payload ??= [];
        lock (_latestGate)
        {
            if (_latestFrame != null
                && _latestType == MessageType.ScreenExtendFrame
                && type == MessageType.ScreenExtendFrame
                && _latestPayload != null
                && ScreenExtendFrameCodec.ShouldKeepUnsentH264KeyFrame(_latestPayload, payload))
            {
                return;
            }

            _latestPayload = payload;
            _latestType = type;
            _latestFrame = MessageCodec.Encode(type, payload);
            if (_latestQueued) return;
            _latestQueued = true;
        }

        _sendQueue.Writer.TryWrite(OutItem.LatestMark);
    }

    public ValueTask SendRawAsync(byte[] frame)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return ValueTask.CompletedTask;
        _sendQueue.Writer.TryWrite(OutItem.Raw(frame));
        return ValueTask.CompletedTask;
    }

    /// <summary>入队并等到发送循环写出该帧。拒绝握手后须先写出再关套接字，否则对端收不到原因。</summary>
    public async Task SendRawAndWaitAsync(byte[] frame, int timeoutMs = 400)
    {
        var seen = Volatile.Read(ref _framesSent);
        await SendRawAsync(frame).ConfigureAwait(false);
        var start = Environment.TickCount64;
        while (Environment.TickCount64 - start < timeoutMs)
        {
            if (Volatile.Read(ref _framesSent) > seen)
                return;
            if (Volatile.Read(ref _disposed) != 0)
                return;
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    public async Task SendAndFlushAsync(MessageType type, byte[]? payload = null, CancellationToken ct = default)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var frame = MessageCodec.Encode(type, payload ?? []);
        await _stream.WriteAsync(frame, ct).ConfigureAwait(false);
        await _stream.FlushAsync(ct).ConfigureAwait(false);
        _lastSendUtc = DateTime.UtcNow;
    }

    private async Task SendLoopAsync()
    {
        try
        {
            while (Volatile.Read(ref _disposed) == 0)
            {
                if (!TryDequeueOutbound(out var item))
                {
                    var mainWait = _sendQueue.Reader.WaitToReadAsync();
                    var interactiveWait = _interactiveQueue.Reader.WaitToReadAsync();
                    if (mainWait.IsCompleted && interactiveWait.IsCompleted
                        && !mainWait.Result && !interactiveWait.Result)
                        break;
                    if (interactiveWait.IsCompleted && !interactiveWait.Result)
                    {
                        if (!await mainWait.ConfigureAwait(false))
                            break;
                        continue;
                    }

                    if (mainWait.IsCompleted && !mainWait.Result)
                    {
                        if (!await interactiveWait.ConfigureAwait(false))
                            break;
                        continue;
                    }

                    await Task.WhenAny(mainWait.AsTask(), interactiveWait.AsTask()).ConfigureAwait(false);
                    continue;
                }

                if (Volatile.Read(ref _disposed) != 0)
                    return;

                var frame = ResolveOutbound(item);
                if (frame == null)
                {
                    ReleaseQueueSlot(item);
                    continue;
                }

                await _stream.WriteAsync(frame.AsMemory()).ConfigureAwait(false);
                _lastSendUtc = DateTime.UtcNow;
                Interlocked.Increment(ref _framesSent);
                ReleaseQueueSlot(item);
            }
        }
        catch (Exception ex) when (IsBenignShutdown(ex))
        {
            // 正常关闭
        }
        catch (Exception ex)
        {
            RaiseDisconnected(ex);
        }
    }

    private async Task RecvLoopAsync()
    {
        var header = new byte[MessageCodec.HeaderSize];
        try
        {
            while (Volatile.Read(ref _disposed) == 0)
            {
                // 不用 CancellationToken 取消 ReadAsync，避免关闭时抛 OperationCanceledException
                if (!await TryReadExactAsync(_stream, header).ConfigureAwait(false))
                    break;

                var type = (MessageType)header[0];
                var len = BitConverter.ToInt32(header, 1);
                if (len < 0 || len > MessageCodec.MaxPayload)
                {
                    AppLog.Warn($"非法帧长度 {len} type={(byte)type} peer={PeerName}");
                    throw new InvalidDataException($"非法帧长度: {len}");
                }

                var payload = len == 0 ? [] : new byte[len];
                if (len > 0 && !await TryReadExactAsync(_stream, payload).ConfigureAwait(false))
                    break;

                if (Volatile.Read(ref _disposed) != 0)
                    break;

                _lastRecvUtc = DateTime.UtcNow;
                // 只入队：处理（含键鼠注入）放到派发循环，避免收包线程被 SendInput/钩子堵住后链路被拆
                if (!_recvDispatch.Writer.TryWrite(new NetMessage(type, payload)))
                    break;
            }
        }
        catch (Exception ex) when (IsBenignShutdown(ex))
        {
            RaiseDisconnected(ex);
            return;
        }
        catch (Exception ex)
        {
            RaiseDisconnected(ex);
            return;
        }
        finally
        {
            try { _recvDispatch.Writer.TryComplete(); } catch { /* ignore */ }
            RaiseDisconnected(null);
        }
    }

    private async Task RecvDispatchLoopAsync()
    {
        try
        {
            await foreach (var msg in _recvDispatch.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                if (Volatile.Read(ref _disposed) != 0)
                    break;
                try
                {
                    MessageReceived?.Invoke(this, msg);
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"会话消息处理异常 peer={PeerName} type={msg.Type}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (IsBenignShutdown(ex))
        {
            // 正常关闭
        }
        catch (Exception ex)
        {
            AppLog.Warn($"会话派发循环异常 peer={PeerName}: {ex.Message}");
        }
    }

    /// <summary>读满 buffer；对端关闭或本机释放时返回 false，不向外抛取消异常。</summary>
    private async Task<bool> TryReadExactAsync(Stream stream, byte[] buffer)
    {
        var offset = 0;
        try
        {
            while (offset < buffer.Length)
            {
                if (Volatile.Read(ref _disposed) != 0)
                    return false;

                var n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset))
                    .ConfigureAwait(false);
                if (n == 0)
                    return false;
                offset += n;
            }

            return true;
        }
        catch (Exception ex) when (IsBenignShutdown(ex))
        {
            return false;
        }
    }

    private static bool IsBenignShutdown(Exception ex) =>
        ex is OperationCanceledException
            or ObjectDisposedException
            or EndOfStreamException
            or IOException
            or SocketException
            or ChannelClosedException;

    private void RaiseDisconnected(Exception? ex)
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try { _sendQueue.Writer.TryComplete(); } catch { /* ignore */ }
        try { _interactiveQueue.Writer.TryComplete(); } catch { /* ignore */ }
        try { _recvDispatch.Writer.TryComplete(); } catch { /* ignore */ }
        try { _queueSlots?.Release(); } catch { /* 唤醒等待空位的发送 */ }

        // 优雅停机：先 Shutdown 唤醒挂起的 ReadAsync，让它返回 0 走正常收尾。
        // 直接 Close/Dispose 会让挂起的读以 SocketError.OperationAborted 抛出
        // “Unable to read data from the transport connection: 由于线程退出或应用程序请求，已中止 I/O 操作。”
        try { _client.Client?.Shutdown(SocketShutdown.Both); } catch { /* 已断开 */ }

        try
        {
            if (!_cts.IsCancellationRequested)
                _cts.Cancel();
        }
        catch { /* ignore */ }

        try { Disconnected?.Invoke(this, ex); } catch { /* ignore */ }
    }

    public async ValueTask DisposeAsync()
    {
        RaiseDisconnected(null);
        try
        {
            await Task.WhenAll(_sendLoop, _recvLoop, _recvDispatchLoop).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch { /* ignore timeout / faults */ }

        // 收发循环已退出（或超时兜底）后再真正关套接字，避免打断仍在挂起的读写
        try { _stream.Dispose(); } catch { /* ignore */ }
        try { _client.Close(); } catch { /* ignore */ }
        try { _cts.Dispose(); } catch { /* ignore */ }
        try { _queueSlots?.Dispose(); } catch { /* ignore */ }
    }

    private bool TryDequeueOutbound(out OutItem item)
    {
        if (IsPacedChannel && _interactiveQueue.Reader.TryRead(out item!))
        {
            Interlocked.Decrement(ref _interactiveQueued);
            return true;
        }

        return _sendQueue.Reader.TryRead(out item!);
    }

    private void ReleaseQueueSlot(OutItem item)
    {
        if (item.Latest || !item.HoldsSlot) return;
        try { _queueSlots?.Release(); } catch { /* ignore */ }
    }

    private byte[]? ResolveOutbound(OutItem item)
    {
        if (!item.Latest) return item.Frame;
        lock (_latestGate)
        {
            var frame = _latestFrame;
            _latestFrame = null;
            _latestPayload = null;
            _latestQueued = false;
            return frame;
        }
    }

    private sealed class OutItem
    {
        public byte[]? Frame { get; private init; }
        public bool Latest { get; private init; }
        public bool HoldsSlot { get; set; }
        public static OutItem LatestMark { get; } = new() { Latest = true };
        public static OutItem Raw(byte[] frame) => new() { Frame = frame };
    }
}

/// <summary>当前异步发送属于交互小文件还是大文件。大块通道据此让小文件先发。</summary>
public static class BulkSendScope
{
    private static readonly AsyncLocal<BulkSendClass?> CurrentClass = new();

    public static BulkSendClass Current => CurrentClass.Value ?? BulkSendClass.Large;

    public static IDisposable Enter(BulkSendClass sendClass)
    {
        var previous = CurrentClass.Value;
        CurrentClass.Value = sendClass;
        return new Pop(previous);
    }

    private sealed class Pop(BulkSendClass? previous) : IDisposable
    {
        public void Dispose() => CurrentClass.Value = previous;
    }
}
