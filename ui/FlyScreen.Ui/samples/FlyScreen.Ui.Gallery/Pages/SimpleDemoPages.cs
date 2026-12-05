using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Controls;
using FlyScreen.Ui.Gallery.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery.Pages;

internal static class DemoUi
{
    public static Fui.TextBlock Label(string text, double topMargin = 0) => new()
    {
        Text = text,
        FontTypography = FontTypography.BodyStrong,
        Margin = new Thickness(0, topMargin, 0, 4)
    };

    public static Fui.TextBlock Hint(string text, double topMargin = 0) => new()
    {
        Text = text,
        FontTypography = FontTypography.Caption,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, topMargin, 0, 0)
    };

    public static Fui.TextBlock Body(string text, double topMargin = 0) => new()
    {
        Text = text,
        FontTypography = FontTypography.Body,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, topMargin, 0, 0)
    };

    public static Fui.ComboBox EnumCombo<T>(T selected, Action<T> changed, double width = 220) where T : struct, Enum
    {
        var combo = new Fui.ComboBox
        {
            Width = width,
            ItemsSource = Enum.GetValues(typeof(T)),
            SelectedItem = selected,
            Margin = new Thickness(0, 0, 0, 8)
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is T value)
                changed(value);
        };
        return combo;
    }

    /// <summary>属性面板勾选与控件 bool/bool? 属性双向联动。</summary>
    public static Fui.CheckBox BoundCheckBox(string content, object source, string path, Thickness? margin = null)
    {
        var chk = new Fui.CheckBox { Content = content };
        if (margin is { } m)
            chk.Margin = m;
        chk.SetBinding(ToggleButton.IsCheckedProperty, new Binding(path)
        {
            Source = source,
            Mode = BindingMode.TwoWay
        });
        return chk;
    }

    /// <summary>整型属性 NumberBox（固定列计数等）。</summary>
    public static StackPanel BoundIntBox(string label, object source, string path, double min = 0, double max = 20)
    {
        var box = new Fui.NumberBox
        {
            Width = 120,
            Minimum = min,
            Maximum = max,
            SmallChange = 1
        };
        box.SetBinding(Fui.NumberBox.ValueProperty, new Binding(path)
        {
            Source = source,
            Mode = BindingMode.TwoWay,
            Converter = IntDoubleConverter.Instance
        });
        return new StackPanel
        {
            Margin = new Thickness(0, 8, 0, 0),
            Children = { Label(label), box }
        };
    }

    private sealed class IntDoubleConverter : IValueConverter
    {
        public static readonly IntDoubleConverter Instance = new();
        public object? Convert(object? value, Type t, object? p, CultureInfo c) =>
            value is int i ? (double)i : 0d;
        public object? ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
            value is double d ? (int)Math.Round(d) : 0;
    }

    public static DemoLayout Build(FrameworkElement preview, FrameworkElement props, Func<string> xaml, Func<string> csharp)
    {
        if (preview.ReadLocalValue(FrameworkElement.VerticalAlignmentProperty) == DependencyProperty.UnsetValue)
            preview.VerticalAlignment = VerticalAlignment.Center;
        if (preview.ReadLocalValue(FrameworkElement.HorizontalAlignmentProperty) == DependencyProperty.UnsetValue)
            preview.HorizontalAlignment = HorizontalAlignment.Center;

        var layout = new DemoLayout
        {
            Preview = preview,
            Properties = props,
            SampleXaml = xaml(),
            SampleCsharp = csharp()
        };

        void Refresh(object? s, EventArgs e)
        {
            layout.SampleXaml = xaml();
            layout.SampleCsharp = csharp();
        }

        if (props is Panel panel)
        {
            foreach (var child in panel.Children.OfType<FrameworkElement>())
                Hook(child, Refresh);
        }

        return layout;
    }

    private static void Hook(FrameworkElement fe, EventHandler refresh)
    {
        switch (fe)
        {
            case Fui.TextBox tb:
                tb.TextChanged += (_, _) => refresh(null, EventArgs.Empty);
                break;
            case Fui.ComboBox cb:
                cb.SelectionChanged += (_, _) => refresh(null, EventArgs.Empty);
                break;
            case Fui.CheckBox chk:
                chk.Checked += (_, _) => refresh(null, EventArgs.Empty);
                chk.Unchecked += (_, _) => refresh(null, EventArgs.Empty);
                break;
            case Fui.ToggleSwitch ts:
                ts.Checked += (_, _) => refresh(null, EventArgs.Empty);
                ts.Unchecked += (_, _) => refresh(null, EventArgs.Empty);
                break;
            case Panel p:
                foreach (var c in p.Children.OfType<FrameworkElement>())
                    Hook(c, refresh);
                break;
        }
    }
}

[DemoPage("TextBox", "基础", 20)]
public sealed class TextBoxPage : DemoPageBase
{
    public TextBoxPage()
    {
        var box = new Fui.TextBox { Width = 280, Height = 32, PlaceholderText = "Type here..." };
        var placeholder = new Fui.TextBox { Text = box.PlaceholderText, Width = 220 };
        placeholder.TextChanged += (_, _) => box.PlaceholderText = placeholder.Text;
        Content = DemoUi.Build(
            box,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Label("PlaceholderText"),
                    placeholder,
                    DemoUi.BoundCheckBox("IsEnabled", box, nameof(UIElement.IsEnabled), new Thickness(0, 12, 0, 0))
                }
            },
            () => $"""
                   <ui:TextBox PlaceholderText="{box.PlaceholderText}"
                               Text="{box.Text}"
                               IsEnabled="{box.IsEnabled}" />
                   """,
            () => """
                  var box = new TextBox { PlaceholderText = "Type here..." };
                  """);
    }
}

[DemoPage("PasswordBox", "基础", 30)]
public sealed class PasswordBoxPage : DemoPageBase
{
    public PasswordBoxPage()
    {
        var box = new Fui.PasswordBox { Width = 280, PlaceholderText = "Password" };
        var placeholder = new Fui.TextBox { Text = box.PlaceholderText, Width = 220 };
        placeholder.TextChanged += (_, _) => box.PlaceholderText = placeholder.Text;

        Content = DemoUi.Build(
            box,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Label("PlaceholderText"),
                    placeholder,
                    DemoUi.BoundCheckBox(
                        "RevealButtonEnabled",
                        box,
                        nameof(Fui.PasswordBox.RevealButtonEnabled),
                        new Thickness(0, 12, 0, 0))
                }
            },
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
}

[DemoPage("NumberBox", "基础", 40)]
public sealed class NumberBoxPage : DemoPageBase
{
    public NumberBoxPage()
    {
        var box = new Fui.NumberBox
        {
            Width = 200,
            Height = 32,
            Value = 10,
            Minimum = 0,
            Maximum = 100,
            FormatString = "0.0",
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        Content = DemoUi.Build(
            box,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("Value / Min / Max / FormatString")
                }
            },
            () => $"""
                   <ui:NumberBox Value="{box.Value}" Minimum="0" Maximum="100" FormatString="0.0" />
                   """,
            () => """
                  var box = new NumberBox { Value = 10, Minimum = 0, Maximum = 100, FormatString = "0.0" };
                  """);
    }
}

[DemoPage("ToggleSwitch", "基础", 50)]
public sealed class ToggleSwitchPage : DemoPageBase
{
    public ToggleSwitchPage()
    {
        var toggle = new Fui.ToggleSwitch { Content = "Wi-Fi", IsChecked = true };
        Content = DemoUi.Build(
            toggle,
            DemoUi.BoundCheckBox("IsChecked", toggle, nameof(ToggleButton.IsChecked)),
            () => $"""
                   <ui:ToggleSwitch Content="Wi-Fi" IsChecked="{toggle.IsChecked}" />
                   """,
            () => """
                  var toggle = new ToggleSwitch { Content = "Wi-Fi", IsChecked = true };
                  """);
    }
}

[DemoPage("HyperlinkButton", "基础", 60)]
public sealed class HyperlinkButtonPage : DemoPageBase
{
    public HyperlinkButtonPage()
    {
        var link = new Fui.HyperlinkButton
        {
            Content = "Open documentation",
            NavigateUri = new Uri("https://github.com/lepoco/wpfui")
        };
        Content = DemoUi.Build(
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
}

[DemoPage("CheckBox", "基础", 70)]
public sealed class CheckBoxPage : DemoPageBase
{
    public CheckBoxPage()
    {
        var box = new Fui.CheckBox { Content = "Enable feature", IsChecked = true };
        Content = DemoUi.Build(
            box,
            DemoUi.BoundCheckBox("IsChecked", box, nameof(ToggleButton.IsChecked)),
            () => $"""
                   <ui:CheckBox Content="Enable feature" IsChecked="{box.IsChecked}" />
                   """,
            () => """
                  var box = new CheckBox { Content = "Enable feature", IsChecked = true };
                  """);
    }
}

[DemoPage("ComboBox", "基础", 80)]
public sealed class ComboBoxPage : DemoPageBase
{
    public ComboBoxPage()
    {
        var plain = new[] { "Primary", "Secondary", "Success", "Danger" };
        var combo = new Fui.ComboBox { Width = 220 };
        LoadIconItems(combo);
        combo.SelectedIndex = 1;

        var showIcons = new Fui.CheckBox
        {
            Content = "Show Icons",
            IsChecked = true,
            Margin = new Thickness(0, 8, 0, 0)
        };
        showIcons.Checked += (_, _) =>
        {
            LoadIconItems(combo);
            combo.SelectedIndex = 1;
        };
        showIcons.Unchecked += (_, _) =>
        {
            combo.Items.Clear();
            combo.ItemsSource = plain;
            combo.SelectedIndex = 1;
        };

        Content = DemoUi.Build(
            combo,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("可选 Icon（Symbol）：列表与选中态共用"),
                    showIcons
                }
            },
            () => showIcons.IsChecked == true
                ? """
                  <ui:ComboBox>
                    <ui:ComboBoxItem Content="Primary" Icon="{x:Static icons:Symbol.Home}"/>
                    <ui:ComboBoxItem Content="Secondary" Icon="{x:Static icons:Symbol.Settings}"/>
                  </ui:ComboBox>
                  """
                : """
                  <ui:ComboBox ItemsSource="{Binding Items}" SelectedIndex="0"/>
                  """,
            () => showIcons.IsChecked == true
                ? """
                  var item = new ComboBoxItem
                  {
                      Content = "Primary",
                      Icon = Symbol.Home
                  };
                  """
                : """
                  var combo = new ComboBox { ItemsSource = items, SelectedIndex = 0 };
                  """);
    }

