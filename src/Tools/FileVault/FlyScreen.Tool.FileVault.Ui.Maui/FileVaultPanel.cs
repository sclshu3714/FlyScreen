using System.Collections.ObjectModel;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services.Tools;
using FlyScreen.Tool.FileVault.Store;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Theme;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;
using IoPath = System.IO.Path;

namespace FlyScreen.Tool.FileVault.Ui.Maui;

public sealed class FileVaultPanel : ContentView
{
    private readonly IFileVaultService? _service;
    private readonly ObservableCollection<EntryRow> _rows = new();
    private readonly Label _status = new() { FontSize = 12 };
    private Border _newFolderBtn = new();
    private Border _addFileBtn = new();
    private Border _addFolderBtn = new();
    private Border _deleteBtn = new();
    private readonly FlyPathBreadcrumbBar _pathBar = new();
    private readonly CollectionView _list;
    private readonly FlexLayout _iconFlex = new()
    {
        Direction = FlexDirection.Row,
        Wrap = FlexWrap.Wrap,
        AlignItems = FlexAlignItems.Start,
        JustifyContent = FlexJustify.Start,
        Padding = new Thickness(8)
    };
    private readonly ScrollView _iconScroll = new() { IsVisible = false };
    private readonly Border _explorerHost;
    private readonly Border _gateHost;
    private readonly Border _gateCard;
    private readonly Grid _root = new();
    private Border? _ctxMenu;
    private BoxView? _ctxScrim;
    private View? _titleDrag;
    private View? _captionTabs;
    private bool _captionMounted;
    private readonly VaultWindowDrop _fileDrop = new();
    private readonly VaultSortState _sort = new();
    private readonly VaultViewState _view = new();
    private readonly List<EntryRow> _selected = new();
    private EntryRow? _anchorRow;
    private readonly List<(EntryRow Row, Border Host, CheckBox? Check)> _rowViews = new();
    private bool _syncingChecks;
    private readonly Grid _listHeader = new() { Padding = new Thickness(10, 0, 10, 0), HeightRequest = 30 };
    private readonly CheckBox _headerCheck = new() { VerticalOptions = LayoutOptions.Center, Scale = 0.85, IsVisible = false };
    private readonly Grid _listHost = new();
    private readonly Grid _explorerShell = new();
    private readonly VerticalStackLayout _navList = new() { Spacing = 0, Padding = new Thickness(4) };
    private readonly Border _navPane = new();
    private readonly VerticalStackLayout _sideBody = new() { Spacing = 8, Padding = new Thickness(12) };
    private readonly Border _sidePane = new();
    private readonly Label _sideTitle = new() { FontSize = 14, FontAttributes = FontAttributes.Bold };
    private readonly ContentView _sideIcon = new() { HorizontalOptions = LayoutOptions.Center };
    private readonly Label _sideMeta = new() { FontSize = 12 };

    /// <summary>标题栏拖拽区（Maui-Win SetTitleBar）。嵌入系统标题栏时为空，由系统拖窗。</summary>
    public View? TitleDragRegion => _titleDrag;
    private readonly Label _gateTitle = new() { FontSize = 20, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label _gateHint = new() { FontSize = 13, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label _gateRequirements = new()
    {
        FontSize = 12,
        HorizontalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.WordWrap,
        IsVisible = false
    };
    private readonly SecurePasswordBox _gatePassword = new() { HeightRequest = 40 };
    private readonly SecurePasswordBox _gateConfirm = new() { HeightRequest = 40 };
    private readonly VerticalStackLayout _gateStrengthHost = new() { Spacing = 6, IsVisible = false };
    private readonly BoxView _gateStrengthWeakFill = new() { Color = Color.FromArgb("#EF4444"), HorizontalOptions = LayoutOptions.Start, WidthRequest = 0 };
    private readonly BoxView _gateStrengthMediumFill = new() { Color = Color.FromArgb("#F59E0B"), HorizontalOptions = LayoutOptions.Start, WidthRequest = 0 };
    private readonly BoxView _gateStrengthStrongFill = new() { Color = Color.FromArgb("#22C55E"), HorizontalOptions = LayoutOptions.Start, WidthRequest = 0 };
    private readonly Border _gateStrengthWeakTrack = new();
    private readonly Border _gateStrengthMediumTrack = new();
    private readonly Border _gateStrengthStrongTrack = new();
    private readonly Label _gateStrengthWeakLabel = new() { FontSize = 11, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label _gateStrengthMediumLabel = new() { FontSize = 11, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Label _gateStrengthStrongLabel = new() { FontSize = 11, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Button _gateAction = new();
    private readonly Button _gateRecovery = new() { IsVisible = false };
    private readonly Label _gateError = new() { FontSize = 12, TextColor = Color.FromArgb("#EF4444"), HorizontalTextAlignment = TextAlignment.Center };
    private readonly Stack<string?> _backStack = new();
    private readonly Stack<string?> _forwardStack = new();
    private bool _navHistorySuppress;
    private bool _gateNeedsConfirm;
    private bool _forcingLock;
    private bool _entered;
    private readonly Entry _searchBox = new()
    {
        FontSize = 13,
        BackgroundColor = Colors.Transparent,
        VerticalOptions = LayoutOptions.Center
    };
    private readonly Border _searchHost = new();
    private readonly List<EntryRow> _allRows = new();
    private Action? _sessionChangedHandler;
    private Action<VaultProgress>? _progressChangedHandler;
    private bool _unloaded;

    public Action<string>? StatusReporter { get; set; }

    public FileVaultPanel()
    {
        VerticalOptions = LayoutOptions.Fill;
        HorizontalOptions = LayoutOptions.Fill;
        _service = ToolService.Instance.GetToolService<IFileVaultService>();
        _service?.EnsureDefaultRoot();
        Loaded += async (_, _) =>
        {
            ApplyTheme();
            AttachFileDrop();
            await EnterRequirePasswordAsync();
        };
        Unloaded += OnUnloaded;

        _pathBar.SetNavTips(
            Loc.T("Tool.FileVault.Back"),
            Loc.T("Tool.FileVault.Forward"),
            Loc.T("Tool.FileVault.Up"),
            Loc.T("Tool.FileVault.Refresh"));
        _pathBar.SegmentClicked += (_, e) => NavigateRecording(() => _service?.NavigateTo(e.Item.Id));
        _pathBar.PathCommitted += (_, e) => NavigateRecording(() => _service?.TryNavigatePath(e.Path));
        _pathBar.BackClicked += (_, _) => GoHistory(_backStack, _forwardStack);
        _pathBar.ForwardClicked += (_, _) => GoHistory(_forwardStack, _backStack);
        _pathBar.UpClicked += (_, _) => NavigateRecording(() => _service?.NavigateUp());
        _pathBar.RefreshClicked += (_, _) => Refresh();
        _pathBar.SiblingProvider = parentId =>
        {
            if (_service == null) return Array.Empty<UiPathBreadcrumbItem>();
            return _service.ListFolders(parentId)
                .Select(f => new UiPathBreadcrumbItem { Id = f.Id, Title = f.Name, ParentId = f.ParentId })
                .ToList();
        };
        _searchBox.Placeholder = Loc.T("Tool.FileVault.SearchIn");
        _searchBox.TextChanged += (_, _) => ApplySearchFilter();
        var searchBtn = new Button
        {
            WidthRequest = 32,
            HeightRequest = 28,
            Padding = 0,
            Margin = new Thickness(0, 0, 2, 0),
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            VerticalOptions = LayoutOptions.Center
        };
        MauiIconImage.ApplyToButton(searchBtn, IconCodes.Search, TryMuted() ?? Colors.Gray, 14);
        ToolTipProperties.SetText(searchBtn, Loc.T("Tool.FileVault.SearchIn"));
        searchBtn.Clicked += (_, _) =>
        {
            _searchBox.Focus();
            ApplySearchFilter();
        };
        _searchHost.HeightRequest = 32;
        _searchHost.StrokeThickness = 1;
        _searchHost.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 };
        _searchHost.Padding = new Thickness(4, 0, 2, 0);
        _searchHost.Content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star),
                new(GridLength.Auto)
            },
            Children =
            {
                _searchBox,
                PlaceCol(searchBtn, 1)
            }
        };

        _list = new CollectionView
        {
            ItemsSource = _rows,
            SelectionMode = SelectionMode.None,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Colors.Transparent,
            EmptyView = new Label
            {
                Text = Loc.T("Tool.FileVault.Empty"),
                Margin = new Thickness(12, 24),
                HorizontalOptions = LayoutOptions.Center,
                TextColor = TryMuted()
            }
        };
        _list.SelectionChanged += (_, _) => UpdateSidePane();
        _iconScroll.Content = _iconFlex;
        ApplyListTemplate();

        _navPane.StrokeThickness = 0;
        _navPane.WidthRequest = 180;
        _navPane.IsVisible = false;
        _navPane.Content = new ScrollView { Content = _navList };
        _sidePane.StrokeThickness = 0;
        _sidePane.WidthRequest = 220;
        _sidePane.IsVisible = false;
        _sidePane.Content = new ScrollView { Content = _sideBody };
        _sideBody.Children.Add(_sideIcon);
        _sideBody.Children.Add(_sideTitle);
        _sideBody.Children.Add(_sideMeta);
        _sideMeta.TextColor = TryMuted();
        _explorerShell.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(GridLength.Auto),
            new(GridLength.Star),
            new(GridLength.Auto)
        };
        _explorerShell.Children.Add(_navPane);
        _listHost.RowDefinitions = new RowDefinitionCollection { new(GridLength.Auto), new(GridLength.Star) };
        _listHost.Children.Add(_listHeader);
        Grid.SetRow(_list, 1);
        _listHost.Children.Add(_list);
        Grid.SetColumn(_listHost, 1);
        _explorerShell.Children.Add(_listHost);
        Grid.SetColumn(_iconScroll, 1);
        _explorerShell.Children.Add(_iconScroll);
        Grid.SetColumn(_sidePane, 2);
        _explorerShell.Children.Add(_sidePane);

        _explorerHost = new Border
        {
            Margin = new Thickness(8, 0),
            Stroke = TryLine(),
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 },
            Content = _explorerShell,
            VerticalOptions = LayoutOptions.Fill
        };
        // 右键：Win11 样式菜单（顶栏剪切/复制/重命名/删除）
        var rightClick = new TapGestureRecognizer { Buttons = ButtonsMask.Secondary };
        rightClick.Tapped += (_, e) =>
        {
            try
            {
                var pos = e.GetPosition(_root) ?? new Point(80, 120);
                ShowWin11ContextMenu(pos);
            }
            catch (Exception ex) { _ = Alert(ex.Message); }
        };
        _explorerHost.GestureRecognizers.Add(rightClick);
        _list.GestureRecognizers.Add(rightClick);
        _iconScroll.GestureRecognizers.Add(rightClick);

