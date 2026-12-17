using FlyScreen.AppMaui.Services;
using FlyScreen.Services.Messaging;
using Microsoft.Maui.Layouts;

namespace FlyScreen.AppMaui.Views.Controls;

/// <summary>应用内右下角投影申请提示（约 5 秒自动消失）。</summary>
public static class ProjectionFeatureToast
{
    private const string ToastStyleId = "ProjectionFeatureToast";
    private static AbsoluteLayout? _host;
    private static CancellationTokenSource? _cts;

    public static void Attach(AbsoluteLayout overlayHost)
        => _host = overlayHost;

    public static void Show(MauiAppHost host, AppMessageItem item)
    {
        if (item.Kind != AppMessageKind.ProjectionFeatureRequest) return;
        if (_host == null) return;

        MainThread.BeginInvokeOnMainThread(() => ShowCore(host, item));
    }

    private static void ShowCore(MauiAppHost host, AppMessageItem item)
    {
        if (_host == null) return;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        var title = new Label
        {
            Text = string.IsNullOrWhiteSpace(item.Title) ? "投影申请" : item.Title,
            FontAttributes = FontAttributes.Bold,
            FontSize = 13,
            TextColor = Colors.White
        };
        var body = new Label
        {
            Text = item.Body,
            FontSize = 12,
            TextColor = Color.FromArgb("#D1D5DB"),
            LineBreakMode = LineBreakMode.WordWrap
        };
        var reject = new Button { Text = "拒绝", WidthRequest = 64, HeightRequest = 30 };
        var accept = new Button { Text = "同意", WidthRequest = 64, HeightRequest = 30 };
        var card = new Border
        {
            StyleId = ToastStyleId,
            BackgroundColor = Color.FromArgb("#F21F1F23"),
            Stroke = Color.FromArgb("#3F3F46"),
            StrokeThickness = 1,
            Padding = new Thickness(14, 12),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    title,
                    body,
                    new HorizontalStackLayout
                    {
                        Spacing = 8,
                        HorizontalOptions = LayoutOptions.End,
                        Children = { reject, accept }
                    }
                }
            }
        };

        // 清掉旧 toast
        foreach (var child in _host.Children.OfType<Element>().ToList())
        {
            if (child is View v && string.Equals(v.StyleId, ToastStyleId, StringComparison.Ordinal))
                _host.Children.Remove(v);
        }

        card.InputTransparent = false;
        AbsoluteLayout.SetLayoutFlags(card, AbsoluteLayoutFlags.PositionProportional | AbsoluteLayoutFlags.WidthProportional);
        AbsoluteLayout.SetLayoutBounds(card, new Rect(1, 1, 0.86, AbsoluteLayout.AutoSize));
        card.Margin = new Thickness(0, 0, 12, 12);
        _host.InputTransparent = false;
        _host.Children.Add(card);

        async Task Resolve(bool accepted)
        {
            try
            {
                var (ok, _) = await host.RespondProjectionFeatureAsync(item, accepted).ConfigureAwait(true);
                if (ok) AppMessageInbox.Shared.Remove(item.Id);
            }
            catch { /* ignore */ }

            Remove(card);
        }

        reject.Clicked += async (_, _) => await Resolve(false);
        accept.Clicked += async (_, _) => await Resolve(true);

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(5000, token).ConfigureAwait(false);
                MainThread.BeginInvokeOnMainThread(() => Remove(card));
            }
            catch (OperationCanceledException) { /* ignore */ }
        }, token);
    }

    private static void Remove(View card)
    {
        try
        {
            if (_host?.Children.Contains(card) == true)
                _host.Children.Remove(card);
            if (_host != null && _host.Children.Count == 0)
                _host.InputTransparent = true;
        }
        catch { /* ignore */ }
    }
}

