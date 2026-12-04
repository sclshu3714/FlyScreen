using System.Collections;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 列表框。控件结构对标 HandyControl ListBox；色板使用 FlyScreen.Ui 主题资源。
/// </summary>
public class ListBox : System.Windows.Controls.ListBox
{
    private bool _syncingSelectedItems;

    static ListBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ListBox),
            new FrameworkPropertyMetadata(typeof(ListBox)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ListBox),
            new FrameworkPropertyMetadata(new CornerRadius(4)));

    /// <summary>
    /// 多选时双向同步的选中集合（对标 HandyControl ListBoxAttach.SelectedItems）。
    /// </summary>
    public static readonly DependencyProperty SelectedItemsSourceProperty =
        DependencyProperty.Register(nameof(SelectedItemsSource), typeof(IList), typeof(ListBox),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnSelectedItemsSourceChanged));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public IList? SelectedItemsSource
    {
        get => (IList?)GetValue(SelectedItemsSourceProperty);
        set => SetValue(SelectedItemsSourceProperty, value);
    }

    public ListBox()
    {
        SelectionChanged += OnSelectionChanged;
    }

    protected override DependencyObject GetContainerForItemOverride() => new ListBoxItem();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is ListBoxItem;

    private static void OnSelectedItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list || list._syncingSelectedItems)
            return;

        list._syncingSelectedItems = true;
        try
        {
            list.SelectedItems.Clear();
            if (e.NewValue is IList selected)
            {
                foreach (var item in selected)
                    list.SelectedItems.Add(item);
            }
        }
        finally
        {
            list._syncingSelectedItems = false;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelectedItems)
            return;

        _syncingSelectedItems = true;
        try
        {
            SetCurrentValue(SelectedItemsSourceProperty, SelectedItems.Cast<object>().ToArray());
        }
        finally
        {
            _syncingSelectedItems = false;
        }
    }
}
