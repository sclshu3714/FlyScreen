using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using System.Collections.ObjectModel;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.AppMaui.ViewModels;
using FlyScreen.AppMaui.Presentation.Network;
using Microsoft.Maui.Dispatching;
using System.Collections.Generic;
using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.Views.Controls;
using FlyScreen.AppMaui.Views.Pages;
using FlyScreen.Ui.Maui;
using Microsoft.Maui.Controls;

namespace FlyScreen.AppMaui.Host;

/// <summary>页导航：页切换、导航栏、响应式布局。宿主 MainPage 只保留接线。</summary>
internal sealed class PageNavigator
{
    private readonly MainPage _owner;

    internal PageNavigator(MainPage owner) => _owner = owner;

    internal void MenuBtn_Clicked(object? sender, EventArgs e)
    {
        _owner._navOpen = !_owner._navOpen;
        _owner.PageBasic.ApplyResponsiveLayout(_owner.Width);
    }

    internal void NavScrim_Tapped(object? sender, TappedEventArgs e)
    {
        _owner._navOpen = false;
        _owner.PageBasic.ApplyResponsiveLayout(_owner.Width);
    }

    internal void ApplyNavButtonTexts()
    {
        BuildNavItems();
        _owner.PageTools.ToolsTitleText.Text = Loc.T("Tool.Title");
        _owner.PageTools.ToolsHintText.Text = Loc.T("Tool.Hint");
        if (_owner.PageTools.ToolsImportBtn != null)
            _owner.PageTools.ToolsImportBtn.Text = Loc.T("Tool.Import");
        _owner.PageLog.LogTitleText.Text = Loc.T("Log.Title");
        _owner.PageTools.RefreshToolsPage();
        _owner.PageLog.EnsureLogLevelFilterItems();
        _owner.PagePrograms.BuildToolBars();
        _owner.PageLog.RefreshLogHint();
        _owner.PagePrograms.ProgTitleText.Text = Loc.T("Prog.Title");
        _owner.PagePrograms.ProgHintText.Text = Loc.T(
            InProcessProgramExecutor.IsMobileHost ? "Prog.HintMobile" : "Prog.Hint");
        _owner.PagePrograms.ProgColName.Text = Loc.T("Prog.ColName");
        _owner.PagePrograms.ProgColLang.Text = Loc.T("Prog.ColLang");
        _owner.PagePrograms.ProgColSize.Text = Loc.T("Prog.ColSize");
        _owner.PagePrograms.ProgColStatus.Text = Loc.T("Prog.ColStatus");
        _owner.PagePrograms.ProgColActions.Text = Loc.T("Prog.ColActions");
    }

