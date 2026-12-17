using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 连接配置「测试」不得按地址文本改写 Kind。
/// 历史上探测会把「服务」行（无 ws:// 前缀）降级成「远程」，点一次测试后类型就变了，
/// 之后 ⚡ 只做 TCP 探测而不再发 hello，中继看板恒定 0 房间。
/// 地址统一用回环 + 关闭端口，连接立刻被拒，不依赖真实网络。
/// </summary>
public class ConnectionEndpointKindTests
{
    [Theory]
    [InlineData("127.0.0.1:9")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:15155")]
    public async Task Remote_Kind_Survives_Probe(string address)
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote, Address = address };

        _ = await ConnectionEndpointProbe.TestAsync(ep, defaultTcpPort: 9);

        Assert.Equal(ConnectionEndpoint.KindRemote, ep.Kind);
        Assert.Equal(address, ep.Address);
    }

    [Theory]
    [InlineData("127.0.0.1:8443")]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:15156")]
    public async Task Relay_Kind_Survives_Probe(string address)
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = address };

        _ = await ConnectionEndpointProbe.TestAsync(ep, defaultTcpPort: 9);

        Assert.Equal(ConnectionEndpoint.KindRelay, ep.Kind);
    }

    [Fact]
    public async Task Empty_Address_Reports_Error_Without_Touching_Kind()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote, Address = "   " };

        var result = await ConnectionEndpointProbe.TestAsync(ep);

        Assert.False(result.Ok);
        Assert.Equal(ConnectionEndpoint.KindRemote, ep.Kind);
    }

    /// <summary>禁用行不测不注册，探测直接跳过。</summary>
    [Fact]
    public async Task Disabled_Kind_Is_Left_Alone()
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindDisabled, Address = "127.0.0.1:9" };

        var result = await ConnectionEndpointProbe.TestAsync(ep);

        Assert.Equal(ConnectionEndpoint.KindDisabled, ep.Kind);
        Assert.False(result.Ok);
    }
}
