using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.ViewModels;
using FlyScreen.AppMaui.Views.Dialogs;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Programs;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Maui;
using Microsoft.Maui.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FlyScreen.AppMaui.Views.Pages;

public partial class LogPageView : Grid
{
    public LogPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    private async void LogHelp_Clicked(object? sender, EventArgs e)
        => await PageHintHelp.ShowAsync(Host, LogTitleText?.Text, LogHintText?.Text);
    private Task<bool> AskAsync(string title, string message, string accept, string cancel) =>
        Host!.ConfirmAsync(title, message, accept, cancel);

    private Task AskAsync(string title, string message, string ok) => Host!.NotifyAsync(title, message);

    internal void RefreshProgramsPage()
    {
        var svc = ProgramService.Instance;
        foreach (var p in svc.Catalog.Items)
        {
            svc.Catalog.RefreshSize(p);
            svc.Runner.SyncStatus(p);
        }
        Host!.PagePrograms.BindProgramItems(svc.Catalog.Items);
        Dispatcher.Dispatch(() => Host!.PagePrograms.ApplyProgListColumns());
    }

    internal IEnumerable<UserProgram> SelectedPrograms()
        => ProgramService.Instance.Catalog.Items.Where(p => p.IsSelected);

    internal void ProgSelectAll_Changed(object? sender, CheckedChangedEventArgs e)
    {
        foreach (var p in ProgramService.Instance.Catalog.Items)
            p.IsSelected = e.Value;
    }

    internal Task PushModalAsync(Page page, bool withNavBar = false)
    {
        MauiThemeService.ApplyToDialog(page);
        if (!withNavBar)
        {
            // 遮罩弹层：页底透明，半透明由 MauiDialogShell 内 BoxView 绘制
            page.BackgroundColor = Colors.Transparent;
            return Navigation.PushModalAsync(page, animated: true);
        }

        // 有顶栏：标题只出现在 NavigationPage（少数全页流程）
        var winBg = page.BackgroundColor;
        if (Application.Current?.Resources.TryGetValue("WinBg", out var bg) == true && bg is Color c)
            winBg = c;
        var shell = new NavigationPage(page)
        {
            BarBackgroundColor = winBg,
            BarTextColor = Application.Current?.Resources.TryGetValue("Text", out var t) == true && t is Color tc
                ? tc
                : Colors.Black,
            BackgroundColor = winBg
        };
        return Navigation.PushModalAsync(shell, animated: true);
    }

    internal async Task<UiConfirmChoice> ShowConfirmAsync(ConfirmPage page)
    {
        // ConfirmPage 已 PrepareOverlayPage；页底保持透明
        page.BackgroundColor = Colors.Transparent;
        await Navigation.PushModalAsync(page, animated: true);
        return await page.Result;
    }

    internal async void ProgAdd_Clicked(object? sender, EventArgs e)
    {
        var page = new ProgramAddPage();
        // 遮罩居中卡（对齐 Win 独立对话框），不用 NavigationPage
        await PushModalAsync(page, withNavBar: false);
        var ok = await page.Result;
        Host!.Nav.ShowPage(8);
        if (!ok) return;
        try
        {
            var prog = ProgramService.Instance.Catalog.Create(
                page.ProgramName, page.SelectedLanguage, page.NamespaceValue, page.FileNameValue, page.SelectedUiKind);
            RefreshProgramsPage();
            var folder = ProgramService.Instance.Catalog.GetFolder(prog);
            await AskAsync(
                Loc.T("Prog.Add"),
                Loc.T("Prog.CreatedExternalDev", prog.Name, folder),
                "OK");
        }
        catch (Exception ex)
        {
            await AskAsync(Loc.T("Prog.Add"), ex.Message, "OK");
        }
    }

