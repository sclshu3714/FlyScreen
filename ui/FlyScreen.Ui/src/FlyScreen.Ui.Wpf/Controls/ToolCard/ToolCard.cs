using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>工具卡：图标 / 标题 / 状态 / 进度 / 更多菜单。</summary>
public class ToolCard : ContentControl, IIconControl
{
    static ToolCard()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(ToolCard),
            new FrameworkPropertyMetadata(typeof(ToolCard)));
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(ToolCard),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(ToolCard),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(ToolCard));

    public static readonly DependencyProperty StatusBrushProperty =
        DependencyProperty.Register(nameof(StatusBrush), typeof(Brush), typeof(ToolCard),
            new PropertyMetadata(null));

    public static readonly DependencyProperty ProgressProperty =
        DependencyProperty.Register(nameof(Progress), typeof(double), typeof(ToolCard),
            new PropertyMetadata(0d));

    public static readonly DependencyProperty IsProgressVisibleProperty =
        DependencyProperty.Register(nameof(IsProgressVisible), typeof(bool), typeof(ToolCard),
            new PropertyMetadata(false));

    public static readonly DependencyProperty MoreCommandProperty =
        DependencyProperty.Register(nameof(MoreCommand), typeof(ICommand), typeof(ToolCard));

    public static readonly RoutedEvent MoreClickEvent =
        EventManager.RegisterRoutedEvent(nameof(MoreClick), RoutingStrategy.Bubble,
            typeof(RoutedEventHandler), typeof(ToolCard));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Brush? StatusBrush
    {
        get => (Brush?)GetValue(StatusBrushProperty);
        set => SetValue(StatusBrushProperty, value);
    }

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public bool IsProgressVisible
    {
        get => (bool)GetValue(IsProgressVisibleProperty);
        set => SetValue(IsProgressVisibleProperty, value);
    }

    public ICommand? MoreCommand
    {
        get => (ICommand?)GetValue(MoreCommandProperty);
        set => SetValue(MoreCommandProperty, value);
    }

    public event RoutedEventHandler MoreClick
    {
        add => AddHandler(MoreClickEvent, value);
        remove => RemoveHandler(MoreClickEvent, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_MoreButton") is ButtonBase more)
        {
            more.Click -= OnMoreClick;
            more.Click += OnMoreClick;
        }
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (MoreCommand?.CanExecute(null) == true)
            MoreCommand.Execute(null);
        RaiseEvent(new RoutedEventArgs(MoreClickEvent, this));
    }
}
