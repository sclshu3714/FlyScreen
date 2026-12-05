using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Theme;

/// <summary>内置浅/深/背景图色板与字体度量。</summary>
public static class ThemePalette
{
    public static ThemeTokens Light { get; } = new(
        Accent: "#2563EB",
        AccentLight: "#DBEAFE",
        AccentDark: "#1D4ED8",
        TextPrimary: "#111827",
        TextSecondary: "#6B7280",
        TextDisabled: "#9CA3AF",
        TextOnAccent: "#FFFFFF",
        FillPrimary: "#FFFFFF",
        FillSecondary: "#F3F4F6",
        FillTertiary: "#E5E7EB",
        FillDisabled: "#F9FAFB",
        StrokePrimary: "#D1D5DB",
        StrokeSecondary: "#E5E7EB",
        Background: "#F7F8FA",
        BackgroundAlt: "#FFFFFF",
        Layer: "#FFFFFF",
        LayerAlt: "#F3F4F6",
        CardBackground: "#FFFFFF",
        ControlFill: "#FFFFFF",
        ControlFillHover: "#F9FAFB",
        ControlFillPressed: "#EFF6FF",
        ControlStroke: "#D1D5DB",
        Success: "#059669",
        SuccessBackground: "#ECFDF5",
        Caution: "#D97706",
        CautionBackground: "#FEF3C7",
        Danger: "#DC2626",
        DangerBackground: "#FEE2E2",
        Info: "#2563EB",
        InfoBackground: "#DBEAFE",
        ScrollThumb: "#CBD5E1",
        ScrollThumbHover: "#94A3B8",
        PopupBackground: "#FFFFFF",
        SupportsWallpaper: false);

    public static ThemeTokens Dark { get; } = new(
        Accent: "#3B82F6",
        AccentLight: "#1E3A5F",
        AccentDark: "#1D4ED8",
        TextPrimary: "#E2E8F0",
        TextSecondary: "#94A3B8",
        TextDisabled: "#64748B",
        TextOnAccent: "#FFFFFF",
        FillPrimary: "#0F172A",
        FillSecondary: "#1E293B",
        FillTertiary: "#334155",
        FillDisabled: "#111827",
        StrokePrimary: "#475569",
        StrokeSecondary: "#334155",
        Background: "#0F172A",
        BackgroundAlt: "#111827",
        Layer: "#1E293B",
        LayerAlt: "#0F172A",
        CardBackground: "#1E293B",
        ControlFill: "#0F172A",
        ControlFillHover: "#334155",
        ControlFillPressed: "#243447",
        ControlStroke: "#475569",
        Success: "#34D399",
        SuccessBackground: "#0F3D2E",
        Caution: "#FBBF24",
        CautionBackground: "#422006",
        Danger: "#F87171",
        DangerBackground: "#450A0A",
        Info: "#3B82F6",
        InfoBackground: "#1E3A5F",
        ScrollThumb: "#64748B",
        ScrollThumbHover: "#94A3B8",
        PopupBackground: "#1E293B",
        SupportsWallpaper: false);

    /// <summary>
    /// 背景图主题分层：
    /// - Background：轻衬底，壁纸必须清晰可见；
    /// - Layer：导航等条带中等不透明；
    /// - Card/Control：近实心，保证文字对比；
    /// - PopupBackground：实心浮层。
    /// </summary>
    public static ThemeTokens Wallpaper { get; } = Light with
    {
        SupportsWallpaper = true,
        // 窗体轻衬底（约 20%）：大面积透壁纸
        Background = "#33F7F8FA",
        BackgroundAlt = "#40FFFFFF",
        // 导航轨等条带（约 70%）
        Layer = "#B3FFFFFF",
        LayerAlt = "#99F3F4F6",
        // 卡片/控件（约 90%）：字可读，又不铺满整窗
        CardBackground = "#E6FFFFFF",
        FillPrimary = "#E6FFFFFF",
        FillSecondary = "#D9F3F4F6",
        FillTertiary = "#CCE5E7EB",
        ControlFill = "#F0FFFFFF",
        ControlFillHover = "#FAFFFFFF",
        ControlFillPressed = "#D9EFF6FF",
        ControlStroke = "#B3D1D5DB",
        StrokePrimary = "#B3D1D5DB",
        StrokeSecondary = "#99E5E7EB",
        AccentLight = "#CCDBEAFE",
        SuccessBackground = "#CCECFDF5",
        CautionBackground = "#CCFEF3C7",
        DangerBackground = "#CCFEE2E2",
        InfoBackground = "#CCDBEAFE",
        ScrollThumb = "#99CBD5E1",
        ScrollThumbHover = "#B394A3B8",
        PopupBackground = "#FFFFFF"
    };

