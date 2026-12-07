using FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>
/// 桌面级播放器浮窗（MAUI Window，无主窗 Owner）。
/// 手机/平板上 OpenWindow 可能受限，调用方应自行降级。
/// </summary>
public sealed class MediaDesktopFloatHost
{
    private const double DefaultPipWidth = 480;
    private const double DefaultPipHeight = 270;

    private Window? _window;
    private ContentPage? _page;
    private View? _content;
    private MediaFloatMode _mode;
    private Rect _pipBounds;
    private bool _closing;

    public MediaFloatMode Mode => _mode;
    public bool IsOpen => _window is not null;
    public event EventHandler? Closed;
    public event EventHandler<MediaFloatMode>? ModeChanged;

    public void Show(View content, MediaFloatMode mode, string? title = null)
    {
        if (mode == MediaFloatMode.None)
        {
            Close();
            return;
        }

        if (_window is not null)
        {
            ApplyMode(mode);
            return;
        }

        _content = content;
        _page = new ContentPage
        {
            Content = content,
            BackgroundColor = Colors.Black,
            Padding = 0
        };
        NavigationPage.SetHasNavigationBar(_page, false);

        if (_pipBounds.Width <= 0)
            _pipBounds = new Rect(80, 80, DefaultPipWidth, DefaultPipHeight);

        _window = new Window(_page)
        {
            Title = string.IsNullOrWhiteSpace(title) ? "画中画" : title,
            Width = _pipBounds.Width,
            Height = _pipBounds.Height,
            X = _pipBounds.X,
            Y = _pipBounds.Y
        };
        _window.Destroying += (_, _) =>
        {
            if (!_closing) Close();
        };

        var app = Application.Current
            ?? throw new InvalidOperationException("Application.Current is null");
        _mode = mode;
        app.OpenWindow(_window);
        ApplyMode(mode);
        ModeChanged?.Invoke(this, mode);
    }

    public void ApplyMode(MediaFloatMode mode)
    {
        if (mode == MediaFloatMode.None)
        {
            Close();
            return;
        }

        var win = _window;
        if (win is null) return;

        if (mode == MediaFloatMode.Pip)
        {
            win.Width = _pipBounds.Width > 0 ? _pipBounds.Width : DefaultPipWidth;
            win.Height = _pipBounds.Height > 0 ? _pipBounds.Height : DefaultPipHeight;
            win.X = _pipBounds.X;
            win.Y = _pipBounds.Y;
        }
        else
        {
            // Maximized / Fullscreen：尽量铺满；具体置顶/无边框由平台 Handler 决定
            try
            {
                var display = DeviceDisplay.MainDisplayInfo;
                var w = display.Width / display.Density;
                var h = display.Height / display.Density;
                if (w > 1 && h > 1)
                {
                    win.X = 0;
                    win.Y = 0;
                    win.Width = w;
                    win.Height = h;
                }
            }
            catch
            {
                // ignore
            }
        }

        _mode = mode;
        ModeChanged?.Invoke(this, mode);
    }

    public void Close()
    {
        if (_closing) return;
        _closing = true;
        try
        {
            var win = _window;
            _window = null;
            var had = _mode != MediaFloatMode.None;
            _mode = MediaFloatMode.None;
            if (win is not null)
            {
                try { Application.Current?.CloseWindow(win); } catch { /* ignore */ }
            }

            _page = null;
            _content = null;
            if (had)
            {
                ModeChanged?.Invoke(this, MediaFloatMode.None);
                Closed?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            _closing = false;
        }
    }
}