    private static void LoadIconItems(Fui.ComboBox combo)
    {
        combo.ItemsSource = null;
        combo.Items.Clear();
        combo.Items.Add(CreateItem("Primary", Symbol.Home));
        combo.Items.Add(CreateItem("Secondary", Symbol.Settings));
        combo.Items.Add(CreateItem("Success", Symbol.Check));
        combo.Items.Add(CreateItem("Danger", Symbol.Warning));
    }

    private static Fui.ComboBoxItem CreateItem(string content, Symbol symbol) => new()
    {
        Content = content,
        Icon = symbol
    };
}

[DemoPage("TextBlock", "基础", 15)]
public sealed class TextBlockPage : DemoPageBase
{
    public TextBlockPage()
    {
        var block = new Fui.TextBlock
        {
            Text = "FlyScreen.Ui Typography",
            FontTypography = FontTypography.Subtitle
        };
        var combo = new Fui.ComboBox
        {
            Width = 220,
            ItemsSource = Enum.GetValues<FontTypography>(),
            SelectedItem = FontTypography.Subtitle
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is FontTypography t)
                block.FontTypography = t;
        };
        Content = DemoUi.Build(
            block,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Label("FontTypography"),
                    combo
                }
            },
            () => $"""
                   <ui:TextBlock Text="FlyScreen.Ui Typography" FontTypography="{block.FontTypography}" />
                   """,
            () => """
                  var block = new TextBlock { Text = "...", FontTypography = FontTypography.Subtitle };
                  """);
    }
}

[DemoPage("SymbolIcon", "图标", 10)]
public sealed class SymbolIconPage : DemoPageBase
{
    public SymbolIconPage()
    {
        var icon = new Fui.SymbolIcon(Symbol.Home) { FontSize = 48 };
        var symbols = Enum.GetValues<Symbol>().Where(s => s != Symbol.Empty).ToArray();
        var combo = new Fui.ComboBox { ItemsSource = symbols, SelectedItem = Symbol.Home };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is Symbol s) icon.Symbol = s;
        };
        Content = DemoUi.Build(
            icon,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Label("Symbol"),
                    combo
                }
            },
            () => $"""
                   <ui:SymbolIcon Symbol="{icon.Symbol}" FontSize="48" />
                   """,
            () => """
                  var icon = new SymbolIcon(Symbol.Home) { FontSize = 48 };
                  """);
    }
}

[DemoPage("Card", "表面", 10)]
public sealed class CardPage : DemoPageBase
{
    public CardPage()
    {
        var card = new Fui.Card
        {
            Width = 360,
            Content = DemoUi.Body("Card content"),
            Footer = DemoUi.Hint("Footer")
        };
        Content = DemoUi.Build(
            card,
            DemoUi.Hint("Content + Footer"),
            () => """
                  <ui:Card>
                    <TextBlock Text="Card content"/>
                    <ui:Card.Footer>
                      <TextBlock Text="Footer"/>
                    </ui:Card.Footer>
                  </ui:Card>
                  """,
            () => """
                  var card = new Card { Content = "Card content", Footer = "Footer" };
                  """);
    }
}

[DemoPage("CardControl", "表面", 20)]
public sealed class CardControlPage : DemoPageBase
{
    public CardControlPage()
    {
        // 设置行：左 Icon + Header，右放开关/按钮等操作控件
        var status = new Fui.TextBlock
        {
            Text = "已开启",
            FontTypography = FontTypography.Caption,
            VerticalAlignment = VerticalAlignment.Center
        };
        var toggle = new Fui.ToggleSwitch { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        toggle.Checked += (_, _) => status.Text = "已开启";
        toggle.Unchecked += (_, _) => status.Text = "已关闭";

        var header = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Fui.TextBlock { Text = "通知", FontTypography = FontTypography.BodyStrong },
                new Fui.TextBlock
                {
                    Text = "接收推送与系统提醒",
                    FontTypography = FontTypography.Caption,
                    Margin = new Thickness(0, 2, 0, 0)
                }
            }
        };
        status.Margin = new Thickness(0, 0, 12, 0);

        var card = new Fui.CardControl
        {
            Width = 420,
            Header = header,
            Icon = new Fui.SymbolIcon(Symbol.Message) { FontSize = 20 },
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { status, toggle }
            }
        };

        Content = DemoUi.Build(
            card,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("用途：设置页一行条目。左侧图标+标题，右侧放开关/按钮等。"),
                    DemoUi.Hint("切换开关可看到右侧状态文案变化。", topMargin: 8)
                }
            },
            () => """
                  <ui:CardControl Header="通知" Icon="{ui:SymbolIcon Symbol=Message}">
                    <ui:ToggleSwitch/>
                  </ui:CardControl>
                  """,
            () => """
                  var card = new CardControl
                  {
                      Header = "通知",
                      Icon = new SymbolIcon(Symbol.Message),
                      Content = new ToggleSwitch()
                  };
                  """);
    }
}

[DemoPage("CardAction", "表面", 30)]
public sealed class CardActionPage : DemoPageBase
{
    public CardActionPage()
    {
        var log = DemoUi.Hint("", topMargin: 12);
        var action = new Fui.CardAction
        {
            Width = 360,
            Content = DemoUi.Body("Open settings"),
            Icon = new Fui.SymbolIcon(Symbol.Settings)
        };
        action.Click += (_, _) => log.Text = "CardAction clicked";
        Content = DemoUi.Build(
            new StackPanel { Children = { action, log } },
            DemoUi.BoundCheckBox("IsChevronVisible", action, nameof(Fui.CardAction.IsChevronVisible)),
            () => """
                  <ui:CardAction Icon="{ui:SymbolIcon Symbol=Settings}" Content="Open settings"/>
                  """,
            () => """
                  var action = new CardAction { Content = "Open settings" };
                  """);
    }
}

[DemoPage("CardExpander", "表面", 40)]
public sealed class CardExpanderPage : DemoPageBase
{
    public CardExpanderPage()
    {
        var expander = new Fui.CardExpander
        {
            Width = 400,
            Header = new Fui.TextBlock { Text = "高级选项", FontTypography = FontTypography.BodyStrong },
            Icon = new Fui.SymbolIcon(Symbol.Settings) { FontSize = 18 },
            Content = DemoUi.Body("展开后显示的详细内容。"),
            IsExpanded = true
        };

        Content = DemoUi.Build(
            expander,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("可折叠卡片：点击标题展开/收起；属性与控件双向联动。"),
                    DemoUi.BoundCheckBox("IsExpanded", expander, nameof(Fui.CardExpander.IsExpanded))
                }
            },
            () => """
                  <ui:CardExpander Header="高级选项" IsExpanded="True"
                                   Icon="{ui:SymbolIcon Symbol=Settings}">
                    <ui:TextBlock Text="展开后显示的详细内容。"/>
                  </ui:CardExpander>
                  """,
            () => """
                  var exp = new CardExpander
                  {
                      Header = "高级选项",
                      IsExpanded = true
                  };
                  """);
    }
}

[DemoPage("InfoBar", "反馈", 10)]
public sealed class InfoBarPage : DemoPageBase
{
    public InfoBarPage()
    {
        var bar = new Fui.InfoBar
        {
            Width = 480,
            Title = "Update available",
            Message = "A new version of FlyScreen.Ui is ready.",
            Severity = Fui.InfoBarSeverity.Informational,
            IsOpen = true,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var severity = new Fui.ComboBox { ItemsSource = Enum.GetValues<Fui.InfoBarSeverity>(), SelectedItem = bar.Severity };
        severity.SelectionChanged += (_, _) =>
        {
            if (severity.SelectedItem is Fui.InfoBarSeverity s) bar.Severity = s;
        };
        Content = DemoUi.Build(
            bar,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Label("Severity"),
                    severity,
                    DemoUi.BoundCheckBox("IsOpen", bar, nameof(Fui.InfoBar.IsOpen))
                }
            },
            () => $"""
                   <ui:InfoBar Title="{bar.Title}" Message="{bar.Message}" Severity="{bar.Severity}" />
                   """,
            () => """
                  var bar = new InfoBar { Title = "Update available", Message = "..." };
                  """);
    }
}

[DemoPage("Snackbar", "反馈", 20)]
public sealed class SnackbarPage : DemoPageBase
{
    public SnackbarPage()
    {
        var presenter = new Fui.SnackbarPresenter { Height = 80 };
        var button = new Fui.Button { Content = "Show Snackbar", Appearance = ControlAppearance.Primary };
        button.Click += async (_, _) =>
        {
            var snackbar = new Fui.Snackbar(presenter)
            {
                Title = "Saved",
                Content = "Settings written.",
                Appearance = ControlAppearance.Success,
                Timeout = TimeSpan.FromSeconds(2)
            };
            await snackbar.ShowAsync();
        };
        Content = DemoUi.Build(
            new StackPanel { Children = { button, presenter }, VerticalAlignment = VerticalAlignment.Center },
            DemoUi.Hint("Click to show temporary snackbar"),
            () => """
                  <ui:SnackbarPresenter x:Name="RootSnackbar"/>
                  <!-- code: await new Snackbar(RootSnackbar){ Title="Saved" }.ShowAsync(); -->
                  """,
            () => """
                  var snackbar = new Snackbar(presenter) { Title = "Saved", Content = "Settings written." };
                  await snackbar.ShowAsync();
                  """);
    }
}

[DemoPage("PlaybackSlider", "反馈", 28)]
public sealed class PlaybackSliderPage : DemoPageBase
{
    public PlaybackSliderPage()
    {
        var seek = new Fui.PlaybackSlider
        {
            Kind = Fui.PlaybackSliderKind.Seek,
            Width = 320,
            Value = 350
        };
        var volume = new Fui.PlaybackSlider
        {
            Kind = Fui.PlaybackSliderKind.Volume,
            Value = 70,
            Margin = new Thickness(24, 0, 0, 0)
        };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { seek, volume }
        };
        Content = DemoUi.Build(
            row,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("Seek：青绿色已播轨 + 白点阴影；IsMoveToPointEnabled=False。"),
                    DemoUi.Hint("Volume：竖向渐变轨。对标 VideoWall Playback*。", 8)
                }
            },
            () => """
                  <ui:PlaybackSlider Kind="Seek" Maximum="1000" Value="350"/>
                  <ui:PlaybackSlider Kind="Volume" Value="70"/>
                  """,
            () => """
                  var seek = new PlaybackSlider { Kind = PlaybackSliderKind.Seek };
                  """);
    }
}

