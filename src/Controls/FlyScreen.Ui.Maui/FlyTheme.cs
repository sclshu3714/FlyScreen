using System.Text;
using FlyScreen.Ui.Theme.Maui;
using Microsoft.Maui.Controls.Xaml;

namespace FlyScreen.Ui.Maui;

/// <summary>
/// 控件库唯一主题入口，对应 Panuon 的总资源字典。
/// 常规控件样式与令牌都从这里合并；新增样式只改本列表，应用只写 <c>&lt;ui:FlyTheme /&gt;</c>。
/// </summary>
public sealed class FlyTheme : ResourceDictionary
{
    private static readonly string[] StyleResources =
    [
        "Colors.xaml",
        "Spacing.xaml",
        "Typography.xaml",
        "Radii.xaml",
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
        MergedDictionaries.Add(new MauiTheme());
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
