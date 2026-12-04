using System.Collections;
using System.Linq;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
namespace FlyScreen.Ui.Controls;

public sealed class AutoSuggestBoxQuerySubmittedEventArgs : RoutedEventArgs
{
    public AutoSuggestBoxQuerySubmittedEventArgs(RoutedEvent routedEvent, object source, string query)
        : base(routedEvent, source)
    {
        QueryText = query;
    }

    public string QueryText { get; }
}

public sealed class AutoSuggestBoxSuggestionChosenEventArgs : RoutedEventArgs
{
    public AutoSuggestBoxSuggestionChosenEventArgs(RoutedEvent routedEvent, object source, object selectedItem)
        : base(routedEvent, source)
    {
        SelectedItem = selectedItem;
    }

    public object SelectedItem { get; }
}

/// <summary>自动建议输入框，对标 WPF-UI AutoSuggestBox。</summary>
public class AutoSuggestBox : ItemsControl
{
    private TextBox? _textBox;
    private Popup? _suggestionsPopup;
    private System.Windows.Controls.ListBox? _suggestionsList;
    private ICollectionView? _suggestionsView;

    static AutoSuggestBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(AutoSuggestBox),
            new FrameworkPropertyMetadata(typeof(AutoSuggestBox)));
    }

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(AutoSuggestBox),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnTextChanged));

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(AutoSuggestBox),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(AutoSuggestBox),
            new PropertyMetadata(null));

    public static readonly DependencyProperty IconPlacementProperty =
        DependencyProperty.Register(nameof(IconPlacement), typeof(IconPlacement), typeof(AutoSuggestBox),
            new PropertyMetadata(IconPlacement.Right));

    public static readonly RoutedEvent QuerySubmittedEvent =
        EventManager.RegisterRoutedEvent(nameof(QuerySubmitted), RoutingStrategy.Bubble,
            typeof(EventHandler<AutoSuggestBoxQuerySubmittedEventArgs>), typeof(AutoSuggestBox));

    public static readonly RoutedEvent SuggestionChosenEvent =
        EventManager.RegisterRoutedEvent(nameof(SuggestionChosen), RoutingStrategy.Bubble,
            typeof(EventHandler<AutoSuggestBoxSuggestionChosenEventArgs>), typeof(AutoSuggestBox));

    public event EventHandler<AutoSuggestBoxQuerySubmittedEventArgs> QuerySubmitted
    {
        add => AddHandler(QuerySubmittedEvent, value);
        remove => RemoveHandler(QuerySubmittedEvent, value);
    }

    public event EventHandler<AutoSuggestBoxSuggestionChosenEventArgs> SuggestionChosen
    {
        add => AddHandler(SuggestionChosenEvent, value);
        remove => RemoveHandler(SuggestionChosenEvent, value);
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

    /// <summary>放大镜等图标位置；搜索框默认右侧。</summary>
    public IconPlacement IconPlacement
    {
        get => (IconPlacement)GetValue(IconPlacementProperty);
        set => SetValue(IconPlacementProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_textBox is not null)
        {
            _textBox.TextChanged -= OnTextBoxTextChanged;
            _textBox.PreviewKeyDown -= OnTextBoxPreviewKeyDown;
        }

        if (_suggestionsList is not null)
            _suggestionsList.SelectionChanged -= OnSuggestionsSelectionChanged;

        _textBox = GetTemplateChild("PART_TextBox") as TextBox;
        _suggestionsPopup = GetTemplateChild("PART_SuggestionsPopup") as Popup;
        _suggestionsList = GetTemplateChild("PART_SuggestionsList") as System.Windows.Controls.ListBox;

        if (_textBox is not null)
        {
            _textBox.TextChanged += OnTextBoxTextChanged;
            _textBox.PreviewKeyDown += OnTextBoxPreviewKeyDown;
        }

        if (_suggestionsList is not null)
            _suggestionsList.SelectionChanged += OnSuggestionsSelectionChanged;

        RefreshSuggestionsView();
        UpdateSuggestionsPopup();
    }

    protected override void OnItemsSourceChanged(IEnumerable oldValue, IEnumerable newValue)
    {
        base.OnItemsSourceChanged(oldValue, newValue);
        RefreshSuggestionsView();
        UpdateSuggestionsPopup();
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AutoSuggestBox box)
        {
            if (box._textBox is not null && box._textBox.Text != (string)e.NewValue)
                box._textBox.Text = (string)e.NewValue ?? string.Empty;
            box._suggestionsView?.Refresh();
            box.UpdateSuggestionsPopup();
        }
    }

    private void OnTextBoxTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_textBox is null)
            return;
        SetCurrentValue(TextProperty, _textBox.Text);
        _suggestionsView?.Refresh();
        UpdateSuggestionsPopup();
    }

    private void OnTextBoxPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
            return;
        e.Handled = true;
        RaiseEvent(new AutoSuggestBoxQuerySubmittedEventArgs(QuerySubmittedEvent, this, Text ?? string.Empty));
        if (_suggestionsPopup is not null)
            _suggestionsPopup.IsOpen = false;
    }

    private void OnSuggestionsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suggestionsList?.SelectedItem is null)
            return;
        var item = _suggestionsList.SelectedItem;
        var display = ComboBoxItemTextConverter.Instance.Convert(item, typeof(string), null, CultureInfo.CurrentCulture)
                      ?.ToString();
        if (!string.IsNullOrEmpty(display))
            Text = display;
        RaiseEvent(new AutoSuggestBoxSuggestionChosenEventArgs(SuggestionChosenEvent, this, item));
        if (_suggestionsPopup is not null)
            _suggestionsPopup.IsOpen = false;
        _suggestionsList.SelectedItem = null;
    }

    private void RefreshSuggestionsView()
    {
        _suggestionsView = ItemsSource is null ? null : CollectionViewSource.GetDefaultView(ItemsSource);
        if (_suggestionsView is not null)
            _suggestionsView.Filter = FilterSuggestion;
        if (_suggestionsList is not null)
            _suggestionsList.ItemsSource = _suggestionsView;
    }

    private bool FilterSuggestion(object item)
    {
        if (string.IsNullOrWhiteSpace(Text))
            return true;
        var display = ComboBoxItemTextConverter.Instance.Convert(item, typeof(string), null, CultureInfo.CurrentCulture)
                      ?.ToString() ?? string.Empty;
        return display.Contains(Text, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateSuggestionsPopup()
    {
        if (_suggestionsPopup is null || _suggestionsView is null)
            return;
        var hasItems = _suggestionsView.Cast<object>().Any();
        _suggestionsPopup.IsOpen = !string.IsNullOrWhiteSpace(Text) && hasItems;
    }
}