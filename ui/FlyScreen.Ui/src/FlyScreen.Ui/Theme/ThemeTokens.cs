namespace FlyScreen.Ui.Theme;

/// <summary>
/// 主题色/表面令牌（hex，可含 alpha）。
/// PopupBackground 供浮层实心背景；SupportsWallpaper 表示背景图主题下窗体表面可透明。
/// </summary>
public sealed record ThemeTokens(
    string Accent,
    string AccentLight,
    string AccentDark,
    string TextPrimary,
    string TextSecondary,
    string TextDisabled,
    string TextOnAccent,
    string FillPrimary,
    string FillSecondary,
    string FillTertiary,
    string FillDisabled,
    string StrokePrimary,
    string StrokeSecondary,
    string Background,
    string BackgroundAlt,
    string Layer,
    string LayerAlt,
    string CardBackground,
    string ControlFill,
    string ControlFillHover,
    string ControlFillPressed,
    string ControlStroke,
    string Success,
    string SuccessBackground,
    string Caution,
    string CautionBackground,
    string Danger,
    string DangerBackground,
    string Info,
    string InfoBackground,
    string ScrollThumb,
    string ScrollThumbHover,
    string PopupBackground,
    bool SupportsWallpaper = false);

/// <summary>字体度量令牌。</summary>
public sealed record TypographyTokens(
    string FontFamily,
    double CaptionSize,
    double BodySize,
    double BodyStrongSize,
    double SubtitleSize,
    double TitleSize,
    double TitleLargeSize,
    double DisplaySize);

/// <summary>间距与圆角令牌。</summary>
public sealed record MetricTokens(
    double CornerRadiusSmall,
    double CornerRadiusMedium,
    double CornerRadiusLarge,
    double SpacingXXS,
    double SpacingXS,
    double SpacingS,
    double SpacingM,
    double SpacingL,
    double SpacingXL,
    double ControlHeight);
