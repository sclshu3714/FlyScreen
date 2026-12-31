using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;
using FlyScreen.AppMaui;
using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.ViewModels;
using FlyScreen.AppMaui.Views.Controls;
using FlyScreen.AppMaui.Views.Dialogs;
using FlyScreen.AppMaui.Views.Pages;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Services.Tools;
using FlyScreen.Services.Tools.Hosting;
using FlyScreen.Services.Update;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Theme;
using MauiUiProfile = FlyScreen.AppMaui.Helpers.MauiUiProfile;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;
using System.Collections.ObjectModel;
using System.Text;

namespace FlyScreen.AppMaui.Views.Pages;

public partial class LayoutPageView : Grid
{
    public LayoutPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    private async void LayoutHelp_Clicked(object? sender, EventArgs e)
        => await PageHintHelp.ShowAsync(Host, LayoutTitleText?.Text, LayoutHintText?.Text);
    private void LayoutSegOne_Clicked(object? sender, EventArgs e) => Host!.Nav.LayoutSegOne_Clicked(sender, e);
    private void LayoutSegTwo_Clicked(object? sender, EventArgs e) => Host!.Nav.LayoutSegTwo_Clicked(sender, e);
    private void AddPeer_Clicked(object? sender, EventArgs e) => Host?.PageTransfer.AddPeer_Clicked(sender, e);
    private void RemovePeer_Clicked(object? sender, EventArgs e) => Host?.PageTransfer.RemovePeer_Clicked(sender, e);
    private void Reconnect_Clicked(object? sender, EventArgs e) => Host?.PageOptions.Reconnect_Clicked(sender, e);
    private void OpenTouchpad_Clicked(object? sender, EventArgs e) => Host?.PageOptions.OpenTouchpad_Clicked(sender, e);
    internal void ApplyResponsiveLayout(double width)
    {
        // 断点必须按整窗宽高判断：页面视图的宽度取决于「侧栏此刻是否显示」，
        // 拿它判断会自激——侧栏在 → 页面变窄 → 误判紧凑 → 收起侧栏 → 又是另一套宽度。
        // （「应用」按钮传进来的也是页面视图宽度，所以在这里统一改回主窗尺寸。）
        var w = Host?.Width > 0 ? Host!.Width : width;
        var h = Host?.Height > 0 ? Host!.Height : Height;
        if (w <= 0) return;

        // 模态弹层期间主页常被错误量成窄宽；若此时切抽屉，关弹窗后侧栏不会自动回来
        try
        {
            if (Navigation?.ModalStack?.Count > 0)
                return;
        }
        catch
        {
            // ignore
        }

        var metrics = MauiUiProfile.Resolve(w, h);
        Host!._ui = metrics;
        var compact = metrics.CompactNav;
        if (Host!._compactLayout != compact)
            AppLog.Info($"响应式布局：窗口 {w:0}x{h:0} · {metrics.Kind} · 紧凑侧栏 {(compact ? "开" : "关")}");
        Host!._compactLayout = compact;

        Host!.PhoneTopBar.IsVisible = compact;
        if (!compact)
            Host!._navOpen = false;

        // 侧栏宽度由控件库 GalleryNav 的 LayoutMode 决定（Expanded/Fluent/Compact）
        var paneWidth = Host!.ShellNav.PaneWidth;
        Host!.SidePane.WidthRequest = compact ? Math.Max(paneWidth, 240) : paneWidth;
        Host!.SidePane.IsVisible = !compact || Host!._navOpen;
        Host!.NavScrim.IsVisible = compact && Host!._navOpen;
        // 自定义壁纸 + 窄屏抽屉：侧栏实心，避免菜单透出主内容
        MauiThemeService.ApplyDrawerSurface(Host!.SidePane, opaque: compact && Host!._navOpen);

        // 宽屏：主区左侧让出固定侧栏；窄屏主区全宽
        Host!.MainPane.Margin = compact ? new Thickness(0) : new Thickness(paneWidth, 0, 0, 0);
        Host!.MainPane.Padding = new Thickness(metrics.PagePad);

        ApplyUiChrome(metrics);
        ApplyPageHints(metrics);
        Host!.PagePrograms.ApplyLayoutActionsPlacement(compact);
        Host!.PagePrograms.ApplyOptionsPlacement(compact);
        Host!.PageSecurity.ApplyKeyActionsPlacement(compact);
        Host!.PageOptions.EnsureOptionsScrollPolicy();
        Host!.PageBasic.ApplyXferToolbarLabels(iconOnly: compact || w < 640 || metrics.Kind == MauiUiProfileKind.PhoneLandscape);
        Host!.PagePrograms.ApplyProgListColumns();
        Host!.PageBasic.ApplyXferListColumns();
        Host!.PageNetwork.ConnConfigView.ApplyMetrics(metrics);
        ApplyDeviceListColumns();
        if (Host!.PageTools.IsVisible)
            Host!.PageTools.RefreshToolsPage();
    }

    /// <summary>顶栏 / 底栏 / 卡片边距 / 标题字号：按档位收紧，Host!.Desktop 保持原值。</summary>
    internal void ApplyUiChrome(MauiUiMetrics m)
    {
        if (Host!.PhoneTopBar != null)
        {
            Host!.PhoneTopBar.HeightRequest = m.TopBarH;
            Host!.PhoneTopBar.Padding = m.Kind == MauiUiProfileKind.PhoneLandscape
                ? new Thickness(2, 0, 6, 0)
                : new Thickness(4, 0, 8, 0);
        }

        if (Host!.MenuBtn != null)
        {
            Host!.MenuBtn.WidthRequest = m.TopBarBtn;
            Host!.MenuBtn.MinimumWidthRequest = m.TopBarBtn;
            Host!.MenuBtn.HeightRequest = m.TopBarBtn;
        }

        if (Host!.PhoneMsgBtn != null)
        {
            Host!.PhoneMsgBtn.WidthRequest = m.TopBarBtn;
            Host!.PhoneMsgBtn.MinimumWidthRequest = m.TopBarBtn;
            Host!.PhoneMsgBtn.HeightRequest = m.TopBarBtn;
        }

        if (Host!.PhoneMsgBtn?.Parent is Grid msgHost)
        {
            msgHost.WidthRequest = m.TopBarBtn;
            msgHost.HeightRequest = m.TopBarBtn;
        }

        if (Host!.PhoneProjectBtn != null)
            Host!.PhoneProjectBtn.HeightRequest = Math.Max(28, m.TopBarBtn - 4);

        if (Host!.PhoneTitleLabel != null)
            Host!.PhoneTitleLabel.FontSize = m.Kind == MauiUiProfileKind.PhoneLandscape ? 14 : 16;

        if (Host!.FooterBar != null)
            Host!.FooterBar.Margin = new Thickness(0, m.FooterMarginTop, 0, 0);

        foreach (var btn in new[] { Host!.ApplyBtn, Host!.ExitBtn, Host!.TrayBtn })
        {
            if (btn == null) continue;
            btn.HeightRequest = m.FooterBtnH;
            btn.MinimumWidthRequest = m.FooterMinW;
            btn.Padding = m.Kind == MauiUiProfileKind.PhoneLandscape
                ? new Thickness(12, 0)
                : new Thickness(16, 0);
        }

        ApplyCardPad(Host!.PageBasic, m.CardPad);
        ApplyCardPad(Host!.PageSecurity, m.CardPad);
        ApplyCardPad(Host!.PageNetwork.PanelConnConfig, m.CardPad);
        ApplyCardPad(Host!.PageNetwork.PanelDeviceMgmt, m.CardPad);
        ApplyCardPad(Host!.PageTransfer, m.CardPad);
        ApplyCardPad(Host!.PagePrograms, m.CardPad);
        ApplyCardPad(Host!.PageTools, m.CardPad);
        ApplyCardPad(Host!.PageAbout, m.CardPad);
        ApplyCardPad(Host!.PageHelp, m.CardPad);

        SetTitleFont(Host!.PageBasic.LayoutTitleText, m.TitleFont);
        SetTitleFont(Host!.PageSecurity.SecurityTitleText, m.TitleFont);
        SetTitleFont(Host!.PageNetwork.DiscoveryTitleText, m.TitleFont);
        SetTitleFont(Host!.PageTransfer.XferTitleText, m.TitleFont);
        SetTitleFont(Host!.PagePrograms.ProgTitleText, m.TitleFont);
        SetTitleFont(Host!.PageTools.ToolsTitleText, m.TitleFont);

        if (Host!.PageTools.ToolsShortcutHost != null)
        {
            // 矮屏压缩快捷栏占位，把高度让给工具列表
            Host!.PageTools.ToolsShortcutHost.MinimumHeightRequest = m.Kind == MauiUiProfileKind.PhoneLandscape ? 40 : 72;
            Host!.PageTools.ToolsShortcutHost.Margin = m.Kind == MauiUiProfileKind.PhoneLandscape
                ? new Thickness(0, 0, 0, 4)
                : new Thickness(0, 0, 0, 12);
        }

        if (Host!.PageNetwork.RefreshDiscoveryBtn != null)
        {
            Host!.PageNetwork.RefreshDiscoveryBtn.HeightRequest = m.ConnBtn;
            Host!.PageNetwork.RefreshDiscoveryBtn.WidthRequest = -1;
        }
    }

