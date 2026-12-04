using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Avalonia.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = FlyScreen.Ui.Avalonia.Controls;

namespace FlyScreen.Ui.Gallery.Avalonia.Pages;

/// <summary>「基础」分类，对标 WPF ButtonPage + SimpleDemoPages。</summary>
internal static class BasicDemos
{
    public static Control Button()
    {
        var demo = new Fui.Button
        {
            Content = "Hello World",
            Appearance = ControlAppearance.Primary,
            Icon = DemoUi.Icon(Symbol.Save)
        };
        var log = DemoUi.Hint("", 16);
        log.HorizontalAlignment = HorizontalAlignment.Center;
        var clicks = 0;
        demo.Click += (_, _) => log.Text = $"Clicked {++clicks}";

        return DemoUi.Build(
            DemoUi.Stack(demo, log),
            DemoUi.Stack(
                DemoUi.Label("Content"),
                DemoUi.TextEditor("Hello World", t => demo.Content = t),
                DemoUi.Label("Appearance", 12),
                DemoUi.EnumCombo(ControlAppearance.Primary, a => demo.Appearance = a),
                DemoUi.BoundCheck("IsEnabled", demo, InputElement.IsEnabledProperty, 12),
                DemoUi.Check("Show Icon", true, on => demo.Icon = on ? DemoUi.Icon(Symbol.Save) : null),
                DemoUi.BoundCheck("Show Content", demo, Fui.Button.ShowContentProperty)),
            () => $$"""
                    <ui:Button Content="{{demo.Content}}"
                               Appearance="{{demo.Appearance}}"
                               IsEnabled="{{demo.IsEnabled}}"
                               ShowContent="{{demo.ShowContent}}"
                               Icon="{ui:SymbolIcon Symbol=Save}" />
                    """,
            () => $$"""
                    var button = new Button
                    {
                        Content = "Hello World",
                        Appearance = ControlAppearance.{{demo.Appearance}},
                        ShowContent = {{(demo.ShowContent ? "true" : "false")}},
                        Icon = new SymbolIcon { Symbol = Symbol.Save }
                    };
                    """);
    }

    public static Control TextBlock()
    {
        var block = new Fui.TextBlock { Text = "FlyScreen.Ui Typography", FontTypography = FontTypography.Subtitle };
        return DemoUi.Build(
            block,
            DemoUi.Stack(
                DemoUi.Label("FontTypography"),
                DemoUi.EnumCombo(FontTypography.Subtitle, t => block.FontTypography = t)),
            () => $"""<ui:TextBlock Text="FlyScreen.Ui Typography" FontTypography="{block.FontTypography}" />""",
            () => """var block = new TextBlock { Text = "...", FontTypography = FontTypography.Subtitle };""");
    }

