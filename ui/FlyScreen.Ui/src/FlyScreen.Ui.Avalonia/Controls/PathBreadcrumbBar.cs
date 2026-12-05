using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Navigation;

namespace FlyScreen.Ui.Avalonia.Controls;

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
    public static readonly StyledProperty<string> PathTextProperty =
        AvaloniaProperty.Register<PathBreadcrumbBar, string>(nameof(PathText), "/");
    public static readonly StyledProperty<string?> RootIconGeometryProperty =
        AvaloniaProperty.Register<PathBreadcrumbBar, string?>(nameof(RootIconGeometry));

    private readonly Border _back;
    private readonly Border _forward;
    private readonly Border _up;
    private readonly Border _refresh;
    private readonly Border _address;
    private readonly StackPanel _segments = new()
    {
        Orientation = Orientation.Horizontal,
        VerticalAlignment = VerticalAlignment.Center,
        Spacing = 0
    };
    private readonly Border _spacer = new()
    {
        Background = Brushes.Transparent,
        MinWidth = 24,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        Cursor = new Cursor(StandardCursorType.Ibeam)
    };
    private readonly DockPanel _display = new() { LastChildFill = true };
    private readonly global::Avalonia.Controls.TextBox _editor;
    private readonly Panel _stage;
    private IReadOnlyList<PathBreadcrumbItem> _items = Array.Empty<PathBreadcrumbItem>();
    private bool _editing;
    private bool _canBack;
    private bool _canForward;
    private bool _canUp = true;
    private double _pathWidth;

    public PathBreadcrumbBar()
    {
        // 自身无描边：导航透明在外，唯一圆角壳在地址栏
        Height = 32;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(0);
        CornerRadius = default;

        _back = CreateNavButton(Symbol.ChevronLeft, () => BackClicked?.Invoke(this, EventArgs.Empty));
        _forward = CreateNavButton(Symbol.ChevronRight, () => ForwardClicked?.Invoke(this, EventArgs.Empty));
        _up = CreateNavButton(Symbol.ChevronUp, () => UpClicked?.Invoke(this, EventArgs.Empty));
        _refresh = CreateNavButton(Symbol.Refresh, () => RefreshClicked?.Invoke(this, EventArgs.Empty));

        var nav = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            Children = { _back, _forward, _up, _refresh }
        };

        DockPanel.SetDock(_segments, Dock.Left);
        _display.Children.Add(_segments);
        _display.Children.Add(_spacer);

        // 原生 TextBox + 空主题，避免 Fluent 描边叠在地址栏内
        _editor = new global::Avalonia.Controls.TextBox
        {
            IsVisible = false,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(6, 0),
            FontSize = 13,
            MinHeight = 0,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            Theme = CreateBareTextBoxTheme()
        };

        _stage = new Panel { Children = { _display, _editor } };

        _address = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Stretch,
            Cursor = new Cursor(StandardCursorType.Ibeam),
            Child = _stage
        };

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        root.Children.Add(nav);
        Grid.SetColumn(_address, 1);
        root.Children.Add(_address);
        Child = root;

        _spacer.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(_spacer).Properties.IsLeftButtonPressed)
            {
                EnterEdit();
                e.Handled = true;
            }
        };
        _address.SizeChanged += (_, e) =>
        {
            _pathWidth = e.NewSize.Width;
            if (!_editing) RebuildDisplay();
        };
        _editor.KeyDown += OnEditorKeyDown;
        _editor.LostFocus += (_, _) => { if (_editing) CancelEdit(); };

        ThemeService.Changed += OnThemeChanged;
        AttachedToVisualTree += (_, _) =>
        {
            ApplyChrome();
            RebuildDisplay();
        };
        DetachedFromVisualTree += (_, _) => ThemeService.Changed -= OnThemeChanged;
        ApplyChrome();
        ApplyNavState();
        SetNavTips("后退", "前进", "上级", "刷新");
    }

    public string PathText { get => GetValue(PathTextProperty); set => SetValue(PathTextProperty, value); }
    public string? RootIconGeometry { get => GetValue(RootIconGeometryProperty); set => SetValue(RootIconGeometryProperty, value); }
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
        ToolTip.SetTip(_back, back);
        ToolTip.SetTip(_forward, forward);
        ToolTip.SetTip(_up, up);
        ToolTip.SetTip(_refresh, refresh);
    }

    private void OnThemeChanged(object? sender, Appearance.ApplicationTheme theme)
    {
        ApplyChrome();
        if (!_editing) RebuildDisplay();
    }

    private void ApplyChrome()
    {
        Background = Brushes.Transparent;
        BorderBrush = null;
        BorderThickness = new Thickness(0);
        _address.Background = Brush("ControlFillBrush") ?? Brush("CardBackgroundBrush") ?? Brushes.White;
        _address.BorderBrush = Brush("ControlStrokeBrush") ?? Brush("StrokePrimaryBrush") ?? Brushes.Gray;
        _editor.Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black;
        _editor.CaretBrush = Brush("AccentBrush") ?? Brushes.DodgerBlue;
        ApplyNavState();
    }

    private void ApplyNavState()
    {
        ApplyNavChrome(_back, _canBack);
        ApplyNavChrome(_forward, _canForward);
        ApplyNavChrome(_up, _canUp);
        ApplyNavChrome(_refresh, true);
    }

    private void ApplyNavChrome(Border btn, bool enabled)
    {
        btn.Opacity = enabled ? 1 : 0.35;
        btn.IsHitTestVisible = enabled;
        if (btn.Child is SymbolIcon icon)
            icon.Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black;
        if (!ListRowChrome.GetIsHovered(btn))
            btn.Background = Brushes.Transparent;
    }

    private Border CreateNavButton(Symbol symbol, Action onClick)
    {
        var icon = new SymbolIcon { Symbol = symbol, IconSize = 14 };
        var border = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
            Child = icon
        };
        ListRowChrome.WireHover(border, () =>
        {
            border.Background = ListRowChrome.GetIsHovered(border)
                ? Brush("ControlFillHoverBrush") ?? Brushes.Transparent
                : Brushes.Transparent;
            icon.Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black;
        });
        border.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(border).Properties.IsLeftButtonPressed) return;
            onClick();
            e.Handled = true;
        };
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

    private Control CreateRootIcon()
    {
        var glyph = new SymbolIcon
        {
            Symbol = Symbol.Home,
            IconSize = 14,
            Foreground = Brush("TextSecondaryBrush") ?? Brushes.Gray,
            IsHitTestVisible = false
        };
        var rootItem = _items.FirstOrDefault(i => i.Id is null)
                       ?? _items.FirstOrDefault(IsRootToken)
                       ?? new PathBreadcrumbItem { Id = null, Title = "/", ParentId = null };
        var host = new Border
        {
            Width = 24,
            Height = 24,
            Margin = new Thickness(2, 0, 2, 0),
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = glyph
        };
        WireChipClick(host, () => SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(rootItem)));
        return host;
    }

    private Control CreateSegmentChip(PathBreadcrumbItem item, bool isLast)
    {
        var label = new global::Avalonia.Controls.TextBlock
        {
            Text = item.Title,
            FontSize = 13,
            FontWeight = isLast ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0),
            IsHitTestVisible = false
        };
        var chip = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            Padding = new Thickness(0, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = label
        };
        WireChipClick(chip, () => SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(item)));
        return chip;
    }

    private Control CreateOverflowChip(IReadOnlyList<PathBreadcrumbItem> hidden)
    {
        var glyph = new SymbolIcon
        {
            Symbol = Symbol.Ellipsis,
            IconSize = 14,
            Margin = new Thickness(6, 0),
            Foreground = Brush("TextPrimaryBrush") ?? Brushes.Black,
            IsHitTestVisible = false
        };
        var chip = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            Padding = new Thickness(0, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = glyph
        };
        WireChipClick(chip, () => ShowMenu(chip, hidden));
        return chip;
    }

    private Control CreateChevron(string? parentId, IReadOnlyList<PathBreadcrumbItem>? overflowHidden = null)
    {
        var glyph = new SymbolIcon
        {
            Symbol = Symbol.ChevronRight,
            IconSize = 12,
            Margin = new Thickness(2, 0),
            Foreground = Brush("TextSecondaryBrush") ?? Brushes.Gray,
            IsHitTestVisible = false
        };
        var canMenu = SiblingProvider is not null || overflowHidden is not null;
        var chip = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = Brushes.Transparent,
            Padding = new Thickness(2),
            MinWidth = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = canMenu ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
            Child = glyph
        };
        if (canMenu)
        {
            WireChipClick(chip, () =>
            {
                if (overflowHidden is not null)
                {
                    ShowMenu(chip, overflowHidden);
                    return;
                }
                var siblings = SiblingProvider?.Invoke(parentId) ?? Array.Empty<PathBreadcrumbItem>();
                ShowMenu(chip, siblings);
            });
        }
        return chip;
    }

    private void ShowMenu(Control anchor, IReadOnlyList<PathBreadcrumbItem> items)
    {
        var menu = new ContextMenu();
        if (items.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "(空)", IsEnabled = false });
        }
        else
        {
            foreach (var it in items)
            {
                var item = it;
                var mi = new MenuItem { Header = item.Title };
                mi.Click += (_, _) => SegmentClicked?.Invoke(this, new PathBreadcrumbSegmentEventArgs(item));
                menu.Items.Add(mi);
            }
        }
        menu.Open(anchor);
    }

    private void WireChipClick(Border chip, Action action)
    {
        ListRowChrome.WireHover(chip, () =>
        {
            chip.Background = ListRowChrome.GetIsHovered(chip)
                ? Brush("ControlFillHoverBrush") ?? Brushes.Transparent
                : Brushes.Transparent;
        });
        chip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
            action();
            e.Handled = true;
        };
    }

    private void EnterEdit()
    {
        if (_editing) return;
        _editing = true;
        _display.IsVisible = false;
        _editor.Text = PathText;
        _editor.IsVisible = true;
        _editor.Focus();
        _editor.SelectAll();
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

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelEdit();
            e.Handled = true;
        }
    }

    private static ControlTheme CreateBareTextBoxTheme()
    {
        // 极简模板：无外框、无内边槽，避免与外壳双重描边
        return new ControlTheme(typeof(global::Avalonia.Controls.TextBox))
        {
            Setters =
            {
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<global::Avalonia.Controls.TextBox>((box, ns) =>
                {
                    var presenter = new TextPresenter
                    {
                        Name = "PART_TextPresenter",
                        TextWrapping = TextWrapping.NoWrap
                    };
                    presenter[!TextPresenter.TextProperty] = box[!global::Avalonia.Controls.TextBox.TextProperty];
                    presenter[!TextPresenter.CaretIndexProperty] = box[!global::Avalonia.Controls.TextBox.CaretIndexProperty];
                    presenter[!TextPresenter.SelectionStartProperty] = box[!global::Avalonia.Controls.TextBox.SelectionStartProperty];
                    presenter[!TextPresenter.SelectionEndProperty] = box[!global::Avalonia.Controls.TextBox.SelectionEndProperty];
                    presenter[!TextPresenter.CaretBrushProperty] = box[!global::Avalonia.Controls.TextBox.CaretBrushProperty];
                    presenter[!TextPresenter.SelectionBrushProperty] = box[!global::Avalonia.Controls.TextBox.SelectionBrushProperty];
                    ns.Register(presenter.Name!, presenter);
                    return new ScrollViewer
                    {
                        Focusable = false,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        Content = presenter
                    };
                }))
            }
        };
    }

    private static bool IsRootToken(PathBreadcrumbItem i) =>
        i.Id is null && (i.Title == "/" || i.Title == "\\");

    private static string BuildPathText(IReadOnlyList<PathBreadcrumbItem> items)
    {
        var parts = items.Where(i => !IsRootToken(i)).Select(i => i.Title).ToList();
        return parts.Count == 0 ? "/" : "/" + string.Join("/", parts);
    }

    private IBrush? Brush(string key)
    {
        if (global::Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var v) == true
            && v is IBrush b)
            return b;
        return null;
    }
}
