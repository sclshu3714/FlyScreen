using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>
/// Avalonia 专用 SymbolIcon：在 IconSize 方槽内用矩阵居中绘制 Path（不依赖 Panel 子元素排布）。
/// 仅影响 Avalonia；WPF / MAUI 实现未改。
/// </summary>
public class SymbolIcon : Control
{
    public static readonly StyledProperty<Symbol> SymbolProperty =
        AvaloniaProperty.Register<SymbolIcon, Symbol>(nameof(Symbol), Symbol.Empty);

    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<SymbolIcon, double>(nameof(IconSize), 16);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<SymbolIcon>();

    private Geometry? _geometry;

    public SymbolIcon()
    {
        // Stretch+固定 Width 时 Avalonia 会靠左排布；导航等场景默认居中
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Width = IconSize;
        Height = IconSize;
        MinWidth = IconSize;
        MinHeight = IconSize;
        ClipToBounds = true;
        PropertyChanged += OnPropChanged;
        UpdateGeometry();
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
        if (e.Property == SymbolProperty)
        {
            UpdateGeometry();
            InvalidateVisual();
        }
        else if (e.Property == IconSizeProperty)
        {
            Width = IconSize;
            Height = IconSize;
            MinWidth = IconSize;
            MinHeight = IconSize;
            InvalidateMeasure();
            InvalidateVisual();
        }
        else if (e.Property == ForegroundProperty)
        {
            InvalidateVisual();
        }
    }

    private void UpdateGeometry()
    {
        var data = SymbolGlyph.GetPath(Symbol);
        _geometry = string.IsNullOrEmpty(data) ? null : Geometry.Parse(data);
    }

    public override void Render(DrawingContext context)
    {
        if (_geometry is null)
            return;

        // Material 图标按 24×24 设计坐标；整槽缩放并居中，保留设计留白，各图标视觉中心一致
        const double slot = 24.0;
        var size = IconSize;
        if (size <= 0)
            return;

        var scale = size / slot;
        var matrix = Matrix.CreateScale(scale, scale);
        var brush = Foreground ?? Brushes.Black;
        using (context.PushTransform(matrix))
            context.DrawGeometry(brush, null, _geometry);
    }
}