    internal void LoadUi()
    {
        var s = _owner._host.Settings;
        s.EnsureLocalMachineSlot();
        _owner.PageSecurity.KeyEntry.Password = s.SecurityKey ?? "";
        _owner.PageSecurity.KeyEntry.IsRevealed = false;
        _owner.PageSecurity.KeyEntry.StyleClass = new List<string> { "Mono" };
        _owner.PageBasic.TwoRow = s.TwoRow;
        ApplyLayoutModeButtons();

        _owner.PageOptions.WrapMouseCheck.IsChecked = s.WrapMouse;
        _owner.PageOptions.ShareClipboardCheck.IsChecked = s.ShareClipboard;
        _owner.PageOptions.TransferFileCheck.IsChecked = s.TransferFile;
        _owner.PageOptions.HideMouseCheck.IsChecked = s.HideMouseAtEdge;
        _owner.PageOptions.DrawCursorCheck.IsChecked = s.DrawMouseCursor;
        _owner.PageOptions.EasyMouseCheck.IsChecked = s.EasyMouse;
#if WINDOWS
        // 唤醒检查与修复、重置服务只在电脑端显示；手机不能作为被叫醒的一方
        if (_owner.PageHelp.HelpResetServiceBtn != null)
            _owner.PageHelp.HelpResetServiceBtn.IsVisible = true;
        if (_owner.PageHelp.HelpWolCheckFixBtn != null)
            _owner.PageHelp.HelpWolCheckFixBtn.IsVisible = true;
#else
        // 手机端没有低级钩子，判定不在这台机器上跑：只显示电脑同步来的策略，名单按钮隐藏
        if (_owner.PageOptions.GameModeListRow != null)
            _owner.PageOptions.GameModeListRow.IsVisible = false;
#endif
        _owner.PageTransfer.SyncNotifyInjectCheck();
        _owner.PageOptions.LoadEdgeCrossModeUi(s.EdgeCrossMode);
        _owner.PageOptions.RefreshGameModePicker(s.GameMode);
        _owner.PageOptions.SameSubnetCheck.IsChecked = s.SameSubnetOnly;
        _owner.PageOptions.ShowStatusCheck.IsChecked = s.ShowStatusMessages;
        _owner.PageOptions.AutoStartCheck.IsChecked = _owner._host.Platform.SupportsAutoStart
            ? _owner._host.Platform.GetAutoStartEnabled()
            : s.AutoStart;
        _owner.PageOptions.BlockSaverCheck.IsChecked = s.BlockScreenSaver;
        _owner.PageOptions.ReleaseAllIdleCheck.IsChecked = s.ReleaseWhenAllIdle;
        _owner.PageOptions.RefreshIdleActivePicker(s.IdleActiveSeconds);
        _owner.PageOptions.RelativeMouseCheck.IsChecked = s.MoveMouseRelatively;
        _owner.PageOptions.BlockCornersCheck.IsChecked = s.BlockMouseAtCorners;
        _owner.PageSettings.HotkeySettingsEntry.Text = s.HotkeySettings;
        _owner.PageSettings.HotkeyReconnectEntry.Text = s.HotkeyReconnect;
        _owner.PageSettings.HotkeyExitEntry.Text = s.HotkeyExit;
        _owner.PageSettings.HotkeyLockEntry.Text = s.HotkeyLock;
        _owner.PageSettings.HotF.IsChecked = s.SwitchHotkeyMode == 0;
        _owner.PageSettings.HotNum.IsChecked = s.SwitchHotkeyMode == 1;
        _owner.PageSettings.HotOff.IsChecked = s.SwitchHotkeyMode == 2;
        _owner.PageSettings.BindThemePicker(s.UiTheme);

        _owner.PageSettings.LanguagePicker.ItemsSource = Loc.Languages.ToList();
        _owner.PageSettings.LanguagePicker.SelectedItem = Loc.Languages.FirstOrDefault(l =>
            string.Equals(l.Code, s.UiLanguage, StringComparison.OrdinalIgnoreCase)) ?? Loc.Languages[0];

        if (ConnectionEndpointStore.EnsureFromBindings(s) > 0)
            s.Save();
        _owner._connConfigVm.Load();

        _owner.PageBasic.SyncSlotsFromSettings();

        // 取差异基线：此后控件对设置对象的直接改动都能在「应用」时被检出
        _owner._settingsBaseline = SettingsSnapshot.Capture(s);
    }

