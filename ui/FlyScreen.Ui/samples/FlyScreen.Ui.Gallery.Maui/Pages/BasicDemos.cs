using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Maui.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Typography;
using Fui = FlyScreen.Ui.Maui.Controls;

namespace FlyScreen.Ui.Gallery.Maui.Pages;

/// <summary>「基础」分类，对标 WPF ButtonPage + SimpleDemoPages。</summary>
internal static class BasicDemos
{
    private const string SaveGlyph = "\uE74E";

    public static View Button()
    {
        var demo = new Fui.Button
        {
            Text = "Hello World",
            Appearance = ControlAppearance.Primary,
            Icon = DemoUi.Icon(Symbol.Save)
        };
        var showIcon = true;
        var log = DemoUi.Hint("", 16);
        log.HorizontalOptions = LayoutOptions.Center;
        var clicks = 0;
        demo.Clicked += (_, _) => log.Text = $"Clicked {++clicks}";

        return DemoUi.Build(
            DemoUi.Stack(demo, log),
            DemoUi.Stack(
                DemoUi.Label("Content"),
                DemoUi.TextEditor(demo.Text ?? "", t => demo.Text = t),
                DemoUi.Label("Appearance", 12),
                DemoUi.EnumPicker(ControlAppearance.Primary, a => demo.Appearance = a),
                DemoUi.BoundCheck("IsEnabled", demo, VisualElement.IsEnabledProperty, 12),
                DemoUi.Check("Show Icon", true, on =>
                {
                    showIcon = on;
                    demo.Icon = showIcon ? DemoUi.Icon(Symbol.Save) : null;
                }),
                DemoUi.BoundCheck("Show Content", demo, Fui.Button.ShowContentProperty)),
            () => $$"""
                    <ui:Button Text="{{demo.Text}}"
                               Appearance="{{demo.Appearance}}"
                               IsEnabled="{{demo.IsEnabled}}"
                               ShowContent="{{demo.ShowContent}}"
                               Icon="{ui:SymbolIcon Symbol=Save}" />
                    """,
            () => $$"""
                    var button = new Button
                    {
                        Text = "Hello World",
                        Appearance = ControlAppearance.{{demo.Appearance}},
                        ShowContent = {{(demo.ShowContent ? "true" : "false")}},
                        Icon = new SymbolIcon(Symbol.Save)
                    };
                    """);
    }

    public static View TextBlock()
    {
        var block = new Fui.TextBlock { Text = "FlyScreen.Ui Typography", FontTypography = FontTypography.Subtitle };
        return DemoUi.Build(
            block,
            DemoUi.Stack(
                DemoUi.Label("FontTypography"),
                DemoUi.EnumPicker(FontTypography.Subtitle, t => block.FontTypography = t)),
            () => $"""<ui:TextBlock Text="FlyScreen.Ui Typography" FontTypography="{block.FontTypography}" />""",
            () => """var block = new TextBlock { Text = "...", FontTypography = FontTypography.Subtitle };""");
    }

