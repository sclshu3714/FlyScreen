using FlyScreen.Services.Network;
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
        var custom = BrowserProjectionUrls.ListItems(new FlyScreen.Models.AppSettings { BrowserPort = 18000 });
        Assert.Contains(custom, i => i.Group == "局域网" && i.Url == "http://127.0.0.1:18000/");
        Assert.All(lan, url => Assert.DoesNotContain("password", url, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(lan, url => url.Contains("169.254.", StringComparison.Ordinal));
    }

    [Fact]
    public void Quick_tunnel_url_is_normalized()
    {
        Assert.Null(BrowserProjectionWan.TryParseQuickTunnelUrl("no url here"));
        Assert.Equal(
            "https://abc-def.trycloudflare.com/",
            BrowserProjectionWan.TryParseQuickTunnelUrl("INF |  https://ABC-DEF.trycloudflare.com"));
        BrowserProjectionWan.PublicUrl = "https://abc-def.trycloudflare.com/";
        var items = BrowserProjectionUrls.ListItems(new FlyScreen.Models.AppSettings());
        Assert.Contains(items, i => i.Group == "外网" && i.Url == BrowserProjectionWan.PublicUrl);
        BrowserProjectionWan.PublicUrl = null;
        items = BrowserProjectionUrls.ListItems(new FlyScreen.Models.AppSettings());
        Assert.DoesNotContain(items, i => i.Group == "外网");
    }

    [Fact]
    public void Hub_set_features_updates_hello_without_resetting_token()
    {
        var hub = new BrowserProjectionHub();
        hub.Configure("secret-key", remoteControl: false, audioSync: false, clipboardAllowed: false);
        Assert.True(hub.TryAuth("secret-key", out var token, out _));
        hub.SetFeatures(remoteControl: true, audioSync: true, clipboardAllowed: true);
        Assert.True(hub.TokenValid(token));
        Assert.Contains("\"remoteControl\":true", hub.HelloJson(), StringComparison.Ordinal);
        Assert.Contains("\"audio\":true", hub.HelloJson(), StringComparison.Ordinal);
        hub.Stop();
    }

    [Fact]
    public async Task Hub_offer_json_reaches_viewer()
    {
        var hub = new BrowserProjectionHub();
        hub.Configure("secret-key", remoteControl: true, audioSync: false, clipboardAllowed: true);
        var viewer = hub.AddViewer("test");
        hub.OfferJson("{\"type\":\"state\",\"fps\":30}");
        var packet = await viewer.WaitAsync(CancellationToken.None);
        Assert.Contains(packet.Json, j => j.Contains("\"type\":\"state\"", StringComparison.Ordinal));
        hub.Stop();
    }

    [Fact]
    public async Task Hub_keeps_audio_when_video_frames_overwrite()
    {
        var hub = new BrowserProjectionHub();
        hub.Configure("secret-key", remoteControl: true, audioSync: true, clipboardAllowed: true);
        var viewer = hub.AddViewer("test");
        hub.OfferFrame(new byte[] { 1, 2, 3 }, 8, 8, 1, ScreenExtendVideoCodec.Jpeg);
        hub.OfferAudio(new byte[] { 0, 1, 2, 3 }, 48000, 2);
        hub.OfferAudio(new byte[] { 4, 5, 6, 7 }, 48000, 2);
        hub.OfferFrame(new byte[] { 9, 9, 9 }, 8, 8, 2, ScreenExtendVideoCodec.Jpeg);

        var kinds = new List<byte>();
        for (var i = 0; i < 3; i++)
        {
            var packet = await viewer.WaitAsync(CancellationToken.None);
            Assert.NotNull(packet.Binary);
            Assert.True(BrowserProjectionWire.TryUnpack(packet.Binary, out var kind, out _,
                out _, out _, out _, out _, out _, out _));
            kinds.Add(kind);
        }

        Assert.Equal(new byte[]
        {
            BrowserProjectionWire.KindAudio,
            BrowserProjectionWire.KindAudio,
            BrowserProjectionWire.KindJpeg
        }, kinds);
        hub.Stop();
    }
}
