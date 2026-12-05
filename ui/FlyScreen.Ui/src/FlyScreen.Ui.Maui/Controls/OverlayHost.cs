using FlyScreen.Ui.Appearance;
using MauiLabel = Microsoft.Maui.Controls.Label;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>
/// 页面级浮层宿主：MAUI 无窗口级 Popup，对话框 / Flyout 挂到当前页面根部的覆盖 Grid。
/// 首次使用时将 ContentPage.Content 包进一个单格 Grid，之后复用。
/// </summary>
internal static class OverlayHost
{
    private const string RootId = "FlyScreen.Ui.OverlayRoot";

    public static Grid? Resolve(Element? anchor = null)
    {
        if ((FindPage(anchor) ?? CurrentPage()) is not ContentPage page)
            return null;

        if (page.Content is Grid { StyleId: RootId } root)
            return root;

        var wrapper = new Grid { StyleId = RootId };
        var original = page.Content;
        page.Content = wrapper;
        if (original is not null)
            wrapper.Add(original);
        return wrapper;
    }

    /// <summary>加入覆盖层并铺满宿主所有行列。</summary>
    public static void Add(Grid host, View overlay)
    {
        if (!host.Children.Contains(overlay))
            host.Children.Add(overlay);
        Grid.SetRowSpan(overlay, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(overlay, Math.Max(1, host.ColumnDefinitions.Count));
    }

    public static void Remove(View overlay)
    {
        if (overlay.Parent is Layout layout)
            layout.Children.Remove(overlay);
    }

    /// <summary>元素左上角相对 <paramref name="ancestor"/> 的坐标（含平移与滚动偏移）。</summary>
    public static Point PositionIn(VisualElement element, Element ancestor)
    {
        double x = 0, y = 0;
        Element? current = element;
        while (current is not null && !ReferenceEquals(current, ancestor))
        {
            if (current is VisualElement ve)
            {
                x += ve.X + ve.TranslationX;
                y += ve.Y + ve.TranslationY;
            }

            if (current.Parent is ScrollView scroll)
            {
                x -= scroll.ScrollX;
                y -= scroll.ScrollY;
            }

            current = current.Parent;
        }

        return new Point(x, y);
    }

    private static Page? FindPage(Element? element)
    {
        for (var current = element; current is not null; current = current.Parent)
        {
            if (current is Page page)
                return page;
        }

        return null;
    }

    private static Page? CurrentPage()
    {
        var app = Application.Current;
        var page = app?.Windows.FirstOrDefault()?.Page ?? app?.MainPage;
        if (page?.Navigation.ModalStack.LastOrDefault() is { } modal)
            page = modal;

        while (true)
        {
            switch (page)
            {
                case Shell shell when shell.CurrentPage is not null:
                    page = shell.CurrentPage;
                    break;
                case NavigationPage { CurrentPage: not null } nav:
                    page = nav.CurrentPage;
                    break;
                case FlyoutPage flyout:
                    page = flyout.Detail;
                    break;
                case TabbedPage { CurrentPage: not null } tabs:
                    page = tabs.CurrentPage;
                    break;
                default:
                    return page;
            }
        }
    }
}

/// <summary>
/// MAUI 覆盖式对话框公共骨架：半透明遮罩 + 居中面板（标题 / 正文 / Content / 按钮行）。
/// <see cref="ContentDialog"/> 与 <see cref="MessageBox"/> 共用。
/// </summary>
public abstract class OverlayDialogBase : ContentView
{
    private readonly Grid _root;
    private Grid? _attachedHost;

    protected OverlayDialogBase()
    {
        IsVisible = false;

        TitleLabel = new MauiLabel { FontSize = 20, FontAttributes = FontAttributes.Bold, Margin = new Thickness(0, 0, 0, 12) };
        MessageLabel = new MauiLabel { LineBreakMode = LineBreakMode.WordWrap };
        ContentSlot = new ContentPresenter();
        ButtonRow = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 24, 0, 0)
        };

        Panel = FlyVisuals.CreateBorder(12);
        Panel.Padding = new Thickness(24);
        Panel.Margin = new Thickness(24);
        Panel.MinimumWidthRequest = 280;
        Panel.MaximumWidthRequest = 560;
        Panel.HorizontalOptions = LayoutOptions.Center;
        Panel.VerticalOptions = LayoutOptions.Center;
        Panel.Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.25f, Radius = 32, Offset = new Point(0, 8) };
        Body = new VerticalStackLayout { Children = { TitleLabel, MessageLabel, ContentSlot, ButtonRow } };
        Panel.Content = Body;

        // 遮罩吞掉点击，避免穿透到下层页面
        var scrim = new BoxView { Color = Color.FromArgb("#80000000") };
        scrim.GestureRecognizers.Add(new TapGestureRecognizer());

        _root = new Grid { Children = { scrim, Panel } };
        ControlTemplate = new ControlTemplate(() => _root);
    }

    protected Border Panel { get; }
    protected VerticalStackLayout Body { get; }
    protected MauiLabel TitleLabel { get; }
    protected MauiLabel MessageLabel { get; }
    protected ContentPresenter ContentSlot { get; }
    protected HorizontalStackLayout ButtonRow { get; }

    /// <summary>显示浮层：不在视觉树中时挂到当前页面覆盖层。</summary>
    protected void OpenOverlay()
    {
        if (Parent is null)
        {
            _attachedHost = OverlayHost.Resolve()
                            ?? throw new InvalidOperationException("找不到可承载对话框的 ContentPage。");
            OverlayHost.Add(_attachedHost, this);
        }

        IsVisible = true;
    }

    protected void CloseOverlay()
    {
        IsVisible = false;
        if (_attachedHost is null) return;
        OverlayHost.Remove(this);
        _attachedHost = null;
    }

    protected void ApplySurface(bool useWallpaper)
    {
        var useWallpaperSurface = useWallpaper && ThemeService.Current == ApplicationTheme.Wallpaper;
        Panel.BackgroundColor = useWallpaperSurface
            ? ThemeColors.Get("CardBackground", ThemeColors.Get("PopupBackground", Colors.White))
            : ThemeColors.Get("PopupBackground", ThemeColors.Get("CardBackground", Colors.White));
        Panel.Stroke = ThemeColors.Get("StrokePrimary", Colors.LightGray);
        MessageLabel.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        TitleLabel.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
    }

    protected static void ApplyButton(Microsoft.Maui.Controls.Button button, string text, ControlAppearance appearance,
        bool enabled = true)
    {
        button.Text = text;
        button.IsVisible = !string.IsNullOrEmpty(text);
        button.IsEnabled = enabled;
        FlyVisuals.StyleButton(button, appearance);
        button.Opacity = enabled ? 1 : 0.45;
    }
}