    internal void ApplyLocalizedUi()
    {
        if (Application.Current?.Resources is { } rd)
        {
            rd["Str.Add"] = Loc.T("Btn.Add");
            rd["Str.Delete"] = Loc.T("Btn.Delete");
            rd["Str.DeleteTip"] = Loc.T("Tip.DeleteTransfer");
        }


        _owner.Title = Loc.T("App.Name");
        _owner.PhoneTitleLabel.Text = Loc.T("App.Name");
        _owner.ShellNav.SearchPlaceholder = Loc.T("Search.Placeholder");

        ApplyNavButtonTexts();
        _owner.PageHelp.HelpDocBtn.Text = Loc.T("Help.ShowDoc");
        _owner.PageHelp.RefreshHelpToolbarLabels();
        _owner.PageAbout.RefreshAboutPage();
        _owner.RefreshHelpBreadcrumb();
        _owner.RefreshSettingsBreadcrumb();
        if (_owner.PageHelp.IsVisible)
            _owner.PageHelp.ShowHelpSubPage(_owner._helpSubPage);
        _owner.ApplyBtn.Text = Loc.T("Btn.Apply");
        _owner.ExitBtn.Text = Loc.T("Btn.Exit");
        _owner.TrayBtn.Text = _owner._host.Platform.SupportsTray ? Loc.T("Btn.HideTray") : "后台运行";

        _owner.PageSecurity.SecurityTitleText.Text = Loc.T("Sec.Title");
        _owner.PageSecurity.KeyEntry.ShowPasswordTip = Loc.T("Sec.ShowPassword");
        _owner.PageSecurity.KeyEntry.HidePasswordTip = Loc.T("Sec.HidePassword");
        _owner.PageSecurity.NewKeyBtn.Text = Loc.T("Sec.NewKey");
        if (_owner.PageSecurity.SyncKeyBtn != null) _owner.PageSecurity.SyncKeyBtn.Text = Loc.T("Sec.SyncKey");
        if (_owner.PageSecurity.CopyKeyBtn != null) _owner.PageSecurity.CopyKeyBtn.Text = Loc.T("Sec.CopyKey");
        _owner.PageSecurity.ApplyKeyActionsPlacement(_owner._compactLayout);
        _owner.PageSecurity.SecurityHintText.Text = Loc.T("Sec.Hint");
        if (_owner.PageSecurity.SecuritySyncHintText != null) _owner.PageSecurity.SecuritySyncHintText.Text = Loc.T("Sec.SyncHint");
        _owner.PageBasic.LayoutTitleText.Text = Loc.T("Layout.Title");
        _owner.PageBasic.LayoutHintText.Text = Loc.T("Layout.Hint");
        _owner.PagePrograms.ApplyLayoutActionsPlacement(_owner._compactLayout);

        _owner.PageOptions.FeatTitleText.Text = Loc.T("Feat.Title");
        _owner.PageOptions.BehTitleText.Text = Loc.T("Beh.Title");
        _owner.PageOptions.WrapMouseLabel.Text = Loc.T("Opt.WrapMouse");
        _owner.PageOptions.ShareClipboardLabel.Text = Loc.T("Opt.ShareClipboard");
        _owner.PageOptions.TransferFileLabel.Text = Loc.T("Opt.TransferFile");
        _owner.PageOptions.HideMouseLabel.Text = Loc.T("Opt.HideMouse");
        _owner.PageOptions.DrawCursorLabel.Text = Loc.T("Opt.DrawCursor");
        _owner.PageOptions.SameSubnetLabel.Text = Loc.T("Opt.SameSubnet");
        _owner.PageOptions.ShowStatusLabel.Text = Loc.T("Opt.ShowStatus");
        _owner.PageOptions.AutoStartLabel.Text = Loc.T("Opt.AutoStart");
        _owner.PageOptions.BlockSaverLabel.Text = Loc.T("Opt.BlockSaver");
        _owner.PageOptions.ReleaseAllIdleLabel.Text = Loc.T("Opt.ReleaseAllIdle");
        _owner.PageOptions.IdleActiveLabel.Text = Loc.T("Opt.IdleActive");
        _owner.PageOptions.IdleActiveUnitLabel.Text = Loc.T("Opt.IdleActive.Unit");
        ToolTipProperties.SetText(_owner.PageOptions.ReleaseAllIdleLabel, Loc.T("Tip.ReleaseAllIdle"));
        ToolTipProperties.SetText(_owner.PageOptions.IdleActiveLabel, Loc.T("Tip.IdleActive"));
        _owner.PageOptions.RefreshIdleActivePicker(_owner._host.Settings.IdleActiveSeconds);
        _owner.PageOptions.RelativeMouseLabel.Text = Loc.T("Opt.MoveRel");
        _owner.PageOptions.BlockCornersLabel.Text = Loc.T("Opt.BlockCorner");
        _owner.PageOptions.EasyMouseLabel.Text = Loc.T("Opt.EasyMouse");
        if (_owner.PageHelp.HelpResetServiceBtn != null)
        {
            _owner.PageHelp.HelpResetServiceBtn.Text = Loc.T("Help.ResetService");
            ToolTipProperties.SetText(_owner.PageHelp.HelpResetServiceBtn, Loc.T("Help.ResetService.Tip"));
        }
        _owner.PageOptions.NotifyInjectLabel.Text = Loc.T("Opt.NotifyInject");
        _owner.PageOptions.NotifyInjectTipLabel.Text = Loc.T("Opt.NotifyInjectTip");
        _owner.PageOptions.A11yInjectLabel.Text = Loc.T("Opt.A11yInject");
        _owner.PageOptions.A11yInjectTipLabel.Text = Loc.T("Opt.A11yInjectTip");
        _owner.PageOptions.EdgeCrossTitleText.Text = Loc.T("Opt.EdgeCrossMode");
        MauiRadioTheme.SetContent(_owner.PageOptions.EdgeCrossBarrierRadio, Loc.T("Opt.EdgeCross.BarrierFree"));
        MauiRadioTheme.SetContent(_owner.PageOptions.EdgeCrossDoubleRadio, Loc.T("Opt.EdgeCross.DoubleTap"));
        MauiRadioTheme.SetContent(_owner.PageOptions.EdgeCrossSpeedRadio, Loc.T("Opt.EdgeCross.SpeedBurst"));
        MauiRadioTheme.SetContent(_owner.PageOptions.EdgeCrossHotkeyRadio, Loc.T("Opt.EdgeCross.HotkeyOnly"));
        _owner.PageOptions.RefreshEdgeCrossTip();
        _owner.PageOptions.GameModeLabel.Text = Loc.T("Opt.GameMode");
        _owner.PageOptions.GameModeAllowBtn.Text = Loc.T("Opt.GameMode.Allow");
        _owner.PageOptions.GameModeDenyBtn.Text = Loc.T("Opt.GameMode.Deny");
        _owner.PageOptions.RefreshGameModePicker(_owner._host.Settings.GameMode);
        _owner.PageTransfer.WireNotifyInjectUi();
        _owner.PageTransfer.SyncNotifyInjectCheck();
        _owner.PageTransfer.WireA11yInjectUi();
        _owner.PageTransfer.SyncA11yInjectCheck();

        _owner.PageSettings.BasicTitleText.Text = Loc.T("Basic.Title");
        _owner.PageSettings.EnableIpv6Label.Text = Loc.T("Basic.EnableIpv6");
        _owner.PageSettings.EnableIpv6TipText.Text = Loc.T("Basic.EnableIpv6Tip");

        _owner.PageSettings.HotTitleText.Text = Loc.T("Hot.Title");
        _owner.PageSettings.HotSwitchText.Text = Loc.T("Hot.Switch");
        MauiRadioTheme.SetContent(_owner.PageSettings.HotF, Loc.T("Hot.F14"));
        MauiRadioTheme.SetContent(_owner.PageSettings.HotNum, Loc.T("Hot.Num"));
        MauiRadioTheme.SetContent(_owner.PageSettings.HotOff, Loc.T("Hot.Off"));
        _owner.PageSettings.HotSettingsLabel.Text = Loc.T("Hot.Settings");
        _owner.PageSettings.HotReconnectLabel.Text = Loc.T("Hot.Reconnect");
        _owner.PageSettings.HotExitLabel.Text = Loc.T("Hot.Exit");
        _owner.PageSettings.HotLockLabel.Text = Loc.T("Hot.Lock");

        _owner.PageSettings.SysTitleText.Text = Loc.T("Sys.Title");
        _owner.PageSettings.SysStyleLabel.Text = Loc.T("Sys.Style");
        _owner.PageSettings.SysLangLabel.Text = Loc.T("Sys.Language");
        if (_owner.PageSettings.SysWallpaperLabel != null) _owner.PageSettings.SysWallpaperLabel.Text = Loc.T("Sys.Wallpaper");
        if (_owner.PageSettings.WallpaperPickBtn != null) _owner.PageSettings.WallpaperPickBtn.Text = Loc.T("Sys.WallpaperPick");
        if (_owner.PageSettings.WallpaperClearBtn != null) _owner.PageSettings.WallpaperClearBtn.Text = Loc.T("Sys.WallpaperClear");
        _owner.PageSettings.RefreshThemePickerLabels();
        _owner.PageSettings.RefreshWallpaperUi();

        if (_owner.PageNetwork.NicHintText != null) _owner.PageNetwork.NicHintText.Text = Loc.T("Net.NicHint");
        // 连接配置页内文案由页视图模型负责（View 只绑定）
        _owner._connConfigVm.RefreshLocalized();
        _owner.PageNetwork.ApplyDevicePageChrome();
        if (_owner.PageNetwork.RefreshDiscoveryBtn != null)
            _owner.PageNetwork.RefreshDiscoveryBtn.Header = Loc.T("Net.RefreshDiscovery");
        if (_owner.PageNetwork.DevFilterAll != null) _owner.PageNetwork.DevFilterAll.Header = Loc.T("Net.Filter.All");
        if (_owner.PageNetwork.DevFilterLocal != null) _owner.PageNetwork.DevFilterLocal.Header = Loc.T("Net.Filter.Local");
        if (_owner.PageNetwork.DevFilterRemote != null) _owner.PageNetwork.DevFilterRemote.Header = Loc.T("Net.Filter.Remote");
        if (_owner.PageNetwork.DevFilterService != null) _owner.PageNetwork.DevFilterService.Header = Loc.T("Net.Filter.Service");
        if (_owner.PageNetwork.DevColName != null) _owner.PageNetwork.DevColName.Text = Loc.T("Net.Col.DeviceName");
        if (_owner.PageNetwork.DevColKind != null) _owner.PageNetwork.DevColKind.Text = Loc.T("Net.Col.Kind");
        if (_owner.PageNetwork.DevColAddr != null) _owner.PageNetwork.DevColAddr.Text = Loc.T("Net.Col.Address");
        if (_owner.PageNetwork.DevColStatus != null) _owner.PageNetwork.DevColStatus.Text = Loc.T("Net.Col.Status");
        if (_owner.PageNetwork.DevColOp != null) _owner.PageNetwork.DevColOp.Text = Loc.T("Net.Col.Action");
        _owner.PageNetwork.RefreshNetworkBreadcrumb();

        _owner.PageTransfer.XferTitleText.Text = Loc.T("Xfer.Title");
        _owner.PageTransfer.XferHintText.Text = Loc.T("Xfer.Hint");
        _owner.PageBasic.ApplyXferToolbarLabels(_owner._compactLayout || _owner.Width > 0 && _owner.Width < 640);
        _owner.PageTransfer.ColDir.Text = Loc.T("Xfer.Col.Dir");
        _owner.PageTransfer.ColName.Text = Loc.T("Xfer.Col.Name");
        _owner.PageTransfer.ColPeer.Text = Loc.T("Xfer.Col.Peer");
        _owner.PageTransfer.ColSize.Text = Loc.T("Xfer.Col.Size");
        _owner.PageTransfer.ColStatus.Text = Loc.T("Xfer.Col.Status");
        _owner.PageTransfer.ColOption.Text = Loc.T("Xfer.Col.Option");
        _owner.PageTransfer.XferEmptyText.Text = Loc.T("Xfer.Empty");
        _owner.PageBasic.ApplyXferListColumns();

        foreach (var item in _owner._host.Transfers.Items.ToList())
            item.RefreshLocalized();

        foreach (var slot in _owner.PageBasic.Slots)
            slot.RefreshStatus();

        foreach (var ep in _owner.Endpoints)
            ep.RefreshLocalized();
        _owner._connConfigVm.RefreshNics();
        _owner.PageNetwork.RefreshListeningStatusLabel();
        if (_owner.Window != null)
            _owner.Window.Title = Loc.T("App.Name");
    }

