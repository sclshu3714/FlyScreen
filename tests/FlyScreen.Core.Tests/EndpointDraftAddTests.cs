using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>连接配置「+」流程：新增空地址草稿行不能被去重吃掉。</summary>
public sealed class EndpointDraftAddTests
{
    private static AppSettings Seed()
    {
        var s = new AppSettings();
        s.EnsureCollections();
        s.ConnectionEndpoints =
        [
            new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = "172.16.2.84:8443", ActAsRelayNode = true },
            new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote, Address = "" }
        ];
        return s;
    }

    [Fact]
    public void AddRemoteDraft_KeepsThreeRows()
    {
        var s = Seed();
        s.ConnectionEndpoints.Add(new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote, Address = "" });
        RemoteBindingSyncHelper.DeduplicateEndpoints(s);

        Assert.Equal(3, s.ConnectionEndpoints.Count);
    }

    [Fact]
    public void AddServiceDraft_KeepsThreeRows()
    {
        var s = Seed();
        s.ConnectionEndpoints.Add(new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRelay, Address = "" });
        RemoteBindingSyncHelper.DeduplicateEndpoints(s);

        Assert.Equal(3, s.ConnectionEndpoints.Count);
    }
}
