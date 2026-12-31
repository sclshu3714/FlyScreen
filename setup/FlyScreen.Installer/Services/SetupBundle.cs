using System.IO;
using System.IO.Compression;
using System.Text;

namespace FlyScreen.Installer.Services;

/// <summary>
/// 单文件安装包把 payload.zip 打在自身 bundle 里。
/// 运行时默认再读 %TEMP%\.net 解压出来的副本；Win10 上这份副本偶发无法按 Deflate 解开。
/// 安装时改为从 Setup.exe 本体取出 payload，避开临时目录副本。
/// </summary>
internal static class SetupBundle
{
    // SHA-256(".net core bundle")
    private static readonly byte[] Signature =
    [
        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38,
        0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18,
        0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae
    ];

    public static bool ContainsPayload(string setupExe)
    {
        if (string.IsNullOrWhiteSpace(setupExe) || !File.Exists(setupExe))
            return false;
        try
        {
            using var fs = new FileStream(setupExe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (!TryFindHeaderOffset(fs, out var headerOffset))
                return false;
            return TryReadPayloadEntry(fs, headerOffset, out var offset, out var size, out var compressedSize)
                   && offset >= 0 && size > 0 && compressedSize >= 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryExtractPayload(string setupExe, string destZip)
    {
        if (string.IsNullOrWhiteSpace(setupExe) || !File.Exists(setupExe))
            return false;

        try
        {
            using var fs = new FileStream(setupExe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (!TryFindHeaderOffset(fs, out var headerOffset))
                return false;
            if (!TryReadPayloadEntry(fs, headerOffset, out var offset, out var size, out var compressedSize))
                return false;

            var dir = Path.GetDirectoryName(destZip);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var tmp = destZip + ".tmp";
            ExtractEntry(fs, offset, size, compressedSize, tmp);
            if (File.Exists(destZip))
                File.Delete(destZip);
            File.Move(tmp, destZip);
            return new FileInfo(destZip).Length == size && IsReadableZip(destZip);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsReadableZip(string zipPath)
    {
        try
        {
            if (!File.Exists(zipPath) || new FileInfo(zipPath).Length < 22)
                return false;
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.Entries.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryFindHeaderOffset(FileStream fs, out long headerOffset)
    {
        headerOffset = 0;
        var sigPos = IndexOf(fs, Signature);
        if (sigPos < 8)
            return false;

        fs.Seek(sigPos - 8, SeekOrigin.Begin);
        Span<byte> buf = stackalloc byte[8];
        if (fs.Read(buf) != 8)
            return false;
        headerOffset = BitConverter.ToInt64(buf);
        return headerOffset > 0 && headerOffset < fs.Length;
    }

    private static bool TryReadPayloadEntry(
        FileStream fs,
        long headerOffset,
        out long offset,
        out long size,
        out long compressedSize)
    {
        offset = 0;
        size = 0;
        compressedSize = 0;

        fs.Seek(headerOffset, SeekOrigin.Begin);
        using var reader = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
        var major = reader.ReadUInt32();
        reader.ReadUInt32();
        var count = reader.ReadInt32();
        if (major < 1 || count <= 0 || count > 100_000)
            return false;

        var idLen = Read7Bit(reader);
        if (idLen <= 0 || idLen > 128)
            return false;
        reader.ReadBytes(idLen);

        if (major >= 2)
        {
            reader.ReadInt64();
            reader.ReadInt64();
            reader.ReadInt64();
            reader.ReadInt64();
            reader.ReadUInt64();
        }

        for (var i = 0; i < count; i++)
        {
            var entryOffset = reader.ReadInt64();
            var entrySize = reader.ReadInt64();
            var entryCompressed = major >= 6 ? reader.ReadInt64() : 0;
            reader.ReadByte();
            var nameLen = Read7Bit(reader);
            if (nameLen <= 0 || nameLen > 512)
                return false;
            var name = Encoding.UTF8.GetString(reader.ReadBytes(nameLen));
            if (!name.Equals("Payload/payload.zip", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("payload.zip", StringComparison.OrdinalIgnoreCase))
                continue;

            offset = entryOffset;
            size = entrySize;
            compressedSize = entryCompressed;
            var stored = compressedSize > 0 ? compressedSize : size;
            return offset >= 0 && size > 0 && stored > 0 && offset + stored <= fs.Length;
        }

        return false;
    }

    private static void ExtractEntry(FileStream fs, long offset, long size, long compressedSize, string destPath)
    {
        fs.Seek(offset, SeekOrigin.Begin);
        using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        if (compressedSize <= 0)
        {
            CopyExact(fs, output, size);
            return;
        }

        using var limited = new LimitedReadStream(fs, compressedSize);
        using var inflate = new DeflateStream(limited, CompressionMode.Decompress, leaveOpen: true);
        inflate.CopyTo(output);
        if (output.Length != size)
            throw new InvalidDataException($"安装包内 payload.zip 解压后大小不符：{output.Length} != {size}");
    }

    private static void CopyExact(Stream input, Stream output, long size)
    {
        var buffer = new byte[1024 * 128];
        var left = size;
        while (left > 0)
        {
            var n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (n <= 0)
                throw new EndOfStreamException("安装包内 payload.zip 数据不完整。");
            output.Write(buffer, 0, n);
            left -= n;
        }
    }

    private static int Read7Bit(BinaryReader reader)
    {
        var result = 0;
        var shift = 0;
        while (true)
        {
            var b = reader.ReadByte();
            result |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return result;
            shift += 7;
            if (shift > 28)
                throw new InvalidDataException("bundle 字符串长度无效。");
        }
    }

    private static long IndexOf(FileStream fs, byte[] needle)
    {
        const int chunk = 1024 * 1024;
        var buf = new byte[chunk + needle.Length];
        long pos = 0;
        var carry = 0;
        while (pos < fs.Length)
        {
            fs.Seek(pos, SeekOrigin.Begin);
            var read = fs.Read(buf, carry, chunk);
            if (read <= 0)
                break;
            var total = carry + read;
            for (var i = 0; i <= total - needle.Length; i++)
            {
                var ok = true;
                for (var j = 0; j < needle.Length; j++)
                {
                    if (buf[i + j] != needle[j])
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                    return pos - carry + i;
            }

            carry = Math.Min(needle.Length - 1, total);
            Buffer.BlockCopy(buf, total - carry, buf, 0, carry);
            pos += read;
        }

        return -1;
    }

    private sealed class LimitedReadStream : Stream
    {
        private readonly Stream _inner;
        private long _left;

        public LimitedReadStream(Stream inner, long length)
        {
            _inner = inner;
            _left = length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_left <= 0) return 0;
            var n = _inner.Read(buffer, offset, (int)Math.Min(count, _left));
            _left -= n;
            return n;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
