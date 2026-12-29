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

public partial class ProgramsPageView : Grid
{
    public ProgramsPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    private async void ProgHelp_Clicked(object? sender, EventArgs e)
        => await PageHintHelp.ShowAsync(Host, ProgTitleText?.Text, ProgHintText?.Text);
    private void ProgSelectAll_Changed(object? sender, CheckedChangedEventArgs e) => Host?.LogHost.ProgSelectAll_Changed(sender, e);
    internal void ProgListHost_SizeChanged(object? sender, EventArgs e)
        => ApplyProgListColumns();

    /// <summary>当前绑定的程序集合；为空表示还没绑定。</summary>
    private ObservableCollection<UserProgram>? _programItems;

    /// <summary>
    /// 程序列表绑定：集合变化即按行重建。
    /// 同传输列表——WinUI 下 CollectionView 一行都不渲染（连空态也不显示），改手工建行。
    /// </summary>
    internal void BindProgramItems(ObservableCollection<UserProgram> items)
    {
        if (ReferenceEquals(_programItems, items))
        {
            RebuildProgramRows();
            return;
        }

        if (_programItems != null)
            _programItems.CollectionChanged -= OnProgramItemsChanged;

        _programItems = items;
        _programItems.CollectionChanged += OnProgramItemsChanged;
        RebuildProgramRows();
    }

    private void OnProgramItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        => RunOnUi(() => ApplyProgramItemsChange(e));

