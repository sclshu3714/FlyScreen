using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using FlyScreen.Services.Network.Relay;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// STUN 客户端解析。用本地假 STUN 服务器验证，不依赖外网；
/// 重点是双栈服务端把 IPv4 客户端报成 ::ffff:a.b.c.d 时必须归一成 IPv4，
/// 否则候选地址会拼成非法写法，对端拨号直接失败。
/// </summary>
public sealed class StunProbeTests
{
    private static readonly byte[] MagicCookie = [0x21, 0x12, 0xA4, 0x42];

    /// <summary>构造 Binding Success：XOR-MAPPED-ADDRESS 用调用方指定的编码。</summary>
    private static byte[] BuildSuccess(byte[] transactionId, bool ipv6Mapped, byte[] addressBytes, int port)
    {
        var attrLength = ipv6Mapped ? 20 : 8;
        var response = new byte[20 + 4 + attrLength];
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(0, 2), 0x0101);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(2, 2), (ushort)(4 + attrLength));
        MagicCookie.CopyTo(response.AsSpan(4, 4));
        transactionId.CopyTo(response.AsSpan(8, 12));

        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(20, 2), 0x0020);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(22, 2), (ushort)attrLength);
        response[24] = 0;
        response[25] = ipv6Mapped ? (byte)0x02 : (byte)0x01;
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(26, 2), (ushort)(port ^ 0x2112));

        var key = new byte[16];
        MagicCookie.CopyTo(key.AsSpan(0, 4));
        transactionId.CopyTo(key.AsSpan(4, 12));
        for (var i = 0; i < addressBytes.Length && i < (ipv6Mapped ? 16 : 4); i++)
            response[28 + i] = (byte)(addressBytes[i] ^ key[i]);

        return response;
    }

    private static async Task<int> StartFakeServerAsync(
        UdpClient server, bool ipv6Mapped, byte[] addressBytes, IPAddress owner)
    {
        var request = await server.ReceiveAsync().ConfigureAwait(false);
        var transactionId = request.Buffer.AsSpan(8, 12).ToArray();
        var mappedPort = ((IPEndPoint)request.RemoteEndPoint).Port;
        var response = BuildSuccess(transactionId, ipv6Mapped, addressBytes, mappedPort);
        await server.SendAsync(response, response.Length, request.RemoteEndPoint).ConfigureAwait(false);
        return mappedPort;
    }

    [Fact]
    public async Task Probe_reads_ipv4_xor_mapped_address()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        var serving = StartFakeServerAsync(server, ipv6Mapped: false, IPAddress.Loopback.GetAddressBytes(), IPAddress.Loopback);

        var mapped = await StunProbe.ProbeAsync("127.0.0.1", port, TimeSpan.FromSeconds(3));
        var expectedPort = await serving;

        Assert.NotNull(mapped);
        Assert.Equal(IPAddress.Loopback, mapped!.Address);
        Assert.Equal(expectedPort, mapped.Port);
    }

    [Fact]
    public async Task Probe_normalizes_ipv4_mapped_ipv6_to_ipv4()
    {
        // 服务端是 IPv6 dual-mode：IPv4 客户端会被报成 ::ffff:127.0.0.1
        var mappedV6 = IPAddress.Parse("::ffff:127.0.0.1").GetAddressBytes();
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        var serving = StartFakeServerAsync(server, ipv6Mapped: true, mappedV6, IPAddress.Loopback);

        var mapped = await StunProbe.ProbeAsync("127.0.0.1", port, TimeSpan.FromSeconds(3));
        var expectedPort = await serving;

        Assert.NotNull(mapped);
        Assert.Equal(AddressFamily.InterNetwork, mapped!.Address.AddressFamily);
        Assert.Equal(IPAddress.Loopback, mapped.Address);
        Assert.Equal(expectedPort, mapped.Port);
    }

    [Fact]
    public async Task Probe_returns_null_on_timeout()
    {
        // 没人应答：必须安静返回 null，不能抛异常拖垮注册流程
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;

        var mapped = await StunProbe.ProbeAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(300));

        Assert.Null(mapped);
    }
}
