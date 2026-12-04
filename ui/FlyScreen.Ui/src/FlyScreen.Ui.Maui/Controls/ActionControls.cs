using System.Collections;
using System.Collections.ObjectModel;
using System.Windows.Input;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Maui.Controls;

public class DropDownButton : Button
{
    public static readonly BindableProperty FlyoutProperty =
        BindableProperty.Create(nameof(Flyout), typeof(object), typeof(DropDownButton));

    public static readonly BindableProperty IsDropDownOpenProperty =
        BindableProperty.Create(nameof(IsDropDownOpen), typeof(bool), typeof(DropDownButton), false,
            BindingMode.TwoWay);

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
}

/// <summary>主操作和独立下拉操作组成的分体按钮。</summary>
public class SplitButton : Grid
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(SplitButton), string.Empty,
            propertyChanged: OnButtonPropertyChanged);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(SplitButton), null,
            propertyChanged: OnButtonPropertyChanged);

    public static readonly BindableProperty AppearanceProperty =
        BindableProperty.Create(nameof(Appearance), typeof(ControlAppearance), typeof(SplitButton),
            ControlAppearance.Primary, propertyChanged: OnButtonPropertyChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(CornerRadius), typeof(SplitButton),
            new CornerRadius(6), propertyChanged: OnButtonPropertyChanged);

    public static readonly BindableProperty ShowContentProperty =
        BindableProperty.Create(nameof(ShowContent), typeof(bool), typeof(SplitButton), true,
            propertyChanged: OnButtonPropertyChanged);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(SplitButton),
            propertyChanged: OnButtonPropertyChanged);

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(SplitButton),
            propertyChanged: OnButtonPropertyChanged);

    public static readonly BindableProperty FlyoutProperty =
        BindableProperty.Create(nameof(Flyout), typeof(object), typeof(SplitButton));

    public static readonly BindableProperty IsDropDownOpenProperty =
        BindableProperty.Create(nameof(IsDropDownOpen), typeof(bool), typeof(SplitButton), false,
            BindingMode.TwoWay);

    private readonly Button _primary = new();
    private readonly Microsoft.Maui.Controls.Button _dropDown = new() { Text = "⌄", WidthRequest = 36, Padding = 0 };

    public SplitButton()
    {
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Children.Add(_primary);
        Grid.SetColumn(_dropDown, 1);
        Children.Add(_dropDown);
        _primary.Clicked += (_, e) => Clicked?.Invoke(this, e);
        _dropDown.Clicked += (_, _) => IsDropDownOpen = !IsDropDownOpen;
        ThemeService.Changed += (_, _) => ApplyProperties();
        ApplyProperties();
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

    private static void OnButtonPropertyChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((SplitButton)bindable).ApplyProperties();

    private void ApplyProperties()
    {
        _primary.Text = Text;
        _primary.Icon = Icon;
        _primary.Appearance = Appearance;
        _primary.CornerRadius = new CornerRadius(CornerRadius.TopLeft, 0, 0, CornerRadius.BottomLeft);
        _primary.ShowContent = ShowContent;
        _primary.Command = Command;
        _primary.CommandParameter = CommandParameter;

        var (background, foreground, stroke) = ControlTheme.Get(Appearance);
        _dropDown.BackgroundColor = background;
        _dropDown.TextColor = foreground;
        _dropDown.BorderColor = stroke;
        _dropDown.BorderWidth = Appearance == ControlAppearance.Transparent ? 0 : 1;
        _dropDown.CornerRadius = (int)Math.Round(CornerRadius.TopRight);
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
        BindableProperty.Create(nameof(Icon), typeof(object), typeof(AutoSuggestBox));

    public static readonly BindableProperty IconPlacementProperty =
        BindableProperty.Create(nameof(IconPlacement), typeof(IconPlacement), typeof(AutoSuggestBox),
            IconPlacement.Right);

    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(AutoSuggestBox), null,
            propertyChanged: (b, _, _) => ((AutoSuggestBox)b).RefreshSuggestions());

    private readonly TextBox _entry = new();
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

        _entry.TextChanged += (_, e) =>
        {
            if (_syncing) return;
            Text = e.NewTextValue ?? string.Empty;
        };
        _entry.Completed += (_, _) =>
        {
            QuerySubmitted?.Invoke(this, new AutoSuggestBoxQuerySubmittedEventArgs(Text));
            _suggestions.IsVisible = false;
        };
        _suggestions.SelectionChanged += (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is not { } item) return;
            Text = item.ToString() ?? string.Empty;
            SuggestionChosen?.Invoke(this, new AutoSuggestBoxSuggestionChosenEventArgs(item));
            _suggestions.SelectedItem = null;
            _suggestions.IsVisible = false;
        };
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
        box._syncing = true;
        box._entry.Text = (string?)newValue ?? string.Empty;
        box._syncing = false;
        box.RefreshSuggestions();
    }

    private void RefreshSuggestions()
    {
        _filtered.Clear();
        if (ItemsSource is not null)
        {
            foreach (var item in ItemsSource)
            {
                if (item is not null &&
                    (string.IsNullOrWhiteSpace(Text) ||
                     (item.ToString()?.Contains(Text, StringComparison.OrdinalIgnoreCase) ?? false)))
                    _filtered.Add(item);
            }
        }

        _suggestions.IsVisible = !string.IsNullOrWhiteSpace(Text) && _filtered.Count > 0;
    }
}
