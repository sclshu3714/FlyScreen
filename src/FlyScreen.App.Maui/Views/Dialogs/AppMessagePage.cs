using System.Collections.ObjectModel;
using FlyScreen.AppMaui.Services;
using FlyScreen.Services.Messaging;

namespace FlyScreen.AppMaui.Views.Dialogs;

/// <summary>消息中心：投影功能申请列表。</summary>
public sealed class AppMessagePage : ContentPage
{
    private readonly MauiAppHost _host;
    private readonly ObservableCollection<AppMessageItem> _items = [];
    private readonly CollectionView _list;
    private readonly Label _empty;

    public AppMessagePage(MauiAppHost host)
    {
        _host = host;
        Title = "消息";
        ToolbarItems.Add(new ToolbarItem("关闭", null, async () =>
        {
            try { await Navigation.PopModalAsync(); } catch { /* ignore */ }
        }));
        _list = new CollectionView
        {
            ItemsSource = _items,
            ItemTemplate = new DataTemplate(() =>
            {
                var title = new Label { FontAttributes = FontAttributes.Bold, FontSize = 14 };
                title.SetBinding(Label.TextProperty, nameof(AppMessageItem.Title));
                var body = new Label { FontSize = 13, LineBreakMode = LineBreakMode.WordWrap };
                body.SetBinding(Label.TextProperty, nameof(AppMessageItem.Body));
                var time = new Label { FontSize = 11, Opacity = 0.6 };
                time.SetBinding(Label.TextProperty, nameof(AppMessageItem.CreatedAt));

                var reject = new Button { Text = "拒绝", WidthRequest = 64, HeightRequest = 32 };
                reject.SetBinding(Button.CommandParameterProperty, ".");
                reject.Clicked += async (_, e) =>
                {
                    if (reject.CommandParameter is AppMessageItem item)
                        await ResolveAsync(item, false).ConfigureAwait(true);
                };
                var accept = new Button { Text = "同意", WidthRequest = 64, HeightRequest = 32 };
                accept.SetBinding(Button.CommandParameterProperty, ".");
                accept.Clicked += async (_, e) =>
                {
                    if (accept.CommandParameter is AppMessageItem item)
                        await ResolveAsync(item, true).ConfigureAwait(true);
                };

                var actions = new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children = { reject, accept }
                };
                var row = new Grid
                {
                    Padding = new Thickness(12, 10),
                    ColumnDefinitions = new ColumnDefinitionCollection
                    {
                        new(GridLength.Star),
                        new(GridLength.Auto)
                    }
                };
                var text = new VerticalStackLayout { Spacing = 4, Children = { title, body, time } };
                row.Add(text);
                row.Add(actions);
                Grid.SetColumn(actions, 1);
                return new Border
                {
                    Padding = 0,
                    StrokeThickness = 0,
                    Content = row
                };
            })
        };
        _empty = new Label
        {
            Text = "暂无消息",
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false
        };
        Content = new Grid
        {
            Children = { _list, _empty }
        };
        Reload();
        AppMessageInbox.Shared.Changed += OnChanged;
        Disappearing += (_, _) => AppMessageInbox.Shared.Changed -= OnChanged;
    }

    private void OnChanged(int _) => MainThread.BeginInvokeOnMainThread(Reload);

    private void Reload()
    {
        _items.Clear();
        foreach (var item in AppMessageInbox.Shared.Snapshot().Where(i => !i.Handled))
            _items.Add(item);
        _empty.IsVisible = _items.Count == 0;
        _list.IsVisible = _items.Count > 0;
    }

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

