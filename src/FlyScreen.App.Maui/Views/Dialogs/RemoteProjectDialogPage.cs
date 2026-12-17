using FlyScreen.Ui.Maui;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;

using FlyScreen;

namespace FlyScreen.AppMaui.Views.Dialogs;

/// <summary>设备管理「投影到电脑」：统一 MauiDialogShell（对齐 Win RemoteBindDialog）。</summary>
public sealed class RemoteProjectDialogPage : ContentPage
{
    private readonly TaskCompletionSource<RemoteProjectChoice?> _tcs = new();
    private readonly Picker _targetPicker = new();
    private readonly Picker _resolutionPicker = new();
    private readonly Picker _bitratePicker = new();
    private readonly Picker _qualityPicker = new();
    private readonly CheckBox _relayCheck = new() { VerticalOptions = LayoutOptions.Center };
    private readonly CheckBox _privacyCheck = new() { VerticalOptions = LayoutOptions.Center };
    private readonly Picker _privacyStylePicker = new();
    private readonly Label _privacyStyleLabel = FieldLabel(Loc.T("Net.BindPrivacyStyle"));
    private readonly List<int> _privacyStyles = [];
    private IReadOnlyList<RemoteBindingHelper.LayoutTarget> _targets;
    private readonly Func<bool, IReadOnlyList<RemoteBindingHelper.LayoutTarget>>? _targetsFactory;
    private readonly string? _preferredDeviceId;
    private readonly List<(int W, int H)> _resolutions = [];
    private readonly List<int> _bitrates = [];
    private readonly List<int> _qualities = [];
    private readonly MauiDialogShell _shell = new()
    {
        SizeMode = MauiDialogSize.Form,
        ShowClose = true
    };
    private bool _suppressRelayReload;

