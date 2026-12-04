using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>锚点链接，对标 WPF-UI Anchor（透明外观的导航链接）。</summary>
public class Anchor : HyperlinkButton
{
    static Anchor()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(Anchor),
            new FrameworkPropertyMetadata(typeof(Anchor)));
    }
}