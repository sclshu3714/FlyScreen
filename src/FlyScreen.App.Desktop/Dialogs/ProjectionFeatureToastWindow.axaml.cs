using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.DesktopUi.Shell;
using FlyScreen.Services.Messaging;

namespace FlyScreen.DesktopUi.Dialogs;

public partial class ProjectionFeatureToastWindow : Window
{
    private readonly IDesktopShellHost _host;
    private readonly AppMessageItem _item;
    private readonly DispatcherTimer _timer;
    private bool _handled;

    public ProjectionFeatureToastWindow()
        : this(null!, new AppMessageItem()) { }

    public ProjectionFeatureToastWindow(IDesktopShellHost host, AppMessageItem item)
    {
        _host = host;
        _item = item;
        InitializeComponent();
        DesktopThemeService.ApplyToChildWindow(this);
        Opened += (_, _) => DesktopThemeService.ApplyToChildWindow(this);
        TitleText.Text = string.IsNullOrWhiteSpace(item.Title) ? "投影申请" : item.Title;
        BodyText.Text = item.Body;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            try { Close(); } catch { /* ignore */ }
        };
        Opened += (_, _) =>
        {
            PlaceBottomRight();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    public static void ShowFor(Window? owner, IDesktopShellHost host, AppMessageItem item)
    {
        if (item.Kind != AppMessageKind.ProjectionFeatureRequest) return;
        var toast = new ProjectionFeatureToastWindow(host, item);
        toast.Show();
    }

    private void PlaceBottomRight()
    {
        var screen = Screens?.Primary?.WorkingArea;
        if (screen == null) return;
        var wa = screen.Value;
        Width = 320;
        Height = 140;
        Position = new PixelPoint(
            wa.X + wa.Width - (int)(Width * (Screens?.Primary?.Scaling ?? 1) ) - 16,
            wa.Y + wa.Height - (int)(Height * (Screens?.Primary?.Scaling ?? 1)) - 16);
    }

    private async void Accept_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => await ResolveAsync(true).ConfigureAwait(true);

    private async void Reject_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => await ResolveAsync(false).ConfigureAwait(true);

    private async Task ResolveAsync(bool accepted)
    {
        if (_handled) return;
        _handled = true;
        _timer.Stop();
        try
        {
            var (ok, err) = await _host.ScreenExtend.RespondFeatureAsync(
                _item.Peer ?? "",
                _item.RequestId ?? "",
                _item.SessionId ?? "",
                _item.Feature,
                accepted).ConfigureAwait(true);
            if (ok)
                AppMessageInbox.Shared.Remove(_item.Id);
            else if (!string.IsNullOrWhiteSpace(err))
            {
                // keep message
            }
        }
        catch { /* ignore */ }

        try { Close(); } catch { /* ignore */ }
    }
}

