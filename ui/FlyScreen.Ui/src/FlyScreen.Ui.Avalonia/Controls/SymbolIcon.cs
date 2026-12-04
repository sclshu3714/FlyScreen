using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using FlyScreen.Ui.Icons;
using AvaPath = Avalonia.Controls.Shapes.Path;

namespace FlyScreen.Ui.Avalonia.Controls;

public class SymbolIcon : Panel
{
    public static readonly StyledProperty<Symbol> SymbolProperty =
        AvaloniaProperty.Register<SymbolIcon, Symbol>(nameof(Symbol), Symbol.Empty);

    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<SymbolIcon, double>(nameof(IconSize), 16);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<SymbolIcon>();

    private readonly AvaPath _path = new() { Stretch = Stretch.Uniform };

    public SymbolIcon()
    {
        Children.Add(_path);
        Width = IconSize;
        Height = IconSize;
        PropertyChanged += OnPropChanged;
        Update();
    }

    public Symbol Symbol
    {
        get => GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    public double IconSize
    {
        get => GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    private void OnPropChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == SymbolProperty || e.Property == IconSizeProperty || e.Property == ForegroundProperty)
            Update();
    }

    private void Update()
    {
        Width = IconSize;
        Height = IconSize;
        var data = SymbolGlyph.GetPath(Symbol);
        _path.Data = string.IsNullOrEmpty(data) ? null : Geometry.Parse(data);
        _path.Fill = Foreground ?? Brushes.Black;
        _path.Width = IconSize;
        _path.Height = IconSize;
    }
}