[DemoPage("Carousel", "反馈", 29)]
public sealed class CarouselPage : DemoPageBase
{
    public CarouselPage()
    {
        var colors = new[] { "#0B3D3A", "#1D4ED8", "#7C3AED" };
        var items = colors.Select(c => new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)!),
            Child = new Fui.TextBlock
            {
                Text = "Slide",
                FontTypography = FontTypography.Subtitle,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        }).ToList();

        var carousel = new Fui.Carousel
        {
            Width = 420,
            Height = 200,
            ItemsSource = items,
            AutoPlay = true,
            ShowNavigation = true,
            NavigationMode = Fui.CarouselNavigationMode.Hover,
            FallbackContent = new Fui.TextBlock { Text = "无图片时的 Fallback", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };

        Content = DemoUi.Build(
            carousel,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("AutoPlay", carousel, nameof(Fui.Carousel.AutoPlay)),
                    DemoUi.BoundCheckBox("ShowNavigation", carousel, nameof(Fui.Carousel.ShowNavigation), new Thickness(0, 8, 0, 0)),
                    DemoUi.Hint("对标 Installer 轮播 + VideoWall 箭头/圆点；Hover 显导航。", 8)
                }
            },
            () => """
                  <ui:Carousel AutoPlay="True" ShowNavigation="True" NavigationMode="Hover"/>
                  """,
            () => """
                  var carousel = new Carousel { AutoPlay = true, ShowNavigation = true };
                  """);
    }
}

[DemoPage("EmptyState", "反馈", 31)]
public sealed class EmptyStatePage : DemoPageBase
{
    public EmptyStatePage()
    {
        var empty = new Fui.EmptyState
        {
            Title = "暂无内容",
            Description = "添加源或刷新列表后将显示在这里。",
            Icon = new Fui.SymbolIcon(Symbol.List) { FontSize = 36, Foreground = (Brush)FindResource("Muted") },
            Action = new Fui.Button { Content = "添加", Appearance = ControlAppearance.Primary, Height = 34, MinWidth = 88 }
        };
        Content = DemoUi.Build(
            empty,
            DemoUi.Hint("VideoWall / 列表空态共用。"),
            () => """
                  <ui:EmptyState Title="暂无内容" Description="…"/>
                  """,
            () => """
                  var empty = new EmptyState { Title = "暂无内容" };
                  """);
    }
}

[DemoPage("ToolCard", "表面", 50)]
public sealed class ToolCardPage : DemoPageBase
{
    public ToolCardPage()
    {
        var card = new Fui.ToolCard
        {
            Width = 280,
            Title = "视频墙",
            Subtitle = "已安装 · 运行中",
            StatusBrush = (Brush)FindResource("ToolCardRunningBg"),
            Icon = new Fui.SymbolIcon(Symbol.Play) { FontSize = 18 },
            IsProgressVisible = true,
            Progress = 42
        };
        Content = DemoUi.Build(
            card,
            DemoUi.Hint("主壳工具卡；色键 ToolCard* 已在主题。"),
            () => """
                  <ui:ToolCard Title="视频墙" Subtitle="运行中" Progress="42" IsProgressVisible="True"/>
                  """,
            () => """
                  var card = new ToolCard { Title = "视频墙" };
                  """);
    }
}

[DemoPage("ActionToast", "反馈", 32)]
public sealed class ActionToastPage : DemoPageBase
{
    public ActionToastPage()
    {
        var toast = new Fui.ActionToast
        {
            Title = "投影请求",
            Message = "对端请求开启投屏功能。",
            IsOpen = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0)
        };
        Content = DemoUi.Build(
            toast,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("IsOpen", toast, nameof(Fui.ActionToast.IsOpen)),
                    DemoUi.Hint("对标投影 FeatureToast：主/次按钮 + 可选超时。", 8)
                }
            },
            () => """
                  <ui:ActionToast Title="投影请求" Message="…" IsOpen="True"/>
                  """,
            () => """
                  var toast = new ActionToast { Title = "投影请求", IsOpen = true };
                  """);
    }
}

[DemoPage("MediaTransportChrome", "反馈", 33)]
public sealed class MediaTransportChromePage : DemoPageBase
{
    public MediaTransportChromePage()
    {
        var chrome = new Fui.MediaTransportChrome
        {
            Width = 420,
            Height = 220,
            TopBar = new Fui.TextBlock { Text = "示例视频.mp4", Foreground = Brushes.White, FontTypography = FontTypography.Caption },
            BottomBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Fui.Button { Content = "▶", Appearance = ControlAppearance.Transparent, Foreground = Brushes.White, Width = 36, Height = 32, Padding = new Thickness(0) },
                    new Fui.PlaybackSlider { Width = 280, Height = 24, Margin = new Thickness(8, 0, 0, 0), Value = 35 }
                }
            },
            Content = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A")!) }
        };

        Content = DemoUi.Build(
            chrome,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("IsChromeVisible", chrome, nameof(Fui.MediaTransportChrome.IsChromeVisible)),
                    DemoUi.Hint("VideoWall 播放器顶/底运输条壳；内容区放画面。", 8)
                }
            },
            () => """
                  <ui:MediaTransportChrome>
                    <ui:MediaTransportChrome.TopBar>…</ui:MediaTransportChrome.TopBar>
                    <ui:MediaTransportChrome.BottomBar>…</ui:MediaTransportChrome.BottomBar>
                  </ui:MediaTransportChrome>
                  """,
            () => """
                  var chrome = new MediaTransportChrome { IsChromeVisible = true };
                  """);
    }
}

[DemoPage("ProgressRing", "反馈", 30)]
public sealed class ProgressRingPage : DemoPageBase
{
    public ProgressRingPage()
    {
        var ring = new Fui.ProgressRing { Width = 48, Height = 48, IsIndeterminate = false, Progress = 65 };
        Content = DemoUi.Build(
            ring,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("IsIndeterminate", ring, nameof(Fui.ProgressRing.IsIndeterminate)),
                    DemoUi.Hint("默认 Progress=65 确定弧；勾选 IsIndeterminate 看不确定动画")
                }
            },
            () => """
                  <ui:ProgressRing IsIndeterminate="False" Progress="65" Width="48" Height="48"/>
                  """,
            () => """
                  var ring = new ProgressRing { IsIndeterminate = false, Progress = 65 };
                  """);
    }
}

[DemoPage("MessageBox", "反馈", 45)]
public sealed class MessageBoxPage : DemoPageBase
{
    public MessageBoxPage()
    {
        var log = DemoUi.Hint("", topMargin: 12);
        var open = new Fui.Button { Content = "打开 MessageBox", Appearance = ControlAppearance.Primary };
        open.Click += async (_, _) =>
        {
            var box = new Fui.MessageBox
            {
                Title = "确认操作",
                Content = "是否保存当前更改？",
                PrimaryButtonText = "保存",
                SecondaryButtonText = "不保存",
                CloseButtonText = "取消",
                Severity = Fui.InfoBarSeverity.Warning
            };
            var result = await box.ShowDialogAsync();
            log.Text = $"Result: {result}";
        };
        Content = DemoUi.Build(
            new StackPanel { Children = { open, log }, VerticalAlignment = VerticalAlignment.Center },
            DemoUi.Hint("ShowDialogAsync + Primary/Secondary/Close；扩展 Severity。"),
            () => """
                  var box = new MessageBox { Title = "确认", Content = "...", PrimaryButtonText = "确定" };
                  var result = await box.ShowDialogAsync();
                  """,
            () => """
                  await MessageBox.ShowAsync("标题", "内容");
                  """);
    }
}

[DemoPage("Badge", "反馈", 50)]
public sealed class BadgePage : DemoPageBase
{
    public BadgePage()
    {
        var badge = new Fui.Badge { Content = "NEW", Appearance = ControlAppearance.Primary };
        var appearance = new Fui.ComboBox
        {
            Width = 180,
            ItemsSource = Enum.GetValues<ControlAppearance>(),
            SelectedItem = ControlAppearance.Primary
        };
        appearance.SelectionChanged += (_, _) =>
        {
            if (appearance.SelectedItem is ControlAppearance a)
                badge.Appearance = a;
        };
        Content = DemoUi.Build(
            badge,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Label("Appearance"),
                    appearance
                }
            },
            () => """
                  <ui:Badge Appearance="Primary" Content="NEW"/>
                  """,
            () => """
                  var badge = new Badge { Content = "NEW", Appearance = ControlAppearance.Primary };
                  """);
    }
}

[DemoPage("Flyout", "反馈", 55)]
public sealed class FlyoutPage : DemoPageBase
{
    public FlyoutPage()
    {
        var flyout = new Fui.Flyout
        {
            Content = DemoUi.Body("这是 Flyout 内容，点击外部关闭。"),
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        var btn = new Fui.Button { Content = "打开 Flyout", Appearance = ControlAppearance.Secondary };
        flyout.PlacementTarget = btn;
        btn.Click += (_, _) => flyout.IsOpen = true;
        Content = DemoUi.Build(
            new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { btn, flyout }
            },
            DemoUi.BoundCheckBox("IsOpen", flyout, nameof(Fui.Flyout.IsOpen)),
            () => """
                  <ui:Button x:Name="Anchor" Content="打开"/>
                  <ui:Flyout PlacementTarget="{Binding ElementName=Anchor}" IsOpen="True">...</ui:Flyout>
                  """,
            () => """
                  flyout.PlacementTarget = button;
                  flyout.IsOpen = true;
                  """);
    }
}

[DemoPage("ThumbRate", "反馈", 60)]
public sealed class ThumbRatePage : DemoPageBase
{
    public ThumbRatePage()
    {
        var rate = new Fui.ThumbRate { State = Fui.ThumbRateState.None };
        var log = DemoUi.Hint("State: None", topMargin: 12);
        rate.StateChanged += (_, _) => log.Text = $"State: {rate.State}";
        Content = DemoUi.Build(
            new StackPanel { Children = { rate, log }, VerticalAlignment = VerticalAlignment.Center },
            DemoUi.Hint("点击切换 Liked / Disliked；再点取消。"),
            () => """
                  <ui:ThumbRate State="Liked"/>
                  """,
            () => """
                  var rate = new ThumbRate { State = ThumbRateState.None };
                  """);
    }
}

