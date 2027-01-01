namespace FlyScreen.Services.ScreenExtend;

/// <summary>
/// 画面与声音分通道后，按采集时间把声音对齐到已收到的画面。
/// 声音最多超前画面一小段；画面卡住时最多再等有限时间，避免把声音重新卡住。
/// 每个投影（对端）各自一份状态。
/// </summary>
public sealed class ProjectionAvAligner
{
    public const int MaxLeadMs = 100;
    public const int MaxHoldMs = 160;
    public const int FirstFrameWaitMs = 280;

    private readonly object _gate = new();
    private readonly Dictionary<string, PeerState> _peers = new(StringComparer.OrdinalIgnoreCase);

    public bool HasPending
    {
        get
        {
            lock (_gate)
            {
                foreach (var state in _peers.Values)
                {
                    if (state.Pending.Count > 0) return true;
                }

                return false;
            }
        }
    }

    public void NoteVideo(string peer, long capturedUnixMs)
    {
        if (string.IsNullOrWhiteSpace(peer) || capturedUnixMs <= 0) return;
        lock (_gate)
            Get(peer).VideoCaptured = capturedUnixMs;
    }

    public void Enqueue(string peer, byte[] pcm, int sampleRate, int channels, long capturedUnixMs, long nowTick)
    {
        if (string.IsNullOrWhiteSpace(peer) || pcm.Length == 0) return;
        lock (_gate)
        {
            var state = Get(peer);
            if (state.Pending.Count == 0)
                state.FirstPendingTick = nowTick;
            state.Pending.Enqueue(new Pending(pcm, sampleRate, channels, capturedUnixMs, nowTick));
        }
    }

    public List<Pending> TakeReady(string peer, long nowTick)
    {
        var ready = new List<Pending>();
        if (string.IsNullOrWhiteSpace(peer)) return ready;
        lock (_gate)
        {
            if (!_peers.TryGetValue(peer, out var state)) return ready;
            while (state.Pending.Count > 0)
            {
                var next = state.Pending.Peek();
                if (!IsReady(state, next, nowTick))
                    break;
                ready.Add(state.Pending.Dequeue());
            }

            if (state.Pending.Count == 0)
                state.FirstPendingTick = 0;
        }

        return ready;
    }

    public List<(string Peer, Pending Packet)> TakeReadyAll(long nowTick)
    {
        var ready = new List<(string, Pending)>();
        lock (_gate)
        {
            foreach (var kv in _peers)
            {
                var state = kv.Value;
                while (state.Pending.Count > 0)
                {
                    var next = state.Pending.Peek();
                    if (!IsReady(state, next, nowTick))
                        break;
                    ready.Add((kv.Key, state.Pending.Dequeue()));
                }

                if (state.Pending.Count == 0)
                    state.FirstPendingTick = 0;
            }
        }

        return ready;
    }

    public void Clear(string? peer)
    {
        lock (_gate)
        {
            if (peer == null)
            {
                _peers.Clear();
                return;
            }

            _peers.Remove(peer);
        }
    }

    private static bool IsReady(PeerState state, Pending next, long nowTick)
    {
        if (next.CapturedUnixMs <= 0)
            return true;
        if (nowTick - next.ArrivedTick >= MaxHoldMs)
            return true;
        if (state.VideoCaptured <= 0)
            return state.FirstPendingTick > 0 && nowTick - state.FirstPendingTick >= FirstFrameWaitMs;
        return next.CapturedUnixMs <= state.VideoCaptured + MaxLeadMs;
    }

    private PeerState Get(string peer)
    {
        if (!_peers.TryGetValue(peer, out var state))
        {
            state = new PeerState();
            _peers[peer] = state;
        }

        return state;
    }

    public readonly record struct Pending(
        byte[] Pcm, int SampleRate, int Channels, long CapturedUnixMs, long ArrivedTick);

    private sealed class PeerState
    {
        public long VideoCaptured;
        public long FirstPendingTick;
        public Queue<Pending> Pending { get; } = new();
    }
}
