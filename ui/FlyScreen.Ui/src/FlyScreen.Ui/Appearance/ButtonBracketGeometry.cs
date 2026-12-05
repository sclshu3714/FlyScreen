using System.Globalization;
using System.Text;

namespace FlyScreen.Ui.Appearance;

/// <summary>
/// 附图 8 种括号外形 Path 迷你语言。
/// 规则：缺一边、另三边有线；*Flared 在开口边两端外撇。
/// <see cref="Build"/> 为描边开放路径；<see cref="BuildFill"/> 闭合后供填充/命中/裁剪。
/// </summary>
public static class ButtonBracketGeometry
{
    /// <summary>κ ≈ 0.5522847498，四分之一圆贝塞尔近似。</summary>
    private const double K = 0.5522847498;

    public static string Build(
        ButtonBracketKind kind,
        double width,
        double height,
        double radius = 8,
        double flare = 12,
        double inset = 1.5)
    {
        if (kind is ButtonBracketKind.None || width < 8 || height < 8)
            return string.Empty;

        var i = Math.Max(1, inset);
        var r = Math.Clamp(radius, 3, Math.Min(width, height) / 3);
        var f = ClampFlare(kind, width, height, r, flare, i);
        var sb = new StringBuilder(256);

        switch (kind)
        {
            // Top*：顶边闭合，开口在下
            case ButtonBracketKind.Top:
                OpenBottom(sb, width, height, r, flare: 0, i);
                break;
            case ButtonBracketKind.TopFlared:
                OpenBottom(sb, width, height, r, f, i);
                break;
            // Bottom*：底边闭合，开口在上（标题栏贴顶）
            case ButtonBracketKind.Bottom:
                OpenTop(sb, width, height, r, flare: 0, i);
                break;
            case ButtonBracketKind.BottomFlared:
                OpenTop(sb, width, height, r, f, i);
                break;
            // Left*：左边闭合，开口在右
            case ButtonBracketKind.Left:
                OpenRight(sb, width, height, r, flare: 0, i);
                break;
            case ButtonBracketKind.LeftFlared:
                OpenRight(sb, width, height, r, f, i);
                break;
            // Right*：右边闭合，开口在左
            case ButtonBracketKind.Right:
                OpenLeft(sb, width, height, r, flare: 0, i);
                break;
            case ButtonBracketKind.RightFlared:
                OpenLeft(sb, width, height, r, f, i);
                break;
        }

        return sb.ToString().Trim();
    }

    /// <summary>闭合填充路径（开口边直线封口），用于命中测试与裁剪。</summary>
    public static string BuildFill(
        ButtonBracketKind kind,
        double width,
        double height,
        double radius = 8,
        double flare = 12,
        double inset = 1.5)
    {
        var open = Build(kind, width, height, radius, flare, inset);
        return string.IsNullOrEmpty(open) ? string.Empty : open + " Z";
    }

    private static double ClampFlare(
        ButtonBracketKind kind, double w, double h, double r, double flare, double i)
    {
        if (flare <= 0)
            return 0;

        // 侧向开口时外撇吃的是高度，必须给闭合端圆角留足空间，避免 Left*/Right* 被挤扁
        var side = kind is ButtonBracketKind.Left or ButtonBracketKind.LeftFlared
            or ButtonBracketKind.Right or ButtonBracketKind.RightFlared;
        var span = side ? h : w;
        var maxF = Math.Max(4, (span - 2 * i - 2 * r - 8) / 2);
        return Math.Clamp(flare, 4, Math.Min(maxF, span / 3));
    }

    /// <summary>开口在上：左 + 底 + 右；外撇在顶边两端。</summary>
    private static void OpenTop(StringBuilder sb, double w, double h, double r, double flare, double i)
    {
        var top = i;
        var bot = h - i;
        var xL = i + flare;
        var xR = w - i - flare;

        if (flare > 0)
        {
            M(sb, i, top);
            C(sb, i + flare * (1 - K), top, xL, top + flare * (1 - K), xL, top + flare);
        }
        else
        {
            M(sb, xL, top);
        }

        L(sb, xL, bot - r);
        C(sb, xL, bot - r * (1 - K), xL + r * (1 - K), bot, xL + r, bot);
        L(sb, xR - r, bot);
        C(sb, xR - r * (1 - K), bot, xR, bot - r * (1 - K), xR, bot - r);
        L(sb, xR, flare > 0 ? top + flare : top);

        if (flare > 0)
            C(sb, xR, top + flare * (1 - K), w - i - flare * (1 - K), top, w - i, top);
    }

