namespace FlyScreen.Services.Input;

/// <summary>游戏模式策略：穿边跨屏在游戏进程前台时如何处理。</summary>
public enum GameModePolicy
{
    /// <summary>自动识别前台游戏：识别到即暂停穿边跨屏，并摘除键鼠钩子。默认。</summary>
    Auto = 0,

    /// <summary>始终暂停穿边跨屏（识别不准时的手动兜底，热键/托盘切换仍可用）。</summary>
    Always = 1,

    /// <summary>关闭：不识别、不暂停。</summary>
    Off = 2
}

public static class GameModePolicies
{
    /// <summary>越界值一律回到自动档，避免旧 JSON 或对端版本写坏配置。</summary>
    public static GameModePolicy Normalize(int value)
        => value switch
        {
            1 => GameModePolicy.Always,
            2 => GameModePolicy.Off,
            _ => GameModePolicy.Auto
        };
}
