using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>Avalonia ListView：HandyControl 卡片行；Columns 非空时显示表头多列。</summary>
public class ListView : global::Avalonia.Controls.ListBox
{
    public static readonly new StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<ListView, CornerRadius>(nameof(CornerRadius), new CornerRadius(4));

    private readonly ObservableCollection<GridViewColumn> _columns = new();
    private global::Avalonia.Controls.StackPanel? _headerRow;

    public ListView()
    {
        _columns.CollectionChanged += OnColumnsChanged;
        SelectionMode = global::Avalonia.Controls.SelectionMode.Single;
        AttachedToVisualTree += (_, _) => ThemeService.Changed += OnThemeChanged;
        DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, Appearance.ApplicationTheme theme)
    {
        // 表头单元格用代码刷，需随主题刷新；行容器走 ControlTheme DynamicResource
        RebuildHeader();
    }

    public new CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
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
        RebuildHeader();
        ApplyItemTemplate();
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildHeader();
        ApplyItemTemplate();
    }

    private void RebuildHeader()
    {
        if (_headerRow is null) return;
        _headerRow.Children.Clear();
        _headerRow.IsVisible = _columns.Count > 0;
        if (_columns.Count == 0) return;

        foreach (var col in _columns)
        {
            _headerRow.Children.Add(new global::Avalonia.Controls.Border
            {
                Width = col.Width,
                Padding = new Thickness(12, 8),
                Background = Brush("ListViewHeaderBackgroundBrush"),
                Child = new global::Avalonia.Controls.TextBlock
                {
                    Text = col.Header ?? string.Empty,
                    FontWeight = FontWeight.SemiBold,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("ListViewHeaderForegroundBrush")
                }
            });
        }
    }

    private void ApplyItemTemplate()
    {
        if (_columns.Count == 0)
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
                row.Children.Add(new global::Avalonia.Controls.Border
                {
                    Width = col.Width,
                    Padding = new Thickness(12, 8),
                    Child = new global::Avalonia.Controls.TextBlock
                    {
                        Text = ResolveMember(item, col.DisplayMember),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }
                });
            }
            return row;
        }, true);
    }

    private static string ResolveMember(object? item, string? member)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrEmpty(member)) return item.ToString() ?? string.Empty;
        return item.GetType().GetProperty(member)?.GetValue(item)?.ToString() ?? string.Empty;
    }

    private IBrush Brush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return Brushes.Gray;
    }
}
