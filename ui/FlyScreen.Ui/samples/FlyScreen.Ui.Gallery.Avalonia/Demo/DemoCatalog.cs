using Avalonia.Controls;
using FlyScreen.Ui.Gallery.Avalonia.Pages;
using FlyScreen.Ui.Icons;

namespace FlyScreen.Ui.Gallery.Avalonia.Demo;

/// <summary>演示页元数据，对标 WPF DemoPageAttribute（Title / Category / Order / Icon）。</summary>
public sealed record DemoPageInfo(string Title, string Category, int Order, Symbol? Icon, Func<Control> Create);

/// <summary>与 WPF Gallery 同名、同分类、同序的演示目录。</summary>
public static class DemoCatalog
{
    /// <summary>左侧导航轨（与 WPF MainWindow.RailDefs 一致；「其它」经首页分类卡片 / 搜索进入）。</summary>
    public static readonly (string Key, string Title, Symbol Icon)[] RailDefs =
    [
        ("Home", "首页", Symbol.Home),
        ("基础", "基础", Symbol.Keyboard),
        ("表面", "表面", Symbol.Programs),
        ("列表", "列表", Symbol.List),
        ("导航", "导航", Symbol.Menu),
        ("反馈", "反馈", Symbol.Message),
        ("图标", "图标", Symbol.Placeholder),
        ("Shell", "Shell", Symbol.Computer)
    ];

    public static IReadOnlyList<DemoPageInfo> All { get; } = Create()
        .OrderBy(p => p.Category, StringComparer.Ordinal)
        .ThenBy(p => p.Order)
        .ThenBy(p => p.Title, StringComparer.Ordinal)
        .ToList();

    public static Symbol ResolveIcon(DemoPageInfo info) => info.Icon ?? info.Category switch
    {
        "基础" => Symbol.Keyboard,
        "表面" => Symbol.Programs,
        "列表" => Symbol.List,
        "导航" => Symbol.Menu,
        "反馈" => Symbol.Message,
        "图标" => Symbol.Placeholder,
        "Shell" => Symbol.Computer,
        _ => Symbol.Home
    };

    private static IEnumerable<DemoPageInfo> Create()
    {
        // 基础
        yield return new("Button", "基础", 10, Symbol.Add, BasicDemos.Button);
        yield return new("TextBlock", "基础", 15, null, BasicDemos.TextBlock);
        yield return new("TextBox", "基础", 20, null, BasicDemos.TextBox);
        yield return new("PasswordBox", "基础", 30, null, BasicDemos.PasswordBox);
        yield return new("NumberBox", "基础", 40, null, BasicDemos.NumberBox);
        yield return new("ToggleSwitch", "基础", 50, null, BasicDemos.ToggleSwitch);
        yield return new("HyperlinkButton", "基础", 60, null, BasicDemos.HyperlinkButton);
        yield return new("ToolBar", "基础", 65, null, BasicDemos.ToolBar);
        yield return new("CheckBox", "基础", 70, null, BasicDemos.CheckBox);
        yield return new("DropDownButton", "基础", 70, null, BasicDemos.DropDownButton);
        yield return new("SplitButton", "基础", 75, null, BasicDemos.SplitButton);
        yield return new("ComboBox", "基础", 80, null, BasicDemos.ComboBox);
        yield return new("Anchor", "基础", 80, null, BasicDemos.Anchor);
        yield return new("AutoSuggestBox", "基础", 85, null, BasicDemos.AutoSuggestBox);
        yield return new("CalendarDatePicker", "基础", 90, null, BasicDemos.CalendarDatePicker);
        yield return new("TimePicker", "基础", 95, null, BasicDemos.TimePicker);
        yield return new("RichTextBox", "基础", 100, null, BasicDemos.RichTextBox);

        // 表面
        yield return new("Card", "表面", 10, null, SurfaceDemos.Card);
        yield return new("CardControl", "表面", 20, null, SurfaceDemos.CardControl);
        yield return new("CardAction", "表面", 30, null, SurfaceDemos.CardAction);
        yield return new("CardExpander", "表面", 40, null, SurfaceDemos.CardExpander);
        yield return new("CardColor", "表面", 50, null, SurfaceDemos.CardColor);

        // 列表
        yield return new("ListBox", "列表", 5, null, ListDemos.ListBox);
        yield return new("ListView", "列表", 10, null, ListDemos.ListView);
        yield return new("GridView", "列表", 15, null, ListDemos.GridView);
        yield return new("DataGrid", "列表", 20, null, ListDemos.DataGrid);
        yield return new("TreeGrid", "列表", 30, null, ListDemos.TreeGrid);
        yield return new("TreeView", "列表", 55, null, ListDemos.TreeView);
        yield return new("VirtualizingWrapPanel", "列表", 70, null, ListDemos.VirtualizingWrapPanel);

        // 导航
        yield return new("NavigationView", "导航", 10, null, NavigationDemos.NavigationView);
        yield return new("BreadcrumbBar", "导航", 20, null, NavigationDemos.BreadcrumbBar);
        yield return new("CapsuleBreadcrumbBar", "导航", 22, null, NavigationDemos.CapsuleBreadcrumbBar);
        yield return new("PathBreadcrumbBar", "导航", 24, null, NavigationDemos.PathBreadcrumbBar);
        yield return new("TabView", "导航", 30, null, NavigationDemos.TabView);

        // 反馈
        yield return new("InfoBar", "反馈", 10, null, FeedbackDemos.InfoBar);
        yield return new("Snackbar", "反馈", 20, null, FeedbackDemos.Snackbar);
        yield return new("ProgressBar", "反馈", 25, null, FeedbackDemos.ProgressBar);
        yield return new("ProgressRing", "反馈", 30, null, FeedbackDemos.ProgressRing);
        yield return new("ContentDialog", "反馈", 40, null, FeedbackDemos.ContentDialog);
        yield return new("MessageBox", "反馈", 45, null, FeedbackDemos.MessageBox);
        yield return new("Badge", "反馈", 50, null, FeedbackDemos.Badge);
        yield return new("Flyout", "反馈", 55, null, FeedbackDemos.Flyout);
        yield return new("InfoBadge", "反馈", 55, null, FeedbackDemos.InfoBadge);
        yield return new("ThumbRate", "反馈", 60, null, FeedbackDemos.ThumbRate);
        yield return new("RatingControl", "反馈", 65, null, FeedbackDemos.RatingControl);

        // 图标
        yield return new("SymbolIcon", "图标", 10, null, ShellDemos.SymbolIcon);

        // Shell
        yield return new("TitleBar", "Shell", 10, null, ShellDemos.TitleBar);
        yield return new("FluentWindow", "Shell", 20, null, ShellDemos.FluentWindow);
        yield return new("ClientAreaBorder", "Shell", 30, null, ShellDemos.ClientAreaBorder);

        // 其它
        yield return new("Arc", "其它", 10, null, ShellDemos.Arc);
        yield return new("FontIcon", "其它", 20, null, ShellDemos.FontIcon);
        yield return new("ImageIcon", "其它", 30, null, ShellDemos.ImageIcon);
        yield return new("NotifyIcon", "其它", 40, null, ShellDemos.NotifyIcon);
    }
}
