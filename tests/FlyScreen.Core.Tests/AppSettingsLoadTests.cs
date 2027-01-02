using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.ScreenExtend;
using Xunit;

namespace FlyScreen.Core.Tests;

[Collection("AppSettingsDataRoot")]
public sealed class AppSettingsLoadTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "flyscreen-settings-test-" + Guid.NewGuid().ToString("N"));

    public AppSettingsLoadTests()
    {
        Directory.CreateDirectory(_root);
        FlyScreenDataPaths.SetDataRoot(_root);
    }

    public void Dispose()
    {
        FlyScreenDataPaths.SetDataRoot(null);
        try { Directory.Delete(_root, recursive: true); }
        catch { /* ignore */ }
    }

    [Fact]
    public void First_install_generates_and_persists_security_key()
    {
        Assert.False(File.Exists(AppSettings.SettingsPath));
        var loaded = AppSettings.Load();
        Assert.False(string.IsNullOrWhiteSpace(loaded.SecurityKey));
        Assert.True(File.Exists(AppSettings.SettingsPath));

        var again = AppSettings.Load();
        Assert.Equal(loaded.SecurityKey, again.SecurityKey);
    }

    [Fact]
    public void Existing_settings_keep_security_key_across_reload()
    {
        var first = AppSettings.Load();
        var key = first.SecurityKey;
        first.MachineNameOverride = "KEEP-ME";
        first.SaveNow();

        var loaded = AppSettings.Load();
        Assert.Equal(key, loaded.SecurityKey);
        Assert.Equal("KEEP-ME", loaded.MachineNameOverride);
    }

    [Fact]
    public void Missing_security_key_field_does_not_generate_a_new_key()
    {
        File.WriteAllText(AppSettings.SettingsPath, """{"RelayDeviceId":"abc"}""");
        var loaded = AppSettings.Load();
        Assert.True(string.IsNullOrWhiteSpace(loaded.SecurityKey));

        loaded.MachineNameOverride = "SHOULD-NOT-WRITE-EMPTY-KEY";
        loaded.SaveNow();
        Assert.Equal("""{"RelayDeviceId":"abc"}""", File.ReadAllText(AppSettings.SettingsPath));
    }

    [Fact]
    public void Empty_security_key_is_restored_from_backup()
    {
        var first = AppSettings.Load();
        var key = first.SecurityKey;
        first.SaveNow();
        File.WriteAllText(AppSettings.SettingsPath, """{"SecurityKey":"","RelayDeviceId":"abc"}""");

        var loaded = AppSettings.Load();
        Assert.Equal(key, loaded.SecurityKey);

        var disk = File.ReadAllText(AppSettings.SettingsPath);
        Assert.Contains(key, disk, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_refuses_to_overwrite_disk_key_with_empty()
    {
        var first = AppSettings.Load();
        var key = first.SecurityKey;
        first.SaveNow();

        first.SecurityKey = "";
        first.MachineNameOverride = "KEEP-DISK-KEY";
        first.SaveNow();

        var loaded = AppSettings.Load();
        Assert.Equal(key, loaded.SecurityKey);
        Assert.Equal("KEEP-DISK-KEY", loaded.MachineNameOverride);
    }

    [Fact]
    public void Throwaway_settings_must_not_overwrite_user_security_key()
    {
        var first = AppSettings.Load();
        var key = first.SecurityKey;
        first.MachineNameOverride = "KEEP-ME";
        first.SaveNow();

        var throwaway = new AppSettings { BrowserPort = 18000 };
        _ = BrowserProjectionUrls.ListItems(throwaway);
        _ = throwaway.EnsureRelayDeviceId();

        var loaded = AppSettings.Load();
        Assert.Equal(key, loaded.SecurityKey);
        Assert.Equal("KEEP-ME", loaded.MachineNameOverride);
        Assert.NotEqual(18000, loaded.BrowserPort);
    }

    [Fact]
    public void Corrupt_settings_do_not_overwrite_file_or_invent_a_key()
    {
        const string junk = "{ this is not json";
        File.WriteAllText(AppSettings.SettingsPath, junk);

        var loaded = AppSettings.Load();
        Assert.True(loaded.PersistBlocked);
        Assert.True(string.IsNullOrWhiteSpace(loaded.SecurityKey));

        loaded.SecurityKey = "SHOULD-NOT-WRITE";
        loaded.SaveNow();
        Assert.Equal(junk, File.ReadAllText(AppSettings.SettingsPath));
    }
}

[CollectionDefinition("AppSettingsDataRoot", DisableParallelization = true)]
public sealed class AppSettingsDataRootCollection;
