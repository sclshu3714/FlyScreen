#if ANDROID
using Android.Graphics;
using Android.Widget;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// Android 投影从机全屏页。
/// 出画：可变 Bitmap 原地刷新。
/// 手势约定（避免与远程控制冲突）：
/// - 单指：始终远程控制（放大后按变换反算坐标）
/// - 双指：缩放 + 跟手平移画面
/// - 双击：复位 1×
/// 无远程控制且已放大时：单指改为拖动画布。
/// </summary>
public sealed class AndroidProjectionSinkPage : ContentPage
{
    private const double MinScale = 1.0;
    private const double MaxScale = 5.0;

    private readonly ScreenExtendService _service;
    private readonly string _peer;
    private readonly Image _image;
    private readonly Label _waiting;
    private readonly Label _hint;
    private readonly ScreenExtendReverseMoveGate _gate = new();
    private ImageView? _nativeView;
    private Bitmap? _frameBitmap;
    private int _contentW;
    private int _contentH;
    private int _presentBusy;
    private byte[]? _pendingJpeg;
    private int _pendingKind;
    private bool _closing;

    private double _viewScale = 1;
    private double _tx;
    private double _ty;
    private double _pinchStartScale = 1;
    private double _pinchStartTx;
    private double _pinchStartTy;
    private Microsoft.Maui.Graphics.Point _pinchStartOrigin;
    private bool _pinching;
    private double _lastNx = 0.5;
    private double _lastNy = 0.5;
    private double _panPrevX;
    private double _panPrevY;

    public AndroidProjectionSinkPage(ScreenExtendService service, string peer)
    {
        _service = service;
        _peer = peer.Trim();
        Title = "投影";
        BackgroundColor = Colors.Black;

        _image = new Image
        {
            Aspect = Aspect.AspectFit,
            BackgroundColor = Colors.Black,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            AnchorX = 0.5,
            AnchorY = 0.5
        };
        _image.HandlerChanged += (_, _) =>
        {
            BindNative();
            ApplyViewTransform();
        };
        HandlerChanged += (_, _) =>
        {
            BindNative();
            ApplyViewTransform();
        };

        _waiting = new Label
        {
            Text = "等待投影画面…",
            TextColor = Colors.White,
            Opacity = 0.7,
            FontSize = 18,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        _hint = new Label
        {
            Text = "单指远程控制 · 双指缩放拖移 · 双击复位",
            TextColor = Colors.White,
            Opacity = 0.45,
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 24),
            InputTransparent = true
        };

        var layer = new Grid();
        layer.Children.Add(_image);
        layer.Children.Add(_waiting);
        layer.Children.Add(_hint);

        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += OnPinch;
        layer.GestureRecognizers.Add(pinch);

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPan;
        layer.GestureRecognizers.Add(pan);

        var dbl = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        dbl.Tapped += OnDoubleTapped;
        layer.GestureRecognizers.Add(dbl);

        var tap = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
        tap.Tapped += OnTapped;
        layer.GestureRecognizers.Add(tap);

        Content = layer;
    }

    public void PresentJpeg(byte[] jpeg, int width, int height)
    {
        if (_closing || jpeg.Length == 0) return;
        _ = (width, height);
        Volatile.Write(ref _pendingJpeg, jpeg);
        Volatile.Write(ref _pendingKind, 1);
        KickPresent();
    }

    public void PresentBgra(byte[] bgra, int width, int height, int stride)
        => _ = (bgra, width, height, stride);

    private void KickPresent()
    {
        if (_closing) return;
        if (Interlocked.CompareExchange(ref _presentBusy, 1, 0) != 0) return;
        MainThread.BeginInvokeOnMainThread(PresentLoop);
    }

    private void PresentLoop()
    {
        try
        {
            while (!_closing)
            {
                var kind = Interlocked.Exchange(ref _pendingKind, 0);
                if (kind == 0) break;

                BindNative();
                if (_nativeView == null)
                {
                    Interlocked.CompareExchange(ref _pendingKind, kind, 0);
                    break;
                }

                if (kind != 1) continue;
                var jpeg = Interlocked.Exchange(ref _pendingJpeg, null);
                if (jpeg is { Length: > 0 })
                    PresentJpegNative(jpeg);

                // SetImageBitmap 后 MAUI 可能冲掉 Scale/Translation，每帧重贴
                ApplyViewTransform();
            }
        }
        finally
        {
            Interlocked.Exchange(ref _presentBusy, 0);
            if (!_closing && Volatile.Read(ref _pendingKind) != 0)
                KickPresent();
        }
    }

    private void BindNative()
    {
        if (_image.Handler?.PlatformView is ImageView iv)
        {
            _nativeView = iv;
            try { iv.SetScaleType(ImageView.ScaleType.FitCenter); } catch { /* ignore */ }
        }
    }

