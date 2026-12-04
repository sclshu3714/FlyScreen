#if WINDOWS
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using FlyScreen.Ui.Theme.Icons;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>GDI+ 绘制 Theme SVG Path（托盘等无 MAUI 控件场景）。</summary>
internal static class GdiThemeIcon
{
    /// <summary>
    /// 按路径真实包围盒 Stretch.Uniform 铺满 <paramref name="dest"/>（对齐 WPF Path），
    /// 避免按固定 24 视口缩放导致图标大小不一。
    /// </summary>
    public static void DrawFill(Graphics g, string? iconCode, RectangleF dest, System.Drawing.Brush brush)
    {
        if (string.IsNullOrEmpty(iconCode)) return;
        var data = IconCatalog.GetPath(iconCode);
        if (string.IsNullOrWhiteSpace(data)) return;
        using var path = BuildPath(data);
        if (path.PointCount == 0) return;

        var bounds = path.GetBounds();
        if (bounds.Width < 0.01f || bounds.Height < 0.01f) return;

        // 轻微内边距，避免贴边抗锯齿发糊
        const float pad = 0.06f;
        var inner = new RectangleF(
            dest.X + dest.Width * pad,
            dest.Y + dest.Height * pad,
            dest.Width * (1f - pad * 2f),
            dest.Height * (1f - pad * 2f));
        if (inner.Width < 1f || inner.Height < 1f) return;

        var scale = Math.Min(inner.Width / bounds.Width, inner.Height / bounds.Height);
        var ox = inner.X + (inner.Width - bounds.Width * scale) / 2f - bounds.X * scale;
        var oy = inner.Y + (inner.Height - bounds.Height * scale) / 2f - bounds.Y * scale;
        using var matrix = new Matrix();
        matrix.Translate(ox, oy);
        matrix.Scale(scale, scale);
        path.Transform(matrix);

        var oldSmooth = g.SmoothingMode;
        var oldPixel = g.PixelOffsetMode;
        var oldComp = g.CompositingQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.FillPath(brush, path);
        g.SmoothingMode = oldSmooth;
        g.PixelOffsetMode = oldPixel;
        g.CompositingQuality = oldComp;
    }

    private static GraphicsPath BuildPath(string data)
    {
        var path = new GraphicsPath();
        var tokens = Tokenize(data);
        var i = 0;
        char cmd = 'M';
        System.Drawing.PointF cur = default, subStart = default;

        float NextF()
        {
            if (i >= tokens.Count) return 0;
            return float.Parse(tokens[i++], CultureInfo.InvariantCulture);
        }

        while (i < tokens.Count)
        {
            if (tokens[i].Length == 1 && char.IsLetter(tokens[i][0]))
            {
                cmd = tokens[i][0];
                i++;
            }

            switch (cmd)
            {
                case 'M':
                {
                    var x = NextF();
                    var y = NextF();
                    subStart = cur = new System.Drawing.PointF(x, y);
                    path.StartFigure();
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                    {
                        x = NextF();
                        y = NextF();
                        path.AddLine(cur, new System.Drawing.PointF(x, y));
                        cur = new System.Drawing.PointF(x, y);
                        cmd = 'L';
                    }
                    break;
                }
                case 'L':
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                    {
                        var x = NextF();
                        var y = NextF();
                        path.AddLine(cur, new System.Drawing.PointF(x, y));
                        cur = new System.Drawing.PointF(x, y);
                    }
                    break;
                case 'H':
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                    {
                        var x = NextF();
                        path.AddLine(cur, new System.Drawing.PointF(x, cur.Y));
                        cur = new System.Drawing.PointF(x, cur.Y);
                    }
                    break;
                case 'V':
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                    {
                        var y = NextF();
                        path.AddLine(cur, new System.Drawing.PointF(cur.X, y));
                        cur = new System.Drawing.PointF(cur.X, y);
                    }
                    break;
                case 'C':
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                    {
                        var x1 = NextF(); var y1 = NextF();
                        var x2 = NextF(); var y2 = NextF();
                        var x = NextF(); var y = NextF();
                        path.AddBezier(cur, new System.Drawing.PointF(x1, y1), new System.Drawing.PointF(x2, y2), new System.Drawing.PointF(x, y));
                        cur = new System.Drawing.PointF(x, y);
                    }
                    break;
                case 'A':
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                    {
                        var rx = NextF();
                        var ry = NextF();
                        var xAxisRot = NextF();
                        var largeArc = NextF();
                        var sweep = NextF();
                        var x = NextF();
                        var y = NextF();
                        AddSvgArc(path, cur, rx, ry, xAxisRot, largeArc != 0, sweep != 0, new System.Drawing.PointF(x, y));
                        cur = new System.Drawing.PointF(x, y);
                    }
                    break;
                case 'Z':
                case 'z':
                    path.CloseFigure();
                    cur = subStart;
                    break;
                default:
                    // 未实现的相对命令等：跳过数字直到下一命令
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                        i++;
                    break;
            }
        }

        return path;
    }

