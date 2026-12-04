using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FlyScreen.Ui.Controls;

/// <summary>对标 HandyControl DataGridAttach。</summary>
public static class DataGridAttach
{
    public static readonly DependencyProperty ApplyDefaultStyleProperty =
        DependencyProperty.RegisterAttached(
            "ApplyDefaultStyle", typeof(bool), typeof(DataGridAttach),
            new PropertyMetadata(false, OnApplyDefaultStyleChanged));

    public static void SetApplyDefaultStyle(DependencyObject element, bool value) =>
        element.SetValue(ApplyDefaultStyleProperty, value);

    public static bool GetApplyDefaultStyle(DependencyObject element) =>
        (bool)element.GetValue(ApplyDefaultStyleProperty);

    private static void OnApplyDefaultStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.DataGrid grid) return;
        if ((bool)e.NewValue)
            grid.Columns.CollectionChanged += OnColumnsChanged;
        else
            grid.Columns.CollectionChanged -= OnColumnsChanged;

        void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Move)
                return;
            UpdateTextColumnStyles(grid);
            UpdateComboBoxColumnStyles(grid);
            UpdateCheckBoxColumnStyles(grid);
        }
    }

    public static readonly DependencyProperty TextColumnStyleProperty =
        DependencyProperty.RegisterAttached("TextColumnStyle", typeof(Style), typeof(DataGridAttach),
            new PropertyMetadata(null, OnTextColumnStyleChanged));

    public static void SetTextColumnStyle(DependencyObject element, Style? value) =>
        element.SetValue(TextColumnStyleProperty, value);

    public static Style? GetTextColumnStyle(DependencyObject element) =>
        (Style?)element.GetValue(TextColumnStyleProperty);

    public static readonly DependencyProperty EditingTextColumnStyleProperty =
        DependencyProperty.RegisterAttached("EditingTextColumnStyle", typeof(Style), typeof(DataGridAttach),
            new PropertyMetadata(null, OnTextColumnStyleChanged));

    public static void SetEditingTextColumnStyle(DependencyObject element, Style? value) =>
        element.SetValue(EditingTextColumnStyleProperty, value);

    public static Style? GetEditingTextColumnStyle(DependencyObject element) =>
        (Style?)element.GetValue(EditingTextColumnStyleProperty);

    private static void OnTextColumnStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is System.Windows.Controls.DataGrid grid && e.OldValue is null && e.NewValue is not null)
            UpdateTextColumnStyles(grid);
    }

    private static void UpdateTextColumnStyles(System.Windows.Controls.DataGrid grid)
    {
        ApplyElementStyles(grid.Columns.OfType<DataGridTextColumn>(),
            GetTextColumnStyle(grid), GetEditingTextColumnStyle(grid),
            (c, s) => c.ElementStyle = s, (c, s) => c.EditingElementStyle = s);
    }

    public static readonly DependencyProperty ComboBoxColumnStyleProperty =
        DependencyProperty.RegisterAttached("ComboBoxColumnStyle", typeof(Style), typeof(DataGridAttach),
            new PropertyMetadata(null, OnComboBoxColumnStyleChanged));

    public static void SetComboBoxColumnStyle(DependencyObject element, Style? value) =>
        element.SetValue(ComboBoxColumnStyleProperty, value);

    public static Style? GetComboBoxColumnStyle(DependencyObject element) =>
        (Style?)element.GetValue(ComboBoxColumnStyleProperty);

    public static readonly DependencyProperty EditingComboBoxColumnStyleProperty =
        DependencyProperty.RegisterAttached("EditingComboBoxColumnStyle", typeof(Style), typeof(DataGridAttach),
            new PropertyMetadata(null, OnComboBoxColumnStyleChanged));

    public static void SetEditingComboBoxColumnStyle(DependencyObject element, Style? value) =>
        element.SetValue(EditingComboBoxColumnStyleProperty, value);

    public static Style? GetEditingComboBoxColumnStyle(DependencyObject element) =>
        (Style?)element.GetValue(EditingComboBoxColumnStyleProperty);

    private static void OnComboBoxColumnStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is System.Windows.Controls.DataGrid grid && e.OldValue is null && e.NewValue is not null)
            UpdateComboBoxColumnStyles(grid);
    }

    private static void UpdateComboBoxColumnStyles(System.Windows.Controls.DataGrid grid)
    {
        ApplyElementStyles(grid.Columns.OfType<DataGridComboBoxColumn>(),
            GetComboBoxColumnStyle(grid), GetEditingComboBoxColumnStyle(grid),
            (c, s) => c.ElementStyle = s, (c, s) => c.EditingElementStyle = s);
    }

    public static readonly DependencyProperty CheckBoxColumnStyleProperty =
        DependencyProperty.RegisterAttached("CheckBoxColumnStyle", typeof(Style), typeof(DataGridAttach),
            new PropertyMetadata(null, OnCheckBoxColumnStyleChanged));

    public static void SetCheckBoxColumnStyle(DependencyObject element, Style? value) =>
        element.SetValue(CheckBoxColumnStyleProperty, value);

    public static Style? GetCheckBoxColumnStyle(DependencyObject element) =>
        (Style?)element.GetValue(CheckBoxColumnStyleProperty);

    public static readonly DependencyProperty EditingCheckBoxColumnStyleProperty =
        DependencyProperty.RegisterAttached("EditingCheckBoxColumnStyle", typeof(Style), typeof(DataGridAttach),
            new PropertyMetadata(null, OnCheckBoxColumnStyleChanged));

    public static void SetEditingCheckBoxColumnStyle(DependencyObject element, Style? value) =>
        element.SetValue(EditingCheckBoxColumnStyleProperty, value);

    public static Style? GetEditingCheckBoxColumnStyle(DependencyObject element) =>
        (Style?)element.GetValue(EditingCheckBoxColumnStyleProperty);

    private static void OnCheckBoxColumnStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is System.Windows.Controls.DataGrid grid && e.OldValue is null && e.NewValue is not null)
            UpdateCheckBoxColumnStyles(grid);
    }

    private static void UpdateCheckBoxColumnStyles(System.Windows.Controls.DataGrid grid)
    {
        ApplyElementStyles(grid.Columns.OfType<DataGridCheckBoxColumn>(),
            GetCheckBoxColumnStyle(grid), GetEditingCheckBoxColumnStyle(grid),
            (c, s) => c.ElementStyle = s, (c, s) => c.EditingElementStyle = s);
    }

    private static void ApplyElementStyles<T>(
        IEnumerable<T> columns,
        Style? elementStyle,
        Style? editingStyle,
        Action<T, Style> setElement,
        Action<T, Style> setEditing)
        where T : DataGridColumn
    {
        if (elementStyle is not null)
        {
            foreach (var column in columns)
            {
                var style = new Style { BasedOn = GetColumnElementStyle(column), TargetType = elementStyle.TargetType };
                foreach (var setter in elementStyle.Setters.OfType<Setter>())
                    style.Setters.Add(setter);
                setElement(column, style);
            }
        }

        if (editingStyle is not null)
        {
            foreach (var column in columns)
            {
                var style = new Style { BasedOn = GetColumnEditingStyle(column), TargetType = editingStyle.TargetType };
                foreach (var setter in editingStyle.Setters.OfType<Setter>())
                    style.Setters.Add(setter);
                setEditing(column, style);
            }
        }
    }

    private static Style? GetColumnElementStyle(DataGridColumn column) => column switch
    {
        DataGridTextColumn c => c.ElementStyle,
        DataGridComboBoxColumn c => c.ElementStyle,
        DataGridCheckBoxColumn c => c.ElementStyle,
        _ => null
    };

    private static Style? GetColumnEditingStyle(DataGridColumn column) => column switch
    {
        DataGridTextColumn c => c.EditingElementStyle,
        DataGridComboBoxColumn c => c.EditingElementStyle,
        DataGridCheckBoxColumn c => c.EditingElementStyle,
        _ => null
    };

    public static readonly DependencyProperty ShowRowNumberProperty =
        DependencyProperty.RegisterAttached(
            "ShowRowNumber", typeof(bool), typeof(DataGridAttach),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, OnShowRowNumberChanged));

    public static void SetShowRowNumber(DependencyObject element, bool value) =>
        element.SetValue(ShowRowNumberProperty, value);

    public static bool GetShowRowNumber(DependencyObject element) =>
        (bool)element.GetValue(ShowRowNumberProperty);

    private static void OnShowRowNumberChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.DataGrid dataGrid) return;
        var show = (bool)e.NewValue;
        if (show)
        {
            dataGrid.LoadingRow += OnLoadingRow;
            dataGrid.ItemContainerGenerator.ItemsChanged += OnItemsChanged;
        }
        else
        {
            dataGrid.LoadingRow -= OnLoadingRow;
            dataGrid.ItemContainerGenerator.ItemsChanged -= OnItemsChanged;
        }

        void OnItemsChanged(object sender, ItemsChangedEventArgs args)
        {
            var generator = dataGrid.ItemContainerGenerator;
            for (var i = 0; i < dataGrid.Items.Count; i++)
            {
                if (generator.ContainerFromIndex(i) is DataGridRow row)
                    row.Header = show ? (i + 1).ToString() : null;
            }
        }
    }

    private static void OnLoadingRow(object? sender, DataGridRowEventArgs e) =>
        e.Row.Header = (e.Row.GetIndex() + 1).ToString();

    public static readonly DependencyProperty CanUnselectAllWithBlankAreaProperty =
        DependencyProperty.RegisterAttached(
            "CanUnselectAllWithBlankArea", typeof(bool), typeof(DataGridAttach),
            new PropertyMetadata(false, OnCanUnselectAllWithBlankAreaChanged));

    public static void SetCanUnselectAllWithBlankArea(DependencyObject element, bool value) =>
        element.SetValue(CanUnselectAllWithBlankAreaProperty, value);

    public static bool GetCanUnselectAllWithBlankArea(DependencyObject element) =>
        (bool)element.GetValue(CanUnselectAllWithBlankAreaProperty);

    private static void OnCanUnselectAllWithBlankAreaChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.DataGrid dataGrid) return;
        if ((bool)e.NewValue)
            dataGrid.PreviewMouseDown += OnPreviewMouseDown;
        else
            dataGrid.PreviewMouseDown -= OnPreviewMouseDown;
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.DataGrid dataGrid &&
            e.OriginalSource is System.Windows.Controls.ScrollViewer)
        {
            dataGrid.CommitEdit();
            dataGrid.UnselectAll();
        }
    }

    public static readonly DependencyProperty ShowSelectAllButtonProperty =
        DependencyProperty.RegisterAttached(
            "ShowSelectAllButton", typeof(bool), typeof(DataGridAttach),
            new PropertyMetadata(true));

    public static void SetShowSelectAllButton(DependencyObject element, bool value) =>
        element.SetValue(ShowSelectAllButtonProperty, value);

    public static bool GetShowSelectAllButton(DependencyObject element) =>
        (bool)element.GetValue(ShowSelectAllButtonProperty);

    public static readonly DependencyProperty IsTristateSortingEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsTristateSortingEnabled", typeof(bool), typeof(DataGridAttach),
            new PropertyMetadata(false, OnIsTristateSortingEnabledChanged));

    public static void SetIsTristateSortingEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsTristateSortingEnabledProperty, value);

    public static bool GetIsTristateSortingEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsTristateSortingEnabledProperty);

    private static void OnIsTristateSortingEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.DataGrid dataGrid) return;
        if ((bool)e.NewValue)
            dataGrid.Sorting += OnSorting;
        else
            dataGrid.Sorting -= OnSorting;
    }

    private static void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        if (sender is not System.Windows.Controls.DataGrid dataGrid ||
            string.IsNullOrEmpty(e.Column.SortMemberPath) ||
            e.Column.SortDirection is not ListSortDirection.Descending)
            return;

        var description = dataGrid.Items.SortDescriptions
            .FirstOrDefault(item => string.Equals(item.PropertyName, e.Column.SortMemberPath));
        var index = dataGrid.Items.SortDescriptions.IndexOf(description);
        if (index < 0) return;

        e.Column.SortDirection = null;
        dataGrid.Items.SortDescriptions.RemoveAt(index);
        dataGrid.Items.Refresh();

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
        {
            dataGrid.Items.SortDescriptions.Clear();
            dataGrid.Items.Refresh();
        }

        e.Handled = true;
    }
}
