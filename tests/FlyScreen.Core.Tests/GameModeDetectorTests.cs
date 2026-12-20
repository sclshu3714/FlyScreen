using FlyScreen.Services.Input;
using Xunit;

namespace FlyScreen.Core.Tests;

public class GameModeDetectorTests
{
    private static GameModeOptions Options(
        GameModePolicy policy = GameModePolicy.Auto,
        string[]? allow = null,
        string[]? deny = null)
        => new(policy, allow ?? [], deny ?? []);

    /// <summary>强证据：独占全屏 + 光标被锁 + 无边框。</summary>
    private static GameProbeSample Strong(string process = "game") => new()
    {
        WindowFullscreen = true,
        FramelessWindow = true,
        ExclusiveFullScreen = true,
        CursorClipped = true,
        ProcessName = process
    };

    /// <summary>弱证据：无边框全屏 + 光标隐藏（没有独占全屏标记）。</summary>
    private static GameProbeSample Weak(string process = "indie") => new()
    {
        WindowFullscreen = true,
        FramelessWindow = true,
        CursorHidden = true,
        ProcessName = process
    };

    [Fact]
    public void Strong_evidence_enters_after_three_samples()
    {
        var detector = new GameModeDetector();
        var options = Options();

        Assert.Equal(GameModeState.Suspect, detector.Sample(Strong(), options));
        Assert.Equal(GameModeState.Suspect, detector.Sample(Strong(), options));
        Assert.Equal(GameModeState.Game, detector.Sample(Strong(), options));
        Assert.Equal("strong", detector.Reason);
    }

    [Fact]
    public void Weak_evidence_needs_six_samples()
    {
        var detector = new GameModeDetector();
        var options = Options();

        for (var i = 0; i < GameModeDetector.WeakConfirmSamples - 1; i++)
            Assert.Equal(GameModeState.Suspect, detector.Sample(Weak(), options));

        Assert.Equal(GameModeState.Game, detector.Sample(Weak(), options));
    }

    [Fact]
    public void Cursor_showing_with_fresh_input_is_not_a_game()
    {
        // 窗口化全屏的播放器：带边框、光标一动就显形 —— 这是反证据
        var detector = new GameModeDetector();
        var sample = Weak() with
        {
            FramelessWindow = false,
            CursorHidden = false,
            UserInputRecently = true
        };

        for (var i = 0; i < 10; i++)
            Assert.Equal(GameModeState.Idle, detector.Sample(sample, Options()));

        Assert.Equal("cursor-visible", detector.Reason);
    }

    [Fact]
    public void Frameless_fullscreen_game_with_visible_cursor_still_counts()
    {
        // 鸣潮/多数 UE 游戏：无边框全屏 + 接管鼠标（系统仍报光标显示、也不 ClipCursor）
        var detector = new GameModeDetector();
        var sample = new GameProbeSample
        {
            WindowFullscreen = true,
            FramelessWindow = true,
            CursorHidden = false,
            CursorClipped = false,
            UserInputRecently = true,
            ProcessName = "someunknownlauncher"
        };
        var options = Options();

        for (var i = 0; i < GameModeDetector.WeakConfirmSamples - 1; i++)
            Assert.NotEqual(GameModeState.Game, detector.Sample(sample, options));

        Assert.Equal(GameModeState.Game, detector.Sample(sample, options));
        Assert.Equal("weak", detector.Reason);
    }

    [Fact]
    public void Known_game_process_enters_without_cursor_evidence()
    {
        var detector = new GameModeDetector();
        var sample = new GameProbeSample
        {
            WindowFullscreen = true,
            FramelessWindow = true,
            UserInputRecently = true,
            ProcessName = "Client-Win64-Shipping"
        };
        var options = Options();

        Assert.Equal(GameModeState.Suspect, detector.Sample(sample, options));
        Assert.Equal(GameModeState.Game, detector.Sample(sample, options));
        Assert.Equal("known-game", detector.Reason);
    }

    [Theory]
    [InlineData("Client-Win64-Shipping")]
    [InlineData(@"D:\Games\Wuthering Waves\Client-Win64-Shipping.EXE")]
    [InlineData("foo-win64-shipping")]
    [InlineData("UnityPlayer")]
    public void Ue_and_unity_hosts_are_known_games(string process)
    {
        Assert.True(GameModeClassifier.IsKnownGame(process));
        Assert.False(GameModeClassifier.IsKnownGame("chrome"));
        Assert.False(GameModeClassifier.IsKnownGame(""));
    }

    [Theory]
    [InlineData("chrome")]
    [InlineData("msedge")]
    [InlineData("potplayer")]
    [InlineData("vlc")]
    [InlineData("powerpnt")]
    [InlineData("mstsc")]
    [InlineData("obs64")]
    [InlineData("photoshop")]
    [InlineData("windowsterminal")]
    public void Excluded_processes_never_enter_game_mode(string process)
    {
        var detector = new GameModeDetector();
        for (var i = 0; i < 20; i++)
            Assert.Equal(GameModeState.Idle, detector.Sample(Strong(process), Options()));

        Assert.StartsWith("excluded:", detector.Reason);
    }

