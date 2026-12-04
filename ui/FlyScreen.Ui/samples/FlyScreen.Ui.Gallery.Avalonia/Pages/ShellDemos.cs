using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Avalonia.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = FlyScreen.Ui.Avalonia.Controls;

namespace FlyScreen.Ui.Gallery.Avalonia.Pages;

/// <summary>「图标」「Shell」「其它」分类。</summary>
internal static class ShellDemos
{
    public static Control SymbolIcon()
    {
        var icon = new Fui.SymbolIcon { Symbol = Symbol.Home, IconSize = 48 };
        var combo = new Fui.ComboBox
        {
            Width = 220,
            ItemsSource = Enum.GetValues<Symbol>().Where(s => s != Symbol.Empty).ToArray(),
            SelectedItem = Symbol.Home
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is Symbol s)
                icon.Symbol = s;
        };
        return DemoUi.Build(
            icon,
            DemoUi.Stack(
                DemoUi.Label("Symbol"),
                combo,
                DemoUi.Label("IconSize", 12),
                DemoUi.NumberEditor(icon.IconSize, 12, 96, v => icon.IconSize = v, 4)),
            () => $"""<ui:SymbolIcon Symbol="{icon.Symbol}" IconSize="{icon.IconSize}" />""",
            () => """var icon = new SymbolIcon { Symbol = Symbol.Home, IconSize = 48 };""");
    }

    public static Control TitleBar()
    {
        var bar = new Fui.TitleBar
        {
            Title = "Sample Window",
            Icon = DemoUi.Icon(Symbol.Home),
            Background = Brushes.Transparent
        };
        var frame = new Border
        {
            Width = 460,
            Height = 48,
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Child = bar
        };

        return DemoUi.Build(
            frame,
            DemoUi.Stack(
                DemoUi.Label("Title"),
                DemoUi.TextEditor(bar.Title, t => bar.Title = t),
                DemoUi.BoundCheck("ShowMinimize", bar, Fui.TitleBar.ShowMinimizeProperty, 12),
                DemoUi.BoundCheck("ShowMaximize", bar, Fui.TitleBar.ShowMaximizeProperty),
                DemoUi.BoundCheck("ShowClose", bar, Fui.TitleBar.ShowCloseProperty),
                DemoUi.Hint("标题栏按钮作用于所在窗口（与 WPF 演示一致），拖动标题栏可移动窗口。", 8)),
            () => $$"""<ui:TitleBar Title="{{bar.Title}}" Icon="{ui:SymbolIcon Symbol=Home}" ShowMinimize="{{bar.ShowMinimize}}" ShowMaximize="{{bar.ShowMaximize}}"/>""",
            () => """var bar = new TitleBar { Title = "Sample Window", Icon = new SymbolIcon { Symbol = Symbol.Home } };""");
    }

    public static Control FluentWindow()
    {
        var backdrop = Fui.WindowBackdropType.Mica;
        var open = new Fui.Button { Content = "打开示例窗口", Appearance = ControlAppearance.Primary, Margin = new Thickness(0, 16, 0, 0) };
        open.Click += (_, _) => OpenSampleWindow(open, backdrop);

        var preview = DemoUi.Stack(
            DemoUi.Body("Gallery 本身即 Fluent 风格窗口。可在独立窗口中继承 ui:FluentWindow，扩展客户区到标题栏并启用 Mica / Acrylic。"),
            open);
        preview.MaxWidth = 460;

        return DemoUi.Build(
            preview,
            DemoUi.Stack(
                DemoUi.Hint("ExtendsContentIntoTitleBar + WindowBackdropType"),
                DemoUi.Label("WindowBackdropType", 12),
                DemoUi.EnumCombo(backdrop, b => backdrop = b, 180)),
            () => $"""
                   <ui:FluentWindow ExtendsContentIntoTitleBar="True" WindowBackdropType="{backdrop}">
                     <ui:TitleBar Title="App"/>
                   </ui:FluentWindow>
                   """,
            () => $"public partial class MainWindow : FluentWindow {{ WindowBackdropType = WindowBackdropType.{backdrop}; }}");
    }

    public static Control ClientAreaBorder()
    {
        var border = new Fui.ClientAreaBorder
        {
            MaxWidth = 460,
            Padding = new Thickness(16),
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Gray,
            CornerRadius = new CornerRadius(8),
            Child = DemoUi.Body("ClientAreaBorder 在最大化时自动补齐 WindowChrome 非客户区边距，常用于 FluentWindow 模板。最大化 Gallery 窗口可观察 Padding 变化。")
        };
        return DemoUi.Build(
            border,
            DemoUi.Stack(
                DemoUi.Hint("嵌在窗口模板 ContentPresenter 外包一层即可。"),
                DemoUi.Label("MaximizedPadding", 12),
                DemoUi.NumberEditor(border.MaximizedPadding.Left, 0, 32, v => border.MaximizedPadding = new Thickness(v), 1)),
            () => """
                  <ui:ClientAreaBorder>
                    <ContentPresenter/>
                  </ui:ClientAreaBorder>
                  """,
            () => """// 窗口最大化时 Padding 自动变为非客户区厚度""");
    }

    public static Control Arc()
    {
        var arc = new Fui.Arc
        {
            Width = 64,
            Height = 64,
            StrokeThickness = 4,
            StartAngle = 0,
            EndAngle = 270
        };
        arc.Bind(Fui.Arc.StrokeProperty, arc.GetResourceObservable("AccentBrush"));
        return DemoUi.Build(
            arc,
            DemoUi.Stack(
                DemoUi.Hint("StartAngle / EndAngle"),
                DemoUi.Label("StartAngle", 12),
                DemoUi.NumberEditor(arc.StartAngle, -360, 360, v => arc.StartAngle = v, 15),
                DemoUi.Label("EndAngle", 8),
                DemoUi.NumberEditor(arc.EndAngle, -360, 720, v => arc.EndAngle = v, 15),
                DemoUi.Label("StrokeThickness", 8),
                DemoUi.NumberEditor(arc.StrokeThickness, 1, 16, v => arc.StrokeThickness = v, 1)),
            () => $"""<ui:Arc Width="64" Height="64" StartAngle="{arc.StartAngle}" EndAngle="{arc.EndAngle}" StrokeThickness="{arc.StrokeThickness}"/>""",
            () => $"var arc = new Arc {{ StartAngle = {arc.StartAngle}, EndAngle = {arc.EndAngle} }};");
    }

    public static Control FontIcon()
    {
        var icon = new Fui.FontIcon { Glyph = "\uE80F", IconSize = 28, VerticalAlignment = VerticalAlignment.Center };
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

    public static Control ImageIcon()
    {
        var image = new Fui.ImageIcon { Source = RenderSymbol(Symbol.Computer, 64), IconSize = 32, VerticalAlignment = VerticalAlignment.Center };
        var symbol = new Fui.SymbolIcon { Symbol = Symbol.Home, IconSize = 32, Margin = new Thickness(16, 0, 0, 0) };
        var glyph = new Fui.FontIcon { Glyph = "\uE80F", IconSize = 28, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        return DemoUi.Build(
            DemoUi.Row(0, image, symbol, glyph),
            DemoUi.Stack(
                DemoUi.Hint("ImageIcon 使用 Source（此处为渲染出的位图）；并列展示 Symbol/Font。"),
                DemoUi.Label("IconSize", 12),
                DemoUi.NumberEditor(image.IconSize, 12, 96, v => image.IconSize = v, 4)),
            () => $"""<ui:ImageIcon Source="avares://..." IconSize="{image.IconSize}"/>""",
            () => """var icon = new ImageIcon { Source = bmp, IconSize = 32 };""");
    }

    public static Control NotifyIcon()
    {
        var menu = new NativeMenu();
        var log = DemoUi.Hint("", 12);
        var menuItem = new NativeMenuItem("FlyScreen.Ui Gallery");
        menuItem.Click += (_, _) => log.Text = "Menu: FlyScreen.Ui Gallery";
        menu.Items.Add(menuItem);

        var tray = new Fui.NotifyIcon
        {
            TooltipText = "FlyScreen",
            Icon = new WindowIcon(RenderSymbol(Symbol.Computer, 32)),
            Menu = menu
        };
        tray.PropertyChanged += (_, e) =>
        {
            if (e.Property == Fui.NotifyIcon.ShowInTrayProperty)
                log.Text = tray.ShowInTray ? "托盘已显示（见任务栏通知区，右键有菜单）" : "托盘已隐藏";
        };

        var preview = DemoUi.Stack(
            DemoUi.Body("NotifyIcon 使用 ShowInTray 控制托盘可见；支持 TooltipText / Menu / Click。"),
            log);
        preview.MaxWidth = 460;
        preview.DetachedFromVisualTree += (_, _) =>
        {
            tray.ShowInTray = false;
            tray.Dispose();
        };

        return DemoUi.Build(
            preview,
            DemoUi.Stack(
                DemoUi.Hint("演示页不默认常驻托盘，避免干扰；离开页面自动移除。"),
                DemoUi.Label("TooltipText", 12),
                DemoUi.TextEditor(tray.TooltipText, t => tray.TooltipText = t),
                DemoUi.BoundCheck("ShowInTray", tray, Fui.NotifyIcon.ShowInTrayProperty, 12)),
            () => $"""<ui:NotifyIcon TooltipText="{tray.TooltipText}" ShowInTray="{tray.ShowInTray}"/>""",
            () => $$"""var tray = new NotifyIcon { TooltipText = "{{tray.TooltipText}}", ShowInTray = true };""");
    }

    private static Bitmap RenderSymbol(Symbol symbol, int size)
    {
        var icon = new Fui.SymbolIcon { Symbol = symbol, IconSize = size, Foreground = Brushes.DodgerBlue };
        icon.Measure(new Size(size, size));
        icon.Arrange(new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        bitmap.Render(icon);
        return bitmap;
    }

    private static void OpenSampleWindow(Control anchor, Fui.WindowBackdropType backdrop)
    {
        var titleBar = new Fui.TitleBar { Title = "App", Icon = DemoUi.Icon(Symbol.Home), Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(titleBar, Dock.Top);
        var window = new Fui.FluentWindow
        {
            Title = "FluentWindow 示例",
            Width = 480,
            Height = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowBackdropType = backdrop,
            Content = new DockPanel
            {
                Children =
                {
                    titleBar,
                    new Fui.TextBlock
                    {
                        Text = $"WindowBackdropType = {backdrop}",
                        FontTypography = FontTypography.Subtitle,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            }
        };
        if (backdrop == Fui.WindowBackdropType.None)
            window.Bind(Window.BackgroundProperty, window.GetResourceObservable("BackgroundBrush"));

        if (TopLevel.GetTopLevel(anchor) is Window owner)
            window.Show(owner);
        else
            window.Show();
    }
}
