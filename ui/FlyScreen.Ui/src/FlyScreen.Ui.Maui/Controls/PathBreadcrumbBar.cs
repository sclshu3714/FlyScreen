using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Navigation;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.Ui.Maui.Controls;

public sealed class PathBreadcrumbSegmentEventArgs : EventArgs
{
    public PathBreadcrumbSegmentEventArgs(PathBreadcrumbItem item) => Item = item;
    public PathBreadcrumbItem Item { get; }
}

public sealed class PathBreadcrumbCommittedEventArgs : EventArgs
{
    public PathBreadcrumbCommittedEventArgs(string path) => Path = path;
    public string Path { get; }
}

/// <summary>
/// 资源管理器风格路径条：透明导航 + 单层地址栏（唯一描边）/ › 同级 / … 折叠 / 空白编辑。
/// </summary>
public class PathBreadcrumbBar : Border
{
    public static readonly BindableProperty PathTextProperty =
        BindableProperty.Create(nameof(PathText), typeof(string), typeof(PathBreadcrumbBar), "/",
            defaultBindingMode: BindingMode.TwoWay);
    public static readonly BindableProperty RootIconGeometryProperty =
        BindableProperty.Create(nameof(RootIconGeometry), typeof(string), typeof(PathBreadcrumbBar));

    private readonly Border _back;
    private readonly Border _forward;
    private readonly Border _up;
    private readonly Border _refresh;
    private readonly Border _address;
    private readonly HorizontalStackLayout _segments = new() { Spacing = 0, VerticalOptions = LayoutOptions.Center };
    private readonly Border _spacer = new()
    {
        BackgroundColor = Colors.Transparent,
        StrokeThickness = 0,
        MinimumWidthRequest = 24,
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill
    };
    private readonly Grid _display = new();
    private readonly Entry _editor;
    private readonly Grid _stage = new();
    private readonly Flyout _menuFlyout = new() { Placement = FlyoutPlacementMode.Bottom };
    private IReadOnlyList<PathBreadcrumbItem> _items = Array.Empty<PathBreadcrumbItem>();
    private bool _editing;
    private bool _canBack;
    private bool _canForward = true;
    private bool _canUp = true;
    private double _pathWidth;

