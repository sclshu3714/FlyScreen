using System.Collections;
using System.Windows.Input;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public enum IconPlacement
{
    Left,
    Right
}

internal static class ControlTheme
{
    public static (Color Background, Color Foreground, Color Stroke) Get(ControlAppearance appearance) =>
        appearance switch
        {
            ControlAppearance.Secondary => (
                ThemeColors.Get("ControlFill", Colors.White),
                ThemeColors.Get("TextPrimary", Colors.Black),
                ThemeColors.Get("ControlStroke", Colors.Gray)),
            ControlAppearance.Info => Solid("Info", Colors.DodgerBlue),
            ControlAppearance.Success => Solid("Success", Colors.Green),
            ControlAppearance.Caution => Solid("Caution", Colors.Orange),
            ControlAppearance.Danger => Solid("Danger", Colors.Red),
            ControlAppearance.Light => (Colors.White, Colors.Black, Colors.White),
            ControlAppearance.Dark => (Colors.Black, Colors.White, Colors.Black),
            ControlAppearance.Transparent => (
                Colors.Transparent,
                ThemeColors.Get("TextPrimary", Colors.Black),
                Colors.Transparent),
            ControlAppearance.SoftPrimary => (
                ThemeColors.Get("AccentLight", Color.FromArgb("#DBEAFE")),
                ThemeColors.Get("Accent", Color.FromArgb("#2563EB")),
                ThemeColors.Get("Accent", Color.FromArgb("#2563EB"))),
            ControlAppearance.SoftCaution => (
                ThemeColors.Get("CautionBackground", Color.FromArgb("#FEF3C7")),
                ThemeColors.Get("Caution", Color.FromArgb("#D97706")),
                ThemeColors.Get("Caution", Color.FromArgb("#D97706"))),
            _ => Solid("Accent", Colors.DodgerBlue)
        };

    private static (Color, Color, Color) Solid(string key, Color fallback)
    {
        var color = ThemeColors.Get(key, fallback);
        return (color, ThemeColors.Get("TextOnAccent", Colors.White), color);
    }
}

/// <summary>
/// 主题按钮：API 与 WPF Button 的 Appearance/Icon/CornerRadius/ShowContent 对齐。
/// Icon 支持 <see cref="SymbolIcon"/>、<see cref="Symbol"/>、<see cref="ImageSource"/>。
/// </summary>
public class Button : Border
{
    public static readonly BindableProperty AppearanceProperty =
        BindableProperty.Create(nameof(Appearance), typeof(ControlAppearance), typeof(Button),
            ControlAppearance.Primary, propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(Button), null,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(Button),
            new CornerRadius(8), propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty ShowContentProperty =
        BindableProperty.Create(nameof(ShowContent), typeof(bool), typeof(Button), true,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BracketProperty =
        BindableProperty.Create(nameof(Bracket), typeof(ButtonBracketKind), typeof(Button),
            ButtonBracketKind.None, propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BracketRadiusProperty =
        BindableProperty.Create(nameof(BracketRadius), typeof(double), typeof(Button), 8d,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BracketFlareProperty =
        BindableProperty.Create(nameof(BracketFlare), typeof(double), typeof(Button), 12d,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BracketStrokeThicknessProperty =
        BindableProperty.Create(nameof(BracketStrokeThickness), typeof(double), typeof(Button), 1.5d,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(Button), string.Empty,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(Button));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(Button));

    private readonly Grid _host = new();
    private readonly Microsoft.Maui.Controls.Shapes.Path _bracketPath = new()
    {
        Aspect = Stretch.None,
        InputTransparent = true,
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill
    };
    private readonly HorizontalStackLayout _content = new()
    {
        Spacing = 8,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center
    };
    private readonly ContentView _iconHost = new()
    {
        VerticalOptions = LayoutOptions.Center,
        HorizontalOptions = LayoutOptions.Center
    };
    private readonly Microsoft.Maui.Controls.Label _label = new()
    {
        VerticalTextAlignment = TextAlignment.Center,
        HorizontalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.NoWrap
    };
    private bool _hovered;
    private bool _pressed;
    private Color? _contentForegroundOverride;

    public Button()
    {
        MinimumHeightRequest = 32;
        Padding = new Thickness(12, 6);
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(6) };
        _host.Children.Add(_content);
        _host.Children.Add(_bracketPath);
        Content = _host;
        _content.Children.Add(_iconHost);
        _content.Children.Add(_label);
        SizeChanged += (_, _) => UpdateBracketPath();

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => RaiseClicked();
        GestureRecognizers.Add(tap);

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => { _hovered = true; ApplyVisuals(); };
        pointer.PointerExited += (_, _) => { _hovered = false; _pressed = false; ApplyVisuals(); };
        pointer.PointerPressed += (_, _) => { _pressed = true; ApplyVisuals(); };
        pointer.PointerReleased += (_, _) => { _pressed = false; ApplyVisuals(); };
        GestureRecognizers.Add(pointer);

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsEnabled))
                ApplyVisuals();
        };
        ThemeService.Changed += OnThemeChanged;
        ApplyVisuals();
    }