    private void PresentJpegNative(byte[] jpeg)
    {
        try
        {
            if (_frameBitmap is { IsRecycled: false } existing)
            {
                var opts = new BitmapFactory.Options
                {
                    InBitmap = existing,
                    InMutable = true,
                    InPreferredConfig = Bitmap.Config.Argb8888
                };
                try
                {
                    var reused = BitmapFactory.DecodeByteArray(jpeg, 0, jpeg.Length, opts);
                    if (reused != null)
                    {
                        if (!ReferenceEquals(reused, existing))
                            SwapDisplayed(reused);
                        else
                        {
                            _contentW = existing.Width;
                            _contentH = existing.Height;
                            existing.PrepareToDraw();
                            _nativeView!.Invalidate();
                        }

                        _waiting.IsVisible = false;
                        return;
                    }
                }
                catch (Java.Lang.IllegalArgumentException)
                {
                    /* size changed */
                }
            }

            var decoded = BitmapFactory.DecodeByteArray(jpeg, 0, jpeg.Length,
                new BitmapFactory.Options { InMutable = true, InPreferredConfig = Bitmap.Config.Argb8888 });
            if (decoded == null) return;
            if (!decoded.IsMutable)
            {
                var copy = decoded.Copy(Bitmap.Config.Argb8888!, true);
                decoded.Recycle();
                if (copy == null) return;
                decoded = copy;
            }

            SwapDisplayed(decoded);
            _waiting.IsVisible = false;
        }
        catch
        {
            /* ignore */
        }
    }

