using FlyScreen.Services;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
using Xunit;

namespace FlyScreen.Core.Tests;

[Collection("AppSettingsDataRoot")]
public sealed class BrowserProjectionTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "flyscreen-browser-test-" + Guid.NewGuid().ToString("N"));

    public BrowserProjectionTests()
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
        Assert.Contains(items, i => i.Group == "外网" && i.Url == BrowserProjectionWan.PublicUrl && i.CanCopy);
        BrowserProjectionWan.Reset();
        items = BrowserProjectionUrls.ListItems(new FlyScreen.Models.AppSettings());
        Assert.DoesNotContain(items, i => i.Group == "外网");
        var wanOn = new FlyScreen.Models.AppSettings { BrowserProjectionCloudflareWan = true };
        items = BrowserProjectionUrls.ListItems(wanOn);
        Assert.Contains(items, i => i.Group == "外网" && i.Url == "正在建立外网地址…" && !i.CanCopy);
        BrowserProjectionWan.PublicUrl = "https://abc-def.trycloudflare.com/";
        items = BrowserProjectionUrls.ListItems(wanOn);
        Assert.Contains(items, i => i.Group == "外网" && i.Url == "https://abc-def.trycloudflare.com/" && i.CanCopy);
        BrowserProjectionWan.MarkFailed("429");
        items = BrowserProjectionUrls.ListItems(wanOn);
        Assert.Contains(items, i => i.Group == "外网" && i.Url == "外网未建立，请用信令或局域网地址" && !i.CanCopy);
        BrowserProjectionWan.Reset();
        BrowserProjectionRelayViews.Reset();
    }

    [Fact]
    public void Signaling_view_urls_include_advertised_lan_and_overlay_endpoint()
    {
        BrowserProjectionRelayViews.Reset();
        var settings = new FlyScreen.Models.AppSettings
        {
            ConnectionEndpoints =
            [
                new FlyScreen.Models.ConnectionEndpoint
                {
                    Kind = FlyScreen.Models.ConnectionEndpoint.KindRelay,
                    Address = "172.16.2.84:8443"
                }
            ]
        };
        var deviceId = settings.EnsureRelayDeviceId();
        var overlayOnly = BrowserProjectionUrls.ListSignalingView(settings, deviceId);
        Assert.Contains("http://172.16.2.84:8443/view?device=" + deviceId, overlayOnly);

        BrowserProjectionRelayViews.Remember(
        [
            "http://192.168.31.10:8443",
            "http://172.16.2.84:8443"
        ]);
        var mixed = BrowserProjectionUrls.ListSignalingView(settings, deviceId);
        Assert.Contains("http://192.168.31.10:8443/view?device=" + deviceId, mixed);
        Assert.Contains("http://172.16.2.84:8443/view?device=" + deviceId, mixed);
        Assert.Equal(2, mixed.Count);
        BrowserProjectionRelayViews.Reset();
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
            BrowserProjectionWire.KindJpeg,
            BrowserProjectionWire.KindAudio,
            BrowserProjectionWire.KindAudio
        }, kinds);
        hub.Stop();
    }

    [Fact]
    public async Task Hub_sends_video_before_queued_audio()
    {
        var hub = new BrowserProjectionHub();
        hub.Configure("secret-key", remoteControl: true, audioSync: true, clipboardAllowed: true);
        var viewer = hub.AddViewer("test");
        hub.OfferAudio(new byte[] { 0, 1, 2, 3 }, 48000, 2);
        hub.OfferAudio(new byte[] { 4, 5, 6, 7 }, 48000, 2);
        hub.OfferFrame(new byte[] { 9, 9, 9 }, 8, 8, 2, ScreenExtendVideoCodec.Jpeg);

        var first = await viewer.WaitAsync(CancellationToken.None);
        Assert.NotNull(first.Binary);
        Assert.True(BrowserProjectionWire.TryUnpack(first.Binary, out var kind, out _,
            out _, out _, out _, out _, out _, out _));
        Assert.Equal(BrowserProjectionWire.KindJpeg, kind);
        hub.Stop();
    }

    [Fact]
    public async Task Hub_keeps_h264_frames_in_order_until_queue_overflows()
    {
        var hub = new BrowserProjectionHub();
        hub.Configure("secret-key", remoteControl: false, audioSync: false, clipboardAllowed: false);
        var viewer = hub.AddViewer("test");
        var key = new byte[] { 0, 0, 0, 1, 0x67, 0x42, 0, 0, 0, 1, 0x65, 0x88 };
        var p1 = new byte[] { 0, 0, 0, 1, 0x41, 0x01 };
        var p2 = new byte[] { 0, 0, 0, 1, 0x41, 0x02 };
        hub.OfferFrame(key, 8, 8, 1, ScreenExtendVideoCodec.H264);
        hub.OfferFrame(p1, 8, 8, 2, ScreenExtendVideoCodec.H264);
        hub.OfferFrame(p2, 8, 8, 3, ScreenExtendVideoCodec.H264);

        var bodies = new List<byte[]>();
        for (var i = 0; i < 3; i++)
        {
            var packet = await viewer.WaitAsync(CancellationToken.None);
            Assert.NotNull(packet.Binary);
            Assert.True(BrowserProjectionWire.TryUnpack(packet.Binary, out var kind, out _,
                out _, out _, out _, out _, out _, out var payload));
            Assert.Equal(BrowserProjectionWire.KindH264, kind);
            bodies.Add(payload.ToArray());
        }

        Assert.Equal(key, bodies[0]);
        Assert.Equal(p1, bodies[1]);
        Assert.Equal(p2, bodies[2]);
        hub.Stop();
    }
}