    public static TypographyTokens Typography { get; } = new(
        FontFamily: "Segoe UI Variable, Segoe UI, Microsoft YaHei UI, sans-serif",
        CaptionSize: 12,
        BodySize: 14,
        BodyStrongSize: 14,
        SubtitleSize: 20,
        TitleSize: 28,
        TitleLargeSize: 40,
        DisplaySize: 68);

    public static MetricTokens Metrics { get; } = new(
        CornerRadiusSmall: 4,
        CornerRadiusMedium: 8,
        CornerRadiusLarge: 12,
        SpacingXXS: 2,
        SpacingXS: 4,
        SpacingS: 8,
        SpacingM: 12,
        SpacingL: 16,
        SpacingXL: 24,
        ControlHeight: 34);

    public static bool SupportsWallpaper(ApplicationTheme theme) =>
        theme == ApplicationTheme.Wallpaper;

    public static ThemeTokens Get(ApplicationTheme theme) => theme switch
    {
        ApplicationTheme.Dark => Dark,
        ApplicationTheme.Wallpaper => Wallpaper,
        _ => Light
    };

    /// <summary>
    /// 浮层/弹出面板色板：始终实心（下拉项、菜单、ToolTip 等）。
    /// </summary>
    public static ThemeTokens ForPopup(ApplicationTheme theme)
    {
        var baseTokens = theme == ApplicationTheme.Dark ? Dark : Light;
        return baseTokens with
        {
            SupportsWallpaper = false,
            Background = baseTokens.PopupBackground,
            Layer = baseTokens.PopupBackground,
            CardBackground = baseTokens.PopupBackground,
            ControlFill = baseTokens.ControlFill,
            FillPrimary = baseTokens.FillPrimary
        };
    }

    /// <summary>
    /// 独立弹窗色板。
    /// <paramref name="useWallpaper"/> 为 true 且当前为背景图主题时，沿用半透明表面；
    /// 否则强制实心（不允许透明）。
    /// </summary>
    public static ThemeTokens ForDialog(ApplicationTheme theme, bool useWallpaper = false)
    {
        if (useWallpaper && theme == ApplicationTheme.Wallpaper)
            return Wallpaper;

        // 弹窗无壁纸层时半透明会透出主界面，改用对应明暗实心色
        var solid = theme == ApplicationTheme.Dark ? Dark : Light;
        return solid with { SupportsWallpaper = false };
    }

    /// <summary>资源键 → hex，供各端 ThemeService 批量覆写。</summary>
    public static IReadOnlyDictionary<string, string> ToColorMap(ThemeTokens t) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Accent"] = t.Accent,
            ["AccentLight"] = t.AccentLight,
            ["AccentDark"] = t.AccentDark,
            ["TextPrimary"] = t.TextPrimary,
            ["TextSecondary"] = t.TextSecondary,
            ["TextDisabled"] = t.TextDisabled,
            ["TextOnAccent"] = t.TextOnAccent,
            ["FillPrimary"] = t.FillPrimary,
            ["FillSecondary"] = t.FillSecondary,
            ["FillTertiary"] = t.FillTertiary,
            ["FillDisabled"] = t.FillDisabled,
            ["StrokePrimary"] = t.StrokePrimary,
            ["StrokeSecondary"] = t.StrokeSecondary,
            ["Background"] = t.Background,
            ["BackgroundAlt"] = t.BackgroundAlt,
            ["Layer"] = t.Layer,
            ["LayerAlt"] = t.LayerAlt,
            ["CardBackground"] = t.CardBackground,
            ["ControlFill"] = t.ControlFill,
            ["ControlFillHover"] = t.ControlFillHover,
            ["ControlFillPressed"] = t.ControlFillPressed,
            ["ControlStroke"] = t.ControlStroke,
            ["Success"] = t.Success,
            ["SuccessBackground"] = t.SuccessBackground,
            ["Caution"] = t.Caution,
            ["CautionBackground"] = t.CautionBackground,
            ["Danger"] = t.Danger,
            ["DangerBackground"] = t.DangerBackground,
            ["DangerHover"] = t.Danger,
            ["Info"] = t.Info,
            ["InfoBackground"] = t.InfoBackground,
            ["ScrollThumb"] = t.ScrollThumb,
            ["ScrollThumbHover"] = t.ScrollThumbHover,
            ["PopupBackground"] = t.PopupBackground,
            ["White"] = "#FFFFFF",
            ["Black"] = "#000000",
            // 播放器运输条（VideoWall / PlaybackSlider）
            ["PlaybackAccent"] = "#00D4C8",
            ["PlaybackTrackBg"] = "#66FFFFFF",
            ["PlaybackVolumeGradient"] = "#00D4C8",

