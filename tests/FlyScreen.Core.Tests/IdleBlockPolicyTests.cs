using FlyScreen.Services;
using FlyScreen.Services.Idle;
using Xunit;

namespace FlyScreen.Core.Tests;

public class IdleBlockPolicyTests
{
    private static IdleParticipant Self(TimeSpan? idle, bool? locked = false)
        => new(true, locked, idle, false);

    private static IdleParticipant Peer(TimeSpan? idle, bool? locked = false, bool stale = false)
        => new(false, locked, idle, stale);

    private static IdleInhibitMode Evaluate(
        IReadOnlyList<IdleParticipant> participants,
        bool block = true,
        bool release = true,
        int threshold = 120,
        bool hasPeer = true)
        => IdleBlockPolicy.Evaluate(hasPeer, block, release, threshold, participants);

    [Fact]
    public void No_live_peer_never_inhibits()
        => Assert.Equal(IdleInhibitMode.Off, Evaluate([Self(TimeSpan.Zero)], hasPeer: false));

    [Fact]
    public void Disabled_option_keeps_system_awake_but_allows_display_off()
        => Assert.Equal(
            IdleInhibitMode.SystemOnly,
            Evaluate([Self(TimeSpan.Zero), Peer(TimeSpan.Zero)], block: false));

    [Fact]
    public void Busy_self_blocks_display_for_whole_group()
        => Assert.Equal(
            IdleInhibitMode.SystemAndDisplay,
            Evaluate([Self(TimeSpan.FromSeconds(10)), Peer(TimeSpan.FromMinutes(30))]));

    [Fact]
    public void Busy_peer_blocks_display_even_when_self_is_idle()
        => Assert.Equal(
            IdleInhibitMode.SystemAndDisplay,
            Evaluate([Self(TimeSpan.FromMinutes(30)), Peer(TimeSpan.FromSeconds(5))]));

    [Fact]
    public void All_idle_releases_when_release_enabled()
        => Assert.Equal(
            IdleInhibitMode.Off,
            Evaluate([Self(TimeSpan.FromMinutes(30)), Peer(TimeSpan.FromMinutes(40))]));

    [Fact]
    public void All_idle_falls_back_to_system_only_when_release_disabled()
        => Assert.Equal(
            IdleInhibitMode.SystemOnly,
            Evaluate([Self(TimeSpan.FromMinutes(30)), Peer(TimeSpan.FromMinutes(40))], release: false));

    [Fact]
    public void Locked_machine_is_never_in_use()
    {
        Assert.Equal(
            IdleInhibitMode.Off,
            Evaluate([Self(TimeSpan.Zero, locked: true), Peer(TimeSpan.FromMinutes(30))]));
    }

    [Fact]
    public void Unlocked_idle_machine_still_counts_as_in_use_when_only_peers_are_locked()
        => Assert.Equal(
            IdleInhibitMode.SystemAndDisplay,
            Evaluate([Self(TimeSpan.Zero), Peer(TimeSpan.Zero, locked: true)]));

    [Fact]
    public void Stale_peer_heartbeat_counts_as_left()
        => Assert.Equal(
            IdleInhibitMode.Off,
            Evaluate([Peer(TimeSpan.Zero, stale: true)]));

    [Fact]
    public void Legacy_peer_without_idle_report_falls_back_to_unlocked_means_busy()
    {
        Assert.Equal(IdleInhibitMode.SystemAndDisplay, Evaluate([Peer(null)]));
        Assert.Equal(IdleInhibitMode.Off, Evaluate([Peer(null, locked: true)]));
    }

    [Fact]
    public void Peer_with_unknown_lock_state_never_holds_the_group_awake()
    {
        // 手机端 / 旧链路不报锁屏：既不上报空闲、锁屏也未知时不得把整组钉在长亮
        Assert.Equal(IdleInhibitMode.Off, Evaluate([Peer(null, locked: null)]));
        Assert.Equal(
            IdleInhibitMode.Off,
            Evaluate([Self(TimeSpan.FromMinutes(30)), Peer(null, locked: null)]));
    }

    [Theory]
    [InlineData(120, 119, true)]
    [InlineData(120, 120, true)]
    [InlineData(120, 121, false)]
    public void Threshold_boundary_is_inclusive(int threshold, int idleSeconds, bool expectedInUse)
        => Assert.Equal(expectedInUse, IdleBlockPolicy.IsInUse(Peer(TimeSpan.FromSeconds(idleSeconds)), threshold));

    [Theory]
    [InlineData(0, 120)]
    [InlineData(-5, 120)]
    [InlineData(5, 30)]
    [InlineData(99999, 1800)]
    [InlineData(300, 300)]
    public void Threshold_is_clamped(int raw, int expected)
        => Assert.Equal(expected, IdleBlockPolicy.ClampActiveIdleSeconds(raw));
}
