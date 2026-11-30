using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace FlyScreen.Linux.ScreenExtend;

/// <summary>BGRA32 → JPEG（Linux 无 System.Drawing GDI+）。</summary>
internal static class LinuxJpeg
{
    public static byte[]? EncodeBgra(byte[] bgra, int width, int height, int stride, int quality, int maxEdge)
    {
        if (bgra == null || width <= 0 || height <= 0 || stride < width * 4)
            return null;

        try
        {
            var tight = CopyTight(bgra, width, height, stride);
            using var image = Image.LoadPixelData<Bgra32>(tight, width, height);

            if (maxEdge > 0)
            {
                var longEdge = Math.Max(width, height);
                if (longEdge > maxEdge)
                {
                    var scale = maxEdge / (double)longEdge;
                    var outW = Math.Max(1, (int)(width * scale));
                    var outH = Math.Max(1, (int)(height * scale));
                    image.Mutate(c => c.Resize(outW, outH));
                }
            }

            using var ms = new MemoryStream();
            var encoder = new JpegEncoder { Quality = Math.Clamp(quality, 1, 100) };
            image.Save(ms, encoder);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public static (int W, int H) Fit(int w, int h, int maxEdge)
    {
        if (maxEdge <= 0) return (w, h);
        var longEdge = Math.Max(w, h);
        if (longEdge <= maxEdge) return (w, h);
        var scale = maxEdge / (double)longEdge;
        return (Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
    }

    /// <summary>按长边缩放并返回紧凑 BGRA（stride = width*4）。</summary>
    public static (byte[] Bgra, int Width, int Height, int Stride)? ScaleBgra(
        byte[] bgra, int width, int height, int stride, int maxEdge)
    {
        if (bgra == null || width <= 0 || height <= 0 || stride < width * 4)
            return null;
        try
        {
            var tight = CopyTight(bgra, width, height, stride);
            using var image = Image.LoadPixelData<Bgra32>(tight, width, height);
            var (outW, outH) = Fit(width, height, maxEdge);
            outW &= ~1;
            outH &= ~1;
            if (outW < 2 || outH < 2) return null;
            if (outW != width || outH != height)
                image.Mutate(c => c.Resize(outW, outH));

            var dst = new byte[outW * outH * 4];
            image.CopyPixelDataTo(dst);
            return (dst, outW, outH, outW * 4);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] CopyTight(byte[] bgra, int width, int height, int stride)
    {
        var rowBytes = width * 4;
        if (stride == rowBytes) return bgra;
        var tight = new byte[rowBytes * height];
        for (var y = 0; y < height; y++)
            Buffer.BlockCopy(bgra, y * stride, tight, y * rowBytes, rowBytes);
        return tight;
    }
}