    /// <summary>供溢出菜单等场景左对齐内容。</summary>
    public void SetContentAlignment(LayoutOptions horizontal, TextAlignment textAlign)
    {
        _content.HorizontalOptions = horizontal;
        _label.HorizontalTextAlignment = textAlign;
    }

    /// <summary>
    /// 覆盖内容前景色（如 SplitButton 主区 Appearance=Transparent 但仍需 TextOnAccent）。
    /// 传 null 恢复按 Appearance 取色。
    /// </summary>
    public void SetContentForegroundOverride(Color? color)
    {
        _contentForegroundOverride = color;
        ApplyVisuals();
    }

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public bool ShowContent
    {
        get => (bool)GetValue(ShowContentProperty);
        set => SetValue(ShowContentProperty, value);
    }

    public ButtonBracketKind Bracket
    {
        get => (ButtonBracketKind)GetValue(BracketProperty);
        set => SetValue(BracketProperty, value);
    }

    public double BracketRadius
    {
        get => (double)GetValue(BracketRadiusProperty);
        set => SetValue(BracketRadiusProperty, value);
    }

    public double BracketFlare
    {
        get => (double)GetValue(BracketFlareProperty);
        set => SetValue(BracketFlareProperty, value);
    }

    public double BracketStrokeThickness
    {
        get => (double)GetValue(BracketStrokeThicknessProperty);
        set => SetValue(BracketStrokeThicknessProperty, value);
    }

    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public event EventHandler? Clicked;

    private static void OnVisualPropertyChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((Button)bindable).ApplyVisuals();

    private void OnThemeChanged(object? sender, FlyScreen.Ui.Appearance.ApplicationTheme theme) => ApplyVisuals();

    private void RaiseClicked()
    {
        if (!IsEnabled) return;
        Clicked?.Invoke(this, EventArgs.Empty);
        if (Command?.CanExecute(CommandParameter) == true)
            Command.Execute(CommandParameter);
    }

    private void UpdateBracketPath()
    {
        if (Bracket == ButtonBracketKind.None || Width <= 0 || Height <= 0)
        {
            _bracketPath.Data = null;
            Clip = null;
            return;
        }

        var converter = new PathGeometryConverter();
        var stroke = ButtonBracketGeometry.Build(Bracket, Width, Height, BracketRadius, BracketFlare);
        var fill = ButtonBracketGeometry.BuildFill(Bracket, Width, Height, BracketRadius, BracketFlare);
        _bracketPath.Data = string.IsNullOrEmpty(stroke)
            ? null
            : (Geometry?)converter.ConvertFromInvariantString(stroke);
        // 裁剪到图形内（多数平台触控也会跟随 Clip）
        Clip = string.IsNullOrEmpty(fill)
            ? null
            : (Geometry?)converter.ConvertFromInvariantString(fill);
    }

    protected virtual void ApplyVisuals()
    {
        var (background, foreground, stroke) = ControlTheme.Get(Appearance);
        if (_contentForegroundOverride is { } forced)
            foreground = forced;

        if (Appearance is ControlAppearance.Transparent or ControlAppearance.Secondary)
        {
            if (_pressed)
                background = ThemeColors.Get("ControlFillPressed", Color.FromArgb("#18000000"));
            else if (_hovered)
                background = ThemeColors.Get("ControlFillHover", Color.FromArgb("#0A000000"));
            else if (Appearance == ControlAppearance.Transparent)
                background = Colors.Transparent;
        }

        BackgroundColor = background;
        var useBracket = Bracket != ButtonBracketKind.None;
        if (useBracket && Appearance == ControlAppearance.Transparent)
            stroke = ThemeColors.Get("ControlStroke", Colors.Gray);
        Stroke = stroke;
        StrokeThickness = useBracket || Appearance == ControlAppearance.Transparent ? 0 : 1;
        StrokeShape = new RoundRectangle { CornerRadius = CornerRadius };
        _bracketPath.Stroke = stroke;
        _bracketPath.StrokeThickness = BracketStrokeThickness;
        _bracketPath.IsVisible = useBracket;
        UpdateBracketPath();
        _label.Text = ShowContent ? Text : string.Empty;
        _label.TextColor = foreground;
        _label.IsVisible = ShowContent && !string.IsNullOrEmpty(Text);
        _iconHost.Content = BuildIcon(Icon, foreground);
        _iconHost.IsVisible = _iconHost.Content is not null;
        Opacity = IsEnabled ? 1 : 0.45;
    }

