namespace FlyScreen.AppMaui.Helpers;

/// <summary>MAUI 形态档：电脑保持 Desktop；平板/手机按宽高选档，矮屏优先。</summary>
public enum MauiUiProfileKind
{
    Desktop,
    Tablet,
    PhonePortrait,
    PhoneLandscape
}

/// <summary>各档共享度量；Windows 固定 Desktop，避免动电脑端观感。</summary>
public readonly record struct MauiUiMetrics(
    MauiUiProfileKind Kind,
    bool CompactNav,
    double PagePad,
    double CardPad,
    double TitleFont,
    double HintFont,
    double BtnH,
    double TopBarH,
    double TopBarBtn,
    double FooterMarginTop,
    double FooterBtnH,
    double FooterMinW,
    bool ShowPageHints,
    double ConnTypeCol,
    double ConnOpCol,
    double ConnBtn,
    double ConnGap,
    double ConnSpacing,
    Thickness ConnPad,
    double DevOpCol,
    double DevStatusCol,
    bool DevHideKind,
    bool DevHideAddr,
    bool DevHideStatus,
    double IconToolBtn);

public static class MauiUiProfile
{
    public const double CompactWidthBreakpoint = 720;
    public const double TabletMaxWidth = 1100;
    public const double ShortHeightBreakpoint = 480;

    public static MauiUiMetrics Resolve(double width, double height)
    {
        var w = width > 0 ? width : 360;
        var h = height > 0 ? height : 640;
#if WINDOWS
        // 电脑：度量固定 Desktop；仅窄宽仍切抽屉（与原 compact 行为一致）
        return Desktop() with { CompactNav = w < CompactWidthBreakpoint };
#else
        var idiom = DeviceInfo.Idiom;
        var phone = idiom == DeviceIdiom.Phone;
        var tablet = idiom == DeviceIdiom.Tablet;

        // 矮屏优先：手机横屏 / 极矮窗口
        if (h < ShortHeightBreakpoint)
            return PhoneLandscape(compactNav: phone || tablet || w < CompactWidthBreakpoint);

        if (phone || w < CompactWidthBreakpoint)
            return PhonePortrait(compactNav: true);

        if (tablet || w < TabletMaxWidth)
            return Tablet(compactNav: false);

        return Desktop();
#endif
    }

    public static MauiUiMetrics Desktop() => new(
        Kind: MauiUiProfileKind.Desktop,
        CompactNav: false,
        PagePad: 16,
        CardPad: 18,
        TitleFont: 15,
        HintFont: 12,
        BtnH: 34,
        TopBarH: 48,
        TopBarBtn: 40,
        FooterMarginTop: 16,
        FooterBtnH: 34,
        FooterMinW: 88,
        ShowPageHints: true,
        ConnTypeCol: 100,
        ConnOpCol: 96,
        ConnBtn: 28,
        ConnGap: 6,
        ConnSpacing: 8,
        ConnPad: new Thickness(12, 10),
        DevOpCol: 96,
        DevStatusCol: 0,
        DevHideKind: false,
        DevHideAddr: false,
        DevHideStatus: false,
        IconToolBtn: 34);

    public static MauiUiMetrics Tablet(bool compactNav) => new(
        Kind: MauiUiProfileKind.Tablet,
        CompactNav: compactNav,
        PagePad: 12,
        CardPad: 14,
        TitleFont: 14,
        HintFont: 11,
        BtnH: 32,
        TopBarH: 44,
        TopBarBtn: 36,
        FooterMarginTop: 10,
        FooterBtnH: 32,
        FooterMinW: 80,
        ShowPageHints: true,
        ConnTypeCol: 72,
        ConnOpCol: 76,
        ConnBtn: 32,
        ConnGap: 4,
        ConnSpacing: 6,
        ConnPad: new Thickness(10, 8),
        DevOpCol: 80,
        DevStatusCol: 88,
        DevHideKind: false,
        DevHideAddr: compactNav,
        DevHideStatus: false,
        IconToolBtn: 32);

    public static MauiUiMetrics PhonePortrait(bool compactNav) => new(
        Kind: MauiUiProfileKind.PhonePortrait,
        CompactNav: compactNav,
        PagePad: 10,
        CardPad: 12,
        TitleFont: 14,
        HintFont: 11,
        BtnH: 32,
        TopBarH: 44,
        TopBarBtn: 36,
        FooterMarginTop: 10,
        FooterBtnH: 32,
        FooterMinW: 72,
        ShowPageHints: true,
        ConnTypeCol: 56,
        ConnOpCol: 72,
        ConnBtn: 34,
        ConnGap: 4,
        ConnSpacing: 4,
        ConnPad: new Thickness(8, 8),
        DevOpCol: 76,
        DevStatusCol: 100,
        DevHideKind: true,
        DevHideAddr: true,
        DevHideStatus: false,
        IconToolBtn: 34);

    public static MauiUiMetrics PhoneLandscape(bool compactNav) => new(
        Kind: MauiUiProfileKind.PhoneLandscape,
        CompactNav: compactNav,
        PagePad: 8,
        CardPad: 8,
        TitleFont: 13,
        HintFont: 10,
        BtnH: 28,
        TopBarH: 36,
        TopBarBtn: 30,
        FooterMarginTop: 4,
        FooterBtnH: 28,
        FooterMinW: 64,
        ShowPageHints: false,
        ConnTypeCol: 48,
        ConnOpCol: 64,
        ConnBtn: 28,
        ConnGap: 4,
        ConnSpacing: 4,
        ConnPad: new Thickness(6, 4),
        DevOpCol: 80,
        DevStatusCol: 0,
        DevHideKind: true,
        DevHideAddr: true,
        DevHideStatus: true,
        IconToolBtn: 28);
}