    public RemoteProjectDialogPage(
        string remoteName,
        IReadOnlyList<RemoteBindingHelper.LayoutTarget> targets,
        string? currentDeviceId,
        AppSettings settings,
        Func<bool, IReadOnlyList<RemoteBindingHelper.LayoutTarget>>? targetsFactory = null)
    {
        _targets = targets;
        _targetsFactory = targetsFactory;
        _preferredDeviceId = currentDeviceId;
        Title = Loc.T("Net.BindTitle");
        FlyScreen.AppMaui.Helpers.MauiThemeService.PrepareOverlayPage(this);
        _shell.Title = Title;
        _shell.CloseRequested += async (_, _) => await FinishAsync(null);

        _suppressRelayReload = true;
        _relayCheck.IsChecked = settings.ProjectionOperatorRelay;
        _privacyCheck.IsChecked = settings.ProjectionPrivacyHostShield;
        _suppressRelayReload = false;
        _relayCheck.CheckedChanged += (_, _) =>
        {
            if (_suppressRelayReload || _targetsFactory == null) return;
            var list = _targetsFactory(_relayCheck.IsChecked == true);
            if (list.Count == 0) return;
            ReloadTargets(list);
        };
        _privacyCheck.CheckedChanged += (_, _) => UpdatePrivacyStyleEnabled();

        _privacyStyles.Add(PrivacyHostShieldStyles.Image);
        _privacyStylePicker.Items.Add(Loc.T("Net.BindPrivacyStyleImage"));
        _privacyStyles.Add(PrivacyHostShieldStyles.DeepBlack);
        _privacyStylePicker.Items.Add(Loc.T("Net.BindPrivacyStyleBlack"));
        _privacyStylePicker.SelectedIndex = PrivacyHostShieldStyles.Clamp(settings.ProjectionPrivacyHostShieldStyle)
            == PrivacyHostShieldStyles.DeepBlack
            ? 1
            : 0;
        UpdatePrivacyStyleEnabled();

        ReloadTargets(targets);

        _resolutions.Add((0, 0));
        _resolutionPicker.Items.Add(ProjectionDisplayPresets.ResolutionLabel(0, 0));
        foreach (var (w, h) in ProjectionDisplayPresets.Resolutions)
        {
            _resolutions.Add((w, h));
            _resolutionPicker.Items.Add(ProjectionDisplayPresets.ResolutionLabel(w, h));
        }
        var rw = settings.ScreenExtendWidth > 0 ? settings.ScreenExtendWidth : 1920;
        var rh = settings.ScreenExtendHeight > 0 ? settings.ScreenExtendHeight : 1080;
        var rIdx = _resolutions.FindIndex(r => r.W == rw && r.H == rh);
        if (rIdx < 0 && rw > 0 && rh > 0)
        {
            _resolutions.Add((rw, rh));
            _resolutionPicker.Items.Add(ProjectionDisplayPresets.ResolutionLabel(rw, rh));
            rIdx = _resolutions.Count - 1;
        }
        _resolutionPicker.SelectedIndex = rIdx >= 0 ? rIdx : 0;

        foreach (var fps in ProjectionDisplayPresets.FrameRates)
        {
            _bitrates.Add(fps);
            _bitratePicker.Items.Add(ProjectionDisplayPresets.BitrateLabel(fps));
        }
        _bitratePicker.SelectedIndex = IndexOf(_bitrates, ProjectionDisplayPresets.RememberedFps(settings));

        foreach (var q in ProjectionDisplayPresets.JpegQualities)
        {
            _qualities.Add(q);
            _qualityPicker.Items.Add(ProjectionDisplayPresets.JpegQualityLabel(q));
        }
        _qualityPicker.SelectedIndex = IndexOf(_qualities, ProjectionDisplayPresets.RememberedJpegQuality(settings));

        StyleField(_targetPicker);
        StyleField(_resolutionPicker);
        StyleField(_bitratePicker);
        StyleField(_qualityPicker);
        StyleField(_privacyStylePicker);

        var cancel = MakeNormal(Loc.T("Dlg.Cancel"));
        cancel.Clicked += async (_, _) => await FinishAsync(null);
        var ok = MakePrimary(Loc.T("Net.BindOk"));
        ok.Clicked += async (_, _) => await FinishAsync(BuildChoice());

        var bodyChildren = new List<IView>
        {
            new Label
            {
                Text = string.Format(Loc.T("Net.BindHint"), remoteName),
                Style = TryStyle("DlgHint"),
                Margin = new Thickness(0, 0, 0, 6)
            },
            FieldLabel(Loc.T("Net.BindTarget")),
            _targetPicker
        };
        if (targetsFactory != null)
        {
            bodyChildren.Add(CheckRow(
                _relayCheck,
                "经本机中继（投到未直连的设备）"));
        }
        bodyChildren.Add(CheckRow(
            _privacyCheck,
            Loc.T("Net.BindPrivacy")));
        bodyChildren.Add(_privacyStyleLabel);
        bodyChildren.Add(_privacyStylePicker);
        bodyChildren.Add(FieldLabel(Loc.T("Net.BindResolution")));
        bodyChildren.Add(_resolutionPicker);
        bodyChildren.Add(FieldLabel(Loc.T("Net.BindBitrate")));
        bodyChildren.Add(_bitratePicker);
        bodyChildren.Add(FieldLabel(Loc.T("Net.BindQuality")));
        bodyChildren.Add(_qualityPicker);

        var stack = new VerticalStackLayout { Spacing = 10 };
        foreach (var c in bodyChildren)
            stack.Children.Add(c);
        _shell.Body = new ScrollView
        {
            Padding = new Thickness(20, 16, 20, 8),
            Content = stack
        };
        _shell.Footer = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.End,
            Children = { cancel, ok }
        };

