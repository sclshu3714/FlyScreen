using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

public sealed class LocalPeerIdentityMatchTests : IDisposable
{
    private readonly string? _previousDeviceId = LocalPeerIdentity.DeviceId;

    public void Dispose()
        => LocalPeerIdentity.SetDeviceId(_previousDeviceId);

    [Fact]
    public void MatchesLocal_AcceptsMachineNameAndOwnDeviceKey()
    {
        const string id = "d4f3da1a1e5a4cc5a5ea4a3e0de0ff9e";
        LocalPeerIdentity.SetDeviceId(id);

        Assert.True(LocalPeerIdentity.MatchesLocal(LocalPeerIdentity.MachineName));
        Assert.True(LocalPeerIdentity.MatchesLocal(Environment.MachineName));
        Assert.True(LocalPeerIdentity.MatchesLocal(id));
        Assert.True(LocalPeerIdentity.MatchesLocal(PeerId.For(id, LocalPeerIdentity.MachineName)));
        Assert.Equal(PeerId.For(id, LocalPeerIdentity.MachineName), LocalPeerIdentity.LocalOwnerKey());
        Assert.True(LocalPeerIdentity.MatchesLocal(LocalPeerIdentity.LocalOwnerKey()));
        Assert.False(LocalPeerIdentity.MatchesLocal("dev:138df565e9cf46878090dddfc5b74e79"));
        Assert.False(LocalPeerIdentity.MatchesLocal("DESKTOP-KQPS38S"));
        Assert.False(LocalPeerIdentity.MatchesLocal(""));
    }
}
