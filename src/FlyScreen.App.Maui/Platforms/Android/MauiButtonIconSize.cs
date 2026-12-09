#if ANDROID
using System.ComponentModel;
using System.Linq;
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
/// MAUI MapImageSource 是异步的：Mapper 返回时 Icon 往往还是 null；固定宽高钮也不一定会再 LayoutChange。
/// 因此必须在「图标真正挂上」之后再设 Gravity/Insets（见 <see cref="AfterImageLoaded"/>）。
/// </summary>
internal static class MauiButtonIconSize
{
    private static readonly ConditionalWeakTable<AView, HookState> Hooks = new();
    private static readonly int[] RetryDelaysMs = [0, 16, 48, 120, 280, 600];

    public static void Hook(Microsoft.Maui.Controls.Button button, AView native)
        => EnsureHooked(button, native).RequestApply(immediate: true);

    /// <summary>供 ContentLayout/Padding/Text 等 Mapper 末尾调用。</summary>
    public static void AfterMapper(Microsoft.Maui.Controls.Button button, AView native)
        => EnsureHooked(button, native).RequestApply(immediate: false);

    /// <summary>ImageSource 异步加载完成后调用（此时 MaterialButton.Icon 已就绪）。</summary>
    public static void AfterImageLoaded(Microsoft.Maui.Controls.Button button, AView native)
        => EnsureHooked(button, native).RequestApply(immediate: true);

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
                // Material 默认 inset/minWidth 会把「内容区」挤偏；纯图标必须清掉
                material.InsetTop = 0;
                material.InsetBottom = 0;
                if (iconOnly)
                {
                    material.SetMinWidth(0);
                    material.SetMinHeight(0);
                    material.SetMinimumWidth(0);
                    material.SetMinimumHeight(0);
                    material.SetPadding(0, 0, 0, 0);
                    material.IconPadding = 0;
                    material.IconGravity = MaterialButton.IconGravityTextStart;
                    material.Gravity = GravityFlags.Center;
                    // 勿对 MauiResizableDrawable 强改 Bounds/IconSize：会与 OnMeasure.CalculateIconSize 互殴
                }
                else
                {
                    material.IconPadding = Math.Max(0, (int)Math.Ceiling(button.ContentLayout.Spacing * density));
                    material.IconGravity = MaterialButton.IconGravityTextStart;
                    material.Gravity = GravityFlags.CenterVertical | GravityFlags.Start;
                    material.IconSize = px;
                }
            }
            else if (native is TextView tv)
            {
                tv.Gravity = iconOnly
                    ? GravityFlags.Center
                    : GravityFlags.CenterVertical | GravityFlags.Start;
                tv.CompoundDrawablePadding = iconOnly
                    ? 0
                    : Math.Max(0, px / 8);
                if (iconOnly)
                    tv.SetPadding(0, 0, 0, 0);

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

    private static bool HasNativeIcon(AView native) =>
        native is MaterialButton { Icon: not null }
        || (native is TextView tv && tv.GetCompoundDrawablesRelative().Any(d => d != null));

    private sealed class HookState
    {
        public Microsoft.Maui.Controls.Button Button;
        private readonly AView _native;
        private readonly ARunnable[] _retryRunnables;
        private bool _attached;
        private bool _preDrawRegistered;
        private PreDrawListener? _preDraw;

        public HookState(Microsoft.Maui.Controls.Button button, AView native)
        {
            Button = button;
            _native = native;
            _retryRunnables = new ARunnable[RetryDelaysMs.Length];
            for (var i = 0; i < RetryDelaysMs.Length; i++)
            {
                var delayIndex = i;
                _retryRunnables[i] = new ARunnable(() => OnRetry(delayIndex));
            }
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
            CancelRetries();
            if (immediate)
                ApplyNative(Button, _native);

            // 图标尚未挂上：重试 + PreDraw，直到 Icon 就绪后再居中
            var iconOnly = string.IsNullOrWhiteSpace(Button.Text);
            if (iconOnly && Button.ImageSource != null && !HasNativeIcon(_native))
            {
                EnsurePreDraw();
                for (var i = 0; i < _retryRunnables.Length; i++)
                {
                    var delay = RetryDelaysMs[i];
                    if (delay <= 0)
                        _native.Post(_retryRunnables[i]);
                    else
                        _native.PostDelayed(_retryRunnables[i], delay);
                }
            }
            else
            {
                _native.Post(_retryRunnables[0]);
                _native.PostDelayed(_retryRunnables[2], RetryDelaysMs[2]);
            }
        }

        private void OnRetry(int _)
        {
            ApplyNative(Button, _native);
            if (string.IsNullOrWhiteSpace(Button.Text)
                && Button.ImageSource != null
                && !HasNativeIcon(_native))
            {
                EnsurePreDraw();
                return;
            }

            RemovePreDraw();
        }

        private void EnsurePreDraw()
        {
            if (_preDrawRegistered) return;
            _preDraw ??= new PreDrawListener(() =>
            {
                if (!HasNativeIcon(_native) && Button.ImageSource != null)
                    return true; // keep listening

                ApplyNative(Button, _native);
                RemovePreDraw();
                return true;
            });
            try
            {
                _native.ViewTreeObserver?.AddOnPreDrawListener(_preDraw);
                _preDrawRegistered = true;
            }
            catch
            {
                /* ignore */
            }
        }

        private void RemovePreDraw()
        {
            if (!_preDrawRegistered || _preDraw == null) return;
            try
            {
                _native.ViewTreeObserver?.RemoveOnPreDrawListener(_preDraw);
            }
            catch
            {
                /* ignore */
            }

            _preDrawRegistered = false;
        }

        private void CancelRetries()
        {
            foreach (var r in _retryRunnables)
                _native.RemoveCallbacks(r);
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
            => ApplyNative(Button, _native);
    }

    private sealed class PreDrawListener : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
    {
        private readonly Func<bool> _onPreDraw;

        public PreDrawListener(Func<bool> onPreDraw) => _onPreDraw = onPreDraw;

        public bool OnPreDraw() => _onPreDraw();
    }
}
#endif
