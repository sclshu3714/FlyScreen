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
    private const float ViewBox = 24f;

    public static void DrawFill(Graphics g, string? iconCode, RectangleF dest, System.Drawing.Brush brush)
    {
        if (string.IsNullOrEmpty(iconCode)) return;
        var data = IconCatalog.GetPath(iconCode);
        if (string.IsNullOrWhiteSpace(data)) return;
        using var path = BuildPath(data);
        if (path.PointCount == 0) return;

        var scale = Math.Min(dest.Width, dest.Height) / ViewBox;
        var ox = dest.X + (dest.Width - ViewBox * scale) / 2f;
        var oy = dest.Y + (dest.Height - ViewBox * scale) / 2f;
        using var matrix = new Matrix();
        matrix.Translate(ox, oy);
        matrix.Scale(scale, scale);
        path.Transform(matrix);

        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillPath(brush, path);
        g.SmoothingMode = old;
    }

    private static GraphicsPath BuildPath(string data)
    {
        var path = new GraphicsPath();
        var tokens = Tokenize(data);
        var i = 0;
        char cmd = 'M';
        System.Drawing.PointF cur = default, subStart = default;
        System.Drawing.PointF lastCubic = default;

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
                        lastCubic = new System.Drawing.PointF(x2, y2);
                        cur = new System.Drawing.PointF(x, y);
                    }
                    break;
                case 'Z':
                case 'z':
                    path.CloseFigure();
                    cur = subStart;
                    break;
                default:
                    // 未实现的相对/弧命令：跳过本组数字直到下一命令
                    while (i < tokens.Count && !IsCommand(tokens[i]))
                        i++;
                    break;
            }
        }

        return path;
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
            else if (ch is ',' or ' ')
                Flush();
            else
                num.Append(ch);
        }

        Flush();
        return list;
    }
}
#endif