using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.Models;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.DesktopUi.Dialogs;

/// <summary>浏览器投影开启后的地址列表，每条可单独复制。</summary>
public partial class BrowserProjectionResultDialog : Window
{
    private AppSettings? _settings;

    public BrowserProjectionResultDialog()
    {
        InitializeComponent();
        DesktopThemeService.ApplyToChildWindow(this);
        Opened += (_, _) => DesktopThemeService.ApplyToChildWindow(this);
        Closed += (_, _) => BrowserProjectionUrls.Changed -= OnWanChanged;
    }

    public static async Task ShowAsync(Window owner, AppSettings settings)
    {
        var dlg = new BrowserProjectionResultDialog();
        dlg.Bind(settings);
        if (owner.Topmost)
        {
            dlg.Topmost = true;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        await dlg.ShowDialog(owner).ConfigureAwait(true);
    }

    private void Bind(AppSettings settings)
    {
        _settings = settings;
        BrowserProjectionUrls.Changed -= OnWanChanged;
        BrowserProjectionUrls.Changed += OnWanChanged;
        Reload();
    }

    private void OnWanChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Reload);
            return;
        }

        Reload();
    }

    private void Reload()
    {
        if (_settings == null) return;
        UrlList.ItemsSource = BrowserProjectionUrls.ListItems(_settings);
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Avalonia.Controls.Button btn || btn.Tag is not string url || string.IsNullOrWhiteSpace(url))
            return;
        if (!btn.IsEnabled) return;
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null)
            {
                btn.Content = "复制失败";
                return;
            }

            await clipboard.SetTextAsync(url).ConfigureAwait(true);
            btn.Content = "已复制";
        }
        catch
        {
            btn.Content = "复制失败";
        }
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close();
}
