using FlyScreen.Ui.Theme;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Handlers;

namespace FlyScreen.Ui.Maui;

/// <summary>
/// 挂在原生 Button 上的图标与排布。用法对齐 Panuon：<c>ui:ButtonHelper.Icon</c>。
/// 控件仍是 Button。属性变化时由本类自己刷新，应用不注册 Handler。
/// </summary>
public static class ButtonHelper
{
    internal const string MappingKey = "Fly.ButtonHelper";

    public static readonly BindableProperty IconProperty =
        BindableProperty.CreateAttached("Icon", typeof(Geometry), typeof(ButtonHelper), null,
            propertyChanged: OnChanged);

    public static readonly BindableProperty IconColorProperty =
        BindableProperty.CreateAttached("IconColor", typeof(Color), typeof(ButtonHelper), null,
            propertyChanged: OnChanged);

    public static readonly BindableProperty ContentLayoutProperty =
        BindableProperty.CreateAttached("ContentLayout", typeof(string), typeof(ButtonHelper), "Left,4",
            propertyChanged: OnChanged);

    public static readonly BindableProperty TextModeProperty =
        BindableProperty.CreateAttached("TextMode", typeof(ButtonTextMode), typeof(ButtonHelper), ButtonTextMode.Auto,
            propertyChanged: OnChanged);

    public static readonly BindableProperty IsCompactProperty =
        BindableProperty.CreateAttached("IsCompact", typeof(bool), typeof(ButtonHelper), false,
            propertyChanged: OnChanged);

    private static readonly BindableProperty HookedProperty =
        BindableProperty.CreateAttached("Hooked", typeof(bool), typeof(ButtonHelper), false);

    private static readonly BindableProperty SizeLockedProperty =
        BindableProperty.CreateAttached("SizeLocked", typeof(bool), typeof(ButtonHelper), false);

    static ButtonHelper()
    {
        ButtonHandler.Mapper.AppendToMapping(MappingKey, (_, view) =>
        {
            if (view is Button button)
                ButtonChrome.Apply(button);
        });
    }

    public static Geometry? GetIcon(BindableObject view) => (Geometry?)view.GetValue(IconProperty);
    public static void SetIcon(BindableObject view, Geometry? value) => view.SetValue(IconProperty, value);

    public static Color? GetIconColor(BindableObject view) => (Color?)view.GetValue(IconColorProperty);
    public static void SetIconColor(BindableObject view, Color? value) => view.SetValue(IconColorProperty, value);

    public static string GetContentLayout(BindableObject view) => (string)view.GetValue(ContentLayoutProperty);
    public static void SetContentLayout(BindableObject view, string value) => view.SetValue(ContentLayoutProperty, value);

    public static ButtonTextMode GetTextMode(BindableObject view) => (ButtonTextMode)view.GetValue(TextModeProperty);
    public static void SetTextMode(BindableObject view, ButtonTextMode value) => view.SetValue(TextModeProperty, value);

    public static bool GetIsCompact(BindableObject view) => (bool)view.GetValue(IsCompactProperty);
    public static void SetIsCompact(BindableObject view, bool value) => view.SetValue(IsCompactProperty, value);

    public static bool ShowsText(Button button)
    {
        var mode = GetTextMode(button);
        if (mode == ButtonTextMode.Never) return false;
        if (string.IsNullOrWhiteSpace(button.Text)) return false;
        if (mode == ButtonTextMode.Auto && GetIsCompact(button)) return false;
        return true;
    }

    private static void OnChanged(BindableObject bindable, object? oldValue, object? newValue)
    {
        if (bindable is not Button button) return;
        EnsureHook(button);
        ApplyMetrics(button);
        button.Handler?.UpdateValue(MappingKey);
    }

    private static void EnsureHook(Button button)
    {
        if (button.GetValue(HookedProperty) is true) return;
        button.SetValue(HookedProperty, true);
        button.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Button.Text) or nameof(Button.TextColor) or nameof(Button.HeightRequest))
            {
                ApplyMetrics(button);
                button.Handler?.UpdateValue(MappingKey);
            }
        };
    }

    /// <summary>无文字时收成边长等于高度的正方形，宽度跟全局按钮高度走。</summary>
    public static void ApplyMetrics(Button button)
    {
        if (GetIcon(button) == null) return;
        var square = !ShowsText(button);
        var locked = button.GetValue(SizeLockedProperty) is true;
        if (square)
        {
            var side = button.HeightRequest > 0 ? button.HeightRequest : ThemeMetrics.ControlHeight;
            button.WidthRequest = side;
            button.MinimumWidthRequest = side;
            button.MaximumWidthRequest = side;
            button.Padding = new Thickness(0);
            button.SetValue(SizeLockedProperty, true);
        }
        else if (locked)
        {
            button.ClearValue(Button.WidthRequestProperty);
            button.ClearValue(Button.MinimumWidthRequestProperty);
            button.ClearValue(Button.MaximumWidthRequestProperty);
            button.ClearValue(Button.PaddingProperty);
            button.SetValue(SizeLockedProperty, false);
        }
    }
}