    private static View? BuildIcon(object? icon, Color foreground) => icon switch
    {
        null => null,
        View view => TintIconView(view, foreground),
        Symbol symbol => new SymbolIcon(symbol) { IconSize = 16, Foreground = foreground },
        ImageSource image => new Microsoft.Maui.Controls.Image
        {
            Source = image is FontImageSource font
                ? CloneFont(font, foreground)
                : image,
            WidthRequest = 16,
            HeightRequest = 16,
            VerticalOptions = LayoutOptions.Center
        },
        _ => FlyVisuals.ToView(icon, foreground)
    };

    private static View TintIconView(View view, Color foreground)
    {
        if (view is SymbolIcon symbol)
            symbol.Foreground = foreground;
        else if (view is FontIcon font)
            font.TextColor = foreground;
        return view;
    }

    private static FontImageSource CloneFont(FontImageSource source, Color foreground) => new()
    {
        Glyph = source.Glyph,
        FontFamily = source.FontFamily,
        Size = source.Size > 0 ? source.Size : 16,
        Color = source.Color ?? foreground
    };
}

/// <summary>主题文本，对齐 WPF TextBlock.FontTypography。</summary>
public class TextBlock : Microsoft.Maui.Controls.Label
{
    public static readonly BindableProperty FontTypographyProperty =
        BindableProperty.Create(nameof(FontTypography), typeof(FontTypography), typeof(TextBlock),
            FontTypography.Body, propertyChanged: OnTypographyChanged);

    public TextBlock()
    {
        ThemeService.Changed += (_, _) => ApplyTypography();
        ApplyTypography();
    }

    public FontTypography FontTypography
    {
        get => (FontTypography)GetValue(FontTypographyProperty);
        set => SetValue(FontTypographyProperty, value);
    }

    private static void OnTypographyChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((TextBlock)bindable).ApplyTypography();

