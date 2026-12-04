using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Avalonia.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Navigation;
using FlyScreen.Ui.Typography;
using Fui = FlyScreen.Ui.Avalonia.Controls;

namespace FlyScreen.Ui.Gallery.Avalonia.Pages;

/// <summary>「导航」分类：NavigationView / BreadcrumbBar / CapsuleBreadcrumbBar / PathBreadcrumbBar / TabView。</summary>
internal static class NavigationDemos
{
    public static Control NavigationView()
    {
        var nav = DemoUi.WithBaseTheme(new Fui.NavigationView
        {
            PaneTitle = "Demo",
            Content = DemoUi.Body("Select an item"),
            Margin = new Thickness(16)
        }, typeof(ContentControl));

        var menu = new StackPanel { Spacing = 2, Margin = new Thickness(4, 0) };
        var paneTitle = new Fui.TextBlock
        {
            Text = nav.PaneTitle,
            FontTypography = FontTypography.BodyStrong,
            VerticalAlignment = VerticalAlignment.Center
        };

        Fui.NavigationViewItem Item(string name, Symbol icon)
        {
            var label = new Fui.TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
            var item = new Fui.NavigationViewItem
            {
                Content = DemoUi.Row(12, DemoUi.Icon(icon), label),
                Appearance = ControlAppearance.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 8),
                Tag = label
            };
            item.Click += (_, _) =>
            {
                if (ReferenceEquals(nav.SelectedItem, item)) return;
                foreach (var other in nav.MenuItems.OfType<Fui.NavigationViewItem>())
                {
                    other.IsSelected = ReferenceEquals(other, item);
                    other.Appearance = other.IsSelected ? ControlAppearance.Secondary : ControlAppearance.Transparent;
                }
                nav.SelectedItem = item;
                nav.NavigateContent(DemoUi.Body($"Selected: {name}"));
            };
            nav.MenuItems.Add(item);
            menu.Children.Add(item);
            return item;
        }

        Item("Home", Symbol.Home);
        Item("Settings", Symbol.Settings);

        var back = new Fui.Button
        {
            Icon = DemoUi.Icon(Symbol.ChevronLeft),
            Appearance = ControlAppearance.Transparent,
            Padding = new Thickness(8, 6),
            IsVisible = false
        };
        back.Click += (_, _) => nav.GoBack();
        var toggle = new Fui.Button
        {
            Icon = DemoUi.Icon(Symbol.Menu),
            Appearance = ControlAppearance.Transparent,
            Padding = new Thickness(8, 6)
        };
        toggle.Click += (_, _) => nav.IsPaneOpen = !nav.IsPaneOpen;

        var split = new SplitView
        {
            IsPaneOpen = nav.IsPaneOpen,
            DisplayMode = SplitViewDisplayMode.CompactInline,
            OpenPaneLength = 200,
            CompactPaneLength = 48,
            Content = nav
        };
        var paneHeader = DemoUi.Row(4, back, toggle, paneTitle);
        paneHeader.Margin = new Thickness(4);
        DockPanel.SetDock(paneHeader, Dock.Top);
        split.Pane = new DockPanel { Children = { paneHeader, menu } };
        split.Bind(SplitView.PaneBackgroundProperty, split.GetResourceObservable("LayerBrush"));

        void SyncPane()
        {
            split.DisplayMode = nav.PaneDisplayMode switch
            {
                Fui.NavigationViewPaneDisplayMode.LeftMinimal => SplitViewDisplayMode.Overlay,
                Fui.NavigationViewPaneDisplayMode.LeftCompact => SplitViewDisplayMode.CompactOverlay,
                _ => SplitViewDisplayMode.CompactInline
            };
            split.IsPaneOpen = nav.IsPaneOpen;
            foreach (var item in nav.MenuItems.OfType<Fui.NavigationViewItem>())
                if (item.Tag is Control label) label.IsVisible = split.IsPaneOpen;
            paneTitle.IsVisible = split.IsPaneOpen;
        }

