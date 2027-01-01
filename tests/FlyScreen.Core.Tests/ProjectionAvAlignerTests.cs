using FlyScreen.Services.ScreenExtend;
using Xunit;

namespace FlyScreen.Core.Tests;

public class ProjectionAvAlignerTests
{
    [Fact]
    public void Audio_waits_until_video_catches_up()
    {
        var aligner = new ProjectionAvAligner();
        aligner.NoteVideo("phone", 1_000);
        aligner.Enqueue("phone", [1, 2], 48000, 2, 1_200, nowTick: 10);

        Assert.Empty(aligner.TakeReady("phone", nowTick: 20));

        aligner.NoteVideo("phone", 1_150);
        var ready = aligner.TakeReady("phone", nowTick: 30);
        Assert.Single(ready);
        Assert.Equal(1_200, ready[0].CapturedUnixMs);
    }

    [Fact]
    public void Stalled_video_releases_audio_after_hold()
    {
        var aligner = new ProjectionAvAligner();
        aligner.NoteVideo("phone", 1_000);
        aligner.Enqueue("phone", [1, 2], 48000, 2, 1_400, nowTick: 10);

        Assert.Empty(aligner.TakeReady("phone", nowTick: 10 + ProjectionAvAligner.MaxHoldMs - 1));
        Assert.Single(aligner.TakeReady("phone", nowTick: 10 + ProjectionAvAligner.MaxHoldMs));
    }

    [Fact]
    public void Peers_keep_independent_clocks()
    {
        var aligner = new ProjectionAvAligner();
        aligner.NoteVideo("a", 5_000);
        aligner.NoteVideo("b", 1_000);
        aligner.Enqueue("a", [1], 48000, 2, 5_050, nowTick: 1);
        aligner.Enqueue("b", [2], 48000, 2, 1_400, nowTick: 1);

        Assert.Single(aligner.TakeReady("a", nowTick: 2));
        Assert.Empty(aligner.TakeReady("b", nowTick: 2));
    }
}
