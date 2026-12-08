using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Ui.Theme.Icons;
using FlyScreen.Ui.Theme.Wpf.Icons;
using WpfPath = System.Windows.Shapes.Path;
using WinForms = System.Windows.Forms;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfHAlign = System.Windows.HorizontalAlignment;
using WpfFontFamily = System.Windows.Media.FontFamily;

namespace FlyScreen.Tray;

/// <summary>
/// 托盘右键菜单（实现方式对齐 PrintBridge TrayFlyout：透明窗 + 圆角卡片 + DropShadow；内容仍为玄鸟菜单项）。
/// </summary>
public sealed class TrayContextMenuWindow : Window
{
    private static TrayContextMenuWindow? _open;

    private readonly Action _onOpen;
    private readonly Action _onReconnect;
    private readonly Action _onProject;
    private readonly ProjectionUiPhase _projectPhase;
    private readonly Action _onAbout;
    private readonly Action _onExit;
    private readonly IReadOnlyList<(string Label, Action Action)> _switchMachines;
    private readonly string _disableLabel;
    private readonly Action _onToggleDisable;
    private readonly IReadOnlyList<(string Label, Action Action, ImageSource? Icon)> _toolShortcuts;
    private readonly IReadOnlyList<(string Label, Action Action)> _lockMachines;
    private readonly Action _onLockAll;
    private readonly IReadOnlyList<(string Label, Action Action)> _unlockMachines;
    private readonly Action _onUnlockAll;
    private readonly IReadOnlyList<(string Label, Action Action)> _shutdownMachines;
    private readonly Action _onShutdownAll;
    private readonly bool _lockTurnOffDisplay;
    private readonly Action<bool> _onLockTurnOffDisplayChanged;
    private Popup? _switchPopup;
    private Popup? _toolsPopup;
    private Popup? _powerPopup;
    private DispatcherTimer? _switchCloseTimer;
    private DispatcherTimer? _toolsCloseTimer;
    private DispatcherTimer? _powerCloseTimer;
    private Border? _switchParentRow;
    private Border? _switchParentAccent;
    private Border? _toolsParentRow;
    private Border? _toolsParentAccent;
    private Border? _powerParentRow;
    private Border? _powerParentAccent;
    private readonly List<SideFlyout> _peerFlyouts = [];
    private bool _closing;
    /// <summary>二级起统一向左或向右级联，避免三级盖住二级。</summary>
    private bool _flyoutOpenRight = true;
    /// <summary>级联卡片统一宽度（三级与一二级对齐，避免长主机名撑宽后贴边拉开间距）。</summary>
    private const double TrayFlyoutCardWidth = 132;

    private sealed class SideFlyout
    {
        public Popup? Popup;
        public DispatcherTimer? Timer;
        public Border? Row;
        public Border? Accent;
        public FrameworkElement? Content;
    }

    private enum FlyoutPlaceMode
    {
        /// <summary>按剩余空间决定方向，并记入 <see cref="_flyoutOpenRight"/>。</summary>
        Decide,
        /// <summary>沿用当前级联方向（三级菜单）。</summary>
        Inherit
    }

