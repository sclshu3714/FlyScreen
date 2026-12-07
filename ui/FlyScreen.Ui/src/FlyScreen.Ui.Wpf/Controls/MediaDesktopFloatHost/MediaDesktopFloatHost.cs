using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 桌面级播放器浮窗：无 Owner、置顶，可拖出主程序压在其它应用上。
/// 将 <see cref="FrameworkElement"/> 从原父级拆下放入浮窗；关闭时还原。
/// 最大化铺满工作区（避开任务栏），避免 WindowStyle.None + Maximized 裁切底栏。
/// </summary>
public sealed class MediaDesktopFloatHost
{
    private const double DefaultPipWidth = 480;
    private const double DefaultPipHeight = 270;
    private const double EdgeMargin = 24;

    private Window? _window;
    private Grid? _root;
    private FrameworkElement? _content;
    private DependencyObject? _originalParent;
    private int _originalChildIndex = -1;
    private Rect _pipBounds;
    private MediaFloatMode _mode;
    private bool _closing;

    public MediaFloatMode Mode => _mode;
    public bool IsOpen => _window is not null;
    public Window? Window => _window;

    public event EventHandler? Closed;
    public event EventHandler<MediaFloatMode>? ModeChanged;

    /// <summary>弹出到桌面。同一实例重复调用仅切换形态。</summary>
    public void Show(FrameworkElement content, MediaFloatMode mode, string? title = null,
        FrameworkElement? placementRelativeTo = null)
    {
        if (mode == MediaFloatMode.None)
        {
            Close();
            return;
        }

        if (_window is not null)
        {
            if (!ReferenceEquals(_content, content))
            {
                Close();
                Show(content, mode, title, placementRelativeTo);
                return;
            }

            ApplyMode(mode);
            return;
        }

        _content = content;
        DetachFromParent(content);

        content.ClearValue(FrameworkElement.WidthProperty);
        content.ClearValue(FrameworkElement.HeightProperty);
        content.ClearValue(FrameworkElement.MinWidthProperty);
        content.ClearValue(FrameworkElement.MinHeightProperty);
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        content.VerticalAlignment = VerticalAlignment.Stretch;
        content.Margin = new Thickness(0);

        if (content is MediaTransportChrome chrome)
            chrome.IsChromeVisible = true;

        var root = new Grid
        {
            Background = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ClipToBounds = false
        };
        root.Children.Add(content);
        _root = root;

        var win = new Window
        {
            // 不设 Owner：桌面级独立窗
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize,
            Background = Brushes.Black,
            Topmost = true,
            ShowInTaskbar = false,
            AllowsTransparency = false,
            Title = string.IsNullOrWhiteSpace(title) ? "画中画" : title
        };
        WindowChrome.SetWindowChrome(win, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });

        PlacePip(win, placementRelativeTo ?? content);
        win.Content = root;
        win.PreviewKeyDown += OnPreviewKeyDown;
        win.MouseMove += OnMouseMove;
        win.Closed += OnWindowClosed;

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

        if (_content is MediaTransportChrome chrome)
            chrome.IsChromeVisible = true;

        if (mode == MediaFloatMode.Pip)
        {
            if (_mode is MediaFloatMode.Maximized or MediaFloatMode.Fullscreen
                && _pipBounds.Width > 0 && _pipBounds.Height > 0)
            {
                win.WindowState = WindowState.Normal;
                win.Left = _pipBounds.Left;
                win.Top = _pipBounds.Top;
                win.Width = _pipBounds.Width;
                win.Height = _pipBounds.Height;
            }
            else if (_mode == MediaFloatMode.None || win.WindowState != WindowState.Normal)
            {
                PlacePip(win, null);
            }

            win.WindowState = WindowState.Normal;
            win.ResizeMode = ResizeMode.CanResize;
            win.Topmost = true;
        }
        else if (mode == MediaFloatMode.Maximized)
        {
            // 铺满工作区（不含任务栏），避免 None+Maximized 把底栏裁到任务栏下看不见
            RememberPipBounds();
            win.ResizeMode = ResizeMode.CanResize;
            win.Topmost = true;
            win.WindowState = WindowState.Normal;
            FitToWorkArea(win);
        }
        else
        {
            // 全屏：铺满主屏（含任务栏区域），仍保持底栏在客户区内
            RememberPipBounds();
            win.ResizeMode = ResizeMode.NoResize;
            win.Topmost = true;
            win.WindowState = WindowState.Normal;
            try
            {
                win.Left = SystemParameters.VirtualScreenLeft;
                win.Top = SystemParameters.VirtualScreenTop;
                win.Width = SystemParameters.PrimaryScreenWidth;
                win.Height = SystemParameters.PrimaryScreenHeight;
            }
            catch
            {
                FitToWorkArea(win);
            }
        }

