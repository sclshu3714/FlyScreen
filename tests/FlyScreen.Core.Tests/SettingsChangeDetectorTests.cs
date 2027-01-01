using FlyScreen.Models;
using FlyScreen.Services;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>「应用」差异检测：只有真正变化的设置才触发对应子系统重刷/广播。</summary>
public class SettingsChangeDetectorTests
{
    private static AppSettings NewSettings() => new()
    {
        MachineSlots = ["A", "", "", ""],
        ConnectionEndpoints = [],
        RemoteBindings = []
    };

    [Fact]
    public void Unchanged_settings_report_none()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);

        Assert.Equal(SettingsChange.None, snapshot.Diff(settings));
    }

    [Fact]
    public void Theme_change_reports_appearance_only()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.UiTheme = "Dark";

        var change = snapshot.Diff(settings);

        Assert.True(change.Has(SettingsChange.Appearance));
        Assert.False(change.Has(SettingsChange.Language));
        Assert.False(change.Has(SettingsChange.Layout));
        Assert.False(change.Has(SettingsChange.Behavior));
    }

    [Fact]
    public void Wallpaper_change_reports_appearance()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.UiWallpaperPath = "Ui/Wallpaper/x.jpg";

        Assert.True(snapshot.Diff(settings).Has(SettingsChange.Appearance));
    }

    [Fact]
    public void Language_change_reports_language_only()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.UiLanguage = "en-US";

        var change = snapshot.Diff(settings);

        Assert.True(change.Has(SettingsChange.Language));
        Assert.False(change.Has(SettingsChange.Appearance));
    }

    [Fact]
    public void Slot_change_reports_layout()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.MachineSlots = ["A", "B", "", ""];

        var change = snapshot.Diff(settings);

        Assert.True(change.Has(SettingsChange.Layout));
        Assert.False(change.Has(SettingsChange.Networking));
    }

    [Fact]
    public void Port_and_nic_change_report_networking()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.TcpPort += 1;
        settings.PreferredNicId = "nic-2";

        Assert.True(snapshot.Diff(settings).Has(SettingsChange.Networking));
    }

    [Fact]
    public void Browser_port_change_does_not_restart_peer_network()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.BrowserPort = 18000;

        var change = snapshot.Diff(settings);
        Assert.Equal(SettingsChange.None, change);
        Assert.False(change.Has(SettingsChange.Networking));
    }

    [Fact]
    public void Security_key_change_reports_key()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.SecurityKey = "another-key";

        var change = snapshot.Diff(settings);

        Assert.True(change.Has(SettingsChange.SecurityKey));
        Assert.False(change.Has(SettingsChange.Behavior));
    }

    [Fact]
    public void Autostart_change_reports_autostart()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.AutoStart = !settings.AutoStart;

        var change = snapshot.Diff(settings);

        Assert.True(change.Has(SettingsChange.AutoStart));
        Assert.False(change.Has(SettingsChange.Behavior));
    }

    [Fact]
    public void Behavior_toggle_reports_behavior()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.BlockScreenSaver = !settings.BlockScreenSaver;
        settings.EasyMouse = !settings.EasyMouse;

        var change = snapshot.Diff(settings);

        Assert.True(change.Has(SettingsChange.Behavior));
        Assert.False(change.Has(SettingsChange.Layout));
    }

    [Fact]
    public void Local_only_memory_fields_do_not_count_as_changes()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        // 投影记忆项、修订号由同步自身维护，不应触发任何重刷
        settings.ScreenExtendPeer = "B";
        settings.ScreenExtendJpegQuality = 55;
        settings.LayoutRevision = 12345;
        settings.BehaviorRevision = 999;

        Assert.Equal(SettingsChange.None, snapshot.Diff(settings));
    }

    [Fact]
    public void Multiple_changes_are_combined()
    {
        var settings = NewSettings();
        var snapshot = SettingsSnapshot.Capture(settings);
        settings.UiLanguage = "en-US";
        settings.MachineSlots = ["A", "B", "", ""];
        settings.TcpPort += 1;
        settings.WrapMouse = !settings.WrapMouse;

        var change = snapshot.Diff(settings);

        Assert.Equal(
            SettingsChange.Language | SettingsChange.Layout | SettingsChange.Networking | SettingsChange.Behavior,
            change);
    }
}
