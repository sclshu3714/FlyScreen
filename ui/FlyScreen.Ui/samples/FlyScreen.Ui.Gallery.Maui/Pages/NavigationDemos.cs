using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Maui.Demo;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Navigation;
using Fui = FlyScreen.Ui.Maui.Controls;

namespace FlyScreen.Ui.Gallery.Maui.Pages;

/// <summary>「导航」分类：NavigationView / BreadcrumbBar / CapsuleBreadcrumbBar / PathBreadcrumbBar / TabView。</summary>
internal static class NavigationDemos
{
    public static View NavigationView()
    {
        var nav = new Fui.NavigationView { PaneTitle = "Demo", Content = DemoUi.Body("Select an item", 16) };

        void AddItem(string name, string glyph)
        {
            var item = new Fui.NavigationViewItem
            {
                Text = name,
                Appearance = ControlAppearance.Transparent,
                Icon = DemoUi.Glyph(glyph),
                HorizontalOptions = LayoutOptions.Fill,
                Margin = new Thickness(4, 0)
            };
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Fui.NavigationViewItem.IsSelected))
                    item.Icon = DemoUi.Glyph(glyph, item.IsSelected ? ThemeColors.Get("TextOnAccent", Colors.White) : null);
            };
            nav.MenuItems.Add(item);
        }

        AddItem("Home", "\uE80F");
        AddItem("Settings", "\uE713");
        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedItem is Fui.NavigationViewItem item)
                nav.NavigateContent(DemoUi.Body($"Selected: {item.Text}", 16));
        };

        var back = new Fui.Button
        {
            Icon = DemoUi.Glyph("\uE72B"),
            Appearance = ControlAppearance.Transparent,
            Padding = new Thickness(8, 6),
            IsEnabled = false
        };
        back.Clicked += (_, _) => nav.GoBack();
        var toggle = new Fui.Button { Icon = DemoUi.Glyph("\uE700"), Appearance = ControlAppearance.Transparent, Padding = new Thickness(8, 6) };
        toggle.Clicked += (_, _) => nav.IsPaneOpen = !nav.IsPaneOpen;
        nav.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Fui.NavigationView.CanGoBack))
                back.IsEnabled = nav.CanGoBack;
        };

        var shell = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
            Padding = 4
        };
        shell.Add(DemoUi.Row(4, back, toggle), 0, 0);
        shell.Add(nav, 0, 1);
        var host = DemoUi.Surface(shell, 8);
        host.WidthRequest = 560;
        host.HeightRequest = 360;

        return DemoUi.Build(
            host,
            DemoUi.Stack(
                DemoUi.BoundCheck("IsPaneOpen", nav, Fui.NavigationView.IsPaneOpenProperty, 0),
                DemoUi.Label("PaneDisplayMode", 12),
                DemoUi.EnumPicker(nav.PaneDisplayMode, m => nav.PaneDisplayMode = m, 200),
                DemoUi.Label("PaneTitle", 12),
                DemoUi.TextEditor(nav.PaneTitle, t => nav.PaneTitle = t, 200),
                DemoUi.Hint("切换菜单项会通过 NavigateContent 入栈；CanGoBack 时返回可用。", 8)),
            () => $$"""
                    <ui:NavigationView PaneTitle="{{nav.PaneTitle}}" PaneDisplayMode="{{nav.PaneDisplayMode}}" IsPaneOpen="{{nav.IsPaneOpen}}">
                      <ui:NavigationView.MenuItems>
                        <ui:NavigationViewItem Text="Home"/>
                        <ui:NavigationViewItem Text="Settings"/>
                      </ui:NavigationView.MenuItems>
                    </ui:NavigationView>
                    """,
            () => """
                  var nav = new NavigationView { PaneTitle = "Demo" };
                  nav.NavigateContent(page);
                  if (nav.CanGoBack) nav.GoBack();
                  """);
    }

    public static View BreadcrumbBar()
    {
        string[] initial = ["Home", "Library", "Button"];
        var bar = new Fui.BreadcrumbBar();
        var log = DemoUi.Hint("", 12);

        void Reset()
        {
            bar.Items.Clear();
            foreach (var title in initial)
                bar.Items.Add(new Fui.BreadcrumbBarItem
                {
                    Text = title,
                    Appearance = ControlAppearance.Transparent,
                    Padding = new Thickness(6, 2),
                    FontSize = 18
                });
        }

        bar.ItemClicked += (_, e) =>
        {
            log.Text = $"Clicked[{e.Index}]: {e.Item.Text}";
            while (bar.Items.Count > e.Index + 1)
                bar.Items.RemoveAt(bar.Items.Count - 1);
        };
        Reset();

        var reset = new Fui.Button { Text = "重置路径", Appearance = ControlAppearance.Secondary, Margin = new Thickness(0, 12, 0, 0), HorizontalOptions = LayoutOptions.Start };
        reset.Clicked += (_, _) =>
        {
            Reset();
            log.Text = "";
        };

        return DemoUi.Build(
            DemoUi.Stack(bar, log),
            DemoUi.Stack(
                DemoUi.Hint("ItemClicked 含 Index；点击前段会截断后续项。"),
                DemoUi.Label("MaxDisplayedItems (0 = 全部)", 12),
                DemoUi.NumberEditor(0, 0, 10, v => bar.MaxDisplayedItems = (int)v),
                reset),
            () => """
                  <ui:BreadcrumbBar>
                    <ui:BreadcrumbBarItem Text="Home"/>
                    <ui:BreadcrumbBarItem Text="Library"/>
                    <ui:BreadcrumbBarItem Text="Button"/>
                  </ui:BreadcrumbBar>
                  """,
            () => """
                  var bar = new BreadcrumbBar();
                  bar.Items.Add(new BreadcrumbBarItem { Text = "Home" });
                  bar.ItemClicked += (_, e) => Navigate(e.Index);
                  """);
    }

    public static View CapsuleBreadcrumbBar()
    {
        var bar = new Fui.CapsuleBreadcrumbBar();
        var log = DemoUi.Hint("", 12);

        void Reset() => bar.SetItems(
        [
            new CapsuleBreadcrumbSegment { Id = "net", Title = "网络" },
            new CapsuleBreadcrumbSegment { Id = "pc", Title = "本机" },
            new CapsuleBreadcrumbSegment { Id = "tools", Title = "工具", IsActive = true, ShowClose = true }
        ]);

        bar.SegmentClicked += (_, e) => log.Text = $"点击: {e.Segment.Title}";
        bar.SegmentCloseClicked += (_, e) =>
        {
            log.Text = $"关闭: {e.Segment.Title}";
            bar.Items.Remove(e.Segment);
        };
        Reset();

        var reset = new Fui.Button { Text = "重置", Appearance = ControlAppearance.Secondary, Margin = new Thickness(0, 12, 0, 0), HorizontalOptions = LayoutOptions.Start };
        reset.Clicked += (_, _) =>
        {
            Reset();
            log.Text = "";
        };

        return DemoUi.Build(
            DemoUi.Stack(bar, log),
            DemoUi.Stack(DemoUi.Hint("自 FlyBreadcrumbBar 迁移：胶囊段 + Chevron；激活态 Accent；可 ShowClose"), reset),
            () => """
                  bar.SetItems(new[] {
                    new CapsuleBreadcrumbSegment { Id="a", Title="网络" },
                    new CapsuleBreadcrumbSegment { Id="b", Title="工具", IsActive=true, ShowClose=true }
                  });
                  """,
            () => """
                  var bar = new CapsuleBreadcrumbBar();
                  bar.SegmentClicked += (_, e) => { /* e.Segment */ };
                  bar.SegmentCloseClicked += (_, e) => { /* 关闭 */ };
                  """);
    }

    public static View PathBreadcrumbBar()
    {
        var full = new List<PathBreadcrumbItem>
        {
            new() { Id = "docs", Title = "Documents" },
            new() { Id = "proj", Title = "Projects", ParentId = "docs" },
            new() { Id = "fly", Title = "FlyScreen", ParentId = "proj" },
            new() { Id = "src", Title = "src", ParentId = "fly" }
        };
        var path = full.ToList();
        var bar = new Fui.PathBreadcrumbBar { WidthRequest = 480 };
        var log = DemoUi.Hint("", 12);

        void Apply()
        {
            bar.SetItems(path.ToList());
            bar.SetNavState(canBack: true, canForward: false, canUp: path.Count > 0);
        }

        bar.SetNavTips("后退", "前进", "上一级", "刷新");
        bar.SegmentClicked += (_, e) =>
        {
            log.Text = $"段: {e.Item.Title} ({e.Item.Id})";
            var index = path.IndexOf(e.Item);
            if (index >= 0) path.RemoveRange(index + 1, path.Count - index - 1);
            Apply();
        };
        bar.UpClicked += (_, _) =>
        {
            if (path.Count == 0) return;
            path.RemoveAt(path.Count - 1);
            log.Text = "上一级";
            Apply();
        };
        bar.BackClicked += (_, _) => log.Text = "后退";
        bar.RefreshClicked += (_, _) => log.Text = "刷新";
        bar.PathCommitted += (_, e) => log.Text = $"提交路径: {e.Path}";
        Apply();

        var reset = new Fui.Button { Text = "重置路径", Appearance = ControlAppearance.Secondary, Margin = new Thickness(0, 12, 0, 0), HorizontalOptions = LayoutOptions.Start };
        reset.Clicked += (_, _) =>
        {
            path = full.ToList();
            Apply();
            log.Text = "";
        };

        return DemoUi.Build(
            DemoUi.Stack(bar, log),
            DemoUi.Stack(DemoUi.Hint("自 FlyPathBreadcrumbBar 迁移：导航钮 + 地址栏；点击地址栏进入编辑，回车提交"), reset),
            () => """
                  <ui:PathBreadcrumbBar/>
                  <!-- SetItems / SiblingProvider / SetNavState -->
                  """,
            () => """
                  var bar = new PathBreadcrumbBar();
                  bar.SetItems(items);
                  bar.SetNavState(canBack: true, canForward: false, canUp: true);
                  bar.PathCommitted += (_, e) => Open(e.Path);
                  """);
    }

    public static View TabView()
    {
        var tabs = new Fui.TabView { WidthRequest = 520, HeightRequest = 280 };
        var log = DemoUi.Hint("", 8);
        Fui.TabViewItem Tab(string header, string body, bool closable = true) =>
            new() { Header = header, Content = DemoUi.Body(body, 12), IsClosable = closable };

        tabs.TabClosing += (_, e) => log.Text = $"TabClosing: {e.TabItem.Header}";
        tabs.Tabs.Add(Tab("概况", "第一个页签内容。"));
        tabs.Tabs.Add(Tab("详情", "第二个页签内容。"));
        tabs.Tabs.Add(Tab("固定", "不可关闭的页签。", closable: false));
        var counter = tabs.Tabs.Count;

        var add = new Fui.Button
        {
            Icon = DemoUi.Glyph("\uE710", size: 12),
            Appearance = ControlAppearance.Transparent,
            Padding = new Thickness(8, 6),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start
        };
        add.Clicked += (_, _) => tabs.AddTab(DemoUi.Body("通过 + 新增的页签。", 12), $"新建 {++counter}");
        tabs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Fui.TabView.CanAddTabs))
                add.IsVisible = tabs.CanAddTabs;
        };

        return DemoUi.Build(
            DemoUi.Stack(new Grid { Children = { tabs, add } }, log),
            DemoUi.Stack(
                DemoUi.Hint("投影播放器向日葵式 Tab：页签可关闭；+ 新增。"),
                DemoUi.BoundCheck("CanAddTabs", tabs, Fui.TabView.CanAddTabsProperty, 12)),
            () => $"""
                   <ui:TabView CanAddTabs="{tabs.CanAddTabs}">
                     <ui:TabViewItem Header="概况">...</ui:TabViewItem>
                     <ui:TabViewItem Header="固定" IsClosable="False">...</ui:TabViewItem>
                   </ui:TabView>
                   """,
            () => """
                  var tabs = new TabView { CanAddTabs = true };
                  tabs.Tabs.Add(new TabViewItem { Header = "概况", Content = view });
                  tabs.TabClosing += (_, e) => { /* e.Cancel = true 可阻止 */ };
                  """);
    }
}
