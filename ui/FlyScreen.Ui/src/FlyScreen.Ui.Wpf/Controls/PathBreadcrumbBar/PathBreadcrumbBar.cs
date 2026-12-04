using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Navigation;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 资源管理器风格路径条（自 FlyPathBreadcrumbBar 迁移）：
/// 后退/前进/上级/刷新 + 地址栏（段点击、› 同级菜单、… 折叠、空白编辑）。
/// </summary>
[TemplatePart(Name = "PART_BackButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_ForwardButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_UpButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_RefreshButton", Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = "PART_Address", Type = typeof(Border))]
[TemplatePart(Name = "PART_Segments", Type = typeof(Panel))]
[TemplatePart(Name = "PART_Spacer", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_Display", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_EditBox", Type = typeof(System.Windows.Controls.TextBox))]
public class PathBreadcrumbBar : Control
{
    private System.Windows.Controls.Button? _backBtn;
    private System.Windows.Controls.Button? _forwardBtn;
    private System.Windows.Controls.Button? _upBtn;
    private System.Windows.Controls.Button? _refreshBtn;
    private Border? _address;
    private Panel? _segments;
    private FrameworkElement? _spacer;
    private FrameworkElement? _display;
    private System.Windows.Controls.TextBox? _editBox;

    private IReadOnlyList<PathBreadcrumbItem> _items = Array.Empty<PathBreadcrumbItem>();
    private bool _editing;
    private string _pathText = "/";
    private bool _canBack;
    private bool _canForward;
    private bool _canUp = true;

