using System.Diagnostics;
using System.Windows;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Contracts;

namespace FlyScreen.Ui.Controls;

/// <summary>超链接按钮，对标 WPF-UI HyperlinkButton。</summary>
public class HyperlinkButton : System.Windows.Controls.Button, IAppearanceControl, IIconControl
{
    static HyperlinkButton()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(HyperlinkButton),
            new FrameworkPropertyMetadata(typeof(HyperlinkButton)));
    }

    public static readonly DependencyProperty NavigateUriProperty =
        DependencyProperty.Register(nameof(NavigateUri), typeof(Uri), typeof(HyperlinkButton));

    public static readonly DependencyProperty AppearanceProperty =
        DependencyProperty.Register(nameof(Appearance), typeof(ControlAppearance), typeof(HyperlinkButton),
            new PropertyMetadata(ControlAppearance.Transparent));

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(object), typeof(HyperlinkButton));

    public Uri? NavigateUri
    {
        get => (Uri?)GetValue(NavigateUriProperty);
        set => SetValue(NavigateUriProperty, value);
    }

    public ControlAppearance Appearance
    {
        get => (ControlAppearance)GetValue(AppearanceProperty);
        set => SetValue(AppearanceProperty, value);
    }

    public object? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (NavigateUri is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(NavigateUri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // ignore launch failures in library code
        }
    }
}
