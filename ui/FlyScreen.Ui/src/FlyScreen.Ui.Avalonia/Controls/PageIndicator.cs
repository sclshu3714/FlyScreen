using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>页码圆点/胶囊指示器。</summary>
public class PageIndicator : StackPanel
{
    public static readonly StyledProperty<int> PageCountProperty =
        AvaloniaProperty.Register<PageIndicator, int>(nameof(PageCount));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<PageIndicator, int>(nameof(SelectedIndex), defaultBindingMode: global::Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<PageIndicatorStyle> IndicatorStyleProperty =
        AvaloniaProperty.Register<PageIndicator, PageIndicatorStyle>(nameof(IndicatorStyle), PageIndicatorStyle.Dot);

    private int _lastRaised = -1;

    public PageIndicator()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
    }

    public int PageCount
    {
        get => GetValue(PageCountProperty);
        set => SetValue(PageCountProperty, value);
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public PageIndicatorStyle IndicatorStyle
    {
        get => GetValue(IndicatorStyleProperty);
        set => SetValue(IndicatorStyleProperty, value);
    }

    public event EventHandler? SelectionChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PageCountProperty || change.Property == IndicatorStyleProperty)
            Rebuild();
        else if (change.Property == SelectedIndexProperty)
        {
            RefreshActive();
            if (_lastRaised != SelectedIndex)
            {
                _lastRaised = SelectedIndex;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void Rebuild()
    {
        Children.Clear();
        var count = Math.Max(0, PageCount);
        for (var i = 0; i < count; i++)
        {
            var idx = i;
            Control dot = IndicatorStyle == PageIndicatorStyle.Pill
                ? new Border
                {
                    Width = i == SelectedIndex ? 18 : 8,
                    Height = 8,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(4, 0),
                    Background = InactiveBrush()
                }
                : new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Margin = new Thickness(4, 0),
                    Fill = InactiveBrush()
                };
            dot.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Left)
                    SelectedIndex = idx;
            };
            Children.Add(dot);
        }

        RefreshActive();
    }

    private void RefreshActive()
    {
        for (var i = 0; i < Children.Count; i++)
        {
            var active = i == SelectedIndex;
            switch (Children[i])
            {
                case Ellipse el:
                    el.Fill = active ? Brushes.White : InactiveBrush();
                    break;
                case Border bd:
                    bd.Background = active ? Brushes.White : InactiveBrush();
                    bd.Width = active ? 18 : 8;
                    break;
            }
        }
    }

    private static IBrush InactiveBrush() => new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
}