    internal static void ApplyCardPad(VisualElement? host, double pad)
    {
        if (host == null) return;
        if (host is Border b)
        {
            b.Padding = pad;
            return;
        }

        if (host is not IVisualTreeElement vte) return;
        foreach (var child in vte.GetVisualChildren())
        {
            if (child is Border { StrokeThickness: >= 1 } border && border.Padding.Left >= 8)
            {
                border.Padding = new Thickness(pad);
                return;
            }
        }
    }

    internal static void SetTitleFont(Label? label, double size)
    {
        if (label != null)
            label.FontSize = size;
    }

    internal void ApplyPageHints(MauiUiMetrics m)
    {
        // 各页说明改由标题旁帮助按钮弹出，不再占列表上方高度
        SetHint(Host!.PageBasic.LayoutHintText, false, m.HintFont);
        SetHint(Host!.PageSecurity.SecurityHintText, false, m.HintFont);
        SetHint(Host!.PageSecurity.SecuritySyncHintText, false, m.HintFont);
        if (Host!.PageNetwork.DiscoveryHintText != null)
            Host!.PageNetwork.DiscoveryHintText.IsVisible = false;
        SetHint(Host!.PageTransfer.XferHintText, false, m.HintFont);
        SetHint(Host!.PagePrograms.ProgHintText, false, m.HintFont);
        SetHint(Host!.PageTools.ToolsHintText, false, m.HintFont);
        SetHint(Host!.PageLog.LogHintText, false, m.HintFont);
    }

    internal static void SetHint(Label? label, bool show, double font)
    {
        if (label == null) return;
        label.IsVisible = show;
        label.FontSize = font;
    }


    /// <summary>设备管理表：按档隐藏次要列、收窄操作列。</summary>
    internal void ApplyDeviceListColumns()
    {
        if (Host!.PageNetwork.DevListHeaderGrid == null) return;
        var m = Host!._ui;
        var cols = BuildDeviceColumns(m);
        var pad = m.Kind == MauiUiProfileKind.Desktop
            ? new Thickness(12, 8)
            : new Thickness(8, 6);

        Host!.PageNetwork.DevListHeaderGrid.ColumnDefinitions = cols;
        Host!.PageNetwork.DevListHeaderGrid.Padding = pad;
        if (Host!.PageNetwork.DevColKind != null) Host!.PageNetwork.DevColKind.IsVisible = !m.DevHideKind;
        if (Host!.PageNetwork.DevColAddr != null) Host!.PageNetwork.DevColAddr.IsVisible = !m.DevHideAddr;
        if (Host!.PageNetwork.DevColStatus != null) Host!.PageNetwork.DevColStatus.IsVisible = !m.DevHideStatus;
        if (Host!.PageNetwork.DevColOp != null) Host!.PageNetwork.DevColOp.IsVisible = true;

        if (Host!.PageNetwork.DeviceInventoryList == null) return;
        foreach (var child in Host!.PageNetwork.DeviceInventoryList.Children)
            ApplyDeviceRowColumns(child, cols, pad, m);
    }

    internal ColumnDefinitionCollection BuildDeviceColumns(MauiUiMetrics m)
    {
        var kind = m.DevHideKind ? 0d : MeasureDeviceKindColumnWidth();
        if (m.Kind == MauiUiProfileKind.Desktop)
        {
            return
            [
                new(new GridLength(1.4, GridUnitType.Star)),
                new(new GridLength(kind)),
                new(new GridLength(1.2, GridUnitType.Star)),
                new(new GridLength(1.6, GridUnitType.Star)),
                new(new GridLength(96))
            ];
        }

        // 名称 / 类型 / 地址 / 状态 / 操作；隐藏列宽为 0
        // 窄屏状态改走星号列：历史设备「离线 · 历史设备 · 上次在线 …」不能再被固定 100 宽裁掉
        var addr = m.DevHideAddr ? 0d : 72d;
        var status = m.DevHideStatus
            ? new GridLength(0)
            : new GridLength(1.6, GridUnitType.Star);
        return
        [
            new(new GridLength(1.1, GridUnitType.Star)),
            new(new GridLength(kind)),
            new(new GridLength(addr)),
            new(status),
            new(new GridLength(Math.Max(m.DevOpCol, 80)))
        ];
    }

    /// <summary>类型列按当前表头与通道标签实测，保证各行列对齐。</summary>
    double MeasureDeviceKindColumnWidth()
    {
        var texts = new HashSet<string>(StringComparer.Ordinal);
        var header = Host!.PageNetwork.DevColKind?.Text;
        texts.Add(string.IsNullOrEmpty(header) ? Loc.T("Net.Col.Kind") : header);

        var source = string.Equals(Host!._networkSubPage, "history", StringComparison.Ordinal)
            ? Host!._deviceHistory
            : Host!._deviceInventory;
        foreach (var item in source)
        {
            foreach (var row in item.ChannelRows)
            {
                if (!string.IsNullOrEmpty(row.KindLabel))
                    texts.Add(row.KindLabel);
            }
        }

        double max = 0;
        foreach (var text in texts)
        {
            var probe = new Label
            {
                Text = text,
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.NoWrap
            };
            var size = probe.Measure(double.PositiveInfinity, double.PositiveInfinity);
            var width = size.Width > 1 ? size.Width : EstimateKindLabelWidth(text);
            if (width > max) max = width;
        }

        // 标签右边距 12，再留测量余量，避免末字被裁
        return Math.Ceiling(max) + 12 + 8;
    }

    static double EstimateKindLabelWidth(string text)
    {
        double width = 0;
        foreach (var ch in text)
            width += ch > 0x7F ? 14 : 8;
        return width;
    }

