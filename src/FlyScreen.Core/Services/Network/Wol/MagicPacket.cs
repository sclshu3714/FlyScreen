namespace FlyScreen.Services.Network.Wol;

/// <summary>
/// WOL 魔术包：6 字节 0xFF 前缀 + 目标网卡 MAC 连续重复 16 次，共 102 字节。
/// 端侧、中继侧共用同一份构造与校验，避免两边字节序/格式不一致。
/// </summary>
public static class MagicPacket
{
    /// <summary>0xFF 前缀长度。</summary>
    public const int HeaderLength = 6;

    /// <summary>MAC 重复次数。</summary>
    public const int MacRepeatCount = 16;

    /// <summary>MAC 字节数。</summary>
    public const int MacLength = 6;

    /// <summary>整包长度。</summary>
    public const int Length = HeaderLength + MacLength * MacRepeatCount;

    /// <summary>
    /// 解析 MAC 文本：接受 AA-BB-CC-DD-EE-FF / AA:BB:CC:DD:EE:FF / AABB.CCDD.EEFF / 12 位纯十六进制。
    /// 全 0 与组播（首字节最低位为 1）视为无效，按错填处理。
    /// </summary>
    public static bool TryParseMac(string? text, out byte[] mac)
    {
        mac = [];
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) return false;

        Span<byte> buffer = stackalloc byte[MacLength];
        var count = 0;
        var high = -1;
        foreach (var ch in raw)
        {
            if (ch is '-' or ':' or '.' or ' ')
            {
                if (high >= 0) return false;
                continue;
            }

            var nibble = HexValue(ch);
            if (nibble < 0) return false;
            if (high < 0)
            {
                high = nibble;
                continue;
            }

            if (count >= MacLength) return false;
            buffer[count++] = (byte)((high << 4) | nibble);
            high = -1;
        }

        if (high >= 0 || count != MacLength) return false;
        if (buffer.IndexOfAnyExcept((byte)0) < 0) return false;
        // 组播地址不能作为唤醒目标
        if ((buffer[0] & 0x01) != 0) return false;

        mac = buffer.ToArray();
        return true;
    }

    /// <summary>MAC 规范文本（与拓扑上报同格式：AA-BB-CC-DD-EE-FF）。</summary>
    public static string FormatMac(ReadOnlySpan<byte> mac)
    {
        if (mac.Length != MacLength) return "";
        var parts = new string[MacLength];
        for (var i = 0; i < MacLength; i++) parts[i] = mac[i].ToString("X2");
        return string.Join("-", parts);
    }

    /// <summary>把任意写法的合法 MAC 归一为 AA-BB-CC-DD-EE-FF；不合法返回 null。</summary>
    public static string? Normalize(string? text)
        => TryParseMac(text, out var mac) ? FormatMac(mac) : null;

    /// <summary>按 MAC 字节构造 102 字节魔术包。</summary>
    public static byte[] Build(ReadOnlySpan<byte> mac)
    {
        if (mac.Length != MacLength)
            throw new ArgumentException($"MAC 必须为 {MacLength} 字节", nameof(mac));

        var packet = new byte[Length];
        packet.AsSpan(0, HeaderLength).Fill(0xFF);
        for (var i = 0; i < MacRepeatCount; i++)
            mac.CopyTo(packet.AsSpan(HeaderLength + i * MacLength, MacLength));
        return packet;
    }

    /// <summary>按 MAC 文本构造魔术包；文本不合法返回 false。</summary>
    public static bool TryBuild(string? macText, out byte[] packet)
    {
        packet = [];
        if (!TryParseMac(macText, out var mac)) return false;
        packet = Build(mac);
        return true;
    }

    /// <summary>校验一段字节是否为合法魔术包（前缀全 FF、16 段 MAC 一致）。</summary>
    public static bool IsValid(ReadOnlySpan<byte> packet)
    {
        if (packet.Length != Length) return false;
        for (var i = 0; i < HeaderLength; i++)
        {
            if (packet[i] != 0xFF) return false;
        }

        var mac = packet.Slice(HeaderLength, MacLength);
        for (var i = 1; i < MacRepeatCount; i++)
        {
            if (!packet.Slice(HeaderLength + i * MacLength, MacLength).SequenceEqual(mac)) return false;
        }

        return true;
    }

    /// <summary>从合法魔术包里取出目标 MAC 文本。</summary>
    public static string? ExtractMac(ReadOnlySpan<byte> packet)
        => IsValid(packet) ? FormatMac(packet.Slice(HeaderLength, MacLength)) : null;

    private static int HexValue(char ch)
        => ch switch
        {
            >= '0' and <= '9' => ch - '0',
            >= 'a' and <= 'f' => ch - 'a' + 10,
            >= 'A' and <= 'F' => ch - 'A' + 10,
            _ => -1
        };
}
