using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Services;
using FlyScreen.Services.Report;
using FlyScreen.Services.Update;
using FlyScreen.Ui.Appearance;
using Microsoft.Maui.Controls.Shapes;

namespace FlyScreen.AppMaui.Views.Pages;

public partial class HelpPageView : Grid
{
    public HelpPageView()
    {
        InitializeComponent();
        AttachHelpCopyFlyout(HelpContent);
    }
    private MainPage? Host => this.FindMainPage();

    // ---- 帮助页内的胶囊导航子页（帮助 / 日志 / 关于）----
    private bool _subPagesMounted;

    internal string HelpSubPage { get; private set; } = "help";

    /// <summary>把日志、关于两个页视图挂进本页宿主（各只挂一次）。</summary>
    internal void MountHelpSubPages(View logPage, View aboutPage)
    {
        if (_subPagesMounted) return;
        // 子页自身的 IsVisible 由宿主 ContentView 统一控制，这里先放开，避免挂进来仍被 XAML 的 IsVisible=False 挡住
        logPage.IsVisible = true;
        aboutPage.IsVisible = true;
        HelpLogHost.Content = logPage;
        HelpAboutHost.Content = aboutPage;
        _subPagesMounted = true;
        ApplyHelpSubPageChrome();
    }

    /// <summary>切换帮助页内的子页：help（帮助文本）/ log（日志）/ about（关于）。</summary>
    internal void ShowHelpSubPage(string page)
    {
        HelpSubPage = page is "log" or "about" ? page : "help";
        ApplyHelpSubPageChrome();

        var host = Host;
        if (host == null) return;

        host.RefreshHelpBreadcrumb();
        if (HelpSubPage == "log")
        {
            host.PageLog.RefreshLogHint();
            host.PageLog.RefreshLogPage();
        }
        else if (HelpSubPage == "about")
        {
            host.PageAbout.RefreshAboutPage();
        }
        else
        {
            ShowHelpDocument();
        }
    }

    private void ApplyHelpSubPageChrome()
    {
        HelpDocPanel.IsVisible = HelpSubPage == "help";
        HelpLogHost.IsVisible = HelpSubPage == "log";
        HelpAboutHost.IsVisible = HelpSubPage == "about";
    }

    private void AttachHelpCopyFlyout(BindableObject view)
    {
        var copy = new MenuFlyoutItem { Text = Loc.T("Help.Copy") };
        copy.Clicked += HelpCopy_Clicked;
        var flyout = new MenuFlyout();
        flyout.Add(copy);
        FlyoutBase.SetContextFlyout(view, flyout);
    }