    /// <summary>开口在下：左 + 顶 + 右；外撇在底边两端。</summary>
    private static void OpenBottom(StringBuilder sb, double w, double h, double r, double flare, double i)
    {
        var top = i;
        var bot = h - i;
        var xL = i + flare;
        var xR = w - i - flare;

        if (flare > 0)
        {
            M(sb, i, bot);
            C(sb, i + flare * (1 - K), bot, xL, bot - flare * (1 - K), xL, bot - flare);
        }
        else
        {
            M(sb, xL, bot);
        }

        L(sb, xL, top + r);
        C(sb, xL, top + r * (1 - K), xL + r * (1 - K), top, xL + r, top);
        L(sb, xR - r, top);
        C(sb, xR - r * (1 - K), top, xR, top + r * (1 - K), xR, top + r);
        L(sb, xR, flare > 0 ? bot - flare : bot);

        if (flare > 0)
            C(sb, xR, bot - flare * (1 - K), w - i - flare * (1 - K), bot, w - i, bot);
    }

    /// <summary>开口在左：上 + 右 + 下；外撇在左边两端。</summary>
    private static void OpenLeft(StringBuilder sb, double w, double h, double r, double flare, double i)
    {
        var left = i;
        var right = w - i;
        var yT = i + flare;
        var yB = h - i - flare;

        if (flare > 0)
        {
            M(sb, left, i);
            C(sb, left, i + flare * (1 - K), left + flare * (1 - K), yT, left + flare, yT);
        }
        else
        {
            M(sb, left, yT);
        }

        L(sb, right - r, yT);
        C(sb, right - r * (1 - K), yT, right, yT + r * (1 - K), right, yT + r);
        L(sb, right, yB - r);
        C(sb, right, yB - r * (1 - K), right - r * (1 - K), yB, right - r, yB);
        L(sb, flare > 0 ? left + flare : left, yB);

        if (flare > 0)
            C(sb, left + flare * (1 - K), yB, left, h - i - flare * (1 - K), left, h - i);
    }

    /// <summary>开口在右：上 + 左 + 下；外撇在右边两端。</summary>
    private static void OpenRight(StringBuilder sb, double w, double h, double r, double flare, double i)
    {
        var left = i;
        var right = w - i;
        var yT = i + flare;
        var yB = h - i - flare;

        if (flare > 0)
        {
            M(sb, right, i);
            C(sb, right, i + flare * (1 - K), right - flare * (1 - K), yT, right - flare, yT);
        }
        else
        {
            M(sb, right, yT);
        }

        L(sb, left + r, yT);
        C(sb, left + r * (1 - K), yT, left, yT + r * (1 - K), left, yT + r);
        L(sb, left, yB - r);
        C(sb, left, yB - r * (1 - K), left + r * (1 - K), yB, left + r, yB);
        L(sb, flare > 0 ? right - flare : right, yB);

        if (flare > 0)
            C(sb, right - flare * (1 - K), yB, right, h - i - flare * (1 - K), right, h - i);
    }

    private static void M(StringBuilder sb, double x, double y) =>
        sb.Append(CultureInfo.InvariantCulture, $"M{F(x)},{F(y)} ");

    private static void L(StringBuilder sb, double x, double y) =>
        sb.Append(CultureInfo.InvariantCulture, $"L{F(x)},{F(y)} ");

    private static void C(StringBuilder sb, double x1, double y1, double x2, double y2, double x, double y) =>
        sb.Append(CultureInfo.InvariantCulture, $"C{F(x1)},{F(y1)} {F(x2)},{F(y2)} {F(x)},{F(y)} ");

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
