using FlyScreen.Services.Programs;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;

namespace FlyScreen.AppMaui.Views.Controls;

/// <summary>程序列表行：列宽与表头共享绝对像素；启停按钮随运行状态切换。</summary>
public sealed class ProgListRowView : ContentView
{
    public static double[]? SharedColWidths;

    private readonly Grid _grid;
    private readonly Border _toggleHit;
    private readonly ShapePath _toggleIcon;
    private UserProgram? _bound;

    public ProgListRowView()
    {
        var check = new CheckBox { VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
        check.SetBinding(CheckBox.IsCheckedProperty, nameof(UserProgram.IsSelected));

        var name = new Label { VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        name.SetBinding(Label.TextProperty, nameof(UserProgram.Name));

        var lang = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        lang.SetBinding(Label.TextProperty, nameof(UserProgram.LanguageText));

        var size = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center };
        size.SetBinding(Label.TextProperty, nameof(UserProgram.SizeText));

        var status = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        status.SetBinding(Label.TextProperty, nameof(UserProgram.StatusText));

        _toggleIcon = MauiIcon.Create(IconCodes.Play, Color.FromArgb("#059669"), 16);
        _toggleHit = new Border
        {
            WidthRequest = 28,
            HeightRequest = 28,
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            Content = _toggleIcon
        };
        _toggleHit.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(async () =>
            {
                if (BindingContext is UserProgram prog && FindMainPage() is { } page)
                    await page.PagePrograms.ProgRowToggleAsync(prog);
            })
        });

        var moreIcon = MauiIcon.Create(IconCodes.MoreVertical, Color.FromArgb("#6B7280"), 16);
        var moreHit = new Border
        {
            WidthRequest = 28,
            HeightRequest = 28,
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            Content = moreIcon
        };
        moreHit.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(() =>
            {
                if (BindingContext is UserProgram prog && FindMainPage() is { } page)
                    page.PagePrograms.ProgRowMoreAsync(prog, moreHit);
            })
        });

        var actions = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children = { _toggleHit, moreHit }
        };

        _grid = new Grid
        {
            Padding = new Thickness(4, 6),
            ColumnSpacing = 4,
            MinimumHeightRequest = 36
        };
        _grid.Add(check, 0);
        _grid.Add(name, 1);
        _grid.Add(lang, 2);
        _grid.Add(size, 3);
        _grid.Add(status, 4);
        _grid.Add(actions, 5);
        Content = _grid;
        Loaded += (_, _) => ApplySharedWidths();
        BindingContextChanged += OnBindingContextChanged;
    }

    private void OnBindingContextChanged(object? sender, EventArgs e)
    {
        if (_bound != null)
            _bound.PropertyChanged -= OnProgPropertyChanged;
        _bound = BindingContext as UserProgram;
        if (_bound != null)
            _bound.PropertyChanged += OnProgPropertyChanged;
        ApplyToggleVisual();
    }

    private void OnProgPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null
            or nameof(UserProgram.RuntimeStatus)
            or nameof(UserProgram.IsActivelyRunning)
            or nameof(UserProgram.ActionToggleIconCode))
            MainThread.BeginInvokeOnMainThread(ApplyToggleVisual);
    }

    private void ApplyToggleVisual()
    {
        var running = _bound?.IsActivelyRunning == true;
        var color = Color.FromArgb(running ? "#DC2626" : "#059669");
        _toggleIcon.Data = MauiIcon.Parse(running ? IconCodes.Stop : IconCodes.Play);
        _toggleIcon.Fill = color;
        // 勿在状态切换时改 ToolTip：Windows WinRT MapToolTip 会抛 HR 异常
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
        if (_grid.Children.Count > 2 && _grid.Children[2] is View lang)
            lang.IsVisible = SharedColWidths[2] > 1;
        if (_grid.Children.Count > 3 && _grid.Children[3] is View size)
            size.IsVisible = SharedColWidths[3] > 1;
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