    public static Control TextBox()
    {
        var box = new Fui.TextBox { Width = 280, PlaceholderText = "Type here..." };
        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Label("PlaceholderText"),
                DemoUi.TextEditor(box.PlaceholderText, t => box.PlaceholderText = t),
                DemoUi.BoundCheck("IsEnabled", box, InputElement.IsEnabledProperty, 12)),
            () => $"""
                   <ui:TextBox PlaceholderText="{box.PlaceholderText}"
                               Text="{box.Text}"
                               IsEnabled="{box.IsEnabled}" />
                   """,
            () => """var box = new TextBox { PlaceholderText = "Type here..." };""");
    }

    public static Control PasswordBox()
    {
        var box = new Fui.PasswordBox { Width = 280, PlaceholderText = "Password" };
        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Label("PlaceholderText"),
                DemoUi.TextEditor(box.PlaceholderText, t => box.PlaceholderText = t),
                DemoUi.BoundCheck("RevealButtonEnabled", box, Fui.PasswordBox.RevealButtonEnabledProperty, 12),
                DemoUi.BoundCheck("IsPasswordRevealed", box, Fui.PasswordBox.IsPasswordRevealedProperty)),
            () => $$"""
                    <ui:PasswordBox PlaceholderText="{{box.PlaceholderText}}"
                                    RevealButtonEnabled="{{box.RevealButtonEnabled}}" />
                    """,
            () => """
                  var box = new PasswordBox
                  {
                      PlaceholderText = "Password",
                      RevealButtonEnabled = true
                  };
                  """);
    }

    public static Control NumberBox()
    {
        var box = new Fui.NumberBox
        {
            Width = 200,
            Value = 10,
            Minimum = 0,
            Maximum = 100,
            FormatString = "0.0"
        };
        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Hint("Value / Min / Max / FormatString"),
                DemoUi.BoundCheck("SpinButtonVisible", box, Fui.NumberBox.SpinButtonVisibleProperty, 12)),
            () => $"""<ui:NumberBox Value="{box.Value}" Minimum="0" Maximum="100" FormatString="0.0" />""",
            () => """var box = new NumberBox { Value = 10, Minimum = 0, Maximum = 100, FormatString = "0.0" };""");
    }

    public static Control ToggleSwitch()
    {
        var toggle = new Fui.ToggleSwitch { Content = "Wi-Fi", IsChecked = true };
        return DemoUi.Build(
            toggle,
            DemoUi.Stack(DemoUi.BoundCheck("IsChecked", toggle, Fui.ToggleSwitch.IsCheckedProperty, 0)),
            () => $"""<ui:ToggleSwitch Content="Wi-Fi" IsChecked="{toggle.IsChecked}" />""",
            () => """var toggle = new ToggleSwitch { Content = "Wi-Fi", IsChecked = true };""");
    }

    public static Control HyperlinkButton()
    {
        var link = new Fui.HyperlinkButton
        {
            Content = "Open documentation",
            NavigateUri = new Uri("https://github.com/lepoco/wpfui")
        };
        return DemoUi.Build(
            link,
            DemoUi.Hint("Click opens NavigateUri"),
            () => """
                  <ui:HyperlinkButton Content="Open documentation"
                                      NavigateUri="https://github.com/lepoco/wpfui" />
                  """,
            () => """
                  var link = new HyperlinkButton {
                      Content = "Open documentation",
                      NavigateUri = new Uri("https://github.com/lepoco/wpfui")
                  };
                  """);
    }

    public static Control ToolBar()
    {
        var bar = new Fui.ToolBar
        {
            Width = 420,
            DisplayMode = Fui.ToolBarDisplayMode.Auto,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        void Add(string header, Symbol symbol, Fui.ToolBarItemDock dock) =>
            bar.Items.Add(new Fui.ToolBarItem { Header = header, Icon = DemoUi.Icon(symbol), Dock = dock });
        Add("主页", Symbol.Home, Fui.ToolBarItemDock.Left);
        Add("搜索", Symbol.Search, Fui.ToolBarItemDock.Left);
        Add("新建", Symbol.Add, Fui.ToolBarItemDock.Left);
        Add("保存", Symbol.Save, Fui.ToolBarItemDock.Left);
        Add("设置", Symbol.Settings, Fui.ToolBarItemDock.Right);
        Add("更多设置", Symbol.More, Fui.ToolBarItemDock.Right);

        return DemoUi.Build(
            bar,
            DemoUi.Stack(
                DemoUi.Hint("Auto：很宽时图标+文字；显示不全时隐藏文字只留图标；图标仍不全时加入「更多」（菜单内图标+文字）。"),
                DemoUi.Label("DisplayMode", 8),
                DemoUi.EnumCombo(bar.DisplayMode, m => bar.DisplayMode = m, 180),
                DemoUi.Label("Width", 8),
                DemoUi.NumberEditor(bar.Width, 180, 720, v => bar.Width = v, 20)),
            () => """
                  <ui:ToolBar DisplayMode="Auto">
                    <ui:ToolBarItem Header="主页" Dock="Left" Icon="{ui:SymbolIcon Symbol=Home}"/>
                    <ui:ToolBarItem Header="设置" Dock="Right" Icon="{ui:SymbolIcon Symbol=Settings}"/>
                  </ui:ToolBar>
                  """,
            () => """
                  var bar = new ToolBar { DisplayMode = ToolBarDisplayMode.Auto };
                  bar.Items.Add(new ToolBarItem { Header = "主页", Dock = ToolBarItemDock.Left, Icon = new SymbolIcon { Symbol = Symbol.Home } });
                  """);
    }

    public static Control CheckBox()
    {
        var box = new Fui.CheckBox { Content = "Enable feature", IsChecked = true };
        return DemoUi.Build(
            box,
            DemoUi.Stack(DemoUi.BoundCheck("IsChecked", box, Fui.CheckBox.IsCheckedProperty, 0)),
            () => $"""<ui:CheckBox Content="Enable feature" IsChecked="{box.IsChecked}" />""",
            () => """var box = new CheckBox { Content = "Enable feature", IsChecked = true };""");
    }

    public static Control DropDownButton()
    {
        var log = DemoUi.Hint("", 12);
        var btn = new Fui.DropDownButton { Content = "操作", Appearance = ControlAppearance.Secondary };
        btn.Flyout = Menu(log, ("复制", Symbol.Copy), ("粘贴", Symbol.Paste));
        return DemoUi.Build(
            DemoUi.Stack(btn, log),
            DemoUi.Stack(
                DemoUi.Hint("Flyout = ContextMenu"),
                DemoUi.BoundCheck("IsDropDownOpen", btn, Fui.DropDownButton.IsDropDownOpenProperty, 12)),
            () => """
                  <ui:DropDownButton Content="操作">
                    <ui:DropDownButton.Flyout>
                      <ContextMenu>...</ContextMenu>
                    </ui:DropDownButton.Flyout>
                  </ui:DropDownButton>
                  """,
            () => """var btn = new DropDownButton { Content = "操作", Flyout = menu };""");
    }

    public static Control SplitButton()
    {
        var log = DemoUi.Hint("点击主区触发主操作；点右侧展开菜单。", 12);
        var btn = new Fui.SplitButton { Content = "保存", CornerRadius = new CornerRadius(6, 0, 0, 6) };
        btn.Flyout = Menu(log, ("另存为…", Symbol.Save), ("导出…", Symbol.Share));
        btn.Click += (_, _) => log.Text = "主按钮：保存";
        var arrow = new Fui.Button
        {
            Icon = DemoUi.Icon(Symbol.ChevronDown, 12),
            Padding = new Thickness(8, 6),
            CornerRadius = new CornerRadius(0, 6, 6, 0),
            Margin = new Thickness(1, 0, 0, 0)
        };
        arrow.Click += (_, _) => btn.ToggleDropDown();

        return DemoUi.Build(
            DemoUi.Stack(DemoUi.Row(0, btn, arrow), log),
            DemoUi.Stack(DemoUi.Hint("主按钮点击 + 右侧下拉（需设置 Flyout）")),
            () => """
                  <ui:SplitButton Content="保存">
                    <ui:SplitButton.Flyout>
                      <ContextMenu>
                        <MenuItem Header="另存为…"/>
                        <MenuItem Header="导出…"/>
                      </ContextMenu>
                    </ui:SplitButton.Flyout>
                  </ui:SplitButton>
                  """,
            () => """
                  var btn = new SplitButton { Content = "保存" };
                  btn.Flyout = new ContextMenu { Items = { new MenuItem { Header = "另存为…" } } };
                  btn.ToggleDropDown();
                  """);
    }

    public static Control ComboBox()
    {
        string[] plain = ["Primary", "Secondary", "Success", "Danger"];
        var combo = new Fui.ComboBox { Width = 220 };

        void LoadIcons()
        {
            combo.ItemsSource = null;
            combo.Items.Clear();
            foreach (var (text, symbol) in new[]
                     {
                         ("Primary", Symbol.Home), ("Secondary", Symbol.Settings),
                         ("Success", Symbol.Check), ("Danger", Symbol.Warning)
                     })
            {
                combo.Items.Add(new Fui.ComboBoxItem
                {
                    Icon = symbol,
                    Content = DemoUi.Row(8, DemoUi.Icon(symbol), new Fui.TextBlock { Text = text })
                });
            }
            combo.SelectedIndex = 1;
        }

        LoadIcons();
        var showIcons = DemoUi.Check("Show Icons", true, on =>
        {
            if (on)
            {
                LoadIcons();
                return;
            }
            combo.Items.Clear();
            combo.ItemsSource = plain;
            combo.SelectedIndex = 1;
        });

        return DemoUi.Build(
            combo,
            DemoUi.Stack(DemoUi.Hint("可选 Icon（Symbol）：列表与选中态共用"), showIcons),
            () => showIcons.IsChecked == true
                ? """
                  <ui:ComboBox>
                    <ui:ComboBoxItem Content="Primary" Icon="{x:Static icons:Symbol.Home}"/>
                    <ui:ComboBoxItem Content="Secondary" Icon="{x:Static icons:Symbol.Settings}"/>
                  </ui:ComboBox>
                  """
                : """<ui:ComboBox ItemsSource="{Binding Items}" SelectedIndex="0"/>""",
            () => showIcons.IsChecked == true
                ? """var item = new ComboBoxItem { Content = "Primary", Icon = Symbol.Home };"""
                : """var combo = new ComboBox { ItemsSource = items, SelectedIndex = 0 };""");
    }

    public static Control Anchor()
    {
        var anchor = new Fui.Anchor { Content = "打开文档", NavigateUri = new Uri("https://example.com") };
        return DemoUi.Build(
            anchor,
            DemoUi.Hint("NavigateUri 超链接"),
            () => """<ui:Anchor Content="打开文档" NavigateUri="https://example.com"/>""",
            () => """var a = new Anchor { Content = "打开文档", NavigateUri = new Uri("https://example.com") };""");
    }

    public static Control AutoSuggestBox()
    {
        var box = new Fui.AutoSuggestBox
        {
            Width = 280,
            PlaceholderText = "搜索控件…",
            Icon = DemoUi.Icon(Symbol.Search),
            IconPlacement = Fui.IconPlacement.Right,
            ItemsSource = new[] { "Button", "ProgressBar", "NavigationView", "DataGrid", "TreeView" }
        };
        var log = DemoUi.Hint("", 8);
        box.SuggestionChosen += (_, e) => log.Text = $"Chosen: {e.SelectedItem}";
        box.QuerySubmitted += (_, e) => log.Text = $"Query: {e.QueryText}";

        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Hint("输入过滤建议；放大镜可通过 IconPlacement 放左/右。"),
                DemoUi.Label("IconPlacement", 8),
                DemoUi.EnumCombo(box.IconPlacement, p => box.IconPlacement = p, 180),
                log),
            () => $$"""
                    <ui:AutoSuggestBox PlaceholderText="搜索…"
                                       Icon="{ui:SymbolIcon Search}"
                                       IconPlacement="{{box.IconPlacement}}"
                                       ItemsSource="{Binding}"/>
                    """,
            () => """
                  var box = new AutoSuggestBox
                  {
                      PlaceholderText = "搜索…",
                      Icon = new SymbolIcon { Symbol = Symbol.Search },
                      IconPlacement = IconPlacement.Right,
                      ItemsSource = items
                  };
                  """);
    }

    public static Control CalendarDatePicker()
    {
        var picker = new Fui.CalendarDatePicker { Width = 220, SelectedDate = DateTime.Today, PlaceholderText = "选择日期" };
        return DemoUi.Build(
            picker,
            DemoUi.Stack(
                DemoUi.Hint("SelectedDate"),
                DemoUi.Label("PlaceholderText", 12),
                DemoUi.TextEditor(picker.PlaceholderText, t => picker.PlaceholderText = t)),
            () => $"""<ui:CalendarDatePicker SelectedDate="{picker.SelectedDate:yyyy-MM-dd}"/>""",
            () => """var picker = new CalendarDatePicker { SelectedDate = DateTime.Today };""");
    }

    public static Control TimePicker()
    {
        var picker = new Fui.TimePicker
        {
            SelectedTime = DateTime.Now.TimeOfDay,
            ClockIdentifier = Fui.TimePicker.Clock24Hour
        };
        var clock = new Fui.ComboBox
        {
            Width = 180,
            ItemsSource = new[] { Fui.TimePicker.Clock24Hour, Fui.TimePicker.Clock12Hour },
            SelectedItem = Fui.TimePicker.Clock24Hour
        };
        clock.SelectionChanged += (_, _) =>
        {
            if (clock.SelectedItem is string id)
                picker.ClockIdentifier = id;
        };
        return DemoUi.Build(
            picker,
            DemoUi.Stack(DemoUi.Hint("SelectedTime / ClockIdentifier"), DemoUi.Label("ClockIdentifier", 12), clock),
            () => $"""<ui:TimePicker ClockIdentifier="{picker.ClockIdentifier}"/>""",
            () => """var picker = new TimePicker { SelectedTime = TimeSpan.FromHours(14) };""");
    }

    public static Control RichTextBox()
    {
        var box = new Fui.RichTextBox { Width = 320, Height = 120, PlaceholderText = "输入富文本…" };
        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Hint("PlaceholderText"),
                DemoUi.TextEditor(box.PlaceholderText, t => box.PlaceholderText = t)),
            () => $"""<ui:RichTextBox PlaceholderText="{box.PlaceholderText}"/>""",
            () => """var box = new RichTextBox { PlaceholderText = "输入富文本…" };""");
    }

    private static ContextMenu Menu(Fui.TextBlock log, params (string Header, Symbol Icon)[] items)
    {
        var menu = new ContextMenu();
        foreach (var (header, icon) in items)
        {
            var item = new MenuItem { Header = header, Icon = DemoUi.Icon(icon) };
            item.Click += (_, _) => log.Text = $"菜单：{header}";
            menu.Items.Add(item);
        }
        return menu;
    }
}
