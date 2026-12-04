using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Maui.Controls;

public enum ToolBarDisplayMode
{
    IconAndText,
    IconOnly,
    Auto
}

public enum ToolBarItemDock
{
    Left,
    Right
}

/// <summary>工具条项：图标、文字、命令和左右停靠 API 与 WPF 对齐。</summary>
public class ToolBarItem : Button
{
    public static readonly BindableProperty HeaderProperty =
        BindableProperty.Create(nameof(Header), typeof(object), typeof(ToolBarItem), null,
            propertyChanged: (b, _, n) => ((ToolBarItem)b).Text = n?.ToString() ?? string.Empty);

    public static readonly BindableProperty DockProperty =
        BindableProperty.Create(nameof(Dock), typeof(ToolBarItemDock), typeof(ToolBarItem),
            ToolBarItemDock.Left);

    public static readonly BindableProperty IsInOverflowProperty =
        BindableProperty.Create(nameof(IsInOverflow), typeof(bool), typeof(ToolBarItem), false);

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public ToolBarItemDock Dock
    {
        get => (ToolBarItemDock)GetValue(DockProperty);
        set => SetValue(DockProperty, value);
    }

    public bool IsInOverflow
    {
        get => (bool)GetValue(IsInOverflowProperty);
        internal set => SetValue(IsInOverflowProperty, value);
    }

    internal bool CanCollapseToIcon => Icon is not null;
}

/// <summary>支持左右停靠、图标模式和自动溢出的 MAUI 工具条。</summary>
[ContentProperty(nameof(Items))]
public class ToolBar : Grid
{
    public static readonly BindableProperty DisplayModeProperty =
        BindableProperty.Create(nameof(DisplayMode), typeof(ToolBarDisplayMode), typeof(ToolBar),
            ToolBarDisplayMode.Auto, propertyChanged: OnLayoutPropertyChanged);

    public static readonly BindableProperty ButtonAppearanceProperty =
        BindableProperty.Create(nameof(ButtonAppearance), typeof(ControlAppearance), typeof(ToolBar),
            ControlAppearance.Transparent, propertyChanged: OnLayoutPropertyChanged);

    public static readonly BindableProperty IsOverflowOpenProperty =
        BindableProperty.Create(nameof(IsOverflowOpen), typeof(bool), typeof(ToolBar), false,
            BindingMode.TwoWay, propertyChanged: OnOverflowOpenChanged);

    public static readonly BindableProperty HasOverflowProperty =
        BindableProperty.Create(nameof(HasOverflow), typeof(bool), typeof(ToolBar), false);

    public static readonly BindableProperty DockProperty =
        BindableProperty.CreateAttached("Dock", typeof(ToolBarItemDock), typeof(ToolBar),
            ToolBarItemDock.Left);

    private readonly HorizontalStackLayout _left = new() { Spacing = 4 };
    private readonly HorizontalStackLayout _right = new() { Spacing = 4 };
    private readonly VerticalStackLayout _overflow = new() { Spacing = 2, Padding = 4 };
    private readonly Microsoft.Maui.Controls.Button _more = new()
    {
        Text = "•••",
        WidthRequest = 36,
        Padding = 0,
        IsVisible = false
    };

    public ToolBar()
    {
        Items = new ObservableCollection<ToolBarItem>();
        Items.CollectionChanged += OnItemsChanged;

        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        Children.Add(_left);
        Grid.SetColumn(_right, 2);
        Children.Add(_right);
        Grid.SetColumn(_more, 3);
        Children.Add(_more);
        Grid.SetRow(_overflow, 1);
        Grid.SetColumnSpan(_overflow, 4);
        Children.Add(_overflow);

        _more.Clicked += (_, _) => IsOverflowOpen = !IsOverflowOpen;
        SizeChanged += (_, _) => Relayout();
        ThemeService.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        Relayout();
    }

    public ObservableCollection<ToolBarItem> Items { get; }

    public ToolBarDisplayMode DisplayMode
    {
        get => (ToolBarDisplayMode)GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

    public ControlAppearance ButtonAppearance
    {
        get => (ControlAppearance)GetValue(ButtonAppearanceProperty);
        set => SetValue(ButtonAppearanceProperty, value);
    }

    public bool IsOverflowOpen
    {
        get => (bool)GetValue(IsOverflowOpenProperty);
        set => SetValue(IsOverflowOpenProperty, value);
    }

    public bool HasOverflow
    {
        get => (bool)GetValue(HasOverflowProperty);
        private set => SetValue(HasOverflowProperty, value);
    }

    public static void SetDock(BindableObject element, ToolBarItemDock value) =>
        element.SetValue(DockProperty, value);

    public static ToolBarItemDock GetDock(BindableObject element) =>
        (ToolBarItemDock)element.GetValue(DockProperty);

    private static void OnLayoutPropertyChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((ToolBar)bindable).Relayout();

    private static void OnOverflowOpenChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((ToolBar)bindable)._overflow.IsVisible = (bool)newValue && ((ToolBar)bindable).HasOverflow;

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Relayout();

    private void Relayout()
    {
        if (_left is null) return;
        _left.Children.Clear();
        _right.Children.Clear();
        _overflow.Children.Clear();

        var available = Width > 0 ? Width : double.PositiveInfinity;
        var expandedWidth = Items.Sum(EstimateExpandedWidth);
        var iconOnly = DisplayMode == ToolBarDisplayMode.IconOnly ||
                       DisplayMode == ToolBarDisplayMode.Auto && expandedWidth > available;
        var visibleBudget = double.IsPositiveInfinity(available) ? available : Math.Max(0, available - 40);
        var used = 0d;

        foreach (var item in Items)
        {
            item.Appearance = ButtonAppearance;
            item.ShowContent = !iconOnly || !item.CanCollapseToIcon;
            var itemWidth = item.ShowContent ? EstimateExpandedWidth(item) : 40;
            item.IsInOverflow = used + itemWidth > visibleBudget;
            used += item.IsInOverflow ? 0 : itemWidth;

            if (item.IsInOverflow)
            {
                item.ShowContent = true;
                _overflow.Children.Add(item);
            }
            else if (item.Dock == ToolBarItemDock.Right || GetDock(item) == ToolBarItemDock.Right)
            {
                _right.Children.Add(item);
            }
            else
            {
                _left.Children.Add(item);
            }
        }

        HasOverflow = Items.Any(item => item.IsInOverflow);
        _more.IsVisible = HasOverflow;
        _overflow.IsVisible = HasOverflow && IsOverflowOpen;
        if (!HasOverflow)
            IsOverflowOpen = false;
        ApplyTheme();
    }

    private static double EstimateExpandedWidth(ToolBarItem item)
    {
        var text = item.Header?.ToString() ?? item.Text ?? string.Empty;
        return Math.Max(40, 28 + text.Length * 8 + (item.Icon is null ? 0 : 20));
    }

    private void ApplyTheme()
    {
        BackgroundColor = ThemeColors.Get("Layer", Colors.Transparent);
        var (background, foreground, stroke) = ControlTheme.Get(ButtonAppearance);
        _more.BackgroundColor = background;
        _more.TextColor = foreground;
        _more.BorderColor = stroke;
        _more.BorderWidth = ButtonAppearance == ControlAppearance.Transparent ? 0 : 1;
        _overflow.BackgroundColor = ThemeColors.Get("PopupBackground", ThemeColors.Get("Layer"));
    }
}
