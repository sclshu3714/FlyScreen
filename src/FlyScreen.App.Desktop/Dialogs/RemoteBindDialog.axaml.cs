using Avalonia.Controls;
using Avalonia.Interactivity;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.DesktopUi.Dialogs;

/// <summary>设备管理：请对端作 Host，投影到所选接收端（可选经本机中继）。</summary>
public partial class RemoteBindDialog : Window
{
    public RemoteProjectChoice? Result { get; private set; }
    private bool _accepted;
    private AppSettings? _settings;
    private Func<bool, IReadOnlyList<RemoteBindingHelper.LayoutTarget>>? _targetsFactory;
    private string? _preferredDeviceId;
    private bool _suppressRelayReload;

    public RemoteBindDialog()
    {
        InitializeComponent();
        DesktopThemeService.ApplyToChildWindow(this);
        Loaded += (_, _) => DesktopThemeService.ApplyToChildWindow(this);
    }

    public static async Task<string?> ShowAsync(
        Window owner,
        string remoteName,
        IReadOnlyList<RemoteBindingHelper.LayoutTarget> targets,
        string? currentDeviceId = null)
    {
        var choice = await ShowChoiceAsync(owner, remoteName, targets, currentDeviceId, settings: null)
            .ConfigureAwait(true);
        return choice?.DeviceId;
    }

    public static async Task<RemoteProjectChoice?> ShowChoiceAsync(
        Window owner,
        string remoteName,
        IReadOnlyList<RemoteBindingHelper.LayoutTarget> targets,
        string? currentDeviceId = null,
        AppSettings? settings = null,
        Func<bool, IReadOnlyList<RemoteBindingHelper.LayoutTarget>>? targetsFactory = null)
    {
        if (targets.Count == 0 && targetsFactory == null) return null;

        var dlg = new RemoteBindDialog
        {
            Title = Loc.T("Net.BindTitle"),
            _settings = settings,
            _targetsFactory = targetsFactory,
            _preferredDeviceId = currentDeviceId
        };
        dlg.TitleText.Text = Loc.T("Net.BindTitle");
        dlg.HintText.Text = string.Format(Loc.T("Net.BindHint"), remoteName);
        dlg.TargetLabel.Text = Loc.T("Net.BindTarget");
        dlg.ResolutionLabel.Text = Loc.T("Net.BindResolution");
        dlg.BitrateLabel.Text = Loc.T("Net.BindBitrate");
        dlg.QualityLabel.Text = Loc.T("Net.BindQuality");
        dlg.PrivacyCheck.Content = Loc.T("Net.BindPrivacy");
        ToolTip.SetTip(dlg.PrivacyCheck, Loc.T("Net.BindPrivacyTip"));
        dlg.PrivacyStyleLabel.Text = Loc.T("Net.BindPrivacyStyle");
        dlg.CancelBtn.Content = Loc.T("Dlg.Cancel");
        dlg.OkBtn.Content = Loc.T("Net.BindOk");

        var relayOn = settings?.ProjectionOperatorRelay == true;
        dlg._suppressRelayReload = true;
        dlg.RelayCheck.IsChecked = relayOn;
        dlg.RelayCheck.IsVisible = targetsFactory != null;
        dlg.PrivacyCheck.IsChecked = settings?.ProjectionPrivacyHostShield == true;
        dlg._suppressRelayReload = false;
        dlg.RelayCheck.IsCheckedChanged += dlg.RelayCheck_Changed;
        dlg.PrivacyCheck.IsCheckedChanged += dlg.PrivacyCheck_Changed;
        dlg.FillPrivacyStyleCombo(settings?.ProjectionPrivacyHostShieldStyle ?? 0);
        dlg.UpdatePrivacyStyleEnabled();

        var initial = targetsFactory != null ? targetsFactory(relayOn) : targets;
        if (initial.Count == 0) return null;
        dlg.LoadTargets(initial, currentDeviceId);
        dlg.FillDisplayCombos();

        await dlg.ShowDialog(owner).ConfigureAwait(true);
        return dlg._accepted ? dlg.Result : null;
    }

    private void PrivacyCheck_Changed(object? sender, RoutedEventArgs e) => UpdatePrivacyStyleEnabled();

    private void UpdatePrivacyStyleEnabled()
    {
        var on = PrivacyCheck.IsChecked == true;
        PrivacyStyleCombo.IsEnabled = on;
        PrivacyStyleLabel.Opacity = on ? 1 : 0.55;
    }

    private void FillPrivacyStyleCombo(int style)
    {
        var items = new List<NamedIntItem>
        {
            new(PrivacyHostShieldStyles.Image, Loc.T("Net.BindPrivacyStyleImage")),
            new(PrivacyHostShieldStyles.DeepBlack, Loc.T("Net.BindPrivacyStyleBlack"))
        };
        PrivacyStyleCombo.ItemsSource = items;
        PrivacyStyleCombo.SelectedIndex = IndexOf(items, PrivacyHostShieldStyles.Clamp(style));
    }

