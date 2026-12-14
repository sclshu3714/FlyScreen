namespace FlyScreen.Services.ScreenExtend;

/// <summary>Host 源机隐私屏保外观（本机记忆 + 投影请求携带；旧端缺省 0=风景图）。</summary>
public static class PrivacyHostShieldStyles
{
    /// <summary>内置风景图遮盖。</summary>
    public const int Image = 0;

    /// <summary>纯深黑遮盖。</summary>
    public const int DeepBlack = 1;

    public static int Clamp(int style)
        => style == DeepBlack ? DeepBlack : Image;

    public static bool IsDeepBlack(int style) => Clamp(style) == DeepBlack;
}
