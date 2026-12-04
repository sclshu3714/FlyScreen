using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Typography;
using Microsoft.Maui.Controls.Shapes;
using Fui = FlyScreen.Ui.Maui.Controls;

namespace FlyScreen.Ui.Gallery.Maui.Demo;

/// <summary>对标 WPF Gallery DemoLayout：左预览 + 右属性 + 底部 XAML/C# 示例。</summary>
internal sealed class DemoLayout : Grid
{
    private readonly Func<string> _xaml;
    private readonly Func<string> _csharp;
    private readonly Editor _code;
    private readonly Fui.Button _xamlTab;
    private readonly Fui.Button _csharpTab;
    private bool _showCsharp;

    public DemoLayout(View preview, View properties, Func<string> xaml, Func<string> csharp)
    {
        _xaml = xaml;
        _csharp = csharp;
        Padding = new Thickness(20, 0, 20, 16);
        RowSpacing = 12;
        ColumnSpacing = 12;
        RowDefinitions.Add(new RowDefinition(GridLength.Star));
        RowDefinitions.Add(new RowDefinition(new GridLength(200)));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(280)));

        var previewCard = DemoUi.Surface(new ScrollView
        {
            Orientation = ScrollOrientation.Both,
            Content = new ContentView { Padding = 24, Content = preview }
        });
        previewCard.MinimumHeightRequest = 200;
        this.Add(previewCard, 0, 0);

        var propsGrid = new Grid
        {
            Padding = 16,
            RowSpacing = 8,
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }
        };
        propsGrid.Add(new Fui.TextBlock { Text = "属性", FontTypography = FontTypography.BodyStrong }, 0, 0);
        propsGrid.Add(new ScrollView { Content = properties }, 0, 1);
        this.Add(DemoUi.Surface(propsGrid), 1, 0);

        _xamlTab = Tab("XAML", () => _showCsharp = false);
        _csharpTab = Tab("C#", () => _showCsharp = true);
        _code = new Editor
        {
            IsReadOnly = true,
            FontFamily = "Consolas",
            FontSize = 13,
            BackgroundColor = Colors.Transparent,
            TextColor = ThemeColors.Get("TextPrimary", Colors.Black)
        };
        var codeGrid = new Grid
        {
            Padding = new Thickness(12, 8),
            RowSpacing = 6,
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }
        };
        codeGrid.Add(new HorizontalStackLayout { Spacing = 4, Children = { _xamlTab, _csharpTab } }, 0, 0);
        codeGrid.Add(_code, 0, 1);
        var codeCard = DemoUi.Surface(codeGrid);
        this.Add(codeCard, 0, 1);
        Grid.SetColumnSpan(codeCard, 2);

        RefreshCode();
    }

    public void RefreshCode()
    {
        _xamlTab.Appearance = _showCsharp ? ControlAppearance.Transparent : ControlAppearance.Secondary;
        _csharpTab.Appearance = _showCsharp ? ControlAppearance.Secondary : ControlAppearance.Transparent;
        try
        {
            _code.Text = (_showCsharp ? _csharp : _xaml)().Trim();
        }
        catch (Exception ex)
        {
            _code.Text = ex.Message;
        }
    }

    private Fui.Button Tab(string text, Action select)
    {
        var tab = new Fui.Button { Text = text, Padding = new Thickness(12, 4), MinimumHeightRequest = 28 };
        tab.Clicked += (_, _) =>
        {
            select();
            RefreshCode();
        };
        return tab;
    }
}

/// <summary>演示页常用构件：标签 / 说明 / 属性编辑器 / 卡片表面。</summary>
internal static class DemoUi
{
    public const string FluentIconFont = "Segoe Fluent Icons";

