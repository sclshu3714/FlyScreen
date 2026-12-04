using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>TreeGrid 列头定义。</summary>
public class TreeGridHeader : DependencyObject
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(TreeGridHeader),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty GroupProperty =
        DependencyProperty.Register(nameof(Group), typeof(string), typeof(TreeGridHeader),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty WidthProperty =
        DependencyProperty.Register(nameof(Width), typeof(double), typeof(TreeGridHeader),
            new PropertyMetadata(120d));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Group
    {
        get => (string)GetValue(GroupProperty);
        set => SetValue(GroupProperty, value);
    }

    public double Width
    {
        get => (double)GetValue(WidthProperty);
        set => SetValue(WidthProperty, value);
    }
}
