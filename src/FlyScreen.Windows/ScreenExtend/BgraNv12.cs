namespace FlyScreen.ScreenExtend;

/// <summary>BGRA32 → NV12（BT.601 full range），供 MF H.264 输入。</summary>
internal static class BgraNv12
{
    public static byte[] Convert(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        width &= ~1;
        height &= ~1;
        if (width <= 0 || height <= 0)
            return [];

        var ySize = width * height;
        var nv12 = new byte[ySize + ySize / 2];
        var uvOff = ySize;

        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            var yRow = y * width;
            for (var x = 0; x < width; x++)
            {
                var i = row + x * 4;
                var b = bgra[i];
                var g = bgra[i + 1];
                var r = bgra[i + 2];
                nv12[yRow + x] = (byte)Math.Clamp(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16, 0, 255);
            }
        }

        for (var y = 0; y < height; y += 2)
        {
            var row0 = y * stride;
            var row1 = (y + 1) * stride;
            var uvRow = uvOff + (y / 2) * width;
            for (var x = 0; x < width; x += 2)
            {
                var i0 = row0 + x * 4;
                var i1 = row0 + (x + 1) * 4;
                var i2 = row1 + x * 4;
                var i3 = row1 + (x + 1) * 4;
                var b = (bgra[i0] + bgra[i1] + bgra[i2] + bgra[i3]) / 4;
                var g = (bgra[i0 + 1] + bgra[i1 + 1] + bgra[i2 + 1] + bgra[i3 + 1]) / 4;
                var r = (bgra[i0 + 2] + bgra[i1 + 2] + bgra[i2 + 2] + bgra[i3 + 2]) / 4;
                nv12[uvRow + x] = (byte)Math.Clamp(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128, 0, 255);
                nv12[uvRow + x + 1] = (byte)Math.Clamp(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128, 0, 255);
            }
        }

        return nv12;
    }
}