    private void LoadTargets(IReadOnlyList<RemoteBindingHelper.LayoutTarget> targets, string? currentDeviceId)
    {
        TargetCombo.ItemsSource = targets;
        var idx = -1;
        var prefer = currentDeviceId ?? _preferredDeviceId;
        for (var i = 0; i < targets.Count; i++)
        {
            if (string.Equals(targets[i].DeviceId, prefer, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }
        TargetCombo.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private void RelayCheck_Changed(object? sender, RoutedEventArgs e)
    {
        if (_suppressRelayReload || _targetsFactory == null) return;
        var on = RelayCheck.IsChecked == true;
        var list = _targetsFactory(on);
        if (list.Count == 0) return;
        LoadTargets(list, _preferredDeviceId);
    }

    private void FillDisplayCombos()
    {
        var resolutions = new List<ResItem>
        {
            new(0, 0, ProjectionDisplayPresets.ResolutionLabel(0, 0))
        };
        foreach (var (w, h) in ProjectionDisplayPresets.Resolutions)
            resolutions.Add(new ResItem(w, h, ProjectionDisplayPresets.ResolutionLabel(w, h)));
        ResolutionCombo.ItemsSource = resolutions;

        var rw = _settings?.ScreenExtendWidth ?? 1920;
        var rh = _settings?.ScreenExtendHeight ?? 1080;
        var resIdx = resolutions.FindIndex(r => r.Width == rw && r.Height == rh);
        if (resIdx < 0 && rw > 0 && rh > 0)
        {
            resolutions.Add(new ResItem(rw, rh, ProjectionDisplayPresets.ResolutionLabel(rw, rh)));
            resIdx = resolutions.Count - 1;
        }
        ResolutionCombo.SelectedIndex = resIdx >= 0 ? resIdx : 0;

        var bitrates = ProjectionDisplayPresets.FrameRates
            .Select(fps => new NamedIntItem(fps, ProjectionDisplayPresets.BitrateLabel(fps)))
            .ToList();
        BitrateCombo.ItemsSource = bitrates;
        var fpsWant = _settings != null
            ? ProjectionDisplayPresets.RememberedFps(_settings)
            : ProjectionDisplayPresets.DefaultFps;
        BitrateCombo.SelectedIndex = IndexOf(bitrates, fpsWant);

        var qualities = ProjectionDisplayPresets.JpegQualities
            .Select(q => new NamedIntItem(q, ProjectionDisplayPresets.JpegQualityLabel(q)))
            .ToList();
        QualityCombo.ItemsSource = qualities;
        var qWant = _settings != null
            ? ProjectionDisplayPresets.RememberedJpegQuality(_settings)
            : ProjectionDisplayPresets.DefaultJpegQuality;
        QualityCombo.SelectedIndex = IndexOf(qualities, qWant);
    }

    private static int IndexOf(IReadOnlyList<NamedIntItem> items, int value)
    {
        for (var i = 0; i < items.Count; i++)
            if (items[i].Value == value) return i;
        return items.Count > 0 ? 0 : -1;
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        if (TargetCombo.SelectedItem is not RemoteBindingHelper.LayoutTarget t)
            return;
        var res = ResolutionCombo.SelectedItem as ResItem;
        var fps = BitrateCombo.SelectedItem is NamedIntItem b
            ? b.Value
            : ProjectionDisplayPresets.DefaultFps;
        var quality = QualityCombo.SelectedItem is NamedIntItem q
            ? q.Value
            : ProjectionDisplayPresets.DefaultJpegQuality;
        Result = new RemoteProjectChoice
        {
            DeviceId = t.DeviceId,
            Width = res?.Width ?? 1920,
            Height = res?.Height ?? 1080,
            Fps = fps,
            JpegQuality = quality,
            OperatorRelay = RelayCheck.IsChecked == true,
            ViaOperatorRelay = t.PositionLabel.Contains("relay", StringComparison.OrdinalIgnoreCase)
                || t.Label.Contains("经本机", StringComparison.Ordinal),
            PrivacyHostShield = PrivacyCheck.IsChecked == true,
            PrivacyHostShieldStyle = PrivacyStyleCombo.SelectedItem is NamedIntItem ps
                ? PrivacyHostShieldStyles.Clamp(ps.Value)
                : PrivacyHostShieldStyles.Image
        };
        _accepted = true;
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        _accepted = false;
        Close();
    }

    private sealed record ResItem(int Width, int Height, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record NamedIntItem(int Value, string Label)
    {
        public override string ToString() => Label;
    }
}

