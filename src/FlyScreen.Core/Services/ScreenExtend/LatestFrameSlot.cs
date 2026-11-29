using FlyScreen.Services.Network;

namespace FlyScreen.Services.ScreenExtend;

/// <summary>
/// 接收端只保留最新一帧。UI 还在画上一帧时，后到的帧覆盖槽位，不排队解码。
/// 多 Tab 时带 peer，解码后投到对应标签。
/// </summary>
public sealed class LatestFrameSlot
{
    private readonly object _gate = new();
    private byte[]? _body;
    private int _width;
    private int _height;
    private long _capturedUnixMs;
    private string _peer = "";
    private ScreenExtendVideoCodec _codec = ScreenExtendVideoCodec.Jpeg;
    private int _gen;
    private bool _posted;

    /// <summary>写入最新帧。返回 true 时调用方需要安排一次 UI 呈现。</summary>
    public bool Offer(ReadOnlyMemory<byte> body, int width, int height, long capturedUnixMs = 0,
        string peer = "", ScreenExtendVideoCodec codec = ScreenExtendVideoCodec.Jpeg)
    {
        if (body.Length == 0 || width <= 0 || height <= 0) return false;
        lock (_gate)
        {
            _body = body.ToArray();
            _width = width;
            _height = height;
            _capturedUnixMs = capturedUnixMs;
            _peer = peer ?? "";
            _codec = codec;
            _gen++;
            if (_posted) return false;
            _posted = true;
            return true;
        }
    }

    /// <summary>取出当前最新帧。没有待显示的帧时返回 false。</summary>
    public bool TryTake(out byte[] body, out int width, out int height, out int generation)
        => TryTake(out body, out width, out height, out _, out generation, out _, out _);

    public bool TryTake(out byte[] body, out int width, out int height, out long capturedUnixMs,
        out int generation)
        => TryTake(out body, out width, out height, out capturedUnixMs, out generation, out _, out _);

    public bool TryTake(out byte[] body, out int width, out int height, out long capturedUnixMs,
        out int generation, out string peer)
        => TryTake(out body, out width, out height, out capturedUnixMs, out generation, out peer, out _);

    public bool TryTake(out byte[] body, out int width, out int height, out long capturedUnixMs,
        out int generation, out string peer, out ScreenExtendVideoCodec codec)
    {
        lock (_gate)
        {
            _posted = false;
            if (_body == null)
            {
                body = [];
                width = 0;
                height = 0;
                capturedUnixMs = 0;
                generation = 0;
                peer = "";
                codec = ScreenExtendVideoCodec.Jpeg;
                return false;
            }

            body = _body;
            width = _width;
            height = _height;
            capturedUnixMs = _capturedUnixMs;
            generation = _gen;
            peer = _peer;
            codec = _codec;
            _body = null;
            return true;
        }
    }

    /// <summary>槽里是否还有还没取走的帧。</summary>
    public bool HasPending
    {
        get
        {
            lock (_gate) return _body != null;
        }
    }

    /// <summary>异步解码结束后，这一代是否仍是最新帧。</summary>
    public bool IsCurrent(int generation)
    {
        lock (_gate) return generation == _gen;
    }

    /// <summary>会话结束：丢掉待显示帧，并让进行中的解码结果失效。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _body = null;
            _peer = "";
            _posted = false;
            _codec = ScreenExtendVideoCodec.Jpeg;
            _gen++;
        }
    }
}
