namespace FlyScreen.Services.ScreenExtend;

/// <summary>对 BGRA 缓冲做黑边裁切（Mac/Linux Host 复用）。</summary>
public sealed class ProjectionBgraCropper
{
    private readonly ProjectionCropHold _hold = new();
    private ProjectionBlackBorder _stable;
    private bool _hasStable;
    private int _frameW;
    private int _frameH;
    private long _lastMeasureMs;
    private const int MeasureIntervalMs = 400;

    public void Reset()
    {
        _hold.Reset();
        _hasStable = false;
        _frameW = _frameH = 0;
        _lastMeasureMs = 0;
    }

    public ProjectionBlackBorder CurrentStable => _hasStable ? _stable : default;
    public bool HasStable => _hasStable;
    public int StableFrameW => _frameW;
    public int StableFrameH => _frameH;

    /// <summary>
    /// 返回是否产生了新缓冲。未裁切时 out 指向入参（同引用）。
    /// </summary>
    public bool TryApply(
        byte[] bgra, int width, int height, int stride, bool enabled,
        out byte[] result, out int outW, out int outH, out int outStride)
    {
        result = bgra;
        outW = width;
        outH = height;
        outStride = stride;
        if (!enabled || width < 32 || height < 32 || bgra.Length == 0)
            return false;

        var now = Environment.TickCount64;
        ProjectionBlackBorder crop;
        if (_hasStable && _frameW == width && _frameH == height && now - _lastMeasureMs < MeasureIntervalMs)
            crop = _stable;
        else
        {
            var measured = ProjectionBlackBorderProbe.MeasureBgra(bgra, width, height, stride);
            crop = _hold.Stabilize(width, height, measured);
            _lastMeasureMs = now;
            if (!crop.IsFullFrame(width, height))
            {
                _stable = crop;
                _frameW = width;
                _frameH = height;
                _hasStable = true;
            }
            else
            {
                _hasStable = false;
                _frameW = _frameH = 0;
            }
        }

        if (crop.IsFullFrame(width, height) || crop.Width <= 0 || crop.Height <= 0)
            return false;

        var rowBytes = Math.Abs(stride);
        outW = crop.Width;
        outH = crop.Height;
        outStride = outW * 4;
        result = new byte[outStride * outH];
        for (var y = 0; y < outH; y++)
        {
            var src = (crop.Top + y) * rowBytes + crop.Left * 4;
            var dst = y * outStride;
            Buffer.BlockCopy(bgra, src, result, dst, outStride);
        }

        return true;
    }
}
