using FlyScreen.AppMaui.Helpers;
using FlyScreen.Models;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.AppMaui.Views.Dialogs;

/// <summary>浏览器投影开启后的地址列表，每条可单独复制。</summary>
public sealed class BrowserProjectionResultPage : ContentPage
{
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AppSettings _settings;
    private readonly VerticalStackLayout _items = new() { Spacing = 8 };
    private readonly MauiDialogShell _shell = new()
    {
        SizeMode = MauiDialogSize.Fixed,
        IdealWidth = 560,
        IdealHeight = 480,
        ShowClose = true
    };

    public BrowserProjectionResultPage(AppSettings settings)
    {
        _settings = settings;
        Title = "投影";
        MauiThemeService.PrepareOverlayPage(this);
        _shell.Title = Title;
        _shell.CloseRequested += async (_, _) => await CloseAsync();

        _shell.Body = new ScrollView
        {
            Padding = new Thickness(20, 16, 20, 8),
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                Children =
                {
                    new Label
                    {
                        Text = "浏览器投影已开启。打开下列地址后须输入安全密码。点复制可单独拷贝一条。外网地址就绪后会出现在列表里。",
                        FontSize = 13,
                        LineBreakMode = LineBreakMode.WordWrap
                    },
                    _items
                }
            }
        };
        _shell.Footer = new HorizontalStackLayout
        {
            HorizontalOptions = LayoutOptions.End,
            Children = { MakePrimary("确定", CloseAsync) }
        };
        Content = _shell;
        Reload();
    }

    public Task WaitClosedAsync() => _closed.Task;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        BrowserProjectionUrls.Changed -= OnWanChanged;
        BrowserProjectionUrls.Changed += OnWanChanged;
        Reload();
    }

    protected override void OnDisappearing()
    {
        BrowserProjectionUrls.Changed -= OnWanChanged;
        base.OnDisappearing();
    }

    private void OnWanChanged()
    {
        if (MainThread.IsMainThread)
            Reload();
        else
            MainThread.BeginInvokeOnMainThread(Reload);
    }

    private void Reload()
    {
        _items.Clear();
        foreach (var item in BrowserProjectionUrls.ListItems(_settings))
            _items.Add(BuildRow(item));
    }

    private View BuildRow(BrowserProjectionUrlItem item)
    {
        var copy = MakeNormal("复制", async () =>
        {
            if (!item.CanCopy) return;
            try
            {
                await Clipboard.Default.SetTextAsync(item.Url);
            }
            catch
            {
                /* ignore */
            }
        });
        copy.IsEnabled = item.CanCopy;
        copy.Clicked += (_, _) =>
        {
            if (item.CanCopy) copy.Text = "已复制";
        };

        var text = new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                new Label { Text = item.Group, FontSize = 12, Opacity = 0.7 },
                new Label { Text = item.Url, FontSize = 13, LineBreakMode = LineBreakMode.WordWrap }
            }
        };
        var row = new Grid
        {
            Padding = new Thickness(12, 10),
            ColumnSpacing = 12,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(text);
        row.Add(copy);
        Grid.SetColumn(copy, 1);
        return new UiCard { Content = row };
    }

    private async Task CloseAsync()
    {
        try { await Navigation.PopModalAsync(); } catch { /* ignore */ }
        _closed.TrySetResult();
    }

    private static Button MakeNormal(string text, Func<Task> onClick)
    {
        var b = new Button
        {
            Text = text,
            HeightRequest = 32,
            Padding = new Thickness(12, 0),
            MinimumWidthRequest = 64
        };
        if (TryStyle("DlgNormalBtn") is { } s) b.Style = s;
        b.Clicked += async (_, _) => await onClick().ConfigureAwait(true);
        return b;
    }

    private static Button MakePrimary(string text, Func<Task> onClick)
    {
        var b = new Button
        {
            Text = text,
            HeightRequest = 32,
            Padding = new Thickness(12, 0),
            MinimumWidthRequest = 64
        };
        if (TryStyle("DlgPrimaryBtn") is { } s) b.Style = s;
        b.Clicked += async (_, _) => await onClick().ConfigureAwait(true);
        return b;
    }

    private static Style? TryStyle(string key)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Style s ? s : null;
}
