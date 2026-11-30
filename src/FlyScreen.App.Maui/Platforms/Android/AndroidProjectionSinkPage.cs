#if ANDROID
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>Android 投影从机：全屏显示 JPEG 帧，触控回传 ScreenExtendInput。</summary>
public sealed class AndroidProjectionSinkPage : ContentPage
{
    private readonly ScreenExtendService _service;
    private readonly string _peer;
    private readonly Image _image;
    private readonly Label _waiting;
    private readonly Label _hint;
    private readonly ScreenExtendReverseMoveGate _gate = new();
    private bool _closing;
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
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill
        };
        _waiting = new Label
        {
            Text = "等待投影画面…",
            TextColor = Colors.White,
            Opacity = 0.7,
            FontSize = 18,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        _hint = new Label
        {
            Text = "返回键结束投影",
            TextColor = Colors.White,
            Opacity = 0.45,
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 24)
        };

        var layer = new Grid();
        layer.Children.Add(_image);
        layer.Children.Add(_waiting);
        layer.Children.Add(_hint);

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPan;
        layer.GestureRecognizers.Add(pan);

        var tap = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
        tap.Tapped += OnTapped;
        layer.GestureRecognizers.Add(tap);

        Content = layer;
    }

    public void PresentJpeg(byte[] jpeg, int width, int height)
    {
        if (_closing || jpeg.Length == 0) return;
        try
        {
            _waiting.IsVisible = false;
            _image.Source = ImageSource.FromStream(() => new MemoryStream(jpeg));
            _ = (width, height);
        }
        catch
        {
            /* ignore decode */
        }
    }

    /// <summary>H.264 软解后的 BGRA → 临时 BMP 流展示（避免另引平台 ImageView 写像素）。</summary>
    public void PresentBgra(byte[] bgra, int width, int height, int stride)
    {
        if (_closing || bgra.Length == 0 || width <= 0 || height <= 0) return;
        try
        {
            var bmp = BgraToBmp(bgra, width, height, stride);
            if (bmp == null) return;
            _waiting.IsVisible = false;
            _image.Source = ImageSource.FromStream(() => new MemoryStream(bmp));
        }
        catch
        {
            /* ignore */
        }
    }

    private static byte[]? BgraToBmp(byte[] bgra, int width, int height, int stride)
    {
        try
        {
            var rowSize = ((width * 3 + 3) / 4) * 4;
            var pixelBytes = rowSize * height;
            var fileSize = 54 + pixelBytes;
            var bmp = new byte[fileSize];
            // BITMAPFILEHEADER
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            BitConverter.TryWriteBytes(bmp.AsSpan(2, 4), fileSize);
            BitConverter.TryWriteBytes(bmp.AsSpan(10, 4), 54);
            // BITMAPINFOHEADER
            BitConverter.TryWriteBytes(bmp.AsSpan(14, 4), 40);
            BitConverter.TryWriteBytes(bmp.AsSpan(18, 4), width);
            BitConverter.TryWriteBytes(bmp.AsSpan(22, 4), height); // bottom-up
            BitConverter.TryWriteBytes(bmp.AsSpan(26, 2), (short)1);
            BitConverter.TryWriteBytes(bmp.AsSpan(28, 2), (short)24);
            BitConverter.TryWriteBytes(bmp.AsSpan(34, 4), pixelBytes);

            for (var y = 0; y < height; y++)
            {
                var srcY = height - 1 - y;
                var src = srcY * stride;
                var dst = 54 + y * rowSize;
                for (var x = 0; x < width; x++)
                {
                    var si = src + x * 4;
                    var di = dst + x * 3;
                    bmp[di] = bgra[si];
                    bmp[di + 1] = bgra[si + 1];
                    bmp[di + 2] = bgra[si + 2];
                }
            }

            return bmp;
        }
        catch
        {
            return null;
        }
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
            if (Navigation.ModalStack.Contains(this))
                await Navigation.PopModalAsync(animated: true).ConfigureAwait(true);
        }
        catch { /* ignore */ }
    }

    private void OnPan(object? sender, PanUpdatedEventArgs e)
    {
        if (_closing || !_service.CanSendReverseInput) return;
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2) return;

        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _panPrevX = 0;
                _panPrevY = 0;
                break;
            case GestureStatus.Running:
            case GestureStatus.Completed:
                var ddx = e.TotalX - _panPrevX;
                var ddy = e.TotalY - _panPrevY;
                _panPrevX = e.TotalX;
                _panPrevY = e.TotalY;
                _lastNx = Math.Clamp(_lastNx + ddx / ve.Width, 0, 1);
                _lastNy = Math.Clamp(_lastNy + ddy / ve.Height, 0, 1);
                if (!_gate.ShouldSendMove(_lastNx, _lastNy)) return;
                _ = _service.SendReverseMoveAsync(_lastNx, _lastNy);
                break;
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (_closing || !_service.CanSendReverseInput) return;
        try
        {
            var pos = e.GetPosition(Content);
            if (pos is { } p && Content is VisualElement ve && ve.Width > 1 && ve.Height > 1)
            {
                _lastNx = Math.Clamp(p.X / ve.Width, 0, 1);
                _lastNy = Math.Clamp(p.Y / ve.Height, 0, 1);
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
}
#endif