    internal async void ProgDelete_Clicked(object? sender, EventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            await AskAsync(Loc.T("Prog.Delete"), Loc.T("Prog.SelectFirst"), "OK");
            return;
        }
        if (!await AskAsync(Loc.T("Prog.Delete"), Loc.T("Prog.ConfirmDelete"), "OK", "Cancel"))
            return;
        await ProgramService.Instance.Runner.DeleteManyAsync(list);
        RefreshProgramsPage();
    }

    internal async void ProgStart_Clicked(object? sender, EventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            await AskAsync(Loc.T("Prog.Start"), Loc.T("Prog.SelectFirst"), "OK");
            return;
        }
        await ProgramService.Instance.Runner.StartManyAsync(list);
        RefreshProgramsPage();
    }

    internal async void ProgStop_Clicked(object? sender, EventArgs e)
    {
        var list = SelectedPrograms().ToList();
        if (list.Count == 0)
        {
            await AskAsync(Loc.T("Prog.Stop"), Loc.T("Prog.SelectFirst"), "OK");
            return;
        }
        await ProgramService.Instance.Runner.StopManyAsync(list);
        RefreshProgramsPage();
    }

    internal async void ProgRowStart_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await Host!.PagePrograms.ProgRowToggleAsync(prog);
    }

    internal void ProgRowMore_Clicked(object? sender, EventArgs e)
    {
        if (sender is not Button btn || btn.CommandParameter is not UserProgram prog) return;
        Host!.PagePrograms.ProgRowMoreAsync(prog, btn);
    }

    internal async void ProgRowEdit_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await ProgRowEditAsync(prog);
    }

    internal async Task ProgRowEditAsync(UserProgram prog)
    {
        var page = new ProgramEditorPage(prog);
        // 全页 Modal（保持 WinBg，勿走 PushModalAsync 的透明遮罩逻辑）
        await Navigation.PushModalAsync(page, animated: true);
#if WINDOWS
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
        await page.WhenClosed;
        Host!.Nav.ShowPage(8);
        RefreshProgramsPage();
    }

    internal async void ProgRowDelete_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await ProgRowDeleteAsync(prog);
    }

    internal async Task ProgRowDeleteAsync(UserProgram prog)
    {
        if (prog.IsBuiltin
            || string.Equals(prog.Id, BuiltinPrograms.GenericSwipeId, StringComparison.OrdinalIgnoreCase))
        {
            await AskAsync(Loc.T("Prog.ActDelete"), Loc.T("Prog.BuiltinNoDelete"), "OK");
            return;
        }
        if (!await AskAsync(Loc.T("Prog.ActDelete"), Loc.T("Prog.ConfirmDelete"), "OK", "Cancel"))
            return;
        try { await ProgramService.Instance.Runner.DeleteAsync(prog); }
        catch (Exception ex) { await AskAsync(Loc.T("Prog.ActDelete"), ex.Message, "OK"); }
        RefreshProgramsPage();
    }

    internal void ProgRowLog_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        ProgRowLog(prog);
    }

    internal void ProgRowLog(UserProgram prog)
    {
        _logProgramId = prog.Id;
        _logProgramName = prog.Name;
        _logPageFromLatest = 0;
        Host!.OpenProgramLog = true;
        Host!.Nav.ShowPage(7);
    }

    internal async void ProgRowShare_Clicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is not UserProgram prog) return;
        await ProgRowShareAsync(prog);
    }

    internal async Task ProgRowShareAsync(UserProgram prog)
    {
        var share = ProgramShareService.Current;
        if (share == null)
        {
            await AskAsync(Loc.T("Prog.ActShare"), Loc.T("Prog.ShareNone"), "OK");
            return;
        }

        try
        {
            var result = await share.ShareAsync(prog);
            var text = result.Reachable == 0
                ? Loc.T("Prog.ShareNone")
                : string.Format(Loc.T("Prog.ShareSent"), result.Sent);
            await AskAsync(Loc.T("Prog.ActShare"), text, "OK");
        }
        catch (Exception ex)
        {
            await AskAsync(Loc.T("Prog.ActShare"), ex.Message, "OK");
        }
    }

    internal void RefreshLogHint()
    {
        var baseHint = string.IsNullOrEmpty(_logProgramName)
            ? Loc.T("Log.Hint")
            : string.Format(Loc.T("Prog.LogFilter"), _logProgramName);
        LogHintText.Text = baseHint + " " + Loc.T("Log.SelectTip");
    }

    internal AppLogLevelFilter CurrentLogLevelFilter()
    {
        return LogLevelFilter.SelectedIndex switch
        {
            1 => AppLogLevelFilter.Debug,
            2 => AppLogLevelFilter.Info,
            3 => AppLogLevelFilter.Warn,
            4 => AppLogLevelFilter.Error,
            _ => AppLogLevelFilter.All
        };
    }

    internal void EnsureLogLevelFilterItems()
    {
        var selected = CurrentLogLevelFilter();
        _logFilterReady = false;
        LogLevelFilter.Items.Clear();
        LogLevelFilter.Items.Add(Loc.T("Log.LevelAll"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelDebug"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelInfo"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelWarn"));
        LogLevelFilter.Items.Add(Loc.T("Log.LevelError"));
        LogLevelFilter.SelectedIndex = selected switch
        {
            AppLogLevelFilter.Debug => 1,
            AppLogLevelFilter.Info => 2,
            AppLogLevelFilter.Warn => 3,
            AppLogLevelFilter.Error => 4,
            _ => 0
        };
        _logFilterReady = true;
        if (LogList.ItemsSource != _logItems)
            LogList.ItemsSource = _logItems;
    }

    internal void ApplyLogPageChrome(AppLogPage page)
    {
        _logPageFromLatest = page.PageFromLatest;
        _logTotalPages = page.TotalPages;
        _logKnownTotal = page.TotalCount;
        LogPageText.Text = FormatLogPageText(page.TotalCount, page.PageFromLatest, page.TotalPages);
        LogPrevItem?.IsEnabled = page.HasOlder;
        LogNextItem?.IsEnabled = page.HasNewer;
        LogLatestItem?.IsEnabled = page.HasNewer || _logFrom != null || _logTo != null;
    }

    internal string FormatLogPageText(int totalCount, int pageFromLatest, int totalPages)
    {
        if (totalCount == 0)
            return Loc.T("Log.Empty");
        if (_logFrom != null || _logTo != null)
        {
            var from = _logFrom ?? DateTime.MinValue;
            var to = _logTo ?? DateTime.MaxValue;
            return pageFromLatest == 0
                ? string.Format(Loc.T("Log.PageDateLatest"), from, to, totalCount)
                : string.Format(Loc.T("Log.PageDate"), from, to, pageFromLatest + 1, totalPages, totalCount);
        }
        return pageFromLatest == 0
            ? string.Format(Loc.T("Log.PageLatest"), totalCount)
            : string.Format(Loc.T("Log.Page"), pageFromLatest + 1, totalPages, totalCount);
    }

    internal bool IsLogLiveMode()
        => _logPageFromLatest == 0 && _logFrom == null && _logTo == null;

    internal void ReplaceLogItems(IReadOnlyList<AppLogEntry> items)
    {
        _logItems.Clear();
        foreach (var e in items)
            _logItems.Add(new LogListItem(e));
    }

    /// <summary>日志工具条由控件库 ToolBar 自适应（Auto：图文 → 仅图标 → 更多）。</summary>
    internal void ScrollLogToEnd()
    {
        if (_logItems.Count == 0) return;
        try
        {
            LogList.ScrollTo(_logItems[^1], position: ScrollToPosition.End, animate: false);
        }
        catch
        {
            // CollectionView 尚未布局完成时忽略
        }
    }

    internal bool LogItemsSameTail(IReadOnlyList<AppLogEntry> items)
    {
        if (_logItems.Count != items.Count) return false;
        if (items.Count == 0) return true;
        return ReferenceEquals(_logItems[0].Entry, items[0])
               && ReferenceEquals(_logItems[^1].Entry, items[^1]);
    }

    internal bool LogItemsSameContent(IReadOnlyList<AppLogEntry> items)
    {
        if (_logItems.Count != items.Count) return false;
        var current = new AppLogEntry[_logItems.Count];
        for (var i = 0; i < _logItems.Count; i++)
            current[i] = _logItems[i].Entry;
        return AppLog.SamePage(current, items);
    }

    internal void RefreshLogPageLive()
    {
        if (!IsLogLiveMode()) return;
        var level = CurrentLogLevelFilter();
        var stick = _logStickToBottom;
        var delta = AppLog.DeltaSince(
            _logWatermark, level, _logProgramId, _logProgramName, AppLog.DefaultPageSize,
            _logFrom, _logTo);
        var uiChanged = false;

        if (delta.Reset)
        {
            // 水印掉出内存环时回读磁盘最新页，避免只剩当前进程尾巴、中间缺页
            var page = AppLog.GetPage(
                0, AppLog.DefaultPageSize, level, _logProgramId, _logProgramName, _logFrom, _logTo);
            uiChanged = !LogItemsSameContent(page.Items);
            if (uiChanged)
            {
                ReplaceLogItems(page.Items);
                ApplyLogPageChrome(page);
            }

            _logWatermark = _logItems.Count > 0 ? _logItems[^1].Entry : null;
            if (uiChanged)
                _logKnownTotal = page.TotalCount;
        }
        else if (delta.Items.Count > 0)
        {
            foreach (var e in delta.Items)
                _logItems.Add(new LogListItem(e));
            _logWatermark = _logItems[^1].Entry;
            _logKnownTotal = Math.Max(_logKnownTotal + delta.Items.Count, _logItems.Count);
            uiChanged = true;
        }
        else
            return;

        if (!uiChanged)
            return;

        LogPageText.Text = FormatLogPageText(_logKnownTotal, 0, _logTotalPages);
        LogPrevItem?.IsEnabled = _logKnownTotal > AppLog.DefaultPageSize || _logTotalPages > 1;
        LogNextItem?.IsEnabled = false;
        LogLatestItem?.IsEnabled = false;

        _logStickToBottom = stick;
        if (stick)
            ScrollLogToEnd();
    }

    internal void RefreshLogPage()
    {
        var level = CurrentLogLevelFilter();
        var page = AppLog.GetPage(
            _logPageFromLatest,
            AppLog.DefaultPageSize,
            level,
            _logProgramId,
            _logProgramName,
            _logFrom,
            _logTo);
        ApplyLogPageChrome(page);
        if (page.PageFromLatest == 0 && IsLogLiveMode())
        {
            ReplaceLogItems(page.Items);
            // 始终记下尾部水印；DeltaSince 用 SameEntry 兜底，避免每条日志 Reset 整表
            _logWatermark = _logItems.Count > 0 ? _logItems[^1].Entry : null;
            _logStickToBottom = true;
            ScrollLogToEnd();
        }
        else
        {
            ReplaceLogItems(page.Items);
            _logWatermark = null;
            _logStickToBottom = page.PageFromLatest == 0;
            if (_logStickToBottom)
                ScrollLogToEnd();
        }
    }

    internal void LogRow_Tapped(object? sender, TappedEventArgs e)
    {
        // sender 可能是 GestureRecognizer 或 Border
        var item = (sender as BindableObject)?.BindingContext as LogListItem
                   ?? ((sender as TapGestureRecognizer)?.Parent as BindableObject)?.BindingContext as LogListItem;
        if (item == null) return;
        item.IsSelected = !item.IsSelected;
    }

    internal void LogList_Scrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        _logStickToBottom = e.LastVisibleItemIndex >= Math.Max(0, _logItems.Count - 3);
    }

    internal void LogFilter_Changed(object? sender, EventArgs e)
    {
        if (!_logFilterReady) return;
        _logPageFromLatest = 0;
        if (Host?.IsHelpLogActive == true)
            RefreshLogPage();
    }

    internal void LogPrev_Clicked(object? sender, EventArgs e)
    {
        _logPageFromLatest++;
        RefreshLogPage();
    }

    internal void LogNext_Clicked(object? sender, EventArgs e)
    {
        if (_logPageFromLatest > 0)
            _logPageFromLatest--;
        RefreshLogPage();
    }

    internal void LogLatest_Clicked(object? sender, EventArgs e)
    {
        _logFrom = null;
        _logTo = null;
        _logPageFromLatest = 0;
        RefreshLogPage();
    }

    internal async void LogDate_Clicked(object? sender, EventArgs e)
    {
        var page = new LogDateRangePage(_logFrom, _logTo);
        // LogDateRangePage 已 PrepareOverlayPage（壳外全透明）
        await Navigation.PushModalAsync(page).ConfigureAwait(true);
        // 模态关闭后读取结果
        if (page.Result == LogDateRangePage.ResultKind.Cancel) return;
        if (page.Result == LogDateRangePage.ResultKind.Clear)
        {
            _logFrom = null;
            _logTo = null;
        }
        else
        {
            _logFrom = page.From;
            _logTo = page.To;
        }
        _logPageFromLatest = 0;
        RefreshLogPage();
    }

    internal void LogClear_Clicked(object? sender, EventArgs e)
    {
        AppLog.Clear();
        _logPageFromLatest = 0;
        _logTotalPages = 0;
        _logKnownTotal = 0;
        _logFrom = null;
        _logTo = null;
        _logWatermark = null;
        _logItems.Clear();
        LogPageText.Text = Loc.T("Log.Empty");
        LogPrevItem?.IsEnabled = false;
        LogNextItem?.IsEnabled = false;
        LogLatestItem?.IsEnabled = false;
    }

    internal async void LogCopy_Clicked(object? sender, EventArgs e)
    {
        var selected = _logItems.Where(i => i.IsSelected).ToList();
        var copyPage = selected.Count == 0;
        var source = copyPage ? _logItems.ToList() : selected;
        if (source.Count == 0)
        {
            Host!.SetStatusText(Loc.T("Log.CopyEmpty"));
            return;
        }

        var text = string.Join(Environment.NewLine, source.Select(i => i.Display));
        try
        {
            await Clipboard.Default.SetTextAsync(text).ConfigureAwait(true);
            Host!.SetStatusText(string.Format(Loc.T(copyPage ? "Log.CopyPageOk" : "Log.CopyOk"), source.Count));
        }
        catch (Exception ex)
        {
            Host!.SetStatusText(ex.Message);
        }
    }

    internal async void LogDownload_Clicked(object? sender, EventArgs e)
    {
        var text = AppLog.FormatExport(
            CurrentLogLevelFilter(),
            _logProgramId,
            _logProgramName,
            _logFrom,
            _logTo);
        if (string.IsNullOrEmpty(text))
        {
            await AskAsync(Loc.T("Log.Download"), Loc.T("Log.DownloadEmpty"), "OK");
            return;
        }

        var fileName = AppLog.SuggestExportFileName();
        try
        {
#if ANDROID
            var saved = await TrySaveLogToAndroidDownloadsAsync(fileName, text).ConfigureAwait(true);
            if (saved != null)
            {
                await AskAsync(Loc.T("Log.Download"),
                    string.Format(Loc.T("Log.DownloadOk"), saved), "OK");
                return;
            }
#endif
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);
            await File.WriteAllTextAsync(path, text, new UTF8Encoding(false)).ConfigureAwait(true);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = Loc.T("Log.Download"),
                File = new ShareFile(path, "text/plain")
            }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await AskAsync(Loc.T("Log.Download"),
                string.Format(Loc.T("Log.DownloadFail"), ex.Message), "OK");
        }
    }

