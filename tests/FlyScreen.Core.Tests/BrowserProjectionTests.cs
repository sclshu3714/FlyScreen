using FlyScreen.Services.ScreenExtend;
using Xunit;

namespace FlyScreen.Core.Tests;

public class BrowserProjectionTests
{
    [Fact]
    public void Wire_roundtrip_keeps_jpeg_payload()
    {
        var body = new byte[] { 1, 2, 3, 4, 5 };
        var packed = BrowserProjectionWire.Pack(
            BrowserProjectionWire.KindJpeg, true, 800, 600, 0, 0, 123, body);
        Assert.True(BrowserProjectionWire.TryUnpack(packed, out var kind, out var key,
            out var w, out var h, out _, out _, out var ts, out var payload));
        Assert.Equal(BrowserProjectionWire.KindJpeg, kind);
        Assert.True(key);
        Assert.Equal(800, w);
        Assert.Equal(600, h);
        Assert.Equal(123, ts);
        Assert.Equal(body, payload.ToArray());
    }

    [Fact]
    public void Hub_rejects_wrong_password_and_accepts_security_key()
    {
        var hub = new BrowserProjectionHub();
        hub.Configure("secret-key", remoteControl: true, audioSync: false, clipboardAllowed: true);
        Assert.False(hub.TryAuth("wrong", out _, out var err));
        Assert.Equal("安全密码不正确", err);
        Assert.True(hub.TryAuth("secret-key", out var token, out _));
        Assert.True(hub.TokenValid(token));
        hub.Stop();
        Assert.False(hub.TokenValid(token));
    }

    [Fact]
    public void Picker_lists_browser_first()
    {
        var target = ProjectionTarget.Browser();
        Assert.Equal(ProjectionTargetKind.Browser, target.Kind);
        Assert.Equal("浏览器", target.DisplayName);
        Assert.Null(target.PeerName);
    }

    [Fact]
    public void Url_list_starts_with_loopback_and_skips_password()
    {
        var lan = BrowserProjectionUrls.ListLanHttp();
        Assert.Contains("http://127.0.0.1:15157/", lan);
        Assert.All(lan, url => Assert.DoesNotContain("password", url, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(lan, url => url.Contains("169.254.", StringComparison.Ordinal));
    }
}
