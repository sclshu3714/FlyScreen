using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Threading;
using FlyScreen.DesktopUi.Helpers;
using FlyScreen.DesktopUi.Shell;
using FlyScreen.Services.Messaging;

namespace FlyScreen.DesktopUi.Dialogs;

public partial class AppMessageWindow : Window
{
    private readonly IDesktopShellHost _host;
    private readonly ObservableCollection<AppMessageItem> _items = [];

    public AppMessageWindow() : this(null!) { }

    public AppMessageWindow(IDesktopShellHost host)
    {
        _host = host;
        InitializeComponent();
        DesktopThemeService.ApplyToChildWindow(this);
        Loaded += (_, _) => DesktopThemeService.ApplyToChildWindow(this);
        MessageList.ItemsSource = _items;
        Reload();
        AppMessageInbox.Shared.Changed += OnInboxChanged;
        Closed += (_, _) => AppMessageInbox.Shared.Changed -= OnInboxChanged;
    }

    private void OnInboxChanged(int _)
        => Dispatcher.UIThread.Post(Reload);

    private void Reload()
    {
        _items.Clear();
        foreach (var item in AppMessageInbox.Shared.Snapshot().Where(i => !i.Handled))
            _items.Add(item);
        EmptyHint.IsVisible = _items.Count == 0;
        MessageList.IsVisible = _items.Count > 0;
    }

    private async void Accept_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not AppMessageItem item) return;
        await ResolveAsync(item, true).ConfigureAwait(true);
    }

    private async void Reject_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not AppMessageItem item) return;
        await ResolveAsync(item, false).ConfigureAwait(true);
    }

    private async Task ResolveAsync(AppMessageItem item, bool accepted)
    {
        try
        {
            var (ok, _) = await _host.ScreenExtend.RespondFeatureAsync(
                item.Peer ?? "",
                item.RequestId ?? "",
                item.SessionId ?? "",
                item.Feature,
                accepted).ConfigureAwait(true);
            if (ok)
                AppMessageInbox.Shared.Remove(item.Id);
        }
        catch { /* ignore */ }
    }

    private void Close_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();
}