[DemoPage("RatingControl", "反馈", 65)]
public sealed class RatingControlPage : DemoPageBase
{
    public RatingControlPage()
    {
        var rating = new Fui.RatingControl { Value = 3.5, HalfStarEnabled = true };
        Content = DemoUi.Build(
            rating,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("HalfStarEnabled", rating, nameof(Fui.RatingControl.HalfStarEnabled)),
                    DemoUi.BoundCheckBox("IsReadOnly", rating, nameof(Fui.RatingControl.IsReadOnly))
                }
            },
            () => $"""
                   <ui:RatingControl Value="{rating.Value}" HalfStarEnabled="True"/>
                   """,
            () => """
                  var rating = new RatingControl { Value = 3.5, MaxRating = 5 };
                  """);
    }
}

[DemoPage("ContentDialog", "反馈", 40)]
public sealed class ContentDialogPage : DemoPageBase
{
    public ContentDialogPage()
    {
        var root = new Grid();
        var dialogHost = new Fui.ContentDialogHost();
        var resultText = DemoUi.Hint("", topMargin: 12);
        var open = new Fui.Button { Content = "Open dialog", Appearance = ControlAppearance.Danger };
        open.Click += async (_, _) =>
        {
            var dialog = new Fui.ContentDialog
            {
                Title = "Confirm delete",
                Content = DemoUi.Body("This action cannot be undone."),
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel"
            };
            var result = await dialog.ShowAsync(dialogHost);
            resultText.Text = $"Result: {result}";
        };
        root.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { open, resultText }
        });
        root.Children.Add(dialogHost);
        Content = DemoUi.Build(
            root,
            DemoUi.Hint("ContentDialogHost.ShowAsync 隔离浮层"),
            () => """
                  <ui:ContentDialogHost x:Name="DialogHost"/>
                  """,
            () => """
                  var result = await dialog.ShowAsync(dialogHost);
                  """);
    }
}

[DemoPage("TitleBar", "Shell", 10)]
public sealed class TitleBarPage : DemoPageBase
{
    public TitleBarPage()
    {
        var bar = new Fui.TitleBar
        {
            Title = "Sample Window",
            Icon = new Fui.SymbolIcon(Symbol.Home),
            Background = System.Windows.Media.Brushes.Transparent
        };
        Content = DemoUi.Build(
            new Border
            {
                BorderBrush = System.Windows.Media.Brushes.Gray,
                BorderThickness = new Thickness(1),
                Child = bar,
                Height = 48
            },
            new StackPanel
            {
                Children =
                {
                    DemoUi.Label("Title"),
                    new Fui.TextBox { Width = 220 }.Also(t =>
                        t.SetBinding(System.Windows.Controls.TextBox.TextProperty, new Binding(nameof(Fui.TitleBar.Title))
                        {
                            Source = bar,
                            Mode = BindingMode.TwoWay,
                            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                        }))
                }
            },
            () => """
                  <ui:TitleBar Title="Sample Window" Icon="{ui:SymbolIcon Symbol=Home}"/>
                  """,
            () => """
                  var bar = new TitleBar { Title = "Sample Window" };
                  """);
    }
}

[DemoPage("FluentWindow", "Shell", 20)]
public sealed class FluentWindowPage : DemoPageBase
{
    public FluentWindowPage()
    {
        Content = DemoUi.Build(
            DemoUi.Body("Gallery 本身即 FluentWindow。可在独立 Window 中继承 ui:FluentWindow。"),
            DemoUi.Hint("ExtendsContentIntoTitleBar + WindowBackdropType"),
            () => """
                  <ui:FluentWindow ExtendsContentIntoTitleBar="True" WindowBackdropType="Mica">
                    <ui:TitleBar Title="App"/>
                  </ui:FluentWindow>
                  """,
            () => """
                  public partial class MainWindow : FluentWindow { WindowBackdropType = WindowBackdropType.Mica; }
                  """);
    }
}

[DemoPage("NavigationView", "导航", 10)]
public sealed class NavigationViewPage : DemoPageBase
{
    public NavigationViewPage()
    {
        var nav = new Fui.NavigationView
        {
            Height = 360,
            Width = 560,
            PaneTitle = "Demo",
            Content = DemoUi.Body("Select an item")
        };
        nav.MenuItems.Add(new Fui.NavigationViewItem
        {
            Content = "Home",
            Icon = new Fui.SymbolIcon(Symbol.Home)
        });
        nav.MenuItems.Add(new Fui.NavigationViewItem
        {
            Content = "Settings",
            Icon = new Fui.SymbolIcon(Symbol.Settings)
        });
        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedItem is Fui.NavigationViewItem item)
                nav.NavigateContent(DemoUi.Body($"Selected: {item.Content}"));
        };
        Content = DemoUi.Build(
            nav,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("IsPaneOpen", nav, nameof(Fui.NavigationView.IsPaneOpen)),
                    DemoUi.Hint("切换菜单项会入栈；有历史时显示返回。PaneDisplayMode：Left/Top。")
                }
            },
            () => """
                  <ui:NavigationView PaneTitle="Demo" PaneDisplayMode="Left">
                    <ui:NavigationView.MenuItems>
                      <ui:NavigationViewItem Content="Home" Icon="{ui:SymbolIcon Symbol=Home}"/>
                    </ui:NavigationView.MenuItems>
                  </ui:NavigationView>
                  """,
            () => """
                  var nav = new NavigationView { PaneTitle = "Demo" };
                  nav.NavigateContent(page);
                  nav.GoBack();
                  """);
    }
}

[DemoPage("BreadcrumbBar", "导航", 20)]
public sealed class BreadcrumbBarPage : DemoPageBase
{
    public BreadcrumbBarPage()
    {
        var bar = new Fui.BreadcrumbBar();
        bar.Items.Add(new Fui.BreadcrumbBarItem { Content = "Home" });
        bar.Items.Add(new Fui.BreadcrumbBarItem { Content = "Library" });
        bar.Items.Add(new Fui.BreadcrumbBarItem { Content = "Button" });
        var log = DemoUi.Hint("", topMargin: 12);
        bar.ItemClicked += (_, e) => log.Text = $"Clicked[{e.Index}]: {e.Item.Content}";
        Content = DemoUi.Build(
            new StackPanel { Children = { bar, log } },
            DemoUi.Hint("ItemClicked 含 Index；可设 MaxDisplayedItems 折叠中间项"),
            () => """
                  <ui:BreadcrumbBar>
                    <ui:BreadcrumbBarItem Content="Home"/>
                    <ui:BreadcrumbBarItem Content="Library"/>
                  </ui:BreadcrumbBar>
                  """,
            () => """
                  var bar = new BreadcrumbBar();
                  bar.Items.Add(new BreadcrumbBarItem { Content = "Home" });
                  """);
    }
}

[DemoPage("CapsuleBreadcrumbBar", "导航", 22)]
public sealed class CapsuleBreadcrumbBarPage : DemoPageBase
{
    public CapsuleBreadcrumbBarPage()
    {
        var bar = new Fui.CapsuleBreadcrumbBar { HorizontalAlignment = HorizontalAlignment.Left };
        bar.SetItems(new[]
        {
            new FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment { Id = "net", Title = "网络", IsClickable = true },
            new FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment { Id = "pc", Title = "本机", IsClickable = true },
            new FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment { Id = "tools", Title = "工具", IsActive = true, ShowClose = true }
        });
        var log = DemoUi.Hint("", topMargin: 12);
        bar.SegmentClicked += (_, e) => log.Text = $"点击: {e.Segment.Title}";
        bar.SegmentCloseClicked += (_, e) =>
        {
            log.Text = $"关闭: {e.Segment.Title}";
            bar.Items.Remove(e.Segment);
        };
        Content = DemoUi.Build(
            new StackPanel { Children = { bar, log }, VerticalAlignment = VerticalAlignment.Center },
            DemoUi.Hint("步骤式焦点：点击只切换激活胶囊，不移除其它项；可 ShowClose"),
            () => """
                  bar.SetItems(new[] {
                    new CapsuleBreadcrumbSegment { Id="a", Title="网络" },
                    new CapsuleBreadcrumbSegment { Id="b", Title="工具", IsActive=true, ShowClose=true }
                  });
                  """,
            () => """
                  var bar = new CapsuleBreadcrumbBar();
                  bar.SegmentClicked += (_, e) => { /* 已 NavigateTo：仅切换 IsActive */ };
                  """);
    }
}

[DemoPage("PathBreadcrumbBar", "导航", 24)]
public sealed class PathBreadcrumbBarPage : DemoPageBase
{
    public PathBreadcrumbBarPage()
    {
        var bar = new Fui.PathBreadcrumbBar
        {
            Width = 480,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        bar.SetNavState(canBack: true, canForward: false, canUp: true);
        bar.SetItems(new[]
        {
            new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = null, Title = "/", ParentId = null },
            new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "docs", Title = "Documents", ParentId = null },
            new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "proj", Title = "Projects", ParentId = "docs" },
            new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "fly", Title = "FlyScreen", ParentId = "proj" },
            new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "src", Title = "src", ParentId = "fly" }
        });
        bar.SiblingProvider = parentId => parentId switch
        {
            null => new[]
            {
                new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "docs", Title = "Documents", ParentId = null },
                new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "pic", Title = "Pictures", ParentId = null }
            },
            "docs" => new[]
            {
                new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "proj", Title = "Projects", ParentId = "docs" },
                new FlyScreen.Ui.Navigation.PathBreadcrumbItem { Id = "work", Title = "Work", ParentId = "docs" }
            },
            _ => Array.Empty<FlyScreen.Ui.Navigation.PathBreadcrumbItem>()
        };

        var log = DemoUi.Hint("", topMargin: 12);
        bar.SegmentClicked += (_, e) => log.Text = $"段: {e.Item.Title} ({e.Item.Id})";
        bar.PathCommitted += (_, e) => log.Text = $"提交路径: {e.Path}";
        bar.BackClicked += (_, _) => log.Text = "后退";
        bar.RefreshClicked += (_, _) => log.Text = "刷新";

        Content = DemoUi.Build(
            new StackPanel { Children = { bar, log } },
            DemoUi.Hint("透明导航 + 单层地址栏；› 同级菜单；空白处编辑（无嵌套输入框描边）"),
            () => """
                  <ui:PathBreadcrumbBar/>
                  <!-- SetItems / SiblingProvider / SetNavState -->
                  """,
            () => """
                  var bar = new PathBreadcrumbBar();
                  bar.SetItems(items);
                  bar.SiblingProvider = id => siblings;
                  """);
    }
}

