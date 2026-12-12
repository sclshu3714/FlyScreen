using System.Windows;
using System.Windows.Threading;
using FlyScreen.Helpers;
using FlyScreen.Services;
using FlyScreen.Services.Messaging;

namespace FlyScreen;

/// <summary>右下角投影功能申请飞出；5 秒后自动收起，不自动处理。</summary>
public partial class ProjectionFeatureToastWindow : Window
{
    private readonly AppHost _host;
    private readonly AppMessageItem _item;
    private readonly DispatcherTimer _timer;
    private bool _handled;

    public ProjectionFeatureToastWindow(AppHost host, AppMessageItem item)
    {
        _host = host;
        _item = item;
        InitializeComponent();
        ThemeService.ApplyToChildWindow(this);
        Loaded += (_, _) => ThemeService.ApplyToChildWindow(this);
        TitleText.Text = string.IsNullOrWhiteSpace(item.Title) ? "投影申请" : item.Title;
        BodyText.Text = item.Body;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            try { Close(); } catch { /* ignore */ }
        };
        Loaded += (_, _) =>
        {
            PlaceBottomRight();
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    public static void ShowFor(Window? owner, AppHost host, AppMessageItem item)
    {
        if (item.Kind != AppMessageKind.ProjectionFeatureRequest) return;
        var toast = new ProjectionFeatureToastWindow(host, item);
        if (owner != null)
            toast.Owner = owner;
        toast.Show();
    }

    private void PlaceBottomRight()
    {
        var wa = SystemParameters.WorkArea;
        UpdateLayout();
        Left = wa.Right - ActualWidth - 16;
        Top = wa.Bottom - ActualHeight - 16;
    }

    private async void Accept_Click(object sender, RoutedEventArgs e)
    {
        await ResolveAsync(true).ConfigureAwait(true);
    }

    private async void Reject_Click(object sender, RoutedEventArgs e)
    {
        await ResolveAsync(false).ConfigureAwait(true);
    }

    private async Task ResolveAsync(bool accepted)
    {
        if (_handled) return;
        _handled = true;
        _timer.Stop();
        try
        {
            var (ok, err) = await _host.RespondProjectionFeatureAsync(_item, accepted).ConfigureAwait(true);
            if (ok)
                AppMessageInbox.Shared.Remove(_item.Id);
            else if (!string.IsNullOrWhiteSpace(err))
                MessageBox.Show(err, "投影申请", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "投影申请", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        try { Close(); } catch { /* ignore */ }
    }
}
