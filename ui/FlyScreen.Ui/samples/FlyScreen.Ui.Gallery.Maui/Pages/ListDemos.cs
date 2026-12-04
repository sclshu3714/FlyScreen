using System.Collections;
using FlyScreen.Ui.Gallery.Maui.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Microsoft.Maui.Controls.Shapes;
using Fui = FlyScreen.Ui.Maui.Controls;

namespace FlyScreen.Ui.Gallery.Maui.Pages;

/// <summary>「列表」分类，内容与 WPF SimpleDemoPages 的 ListBox / ListView / GridView / DataGrid / TreeGrid / TreeView 一致。</summary>
internal static class ListDemos
{
    public static View ListBox()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"Item {i:00}").ToArray();
        var list = new Fui.ListBox { WidthRequest = 240, HeightRequest = 280, ItemsSource = names };
        var small = new Fui.ListBox
        {
            WidthRequest = 240,
            HeightRequest = 280,
            ItemsSource = names,
            Size = FlyScreen.Ui.Controls.ListBoxSize.Small
        };

        return DemoUi.Build(
            DemoUi.Row(16, list, small),
            DemoUi.Stack(
                DemoUi.Hint("ListBox 对标 HandyControl：圆角项、项间距、Accent 选中；色板用主题资源。"),
                DemoUi.Hint("右侧为 FlyListBox.Small。", 8),
                DemoUi.Check("允许多选", false, on =>
                {
                    var mode = on ? SelectionMode.Multiple : SelectionMode.Single;
                    list.SelectionMode = mode;
                    small.SelectionMode = mode;
                })),
            () => """
                  <ui:ListBox ItemsSource="{Binding}" WidthRequest="240" HeightRequest="280"/>
                  <ui:ListBox Size="Small" ItemsSource="{Binding}"/>
                  """,
            () => """
                  var list = new ListBox { ItemsSource = names };
                  var small = new ListBox { ItemsSource = names, Size = ListBoxSize.Small };
                  """);
    }

    public static View ListView()
    {
        var data = Enumerable.Range(1, 20).Select(i => new ListRow(
            i, $"Name{i:00}", i % 2 == 0 ? "HandyControl style" : "Card row")).ToArray();

        var list = new Fui.ListView { WidthRequest = 520, HeightRequest = 360, ItemsSource = data };
        AddColumns(list, ("Index", 80, "Index"), ("Name", 140, "Name"), ("Remark", 220, "Remark"));

        var small = new Fui.ListView
        {
            WidthRequest = 520,
            HeightRequest = 180,
            Margin = new Thickness(0, 16, 0, 0),
            ItemsSource = data,
            Size = FlyScreen.Ui.Controls.ListBoxSize.Small
        };
        AddColumns(small, ("Index", 80, "Index"), ("Name", 140, "Name"), ("Remark", 220, "Remark"));

        return DemoUi.Build(
            DemoUi.Stack(list, small),
            "严格 HandyControl ListView：圆角卡片行、项间距、Accent 选中、透明表头；下方 Small。",
            () => """
                  <ui:ListView ItemsSource="{Binding}">
                    <ui:ListView.Columns>
                      <ui:GridViewColumn Header="Index" Width="80" DisplayMember="Index"/>
                      <ui:GridViewColumn Header="Name" Width="140" DisplayMember="Name"/>
                    </ui:ListView.Columns>
                  </ui:ListView>
                  """,
            () => """
                  var list = new ListView { ItemsSource = data };
                  list.Columns.Add(new GridViewColumn { Header = "Index", Width = 80, DisplayMember = "Index" });
                  """);
    }

    public static View GridView()
    {
        var items = Enumerable.Range(1, 24).Select(i => new PersonRow(
            $"Name{i:00}",
            $"Last{i:00}",
            i % 2 == 0 ? "Engineer" : "Designer",
            $"{1980 + (i % 40)}",
            i % 3 == 0 ? "UI" : "Data")).ToArray();

        var list = new Fui.ListView { WidthRequest = 560, HeightRequest = 360, ItemsSource = items };
        AddColumns(list, ("First", 100, "First"), ("Last", 120, "Last"), ("Title", 160, "Title"),
            ("Year", 100, "Year"), ("Field", 120, "Field"));

        return DemoUi.Build(
            list,
            "HandyControl：GridView 挂在 ListView 上，行仍有分割线。",
            () => """
                  <ui:ListView>
                    <ui:ListView.Columns>
                      <ui:GridViewColumn .../>
                    </ui:ListView.Columns>
                  </ui:ListView>
                  """,
            () => """
                  var list = new ListView { ItemsSource = items };
                  list.Columns.Add(new GridViewColumn { ... });
                  """);
    }

    public static View DataGrid()
    {
        var rows = Enumerable.Range(1, 24).Select(i => new DemoRow(
            $"控件{i:00}",
            i % 2 == 0 ? "列表" : "基础",
            i % 3 == 0 ? "Data" : "Input",
            i % 4 == 0 ? "Stable" : "Preview",
            (i * 13) % 100,
            i % 2 == 0)).ToArray();

        var grid = new Fui.DataGrid { WidthRequest = 640, HeightRequest = 360, ShowRowNumber = true, ItemsSource = rows };
        grid.Columns.Add(new Fui.DataGridColumn { Header = "控件", Binding = nameof(DemoRow.Name), Width = 110 });
        grid.Columns.Add(new Fui.DataGridColumn { Header = "分类", Binding = nameof(DemoRow.Category), Width = 90 });
        grid.Columns.Add(new Fui.DataGridColumn { Header = "分组", Binding = nameof(DemoRow.Group), Width = 100 });
        grid.Columns.Add(new Fui.DataGridColumn { Header = "阶段", Binding = nameof(DemoRow.Stage), Width = 90 });
        grid.Columns.Add(new Fui.DataGridColumn { Header = "进度", Binding = nameof(DemoRow.Score), Width = 70 });
        grid.Columns.Add(new Fui.DataGridColumn
        {
            Header = "就绪",
            Binding = nameof(DemoRow.Ready),
            Width = 70,
            Kind = Fui.DataGridColumnKind.CheckBox
        });

        return DemoUi.Build(
            grid,
            DemoUi.Stack(
                DemoUi.Hint("严格 HandyControl DataGrid：表头区分、行分割线、行号（ShowRowNumber）。"),
                DemoUi.BoundCheck("ShowRowNumber", grid, Fui.DataGrid.ShowRowNumberProperty, 12)),
            () => $"""<ui:DataGrid ShowRowNumber="{grid.ShowRowNumber}"/>""",
            () => """grid.ShowRowNumber = true;""");
    }

    public static View TreeGrid()
    {
        var tree = new Fui.TreeGrid { WidthRequest = 680, HeightRequest = 360 };
        tree.Headers.Add(new Fui.TreeGridHeader { Title = "类型", Group = "type", Width = 120 });
        tree.Headers.Add(new Fui.TreeGridHeader { Title = "负责人", Group = "owner", Width = 120 });
        tree.Headers.Add(new Fui.TreeGridHeader { Title = "进度", Group = "progress", Width = 100 });
        tree.Headers.Add(new Fui.TreeGridHeader { Title = "状态", Group = "status", Width = 100 });

        static Hashtable V(string type, string owner, string progress, string status) => new()
        {
            ["type"] = type,
            ["owner"] = owner,
            ["progress"] = progress,
            ["status"] = status
        };

        var root = new Fui.TreeGridItem { Header = "FlyScreen.Ui", IsExpanded = true, Values = V("Solution", "Team", "80%", "Active") };
        var controls = new Fui.TreeGridItem { Header = "Controls", IsExpanded = true, Values = V("Folder", "UI", "60%", "WIP") };
        controls.Items.Add(new Fui.TreeGridItem { Header = "ListView", Values = V("Control", "A", "100%", "Done") });
        controls.Items.Add(new Fui.TreeGridItem { Header = "DataGrid", Values = V("Control", "A", "100%", "Done") });
        root.Items.Add(controls);
        var themes = new Fui.TreeGridItem { Header = "Themes", Values = V("Folder", "UI", "90%", "Active") };
        themes.Items.Add(new Fui.TreeGridItem { Header = "Light", Values = V("Theme", "C", "100%", "Done") });
        themes.Items.Add(new Fui.TreeGridItem { Header = "Dark", Values = V("Theme", "C", "100%", "Done") });
        root.Items.Add(themes);
        tree.Items.Add(root);

        return DemoUi.Build(
            tree,
            "HC 无 TreeGrid；视觉对标表头区分 + 行分割线。",
            () => """
                  <ui:TreeGrid>
                    <ui:TreeGridItem Header="Root" IsExpanded="True"/>
                  </ui:TreeGrid>
                  """,
            () => """var tree = new TreeGrid();""");
    }

    public static View TreeView()
    {
        var tree = new Fui.TreeView { WidthRequest = 280, HeightRequest = 280 };
        var root = new Fui.TreeViewItem { Header = "控件", Icon = Symbol.Home, IsExpanded = true };
        root.Items.Add(new Fui.TreeViewItem { Header = "Button", Icon = Symbol.Home });
        root.Items.Add(new Fui.TreeViewItem { Header = "ProgressBar", Icon = Symbol.Settings });
        var child = new Fui.TreeViewItem { Header = "列表", IsExpanded = true };
        child.Items.Add(new Fui.TreeViewItem { Header = "ListView" });
        child.Items.Add(new Fui.TreeViewItem { Header = "DataGrid" });
        root.Items.Add(child);
        tree.Items.Add(root);

        var small = new Fui.TreeView { WidthRequest = 280, HeightRequest = 160, Margin = new Thickness(0, 16, 0, 0), IsSmall = true };
        var sRoot = new Fui.TreeViewItem { Header = "Small", IsExpanded = true };
        sRoot.Items.Add(new Fui.TreeViewItem { Header = "Item A" });
        sRoot.Items.Add(new Fui.TreeViewItem { Header = "Item B" });
        small.Items.Add(sRoot);

        return DemoUi.Build(
            DemoUi.Stack(tree, small),
            "严格 HandyControl TreeView：层级缩进、展开、Accent 选中；下方 Small。Icon 为本地扩展。",
            () => """
                  <ui:TreeView>
                    <ui:TreeViewItem Header="控件" IsExpanded="True"/>
                  </ui:TreeView>
                  """,
            () => """var tree = new TreeView();""");
    }

    public static View VirtualizingWrapPanel()
    {
        var palette = new[]
        {
            ("#3B82F6", "Blue"), ("#10B981", "Green"), ("#F59E0B", "Amber"),
            ("#EF4444", "Red"), ("#8B5CF6", "Violet"), ("#06B6D4", "Cyan"),
            ("#EC4899", "Pink"), ("#84CC16", "Lime")
        };
        var panel = new Fui.VirtualizingWrapPanel { ItemWidth = 84, ItemHeight = 56 };
        for (var i = 1; i <= 80; i++)
        {
            var (hex, name) = palette[(i - 1) % palette.Length];
            panel.Children.Add(new Border
            {
                Margin = 4,
                Padding = new Thickness(8, 6),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                BackgroundColor = Color.FromArgb(hex),
                Content = new VerticalStackLayout
                {
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        new Fui.TextBlock { Text = $"#{i:00}", FontTypography = FontTypography.BodyStrong, TextColor = Colors.White },
                        new Fui.TextBlock { Text = name, FontTypography = FontTypography.Caption, TextColor = Color.FromArgb("#CCFFFFFF") }
                    }
                }
            });
        }

        var host = DemoUi.Surface(new ScrollView { Content = panel, Padding = 4 }, 8);
        host.WidthRequest = 360;
        host.HeightRequest = 260;

        return DemoUi.Build(
            host,
            DemoUi.Stack(
                DemoUi.Hint("作 ListBox/ItemsControl 的 ItemsPanel：固定单元换行，滚动只生成可视项。"),
                DemoUi.Hint("演示 80 个色块；MAUI 端基于 FlexLayout 换行。", 8)),
            () => """
                  <ScrollView>
                    <ui:VirtualizingWrapPanel ItemWidth="84" ItemHeight="56">
                      <!-- items -->
                    </ui:VirtualizingWrapPanel>
                  </ScrollView>
                  """,
            () => """
                  var panel = new VirtualizingWrapPanel { ItemWidth = 84, ItemHeight = 56 };
                  foreach (var item in items) panel.Children.Add(CreateTile(item));
                  """);
    }

    private static void AddColumns(Fui.ListView list, params (string Header, double Width, string Member)[] columns)
    {
        foreach (var (header, width, member) in columns)
            list.Columns.Add(new Fui.GridViewColumn { Header = header, Width = width, DisplayMember = member });
    }

    private sealed record ListRow(int Index, string Name, string Remark);

    private sealed record PersonRow(string First, string Last, string Title, string Year, string Field);

    private sealed record DemoRow(string Name, string Category, string Group, string Stage, int Score, bool Ready);
}