    /// <summary>SVG 椭圆弧 → 若干三次贝塞尔（W3C 端点参数化）。</summary>
    private static void AddSvgArc(
        GraphicsPath path,
        System.Drawing.PointF start,
        float rx,
        float ry,
        float xAxisRotationDeg,
        bool largeArc,
        bool sweep,
        System.Drawing.PointF end)
    {
        if (Math.Abs(start.X - end.X) < 0.001f && Math.Abs(start.Y - end.Y) < 0.001f)
            return;

        rx = Math.Abs(rx);
        ry = Math.Abs(ry);
        if (rx < 0.001f || ry < 0.001f)
        {
            path.AddLine(start, end);
            return;
        }

        var phi = xAxisRotationDeg * MathF.PI / 180f;
        var cosPhi = MathF.Cos(phi);
        var sinPhi = MathF.Sin(phi);

        var dx = (start.X - end.X) / 2f;
        var dy = (start.Y - end.Y) / 2f;
        var x1p = cosPhi * dx + sinPhi * dy;
        var y1p = -sinPhi * dx + cosPhi * dy;

        var rxSq = rx * rx;
        var rySq = ry * ry;
        var x1pSq = x1p * x1p;
        var y1pSq = y1p * y1p;
        var lambda = x1pSq / rxSq + y1pSq / rySq;
        if (lambda > 1f)
        {
            var s = MathF.Sqrt(lambda);
            rx *= s;
            ry *= s;
            rxSq = rx * rx;
            rySq = ry * ry;
        }

        var num = rxSq * rySq - rxSq * y1pSq - rySq * x1pSq;
        var den = rxSq * y1pSq + rySq * x1pSq;
        var cFactor = den <= 0 ? 0 : MathF.Sqrt(Math.Max(0, num / den));
        if (largeArc == sweep)
            cFactor = -cFactor;

        var cxp = cFactor * (rx * y1p / ry);
        var cyp = cFactor * (-ry * x1p / rx);
        var cx = cosPhi * cxp - sinPhi * cyp + (start.X + end.X) / 2f;
        var cy = sinPhi * cxp + cosPhi * cyp + (start.Y + end.Y) / 2f;

        float Angle(float ux, float uy, float vx, float vy)
        {
            var n = MathF.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
            if (n < 1e-6f) return 0;
            var a = MathF.Acos(Math.Clamp((ux * vx + uy * vy) / n, -1f, 1f));
            return ux * vy - uy * vx < 0 ? -a : a;
        }

        var theta1 = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
        var dTheta = Angle(
            (x1p - cxp) / rx, (y1p - cyp) / ry,
            (-x1p - cxp) / rx, (-y1p - cyp) / ry);
        if (!sweep && dTheta > 0) dTheta -= 2 * MathF.PI;
        else if (sweep && dTheta < 0) dTheta += 2 * MathF.PI;

        var segments = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(dTheta) / (MathF.PI / 2f)));
        var delta = dTheta / segments;
        var t = 4f / 3f * MathF.Tan(delta / 4f);
        var angle = theta1;
        var cur = start;
        for (var s = 0; s < segments; s++)
        {
            var next = angle + delta;
            var cos1 = MathF.Cos(angle);
            var sin1 = MathF.Sin(angle);
            var cos2 = MathF.Cos(next);
            var sin2 = MathF.Sin(next);

            System.Drawing.PointF PointAt(float c, float sn) => new(
                cx + rx * cosPhi * c - ry * sinPhi * sn,
                cy + rx * sinPhi * c + ry * cosPhi * sn);

            var e2 = PointAt(cos2, sin2);
            var cp1 = new System.Drawing.PointF(
                cur.X + t * (-rx * cosPhi * sin1 - ry * sinPhi * cos1),
                cur.Y + t * (-rx * sinPhi * sin1 + ry * cosPhi * cos1));
            var cp2 = new System.Drawing.PointF(
                e2.X - t * (-rx * cosPhi * sin2 - ry * sinPhi * cos2),
                e2.Y - t * (-rx * sinPhi * sin2 + ry * cosPhi * cos2));
            path.AddBezier(cur, cp1, cp2, e2);
            cur = e2;
            angle = next;
        }
    }

    private static bool IsCommand(string tok)
        => tok.Length == 1 && char.IsLetter(tok[0]);

    private static List<string> Tokenize(string data)
    {
        var list = new List<string>();
        var num = new StringBuilder();
        void Flush()
        {
            if (num.Length > 0)
            {
                list.Add(num.ToString());
                num.Clear();
            }
        }

        foreach (var ch in data)
        {
            if (char.IsLetter(ch))
            {
                Flush();
                list.Add(ch.ToString());
            }
            else if (ch is ',' or ' ' or '\t' or '\r' or '\n')
                Flush();
            else if (ch == '-' && num.Length > 0 && num[^1] is not 'e' and not 'E')
            {
                // 12-3 → 12, -3
                Flush();
                num.Append(ch);
            }
            else
                num.Append(ch);
        }

        Flush();
        return list;
    }
}
#endif
