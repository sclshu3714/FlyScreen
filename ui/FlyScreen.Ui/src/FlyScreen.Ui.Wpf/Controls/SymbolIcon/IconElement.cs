using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Controls;

/// <summary>图标元素基类，对标 WPF-UI IconElement。</summary>
public abstract class IconElement : Control
{
}

/// <summary>基于 Path 数据的符号图标，对标 WPF-UI SymbolIcon。</summary>
public class SymbolIcon : IconElement
{
    static SymbolIcon()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SymbolIcon),
            new FrameworkPropertyMetadata(typeof(SymbolIcon)));
    }

    public SymbolIcon() { }

    public SymbolIcon(Symbol symbol)
    {
        Symbol = symbol;
    }

    public static readonly DependencyProperty SymbolProperty =
        DependencyProperty.Register(nameof(Symbol), typeof(Symbol), typeof(SymbolIcon),
            new PropertyMetadata(Symbol.Empty, OnSymbolChanged));

    public static readonly DependencyProperty FilledProperty =
        DependencyProperty.Register(nameof(Filled), typeof(bool), typeof(SymbolIcon),
            new PropertyMetadata(false));

    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(SymbolIcon),
            new PropertyMetadata(null));

    public Symbol Symbol
    {
        get => (Symbol)GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    public bool Filled
    {
        get => (bool)GetValue(FilledProperty);
        set => SetValue(FilledProperty, value);
    }

    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    private static void OnSymbolChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SymbolIcon icon) return;
        var path = SymbolGlyph.GetPath((Symbol)e.NewValue);
        icon.Data = string.IsNullOrEmpty(path) ? null : Geometry.Parse(path);
    }
}

/// <summary>Markup 扩展：在 XAML 中写 <c>Icon="{ui:SymbolIcon Home}"</c>。</summary>
public sealed class SymbolIconExtension : System.Windows.Markup.MarkupExtension
{
    public SymbolIconExtension() { }

    public SymbolIconExtension(Symbol symbol) => Symbol = symbol;

    public Symbol Symbol { get; set; }

    public double FontSize { get; set; } = 16;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new SymbolIcon { Symbol = Symbol, FontSize = FontSize };
}
