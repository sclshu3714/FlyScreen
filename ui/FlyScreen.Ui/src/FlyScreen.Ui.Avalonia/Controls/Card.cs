using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>卡片容器，对标 WPF Card。</summary>
public class Card : ContentControl
{
    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<Card, object?>(nameof(Footer));

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }
}

/// <summary>带 Header/Icon 的卡片，对标 WPF CardControl。</summary>
public class CardControl : ContentControl, IIconControl
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<CardControl, object?>(nameof(Header));

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<CardControl, object?>(nameof(Icon));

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
}

/// <summary>可点击卡片行，对标 WPF CardAction。</summary>
public class CardAction : global::Avalonia.Controls.Button, IIconControl
{
    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<CardAction, object?>(nameof(Icon));

    public static readonly StyledProperty<bool> IsChevronVisibleProperty =
        AvaloniaProperty.Register<CardAction, bool>(nameof(IsChevronVisible), true);

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsChevronVisible
    {
        get => GetValue(IsChevronVisibleProperty);
        set => SetValue(IsChevronVisibleProperty, value);
    }
}

/// <summary>可展开卡片，对标 WPF CardExpander。</summary>
[PseudoClasses(":expanded")]
public class CardExpander : HeaderedContentControl, IIconControl
{
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<CardExpander, bool>(nameof(IsExpanded), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<object?> IconProperty =
        AvaloniaProperty.Register<CardExpander, object?>(nameof(Icon));

    public CardExpander()
    {
        PseudoClasses.Set(":expanded", IsExpanded);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsExpandedProperty)
            PseudoClasses.Set(":expanded", IsExpanded);
    }
}
