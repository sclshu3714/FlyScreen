using System.Runtime.CompilerServices;
using Android.Views;
using Android.Widget;
using APaint = Android.Graphics.Paint;
using AInputTypes = Android.Text.InputTypes;
using APasswordTransformation = Android.Text.Method.PasswordTransformationMethod;
using ATextAlignment = Android.Views.TextAlignment;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// Android Entry 垂直居中：MIUI/部分 ROM 上 Gravity.CenterVertical 对 Hint/文字不可靠，
/// 在 LayoutChange 后按字体度量写上下 Padding 做光学居中。
/// 禁止 SetSingleLine（会清掉密码掩码）。
/// </summary>
internal static class MauiAndroidEntryChrome
{
    private static readonly ConditionalWeakTable<EditText, object> Hooked = new();

    public static void Apply(EditText edit, Entry? entry = null)
    {
        // 让 Gravity 参与，而不是 ViewStart 盖掉垂直对齐
        edit.TextAlignment = ATextAlignment.Gravity;
        edit.SetIncludeFontPadding(false);

        RestorePasswordIfNeeded(edit, entry);
        Recenter(edit);

        if (Hooked.TryGetValue(edit, out _))
            return;

        Hooked.Add(edit, new object());
        edit.LayoutChange += (_, e) =>
        {
            if (e.Bottom - e.Top <= 0) return;
            Recenter(edit);
            RestorePasswordIfNeeded(edit, entry);
        };
        edit.Post(() =>
        {
            Recenter(edit);
            RestorePasswordIfNeeded(edit, entry);
        });
    }

    private static void Recenter(EditText edit)
    {
        var h = edit.Height;
        if (h <= 0)
            return;

        // Top + 等上下 padding：比单纯 CenterVertical 在 OEM 上更稳
        edit.TextAlignment = ATextAlignment.Gravity;
        edit.Gravity = GravityFlags.Top | GravityFlags.Start;

        var fm = new APaint.FontMetricsInt();
        edit.Paint?.GetFontMetricsInt(fm);
        // Bottom-Top 含额外字体内边距；Ascent/Descent 更贴字形
        var textH = Math.Max(fm.Descent - fm.Ascent, edit.LineHeight);
        if (textH <= 0)
            textH = (int)Math.Ceiling(edit.TextSize);

        var padV = Math.Max(0, (h - textH) / 2);
        var left = edit.PaddingLeft;
        var right = edit.PaddingRight;
        if (edit.PaddingTop != padV || edit.PaddingBottom != padV)
            edit.SetPadding(left, padV, right, padV);
    }

    private static void RestorePasswordIfNeeded(EditText edit, Entry? entry)
    {
        if (entry is null) return;

        if (entry.IsPassword)
        {
            if (edit.TransformationMethod is not APasswordTransformation)
            {
                edit.TransformationMethod = APasswordTransformation.Instance;
                edit.InputType = AInputTypes.ClassText | AInputTypes.TextVariationPassword;
            }
        }
        else if (edit.TransformationMethod is APasswordTransformation)
        {
            edit.TransformationMethod = null;
        }
    }
}