[DemoPage("SideNav", "导航", 15)]
public sealed class SideNavPage : DemoPageBase
{
    public SideNavPage()
    {
        var nav = new Fui.SideNav { Height = 360 };
        nav.Items.Add(new Fui.SideNavItem
        {
            Header = "基础",
            Icon = new Fui.SymbolIcon(Symbol.Home)
            {
                FontSize = 18,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F59E0B")!)
            }
        });
        nav.Items.Add(new Fui.SideNavItem
        {
            Header = "网络",
            Icon = new Fui.SymbolIcon(Symbol.Network)
            {
                FontSize = 18,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2563EB")!)
            }
        });
        nav.Items.Add(new Fui.SideNavItem
        {
            Header = "设置",
            Icon = new Fui.SymbolIcon(Symbol.Settings)
            {
                FontSize = 18,
                Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B")!)
            }
        });
        nav.SelectedIndex = 0;
        var hint = DemoUi.Hint("选中：AccentLight；图标自带颜色，不被项 Foreground 洗色。");
        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedItem is Fui.SideNavItem item)
                hint.Text = $"Selected: {item.Header}";
        };

        Content = DemoUi.Build(
            nav,
            new StackPanel
            {
                Children =
                {
                    hint,
                    DemoUi.Hint("对标现网 NavBtn / SideNavBtn；宽 168、行高 40、圆角 8。", 8)
                }
            },
            () => """
                  <ui:SideNav>
                    <ui:SideNavItem Header="基础" Icon="{ui:SymbolIcon Home}"/>
                  </ui:SideNav>
                  """,
            () => """
                  var nav = new SideNav();
                  nav.Items.Add(new SideNavItem { Header = "基础" });
                  nav.SelectedIndex = 0;
                  """);
    }
}

[DemoPage("TabView", "导航", 30)]
public sealed class TabViewPage : DemoPageBase
{
    public TabViewPage()
    {
        var tabs = new Fui.TabView
        {
            Width = 420,
            Height = 280,
            CanAddTabs = true,
            CanReorderTabs = true
        };
        tabs.Items.Add(new Fui.TabViewItem
        {
            Header = "概况",
            Icon = new Fui.SymbolIcon(Symbol.Home) { FontSize = 14 },
            Content = DemoUi.Body("第一个页签内容。")
        });
        tabs.Items.Add(new Fui.TabViewItem
        {
            Header = "详情",
            Icon = new Fui.SymbolIcon(Symbol.List) { FontSize = 14 },
            Content = DemoUi.Body("第二个页签内容。")
        });
        tabs.Items.Add(new Fui.TabViewItem
        {
            Header = "固定",
            Icon = new Fui.SymbolIcon(Symbol.Lock) { FontSize = 14 },
            IsClosable = false,
            Content = DemoUi.Body("不可关闭的页签。")
        });
        // 额外页签用于演示溢出「更多」
        foreach (var (title, symbol) in new (string, Symbol)[]
                 {
                     ("网络", Symbol.Network),
                     ("安全", Symbol.Security),
                     ("日志", Symbol.Log),
                     ("设置", Symbol.Settings),
                     ("帮助", Symbol.Help)
                 })
        {
            tabs.Items.Add(new Fui.TabViewItem
            {
                Header = title,
                Icon = new Fui.SymbolIcon(symbol) { FontSize = 14 },
                Content = DemoUi.Body($"{title} 页签内容。")
            });
        }

        tabs.TabAdding += (_, e) =>
        {
            e.TabItem = new Fui.TabViewItem
            {
                Header = $"新建 {tabs.Items.Count + 1}",
                Icon = new Fui.SymbolIcon(Symbol.Add) { FontSize = 14 },
                Content = DemoUi.Body("通过 + 新增的页签。")
            };
        };

        Content = DemoUi.Build(
            tabs,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("Icon 可选；过宽显示「⋯」更多，点溢出项会移到最左并激活。"),
                    DemoUi.BoundCheckBox("CanAddTabs", tabs, nameof(Fui.TabView.CanAddTabs), new Thickness(0, 12, 0, 0)),
                    DemoUi.BoundCheckBox("CanReorderTabs", tabs, nameof(Fui.TabView.CanReorderTabs)),
                    DemoUi.Label("CloseButtonOverlayMode", 12),
                    DemoUi.EnumCombo(tabs.CloseButtonOverlayMode, v => tabs.CloseButtonOverlayMode = v),
                    DemoUi.Label("CloseButtonPosition", 12),
                    DemoUi.EnumCombo(tabs.CloseButtonPosition, v => tabs.CloseButtonPosition = v)
                }
            },
            () => """
                  <ui:TabView CanAddTabs="True">
                    <ui:TabViewItem Header="概况" Icon="{ui:SymbolIcon Symbol=Home}">...</ui:TabViewItem>
                    <ui:TabViewItem Header="固定" IsClosable="False">...</ui:TabViewItem>
                  </ui:TabView>
                  """,
            () => """
                  var tabs = new TabView { CanAddTabs = true };
                  tabs.Items.Add(new TabViewItem {
                    Header = "概况",
                    Icon = new SymbolIcon(Symbol.Home) { FontSize = 14 }
                  });
                  """);
    }
}

[DemoPage("ListBox", "列表", 5)]
public sealed class ListBoxPage : DemoPageBase
{
    public ListBoxPage()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"Item {i:00}").ToArray();

        var list = new Fui.ListBox
        {
            Width = 240,
            Height = 280,
            ItemsSource = names
        };

        var small = new Fui.ListBox
        {
            Width = 240,
            Height = 280,
            Margin = new Thickness(16, 0, 0, 0),
            ItemsSource = names
        };
        small.SetResourceReference(FrameworkElement.StyleProperty, "FlyListBox.Small");

        var preview = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { list, small }
        };

        var multiChk = new Fui.CheckBox { Content = "允许多选", Margin = new Thickness(0, 8, 0, 0) };
        multiChk.Checked += (_, _) =>
        {
            list.SelectionMode = SelectionMode.Extended;
            small.SelectionMode = SelectionMode.Extended;
        };
        multiChk.Unchecked += (_, _) =>
        {
            list.SelectionMode = SelectionMode.Single;
            small.SelectionMode = SelectionMode.Single;
        };

        Content = DemoUi.Build(
            preview,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("ListBox 对标 HandyControl：圆角项、项间距、Accent 选中；色板用主题资源。"),
                    DemoUi.Hint("右侧为 FlyListBox.Small。", topMargin: 8),
                    multiChk
                }
            },
            () => """
                  <ui:ListBox ItemsSource="{Binding}" Width="240" Height="280"/>
                  <ui:ListBox Style="{StaticResource FlyListBox.Small}" ItemsSource="{Binding}"/>
                  """,
            () => """
                  var list = new ListBox { ItemsSource = names };
                  var small = new ListBox { ItemsSource = names };
                  small.SetResourceReference(FrameworkElement.StyleProperty, "FlyListBox.Small");
                  """);
    }
}

[DemoPage("ListView", "列表", 10)]
public sealed class ListViewPage : DemoPageBase
{
    public ListViewPage()
    {
        var data = Enumerable.Range(1, 20).Select(i => new
        {
            Index = i,
            Name = $"Name{i:00}",
            Remark = i % 2 == 0 ? "HandyControl style" : "Card row"
        }).ToArray();

        var list = new Fui.ListView
        {
            Width = 520,
            Height = 360,
            ItemsSource = data,
            View = new Fui.GridView
            {
                Columns =
                {
                    new Fui.GridViewColumn { Header = "Index", DisplayMemberBinding = new Binding("Index"), Width = 80 },
                    new Fui.GridViewColumn { Header = "Name", DisplayMemberBinding = new Binding("Name"), Width = 140 },
                    new Fui.GridViewColumn { Header = "Remark", DisplayMemberBinding = new Binding("Remark"), Width = 220 }
                }
            }
        };

        var small = new Fui.ListView
        {
            Width = 520,
            Height = 180,
            Margin = new Thickness(0, 16, 0, 0),
            ItemsSource = data,
            View = new Fui.GridView
            {
                Columns =
                {
                    new Fui.GridViewColumn { Header = "Index", DisplayMemberBinding = new Binding("Index"), Width = 80 },
                    new Fui.GridViewColumn { Header = "Name", DisplayMemberBinding = new Binding("Name"), Width = 140 },
                    new Fui.GridViewColumn { Header = "Remark", DisplayMemberBinding = new Binding("Remark"), Width = 220 }
                }
            }
        };
        small.SetResourceReference(FrameworkElement.StyleProperty, "FlyListView.Small");

        Content = DemoUi.Build(
            new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { list, small }
            },
            DemoUi.Hint("严格 HandyControl ListView：圆角卡片行、项间距、Accent 选中、透明表头；下方 Small。"),
            () => """
                  <ui:ListView ItemsSource="{Binding}">
                    <ui:ListView.View>
                      <ui:GridView>
                        <ui:GridViewColumn Header="Index" Width="80" DisplayMemberBinding="{Binding Index}"/>
                        <ui:GridViewColumn Header="Name" Width="140" DisplayMemberBinding="{Binding Name}"/>
                      </ui:GridView>
                    </ui:ListView.View>
                  </ui:ListView>
                  """,
            () => """
                  var list = new ListView { ItemsSource = data };
                  list.View = new GridView { Columns = { ... } };
                  """);
    }
}

[DemoPage("GridView", "列表", 15)]
public sealed class GridViewPage : DemoPageBase
{
    public GridViewPage()
    {
        var items = Enumerable.Range(1, 24).Select(i => new
        {
            First = $"Name{i:00}",
            Last = $"Last{i:00}",
            Title = i % 2 == 0 ? "Engineer" : "Designer",
            Year = $"{1980 + (i % 40)}",
            Field = i % 3 == 0 ? "UI" : "Data"
        }).ToArray();

        var list = new Fui.ListView
        {
            Width = 560,
            Height = 360,
            ItemsSource = items,
            View = new Fui.GridView
            {
                Columns =
                {
                    new Fui.GridViewColumn { Header = "First", DisplayMemberBinding = new Binding("First"), Width = 100 },
                    new Fui.GridViewColumn { Header = "Last", DisplayMemberBinding = new Binding("Last"), Width = 120 },
                    new Fui.GridViewColumn { Header = "Title", DisplayMemberBinding = new Binding("Title"), Width = 160 },
                    new Fui.GridViewColumn { Header = "Year", DisplayMemberBinding = new Binding("Year"), Width = 100 },
                    new Fui.GridViewColumn { Header = "Field", DisplayMemberBinding = new Binding("Field"), Width = 120 }
                }
            }
        };

        Content = DemoUi.Build(
            list,
            DemoUi.Hint("HandyControl：GridView 挂在 ListView.View，行仍是卡片。"),
            () => """
                  <ui:ListView>
                    <ui:ListView.View>
                      <ui:GridView>...</ui:GridView>
                    </ui:ListView.View>
                  </ui:ListView>
                  """,
            () => """
                  var list = new ListView { ItemsSource = items };
                  list.View = new GridView { ... };
                  """);
    }
}