    internal static void ApplyDeviceRowColumns(IView child, ColumnDefinitionCollection cols, Thickness pad, MauiUiMetrics m)
    {
        if (child is Grid grid)
        {
            if (string.Equals(grid.ClassId, "DeviceInventoryRow", StringComparison.Ordinal))
            {
                grid.ColumnDefinitions = CloneColumns(cols);
                grid.Padding = new Thickness(pad.Left, 0);
            }
            else if (string.Equals(grid.ClassId, "DeviceChannelRow", StringComparison.Ordinal))
            {
                var inner = new ColumnDefinitionCollection();
                for (var i = 1; i <= 3 && i < cols.Count; i++)
                    inner.Add(new ColumnDefinition(cols[i].Width));
                grid.ColumnDefinitions = inner;
                grid.Padding = pad.Left == 12 ? new Thickness(0, 10) : new Thickness(0, 6);
                if (grid.Children.Count >= 3)
                {
                    if (grid.Children[0] is VisualElement kind) kind.IsVisible = !m.DevHideKind;
                    if (grid.Children[1] is VisualElement addr) addr.IsVisible = !m.DevHideAddr;
                    if (grid.Children[2] is VisualElement status) status.IsVisible = !m.DevHideStatus;
                }
            }

            foreach (var part in grid.Children)
                ApplyDeviceRowColumns(part, cols, pad, m);
            return;
        }

        if (child is Layout layout)
        {
            foreach (var part in layout.Children)
                ApplyDeviceRowColumns(part, cols, pad, m);
        }
    }

    internal static ColumnDefinitionCollection CloneColumns(ColumnDefinitionCollection src)
    {
        var copy = new ColumnDefinitionCollection();
        foreach (var c in src)
            copy.Add(new ColumnDefinition(c.Width));
        return copy;
    }

    // 方向 / 文件名 / 状态 / 操作必显；窄屏先藏大小，再藏对端；状态与操作固定窄宽
    /// <summary>WinUI CollectionView 滚动条叠在内容上，列宽计算预留沟槽避免挡住操作列。</summary>
    internal const double ListScrollGutter = 18;
    internal const double XferWDir = 40;
    internal const double XferWStatus = 52;
    internal const double XferWAction = 64;
    internal const double XferWPeerPref = 72;
    internal const double XferWSizePref = 56;
    internal const double XferWNameMin = 64;
    internal const double XferColSpacing = 4;
    internal void TransferListHost_SizeChanged(object? sender, EventArgs e)
        => ApplyXferListColumns();

    internal void XferToolBarHost_SizeChanged(object? sender, EventArgs e)
    {
        if (Host!.PageTransfer.XferToolBarHost == null || Width <= 1) return;
        var forceIcon = Host!._compactLayout || Width < 640
                        || Host!._ui.Kind == MauiUiProfileKind.PhoneLandscape
                        || (Host!.PageTransfer.XferToolBarHost.Width > 1 && Host!.PageTransfer.XferToolBarHost.Width < 420);
        ApplyXferToolbarLabels(forceIcon);
    }

    /// <summary>传输按钮组：文字由控件库 ButtonGroup/Button 自适应换行，这里只刷新文案。</summary>
    internal void ApplyXferToolbarLabels(bool iconOnly)
    {
        if (Host!.PageTransfer.DirectTransferBtn == null) return;

        Host!.PageTransfer.DirectTransferBtn.Header = Loc.T("Xfer.Direct");
        Host!.PageTransfer.OpenInboxBtn.Header = Loc.T("Xfer.OpenInbox");
        Host!.PageTransfer.ReceiveClipboardBtn.Header = Loc.T("Xfer.ReceiveClipboard");
        Host!.PageTransfer.ClearTransfersBtn.Header = Loc.T("Xfer.ClearDone");

        ToolTipProperties.SetText(Host!.PageTransfer.DirectTransferBtn, Loc.T("Xfer.Direct"));
        ToolTipProperties.SetText(Host!.PageTransfer.OpenInboxBtn, Loc.T("Xfer.OpenInbox"));
        ToolTipProperties.SetText(Host!.PageTransfer.ReceiveClipboardBtn, Loc.T("Xfer.ReceiveClipboard"));
        ToolTipProperties.SetText(Host!.PageTransfer.ClearTransfersBtn, Loc.T("Xfer.ClearDone"));
    }

    /// <summary>列宽之和≈容器宽；文件名优先，不够时藏大小再藏对端；状态/操作固定。</summary>
    internal void ApplyXferListColumns()
    {
        if (Host!.PageTransfer.TransferListHost == null || Host!.PageTransfer.TransferListHeader == null) return;

        var hostW = Host!.PageTransfer.TransferListHost.Width;
        if (hostW < 40)
        {
            var pageW = Width > 0 ? Width : 360;
            hostW = Math.Max(240, pageW - (Host!._compactLayout ? 48 : 168 + 48));
        }

        hostW = Math.Max(40, hostW - ListScrollGutter);

        // 必显：方向 + 状态 + 操作 + 5 段间距；余量给文件名（+可选对端/大小）
        var must = XferWDir + XferWStatus + XferWAction + XferColSpacing * 5;
        var rest = hostW - must;

        double peerW;
        double sizeW;
        double nameW;
        if (rest < XferWNameMin)
        {
            peerW = 0;
            sizeW = 0;
            nameW = Math.Max(48, rest);
        }
        else if (rest < XferWNameMin + XferWPeerPref)
        {
            // 仅文件名（+尽量一点对端也不给，保证名称）
            peerW = 0;
            sizeW = 0;
            nameW = rest;
        }
        else if (rest < XferWNameMin + XferWPeerPref + XferWSizePref)
        {
            // 有对端，藏大小
            peerW = XferWPeerPref;
            sizeW = 0;
            nameW = rest - peerW;
        }
        else
        {
            peerW = XferWPeerPref;
            sizeW = XferWSizePref;
            nameW = rest - peerW - sizeW;
        }

        var used = XferWDir + nameW + peerW + sizeW + XferWStatus + XferWAction + XferColSpacing * 5;
        if (used < hostW)
            nameW += hostW - used;
        else if (used > hostW + 0.5)
            nameW = Math.Max(48, nameW - (used - hostW));

        var widths = new[] { XferWDir, nameW, peerW, sizeW, XferWStatus, XferWAction };
        TransferListRowView.SharedColWidths = widths;

        Host!.PageTransfer.TransferListHeader.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(new GridLength(widths[0])),
            new(new GridLength(widths[1])),
            new(new GridLength(widths[2])),
            new(new GridLength(widths[3])),
            new(new GridLength(widths[4])),
            new(new GridLength(widths[5])),
        };
        Host!.PageTransfer.ColPeer.IsVisible = peerW > 1;
        Host!.PageTransfer.ColSize.IsVisible = sizeW > 1;
        Host!.PageTransfer.ColStatus.IsVisible = true;
        Host!.PageTransfer.ColOption.IsVisible = true;

        foreach (var row in Host!.PageTransfer.TransferListRows.Children.OfType<TransferListRowView>())
            row.ApplySharedWidths();

