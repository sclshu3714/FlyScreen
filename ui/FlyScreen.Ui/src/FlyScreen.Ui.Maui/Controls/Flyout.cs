namespace FlyScreen.Ui.Maui.Controls;

/// <summary>Flyout 相对锚点的弹出方向（对应 WPF PlacementMode 常用值）。</summary>
public enum FlyoutPlacementMode
{
    Bottom,
    Top,
    Left,
    Right
}

/// <summary>
/// 浮出层，对标 WPF Flyout（IsOpen / Placement / PlacementTarget + Opened/Closed）。
/// 自身在布局中不占位；打开时把 Content 放进当前页面覆盖层的实心面板，点击面板外关闭。
/// </summary>
public class Flyout : ContentView
{
    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(Flyout), false, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((Flyout)b).SyncOverlay());

    public static readonly BindableProperty PlacementProperty =
        BindableProperty.Create(nameof(Placement), typeof(FlyoutPlacementMode), typeof(Flyout), FlyoutPlacementMode.Bottom);

    public static readonly BindableProperty PlacementTargetProperty =
        BindableProperty.Create(nameof(PlacementTarget), typeof(VisualElement), typeof(Flyout));

    private readonly Border _panel;
    private readonly AbsoluteLayout _layer;
    private Grid? _host;

    public Flyout()
    {
        // 不在原位置渲染 Content
        ControlTemplate = new ControlTemplate(() => new Grid());

        _panel = FlyVisuals.CreateBorder(8);
        _panel.Padding = new Thickness(12);
        _panel.Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.15f, Radius = 12, Offset = new Point(0, 4) };
        _panel.SizeChanged += (_, _) => PositionPanel();

        var dismiss = new BoxView { Color = Colors.Transparent };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => IsOpen = false;
        dismiss.GestureRecognizers.Add(tap);

        _layer = new AbsoluteLayout();
        AbsoluteLayout.SetLayoutBounds(dismiss, new Rect(0, 0, 1, 1));
        AbsoluteLayout.SetLayoutFlags(dismiss, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.All);
        _layer.Children.Add(dismiss);
        _layer.Children.Add(_panel);
        _layer.SizeChanged += (_, _) => PositionPanel();
    }

    public event EventHandler? Opened;

    public event EventHandler? Closed;

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public FlyoutPlacementMode Placement
    {
        get => (FlyoutPlacementMode)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    /// <summary>显式锚点；为空时锚定自身。</summary>
    public VisualElement? PlacementTarget
    {
        get => (VisualElement?)GetValue(PlacementTargetProperty);
        set => SetValue(PlacementTargetProperty, value);
    }

    public void Show() => IsOpen = true;

    public void Hide() => IsOpen = false;

    private void SyncOverlay()
    {
        if (IsOpen)
            Open();
        else
            Close();
    }

    private void Open()
    {
        _host ??= OverlayHost.Resolve(PlacementTarget ?? this);
        if (_host is null)
        {
            IsOpen = false;
            return;
        }

        _panel.BackgroundColor = ThemeColors.Get("PopupBackground", Colors.White);
        _panel.Stroke = ThemeColors.Get("StrokePrimary", Colors.LightGray);
        _panel.BindingContext = BindingContext;
        _panel.Content = Content;
        OverlayHost.Add(_host, _layer);
        PositionPanel();
        Opened?.Invoke(this, EventArgs.Empty);
    }

    private void Close()
    {
        if (_layer.Parent is null) return;
        OverlayHost.Remove(_layer);
        _panel.Content = null;
        _host = null;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void PositionPanel()
    {
        if (_host is null || _layer.Parent is null) return;
        var anchor = PlacementTarget ?? this;
        var origin = OverlayHost.PositionIn(anchor, _host);
        var pw = _panel.Width > 0 ? _panel.Width : _panel.DesiredSize.Width;
        var ph = _panel.Height > 0 ? _panel.Height : _panel.DesiredSize.Height;
        const double gap = 4;

        var (x, y) = Placement switch
        {
            FlyoutPlacementMode.Top => (origin.X, origin.Y - ph - gap),
            FlyoutPlacementMode.Left => (origin.X - pw - gap, origin.Y),
            FlyoutPlacementMode.Right => (origin.X + anchor.Width + gap, origin.Y),
            _ => (origin.X, origin.Y + anchor.Height + gap)
        };

        if (_layer.Width > 0)
            x = Math.Clamp(x, 0, Math.Max(0, _layer.Width - pw));
        if (_layer.Height > 0)
            y = Math.Clamp(y, 0, Math.Max(0, _layer.Height - ph));

        AbsoluteLayout.SetLayoutBounds(_panel, new Rect(x, y, AbsoluteLayout.AutoSize, AbsoluteLayout.AutoSize));
    }
}
