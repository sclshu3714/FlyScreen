using System.Windows;
using FlyScreen.Helpers;
using FlyScreen.Models;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen;

/// <summary>浏览器投影开启后的地址列表，每条可单独复制。</summary>
public partial class BrowserProjectionResultDialog : Window
{
    private AppSettings? _settings;

    public BrowserProjectionResultDialog()
    {
        InitializeComponent();
        ThemeService.ApplyToChildWindow(this);
        Loaded += (_, _) => ThemeService.ApplyToChildWindow(this);
        Closed += (_, _) => BrowserProjectionUrls.Changed -= OnWanChanged;
    }

    public static void Show(Window? owner, AppSettings settings)
    {
        var dlg = new BrowserProjectionResultDialog();
        if (owner != null)
        {
            dlg.Owner = owner;
            if (owner.Topmost)
                dlg.Topmost = true;
        }

        dlg.Bind(settings);
        dlg.ShowDialog();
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
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(Reload);
            return;
        }

        Reload();
    }

    private void Reload()
    {
        if (_settings == null) return;
        UrlList.ItemsSource = BrowserProjectionUrls.ListItems(_settings);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FlyScreen.Ui.Controls.Button btn || btn.Tag is not string url || string.IsNullOrWhiteSpace(url))
            return;
        if (!btn.IsEnabled) return;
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
