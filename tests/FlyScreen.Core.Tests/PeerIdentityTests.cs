using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

public sealed class PeerIdentityTests
{
    [Fact]
    public void SameResolved_MatchesDeviceKeyAndDisplayName()
    {
        const string id = "27dc1df5c56342ad89ad370a5684161b";
        var key = PeerId.For(id, "SCLSHU");

        Assert.True(PeerIdentity.SameResolved(key, "SCLSHU", id, id, "SCLSHU", "SCLSHU"));
        Assert.True(PeerIdentity.SameResolved("SCLSHU", key, id, id, "SCLSHU", "SCLSHU"));
        Assert.True(PeerIdentity.EqualsKey(key, key));
        Assert.False(PeerIdentity.SameResolved(key, "WUXUEZHI", id, "08011d09a05641c3b573f844b1bf8d15", "SCLSHU", "WUXUEZHI"));
    }

    [Fact]
    public void SameResolved_DoesNotMergeSameDisplayNameWhenDeviceIdsDiffer()
    {
        Assert.False(PeerIdentity.SameResolved(
            "dev:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "dev:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            "DESKTOP",
            "DESKTOP"));
    }

    [Fact]
    public void SameResolved_FallsBackToDisplayNameWhenDeviceIdMissing()
    {
        Assert.True(PeerIdentity.SameResolved("SCLSHU", "sclshu", "", "", "SCLSHU", "SCLSHU"));
        Assert.False(PeerIdentity.SameResolved("SCLSHU", "WUXUEZHI", "", "", "SCLSHU", "WUXUEZHI"));
    }
}