    private static readonly HashSet<string> TrackedProperties =
    [
        "IsChecked", "IsToggled", "Text", "SelectedItem", "SelectedIndex", "Value", "IsOpen", "IsExpanded",
        "State", "IsPaneOpen", "Date", "Time", "SelectedDate", "SelectedTime", "IsEnabled", "Password"
    ];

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
        LineBreakMode = LineBreakMode.WordWrap,
        Margin = new Thickness(0, top, 0, 0)
    };

    public static Fui.TextBlock Body(string text, double top = 0) => new()
    {
        Text = text,
        LineBreakMode = LineBreakMode.WordWrap,
        Margin = new Thickness(0, top, 0, 0)
    };

    public static Fui.SymbolIcon Icon(Symbol symbol, double size = 16) => new(symbol) { IconSize = size };

    /// <summary>Fui.Button / ToolBarItem 的 Icon 仅渲染 ImageSource，用 Segoe Fluent Icons 字形生成。</summary>
    public static FontImageSource Glyph(string glyph, Color? color = null, double size = 16) => new()
    {
        Glyph = glyph,
        FontFamily = FluentIconFont,
        Size = size,
        Color = color ?? ThemeColors.Get("TextPrimary", Colors.Black)
    };

    /// <summary>主题卡片表面（CardBackground + StrokeSecondary，圆角 12）。</summary>
    public static Border Surface(View child, double radius = 12) => new()
    {
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = radius },
        BackgroundColor = ThemeColors.Get("CardBackground", Colors.White),
        Stroke = ThemeColors.Get("StrokeSecondary", Colors.LightGray),
        Content = child
    };

    /// <summary>属性勾选与控件 bool / bool? 属性双向同步。</summary>
    public static View BoundCheck(string label, BindableObject target, BindableProperty property, double top = 8)
    {
        var syncing = false;
        var chk = new Fui.CheckBox { IsChecked = target.GetValue(property) is true };
        chk.CheckedChanged += (_, e) =>
        {
            if (syncing) return;
            syncing = true;
            target.SetValue(property, e.Value);
            syncing = false;
        };
        target.PropertyChanged += (_, e) =>
        {
            if (syncing || e.PropertyName != property.PropertyName) return;
            syncing = true;
            chk.IsChecked = target.GetValue(property) is true;
            syncing = false;
        };
        return CheckRow(chk, label, top);
    }

    public static View Check(string label, bool initial, Action<bool> changed, double top = 8)
    {
        var chk = new Fui.CheckBox { IsChecked = initial };
        chk.CheckedChanged += (_, e) => changed(e.Value);
        return CheckRow(chk, label, top);
    }

    public static Fui.ComboBox EnumPicker<T>(T selected, Action<T> changed, double width = 220) where T : struct, Enum
    {
        var picker = new Fui.ComboBox
        {
            ItemsSource = Enum.GetValues<T>().ToList(),
            SelectedItem = selected,
            WidthRequest = width,
            HorizontalOptions = LayoutOptions.Start
        };
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedItem is T value)
                changed(value);
        };
        return picker;
    }

    public static Fui.TextBox TextEditor(string initial, Action<string> changed, double width = 220)
    {
        var box = new Fui.TextBox { Text = initial, WidthRequest = width, HorizontalOptions = LayoutOptions.Start };
        box.TextChanged += (_, e) => changed(e.NewTextValue ?? string.Empty);
        return box;
    }

    public static Fui.NumberBox NumberEditor(double value, double min, double max, Action<double> changed,
        double step = 1, double width = 160)
    {
        var box = new Fui.NumberBox
        {
            Value = value,
            Minimum = min,
            Maximum = max,
            SmallChange = step,
            WidthRequest = width,
            HorizontalOptions = LayoutOptions.Start
        };
        box.ValueChanged += (_, e) =>
        {
            if (e.NewValue is double v)
                changed(v);
        };
        return box;
    }

    public static VerticalStackLayout Stack(params View[] children)
    {
        var stack = new VerticalStackLayout();
        foreach (var child in children)
            stack.Children.Add(child);
        return stack;
    }

    public static HorizontalStackLayout Row(double spacing, params View[] children)
    {
        var row = new HorizontalStackLayout { Spacing = spacing };
        foreach (var child in children)
        {
            if (!child.IsSet(View.VerticalOptionsProperty))
                child.VerticalOptions = LayoutOptions.Center;
            row.Children.Add(child);
        }
        return row;
    }

    /// <summary>组装演示页；预览默认居中，预览 / 属性区交互后自动刷新示例代码。</summary>
    public static DemoLayout Build(View preview, View properties, Func<string> xaml, Func<string> csharp)
    {
        if (!preview.IsSet(View.HorizontalOptionsProperty))
            preview.HorizontalOptions = LayoutOptions.Center;
        if (!preview.IsSet(View.VerticalOptionsProperty))
            preview.VerticalOptions = LayoutOptions.Center;
        var layout = new DemoLayout(preview, properties, xaml, csharp);
        Hook(preview, layout);
        Hook(properties, layout);
        return layout;
    }

    public static DemoLayout Build(View preview, string hint, Func<string> xaml, Func<string> csharp) =>
        Build(preview, Hint(hint), xaml, csharp);

    private static View CheckRow(Fui.CheckBox chk, string label, double top)
    {
        chk.VerticalOptions = LayoutOptions.Center;
        var text = new Fui.TextBlock { Text = label, VerticalOptions = LayoutOptions.Center };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => chk.IsChecked = !chk.IsChecked;
        text.GestureRecognizers.Add(tap);
        return new HorizontalStackLayout { Spacing = 2, Margin = new Thickness(0, top, 0, 0), Children = { chk, text } };
    }

    private static void Hook(Element element, DemoLayout layout)
    {
        element.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not null && TrackedProperties.Contains(e.PropertyName))
                layout.RefreshCode();
        };
        IEnumerable<IView> children = element switch
        {
            Layout l => l.Children,
            ContentView { Content: { } c } => [c],
            Border { Content: { } c } => [c],
            ScrollView { Content: { } c } => [c],
            _ => []
        };
        foreach (var child in children.OfType<Element>().ToList())
            Hook(child, layout);
    }
}
