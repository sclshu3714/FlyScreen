using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = FlyScreen.Ui.Avalonia.Controls;

namespace FlyScreen.Ui.Gallery.Avalonia.Demo;

/// <summary>对标 WPF Gallery DemoLayout：左预览 + 右属性 + 底部 XAML/C# 示例。</summary>
internal sealed class DemoLayout : UserControl
{
    private readonly Func<string> _xaml;
    private readonly Func<string> _csharp;
    private readonly Fui.TextBox _code;
    private readonly Fui.Button _xamlTab;
    private readonly Fui.Button _csharpTab;
    private bool _showCsharp;

    public DemoLayout(Control preview, Control properties, Func<string> xaml, Func<string> csharp)
    {
        _xaml = xaml;
        _csharp = csharp;
        Margin = new Thickness(20, 0, 20, 16);

        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto,200"),
            ColumnDefinitions = new ColumnDefinitions("*,280")
        };
        grid.RowDefinitions[0].MinHeight = 200;
        grid.ColumnDefinitions[0].MinWidth = 280;

        var previewCard = DemoUi.Surface(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(24),
            Content = new Grid { MinHeight = 160, Children = { preview } }
        });
        previewCard.Margin = new Thickness(0, 0, 12, 12);
        grid.Children.Add(previewCard);

        var propsPanel = new DockPanel();
        var propsHeader = new Fui.TextBlock
        {
            Text = "属性",
            FontTypography = FontTypography.BodyStrong,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(propsHeader, Dock.Top);
        propsPanel.Children.Add(propsHeader);
        propsPanel.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = properties
        });
        var propsCard = DemoUi.Surface(propsPanel);
        propsCard.Padding = new Thickness(16);
        propsCard.Margin = new Thickness(0, 0, 0, 12);
        Grid.SetColumn(propsCard, 1);
        grid.Children.Add(propsCard);

        var splitter = new GridSplitter
        {
            Height = 6,
            Background = Brushes.Transparent,
            ResizeDirection = GridResizeDirection.Rows
        };
        Grid.SetRow(splitter, 1);
        Grid.SetColumnSpan(splitter, 2);
        grid.Children.Add(splitter);

        _xamlTab = new Fui.Button { Content = "XAML", Padding = new Thickness(12, 4), Margin = new Thickness(0, 0, 8, 0) };
        _csharpTab = new Fui.Button { Content = "C#", Padding = new Thickness(12, 4) };
        _xamlTab.Click += (_, _) => { _showCsharp = false; RefreshCode(); };
        _csharpTab.Click += (_, _) => { _showCsharp = true; RefreshCode(); };
        var tabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 8),
            Children = { _xamlTab, _csharpTab }
        };
        DockPanel.SetDock(tabs, Dock.Top);

        _code = new Fui.TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            MinHeight = 120
        };
        var codeCard = DemoUi.Surface(new DockPanel { Children = { tabs, _code } });
        codeCard.Padding = new Thickness(12, 8);
        Grid.SetRow(codeCard, 2);
        Grid.SetColumnSpan(codeCard, 2);
        grid.Children.Add(codeCard);

        Content = grid;
        RefreshCode();
    }

    public void RefreshCode()
    {
        _xamlTab.Appearance = _showCsharp ? ControlAppearance.Transparent : ControlAppearance.Secondary;
        _csharpTab.Appearance = _showCsharp ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        _code.Text = _showCsharp ? _csharp() : _xaml();
    }
}

/// <summary>演示页构件，对标 WPF SimpleDemoPages.DemoUi。</summary>
internal static class DemoUi
{
    private static readonly HashSet<string> TrackedProperties =
        ["IsChecked", "Text", "SelectedItem", "SelectedIndex", "Value", "IsOpen", "IsExpanded", "State", "IsPaneOpen"];

    public static Fui.TextBlock Label(string text, double top = 0) => new()
    {
        Text = text,
        FontTypography = FontTypography.BodyStrong,
        Margin = new Thickness(0, top, 0, 4)
    };

    public static Fui.TextBlock Hint(string text, double top = 0) => new()
    {
        Text = text,
        FontTypography = FontTypography.Caption,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.8,
        Margin = new Thickness(0, top, 0, 0)
    };

