#if WINDOWS
using System.Globalization;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace FlyScreen.AppMaui.Platforms.Windows;

/// <summary>
/// WinUI Path Data → <see cref="Geometry"/>。控件库包内未导出该类型（库侧以 WINDOWS 常量编译），
/// 应用侧保留等价实现。每次返回新实例：WinUI Geometry 单父节点，缓存复用会在 Path.Data 抛
/// “Value does not fall within the expected range.”。优先官方字符串转换，失败再走自研解析。
/// </summary>
internal static class WinUiPathGeometry
{
    public static Geometry? Parse(string? pathData)
    {
        if (string.IsNullOrWhiteSpace(pathData)) return null;

        try
        {
            if (XamlBindingHelper.ConvertValue(typeof(Geometry), pathData) is Geometry converted)
                return converted;
        }
        catch
        {
            /* fall through */
        }

        try
        {
            return Build(pathData);
        }
        catch
        {
            return null;
        }
    }

    private static Geometry? Build(string data)
    {
        var tokens = Tokenize(data);
        if (tokens.Count == 0) return null;

        var geo = new PathGeometry();
        PathFigure? figure = null;
        var i = 0;
        var cmd = 'M';
        var curX = 0f;
        var curY = 0f;
        var startX = 0f;
        var startY = 0f;

        float Next()
        {
            if (i >= tokens.Count) return 0;
            return float.Parse(tokens[i++], CultureInfo.InvariantCulture);
        }

        bool HasNumber()
            => i < tokens.Count && !(tokens[i].Length == 1 && char.IsLetter(tokens[i][0]));

        void EnsureFigure(bool startNew)
        {
            if (figure != null && !startNew) return;
            figure = new PathFigure
            {
                StartPoint = new global::Windows.Foundation.Point(curX, curY),
                IsClosed = false,
                IsFilled = true
            };
            geo.Figures.Add(figure);
            startX = curX;
            startY = curY;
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
                case 'm':
                {
                    var rel = cmd == 'm';
                    var x = Next();
                    var y = Next();
                    if (rel) { x += curX; y += curY; }
                    curX = x; curY = y;
                    figure = new PathFigure
                    {
                        StartPoint = new global::Windows.Foundation.Point(curX, curY),
                        IsClosed = false,
                        IsFilled = true
                    };
                    geo.Figures.Add(figure);
                    startX = curX; startY = curY;
                    cmd = rel ? 'l' : 'L';
                    while (HasNumber())
                    {
                        x = Next(); y = Next();
                        if (rel) { x += curX; y += curY; }
                        figure.Segments.Add(new LineSegment { Point = new global::Windows.Foundation.Point(x, y) });
                        curX = x; curY = y;
                    }
                    break;
                }
                case 'L':
                case 'l':
                {
                    var rel = cmd == 'l';
                    EnsureFigure(false);
                    while (HasNumber())
                    {
                        var x = Next(); var y = Next();
                        if (rel) { x += curX; y += curY; }
                        figure!.Segments.Add(new LineSegment { Point = new global::Windows.Foundation.Point(x, y) });
                        curX = x; curY = y;
                    }
                    break;
                }
                case 'H':
                case 'h':
                {
                    var rel = cmd == 'h';
                    EnsureFigure(false);
                    while (HasNumber())
                    {
                        var x = Next();
                        if (rel) x += curX;
                        figure!.Segments.Add(new LineSegment { Point = new global::Windows.Foundation.Point(x, curY) });
                        curX = x;
                    }
                    break;
                }
                case 'V':
                case 'v':
                {
                    var rel = cmd == 'v';
                    EnsureFigure(false);
                    while (HasNumber())
                    {
                        var y = Next();
                        if (rel) y += curY;
                        figure!.Segments.Add(new LineSegment { Point = new global::Windows.Foundation.Point(curX, y) });
                        curY = y;
                    }
                    break;
                }
                case 'C':
                case 'c':
                {
                    var rel = cmd == 'c';
                    EnsureFigure(false);
                    while (HasNumber())
                    {
                        var x1 = Next(); var y1 = Next();
                        var x2 = Next(); var y2 = Next();
                        var x = Next(); var y = Next();
                        if (rel)
                        {
                            x1 += curX; y1 += curY;
                            x2 += curX; y2 += curY;
                            x += curX; y += curY;
                        }
                        figure!.Segments.Add(new BezierSegment
                        {
                            Point1 = new global::Windows.Foundation.Point(x1, y1),
                            Point2 = new global::Windows.Foundation.Point(x2, y2),
                            Point3 = new global::Windows.Foundation.Point(x, y)
                        });
                        curX = x; curY = y;
                    }
                    break;
                }
                case 'Z':
                case 'z':
                    if (figure != null)
                    {
                        figure.IsClosed = true;
                        curX = startX; curY = startY;
                    }
                    figure = null;
                    break;
                default:
                    // 跳过未实现命令（A/Q/S/T 等）的参数
                    while (HasNumber()) i++;
                    break;
            }
        }

        return geo.Figures.Count == 0 ? null : geo;
    }

    private static List<string> Tokenize(string data)
    {
        var list = new List<string>();
        var num = new System.Text.StringBuilder();
        void Flush()
        {
            if (num.Length == 0) return;
            list.Add(num.ToString());
            num.Clear();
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
            else
                num.Append(ch);
        }

        Flush();
        return list;
    }
}
#endif