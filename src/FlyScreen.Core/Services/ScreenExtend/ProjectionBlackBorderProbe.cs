namespace FlyScreen.Services.ScreenExtend;

/// <summary>
/// 从 BGRA 帧探测黑边（与 Android 采集端 MeasureBorder 同策略）。
/// 平台在编码前裁切时复用。
/// </summary>
public static class ProjectionBlackBorderProbe
{
    /// <summary>BGRA 每像素 4 字节；stride 可为负（底向上）时取绝对值行距。</summary>
    public static ProjectionBlackBorder MeasureBgra(
        ReadOnlySpan<byte> bgra, int width, int height, int stride, int lumaMax = 10)
    {
        if (width < 32 || height < 32 || bgra.IsEmpty)
            return new ProjectionBlackBorder(0, 0, Math.Max(width, 0), Math.Max(height, 0));

        var rowStride = Math.Abs(stride);
        if (rowStride < width * 4 || bgra.Length < rowStride * height)
            return new ProjectionBlackBorder(0, 0, width, height);

        var top = MeasureBorder(bgra, width, height, rowStride, horizontal: true, fromStart: true, lumaMax);
        var bottom = MeasureBorder(bgra, width, height, rowStride, horizontal: true, fromStart: false, lumaMax);
        var left = MeasureBorder(bgra, width, height, rowStride, horizontal: false, fromStart: true, lumaMax);
        var right = MeasureBorder(bgra, width, height, rowStride, horizontal: false, fromStart: false, lumaMax);
        return ProjectionBlackBorder.FromInsets(width, height, left, top, right, bottom);
    }

    private static int MeasureBorder(
        ReadOnlySpan<byte> bgra, int width, int height, int stride,
        bool horizontal, bool fromStart, int lumaMax)
    {
        var span = horizontal ? height : width;
        var maxInset = Math.Min(span * 45 / 100, span - 1);
        if (maxInset <= 0) return 0;

        var startPos = fromStart ? 0 : span - 1;
        if (!LineIsBlack(bgra, width, height, stride, horizontal, startPos, lumaMax))
            return 0;

        var far = maxInset - 1;
        var farPos = fromStart ? far : span - 1 - far;
        if (LineIsBlack(bgra, width, height, stride, horizontal, farPos, lumaMax))
            return 0;

        var lo = 0;
        var hi = far;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            var pos = fromStart ? mid : span - 1 - mid;
            if (LineIsBlack(bgra, width, height, stride, horizontal, pos, lumaMax))
                lo = mid;
            else
                hi = mid;
        }

        return hi;
    }

    private static bool LineIsBlack(
        ReadOnlySpan<byte> bgra, int width, int height, int stride,
        bool horizontal, int pos, int lumaMax)
    {
        if (horizontal)
        {
            if ((uint)pos >= (uint)height) return false;
            var row = bgra.Slice(pos * stride, width * 4);
            for (var x = 0; x < width; x += Math.Max(1, width / 64))
            {
                var i = x * 4;
                var b = row[i];
                var g = row[i + 1];
                var r = row[i + 2];
                // BT.601 近似
                var luma = (r * 30 + g * 59 + b * 11) / 100;
                if (luma > lumaMax) return false;
            }

            return true;
        }

        if ((uint)pos >= (uint)width) return false;
        for (var y = 0; y < height; y += Math.Max(1, height / 64))
        {
            var i = y * stride + pos * 4;
            var b = bgra[i];
            var g = bgra[i + 1];
            var r = bgra[i + 2];
            var luma = (r * 30 + g * 59 + b * 11) / 100;
            if (luma > lumaMax) return false;
        }

        return true;
    }
}
