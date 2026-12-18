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

    /// <summary>
    /// Picker/ComboBox 装载时会把「未选中」的 -1 回写进来；把它当用户选择会被钳成远程，
    /// 重启后已保存的「服务」就被冲掉了。越界索引必须一律忽略。
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(-5)]
    [InlineData(3)]
    public void Out_Of_Range_KindIndex_Does_Not_Reset_Kind(int index)
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = "192.168.31.100:8443" };

        ep.KindIndex = index;

        Assert.Equal(ConnectionEndpoint.KindRelay, ep.Kind);
        Assert.Equal(1, ep.KindIndex);
    }

    [Theory]
    [InlineData(0, ConnectionEndpoint.KindRemote)]
    [InlineData(1, ConnectionEndpoint.KindRelay)]
    [InlineData(2, ConnectionEndpoint.KindDisabled)]
    public void KindIndex_Round_Trips_Legal_Values(int index, int expected)
    {
        var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote };

        ep.KindIndex = index;

        Assert.Equal(expected, ep.Kind);
        Assert.Equal(index, ep.KindIndex);
    }

    /// <summary>操作槽只放一颗小按钮：注册/唤醒互斥，删除钮按「并排/独占」跨列。</summary>
    [Fact]
    public void Wake_Replaces_Test_And_Delete_Fills_When_Alone()
    {
        var ep = new ConnectionEndpoint
        {
            Kind = ConnectionEndpoint.KindRemote,
            Address = "192.168.31.100:15155",
            Mac = "AA-BB-CC-DD-EE-FF"
        };

        // 未连通 + 有 MAC：唤醒顶上，注册让位
        Assert.True(ep.ShowWakeAction);
        Assert.False(ep.ShowTestAction);
        Assert.Equal(1, ep.DeleteOpColumnSpan);

        // 测通后在线：不再需要唤醒，注册回来
        ep.State = ConnectionEndpoint.StateConnected;
        Assert.False(ep.ShowWakeAction);
        Assert.True(ep.ShowTestAction);
        Assert.Equal(1, ep.DeleteOpColumnSpan);

        // 禁用：只剩删除，独占整宽（=两颗小按钮+间距）
        ep.Kind = ConnectionEndpoint.KindDisabled;
        Assert.False(ep.ShowWakeAction);
        Assert.False(ep.ShowTestAction);
        Assert.Equal(3, ep.DeleteOpColumnSpan);
    }
}