    public PathBreadcrumbBar()
    {
        // 自身无描边：导航透明在外，唯一圆角壳在地址栏
        HeightRequest = 32;
        StrokeThickness = 0;
        BackgroundColor = Colors.Transparent;
        Padding = new Thickness(0);

        _back = CreateNavButton(Symbol.ChevronLeft, () => BackClicked?.Invoke(this, EventArgs.Empty));
        _forward = CreateNavButton(Symbol.ChevronRight, () => ForwardClicked?.Invoke(this, EventArgs.Empty));
        _up = CreateNavButton(Symbol.ChevronUp, () => UpClicked?.Invoke(this, EventArgs.Empty));
        _refresh = CreateNavButton(Symbol.Refresh, () => RefreshClicked?.Invoke(this, EventArgs.Empty));
        var nav = new HorizontalStackLayout
        {
            Spacing = 2,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalOptions = LayoutOptions.Center,
            Children = { _back, _forward, _up, _refresh }
        };

        _editor = FlyInput.Configure(new Entry
        {
            IsVisible = false,
            FontSize = 13,
            BackgroundColor = Colors.Transparent
        });
        // 去掉平台 Entry 外框，避免地址栏内再叠一层输入框
        _editor.HandlerChanged += (_, _) => StripEntryChrome(_editor);
        _editor.Completed += (_, _) => CommitEdit();
        _editor.Unfocused += (_, _) => { if (_editing) CancelEdit(); };

        var dock = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            }
        };
        dock.Add(_segments, 0, 0);
        dock.Add(_spacer, 1, 0);
        _display.Children.Add(dock);

        _stage.Children.Add(_display);
        _stage.Children.Add(_editor);

        _address = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = new Thickness(4, 0, 8, 0),
            VerticalOptions = LayoutOptions.Fill,
            Content = _stage
        };

        var root = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            VerticalOptions = LayoutOptions.Fill
        };
        root.Add(nav, 0, 0);
        root.Add(_address, 1, 0);
        Content = root;

        var spacerTap = new TapGestureRecognizer();
        spacerTap.Tapped += (_, _) => EnterEdit();
        _spacer.GestureRecognizers.Add(spacerTap);

        _address.SizeChanged += (_, _) =>
        {
            _pathWidth = _address.Width;
            if (!_editing) RebuildDisplay();
        };

        ThemeService.Changed += (_, _) =>
        {
            ApplyChrome();
            if (!_editing) RebuildDisplay();
        };
        ApplyChrome();
        ApplyNavState();
        SetNavTips("后退", "前进", "上级", "刷新");
    }

    public string PathText { get => (string)GetValue(PathTextProperty); set => SetValue(PathTextProperty, value); }
    public string? RootIconGeometry { get => (string?)GetValue(RootIconGeometryProperty); set => SetValue(RootIconGeometryProperty, value); }
    public Func<string?, IReadOnlyList<PathBreadcrumbItem>>? SiblingProvider { get; set; }
    public event EventHandler? BackClicked;
    public event EventHandler? ForwardClicked;
    public event EventHandler? UpClicked;
    public event EventHandler? RefreshClicked;
    public event EventHandler<PathBreadcrumbSegmentEventArgs>? SegmentClicked;
    public event EventHandler<PathBreadcrumbCommittedEventArgs>? PathCommitted;

    public void SetItems(IReadOnlyList<PathBreadcrumbItem> items)
    {
        _items = items ?? Array.Empty<PathBreadcrumbItem>();
        PathText = BuildPathText(_items);
        if (_editing) CancelEdit();
        else RebuildDisplay();
    }

    public void SetNavState(bool canBack, bool canForward, bool canUp)
    {
        _canBack = canBack;
        _canForward = canForward;
        _canUp = canUp;
        ApplyNavState();
    }

    public void SetNavTips(string back, string forward, string up, string refresh)
    {
        ToolTipProperties.SetText(_back, back);
        ToolTipProperties.SetText(_forward, forward);
        ToolTipProperties.SetText(_up, up);
        ToolTipProperties.SetText(_refresh, refresh);
    }

    private void ApplyChrome()
    {
        BackgroundColor = Colors.Transparent;
        StrokeThickness = 0;
        _address.BackgroundColor = ThemeColors.Get("ControlFill", ThemeColors.Get("CardBackground", Colors.White));
        _address.Stroke = ThemeColors.Get("ControlStroke", ThemeColors.Get("StrokePrimary", Colors.Gray));
        _editor.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        ApplyNavState();
    }

    private void ApplyNavState()
    {
        ApplyNavChrome(_back, _canBack);
        ApplyNavChrome(_forward, _canForward);
        ApplyNavChrome(_up, _canUp);
        ApplyNavChrome(_refresh, true);
    }

    private static void ApplyNavChrome(Border btn, bool enabled)
    {
        btn.Opacity = enabled ? 1 : 0.35;
        btn.InputTransparent = !enabled;
        if (btn.Content is SymbolIcon icon)
            icon.Foreground = ThemeColors.Get("TextPrimary", Colors.Black);
        if (!ListRowChrome.GetIsHovered(btn))
            btn.BackgroundColor = Colors.Transparent;
    }

    private Border CreateNavButton(Symbol symbol, Action onClick)
    {
        var icon = new SymbolIcon(symbol) { IconSize = 14, InputTransparent = true };
        var border = new Border
        {
            WidthRequest = 28,
            HeightRequest = 28,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            Content = icon
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onClick();
        border.GestureRecognizers.Add(tap);
        ListRowChrome.WireHover(border, () =>
        {
            border.BackgroundColor = ListRowChrome.GetIsHovered(border)
                ? ThemeColors.Get("ControlFillHover", Color.FromArgb("#0A000000"))
                : Colors.Transparent;
            icon.Foreground = ThemeColors.Get("TextPrimary", Colors.Black);
        });
        return border;
    }

    private void RebuildDisplay()
    {
        _segments.Children.Clear();
        _segments.Children.Add(CreateRootIcon());

        var visibleStart = ComputeVisibleStart();
        var display = new List<(PathBreadcrumbItem? Item, bool IsOverflow)>();
        if (visibleStart > 0)
            display.Add((null, true));
        for (var i = visibleStart; i < _items.Count; i++)
        {
            var it = _items[i];
            if (IsRootToken(it)) continue;
            display.Add((it, false));
        }

        for (var i = 0; i < display.Count; i++)
        {
            var (item, isOverflow) = display[i];
            if (isOverflow)
            {
                var hidden = _items.Take(visibleStart).Where(x => !IsRootToken(x)).ToList();
                _segments.Children.Add(CreateChevron(parentId: null, overflowHidden: hidden));
                _segments.Children.Add(CreateOverflowChip(hidden));
            }
            else
            {
                _segments.Children.Add(CreateChevron(item!.ParentId));
                _segments.Children.Add(CreateSegmentChip(item, isLast: i == display.Count - 1));
            }
        }
    }

    private int ComputeVisibleStart()
    {
        var avail = _pathWidth;
        if (avail <= 0 || _items.Count == 0) return 0;

        const double icon = 28;
        const double chevron = 18;
        const double overflowChip = 28;
        const double pad = 8;
        var budget = Math.Max(40, avail - icon - pad);

        var widths = new double[_items.Count];
        for (var i = 0; i < _items.Count; i++)
        {
            if (IsRootToken(_items[i]))
            {
                widths[i] = 0;
                continue;
            }
            widths[i] = Math.Max(24, EstimateTextWidth(_items[i].Title) + 16) + chevron;
        }

        var used = 0.0;
        var start = _items.Count;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            if (widths[i] <= 0)
            {
                start = i;
                continue;
            }
            var withOverflow = i > 0 ? overflowChip + chevron : 0;
            if (used + widths[i] + withOverflow > budget && start < _items.Count)
                break;
            used += widths[i];
            start = i;
        }

        return Math.Clamp(start, 0, Math.Max(0, _items.Count - 1));
    }

    private static double EstimateTextWidth(string text) => Math.Max(8, text.Length * 7.2);

    private View CreateRootIcon()
    {
        var glyph = new SymbolIcon(Symbol.Home)
        {
            IconSize = 14,
            Foreground = ThemeColors.Get("TextSecondary", Colors.Gray),
            InputTransparent = true
        };
        var rootItem = _items.FirstOrDefault(i => i.Id is null)
                       ?? _items.FirstOrDefault(IsRootToken)
                       ?? new PathBreadcrumbItem { Id = null, Title = "/", ParentId = null };
        var host = new Border
        {
            WidthRequest = 24,
            HeightRequest = 24,
            Margin = new Thickness(2, 0, 2, 0),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            Content = glyph
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(rootItem));
        host.GestureRecognizers.Add(tap);
        WireHoverChip(host);
        return host;
    }

    private View CreateSegmentChip(PathBreadcrumbItem item, bool isLast)
    {
        var label = new Label
        {
            Text = item.Title,
            FontSize = 13,
            FontAttributes = isLast ? FontAttributes.Bold : FontAttributes.None,
            TextColor = ThemeColors.Get("TextPrimary", Colors.Black),
            VerticalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(6, 0),
            InputTransparent = true
        };
        var chip = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(0, 2),
            VerticalOptions = LayoutOptions.Center,
            Content = label
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(item));
        chip.GestureRecognizers.Add(tap);
        WireHoverChip(chip);
        return chip;
    }

    private View CreateOverflowChip(IReadOnlyList<PathBreadcrumbItem> hidden)
    {
        var glyph = new SymbolIcon(Symbol.Ellipsis)
        {
            IconSize = 14,
            Margin = new Thickness(6, 0),
            Foreground = ThemeColors.Get("TextPrimary", Colors.Black),
            InputTransparent = true
        };
        var chip = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(0, 2),
            VerticalOptions = LayoutOptions.Center,
            Content = glyph
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => ShowMenu(chip, hidden);
        chip.GestureRecognizers.Add(tap);
        WireHoverChip(chip);
        return chip;
    }

    private View CreateChevron(string? parentId, IReadOnlyList<PathBreadcrumbItem>? overflowHidden = null)
    {
        var glyph = new SymbolIcon(Symbol.ChevronRight)
        {
            IconSize = 12,
            Margin = new Thickness(2, 0),
            Foreground = ThemeColors.Get("TextSecondary", Colors.Gray),
            InputTransparent = true
        };
        var canMenu = SiblingProvider is not null || overflowHidden is not null;
        var chip = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 3 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(2),
            MinimumWidthRequest = 16,
            VerticalOptions = LayoutOptions.Center,
            Content = glyph
        };
        if (canMenu)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (overflowHidden is not null)
                {
                    ShowMenu(chip, overflowHidden);
                    return;
                }
                var siblings = SiblingProvider?.Invoke(parentId) ?? Array.Empty<PathBreadcrumbItem>();
                ShowMenu(chip, siblings);
            };
            chip.GestureRecognizers.Add(tap);
            WireHoverChip(chip);
        }
        return chip;
    }

    private void ShowMenu(VisualElement anchor, IReadOnlyList<PathBreadcrumbItem> items)
    {
        var list = new VerticalStackLayout { Spacing = 2, Padding = 6 };
        if (items.Count == 0)
        {
            list.Children.Add(new Label
            {
                Text = "(空)",
                TextColor = ThemeColors.Get("TextSecondary", Colors.Gray),
                Margin = new Thickness(8, 4)
            });
        }
        else
        {
            foreach (var it in items)
            {
                var item = it;
                var row = new Border
                {
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 4 },
                    Padding = new Thickness(10, 6),
                    BackgroundColor = Colors.Transparent,
                    Content = new Label
                    {
                        Text = item.Title,
                        TextColor = ThemeColors.Get("TextPrimary", Colors.Black),
                        InputTransparent = true
                    }
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) =>
                {
                    _menuFlyout.IsOpen = false;
                    SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(item));
                };
                row.GestureRecognizers.Add(tap);
                WireHoverChip(row);
                list.Children.Add(row);
            }
        }

        _menuFlyout.Content = new Border
        {
            StrokeThickness = 1,
            Stroke = ThemeColors.Get("StrokePrimary", Colors.Gray),
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = ThemeColors.Get("PopupBackground", ThemeColors.Get("CardBackground", Colors.White)),
            Content = list
        };
        _menuFlyout.PlacementTarget = anchor;
        _menuFlyout.IsOpen = true;
    }

    private static void WireHoverChip(Border chip)
    {
        ListRowChrome.WireHover(chip, () =>
        {
            chip.BackgroundColor = ListRowChrome.GetIsHovered(chip)
                ? ThemeColors.Get("ControlFillHover", Color.FromArgb("#0A000000"))
                : Colors.Transparent;
        });
    }

    private void EnterEdit()
    {
        if (_editing) return;
        _editing = true;
        _display.IsVisible = false;
        _editor.Text = PathText;
        _editor.IsVisible = true;
        _editor.Focus();
    }

    private void CancelEdit()
    {
        if (!_editing) return;
        _editing = false;
        _editor.IsVisible = false;
        _display.IsVisible = true;
        RebuildDisplay();
    }

    private void CommitEdit()
    {
        if (!_editing) return;
        var text = string.IsNullOrWhiteSpace(_editor.Text) ? "/" : _editor.Text.Trim();
        _editing = false;
        _editor.IsVisible = false;
        _display.IsVisible = true;
        PathText = text;
        PathCommitted?.Invoke(this, new PathBreadcrumbCommittedEventArgs(text));
        RebuildDisplay();
    }

    private static void StripEntryChrome(Entry entry)
    {
        var view = entry.Handler?.PlatformView;
        if (view is null) return;
        var t = view.GetType();
        // WinUI TextBox
        if (t.FullName is not ("Microsoft.UI.Xaml.Controls.TextBox" or "Windows.UI.Xaml.Controls.TextBox"))
            return;
        try
        {
            var thicknessType = t.Assembly.GetType("Microsoft.UI.Xaml.Thickness")
                ?? t.Assembly.GetType("Windows.UI.Xaml.Thickness");
            if (thicknessType is not null)
                t.GetProperty("BorderThickness")?.SetValue(view, Activator.CreateInstance(thicknessType, 0d, 0d, 0d, 0d));
            t.GetProperty("Background")?.SetValue(view, null);
        }
        catch
        {
            // 平台差异忽略
        }
    }

    private static bool IsRootToken(PathBreadcrumbItem i) =>
        i.Id is null && (i.Title == "/" || i.Title == "\\");

    private static string BuildPathText(IReadOnlyList<PathBreadcrumbItem> items)
    {
        var parts = items.Where(i => !IsRootToken(i)).Select(i => i.Title).ToList();
        return parts.Count == 0 ? "/" : "/" + string.Join("/", parts);
    }
}