    internal string ReadSelectedLanguage()
    {
        if (_owner.PageSettings.LanguagePicker.SelectedItem is LanguageOption opt)
            return opt.Code;
        if (_owner.PageSettings.LanguagePicker.ItemsSource is System.Collections.IList list
            && _owner.PageSettings.LanguagePicker.SelectedIndex >= 0
            && _owner.PageSettings.LanguagePicker.SelectedIndex < list.Count
            && list[_owner.PageSettings.LanguagePicker.SelectedIndex] is LanguageOption byIndex)
            return byIndex.Code;
        return string.IsNullOrWhiteSpace(_owner._host.Settings.UiLanguage)
            ? Loc.DefaultCulture
            : _owner._host.Settings.UiLanguage;
    }
    internal void ApplyLayoutModeButtons() => SetLayoutSegIndex(_owner.PageBasic.TwoRow ? 1 : 0);
    /// <summary>布局模式当前项（0=1×4，1=2×2）；按钮组无 SelectedIndex，由外观态体现。</summary>
    internal void SetLayoutSegIndex(int index)
    {
        if (_owner.PageBasic.LayoutSegOneBtn == null || _owner.PageBasic.LayoutSegTwoBtn == null) return;
        _owner.PageBasic.LayoutSegOneBtn.Appearance = index == 0 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        _owner.PageBasic.LayoutSegTwoBtn.Appearance = index == 1 ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
    }
    internal void LayoutSegOne_Clicked(object? sender, EventArgs e) => SetLayoutMode(twoRow: false);
    internal void LayoutSegTwo_Clicked(object? sender, EventArgs e) => SetLayoutMode(twoRow: true);
    internal void SetLayoutMode(bool twoRow)
    {
        if (_owner.PageBasic.TwoRow == twoRow)
        {
            SetLayoutSegIndex(twoRow ? 1 : 0);
            return;
        }
        _owner.PageBasic.TwoRow = twoRow;
        SetLayoutSegIndex(twoRow ? 1 : 0);
        foreach (var s in _owner.PageBasic.Slots) s.SetLayoutHint(_owner.PageBasic.TwoRow);
        MachineSlot.SyncLocalLayoutIndices(_owner.PageBasic.Slots);
        _owner.PageBasic.RebuildMatrix();
    }
    internal void ShowPage(int index)
    {
        // 日志(7)、关于(5) 已并入帮助页：统一落到帮助页，用页内胶囊导航切子页
        var wantsProgramLog = index == 7;
        if (index == 5)
        {
            _owner._helpSubPage = "about";
            index = 6;
        }
        else if (index == 7)
        {
            _owner._helpSubPage = "log";
            index = 6;
        }
        else if (index == 1)
        {
            // 高级已并入设置页
            _owner._settingsSubPage = "advanced";
            index = 10;
        }
        else if (index == 4)
        {
            // 安全已并入设置页
            _owner._settingsSubPage = "secure";
            index = 10;
        }

        _owner._pageIndex = index;
        _owner.PageBasic.IsVisible = index == 0;
        _owner.PageNetwork.IsVisible = index == 2;
        _owner.PageTransfer.IsVisible = index == 3;
        _owner.PageHelp.IsVisible = index == 6;
        _owner.PagePrograms.IsVisible = index == 8;
        _owner.PageTools.IsVisible = index == 9;
        _owner.PageSettings.IsVisible = index == 10;
        if (index == 3)
        {
            _owner.PageBasic.ApplyXferToolbarLabels(_owner._compactLayout || _owner.Width > 0 && _owner.Width < 640);
            _owner.Dispatcher.Dispatch(_owner.PageBasic.ApplyXferListColumns);
        }
        try
        {
            if (index >= 0 && index < NavOrder.Length)
                _owner.ShellNav.SelectedKey = NavOrder[index];
        }
        catch { /* ignore */ }
        // 首次显示高级页时 Android RadioButton 可能仍是 Material 深色底，显式刷一遍
        if (index == 10)
            _owner.PageSettings.ShowSettingsSubPage(_owner._settingsSubPage);

        if (wantsProgramLog && !_owner._openProgramLog)
        {
            // 从程序页跳「看日志」到某程序：保留记录的 programId；普通进日志页则清空过滤
            _owner.PageLog._logProgramId = null;
            _owner.PageLog._logProgramName = null;
        }
        if (wantsProgramLog)
            _owner._openProgramLog = false;

        if (index == 6)
            _owner.PageHelp.ShowHelpSubPage(_owner._helpSubPage);
        else if (index == 8)
            _owner.PageLog.RefreshProgramsPage();
        else if (index == 9)
        {
            _owner.PageTools.RefreshToolsPage();
            // 抽屉收起/首次显示后主区宽度会变，补一次布局后刷新
            _owner.PageTools.QueueToolsRefreshAfterLayout();
        }
        // 窄屏选中菜单后自动收起抽屉
        if (_owner._compactLayout && _owner._navOpen)
        {
            _owner._navOpen = false;
            _owner.PageBasic.ApplyResponsiveLayout(_owner.Width);
        }
    }
    internal void ShellNav_SearchQueryChanged(object? sender, FlyScreen.Ui.Navigation.GalleryNavSearchEventArgs e)
        => NavigateBySearch(e.Query);
    internal void NavigateBySearch(string? query)
    {
        var q = (query ?? "").Trim();
        if (string.IsNullOrEmpty(q)) return;
        if (q.Contains("传输") || q.Contains("文件") || q.Contains("共享")) ShowPage(3);
        else if (q.Contains("网络") || q.Contains("发现") || q.Contains("网卡") || q.Contains("端口")) ShowPage(2);
        else if (q.Contains("快捷") || q.Contains("热键") || q.Contains("主题") || q.Contains("IPv6") || q.Contains("ipv6") || q.Contains("语言") || q.Contains("背景")) ShowSettingsPage("settings");
        else if (q.Contains("高级") || q.Contains("选项")) ShowSettingsPage("advanced");
        else if (q.Contains("密钥") || q.Contains("安全")) ShowSettingsPage("secure");
        else if (q.Contains("程序") || q.Contains("脚本") || q.Contains("python")) ShowPage(8);
        else if (q.Contains("工具") || q.Contains("共享设备") || q.Contains("摄像头") || q.Contains("麦克风") || q.Contains("扬声器")) ShowPage(9);
        else if (q.Contains("日志") || q.Contains("错误")) ShowHelpPage("log");
        else if (q.Contains("关于") || q.Contains("版本")) ShowHelpPage("about");
        else if (q.Contains("帮助") || q.Contains("更新") || q.Contains("诊断") || q.Contains("修复")) ShowHelpPage("help");
        else if (q.Contains("布局") || q.Contains("基础")) ShowPage(0);
    }
    internal static readonly string[] NavOrder = ["Basic", "Advanced", "Network", "Share", "Security", "About", "Help", "Log", "Programs", "Tools", "Settings"];
    /// <summary>构建左侧 GalleryNav 条目（控件库，支持 Fluent/Expanded/Compact）。</summary>
    internal void BuildNavItems()
    {
        if (_owner.ShellNav is null) return;
        var current = _owner.ShellNav.SelectedKey;
        _owner.ShellNav.Items.Clear();
        _owner.ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Basic", Loc.T("Nav.Basic"), Symbol.Home));
        _owner.ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Network", Loc.T("Nav.Network"), Symbol.Network));
        _owner.ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Share", Loc.T("Nav.Share"), Symbol.Share));
        _owner.ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Programs", Loc.T("Nav.Programs"), Symbol.Programs));
        _owner.ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Tools", Loc.T("Nav.Tools"), Symbol.Tools));
        // 设置 / 高级 / 安全已并入设置页，侧栏只留「设置」，放在帮助上方
        _owner.ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Settings", Loc.T("Nav.Settings"), Symbol.Settings, footer: true));
        // 日志、关于已并入帮助页（帮助 > 日志 > 关于），侧栏不再单列
        _owner.ShellNav.Items.Add(FlyScreen.Ui.Navigation.GalleryNavEntry.Create("Help", Loc.T("Btn.Help").Replace("？ ", "").Replace("? ", ""), Symbol.Help, footer: true));
        if (string.IsNullOrEmpty(current) || Array.IndexOf(NavOrder, current) < 0)
            current = "Basic";
        _owner.ShellNav.SelectedKey = current;
    }
    internal void ShellNav_ItemInvoked(object? sender, FlyScreen.Ui.Navigation.GalleryNavItemEventArgs e)
    {
        if (e.Entry.CyclesLayout) return;
        // 侧栏「帮助」总是先回到帮助文本子页
        if (string.Equals(e.Entry.Key, "Help", StringComparison.Ordinal))
            _owner._helpSubPage = "help";
        // 侧栏「设置」默认进设置子页
        if (string.Equals(e.Entry.Key, "Settings", StringComparison.Ordinal))
            _owner._settingsSubPage = "settings";
        var index = Array.IndexOf(NavOrder, e.Entry.Key);
        if (index >= 0)
            ShowPage(index);
    }