    public TrayContextMenuWindow(
        Action onOpen,
        Action onReconnect,
        Action onProject,
        ProjectionUiPhase projectPhase,
        Action onAbout,
        Action onExit,
        IReadOnlyList<(string Label, Action Action)>? switchMachines = null,
        string? disableLabel = null,
        Action? onToggleDisable = null,
        IReadOnlyList<(string Label, Action Action, ImageSource? Icon)>? toolShortcuts = null,
        IReadOnlyList<(string Label, Action Action)>? lockMachines = null,
        Action? onLockAll = null,
        IReadOnlyList<(string Label, Action Action)>? unlockMachines = null,
        Action? onUnlockAll = null,
        IReadOnlyList<(string Label, Action Action)>? shutdownMachines = null,
        Action? onShutdownAll = null,
        bool lockTurnOffDisplay = false,
        Action<bool>? onLockTurnOffDisplayChanged = null)
    {
        _onOpen = onOpen;
        _onReconnect = onReconnect;
        _onProject = onProject;
        _projectPhase = projectPhase;
        _onAbout = onAbout;
        _onExit = onExit;
        _switchMachines = switchMachines ?? Array.Empty<(string, Action)>();
        _disableLabel = disableLabel ?? Loc.T("Hot.Off");
        _onToggleDisable = onToggleDisable ?? (() => { });
        _toolShortcuts = toolShortcuts ?? Array.Empty<(string, Action, ImageSource?)>();
        _lockMachines = lockMachines ?? Array.Empty<(string, Action)>();
        _onLockAll = onLockAll ?? (() => { });
        _unlockMachines = unlockMachines ?? Array.Empty<(string, Action)>();
        _onUnlockAll = onUnlockAll ?? (() => { });
        _shutdownMachines = shutdownMachines ?? Array.Empty<(string, Action)>();
        _onShutdownAll = onShutdownAll ?? (() => { });
        _lockTurnOffDisplay = lockTurnOffDisplay;
        _onLockTurnOffDisplayChanged = onLockTurnOffDisplayChanged ?? (_ => { });

        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = true;
        SnapsToDevicePixels = true;

        Content = BuildChrome();
        Deactivated += (_, _) => CloseMenu();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseMenu();
            }
        };
    }

    public static void ShowNearCursor(
        Action onOpen,
        Action onReconnect,
        Action onProject,
        ProjectionUiPhase projectPhase,
        Action onAbout,
        Action onExit,
        IReadOnlyList<(string Label, Action Action)>? switchMachines = null,
        string? disableLabel = null,
        Action? onToggleDisable = null,
        IReadOnlyList<(string Label, Action Action, ImageSource? Icon)>? toolShortcuts = null,
        IReadOnlyList<(string Label, Action Action)>? lockMachines = null,
        Action? onLockAll = null,
        IReadOnlyList<(string Label, Action Action)>? unlockMachines = null,
        Action? onUnlockAll = null,
        IReadOnlyList<(string Label, Action Action)>? shutdownMachines = null,
        Action? onShutdownAll = null,
        bool lockTurnOffDisplay = false,
        Action<bool>? onLockTurnOffDisplayChanged = null)
    {
        try { _open?.CloseMenu(); } catch { /* ignore */ }

        var w = new TrayContextMenuWindow(
            onOpen, onReconnect, onProject, projectPhase, onAbout, onExit,
            switchMachines, disableLabel, onToggleDisable, toolShortcuts,
            lockMachines, onLockAll, unlockMachines, onUnlockAll, shutdownMachines, onShutdownAll,
            lockTurnOffDisplay, onLockTurnOffDisplayChanged);
        _open = w;
        // 先在光标处就位再显示。直接 Show 会先画在 (0,0)，再跳到鼠标，看起来从左上角闪过来。
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Opacity = 0;
        if (w.Content is FrameworkElement root)
        {
            root.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            PlaceNearCursor(w, root.DesiredSize.Width, root.DesiredSize.Height);
        }

        if (!w.IsVisible)
            w.Show();
        w.UpdateLayout();
        PlaceNearCursor(w, w.ActualWidth, w.ActualHeight);
        w.Opacity = 1;
        BringAboveShell(w);
        w.Activate();
        try { w.Focus(); } catch { /* ignore */ }
    }

    private FrameworkElement BuildChrome()
    {
        var card = new Border
        {
            Margin = new Thickness(14),
            Background = new SolidColorBrush(WpfColor.FromRgb(0xFB, 0xFD, 0xFF)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(0xC9, 0xD7, 0xE8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            MinWidth = TrayFlyoutCardWidth,
            MaxWidth = TrayFlyoutCardWidth + 40,
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 3,
                Direction = 270,
                Opacity = 0.28,
                Color = WpfColor.FromRgb(0x14, 0x23, 0x3A),
                RenderingBias = RenderingBias.Quality
            }
        };

        var stack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        stack.Children.Add(BuildItem(Loc.T("Tray.Open"), _onOpen, TrayMenuIcons.Open));
        stack.Children.Add(BuildItem(Loc.T("Tray.Reconnect"), _onReconnect, TrayMenuIcons.Reconnect));
        stack.Children.Add(BuildProjectItem());
        stack.Children.Add(BuildSeparator());
        stack.Children.Add(BuildToolsFlyoutItem());
        stack.Children.Add(BuildPowerFlyoutItem());
        stack.Children.Add(BuildSeparator());
        stack.Children.Add(BuildItem(Loc.T("Tray.About"), _onAbout, TrayMenuIcons.About));
        stack.Children.Add(BuildItem(Loc.T("Tray.Exit"), _onExit, TrayMenuIcons.Exit));
        card.Child = stack;
        return card;
    }

    private FrameworkElement BuildPowerFlyoutItem()
    {
        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };
        var icon = CreateTrayIcon(TrayMenuIcons.Power, TrayItemIconBrush);
        var text = new TextBlock
        {
            Text = Loc.T("Tray.Power"),
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHAlign.Left
        };
        var chevron = CreateTrayChevron();
        var labelRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        labelRow.Children.Add(icon);
        labelRow.Children.Add(text);
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(labelRow, 0);
        Grid.SetColumn(chevron, 1);
        content.Children.Add(labelRow);
        content.Children.Add(chevron);

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(content);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 14, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };

        var subStack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        subStack.Children.Add(BuildSwitchFlyoutItem());
        subStack.Children.Add(BuildPeerFlyout(
            TrayLockMenu.LockLabel, TrayMenuIcons.Lock, _lockMachines, TrayMenuIcons.LockAll, _onLockAll,
            withTurnOff: true));
        subStack.Children.Add(BuildPeerFlyout(
            TrayLockMenu.UnlockLabel, TrayMenuIcons.UnlockAll, _unlockMachines, TrayMenuIcons.UnlockAll, _onUnlockAll,
            withTurnOff: false));
        subStack.Children.Add(BuildPeerFlyout(
            TrayLockMenu.ShutdownLabel, TrayMenuIcons.ShutdownAll, _shutdownMachines, TrayMenuIcons.ShutdownAll, _onShutdownAll,
            withTurnOff: false));

        var subCard = new Border
        {
            Margin = new Thickness(4),
            Background = new SolidColorBrush(WpfColor.FromRgb(0xFB, 0xFD, 0xFF)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(0xC9, 0xD7, 0xE8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Width = TrayFlyoutCardWidth,
            MinWidth = TrayFlyoutCardWidth,
            MaxWidth = TrayFlyoutCardWidth,
            Child = subStack,
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.24,
                Color = WpfColor.FromRgb(0x14, 0x23, 0x3A),
                RenderingBias = RenderingBias.Quality
            }
        };

        _powerPopup = CreateSidePopup(subCard);

        _powerParentRow = row;
        _powerParentAccent = accent;

        void OpenPower()
        {
            CloseToolsFlyout();
            CancelPowerClose();
            if (_powerPopup != null)
            {
                PlaceSidePopup(_powerPopup, row, subCard, FlyoutPlaceMode.Decide);
                _powerPopup.IsOpen = true;
            }
            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
        }

        row.MouseEnter += (_, _) => OpenPower();
        row.MouseLeave += (_, _) => SchedulePowerClose();
        subCard.MouseEnter += (_, _) => CancelPowerClose();
        subCard.MouseLeave += (_, _) => SchedulePowerClose();
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenPower();
        };
        return row;
    }

    private FrameworkElement BuildSwitchFlyoutItem()
    {
        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };
        var icon = CreateTrayIcon(TrayMenuIcons.Switch, TrayItemIconBrush);
        var text = new TextBlock
        {
            Text = Loc.T("Tray.Switch"),
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHAlign.Left
        };
        var chevron = CreateTrayChevron();
        var labelRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        labelRow.Children.Add(icon);
        labelRow.Children.Add(text);
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(labelRow, 0);
        Grid.SetColumn(chevron, 1);
        content.Children.Add(labelRow);
        content.Children.Add(chevron);

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(content);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 14, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };

        var subStack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        foreach (var (label, action) in _switchMachines)
            subStack.Children.Add(BuildSubItem(label, action));
        if (_switchMachines.Count > 0)
            subStack.Children.Add(BuildSeparator());
        subStack.Children.Add(BuildSubItem(_disableLabel, _onToggleDisable));

        var subCard = new Border
        {
            Margin = new Thickness(4),
            Background = new SolidColorBrush(WpfColor.FromRgb(0xFB, 0xFD, 0xFF)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(0xC9, 0xD7, 0xE8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Width = TrayFlyoutCardWidth,
            MinWidth = TrayFlyoutCardWidth,
            MaxWidth = TrayFlyoutCardWidth,
            Child = subStack,
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.24,
                Color = WpfColor.FromRgb(0x14, 0x23, 0x3A),
                RenderingBias = RenderingBias.Quality
            }
        };

        _switchPopup = CreateSidePopup(subCard);

        _switchParentRow = row;
        _switchParentAccent = accent;

        void OpenSwitch()
        {
            CloseToolsFlyout();
            ClosePeerFlyouts();
            CancelPowerClose();
            CancelSwitchClose();
            if (_switchPopup != null)
            {
                PlaceSidePopup(_switchPopup, row, subCard, FlyoutPlaceMode.Inherit);
                _switchPopup.IsOpen = true;
            }
            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
        }

        row.MouseEnter += (_, _) => OpenSwitch();
        row.MouseLeave += (_, _) => ScheduleSwitchClose();
        subCard.MouseEnter += (_, _) =>
        {
            CancelSwitchClose();
            CancelPowerClose();
        };
        subCard.MouseLeave += (_, _) => ScheduleSwitchClose();
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenSwitch();
        };
        return row;
    }

    private FrameworkElement BuildToolsFlyoutItem()
    {
        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };
        var toolsIcon = CreateTrayIcon(TrayMenuIcons.Tools, TrayItemIconBrush);
        var text = new TextBlock
        {
            Text = Loc.T("Tray.Tools"),
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHAlign.Left
        };
        var chevron = CreateTrayChevron();
        var labelRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        labelRow.Children.Add(toolsIcon);
        labelRow.Children.Add(text);
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(labelRow, 0);
        Grid.SetColumn(chevron, 1);
        content.Children.Add(labelRow);
        content.Children.Add(chevron);

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(content);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 14, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };

        var subStack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        if (_toolShortcuts.Count == 0)
            subStack.Children.Add(BuildMutedSubItem(TrayToolsMenu.EmptyLabel));
        else
        {
            foreach (var (label, action, icon) in _toolShortcuts)
                subStack.Children.Add(BuildSubItem(label, action, forTools: true, icon: icon));
        }

        var subCard = new Border
        {
            Margin = new Thickness(4),
            Background = new SolidColorBrush(WpfColor.FromRgb(0xFB, 0xFD, 0xFF)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(0xC9, 0xD7, 0xE8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Width = TrayFlyoutCardWidth,
            MinWidth = TrayFlyoutCardWidth,
            MaxWidth = TrayFlyoutCardWidth,
            Child = subStack,
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.24,
                Color = WpfColor.FromRgb(0x14, 0x23, 0x3A),
                RenderingBias = RenderingBias.Quality
            }
        };

        _toolsPopup = CreateSidePopup(subCard);

        _toolsParentRow = row;
        _toolsParentAccent = accent;

        void OpenTools()
        {
            ClosePowerFlyout();
            CancelToolsClose();
            if (_toolsPopup != null)
            {
                PlaceSidePopup(_toolsPopup, row, subCard, FlyoutPlaceMode.Decide);
                _toolsPopup.IsOpen = true;
            }
            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
        }

        row.MouseEnter += (_, _) => OpenTools();
        row.MouseLeave += (_, _) => ScheduleToolsClose();
        subCard.MouseEnter += (_, _) => CancelToolsClose();
        subCard.MouseLeave += (_, _) => ScheduleToolsClose();
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenTools();
        };
        return row;
    }

    private static FrameworkElement BuildMutedSubItem(string label)
    {
        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0x6B, 0x7C, 0x8F)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHAlign.Left
        };
        return new Border
        {
            Background = WpfBrushes.Transparent,
            Padding = new Thickness(14, 0, 14, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            IsHitTestVisible = false,
            Child = text,
            SnapsToDevicePixels = true
        };
    }

    private FrameworkElement BuildPeerFlyout(
        string title,
        string titleIcon,
        IReadOnlyList<(string Label, Action Action)> machines,
        string allIcon,
        Action onAll,
        bool withTurnOff)
    {
        var slot = new SideFlyout();
        _peerFlyouts.Add(slot);

        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };
        var icon = CreateTrayIcon(titleIcon, TrayItemIconBrush);
        var text = new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var chevron = CreateTrayChevron();
        var labelRow = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        labelRow.Children.Add(icon);
        labelRow.Children.Add(text);
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(labelRow, 0);
        Grid.SetColumn(chevron, 1);
        content.Children.Add(labelRow);
        content.Children.Add(chevron);

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(content);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 14, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };

        var subStack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        foreach (var (label, action) in machines)
            subStack.Children.Add(BuildSubItem(label, action, forTools: true, iconCode: TrayMenuIcons.Computer));
        if (machines.Count > 0)
            subStack.Children.Add(BuildSeparator());
        if (withTurnOff && TrayLockMenu.TurnOffDisplayUiEnabled)
            subStack.Children.Add(BuildLockAllWithTurnOffRow());
        else
            subStack.Children.Add(BuildSubItem(TrayLockMenu.AllLabel, onAll, forTools: true, iconCode: allIcon));

        var card = new Border
        {
            Margin = new Thickness(4),
            Background = new SolidColorBrush(WpfColor.FromRgb(0xFB, 0xFD, 0xFF)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(0xC9, 0xD7, 0xE8)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Width = TrayFlyoutCardWidth,
            MinWidth = TrayFlyoutCardWidth,
            MaxWidth = TrayFlyoutCardWidth,
            Child = subStack,
            SnapsToDevicePixels = true,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.24,
                Color = WpfColor.FromRgb(0x14, 0x23, 0x3A),
                RenderingBias = RenderingBias.Quality
            }
        };

        slot.Popup = CreateSidePopup(card);
        slot.Content = card;
        slot.Row = row;
        slot.Accent = accent;

        void OnCloseTick(object? sender, EventArgs e) => ClosePeerFlyout(slot);

        void CancelClose()
        {
            if (slot.Timer == null) return;
            slot.Timer.Stop();
        }

        void ScheduleClose()
        {
            slot.Timer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            slot.Timer.Tick -= OnCloseTick;
            slot.Timer.Tick += OnCloseTick;
            slot.Timer.Stop();
            slot.Timer.Start();
        }

        void Open()
        {
            CloseSwitchFlyout();
            CloseToolsFlyout();
            ClosePeerFlyouts(slot);
            CancelPowerClose();
            CancelClose();
            if (slot.Popup != null)
            {
                PlaceSidePopup(slot.Popup, row, slot.Content ?? card, FlyoutPlaceMode.Inherit);
                slot.Popup.IsOpen = true;
            }
            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
        }

        row.MouseEnter += (_, _) => Open();
        row.MouseLeave += (_, _) => ScheduleClose();
        card.MouseEnter += (_, _) =>
        {
            CancelClose();
            CancelPowerClose();
        };
        card.MouseLeave += (_, _) => ScheduleClose();
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Open();
        };
        return row;
    }

    private void CancelPeerCloses()
    {
        foreach (var slot in _peerFlyouts)
        {
            try { slot.Timer?.Stop(); } catch { /* ignore */ }
        }
    }

    private void ClosePeerFlyouts(SideFlyout? except = null)
    {
        foreach (var slot in _peerFlyouts)
        {
            if (ReferenceEquals(slot, except)) continue;
            ClosePeerFlyout(slot);
        }
    }

    private void ClosePeerFlyout(SideFlyout slot)
    {
        try { slot.Timer?.Stop(); } catch { /* ignore */ }
        if (slot.Popup != null)
            slot.Popup.IsOpen = false;
        if (slot.Row != null)
        {
            slot.Row.Background = WpfBrushes.Transparent;
            slot.Row.BorderBrush = WpfBrushes.Transparent;
        }

        if (slot.Accent != null)
            slot.Accent.Background = WpfBrushes.Transparent;
    }

    private void CancelSwitchClose()
    {
        if (_switchCloseTimer == null) return;
        _switchCloseTimer.Stop();
    }

    private void ScheduleSwitchClose()
    {
        _switchCloseTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _switchCloseTimer.Tick -= SwitchCloseTick;
        _switchCloseTimer.Tick += SwitchCloseTick;
        _switchCloseTimer.Stop();
        _switchCloseTimer.Start();
    }

    private void SwitchCloseTick(object? sender, EventArgs e)
        => CloseSwitchFlyout();

    private void CloseSwitchFlyout()
    {
        CancelSwitchClose();
        if (_switchPopup != null)
            _switchPopup.IsOpen = false;
        if (_switchParentRow != null)
        {
            _switchParentRow.Background = WpfBrushes.Transparent;
            _switchParentRow.BorderBrush = WpfBrushes.Transparent;
        }

        if (_switchParentAccent != null)
            _switchParentAccent.Background = WpfBrushes.Transparent;
    }

    private void CancelToolsClose()
    {
        if (_toolsCloseTimer == null) return;
        _toolsCloseTimer.Stop();
    }

    private void ScheduleToolsClose()
    {
        _toolsCloseTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _toolsCloseTimer.Tick -= ToolsCloseTick;
        _toolsCloseTimer.Tick += ToolsCloseTick;
        _toolsCloseTimer.Stop();
        _toolsCloseTimer.Start();
    }

    private void ToolsCloseTick(object? sender, EventArgs e)
        => CloseToolsFlyout();

    private void CloseToolsFlyout()
    {
        CancelToolsClose();
        if (_toolsPopup != null)
            _toolsPopup.IsOpen = false;
        if (_toolsParentRow != null)
        {
            _toolsParentRow.Background = WpfBrushes.Transparent;
            _toolsParentRow.BorderBrush = WpfBrushes.Transparent;
        }

        if (_toolsParentAccent != null)
            _toolsParentAccent.Background = WpfBrushes.Transparent;
    }

    private void CancelPowerClose()
    {
        if (_powerCloseTimer == null) return;
        _powerCloseTimer.Stop();
    }

    private void SchedulePowerClose()
    {
        _powerCloseTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _powerCloseTimer.Tick -= PowerCloseTick;
        _powerCloseTimer.Tick += PowerCloseTick;
        _powerCloseTimer.Stop();
        _powerCloseTimer.Start();
    }

    private void PowerCloseTick(object? sender, EventArgs e)
    {
        // 三级（切换/锁/解/关机）仍开着时，保留电源二级
        if (_switchPopup?.IsOpen == true) return;
        foreach (var slot in _peerFlyouts)
        {
            if (slot.Popup?.IsOpen == true) return;
        }

        ClosePowerFlyout();
    }

    private void ClosePowerFlyout()
    {
        CancelPowerClose();
        CloseSwitchFlyout();
        ClosePeerFlyouts();
        if (_powerPopup != null)
            _powerPopup.IsOpen = false;
        if (_powerParentRow != null)
        {
            _powerParentRow.Background = WpfBrushes.Transparent;
            _powerParentRow.BorderBrush = WpfBrushes.Transparent;
        }

        if (_powerParentAccent != null)
            _powerParentAccent.Background = WpfBrushes.Transparent;
    }

    /// <summary>「全部」行内嵌「息屏」复选框；不因息屏加宽子菜单 MinWidth。</summary>
    private FrameworkElement BuildLockAllWithTurnOffRow()
    {
        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));
        var textBrush = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27));
        var mutedBrush = new SolidColorBrush(WpfColor.FromRgb(0x6B, 0x7C, 0x8F));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };

        var left = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        left.Children.Add(CreateTrayIcon(TrayMenuIcons.LockAll, textBrush));
        left.Children.Add(new TextBlock
        {
            Text = TrayLockMenu.AllLabel,
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = textBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var check = new System.Windows.Controls.CheckBox
        {
            IsChecked = _lockTurnOffDisplay,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
            Focusable = false
        };
        var checkLabel = new TextBlock
        {
            Text = TrayLockMenu.TurnOffDisplayLabel,
            FontSize = 12,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = mutedBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        var turnOff = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = WpfHAlign.Right,
            Cursor = WpfCursors.Hand
        };
        turnOff.Children.Add(check);
        turnOff.Children.Add(checkLabel);

        void ToggleTurnOff()
        {
            check.IsChecked = check.IsChecked != true;
        }

        check.Checked += (_, _) => _onLockTurnOffDisplayChanged(true);
        check.Unchecked += (_, _) => _onLockTurnOffDisplayChanged(false);
        turnOff.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is System.Windows.Controls.CheckBox) return;
            e.Handled = true;
            ToggleTurnOff();
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(turnOff, 1);
        grid.Children.Add(left);
        grid.Children.Add(turnOff);

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(grid);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 10, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };
        row.MouseEnter += (_, _) =>
        {
            CancelToolsClose();
            CancelPowerClose();
            CancelPeerCloses();
            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = WpfBrushes.Transparent;
            row.BorderBrush = WpfBrushes.Transparent;
            accent.Background = WpfBrushes.Transparent;
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is System.Windows.Controls.CheckBox
                || IsDescendantOf(e.OriginalSource as DependencyObject, turnOff))
                return;
            e.Handled = true;
            try { _onLockAll(); } catch { /* ignore */ }
            CloseMenu();
        };
        return row;
    }

    private static bool IsDescendantOf(DependencyObject? node, DependencyObject ancestor)
    {
        while (node != null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    private FrameworkElement BuildSubItem(
        string label, Action action, bool forTools = false, ImageSource? icon = null,
        string? iconCode = null)
    {
        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };
        // 图标约 16+8，左右 Padding 约 28 → 行内文字可用宽
        var labelMaxW = TrayFlyoutCardWidth - 28 - ((forTools || icon != null || !string.IsNullOrEmpty(iconCode)) ? 24 : 0);
        var text = new TextBlock
        {
            Text = label,
            FontSize = label.Length > 16 ? 11 : 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = Math.Max(48, labelMaxW),
            ToolTip = label.Length > 12 ? label : null
        };

        FrameworkElement content = text;
        if (forTools || icon != null || !string.IsNullOrEmpty(iconCode))
        {
            var rowContent = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (!string.IsNullOrEmpty(iconCode))
                rowContent.Children.Add(CreateTrayIcon(iconCode, TrayItemIconBrush));
            else
            {
                var iconBox = new Border
                {
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    SnapsToDevicePixels = true
                };
                if (icon != null)
                {
                    iconBox.Child = new System.Windows.Controls.Image
                    {
                        Source = icon,
                        Width = 16,
                        Height = 16,
                        Stretch = Stretch.Uniform,
                        SnapsToDevicePixels = true
                    };
                }

                rowContent.Children.Add(iconBox);
            }

            rowContent.Children.Add(text);
            content = rowContent;
        }

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(content);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 14, 0),
            MinHeight = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };
        row.MouseEnter += (_, _) =>
        {
            if (forTools)
            {
                CancelToolsClose();
                CancelPowerClose();
                CancelPeerCloses();
            }
            else
            {
                CancelSwitchClose();
                CancelPowerClose();
            }

            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = WpfBrushes.Transparent;
            row.BorderBrush = WpfBrushes.Transparent;
            accent.Background = WpfBrushes.Transparent;
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseMenu();
            try { action(); } catch { /* ignore */ }
        };
        return row;
    }

    private static FrameworkElement BuildSeparator()
    {
        return new Border
        {
            Height = 1,
            Background = new SolidColorBrush(WpfColor.FromRgb(0xD5, 0xE0, 0xEC)),
            Margin = new Thickness(12, 6, 12, 6),
            HorizontalAlignment = WpfHAlign.Stretch,
            SnapsToDevicePixels = true
        };
    }

    private FrameworkElement BuildProjectItem()
    {
        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));
        var textBrush = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27));
        var emphasizeBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };
        var icon = CreateTrayIcon(IconCodes.Cast, textBrush);
        var text = new TextBlock
        {
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            VerticalAlignment = VerticalAlignment.Center
        };

        void ApplyChrome(bool hovered)
        {
            var chrome = ProjectionUi.Tray(_projectPhase, hovered);
            icon.Data = WpfIcon.GeometryOf(chrome.IconCode);
            text.Text = chrome.Label;
            var fg = chrome.Emphasized ? emphasizeBrush : textBrush;
            icon.Fill = fg;
            text.Foreground = fg;
        }

        ApplyChrome(false);

        var content = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        content.Children.Add(icon);
        content.Children.Add(text);

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(content);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 14, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };
        row.MouseEnter += (_, _) =>
        {
            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
            ApplyChrome(true);
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = WpfBrushes.Transparent;
            row.BorderBrush = WpfBrushes.Transparent;
            accent.Background = WpfBrushes.Transparent;
            ApplyChrome(false);
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseMenu();
            try { _onProject(); } catch { /* ignore */ }
        };
        return row;
    }

    private FrameworkElement BuildItem(string label, Action action, string? iconCode = null)
    {
        var hoverBg = new SolidColorBrush(WpfColor.FromRgb(0xE8, 0xF2, 0xFF));
        var hoverBorder = new SolidColorBrush(WpfColor.FromRgb(0xA9, 0xC3, 0xDE));
        var accentBrush = new SolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB));

        var accent = new Border
        {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(1.5),
            Background = WpfBrushes.Transparent,
            HorizontalAlignment = WpfHAlign.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(-8, 0, 0, 0)
        };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            FontFamily = new WpfFontFamily("Microsoft YaHei UI, Segoe UI"),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(0x11, 0x18, 0x27)),
            VerticalAlignment = VerticalAlignment.Center
        };
        FrameworkElement content = text;
        if (!string.IsNullOrEmpty(iconCode))
        {
            var rowContent = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            rowContent.Children.Add(CreateTrayIcon(iconCode, TrayItemIconBrush));
            rowContent.Children.Add(text);
            content = rowContent;
        }

        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(content);

        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = WpfBrushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 0, 14, 0),
            Height = 36,
            Margin = new Thickness(4, 1, 4, 1),
            Cursor = WpfCursors.Hand,
            Child = inner,
            SnapsToDevicePixels = true
        };
        row.MouseEnter += (_, _) =>
        {
            row.Background = hoverBg;
            row.BorderBrush = hoverBorder;
            accent.Background = accentBrush;
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = WpfBrushes.Transparent;
            row.BorderBrush = WpfBrushes.Transparent;
            accent.Background = WpfBrushes.Transparent;
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseMenu();
            try { action(); } catch { /* ignore */ }
        };
        return row;
    }

    private static Popup CreateSidePopup(FrameworkElement child) => new()
    {
        AllowsTransparency = true,
        StaysOpen = true,
        Focusable = false,
        Child = child
    };

    /// <summary>
    /// 用屏幕坐标放置侧浮层。嵌套 Popup 的 Placement=Right 会相对错误目标，导致三级盖住二级。
    /// Decide：按空间选左/右；Inherit：与二级同侧级联。
    /// </summary>
    private void PlaceSidePopup(
        Popup popup,
        FrameworkElement anchor,
        FrameworkElement content,
        FlyoutPlaceMode mode)
    {
        // 卡片 Margin=4 会在 Popup 内各占一侧；偏移用 -6 抵消，避免二三级视觉空隙过大
        const double cardGap = -6;

        if (content is FrameworkElement fe)
        {
            fe.Width = TrayFlyoutCardWidth;
            fe.MaxWidth = TrayFlyoutCardWidth;
            fe.MinWidth = TrayFlyoutCardWidth;
        }

        content.Measure(new System.Windows.Size(TrayFlyoutCardWidth, double.PositiveInfinity));
        var popupW = TrayFlyoutCardWidth;
        var popupH = content.DesiredSize.Height;
        if (popupH < 1) popupH = content.ActualHeight;
        if (popupH < 1) popupH = 80;

        double dpiX = 1, dpiY = 1;
        var src = PresentationSource.FromVisual(anchor) ?? PresentationSource.FromVisual(this);
        if (src?.CompositionTarget != null)
        {
            dpiX = src.CompositionTarget.TransformToDevice.M11;
            dpiY = src.CompositionTarget.TransformToDevice.M22;
        }

        System.Windows.Point screenTl;
        System.Windows.Point screenTr;
        try
        {
            var aw = anchor.ActualWidth > 1 ? anchor.ActualWidth : anchor.DesiredSize.Width;
            if (aw < 1) aw = TrayFlyoutCardWidth;
            screenTl = anchor.PointToScreen(new System.Windows.Point(0, 0));
            screenTr = anchor.PointToScreen(new System.Windows.Point(aw, 0));
        }
        catch
        {
            popup.PlacementTarget = anchor;
            popup.Placement = PlacementMode.Right;
            popup.HorizontalOffset = cardGap;
            popup.VerticalOffset = -10;
            return;
        }

        var dipLeft = screenTl.X / dpiX;
        var dipRight = screenTr.X / dpiX;
        var dipTop = screenTl.Y / dpiY;
        var work = SystemParameters.WorkArea;

        if (mode == FlyoutPlaceMode.Decide)
        {
            // 优先向右；右侧连三级都放不下时才向左
            var need = popupW * 2 + 8;
            var spaceRight = work.Right - dipRight;
            var spaceLeft = dipLeft - work.Left;
            _flyoutOpenRight = spaceRight >= need || (spaceRight >= popupW + 4 && spaceRight >= spaceLeft);
        }

        double x = _flyoutOpenRight ? dipRight + cardGap : dipLeft - popupW - cardGap;
        var y = dipTop - 10;

        if (y + popupH > work.Bottom - 4)
            y = Math.Max(work.Top + 4, work.Bottom - popupH - 4);
        if (y < work.Top + 4)
            y = work.Top + 4;

        // 同侧贴紧父项：禁止整窗拽到屏幕另一侧拉开大间距
        if (_flyoutOpenRight)
            x = Math.Min(x, Math.Max(dipRight + cardGap, work.Right - popupW - 4));
        else
            x = Math.Max(x, Math.Min(dipLeft - popupW - cardGap, work.Left + 4));

        popup.PlacementTarget = null;
        popup.Placement = PlacementMode.Absolute;
        popup.HorizontalOffset = x;
        popup.VerticalOffset = y;
    }

    private void CloseMenu()
    {
        if (_closing) return;
        _closing = true;
        CancelSwitchClose();
        CancelToolsClose();
        CancelPowerClose();
        try { ClosePeerFlyouts(); } catch { /* ignore */ }
        try
        {
            if (_switchPopup != null)
                _switchPopup.IsOpen = false;
        }
        catch { /* ignore */ }
        try
        {
            if (_toolsPopup != null)
                _toolsPopup.IsOpen = false;
        }
        catch { /* ignore */ }
        try
        {
            if (_powerPopup != null)
                _powerPopup.IsOpen = false;
        }
        catch { /* ignore */ }

        if (ReferenceEquals(_open, this))
            _open = null;
        try { Close(); } catch { /* ignore */ }
    }

    private static readonly SolidColorBrush TrayItemIconBrush = new(WpfColor.FromRgb(0x11, 0x18, 0x27));
    private static readonly SolidColorBrush TrayChevronBrush = new(WpfColor.FromRgb(0x6B, 0x7C, 0x8F));

    private static WpfPath CreateTrayIcon(string iconCode, System.Windows.Media.Brush fill, double size = 13)
    {
        var path = WpfIcon.Create(iconCode, fill, size);
        path.Margin = new Thickness(0, 0, 8, 0);
        path.VerticalAlignment = VerticalAlignment.Center;
        return path;
    }

    private static WpfPath CreateTrayChevron()
    {
        var path = WpfIcon.Create(TrayMenuIcons.ChevronRight, TrayChevronBrush, 12);
        path.VerticalAlignment = VerticalAlignment.Center;
        path.HorizontalAlignment = WpfHAlign.Right;
        return path;
    }

    private static void PlaceNearCursor(Window w, double width, double height)
    {
        if (width < 1) width = w.ActualWidth;
        if (height < 1) height = w.ActualHeight;
        if (width < 1 || height < 1) return;

        var mouse = WinForms.Control.MousePosition;
        double scaleX = 1d, scaleY = 1d;
        var source = PresentationSource.FromVisual(w);
        if (source?.CompositionTarget != null)
        {
            scaleX = source.CompositionTarget.TransformToDevice.M11;
            scaleY = source.CompositionTarget.TransformToDevice.M22;
        }
        else
        {
            var dpi = GetDpiForPoint(mouse.X, mouse.Y);
            if (dpi > 0)
                scaleX = scaleY = dpi / 96d;
        }
        var x = mouse.X / scaleX - width + 28;
        var y = mouse.Y / scaleY - height + 8;

        var work = SystemParameters.WorkArea;
        if (x < work.Left + 4) x = work.Left + 4;
        if (y < work.Top + 4) y = work.Top + 4;
        if (x + width > work.Right - 4) x = work.Right - width - 4;
        if (y + height > work.Bottom - 4) y = work.Bottom - height - 4;

        w.Left = x;
        w.Top = y;
    }

    private static void BringAboveShell(Window w)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            if (hwnd == IntPtr.Zero) return;
            const int hwndTopmost = -1;
            const uint swpNomove = 0x0002;
            const uint swpNosize = 0x0001;
            const uint swpShowwindow = 0x0040;
            const uint swpNoactivate = 0x0010;
            SetWindowPos(hwnd, (IntPtr)hwndTopmost, 0, 0, 0, 0, swpNomove | swpNosize | swpShowwindow);
            SetForegroundWindow(hwnd);
            w.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    SetWindowPos(hwnd, (IntPtr)hwndTopmost, 0, 0, 0, 0, swpNomove | swpNosize | swpNoactivate);
                }
                catch { /* ignore */ }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch { /* ignore */ }
    }

    private static uint GetDpiForPoint(int x, int y)
    {
        try
        {
            var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, 2);
            if (monitor != IntPtr.Zero
                && GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0
                && dpiX > 0)
                return dpiX;
        }
        catch
        {
            /* 96dpi */
        }

        return 96;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
