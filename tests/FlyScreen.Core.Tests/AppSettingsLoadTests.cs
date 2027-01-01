using FlyScreen.Models;
using FlyScreen.Services;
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
