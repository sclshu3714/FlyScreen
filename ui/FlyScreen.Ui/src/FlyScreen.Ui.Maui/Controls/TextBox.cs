using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>带 Icon / Placeholder 的输入框，壳层对标 WPF TextBox（32 高、圆角、聚焦 Accent）。</summary>
public class TextBox : ContentView
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(TextBox), string.Empty,
            BindingMode.TwoWay, propertyChanged: (b, _, n) => ((TextBox)b).SyncEntryText((string?)n));

    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(TextBox), string.Empty,
            propertyChanged: (b, _, n) => ((TextBox)b)._entry.Placeholder = (string?)n ?? string.Empty);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(TextBox),
            propertyChanged: (b, _, _) => ((TextBox)b).RebuildIcon());

    public static readonly BindableProperty IconPlacementProperty =
        BindableProperty.Create(nameof(IconPlacement), typeof(IconPlacement), typeof(TextBox),
            IconPlacement.Left, propertyChanged: (b, _, _) => ((TextBox)b).RebuildIcon());

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(TextBox),
            new CornerRadius(6), propertyChanged: (b, _, n) =>
                ((TextBox)b)._border.StrokeShape = new RoundRectangle { CornerRadius = (CornerRadius)n });

    private readonly Border _border = new()
    {
        StrokeThickness = 1,
        Padding = new Thickness(4, 0),
        HeightRequest = 32,
        MinimumHeightRequest = 32,
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) }
    };
    private readonly Grid _grid = new()
    {
        ColumnDefinitions =
        {
            new ColumnDefinition(GridLength.Auto),
            new ColumnDefinition(GridLength.Star),
            new ColumnDefinition(GridLength.Auto)
        }
    };
    private readonly ContentView _iconHost = new()
    {
        VerticalOptions = LayoutOptions.Center,
        IsVisible = false
    };
    protected readonly Entry _entry = FlyInput.Configure(new Entry());
    private bool _syncing;
    private bool _hovered;
    private bool _focused;

    public TextBox()
    {
        _grid.Add(_iconHost);
        _grid.Add(_entry, 1);
        _border.Content = _grid;
        Content = _border;
        // 壳内垂直居中：Entry 填满行高，文字由 VerticalTextAlignment + Windows Handler 居中
        _entry.HeightRequest = -1;
        _entry.MinimumHeightRequest = 0;

        _entry.TextChanged += (_, e) =>
        {
            if (_syncing) return;
            _syncing = true;
            Text = e.NewTextValue ?? string.Empty;
            _syncing = false;
            TextChanged?.Invoke(this, e);
        };
        _entry.Focused += (_, _) => ApplyChrome(focused: true);
        _entry.Unfocused += (_, _) => ApplyChrome(focused: false);

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => ApplyChrome(hovered: true);
        pointer.PointerExited += (_, _) => ApplyChrome(hovered: false);
        _border.GestureRecognizers.Add(pointer);

        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public IconPlacement IconPlacement
    {
        get => (IconPlacement)GetValue(IconPlacementProperty);
        set => SetValue(IconPlacementProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public event EventHandler<TextChangedEventArgs>? TextChanged;

    private void SyncEntryText(string? text)
    {
        if (_syncing) return;
        _syncing = true;
        _entry.Text = text ?? string.Empty;
        _syncing = false;
    }

    private void RebuildIcon()
    {
        var view = FlyVisuals.ToView(Icon, ThemeColors.Get("TextSecondary", Colors.Gray));
        _iconHost.Content = view;
        _iconHost.IsVisible = view is not null;
        if (view is null) return;

        _iconHost.Margin = IconPlacement == IconPlacement.Right
            ? new Thickness(6, 0, 4, 0)
            : new Thickness(4, 0, 6, 0);
        Grid.SetColumn(_iconHost, IconPlacement == IconPlacement.Right ? 2 : 0);
    }

    private void ApplyChrome(bool? hovered = null, bool? focused = null)
    {
        if (hovered is { } h) _hovered = h;
        if (focused is { } f) _focused = f;
        ApplyTheme();
    }

    protected virtual void ApplyTheme()
    {
        var accent = ThemeColors.Get("Accent", Colors.DodgerBlue);
        var stroke = ThemeColors.Get("ControlStroke", Colors.Gray);
        _border.Stroke = _focused || _hovered ? accent : stroke;
        _border.BackgroundColor = ThemeColors.Get("ControlFill", Colors.Transparent);
        _entry.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _entry.PlaceholderColor = ThemeColors.Get("TextDisabled", ThemeColors.Get("TextSecondary", Colors.Gray));
        Opacity = IsEnabled ? 1 : 0.45;
        RebuildIcon();
    }

    /// <summary>供 PasswordBox 等派生壳使用内部 Entry。</summary>
    protected Entry EntryControl => _entry;

    protected Border ShellBorder => _border;

    protected void AddTrailing(View view)
    {
        Grid.SetColumn(view, 2);
        if (!_grid.Children.Contains(view))
            _grid.Add(view, 2);
    }
}
