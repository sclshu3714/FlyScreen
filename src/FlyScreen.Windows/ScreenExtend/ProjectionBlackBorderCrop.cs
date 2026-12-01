using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.ScreenExtend;

/// <summary>Win 投影 Host：在编码前裁掉画面黑边。</summary>
public sealed class ProjectionBlackBorderCrop
{
    private readonly ProjectionCropHold _hold = new();
    private ProjectionBlackBorder _stable;
    private bool _hasStable;
    private int _frameW;
    private int _frameH;
    private long _lastMeasureMs;
    private byte[]? _probeBuf;
    private const int MeasureIntervalMs = 400;

    public void Reset()
    {
        _hold.Reset();
        _hasStable = false;
        _frameW = _frameH = 0;
        _lastMeasureMs = 0;
    }

    /// <summary>若无需裁切返回原图引用；否则返回新 Bitmap（调用方 Dispose）。</summary>
    public Bitmap Apply(Bitmap source, bool enabled)
    {
        if (!enabled || source.Width < 32 || source.Height < 32)
            return source;

        var crop = Resolve(source);
        if (crop.IsFullFrame(source.Width, source.Height)
            || crop.Width <= 0 || crop.Height <= 0
            || crop.Width > source.Width || crop.Height > source.Height)
            return source;

        return source.Clone(
            new Rectangle(crop.Left, crop.Top, crop.Width, crop.Height),
            source.PixelFormat);
    }

    public ProjectionBlackBorder CurrentStable => _hasStable ? _stable : default;
    public bool HasStable => _hasStable;
    public int StableFrameW => _frameW;
    public int StableFrameH => _frameH;

    private ProjectionBlackBorder Resolve(Bitmap source)
    {
        var w = source.Width;
        var h = source.Height;
        var now = Environment.TickCount64;
        if (_hasStable && _frameW == w && _frameH == h && now - _lastMeasureMs < MeasureIntervalMs)
            return _stable;

        // 统一拷成 32bpp BGRA 再探测
        using var argb = source.PixelFormat == PixelFormat.Format32bppArgb
            ? null
            : new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var probe = argb ?? source;
        if (argb != null)
        {
            using var g = Graphics.FromImage(argb);
            g.DrawImageUnscaled(source, 0, 0);
        }

        var data = probe.LockBits(
            new Rectangle(0, 0, w, h),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var needed = stride * h;
            if (_probeBuf == null || _probeBuf.Length < needed)
                _probeBuf = new byte[needed];
            Marshal.Copy(data.Scan0, _probeBuf, 0, needed);
            var measured = ProjectionBlackBorderProbe.MeasureBgra(_probeBuf.AsSpan(0, needed), w, h, stride);
            var crop = _hold.Stabilize(w, h, measured);
            _lastMeasureMs = now;
            if (!crop.IsFullFrame(w, h))
            {
                _stable = crop;
                _frameW = w;
                _frameH = h;
                _hasStable = true;
            }
            else
            {
                _hasStable = false;
                _frameW = _frameH = 0;
            }

            return crop;
        }
        finally
        {
            probe.UnlockBits(data);
        }
    }
}
