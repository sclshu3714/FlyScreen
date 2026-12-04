using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;

namespace FlyScreen.Ui.Avalonia.Themes;

/// <summary>Avalonia 控件样式入口（对标 WPF ControlsDictionary）。</summary>
public sealed class ControlsDictionary : Styles
{
    public ControlsDictionary()
    {
        Add(new StyleInclude(new Uri("avares://FlyScreen.Ui.Avalonia/Themes/Controls.axaml"))
        {
            Source = new Uri("avares://FlyScreen.Ui.Avalonia/Themes/Controls.axaml")
        });
    }
}