        _mode = mode;
        ModeChanged?.Invoke(this, mode);
        win.Activate();
    }

    /// <summary>PiP 下拖动标题栏时调用。</summary>
    public void TryDragMove()
    {
        if (_mode != MediaFloatMode.Pip || _window is null) return;
        try { _window.DragMove(); }
        catch { /* 捕获态异常忽略 */ }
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
                win.PreviewKeyDown -= OnPreviewKeyDown;
                win.MouseMove -= OnMouseMove;
                win.Closed -= OnWindowClosed;
                if (_root is not null)
                    _root.Children.Clear();
                win.Content = null;
                _root = null;
                try { win.Close(); } catch { /* ignore */ }
            }

            RestoreToParent();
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

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_content is MediaTransportChrome chrome)
            chrome.IsChromeVisible = true;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_window is null && _content is null) return;
        if (!_closing)
            Close();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (_mode == MediaFloatMode.Fullscreen)
            ApplyMode(MediaFloatMode.Pip);
        else
            Close();
        e.Handled = true;
    }

    private static void FitToWorkArea(Window win)
    {
        var work = SystemParameters.WorkArea;
        win.Left = work.Left;
        win.Top = work.Top;
        win.Width = work.Width;
        win.Height = work.Height;
    }

    private void PlacePip(Window win, FrameworkElement? relativeTo)
    {
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        if (_pipBounds.Width > 0 && _pipBounds.Height > 0)
        {
            win.Width = _pipBounds.Width;
            win.Height = _pipBounds.Height;
            win.Left = _pipBounds.Left;
            win.Top = _pipBounds.Top;
            return;
        }

        var w = DefaultPipWidth;
        var h = DefaultPipHeight;
        double left;
        double top;
        try
        {
            var work = SystemParameters.WorkArea;
            if (relativeTo is { IsVisible: true } && relativeTo.IsLoaded)
            {
                var origin = relativeTo.PointToScreen(new Point(0, 0));
                left = origin.X + Math.Max(0, relativeTo.ActualWidth - w - EdgeMargin);
                top = origin.Y + EdgeMargin;
            }
            else
            {
                left = work.Right - w - EdgeMargin;
                top = work.Bottom - h - EdgeMargin;
            }

            left = Math.Clamp(left, work.Left + 8, work.Right - w - 8);
            top = Math.Clamp(top, work.Top + 8, work.Bottom - h - 8);
        }
        catch
        {
            left = 80;
            top = 80;
        }

        win.Width = w;
        win.Height = h;
        win.Left = left;
        win.Top = top;
        _pipBounds = new Rect(left, top, w, h);
    }

    private void RememberPipBounds()
    {
        if (_window is null || _mode != MediaFloatMode.Pip) return;
        if (_window.WindowState != WindowState.Normal) return;
        _pipBounds = new Rect(_window.Left, _window.Top, _window.Width, _window.Height);
    }

    private void DetachFromParent(FrameworkElement content)
    {
        _originalParent = null;
        _originalChildIndex = -1;

        switch (content.Parent)
        {
            case Panel panel:
                _originalParent = panel;
                _originalChildIndex = panel.Children.IndexOf(content);
                panel.Children.Remove(content);
                break;
            case Decorator decorator:
                _originalParent = decorator;
                decorator.Child = null;
                break;
            case ContentControl cc:
                _originalParent = cc;
                cc.Content = null;
                break;
            case ContentPresenter cp:
                _originalParent = cp;
                cp.Content = null;
                break;
        }
    }

    private void RestoreToParent()
    {
        var content = _content;
        _content = null;
        if (content is null) return;

        switch (_originalParent)
        {
            case Panel panel:
                var index = Math.Clamp(_originalChildIndex, 0, panel.Children.Count);
                if (!panel.Children.Contains(content))
                    panel.Children.Insert(index, content);
                break;
            case Decorator decorator:
                decorator.Child = content;
                break;
            case ContentControl cc:
                cc.Content = content;
                break;
            case ContentPresenter cp:
                cp.Content = content;
                break;
        }

        _originalParent = null;
        _originalChildIndex = -1;
    }
}