        Content = _shell;
    }

    private void ReloadTargets(IReadOnlyList<RemoteBindingHelper.LayoutTarget> targets)
    {
        _targets = targets;
        _targetPicker.Items.Clear();
        foreach (var t in targets)
            _targetPicker.Items.Add(t.Label);
        var tIdx = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            if (string.Equals(targets[i].DeviceId, _preferredDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                tIdx = i;
                break;
            }
        }
        _targetPicker.SelectedIndex = targets.Count > 0 ? tIdx : -1;
    }

    public Task<RemoteProjectChoice?> WaitAsync() => _tcs.Task;

    private async Task FinishAsync(RemoteProjectChoice? choice)
    {
        _tcs.TrySetResult(choice);
        try { await Navigation.PopModalAsync(); }
        catch { /* ignore */ }
    }

    private static Label FieldLabel(string text) => new()
    {
        Text = text,
        Style = TryStyle("DlgSectionTitle"),
        Margin = new Thickness(0, 4, 0, 0)
    };

    private static void StyleField(Picker picker)
    {
        picker.HeightRequest = 40;
        if (Application.Current?.Resources.TryGetValue("Text", out var t) == true && t is Color tc)
            picker.TextColor = tc;
        if (Application.Current?.Resources.TryGetValue("Muted", out var m) == true && m is Color mc)
            picker.TitleColor = mc;
    }

    private static Button MakePrimary(string text)
    {
        var b = new Button { Text = text };
        if (TryStyle("DlgPrimaryBtn") is { } s) b.Style = s;
        return b;
    }

    private static Button MakeNormal(string text)
    {
        var b = new Button { Text = text };
        if (TryStyle("DlgNormalBtn") is { } s) b.Style = s;
        return b;
    }

    private static Style? TryStyle(string key)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Style s ? s : null;

    private RemoteProjectChoice BuildChoice()
    {
        var tIdx = Math.Clamp(_targetPicker.SelectedIndex, 0, Math.Max(0, _targets.Count - 1));
        var rIdx = Math.Clamp(_resolutionPicker.SelectedIndex, 0, _resolutions.Count - 1);
        var bIdx = Math.Clamp(_bitratePicker.SelectedIndex, 0, _bitrates.Count - 1);
        var qIdx = Math.Clamp(_qualityPicker.SelectedIndex, 0, _qualities.Count - 1);
        var (w, h) = _resolutions[rIdx];
        var t = _targets[tIdx];
        return new RemoteProjectChoice
        {
            DeviceId = t.DeviceId,
            Width = w,
            Height = h,
            Fps = _bitrates[bIdx],
            JpegQuality = _qualities[qIdx],
            OperatorRelay = _relayCheck.IsChecked == true,
            ViaOperatorRelay = t.PositionLabel.Contains("relay", StringComparison.OrdinalIgnoreCase)
                || t.Label.Contains("经本机", StringComparison.Ordinal),
            PrivacyHostShield = _privacyCheck.IsChecked == true,
            PrivacyHostShieldStyle = _privacyStyles.Count == 0
                ? PrivacyHostShieldStyles.Image
                : PrivacyHostShieldStyles.Clamp(
                    _privacyStyles[Math.Clamp(_privacyStylePicker.SelectedIndex, 0, _privacyStyles.Count - 1)])
        };
    }

    private void UpdatePrivacyStyleEnabled()
    {
        var on = _privacyCheck.IsChecked == true;
        _privacyStylePicker.IsEnabled = on;
        _privacyStyleLabel.Opacity = on ? 1 : 0.55;
    }

    /// <summary>复选框 + 可换行标签（对齐 Win CheckBox Content，避免 Switch 宽占位与截断）。</summary>
    private static Grid CheckRow(CheckBox check, string text)
    {
        var row = new Grid
        {
            ColumnSpacing = 8,
            Margin = new Thickness(0, 0, 0, 4),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            }
        };
        row.Add(check, 0, 0);
        row.Add(new Label
        {
            Text = text,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.WordWrap
        }, 1, 0);
        return row;
    }

    private static int IndexOf(IReadOnlyList<int> values, int want)
    {
        for (var i = 0; i < values.Count; i++)
            if (values[i] == want) return i;
        return values.Count > 0 ? 0 : -1;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _tcs.TrySetResult(null);
    }
}


