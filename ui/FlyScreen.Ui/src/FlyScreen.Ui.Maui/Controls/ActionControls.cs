using System.Collections;
using System.Collections.ObjectModel;
using System.Windows.Input;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>下拉按钮：内容区 + 右侧 ChevronDown，对标 WPF DropDownButton。</summary>
public class DropDownButton : Button
{
    public static readonly BindableProperty FlyoutProperty =
        BindableProperty.Create(nameof(Flyout), typeof(object), typeof(DropDownButton));

    public static readonly BindableProperty IsDropDownOpenProperty =
        BindableProperty.Create(nameof(IsDropDownOpen), typeof(bool), typeof(DropDownButton), false,
            BindingMode.TwoWay);

    private readonly SymbolIcon _chevron = new(Symbol.ChevronDown)
    {
        IconSize = 14,
        Margin = new Thickness(8, 0, 0, 0),
        VerticalOptions = LayoutOptions.Center,
        // 让点击穿透到 Button，否则只有左侧文字能触发 Clicked
        InputTransparent = true
    };

    public DropDownButton()
    {
        Clicked += (_, _) => IsDropDownOpen = !IsDropDownOpen;
    }

    public object? Flyout
    {
        get => GetValue(FlyoutProperty);
        set => SetValue(FlyoutProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    protected override void ApplyVisuals()
    {
        base.ApplyVisuals();
        if (Content is not HorizontalStackLayout row) return;
        var (_, foreground, _) = ControlTheme.Get(Appearance);
        _chevron.Foreground = foreground;
        if (row.Children.Contains(_chevron))
            row.Children.Remove(_chevron);
        row.Children.Add(_chevron);
    }
}

/// <summary>一体式分体按钮：单边框 + 竖分割线 + ChevronDown，对标 WPF SplitButton。</summary>
public class SplitButton : Border
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(SplitButton), string.Empty,
            propertyChanged: OnChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(SplitButton), null,
            propertyChanged: OnChanged);

    public static readonly BindableProperty AppearanceProperty =
        BindableProperty.Create(nameof(Appearance), typeof(ControlAppearance), typeof(SplitButton),
            ControlAppearance.Primary, propertyChanged: OnChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(SplitButton),
            new CornerRadius(6), propertyChanged: OnChanged);

    public static readonly BindableProperty ShowContentProperty =
        BindableProperty.Create(nameof(ShowContent), typeof(bool), typeof(SplitButton), true,
            propertyChanged: OnChanged);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(SplitButton));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(SplitButton));

    public static readonly BindableProperty FlyoutProperty =
        BindableProperty.Create(nameof(Flyout), typeof(object), typeof(SplitButton));

    public static readonly BindableProperty IsDropDownOpenProperty =
        BindableProperty.Create(nameof(IsDropDownOpen), typeof(bool), typeof(SplitButton), false,
            BindingMode.TwoWay);

    private readonly Button _primary = new()
    {
        Appearance = ControlAppearance.Transparent,
        StrokeThickness = 0,
        HorizontalOptions = LayoutOptions.Fill
    };
    private readonly Border _divider = new()
    {
        WidthRequest = 1,
        Margin = new Thickness(0, 6),
        StrokeThickness = 0,
        Opacity = 0.35
    };
    private readonly Border _drop = new()
    {
        WidthRequest = 36,
        StrokeThickness = 0,
        BackgroundColor = Colors.Transparent,
        Content = new SymbolIcon(Symbol.ChevronDown)
        {
            IconSize = 14,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        }
    };

    public SplitButton()
    {
        HeightRequest = 32;
        MinimumHeightRequest = 32;
        StrokeThickness = 1;
        Padding = 0;
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(6) };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        grid.Add(_primary, 0);
        grid.Add(_divider, 1);
        grid.Add(_drop, 2);
        Content = grid;

        _primary.Clicked += (_, e) =>
        {
            Clicked?.Invoke(this, e);
            if (Command?.CanExecute(CommandParameter) == true)
                Command.Execute(CommandParameter);
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => IsDropDownOpen = !IsDropDownOpen;
        _drop.GestureRecognizers.Add(tap);

        var dropPointer = new PointerGestureRecognizer();
        dropPointer.PointerEntered += (_, _) => _drop.BackgroundColor = DropHoverBrush(pressed: false);
        dropPointer.PointerExited += (_, _) => _drop.BackgroundColor = Colors.Transparent;
        dropPointer.PointerPressed += (_, _) => _drop.BackgroundColor = DropHoverBrush(pressed: true);
        dropPointer.PointerReleased += (_, _) => _drop.BackgroundColor = DropHoverBrush(pressed: false);
        _drop.GestureRecognizers.Add(dropPointer);

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsEnabled))
                Apply();
        };
        ThemeService.Changed += (_, _) => Apply();
        Apply();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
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

    public object? Flyout
    {
        get => GetValue(FlyoutProperty);
        set => SetValue(FlyoutProperty, value);
    }

    public bool IsDropDownOpen
    {
        get => (bool)GetValue(IsDropDownOpenProperty);
        set => SetValue(IsDropDownOpenProperty, value);
    }

    public event EventHandler? Clicked;

    private static void OnChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((SplitButton)bindable).Apply();

    private void Apply()
    {
        var (background, foreground, stroke) = ControlTheme.Get(Appearance);
        BackgroundColor = background;
        // Primary 等实心外观描边与填充同色；Secondary 用 ControlStroke
        Stroke = Appearance == ControlAppearance.Transparent
            ? Colors.Transparent
            : Appearance == ControlAppearance.Secondary
                ? stroke
                : background;
        StrokeThickness = Appearance == ControlAppearance.Transparent ? 0 : 1;
        StrokeShape = new RoundRectangle { CornerRadius = CornerRadius };

        _primary.Text = Text;
        _primary.Icon = Icon;
        _primary.ShowContent = ShowContent;
        // 主区透明底，但前景必须跟外壳 Appearance（如 TextOnAccent），不能走 Transparent→TextPrimary
        _primary.Appearance = ControlAppearance.Transparent;
        _primary.SetContentForegroundOverride(foreground);
        _primary.BackgroundColor = Colors.Transparent;
        _primary.StrokeThickness = 0;
        _primary.Padding = new Thickness(12, 0);

        _divider.BackgroundColor = foreground;
        _divider.Opacity = 0.35;
        if (_drop.Content is SymbolIcon chevron)
            chevron.Foreground = foreground;

        Opacity = IsEnabled ? 1 : 0.45;
    }

    private Color DropHoverBrush(bool pressed)
    {
        // 实心 Accent 外观用半透明白；浅底用主题 Hover/Pressed
        var solid = Appearance is not ControlAppearance.Transparent
            and not ControlAppearance.Secondary
            and not ControlAppearance.Light;
        if (solid)
            return Color.FromArgb(pressed ? "#22000000" : "#33FFFFFF");
        return ThemeColors.Get(pressed ? "ControlFillPressed" : "ControlFillHover", Colors.Transparent);
    }
}

