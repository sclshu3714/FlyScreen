using System.Collections;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using SharedListBoxSize = FlyScreen.Ui.Controls.ListBoxSize;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>
/// Avalonia 列表框。控件结构对标 HandyControl；色板使用主题资源。
/// </summary>
public class ListBox : global::Avalonia.Controls.ListBox
{
    public static readonly new StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<ListBox, CornerRadius>(nameof(CornerRadius), new CornerRadius(4));

    public static readonly StyledProperty<IList?> SelectedItemsSourceProperty =
        AvaloniaProperty.Register<ListBox, IList?>(nameof(SelectedItemsSource));

    public static readonly StyledProperty<SharedListBoxSize> SizeProperty =
        AvaloniaProperty.Register<ListBox, SharedListBoxSize>(nameof(Size));

    private bool _syncingSelectedItems;

    public new CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public IList? SelectedItemsSource
    {
        get => GetValue(SelectedItemsSourceProperty);
        set => SetValue(SelectedItemsSourceProperty, value);
    }

    public SharedListBoxSize Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public ListBox()
    {
        SelectionChanged += OnSelectionChanged;
    }

    protected override global::Avalonia.Controls.Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
        new ListBoxItem();

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        recycleKey = null;
        return item is not ListBoxItem;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedItemsSourceProperty)
            ApplySelectedItemsSource();
        else if (change.Property == SizeProperty)
            ApplySizeTheme();
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        ApplySizeTheme();
    }

    private void ApplySizeTheme()
    {
        var key = Size == SharedListBoxSize.Small ? "FlyListBox.Small" : "FlyListBox";
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var theme) == true
            && theme is ControlTheme controlTheme)
            Theme = controlTheme;
    }

    private void ApplySelectedItemsSource()
    {
        if (_syncingSelectedItems) return;
        _syncingSelectedItems = true;
        try
        {
            SelectedItems?.Clear();
            if (SelectedItemsSource is { } list && SelectedItems is { } selected)
            {
                foreach (var item in list)
                    selected.Add(item);
            }
        }
        finally
        {
            _syncingSelectedItems = false;
        }
    }

    private void OnSelectionChanged(object? sender, global::Avalonia.Controls.SelectionChangedEventArgs e)
    {
        if (_syncingSelectedItems) return;
        _syncingSelectedItems = true;
        try
        {
            SelectedItemsSource = SelectedItems?.Cast<object>().ToArray();
        }
        finally
        {
            _syncingSelectedItems = false;
        }
    }
}
