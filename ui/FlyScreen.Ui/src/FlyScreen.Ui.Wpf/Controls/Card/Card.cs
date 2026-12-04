using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>卡片容器，对标 WPF-UI Card。</summary>
public class Card : ContentControl
{
    static Card()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Card),
            new FrameworkPropertyMetadata(typeof(Card)));
    }

    public static readonly DependencyProperty FooterProperty =
        DependencyProperty.Register(nameof(Footer), typeof(object), typeof(Card));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(Card),
            new PropertyMetadata(new CornerRadius(8)));

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}

/// <summary>带 Header/Icon 的卡片，对标 WPF-UI CardControl。</summary>
public class CardControl : ContentControl, IIconControl
{
    static CardControl()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CardControl),
            new FrameworkPropertyMetadata(typeof(CardControl)));
    }

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(CardControl));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(CardControl));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(CardControl),
            new PropertyMetadata(new CornerRadius(8)));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}

/// <summary>可点击卡片行，对标 WPF-UI CardAction。</summary>
public class CardAction : ButtonBase, IIconControl
{
    static CardAction()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CardAction),
            new FrameworkPropertyMetadata(typeof(CardAction)));
    }

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(CardAction));

    public static readonly DependencyProperty IsChevronVisibleProperty =
        DependencyProperty.Register(nameof(IsChevronVisible), typeof(bool), typeof(CardAction),
            new PropertyMetadata(true));

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsChevronVisible
    {
        get => (bool)GetValue(IsChevronVisibleProperty);
        set => SetValue(IsChevronVisibleProperty, value);
    }
}

/// <summary>可展开卡片，对标 WPF-UI CardExpander。</summary>
public class CardExpander : HeaderedContentControl, IIconControl
{
    static CardExpander()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CardExpander),
            new FrameworkPropertyMetadata(typeof(CardExpander)));
    }

    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(CardExpander),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(CardExpander));

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }
}