    internal void ShowHelpDocument()
    {
        HelpUpdateProgressBar.IsVisible = false;
        HelpContent.Children.Clear();
        HelpContent.Spacing = 8;
        HelpContent.Children.Add(HelpDocTitle(Loc.T("Help.Doc.Title")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.Intro")));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Quick")));
        AddHelpNumbered(Loc.T("Help.Doc.Q1"), Loc.T("Help.Doc.Q2"), Loc.T("Help.Doc.Q3"),
            Loc.T("Help.Doc.Q4"), Loc.T("Help.Doc.Q5"));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Clip")));
        AddHelpBullets(Loc.T("Help.Doc.C1"), Loc.T("Help.Doc.C2"), Loc.T("Help.Doc.C3"),
            Loc.T("Help.Doc.C4"), Loc.T("Help.Doc.C5"));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Opts")));
        AddHelpBullets(Loc.T("Help.Doc.O1"), Loc.T("Help.Doc.O2"), Loc.T("Help.Doc.O3"),
            Loc.T("Help.Doc.O4"), Loc.T("Help.Doc.O5"), Loc.T("Help.Doc.O6"), Loc.T("Help.Doc.O7"));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Hot")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.H1")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.H2")));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Net")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.N1")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.N2")));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Update")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.U1")));
        HelpContent.Children.Add(HelpPara(MauiUpdateChecker.ReleasesUrl));
        HelpContent.Children.Add(HelpPara(MauiUpdateChecker.GiteeReleasesUrl));
        HelpContent.Children.Add(HelpHeading(Loc.T("Help.Doc.Diag")));
        HelpContent.Children.Add(HelpPara(Loc.T("Help.Doc.D1")));
        foreach (var child in HelpContent.Children)
        {
            if (child is BindableObject bindable)
                AttachHelpCopyFlyout(bindable);
        }
        _helpShownText = CollectHelpContentText();
    }

    internal void ShowHelpLog(string text)
        => ShowHelpReport(ReportDocument.FromPlain(text));

    internal void ShowHelpReport(ReportDocument report)
    {
        _helpShownText = report.ToPlainText();
        HelpContent.Children.Clear();
        HelpContent.Spacing = 2;
        foreach (var view in HelpReportRenderer.Render(report))
        {
            AttachHelpCopyFlyout(view);
            HelpContent.Children.Add(view);
        }
    }

    private string CollectHelpContentText()
    {
        var lines = new List<string>();
        foreach (var child in HelpContent.Children)
        {
            if (child is not Label label) continue;
            var plain = label.FormattedText != null
                ? string.Concat(label.FormattedText.Spans.Select(s => s.Text))
                : label.Text;
            if (!string.IsNullOrEmpty(plain) && plain != " ")
                lines.Add(plain);
        }

        return string.Join(Environment.NewLine, lines);
    }

    internal async void HelpCopy_Clicked(object? sender, EventArgs e)
    {
        var text = string.IsNullOrWhiteSpace(_helpShownText) ? CollectHelpContentText() : _helpShownText;
        if (string.IsNullOrWhiteSpace(text))
        {
            Host?.SetStatusText(Loc.T("Help.CopyEmpty"));
            return;
        }

        try
        {
            await Clipboard.Default.SetTextAsync(text.TrimEnd()).ConfigureAwait(true);
            Host?.SetStatusText(Loc.T("Help.CopyOk"));
        }
        catch (Exception ex)
        {
            Host?.SetStatusText(ex.Message);
        }
    }

    private static Label HelpDocTitle(string t) => new()
    {
        Text = t,
        FontSize = 18,
        FontAttributes = FontAttributes.Bold,
        Margin = new Thickness(0, 0, 0, 6)
    };

    private static Label HelpHeading(string t) => new()
    {
        Text = t,
        FontSize = 15,
        FontAttributes = FontAttributes.Bold,
        Margin = new Thickness(0, 12, 0, 4)
    };

    private static Label HelpPara(string t) => new()
    {
        Text = t,
        FontSize = 13,
        TextColor = (Color)Application.Current!.Resources["Muted"],
        LineBreakMode = LineBreakMode.WordWrap
    };

    internal void AddHelpNumbered(params string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
            HelpContent.Children.Add(HelpPara($"{i + 1}. {lines[i]}"));
    }

    internal void AddHelpBullets(params string[] lines)
    {
        foreach (var line in lines)
            HelpContent.Children.Add(HelpPara("· " + line));
    }

    // ---- 宿主调用入口 ----
    private readonly MauiUpdateChecker _updater = new();
    private UpdateCheckResult? _lastCheck;
    private bool _updateReady;
    private bool _fixReady;
    private string _helpShownText = "";

    private MauiAppHost? Services => Host?.Services;

    private Task SetStatusText(string text)
    {
        Host?.SetStatusText(text);
        return Task.CompletedTask;
    }

    private Task<bool> AskAsync(string title, string message, string accept, string cancel) =>
        Host!.ConfirmAsync(title, message, accept, cancel);

    private Task AskAsync(string title, string message, string ok) => Host!.NotifyAsync(title, message);

    internal void RefreshHelpToolbarLabels()
    {
        HelpUpdateBtn.Text = _updateReady ? Loc.T("Help.ApplyUpdate") : Loc.T("Help.CheckUpdate");
        HelpDiagBtn.Text = _fixReady ? Loc.T("Help.DiagFix") : Loc.T("Help.DiagCheck");
        if (HelpResetServiceBtn != null)
            HelpResetServiceBtn.Text = Loc.T("Help.ResetService");
        HelpUpdateBtn.Appearance = _updateReady ? FlyScreen.Ui.Appearance.ControlAppearance.Primary : FlyScreen.Ui.Appearance.ControlAppearance.SoftPrimary;
        HelpDiagBtn.Appearance = _fixReady ? FlyScreen.Ui.Appearance.ControlAppearance.Primary : FlyScreen.Ui.Appearance.ControlAppearance.SoftCaution;
    }

    internal void HelpDoc_Clicked(object? sender, EventArgs e) => ShowHelpDocument();

    internal async void HelpUpdate_Clicked(object? sender, EventArgs e)
    {
        if (_updateReady)
            await ApplyHelpUpdateAsync();
        else
            await CheckHelpUpdateAsync();
    }

    internal async void HelpDiag_Clicked(object? sender, EventArgs e)
    {
        if (_fixReady)
            await FixHelpDiagAsync();
        else
            await CheckHelpDiagAsync();
    }

    internal async void HelpResetService_Clicked(object? sender, EventArgs e)
    {
#if WINDOWS
        await RunHelpResetServiceAsync(promptElevate: true).ConfigureAwait(true);
#else
        await AskAsync(Loc.T("Help.Title"), Loc.T("Help.ResetService.Fail"), "OK");
#endif
    }

    internal async void HelpWolCheckFix_Clicked(object? sender, EventArgs e) => await CheckFixWolAsync();

    /// <summary>
    /// 帮助 → 唤醒检查与修复（一个按钮）：
    /// 先检查；正常则只告知其他设备，不动系统；有问题才提权修复，修完复检，通过后再告知。
    /// </summary>
    internal async Task CheckFixWolAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.Wol.Checking"));
            var report = await FlyScreen.Services.Network.Wol.WolSelfCheck.CheckAsync().ConfigureAwait(true);
            ShowHelpReport(report.ToReport());

            if (report.AllOk)
            {
                await SetStatusText(await AdvertiseWakeAsync().ConfigureAwait(true)
                    ? Loc.T("Help.Wol.NoFixNeeded")
                    : Loc.T("Help.Wol.NotifyPeersFailed"));
                return;
            }

            if (!report.HasFixable)
            {
                // 只剩 BIOS 这类不可自动修复项，不再弹修复
                await SetStatusText(Loc.T("Help.Wol.StillProblem"));
                return;
            }

            SetHelpBusy(false);
            var go = await AskAsync(
                Loc.T("Help.Wol.FixTitle"),
                Loc.T("Help.Wol.FixConfirm"),
                "确定",
                "取消").ConfigureAwait(true);
            if (!go) return;

            SetHelpBusy(true);
            ShowHelpLog(Loc.T("Help.Wol.Fixing"));
            var repair = await FlyScreen.Services.Network.Wol.WolSelfCheck.RepairAsync().ConfigureAwait(true);
            ShowHelpLog(repair.Message);
            if (!repair.Ran)
            {
                await SetStatusText(repair.Message);
                return;
            }

            var after = await FlyScreen.Services.Network.Wol.WolSelfCheck.CheckAsync().ConfigureAwait(true);
            ShowHelpReport(after.ToReport(afterRepair: true));
            if (!after.AllOk)
            {
                await SetStatusText(Loc.T("Help.Wol.StillProblem"));
                return;
            }

            await SetStatusText(await AdvertiseWakeAsync().ConfigureAwait(true)
                ? Loc.T("Help.Wol.FixedAndReady")
                : Loc.T("Help.Wol.NotifyPeersFailed"));
        }
        catch (Exception ex)
        {
            ShowHelpLog(ex.Message);
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    /// <summary>把「本机可唤醒」告诉其他设备（置位 + 立即重播发现包）。</summary>
    private Task<bool> AdvertiseWakeAsync()
        => FlyScreen.Services.Network.Wol.WakeAdvertise.AdvertiseAsync(
            Services?.Settings, Services?.Connections.Discovery);

#if WINDOWS
    internal async Task RunHelpResetServiceAsync(bool promptElevate)
    {
        if (!FlyScreen.LockInput.LockScreenInputServiceControl.IsProcessElevated())
        {
            if (!promptElevate) return;
            var go = await AskAsync(
                Loc.T("Help.ResetService.NeedAdminTitle"),
                Loc.T("Help.ResetService.NeedAdmin"),
                "确定",
                "取消").ConfigureAwait(true);
            if (!go) return;

            try { FlyScreen.LockInput.LockScreenInputHost.DisarmAppWatch(); } catch { /* ignore */ }
            FlyScreen.AppMaui.WinUI.App.ReleaseSingleInstanceForRelaunch();
            if (!WindowsElevation.TryStartElevatedSelf(WindowsElevation.ResetGuardArg))
            {
                FlyScreen.AppMaui.WinUI.App.TryReacquireSingleInstance();
                var msg = Loc.T("Help.ResetService.ElevateCancelled");
                SetStatusText(msg);
                ShowHelpLog(msg);
                return;
            }

            Host?.RequestExit();
            return;
        }

        SetHelpBusy(true);
        try
        {
            SetStatusText(Loc.T("Help.ResetService.Working"));
            ShowHelpLog(Loc.T("Help.ResetService.Working"));
            var ok = await Task.Run(FlyScreen.LockInput.LockScreenInputHost.ResetGuardService)
                .ConfigureAwait(true);
            var s = Services!.Settings;
            var actual = ok && FlyScreen.LockInput.LockScreenInputBridge.HelperEnabled;
            if (s.LockScreenInputHelper != actual)
            {
                s.LockScreenInputHelper = actual;
                s.Save();
            }

            try { _ = Services!.Connections.BroadcastLocalPeerInfoAsync(); } catch { /* ignore */ }
            await Services!.BroadcastBehaviorSyncAsync().ConfigureAwait(true);

            if (actual)
            {
                var msg = Loc.T("Help.ResetService.Ok");
                SetStatusText(msg);
                ShowHelpLog(msg);
                AppLog.Info(msg);
            }
            else
            {
                var detail = FlyScreen.LockInput.LockScreenInputServiceControl.LastError;
                var msg = string.IsNullOrWhiteSpace(detail)
                    ? Loc.T("Help.ResetService.Fail")
                    : $"{Loc.T("Help.ResetService.Fail")}：{detail}";
                SetStatusText(msg);
                ShowHelpLog(msg);
                AppLog.Warn(msg);
            }
        }
        finally
        {
            SetHelpBusy(false);
        }
    }
#endif

    internal async Task CheckHelpUpdateAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.CheckingUpdate"));
            var result = await _updater.CheckAsync().ConfigureAwait(true);
            _lastCheck = result;
            _updateReady = result is { Success: true, UpdateAvailable: true };
            RefreshHelpToolbarLabels();
            if (result.Success && result.UpdateAvailable)
            {
                var notes = string.IsNullOrWhiteSpace(result.ReleaseNotes)
                    ? result.Message
                    : $"版本 {result.RemoteVersion}\n\n{result.ReleaseNotes}";
                ShowHelpLog(notes);
            }
            else if (result.Success)
                ShowHelpLog(string.IsNullOrWhiteSpace(result.Message) ? Loc.T("Help.NoUpdate") : result.Message);
            else
                ShowHelpLog(result.Message);
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    internal async Task ApplyHelpUpdateAsync()
    {
        if (_lastCheck is not { Success: true, UpdateAvailable: true })
        {
            _updateReady = false;
            RefreshHelpToolbarLabels();
            ShowHelpLog(Loc.T("Help.NeedCheckFirst"));
            return;
        }

        if (string.IsNullOrWhiteSpace(_lastCheck.AssetDownloadUrl))
        {
            var url = string.IsNullOrWhiteSpace(_lastCheck.ReleaseUrl)
                ? MauiUpdateChecker.ReleasesUrl
                : _lastCheck.ReleaseUrl;
            ShowHelpLog(_lastCheck.Message + "\n\n" + url + "\n" + MauiUpdateChecker.GiteeReleasesUrl);
            try { await Launcher.Default.OpenAsync(url); } catch { /* ignore */ }
            return;
        }

        var ok = await AskAsync(
            Loc.T("Help.ConfirmUpdateTitle"),
            string.Format(Loc.T("Help.ConfirmUpdate"),
                _lastCheck.RemoteVersion,
                _lastCheck.AssetName ?? Loc.T("Help.AssetUnnamed")),
            "是", "否");
        if (!ok) return;

        SetHelpBusy(true);
        HelpUpdateProgressBar.IsVisible = true;
        HelpUpdateProgressBar.Progress = 0;
        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (p.Percent >= 0)
                        HelpUpdateProgressBar.Progress = Math.Clamp(p.Percent / 100.0, 0, 1);
                    if (!string.IsNullOrWhiteSpace(p.Message))
                        ShowHelpLog(p.Message);
                });
            });
            var apply = await MauiUpdateInstaller.DownloadAndApplyAsync(_lastCheck, progress)
                .ConfigureAwait(true);
            ShowHelpLog(apply.Message);
            if (apply.ShouldExit)
            {
                ShowHelpLog(Loc.T("Help.Restarting"));
                await Task.Delay(400).ConfigureAwait(true);
                Host?.RequestExit();
                Environment.Exit(0);
                return;
            }
        }
        catch (Exception ex)
        {
            ShowHelpLog(ex.Message);
        }
        finally
        {
            HelpUpdateProgressBar.IsVisible = false;
            HelpUpdateProgressBar.Progress = 0;
            SetHelpBusy(false);
        }
    }

    internal async Task CheckHelpDiagAsync()
    {
        SetHelpBusy(true);
        try
        {
            ShowHelpLog(Loc.T("Help.CheckingConn"));
            var diag = new MauiConnectionDiagnostics(Services!);
            var report = await diag.CheckAsync().ConfigureAwait(true);
            _fixReady = report.Items.Any(i =>
                i.Level is MauiDiagnosticLevel.Error or MauiDiagnosticLevel.Warn);
            RefreshHelpToolbarLabels();
            ShowHelpReport(report.ToReport(_fixReady ? null : Loc.T("Help.NoProblems")));
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    internal async Task FixHelpDiagAsync()
    {
        SetHelpBusy(true);
        try
        {
            var diag = new MauiConnectionDiagnostics(Services!);
            var progress = new Progress<string>(s =>
                MainThread.BeginInvokeOnMainThread(() => ShowHelpLog(s)));
            var report = await diag.FixAsync(progress).ConfigureAwait(true);
            _fixReady = report.Items.Any(i =>
                i.Level is MauiDiagnosticLevel.Error or MauiDiagnosticLevel.Warn);
            RefreshHelpToolbarLabels();
            ShowHelpReport(report.ToReport());
        }
        finally
        {
            SetHelpBusy(false);
        }
    }

    internal void SetHelpBusy(bool busy)
    {
        HelpDocBtn.IsEnabled = !busy;
        HelpUpdateBtn.IsEnabled = !busy;
        HelpDiagBtn.IsEnabled = !busy;
        if (HelpWolCheckFixBtn != null)
            HelpWolCheckFixBtn.IsEnabled = !busy;
        if (HelpResetServiceBtn != null)
            HelpResetServiceBtn.IsEnabled = !busy;
    }


    internal Task RunResetServiceAsync(bool promptElevate)
    {
#if WINDOWS
        return RunHelpResetServiceAsync(promptElevate);
#else
        return Task.CompletedTask;
#endif
    }

    internal async Task CheckUpdateOnStartupAsync()
    {
        try
        {
            var result = await _updater.CheckAsync().ConfigureAwait(true);
            if (result is { Success: true, UpdateAvailable: true })
            {
                Host?.SetStatusText($"发现新版本 {result.RemoteVersion}，可在「帮助」中自动更新");
                _lastCheck = result;
                _updateReady = true;
                RefreshHelpToolbarLabels();
            }
        }
        catch
        {
            // 静默忽略
        }
    }
}

