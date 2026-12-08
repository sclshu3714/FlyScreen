#if ANDROID
using System.ComponentModel;
using System.Runtime.CompilerServices;
using FlyScreen.Ui.Theme.Maui.Icons;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Microsoft.Maui.Platform;
using AView = Android.Views.View;
using ARunnable = Java.Lang.Runnable;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// MaterialButton 纯图标居中。
/// MAUI 在 ImageSource 加载完成后会再跑 UpdateContentLayout（只设 IconGravityTextStart，不设 Gravity.Center），
/// 固定尺寸工具栏又常不触发 LayoutChange → 图标贴左复发。
/// 策略：只改原生属性；在 ContentLayout/Padding/Text/Source 映射后 Post 再强制一次。
/// </summary>
internal static class MauiButtonIconSize
{
    private static readonly ConditionalWeakTable<AView, HookState> Hooks = new();

    public static void Hook(Microsoft.Maui.Controls.Button button, AView native)
        => EnsureHooked(button, native).RequestApply(immediate: true);

    /// <summary>供 ButtonHandler 各属性 Mapper 末尾调用（ContentLayout 必挂）。</summary>
    public static void AfterMapper(Microsoft.Maui.Controls.Button button, AView native)
        => EnsureHooked(button, native).RequestApply(immediate: false);

    private static HookState EnsureHooked(Microsoft.Maui.Controls.Button button, AView native)
    {
        if (Hooks.TryGetValue(native, out var existing))
        {
            existing.Retarget(button);
            return existing;
        }

        var state = new HookState(button, native);
        Hooks.Add(native, state);
        state.Attach();
        return state;
    }

    private static void ApplyNative(Microsoft.Maui.Controls.Button button, AView native)
    {
        var iconOnly = string.IsNullOrWhiteSpace(button.Text);
        var size = MauiIconImage.GetIconDisplaySize(button);
        if (size <= 0)
        {
            // 未挂 IconDisplaySize 的纯图标钮仍需居中（如部分绑定 ImageSource）
            if (!iconOnly || button.ImageSource == null) return;
            size = 16;
        }

        try
        {
            var density = native.Resources?.DisplayMetrics?.Density ?? 1f;
            var px = (int)Math.Ceiling(
                button.Handler?.MauiContext?.Context?.ToPixels(size)
                ?? size * density);
            if (px <= 0) return;

            if (native is MaterialButton material)
            {
                material.InsetTop = 0;
                material.InsetBottom = 0;
                material.IconSize = px;
                material.IconPadding = iconOnly
                    ? 0
                    : Math.Max(0, (int)Math.Ceiling(button.ContentLayout.Spacing * density));
                material.IconGravity = MaterialButton.IconGravityTextStart;
                material.Gravity = iconOnly
                    ? GravityFlags.Center
                    : GravityFlags.CenterVertical | GravityFlags.Start;

                if (iconOnly)
                    material.SetPadding(0, 0, 0, 0);

                var icon = material.Icon;
                if (icon != null)
                    icon.SetBounds(0, 0, px, px);
            }
            else if (native is TextView tv)
            {
                tv.Gravity = iconOnly
                    ? GravityFlags.Center
                    : GravityFlags.CenterVertical | GravityFlags.Start;
                tv.CompoundDrawablePadding = iconOnly
                    ? 0
                    : Math.Max(0, px / 8);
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
        private readonly ARunnable _applyRunnable;
        private readonly ARunnable _applyDelayedRunnable;
        private bool _attached;

        public HookState(Microsoft.Maui.Controls.Button button, AView native)
        {
            Button = button;
            _native = native;
            _applyRunnable = new ARunnable(() => ApplyNative(Button, _native));
            _applyDelayedRunnable = new ARunnable(() => ApplyNative(Button, _native));
        }

        public void Attach()
        {
            if (_attached) return;
            _attached = true;
            Button.PropertyChanged += OnButtonPropertyChanged;
            _native.ViewAttachedToWindow += OnAttached;
            _native.LayoutChange += OnLayoutChange;
        }

        public void Retarget(Microsoft.Maui.Controls.Button button)
        {
            if (ReferenceEquals(Button, button)) return;
            Button.PropertyChanged -= OnButtonPropertyChanged;
            Button = button;
            Button.PropertyChanged += OnButtonPropertyChanged;
        }

        public void RequestApply(bool immediate)
        {
            if (immediate)
                ApplyNative(Button, _native);

            // 排到 MAUI Mapper / 图片加载回流之后
            _native.RemoveCallbacks(_applyRunnable);
            _native.Post(_applyRunnable);
            _native.RemoveCallbacks(_applyDelayedRunnable);
            _native.PostDelayed(_applyDelayedRunnable, 48);
        }

        private void OnButtonPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null
                or nameof(Microsoft.Maui.Controls.Button.Text)
                or nameof(Microsoft.Maui.Controls.Button.Padding)
                or nameof(Microsoft.Maui.Controls.Button.ContentLayout)
                or nameof(Microsoft.Maui.Controls.Button.ImageSource)
                or nameof(VisualElement.WidthRequest)
                or nameof(VisualElement.HeightRequest)
                or nameof(VisualElement.IsVisible))
            {
                RequestApply(immediate: false);
            }
        }

        private void OnAttached(object? sender, AView.ViewAttachedToWindowEventArgs e)
            => RequestApply(immediate: true);

        private void OnLayoutChange(object? sender, AView.LayoutChangeEventArgs e)
            => RequestApply(immediate: true);
    }
}
#endif