    /// <summary>
    /// 集合变化按索引增量增删改，避免每次状态刷新都整表拆建行。
    /// 整表重建每行都新建 MAUI 视图（主线程数百毫秒 + 新的 Android View/JNI 引用），
    /// 程序运行期间状态刷新很频繁，重建风暴是长期运行后卡顿的来源之一。
    /// </summary>
    private void ApplyProgramItemsChange(System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (ProgListRows == null) return;
        if (_programItems == null || e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
        {
            RebuildProgramRows();
            return;
        }

        var rows = ProgListRows.Children.OfType<ProgListRowView>().ToList();
        var delta = e.Action switch
        {
            System.Collections.Specialized.NotifyCollectionChangedAction.Add => e.NewItems?.Count ?? 0,
            System.Collections.Specialized.NotifyCollectionChangedAction.Remove => -(e.OldItems?.Count ?? 0),
            System.Collections.Specialized.NotifyCollectionChangedAction.Replace => 0,
            _ => int.MinValue,
        };
        if (delta == int.MinValue || rows.Count + delta != _programItems.Count)
        {
            RebuildProgramRows();
            return;
        }

        const int baseIndex = 1; // 0 号是空态文案，始终保留
        switch (e.Action)
        {
            case System.Collections.Specialized.NotifyCollectionChangedAction.Add:
            {
                var items = e.NewItems;
                if (items == null) break;
                for (var i = 0; i < items.Count; i++)
                {
                    var row = new ProgListRowView { BindingContext = items[i] };
                    var at = Math.Min(baseIndex + e.NewStartingIndex + i, ProgListRows.Children.Count);
                    ProgListRows.Children.Insert(Math.Max(at, baseIndex), row);
                }
                break;
            }
            case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
            {
                var items = e.OldItems;
                if (items == null) break;
                for (var i = 0; i < items.Count; i++)
                {
                    var at = baseIndex + e.OldStartingIndex;
                    if (at >= baseIndex && at < ProgListRows.Children.Count)
                        ProgListRows.Children.RemoveAt(at);
                }
                break;
            }
            case System.Collections.Specialized.NotifyCollectionChangedAction.Replace:
            {
                var items = e.NewItems;
                if (items == null) break;
                for (var i = 0; i < items.Count; i++)
                {
                    var at = baseIndex + e.NewStartingIndex + i;
                    if (at >= 0 && at < ProgListRows.Children.Count
                        && ProgListRows.Children[at] is ProgListRowView row)
                        row.BindingContext = items[i];
                }
                break;
            }
            default:
                RebuildProgramRows();
                return;
        }

        ProgEmptyText.IsVisible = _programItems.Count == 0;
        foreach (var row in ProgListRows.Children.OfType<ProgListRowView>())
            row.ApplySharedWidths();
    }

    /// <summary>按集合重建全部行（首个子元素是空态文案，始终保留）。</summary>
    private void RebuildProgramRows()
    {
        if (ProgListRows == null) return;

        while (ProgListRows.Children.Count > 1)
            ProgListRows.Children.RemoveAt(ProgListRows.Children.Count - 1);

        var items = _programItems;
        var count = items?.Count ?? 0;
        ProgEmptyText.IsVisible = count == 0;

        if (items != null)
        {
            foreach (var item in items)
                ProgListRows.Children.Add(new ProgListRowView { BindingContext = item });
        }

        foreach (var row in ProgListRows.Children.OfType<ProgListRowView>())
            row.ApplySharedWidths();

        AppLog.Info($"程序列表：已重建 {count} 行");
    }

    /// <summary>关闭窗体后平台主线程可能不可用；吞掉关闭期异常。</summary>
    private void RunOnUi(Action action)
    {
        try
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                try { action(); }
                catch (ObjectDisposedException) { /* ignore */ }
                catch (InvalidOperationException) { /* ignore */ }
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"程序列表刷新失败：{ex.Message}");
        }
    }

    /// <summary>列宽之和严格等于容器宽；语言不隐藏，不够宽时只藏大小。</summary>
    internal void ApplyProgListColumns()
    {
        if (Host!.PagePrograms.ProgListHost == null || Host!.PagePrograms.ProgListHeader == null) return;

        var hostW = Host!.PagePrograms.ProgListHost.Width;
        if (hostW < 40)
        {
            var pageW = Width > 0 ? Width : 360;
            hostW = Math.Max(260, pageW - (Host!._compactLayout ? 48 : 168 + 48));
        }

        hostW = Math.Max(40, hostW - LayoutPageView.ListScrollGutter);

        // 必显：勾选 + 语言 + 状态 + 操作 + 间距
        var must = LayoutPageView.ProgWCheck + LayoutPageView.ProgWLangMin + LayoutPageView.ProgWStatus + LayoutPageView.ProgWActions + LayoutPageView.ProgColSpacing * 5;
        var rest = hostW - must; // 留给名称（+可选大小）及语言加宽

        double langW = LayoutPageView.ProgWLangMin;
        double sizeW;
        double nameW;
        if (rest < LayoutPageView.ProgWNameMin)
        {
            // 极窄：压缩名称，仍保留语言
            sizeW = 0;
            nameW = Math.Max(40, rest);
        }
        else if (rest < LayoutPageView.ProgWNameMin + LayoutPageView.ProgWSizePref + (LayoutPageView.ProgWLangPref - LayoutPageView.ProgWLangMin))
        {
            // 中等：隐藏大小；余量给名称，语言尽量加到 pref
            sizeW = 0;
            var extra = rest - LayoutPageView.ProgWNameMin;
            var langBoost = Math.Min(LayoutPageView.ProgWLangPref - LayoutPageView.ProgWLangMin, Math.Max(0, extra));
            langW = LayoutPageView.ProgWLangMin + langBoost;
            nameW = rest - langBoost;
        }
        else
        {
            langW = LayoutPageView.ProgWLangPref;
            sizeW = LayoutPageView.ProgWSizePref;
            nameW = rest - sizeW - (LayoutPageView.ProgWLangPref - LayoutPageView.ProgWLangMin);
        }

        var used = LayoutPageView.ProgWCheck + nameW + langW + sizeW + LayoutPageView.ProgWStatus + LayoutPageView.ProgWActions + LayoutPageView.ProgColSpacing * 5;
        if (used < hostW)
            nameW += hostW - used;
        else if (used > hostW + 0.5)
            nameW = Math.Max(40, nameW - (used - hostW));

        var widths = new[] { LayoutPageView.ProgWCheck, nameW, langW, sizeW, LayoutPageView.ProgWStatus, LayoutPageView.ProgWActions };
        ProgListRowView.SharedColWidths = widths;

        Host!.PagePrograms.ProgListHeader.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(new GridLength(widths[0])),
            new(new GridLength(widths[1])),
            new(new GridLength(widths[2])),
            new(new GridLength(widths[3])),
            new(new GridLength(widths[4])),
            new(new GridLength(widths[5])),
        };
        Host!.PagePrograms.ProgColLang.IsVisible = true;
        Host!.PagePrograms.ProgColSize.IsVisible = sizeW > 1;
        Host!.PagePrograms.ProgColStatus.IsVisible = true;
        Host!.PagePrograms.ProgColActions.IsVisible = true;

        foreach (var row in Host!.PagePrograms.ProgListRows.Children.OfType<ProgListRowView>())
            row.ApplySharedWidths();
    }

    internal async Task ProgRowStartAsync(UserProgram prog)
        => await ProgRowToggleAsync(prog);

    /// <summary>行内启停切换：未运行→启动，运行中→停止；图标随状态更新。</summary>
    internal async Task ProgRowToggleAsync(UserProgram prog)
    {
        var runner = ProgramService.Instance.Runner;
        var stop = runner.IsRunning(prog.Id)
                   || prog.RuntimeStatus is ProgramStatus.Running or ProgramStatus.Stopping;
        try
        {
            if (stop) await runner.StopAsync(prog);
            else await runner.StartAsync(prog);
        }
        catch (Exception ex)
        {
            await Host!.ShowAlertAsync(stop ? Loc.T("Prog.ActStop") : Loc.T("Prog.ActStart"), ex.Message, "OK");
        }
        Host!.PageLog.RefreshProgramsPage();
    }

    /// <summary>在 ⋮ 按钮旁弹出锚定菜单（非全屏 Modal）。</summary>
    internal void ProgRowMoreAsync(UserProgram prog, View anchor)
    {
        Host!._progMoreTarget = prog;
        MauiAppIcons.SetIconButton(Host!.ProgMoreEditBtn, IconCodes.Edit, Loc.T("Prog.ActEdit"));
        MauiAppIcons.SetIconButton(Host!.ProgMoreLogBtn, IconCodes.Menu, Loc.T("Prog.ActLog"));
        MauiAppIcons.SetIconButton(Host!.ProgMoreShareBtn, IconCodes.Upload, Loc.T("Prog.ActShare"));
        MauiAppIcons.SetIconButton(Host!.ProgMoreSettingsBtn, IconCodes.Settings, Loc.T("Prog.ActSettings"));
        MauiAppIcons.SetIconButton(Host!.ProgMoreDeleteBtn, IconCodes.Close, Loc.T("Prog.ActDelete"));
        Host!.ProgMoreDeleteBtn.IsVisible = prog is not { IsBuiltin: true };

        // 先 Invisible 定位，避免 (0,0)→锚点 闪现
        Host!.ProgMoreFlyout.Opacity = 0;
        Host!.ProgMoreFlyout.TranslationX = 0;
        Host!.ProgMoreFlyout.TranslationY = 0;
        Host!.ProgMoreOverlay.IsVisible = true;
        _ = ShowProgMoreFlyoutAsync(anchor);
    }

    /// <summary>
    /// 分帧定位：遮罩/菜单的 Handler 与布局要先就位，
    /// 否则锚点坐标只能退化成累加估算（CollectionView 里会偏）。
    /// </summary>
    private async Task ShowProgMoreFlyoutAsync(View anchor)
    {
        try
        {
            for (var i = 0; i < 3; i++)
            {
                await Task.Delay(i == 0 ? 1 : 16).ConfigureAwait(true);
                if (!Host!.ProgMoreOverlay.IsVisible) return;
                PositionProgMoreFlyout(anchor);
                if (i >= 1 && Host!.ProgMoreFlyout.Width > 1 && Host!.ProgMoreFlyout.Height > 1)
                    break;
            }
        }
        catch
        {
            /* 定位失败时保持默认偏移 */
        }
        if (Host!.ProgMoreOverlay.IsVisible)
            Host!.ProgMoreFlyout.Opacity = 1;
    }

    internal void PositionProgMoreFlyout(View anchor)
    {
        try
        {
            var menuW = Host!.ProgMoreFlyout.Width > 1 ? Host!.ProgMoreFlyout.Width : 112;
            var menuH = Host!.ProgMoreFlyout.Height > 1 ? Host!.ProgMoreFlyout.Height : 160;
            // 坐标是「相对 ProgMoreOverlay」的，边界也必须用遮罩自身尺寸（= 整个窗口可视区），
            // 否则会拿本页 ContentView 的宽度去夹取，把菜单往左挤。
            var pageW = Host!.ProgMoreOverlay.Width > 1 ? Host!.ProgMoreOverlay.Width : Width;
            var pageH = Host!.ProgMoreOverlay.Height > 1 ? Host!.ProgMoreOverlay.Height : Height;
            if (pageW <= 1) pageW = 800;
            if (pageH <= 1) pageH = 600;

            var pagePos = GetAnchorInOverlay(anchor);
            // 菜单右对齐 ⋮ 按钮右缘，出现在按钮正下方
            var x = pagePos.X + Math.Max(anchor.Width, 1) - menuW;
            var y = pagePos.Y + Math.Max(anchor.Height, 1) + 4;
            if (x < 8) x = 8;
            if (x + menuW > pageW - 8) x = Math.Max(8, pageW - menuW - 8);
            if (y + menuH > pageH - 8)
                y = Math.Max(8, pagePos.Y - menuH - 4);

            Host!.ProgMoreFlyout.TranslationX = x;
            Host!.ProgMoreFlyout.TranslationY = y;
        }
        catch
        {
            Host!.ProgMoreFlyout.TranslationX = 24;
            Host!.ProgMoreFlyout.TranslationY = 120;
        }
    }

    /// <summary>
    /// 锚点相对 ProgMoreOverlay（= 整个页面可视区）的 MAUI 坐标（DIP）。
    /// Windows 走 WinUI 视觉树变换到窗口根、再减去遮罩原点；Android 用屏幕像素换算；
    /// 两者都不成立时才退化为逐级累加。
    /// </summary>
    internal Point GetAnchorInOverlay(View anchor)
    {
#if ANDROID
        try
        {
            if (anchor.Handler?.PlatformView is global::Android.Views.View av)
            {
                var aLoc = new int[2];
                av.GetLocationOnScreen(aLoc);
                var ov = Host!.ProgMoreOverlay.Handler?.PlatformView as global::Android.Views.View
                         ?? Host!.Handler?.PlatformView as global::Android.Views.View;
                if (ov != null)
                {
                    var oLoc = new int[2];
                    ov.GetLocationOnScreen(oLoc);
                    var density = DeviceDisplay.MainDisplayInfo.Density;
                    if (density <= 0) density = 1;
                    return new Point((aLoc[0] - oLoc[0]) / density, (aLoc[1] - oLoc[1]) / density);
                }
            }
        }
        catch { /* fall through */ }
#endif
#if WINDOWS
        try
        {
            if (anchor.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement fe)
            {
                var a = fe.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
                double ox = 0, oy = 0;
                // 遮罩铺满整个页面可视区；遮罩自身尚无平台元素时，用页面根元素的根坐标代替。
                var basis = Host!.ProgMoreOverlay.Handler?.PlatformView as Microsoft.UI.Xaml.FrameworkElement
                            ?? Host!.Handler?.PlatformView as Microsoft.UI.Xaml.FrameworkElement;
                if (basis != null)
                {
                    var o = basis.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
                    ox = o.X;
                    oy = o.Y;
                }
                return new Point(a.X - ox, a.Y - oy);
            }
        }
        catch { /* fall through */ }
#endif
        double x = 0, y = 0;
        VisualElement? cur = anchor;
        while (cur != null && !ReferenceEquals(cur, Host!.ProgMoreOverlay) && cur is not Page)
        {
            x += cur.X;
            y += cur.Y;
            if (cur.Parent is ScrollView sv)
            {
                x -= sv.ScrollX;
                y -= sv.ScrollY;
            }
            cur = cur.Parent as VisualElement;
        }
        return new Point(x, y);
    }

    internal void HideProgMoreFlyout()
    {
        Host!.ProgMoreOverlay.IsVisible = false;
        Host!._progMoreTarget = null;
        Host!.ProgMoreFlyout.Opacity = 0;
        Host!.ProgMoreFlyout.TranslationX = 0;
        Host!.ProgMoreFlyout.TranslationY = 0;
    }

    internal void ProgMoreOverlay_Tapped(object? sender, TappedEventArgs e)
        => HideProgMoreFlyout();

    internal async void ProgMoreEdit_Clicked(object? sender, EventArgs e)
    {
        var prog = Host!._progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await Host!.PageLog.ProgRowEditAsync(prog);
    }

    internal void ProgMoreLog_Clicked(object? sender, EventArgs e)
    {
        var prog = Host!._progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) Host!.PageLog.ProgRowLog(prog);
    }

    internal async void ProgMoreShare_Clicked(object? sender, EventArgs e)
    {
        var prog = Host!._progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await Host!.PageLog.ProgRowShareAsync(prog);
    }

    internal async void ProgMoreSettings_Clicked(object? sender, EventArgs e)
    {
        var prog = Host!._progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await ProgRowSettingsAsync(prog);
    }

    internal async void ProgMoreDelete_Clicked(object? sender, EventArgs e)
    {
        var prog = Host!._progMoreTarget;
        HideProgMoreFlyout();
        if (prog != null) await Host!.PageLog.ProgRowDeleteAsync(prog);
    }

    internal async Task ProgRowSettingsAsync(UserProgram prog)
    {
        try
        {
            var page = new ProgramSettingsPage(prog);
            // 与「添加程序」一致：Modal 遮罩弹层，避免 PushAsync 弹出 Shell 根页关掉主窗
            await Host!.PageLog.PushModalAsync(page, withNavBar: false);
            await page.WhenClosed;
            Host!.Nav.ShowPage(8);
            Host!.PageLog.RefreshProgramsPage();
        }
        catch (Exception ex)
        {
            await Host!.ShowAlertAsync(Loc.T("Prog.ActSettings"), ex.Message, "OK");
        }
    }

    internal void ApplyOptionsPlacement(bool compact)
    {
        if (Host!.PageOptions.OptionsBottomGrid == null || Host!.PageOptions.HotCard == null || Host!.PageOptions.GameCard == null || Host!.PageOptions.SysCard == null || Host!.PageOptions.HotKeysGrid == null)
            return;

        if (compact)
        {
            // 快捷键 / 游戏设置 / 系统设置纵向堆叠，全宽单列
            Host!.PageOptions.OptionsBottomGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star)
            };
            Host!.PageOptions.OptionsBottomGrid.RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Auto),
                new(GridLength.Auto)
            };
            Grid.SetRow(Host!.PageOptions.HotCard, 0);
            Grid.SetColumn(Host!.PageOptions.HotCard, 0);
            Grid.SetColumnSpan(Host!.PageOptions.HotCard, 1);
            Grid.SetRow(Host!.PageOptions.GameCard, 1);
            Grid.SetColumn(Host!.PageOptions.GameCard, 0);
            Grid.SetColumnSpan(Host!.PageOptions.GameCard, 1);
            Grid.SetRow(Host!.PageOptions.SysCard, 2);
            Grid.SetColumn(Host!.PageOptions.SysCard, 0);
            Grid.SetColumnSpan(Host!.PageOptions.SysCard, 1);
            Host!.PageOptions.SysCard.WidthRequest = -1;
            Host!.PageOptions.SysCard.HorizontalOptions = LayoutOptions.Fill;

            // 快捷键输入改为单列：标签 Auto + 输入填满
            Host!.PageOptions.HotKeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star)
            };
            Grid.SetRow(Host!.PageOptions.HotSettingsLabel, 0);
            Grid.SetColumn(Host!.PageOptions.HotSettingsLabel, 0);
            Grid.SetRow(Host!.PageOptions.HotkeySettingsEntry, 0);
            Grid.SetColumn(Host!.PageOptions.HotkeySettingsEntry, 1);

            Grid.SetRow(Host!.PageOptions.HotReconnectLabel, 1);
            Grid.SetColumn(Host!.PageOptions.HotReconnectLabel, 0);
            Grid.SetRow(Host!.PageOptions.HotkeyReconnectEntry, 1);
            Grid.SetColumn(Host!.PageOptions.HotkeyReconnectEntry, 1);

            Grid.SetRow(Host!.PageOptions.HotExitLabel, 2);
            Grid.SetColumn(Host!.PageOptions.HotExitLabel, 0);
            Grid.SetRow(Host!.PageOptions.HotkeyExitEntry, 2);
            Grid.SetColumn(Host!.PageOptions.HotkeyExitEntry, 1);

            Grid.SetRow(Host!.PageOptions.HotLockLabel, 3);
            Grid.SetColumn(Host!.PageOptions.HotLockLabel, 0);
            Grid.SetRow(Host!.PageOptions.HotkeyLockEntry, 3);
            Grid.SetColumn(Host!.PageOptions.HotkeyLockEntry, 1);

            if (Host!.PageOptions.OptionsFeatGrid != null && Host!.PageOptions.FeatCard != null && Host!.PageOptions.BehCard != null && Host!.PageOptions.EdgeCrossCard != null)
            {
                Host!.PageOptions.OptionsFeatGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new(GridLength.Star)
                };
                Host!.PageOptions.OptionsFeatGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new(GridLength.Auto),
                    new(GridLength.Auto),
                    new(GridLength.Auto)
                };
                Host!.PageOptions.OptionsFeatGrid.RowSpacing = 10;
                Host!.PageOptions.OptionsFeatGrid.ColumnSpacing = 0;
                Grid.SetRow(Host!.PageOptions.FeatCard, 0);
                Grid.SetColumn(Host!.PageOptions.FeatCard, 0);
                Grid.SetColumnSpan(Host!.PageOptions.FeatCard, 1);
                Grid.SetRow(Host!.PageOptions.BehCard, 1);
                Grid.SetColumn(Host!.PageOptions.BehCard, 0);
                Grid.SetColumnSpan(Host!.PageOptions.BehCard, 1);
                Grid.SetRow(Host!.PageOptions.EdgeCrossCard, 2);
                Grid.SetColumn(Host!.PageOptions.EdgeCrossCard, 0);
                Grid.SetColumnSpan(Host!.PageOptions.EdgeCrossCard, 1);
            }
        }
        else
        {
            Host!.PageOptions.OptionsBottomGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star)
            };
            Host!.PageOptions.OptionsBottomGrid.RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Auto),
                new(GridLength.Auto)
            };
            Grid.SetRow(Host!.PageOptions.HotCard, 0);
            Grid.SetColumn(Host!.PageOptions.HotCard, 0);
            Grid.SetColumnSpan(Host!.PageOptions.HotCard, 1);
            Grid.SetRow(Host!.PageOptions.GameCard, 1);
            Grid.SetColumn(Host!.PageOptions.GameCard, 0);
            Grid.SetColumnSpan(Host!.PageOptions.GameCard, 1);
            Grid.SetRow(Host!.PageOptions.SysCard, 2);
            Grid.SetColumn(Host!.PageOptions.SysCard, 0);
            Grid.SetColumnSpan(Host!.PageOptions.SysCard, 1);
            Host!.PageOptions.SysCard.WidthRequest = -1;
            Host!.PageOptions.SysCard.HorizontalOptions = LayoutOptions.Fill;

            Host!.PageOptions.HotKeysGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Star),
                new(new GridLength(12)),
                new(GridLength.Auto),
                new(GridLength.Star)
            };
            Grid.SetRow(Host!.PageOptions.HotSettingsLabel, 0);
            Grid.SetColumn(Host!.PageOptions.HotSettingsLabel, 0);
            Grid.SetRow(Host!.PageOptions.HotkeySettingsEntry, 0);
            Grid.SetColumn(Host!.PageOptions.HotkeySettingsEntry, 1);
            Grid.SetRow(Host!.PageOptions.HotReconnectLabel, 0);
            Grid.SetColumn(Host!.PageOptions.HotReconnectLabel, 3);
            Grid.SetRow(Host!.PageOptions.HotkeyReconnectEntry, 0);
            Grid.SetColumn(Host!.PageOptions.HotkeyReconnectEntry, 4);
            Grid.SetRow(Host!.PageOptions.HotExitLabel, 1);
            Grid.SetColumn(Host!.PageOptions.HotExitLabel, 0);
            Grid.SetRow(Host!.PageOptions.HotkeyExitEntry, 1);
            Grid.SetColumn(Host!.PageOptions.HotkeyExitEntry, 1);
            Grid.SetRow(Host!.PageOptions.HotLockLabel, 1);
            Grid.SetColumn(Host!.PageOptions.HotLockLabel, 3);
            Grid.SetRow(Host!.PageOptions.HotkeyLockEntry, 1);
            Grid.SetColumn(Host!.PageOptions.HotkeyLockEntry, 4);

            if (Host!.PageOptions.OptionsFeatGrid != null && Host!.PageOptions.FeatCard != null && Host!.PageOptions.BehCard != null && Host!.PageOptions.EdgeCrossCard != null)
            {
                Host!.PageOptions.OptionsFeatGrid.ColumnDefinitions = new ColumnDefinitionCollection
                {
                    new(GridLength.Star),
                    new(GridLength.Star),
                    new(GridLength.Star)
                };
                Host!.PageOptions.OptionsFeatGrid.RowDefinitions = new RowDefinitionCollection
                {
                    new(GridLength.Auto)
                };
                Host!.PageOptions.OptionsFeatGrid.RowSpacing = 10;
                Host!.PageOptions.OptionsFeatGrid.ColumnSpacing = 10;
                Grid.SetRow(Host!.PageOptions.FeatCard, 0);
                Grid.SetColumn(Host!.PageOptions.FeatCard, 0);
                Grid.SetColumnSpan(Host!.PageOptions.FeatCard, 1);
                Grid.SetRow(Host!.PageOptions.BehCard, 0);
                Grid.SetColumn(Host!.PageOptions.BehCard, 1);
                Grid.SetColumnSpan(Host!.PageOptions.BehCard, 1);
                Grid.SetRow(Host!.PageOptions.EdgeCrossCard, 0);
                Grid.SetColumn(Host!.PageOptions.EdgeCrossCard, 2);
                Grid.SetColumnSpan(Host!.PageOptions.EdgeCrossCard, 1);
            }
        }
    }

    /// <summary>
    /// 工具栏固定在卡片上方；窄屏只显示图标，宽屏显示图标+文字。
    /// </summary>
    internal void ApplyLayoutActionsPlacement(bool compact)
    {
        if (Host!.PageBasic.LayoutActions == null || Host!.PageBasic.MatrixBorder == null) return;

        Grid.SetRow(Host!.PageBasic.LayoutActions, 2);
        Grid.SetRow(Host!.PageBasic.MatrixBorder, 3);
        var shortH = Host!._ui.Kind == MauiUiProfileKind.PhoneLandscape;
        Host!.PageBasic.LayoutActions.Margin = new Thickness(0, 0, 0, shortH ? 4 : 10);
        Host!.PageBasic.LayoutActions.HorizontalOptions = LayoutOptions.Fill;
        Host!.PageBasic.LayoutActions.ClearValue(WidthRequestProperty);

        // 工具条由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多），不再逐个改按钮宽高
    }

    internal void ApplyLayoutToolbarLabels(bool iconOnly)
    {
        if (Host!.PageBasic.AddMachineBtn == null) return;
        // 文案走 ToolBarItem.Header，宽度与图标折叠交给 ToolBar.DisplayMode
        Host!.PageBasic.AddMachineBtn.Header = Loc.T("Layout.Add");
        Host!.PageBasic.RemoveMachineBtn.Header = Loc.T("Layout.Remove");
        Host!.PageBasic.ReconnectBtn.Header = Loc.T("Layout.Reconnect");
        ToolTipProperties.SetText(Host!.PageBasic.AddMachineBtn, Loc.T("Layout.AddTool"));
        ToolTipProperties.SetText(Host!.PageBasic.RemoveMachineBtn, Loc.T("Layout.RemoveTool"));
        ToolTipProperties.SetText(Host!.PageBasic.ReconnectBtn, Loc.T("Layout.ReconnectTool"));
        if (Host!.PageBasic.TouchpadBtn != null)
            ToolTipProperties.SetText(Host!.PageBasic.TouchpadBtn, "触控板");
    }

    internal bool _logToolsIconOnly;

    /// <summary>程序/日志工具条：由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    internal void BuildToolBars()
    {
        BuildProgToolBar();
        BuildLogToolBar();
    }

    internal void BuildProgToolBar()
    {
        if (Host!.PagePrograms.ProgToolBar is null) return;

        Host!.PagePrograms.ProgToolBar.Items.Clear();
        Host!.PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Add, Loc.T("Prog.Add"), (_, _) => Host!.PageLog.ProgAdd_Clicked(null, EventArgs.Empty)));
        Host!.PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Delete, Loc.T("Prog.Delete"), (_, _) => Host!.PageLog.ProgDelete_Clicked(null, EventArgs.Empty)));
        Host!.PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Play, Loc.T("Prog.Start"), (_, _) => Host!.PageLog.ProgStart_Clicked(null, EventArgs.Empty)));
        Host!.PagePrograms.ProgToolBar.Items.Add(CreateToolItem(Symbol.Stop, Loc.T("Prog.Stop"), (_, _) => Host!.PageLog.ProgStop_Clicked(null, EventArgs.Empty)));
    }

    internal void BuildLogToolBar()
    {
        if (Host!.PageLog.LogToolBar is null) return;

        Host!.PageLog.LogToolBar.Items.Clear();
        Host!.PageLog.LogPrevItem = CreateToolItem(Symbol.ChevronLeft, Loc.T("Log.Prev"), (_, _) => Host!.PageLog.LogPrev_Clicked(null, EventArgs.Empty));
        Host!.PageLog.LogNextItem = CreateToolItem(Symbol.ChevronRight, Loc.T("Log.Next"), (_, _) => Host!.PageLog.LogNext_Clicked(null, EventArgs.Empty));
        Host!.PageLog.LogLatestItem = CreateToolItem(Symbol.Refresh, Loc.T("Log.Latest"), (_, _) => Host!.PageLog.LogLatest_Clicked(null, EventArgs.Empty));
        Host!.PageLog.LogToolBar.Items.Add(Host!.PageLog.LogPrevItem);
        Host!.PageLog.LogToolBar.Items.Add(Host!.PageLog.LogNextItem);
        Host!.PageLog.LogToolBar.Items.Add(Host!.PageLog.LogLatestItem);
        Host!.PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Calendar, Loc.T("Log.Date"), (_, _) => Host!.PageLog.LogDate_Clicked(null, EventArgs.Empty)));
        Host!.PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Download, Loc.T("Log.Download"), (_, _) => Host!.PageLog.LogDownload_Clicked(null, EventArgs.Empty)));
        Host!.PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Copy, Loc.T("Log.Copy"), (_, _) => Host!.PageLog.LogCopy_Clicked(null, EventArgs.Empty)));
        Host!.PageLog.LogToolBar.Items.Add(CreateToolItem(Symbol.Delete, Loc.T("Log.Clear"), (_, _) => Host!.PageLog.LogClear_Clicked(null, EventArgs.Empty)));
    }

    internal static FlyScreen.Ui.Maui.Controls.ToolBarItem CreateToolItem(
        Symbol symbol, string header, EventHandler? clicked)
    {
        var item = new FlyScreen.Ui.Maui.Controls.ToolBarItem { Header = header, Icon = symbol };
        if (clicked is not null)
            item.Clicked += clicked;
        return item;
    }
}