[DemoPage("TreeGrid", "列表", 30)]
public sealed class TreeGridPage : DemoPageBase
{
    public TreeGridPage()
    {
        var tree = new Fui.TreeGrid { Width = 680, Height = 360 };
        tree.Headers!.Add(new Fui.TreeGridHeader { Title = "类型", Group = "type", Width = 120 });
        tree.Headers.Add(new Fui.TreeGridHeader { Title = "负责人", Group = "owner", Width = 120 });
        tree.Headers.Add(new Fui.TreeGridHeader { Title = "进度", Group = "progress", Width = 100 });
        tree.Headers.Add(new Fui.TreeGridHeader { Title = "状态", Group = "status", Width = 100 });

        static System.Collections.Hashtable V(string type, string owner, string progress, string status) => new()
        {
            ["type"] = type,
            ["owner"] = owner,
            ["progress"] = progress,
            ["status"] = status
        };

        var root = new Fui.TreeGridItem
        {
            Header = "FlyScreen.Ui",
            IsExpanded = true,
            Values = V("Solution", "Team", "80%", "Active")
        };
        root.Items.Add(new Fui.TreeGridItem
        {
            Header = "Controls",
            IsExpanded = true,
            Values = V("Folder", "UI", "60%", "WIP")
        }.Also(c =>
        {
            c.Items.Add(new Fui.TreeGridItem { Header = "ListView", Values = V("Control", "A", "100%", "Done") });
            c.Items.Add(new Fui.TreeGridItem { Header = "DataGrid", Values = V("Control", "A", "100%", "Done") });
        }));
        root.Items.Add(new Fui.TreeGridItem
        {
            Header = "Themes",
            Values = V("Folder", "UI", "90%", "Active")
        }.Also(t =>
        {
            t.Items.Add(new Fui.TreeGridItem { Header = "Light", Values = V("Theme", "C", "100%", "Done") });
            t.Items.Add(new Fui.TreeGridItem { Header = "Dark", Values = V("Theme", "C", "100%", "Done") });
        }));
        tree.Items.Add(root);

        Content = DemoUi.Build(
            tree,
            DemoUi.Hint("HC 无 TreeGrid；视觉对标 HC 卡片行（圆角/项间距）。"),
            () => """
                  <ui:TreeGrid>
                    <ui:TreeGridItem Header="Root" IsExpanded="True"/>
                  </ui:TreeGrid>
                  """,
            () => """
                  var tree = new TreeGrid();
                  """);
    }
}

[DemoPage("DataGrid", "列表", 20)]
public sealed class DataGridPage : DemoPageBase
{
    public DataGridPage()
    {
        var rows = Enumerable.Range(1, 24).Select(i => new DemoRow(
            $"控件{i:00}",
            i % 2 == 0 ? "列表" : "基础",
            i % 3 == 0 ? "Data" : "Input",
            i % 4 == 0 ? "Stable" : "Preview",
            (i * 13) % 100,
            i % 2 == 0)).ToArray();

        var grid = new Fui.DataGrid
        {
            Width = 640,
            Height = 360,
            ItemsSource = rows,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column
        };
        Fui.DataGridAttach.SetShowRowNumber(grid, true);

        grid.Columns.Add(new DataGridTextColumn { Header = "控件", Binding = new Binding(nameof(DemoRow.Name)), Width = 110 });
        grid.Columns.Add(new DataGridTextColumn { Header = "分类", Binding = new Binding(nameof(DemoRow.Category)), Width = 90 });
        grid.Columns.Add(new DataGridTextColumn { Header = "分组", Binding = new Binding(nameof(DemoRow.Group)), Width = 100 });
        grid.Columns.Add(new DataGridTextColumn { Header = "阶段", Binding = new Binding(nameof(DemoRow.Stage)), Width = 90 });
        grid.Columns.Add(new DataGridTextColumn { Header = "进度", Binding = new Binding(nameof(DemoRow.Score)), Width = 70 });
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "就绪", Binding = new Binding(nameof(DemoRow.Ready)), Width = 70 });

        Content = DemoUi.Build(
            grid,
            DemoUi.Hint("严格 HandyControl DataGrid：卡片行、无格线、表头透明、行号（DataGridAttach.ShowRowNumber）。"),
            () => """
                  <ui:DataGrid controls:DataGridAttach.ShowRowNumber="True"/>
                  """,
            () => """
                  DataGridAttach.SetShowRowNumber(grid, true);
                  """);
    }

    private sealed record DemoRow(
        string Name, string Category, string Group, string Stage, int Score, bool Ready);
}

[DemoPage("ProgressBar", "反馈", 25)]
public sealed class ProgressBarPage : DemoPageBase
{
    public ProgressBarPage()
    {
        var bar = new Fui.ProgressBar
        {
            Width = 280,
            Height = 8,
            Minimum = 0,
            Maximum = 100,
            Value = 65,
            IsIndeterminate = false
        };
        Content = DemoUi.Build(
            bar,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("IsIndeterminate", bar, nameof(Fui.ProgressBar.IsIndeterminate)),
                    DemoUi.Hint($"Value={bar.Value}（确定进度）", topMargin: 8)
                }
            },
            () => $"""
                  <ui:ProgressBar Value="{bar.Value}" Minimum="0" Maximum="100" Width="280"/>
                  """,
            () => """
                  var bar = new ProgressBar { Value = 65, IsIndeterminate = false };
                  """);
    }
}

[DemoPage("ToolBar", "基础", 65)]
public sealed class ToolBarPage : DemoPageBase
{
    public ToolBarPage()
    {
        var bar = new Fui.ToolBar
        {
            Width = 420,
            DisplayMode = Fui.ToolBarDisplayMode.Auto,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        bar.Items.Add(new Fui.ToolBarItem { Header = "主页", Icon = new Fui.SymbolIcon(Symbol.Home), Dock = Fui.ToolBarItemDock.Left });
        bar.Items.Add(new Fui.ToolBarItem { Header = "搜索", Icon = new Fui.SymbolIcon(Symbol.Search), Dock = Fui.ToolBarItemDock.Left });
        bar.Items.Add(new Fui.ToolBarItem { Header = "新建", Icon = new Fui.SymbolIcon(Symbol.Add), Dock = Fui.ToolBarItemDock.Left });
        bar.Items.Add(new Fui.ToolBarItem { Header = "保存", Icon = new Fui.SymbolIcon(Symbol.Save), Dock = Fui.ToolBarItemDock.Left });
        bar.Items.Add(new Fui.ToolBarItem { Header = "设置", Icon = new Fui.SymbolIcon(Symbol.Settings), Dock = Fui.ToolBarItemDock.Right });
        bar.Items.Add(new Fui.ToolBarItem { Header = "更多设置", Icon = new Fui.SymbolIcon(Symbol.More), Dock = Fui.ToolBarItemDock.Right });

        var mode = new Fui.ComboBox { Width = 180 };
        mode.Items.Add(Fui.ToolBarDisplayMode.Auto);
        mode.Items.Add(Fui.ToolBarDisplayMode.IconAndText);
        mode.Items.Add(Fui.ToolBarDisplayMode.IconOnly);
        mode.SelectedItem = bar.DisplayMode;
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedItem is Fui.ToolBarDisplayMode m)
                bar.DisplayMode = m;
        };

        var width = new Fui.NumberBox
        {
            Width = 120,
            Minimum = 180,
            Maximum = 720,
            Value = bar.Width,
            SmallChange = 20
        };
        width.ValueChanged += (_, _) =>
        {
            if (width.Value is { } v)
                bar.Width = v;
        };

        Content = DemoUi.Build(
            bar,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("Auto：很宽时图标+文字；显示不全时隐藏文字只留图标；图标仍不全时加入「更多」（菜单内图标+文字）。"),
                    DemoUi.Label("DisplayMode", topMargin: 8),
                    mode,
                    DemoUi.Label("Width", topMargin: 8),
                    width
                }
            },
            () => """
                  <ui:ToolBar DisplayMode="Auto">
                    <ui:ToolBarItem Header="主页" Dock="Left" Icon="{ui:SymbolIcon Symbol=Home}"/>
                    <ui:ToolBarItem Header="设置" Dock="Right" Icon="{ui:SymbolIcon Symbol=Settings}"/>
                  </ui:ToolBar>
                  """,
            () => """
                  var bar = new ToolBar { DisplayMode = ToolBarDisplayMode.Auto };
                  bar.Items.Add(new ToolBarItem { Header = "主页", Dock = ToolBarItemDock.Left, Icon = new SymbolIcon(Symbol.Home) });
                  """);
    }
}

[DemoPage("DropDownButton", "基础", 70)]
public sealed class DropDownButtonPage : DemoPageBase
{
    public DropDownButtonPage()
    {
        var btn = new Fui.DropDownButton { Content = "操作" };
        var menu = new ContextMenu();
        menu.Items.Add(new Fui.MenuItem { Header = "复制", Icon = new Fui.SymbolIcon(Symbol.Copy) });
        menu.Items.Add(new Fui.MenuItem { Header = "粘贴", Icon = new Fui.SymbolIcon(Symbol.Copy) });
        btn.Flyout = menu;
        Content = DemoUi.Build(btn, DemoUi.Hint("Flyout = ContextMenu"),
            () => """
                  <ui:DropDownButton Content="操作">
                    <ui:DropDownButton.Flyout>
                      <ContextMenu>...</ContextMenu>
                    </ui:DropDownButton.Flyout>
                  </ui:DropDownButton>
                  """,
            () => """
                  var btn = new DropDownButton { Content = "操作", Flyout = menu };
                  """);
    }
}