    public static View TextBox()
    {
        var box = new Fui.TextBox { WidthRequest = 280, PlaceholderText = "Type here..." };
        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Label("PlaceholderText"),
                DemoUi.TextEditor(box.PlaceholderText, t => box.PlaceholderText = t),
                DemoUi.BoundCheck("IsEnabled", box, VisualElement.IsEnabledProperty, 12)),
            () => $"""
                   <ui:TextBox PlaceholderText="{box.PlaceholderText}"
                               Text="{box.Text}"
                               IsEnabled="{box.IsEnabled}" />
                   """,
            () => """var box = new TextBox { PlaceholderText = "Type here..." };""");
    }

    public static View PasswordBox()
    {
        var box = new Fui.PasswordBox { WidthRequest = 280, PlaceholderText = "Password" };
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

    public static View NumberBox()
    {
        var box = new Fui.NumberBox
        {
            WidthRequest = 200,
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

    public static View ToggleSwitch()
    {
        var toggle = new Fui.ToggleSwitch { OnContent = "Wi-Fi", OffContent = "Wi-Fi", IsChecked = true };
        return DemoUi.Build(
            toggle,
            DemoUi.Stack(DemoUi.BoundCheck("IsChecked", toggle, Fui.ToggleSwitch.IsCheckedProperty, 0)),
            () => $"""<ui:ToggleSwitch OnContent="Wi-Fi" OffContent="Wi-Fi" IsChecked="{toggle.IsChecked}" />""",
            () => """var toggle = new ToggleSwitch { OnContent = "Wi-Fi", IsChecked = true };""");
    }

    public static View HyperlinkButton()
    {
        var link = new Fui.HyperlinkButton
        {
            Text = "Open documentation",
            NavigateUri = new Uri("https://github.com/lepoco/wpfui")
        };
        return DemoUi.Build(
            link,
            "Click opens NavigateUri",
            () => """
                  <ui:HyperlinkButton Text="Open documentation"
                                      NavigateUri="https://github.com/lepoco/wpfui" />
                  """,
            () => """
                  var link = new HyperlinkButton {
                      Text = "Open documentation",
                      NavigateUri = new Uri("https://github.com/lepoco/wpfui")
                  };
                  """);
    }

    public static View ToolBar()
    {
        var bar = new Fui.ToolBar { WidthRequest = 420, DisplayMode = Fui.ToolBarDisplayMode.Auto };
        void Add(string header, Symbol symbol, Fui.ToolBarItemDock dock) =>
            bar.Items.Add(new Fui.ToolBarItem { Header = header, Icon = symbol, Dock = dock });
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
                DemoUi.EnumPicker(bar.DisplayMode, m => bar.DisplayMode = m, 180),
                DemoUi.Label("Width", 8),
                DemoUi.NumberEditor(bar.WidthRequest, 180, 720, v => bar.WidthRequest = v, 20)),
            () => """
                  <ui:ToolBar DisplayMode="Auto">
                    <ui:ToolBarItem Header="主页" Dock="Left" Icon="{FontImageSource Glyph=&#xE80F;, FontFamily=Segoe Fluent Icons}"/>
                    <ui:ToolBarItem Header="设置" Dock="Right" Icon="{FontImageSource Glyph=&#xE713;, FontFamily=Segoe Fluent Icons}"/>
                  </ui:ToolBar>
                  """,
            () => """
                  var bar = new ToolBar { DisplayMode = ToolBarDisplayMode.Auto };
                  bar.Items.Add(new ToolBarItem { Header = "主页", Dock = ToolBarItemDock.Left, Icon = homeGlyph });
                  """);
    }

    public static View CheckBox()
    {
        var box = new Fui.CheckBox { IsChecked = true };
        var caption = new Fui.TextBlock { Text = "Enable feature" };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => box.IsChecked = !box.IsChecked;
        caption.GestureRecognizers.Add(tap);
        return DemoUi.Build(
            DemoUi.Row(2, box, caption),
            DemoUi.Stack(DemoUi.BoundCheck("IsChecked", box, Microsoft.Maui.Controls.CheckBox.IsCheckedProperty, 0)),
            () => $"""
                   <HorizontalStackLayout>
                     <ui:CheckBox IsChecked="{box.IsChecked}" />
                     <ui:TextBlock Text="Enable feature" />
                   </HorizontalStackLayout>
                   """,
            () => """var box = new CheckBox { IsChecked = true };""");
    }

    public static View DropDownButton()
    {
        var log = DemoUi.Hint("", 12);
        // 控件模板已带 ChevronDown，Text 勿再附带 ▼ / ⌄
        var btn = new Fui.DropDownButton { Text = "操作", Appearance = ControlAppearance.Secondary };
        var menu = Menu(btn, log, ("复制", "\uE8C8"), ("粘贴", "\uE77F"));
        btn.Flyout = menu;
        Wire(menu, () => btn.IsDropDownOpen, open => btn.IsDropDownOpen = open, btn, Fui.DropDownButton.IsDropDownOpenProperty);
        return DemoUi.Build(
            DemoUi.Stack(btn, log),
            DemoUi.Stack(
                DemoUi.Hint("Flyout = ui:Flyout 菜单"),
                DemoUi.BoundCheck("IsDropDownOpen", btn, Fui.DropDownButton.IsDropDownOpenProperty, 12)),
            () => """
                  <ui:DropDownButton Text="操作">
                    <ui:DropDownButton.Flyout>
                      <ui:Flyout>...</ui:Flyout>
                    </ui:DropDownButton.Flyout>
                  </ui:DropDownButton>
                  """,
            () => """var btn = new DropDownButton { Text = "操作", Flyout = menu };""");
    }

    public static View SplitButton()
    {
        var log = DemoUi.Hint("点击主区触发主操作；点右侧展开菜单。", 12);
        var btn = new Fui.SplitButton
        {
            Text = "保存",
            Appearance = ControlAppearance.Primary,
            HorizontalOptions = LayoutOptions.Start
        };
        var menu = Menu(btn, log, ("另存为…", SaveGlyph), ("导出…", "\uE72D"));
        btn.Flyout = menu;
        btn.Clicked += (_, _) => log.Text = "主按钮：保存";
        Wire(menu, () => btn.IsDropDownOpen, open => btn.IsDropDownOpen = open, btn, Fui.SplitButton.IsDropDownOpenProperty);

        return DemoUi.Build(
            DemoUi.Stack(btn, log),
            DemoUi.Stack(
                DemoUi.Label("Appearance"),
                DemoUi.EnumPicker(ControlAppearance.Primary, a => btn.Appearance = a),
                DemoUi.BoundCheck("IsDropDownOpen", btn, Fui.SplitButton.IsDropDownOpenProperty, 12),
                DemoUi.BoundCheck("IsEnabled", btn, VisualElement.IsEnabledProperty)),
            () => $$"""
                  <ui:SplitButton Text="{{btn.Text}}" Appearance="{{btn.Appearance}}">
                    <ui:SplitButton.Flyout>
                      <ui:Flyout>...</ui:Flyout>
                    </ui:SplitButton.Flyout>
                  </ui:SplitButton>
                  """,
            () => $$"""
                  var btn = new SplitButton
                  {
                      Text = "保存",
                      Appearance = ControlAppearance.{{btn.Appearance}},
                      Flyout = menu
                  };
                  """);
    }

    public static View ComboBox()
    {
        string[] plain = ["Primary", "Secondary", "Success", "Danger"];
        var withIcons = new List<Fui.ComboBoxItem>
        {
            new() { Content = "Primary", Icon = Symbol.Home },
            new() { Content = "Secondary", Icon = Symbol.Settings },
            new() { Content = "Success", Icon = Symbol.Check },
            new() { Content = "Danger", Icon = Symbol.Warning }
        };
        var combo = new Fui.ComboBox { WidthRequest = 220, ItemsSource = withIcons, SelectedIndex = 1 };
        var icons = true;
        var showIcons = DemoUi.Check("Show Icons", true, on =>
        {
            icons = on;
            combo.ItemsSource = on ? withIcons : plain;
            combo.SelectedIndex = 1;
        });

        return DemoUi.Build(
            combo,
            DemoUi.Stack(
                DemoUi.Hint("可选 Icon（Symbol）：列表与选中态共用。"),
                showIcons),
            () => icons
                ? """
                  <ui:ComboBox>
                    <ui:ComboBoxItem Content="Primary" Icon="{x:Static icons:Symbol.Home}"/>
                    <ui:ComboBoxItem Content="Secondary" Icon="{x:Static icons:Symbol.Settings}"/>
                  </ui:ComboBox>
                  """
                : """<ui:ComboBox ItemsSource="{Binding Items}" SelectedIndex="0"/>""",
            () => icons
                ? """var item = new ComboBoxItem { Content = "Primary", Icon = Symbol.Home };"""
                : """var combo = new ComboBox { ItemsSource = items, SelectedIndex = 0 };""");
    }

    public static View Anchor()
    {
        var anchor = new Fui.Anchor { Text = "打开文档", NavigateUri = new Uri("https://example.com") };
        return DemoUi.Build(
            anchor,
            "NavigateUri 超链接",
            () => """<ui:Anchor Text="打开文档" NavigateUri="https://example.com"/>""",
            () => """var a = new Anchor { Text = "打开文档", NavigateUri = new Uri("https://example.com") };""");
    }

    public static View AutoSuggestBox()
    {
        var box = new Fui.AutoSuggestBox
        {
            WidthRequest = 280,
            PlaceholderText = "搜索控件…",
            Icon = Symbol.Search,
            IconPlacement = Fui.IconPlacement.Right,
            ItemsSource = new[] { "Button", "ProgressBar", "NavigationView", "DataGrid", "TreeView" },
            VerticalOptions = LayoutOptions.Start
        };
        var log = DemoUi.Hint("", 8);
        box.SuggestionChosen += (_, e) => log.Text = $"Chosen: {e.SelectedItem}";
        box.QuerySubmitted += (_, e) => log.Text = $"Query: {e.QueryText}";

        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Hint("输入过滤建议；放大镜可通过 IconPlacement 放左/右。"),
                DemoUi.Label("IconPlacement", 8),
                DemoUi.EnumPicker(box.IconPlacement, p => box.IconPlacement = p, 180),
                log),
            () => $$"""
                    <ui:AutoSuggestBox PlaceholderText="搜索…"
                                       Icon="{x:Static icons:Symbol.Search}"
                                       IconPlacement="{{box.IconPlacement}}"
                                       ItemsSource="{Binding}"/>
                    """,
            () => """
                  var box = new AutoSuggestBox
                  {
                      PlaceholderText = "搜索…",
                      Icon = Symbol.Search,
                      IconPlacement = IconPlacement.Right,
                      ItemsSource = items
                  };
                  """);
    }

    public static View CalendarDatePicker()
    {
        var picker = new Fui.CalendarDatePicker { WidthRequest = 220, SelectedDate = DateTime.Today, PlaceholderText = "选择日期" };
        return DemoUi.Build(
            picker,
            DemoUi.Stack(
                DemoUi.Hint("SelectedDate"),
                DemoUi.Label("PlaceholderText", 12),
                DemoUi.TextEditor(picker.PlaceholderText, t => picker.PlaceholderText = t)),
            () => $"""<ui:CalendarDatePicker SelectedDate="{picker.SelectedDate:yyyy-MM-dd}"/>""",
            () => """var picker = new CalendarDatePicker { SelectedDate = DateTime.Today };""");
    }

    public static View TimePicker()
    {
        var picker = new Fui.TimePicker
        {
            SelectedTime = DateTime.Now.TimeOfDay,
            ClockIdentifier = Fui.TimePicker.Clock24Hour
        };
        var clock = new Fui.ComboBox
        {
            WidthRequest = 180,
            HorizontalOptions = LayoutOptions.Start,
            ItemsSource = new[] { Fui.TimePicker.Clock24Hour, Fui.TimePicker.Clock12Hour },
            SelectedIndex = 0
        };
        clock.SelectedIndexChanged += (_, _) =>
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

    public static View RichTextBox()
    {
        var box = new Fui.RichTextBox { WidthRequest = 320, HeightRequest = 120, PlaceholderText = "输入富文本…" };
        return DemoUi.Build(
            box,
            DemoUi.Stack(
                DemoUi.Hint("PlaceholderText"),
                DemoUi.TextEditor(box.PlaceholderText, t => box.PlaceholderText = t)),
            () => $"""<ui:RichTextBox PlaceholderText="{box.PlaceholderText}"/>""",
            () => """var box = new RichTextBox { PlaceholderText = "输入富文本…" };""");
    }

    /// <summary>下拉菜单：ui:Flyout 承载一列透明按钮，锚定在触发按钮下方。</summary>
    private static Fui.Flyout Menu(VisualElement anchor, Fui.TextBlock log, params (string Header, string Glyph)[] items)
    {
        var flyout = new Fui.Flyout
        {
            PlacementTarget = anchor,
            Placement = Fui.FlyoutPlacementMode.Bottom,
            Padding = new Thickness(4)
        };
        var list = new VerticalStackLayout
        {
            Spacing = 2,
            HorizontalOptions = LayoutOptions.Start
        };
        foreach (var (header, glyph) in items)
        {
            var item = new Fui.Button
            {
                Text = header,
                Icon = DemoUi.Glyph(glyph),
                Appearance = ControlAppearance.Transparent,
                HorizontalOptions = LayoutOptions.Fill,
                Padding = new Thickness(10, 6)
            };
            item.SetContentAlignment(LayoutOptions.Start, TextAlignment.Start);
            item.Clicked += (_, _) =>
            {
                log.Text = $"菜单：{header}";
                flyout.IsOpen = false;
            };
            list.Children.Add(item);
        }

        // 宽度：至少与锚点同宽，否则按内容收紧（去掉原先固定 MinWidth=140）
        flyout.Opened += (_, _) =>
        {
            list.Measure(double.PositiveInfinity, double.PositiveInfinity);
            var contentW = list.DesiredSize.Width;
            var anchorW = anchor.Width > 0 ? anchor.Width : 0;
            list.WidthRequest = Math.Max(contentW, anchorW);
        };

        flyout.Content = list;
        return flyout;
    }

    /// <summary>IsDropDownOpen ↔ Flyout.IsOpen 双向同步（库内按钮只切换状态，不负责弹出）。</summary>
    private static void Wire(Fui.Flyout flyout, Func<bool> isOpen, Action<bool> setOpen, BindableObject owner, BindableProperty property)
    {
        owner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == property.PropertyName && flyout.IsOpen != isOpen())
                flyout.IsOpen = isOpen();
        };
        flyout.Closed += (_, _) =>
        {
            if (isOpen()) setOpen(false);
        };
    }
}
