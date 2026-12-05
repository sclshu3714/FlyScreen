namespace FlyScreen.Ui.Appearance;

/// <summary>
/// 异形按钮描边（附图 8 种）：缺一边、另三边有线；四向 ×（普通 / 开口外撇）。
/// 典型用于标题栏、贴边工具条等。
/// </summary>
public enum ButtonBracketKind
{
    /// <summary>无异形，沿用普通圆角矩形。</summary>
    None = 0,

    /// <summary>开口在下：顶 + 左 + 右（无外撇）。</summary>
    Top = 1,

    /// <summary>开口在上：底 + 左 + 右（无外撇）。标题栏贴顶常用。</summary>
    Bottom = 2,

    /// <summary>开口在右：左 + 上 + 下（无外撇）。</summary>
    Left = 3,

    /// <summary>开口在左：右 + 上 + 下（无外撇）。</summary>
    Right = 4,

    /// <summary>开口在下，开口两端外撇。</summary>
    TopFlared = 5,

    /// <summary>开口在上，开口两端外撇（标题栏按钮）。</summary>
    BottomFlared = 6,

    /// <summary>开口在右，开口两端外撇。</summary>
    LeftFlared = 7,

    /// <summary>开口在左，开口两端外撇。</summary>
    RightFlared = 8
}