            // 现网 Theme 兼容别名（业务 XAML 仍写 Blue/CardBg 等时可切库）
            ["Blue"] = t.Accent,
            ["BlueSoft"] = t.AccentLight,
            ["BlueHover"] = t.ControlFillPressed,
            ["BluePress"] = t.AccentDark,
            ["Text"] = t.TextPrimary,
            ["Muted"] = t.TextSecondary,
            ["Placeholder"] = t.TextDisabled,
            ["WinBg"] = t.Background,
            ["CardBg"] = t.CardBackground,
            ["PaneBg"] = t.BackgroundAlt,
            ["SubtleBg"] = t.FillSecondary,
            ["Line"] = t.StrokeSecondary,
            ["ControlBg"] = t.ControlFill,
            ["ControlBorder"] = t.ControlStroke,
            ["ControlHover"] = t.ControlFillHover,
            ["Primary"] = t.Accent,
            ["PopupBg"] = t.PopupBackground,
            ["ListBg"] = t.FillDisabled,
            ["MatrixBg"] = t.FillDisabled,
            ["SuccessSoft"] = t.SuccessBackground,
            ["Warn"] = t.Caution,
            ["WarnSoft"] = t.CautionBackground,
            ["ScrollTrack"] = "#00000000",
            ["ScrollThumbDrag"] = t.ScrollThumbHover
        };

    /// <summary>工具卡 / 滚动条等主题相关扩展色（随 Light/Dark/Wallpaper）。</summary>
    public static IReadOnlyDictionary<string, string> GetSurfaceExtraColors(ApplicationTheme theme) =>
        theme switch
        {
            ApplicationTheme.Dark => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ToolCardNotInstalledBg"] = "#1E293B",
                ["ToolCardInstalledBg"] = "#0F3D2E",
                ["ToolCardRunningBg"] = "#1E3A5F",
                ["ToolCardInstallingBg"] = "#243447",
                ["ToolCardProgress"] = "#3B82F6",
                ["ScrollTrack"] = "#00000000",
                ["ScrollThumbDrag"] = "#CBD5E1"
            },
            ApplicationTheme.Wallpaper => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ToolCardNotInstalledBg"] = "#66F3F4F6",
                ["ToolCardInstalledBg"] = "#66ECFDF5",
                ["ToolCardRunningBg"] = "#66DBEAFE",
                ["ToolCardInstallingBg"] = "#66EFF6FF",
                ["ToolCardProgress"] = "#93C5FD",
                ["ScrollTrack"] = "#00000000",
                ["ScrollThumbDrag"] = "#CC64748B"
            },
            _ => new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ToolCardNotInstalledBg"] = "#F3F4F6",
                ["ToolCardInstalledBg"] = "#ECFDF5",
                ["ToolCardRunningBg"] = "#DBEAFE",
                ["ToolCardInstallingBg"] = "#EFF6FF",
                ["ToolCardProgress"] = "#93C5FD",
                ["ScrollTrack"] = "#00000000",
                ["ScrollThumbDrag"] = "#64748B"
            }
        };

    /// <summary>合并令牌色 + 表面扩展色（含 ToolCard*）。</summary>
    public static IReadOnlyDictionary<string, string> ToColorMap(ApplicationTheme theme)
    {
        var map = new Dictionary<string, string>(ToColorMap(Get(theme)), StringComparer.Ordinal);
        foreach (var (k, v) in GetSurfaceExtraColors(theme))
            map[k] = v;
        return map;
    }

    /// <summary>现网 Theme 色键列表（不含 Brush/Color 后缀），供各端写入同名资源。</summary>
    public static readonly string[] LegacyColorKeys =
    [
        "Blue", "BlueSoft", "BlueHover", "BluePress",
        "Text", "Muted", "Placeholder",
        "WinBg", "CardBg", "PaneBg", "SubtleBg", "Line",
        "ControlBg", "ControlBorder", "ControlHover",
        "Primary", "PopupBg", "ListBg", "MatrixBg",
        "Success", "SuccessSoft", "Warn", "WarnSoft",
        "Danger", "DangerBackground", "DangerHover",
        "White", "Black",
        "ToolCardNotInstalledBg", "ToolCardInstalledBg", "ToolCardRunningBg",
        "ToolCardInstallingBg", "ToolCardProgress",
        "ScrollTrack", "ScrollThumb", "ScrollThumbHover", "ScrollThumbDrag",
        "PlaybackAccent", "PlaybackTrackBg", "PlaybackVolumeGradient"
    ];
}
