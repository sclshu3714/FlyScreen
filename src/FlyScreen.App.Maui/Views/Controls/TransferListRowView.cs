using System.ComponentModel;
using FlyScreen.Models;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;

namespace FlyScreen.AppMaui.Views.Controls;

/// <summary>传输列表行：列宽与表头共享；窄屏可隐藏对端/大小，文件名优先。</summary>
public sealed class TransferListRowView : ContentView
{
    public static double[]? SharedColWidths;

    private readonly Grid _grid;
    private readonly View _peer;
    private readonly View _size;
    private readonly BoxView _progressFill;
    private readonly Grid _progressHost;
    private TransferItem? _bound;

    public TransferListRowView()
    {
        var dir = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        dir.SetBinding(Label.TextProperty, nameof(TransferItem.DirectionText));

        var name = new Label
        {
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            TextDecorations = TextDecorations.Underline
        };
        name.SetDynamicResource(Label.TextColorProperty, "Primary");
        name.SetBinding(Label.TextProperty, nameof(TransferItem.FileName));
        name.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(() =>
            {
                if (BindingContext is TransferItem item && FindMainPage() is { } page)
                    page.PageTransfer.RevealTransferPath(item);
            })
        });

        var peer = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        peer.SetBinding(Label.TextProperty, nameof(TransferItem.PeerName));
        _peer = peer;

        var size = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        size.SetBinding(Label.TextProperty, nameof(TransferItem.SizeText));
        _size = size;

        var status = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        status.SetBinding(Label.TextProperty, nameof(TransferItem.Status));

        // 列表操作：Path 直接量边长，避免 Button.ImageSource 在 WinUI 上撑大
        var deleteIcon = MauiIcon.Create(IconCodes.Delete, Color.FromArgb("#EF4444"), 16);
        var deleteHit = new Border
        {
            WidthRequest = 28,
            HeightRequest = 28,
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            Content = deleteIcon
        };
        deleteHit.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(async () =>
            {
                if (BindingContext is TransferItem item && FindMainPage() is { } page)
                    await page.PageTransfer.DeleteTransferAsync(item);
            })
        });

        _grid = new Grid
        {
            Padding = new Thickness(10, 8),
            ColumnSpacing = 4,
            MinimumHeightRequest = 40
        };
        _grid.Add(dir, 0);
        _grid.Add(name, 1);
        _grid.Add(peer, 2);
        _grid.Add(size, 3);
        _grid.Add(status, 4);
        _grid.Add(deleteHit, 5);

        // 行背景进度：色条垂直铺满整行，宽度按 ProgressFraction
        _progressFill = new BoxView
        {
            Color = Color.FromArgb("#402563EB"),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Fill,
            InputTransparent = true,
            IsVisible = false
        };
        _progressHost = new Grid { InputTransparent = true };
        _progressHost.Add(_progressFill);
        _progressHost.SizeChanged += (_, _) => SyncProgressWidth();

        var root = new Grid();
        root.Add(_progressHost);
        root.Add(_grid);
        Content = root;
        Loaded += (_, _) => ApplySharedWidths();
        BindingContextChanged += OnBindingContextChanged;
    }

    private void OnBindingContextChanged(object? sender, EventArgs e)
    {
        if (_bound != null)
            _bound.PropertyChanged -= OnItemPropertyChanged;
        _bound = BindingContext as TransferItem;
        if (_bound != null)
            _bound.PropertyChanged += OnItemPropertyChanged;
        SyncProgressWidth();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null
            or nameof(TransferItem.ProgressFraction)
            or nameof(TransferItem.ShowProgressBackground)
            or nameof(TransferItem.Progress))
            SyncProgressWidth();
    }

    private void SyncProgressWidth()
    {
        if (_bound == null || !_bound.ShowProgressBackground)
        {
            _progressFill.IsVisible = false;
            return;
        }

        _progressFill.IsVisible = true;
        var w = _progressHost.Width;
        if (w <= 0) w = Width;
        _progressFill.WidthRequest = Math.Max(0, w * Math.Clamp(_bound.ProgressFraction, 0, 1));
    }

    public void ApplySharedWidths()
    {
        if (SharedColWidths is not { Length: 6 }) return;
        _grid.ColumnDefinitions = new ColumnDefinitionCollection
        {
            new(new GridLength(SharedColWidths[0])),
            new(new GridLength(SharedColWidths[1])),
            new(new GridLength(SharedColWidths[2])),
            new(new GridLength(SharedColWidths[3])),
            new(new GridLength(SharedColWidths[4])),
            new(new GridLength(SharedColWidths[5])),
        };
        _peer.IsVisible = SharedColWidths[2] > 1;
        _size.IsVisible = SharedColWidths[3] > 1;
    }

    private MainPage? FindMainPage()
    {
        Element? e = this;
        while (e != null)
        {
            if (e is MainPage p) return p;
            e = e.Parent;
        }
        return null;
    }
}