    static PathBreadcrumbBar()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PathBreadcrumbBar),
            new FrameworkPropertyMetadata(typeof(PathBreadcrumbBar)));
    }

    public PathBreadcrumbBar()
    {
        Height = 32;
        Loaded += (_, _) =>
        {
            ApplyNavState();
            RebuildDisplay();
        };
        SizeChanged += (_, _) =>
        {
            if (!_editing) RebuildDisplay();
        };
    }

    public static readonly DependencyProperty RootIconGeometryProperty =
        DependencyProperty.Register(nameof(RootIconGeometry), typeof(string), typeof(PathBreadcrumbBar),
            new PropertyMetadata(null, (_, __) => { /* rebuild on next SetItems */ }));

    public static readonly DependencyProperty PathTextProperty =
        DependencyProperty.Register(nameof(PathText), typeof(string), typeof(PathBreadcrumbBar),
            new FrameworkPropertyMetadata("/", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPathTextChanged));

    public string? RootIconGeometry
    {
        get => (string?)GetValue(RootIconGeometryProperty);
        set => SetValue(RootIconGeometryProperty, value);
    }

    public string PathText
    {
        get => (string)GetValue(PathTextProperty);
        set => SetValue(PathTextProperty, value);
    }

    /// <summary>› 菜单：按 ParentId 提供同级项。</summary>
    public Func<string?, IReadOnlyList<PathBreadcrumbItem>>? SiblingProvider { get; set; }

    public static readonly RoutedEvent BackClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(BackClicked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PathBreadcrumbBar));
    public static readonly RoutedEvent ForwardClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(ForwardClicked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PathBreadcrumbBar));
    public static readonly RoutedEvent UpClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(UpClicked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PathBreadcrumbBar));
    public static readonly RoutedEvent RefreshClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(RefreshClicked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PathBreadcrumbBar));
    public static readonly RoutedEvent SegmentClickedEvent =
        EventManager.RegisterRoutedEvent(nameof(SegmentClicked), RoutingStrategy.Bubble,
            typeof(EventHandler<PathBreadcrumbSegmentEventArgs>), typeof(PathBreadcrumbBar));
    public static readonly RoutedEvent PathCommittedEvent =
        EventManager.RegisterRoutedEvent(nameof(PathCommitted), RoutingStrategy.Bubble,
            typeof(EventHandler<PathBreadcrumbCommittedEventArgs>), typeof(PathBreadcrumbBar));

    public event RoutedEventHandler BackClicked { add => AddHandler(BackClickedEvent, value); remove => RemoveHandler(BackClickedEvent, value); }
    public event RoutedEventHandler ForwardClicked { add => AddHandler(ForwardClickedEvent, value); remove => RemoveHandler(ForwardClickedEvent, value); }
    public event RoutedEventHandler UpClicked { add => AddHandler(UpClickedEvent, value); remove => RemoveHandler(UpClickedEvent, value); }
    public event RoutedEventHandler RefreshClicked { add => AddHandler(RefreshClickedEvent, value); remove => RemoveHandler(RefreshClickedEvent, value); }
    public event EventHandler<PathBreadcrumbSegmentEventArgs> SegmentClicked
    {
        add => AddHandler(SegmentClickedEvent, value);
        remove => RemoveHandler(SegmentClickedEvent, value);
    }
    public event EventHandler<PathBreadcrumbCommittedEventArgs> PathCommitted
    {
        add => AddHandler(PathCommittedEvent, value);
        remove => RemoveHandler(PathCommittedEvent, value);
    }

    public void SetItems(IReadOnlyList<PathBreadcrumbItem> items)
    {
        _items = items ?? Array.Empty<PathBreadcrumbItem>();
        _pathText = BuildPathText(_items);
        SetCurrentValue(PathTextProperty, _pathText);
        if (_editing)
        {
            CancelEdit();
            return;
        }
        RebuildDisplay();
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
        if (_backBtn is not null) _backBtn.ToolTip = back;
        if (_forwardBtn is not null) _forwardBtn.ToolTip = forward;
        if (_upBtn is not null) _upBtn.ToolTip = up;
        if (_refreshBtn is not null) _refreshBtn.ToolTip = refresh;
    }

    public override void OnApplyTemplate()
    {
        Unhook();
        base.OnApplyTemplate();

        _backBtn = GetTemplateChild("PART_BackButton") as System.Windows.Controls.Button;
        _forwardBtn = GetTemplateChild("PART_ForwardButton") as System.Windows.Controls.Button;
        _upBtn = GetTemplateChild("PART_UpButton") as System.Windows.Controls.Button;
        _refreshBtn = GetTemplateChild("PART_RefreshButton") as System.Windows.Controls.Button;
        _address = GetTemplateChild("PART_Address") as Border;
        _segments = GetTemplateChild("PART_Segments") as Panel;
        _spacer = GetTemplateChild("PART_Spacer") as FrameworkElement;
        _display = GetTemplateChild("PART_Display") as FrameworkElement;
        _editBox = GetTemplateChild("PART_EditBox") as System.Windows.Controls.TextBox;

        Hook(_backBtn, () => RaiseEvent(new RoutedEventArgs(BackClickedEvent)));
        Hook(_forwardBtn, () => RaiseEvent(new RoutedEventArgs(ForwardClickedEvent)));
        Hook(_upBtn, () => RaiseEvent(new RoutedEventArgs(UpClickedEvent)));
        Hook(_refreshBtn, () => RaiseEvent(new RoutedEventArgs(RefreshClickedEvent)));

        if (_spacer is not null)
            _spacer.MouseLeftButtonDown += OnSpacerDown;
        if (_address is not null)
        {
            _address.MouseLeftButtonDown += OnAddressDown;
            _address.SizeChanged += OnAddressSizeChanged;
        }
        if (_editBox is not null)
        {
            _editBox.KeyDown += OnEditKeyDown;
            _editBox.LostKeyboardFocus += OnEditLostFocus;
        }

        ApplyNavState();
        RebuildDisplay();
    }

    private void Unhook()
    {
        if (_spacer is not null) _spacer.MouseLeftButtonDown -= OnSpacerDown;
        if (_address is not null)
        {
            _address.MouseLeftButtonDown -= OnAddressDown;
            _address.SizeChanged -= OnAddressSizeChanged;
        }
        if (_editBox is not null)
        {
            _editBox.KeyDown -= OnEditKeyDown;
            _editBox.LostKeyboardFocus -= OnEditLostFocus;
        }
    }

    private static void Hook(System.Windows.Controls.Button? btn, Action action)
    {
        if (btn is null) return;
        btn.Click += (_, _) => action();
    }

    private void OnSpacerDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        EnterEdit();
    }

    private void OnAddressDown(object sender, MouseButtonEventArgs e)
    {
        if (_editing) return;
        if (!e.Handled)
        {
            e.Handled = true;
            EnterEdit();
        }
    }

    private void OnAddressSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_editing) RebuildDisplay();
    }

    private void OnEditKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitEdit();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelEdit();
        }
    }

    private void OnEditLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_editing) CancelEdit();
    }

    private static void OnPathTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PathBreadcrumbBar bar)
        {
            bar._pathText = string.IsNullOrWhiteSpace((string?)e.NewValue) ? "/" : ((string)e.NewValue!).Trim();
            if (bar._editing && bar._editBox is not null)
                bar._editBox.Text = bar._pathText;
        }
    }

    private void ApplyNavState()
    {
        ApplyNavEnabled(_backBtn, _canBack);
        ApplyNavEnabled(_forwardBtn, _canForward);
        ApplyNavEnabled(_upBtn, _canUp);
        ApplyNavEnabled(_refreshBtn, true);
    }

    private static void ApplyNavEnabled(System.Windows.Controls.Button? b, bool enabled)
    {
        if (b is null) return;
        b.IsEnabled = enabled;
        b.Opacity = enabled ? 1 : 0.35;
    }

    private void RebuildDisplay()
    {
        if (_segments is null || !IsLoaded) return;
        var visibleStart = ComputeVisibleStart();
        _segments.Children.Clear();
        _segments.Children.Add(CreateRootIcon());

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
        var avail = _address?.ActualWidth ?? 0;
        if (avail <= 0 || double.IsNaN(avail) || _items.Count == 0)
            return 0;

        const double icon = 28;
        const double chevron = 18;
        const double overflowChip = 28;
        const double pad = 16;
        var budget = Math.Max(40, avail - icon - pad);

        var widths = new double[_items.Count];
        for (var i = 0; i < _items.Count; i++)
        {
            if (IsRootToken(_items[i]))
            {
                widths[i] = 0;
                continue;
            }
            widths[i] = Math.Max(24, MeasureText(_items[i].Title) + 16) + chevron;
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

    private static double MeasureText(string text)
    {
        var tb = new TextBlock { Text = text, FontSize = 13 };
        tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return tb.DesiredSize.Width;
    }

    private FrameworkElement CreateRootIcon()
    {
        FrameworkElement glyph;
        if (!string.IsNullOrWhiteSpace(RootIconGeometry))
        {
            glyph = new Path
            {
                Data = Geometry.Parse(RootIconGeometry),
                Fill = TryBrush("TextSecondaryBrush", Colors.Gray),
                Stretch = Stretch.Uniform,
                Width = 14,
                Height = 14,
                IsHitTestVisible = false
            };
        }
        else
        {
            glyph = new SymbolIcon(Symbol.Home)
            {
                FontSize = 14,
                Foreground = TryBrush("TextSecondaryBrush", Colors.Gray),
                IsHitTestVisible = false
            };
        }

        var rootItem = _items.FirstOrDefault(i => i.Id == null)
                       ?? _items.FirstOrDefault(IsRootToken)
                       ?? new PathBreadcrumbItem { Id = null, Title = "/", ParentId = null };

        var host = new Border
        {
            Width = 24,
            Height = 24,
            Child = glyph,
            Margin = new Thickness(4, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(4)
        };
        host.MouseLeftButtonDown += (_, e) => e.Handled = true;
        host.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            RaiseEvent(new PathBreadcrumbSegmentEventArgs(SegmentClickedEvent, this, rootItem));
        };
        host.MouseEnter += (_, _) => host.Background = TryBrush("ControlFillHoverBrush", Color.FromRgb(0xEF, 0xF6, 0xFF));
        host.MouseLeave += (_, _) => host.Background = Brushes.Transparent;
        return host;
    }

    private FrameworkElement CreateSegmentChip(PathBreadcrumbItem item, bool isLast)
    {
        var label = new TextBlock
        {
            Text = item.Title,
            FontSize = 13,
            FontWeight = isLast ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = TryBrush("TextPrimaryBrush", Color.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 6, 0)
        };
        var chip = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            Child = label,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 2, 0, 2)
        };
        chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            RaiseEvent(new PathBreadcrumbSegmentEventArgs(SegmentClickedEvent, this, item));
        };
        chip.MouseEnter += (_, _) => chip.Background = TryBrush("ControlFillHoverBrush", Color.FromRgb(0xEF, 0xF6, 0xFF));
        chip.MouseLeave += (_, _) => chip.Background = Brushes.Transparent;
        return chip;
    }

    private FrameworkElement CreateOverflowChip(IReadOnlyList<PathBreadcrumbItem> hidden)
    {
        var glyph = new SymbolIcon(Symbol.Ellipsis)
        {
            FontSize = 14,
            Margin = new Thickness(6, 0, 6, 0),
            Foreground = TryBrush("TextPrimaryBrush", Colors.Black),
            IsHitTestVisible = false
        };
        var chip = new Border
        {
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            Child = glyph,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 2, 0, 2)
        };
        chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(chip, hidden);
        };
        chip.MouseEnter += (_, _) => chip.Background = TryBrush("ControlFillHoverBrush", Color.FromRgb(0xEF, 0xF6, 0xFF));
        chip.MouseLeave += (_, _) => chip.Background = Brushes.Transparent;
        return chip;
    }

    private FrameworkElement CreateChevron(string? parentId, IReadOnlyList<PathBreadcrumbItem>? overflowHidden = null)
    {
        var glyph = new SymbolIcon(Symbol.ChevronRight)
        {
            FontSize = 12,
            Margin = new Thickness(2, 0, 2, 0),
            Foreground = TryBrush("TextSecondaryBrush", Colors.Gray),
            IsHitTestVisible = false
        };
        var canMenu = SiblingProvider is not null || overflowHidden is not null;
        var chip = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = Brushes.Transparent,
            Child = glyph,
            Cursor = canMenu ? Cursors.Hand : Cursors.Arrow,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(2),
            MinWidth = 16
        };
        if (canMenu)
        {
            chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (overflowHidden is not null)
                {
                    ShowMenu(chip, overflowHidden);
                    return;
                }
                var siblings = SiblingProvider?.Invoke(parentId) ?? Array.Empty<PathBreadcrumbItem>();
                ShowMenu(chip, siblings);
            };
            chip.MouseEnter += (_, _) => chip.Background = TryBrush("ControlFillHoverBrush", Color.FromRgb(0xEF, 0xF6, 0xFF));
            chip.MouseLeave += (_, _) => chip.Background = Brushes.Transparent;
        }
        return chip;
    }

    private void ShowMenu(FrameworkElement anchor, IReadOnlyList<PathBreadcrumbItem> items)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom
        };
        PopupAssist.SetAutoDismiss(menu, true);
        if (items.Count == 0)
        {
            menu.Items.Add(new System.Windows.Controls.MenuItem { Header = "(空)", IsEnabled = false });
        }
        else
        {
            foreach (var it in items)
            {
                var mi = new System.Windows.Controls.MenuItem { Header = it.Title, Tag = it };
                mi.Click += (_, _) =>
                {
                    if (mi.Tag is PathBreadcrumbItem seg)
                        RaiseEvent(new PathBreadcrumbSegmentEventArgs(SegmentClickedEvent, this, seg));
                };
                menu.Items.Add(mi);
            }
        }
        menu.IsOpen = true;
    }

    private void EnterEdit()
    {
        if (_editing || _editBox is null || _display is null) return;
        _editing = true;
        _display.Visibility = Visibility.Collapsed;
        _editBox.Visibility = Visibility.Visible;
        _editBox.Text = _pathText;
        _editBox.SelectAll();
        _editBox.Focus();
        Keyboard.Focus(_editBox);
    }

    private void CancelEdit()
    {
        if (!_editing || _editBox is null || _display is null) return;
        _editing = false;
        _editBox.Visibility = Visibility.Collapsed;
        _display.Visibility = Visibility.Visible;
        RebuildDisplay();
    }

    private void CommitEdit()
    {
        if (!_editing || _editBox is null || _display is null) return;
        var text = _editBox.Text?.Trim() ?? "/";
        _editing = false;
        _editBox.Visibility = Visibility.Collapsed;
        _display.Visibility = Visibility.Visible;
        RaiseEvent(new PathBreadcrumbCommittedEventArgs(PathCommittedEvent, this, text));
        RebuildDisplay();
    }

    private static bool IsRootToken(PathBreadcrumbItem i)
        => i.Id is null && (i.Title == "/" || i.Title == "\\");

    private static string BuildPathText(IReadOnlyList<PathBreadcrumbItem> items)
    {
        var parts = items.Where(i => !IsRootToken(i)).Select(i => i.Title).ToList();
        return parts.Count == 0 ? "/" : "/" + string.Join("/", parts);
    }

    private Brush TryBrush(string key, Color fallback)
    {
        if (TryFindResource(key) is Brush b)
            return b;
        return new SolidColorBrush(fallback);
    }
}

public sealed class PathBreadcrumbSegmentEventArgs : RoutedEventArgs
{
    public PathBreadcrumbSegmentEventArgs(RoutedEvent routedEvent, object source, PathBreadcrumbItem item)
        : base(routedEvent, source) => Item = item;

    public PathBreadcrumbItem Item { get; }
}

public sealed class PathBreadcrumbCommittedEventArgs : RoutedEventArgs
{
    public PathBreadcrumbCommittedEventArgs(RoutedEvent routedEvent, object source, string path)
        : base(routedEvent, source) => Path = path;

    public string Path { get; }
}
