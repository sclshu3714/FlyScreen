using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia.Controls;

public sealed class AutoSuggestBoxQuerySubmittedEventArgs(string queryText) : EventArgs
{
    public string QueryText { get; } = queryText;
}

public sealed class AutoSuggestBoxSuggestionChosenEventArgs(object selectedItem) : EventArgs
{
    public object SelectedItem { get; } = selectedItem;
}

/// <summary>自动建议输入框，对标 WPF AutoSuggestBox。</summary>
public class AutoSuggestBox : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<AutoSuggestBox, string>(nameof(Text), string.Empty);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<AutoSuggestBox, string>(nameof(PlaceholderText), string.Empty);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<AutoSuggestBox, object?>(nameof(Icon));

    public static readonly StyledProperty<IconPlacement> IconPlacementProperty =
        AvaloniaProperty.Register<AutoSuggestBox, IconPlacement>(nameof(IconPlacement), IconPlacement.Right);

    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<AutoSuggestBox, IEnumerable?>(nameof(ItemsSource));

    private readonly TextBox _textBox;
    private readonly global::Avalonia.Controls.ListBox _suggestions;
    private readonly Popup _popup;
    private readonly Border _popupBorder;
    private bool _syncing;

    public AutoSuggestBox()
    {
        _textBox = new TextBox { IconPlacement = IconPlacement.Right };
        _suggestions = new global::Avalonia.Controls.ListBox
        {
            MaxHeight = 280,
            MinWidth = 160
        };
        _popupBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = _suggestions
        };
        _popup = new Popup
        {
            Placement = PlacementMode.Bottom,
            PlacementTarget = _textBox,
            IsLightDismissEnabled = true,
            Child = _popupBorder
        };

        var host = new Grid();
        host.Children.Add(_textBox);
        host.Children.Add(_popup);
        Content = host;

        _textBox.TextChanged += (_, _) =>
        {
            if (_syncing)
                return;
            _syncing = true;
            SetCurrentValue(TextProperty, _textBox.Text ?? string.Empty);
            _syncing = false;
            RefreshSuggestions();
        };
        _textBox.KeyDown += OnTextBoxKeyDown;
        _suggestions.SelectionChanged += OnSuggestionSelected;
        FlyTheme.Track(this, ApplyPopupTheme);
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public IconPlacement IconPlacement
    {
        get => GetValue(IconPlacementProperty);
        set => SetValue(IconPlacementProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public event EventHandler<AutoSuggestBoxQuerySubmittedEventArgs>? QuerySubmitted;
    public event EventHandler<AutoSuggestBoxSuggestionChosenEventArgs>? SuggestionChosen;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_textBox is null)
            return;

        if (change.Property == TextProperty && !_syncing)
        {
            _syncing = true;
            _textBox.Text = Text;
            _syncing = false;
            RefreshSuggestions();
        }
        else if (change.Property == PlaceholderTextProperty)
            _textBox.PlaceholderText = PlaceholderText;
        else if (change.Property == IconProperty)
            _textBox.Icon = Icon;
        else if (change.Property == IconPlacementProperty)
            _textBox.IconPlacement = IconPlacement;
        else if (change.Property == ItemsSourceProperty)
            RefreshSuggestions();
    }

    private void OnTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        QuerySubmitted?.Invoke(this, new AutoSuggestBoxQuerySubmittedEventArgs(Text));
        _popup.IsOpen = false;
    }

    private void OnSuggestionSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_suggestions.SelectedItem is not { } item)
            return;

        Text = DisplayText(item);
        SuggestionChosen?.Invoke(this, new AutoSuggestBoxSuggestionChosenEventArgs(item));
        _popup.IsOpen = false;
        _suggestions.SelectedItem = null;
    }

    private void RefreshSuggestions()
    {
        if (_suggestions is null || _popup is null)
            return;

        var items = ItemsSource?.Cast<object>()
            .Where(item => string.IsNullOrWhiteSpace(Text) ||
                           DisplayText(item).Contains(Text, StringComparison.OrdinalIgnoreCase))
            .ToList() ?? [];
        _suggestions.ItemsSource = items;
        _popup.IsOpen = !string.IsNullOrWhiteSpace(Text) && items.Count > 0;
    }

    private static string DisplayText(object item) =>
        item is global::Avalonia.Controls.ContentControl { Content: { } content }
            ? content.ToString() ?? string.Empty
            : item.ToString() ?? string.Empty;

    private void ApplyPopupTheme()
    {
        _popupBorder.Background = ResolveBrush("PopupBackgroundBrush", ResolveBrush("ControlFillBrush", Brushes.White));
        _popupBorder.BorderBrush = ResolveBrush("ControlStrokeBrush", Brushes.Gray);
    }

    private IBrush ResolveBrush(string key, IBrush fallback)
    {
        var app = Application.Current;
        return app?.TryGetResource(key, ActualThemeVariant, out var value) == true &&
               value is IBrush brush
            ? brush
            : fallback;
    }
}