[DemoPage("SplitButton", "基础", 75)]
public sealed class SplitButtonPage : DemoPageBase
{
    public SplitButtonPage()
    {
        var log = DemoUi.Hint("点击主区触发主操作；点右侧展开菜单。", topMargin: 0);
        var btn = new Fui.SplitButton { Content = "保存" };
        var menu = new ContextMenu();
        menu.Items.Add(new Fui.MenuItem { Header = "另存为…", Icon = new Fui.SymbolIcon(Symbol.Save) });
        menu.Items.Add(new Fui.MenuItem { Header = "导出…", Icon = new Fui.SymbolIcon(Symbol.Share) });
        btn.Flyout = menu;
        btn.Click += (_, _) => log.Text = "主按钮：保存";
        Content = DemoUi.Build(btn, new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("主按钮点击 + 右侧下拉（需设置 Flyout）"),
                    log
                }
            },
            () => """
                  <ui:SplitButton Content="保存">
                    <ui:SplitButton.Flyout>
                      <ContextMenu>
                        <ui:MenuItem Header="另存为…"/>
                        <ui:MenuItem Header="导出…"/>
                      </ContextMenu>
                    </ui:SplitButton.Flyout>
                  </ui:SplitButton>
                  """,
            () => """
                  var btn = new SplitButton { Content = "保存" };
                  btn.Flyout = new ContextMenu
                  {
                      Items =
                      {
                          new MenuItem { Header = "另存为…" },
                          new MenuItem { Header = "导出…" }
                      }
                  };
                  """);
    }
}

[DemoPage("Anchor", "基础", 80)]
public sealed class AnchorPage : DemoPageBase
{
    public AnchorPage()
    {
        var a = new Fui.Anchor { Content = "打开文档", NavigateUri = new Uri("https://example.com") };
        Content = DemoUi.Build(a, DemoUi.Hint("NavigateUri 超链接"),
            () => """
                  <ui:Anchor Content="打开文档" NavigateUri="https://example.com"/>
                  """,
            () => """
                  var a = new Anchor { Content = "打开文档", NavigateUri = new Uri("https://example.com") };
                  """);
    }
}

[DemoPage("AutoSuggestBox", "基础", 85)]
public sealed class AutoSuggestBoxPage : DemoPageBase
{
    public AutoSuggestBoxPage()
    {
        var box = new Fui.AutoSuggestBox
        {
            Width = 280,
            PlaceholderText = "搜索控件…",
            Icon = new Fui.SymbolIcon(Symbol.Search),
            IconPlacement = Fui.IconPlacement.Right,
            ItemsSource = new[] { "Button", "ProgressBar", "NavigationView", "DataGrid", "TreeView" }
        };
        var placement = new Fui.ComboBox { Width = 180 };
        placement.Items.Add(Fui.IconPlacement.Left);
        placement.Items.Add(Fui.IconPlacement.Right);
        placement.SelectedItem = box.IconPlacement;
        placement.SelectionChanged += (_, _) =>
        {
            if (placement.SelectedItem is Fui.IconPlacement p)
                box.IconPlacement = p;
        };
        var log = DemoUi.Hint("", topMargin: 8);
        box.SuggestionChosen += (_, e) => log.Text = $"Chosen: {e.SelectedItem}";
        box.QuerySubmitted += (_, e) => log.Text = $"Query: {e.QueryText}";
        Content = DemoUi.Build(box, new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("输入过滤建议；放大镜可通过 IconPlacement 放左/右。"),
                    DemoUi.Label("IconPlacement", topMargin: 8),
                    placement,
                    log
                }
            },
            () => """
                  <ui:AutoSuggestBox PlaceholderText="搜索…"
                                     Icon="{ui:SymbolIcon Search}"
                                     IconPlacement="Right"
                                     ItemsSource="{Binding}"/>
                  """,
            () => """
                  var box = new AutoSuggestBox
                  {
                      PlaceholderText = "搜索…",
                      Icon = new SymbolIcon(Symbol.Search),
                      IconPlacement = IconPlacement.Right,
                      ItemsSource = items
                  };
                  """);
    }
}

[DemoPage("CalendarDatePicker", "基础", 90)]
public sealed class CalendarDatePickerPage : DemoPageBase
{
    public CalendarDatePickerPage()
    {
        var picker = new Fui.CalendarDatePicker { Width = 220, SelectedDate = DateTime.Today };
        Content = DemoUi.Build(picker, DemoUi.Hint("SelectedDate"),
            () => """
                  <ui:CalendarDatePicker SelectedDate="2026-12-04"/>
                  """,
            () => """
                  var picker = new CalendarDatePicker { SelectedDate = DateTime.Today };
                  """);
    }
}

[DemoPage("TimePicker", "基础", 95)]
public sealed class TimePickerPage : DemoPageBase
{
    public TimePickerPage()
    {
        var picker = new Fui.TimePicker { Width = 180, SelectedTime = DateTime.Now.TimeOfDay };
        Content = DemoUi.Build(picker, DemoUi.Hint("SelectedTime / ClockIdentifier"),
            () => """
                  <ui:TimePicker ClockIdentifier="24HourClock"/>
                  """,
            () => """
                  var picker = new TimePicker { SelectedTime = TimeSpan.FromHours(14) };
                  """);
    }
}

[DemoPage("RichTextBox", "基础", 100)]
public sealed class RichTextBoxPage : DemoPageBase
{
    public RichTextBoxPage()
    {
        var box = new Fui.RichTextBox { Width = 320, Height = 120, PlaceholderText = "输入富文本…" };
        Content = DemoUi.Build(box, DemoUi.Hint("PlaceholderText"),
            () => """
                  <ui:RichTextBox PlaceholderText="输入富文本…"/>
                  """,
            () => """
                  var box = new RichTextBox { PlaceholderText = "输入富文本…" };
                  """);
    }
}

[DemoPage("InfoBadge", "反馈", 55)]
public sealed class InfoBadgePage : DemoPageBase
{
    public InfoBadgePage()
    {
        var badge = new Fui.InfoBadge { Value = "3", Severity = Fui.InfoBadgeSeverity.Critical };
        Content = DemoUi.Build(badge, DemoUi.Hint("Severity + Value"),
            () => """
                  <ui:InfoBadge Value="3" Severity="Critical"/>
                  """,
            () => """
                  var badge = new InfoBadge { Value = "3", Severity = InfoBadgeSeverity.Critical };
                  """);
    }
}

[DemoPage("CardColor", "表面", 50)]
public sealed class CardColorPage : DemoPageBase
{
    public CardColorPage()
    {
        var card = new Fui.CardColor
        {
            Width = 180,
            Color = System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB),
            Title = "Accent",
            Subtitle = "#2563EB"
        };
        Content = DemoUi.Build(card, DemoUi.Hint("Color / Title / Subtitle"),
            () => """
                  <ui:CardColor Title="Accent" Subtitle="#2563EB"/>
                  """,
            () => """
                  var card = new CardColor { Title = "Accent", Color = Colors.DodgerBlue };
                  """);
    }
}

[DemoPage("TreeView", "列表", 55)]
public sealed class TreeViewPage : DemoPageBase
{
    public TreeViewPage()
    {
        var tree = new Fui.TreeView { Width = 280, Height = 280 };
        var root = new Fui.TreeViewItem { Header = "控件", Icon = new Fui.SymbolIcon(Symbol.Home), IsExpanded = true };
        root.Items.Add(new Fui.TreeViewItem { Header = "Button", Icon = new Fui.SymbolIcon(Symbol.Home) });
        root.Items.Add(new Fui.TreeViewItem { Header = "ProgressBar", Icon = new Fui.SymbolIcon(Symbol.Settings) });
        var child = new Fui.TreeViewItem { Header = "列表", IsExpanded = true };
        child.Items.Add(new Fui.TreeViewItem { Header = "ListView" });
        child.Items.Add(new Fui.TreeViewItem { Header = "DataGrid" });
        root.Items.Add(child);
        tree.Items.Add(root);

        var small = new Fui.TreeView { Width = 280, Height = 160, Margin = new Thickness(0, 16, 0, 0) };
        small.SetResourceReference(FrameworkElement.StyleProperty, "FlyTreeView.Small");
        var sRoot = new Fui.TreeViewItem { Header = "Small", IsExpanded = true };
        sRoot.Items.Add(new Fui.TreeViewItem { Header = "Item A" });
        sRoot.Items.Add(new Fui.TreeViewItem { Header = "Item B" });
        small.Items.Add(sRoot);

        Content = DemoUi.Build(
            new StackPanel { Children = { tree, small } },
            DemoUi.Hint("严格 HandyControl TreeView：层级缩进、展开箭头、Accent 选中；下方 Small。Icon 为本地扩展。"),
            () => """
                  <ui:TreeView>
                    <ui:TreeViewItem Header="控件" IsExpanded="True"/>
                  </ui:TreeView>
                  """,
            () => """
                  var tree = new TreeView();
                  """);
    }
}

[DemoPage("Arc", "其它", 10)]
public sealed class ArcPage : DemoPageBase
{
    public ArcPage()
    {
        var arc = new Fui.Arc
        {
            Width = 64,
            Height = 64,
            Stroke = System.Windows.Media.Brushes.DodgerBlue,
            StrokeThickness = 4,
            StartAngle = 0,
            EndAngle = 270,
            Fill = System.Windows.Media.Brushes.Transparent
        };
        Content = DemoUi.Build(arc, DemoUi.Hint("StartAngle / EndAngle"),
            () => """
                  <ui:Arc Width="64" Height="64" StartAngle="0" EndAngle="270" StrokeThickness="4"/>
                  """,
            () => """
                  var arc = new Arc { StartAngle = 0, EndAngle = 270 };
                  """);
    }
}

[DemoPage("FontIcon", "其它", 20)]
public sealed class FontIconPage : DemoPageBase
{
    public FontIconPage()
    {
        var icon = new Fui.FontIcon { Glyph = "\uE80F", FontSize = 28 };
        Content = DemoUi.Build(icon, DemoUi.Hint("Segoe Fluent Icons Glyph"),
            () => """
                  <ui:FontIcon Glyph="&#xE80F;" FontSize="28"/>
                  """,
            () => """
                  var icon = new FontIcon { Glyph = "\\uE80F" };
                  """);
    }
}

