using FlyScreen.Ui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MauiEllipse = Microsoft.Maui.Controls.Shapes.Ellipse;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>页码圆点/胶囊指示器。</summary>
public class PageIndicator : HorizontalStackLayout
{
    public static readonly BindableProperty PageCountProperty =
        BindableProperty.Create(nameof(PageCount), typeof(int), typeof(PageIndicator), 0,
            propertyChanged: (b, _, _) => ((PageIndicator)b).Rebuild());

    public static readonly BindableProperty SelectedIndexProperty =
        BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(PageIndicator), 0, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((PageIndicator)b).OnSelectedChanged());

    public static readonly BindableProperty IndicatorStyleProperty =
        BindableProperty.Create(nameof(IndicatorStyle), typeof(PageIndicatorStyle), typeof(PageIndicator),
            PageIndicatorStyle.Dot, propertyChanged: (b, _, _) => ((PageIndicator)b).Rebuild());

    private int _lastRaised = -1;

    public PageIndicator()
    {
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.End;
        Spacing = 0;
    }

    public int PageCount
    {
        get => (int)GetValue(PageCountProperty);
        set => SetValue(PageCountProperty, value);
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public PageIndicatorStyle IndicatorStyle
    {
        get => (PageIndicatorStyle)GetValue(IndicatorStyleProperty);
        set => SetValue(IndicatorStyleProperty, value);
    }

    public event EventHandler? SelectionChanged;

    private void OnSelectedChanged()
    {
        RefreshActive();
        if (_lastRaised != SelectedIndex)
        {
            _lastRaised = SelectedIndex;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Rebuild()
    {
        Children.Clear();
        var count = Math.Max(0, PageCount);
        for (var i = 0; i < count; i++)
        {
            var idx = i;
            View dot = IndicatorStyle == PageIndicatorStyle.Pill
                ? new Border
                {
                    WidthRequest = i == SelectedIndex ? 18 : 8,
                    HeightRequest = 8,
                    StrokeThickness = 0,
                    Margin = new Thickness(4, 0),
                    StrokeShape = new RoundRectangle { CornerRadius = 4 },
                    BackgroundColor = InactiveColor()
                }
                : new MauiEllipse
                {
                    WidthRequest = 8,
                    HeightRequest = 8,
                    Margin = new Thickness(4, 0),
                    Fill = InactiveColor()
                };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => SelectedIndex = idx;
            dot.GestureRecognizers.Add(tap);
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
                case MauiEllipse el:
                    el.Fill = active ? Colors.White : InactiveColor();
                    break;
                case Border bd:
                    bd.BackgroundColor = active ? Colors.White : InactiveColor();
                    bd.WidthRequest = active ? 18 : 8;
                    break;
            }
        }
    }

    private static Color InactiveColor() => Color.FromArgb("#70FFFFFF");
}