    private void SwapDisplayed(Bitmap next)
    {
        var old = _frameBitmap;
        _frameBitmap = next;
        _contentW = next.Width;
        _contentH = next.Height;
        next.PrepareToDraw();
        _nativeView!.SetImageBitmap(next);
        _nativeView.Invalidate();
        if (old != null && !ReferenceEquals(old, next))
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    await Task.Delay(32).ConfigureAwait(true);
                    if (!ReferenceEquals(_frameBitmap, old))
                        old.Recycle();
                }
                catch { /* ignore */ }
            });
        }
    }

    private void ApplyViewTransform()
    {
        // 直接写属性；避免在出画路径里被清掉后不恢复
        if (Math.Abs(_image.Scale - _viewScale) > 0.0001)
            _image.Scale = _viewScale;
        if (Math.Abs(_image.TranslationX - _tx) > 0.1)
            _image.TranslationX = _tx;
        if (Math.Abs(_image.TranslationY - _ty) > 0.1)
            _image.TranslationY = _ty;
    }

    private void ClampTranslation()
    {
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2)
            return;
        if (_viewScale <= MinScale + 0.001)
        {
            _viewScale = MinScale;
            _tx = 0;
            _ty = 0;
            return;
        }

        var maxX = ve.Width * (_viewScale - 1) * 0.5;
        var maxY = ve.Height * (_viewScale - 1) * 0.5;
        _tx = Math.Clamp(_tx, -maxX, maxX);
        _ty = Math.Clamp(_ty, -maxY, maxY);
    }

    private void ResetView()
    {
        _viewScale = 1;
        _tx = 0;
        _ty = 0;
        ApplyViewTransform();
    }

    /// <summary>触点（相对 Content）→ 画面内容 0..1（含 AspectFit 与缩放平移反算）。</summary>
    private bool TryMapToContent(double px, double py, out double nx, out double ny)
    {
        nx = ny = 0.5;
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2)
            return false;

        var w = ve.Width;
        var h = ve.Height;
        var cx = w * 0.5;
        var cy = h * 0.5;
        var scale = Math.Max(0.01, _viewScale);

        // 逆变换：Translation 后 Scale(中心)
        var lx = (px - _tx - cx) / scale + cx;
        var ly = (py - _ty - cy) / scale + cy;

        // AspectFit 内容区
        var bw = _contentW > 0 ? _contentW : w;
        var bh = _contentH > 0 ? _contentH : h;
        var fit = Math.Min(w / bw, h / bh);
        var dw = bw * fit;
        var dh = bh * fit;
        var ox = (w - dw) * 0.5;
        var oy = (h - dh) * 0.5;
        if (dw < 1 || dh < 1) return false;

        nx = (lx - ox) / dw;
        ny = (ly - oy) / dh;
        if (nx is < -0.05 or > 1.05 || ny is < -0.05 or > 1.05)
            return false;
        nx = Math.Clamp(nx, 0, 1);
        ny = Math.Clamp(ny, 0, 1);
        return true;
    }

    private void OnPinch(object? sender, PinchGestureUpdatedEventArgs e)
    {
        if (_closing) return;
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2) return;

        switch (e.Status)
        {
            case GestureStatus.Started:
                _pinching = true;
                _pinchStartScale = _viewScale;
                _pinchStartTx = _tx;
                _pinchStartTy = _ty;
                _pinchStartOrigin = e.ScaleOrigin;
                break;
            case GestureStatus.Running:
            {
                var nextScale = Math.Clamp(_pinchStartScale * e.Scale, MinScale, MaxScale);
                // 以起捏点为锚：缩放后把该点仍留在手指下，并叠加 Origin 位移做双指拖移
                var w = ve.Width;
                var h = ve.Height;
                var o0x = _pinchStartOrigin.X * w;
                var o0y = _pinchStartOrigin.Y * h;
                var o1x = e.ScaleOrigin.X * w;
                var o1y = e.ScaleOrigin.Y * h;
                var cx = w * 0.5;
                var cy = h * 0.5;

                // 起捏时内容点（未加当前 tx/ty 的中心缩放模型）
                var contentX = (o0x - _pinchStartTx - cx) / Math.Max(0.01, _pinchStartScale) + cx;
                var contentY = (o0y - _pinchStartTy - cy) / Math.Max(0.01, _pinchStartScale) + cy;

                _viewScale = nextScale;
                // 希望 content 点映射到当前手指 Origin
                _tx = o1x - ((contentX - cx) * nextScale + cx);
                _ty = o1y - ((contentY - cy) * nextScale + cy);
                ClampTranslation();
                ApplyViewTransform();
                break;
            }
            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                _pinching = false;
                ClampTranslation();
                ApplyViewTransform();
                break;
        }
    }

    private void OnPan(object? sender, PanUpdatedEventArgs e)
    {
        if (_closing || _pinching) return;
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2) return;

        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _panPrevX = 0;
                _panPrevY = 0;
                break;
            case GestureStatus.Running:
            {
                var ddx = e.TotalX - _panPrevX;
                var ddy = e.TotalY - _panPrevY;
                _panPrevX = e.TotalX;
                _panPrevY = e.TotalY;

                // 有远程控制：单指只做控制，绝不拖动画布
                if (_service.CanSendReverseInput)
                {
                    if (!TryMapDeltaToContent(ddx, ddy, ve, out var nx, out var ny))
                        return;
                    _lastNx = nx;
                    _lastNy = ny;
                    if (!_gate.ShouldSendMove(_lastNx, _lastNy)) return;
                    _ = _service.SendReverseMoveAsync(_lastNx, _lastNy);
                    return;
                }

                // 无远程控制：放大后单指拖动画布
                if (_viewScale > MinScale + 0.02)
                {
                    _tx += ddx;
                    _ty += ddy;
                    ClampTranslation();
                    ApplyViewTransform();
                }

                break;
            }
        }
    }

    private bool TryMapDeltaToContent(double ddx, double ddy, VisualElement ve, out double nx, out double ny)
    {
        // 用当前逻辑点 + 屏幕 delta / (scale * contentFit) 推进
        var w = ve.Width;
        var h = ve.Height;
        var bw = _contentW > 0 ? _contentW : w;
        var bh = _contentH > 0 ? _contentH : h;
        var fit = Math.Min(w / bw, h / bh);
        var dw = Math.Max(1, bw * fit);
        var dh = Math.Max(1, bh * fit);
        var scale = Math.Max(0.01, _viewScale);
        nx = Math.Clamp(_lastNx + ddx / (dw * scale), 0, 1);
        ny = Math.Clamp(_lastNy + ddy / (dh * scale), 0, 1);
        return true;
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_closing) return;
        ResetView();
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (_closing || !_service.CanSendReverseInput) return;
        try
        {
            var pos = e.GetPosition(Content);
            if (pos is { } p && TryMapToContent(p.X, p.Y, out var nx, out var ny))
            {
                _lastNx = nx;
                _lastNy = ny;
            }
        }
        catch { /* ignore */ }

        _ = TapAsync(_lastNx, _lastNy);
    }

    private async Task TapAsync(double nx, double ny)
    {
        try
        {
            await _service.SendReverseMoveAsync(nx, ny).ConfigureAwait(false);
            await _service.SendReverseButtonAsync(nx, ny, button: 0, down: true).ConfigureAwait(false);
            await _service.SendReverseButtonAsync(nx, ny, button: 0, down: false).ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CloseAsync();
        return true;
    }

    public async Task CloseAsync()
    {
        if (_closing) return;
        _closing = true;
        try
        {
            await _service.StopSessionAsync(_peer, "sink-close").ConfigureAwait(true);
        }
        catch { /* ignore */ }

        try
        {
            _nativeView?.SetImageBitmap(null);
            _frameBitmap?.Recycle();
            _frameBitmap = null;
        }
        catch { /* ignore */ }

        try
        {
            if (Navigation.ModalStack.Contains(this))
                await Navigation.PopModalAsync(animated: true).ConfigureAwait(true);
        }
        catch { /* ignore */ }
    }
}
#endif