    [Fact]
    public void Presentation_and_tool_windows_are_excluded()
    {
        var detector = new GameModeDetector();
        var options = Options();

        Assert.Equal(GameModeState.Idle,
            detector.Sample(Strong() with { PresentationMode = true }, options));
        Assert.Equal(GameModeState.Idle,
            detector.Sample(Strong() with { ToolWindow = true }, options));
        Assert.Equal(GameModeState.Idle,
            detector.Sample(Strong() with { ForegroundOwnedBySelf = true }, options));
        Assert.Equal(GameModeState.Idle,
            detector.Sample(Strong() with { WindowCloaked = true }, options));
    }

    [Fact]
    public void Deny_list_beats_strong_evidence()
    {
        var detector = new GameModeDetector();
        var options = Options(deny: ["Game.EXE"]);

        for (var i = 0; i < 10; i++)
            Assert.Equal(GameModeState.Idle, detector.Sample(Strong(), options));
        Assert.Equal("deny-list", detector.Reason);
    }

    [Fact]
    public void Allow_list_skips_confirmation()
    {
        var detector = new GameModeDetector();
        var options = Options(allow: ["SomeGame"]);

        Assert.Equal(GameModeState.Game, detector.Sample(Strong("SomeGame"), options));
        Assert.Equal("allow-list", detector.Reason);
    }

    [Fact]
    public void Leaving_fullscreen_takes_two_samples()
    {
        var detector = new GameModeDetector();
        var options = Options();
        for (var i = 0; i < GameModeDetector.StrongConfirmSamples; i++)
            detector.Sample(Strong(), options);
        Assert.Equal(GameModeState.Game, detector.State);

        var windowed = new GameProbeSample { ProcessName = "game" };
        Assert.Equal(GameModeState.Game, detector.Sample(windowed, options));
        Assert.Equal(GameModeState.Idle, detector.Sample(windowed, options));
        Assert.Equal("left-fullscreen", detector.Reason);
    }

    [Fact]
    public void Long_idle_leaves_only_plain_fullscreen()
    {
        // 无沉浸信号、也不是已知游戏：空闲兜底退出（全屏视频这类）
        var detector = new GameModeDetector();
        var options = Options();
        for (var i = 0; i < GameModeDetector.StrongConfirmSamples; i++)
            detector.Sample(Strong(), options);
        Assert.Equal(GameModeState.Game, detector.State);

        var idlePlain = new GameProbeSample
        {
            WindowFullscreen = true,
            FramelessWindow = true,
            IdleTooLong = true,
            ProcessName = "game"
        };
        Assert.Equal(GameModeState.Idle, detector.Sample(idlePlain, options));
        Assert.Equal("idle-too-long", detector.Reason);
    }

    [Fact]
    public void Long_idle_keeps_known_game_in_game_mode()
    {
        // 游戏里过场/匹配十几秒不动键鼠很常见，不能因此摘了钩子又挂回去
        var detector = new GameModeDetector();
        var options = Options();
        var sample = new GameProbeSample
        {
            WindowFullscreen = true,
            FramelessWindow = true,
            ProcessName = "Client-Win64-Shipping"
        };
        for (var i = 0; i < GameModeDetector.KnownConfirmSamples; i++)
            detector.Sample(sample, options);
        Assert.Equal(GameModeState.Game, detector.State);

        for (var i = 0; i < 20; i++)
            Assert.Equal(GameModeState.Game, detector.Sample(sample with { IdleTooLong = true }, options));
    }

    [Fact]
    public void Immersive_signal_keeps_game_mode_while_idle()
    {
        // 光标被锁/隐藏或系统忙：即便长时间无输入也保持（过场动画、挂机）
        var detector = new GameModeDetector();
        var options = Options();
        for (var i = 0; i < GameModeDetector.WeakConfirmSamples; i++)
            detector.Sample(Weak(), options);
        Assert.Equal(GameModeState.Game, detector.State);

        for (var i = 0; i < 20; i++)
            Assert.Equal(GameModeState.Game, detector.Sample(Weak() with { IdleTooLong = true }, options));
    }

    [Fact]
    public void Policy_off_and_always_short_circuit()
    {
        var off = new GameModeDetector();
        Assert.Equal(GameModeState.Idle, off.Sample(Strong(), Options(GameModePolicy.Off)));
        Assert.Equal("policy-off", off.Reason);

        var always = new GameModeDetector();
        Assert.Equal(GameModeState.Game, always.Sample(Strong(), Options(GameModePolicy.Always)));
        Assert.Equal("policy-always", always.Reason);
    }

    [Fact]
    public void Policy_normalizes_unknown_values_to_auto()
    {
        Assert.Equal(GameModePolicy.Auto, GameModePolicies.Normalize(0));
        Assert.Equal(GameModePolicy.Always, GameModePolicies.Normalize(1));
        Assert.Equal(GameModePolicy.Off, GameModePolicies.Normalize(2));
        Assert.Equal(GameModePolicy.Auto, GameModePolicies.Normalize(-7));
        Assert.Equal(GameModePolicy.Auto, GameModePolicies.Normalize(99));
    }

    [Fact]
    public void Process_names_are_normalized_and_lists_dedupe()
    {
        Assert.Equal("game", GameProcessNames.Normalize(@"C:\Games\GAME.EXE"));
        Assert.Equal("game", GameProcessNames.Normalize(" game.exe "));
        Assert.Equal("", GameProcessNames.Normalize(null));

        var list = GameProcessNames.NormalizeList(["B.exe", "a", "A", "", "  "]);
        Assert.Equal(["a", "b"], list);
    }
}
