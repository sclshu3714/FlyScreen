using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>TabView 页签项：圆角顶条 + 可选 Icon + Header + 关闭（位置/模式由父级 TabView 控制）。</summary>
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
            new PropertyMetadata(true, OnCloseChromeChanged));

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

        UpdateCloseChrome();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsSelectedProperty || e.Property == IsMouseOverProperty || e.Property == IsClosableProperty)
            UpdateCloseChrome();
    }

    internal void UpdateCloseChrome()
    {
        if (_closeButton is null)
            return;

        var owner = FindOwner();
        var mode = owner?.CloseButtonOverlayMode ?? TabViewCloseButtonOverlayMode.Auto;
        var position = owner?.CloseButtonPosition ?? TabViewCloseButtonPosition.Right;

        var show = IsClosable && mode switch
        {
            TabViewCloseButtonOverlayMode.OnPointerOver => IsSelected || IsMouseOver,
            _ => true
        };
        _closeButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

        if (position == TabViewCloseButtonPosition.Left)
        {
            DockPanel.SetDock(_closeButton, Dock.Left);
            _closeButton.Margin = new Thickness(0, 0, 8, 0);
        }
        else
        {
            DockPanel.SetDock(_closeButton, Dock.Right);
            _closeButton.Margin = new Thickness(8, 0, 0, 0);
        }
    }

    private TabView? FindOwner()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is TabView tabView)
                return tabView;
            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }
        return ItemsControl.ItemsControlFromItemContainer(this) as TabView;
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsClosable)
            CloseRequested?.Invoke(this, new RoutedEventArgs());
    }

    private static void OnCloseChromeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((TabViewItem)d).UpdateCloseChrome();
}
