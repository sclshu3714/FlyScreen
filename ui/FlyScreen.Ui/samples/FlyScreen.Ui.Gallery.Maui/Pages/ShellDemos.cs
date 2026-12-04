using System.Globalization;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Maui.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Typography;
using Microsoft.Maui.Controls.Shapes;
using Fui = FlyScreen.Ui.Maui.Controls;

namespace FlyScreen.Ui.Gallery.Maui.Pages;

/// <summary>「图标」「Shell」「其它」分类。</summary>
internal static class ShellDemos
{
    public static View SymbolIcon()
    {
        var icon = new Fui.SymbolIcon(Symbol.Home) { IconSize = 48 };
        var picker = new Fui.ComboBox
        {
            WidthRequest = 220,
            HorizontalOptions = LayoutOptions.Start,
            ItemsSource = Enum.GetValues<Symbol>().Where(s => s != Symbol.Empty).ToList(),
            SelectedItem = Symbol.Home
        };
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedItem is Symbol s)
                icon.Symbol = s;
        };
        return DemoUi.Build(
            icon,
            DemoUi.Stack(
                DemoUi.Label("Symbol"),
                picker,
                DemoUi.Label("IconSize", 12),
                DemoUi.NumberEditor(icon.IconSize, 12, 96, v => icon.IconSize = v, 4)),
            () => $"""<ui:SymbolIcon Symbol="{icon.Symbol}" IconSize="{icon.IconSize}" />""",
            () => """var icon = new SymbolIcon(Symbol.Home) { IconSize = 48 };""");
    }

    public static View TitleBar()
    {
        var log = DemoUi.Hint("", 12);
        var bar = new Fui.TitleBar { Title = "Sample Window", Icon = Symbol.Home };
        bar.MinimizeRequested += (_, _) => log.Text = "MinimizeRequested";
        bar.MaximizeRequested += (_, _) => log.Text = "MaximizeRequested";
        bar.CloseRequested += (_, _) => log.Text = "CloseRequested";
        var frame = new Border
        {
            WidthRequest = 460,
            HeightRequest = 48,
            Stroke = Colors.Gray,
            StrokeThickness = 1,
            Padding = new Thickness(8, 0, 0, 0),
            Content = bar
        };

        return DemoUi.Build(
            DemoUi.Stack(frame, log),
            DemoUi.Stack(
                DemoUi.Label("Title"),
                DemoUi.TextEditor(bar.Title, t => bar.Title = t),
                DemoUi.BoundCheck("ShowMinimize", bar, Fui.TitleBar.ShowMinimizeProperty, 12),
                DemoUi.BoundCheck("ShowMaximize", bar, Fui.TitleBar.ShowMaximizeProperty),
                DemoUi.BoundCheck("ShowClose", bar, Fui.TitleBar.ShowCloseProperty),
                DemoUi.Hint("MAUI 端窗口命令以事件交给宿主处理（此处仅记录事件）。", 8)),
            () => $$"""<ui:TitleBar Title="{{bar.Title}}" Icon="{x:Static icons:Symbol.Home}" ShowMinimize="{{bar.ShowMinimize}}" ShowMaximize="{{bar.ShowMaximize}}"/>""",
            () => """
                  var bar = new TitleBar { Title = "Sample Window", Icon = Symbol.Home };
                  bar.CloseRequested += (_, _) => Application.Current?.CloseWindow(window);
                  """);
    }

    public static View FluentWindow()
    {
        var backdrop = Fui.WindowBackdropType.Mica;
        var open = new Fui.Button { Text = "打开示例窗口", Appearance = ControlAppearance.Primary, Margin = new Thickness(0, 16, 0, 0), HorizontalOptions = LayoutOptions.Start };
        open.Clicked += (_, _) => OpenSampleWindow(backdrop);

        var preview = DemoUi.Stack(
            DemoUi.Body("Gallery 本身即 Fluent 风格窗口。可在独立窗口中使用 ui:FluentWindow 页面，扩展内容到标题栏并声明 WindowBackdropType。"),
            open);
        preview.MaximumWidthRequest = 460;

        return DemoUi.Build(
            preview,
            DemoUi.Stack(
                DemoUi.Hint("ExtendsContentIntoTitleBar + WindowBackdropType"),
                DemoUi.Label("WindowBackdropType", 12),
                DemoUi.EnumPicker(backdrop, b => backdrop = b, 180)),
            () => $"""
                   <ui:FluentWindow ExtendsContentIntoTitleBar="True" WindowBackdropType="{backdrop}">
                     <ui:TitleBar Title="App"/>
                   </ui:FluentWindow>
                   """,
            () => $"Application.Current.OpenWindow(new Window(new FluentWindow {{ WindowBackdropType = WindowBackdropType.{backdrop} }}));");
    }

    public static View ClientAreaBorder()
    {
        var border = new Fui.ClientAreaBorder
        {
            MaximumWidthRequest = 460,
            Padding = 16,
            Content = DemoUi.Body("ClientAreaBorder 在最大化时自动补齐 WindowChrome 非客户区边距，常用于 FluentWindow 模板。MAUI 端固定使用 Padding。")
        };
        return DemoUi.Build(
            border,
            DemoUi.Stack(
                DemoUi.Hint("嵌在窗口模板 ContentPresenter 外包一层即可。"),
                DemoUi.Label("MaximizedPadding", 12),
                DemoUi.NumberEditor(border.MaximizedPadding.Left, 0, 32, v => border.MaximizedPadding = new Thickness(v))),
            () => """
                  <ui:ClientAreaBorder>
                    <ContentPresenter/>
                  </ui:ClientAreaBorder>
                  """,
            () => """// 窗口最大化时 Padding 自动变为非客户区厚度""");
    }

    public static View Arc()
    {
        var arc = new Fui.Arc
        {
            WidthRequest = 64,
            HeightRequest = 64,
            StrokeThickness = 4,
            Stroke = ThemeColors.Get("Accent", Colors.DodgerBlue),
            StartAngle = 0,
            EndAngle = 270
        };
        return DemoUi.Build(
            arc,
            DemoUi.Stack(
                DemoUi.Hint("StartAngle / EndAngle"),
                DemoUi.Label("StartAngle", 12),
                DemoUi.NumberEditor(arc.StartAngle, -360, 360, v => arc.StartAngle = v, 15),
                DemoUi.Label("EndAngle", 8),
                DemoUi.NumberEditor(arc.EndAngle, -360, 720, v => arc.EndAngle = v, 15),
                DemoUi.Label("StrokeThickness", 8),
                DemoUi.NumberEditor(arc.StrokeThickness, 1, 16, v => arc.StrokeThickness = v)),
            () => $"""<ui:Arc WidthRequest="64" HeightRequest="64" StartAngle="{arc.StartAngle}" EndAngle="{arc.EndAngle}" StrokeThickness="{arc.StrokeThickness}"/>""",
            () => $"var arc = new Arc {{ StartAngle = {arc.StartAngle}, EndAngle = {arc.EndAngle} }};");
    }

    public static View FontIcon()
    {
        var icon = new Fui.FontIcon { Glyph = "\uE80F", IconSize = 28 };
        return DemoUi.Build(
            icon,
            DemoUi.Stack(
                DemoUi.Hint("Segoe Fluent Icons Glyph"),
                DemoUi.Label("Glyph (hex)", 12),
                DemoUi.TextEditor("E80F", t =>
                {
                    if (int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code) && code is > 0 and <= 0x10FFFF)
                        icon.Glyph = char.ConvertFromUtf32(code);
                }, 140),
                DemoUi.Label("IconSize", 8),
                DemoUi.NumberEditor(icon.IconSize, 12, 96, v => icon.IconSize = v, 2)),
            () => $"""<ui:FontIcon Glyph="&#x{char.ConvertToUtf32(icon.Glyph is { Length: > 0 } g ? g : " ", 0):X4};" IconSize="{icon.IconSize}"/>""",
            () => """var icon = new FontIcon { Glyph = "\uE80F", IconSize = 28 };""");
    }

    public static View ImageIcon()
    {
        var image = new Fui.ImageIcon { Source = DemoUi.Glyph("\uE7F4", Colors.DodgerBlue, 64), IconSize = 32 };
        var symbol = new Fui.SymbolIcon(Symbol.Home) { IconSize = 32 };
        var glyph = new Fui.FontIcon { Glyph = "\uE80F", IconSize = 28 };
        return DemoUi.Build(
            DemoUi.Row(16, image, symbol, glyph),
            DemoUi.Stack(
                DemoUi.Hint("ImageIcon 使用 Source（此处为 FontImageSource）；并列展示 Symbol/Font。"),
                DemoUi.Label("IconSize", 12),
                DemoUi.NumberEditor(image.IconSize, 12, 96, v => image.IconSize = v, 4)),
            () => $"""<ui:ImageIcon Source="icon.png" IconSize="{image.IconSize}"/>""",
            () => """var icon = new ImageIcon { Source = ImageSource.FromFile("icon.png"), IconSize = 32 };""");
    }

    public static View NotifyIcon()
    {
        var tray = new Fui.NotifyIcon { TooltipText = "FlyScreen", Icon = Symbol.Computer };
        var log = DemoUi.Hint("", 12);
        tray.Clicked += (_, _) => log.Text = "Tray clicked";

        // MAUI 没有系统托盘 API：NotifyIcon 只承载状态，这里画一条模拟通知区来呈现 ShowInTray / TooltipText / Click。
        var trayIcon = new Border
        {
            StrokeThickness = 0,
            Padding = 6,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            Content = DemoUi.Icon(Symbol.Computer, 18),
            IsVisible = tray.ShowInTray
        };
        ToolTipProperties.SetText(trayIcon, tray.TooltipText);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => tray.RaiseClicked();
        trayIcon.GestureRecognizers.Add(tap);

        var clock = new Fui.TextBlock { Text = DateTime.Now.ToString("HH:mm"), FontTypography = FontTypography.Caption, VerticalOptions = LayoutOptions.Center };
        var taskbar = new Border
        {
            StrokeThickness = 1,
            Stroke = ThemeColors.Get("StrokeSecondary", Colors.LightGray),
            BackgroundColor = ThemeColors.Get("Layer", Colors.WhiteSmoke),
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = new Thickness(12, 4),
            HorizontalOptions = LayoutOptions.End,
            Content = DemoUi.Row(8, trayIcon, clock)
        };

        tray.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Fui.NotifyIcon.ShowInTray))
            {
                trayIcon.IsVisible = tray.ShowInTray;
                log.Text = tray.ShowInTray ? "托盘已显示（模拟通知区，可悬停 / 点击）" : "托盘已隐藏";
            }
            else if (e.PropertyName == nameof(Fui.NotifyIcon.TooltipText))
            {
                ToolTipProperties.SetText(trayIcon, tray.TooltipText);
            }
        };

        var preview = DemoUi.Stack(
            DemoUi.Body("NotifyIcon 使用 ShowInTray 控制托盘可见；支持 TooltipText / Menu / Click。"),
            new ContentView { Margin = new Thickness(0, 16, 0, 0), Content = taskbar },
            log);
        preview.WidthRequest = 420;

        return DemoUi.Build(
            preview,
            DemoUi.Stack(
                DemoUi.Hint("演示页不默认常驻托盘，避免干扰。MAUI 无系统托盘，桌面宿主监听属性接入平台托盘。"),
                DemoUi.Label("TooltipText", 12),
                DemoUi.TextEditor(tray.TooltipText, t => tray.TooltipText = t),
                DemoUi.BoundCheck("ShowInTray", tray, Fui.NotifyIcon.ShowInTrayProperty, 12)),
            () => $"""<ui:NotifyIcon TooltipText="{tray.TooltipText}" ShowInTray="{tray.ShowInTray}"/>""",
            () => $$"""var tray = new NotifyIcon { TooltipText = "{{tray.TooltipText}}", ShowInTray = true };""");
    }

    private static void OpenSampleWindow(Fui.WindowBackdropType backdrop)
    {
        var content = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        content.Add(new Fui.TitleBar { Title = "App", Icon = Symbol.Home, ShowMinimize = false, ShowMaximize = false, ShowClose = false }, 0, 0);
        content.Add(new Fui.TextBlock
        {
            Text = $"WindowBackdropType = {backdrop}",
            FontTypography = FontTypography.Subtitle,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        }, 0, 1);
        var page = new Fui.FluentWindow { Title = "FluentWindow 示例", WindowBackdropType = backdrop, Content = content };
        Application.Current?.OpenWindow(new Window(page) { Title = "FluentWindow 示例", Width = 480, Height = 320 });
    }
}
