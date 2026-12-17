using System.Windows;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen;

/// <summary>设备管理：请对端作 Host，投影到所选接收端（可选经本机中继）。</summary>
public partial class RemoteBindDialog : Window
{
    public RemoteProjectChoice? Result { get; private set; }
    private AppSettings? _settings;
    private Func<bool, IReadOnlyList<RemoteBindingHelper.LayoutTarget>>? _targetsFactory;
    private string? _preferredDeviceId;
    private bool _suppressRelayReload;

    public RemoteBindDialog()
    {
        InitializeComponent();
        ThemeService.ApplyToChildWindow(this);
        Loaded += (_, _) => ThemeService.ApplyToChildWindow(this);
    }

    /// <summary>兼容仅需目标电脑 Id 的调用（更换投影关联）。</summary>
    public static string? Show(
        Window? owner,
        string remoteName,
        IReadOnlyList<RemoteBindingHelper.LayoutTarget> targets,
        string? currentDeviceId = null)
        => ShowChoice(owner, remoteName, targets, currentDeviceId, settings: null)?.DeviceId;

    public static RemoteProjectChoice? ShowChoice(
        Window? owner,
        string remoteName,
        IReadOnlyList<RemoteBindingHelper.LayoutTarget> targets,
        string? currentDeviceId = null,
        AppSettings? settings = null,
        Func<bool, IReadOnlyList<RemoteBindingHelper.LayoutTarget>>? targetsFactory = null)
    {
        if (targets.Count == 0 && targetsFactory == null) return null;

        var dlg = new RemoteBindDialog
        {
            _settings = settings,
            _targetsFactory = targetsFactory,
            _preferredDeviceId = currentDeviceId
        };
        if (owner != null) dlg.Owner = owner;

        dlg.Title = Loc.T("Net.BindTitle");
        dlg.HintText.Text = string.Format(Loc.T("Net.BindHint"), remoteName);
        dlg.TargetLabel.Text = Loc.T("Net.BindTarget");
        dlg.ResolutionLabel.Text = Loc.T("Net.BindResolution");
        dlg.BitrateLabel.Text = Loc.T("Net.BindBitrate");
        dlg.QualityLabel.Text = Loc.T("Net.BindQuality");
        dlg.PrivacyCheck.Content = Loc.T("Net.BindPrivacy");
        dlg.PrivacyCheck.ToolTip = Loc.T("Net.BindPrivacyTip");
        dlg.PrivacyStyleLabel.Text = Loc.T("Net.BindPrivacyStyle");
        dlg.CancelBtn.Content = Loc.T("Dlg.Cancel");
        dlg.OkBtn.Content = Loc.T("Net.BindOk");

        var relayOn = settings?.ProjectionOperatorRelay == true;
        dlg._suppressRelayReload = true;
        dlg.RelayCheck.IsChecked = relayOn;
        dlg.RelayCheck.Visibility = targetsFactory != null ? Visibility.Visible : Visibility.Collapsed;
        dlg.PrivacyCheck.IsChecked = settings?.ProjectionPrivacyHostShield == true;
        dlg._suppressRelayReload = false;
        dlg.FillPrivacyStyleCombo(settings?.ProjectionPrivacyHostShieldStyle ?? 0);
        dlg.UpdatePrivacyStyleEnabled();

        var initial = targetsFactory != null ? targetsFactory(relayOn) : targets;
        if (initial.Count == 0) return null;
        dlg.LoadTargets(initial, currentDeviceId);
        dlg.FillDisplayCombos();

        return dlg.ShowDialog() == true ? dlg.Result : null;
    }

    private void PrivacyCheck_Changed(object sender, RoutedEventArgs e) => UpdatePrivacyStyleEnabled();

    private void UpdatePrivacyStyleEnabled()
    {
        var on = PrivacyCheck.IsChecked == true;
        PrivacyStyleCombo.IsEnabled = on;
        PrivacyStyleLabel.Opacity = on ? 1 : 0.55;
    }

