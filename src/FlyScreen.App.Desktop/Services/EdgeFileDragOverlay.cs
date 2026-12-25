using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FlyScreen.DesktopUi.Shell;

namespace FlyScreen.DesktopUi.Services;

/// <summary>
/// 贴在屏幕四边的窄条。文件拖上来后交给宿主，按布局穿到旁边的机器。
/// Linux 上 Avalonia 11.3 的 X11 后端不接系统文件拖放，贴边捕获改由宿主原生 XDND 条完成。
/// </summary>
public sealed class EdgeFileDragOverlay : IDisposable
{
    private readonly IDesktopShellHost _host;
    private readonly List<Window> _strips = [];
    private readonly EdgeFileDragCueWindow _cue;
    private bool _offered;

    public EdgeFileDragOverlay(Window owner, IDesktopShellHost host)
    {
        _host = host;
        _cue = new EdgeFileDragCueWindow(host);
        _host.EdgeDragCueChanged += _cue.OnCue;
        _host.EdgeFileDragActiveChanged += OnActiveChanged;
        // Linux 贴边由原生 XDND 条接收；Avalonia 窗不声明 XdndAware，盖在边上会让拖放落到后面。
        if (OperatingSystem.IsLinux())
            return;

        var screens = owner.Screens?.All?.ToList();
        var screen = owner.Screens?.Primary ?? screens?.FirstOrDefault();
        if (screen == null) return;
        var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var left = screens is { Count: > 0 } ? screens.Min(s => s.Bounds.X) : screen.Bounds.X;
        var top = screens is { Count: > 0 } ? screens.Min(s => s.Bounds.Y) : screen.Bounds.Y;
        var right = screens is { Count: > 0 } ? screens.Max(s => s.Bounds.X + s.Bounds.Width) : screen.Bounds.X + screen.Bounds.Width;
        var bottom = screens is { Count: > 0 } ? screens.Max(s => s.Bounds.Y + s.Bounds.Height) : screen.Bounds.Y + screen.Bounds.Height;
        var width = Math.Max(8, (right - left) / scale);
        var height = Math.Max(8, (bottom - top) / scale);
        const double strip = 14;
        Add(owner, -1, left, top, strip, height);
        Add(owner, 1, right - (int)(strip * scale), top, strip, height);
        Add(owner, -2, left, top, width, strip);
        Add(owner, 2, left, bottom - (int)(strip * scale), width, strip);
        _ = owner;
    }

    public void Dispose()
    {
        _host.EdgeFileDragActiveChanged -= OnActiveChanged;
        _host.EdgeDragCueChanged -= _cue.OnCue;
        _cue.Dispose();
        foreach (var strip in _strips)
        {
            try { strip.Close(); }
            catch { /* ignore */ }
        }

        _strips.Clear();
    }

    private void Add(Window owner, int side, int x, int y, double width, double height)
    {
        var strip = new Window
        {
            SystemDecorations = SystemDecorations.None,
            ShowInTaskbar = false,
            CanResize = false,
            Topmost = true,
            Focusable = false,
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Width = Math.Max(8, width),
            Height = Math.Max(8, height),
            Position = new PixelPoint(x, y),
            Tag = side
        };
        DragDrop.SetAllowDrop(strip, true);
        strip.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        strip.AddHandler(DragDrop.DropEvent, OnDrop);
        strip.Show();
        _strips.Add(strip);
        _ = owner;
    }

    private void OnActiveChanged(bool active)
    {
        if (!active)
            _offered = false;
        foreach (var strip in _strips)
            strip.IsVisible = !active;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (!HasFilePayload(e))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        var paths = ReadPaths(e);
        if (paths.Count == 0) return;
        if (!_host.CanFollowEdgeFileDrag) return;
        if (sender is not Control strip || strip.Tag is not int side) return;
        TryOffer(paths, side);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var paths = ReadPaths(e);
        if (paths.Count == 0) return;
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        // 跟手端也要接 Drop：部分平台 DragOver 还读不到路径，只在松开时才给出文件。
        if (sender is not Control strip || strip.Tag is not int side) return;
        TryOffer(paths, side);
    }

    private void TryOffer(List<string> paths, int side)
    {
        if (_offered) return;
        _offered = true;
        _host.OfferEdgeFileDrag(paths, side);
    }

    private static bool HasFilePayload(DragEventArgs e)
    {
        try
        {
            if (e.DataTransfer?.Contains(DataFormat.File) == true)
                return true;
        }
        catch
        {
            // 个别平台查格式会失败，再试旧接口
        }

        try
        {
            if (e.Data?.Contains(DataFormats.Files) == true
                || e.Data?.Contains(DataFormats.FileNames) == true)
                return true;
        }
        catch
        {
            // ignore
        }

        return ReadPaths(e).Count > 0;
    }

    private static List<string> ReadPaths(DragEventArgs e)
    {
        var list = new List<string>();
        try
        {
            var transferred = e.DataTransfer?.TryGetFiles();
            if (transferred != null)
            {
                foreach (var item in transferred)
                    AddPath(list, LocalPathOf(item));
            }
        }
        catch
        {
            // 再试 IDataObject
        }

        if (list.Count == 0)
        {
            try
            {
                var items = e.Data?.GetFiles();
                if (items != null)
                {
                    foreach (var item in items)
                        AddPath(list, LocalPathOf(item));
                }
            }
            catch
            {
                // ignore
            }
        }

        if (list.Count == 0)
        {
            try
            {
                if (e.Data?.Get(DataFormats.FileNames) is IEnumerable<string> names)
                {
                    foreach (var name in names)
                        AddPath(list, name);
                }
            }
            catch
            {
                // ignore
            }
        }

        if (list.Count == 0)
        {
            try
            {
                var text = e.DataTransfer?.TryGetText() ?? e.Data?.Get(DataFormats.Text) as string;
                AddUriList(list, text);
            }
            catch
            {
                // ignore
            }
        }

        return list;
    }

    private static string? LocalPathOf(IStorageItem item)
    {
        var path = item.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            return path;
        try
        {
            if (item.Path.IsFile)
                return item.Path.LocalPath;
        }
        catch
        {
            // ignore
        }

        return null;
    }

    private static void AddUriList(List<string> list, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.StartsWith('#')) continue;
            if (line.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(line, UriKind.Absolute, out var uri)
                && uri.IsFile)
            {
                AddPath(list, Uri.UnescapeDataString(uri.LocalPath));
                continue;
            }

            AddPath(list, line);
        }
    }

    private static void AddPath(List<string> list, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        if (list.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        list.Add(path);
    }
}