        nav.PropertyChanged += (_, e) =>
        {
            if (e.Property == Fui.NavigationView.CanGoBackProperty) back.IsVisible = nav.CanGoBack;
            else if (e.Property == Fui.NavigationView.IsPaneOpenProperty || e.Property == Fui.NavigationView.PaneDisplayModeProperty) SyncPane();
            else if (e.Property == Fui.NavigationView.PaneTitleProperty) paneTitle.Text = nav.PaneTitle;
        };
        split.PaneClosed += (_, _) => nav.IsPaneOpen = false;
        SyncPane();

        var host = DemoUi.Surface(split, 8);
        host.Width = 560;
        host.Height = 360;
        host.ClipToBounds = true;

        return DemoUi.Build(
            host,
            DemoUi.Stack(
                DemoUi.BoundCheck("IsPaneOpen", nav, Fui.NavigationView.IsPaneOpenProperty, 0),
                DemoUi.Label("PaneDisplayMode", 12),
                DemoUi.EnumCombo(nav.PaneDisplayMode, m => nav.PaneDisplayMode = m, 200),
                DemoUi.Label("PaneTitle", 12),
                DemoUi.TextEditor(nav.PaneTitle, t => nav.PaneTitle = t, 200),
                DemoUi.Hint("切换菜单项会通过 NavigateContent 入栈；CanGoBack 时显示返回。", 8)),
            () => $$"""
                    <ui:NavigationView PaneTitle="{{nav.PaneTitle}}" PaneDisplayMode="{{nav.PaneDisplayMode}}" IsPaneOpen="{{nav.IsPaneOpen}}">
                      <ui:NavigationView.MenuItems>
                        <ui:NavigationViewItem Content="Home" Icon="{ui:SymbolIcon Symbol=Home}"/>
                        <ui:NavigationViewItem Content="Settings" Icon="{ui:SymbolIcon Symbol=Settings}"/>
                      </ui:NavigationView.MenuItems>
                    </ui:NavigationView>
                    """,
            () => """
                  var nav = new NavigationView { PaneTitle = "Demo" };
                  nav.NavigateContent(page);
                  if (nav.CanGoBack) nav.GoBack();
                  """);
    }

    public static Control BreadcrumbBar()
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
                    Content = title,
                    Appearance = ControlAppearance.Transparent,
                    Padding = new Thickness(6, 2),
                    FontSize = 18
                });
        }

        bar.ItemClicked += (_, e) =>
        {
            log.Text = $"Clicked[{e.Index}]: {e.Item.Content}";
            while (bar.Items.Count > e.Index + 1)
                bar.Items.RemoveAt(bar.Items.Count - 1);
        };
        Reset();

        var reset = new Fui.Button { Content = "重置路径", Appearance = ControlAppearance.Secondary, Margin = new Thickness(0, 12, 0, 0) };
        reset.Click += (_, _) =>
        {
            Reset();
            log.Text = "";
        };

        return DemoUi.Build(
            DemoUi.Stack(bar, log),
            DemoUi.Stack(
                DemoUi.Hint("ItemClicked 含 Index；点击前段会截断后续项。"),
                DemoUi.Label("MaxDisplayedItems (0 = 全部)", 12),
                DemoUi.NumberEditor(0, 0, 10, v => bar.MaxDisplayedItems = (int)v, 1),
                reset),
            () => """
                  <ui:BreadcrumbBar>
                    <ui:BreadcrumbBarItem Content="Home"/>
                    <ui:BreadcrumbBarItem Content="Library"/>
                    <ui:BreadcrumbBarItem Content="Button"/>
                  </ui:BreadcrumbBar>
                  """,
            () => """
                  var bar = new BreadcrumbBar();
                  bar.Items.Add(new BreadcrumbBarItem { Content = "Home" });
                  bar.ItemClicked += (_, e) => Navigate(e.Index);
                  """);
    }

    public static Control CapsuleBreadcrumbBar()
    {
        var bar = new Fui.CapsuleBreadcrumbBar { HorizontalAlignment = HorizontalAlignment.Left };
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

        var reset = new Fui.Button { Content = "重置", Appearance = ControlAppearance.Secondary, Margin = new Thickness(0, 12, 0, 0) };
        reset.Click += (_, _) =>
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

    public static Control PathBreadcrumbBar()
    {
        var full = new List<PathBreadcrumbItem>
        {
            new() { Id = "docs", Title = "Documents" },
            new() { Id = "proj", Title = "Projects", ParentId = "docs" },
            new() { Id = "fly", Title = "FlyScreen", ParentId = "proj" },
            new() { Id = "src", Title = "src", ParentId = "fly" }
        };
        var path = full.ToList();
        var bar = new Fui.PathBreadcrumbBar { Width = 480 };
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

        var reset = new Fui.Button { Content = "重置路径", Appearance = ControlAppearance.Secondary, Margin = new Thickness(0, 12, 0, 0) };
        reset.Click += (_, _) =>
        {
            path = full.ToList();
            Apply();
            log.Text = "";
        };

        return DemoUi.Build(
            DemoUi.Stack(bar, log),
            DemoUi.Stack(DemoUi.Hint("自 FlyPathBreadcrumbBar 迁移：导航钮 + 地址栏；点击地址栏进入编辑，Enter 提交"), reset),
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

    public static Control TabView()
    {
        var tabs = DemoUi.WithBaseTheme(new Fui.TabView { Width = 520, Height = 280 }, typeof(TabControl));
        var log = DemoUi.Hint("", 8);
        var counter = 0;

        Fui.TabViewItem CreateTab(string header, string body, bool closable = true)
        {
            var item = DemoUi.WithBaseTheme(new Fui.TabViewItem { Content = DemoUi.Body(body, 12), IsClosable = closable }, typeof(TabItem));
            var close = new Fui.Button
            {
                Icon = DemoUi.Icon(Symbol.Close, 10),
                Appearance = ControlAppearance.Transparent,
                Padding = new Thickness(4),
                MinHeight = 20,
                IsVisible = closable
            };
            close.Click += (_, _) => item.RequestClose();
            item.Header = DemoUi.Row(6, new Fui.TextBlock { Text = header, VerticalAlignment = VerticalAlignment.Center }, close);
            return item;
        }

        tabs.TabAdding += (_, e) => e.TabItem = CreateTab($"新建 {++counter}", "通过 + 新增的页签。");
        tabs.TabClosing += (_, e) => log.Text = $"TabClosing: {tabs.Tabs.IndexOf(e.TabItem)}";
        tabs.Tabs.Add(CreateTab("概况", "第一个页签内容。"));
        tabs.Tabs.Add(CreateTab("详情", "第二个页签内容。"));
        tabs.Tabs.Add(CreateTab("固定", "不可关闭的页签。", closable: false));
        tabs.SelectedIndex = 0;
        counter = tabs.Tabs.Count;

        var add = new Fui.Button
        {
            Icon = DemoUi.Icon(Symbol.Add, 12),
            Appearance = ControlAppearance.Transparent,
            Padding = new Thickness(8, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        add.Click += (_, _) => tabs.AddTab();
        tabs.PropertyChanged += (_, e) =>
        {
            if (e.Property == Fui.TabView.CanAddTabsProperty) add.IsVisible = tabs.CanAddTabs;
        };

        return DemoUi.Build(
            DemoUi.Stack(new Panel { Children = { tabs, add } }, log),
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
                  tabs.Tabs.Add(new TabViewItem { Header = "概况", Content = "..." });
                  tabs.TabClosing += (_, e) => { /* e.Cancel = true 可阻止 */ };
                  """);
    }
}
