using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;
using MauiPath = Microsoft.Maui.Controls.Shapes.Path;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>基于 Path 数据的符号图标，对标 WPF SymbolIcon。<see cref="Foreground"/> 为空时跟随 TextPrimary。</summary>
public class SymbolIcon : ContentView
{
    public static readonly BindableProperty SymbolProperty =
        BindableProperty.Create(nameof(Symbol), typeof(Symbol), typeof(SymbolIcon), Symbol.Empty,
            propertyChanged: (b, _, _) => ((SymbolIcon)b).UpdateData());

    public static readonly BindableProperty IconSizeProperty =
        BindableProperty.Create(nameof(IconSize), typeof(double), typeof(SymbolIcon), 16d,
            propertyChanged: (b, _, _) => ((SymbolIcon)b).UpdateSize());

    public static readonly BindableProperty ForegroundProperty =
        BindableProperty.Create(nameof(Foreground), typeof(Color), typeof(SymbolIcon),
            propertyChanged: (b, _, _) => ((SymbolIcon)b).UpdateFill());

    private readonly MauiPath _path = new() { Aspect = Stretch.Uniform };

    public SymbolIcon()
    {
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.Center;
        Content = _path;
        UpdateSize();
        FlyVisuals.TrackTheme(this, UpdateFill);
    }

    public SymbolIcon(Symbol symbol) : this() => Symbol = symbol;

    public Symbol Symbol
    {
        get => (Symbol)GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public Color? Foreground
    {
        get => (Color?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    private void UpdateData()
    {
        var data = SymbolGlyph.GetPath(Symbol);
        _path.Data = string.IsNullOrEmpty(data)
            ? null
            : (Geometry?)new PathGeometryConverter().ConvertFromInvariantString(data);
    }

    private void UpdateSize()
    {
        WidthRequest = IconSize;
        HeightRequest = IconSize;
        _path.WidthRequest = IconSize;
        _path.HeightRequest = IconSize;
    }

    private void UpdateFill() => _path.Fill = Foreground ?? ThemeColors.Get("TextPrimary", Colors.Black);
}
