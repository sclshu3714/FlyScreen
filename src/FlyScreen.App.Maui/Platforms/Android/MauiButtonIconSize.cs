#if ANDROID
using System.Runtime.CompilerServices;
using FlyScreen.Ui.Theme.Maui.Icons;
using Android.Widget;
using Google.Android.Material.Button;
using Microsoft.Maui.Platform;
using AView = Android.Views.View;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// MaterialButton 图标默认偏大，且默认 inset/内边距会把小方钮里的图标挤偏裁切。
/// 按 Theme 逻辑边长约束 IconSize，并去掉会破坏纯图标方钮的 inset。
/// </summary>
internal static class MauiButtonIconSize
{
    private static readonly ConditionalWeakTable<AView, HookState> Hooks = new();

    public static void Hook(Microsoft.Maui.Controls.Button button, AView native)
    {
        Apply(button, native);

        if (Hooks.TryGetValue(native, out var existing))
        {
            existing.Button = button;
            return;
        }

        var state = new HookState(button, native);
        Hooks.Add(native, state);
        native.ViewAttachedToWindow += state.OnAttached;
        native.LayoutChange += state.OnLayoutChange;
    }

    public static void Apply(Microsoft.Maui.Controls.Button button, AView native)
    {
        var size = MauiIconImage.GetIconDisplaySize(button);
        if (size <= 0) return;

        try
        {
            var density = native.Resources?.DisplayMetrics?.Density ?? 1f;
            var px = (int)Math.Ceiling(
                button.Handler?.MauiContext?.Context?.ToPixels(size)
                ?? size * density);
            if (px <= 0) return;

            if (native is MaterialButton material)
            {
                // 默认上下 inset≈6dp：背景白块被缩小，图标仍按控件盒排布 → 看起来「挤出」方钮
                material.InsetTop = 0;
                material.InsetBottom = 0;
                material.IconSize = px;

                var iconOnly = string.IsNullOrEmpty(button.Text);
                material.IconPadding = iconOnly
                    ? 0
                    : Math.Max(0, (int)Math.Ceiling(button.ContentLayout.Spacing * density));
                material.IconGravity = MaterialButton.IconGravityTextStart;

                if (iconOnly)
                {
                    // 纯图标方钮：去掉 Material 默认左右 padding，避免菜单/消息被挤偏裁切
                    material.SetPadding(0, 0, 0, 0);
                }

                var icon = material.Icon;
                if (icon != null)
                    icon.SetBounds(0, 0, px, px);
            }
            else if (native is TextView tv)
            {
                var pad = Math.Max(0, px / 8);
                tv.CompoundDrawablePadding = pad;
                var draws = tv.GetCompoundDrawablesRelative();
                foreach (var d in draws)
                {
                    if (d == null) continue;
                    d.SetBounds(0, 0, px, px);
                }
                tv.SetCompoundDrawablesRelative(draws[0], draws[1], draws[2], draws[3]);
            }
        }
        catch
        {
            /* ignore */
        }
    }

    private sealed class HookState
    {
        public Microsoft.Maui.Controls.Button Button;
        private readonly AView _native;

        public HookState(Microsoft.Maui.Controls.Button button, AView native)
        {
            Button = button;
            _native = native;
        }

        public void OnAttached(object? sender, AView.ViewAttachedToWindowEventArgs e)
            => Apply(Button, _native);

        public void OnLayoutChange(object? sender, AView.LayoutChangeEventArgs e)
        {
            if (e.Left == e.OldLeft && e.Top == e.OldTop
                && e.Right == e.OldRight && e.Bottom == e.OldBottom)
                return;
            Apply(Button, _native);
        }
    }
}
#endif
