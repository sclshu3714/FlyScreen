namespace FlyScreen.Services.Input;

/// <summary>游戏模式判定阶段。Suspect 只是「疑似」，不触发任何行为改变。</summary>
public enum GameModeState
{
    /// <summary>正常：穿边跨屏照常。</summary>
    Idle = 0,

    /// <summary>疑似全屏程序，正在等确认，行为不变。</summary>
    Suspect = 1,

    /// <summary>确认游戏：穿边跨屏暂停、键鼠钩子已摘除。</summary>
    Game = 2
}

/// <summary>一次采样的原始证据。只读结构，便于跨平台采集与单测。</summary>
public readonly record struct GameProbeSample
{
    /// <summary>前台窗口属于本进程（投影预览等）。</summary>
    public bool ForegroundOwnedBySelf { get; init; }

    /// <summary>前台窗口矩形铺满所在显示器。</summary>
    public bool WindowFullscreen { get; init; }

    /// <summary>窗口无标题栏且无粗边框（无边框全屏特征）。</summary>
    public bool FramelessWindow { get; init; }

    /// <summary>窗口被 DWM 遮蔽，不算可见前台。</summary>
    public bool WindowCloaked { get; init; }

    /// <summary>窗口是工具窗/不可激活窗（浮层、输入法候选、通知）。</summary>
    public bool ToolWindow { get; init; }

    /// <summary>shell32 报告 D3D 独占全屏。</summary>
    public bool ExclusiveFullScreen { get; init; }

    /// <summary>shell32 报告系统忙碌（全屏程序常见）。</summary>
    public bool ShellBusy { get; init; }

    /// <summary>PPT/放映模式：一定不是游戏。</summary>
    public bool PresentationMode { get; init; }

    /// <summary>系统光标被限制在小于显示器的矩形内。</summary>
    public bool CursorClipped { get; init; }

    /// <summary>系统光标当前不显示（已排除本程序主动隐藏与远端操控）。</summary>
    public bool CursorHidden { get; init; }

    /// <summary>采样窗口内出现过真实（非注入）键鼠输入。</summary>
    public bool UserInputRecently { get; init; }

    /// <summary>连续无真实输入已超过空闲阈值（全屏看视频这类长静默）。</summary>
    public bool IdleTooLong { get; init; }

    /// <summary>前台进程名（已归一化为小写、去 .exe；取不到为空串）。</summary>
    public string ProcessName { get; init; }

    /// <summary>前台窗口类名。</summary>
    public string WindowClass { get; init; }
}

/// <summary>判定输入：策略与两份名单（名单元素是归一化后的进程名）。</summary>
public readonly record struct GameModeOptions(
    GameModePolicy Policy,
    IReadOnlyCollection<string> AllowList,
    IReadOnlyCollection<string> DenyList);

/// <summary>
/// 游戏模式的判定与迟滞状态机：纯逻辑，无 Win32 调用，证据由各端采集后喂入。
/// 四道闸：硬排除 → 名单 → 反证据 → 持续确认。
/// </summary>
public sealed class GameModeDetector
{
    /// <summary>强证据确认帧数（每帧 500ms → 1.5s）。</summary>
    public const int StrongConfirmSamples = 3;

    /// <summary>弱证据确认帧数（每帧 500ms → 3s）。</summary>
    public const int WeakConfirmSamples = 6;

    /// <summary>已知游戏进程的确认帧数（每帧 500ms → 1s，只防 Tab 切换抖动）。</summary>
    public const int KnownConfirmSamples = 2;

    /// <summary>软退出确认帧数（全屏特征消失后 1s 才退，避免切场景抖钩子）。</summary>
    public const int ExitConfirmSamples = 2;

    private int _hitStreak;
    private int _missStreak;

    public GameModeState State { get; private set; } = GameModeState.Idle;

    /// <summary>最近一次判定的原因，写日志/状态栏用。</summary>
    public string Reason { get; private set; } = "";

    /// <summary>最近一次采样的前台进程名。</summary>
    public string ProcessName { get; private set; } = "";

    public void Reset()
    {
        _hitStreak = 0;
        _missStreak = 0;
        State = GameModeState.Idle;
        Reason = "reset";
    }