[DemoPage("VirtualizingWrapPanel", "列表", 70)]
public sealed class VirtualizingWrapPanelPage : DemoPageBase
{
    public VirtualizingWrapPanelPage()
    {
        // 可见色块标签，方便看出换行 + 虚拟化滚动
        var palette = new[]
        {
            ("#3B82F6", "Blue"), ("#10B981", "Green"), ("#F59E0B", "Amber"),
            ("#EF4444", "Red"), ("#8B5CF6", "Violet"), ("#06B6D4", "Cyan"),
            ("#EC4899", "Pink"), ("#84CC16", "Lime")
        };
        var items = Enumerable.Range(1, 80)
            .Select(i =>
            {
                var (hex, name) = palette[(i - 1) % palette.Length];
                return new WrapDemoItem($"#{i:00}", name, hex);
            })
            .ToArray();

        // ListBox 自带 ScrollViewer，才能把 IScrollInfo 交给 VirtualizingWrapPanel
        var list = new Fui.ListBox
        {
            Width = 360,
            Height = 260,
            BorderThickness = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent,
            ItemsSource = items
        };
        list.SetResourceReference(FrameworkElement.StyleProperty, "FlyListBox.Custom");
        list.ItemContainerStyle = CreateWrapContainerStyle();
        list.ItemTemplate = CreateWrapItemTemplate();
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        ScrollViewer.SetCanContentScroll(list, true);
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);

        var factory = new FrameworkElementFactory(typeof(Fui.VirtualizingWrapPanel));
        factory.SetValue(Fui.VirtualizingWrapPanel.ItemWidthProperty, 84d);
        factory.SetValue(Fui.VirtualizingWrapPanel.ItemHeightProperty, 56d);
        list.ItemsPanel = new ItemsPanelTemplate(factory);

        Content = DemoUi.Build(
            list,
            new StackPanel
            {
                Children =
                {
                    DemoUi.Hint("作 ListBox/ItemsControl 的 ItemsPanel：固定单元换行，滚动只生成可视项。"),
                    DemoUi.Hint("演示 80 个色块；滚轮可验证虚拟化。", topMargin: 8)
                }
            },
            () => """
                  <ui:ListBox Style="{StaticResource FlyListBox.Custom}"
                              ItemsSource="{Binding}" ScrollViewer.CanContentScroll="True">
                    <ui:ListBox.ItemsPanel>
                      <ItemsPanelTemplate>
                        <ui:VirtualizingWrapPanel ItemWidth="84" ItemHeight="56"/>
                      </ItemsPanelTemplate>
                    </ui:ListBox.ItemsPanel>
                  </ui:ListBox>
                  """,
            () => """
                  var list = new ListBox { ItemsSource = items };
                  list.SetResourceReference(FrameworkElement.StyleProperty, "FlyListBox.Custom");
                  list.ItemsPanel = new ItemsPanelTemplate(
                      new FrameworkElementFactory(typeof(VirtualizingWrapPanel)));
                  """);
    }

    private sealed record WrapDemoItem(string Id, string Label, string ColorHex);

    private static Style CreateWrapContainerStyle()
    {
        var style = new Style(typeof(Fui.ListBoxItem));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, System.Windows.Media.Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Fui.ListBoxItem))
        {
            VisualTree = CreateContainerFactory()
        }));
        return style;
    }

    private static FrameworkElementFactory CreateContainerFactory()
    {
        var root = new FrameworkElementFactory(typeof(ContentPresenter));
        root.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        root.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);
        return root;
    }

    private static DataTemplate CreateWrapItemTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.MarginProperty, new Thickness(4));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 6, 8, 6));
        border.SetBinding(Border.BackgroundProperty, new Binding(nameof(WrapDemoItem.ColorHex))
        {
            Converter = HexToBrushConverter.Instance
        });

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);

        var id = new FrameworkElementFactory(typeof(Fui.TextBlock));
        id.SetBinding(Fui.TextBlock.TextProperty, new Binding(nameof(WrapDemoItem.Id)));
        id.SetValue(Fui.TextBlock.FontTypographyProperty, FontTypography.BodyStrong);
        id.SetValue(System.Windows.Controls.TextBlock.ForegroundProperty,
            System.Windows.Media.Brushes.White);

        var label = new FrameworkElementFactory(typeof(Fui.TextBlock));
        label.SetBinding(Fui.TextBlock.TextProperty, new Binding(nameof(WrapDemoItem.Label)));
        label.SetValue(Fui.TextBlock.FontTypographyProperty, FontTypography.Caption);
        label.SetValue(System.Windows.Controls.TextBlock.ForegroundProperty,
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)));

        stack.AppendChild(id);
        stack.AppendChild(label);
        border.AppendChild(stack);
        return new DataTemplate { VisualTree = border };
    }

    private sealed class HexToBrushConverter : IValueConverter
    {
        public static readonly HexToBrushConverter Instance = new();

        public object? Convert(object? value, Type t, object? p, CultureInfo c)
        {
            if (value is not string hex || hex.Length < 7)
                return System.Windows.Media.Brushes.SteelBlue;
            try
            {
                var r = System.Convert.ToByte(hex.Substring(1, 2), 16);
                var g = System.Convert.ToByte(hex.Substring(3, 2), 16);
                var b = System.Convert.ToByte(hex.Substring(5, 2), 16);
                return new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(r, g, b));
            }
            catch
            {
                return System.Windows.Media.Brushes.SteelBlue;
            }
        }

        public object? ConvertBack(object? value, Type t, object? p, CultureInfo c) =>
            Binding.DoNothing;
    }
}

[DemoPage("ClientAreaBorder", "Shell", 30)]
public sealed class ClientAreaBorderPage : DemoPageBase
{
    public ClientAreaBorderPage()
    {
        Content = DemoUi.Build(
            DemoUi.Body("ClientAreaBorder 在最大化时自动补齐 WindowChrome 非客户区边距，常用于 FluentWindow 模板。"),
            DemoUi.Hint("嵌在窗口模板 ContentPresenter 外包一层即可。"),
            () => """
                  <ui:ClientAreaBorder>
                    <ContentPresenter/>
                  </ui:ClientAreaBorder>
                  """,
            () => """
                  // 窗口最大化时 Padding 自动变为非客户区厚度
                  """);
    }
}

[DemoPage("NotifyIcon", "其它", 40)]
public sealed class NotifyIconPage : DemoPageBase
{
    public NotifyIconPage()
    {
        Content = DemoUi.Build(
            DemoUi.Body("NotifyIcon 使用 ShowInTray 控制托盘可见；支持 TooltipText / Menu / Click。"),
            DemoUi.Hint("演示页不默认常驻托盘，避免干扰。"),
            () => """
                  <ui:NotifyIcon TooltipText="FlyScreen" ShowInTray="True"/>
                  """,
            () => """
                  var tray = new NotifyIcon { TooltipText = "FlyScreen", ShowInTray = true };
                  """);
    }
}

[DemoPage("ImageIcon", "其它", 30)]
public sealed class ImageIconPage : DemoPageBase
{
    public ImageIconPage()
    {
        var icon = new Fui.SymbolIcon(Symbol.Home) { FontSize = 32 };
        Content = DemoUi.Build(
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    icon,
                    new Fui.FontIcon { Glyph = "\uE80F", FontSize = 28, Margin = new Thickness(16, 0, 0, 0) }
                }
            },
            DemoUi.Hint("ImageIcon 使用 Source；此处并列展示 Symbol/Font。"),
            () => """
                  <ui:ImageIcon Source="pack://..." FontSize="24"/>
                  """,
            () => """
                  var icon = new ImageIcon { Source = bmp };
                  """);
    }
}

[DemoPage("LoadingOverlay", "反馈", 35)]
public sealed class LoadingOverlayPage : DemoPageBase
{
    public LoadingOverlayPage()
    {
        var overlay = new Fui.LoadingOverlay
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        var host = new Grid
        {
            Width = 320,
            Height = 180,
            Background = System.Windows.Media.Brushes.DimGray,
            Children =
            {
                new Fui.TextBlock
                {
                    Text = "内容区域",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = System.Windows.Media.Brushes.White
                },
                overlay
            }
        };
        var toggle = new Fui.Button { Content = "显示 / 隐藏", Appearance = ControlAppearance.Primary };
        toggle.Click += (_, _) =>
        {
            if (overlay.IsActive)
                overlay.Hide();
            else
                overlay.Show("加载中…");
        };
        var preview = new StackPanel
        {
            Children =
            {
                host,
                toggle.Also(b => b.Margin = new Thickness(0, 12, 0, 0))
            }
        };
        Content = DemoUi.Build(
            preview,
            DemoUi.Hint("短弧旋转遮罩；对标业务 LoadingOverlay。"),
            () => """
                  <Grid>
                    <ui:LoadingOverlay x:Name="Overlay"/>
                  </Grid>
                  """,
            () => """
                  overlay.Show("加载中…");
                  overlay.Hide();
                  """);
    }
}

[DemoPage("ButtonEdit", "基础", 85)]
public sealed class ButtonEditPage : DemoPageBase
{
    public ButtonEditPage()
    {
        var edit = new Fui.ButtonEdit
        {
            Width = 320,
            Placeholder = "选择文件或输入路径",
            Buttons =
            {
                new Fui.ButtonEditItem { Content = "浏览", Mode = Fui.ButtonEditMode.OpenFile, Tip = "选择文件" }
            }
        };
        Content = DemoUi.Build(
            edit,
            DemoUi.Hint("单边框 + 尾部动作钮；对标业务 ButtonEdit。"),
            () => """
                  <ui:ButtonEdit Placeholder="路径">
                    <ui:ButtonEditItem Content="浏览" Mode="OpenFile"/>
                  </ui:ButtonEdit>
                  """,
            () => """
                  var edit = new ButtonEdit { Placeholder = "路径" };
                  edit.Buttons.Add(new ButtonEditItem { Content = "浏览", Mode = ButtonEditMode.OpenFile });
                  """);
    }
}

[DemoPage("SegmentedControl", "基础", 90)]
public sealed class SegmentedControlPage : DemoPageBase
{
    public SegmentedControlPage()
    {
        var seg = new Fui.SegmentedControl
        {
            SelectedIndex = 1,
            Items =
            {
                new Fui.SegmentedControlItem { Content = "1×4" },
                new Fui.SegmentedControlItem { Content = "2×2" },
                new Fui.SegmentedControlItem { Content = "列表" }
            }
        };
        Content = DemoUi.Build(
            seg,
            DemoUi.Hint("对标现网 SegBtn / SegBtnActive（SoftPrimary 选中）。"),
            () => """
                  <ui:SegmentedControl SelectedIndex="1">
                    <ui:SegmentedControlItem Content="1×4"/>
                    <ui:SegmentedControlItem Content="2×2"/>
                  </ui:SegmentedControl>
                  """,
            () => """
                  var seg = new SegmentedControl { SelectedIndex = 0 };
                  seg.Items.Add(new SegmentedControlItem { Content = "A" });
                  """);
    }
}

internal static class FluentExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}

