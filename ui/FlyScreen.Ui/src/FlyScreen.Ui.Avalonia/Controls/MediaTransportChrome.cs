using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>播放器运输条壳（顶栏 / 底栏 / 内容）。</summary>
public class MediaTransportChrome : Panel
{
    public static readonly StyledProperty<object?> TopBarProperty =
        AvaloniaProperty.Register<MediaTransportChrome, object?>(nameof(TopBar));

    public static readonly StyledProperty<object?> BottomBarProperty =
        AvaloniaProperty.Register<MediaTransportChrome, object?>(nameof(BottomBar));

    public static readonly StyledProperty<object?> BodyProperty =
        AvaloniaProperty.Register<MediaTransportChrome, object?>(nameof(Body));

    public static readonly StyledProperty<bool> IsChromeVisibleProperty =
        AvaloniaProperty.Register<MediaTransportChrome, bool>(nameof(IsChromeVisible), true);

    private readonly ContentPresenter _body = new();
    private readonly Border _top = new() { Background = new SolidColorBrush(Color.Parse("#99000000")), Padding = new Thickness(12, 8) };
    private readonly Border _bottom = new() { Background = new SolidColorBrush(Color.Parse("#99000000")), Padding = new Thickness(12, 10) };
    private readonly ContentPresenter _topContent = new();
    private readonly ContentPresenter _bottomContent = new();

    public MediaTransportChrome()
    {
        Background = Brushes.Black;
        _top.Child = _topContent;
        _bottom.Child = _bottomContent;
        Children.Add(_body);
        Children.Add(_top);
        Children.Add(_bottom);
        PropertyChanged += (_, e) =>
        {
            if (e.Property == TopBarProperty) _topContent.Content = TopBar;
            else if (e.Property == BottomBarProperty) _bottomContent.Content = BottomBar;
            else if (e.Property == BodyProperty) _body.Content = Body;
            else if (e.Property == IsChromeVisibleProperty) ApplyVis();
        };
        ApplyVis();
    }

    public object? TopBar
    {
        get => GetValue(TopBarProperty);
        set => SetValue(TopBarProperty, value);
    }

    public object? BottomBar
    {
        get => GetValue(BottomBarProperty);
        set => SetValue(BottomBarProperty, value);
    }

    public object? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public bool IsChromeVisible
    {
        get => GetValue(IsChromeVisibleProperty);
        set => SetValue(IsChromeVisibleProperty, value);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _body.Arrange(new Rect(finalSize));
        var topH = _top.IsVisible ? _top.DesiredSize.Height : 0;
        var botH = _bottom.IsVisible ? _bottom.DesiredSize.Height : 0;
        if (_top.IsVisible)
            _top.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(topH, 36)));
        if (_bottom.IsVisible)
            _bottom.Arrange(new Rect(0, finalSize.Height - Math.Max(botH, 48), finalSize.Width, Math.Max(botH, 48)));
        return finalSize;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _body.Measure(availableSize);
        _top.Measure(availableSize);
        _bottom.Measure(availableSize);
        return availableSize;
    }

    private void ApplyVis()
    {
        _top.IsVisible = IsChromeVisible && TopBar is not null;
        _bottom.IsVisible = IsChromeVisible && BottomBar is not null;
        InvalidateArrange();
    }
}
