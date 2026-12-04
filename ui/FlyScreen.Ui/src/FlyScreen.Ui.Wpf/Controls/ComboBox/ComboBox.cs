using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 下拉框，对标 WPF-UI ComboBox（实心下拉浮层）。
/// 配合 <see cref="ComboBoxItem.Icon"/> 或数据项 Icon 属性，可选展示图标（列表与选中态共用）。
/// </summary>
public class ComboBox : System.Windows.Controls.ComboBox
{
    private static DataTemplate? _entryTemplate;

    static ComboBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ComboBox),
            new FrameworkPropertyMetadata(typeof(ComboBox)));
        // 禁止默认/继承 ItemTemplate：项为 ComboBoxItem 时 WPF 会报 ignored
        ItemTemplateProperty.OverrideMetadata(typeof(ComboBox),
            new FrameworkPropertyMetadata(null, OnItemTemplateChanged));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(ComboBox),
            new PropertyMetadata(new CornerRadius(6)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public override void OnApplyTemplate()
    {
        // 样式或外部若误设 ItemTemplate，在生成容器前清掉
        if (ItemTemplate is not null && HasOwnContainerItems())
            ClearValue(ItemTemplateProperty);

        base.OnApplyTemplate();
    }

    protected override DependencyObject GetContainerForItemOverride() => new ComboBoxItem();

    protected override bool IsItemItsOwnContainerOverride(object item) =>
        item is ComboBoxItem || item is System.Windows.Controls.ComboBoxItem;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        // 自身即容器：绝不能带 ItemTemplate，否则每项一条 Trace 错误
        if (IsItemItsOwnContainerOverride(item))
        {
            if (ItemTemplate is not null || ItemTemplateSelector is not null)
            {
                ClearValue(ItemTemplateProperty);
                ClearValue(ItemTemplateSelectorProperty);
            }

            base.PrepareContainerForItemOverride(element, item);
            return;
        }

        base.PrepareContainerForItemOverride(element, item);

        // 数据项：未显式设 ItemTemplate 时用入口模板（文案 + 可选 Icon）
        if (ItemTemplate is not null || ItemTemplateSelector is not null)
            return;

        if (element is System.Windows.Controls.ComboBoxItem container)
            container.ContentTemplate ??= ResolveEntryTemplate();
    }

    private bool HasOwnContainerItems()
    {
        foreach (var item in Items)
        {
            if (IsItemItsOwnContainerOverride(item))
                return true;
        }

        return false;
    }

    private DataTemplate? ResolveEntryTemplate()
    {
        if (_entryTemplate is not null)
            return _entryTemplate;
        _entryTemplate = TryFindResource("FlyComboBoxEntryTemplate") as DataTemplate;
        return _entryTemplate;
    }

    private static void OnItemTemplateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox combo || e.NewValue is null)
            return;
        // 当前项已是 ComboBoxItem 时自动撤掉，避免 Trace 错误
        if (combo.HasOwnContainerItems())
            combo.ClearValue(ItemTemplateProperty);
    }
}
