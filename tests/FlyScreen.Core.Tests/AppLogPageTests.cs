using FlyScreen.Services;
using Xunit;

namespace FlyScreen.Core.Tests;

[Collection("AppSettingsDataRoot")]
public sealed class AppLogPageTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "flyscreen-log-test-" + Guid.NewGuid().ToString("N"));

    public AppLogPageTests()
    {
        Directory.CreateDirectory(_root);
        FlyScreenDataPaths.SetDataRoot(_root);
        AppLog.Clear();
    }

    public void Dispose()
    {
        try { AppLog.Clear(); } catch { /* ignore */ }
        FlyScreenDataPaths.SetDataRoot(null);
        try { Directory.Delete(_root, recursive: true); }
        catch { /* ignore */ }
    }

    [Fact]
    public void GetPage_LatestIncludesDiskHistoryBeyondMemoryRing()
    {
        for (var i = 1; i <= 250; i++)
            AppLog.Info($"hist-{i:000}");

        AppLog.Flush();

        var latest = AppLog.GetPage(0, AppLog.DefaultPageSize);
        Assert.Equal(250, latest.TotalCount);
        Assert.Equal(3, latest.TotalPages);
        Assert.Equal(100, latest.Items.Count);
        Assert.Equal("hist-151", latest.Items[0].Message);
        Assert.Equal("hist-250", latest.Items[^1].Message);

        var older = AppLog.GetPage(1, AppLog.DefaultPageSize);
        Assert.Equal(100, older.Items.Count);
        Assert.Equal("hist-051", older.Items[0].Message);
        Assert.Equal("hist-150", older.Items[^1].Message);
        Assert.True(older.Items[^1].Time <= latest.Items[0].Time);
    }

    [Fact]
    public void GetPage_DoesNotDuplicateMemoryAndDisk()
    {
        AppLog.Info("once-a");
        AppLog.Info("once-b");
        AppLog.Flush();

        var page = AppLog.GetPage(0, AppLog.DefaultPageSize);
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(["once-a", "once-b"], page.Items.Select(e => e.Message).ToArray());
    }
}