    /// <summary>打开设置页并切到指定子页（settings | advanced | secure）。</summary>
    internal void ShowSettingsPage(string subPage)
    {
        _owner._settingsSubPage = subPage is "secure" or "advanced" ? subPage : "settings";
        ShowPage(10);
    }

    /// <summary>打开帮助页并切到指定子页（help | log | about）。</summary>
    internal void ShowHelpPage(string subPage)
    {
        _owner._helpSubPage = subPage is "log" or "about" ? subPage : "help";
        ShowPage(6);
    }
    internal void Nav_Clicked(object? sender, EventArgs e)
    {
        var key = (sender as Button)?.CommandParameter as string ?? "";
        switch (key)
        {
            case "basic": ShowPage(0); break;
            case "advanced": ShowSettingsPage("advanced"); break;
            case "network": ShowPage(2); break;
            case "share": ShowPage(3); break;
            case "security": ShowSettingsPage("secure"); break;
            case "settings": ShowSettingsPage("settings"); break;
            case "about": ShowHelpPage("about"); break;
            case "help": ShowHelpPage("help"); break;
            case "log": ShowHelpPage("log"); break;
            case "programs": ShowPage(8); break;
            case "tools": ShowPage(9); break;
        }
    }
    // 共享设备：摄像头 + 麦克风 + 扬声器 + 分享
}