        if (!_xferListLogged)
        {
            _xferListLogged = true;
            var rows = Host!.PageTransfer.TransferListRows;
            AppLog.Info(
                $"传输列表：容器 {hostW:0} 宽 · 行容器 {rows.Width:0} 高 · 行数 {rows.Children.Count - 1} · 行宽 [{string.Join(",", widths.Select(w => w.ToString("0")))}]");
        }
    }

    private bool _xferListLogged;

    // 勾选 / 语言 / 状态 / 操作 必显；窄屏只可隐藏大小
    internal const double ProgWCheck = 32;
    internal const double ProgWStatus = 56;
    internal const double ProgWActions = 64; // ▶ + ⋮
    internal const double ProgWLangMin = 72;
    internal const double ProgWLangPref = 88;
    internal const double ProgWSizePref = 56;
    internal const double ProgWNameMin = 56;
    internal const double ProgColSpacing = 4;
    /// <summary>矩阵中的所有机器槽位。</summary>
    internal readonly ObservableCollection<MachineSlot> Slots = [];

    /// <summary>当前选中的槽位。</summary>
    internal MachineSlot? Selected;

    /// <summary>是否两行布局。</summary>
    internal bool TwoRow = true;

    /// <summary>Windows 原生拖拽的源槽位。</summary>
    internal MachineSlot? NativeDragSource;

    /// <summary>宿主服务入口（由 MainPage 提供）。</summary>
    private MauiAppHost? AppHost => Host?.Services;

    /// <summary>拖拽数据格式标识。</summary>
    internal const double PanDragThreshold = 12;

    internal const string DragSlotKey = "FlyScreen.MachineSlot";

    private bool _matrixInputWired;
    private MachineSlot? _matrixTouchSlot;
    private Border? _matrixTouchBorder;
    private Point _matrixTouchOrigin;
    private bool _matrixDragging;
    private bool _matrixPointerEnding;
    private Point _matrixLastPos;
    private bool _matrixMoved;
    // 卡片文字是创建时写死的（不是绑定），状态变了才需要重建；
    // 原来状态定时器每 2 秒无条件清空重建，长跑一天会 new/销毁上万个原生 View，越跑越卡。
    private string _matrixSnapshot = "";
    private long _matrixRebuiltAt;
    internal Border CreateSlotCard(MachineSlot slot)
    {
        // 与 Win 一致：默认 Margin=4；2×2 时 Margin=3；内边距由内容模板自身 Margin 承担
        var margin = TwoRow ? new Thickness(3) : new Thickness(4);
        var border = new Border
        {
            Margin = margin,
            Padding = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BindingContext = slot
        };
        ApplySlotCardChrome(border, slot);

        var statusColor = slot.IsLinkActive
            ? (Color)Application.Current!.Resources["Success"]
            : slot.IsLinkOneWay
                ? (Color)Application.Current!.Resources["Blue"]
                : (Color)Application.Current!.Resources["Muted"];

        View main;
        if (TwoRow)
        {
            // 对齐 Win MachineCard2x2：图标左 + 文字右
            var grid = new Grid
            {
                Margin = new Thickness(6, 4),
                ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new(GridLength.Auto),
                    new(GridLength.Star)
                },
                ColumnSpacing = 10,
                VerticalOptions = LayoutOptions.Center
            };
            grid.Add(CreatePcIcon(), 0, 0);
            var text = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 3 };
            text.Children.Add(new Label
            {
                Text = slot.PositionLabel,
                FontSize = 11,
                TextColor = (Color)Application.Current!.Resources["Muted"],
                Margin = new Thickness(0, 0, 0, 1)
            });
            text.Children.Add(new Label
            {
                Text = slot.CardTitle,
                FontSize = 13,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.TailTruncation,
                HorizontalTextAlignment = TextAlignment.Start
            });
            text.Children.Add(CreateSlotStatusView(slot, statusColor, TextAlignment.Start, new Thickness(0, 3, 0, 0)));
            if (slot.HasAddressHint)
            {
                text.Children.Add(new Label
                {
                    Text = slot.AddressHint,
                    FontSize = 9,
                    TextColor = (Color)Application.Current!.Resources["Muted"],
                    LineBreakMode = LineBreakMode.TailTruncation,
                    HorizontalTextAlignment = TextAlignment.Start,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }
            if (slot.ShowHostHint)
            {
                text.Children.Add(new Label
                {
                    Text = slot.CardEdgeHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Blue"],
                    HorizontalTextAlignment = TextAlignment.Start,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                text.Children.Add(new Label
                {
                    Text = slot.CardHostHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Muted"],
                    HorizontalTextAlignment = TextAlignment.Start,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (slot.ShowAsRemotePrimary)
                text.Children.Add(CreateRemoteMenuButton(slot));

            grid.Add(text, 1, 0);
            main = grid;
        }
        else
        {
            // 对齐 Win MachineCard1x4：位置 / 图标 / 名称 / 状态 纵向居中
            var stack = new VerticalStackLayout
            {
                Margin = new Thickness(4),
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Center,
                Spacing = 0
            };
            stack.Children.Add(new Label
            {
                Text = slot.PositionLabel,
                FontSize = 11,
                TextColor = (Color)Application.Current!.Resources["Muted"],
                HorizontalTextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });
            var icon = CreatePcIcon();
            icon.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(icon);
            stack.Children.Add(new Label
            {
                Text = slot.CardTitle,
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.TailTruncation,
                HorizontalTextAlignment = TextAlignment.Center
            });
            stack.Children.Add(CreateSlotStatusView(slot, statusColor, TextAlignment.Center, new Thickness(0, 4, 0, 0)));
            if (slot.HasAddressHint)
            {
                stack.Children.Add(new Label
                {
                    Text = slot.AddressHint,
                    FontSize = 9,
                    TextColor = (Color)Application.Current!.Resources["Muted"],
                    LineBreakMode = LineBreakMode.TailTruncation,
                    HorizontalTextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }
            if (slot.ShowHostHint)
            {
                stack.Children.Add(new Label
                {
                    Text = slot.CardEdgeHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Blue"],
                    HorizontalTextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                stack.Children.Add(new Label
                {
                    Text = slot.CardHostHint,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["Muted"],
                    HorizontalTextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            if (slot.ShowAsRemotePrimary)
                stack.Children.Add(CreateRemoteMenuButton(slot));

            main = stack;
        }

        // 叠层：主卡相对整卡居中；子卡贴底不挤占主卡高度
        if (slot.ShowRemoteSubCard)
        {
            var root = new Grid();
            main.VerticalOptions = LayoutOptions.Center;
            root.Add(main);
            var sub = CreateRemoteSubCard(slot);
            sub.VerticalOptions = LayoutOptions.End;
            root.Add(sub);
            border.Content = root;
        }
        else
        {
            border.Content = main;
        }
        AttachSlotGestures(border, slot);
        AttachSlotHover(border, slot);
        return border;
    }

    /// <summary>桌面端指针悬停（手机无鼠标，手势不会触发）。</summary>
    internal void AttachSlotHover(Border border, MachineSlot slot)
    {
        var hover = new PointerGestureRecognizer();
        hover.PointerEntered += (_, _) =>
        {
            if (!_matrixDragging)
                ApplySlotHoverChrome(border, slot);
        };
        hover.PointerExited += (_, _) =>
        {
            if (!_matrixDragging)
                ApplySlotCardChrome(border, slot);
        };
        border.GestureRecognizers.Add(hover);
    }

    internal View CreateRemoteMenuButton(MachineSlot slot)
    {
        var muted = (Color)Application.Current!.Resources["Muted"];
        var btn = new Button
        {
            Text = string.Empty,
            FontSize = 14,
            Padding = new Thickness(8, 2),
            Margin = new Thickness(0, 4, 0, 0),
            HorizontalOptions = LayoutOptions.End,
            BackgroundColor = Colors.Transparent,
            TextColor = muted
        };
        MauiAppIcons.SetIconOnly(btn, IconCodes.More, 14);
        btn.Clicked += async (_, _) => await Host!.PageNetwork.OpenRemoteShadowMenuAsync(slot).ConfigureAwait(true);
        return btn;
    }

    internal View CreateSlotStatusView(MachineSlot slot, Color statusColor, TextAlignment align, Thickness margin)
    {
        var text = slot.ShowAsRemotePrimary ? slot.CardStatus : slot.DisplaySubtitle;
        if (!slot.ShowRetryConnect)
        {
            return new Label
            {
                Text = text,
                FontSize = 11,
                FontAttributes = FontAttributes.Bold,
                TextColor = statusColor,
                HorizontalTextAlignment = align,
                Margin = margin
            };
        }

        var muted = (Color)Application.Current!.Resources["Muted"];
        var blue = (Color)Application.Current!.Resources["Blue"];
        var btn = new Button
        {
            Text = text,
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            TextColor = muted,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            BorderColor = Colors.Transparent,
            Padding = new Thickness(4, 1),
            Margin = margin,
            HorizontalOptions = align == TextAlignment.Center ? LayoutOptions.Center : LayoutOptions.Start
        };
        // 无底无边；指针进入变蓝（悬停反馈），点击仅重试该槽位
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => btn.TextColor = blue;
        pointer.PointerExited += (_, _) => btn.TextColor = muted;
        btn.GestureRecognizers.Add(pointer);
        btn.Clicked += async (_, _) =>
        {
            var name = slot.Name?.Trim() ?? "";
            if (string.IsNullOrEmpty(name)) return;
            Host!.SetStatusText(string.Format(Loc.T("Status.RetryingPeer"), name));
            try
            {
                await AppHost!.Connections.RetryOutboundAsync(name).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Host!.SetStatusText(string.Format(Loc.T("Status.RetryPeerFail"), name, ex.Message));
            }
        };
        return btn;
    }

    internal View CreateRemoteSubCard(MachineSlot slot)
    {
        var blue = (Color)Application.Current!.Resources["Blue"];
        Color blueSoft;
        if (Application.Current.Resources.TryGetValue("BlueSoft", out var soft) && soft is Color c)
            blueSoft = c;
        else
            blueSoft = blue.WithAlpha(0.15f);
        var grid = new Grid
        {
            Padding = new Thickness(8, 10),
            Margin = new Thickness(0),
            MinimumHeightRequest = 78,
            RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star),
                new(GridLength.Auto)
            }
        };
        var head = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star),
                new(GridLength.Auto)
            }
        };
        head.Add(new Label
        {
            Text = slot.ActiveRemoteStatusText,
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            TextColor = (Color)Application.Current.Resources["Success"],
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 0, 4, 0)
        }, 0, 0);
        var more = new Button
        {
            Text = string.Empty,
            FontSize = 16,
            FontAttributes = FontAttributes.Bold,
            WidthRequest = 28,
            HeightRequest = 28,
            Padding = 0,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            BackgroundColor = Colors.Transparent,
            TextColor = (Color)Application.Current.Resources["Muted"]
        };
        MauiAppIcons.SetIconOnly(more, IconCodes.More, 16);
        more.Clicked += async (_, _) => await Host!.PageNetwork.OpenRemoteShadowMenuAsync(slot).ConfigureAwait(true);
        head.Add(more, 1, 0);
        grid.Add(head, 0, 0);
        grid.Add(new Label
        {
            Text = slot.ActiveRemoteName,
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            TextColor = blue,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 4, 0, 0)
        }, 0, 1);
        grid.Add(new Label
        {
            Text = slot.ActiveRemoteBindHint,
            FontSize = 9,
            TextColor = (Color)Application.Current.Resources["Muted"],
            LineBreakMode = LineBreakMode.WordWrap,
            Margin = new Thickness(0, 4, 0, 0)
        }, 0, 2);

        return new Border
        {
            Stroke = blue,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = blueSoft,
            Content = grid
        };
    }

    /// <summary>
    /// 仅 MacCatalyst 用系统拖放。
    /// WinUI 清单为 requireAdministrator（穿边钩子），提权进程下 OLE/WinUI DnD 会
    /// 「Drag start failed… elevated process」灾难性故障，故矩阵与工具→快捷栏均走指针拖拽。
    /// </summary>
    internal static bool SupportsNativeDragDrop =>
        DeviceInfo.Platform == DevicePlatform.MacCatalyst;

    internal void AttachSlotGestures(Border border, MachineSlot slot)
    {
        if (!SupportsNativeDragDrop)
            return; // Win / 触摸端由 EnsureMatrixDragInput 统一处理

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => OnSlotTapped(slot);
        border.GestureRecognizers.Add(tap);

        var drag = new DragGestureRecognizer();
        drag.DragStarting += (_, e) =>
        {
            var idx = Slots.IndexOf(slot);
            if (idx < 0) return;
            e.Data.Properties[DragSlotKey] = idx;
            NativeDragSource = slot;
            SelectSlotOnly(slot);
        };
        border.GestureRecognizers.Add(drag);

        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) =>
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            var src = NativeDragSource;
            var on = src != null && !ReferenceEquals(src, slot);
            if (slot.IsDropTarget == on) return;
            foreach (var s in Slots)
                s.IsDropTarget = ReferenceEquals(s, slot) && on;
            RefreshMatrixCardChrome();
        };
        drop.DragLeave += (_, _) =>
        {
            if (!slot.IsDropTarget) return;
            slot.IsDropTarget = false;
            ApplySlotCardChrome(border, slot);
        };
        drop.Drop += (_, e) =>
        {
            e.Handled = true;
            try
            {
                if (!TryResolveDragSourceSlot(e.Data, out var src) || src == null)
                    src = NativeDragSource;
                if (src == null || ReferenceEquals(src, slot)) return;

                SwapSlotData(src, slot);
                SyncSlotLocalFlags();
                Host!.PageNetwork.RefreshSlotBoundRemotes();
                SelectSlotOnly(slot);
                ClearMatrixDropTargets();
                NativeDragSource = null;
                RebuildMatrix();
                Host!.SetStatusText("已互换位置（请点「应用」同步）");
            }
            catch (Exception ex)
            {
                AppLog.Warn("布局拖拽互换失败: " + ex.Message);
            }
            finally
            {
                NativeDragSource = null;
                ClearMatrixDropTargets();
            }
        };
        border.GestureRecognizers.Add(drop);
    }
    internal void SyncSlotsFromSettings()
    {
        var s = AppHost!.Settings;
        s.EnsureLocalMachineSlot();
        AppHost.LayoutSync.RepairSlotDisplayNames();
        var local = LocalPeerIdentity.MachineName;
        while (s.MachineSlots.Count < 4) s.MachineSlots.Add("");

        Slots.Clear();
        for (var i = 0; i < 4; i++)
        {
            var name = s.MachineSlots[i]?.Trim() ?? "";
            var env = Environment.MachineName;
            var envOk = !LocalPeerIdentity.IsBogusMachineName(env);
            var slot = new MachineSlot
            {
                Index = i,
                Name = name,
                DeviceId = string.Equals(name, local, StringComparison.OrdinalIgnoreCase)
                    ? ""
                    : s.SlotPeerId(i),
                IsLocal = string.Equals(name, local, StringComparison.OrdinalIgnoreCase)
                          || (envOk && string.Equals(name, env, StringComparison.OrdinalIgnoreCase)),
                Enabled = !string.IsNullOrWhiteSpace(name)
            };
            slot.SetLayoutHint(TwoRow);
            slot.RefreshStatus();
            Slots.Add(slot);
        }

        MachineSlot.SyncAddressHints(Slots);
        MachineSlot.SyncLocalLayoutIndices(Slots);
        RemoteBindingHelper.ApplyToSlots(Slots, AppHost!.Settings);
        Selected = null;
    }

    internal void RebuildMatrix()
    {
        _matrixSnapshot = BuildMatrixSnapshot();
        _matrixRebuiltAt = System.Environment.TickCount64;
        var dragSlot = _matrixTouchSlot;
        var dragging = _matrixDragging;
#if WINDOWS
        var dragPos = _matrixLastPos;
#else
        var dragPos = _matrixTouchOrigin;
#endif

        // 与 Win UniformGrid 一致：1×4 或 2×2，卡片拉伸填满
        MachineMatrix.IsClippedToBounds = false;
        // 透明底也要能命中触摸（子卡片 InputTransparent 时事件落到矩阵）
        MachineMatrix.BackgroundColor = Colors.Transparent;
        MachineMatrix.Children.Clear();
        MachineMatrix.RowDefinitions.Clear();
        MachineMatrix.ColumnDefinitions.Clear();

        var rows = TwoRow ? 2 : 1;
        var cols = TwoRow ? 2 : 4;
        for (var r = 0; r < rows; r++)
            MachineMatrix.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        for (var c = 0; c < cols; c++)
            MachineMatrix.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        for (var i = 0; i < Slots.Count; i++)
        {
            var slot = Slots[i];
            var border = CreateSlotCard(slot);
            // 非系统 DnD：卡片透明给矩阵，由矩阵级指针/触摸完成拖拽（否则移出卡片边界就断）
            if (!SupportsNativeDragDrop)
                border.InputTransparent = true;
            Grid.SetRow(border, i / cols);
            Grid.SetColumn(border, i % cols);
            MachineMatrix.Children.Add(border);
        }

        EnsureMatrixDragInput();

        // 状态刷新等路径重建矩阵时，把拖拽视觉挂回同一槽位的新卡片
        if (dragSlot != null)
            RestoreMatrixDragVisual(dragSlot, dragging, dragPos);
    }
    internal bool TryResolveDragSourceSlot(DataPackageView data, out MachineSlot? src)
    {
        src = null;
        if (!data.Properties.TryGetValue(DragSlotKey, out var obj) || obj == null)
            return false;

        switch (obj)
        {
            case int idx when idx >= 0 && idx < Slots.Count:
                src = Slots[idx];
                return true;
            case long l when l >= 0 && l < Slots.Count:
                src = Slots[(int)l];
                return true;
            case MachineSlot slot:
                src = slot;
                return true;
            case string s when int.TryParse(s, out var parsed) && parsed >= 0 && parsed < Slots.Count:
                src = Slots[parsed];
                return true;
            default:
                return false;
        }
    }

    internal void EnsureMatrixDragInput()
    {
        if (SupportsNativeDragDrop || _matrixInputWired || MachineMatrix == null)
            return;
        _matrixInputWired = true;

#if ANDROID
        MachineMatrix.HandlerChanged += (_, _) => WireAndroidMatrixTouch();
        WireAndroidMatrixTouch();
#elif WINDOWS
        // 提权进程不能用 WinUI DnD；原生指针 + Capture，鼠标拖出卡片也不丢
        MachineMatrix.HandlerChanged += (_, _) => WireWindowsMatrixPointer();
        WireWindowsMatrixPointer();
#else
        var pointer = new PointerGestureRecognizer();
        pointer.PointerPressed += (_, e) =>
        {
            var pos = e.GetPosition(MachineMatrix);
            if (pos.HasValue) MatrixTouchBegan(pos.Value);
        };
        pointer.PointerMoved += (_, e) =>
        {
            var pos = e.GetPosition(MachineMatrix);
            if (pos.HasValue) MatrixTouchMoved(pos.Value);
        };
        pointer.PointerReleased += (_, e) =>
        {
            var pos = e.GetPosition(MachineMatrix);
            MatrixTouchEnded(pos ?? _matrixTouchOrigin, cancelled: false);
        };
        MachineMatrix.GestureRecognizers.Add(pointer);
#endif
    }

#if WINDOWS
    internal void WireWindowsMatrixPointer()
    {
        if (MachineMatrix.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        native.PointerPressed -= OnWindowsMatrixPointerPressed;
        native.PointerMoved -= OnWindowsMatrixPointerMoved;
        native.PointerReleased -= OnWindowsMatrixPointerReleased;
        native.PointerCanceled -= OnWindowsMatrixPointerCanceled;
        native.PointerCaptureLost -= OnWindowsMatrixPointerCaptureLost;

        native.PointerPressed += OnWindowsMatrixPointerPressed;
        native.PointerMoved += OnWindowsMatrixPointerMoved;
        native.PointerReleased += OnWindowsMatrixPointerReleased;
        native.PointerCanceled += OnWindowsMatrixPointerCanceled;
        native.PointerCaptureLost += OnWindowsMatrixPointerCaptureLost;
    }

    internal static Point ToMatrixPoint(
        Microsoft.UI.Xaml.FrameworkElement native,
        Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(native).Position;
        return new Point(p.X, p.Y);
    }

    /// <summary>以物理左键为准；WinUI 在捕获/钩子干扰下会冒虚假 Released。</summary>
    internal static bool IsPhysicalLeftButtonDown()
        => (FlyScreen.Native.NativeMethods.GetAsyncKeyState(0x01) & 0x8000) != 0;

    internal void FinishWindowsMatrixDrag(
        Microsoft.UI.Xaml.FrameworkElement native,
        Microsoft.UI.Xaml.Input.Pointer pointer,
        Point pos,
        bool cancelled)
    {
        if (_matrixPointerEnding || _matrixTouchSlot == null)
            return;

        _matrixPointerEnding = true;
        try
        {
            MatrixTouchEnded(pos, cancelled);
            try { native.ReleasePointerCapture(pointer); } catch { /* ignore */ }
        }
        finally
        {
            _matrixPointerEnding = false;
        }
    }

    internal void OnWindowsMatrixPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (!e.GetCurrentPoint(native).Properties.IsLeftButtonPressed)
            return;

        native.CapturePointer(e.Pointer);
        var pos = ToMatrixPoint(native, e);
        _matrixLastPos = pos;
        MatrixTouchBegan(pos);
        e.Handled = true;
    }

    internal void OnWindowsMatrixPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_matrixTouchSlot == null)
            return;

        var pos = ToMatrixPoint(native, e);
        _matrixLastPos = pos;

        // Released 被吞时，在移动中发现物理键已抬起再提交
        if (!IsPhysicalLeftButtonDown())
        {
            FinishWindowsMatrixDrag(native, e.Pointer, pos, cancelled: false);
            e.Handled = true;
            return;
        }

        MatrixTouchMoved(pos);
        e.Handled = true;
    }

    internal void OnWindowsMatrixPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        // 拖拽途中的虚假 Released：物理左键仍按下则绝不提交互换
        if (IsPhysicalLeftButtonDown())
        {
            e.Handled = true;
            return;
        }

        var pos = ToMatrixPoint(native, e);
        _matrixLastPos = pos;
        FinishWindowsMatrixDrag(native, e.Pointer, pos, cancelled: false);
        e.Handled = true;
    }

    internal void OnWindowsMatrixPointerCanceled(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        // 取消时若键仍按下，多半是捕获被抢，夺回后继续拖
        if (IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            e.Handled = true;
            return;
        }

        FinishWindowsMatrixDrag(native, e.Pointer, ToMatrixPoint(native, e), cancelled: true);
        e.Handled = true;
    }

    internal void OnWindowsMatrixPointerCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_matrixPointerEnding || _matrixTouchSlot == null)
            return;
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        if (IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            return;
        }

        // 键已松开但只收到 CaptureLost：按最后位置提交
        FinishWindowsMatrixDrag(native, e.Pointer, _matrixLastPos, cancelled: false);
    }
