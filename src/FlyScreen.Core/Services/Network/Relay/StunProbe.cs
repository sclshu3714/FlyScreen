using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace FlyScreen.Services.Network.Relay;

/// <summary>
/// 极简 STUN 客户端（RFC 5389 Binding）：向 STUN 服务器拿本机被看到的外网/对端侧地址。
/// 为什么需要它：设备自报的网卡地址经常是虚拟网卡或 NAT 内网地址，对端根本连不上；
/// 而「单机直接注册到信令服务」时，局域网里没有中继节点能替它观测，STUN 是唯一能确认
/// 「别人看到的我是谁」的手段。失败一律返回 null，不抛异常、不影响注册。
/// </summary>
public static class StunProbe
{
    private static readonly byte[] MagicCookie = [0x21, 0x12, 0xA4, 0x42];
    private const int BindingRequest = 0x0001;
    private const int BindingSuccess = 0x0101;
    private const int AttrMappedAddress = 0x0001;
    private const int AttrXorMappedAddress = 0x0020;

    /// <summary>探测一次；超时/无响应/格式不符都返回 null。</summary>
    public static async Task<IPEndPoint?> ProbeAsync(
        string host,
        int port,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host) || port is <= 0 or > 65535) return null;
        ct.ThrowIfCancellationRequested();

        IPAddress? address;
        if (IPAddress.TryParse(host.Trim(), out var parsed))
            address = parsed;
        else
        {
            try
            {
                var resolved = await Dns.GetHostAddressesAsync(host.Trim()).ConfigureAwait(false);
                address = resolved.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                          ?? resolved.FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        if (address is null) return null;

        var wait = timeout ?? TimeSpan.FromSeconds(2);
        var request = BuildBindingRequest(out var transactionId);

        using var udp = new UdpClient(address.AddressFamily);
        try
        {
            udp.Connect(new IPEndPoint(address, port));
            await udp.SendAsync(request, request.Length).ConfigureAwait(false);
            var receive = udp.ReceiveAsync();
            var finished = await Task.WhenAny(receive, Task.Delay(wait, CancellationToken.None))
                .ConfigureAwait(false);
            if (!ReferenceEquals(finished, receive)) return null;

            var result = await receive.ConfigureAwait(false);
            var mapped = ParseBindingSuccess(result.Buffer, transactionId);
            // 双栈服务端（IPv6 dual-mode）会把 IPv4 客户端报成 ::ffff:a.b.c.d，
            // 这里归一成 IPv4，否则候选地址会变成 "<v6>:port" 这种非法写法。
            if (mapped is not null && mapped.Address.IsIPv4MappedToIPv6)
                mapped = new IPEndPoint(mapped.Address.MapToIPv4(), mapped.Port);
            return mapped;
        }
        catch
        {
            return null;
        }
    }

    private static byte[] BuildBindingRequest(out byte[] transactionId)
    {
        var buffer = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(0, 2), BindingRequest);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(2, 2), 0);
        MagicCookie.CopyTo(buffer.AsSpan(4, 4));
        transactionId = new byte[12];
        // 不用 Random.Shared：本项目同时目标 net48，该 API 在旧框架不存在
        Array.Copy(Guid.NewGuid().ToByteArray(), transactionId, 12);

        transactionId.CopyTo(buffer.AsSpan(8, 12));
        return buffer;
    }

    private static IPEndPoint? ParseBindingSuccess(byte[] buffer, byte[] transactionId)
    {
        if (buffer is null || buffer.Length < 20) return null;
        if (BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(0, 2)) != BindingSuccess) return null;
        if (!buffer.AsSpan(4, 4).SequenceEqual(MagicCookie)) return null;
        if (!buffer.AsSpan(8, 12).SequenceEqual(transactionId)) return null;

        var length = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2, 2));
        var end = Math.Min(buffer.Length, 20 + length);
        var offset = 20;
        IPEndPoint? mapped = null;

        while (offset + 4 <= end)
        {
            var attr = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset, 2));
            var attrLength = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset + 2, 2));
            var valueOffset = offset + 4;
            if (valueOffset + attrLength > end) break;

            if (attr == AttrXorMappedAddress && attrLength >= 8)
            {
                var xor = DecodeAddress(buffer.AsSpan(valueOffset, attrLength), transactionId, true);
                if (xor is not null) return xor;
            }
            else if (attr == AttrMappedAddress && attrLength >= 8)
            {
                mapped ??= DecodeAddress(buffer.AsSpan(valueOffset, attrLength), transactionId, false);
            }

            offset = valueOffset + ((attrLength + 3) & ~3);
        }

        return mapped;
    }

    /// <summary>解码 MAPPED-ADDRESS / XOR-MAPPED-ADDRESS（IPv4 与 IPv6）。</summary>
    private static IPEndPoint? DecodeAddress(ReadOnlySpan<byte> value, byte[] transactionId, bool xor)
    {
        var family = value[1];
        if (family is not (0x01 or 0x02)) return null;

        var port = BinaryPrimitives.ReadUInt16BigEndian(value.Slice(2, 2));
        if (xor) port = (ushort)(port ^ 0x2112);

        if (family == 0x01)
        {
            if (value.Length < 8) return null;
            var bytes = value.Slice(4, 4).ToArray();
            if (xor)
            {
                for (var i = 0; i < 4; i++)
                    bytes[i] = (byte)(bytes[i] ^ MagicCookie[i]);
            }

            return new IPEndPoint(new IPAddress(bytes), port);
        }

        if (value.Length < 20) return null;
        var raw = value.Slice(4, 16).ToArray();
        if (xor)
        {
            for (var i = 0; i < 4; i++)
                raw[i] = (byte)(raw[i] ^ MagicCookie[i]);
            for (var i = 0; i < 12; i++)
                raw[4 + i] = (byte)(raw[4 + i] ^ transactionId[i]);
        }

        return new IPEndPoint(new IPAddress(raw), port);
    }
}