    public static Fui.TextBlock Body(string text, double top = 0) => new()
    {
        Text = text,
        FontTypography = FontTypography.Body,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, top, 0, 0)
    };

    public static Fui.SymbolIcon Icon(Symbol symbol, double size = 16) => new() { Symbol = symbol, IconSize = size };

    /// <summary>主题卡片表面（CardBackground + StrokeSecondary，圆角 12）。</summary>
    public static Border Surface(Control child, double radius = 12)
    {
        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Child = child
        };
        border.Bind(Border.BackgroundProperty, border.GetResourceObservable("CardBackgroundBrush"));
        border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("StrokeSecondaryBrush"));
        return border;
    }

    /// <summary>
    /// 控件库中部分派生控件（TabView / TabViewItem / NavigationView）未声明 StyleKeyOverride，
    /// 按类型找不到 ControlTheme 时没有模板，这里显式套用基类主题。
    /// </summary>
    public static T WithBaseTheme<T>(T control, Type baseType) where T : StyledElement
    {
        if (global::Avalonia.Application.Current?.TryFindResource(baseType, out var theme) == true && theme is ControlTheme controlTheme)
            control.Theme = controlTheme;
        return control;
    }

    /// <summary>属性勾选与控件 bool / bool? 属性双向同步。</summary>
    public static Fui.CheckBox BoundCheck(string content, AvaloniaObject target, AvaloniaProperty property, double top = 8)
    {
        var chk = new Fui.CheckBox
        {
            Content = content,
            Margin = new Thickness(0, top, 0, 0),
            IsChecked = target.GetValue(property) is true
        };
        var syncing = false;
        chk.PropertyChanged += (_, e) =>
        {
            if (e.Property != ToggleButton.IsCheckedProperty || syncing) return;
            syncing = true;
            target.SetValue(property, chk.IsChecked == true);
            syncing = false;
        };
        target.PropertyChanged += (_, e) =>
        {
            if (e.Property != property || syncing) return;
            syncing = true;
            chk.IsChecked = e.NewValue is true;
            syncing = false;
        };
        return chk;
    }

    public static Fui.CheckBox Check(string content, bool initial, Action<bool> changed, double top = 8)
    {
        var chk = new Fui.CheckBox { Content = content, IsChecked = initial, Margin = new Thickness(0, top, 0, 0) };
        chk.PropertyChanged += (_, e) =>
        {
            if (e.Property == ToggleButton.IsCheckedProperty)
                changed(chk.IsChecked == true);
        };
        return chk;
    }

    public static Fui.ComboBox EnumCombo<T>(T selected, Action<T> changed, double width = 220) where T : struct, Enum
    {
        var combo = new Fui.ComboBox { Width = width, ItemsSource = Enum.GetValues<T>(), SelectedItem = selected };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is T value)
                changed(value);
        };
        return combo;
    }

    public static Fui.TextBox TextEditor(string initial, Action<string> changed, double width = 220)
    {
        var box = new Fui.TextBox { Text = initial, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        box.TextChanged += (_, _) => changed(box.Text ?? string.Empty);
        return box;
    }

    public static Fui.NumberBox NumberEditor(double value, double min, double max, Action<double> changed,
        double step = 1, double width = 140)
    {
        var box = new Fui.NumberBox
        {
            Width = width,
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            Value = value,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        box.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } v)
                changed(v);
        };
        return box;
    }

    public static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }

    public static DemoLayout Build(Control preview, Control properties, Func<string> xaml, Func<string> csharp)
    {
        if (!preview.IsSet(Layoutable.HorizontalAlignmentProperty))
            preview.HorizontalAlignment = HorizontalAlignment.Center;
        if (!preview.IsSet(Layoutable.VerticalAlignmentProperty))
            preview.VerticalAlignment = VerticalAlignment.Center;

        var layout = new DemoLayout(preview, properties, xaml, csharp);
        Hook(properties, layout.RefreshCode);
        Hook(preview, layout.RefreshCode);
        return layout;
    }

    private static void Hook(Control control, Action refresh)
    {
        control.PropertyChanged += (_, e) =>
        {
            if (TrackedProperties.Contains(e.Property.Name))
                refresh();
        };

        switch (control)
        {
            case Panel panel:
                foreach (var child in panel.Children)
                    Hook(child, refresh);
                break;
            case Decorator { Child: { } child }:
                Hook(child, refresh);
                break;
            case ContentControl { Content: Control content }:
                Hook(content, refresh);
                break;
        }
    }
}
