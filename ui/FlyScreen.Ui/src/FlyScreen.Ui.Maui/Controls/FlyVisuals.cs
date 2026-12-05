using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;
using MauiButton = Microsoft.Maui.Controls.Button;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>表面 / 反馈控件共用的主题与构件工具。</summary>
internal static class FlyVisuals
{
    /// <summary>立即应用一次主题，并在控件加载期间跟随 <see cref="ThemeService.Changed"/>。</summary>
    public static void TrackTheme(VisualElement element, Action apply)
    {
        void OnChanged(object? sender, ApplicationTheme theme) => apply();

        element.Loaded += (_, _) =>
        {
            ThemeService.Changed -= OnChanged;
            ThemeService.Changed += OnChanged;
            apply();
        };
        element.Unloaded += (_, _) => ThemeService.Changed -= OnChanged;
        apply();
    }

    /// <summary>object 内容 → View：View 原样；Symbol → SymbolIcon；ImageSource → Image；其余 → Label。</summary>
    public static View? ToView(object? content, Color? textColor = null, double fontSize = 14) => content switch
    {
        null => null,
        View view => view,
        Symbol symbol => new SymbolIcon(symbol) { Foreground = textColor },
        ImageSource image => new Image { Source = image, WidthRequest = 16, HeightRequest = 16 },
        _ => new MauiLabel
        {
            Text = content.ToString(),
            FontSize = fontSize,
            TextColor = textColor ?? ThemeColors.Get("TextPrimary", Colors.Black),
            VerticalTextAlignment = TextAlignment.Center
        }
    };

    public static Border CreateBorder(double cornerRadius, double strokeThickness = 1) => new()
    {
        StrokeThickness = strokeThickness,
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(cornerRadius) }
    };

    public static void SetCornerRadius(Border border, CornerRadius radius) =>
        border.StrokeShape = new RoundRectangle { CornerRadius = radius };

    /// <summary>透明小图标按钮（关闭 ✕ 等）。</summary>
    public static Border CreateIconButton(Symbol symbol, Action onTap, out SymbolIcon icon, double iconSize = 12)
    {
        icon = new SymbolIcon(symbol) { IconSize = iconSize };
        var host = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            WidthRequest = 28,
            HeightRequest = 28,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) },
            Content = icon,
            VerticalOptions = LayoutOptions.Start
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap();
        host.GestureRecognizers.Add(tap);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => host.BackgroundColor = ThemeColors.Get("ControlFillHover", Colors.Transparent);
        pointer.PointerExited += (_, _) => host.BackgroundColor = Colors.Transparent;
        host.GestureRecognizers.Add(pointer);
        return host;
    }

    /// <summary>ControlAppearance → (背景, 前景, 描边)，与 WPF / Avalonia 外观映射一致。</summary>
    public static (Color Background, Color Foreground, Color Stroke) Appearance(ControlAppearance appearance)
    {
        (Color, Color, Color) Solid(string key, Color fallback)
        {
            var c = ThemeColors.Get(key, fallback);
            return (c, ThemeColors.Get("TextOnAccent", Colors.White), c);
        }

        return appearance switch
        {
            ControlAppearance.Secondary => (
                ThemeColors.Get("ControlFill", Colors.White),
                ThemeColors.Get("TextPrimary", Colors.Black),
                ThemeColors.Get("ControlStroke", Colors.Gray)),
            ControlAppearance.Info => Solid("Info", Colors.DodgerBlue),
            ControlAppearance.Success => Solid("Success", Colors.Green),
            ControlAppearance.Caution => Solid("Caution", Colors.Orange),
            ControlAppearance.Danger => Solid("Danger", Colors.Red),
            ControlAppearance.Light => (Colors.White, Colors.Black, ThemeColors.Get("ControlStroke", Colors.LightGray)),
            ControlAppearance.Dark => (Colors.Black, Colors.White, Colors.Black),
            ControlAppearance.Transparent => (
                Colors.Transparent,
                ThemeColors.Get("TextPrimary", Colors.Black),
                Colors.Transparent),
            _ => Solid("Accent", Colors.DodgerBlue)
        };
    }

    public static MauiButton CreateDialogButton(Action onClick)
    {
        var button = new MauiButton
        {
            MinimumWidthRequest = 96,
            MinimumHeightRequest = 32,
            Padding = new Thickness(12, 6),
            CornerRadius = 6,
            BorderWidth = 1
        };
        button.Clicked += (_, _) => onClick();
        return button;
    }

    public static void StyleButton(MauiButton button, ControlAppearance appearance)
    {
        var (bg, fg, stroke) = Appearance(appearance);
        button.BackgroundColor = bg;
        button.TextColor = fg;
        button.BorderColor = stroke;
        button.BorderWidth = appearance == ControlAppearance.Transparent ? 0 : 1;
    }

    public static Symbol SeveritySymbol(InfoBarSeverity severity) => severity switch
    {
        InfoBarSeverity.Success => Symbol.Success,
        InfoBarSeverity.Warning => Symbol.Warning,
        InfoBarSeverity.Error => Symbol.Error,
        _ => Symbol.Info
    };

    public static string SeverityKey(InfoBarSeverity severity) => severity switch
    {
        InfoBarSeverity.Success => "Success",
        InfoBarSeverity.Warning => "Caution",
        InfoBarSeverity.Error => "Danger",
        _ => "Info"
    };
}

/// <summary>
/// 带 ControlTemplate 的内容视图基类：<see cref="Padding"/> 作用于模板内边框（与 WPF 语义一致），
/// 而非 ContentView 外侧。
/// </summary>
public abstract class FlyContentView : ContentView
{
    public static new readonly BindableProperty PaddingProperty =
        BindableProperty.Create(nameof(Padding), typeof(Thickness), typeof(FlyContentView), default(Thickness),
            propertyChanged: (b, _, _) => ((FlyContentView)b).Refresh());

    private bool _ready;

    public new Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    /// <summary>派生类构造末尾调用：挂模板并开始跟随主题。</summary>
    protected void InitializeTemplate(View root)
    {
        ControlTemplate = new ControlTemplate(() => root);
        _ready = true;
        FlyVisuals.TrackTheme(this, Refresh);
    }

    /// <summary>重新应用属性与主题色到模板构件。</summary>
    protected void Refresh()
    {
        if (_ready)
            OnRefresh();
    }

    protected abstract void OnRefresh();

    protected static void RefreshOnChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((FlyContentView)bindable).Refresh();
}