public sealed class AutoSuggestBoxQuerySubmittedEventArgs : EventArgs
{
    public AutoSuggestBoxQuerySubmittedEventArgs(string queryText) => QueryText = queryText;
    public string QueryText { get; }
}

public sealed class AutoSuggestBoxSuggestionChosenEventArgs : EventArgs
{
    public AutoSuggestBoxSuggestionChosenEventArgs(object selectedItem) => SelectedItem = selectedItem;
    public object SelectedItem { get; }
}

/// <summary>输入时过滤 ItemsSource，并在下方显示建议。</summary>
public class AutoSuggestBox : Grid
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(AutoSuggestBox), string.Empty,
            BindingMode.TwoWay, propertyChanged: OnTextChanged);

    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(AutoSuggestBox), string.Empty,
            propertyChanged: (b, _, n) => ((AutoSuggestBox)b)._entry.PlaceholderText = (string?)n ?? string.Empty);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(AutoSuggestBox),
            propertyChanged: (b, _, n) => ((AutoSuggestBox)b)._entry.Icon = n);

    public static readonly BindableProperty IconPlacementProperty =
        BindableProperty.Create(nameof(IconPlacement), typeof(IconPlacement), typeof(AutoSuggestBox),
            IconPlacement.Right, propertyChanged: (b, _, n) =>
                ((AutoSuggestBox)b)._entry.IconPlacement = (IconPlacement)n);

    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(AutoSuggestBox), null,
            propertyChanged: (b, _, _) => ((AutoSuggestBox)b).RefreshSuggestions());

    private readonly TextBox _entry = new() { IconPlacement = IconPlacement.Right };
    private readonly CollectionView _suggestions = new();
    private readonly ObservableCollection<object> _filtered = new();
    private bool _syncing;

    public AutoSuggestBox()
    {
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Children.Add(_entry);
        Grid.SetRow(_suggestions, 1);
        Children.Add(_suggestions);
        _suggestions.ItemsSource = _filtered;
        _suggestions.SelectionMode = SelectionMode.Single;
        _suggestions.IsVisible = false;
        _suggestions.ItemTemplate = new DataTemplate(() =>
        {
            var label = new Microsoft.Maui.Controls.Label
            {
                Padding = new Thickness(10, 8),
                LineBreakMode = LineBreakMode.TailTruncation
            };
            label.SetBinding(Microsoft.Maui.Controls.Label.TextProperty, ".");
            return label;
        });

        _entry.TextChanged += (_, e) =>
        {
            if (_syncing) return;
            _syncing = true;
            Text = e.NewTextValue ?? string.Empty;
            _syncing = false;
            RefreshSuggestions();
            QuerySubmitted?.Invoke(this, new AutoSuggestBoxQuerySubmittedEventArgs(Text));
        };
        _suggestions.SelectionChanged += (_, _) =>
        {
            if (_suggestions.SelectedItem is null) return;
            SuggestionChosen?.Invoke(this, new AutoSuggestBoxSuggestionChosenEventArgs(_suggestions.SelectedItem));
            _syncing = true;
            Text = _suggestions.SelectedItem.ToString() ?? string.Empty;
            _entry.Text = Text;
            _syncing = false;
            _suggestions.IsVisible = false;
            _suggestions.SelectedItem = null;
        };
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

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public event EventHandler<AutoSuggestBoxQuerySubmittedEventArgs>? QuerySubmitted;
    public event EventHandler<AutoSuggestBoxSuggestionChosenEventArgs>? SuggestionChosen;

    private static void OnTextChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (AutoSuggestBox)bindable;
        if (box._syncing) return;
        box._syncing = true;
        box._entry.Text = (string?)newValue ?? string.Empty;
        box._syncing = false;
        box.RefreshSuggestions();
    }

    private void RefreshSuggestions()
    {
        _filtered.Clear();
        if (ItemsSource is null || string.IsNullOrWhiteSpace(Text))
        {
            _suggestions.IsVisible = false;
            return;
        }

        foreach (var item in ItemsSource)
        {
            var text = item?.ToString() ?? string.Empty;
            if (text.Contains(Text, StringComparison.OrdinalIgnoreCase))
                _filtered.Add(item!);
        }

        _suggestions.IsVisible = _filtered.Count > 0;
    }

    private void ApplyTheme()
    {
        _suggestions.BackgroundColor = ThemeColors.Get("PopupBackground", ThemeColors.Get("CardBackground", Colors.White));
        _suggestions.MaximumHeightRequest = 280;
    }
}