        _gatePassword.Placeholder = Loc.T("Tool.FileVault.PasswordPlaceholder");
        _gateConfirm.Placeholder = Loc.T("Tool.FileVault.ConfirmPlaceholder");
        _gatePassword.ShowPasswordTip = Loc.T("Sec.ShowPassword");
        _gatePassword.HidePasswordTip = Loc.T("Sec.HidePassword");
        _gateConfirm.ShowPasswordTip = Loc.T("Sec.ShowPassword");
        _gateConfirm.HidePasswordTip = Loc.T("Sec.HidePassword");
        _gateRequirements.Text = Loc.T("Tool.FileVault.PasswordRequirements");
        _gateStrengthWeakLabel.Text = Loc.T("Tool.FileVault.StrengthWeak");
        _gateStrengthMediumLabel.Text = Loc.T("Tool.FileVault.StrengthMedium");
        _gateStrengthStrongLabel.Text = Loc.T("Tool.FileVault.StrengthStrong");
        BuildGateStrengthMeter();
        _gatePassword.PasswordChanged += (_, _) => UpdateGateStrength();
        _gateConfirm.PasswordChanged += (_, _) => UpdateGateStrength();
        StylePrimary(_gateAction);
        _gateAction.Clicked += async (_, _) =>
        {
            try { await GateActionAsync(); }
            catch (Exception ex)
            {
                _gateError.Text = ex.Message;
                if (_service?.CanOfferRecovery == true)
                {
                    _gateRecovery.Text = Loc.T("Tool.FileVault.UseRecoveryKey");
                    _gateRecovery.IsVisible = true;
                }
            }
        };
        _gateRecovery.Clicked += async (_, _) =>
        {
            try { await GateRecoveryAsync(); }
            catch (Exception ex) { _gateError.Text = ex.Message; }
        };
        _gateCard = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(28, 28, 28, 24),
            MaximumWidthRequest = 400,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    _gateTitle, _gateHint, _gateRequirements, _gatePassword, _gateConfirm,
                    _gateStrengthHost, _gateAction, _gateRecovery, _gateError
                }
            }
        };
        _gateHost = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            IsVisible = false,
            Content = _gateCard
        };

        void CloseVault()
        {
            try
            {
                _ = ToolService.Instance.Ui.RequestAsync(ToolIds.FileVault, Module.UiCloseWindow, null);
            }
            catch { /* ignore */ }
        }

        Window? HostWindow() =>
            Window
            ?? Application.Current?.Windows.FirstOrDefault(w =>
                w.Page is ContentPage cp && ReferenceEquals(cp.Content, this));

        var embedInCaption = OperatingSystem.IsWindows();
        var (tabBar, drag) = VaultExplorerChrome.BuildTitleTabBar(
            onCloseWindow: CloseVault,
            onMinimize: () =>
            {
                var w = HostWindow();
                if (w != null) FileVaultMauiTitleChrome.Minimize(w);
            },
            onToggleMaximize: () =>
            {
                var w = HostWindow();
                if (w != null) FileVaultMauiTitleChrome.ToggleMaximize(w);
            },
            isMaximized: () =>
            {
                var w = HostWindow();
                return w != null && FileVaultMauiTitleChrome.IsMaximized(w);
            },
            embedInCaption: embedInCaption);
        if (embedInCaption)
            _captionTabs = tabBar;
        else
            _titleDrag = drag;

        var navRow = new Grid
        {
            Margin = new Thickness(8, 4, 8, 4),
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star),
                new(new GridLength(240))
            },
            Children =
            {
                _pathBar,
                PlaceCol(_searchHost, 1)
            }
        };

        var cmdBar = VaultExplorerChrome.BuildCommandBar(
            entry => Safe(() => CreateNewAsync(entry)),
            () => Safe(ImportFileAsync),
            () => Safe(ImportFolderAsync),
            () => Safe(DeleteAsync),
            async () => ShowWin11ContextMenu(new Point(120, 140)),
            anchor => ShowSortMenu(anchor),
            anchor => ShowViewMenu(anchor),
            out _newFolderBtn,
            out _addFileBtn,
            out _addFolderBtn,
            out _deleteBtn);

        var statusBar = new Border
        {
            Padding = new Thickness(12, 6),
            Content = _status
        };

        if (embedInCaption)
        {
            // Tab 进系统标题栏，页面从导航行开始。锁定闸门不盖标题栏。
            _root.RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Auto),
                new(GridLength.Star),
                new(GridLength.Auto)
            };
            _root.Children.Add(Place(navRow, 0));
            _root.Children.Add(Place(cmdBar, 1));
            _root.Children.Add(Place(_explorerHost, 2));
            _root.Children.Add(Place(statusBar, 3));
            _root.Children.Add(Place(_gateHost, 0));
            Grid.SetRowSpan(_gateHost, 4);
        }
        else
        {
            _root.RowDefinitions = new RowDefinitionCollection
            {
                new(GridLength.Auto),
                new(GridLength.Auto),
                new(GridLength.Auto),
                new(GridLength.Star),
                new(GridLength.Auto)
            };
            _root.Children.Add(tabBar);
            _root.Children.Add(Place(navRow, 1));
            _root.Children.Add(Place(cmdBar, 2));
            _root.Children.Add(Place(_explorerHost, 3));
            _root.Children.Add(Place(statusBar, 4));
            _root.Children.Add(Place(_gateHost, 1));
            Grid.SetRowSpan(_gateHost, 4);
        }
        Content = _root;

        if (_service != null)
        {
            _sessionChangedHandler = () => MainThread.BeginInvokeOnMainThread(Refresh);
            _progressChangedHandler = p => MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_unloaded) return;
                _status.Text = $"{p.Phase} {p.CurrentName} {p.Done}/{p.Total}";
                StatusReporter?.Invoke(_status.Text);
            });
            _service.SessionChanged += _sessionChangedHandler;
            _service.ProgressChanged += _progressChangedHandler;
        }
        ApplyTheme();
        Refresh();
    }

    /// <summary>把 Tab 放进窗口标题栏，替换浅色默认标题条。</summary>
    public void MountCaptionTabs(Window window)
    {
        if (_captionTabs == null || _captionMounted)
            return;
        _captionMounted = true;
        AttachFileDrop(window);
        window.TitleBar = new TitleBar
        {
            LeadingContent = _captionTabs,
            BackgroundColor = BackgroundColor,
            IsVisible = true
        };
    }

    public void ApplyTheme()
    {
        try
        {
            // 宿主 ApplyWindowTheme 会写 Page.Resources；此处再落 ForDialog 到本控件，避免独立窗缺色
            var colors = ThemePalette.ToColorMap(ThemePalette.ForDialog(ThemeService.Current));
            foreach (var (key, hex) in colors)
                Resources[key] = Color.FromArgb(hex);

            BackgroundColor = Color.FromArgb(colors["WinBg"]);
            if (Window?.TitleBar is TitleBar caption)
                caption.BackgroundColor = BackgroundColor;
            _explorerHost.BackgroundColor = Color.FromArgb(colors["CardBg"]);
            _explorerHost.Stroke = Color.FromArgb(colors["Line"]);
            _gateHost.BackgroundColor = Colors.Transparent;
            _gateCard.BackgroundColor = Color.FromArgb(colors["CardBg"]);
            _gateCard.Stroke = Color.FromArgb(colors["Line"]);
            _searchHost.Stroke = Color.FromArgb(colors["Line"]);
            _searchHost.BackgroundColor = Color.FromArgb(colors["CardBg"]);
            _searchBox.TextColor = Color.FromArgb(colors["Text"]);
            _searchBox.PlaceholderColor = Color.FromArgb(colors["Muted"]);
            _gateTitle.TextColor = Color.FromArgb(colors["Text"]);
            _gateHint.TextColor = Color.FromArgb(colors["Muted"]);
            _gateRequirements.TextColor = Color.FromArgb(colors["Muted"]);
            _gateStrengthWeakLabel.TextColor = Color.FromArgb(colors["Muted"]);
            _gateStrengthMediumLabel.TextColor = Color.FromArgb(colors["Muted"]);
            _gateStrengthStrongLabel.TextColor = Color.FromArgb(colors["Muted"]);
            _status.TextColor = Color.FromArgb(colors["Muted"]);
            // 控件库 PasswordBox 自动跟随 Application.Resources / Page.Resources 主题色
        }
        catch
        {
            // ignore
        }
    }

    private static View Sep() => new BoxView
    {
        WidthRequest = 1,
        HeightRequest = 28,
        Color = TryLine(),
        VerticalOptions = LayoutOptions.Center,
        Margin = new Thickness(6, 0)
    };

    private void DismissContextMenu()
    {
        if (_ctxScrim != null) { _root.Children.Remove(_ctxScrim); _ctxScrim = null; }
        if (_ctxMenu != null) { _root.Children.Remove(_ctxMenu); _ctxMenu = null; }
    }

    private void ShowWin11ContextMenu(Point at)
    {
        DismissContextMenu();
        var unlocked = _service?.IsUnlocked == true;
        var hasSel = _selected.Count > 0;
        var row = CurrentRow;

        _ctxScrim = new BoxView { Color = Colors.Transparent };
        var scrimTap = new TapGestureRecognizer();
        scrimTap.Tapped += (_, _) => DismissContextMenu();
        _ctxScrim.GestureRecognizers.Add(scrimTap);
        var span = Math.Max(1, _root.RowDefinitions.Count);
        Grid.SetRowSpan(_ctxScrim, span);
        _ctxScrim.ZIndex = 40;
        _root.Children.Add(_ctxScrim);

        _ctxMenu = VaultExplorerChrome.BuildWin11ContextMenu(
            hasSel,
            unlocked,
            async () => await Safe(OpenSelectedAsync),
            async () => await Safe(DeleteAsync),
            async () => await Safe(ImportFileAsync),
            async () => await Safe(ImportFolderAsync),
            async () => await Safe(ImportBackupAsync),
            async () => await Safe(() => ExportSelectedAsync(false)),
            async () => await Safe(() => ExportSelectedAsync(true)),
            async () => await Safe(ExportBackupAsync),
            async () => await Safe(EditIdleLockAsync),
            () => { StageClipboard(cut: true); return Task.CompletedTask; },
            () => { StageClipboard(cut: false); return Task.CompletedTask; },
            async () => await Safe(RenameAsync),
            async () => await Safe(PasteAsync),
            _service?.HasClipboard == true,
            DismissContextMenu);

        var x = Math.Max(8, Math.Min(at.X, Math.Max(8, _root.Width - 290)));
        var y = Math.Max(8, Math.Min(at.Y, Math.Max(8, _root.Height - 460)));
        _ctxMenu.Margin = new Thickness(x, y, 0, 0);
        _ctxMenu.HorizontalOptions = LayoutOptions.Start;
        _ctxMenu.VerticalOptions = LayoutOptions.Start;
        _ctxMenu.ZIndex = 41;
        Grid.SetRowSpan(_ctxMenu, span);
        _root.Children.Add(_ctxMenu);
    }

    private async Task Safe(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { await Alert(ex.Message); }
    }

    private async Task EnterRequirePasswordAsync()
    {
        if (_service == null || _forcingLock) return;
        _entered = true;
        _forcingLock = true;
        try
        {
            if (_service.IsUnlocked) await _service.LockAsync();
            else Refresh();
        }
        catch { Refresh(); }
        finally { _forcingLock = false; }
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        // 服务是单例、生命周期长于本面板；窗关闭后必须退订，避免后台事件把 Refresh
        // 排到已释放的 UI/DI 上下文，触发 ObjectDisposedException。
        _unloaded = true;
        _fileDrop.Detach();
        if (_service != null)
        {
            if (_sessionChangedHandler != null) _service.SessionChanged -= _sessionChangedHandler;
            if (_progressChangedHandler != null) _service.ProgressChanged -= _progressChangedHandler;
        }
        _ = LeaveLockAsync();
    }

    private async Task LeaveLockAsync()
    {
        if (_service == null || !_entered || _forcingLock) return;
        _entered = false;
        _forcingLock = true;
        try
        {
            if (_service.IsUnlocked) await _service.LockAsync();
        }
        catch { /* ignore */ }
        finally { _forcingLock = false; }
    }

    private void StyleCmdBtn(Border b, string glyph, string label, string tip, Func<Task> onClick)
    {
        b.StrokeThickness = 0;
        b.BackgroundColor = Colors.Transparent;
        b.Padding = new Thickness(8, 4);
        b.MinimumHeightRequest = 32;
        b.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 };
        b.Content = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new Label { Text = glyph, FontSize = 14, VerticalOptions = LayoutOptions.Center, TextColor = TryText() },
                new Label { Text = label, FontSize = 12, VerticalOptions = LayoutOptions.Center, TextColor = TryText() }
            }
        };
        ToolTipProperties.SetText(b, tip);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            if (b.Opacity < 0.9) return;
            try { await onClick(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { await Alert(ex.Message); }
        };
        b.GestureRecognizers.Add(tap);
    }

    private static void SetCmdEnabled(Border b, bool enabled)
    {
        b.Opacity = enabled ? 1 : 0.38;
        b.InputTransparent = !enabled;
    }

    private void StylePrimary(Button b)
    {
        b.BackgroundColor = Color.FromArgb("#2563EB");
        b.TextColor = Colors.White;
        b.CornerRadius = 4;
        b.Padding = new Thickness(16, 8);
        b.FontSize = 13;
    }

    private static Color TryText() =>
        Application.Current?.Resources.TryGetValue("Text", out var v) == true && v is Color c ? c : Color.FromArgb("#111827");

    private static Color TryMuted() =>
        Application.Current?.Resources.TryGetValue("Muted", out var v) == true && v is Color c ? c : Color.FromArgb("#6B7280");

    private static Color TryLine() =>
        Application.Current?.Resources.TryGetValue("Line", out var v) == true && v is Color c ? c : Color.FromArgb("#E5E7EB");

    private static View Place(View view, int row) { Grid.SetRow(view, row); return view; }
    private static View PlaceCol(View view, int col) { Grid.SetColumn(view, col); return view; }

    private void NavigateRecording(Action? navigate)
    {
        if (_service == null || navigate == null) return;
        if (!_navHistorySuppress)
        {
            _backStack.Push(_service.CurrentFolderId);
            _forwardStack.Clear();
        }
        navigate();
        Refresh();
    }

    private void GoHistory(Stack<string?> from, Stack<string?> to)
    {
        if (_service == null || from.Count == 0) return;
        to.Push(_service.CurrentFolderId);
        _navHistorySuppress = true;
        _service.NavigateTo(from.Pop());
        _navHistorySuppress = false;
        Refresh();
    }

    private void Refresh()
    {
        if (_unloaded) return;
        _selected.Clear();
        _anchorRow = null;
        if (_service == null)
        {
            _status.Text = Loc.T("Tool.FileVault.NotReady");
            ShowGate(Loc.T("Tool.FileVault.NotReady"), Loc.T("Tool.FileVault.NotReady"), false, false);
            return;
        }

        var root = _service.EnsureDefaultRoot();
        var unlocked = _service.IsUnlocked;
        SetCmdEnabled(_newFolderBtn, unlocked);
        SetCmdEnabled(_addFileBtn, unlocked);
        SetCmdEnabled(_addFolderBtn, unlocked);
        SetCmdEnabled(_deleteBtn, unlocked);
        _pathBar.IsEnabled = unlocked;
        _searchBox.IsEnabled = unlocked;

        if (!unlocked)
        {
            _rows.Clear();
            _allRows.Clear();
            _pathBar.SetItems([]);
            _pathBar.SetNavState(false, false, false);
            _status.Text = string.Format(Loc.T("Tool.FileVault.StatusRoot"), root);
            _gatePassword.Password = "";
            _gateConfirm.Password = "";
            _gateError.Text = "";
            if (_service.HasVault)
            {
                ShowGate(Loc.T("Tool.FileVault.Name"), Loc.T("Tool.FileVault.UnlockPrompt"), false, true);
                _gateAction.Text = Loc.T("Tool.FileVault.Unlock");
                _gateRecovery.Text = Loc.T("Tool.FileVault.UseRecoveryKey");
                _gateRecovery.IsVisible = _service.CanOfferRecovery;
            }
            else
            {
                ShowGate(Loc.T("Tool.FileVault.Name"), Loc.T("Tool.FileVault.NoVaultPrompt"), true, false);
                _gateAction.Text = Loc.T("Tool.FileVault.Enable");
                _gateRecovery.IsVisible = false;
                UpdateGateStrength();
            }
            return;
        }

        HideGate();
        _gateRecovery.IsVisible = false;
        var items = _service.ListCurrent();
        _pathBar.SetItems(_service.GetPathSegments()
            .Select(p => new UiPathBreadcrumbItem { Id = p.Id, Title = p.Title, ParentId = p.ParentId })
            .ToList());
        _pathBar.SetNavState(_backStack.Count > 0, _forwardStack.Count > 0, !string.IsNullOrEmpty(_service.CurrentFolderId));
        _allRows.Clear();
        foreach (var e in items)
        {
            _allRows.Add(new EntryRow(
                e.Id, e.Name, e.IsDir,
                e.IsDir ? IconCodes.FileFolder : IconCodes.FileGeneric,
                e.IsDir ? Loc.T("Tool.FileVault.TypeFolder") : Loc.T("Tool.FileVault.TypeFile"),
                e.IsDir ? "" : FormatSize(e.Size),
                e.ModifiedUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"),
                false,
                e.Size,
                e.ModifiedUtc,
                VaultView.DisplayName(e.Name, e.IsDir, _view.ShowExtensions)));
        }
        RebuildNavPane();
        ApplySearchFilter();
        ApplyViewChrome();
    }

    private void ApplySearchFilter()
    {
        var q = (_searchBox.Text ?? "").Trim();
        var matched = _allRows
            .Where(r => q.Length == 0 || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var arranged = VaultSort.Arrange(matched, r => new VaultSortFacts(r.Name, r.IsDir, r.SizeBytes, r.ModifiedUtc), _sort);
        _rows.Clear();
        foreach (var piece in arranged)
        {
            if (piece.IsHeader)
                _rows.Add(new EntryRow("", piece.Header, false, "", "", "", "", true));
            else if (piece.Item is EntryRow row)
            {
                _rows.Add(row with
                {
                    DisplayName = VaultView.DisplayName(row.Name, row.IsDir, _view.ShowExtensions)
                });
            }
        }
        // 行对象在过滤时是 with 复制出来的新实例，选中集合按 Id 重新映射
        if (_selected.Count > 0)
        {
            var map = _rows.Where(r => !r.IsHeader)
                .GroupBy(r => r.Id)
                .ToDictionary(g => g.Key, g => g.First());
            var kept = _selected.Where(r => map.ContainsKey(r.Id)).Select(r => map[r.Id]).ToList();
            _selected.Clear();
            _selected.AddRange(kept);
            _anchorRow = _anchorRow != null && map.TryGetValue(_anchorRow.Id, out var anchor) ? anchor : null;
        }
        var shown = _rows.Count(r => !r.IsHeader);
        var sel = _selected.Count;
        var text = string.Format(Loc.T("Tool.FileVault.ItemsCount"), shown);
        if (sel > 0) text += "  " + string.Format(Loc.T("Tool.FileVault.SelectedCount"), sel);
        _status.Text = text;
        StatusReporter?.Invoke(text);
        if (VaultView.IsIconLayout(_view.Layout))
            RebuildIconGrid();
        UpdateSidePane();
    }

    private void ShowGate(string title, string hint, bool needsConfirm, bool enabled)
    {
        _gateNeedsConfirm = needsConfirm;
        _gateHost.IsVisible = true;
        _explorerHost.IsVisible = false;
        _gateTitle.Text = title;
        _gateHint.Text = hint;
        _gateRequirements.IsVisible = needsConfirm;
        _gateStrengthHost.IsVisible = needsConfirm;
        _gateConfirm.IsVisible = needsConfirm;
        _gateAction.IsEnabled = enabled;
        if (needsConfirm) UpdateGateStrength();
    }

    private void HideGate()
    {
        _gateHost.IsVisible = false;
        _explorerHost.IsVisible = true;
    }

    private void BuildGateStrengthMeter()
    {
        _gateStrengthWeakTrack.HeightRequest = 8;
        _gateStrengthWeakTrack.BackgroundColor = Color.FromArgb("#2A2F3A");
        _gateStrengthWeakTrack.StrokeThickness = 0;
        _gateStrengthWeakTrack.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
        {
            CornerRadius = new CornerRadius(4, 0, 0, 4)
        };
        _gateStrengthWeakTrack.Content = _gateStrengthWeakFill;

        _gateStrengthMediumTrack.HeightRequest = 8;
        _gateStrengthMediumTrack.BackgroundColor = Color.FromArgb("#2A2F3A");
        _gateStrengthMediumTrack.StrokeThickness = 0;
        _gateStrengthMediumTrack.Content = _gateStrengthMediumFill;

        _gateStrengthStrongTrack.HeightRequest = 8;
        _gateStrengthStrongTrack.BackgroundColor = Color.FromArgb("#2A2F3A");
        _gateStrengthStrongTrack.StrokeThickness = 0;
        _gateStrengthStrongTrack.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
        {
            CornerRadius = new CornerRadius(0, 4, 4, 0)
        };
        _gateStrengthStrongTrack.Content = _gateStrengthStrongFill;

        var bars = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star),
                new(new GridLength(4)),
                new(GridLength.Star),
                new(new GridLength(4)),
                new(GridLength.Star)
            },
            HeightRequest = 8
        };
        bars.Add(_gateStrengthWeakTrack, 0);
        bars.Add(_gateStrengthMediumTrack, 2);
        bars.Add(_gateStrengthStrongTrack, 4);
        bars.SizeChanged += (_, _) =>
            UpdateGateStrengthFills(VaultPasswordPolicy.ComputeScore(_gatePassword.Password));

        var labels = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new(GridLength.Star),
                new(GridLength.Star),
                new(GridLength.Star)
            }
        };
        labels.Add(_gateStrengthWeakLabel, 0);
        labels.Add(_gateStrengthMediumLabel, 1);
        labels.Add(_gateStrengthStrongLabel, 2);

        _gateStrengthHost.Children.Add(bars);
        _gateStrengthHost.Children.Add(labels);
    }

    private void UpdateGateStrength()
    {
        if (!_gateNeedsConfirm) return;

        var pwd = _gatePassword.Password ?? "";
        var score = VaultPasswordPolicy.ComputeScore(pwd);
        UpdateGateStrengthFills(score);

        var level = VaultPasswordPolicy.GetLevel(score);
        _gateStrengthWeakLabel.Opacity = level == VaultPasswordPolicy.StrengthLevel.Weak ? 1 : 0.55;
        _gateStrengthMediumLabel.Opacity = level == VaultPasswordPolicy.StrengthLevel.Medium ? 1 : 0.55;
        _gateStrengthStrongLabel.Opacity = level == VaultPasswordPolicy.StrengthLevel.Strong ? 1 : 0.55;

        var confirm = _gateConfirm.Password ?? "";
        _gateAction.IsEnabled = VaultPasswordPolicy.IsAcceptable(pwd)
                                && confirm.Length > 0
                                && pwd == confirm;
    }

    private void UpdateGateStrengthFills(int score)
    {
        VaultPasswordPolicy.GetSegmentFills(score, out var weak, out var medium, out var strong);
        SetMauiSegmentFill(_gateStrengthWeakTrack, _gateStrengthWeakFill, weak);
        SetMauiSegmentFill(_gateStrengthMediumTrack, _gateStrengthMediumFill, medium);
        SetMauiSegmentFill(_gateStrengthStrongTrack, _gateStrengthStrongFill, strong);
    }

    private static void SetMauiSegmentFill(Border track, BoxView fill, double ratio)
    {
        var w = track.Width;
        if (w <= 0) return;
        fill.WidthRequest = Math.Max(0, w * Math.Clamp(ratio, 0, 1));
    }

    private async Task GateActionAsync()
    {
        if (_service == null) return;
        _gateError.Text = "";
        var pwd = _gatePassword.Password ?? "";
        if (_gateNeedsConfirm)
        {
            if (!VaultPasswordPolicy.TryValidate(pwd, out var errKey))
            {
                _gateError.Text = Loc.T(errKey);
                return;
            }
            if (pwd != (_gateConfirm.Password ?? ""))
            {
                _gateError.Text = Loc.T("Tool.FileVault.PasswordMismatch");
                return;
            }
            var material = await _service.CreateDefaultVaultAsync(pwd);
            if (!await ConfirmRecoveryKeyAsync(material))
            {
                // 仅用户取消抄写确认才回滚；对话框内可重试，避免「又回到首次启用」死循环
                _service.RollbackCreate();
                Refresh();
                _gateError.Text = Loc.T("Tool.FileVault.RecoveryHint");
                return;
            }
            _service.ClearPendingRecoveryKey();
        }
        else
        {
            if (string.IsNullOrEmpty(pwd))
            {
                _gateError.Text = Loc.T("Tool.FileVault.PasswordEmpty");
                return;
            }
            await _service.UnlockAsync(pwd);
            if (_service.PendingRecoveryKey != null)
            {
                if (!await ConfirmRecoveryKeyAsync(_service.PendingRecoveryKey))
                {
                    await _service.LockAsync();
                    Refresh();
                    _gateError.Text = Loc.T("Tool.FileVault.RecoveryHint");
                    return;
                }
                _service.ClearPendingRecoveryKey();
            }
            if (_service.NeedsDeviceRebind)
                await TryRebindAsync(pwd);
        }
        Refresh();
    }

    private async Task GateRecoveryAsync()
    {
        if (_service == null) return;
        var page = GetPage();
        if (page == null) return;
        var key = await page.DisplayPromptAsync(
            Loc.T("Tool.FileVault.RecoveryPrompt"),
            Loc.T("Tool.FileVault.RecoveryPrompt"),
            Loc.T("Tool.FileVault.Ok"),
            Loc.T("Tool.FileVault.Cancel"));
        if (string.IsNullOrWhiteSpace(key)) return;
        await _service.UnlockWithRecoveryAsync(key);
        if (_service.NeedsDeviceRebind)
        {
            var pwd = await page.DisplayPromptAsync(
                Loc.T("Tool.FileVault.RebindTitle"),
                Loc.T("Tool.FileVault.RebindHint"),
                Loc.T("Tool.FileVault.Ok"),
                Loc.T("Tool.FileVault.Cancel"));
            if (string.IsNullOrEmpty(pwd) || !VaultPasswordPolicy.IsAcceptable(pwd))
            {
                await _service.LockAsync();
                _gateError.Text = Loc.T("Tool.FileVault.PasswordTooWeak");
                Refresh();
                return;
            }
            await TryRebindAsync(pwd);
        }
        Refresh();
    }

    private async Task<bool> ConfirmRecoveryKeyAsync(VaultRecoveryMaterial material)
    {
        var page = GetPage();
        if (page == null) return false;
        return await FileVaultMauiDialogs.ConfirmRecoveryKeyAsync(page, material).ConfigureAwait(true);
    }

    private async Task TryRebindAsync(string password)
    {
        if (_service == null || !_service.NeedsDeviceRebind) return;
        var material = await _service.CompleteRebindAsync(password);
        if (!await ConfirmRecoveryKeyAsync(material))
            _gateError.Text = Loc.T("Tool.FileVault.RecoveryHint");
        _service.ClearPendingRecoveryKey();
    }

    private async Task EnsureUnlockedAsync()
    {
        if (_service?.IsUnlocked == true) return;
        await Alert(Loc.T("Tool.FileVault.NeedUnlock"));
        throw new OperationCanceledException();
    }

    private async Task OpenSelectedAsync()
    {
        if (_service == null || CurrentRow is not EntryRow row || row.IsHeader) return;
        if (row.IsDir) NavigateRecording(() => _service.NavigateTo(row.Id));
        else { await _service.OpenEntryAsync(row.Id); Refresh(); }
    }

    private async Task EditIdleLockAsync()
    {
        if (_service == null) return;
        var page = GetPage();
        if (page == null) return;
        var text = await page.DisplayPromptAsync(Loc.T("Tool.FileVault.IdleLock"), "",
            initialValue: _service.Settings.IdleLockMinutes.ToString(), keyboard: Keyboard.Numeric);
        if (text == null) return;
        if (!int.TryParse(text.Trim(), out var minutes)) minutes = 10;
        _service.UpdateSettings(s => s.IdleLockMinutes = Math.Clamp(minutes, 0, 24 * 60));
    }

    private void AttachFileDrop(Window? window = null)
    {
        var win = window ?? VaultWindow();
        if (win == null)
            return;
        _fileDrop.Attach(win, paths => _ = ImportDroppedPaths(paths));
        foreach (var ms in new[] { 300, 800, 1600, 3000 })
        {
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(ms), () =>
            {
                if (!_unloaded)
                    _fileDrop.Attach(VaultWindow(), paths => _ = ImportDroppedPaths(paths));
            });
        }
    }

    private async Task CreateNewAsync(VaultNewEntry entry)
    {
        await EnsureUnlockedAsync();
        if (_service == null)
            return;
        string? target = null;
        if (entry.Kind == VaultNewKind.Shortcut)
        {
            var files = await FileVaultMauiDialogs.PickFilesAsync(
                VaultWindow(), Loc.T("Tool.FileVault.NewShortcutTarget"));
            if (files.Count == 0)
                return;
            target = files[0];
        }
        await _service.CreateNewAsync(entry, target);
        Refresh();
    }

    public Task ImportDroppedPaths(IReadOnlyList<string> paths) => Safe(async () =>
    {
        await EnsureUnlockedAsync();
        if (_service == null || paths == null || paths.Count == 0) return;
        await _service.ImportPathsAsync(paths, removeSource: false);
        Refresh();
    });

    private void StageClipboard(bool cut)
    {
        if (_service == null) return;
        var ids = _selected.Where(r => !r.IsHeader).Select(r => r.Id).ToList();
        if (ids.Count == 0 && CurrentRow is { IsHeader: false } row) ids.Add(row.Id);
        if (ids.Count == 0) return;
        _service.StageClipboard(ids, cut);
    }

    private async Task PasteAsync()
    {
        if (_service == null) return;
        await _service.PasteAsync();
        Refresh();
    }

    private async Task RenameAsync()
    {
        if (_service == null || CurrentRow is not EntryRow row || row.IsHeader) return;
        var page = GetPage();
        if (page == null) return;
        var name = await page.DisplayPromptAsync(Loc.T("Tool.FileVault.Rename"), "", initialValue: row.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        await _service.RenameAsync(row.Id, name.Trim());
        Refresh();
    }

    private async Task ImportFileAsync()
    {
        await EnsureUnlockedAsync();
        if (_service == null) return;
        var files = await FileVaultMauiDialogs.PickFilesAsync(VaultWindow(), Loc.T("Tool.FileVault.ImportFile"));
        if (files.Count == 0) return;
        await _service.ImportPathsAsync(files);
        Refresh();
    }

    private async Task ImportFolderAsync()
    {
        await EnsureUnlockedAsync();
        if (_service == null) return;
        var folder = await FileVaultMauiDialogs.PickFolderAsync(Loc.T("Tool.FileVault.ImportFolder"), VaultWindow());
        if (string.IsNullOrEmpty(folder)) return;
        await _service.ImportPathsAsync([folder]);
        Refresh();
    }

    private async Task ExportSelectedAsync(bool requireDir)
    {
        if (_service == null || CurrentRow is not EntryRow row || row.IsHeader || row.IsDir != requireDir) return;
        var folder = await FileVaultMauiDialogs.PickFolderAsync(Loc.T("Tool.FileVault.Export"), VaultWindow());
        if (string.IsNullOrEmpty(folder)) return;
        await _service.ExportSelectedAsync(row.Id, IoPath.Combine(folder, row.Name));
        Refresh();
    }

    private async Task DeleteAsync()
    {
        var targets = _selected.Count > 0 ? _selected.ToList() : CurrentRow is { IsHeader: false } r ? [r] : new List<EntryRow>();
        if (_service == null || targets.Count == 0) return;
        foreach (var row in targets)
            await _service.DeleteAsync(row.Id);
        _selected.Clear();
        _anchorRow = null;
        Refresh();
    }

    private async Task NewFolderAsync()
    {
        await EnsureUnlockedAsync();
        if (_service == null) return;
        var page = GetPage();
        if (page == null) return;
        var name = await page.DisplayPromptAsync(Loc.T("Tool.FileVault.NewFolder"), "");
        if (string.IsNullOrWhiteSpace(name)) return;
        await _service.NewFolderAsync(name);
        Refresh();
    }

    private async Task ExportBackupAsync()
    {
        if (_service == null) return;
        var folder = await FileVaultMauiDialogs.PickFolderAsync(Loc.T("Tool.FileVault.ExportBackup"), VaultWindow());
        if (string.IsNullOrEmpty(folder)) return;
        await _service.ExportBackupAsync(IoPath.Combine(folder, "vault.flyvault"));
        Refresh();
    }

    private async Task ImportBackupAsync()
    {
        if (_service == null) return;
        var files = await FileVaultMauiDialogs.PickFilesAsync(
            VaultWindow(), Loc.T("Tool.FileVault.ImportBackup"), "保险箱备份 (*.flyvault)", "*.flyvault");
        if (files.Count == 0) return;
        var dest = _service.EnsureDefaultRoot();
        await _service.ImportBackupAsync(files[0], dest);
        Refresh();
    }

    private Window? VaultWindow() =>
        Window
        ?? Application.Current?.Windows.FirstOrDefault(w =>
            w.Page is ContentPage cp && ReferenceEquals(cp.Content, this));

    private Page? GetPage()
    {
        var win = VaultWindow();
        if (win == null)
            return null;
        try { Application.Current?.ActivateWindow(win); }
        catch { /* ignore */ }
        return win.Page;
    }

    private async Task Alert(string message)
    {
        var page = GetPage();
        if (page != null)
            await page.DisplayAlertAsync(Loc.T("Tool.FileVault.Name"), message, Loc.T("Tool.FileVault.Ok"));
    }

    private static string FormatSize(long size)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double v = size;
        var i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return $"{v:0.##} {units[i]}";
    }

    private sealed record EntryRow(
        string Id, string Name, bool IsDir, string Icon, string TypeText, string SizeText, string ModifiedText,
        bool IsHeader = false, long SizeBytes = 0, DateTimeOffset ModifiedUtc = default, string DisplayName = "");

    private sealed class IconCodeGeometryConverter : IValueConverter
    {
        public static readonly IconCodeGeometryConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => value is string code && !string.IsNullOrEmpty(code) ? MauiIcon.Parse(code) : null;

        public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    private void ShowSortMenu(View anchor) => VaultExplorerChrome.ShowSortMenu(anchor, _sort, ApplySearchFilter);

    private void ShowViewMenu(View anchor) => VaultExplorerChrome.ShowViewMenu(anchor, _view, () =>
    {
        ApplyListTemplate();
        RebuildNavPane();
        ApplyViewChrome();
        ApplySearchFilter();
    });

    private void ApplyViewChrome()
    {
        _navPane.IsVisible = _view.NavigationPane;
        _sidePane.IsVisible = _view.SidePane != VaultSidePane.None;
        _sidePane.WidthRequest = _view.SidePane == VaultSidePane.Preview ? 260 : 220;
        UpdateSidePane();
    }

    private void RebuildNavPane()
    {
        _navList.Children.Clear();
        if (_service == null || !_view.NavigationPane)
            return;
        void AddFolder(string? parentId, int depth)
        {
            foreach (var folder in _service.ListFolders(parentId))
            {
                var captured = folder;
                var color = string.Equals(_service.CurrentFolderId, folder.Id, StringComparison.Ordinal)
                    ? TryText()
                    : TryMuted();
                var row = BuildNavRow(IconCodes.FileFolder, folder.Name, color, depth, bold: false);
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => NavigateRecording(() => _service.NavigateTo(captured.Id));
                row.GestureRecognizers.Add(tap);
                _navList.Children.Add(row);
                AddFolder(folder.Id, depth + 1);
            }
        }
        var root = BuildNavRow(IconCodes.Lock, Loc.T("Tool.FileVault.BreadcrumbRoot"), TryText(), 0, bold: true);
        var rootTap = new TapGestureRecognizer();
        rootTap.Tapped += (_, _) => NavigateRecording(() => _service.NavigateTo(null));
        root.GestureRecognizers.Add(rootTap);
        _navList.Children.Add(root);
        AddFolder(null, 1);
    }

    private static View BuildNavRow(string iconCode, string title, Color? color, int depth, bool bold)
    {
        var fill = color ?? Colors.Gray;
        var row = new HorizontalStackLayout
        {
            Spacing = 6,
            Padding = new Thickness(8 + depth * 12, 6, 8, 6)
        };
        row.Children.Add(MauiIcon.Create(iconCode, fill, 14));
        row.Children.Add(new Label
        {
            Text = title,
            FontSize = 12,
            TextColor = fill,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            VerticalOptions = LayoutOptions.Center
        });
        return row;
    }

    private void UpdateSidePane()
    {
        if (_view.SidePane == VaultSidePane.None)
            return;
        if (CurrentRow is not EntryRow { IsHeader: false } row)
        {
            _sideIcon.Content = null;
            _sideTitle.Text = Loc.T("Tool.FileVault.ViewNoSelection");
            _sideMeta.Text = "";
            return;
        }
        var sideSize = _view.SidePane == VaultSidePane.Preview ? 72 : 40;
        _sideIcon.Content = MauiIcon.Create(row.Icon, TryMuted() ?? Colors.Gray, sideSize);
        _sideTitle.Text = row.DisplayName.Length > 0 ? row.DisplayName : row.Name;
        _sideMeta.Text = string.Join("\n", new[]
        {
            Loc.T("Tool.FileVault.ColType") + ": " + row.TypeText,
            string.IsNullOrEmpty(row.SizeText) ? null : Loc.T("Tool.FileVault.ColSize") + ": " + row.SizeText,
            Loc.T("Tool.FileVault.ColModified") + ": " + row.ModifiedText
        }.Where(s => s != null));
    }

    private void ApplyListTemplate()
    {
        var mode = _view.Layout;
        var iconSize = VaultView.IconSize(mode);
        var pad = VaultView.RowPadding(_view);
        var icons = VaultView.IsIconLayout(mode);
        _list.IsVisible = !icons;
        _iconScroll.IsVisible = icons;
        BuildListHeader(mode, iconSize);
        if (icons)
        {
            RebuildIconGrid();
            return;
        }

        _list.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 0 };
        _rowViews.Clear();
        _list.ItemTemplate = new DataTemplate(() => BuildDetailCell(mode, iconSize, pad));
    }

    /// <summary>详细信息视图的列头：与行内 Grid 用同一套固定列宽，首列是可全选/反选的复选框。</summary>
    private void BuildListHeader(VaultLayoutMode mode, double iconSize)
    {
        _listHeader.Children.Clear();
        _listHeader.ColumnDefinitions = DetailColumns(_view.ItemCheckBoxes);
        _headerCheck.IsVisible = _view.ItemCheckBoxes;
        _headerCheck.HorizontalOptions = LayoutOptions.Center;
        _headerCheck.VerticalOptions = LayoutOptions.Center;
        _headerCheck.CheckedChanged -= OnHeaderCheckChanged;
        _headerCheck.CheckedChanged += OnHeaderCheckChanged;
        var checkHost = new Grid { Children = { _headerCheck } };
        Grid.SetColumn(checkHost, 0);
        _listHeader.Children.Add(checkHost);

        void Label(string text, int col, TextAlignment align, double leftPadding = 0)
        {
            var lb = new Label
            {
                Text = text,
                FontSize = 12,
                TextColor = TryMuted(),
                VerticalOptions = LayoutOptions.Center,
                HorizontalTextAlignment = align
            };
            if (leftPadding > 0)
                lb.Padding = new Thickness(leftPadding, 0, 0, 0);
            Grid.SetColumn(lb, col);
            _listHeader.Children.Add(lb);
        }

        Label(Loc.T("Tool.FileVault.ColName"), 1, TextAlignment.Start, NameIconSlot);
        Label(Loc.T("Tool.FileVault.ColModified"), 2, TextAlignment.Start);
        Label(Loc.T("Tool.FileVault.ColType"), 3, TextAlignment.Start);
        Label(Loc.T("Tool.FileVault.ColSize"), 4, TextAlignment.End);
        _listHeader.IsVisible = mode == VaultLayoutMode.Details;
        SyncHeaderCheck();
    }

    // ===== 列宽：列头与行共用同一份定义，避免各写一套数字导致错位 =====
    private const double CheckColWidth = 40;
    private const double ModifiedColWidth = 120;
    private const double TypeColWidth = 72;
    private const double SizeColWidth = 64;
    private const double ColSidePadding = 10;

    /// <summary>名称列固定留给图标的空间（图标 18 + 间距 4），列头名称用同样的左内边距。</summary>
    private const double NameIconSlot = 22;

    private static ColumnDefinitionCollection DetailColumns(bool showCheck) => new()
    {
        new ColumnDefinition { Width = new GridLength(showCheck ? CheckColWidth : 0) },
        new ColumnDefinition { Width = GridLength.Star },
        new ColumnDefinition { Width = new GridLength(ModifiedColWidth) },
        new ColumnDefinition { Width = new GridLength(TypeColWidth) },
        new ColumnDefinition { Width = new GridLength(SizeColWidth) }
    };

    private void OnHeaderCheckChanged(object? sender, CheckedChangedEventArgs e) =>
        ToggleSelectAll(e.Value);

    private void RebuildIconGrid()
    {
        _iconFlex.Children.Clear();
        _rowViews.Clear();
        var mode = _view.Layout;
        var iconSize = VaultView.IconSize(mode);
        var cellW = VaultView.CellWidth(mode);
        var pad = VaultView.RowPadding(_view);
        var tiles = mode == VaultLayoutMode.Tiles;
        foreach (var row in _rows)
        {
            if (row.IsHeader)
            {
                var header = new Label
                {
                    Text = row.Name,
                    FontAttributes = FontAttributes.Bold,
                    FontSize = 13,
                    Margin = new Thickness(4, 10, 4, 4),
                    WidthRequest = cellW * VaultView.GridSpan(mode)
                };
                _iconFlex.Children.Add(header);
                continue;
            }

            var icon = MauiIcon.Create(row.Icon, TryMuted() ?? Colors.Gray, iconSize * 0.55);
            icon.HorizontalOptions = LayoutOptions.Center;
            var name = new Label
            {
                Text = string.IsNullOrEmpty(row.DisplayName) ? row.Name : row.DisplayName,
                FontSize = 12,
                HorizontalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
                MaxLines = 2
            };
            var type = new Label
            {
                Text = row.TypeText,
                FontSize = 11,
                TextColor = TryMuted(),
                HorizontalTextAlignment = TextAlignment.Center,
                IsVisible = tiles
            };
            var cell = new Border
            {
                StrokeThickness = 0,
                WidthRequest = cellW,
                Padding = pad,
                Content = new VerticalStackLayout
                {
                    Spacing = 4,
                    Children = { icon, name, type }
                }
            };
            cell.BindingContext = row;
            cell.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 };
            _rowViews.Add((row, cell, null));
            cell.BackgroundColor = _selected.Contains(row) ? SelBg() : Colors.Transparent;
            AttachRowInteractions(cell);
            AttachItemGestures(cell);
            _iconFlex.Children.Add(cell);
        }
        SyncHeaderCheck();
    }

    private View BuildDetailCell(VaultLayoutMode mode, double iconSize, double pad)
    {
        var check = new CheckBox
        {
            IsVisible = _view.ItemCheckBoxes,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            Scale = 0.85
        };
        // 复选框独立成列：固定 40px，与列头同宽，不与名称挤在一列
        var checkCell = new Grid
        {
            WidthRequest = CheckColWidth,
            IsVisible = _view.ItemCheckBoxes,
            Children = { check }
        };
        var icon = new ShapePath
        {
            Aspect = Stretch.Uniform,
            Fill = TryMuted() ?? Colors.Gray,
            WidthRequest = 18,
            HeightRequest = 18,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center
        };
        icon.SetBinding(ShapePath.DataProperty, nameof(EntryRow.Icon), converter: IconCodeGeometryConverter.Instance);
        var name = new Label { FontSize = 13, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        name.SetBinding(Label.TextProperty, nameof(EntryRow.DisplayName));
        // 图标与名称同一个单元格：图标列固定 18 + 4 间距（共 22，与列头名称的左内边距一致），
        // 名称放在 Star 列里，过长时正常截断，不会挤到右侧列。
        name.Margin = new Thickness(4, 0, 0, 0);
        var nameCell = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(18) },
                new ColumnDefinition { Width = GridLength.Star }
            },
            VerticalOptions = LayoutOptions.Center,
            Children = { icon, PlaceCol(name, 1) }
        };
        var modified = new Label { FontSize = 12, WidthRequest = 120, TextColor = TryMuted(), VerticalOptions = LayoutOptions.Center };
        modified.SetBinding(Label.TextProperty, nameof(EntryRow.ModifiedText));
        var type = new Label { FontSize = 12, WidthRequest = 72, TextColor = TryMuted(), VerticalOptions = LayoutOptions.Center };
        type.SetBinding(Label.TextProperty, nameof(EntryRow.TypeText));
        var size = new Label { FontSize = 12, WidthRequest = 64, TextColor = TryMuted(), HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        size.SetBinding(Label.TextProperty, nameof(EntryRow.SizeText));
        var contentLine = new Label { FontSize = 11, TextColor = TryMuted(), IsVisible = mode == VaultLayoutMode.Content };
        contentLine.SetBinding(Label.TextProperty, nameof(EntryRow.ModifiedText));

        View body = mode switch
        {
            VaultLayoutMode.List => new Grid
            {
                ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
                Children = { checkCell, PlaceCol(nameCell, 1) }
            },
            VaultLayoutMode.Content => new Grid
            {
                ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
                RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
                Children =
                {
                    checkCell, PlaceCol(nameCell, 1),
                    Place(contentLine, 1, 1)
                }
            },
            _ => new Grid
            {
                ColumnDefinitions = DetailColumns(_view.ItemCheckBoxes),
                Children =
                {
                    checkCell, PlaceCol(nameCell, 1),
                    PlaceCol(modified, 2), PlaceCol(type, 3), PlaceCol(size, 4)
                }
            }
        };
        if (mode == VaultLayoutMode.Content)
            Grid.SetColumnSpan(contentLine, 2);

        var checkRow = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(10, pad),
            Content = body
        };
        check.CheckedChanged += (_, _) =>
        {
            if (_syncingChecks) return;
            if (checkRow.BindingContext is not EntryRow entry || entry.IsHeader) return;
            SetSelected(entry, check.IsChecked);
            UpdateSidePane();
        };
        checkRow.BindingContextChanged += (_, _) =>
        {
            var header = checkRow.BindingContext is EntryRow { IsHeader: true };
            name.FontAttributes = header ? FontAttributes.Bold : FontAttributes.None;
            icon.IsVisible = modified.IsVisible = type.IsVisible = size.IsVisible = !header;
            check.IsVisible = true;
            checkCell.IsVisible = !header && _view.ItemCheckBoxes;
            _rowViews.RemoveAll(t => ReferenceEquals(t.Host, checkRow));
            if (checkRow.BindingContext is EntryRow entry)
            {
                _rowViews.Add((entry, checkRow, header ? null : check));
                _syncingChecks = true;
                var selected = !header && _selected.Contains(entry);
                check.IsChecked = selected;
                checkRow.BackgroundColor = selected ? SelBg() : Colors.Transparent;
                _syncingChecks = false;
            }
        };
        AttachRowInteractions(checkRow);
        AttachItemGestures(checkRow);
        return checkRow;
    }

    private EntryRow? CurrentRow => _selected.Count > 0 ? _selected[^1] : null;

    private static Color TryBlue() =>
        Application.Current?.Resources.TryGetValue("Blue", out var v) == true && v is Color c ? c : Color.FromArgb("#2563EB");

    private static Color SelBg() => TryBlue().WithAlpha(0.20f);
    private static Color HoverBg() => TryBlue().WithAlpha(0.09f);

