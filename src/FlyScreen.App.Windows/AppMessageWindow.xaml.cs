using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using FlyScreen.Helpers;
using FlyScreen.Services;
using FlyScreen.Services.Messaging;

namespace FlyScreen;

public partial class AppMessageWindow : Window
{
    private readonly AppHost _host;
    private readonly ObservableCollection<AppMessageItem> _items = [];

    public AppMessageWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        ThemeService.ApplyToChildWindow(this);
        Loaded += (_, _) => ThemeService.ApplyToChildWindow(this);
        MessageList.ItemsSource = _items;
        Reload();
        AppMessageInbox.Shared.Changed += OnInboxChanged;
        Closed += (_, _) => AppMessageInbox.Shared.Changed -= OnInboxChanged;
    }

    private void OnInboxChanged(int _)
        => Dispatcher.BeginInvoke(Reload);

    private void Reload()
    {
        _items.Clear();
        foreach (var item in AppMessageInbox.Shared.Snapshot().Where(i => !i.Handled))
            _items.Add(item);
        EmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MessageList.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Accept_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not AppMessageItem item) return;
        await ResolveAsync(item, true).ConfigureAwait(true);
    }

    private async void Reject_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not AppMessageItem item) return;
        await ResolveAsync(item, false).ConfigureAwait(true);
    }

    private async Task ResolveAsync(AppMessageItem item, bool accepted)
    {
        try
        {
            var (ok, err) = await _host.RespondProjectionFeatureAsync(item, accepted).ConfigureAwait(true);
            if (ok)
                AppMessageInbox.Shared.Remove(item.Id);
            else if (!string.IsNullOrWhiteSpace(err))
                MessageBox.Show(this, err, "消息", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "消息", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
