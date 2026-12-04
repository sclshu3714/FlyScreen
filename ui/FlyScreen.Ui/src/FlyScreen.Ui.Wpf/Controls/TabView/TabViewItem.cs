using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>TabView 页签项：圆角顶条 + 可选 Icon + Header + 关闭，对齐投影播放器 Tab。</summary>
[TemplatePart(Name = "PART_CloseButton", Type = typeof(System.Windows.Controls.Button))]
public class TabViewItem : System.Windows.Controls.TabItem
{
    private System.Windows.Controls.Button? _closeButton;

    static TabViewItem()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(TabViewItem),
            new FrameworkPropertyMetadata(typeof(TabViewItem)));
    }

    public static readonly DependencyProperty IsClosableProperty =
        DependencyProperty.Register(nameof(IsClosable), typeof(bool), typeof(TabViewItem),
            new PropertyMetadata(true));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(TabViewItem));

    public bool IsClosable
    {
        get => (bool)GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public event RoutedEventHandler? CloseRequested;

    public override void OnApplyTemplate()
    {
        if (_closeButton is not null)
            _closeButton.Click -= OnCloseButtonClick;

        base.OnApplyTemplate();

        _closeButton = GetTemplateChild("PART_CloseButton") as System.Windows.Controls.Button;
        if (_closeButton is not null)
            _closeButton.Click += OnCloseButtonClick;
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsClosable)
            CloseRequested?.Invoke(this, new RoutedEventArgs());
    }
}