#if ANDROID
    internal static async Task<string?> TrySaveLogToAndroidDownloadsAsync(string fileName, string text)
    {
        try
        {
            var activity = Platform.CurrentActivity;
            var resolver = activity?.ContentResolver;
            if (resolver == null) return null;

            if (!OperatingSystem.IsAndroidVersionAtLeast(29))
                return null;

            var values = new Android.Content.ContentValues();
            values.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, fileName);
            values.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, "text/plain");
            values.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath,
                Android.OS.Environment.DirectoryDownloads);

            var collection = Android.Provider.MediaStore.Downloads.ExternalContentUri;
            if (collection == null) return null;
            var uri = resolver.Insert(collection, values);
            if (uri == null) return null;

            await using var stream = resolver.OpenOutputStream(uri);
            if (stream == null) return null;
            var bytes = Encoding.UTF8.GetBytes(text);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            return System.IO.Path.Combine(Android.OS.Environment.DirectoryDownloads ?? "Download", fileName);
        }
        catch
        {
            return null;
        }
    }
#endif

    /// <summary>手机端高级选项：通知/无障碍注入（Android 完整能力；iOS 通知本地提示，无障碍受系统限制）。</summary>
    internal string? _logProgramId;
    internal string? _logProgramName;
    internal int _logPageFromLatest;
    internal int _logTotalPages;
    internal DateTime? _logFrom;
    internal DateTime? _logTo;
    internal readonly ObservableCollection<LogListItem> _logItems = new();
    internal bool _logStickToBottom = true;
    internal bool _logFilterReady;
    internal int _logKnownTotal;
    internal AppLogEntry? _logWatermark;

    internal FlyScreen.Ui.Maui.Controls.ToolBarItem? LogPrevItem;
    internal FlyScreen.Ui.Maui.Controls.ToolBarItem? LogNextItem;
    internal FlyScreen.Ui.Maui.Controls.ToolBarItem? LogLatestItem;

    /// <summary>宿主服务入口。</summary>
    private MauiAppHost? AppHost => Host?.Services;
}

