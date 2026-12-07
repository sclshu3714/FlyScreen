using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>桌面级播放器浮窗（无 Owner、置顶）。</summary>
public sealed class MediaDesktopFloatHost
{
    private const double DefaultPipWidth = 480;
    private const double DefaultPipHeight = 270;
    private const double EdgeMargin = 24;

    private Window? _window;
    private Control? _content;
    private Panel? _originalPanel;
    private int _originalIndex = -1;
    private ContentControl? _originalContentControl;
    private Rect _pipBounds;
    private MediaFloatMode _mode;
    private bool _closing;

    public MediaFloatMode Mode => _mode;
    public bool IsOpen => _window is not null;
    public event EventHandler? Closed;
    public event EventHandler<MediaFloatMode>? ModeChanged;

    public void Show(Control content, MediaFloatMode mode, string? title = null, Control? placementRelativeTo = null)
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
        Detach(content);

        var win = new Window
        {
            SystemDecorations = SystemDecorations.None,
            Background = Brushes.Black,
            Topmost = true,
            ShowInTaskbar = false,
            CanResize = true,
            Title = string.IsNullOrWhiteSpace(title) ? "画中画" : title,
            Width = DefaultPipWidth,
            Height = DefaultPipHeight
        };
        PlacePip(win, placementRelativeTo);
        win.Content = content;
        win.KeyDown += OnKeyDown;
        win.Closed += (_, _) =>
        {
            if (!_closing) Close();
        };

        _window = win;
        win.Show();
        ApplyMode(mode);
        win.Activate();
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
            win.WindowState = WindowState.Normal;
            win.CanResize = true;
            win.Topmost = true;
            if (_pipBounds.Width > 0)
            {
                win.Position = new PixelPoint((int)_pipBounds.X, (int)_pipBounds.Y);
                win.Width = _pipBounds.Width;
                win.Height = _pipBounds.Height;
            }
        }
        else
        {
            RememberPip();
            win.CanResize = mode != MediaFloatMode.Fullscreen;
            win.Topmost = true;
            win.WindowState = WindowState.Maximized;
        }

        _mode = mode;
        ModeChanged?.Invoke(this, mode);
        win.Activate();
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
                win.Content = null;
                try { win.Close(); } catch { /* ignore */ }
            }

            Restore();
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

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (_mode == MediaFloatMode.Fullscreen)
            ApplyMode(MediaFloatMode.Pip);
        else
            Close();
        e.Handled = true;
    }

    private void PlacePip(Window win, Control? relativeTo)
    {
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        var w = DefaultPipWidth;
        var h = DefaultPipHeight;
        var left = EdgeMargin;
        var top = EdgeMargin;
        try
        {
            if (relativeTo?.Bounds.Width > 0)
            {
                var tl = relativeTo.PointToScreen(new Point(0, 0));
                left = tl.X + Math.Max(0, relativeTo.Bounds.Width - w - EdgeMargin);
                top = tl.Y + EdgeMargin;
            }
        }
        catch
        {
            // ignore
        }

        win.Width = w;
        win.Height = h;
        win.Position = new PixelPoint((int)left, (int)top);
        _pipBounds = new Rect(left, top, w, h);
    }

    private void RememberPip()
    {
        if (_window is null || _mode != MediaFloatMode.Pip) return;
        if (_window.WindowState != WindowState.Normal) return;
        _pipBounds = new Rect(_window.Position.X, _window.Position.Y, _window.Width, _window.Height);
    }

    private void Detach(Control content)
    {
        _originalPanel = null;
        _originalIndex = -1;
        _originalContentControl = null;
        switch (content.Parent)
        {
            case Panel panel:
                _originalPanel = panel;
                _originalIndex = panel.Children.IndexOf(content);
                panel.Children.Remove(content);
                break;
            case ContentControl cc:
                _originalContentControl = cc;
                cc.Content = null;
                break;
        }
    }

    private void Restore()
    {
        var content = _content;
        _content = null;
        if (content is null) return;
        if (_originalPanel is not null)
        {
            var i = Math.Clamp(_originalIndex, 0, _originalPanel.Children.Count);
            if (!_originalPanel.Children.Contains(content))
                _originalPanel.Children.Insert(i, content);
        }
        else if (_originalContentControl is not null)
            _originalContentControl.Content = content;
        _originalPanel = null;
        _originalContentControl = null;
    }
}
