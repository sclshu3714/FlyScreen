using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>TreeGrid 列头，对标 WPF-UI TreeGridHeader。</summary>
public class TreeGridHeader : FrameworkElement
{
    public TreeGridHeader()
    {
        Width = 120;
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(TreeGridHeader),
            new PropertyMetadata(string.Empty, OnTitleChanged));

    public static readonly DependencyProperty GroupProperty =
        DependencyProperty.Register(nameof(Group), typeof(string), typeof(TreeGridHeader),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty HeaderAlignmentProperty =
        DependencyProperty.Register(nameof(HeaderAlignment), typeof(ColumnAlignment), typeof(TreeGridHeader),
            new PropertyMetadata(ColumnAlignment.Left));

    public static readonly DependencyProperty ContentAlignmentProperty =
        DependencyProperty.Register(nameof(ContentAlignment), typeof(ColumnAlignment), typeof(TreeGridHeader),
            new PropertyMetadata(ColumnAlignment.Auto));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>列分组键；用于从行数据取字段。未设时由 Title 推导。</summary>
    public string Group
    {
        get => (string)GetValue(GroupProperty);
        set => SetValue(GroupProperty, value);
    }

    /// <summary>列名对齐，默认靠左。</summary>
    public ColumnAlignment HeaderAlignment
    {
        get => (ColumnAlignment)GetValue(HeaderAlignmentProperty);
        set => SetValue(HeaderAlignmentProperty, value);
    }

    /// <summary>单元格对齐；Auto 时字符串靠左、数值靠右。</summary>
    public ColumnAlignment ContentAlignment
    {
        get => (ColumnAlignment)GetValue(ContentAlignmentProperty);
        set => SetValue(ContentAlignmentProperty, value);
    }

    protected virtual void OnTitleChanged()
    {
        if (!string.IsNullOrEmpty(Group) || string.IsNullOrEmpty(Title))
            return;
        SetCurrentValue(GroupProperty, Title.Trim().ToLowerInvariant());
    }

    private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TreeGridHeader header)
            header.OnTitleChanged();
    }
}
