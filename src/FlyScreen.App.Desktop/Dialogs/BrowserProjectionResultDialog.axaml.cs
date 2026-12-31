using Avalonia.Controls;
using Avalonia.Interactivity;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.DesktopUi.Dialogs;

/// <summary>浏览器投影开启后的地址列表，每条可单独复制。</summary>
public partial class BrowserProjectionResultDialog : Window
{
    public BrowserProjectionResultDialog()
    {
        InitializeComponent();
        DesktopThemeService.ApplyToChildWindow(this);
        Opened += (_, _) => DesktopThemeService.ApplyToChildWindow(this);
    }

    public static async Task ShowAsync(Window owner, IReadOnlyList<BrowserProjectionUrlItem> urls)
    {
        var dlg = new BrowserProjectionResultDialog();
        dlg.UrlList.ItemsSource = urls;
        if (owner.Topmost)
        {
            dlg.Topmost = true;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        await dlg.ShowDialog(owner).ConfigureAwait(true);
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Avalonia.Controls.Button btn || btn.Tag is not string url || string.IsNullOrWhiteSpace(url))
            return;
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
