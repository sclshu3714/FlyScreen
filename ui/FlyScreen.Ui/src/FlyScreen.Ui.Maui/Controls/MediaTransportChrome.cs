namespace FlyScreen.Ui.Maui.Controls;

/// <summary>播放器运输条壳（顶栏 / 底栏 / 内容）。</summary>
public class MediaTransportChrome : Grid
{
    public static readonly BindableProperty TopBarProperty =
        BindableProperty.Create(nameof(TopBar), typeof(View), typeof(MediaTransportChrome),
            propertyChanged: (b, _, n) => ((MediaTransportChrome)b).OnTop(n as View));

    public static readonly BindableProperty BottomBarProperty =
        BindableProperty.Create(nameof(BottomBar), typeof(View), typeof(MediaTransportChrome),
            propertyChanged: (b, _, n) => ((MediaTransportChrome)b).OnBottom(n as View));

    public static readonly BindableProperty IsChromeVisibleProperty =
        BindableProperty.Create(nameof(IsChromeVisible), typeof(bool), typeof(MediaTransportChrome), true,
            propertyChanged: (b, _, _) => ((MediaTransportChrome)b).ApplyVis());

    public static readonly BindableProperty BodyProperty =
        BindableProperty.Create(nameof(Body), typeof(View), typeof(MediaTransportChrome),
            propertyChanged: (b, _, n) => ((MediaTransportChrome)b).OnBody(n as View));

    private readonly ContentView _body = new();
    private readonly ContentView _top = new() { BackgroundColor = Color.FromArgb("#99000000"), Padding = new Thickness(12, 8) };
    private readonly ContentView _bottom = new() { BackgroundColor = Color.FromArgb("#99000000"), Padding = new Thickness(12, 10) };

    public MediaTransportChrome()
    {
        BackgroundColor = Colors.Black;
        // 单格叠层：内容铺满，顶/底分别贴齐
        Children.Add(_body);
        Children.Add(_top);
        Children.Add(_bottom);
        _body.HorizontalOptions = LayoutOptions.Fill;
        _body.VerticalOptions = LayoutOptions.Fill;
        _top.HorizontalOptions = LayoutOptions.Fill;
        _top.VerticalOptions = LayoutOptions.Start;
        _bottom.HorizontalOptions = LayoutOptions.Fill;
        _bottom.VerticalOptions = LayoutOptions.End;
        ApplyVis();
    }

    public View? TopBar
    {
        get => (View?)GetValue(TopBarProperty);
        set => SetValue(TopBarProperty, value);
    }

    public View? BottomBar
    {
        get => (View?)GetValue(BottomBarProperty);
        set => SetValue(BottomBarProperty, value);
    }

    public View? Body
    {
        get => (View?)GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public bool IsChromeVisible
    {
        get => (bool)GetValue(IsChromeVisibleProperty);
        set => SetValue(IsChromeVisibleProperty, value);
    }

    private void OnTop(View? v)
    {
        _top.Content = v;
        ApplyVis();
    }

    private void OnBottom(View? v)
    {
        _bottom.Content = v;
        ApplyVis();
    }

    private void OnBody(View? v) => _body.Content = v;

    private void ApplyVis()
    {
        _top.IsVisible = IsChromeVisible && TopBar is not null;
        _bottom.IsVisible = IsChromeVisible && BottomBar is not null;
    }
}