    public GameModeState Sample(in GameProbeSample sample, in GameModeOptions options)
    {
        ProcessName = GameProcessNames.Normalize(sample.ProcessName);

        if (options.Policy == GameModePolicy.Off)
            return ResetToIdle("policy-off");

        if (options.Policy == GameModePolicy.Always)
            return EnterGame("policy-always");

        // 第 0 道闸：硬排除，直接判非游戏
        var exclusion = GameModeClassifier.Classify(sample);
        if (exclusion != GameExclusion.None)
            return ResetToIdle("excluded:" + exclusion);

        // 名单优先于证据计算
        if (GameModeClassifier.IsListed(options.DenyList, ProcessName))
            return ResetToIdle("deny-list");

        if (GameModeClassifier.IsListed(options.AllowList, ProcessName))
            return EnterGame("allow-list");

        // 已知游戏：不看光标证据。游戏接管鼠标后系统仍报「光标显示」且不 ClipCursor，
        // 只靠光标判据会把真游戏全漏掉；这里给 2 帧（1s）防 Tab 切换抖动。
        if (State != GameModeState.Game
            && GameModeClassifier.IsKnownGame(ProcessName)
            && (sample.WindowFullscreen || sample.ExclusiveFullScreen))
        {
            _hitStreak++;
            if (_hitStreak >= KnownConfirmSamples) return EnterGame("known-game");
            State = GameModeState.Suspect;
            Reason = "suspect-known";
            return State;
        }

        var shapeInGame = sample.FramelessWindow || sample.ExclusiveFullScreen;

        // 第 2 道闸：反证据——用户刚动过、光标完全正常可见且没被限制，并且窗口不是
        // 「无边框全屏 / 独占全屏」这种沉浸形态，说明是播放器/浏览器这类「一动鼠标就显形」的程序。
        // 沉浸形态不适用此条：游戏里光标常被系统报成可见。
        if (State != GameModeState.Game
            && sample.UserInputRecently && !sample.CursorHidden && !sample.CursorClipped && !shapeInGame)
            return ResetToIdle("cursor-visible");

        var candidate = IsCandidate(sample, out var strong);

        if (State == GameModeState.Game)
        {
            var known = GameModeClassifier.IsKnownGame(ProcessName);

            // 游戏里长时间不动键鼠很正常（过场动画、匹配、罚站）。只要还有沉浸信号
            // 或本来就是已知游戏，就不因空闲退出——否则会「进→退→进」反复装卸钩子。
            if (sample.IdleTooLong && !IsImmersive(sample) && !known)
                return ResetToIdle("idle-too-long");

            // 已知游戏只看「还是不是全屏」：不要求光标/输入证据，那些在游戏里本来就不稳。
            var stillImmersiveFullscreen = sample.WindowFullscreen && !sample.WindowCloaked
                                           && (sample.FramelessWindow || sample.ExclusiveFullScreen);
            if (candidate || (known && stillImmersiveFullscreen))
            {
                _missStreak = 0;
                Reason = candidate ? (strong ? "stay-strong" : "stay-weak") : "stay-known";
                return State;
            }

            _missStreak++;
            return _missStreak >= ExitConfirmSamples
                ? ResetToIdle("left-fullscreen")
                : State;
        }

        if (!candidate)
        {
            _hitStreak = 0;
            return ResetToIdle("not-candidate");
        }

        _hitStreak++;
        var need = strong ? StrongConfirmSamples : WeakConfirmSamples;
        if (_hitStreak < need)
        {
            State = GameModeState.Suspect;
            Reason = strong ? "suspect-strong" : "suspect-weak";
            return State;
        }

        return EnterGame(strong ? "strong" : "weak");
    }

    /// <summary>
    /// 候选：铺满显示器且未被遮蔽，并且是「无边框 / 独占全屏」形态；
    /// 再要一个沉浸信号（独占全屏、光标被锁、光标不显示、系统忙）或者用户正在操作它。
    /// 强证据额外要求独占全屏 + 光标被锁（播放器/浏览器基本做不到）。
    /// </summary>
    private static bool IsCandidate(in GameProbeSample s, out bool strong)
    {
        strong = s.ExclusiveFullScreen && s.CursorClipped;

        var shapeInGame = s.FramelessWindow || s.ExclusiveFullScreen;
        var immersive = IsImmersive(s);
        var active = s.UserInputRecently && !s.IdleTooLong;

        return s.WindowFullscreen && !s.WindowCloaked && shapeInGame && (immersive || active);
    }

    /// <summary>沉浸信号：独占全屏、光标被锁、光标不显示、系统忙 —— 与「有没有鼠标在动」无关。</summary>
    private static bool IsImmersive(in GameProbeSample s)
        => s.ExclusiveFullScreen || s.CursorClipped || s.CursorHidden || s.ShellBusy;

    private GameModeState ResetToIdle(string reason)
    {
        _hitStreak = 0;
        _missStreak = 0;
        State = GameModeState.Idle;
        Reason = reason;
        return State;
    }

    private GameModeState EnterGame(string reason)
    {
        _hitStreak = 0;
        _missStreak = 0;
        State = GameModeState.Game;
        Reason = reason;
        return State;
    }
}
