using System.Windows;
using FlyScreen.Helpers;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen;

/// <summary>浏览器投影开启后的地址列表，每条可单独复制。</summary>
public partial class BrowserProjectionResultDialog : Window
{
    public BrowserProjectionResultDialog()
    {
        InitializeComponent();
        ThemeService.ApplyToChildWindow(this);
        Loaded += (_, _) => ThemeService.ApplyToChildWindow(this);
    }

    public static void Show(Window? owner, IReadOnlyList<BrowserProjectionUrlItem> urls)
    {
        var dlg = new BrowserProjectionResultDialog();
        if (owner != null)
        {
            dlg.Owner = owner;
            if (owner.Topmost)
                dlg.Topmost = true;
        }

        dlg.UrlList.ItemsSource = urls;
        dlg.ShowDialog();
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FlyScreen.Ui.Controls.Button btn || btn.Tag is not string url || string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            System.Windows.Clipboard.SetText(url);
            btn.Content = "已复制";
        }
        catch
        {
            btn.Content = "复制失败";
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
