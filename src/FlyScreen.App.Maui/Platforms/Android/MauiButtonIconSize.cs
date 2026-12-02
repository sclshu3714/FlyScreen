#if ANDROID
using FlyScreen.Ui.Theme.Maui.Icons;
using Android.Widget;
using Google.Android.Material.Button;
using Microsoft.Maui.Platform;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>MaterialButton 图标默认偏大；按 Theme 逻辑边长设置 IconSize。</summary>
internal static class MauiButtonIconSize
{
    public static void Apply(Microsoft.Maui.Controls.Button button, global::Android.Views.View native)
    {
        var size = MauiIconImage.GetIconDisplaySize(button);
        if (size <= 0) return;

        try
        {
            var px = (int)Math.Ceiling(
                button.Handler?.MauiContext?.Context?.ToPixels(size)
                ?? size * (native.Resources?.DisplayMetrics?.Density ?? 1f));
            if (native is MaterialButton material)
            {
                material.IconSize = px;
                material.IconGravity = MaterialButton.IconGravityTextStart;
            }
            else if (native is TextView tv)
            {
                var pad = Math.Max(0, px / 8);
                tv.CompoundDrawablePadding = pad;
                // compound drawable bounds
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
}
#endif
