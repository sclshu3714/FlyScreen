using FlyScreen.AppMaui.Services;
using FlyScreen.Services.Messaging;

namespace FlyScreen.AppMaui.Views.Dialogs;

/// <summary>消息中心：投影功能申请列表（统一 MauiDialogShell 居中卡片，与其他弹窗一致）。</summary>
public sealed class AppMessagePage : ContentPage
{
    private readonly MauiAppHost _host;
    private readonly VerticalStackLayout _items = new() { Spacing = 10 };
    private readonly Label _empty;
    private readonly ScrollView _scroll;
    private readonly MauiDialogShell _shell = new()
    {
        SizeMode = MauiDialogSize.Fixed,
        IdealWidth = 620,
        IdealHeight = 480,
        ShowClose = true
    };

    public AppMessagePage(MauiAppHost host)
    {
        _host = host;
        Title = "消息";
        FlyScreen.AppMaui.Helpers.MauiThemeService.PrepareOverlayPage(this);

        _shell.Title = Title;
        _shell.CloseRequested += async (_, _) => await CloseAsync();

        _empty = new Label
        {
            Text = "暂无消息",
            FontSize = 13,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false
        };

        _scroll = new ScrollView
        {
            Padding = new Thickness(20, 16, 20, 8),
            Content = _items
        };

        _shell.Body = new Grid { Children = { _scroll, _empty } };
        _shell.Footer = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.End,
            Children = { MakeNormal("关闭", CloseAsync) }
        };

        Content = _shell;

        Reload();
        AppMessageInbox.Shared.Changed += OnChanged;
        Disappearing += (_, _) => AppMessageInbox.Shared.Changed -= OnChanged;
    }

    private async Task CloseAsync()
    {
        try { await Navigation.PopModalAsync(); } catch { /* ignore */ }
    }

    private void OnChanged(int _) => MainThread.BeginInvokeOnMainThread(Reload);

    private void Reload()
    {
        _items.Clear();
        foreach (var item in AppMessageInbox.Shared.Snapshot().Where(i => !i.Handled))
            _items.Add(BuildCard(item));

        _empty.IsVisible = _items.Count == 0;
        _scroll.IsVisible = _items.Count > 0;
    }

    private UiCard BuildCard(AppMessageItem item)
    {
        var title = new Label
        {
            Text = item.Title,
            FontAttributes = FontAttributes.Bold,
            FontSize = 14,
            LineBreakMode = LineBreakMode.WordWrap
        };
        var body = new Label
        {
            Text = item.Body,
            FontSize = 13,
            LineBreakMode = LineBreakMode.WordWrap
        };
        var time = new Label
        {
            Text = item.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm"),
            FontSize = 11,
            Opacity = 0.6
        };

        var actions = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                MakeNormal("拒绝", () => ResolveAsync(item, false)),
                MakePrimary("同意", () => ResolveAsync(item, true))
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
        row.Add(new VerticalStackLayout { Spacing = 4, Children = { title, body, time } });
        row.Add(actions);
        Grid.SetColumn(actions, 1);

        return new UiCard { Content = row };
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

    private async Task ResolveAsync(AppMessageItem item, bool accepted)
    {
        try
        {
            var (ok, err) = await _host.RespondProjectionFeatureAsync(item, accepted).ConfigureAwait(true);
            if (ok)
                AppMessageInbox.Shared.Remove(item.Id);
            else if (!string.IsNullOrWhiteSpace(err))
                await DisplayAlert("消息", err, "确定");
        }
        catch (Exception ex)
        {
            await DisplayAlert("消息", ex.Message, "确定");
        }
    }
}