    private void FillPrivacyStyleCombo(int style)
    {
        PrivacyStyleCombo.Items.Clear();
        PrivacyStyleCombo.Items.Add(new NamedIntItem(
            PrivacyHostShieldStyles.Image, Loc.T("Net.BindPrivacyStyleImage")));
        PrivacyStyleCombo.Items.Add(new NamedIntItem(
            PrivacyHostShieldStyles.DeepBlack, Loc.T("Net.BindPrivacyStyleBlack")));
        SelectNamed(PrivacyStyleCombo, PrivacyHostShieldStyles.Clamp(style));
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

    private void RelayCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressRelayReload || _targetsFactory == null) return;
        var on = RelayCheck.IsChecked == true;
        var list = _targetsFactory(on);
        if (list.Count == 0)
        {
            MessageBox.Show(this,
                on ? "开启中继后仍无可用接收端" : "无可直连接收端（可尝试开启「经本机中继」）",
                "投影", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        LoadTargets(list, _preferredDeviceId);
    }

    private void FillDisplayCombos()
    {
        ResolutionCombo.Items.Clear();
        ResolutionCombo.Items.Add(new ResItem(0, 0, ProjectionDisplayPresets.ResolutionLabel(0, 0)));
        foreach (var (w, h) in ProjectionDisplayPresets.Resolutions)
            ResolutionCombo.Items.Add(new ResItem(w, h, ProjectionDisplayPresets.ResolutionLabel(w, h)));

        var rw = _settings?.ScreenExtendWidth ?? 1920;
        var rh = _settings?.ScreenExtendHeight ?? 1080;
        SelectResolution(rw, rh);

        BitrateCombo.Items.Clear();
        foreach (var fps in ProjectionDisplayPresets.FrameRates)
            BitrateCombo.Items.Add(new NamedIntItem(fps, ProjectionDisplayPresets.BitrateLabel(fps)));
        SelectNamed(BitrateCombo, _settings != null
            ? ProjectionDisplayPresets.RememberedFps(_settings)
            : ProjectionDisplayPresets.DefaultFps);

        QualityCombo.Items.Clear();
        foreach (var q in ProjectionDisplayPresets.JpegQualities)
            QualityCombo.Items.Add(new NamedIntItem(q, ProjectionDisplayPresets.JpegQualityLabel(q)));
        SelectNamed(QualityCombo, _settings != null
            ? ProjectionDisplayPresets.RememberedJpegQuality(_settings)
            : ProjectionDisplayPresets.DefaultJpegQuality);
    }

    private void SelectResolution(int w, int h)
    {
        for (var i = 0; i < ResolutionCombo.Items.Count; i++)
        {
            if (ResolutionCombo.Items[i] is ResItem r && r.Width == w && r.Height == h)
            {
                ResolutionCombo.SelectedIndex = i;
                return;
            }
        }

        if (w > 0 && h > 0)
        {
            var custom = new ResItem(w, h, ProjectionDisplayPresets.ResolutionLabel(w, h));
            ResolutionCombo.Items.Add(custom);
            ResolutionCombo.SelectedItem = custom;
            return;
        }

        ResolutionCombo.SelectedIndex = 0;
    }

    private static void SelectNamed(System.Windows.Controls.ComboBox combo, int value)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is NamedIntItem item && item.Value == value)
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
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
        var viaRelay = !string.IsNullOrEmpty(t.PositionLabel)
                       && t.PositionLabel.Contains("relay", StringComparison.OrdinalIgnoreCase);
        Result = new RemoteProjectChoice
        {
            DeviceId = t.DeviceId,
            Width = res?.Width ?? 1920,
            Height = res?.Height ?? 1080,
            Fps = fps,
            JpegQuality = quality,
            OperatorRelay = RelayCheck.IsChecked == true,
            ViaOperatorRelay = viaRelay || (RelayCheck.IsChecked == true
                && t.Label.Contains("经本机", StringComparison.Ordinal)),
            PrivacyHostShield = PrivacyCheck.IsChecked == true,
            PrivacyHostShieldStyle = PrivacyStyleCombo.SelectedItem is NamedIntItem ps
                ? PrivacyHostShieldStyles.Clamp(ps.Value)
                : PrivacyHostShieldStyles.Image
        };
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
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
