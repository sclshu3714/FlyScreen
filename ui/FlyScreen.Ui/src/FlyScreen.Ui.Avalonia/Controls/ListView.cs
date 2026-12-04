using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Ui.Controls;
using SharedGridLines = FlyScreen.Ui.Controls.GridLinesVisibility;
using SharedViewState = FlyScreen.Ui.Controls.ListViewViewState;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>
/// Avalonia 列表视图。Default=HandyControl 卡片列表；GridView=多列表头行。
/// </summary>
public class ListView : global::Avalonia.Controls.ListBox
{
    public static readonly new StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<ListView, CornerRadius>(nameof(CornerRadius), new CornerRadius(4));

    public static readonly StyledProperty<SharedViewState> ViewStateProperty =
        AvaloniaProperty.Register<ListView, SharedViewState>(nameof(ViewState));

    public static readonly StyledProperty<SharedGridLines> GridLinesVisibilityProperty =
        AvaloniaProperty.Register<ListView, SharedGridLines>(nameof(GridLinesVisibility), SharedGridLines.None);

    public static readonly StyledProperty<bool> IsPagingEnabledProperty =
        AvaloniaProperty.Register<ListView, bool>(nameof(IsPagingEnabled));

    public static readonly StyledProperty<int> PageSizeProperty =
        AvaloniaProperty.Register<ListView, int>(nameof(PageSize), 10);

    public static readonly StyledProperty<int> PageIndexProperty =
        AvaloniaProperty.Register<ListView, int>(nameof(PageIndex), 1);

    private readonly ObservableCollection<GridViewColumn> _columns = new();
    private global::Avalonia.Controls.StackPanel? _headerRow;

    public ListView()
    {
        _columns.CollectionChanged += OnColumnsChanged;
        SelectionMode = global::Avalonia.Controls.SelectionMode.Single;
    }

    public new CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public SharedViewState ViewState
    {
        get => GetValue(ViewStateProperty);
        set => SetValue(ViewStateProperty, value);
    }

    public SharedGridLines GridLinesVisibility
    {
        get => GetValue(GridLinesVisibilityProperty);
        set => SetValue(GridLinesVisibilityProperty, value);
    }

    public bool IsPagingEnabled
    {
        get => GetValue(IsPagingEnabledProperty);
        set => SetValue(IsPagingEnabledProperty, value);
    }

    public int PageSize
    {
        get => GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    public int PageIndex
    {
        get => GetValue(PageIndexProperty);
        set => SetValue(PageIndexProperty, value);
    }

    public ObservableCollection<GridViewColumn> Columns => _columns;

    protected override global::Avalonia.Controls.Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
        new ListViewItem();

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = null;
        return item is not ListViewItem;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _headerRow = e.NameScope.Find("PART_Header") as global::Avalonia.Controls.StackPanel;
        RefreshViewState();
        RebuildHeader();
        ApplyItemTemplate();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GridLinesVisibilityProperty || change.Property == ViewStateProperty)
        {
            RefreshViewState();
            RebuildHeader();
            ApplyItemTemplate();
        }
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        ViewState = _columns.Count > 0 ? SharedViewState.GridView : SharedViewState.Default;
        RebuildHeader();
        ApplyItemTemplate();
    }

    private void RefreshViewState()
    {
        if (_columns.Count > 0 && ViewState != SharedViewState.GridView)
            ViewState = SharedViewState.GridView;

        Classes.Set("gridview", ViewState == SharedViewState.GridView);
        if (_headerRow is not null)
            _headerRow.IsVisible = ViewState == SharedViewState.GridView;
    }

    private void RebuildHeader()
    {
        if (_headerRow is null) return;
        _headerRow.Children.Clear();
        if (ViewState != SharedViewState.GridView) return;

        foreach (var col in _columns)
        {
            var cell = new global::Avalonia.Controls.Border
            {
                Width = col.Width,
                Padding = ResolvePadding(),
                Background = Brush("ListViewHeaderBackgroundBrush", "LayerBrush"),
                Child = new global::Avalonia.Controls.TextBlock
                {
                    Text = col.Header ?? string.Empty,
                    FontWeight = FontWeight.SemiBold,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("ListViewHeaderForegroundBrush", "TextPrimaryBrush")
                }
            };
            if (ShowsHorizontalLine())
            {
                cell.BorderBrush = Brush("ListViewGridLineBrush", "StrokeSecondaryBrush");
                cell.BorderThickness = new Thickness(0, 0, 0, 1);
            }

            _headerRow.Children.Add(cell);
        }
    }

    private void ApplyItemTemplate()
    {
        if (ViewState != SharedViewState.GridView)
        {
            ItemTemplate = null;
            return;
        }

        var columns = _columns.ToList();
        ItemTemplate = new FuncDataTemplate<object>((item, _) =>
        {
            var row = new global::Avalonia.Controls.StackPanel { Orientation = Orientation.Horizontal };
            foreach (var col in columns)
            {
                var text = ResolveMember(item, col.DisplayMember);
                row.Children.Add(new global::Avalonia.Controls.Border
                {
                    Width = col.Width,
                    Padding = ResolvePadding(),
                    Child = new global::Avalonia.Controls.TextBlock
                    {
                        Text = text,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }
                });
            }

            return row;
        }, true);
    }

    private Thickness ResolvePadding()
    {
        if (global::Avalonia.Application.Current?.TryGetResource("ListViewCellPadding", ActualThemeVariant, out var v) == true
            && v is Thickness t)
            return t;
        return new Thickness(12, 8);
    }

    private bool ShowsHorizontalLine() =>
        GridLinesVisibility is SharedGridLines.Horizontal or SharedGridLines.All;

    private static string ResolveMember(object? item, string? member)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrEmpty(member)) return item.ToString() ?? string.Empty;
        var prop = item.GetType().GetProperty(member);
        return prop?.GetValue(item)?.ToString() ?? string.Empty;
    }

    private IBrush Brush(string key, string fallbackKey)
    {
        var app = global::Avalonia.Application.Current;
        if (app?.TryGetResource(key, ActualThemeVariant, out var v) == true && v is IBrush b)
            return b;
        if (app?.TryGetResource(fallbackKey, ActualThemeVariant, out var f) == true && f is IBrush fb)
            return fb;
        return Brushes.Gray;
    }
}