    private void ApplyTypography()
    {
        // MAUI 不支持 CSS 式字体回退列表
        FontFamily = null;
        (FontSize, FontAttributes, TextColor) = FontTypography switch
        {
            FontTypography.Caption => (12, FontAttributes.None, ThemeColors.Get("TextSecondary")),
            FontTypography.BodyStrong => (14, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.Subtitle => (20, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.Title => (28, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.TitleLarge => (40, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            FontTypography.Display => (68, FontAttributes.Bold, ThemeColors.Get("TextPrimary")),
            _ => (14, FontAttributes.None, ThemeColors.Get("TextPrimary"))
        };
    }
}

/// <summary>供 MAUI 调用方使用的 TextBlock 同义控件。</summary>
public class Label : TextBlock
{
}

public class HyperlinkButton : Button
{
    public static readonly BindableProperty NavigateUriProperty =
        BindableProperty.Create(nameof(NavigateUri), typeof(Uri), typeof(HyperlinkButton));

    public HyperlinkButton()
    {
        Appearance = ControlAppearance.Transparent;
        Clicked += async (_, _) =>
        {
            if (NavigateUri is not null)
                await Launcher.Default.OpenAsync(NavigateUri);
        };
    }

    public Uri? NavigateUri
    {
        get => (Uri?)GetValue(NavigateUriProperty);
        set => SetValue(NavigateUriProperty, value);
    }
}

public class Anchor : HyperlinkButton
{
}

public class CheckBox : Microsoft.Maui.Controls.CheckBox
{
    public CheckBox()
    {
        ThemeService.Changed += (_, _) => Color = ThemeColors.Get("Accent");
        Color = ThemeColors.Get("Accent");
    }
}

/// <summary>
/// 下拉框：支持 <see cref="ComboBoxItem.Icon"/>（列表与选中态共用），对标 WPF ComboBox。
/// MAUI 原生 Picker 无法画图标，故自绘触发条 + Flyout 列表。
/// </summary>
public class ComboBox : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(ComboBox), null,
            propertyChanged: (b, _, _) => ((ComboBox)b).OnItemsChanged());

    public static readonly BindableProperty SelectedIndexProperty =
        BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(ComboBox), -1,
            BindingMode.TwoWay, propertyChanged: (b, o, n) => ((ComboBox)b).OnSelectedIndexChanged((int)o, (int)n));

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(ComboBox), null,
            BindingMode.TwoWay, propertyChanged: (b, _, n) => ((ComboBox)b).OnSelectedItemChanged(n));

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(ComboBox),
            new CornerRadius(6), propertyChanged: (b, _, n) =>
                ((ComboBox)b).StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                {
                    CornerRadius = (CornerRadius)n
                });

    public static readonly BindableProperty IsDropDownOpenProperty =
        BindableProperty.Create(nameof(IsDropDownOpen), typeof(bool), typeof(ComboBox), false,
            BindingMode.TwoWay, propertyChanged: (b, _, n) => ((ComboBox)b).OnDropDownOpenChanged((bool)n));

    private readonly ContentView _iconHost = new()
    {
        WidthRequest = 16,
        HeightRequest = 16,
        VerticalOptions = LayoutOptions.Center,
        Margin = new Thickness(0, 0, 8, 0),
        IsVisible = false
    };
    private readonly Label _label = new()
    {
        VerticalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.NoWrap,
        HorizontalOptions = LayoutOptions.Fill
    };
    private readonly SymbolIcon _chevron = new(Symbol.ChevronDown)
    {
        IconSize = 12,
        Margin = new Thickness(8, 0, 0, 0),
        VerticalOptions = LayoutOptions.Center,
        InputTransparent = true
    };
    private readonly VerticalStackLayout _menu = new()
    {
        Spacing = 2,
        HorizontalOptions = LayoutOptions.Start
    };
    private readonly Flyout _flyout = new()
    {
        Placement = FlyoutPlacementMode.Bottom,
        Padding = new Thickness(4)
    };
    private readonly List<object?> _items = new();
    private bool _syncing;

    public ComboBox()
    {
        HeightRequest = 32;
        MinimumHeightRequest = 32;
        Padding = new Thickness(12, 6);
        StrokeThickness = 1;
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(6) };

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 0
        };
        row.Add(_iconHost, 0);
        row.Add(_label, 1);
        row.Add(_chevron, 2);
        Content = row;

        _flyout.PlacementTarget = this;
        _flyout.Content = _menu;
        _flyout.Closed += (_, _) =>
        {
            if (IsDropDownOpen)
                IsDropDownOpen = false;
        };

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => IsDropDownOpen = !IsDropDownOpen;
        GestureRecognizers.Add(tap);

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => ApplyChrome(hovered: true);
        pointer.PointerExited += (_, _) => ApplyChrome(hovered: false);
        GestureRecognizers.Add(pointer);

        ThemeService.Changed += (_, _) =>
        {
            ApplyTheme();
            RefreshSelectionVisual();
            RebuildMenu();
        };
        ApplyTheme();
        RefreshSelectionVisual();
    }

    public event EventHandler? SelectedIndexChanged;

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    private void OnItemsChanged()
    {
        _items.Clear();
        if (ItemsSource is not null)
        {
            foreach (var item in ItemsSource)
                _items.Add(item);
        }

        RebuildMenu();

        if (SelectedItem is not null)
        {
            var idx = IndexOfItem(SelectedItem);
            if (idx >= 0)
                SelectedIndex = idx;
            else if (_items.Count > 0 && SelectedIndex < 0)
                SelectedIndex = 0;
        }
        else if (SelectedIndex >= 0 && SelectedIndex < _items.Count)
            SelectedItem = _items[SelectedIndex];
        else if (SelectedIndex >= _items.Count)
            SelectedIndex = _items.Count > 0 ? 0 : -1;

        RefreshSelectionVisual();
    }

    private void OnSelectedIndexChanged(int oldIndex, int newIndex)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            SelectedItem = newIndex >= 0 && newIndex < _items.Count ? _items[newIndex] : null;
            RefreshSelectionVisual();
            RebuildMenu();
            if (oldIndex != newIndex)
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnSelectedItemChanged(object? item)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            var idx = IndexOfItem(item);
            if (SelectedIndex != idx)
                SelectedIndex = idx;
            RefreshSelectionVisual();
            RebuildMenu();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnDropDownOpenChanged(bool open)
    {
        if (open)
        {
            _menu.WidthRequest = Math.Max(Width > 0 ? Width : WidthRequest, 120);
            RebuildMenu();
        }

        _flyout.IsOpen = open;
        _chevron.Rotation = open ? 180 : 0;
        ApplyChrome(hovered: open);
    }

    private int IndexOfItem(object? item)
    {
        if (item is null) return -1;
        for (var i = 0; i < _items.Count; i++)
        {
            if (Equals(_items[i], item))
                return i;
        }
        return -1;
    }

    private void RebuildMenu()
    {
        _menu.Children.Clear();
        var foreground = ThemeColors.Get("TextPrimary", Colors.Black);
        for (var i = 0; i < _items.Count; i++)
        {
            var index = i;
            var entry = _items[i];
            var selected = index == SelectedIndex;
            var row = CreateEntryRow(entry, foreground, selected);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                SelectedIndex = index;
                IsDropDownOpen = false;
            };
            row.GestureRecognizers.Add(tap);

            var pointer = new PointerGestureRecognizer();
            pointer.PointerEntered += (_, _) =>
            {
                if (index != SelectedIndex)
                    row.BackgroundColor = ThemeColors.Get("ControlFillHover", Colors.Transparent);
            };
            pointer.PointerExited += (_, _) =>
            {
                row.BackgroundColor = index == SelectedIndex
                    ? ThemeColors.Get("SubtleFillSecondary", Color.FromArgb("#0A0078D4"))
                    : Colors.Transparent;
            };
            row.GestureRecognizers.Add(pointer);
            _menu.Children.Add(row);
        }
    }

    private void RefreshSelectionVisual()
    {
        var foreground = ThemeColors.Get("TextPrimary", Colors.Black);
        var item = SelectedIndex >= 0 && SelectedIndex < _items.Count ? _items[SelectedIndex] : null;
        var (text, icon) = ResolveEntry(item);
        _label.Text = text;
        _label.TextColor = foreground;
        var iconView = FlyVisuals.ToView(icon, foreground);
        if (iconView is SymbolIcon symbol)
            symbol.IconSize = 16;
        _iconHost.Content = iconView;
        _iconHost.IsVisible = icon is not null;
        _chevron.Foreground = ThemeColors.Get("TextSecondary", Colors.Gray);
    }

    private Border CreateEntryRow(object? entry, Color foreground, bool selected)
    {
        var (text, icon) = ResolveEntry(entry);
        var iconHost = new ContentView
        {
            WidthRequest = 16,
            HeightRequest = 16,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 0, 8, 0),
            IsVisible = icon is not null
        };
        var iconView = FlyVisuals.ToView(icon, foreground);
        if (iconView is SymbolIcon symbol)
            symbol.IconSize = 16;
        iconHost.Content = iconView;

        var label = new Label
        {
            Text = text,
            TextColor = foreground,
            FontSize = 14,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.NoWrap
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            }
        };
        grid.Add(iconHost, 0);
        grid.Add(label, 1);

        return new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(10, 8),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 },
            BackgroundColor = selected
                ? ThemeColors.Get("SubtleFillSecondary", Color.FromArgb("#0A0078D4"))
                : Colors.Transparent,
            Content = grid
        };
    }

    private static (string Text, object? Icon) ResolveEntry(object? entry) => entry switch
    {
        ComboBoxItem item => (item.Content?.ToString() ?? string.Empty, item.Icon),
        null => (string.Empty, null),
        _ => (entry.ToString() ?? string.Empty, TryGetIconProperty(entry))
    };

    private static object? TryGetIconProperty(object entry)
    {
        var prop = entry.GetType().GetProperty("Icon");
        return prop?.GetValue(entry);
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("ControlFill", Colors.White);
        Stroke = ThemeColors.Get("ControlStroke", Colors.LightGray);
    }

    private void ApplyChrome(bool hovered)
    {
        if (IsDropDownOpen || hovered)
            Stroke = ThemeColors.Get("Accent", Colors.DodgerBlue);
        else
            Stroke = ThemeColors.Get("ControlStroke", Colors.LightGray);
    }
}

public class ComboBoxItem : BindableObject
{
    public static readonly BindableProperty ContentProperty =
        BindableProperty.Create(nameof(Content), typeof(object), typeof(ComboBoxItem));

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(ComboBoxItem));

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public override string ToString() => Content?.ToString() ?? string.Empty;
}