#endif

#if ANDROID
    internal void WireAndroidMatrixTouch()
    {
        if (MachineMatrix.Handler?.PlatformView is not Android.Views.View native)
            return;
        native.Touch -= OnAndroidMatrixTouch;
        native.Touch += OnAndroidMatrixTouch;
    }

    internal void OnAndroidMatrixTouch(object? sender, Android.Views.View.TouchEventArgs e)
    {
        var ev = e.Event;
        if (ev == null || sender is not Android.Views.View native)
            return;

        // MotionEvent 为像素；MAUI Bounds 为 dp
        var density = DeviceDisplay.MainDisplayInfo.Density;
        if (density <= 0) density = 1;
        var pos = new Point(ev.GetX() / density, ev.GetY() / density);

        switch (ev.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                native.Parent?.RequestDisallowInterceptTouchEvent(true);
                MatrixTouchBegan(pos);
                e.Handled = true;
                break;
            case Android.Views.MotionEventActions.Move:
                MatrixTouchMoved(pos);
                e.Handled = true;
                break;
            case Android.Views.MotionEventActions.Up:
                native.Parent?.RequestDisallowInterceptTouchEvent(false);
                MatrixTouchEnded(pos, cancelled: false);
                e.Handled = true;
                break;
            case Android.Views.MotionEventActions.Cancel:
                native.Parent?.RequestDisallowInterceptTouchEvent(false);
                MatrixTouchEnded(pos, cancelled: true);
                e.Handled = true;
                break;
        }
    }