#if WINDOWS
    private static bool IsVirtualKeyDown(Windows.System.VirtualKey key) =>
        (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key) &
         Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;
    private static bool ShiftDown => IsVirtualKeyDown(Windows.System.VirtualKey.Shift);
    private static bool CtrlDown => IsVirtualKeyDown(Windows.System.VirtualKey.Control);
#else
    private static bool ShiftDown => false;
    private static bool CtrlDown => false;
#endif

    private void AttachRowInteractions(Border host)
    {
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) =>
        {
            if (host.BindingContext is EntryRow { IsHeader: false } row && !_selected.Contains(row))
                host.BackgroundColor = HoverBg();
        };
        pointer.PointerExited += (_, _) =>
        {
            if (host.BindingContext is EntryRow { IsHeader: false } row)
                host.BackgroundColor = _selected.Contains(row) ? SelBg() : Colors.Transparent;
        };
        host.GestureRecognizers.Add(pointer);

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (host.BindingContext is EntryRow { IsHeader: false } row)
                HandleRowTap(row);
        };
        host.GestureRecognizers.Add(tap);
    }

    private void HandleRowTap(EntryRow row)
    {
        if (ShiftDown && _anchorRow != null) SelectRange(_anchorRow, row);
        else if (CtrlDown) ToggleRow(row);
        else SelectOnly(row);
        UpdateSidePane();
    }

    private void SelectOnly(EntryRow row)
    {
        _selected.Clear();
        _selected.Add(row);
        _anchorRow = row;
        RefreshRowStates();
    }

    private void ToggleRow(EntryRow row)
    {
        if (!_selected.Remove(row)) _selected.Add(row);
        _anchorRow = row;
        RefreshRowStates();
    }

    private void SelectRange(EntryRow from, EntryRow to)
    {
        var rows = _rows.Where(r => !r.IsHeader).ToList();
        var a = rows.IndexOf(from);
        var b = rows.IndexOf(to);
        if (a < 0 || b < 0) return;
        _selected.Clear();
        for (var i = Math.Min(a, b); i <= Math.Max(a, b); i++) _selected.Add(rows[i]);
        RefreshRowStates();
    }

    private void SetSelected(EntryRow row, bool on)
    {
        if (on) { if (!_selected.Contains(row)) _selected.Add(row); }
        else _selected.Remove(row);
        _anchorRow = row;
        RefreshRowStates();
    }

    private void ToggleSelectAll(bool on)
    {
        if (_syncingChecks) return;
        _selected.Clear();
        if (on)
            foreach (var row in _rows.Where(r => !r.IsHeader))
                _selected.Add(row);
        RefreshRowStates();
    }

    private void RefreshRowStates()
    {
        _syncingChecks = true;
        foreach (var (row, host, check) in _rowViews)
        {
            var selected = _selected.Contains(row);
            host.BackgroundColor = selected ? SelBg() : Colors.Transparent;
            if (check != null) check.IsChecked = selected;
        }
        _syncingChecks = false;
        SyncHeaderCheck();
        UpdateStatusLine();
    }

    private void SyncHeaderCheck()
    {
        var total = _rows.Count(r => !r.IsHeader);
        var all = total > 0 && _selected.Count >= total;
        _syncingChecks = true;
        _headerCheck.IsChecked = all;
        _syncingChecks = false;
    }

    private void UpdateStatusLine()
    {
        var shown = _rows.Count(r => !r.IsHeader);
        _status.Text = _selected.Count > 0
            ? string.Format(Loc.T("Tool.FileVault.ItemsCount"), shown) + " · " + string.Format(Loc.T("Tool.FileVault.SelectedCount"), _selected.Count)
            : string.Format(Loc.T("Tool.FileVault.ItemsCount"), shown);
    }

    private static View Place(View view, int col, int row)
    {
        Grid.SetColumn(view, col);
        Grid.SetRow(view, row);
        return view;
    }

    private void AttachItemGestures(View view)
    {
        var dbl = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        dbl.Tapped += async (_, _) =>
        {
            if (view.BindingContext is EntryRow { IsHeader: true })
                return;
            if (view.BindingContext is EntryRow entry)
            {
                SelectOnly(entry);
                try { await OpenSelectedAsync(); }
                catch (Exception ex) { await Alert(ex.Message); }
            }
        };
        view.GestureRecognizers.Add(dbl);
    }
}
