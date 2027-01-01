using FlyScreen.Ui.Maui;
using FlyScreen.AppMaui.Helpers;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;
using FlyScreen.AppMaui.Services;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
#if WINDOWS
using FlyScreen.ScreenExtend;
#endif

namespace FlyScreen.AppMaui.Views.Dialogs;

/// <summary>投影弹窗：画面/选项/环境/卸载合并进可折叠「选项」（默认收起）；环境态在标题栏；手机仅复制。</summary>
public sealed class ProjectionDialogPage : ContentPage
{
    private readonly MauiAppHost _host;
    private readonly bool _phoneOnlyClone;
    private readonly Picker _modePicker = new();
    private readonly Picker _monitorPicker = new();
    private readonly Picker _targetPicker = new();
    private readonly Picker _resolutionPicker = new();
    private readonly Picker _scalePicker = new();
    private readonly Picker _fpsPicker = new();
    private readonly Picker _qualityPicker = new();
    private readonly List<Label> _fieldCaptions = [];
    private Label _modeCaption = null!;
    private Label _monitorCaption = null!;
    private Label _targetCaption = null!;
    private readonly Label _targetHint = new()
    {
        FontSize = 12,
        LineBreakMode = LineBreakMode.WordWrap,
        IsVisible = false
    };
    private readonly List<(string Key, string Label)> _monitorOptions = [];
    private View? _monitorSection;
    private readonly Label _displayHint = new()
    {
        FontSize = 12,
        LineBreakMode = LineBreakMode.WordWrap,
        Text = "复制默认本机主屏，扩展默认目标电脑。帧率和画质越高越清晰，也更吃编码和网络。"
    };
    private readonly List<(ProjectionDisplaySource Source, int W, int H, int Hz)> _resOptions = [];
    private int _displaySeq;
    private bool _suppressDisplayChange;
    private bool _displaySelectionReady;
    private DisplayInfoPayload? _peerDisplay;
    private readonly VerticalStackLayout _envPanel = new() { Spacing = 8 };
    private readonly Label _envHint = new()
    {
        FontSize = 12,
        LineBreakMode = LineBreakMode.WordWrap,
        Text = "正在检查环境…"
    };
    private readonly Label _envStatus = new() { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
    private readonly Label _uninstallStatus = new() { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
    private readonly HorizontalStackLayout _repairActions = new() { Spacing = 8, IsVisible = false };
    private MauiDialogShell _dialogShell = null!;
    private Border _setupCard = null!;
    private Border _optionsCard = null!;
    private Border _pictureCard = null!;
    private Border _featuresCard = null!;
    private VerticalStackLayout _optionsBody = null!;
    private ShapePath _optionsChevron = null!;
    private Label _optionsSummary = null!;
    private CheckBox _audioSyncCheck = null!;
    private Label _audioTitle = null!;
    private CheckBox _remoteControlCheck = null!;
    private Label _remoteControlTitle = null!;
    private CheckBox _cropBlackBarsCheck = null!;
    private Label _cropTitle = null!;
    private CheckBox _wanCheck = null!;
    private Label _wanTitle = null!;
    private Entry _wanMail = null!;
    private Label _wanHint = null!;
    private View _wanRow = null!;
    private Label _optionsHint = null!;
    private Border _envInner = null!;
    private Label _envTitleStatus = null!;
    private Label _startProgress = null!;
    private Button _startBtn = null!;
    private Button _repairBtn = null!;
    private Button _recheckBtn = null!;
    private Button _uninstallBtn = null!;
    private Button _cancelBtn = null!;
    private readonly List<ProjectionTarget> _targets = [];
    private readonly IProgress<string> _repairProgress;
    private readonly IProgress<string> _startProgressReport;
    private bool _busy;
    private bool _envReady;
    private int _envSeq;
    private bool _awaitingRepair;
    private bool _optionsExpanded;
    private bool _envTitleCanRepair;

    public ProjectionDialogPage(MauiAppHost host)
    {
        _host = host;
        // 手机/平板：仅复制投影；桌面（含 Maui-Win / MacCatalyst）保留完整选项
        _phoneOnlyClone = DeviceInfo.Platform == DevicePlatform.Android
            || DeviceInfo.Platform == DevicePlatform.iOS;
        Title = "投影";
        Helpers.MauiThemeService.PrepareOverlayPage(this);
        _repairProgress = new Progress<string>(s =>
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _envStatus.Text = s;
                if (_host.IsProjectionEnvironmentRepairing)
                    SetEnvTitleStatus(ready: false, hint: "正在修复…");
            }));
        _startProgressReport = new Progress<string>(s =>
            MainThread.BeginInvokeOnMainThread(() => _startProgress.Text = s ?? ""));

        if (_phoneOnlyClone)
        {
            _modePicker.Items.Add(DisplayProjectionModeInfo.Label(DisplayProjectionMode.Clone));
            _modePicker.SelectedIndex = 0;
            _modePicker.IsEnabled = false;
        }
        else
        {
            foreach (var m in DisplayProjectionModeInfo.PickerModes)
                _modePicker.Items.Add(DisplayProjectionModeInfo.Label(m));
            var prefer = DisplayProjectionModeInfo.ClampForPicker(host.Settings.ScreenExtendProjectionMode);
            _modePicker.SelectedIndex = prefer == DisplayProjectionMode.Clone ? 0 : 1;
        }

        foreach (var s in ProjectionDisplayPresets.ScalePercents)
            _scalePicker.Items.Add($"{s}%");
        _scalePicker.SelectedIndex = 0;
        foreach (var fps in ProjectionDisplayPresets.FrameRates)
            _fpsPicker.Items.Add(ProjectionDisplayPresets.FpsLabel(fps));
        _fpsPicker.SelectedIndex = IndexOfValue(
            ProjectionDisplayPresets.FrameRates, ProjectionDisplayPresets.RememberedFps(host.Settings));
        foreach (var q in ProjectionDisplayPresets.JpegQualities)
            _qualityPicker.Items.Add(ProjectionDisplayPresets.JpegQualityLabel(q));
        _qualityPicker.SelectedIndex = IndexOfValue(
            ProjectionDisplayPresets.JpegQualities, ProjectionDisplayPresets.RememberedJpegQuality(host.Settings));

        _modePicker.SelectedIndexChanged += (_, _) =>
        {
            RefreshMonitors();
            UpdateHints();
            ApplyEnvChrome();
            _ = RefreshDisplayDefaultsAsync();
            if (!_phoneOnlyClone && !_host.IsProjectionEnvironmentRepairing)
            {
                if (NeedsVirtualEnvCheck())
                    _ = RefreshEnvCheckAsync();
                else
                    ApplyCloneEnvReady();
            }
        };
        _monitorPicker.SelectedIndexChanged += (_, _) =>
        {
            UpdateHints();
            ApplyEnvChrome();
            if (!_phoneOnlyClone && !_host.IsProjectionEnvironmentRepairing)
            {
                if (NeedsVirtualEnvCheck())
                    _ = RefreshEnvCheckAsync();
                else
                    ApplyCloneEnvReady();
            }
        };
        _targetPicker.SelectedIndexChanged += (_, _) =>
        {
            UpdateHints();
            _ = RefreshDisplayDefaultsAsync();
            if (_phoneOnlyClone || !NeedsVirtualEnvCheck())
                ApplyCloneEnvReady();
            else if (!_host.IsProjectionEnvironmentRepairing)
                _ = RefreshEnvCheckAsync();
        };
        _resolutionPicker.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressDisplayChange) UpdateDisplayHint();
        };
        _scalePicker.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressDisplayChange) UpdateDisplayHint();
        };
        _fpsPicker.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressDisplayChange) UpdateDisplayHint();
        };
        _qualityPicker.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressDisplayChange) UpdateDisplayHint();
        };

        _startBtn = MakeDlgButton("开始投影", "DlgPrimaryBtn");
        _startBtn.IsEnabled = false;
        _startBtn.Opacity = 0.5;
        _startBtn.Clicked += async (_, _) => await OnStartAsync();

        _repairBtn = MakeDlgButton("自动修复环境", "DlgPrimaryBtn");
        _repairBtn.Margin = new Thickness(0, 0, 8, 0);
        _repairBtn.MinimumWidthRequest = 0;
        _repairBtn.Clicked += async (_, _) => await OnRepairAsync();

        _recheckBtn = MakeDlgButton("重新检测", "DlgNormalBtn");
        _recheckBtn.Margin = 0;
        _recheckBtn.Clicked += async (_, _) => await RefreshEnvCheckAsync();
        _repairActions.Children.Add(_repairBtn);
        _repairActions.Children.Add(_recheckBtn);

        _envPanel.Children.Add(new Label { Text = "环境", FontAttributes = FontAttributes.Bold });
        _envPanel.Children.Add(_envHint);
        _envPanel.Children.Add(_repairActions);
        _envPanel.Children.Add(_envStatus);

        _uninstallBtn = MakeDlgButton("卸载并清理", "DlgDangerBtn");
        _uninstallBtn.IsVisible = false;
        _uninstallBtn.Margin = new Thickness(0, 10, 0, 0);
        _uninstallBtn.Clicked += async (_, _) => await OnUninstallAsync();
        // 合并进环境卡片：通过/已装时显示
        _envPanel.Children.Add(_uninstallBtn);
        _envPanel.Children.Add(_uninstallStatus);

        _cancelBtn = MakeDlgButton("取消", "DlgNormalBtn");
        _cancelBtn.Clicked += async (_, _) => await CloseAsync();

        // 对齐 Win：不重复「投影」标题；壳顶栏仅环境状态 + 关闭
        _envTitleStatus = new Label
        {
            Text = "正在检查…",
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Fill,
            HorizontalTextAlignment = TextAlignment.End,
            LineBreakMode = LineBreakMode.TailTruncation,
            Margin = new Thickness(12, 0, 8, 0)
        };
        var envTitleTap = new TapGestureRecognizer();
        envTitleTap.Tapped += async (_, _) =>
        {
            if (!_envTitleCanRepair || _busy || _host.IsProjectionEnvironmentRepairing) return;
            if (!_optionsExpanded)
                SetOptionsExpanded(true);
            await OnRepairAsync();
        };
        _envTitleStatus.GestureRecognizers.Add(envTitleTap);

        // 投影方式 / 采集显示器 / 目标电脑 合并为一张卡；说明跟在标签后
        _monitorSection = FieldBlock("采集显示器", _monitorPicker, out _monitorCaption);
        _setupCard = new Border
        {
            Style = TryGetAppStyle("DlgCard"),
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new Label { Text = "投影", Style = TryGetAppStyle("DlgSectionTitle") },
                    FieldBlock("投影方式", _modePicker, out _modeCaption),
                    _monitorSection,
                    FieldBlock("目标电脑", _targetPicker, out _targetCaption, _targetHint)
                }
            }
        };
        var pictureGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(12)),
                new ColumnDefinition(GridLength.Star)
            },
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(new GridLength(10)),
                new RowDefinition(GridLength.Auto)
            }
        };
        pictureGrid.Add(Field("分辨率", _resolutionPicker), 0, 0);
        pictureGrid.Add(Field("缩放", _scalePicker), 2, 0);
        pictureGrid.Add(Field("帧率", _fpsPicker), 0, 2);
        pictureGrid.Add(Field("画质", _qualityPicker), 2, 2);

        _audioSyncCheck = new CheckBox
        {
            IsChecked = host.Settings.ScreenExtendAudioSync,
            VerticalOptions = LayoutOptions.Center
        };
        _audioSyncCheck.CheckedChanged += (_, _) => UpdateOptionsSummary();
        _audioTitle = new Label
        {
            Text = "声音同步",
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center
        };
        _remoteControlCheck = new CheckBox
        {
            IsChecked = host.Settings.ScreenExtendRemoteControl,
            VerticalOptions = LayoutOptions.Center
        };
        _remoteControlCheck.CheckedChanged += (_, _) => UpdateOptionsSummary();
        _remoteControlTitle = new Label
        {
            Text = "远程控制",
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center
        };
        _cropBlackBarsCheck = new CheckBox
        {
            IsChecked = host.Settings.ScreenExtendCropBlackBars,
            VerticalOptions = LayoutOptions.Center
        };
        _cropBlackBarsCheck.CheckedChanged += (_, _) => UpdateOptionsSummary();
        _cropTitle = new Label
        {
            Text = "去黑边",
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center
        };
        _optionsHint = new Label
        {
            Text = "默认关闭。声音同步：目标播本地音；远程控制：全屏播放器内回控；去黑边：裁四周黑边。",
            FontSize = 11,
            LineBreakMode = LineBreakMode.WordWrap
        };
        _wanCheck = new CheckBox
        {
            IsChecked = host.Settings.BrowserProjectionCloudflareWan,
            VerticalOptions = LayoutOptions.Center
        };
        _wanCheck.CheckedChanged += (_, _) =>
        {
            UpdateOptionsSummary();
            UpdateHints();
        };
        _wanTitle = new Label
        {
            Text = "外网访问（临时 HTTPS 地址）",
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center
        };
        _wanMail = new Entry
        {
            Placeholder = "可选：观众邮箱，多个用逗号分隔",
            Text = host.Settings.BrowserProjectionCloudflareMail ?? "",
            FontSize = 13,
            IsVisible = false
        };
        _wanHint = new Label
        {
            Text = "默认关闭。开启后首次可能下载 cloudflared。Cloudflare 返回 429 时改走备用入口。打开外网地址后仍须输入安全密码。地址每次启动都会变化。",
            FontSize = 11,
            LineBreakMode = LineBreakMode.WordWrap,
            IsVisible = false
        };
        _wanRow = new HorizontalStackLayout
        {
            Spacing = 8,
            IsVisible = false,
            Children = { _wanCheck, _wanTitle }
        };
        _displayHint.FontSize = 11;
        var optionsGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            }
        };
        optionsGrid.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { _audioSyncCheck, _audioTitle }
        }, 0, 0);
        optionsGrid.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { _remoteControlCheck, _remoteControlTitle }
        }, 1, 0);
        optionsGrid.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { _cropBlackBarsCheck, _cropTitle }
        }, 2, 0);

        _envInner = new Border
        {
            StrokeThickness = 1,
            Padding = new Thickness(12, 10),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            Content = _envPanel
        };

        _optionsChevron = MauiIcon.Create(IconCodes.ChevronRight, Colors.Gray, 18);
        _optionsChevron.Margin = new Thickness(4, 0, 0, 0);
        _optionsChevron.VerticalOptions = LayoutOptions.Center;
        _optionsSummary = new Label
        {
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            HorizontalOptions = LayoutOptions.Fill,
            Margin = new Thickness(0, 0, 8, 0)
        };
        var optionsTitle = new Label
        {
            Text = "选项",
            FontSize = 14,
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        var optionsHeader = new Grid
        {
            Padding = new Thickness(0, 2),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            Children = { optionsTitle, _optionsSummary, _optionsChevron }
        };
        Microsoft.Maui.Controls.Grid.SetColumn(optionsTitle, 0);
        Microsoft.Maui.Controls.Grid.SetColumn(_optionsSummary, 1);
        Microsoft.Maui.Controls.Grid.SetColumn(_optionsChevron, 2);
        var headerTap = new TapGestureRecognizer();
        headerTap.Tapped += (_, _) => SetOptionsExpanded(!_optionsExpanded);
        optionsHeader.GestureRecognizers.Add(headerTap);

        _pictureCard = WrapInnerCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new Label { Text = "画面", FontAttributes = FontAttributes.Bold },
                pictureGrid,
                _displayHint
            }
        });
        _featuresCard = WrapInnerCard(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new Label { Text = "功能", FontAttributes = FontAttributes.Bold },
                optionsGrid,
                _optionsHint,
                _wanRow,
                _wanMail,
                _wanHint
            }
        });
        _optionsBody = new VerticalStackLayout
        {
            Spacing = 10,
            IsVisible = false,
            Children = { _pictureCard, _featuresCard }
        };
        if (!_phoneOnlyClone)
            _optionsBody.Children.Add(_envInner);

        _optionsCard = new Border
        {
            Style = TryGetAppStyle("DlgCard"),
            Margin = 0,
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children = { optionsHeader, _optionsBody }
            }
        };

        _startProgress = new Label
        {
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.WordWrap,
            HorizontalOptions = LayoutOptions.Fill,
            Margin = new Thickness(0, 0, 12, 0)
        };
        var footerActions = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.End,
            Children = { _cancelBtn, _startBtn }
        };
        var footerGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            Children = { _startProgress, footerActions }
        };
        Microsoft.Maui.Controls.Grid.SetColumn(_startProgress, 0);
        Microsoft.Maui.Controls.Grid.SetColumn(footerActions, 1);

        var bodyStack = new VerticalStackLayout
        {
            Padding = new Thickness(16, 8, 16, 8),
            Spacing = 12,
            Children = { _setupCard, _optionsCard }
        };

        // 理想尺寸：合并卡 + 选项
        _dialogShell = new MauiDialogShell
        {
            ShowTitle = false,
            ShowClose = true,
            SizeMode = MauiDialogSize.Fixed,
            IdealWidth = 520,
            IdealHeight = 520,
            TitleAccessory = _envTitleStatus,
            Body = new ScrollView
            {
                VerticalOptions = LayoutOptions.Fill,
                Content = bodyStack
            },
            Footer = footerGrid
        };
        _dialogShell.CloseRequested += async (_, _) => await CloseAsync();
        Content = _dialogShell;
        SizeChanged += (_, _) => ApplyDialogShellSize();
        ApplyDialogShellSize();

        ApplyTheme();
        Appearing += OnAppearing;
        Disappearing += OnDisappearing;
    }

    /// <summary>按当前页尺寸限制弹窗外壳，竖屏不超宽、横屏不超高。</summary>
    private void ApplyDialogShellSize()
    {
        var pageW = Width > 1 ? Width : 520;
        var pageH = Height > 1 ? Height : 480;
        _dialogShell.ApplyHostSize(pageW, pageH);

        var shellW = _dialogShell.Card.WidthRequest > 0
            ? _dialogShell.Card.WidthRequest
            : Math.Min(520, pageW - 24);
        if (_cancelBtn != null)
            _cancelBtn.MinimumWidthRequest = shellW < 360 ? 64 : 88;
        if (_startBtn != null)
            _startBtn.MinimumWidthRequest = shellW < 360 ? 72 : 100;
    }

    private void OnAppearing(object? sender, EventArgs e)
    {
        ApplyTheme();
        ApplyDialogShellSize();
#if WINDOWS
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
        RefreshTargets();
        RefreshMonitors();
        UpdateHints();
        ApplyEnvChrome();
        _ = RefreshDisplayDefaultsAsync();
        if (_phoneOnlyClone || !NeedsVirtualEnvCheck())
        {
            ApplyCloneEnvReady();
            return;
        }

        RefreshUninstallPanel();
#if WINDOWS
        MttVddRepairSession.AttachProgress(_repairProgress);
        MttVddRepairSession.Changed += OnRepairSessionChanged;
#endif
        _ = BootstrapEnvAsync();
    }

    private void OnDisappearing(object? sender, EventArgs e)
    {
#if WINDOWS
        MttVddRepairSession.Changed -= OnRepairSessionChanged;
        MttVddRepairSession.DetachProgress(_repairProgress);
        // 关闭 Modal 后再刷一次主窗标题栏
        Platforms.Windows.MauiWindowChrome.RefreshAfterModal();
#endif
        // 不取消修复：后台继续安装
    }

    private void OnRepairSessionChanged()
        => MainThread.BeginInvokeOnMainThread(UpdateRepairActionButtons);

    private async Task BootstrapEnvAsync()
    {
        if (_host.IsProjectionEnvironmentRepairing)
        {
            _repairActions.IsVisible = true;
            _envHint.Text = "正在自动修复虚拟显示驱动环境，请勿重复操作…";
            _envStatus.Text = string.IsNullOrWhiteSpace(_host.ProjectionEnvironmentRepairStatus)
                ? "正在修复…"
                : _host.ProjectionEnvironmentRepairStatus;
            _envReady = false;
            UpdateRepairActionButtons();
            await AwaitRepairAsync(startIfNeeded: false);
            return;
        }

        await RefreshEnvCheckAsync();
    }

    private Task CloseAsync() => Navigation.PopModalAsync();

    private void ApplyTheme()
    {
        // 卡片用实心色板；整页仍用半透明黑遮罩（勿套自定义 WinBg）
        MauiThemeService.ApplyToDialog(this);
        var text = ColorOf("Text") ?? Color.FromArgb("#111827");
        var muted = ColorOf("Muted") ?? Color.FromArgb("#6B7280");
        var line = ColorOf("Line") ?? Color.FromArgb("#E5E7EB");
        var card = ColorOf("CardBg") ?? Colors.White;
        var subtle = ColorOf("SubtleBg") ?? Color.FromArgb("#F3F4F6");
        var winBg = ColorOf("WinBg") ?? Color.FromArgb("#F7F8FA");
        var blue = ColorOf("Blue") ?? Color.FromArgb("#2563EB");

        // 壳外全透明，不跟主题 WinBg
        BackgroundColor = Colors.Transparent;
        StylePicker(_modePicker, text, card);
        StylePicker(_monitorPicker, text, card);
        StylePicker(_targetPicker, text, card);
        StylePicker(_resolutionPicker, text, card);
        StylePicker(_scalePicker, text, card);
        StylePicker(_fpsPicker, text, card);
        StylePicker(_qualityPicker, text, card);
        foreach (var caption in _fieldCaptions)
            caption.TextColor = muted;
        _targetHint.TextColor = muted;
        _displayHint.TextColor = muted;
        _optionsHint.TextColor = muted;
        _envHint.TextColor = muted;
        _envStatus.TextColor = text;
        _uninstallStatus.TextColor = text;
        _optionsChevron.Fill = muted;
        _optionsSummary.TextColor = muted;
        _startProgress.TextColor = muted;
        // 关闭钮默认跟标题字色；悬停由 VisualState 刷成白底红（与主窗一致）
        // 控件库 Button（Border 派系）自带主题前景色，业务侧不再覆写 TextColor
        _remoteControlTitle.TextColor = text;

        _dialogShell.Card.BackgroundColor = winBg;
        _dialogShell.Card.Stroke = line;
        _dialogShell.TitleBar.BackgroundColor = winBg;
        _dialogShell.FooterBar.BackgroundColor = winBg;

        PaintCard(_setupCard, card, line, text);
        PaintCard(_optionsCard, card, line, text);
        PaintCard(_pictureCard, subtle, line, text);
        PaintCard(_featuresCard, subtle, line, text);
        _audioTitle.TextColor = text;
        _cropTitle.TextColor = text;
        _envInner.BackgroundColor = subtle;
        _envInner.Stroke = line;
        PaintPanelLabels(_envPanel, text);

        _startBtn.BackgroundColor = blue;
        _startBtn.TextColor = Colors.White;
        _repairBtn.BackgroundColor = blue;
        _repairBtn.TextColor = Colors.White;
        _recheckBtn.TextColor = text;
        _cancelBtn.TextColor = text;
        _cancelBtn.BorderColor = line;
        _cancelBtn.BorderWidth = 1;
        _uninstallBtn.TextColor = Color.FromArgb("#B91C1C");
        UpdateRepairActionButtons();
    }

    private static void StylePicker(Picker p, Color text, Color bg)
    {
        p.TextColor = text;
        p.BackgroundColor = bg;
        p.TitleColor = text;
        // 与「投影方式」一致；Minimum 防止 Win 在未选/空列表时被压成细条
        p.HeightRequest = 40;
        p.MinimumHeightRequest = 40;
        p.VerticalOptions = LayoutOptions.Fill;
    }

    private static void PaintCard(Border border, Color bg, Color line, Color text)
    {
        border.BackgroundColor = bg;
        border.Stroke = line;
        if (border.Content is VerticalStackLayout stack)
        {
            foreach (var c in stack.Children)
            {
                if (c is Label lab && lab.FontAttributes == FontAttributes.Bold)
                    lab.TextColor = text;
            }
        }
    }

    private static void PaintPanelLabels(VerticalStackLayout panel, Color text)
    {
        foreach (var c in panel.Children)
        {
            if (c is Label lab && lab.FontAttributes == FontAttributes.Bold)
                lab.TextColor = text;
        }
    }

    private Color? ColorOf(string key)
    {
        if (Resources.TryGetValue(key, out var local) && local is Color lc)
            return lc;
        if (Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c)
            return c;
        return null;
    }

    private View FieldBlock(string caption, View input, out Label captionLabel, Label? statusHint = null)
    {
        captionLabel = new Label
        {
            Text = caption,
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap
        };
        _fieldCaptions.Add(captionLabel);
        var stack = new VerticalStackLayout
        {
            Spacing = 4,
            Children = { captionLabel, input }
        };
        if (statusHint != null)
        {
            statusHint.Margin = new Thickness(0, 0, 0, 4);
            stack.Children.Add(statusHint);
        }

        return stack;
    }

    private static Border WrapCard(View inner)
    {
        var card = new Border { Style = TryGetAppStyle("DlgCard"), Content = inner };
        return card;
    }

    private static Button MakeDlgButton(string text, string styleKey)
    {
        var btn = new Button { Text = text };
        var style = TryGetAppStyle(styleKey);
        if (style != null)
            btn.Style = style;
        return btn;
    }

    private static Style? TryGetAppStyle(string key)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Style s ? s : null;

    private static Border WrapInnerCard(View inner) => new()
    {
        StrokeThickness = 1,
        Padding = new Thickness(12, 10),
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
        Content = inner
    };

    private void RefreshUninstallPanel()
        => _ = RefreshUninstallPanelAsync();

    private async Task RefreshUninstallPanelAsync()
    {
#if WINDOWS
        var show = false;
        if (!_host.IsProjectionEnvironmentRepairing)
        {
            // 环境检查通过直接显示；不通过时若已装 VDD/控制台也显示
            var installed = await Task.Run(() =>
                MttVddEnvironment.IsProductInstalled()
                || MttVddInstaller.HasAnyControlExecutable()
                || MttVddInstaller.HasInstalledControlExecutable());
            show = _envReady || installed;
        }

        _uninstallBtn.IsVisible = show;
        if (!show)
            _uninstallStatus.Text = "";
#else
        _uninstallBtn.IsVisible = false;
        await Task.CompletedTask;
#endif
    }

    private void SetOptionsExpanded(bool expanded)
    {
        _optionsExpanded = expanded;
        _optionsBody.IsVisible = expanded;
        _optionsChevron.Data = MauiIcon.Parse(expanded ? IconCodes.ChevronDown : IconCodes.ChevronRight);
        _optionsSummary.IsVisible = !expanded;
        if (!expanded)
            UpdateOptionsSummary();
    }

    private void UpdateOptionsSummary()
    {
        if (_optionsSummary == null) return;
        try
        {
            var c = ReadDisplayChoice();
            var parts = new List<string>
            {
                c.ResolutionLabel,
                c.ScaleLabel,
                $"{c.Fps} 帧",
                ProjectionDisplayPresets.JpegQualityLabel(c.JpegQuality)
            };
            if (_audioSyncCheck.IsChecked == true) parts.Add("声音同步");
            if (_remoteControlCheck.IsChecked == true) parts.Add("远程控制");
            if (_cropBlackBarsCheck.IsChecked == true) parts.Add("去黑边");
            if (_wanCheck?.IsChecked == true) parts.Add("外网");
            _optionsSummary.Text = string.Join(" · ", parts);
        }
        catch
        {
            _optionsSummary.Text = "";
        }
    }

    /// <summary>标题栏只显示短态；详情留在选项内「环境」区。异常可点进入修复。</summary>
    private void SetEnvTitleStatus(bool ready, string? hint = null, bool showRepair = false)
    {
        string text;
        if (_host.IsProjectionEnvironmentRepairing)
            text = "正在修复…";
        else if ((hint ?? "").Trim().StartsWith("正在检查", StringComparison.Ordinal))
            text = "正在检查…";
        else
            text = ready ? "环境正常" : "环境异常";

        _envTitleStatus.Text = text;
        _envTitleCanRepair = showRepair && !_host.IsProjectionEnvironmentRepairing && text == "环境异常";
        _envTitleStatus.TextColor = ready && !_host.IsProjectionEnvironmentRepairing
            ? Color.FromArgb("#059669")
            : text is "正在检查…" or "正在修复…"
                ? (ColorOf("Muted") ?? Color.FromArgb("#6B7280"))
                : Color.FromArgb("#B91C1C");
    }

    private void RefreshTargets()
    {
        _targets.Clear();
        _targetPicker.Items.Clear();
        // 主窗投影：仅电脑布局局域网电脑（不含设备管理远程/中转）
        foreach (var t in ProjectionTargets.ListForPicker(_host.Connections, null, null, includeBrowser: !_phoneOnlyClone))
        {
            _targets.Add(t);
            _targetPicker.Items.Add(t.DisplayName);
        }

        // 仅当上次选择仍在本次列表中时才预选（列表本身已排除远程/中转）
        var prefer = (_host.Settings.ScreenExtendPeer ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(prefer))
        {
            for (var i = 0; i < _targets.Count; i++)
            {
                if (_targets[i].Kind == ProjectionTargetKind.Peer
                    && string.Equals(_targets[i].Id, prefer, StringComparison.OrdinalIgnoreCase))
                {
                    _targetPicker.SelectedIndex = i;
                    UpdateHints();
                    return;
                }
            }
        }

        if (_targets.Count > 0)
            _targetPicker.SelectedIndex = 0;
        else
            _targetPicker.SelectedIndex = -1;
        UpdateHints();
    }

    /// <summary>仅「新建虚拟屏」才显示环境检查。</summary>
    private void ApplyEnvChrome()
    {
        var showEnv = !_phoneOnlyClone && NeedsVirtualEnvCheck();
        _envTitleStatus.IsVisible = showEnv;
        if (_envInner != null)
            _envInner.IsVisible = showEnv;
        if (_monitorSection != null)
            _monitorSection.IsVisible = !_phoneOnlyClone;
    }

    private bool NeedsVirtualEnvCheck()
        => !_phoneOnlyClone && ProjectionCaptureMonitor.NeedsVirtualDisplay(ReadCaptureMonitorKey());

    private void RefreshMonitors()
    {
        if (_phoneOnlyClone || _monitorPicker == null) return;
        _monitorOptions.Clear();
        _monitorPicker.Items.Clear();
        var mode = ReadMode();
#if WINDOWS
        // 扩展只建虚拟屏；物理屏归复制
        if (mode == DisplayProjectionMode.Extend)
            _monitorOptions.Add((ProjectionCaptureMonitor.VirtualNew, "新建虚拟屏（需虚拟显示驱动）"));
        else
        {
            foreach (var m in DisplayMonitorEnum.ListForCapturePicker())
                _monitorOptions.Add((m.Key, m.Label));
        }
#else
        _monitorOptions.Add((ProjectionCaptureMonitor.Primary, "本机主屏"));
#endif
        foreach (var m in _monitorOptions)
            _monitorPicker.Items.Add(m.Label);

        var prefer = ProjectionCaptureMonitor.ClampForMode(
            mode, _host.Settings.ScreenExtendCaptureMonitor);

        var idx = _monitorOptions.FindIndex(m =>
            string.Equals(m.Key, prefer, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
            idx = _monitorOptions.FindIndex(m => ProjectionCaptureMonitor.IsPrimary(m.Key));
        if (idx < 0) idx = 0;
        _monitorPicker.SelectedIndex = _monitorOptions.Count == 0 ? -1 : idx;
    }

    private string ReadCaptureMonitorKey()
    {
        if (_phoneOnlyClone) return ProjectionCaptureMonitor.Primary;
        var i = _monitorPicker.SelectedIndex;
        return i >= 0 && i < _monitorOptions.Count
            ? _monitorOptions[i].Key
            : ProjectionCaptureMonitor.Primary;
    }

    private void ApplyCloneEnvReady()
    {
        ApplyEnvChrome();
        var t = ReadTarget();
        if (t == null)
            _envReady = false;
        else if (t.Kind == ProjectionTargetKind.Peer
                 && !_host.Connections.GetPeerStatus(t.Id).Bidirectional)
            _envReady = false;
        else
            _envReady = true;
        UpdateStartEnabled();
    }

    private DisplayProjectionMode ReadMode()
    {
        if (_phoneOnlyClone) return DisplayProjectionMode.Clone;
        return _modePicker.SelectedIndex == 0 ? DisplayProjectionMode.Clone : DisplayProjectionMode.Extend;
    }

    private ProjectionTarget? ReadTarget()
    {
        var i = _targetPicker.SelectedIndex;
        return i >= 0 && i < _targets.Count ? _targets[i] : null;
    }

    private async Task RefreshDisplayDefaultsAsync()
    {
        var seq = ++_displaySeq;
        var mode = ReadMode();
        var target = ReadTarget();
        var local = _host.TryGetLocalDisplayInfo()
                    ?? new DisplayInfoPayload { Width = 1920, Height = 1080, ScalePercent = 100, RefreshHz = 60 };
        _peerDisplay = null;

        if (!_phoneOnlyClone
            && mode == DisplayProjectionMode.Extend
            && target?.Kind == ProjectionTargetKind.Peer
            && _host.Connections.GetPeerStatus(target.Id).Bidirectional)
        {
            var peerInfo = await _host.QueryPeerDisplayAsync(target.Id);
            if (seq != _displaySeq) return;
            _peerDisplay = peerInfo;
        }

        if (seq != _displaySeq) return;
        ApplyDisplayPickers(mode, local, _peerDisplay);
        UpdateDisplayHint();
    }

    private void ApplyDisplayPickers(DisplayProjectionMode mode, DisplayInfoPayload local, DisplayInfoPayload? peer)
    {
        _suppressDisplayChange = true;
        try
        {
            (ProjectionDisplaySource Source, int W, int H, int Hz)? previous = null;
            if (_displaySelectionReady
                && _resolutionPicker.SelectedIndex >= 0
                && _resolutionPicker.SelectedIndex < _resOptions.Count)
                previous = _resOptions[_resolutionPicker.SelectedIndex];

            _resOptions.Clear();
            _resolutionPicker.Items.Clear();
            _resOptions.Add((ProjectionDisplaySource.HostPrimary, local.Width, local.Height, local.RefreshHz));
            _resolutionPicker.Items.Add($"本机主屏 {local.Width}×{local.Height}");

            if (peer is { Width: > 0, Height: > 0 })
            {
                _resOptions.Add((ProjectionDisplaySource.TargetPeer, peer.Width, peer.Height, peer.RefreshHz));
                _resolutionPicker.Items.Add($"目标电脑 {peer.Width}×{peer.Height}");
            }
            else if (mode == DisplayProjectionMode.Extend && !_phoneOnlyClone)
            {
                _resOptions.Add((ProjectionDisplaySource.TargetPeer, local.Width, local.Height, local.RefreshHz));
                _resolutionPicker.Items.Add("目标电脑（连接后自动）");
            }

            foreach (var (w, h) in ProjectionDisplayPresets.Resolutions)
            {
                if ((w == local.Width && h == local.Height)
                    || (peer != null && w == peer.Width && h == peer.Height))
                    continue;
                _resOptions.Add((ProjectionDisplaySource.Custom, w, h, 60));
                _resolutionPicker.Items.Add($"{w}×{h}");
            }

            if (!SelectRememberedResolution(previous, mode))
            {
                _resolutionPicker.SelectedIndex = mode == DisplayProjectionMode.Clone ? 0
                    : (_resOptions.Count > 1 ? 1 : 0);
            }

            var scale = _host.Settings.ScreenExtendScalePercent > 0
                ? _host.Settings.ScreenExtendScalePercent
                : mode == DisplayProjectionMode.Clone
                    ? local.ScalePercent
                    : (peer?.ScalePercent > 0 ? peer.ScalePercent : local.ScalePercent);
            if (_displaySelectionReady && _scalePicker.SelectedIndex >= 0
                && _scalePicker.SelectedIndex < ProjectionDisplayPresets.ScalePercents.Count)
                scale = ProjectionDisplayPresets.ScalePercents[_scalePicker.SelectedIndex];
            scale = ProjectionDisplayPresets.ClampScale(scale);
            _displaySelectionReady = true;
            var si = ProjectionDisplayPresets.ScalePercents.ToList().IndexOf(scale);
            _scalePicker.SelectedIndex = si >= 0 ? si : 0;
        }
        finally
        {
            _suppressDisplayChange = false;
        }
    }

    private ProjectionDisplayChoice ReadDisplayChoice()
    {
        var i = _resolutionPicker.SelectedIndex;
        var scaleIdx = _scalePicker.SelectedIndex;
        var scale = scaleIdx >= 0 && scaleIdx < ProjectionDisplayPresets.ScalePercents.Count
            ? ProjectionDisplayPresets.ScalePercents[scaleIdx]
            : 100;
        var monitorKey = ReadCaptureMonitorKey();
        if (i < 0 || i >= _resOptions.Count)
        {
            var local = _host.TryGetLocalDisplayInfo();
            return new ProjectionDisplayChoice
            {
                Source = ProjectionDisplaySource.HostPrimary,
                Width = local?.Width ?? 1920,
                Height = local?.Height ?? 1080,
                ScalePercent = scale,
                RefreshHz = local?.RefreshHz ?? 60,
                CropBlackBars = _cropBlackBarsCheck.IsChecked == true,
                Fps = ReadPickerValue(ProjectionDisplayPresets.FrameRates, _fpsPicker.SelectedIndex, ProjectionDisplayPresets.DefaultFps),
                JpegQuality = ReadPickerValue(ProjectionDisplayPresets.JpegQualities, _qualityPicker.SelectedIndex, ProjectionDisplayPresets.DefaultJpegQuality),
                CaptureMonitorKey = monitorKey
            };
        }

        var opt = _resOptions[i];
        return new ProjectionDisplayChoice
        {
            Source = opt.Source,
            Width = opt.W,
            Height = opt.H,
            ScalePercent = scale,
            RefreshHz = opt.Hz > 0 ? opt.Hz : 60,
            CropBlackBars = _cropBlackBarsCheck.IsChecked == true,
            Fps = ReadPickerValue(ProjectionDisplayPresets.FrameRates, _fpsPicker.SelectedIndex, ProjectionDisplayPresets.DefaultFps),
            JpegQuality = ReadPickerValue(ProjectionDisplayPresets.JpegQualities, _qualityPicker.SelectedIndex, ProjectionDisplayPresets.DefaultJpegQuality),
            CaptureMonitorKey = monitorKey
        };
    }

    private static int ReadPickerValue(IReadOnlyList<int> values, int index, int fallback)
        => index >= 0 && index < values.Count ? values[index] : fallback;

    private static int IndexOfValue(IReadOnlyList<int> values, int value)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] == value) return i;
        }

        return 0;
    }

    private bool SelectRememberedResolution(
        (ProjectionDisplaySource Source, int W, int H, int Hz)? previous,
        DisplayProjectionMode mode)
    {
        // 扩展模式：勿默认「本机主屏」；优先目标电脑项
        if (mode == DisplayProjectionMode.Extend)
        {
            if (_displaySelectionReady && previous != null
                && previous.Value.Source != ProjectionDisplaySource.HostPrimary)
                return SelectResolution(previous.Value.Source, previous.Value.W, previous.Value.H);

            if (_displaySelectionReady)
                return false;

            var settings = _host.Settings;
            var remembered = (ProjectionDisplaySource)settings.ScreenExtendDisplaySource;
            if (remembered == ProjectionDisplaySource.HostPrimary)
                return false;
            return settings.ScreenExtendWidth > 0 && settings.ScreenExtendHeight > 0
                && SelectResolution(remembered, settings.ScreenExtendWidth, settings.ScreenExtendHeight);
        }

        if (_displaySelectionReady && previous != null)
            return SelectResolution(previous.Value.Source, previous.Value.W, previous.Value.H);

        if (_displaySelectionReady)
            return false;

        var s = _host.Settings;
        return s.ScreenExtendWidth > 0 && s.ScreenExtendHeight > 0
            && SelectResolution(
                (ProjectionDisplaySource)s.ScreenExtendDisplaySource,
                s.ScreenExtendWidth,
                s.ScreenExtendHeight);
    }

    private bool SelectResolution(ProjectionDisplaySource source, int width, int height)
    {
        var sizeMatch = -1;
        for (var i = 0; i < _resOptions.Count; i++)
        {
            var opt = _resOptions[i];
            if (opt.W != width || opt.H != height) continue;
            if (opt.Source == source)
            {
                _resolutionPicker.SelectedIndex = i;
                return true;
            }

            if (sizeMatch < 0)
                sizeMatch = i;
        }

        if (sizeMatch < 0) return false;
        _resolutionPicker.SelectedIndex = sizeMatch;
        return true;
    }

    private void RememberChoices()
    {
        if (_resolutionPicker.SelectedIndex < 0 || _fpsPicker.SelectedIndex < 0)
            return;
        var choice = ReadDisplayChoice();
        ProjectionDisplayPresets.WriteRemembered(
            _host.Settings, choice,
            _audioSyncCheck.IsChecked == true,
            _remoteControlCheck.IsChecked == true);
        _host.Settings.BrowserProjectionCloudflareWan = _wanCheck.IsChecked == true;
        _host.Settings.BrowserProjectionCloudflareMail = _wanMail.Text?.Trim() ?? "";
        _host.Settings.Save();
    }

    protected override void OnDisappearing()
    {
        RememberChoices();
        base.OnDisappearing();
    }

    private View Field(string caption, View input)
    {
        var label = new Label { Text = caption, FontSize = 12 };
        _fieldCaptions.Add(label);
        return new VerticalStackLayout
        {
            Spacing = 4,
            Children = { label, input }
        };
    }

    private void UpdateDisplayHint()
    {
        var mode = ReadMode();
        var c = ReadDisplayChoice();
        var rate = $"{c.Fps} 帧 · {ProjectionDisplayPresets.JpegQualityLabel(c.JpegQuality)}";
        var monitor = _monitorPicker.SelectedIndex >= 0 && _monitorPicker.SelectedIndex < _monitorOptions.Count
            ? _monitorOptions[_monitorPicker.SelectedIndex].Label
            : "所选屏幕";
        if (mode == DisplayProjectionMode.Clone)
        {
            _displayHint.Text = _phoneOnlyClone
                ? $"复制本机画面。{c.ResolutionLabel} · {c.ScaleLabel} · {rate}。"
                : $"复制采集「{monitor}」。{c.ResolutionLabel} · {c.ScaleLabel} · {rate}。";
        }
        else
            _displayHint.Text =
                $"扩展只采虚拟屏推流；有真屏时不切 Win+P。{c.ResolutionLabel} · {c.ScaleLabel} · {rate}。";
        UpdateOptionsSummary();
    }

    private void UpdateHints()
    {
        var mode = ReadMode();
        if (_modeCaption != null)
        {
            _modeCaption.Text = _phoneOnlyClone
                ? "投影方式 - 手机端仅支持复制投影"
                : DisplayProjectionModeInfo.LabeledDescription("投影方式", mode);
        }

        if (_monitorCaption != null)
        {
            _monitorCaption.Text = mode == DisplayProjectionMode.Extend
                ? "采集显示器 - 扩展仅新建虚拟屏（不改真屏拓扑；物理屏请用复制）"
                : "采集显示器 - 选择要镜像的本机屏幕";
        }

        if (_targetCaption != null)
        {
            _targetCaption.Text = mode == DisplayProjectionMode.Extend
                ? "目标电脑 - 只把虚拟屏画面推到该电脑"
                : "目标电脑 - 将所选本机屏幕画面推到该电脑";
        }

        var t = ReadTarget();
        string? warn = null;
        if (t == null)
        {
            warn = _targets.Count == 0
                ? "暂无布局内电脑。请先把局域网电脑加入「电脑布局」并连通（远程/中转请用设备管理投影）。"
                : "请选择目标电脑。";
        }
        else if (t.Kind == ProjectionTargetKind.Browser)
            warn = "浏览器打开本机观看地址后，须先输入安全密码才能看桌面。";
        else if (t.Kind == ProjectionTargetKind.Peer
                 && !_host.Connections.GetPeerStatus(t.Id).Bidirectional)
            warn = "该电脑尚未连通，请等待连接后再投影。";

        _targetHint.Text = warn ?? "";
        _targetHint.IsVisible = !string.IsNullOrEmpty(warn);
        if (_wanRow != null)
        {
            var browser = !_phoneOnlyClone && t?.Kind == ProjectionTargetKind.Browser;
            _wanRow.IsVisible = browser;
            _wanMail.IsVisible = browser && _wanCheck.IsChecked == true;
            _wanHint.IsVisible = browser;
        }
        UpdateDisplayHint();
    }

    private void UpdateStartEnabled()
    {
        var t = ReadTarget();
        var hasTarget = t != null;
        var peerReady = t is not { Kind: ProjectionTargetKind.Peer }
                        || _host.Connections.GetPeerStatus(t.Id).Bidirectional;
        if (_phoneOnlyClone || !NeedsVirtualEnvCheck())
        {
            _startBtn.IsEnabled = !_busy && hasTarget && peerReady;
        }
        else
        {
            _startBtn.IsEnabled = !_busy && _envReady && hasTarget && peerReady
                                 && !_host.IsProjectionEnvironmentRepairing;
        }

        _startBtn.Opacity = _startBtn.IsEnabled ? 1 : 0.5;
    }

    private void UpdateRepairActionButtons()
    {
        var repairing = _host.IsProjectionEnvironmentRepairing || _awaitingRepair;
        _repairBtn.IsEnabled = !repairing && !_busy;
        _recheckBtn.IsEnabled = !repairing && !_busy;
        _uninstallBtn.IsEnabled = !repairing && !_busy;
        _repairBtn.Opacity = _repairBtn.IsEnabled ? 1 : 0.5;
        _recheckBtn.Opacity = _recheckBtn.IsEnabled ? 1 : 0.5;
        UpdateStartEnabled();
    }

    private void SetEnvUi(string hint, bool ready, bool showRepair, string? status = null)
    {
        _envReady = ready;
        _envHint.Text = hint;
        if (status != null || !_host.IsProjectionEnvironmentRepairing)
            _envStatus.Text = status ?? "";
        var show = showRepair || _host.IsProjectionEnvironmentRepairing;
        _repairActions.IsVisible = show;
        SetEnvTitleStatus(ready, hint, show);
        if (show && !_optionsExpanded)
            SetOptionsExpanded(true);
        UpdateRepairActionButtons();
        RefreshUninstallPanel();
    }

    private async Task RefreshEnvCheckAsync()
    {
        if (_host.IsProjectionEnvironmentRepairing)
        {
            _repairActions.IsVisible = true;
            var s = string.IsNullOrWhiteSpace(_host.ProjectionEnvironmentRepairStatus)
                ? "正在修复…"
                : _host.ProjectionEnvironmentRepairStatus;
            _envStatus.Text = s;
            SetEnvTitleStatus(ready: false, hint: "正在修复…");
            if (!_optionsExpanded)
                SetOptionsExpanded(true);
            UpdateRepairActionButtons();
            return;
        }

        var seq = ++_envSeq;
        SetEnvUi("正在检查环境…", ready: false, showRepair: false);

        var mode = ReadMode();
        var t = ReadTarget();

        if (mode == DisplayProjectionMode.Clone)
        {
            if (seq != _envSeq) return;
            ApplyCloneEnvReady();
            return;
        }

        if (t == null)
        {
            if (seq != _envSeq) return;
            SetEnvUi("请选择电脑布局中的目标电脑。", false, false);
            return;
        }

        if (t.Kind == ProjectionTargetKind.Peer
            && !_host.Connections.GetPeerStatus(t.Id).Bidirectional)
        {
            if (seq != _envSeq) return;
            SetEnvUi($"「{t.DisplayName}」尚未连通，无法投影。", false, false);
            return;
        }

#if WINDOWS
        var (ready, detail) = await MttVddEnvironment.CheckExtendReadyAsync();
        if (seq != _envSeq) return;
        if (ready)
        {
            SetEnvUi(detail + "。环境检查已通过。", true, false);
            return;
        }

        SetEnvUi(
            detail + "。可自动安装（离线 VddOffline 优先，其次 winget）。",
            false,
            showRepair: true);
#else
        if (seq != _envSeq) return;
        SetEnvUi("当前平台不支持发起投影；请在 Windows 主机操作。", false, false);
        await Task.CompletedTask;
#endif
    }

    private async Task AwaitRepairAsync(bool startIfNeeded)
    {
        if (_awaitingRepair) return;
        _awaitingRepair = true;
        UpdateRepairActionButtons();
        try
        {
            if (startIfNeeded)
                _envStatus.Text = "正在修复…";
            var (_, msg) = await _host.RepairProjectionEnvironmentAsync(_repairProgress);
            _envStatus.Text = msg;
            RefreshUninstallPanel();
            await RefreshEnvCheckAsync();
        }
        finally
        {
            _awaitingRepair = false;
            UpdateRepairActionButtons();
            RefreshUninstallPanel();
        }
    }

    private async Task OnStartAsync()
    {
        if (_busy || !_envReady || _host.IsProjectionEnvironmentRepairing) return;
        _busy = true;
        _startProgress.Text = "";
        UpdateRepairActionButtons();
        try
        {
            RememberChoices();
            var result = await _host.StartProjectionAsync(
                ReadTarget(), ReadMode(), ReadDisplayChoice(),
                _audioSyncCheck.IsChecked == true,
                _remoteControlCheck.IsChecked == true,
                _startProgressReport);
            if (result.NeedEnvironmentRepair)
            {
                _startProgress.Text = "失败：需要修复环境";
                SetEnvUi(result.Message ?? "需要安装虚拟显示驱动", false, true, "请点击「自动修复环境」");
                return;
            }

            if (!result.Ok)
            {
                _startProgress.Text = "失败：" + (result.Message ?? "投影失败");
                await DisplayAlertAsync("投影", result.Message ?? "投影失败", "确定");
                return;
            }

#if WINDOWS
            Platforms.Windows.MauiProjectionTitleBar.SetProjecting(true);
#endif
            if (result.BrowserUrls is { Count: > 0 })
            {
                var urlsPage = new BrowserProjectionResultPage(_host.Settings);
                await Navigation.PushModalAsync(urlsPage);
                await urlsPage.WaitClosedAsync();
            }
            else if (!string.IsNullOrWhiteSpace(result.Message))
                await DisplayAlertAsync("投影", result.Message, "确定");
            await Navigation.PopModalAsync();
        }
        finally
        {
            _busy = false;
            UpdateRepairActionButtons();
        }
    }

    private async Task OnRepairAsync()
    {
#if WINDOWS
        if (_busy || _host.IsProjectionEnvironmentRepairing || _awaitingRepair) return;
        _repairActions.IsVisible = true;
        await AwaitRepairAsync(startIfNeeded: true);
#else
        await DisplayAlertAsync("投影", "仅 Windows 主机支持环境修复", "确定");
#endif
    }

    private async Task OnUninstallAsync()
    {
#if WINDOWS
        if (_busy || _host.IsProjectionEnvironmentRepairing) return;
        var confirm = await DisplayAlertAsync(
            "卸载虚拟显示驱动",
            "将卸载本程序安装的 Virtual Display Driver，并尽量清理相关程序与数据。是否继续？",
            "卸载",
            "取消");
        if (!confirm) return;

        _busy = true;
        UpdateRepairActionButtons();
        _uninstallStatus.Text = "正在卸载…";
        try
        {
            var progress = new Progress<string>(s => MainThread.BeginInvokeOnMainThread(() => _uninstallStatus.Text = s));
            var (ok, msg) = await _host.UninstallProjectionEnvironmentAsync(progress);
            _uninstallStatus.Text = msg;
            if (!ok)
                await DisplayAlertAsync("卸载", msg, "确定");
            RefreshUninstallPanel();
            await RefreshEnvCheckAsync();
        }
        finally
        {
            _busy = false;
            UpdateRepairActionButtons();
            RefreshUninstallPanel();
        }
#else
        await DisplayAlertAsync("投影", "仅 Windows 主机支持", "确定");
#endif
    }
}

