using System.Text;
using Microsoft.Maui.Controls.Xaml;

namespace FlyScreen.Ui.Maui;

/// <summary>
/// 业务 Style 键总入口（PrimaryBtn / Card / SegBtn / Dlg* / NetIconOpBtn…）。
/// 应用：<c>Application.Resources.MergedDictionaries.Add(new FlyTheme());</c>
/// </summary>
public sealed class FlyTheme : ResourceDictionary
{
    private static readonly string[] StyleResources =
    [
        "EntryStyles.xaml",
        "ButtonStyles.xaml",
        "ControlStyles.xaml",
        "ListStyles.xaml",
        "ActionStyles.xaml",
        "DialogStyles.xaml",
        "StandardStyles.xaml"
    ];

    public FlyTheme()
    {
        foreach (var name in StyleResources)
            MergedDictionaries.Add(Load(name));
    }

    private static ResourceDictionary Load(string name)
    {
        var full = "FlyScreen.Ui.Maui.Themes." + name;
        using var stream = typeof(FlyTheme).Assembly.GetManifestResourceStream(full)
            ?? throw new InvalidOperationException($"缺少主题资源 {full}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var dict = new ResourceDictionary();
        dict.LoadFromXaml(reader.ReadToEnd());
        return dict;
    }
}