#endif

    internal void MatrixTouchBegan(Point pos)
    {
        var border = HitTestBorderAt(pos);
        _matrixTouchBorder = border;
        _matrixTouchSlot = border?.BindingContext as MachineSlot;
        _matrixTouchOrigin = pos;
        _matrixDragging = false;
        _matrixMoved = false;
    }

    internal void MatrixTouchMoved(Point pos)
    {
        if (_matrixTouchSlot == null)
            return;

        // 定时 RebuildMatrix 会换掉 Border；按槽位重新挂上，避免拖影突然消失
        if (_matrixTouchBorder?.Parent == null)
        {
            _matrixTouchBorder = MachineMatrix.Children.OfType<Border>()
                .FirstOrDefault(b => ReferenceEquals(b.BindingContext, _matrixTouchSlot));
            if (_matrixTouchBorder == null)
                return;
        }

        var dx = pos.X - _matrixTouchOrigin.X;
        var dy = pos.Y - _matrixTouchOrigin.Y;
        if (!_matrixDragging && (Math.Abs(dx) >= PanDragThreshold || Math.Abs(dy) >= PanDragThreshold))
        {
            _matrixDragging = true;
            _matrixMoved = true;
            SelectSlotOnly(_matrixTouchSlot);
            RefreshMatrixCardChrome(preserveDragVisual: true);
            _matrixTouchBorder.Opacity = 0.88;
            _matrixTouchBorder.ZIndex = 100;
            Host!.SetStatusText($"拖动 {_matrixTouchSlot.DisplayName}，放到目标格松开");
            try
            {
                if (Vibration.Default.IsSupported)
                    Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(18));
            }
            catch { /* ignore */ }
        }

        if (_matrixDragging)
        {
            _matrixTouchBorder.TranslationX = dx;
            _matrixTouchBorder.TranslationY = dy;
            UpdateMatrixDropHighlight(pos);
        }
    }

    internal void MatrixTouchEnded(Point pos, bool cancelled)
    {
        var border = _matrixTouchBorder;
        var slot = _matrixTouchSlot;
        var wasDragging = _matrixDragging;

        if (border != null)
        {
            border.TranslationX = 0;
            border.TranslationY = 0;
            border.Opacity = 1;
            border.ZIndex = 0;
        }

        ClearMatrixDropTargets();
        _matrixTouchBorder = null;
        _matrixTouchSlot = null;
        _matrixDragging = false;

        if (slot == null)
        {
            _matrixMoved = false;
            return;
        }

        if (wasDragging && cancelled)
        {
            _matrixMoved = false;
            Host!.SetStatusText("已取消互换");
            SelectSlotOnly(slot);
            return;
        }

        if (wasDragging)
        {
            var target = HitTestSlotAt(pos);
            _matrixMoved = false;
            if (target == null || ReferenceEquals(target, slot))
            {
                Host!.SetStatusText("未放到其它格子，已取消互换");
                SelectSlotOnly(slot);
                return;
            }

            SwapSlotData(slot, target);
            SyncSlotLocalFlags();
            Host!.PageNetwork.RefreshSlotBoundRemotes();
            SelectSlotOnly(target);
            RebuildMatrix();
            Host!.SetStatusText("已互换位置（请点「应用」同步）");
            return;
        }

        // 未拖拽：视为点击 / 双击
        if (!_matrixMoved && !cancelled)
            OnSlotTapped(slot);
        _matrixMoved = false;
    }
    internal void AbortMatrixDragVisual()
    {
        if (_matrixTouchBorder != null)
        {
            _matrixTouchBorder.TranslationX = 0;
            _matrixTouchBorder.TranslationY = 0;
            _matrixTouchBorder.Opacity = 1;
            _matrixTouchBorder.ZIndex = 0;
        }

        ClearMatrixDropTargets();
        _matrixTouchBorder = null;
        _matrixTouchSlot = null;
        _matrixDragging = false;
        _matrixMoved = false;
    }

    internal void ClearMatrixDropTargets()
    {
        foreach (var s in Slots)
            s.IsDropTarget = false;
        RefreshMatrixCardChrome();
    }

    internal void UpdateMatrixDropHighlight(Point pos)
    {
        if (!_matrixDragging || _matrixTouchSlot == null)
            return;

        var target = HitTestSlotAt(pos);
        if (target != null && ReferenceEquals(target, _matrixTouchSlot))
            target = null;

        var changed = false;
        foreach (var s in Slots)
        {
            var on = target != null && ReferenceEquals(s, target);
            if (s.IsDropTarget == on) continue;
            s.IsDropTarget = on;
            changed = true;
        }

        if (changed)
            RefreshMatrixCardChrome(preserveDragVisual: true);
    }

    internal void RefreshMatrixCardChrome(bool preserveDragVisual = false)
    {
        foreach (var child in MachineMatrix.Children.OfType<Border>())
        {
            if (child.BindingContext is not MachineSlot slot)
                continue;
            ApplySlotCardChrome(child, slot);
        }

        if (preserveDragVisual && _matrixDragging && _matrixTouchBorder != null)
        {
            _matrixTouchBorder.Opacity = 0.88;
            _matrixTouchBorder.ZIndex = 100;
        }
    }

    internal static void ApplySlotCardChrome(Border border, MachineSlot slot)
    {
        var resources = Application.Current!.Resources;
        if (slot.IsDropTarget)
        {
            border.StrokeThickness = 3;
            border.Stroke = (Color)resources["Blue"];
            border.BackgroundColor = (Color)resources["BlueSoft"];
            border.Opacity = 1;
            return;
        }

        if (slot.IsSelected)
        {
            border.StrokeThickness = 2;
            border.Stroke = (Color)resources["Blue"];
            border.BackgroundColor = (Color)resources["BlueHover"];
            border.Opacity = 1;
            return;
        }

        border.StrokeThickness = 1;
        border.Stroke = (Color)resources["Line"];
        border.BackgroundColor = slot.Enabled
            ? (Color)resources["CardBg"]
            : (Color)resources["MatrixBg"];
        border.Opacity = slot.Enabled ? 1 : 0.9;
    }

    /// <summary>鼠标悬停：仅提亮底色，不改变语义色（选中/拖拽落点优先）。</summary>
    internal static void ApplySlotHoverChrome(Border border, MachineSlot slot)
    {
        if (!slot.Enabled || slot.IsSelected || slot.IsDropTarget)
            return;

        var resources = Application.Current!.Resources;
        border.BackgroundColor = resources.ContainsKey("ControlFillHover")
            ? (Color)resources["ControlFillHover"]
            : Color.FromArgb("#334155");
    }

    internal void RestoreMatrixDragVisual(MachineSlot slot, bool dragging, Point pos)
    {
        _matrixTouchSlot = slot;
        _matrixTouchBorder = MachineMatrix.Children.OfType<Border>()
            .FirstOrDefault(b => ReferenceEquals(b.BindingContext, slot));
        _matrixDragging = dragging && _matrixTouchBorder != null;
        if (_matrixTouchBorder == null || !_matrixDragging)
            return;

        var dx = pos.X - _matrixTouchOrigin.X;
        var dy = pos.Y - _matrixTouchOrigin.Y;
        _matrixTouchBorder.Opacity = 0.88;
        _matrixTouchBorder.ZIndex = 100;
        _matrixTouchBorder.TranslationX = dx;
        _matrixTouchBorder.TranslationY = dy;
        Host!.SetStatusText($"拖动 {slot.DisplayName}，放到目标格松开");
    }
    internal Border? HitTestBorderAt(Point pos)
    {
        foreach (var child in MachineMatrix.Children.OfType<Border>())
        {
            // 布局 Bounds（不含 Translation），用于起点与落点命中
            var b = child.Bounds;
            if (pos.X >= b.Left && pos.X <= b.Right && pos.Y >= b.Top && pos.Y <= b.Bottom)
                return child;
        }

        return null;
    }

    internal MachineSlot? HitTestSlotAt(Point pos)
    {
        if (HitTestBorderAt(pos)?.BindingContext is MachineSlot hit)
            return hit;

        // Bounds 偶发未就绪时，按矩阵几何兜底（与 1×4 / 2×2 一致）
        var w = MachineMatrix.Width;
        var h = MachineMatrix.Height;
        if (w <= 0 || h <= 0 || Slots.Count == 0)
            return null;

        var cols = TwoRow ? 2 : 4;
        var rows = TwoRow ? 2 : 1;
        var col = (int)Math.Clamp(Math.Floor(pos.X * cols / w), 0, cols - 1);
        var row = (int)Math.Clamp(Math.Floor(pos.Y * rows / h), 0, rows - 1);
        var idx = row * cols + col;
        return idx >= 0 && idx < Slots.Count ? Slots[idx] : null;
    }

    internal static void SwapSlotData(MachineSlot a, MachineSlot b)
    {
        (a.Name, b.Name) = (b.Name, a.Name);
        (a.DeviceId, b.DeviceId) = (b.DeviceId, a.DeviceId);
        (a.Enabled, b.Enabled) = (b.Enabled, a.Enabled);
        (a.IsLocal, b.IsLocal) = (b.IsLocal, a.IsLocal);
        (a.ResolvedIp, b.ResolvedIp) = (b.ResolvedIp, a.ResolvedIp);
        (a.OutboundOk, b.OutboundOk) = (b.OutboundOk, a.OutboundOk);
        (a.InboundOk, b.InboundOk) = (b.InboundOk, a.InboundOk);
        a.RefreshStatus();
        b.RefreshStatus();
    }

    internal void SyncSlotLocalFlags()
    {
        var local = LocalPeerIdentity.MachineName;
        var env = Environment.MachineName;
        var envOk = !LocalPeerIdentity.IsBogusMachineName(env);
        foreach (var s in Slots)
        {
            s.IsLocal = string.Equals(s.Name, local, StringComparison.OrdinalIgnoreCase)
                        || (envOk && string.Equals(s.Name, env, StringComparison.OrdinalIgnoreCase));
            s.Enabled = !s.IsEmpty;
            s.RefreshStatus();
        }
    }

    internal void SelectSlotOnly(MachineSlot slot)
    {
        foreach (var s in Slots)
            s.IsSelected = ReferenceEquals(s, slot);
        Selected = slot;
    }

    /// <summary>简易 PC 图标，尺寸对齐 Win PcIconTemplate 40×34。</summary>
    internal static View CreatePcIcon()
    {
        var screen = new Border
        {
            WidthRequest = 36,
            HeightRequest = 24,
            BackgroundColor = Color.FromArgb("#1F2937"),
            Stroke = Color.FromArgb("#111827"),
            StrokeThickness = 2,
            StrokeShape = new RoundRectangle { CornerRadius = 3 },
            HorizontalOptions = LayoutOptions.Center,
            Content = new Border
            {
                Margin = 3,
                BackgroundColor = Color.FromArgb("#60A5FA"),
                Opacity = 0.4,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 2 }
            }
        };
        var stand = new BoxView
        {
            WidthRequest = 12,
            HeightRequest = 3,
            Color = Color.FromArgb("#6B7280"),
            HorizontalOptions = LayoutOptions.Center,
            CornerRadius = 1
        };
        return new VerticalStackLayout
        {
            WidthRequest = 40,
            HeightRequest = 34,
            Spacing = 0,
            HorizontalOptions = LayoutOptions.Center,
            Children = { screen, stand }
        };
    }

    internal void OnSlotTapped(MachineSlot slot)
    {
        // 双击移除（对齐 Win）
        if (Selected == slot && slot.CanRemove
            && Environment.TickCount64 - _lastTapTicks < 400)
        {
            Host!.PageTransfer.RemoveSlot(slot);
            _lastTapTicks = 0;
            return;
        }

        _lastTapTicks = Environment.TickCount64;
        SelectSlotOnly(slot);
        RebuildMatrix();
        Host!.SetStatusText(slot.IsEmpty
            ? "已选空位，可添加电脑"
            : $"已选 {slot.DisplayName}（按住拖到其他格子互换）");
    }

    internal static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }

        return null;
    }

    internal long _lastTapTicks;

    internal void RefreshSlotStatuses()
    {
        if (!Host?.IsAlive == true || Handler is null) return;
        MachineSlot.SyncLocalLayoutIndices(Slots);
        foreach (var st in AppHost!.Connections.GetConfiguredPeerStatuses())
        {
            // 同名两台按身份键各刷各的，名字只在没有 Id 的旧配置下兜底
            var key = string.IsNullOrWhiteSpace(st.PeerId) ? st.Name : st.PeerId;
            var slot = Slots.FirstOrDefault(s => string.Equals(s.DeviceId, key, StringComparison.OrdinalIgnoreCase))
                       ?? Slots.FirstOrDefault(s => string.Equals(s.Name, st.Name, StringComparison.OrdinalIgnoreCase));
            if (slot == null) continue;
            slot.OutboundOk = st.Outbound;
            slot.InboundOk = st.Inbound;
            if (!string.IsNullOrEmpty(st.DiscoveredIp))
                slot.ResolvedIp = st.DiscoveredIp;
            slot.RefreshStatus();
        }

        MachineSlot.SyncAddressHints(Slots);

        // 拖拽中重建会清掉 Translation，表现为「按住一会儿拖影没了」
        if (_matrixTouchSlot != null)
            return;

        // 仅在卡片可见内容变化时重建。兜底周期由 30 秒放宽到 5 分钟：
        // 整表重建要拆/建一批 MAUI 视图，手机端单次要 1 秒级主线程时间，
        // 每分钟两次纯属白烧；可见字段都已在快照里逐项比对，兜底只防漏项。
        var snapshot = BuildMatrixSnapshot();
        if (snapshot == _matrixSnapshot
            && System.Environment.TickCount64 - _matrixRebuiltAt < 300_000)
            return;

        RebuildMatrix();
    }

    /// <summary>卡片上写死显示的字段快照，用于判断是否需要重建矩阵。</summary>
    private string BuildMatrixSnapshot()
    {
        var sb = new StringBuilder(64);
        sb.Append(TwoRow ? '2' : '1');
        foreach (var s in Slots)
        {
            sb.Append('|').Append(s.Name ?? "")
              .Append(':').Append(s.DisplayName ?? "")
              .Append(':').Append(s.PositionLabel ?? "")
              .Append(s.OutboundOk ? ":1" : ":0")
              .Append(s.InboundOk ? ":1" : ":0")
              .Append(':').Append(s.ResolvedIp ?? "")
              .Append(s.ShowAsRemotePrimary ? ":R1" : ":R0")
              .Append(':').Append(s.ActiveRemoteName ?? "")
              .Append(':').Append(s.CardStatus ?? "")
              .Append(':').Append(s.CardEdgeHint ?? "")
              .Append(':').Append(s.AddressHint ?? "");
        }
        return sb.ToString();
    }
}

