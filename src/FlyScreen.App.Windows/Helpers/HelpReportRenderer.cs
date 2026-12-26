using System.Windows;
using System.Windows.Documents;
using FlyScreen.Services.Report;
using Media = System.Windows.Media;

namespace FlyScreen.Helpers;

/// <summary>把通用报告模板渲染成带颜色的 WPF 富文本。</summary>
internal static class HelpReportRenderer
{
    public static FlowDocument Render(ReportDocument report, Func<string, object?> findResource)
    {
        var text = findResource("Text") as Media.Brush ?? Media.Brushes.Black;
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new Media.FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 13,
            LineHeight = 22,
            Foreground = text
        };

        foreach (var line in report.Lines)
        {
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
            if (line.Spans.Count == 0)
            {
                p.Inlines.Add(new Run(" "));
                doc.Blocks.Add(p);
                continue;
            }

            foreach (var span in line.Spans)
            {
                var run = new Run(span.Text)
                {
                    Foreground = BrushFor(span.Tone, findResource, text),
                    FontWeight = span.Bold || span.Tone is ReportTone.Title or ReportTone.Heading
                        ? FontWeights.SemiBold
                        : FontWeights.Normal,
                    FontSize = span.Tone == ReportTone.Title ? 16 : span.Tone == ReportTone.Heading ? 14 : 13
                };
                p.Inlines.Add(run);
            }

            if (line.Spans.Any(s => s.Tone == ReportTone.Title))
                p.Margin = new Thickness(0, 0, 0, 8);
            doc.Blocks.Add(p);
        }

        return doc;
    }

    private static Media.Brush BrushFor(ReportTone tone, Func<string, object?> findResource, Media.Brush text)
        => tone switch
        {
            ReportTone.Ok => findResource("Success") as Media.Brush
                             ?? new Media.SolidColorBrush(Media.Color.FromRgb(0x05, 0x96, 0x69)),
            ReportTone.Fail => new Media.SolidColorBrush(Media.Color.FromRgb(0xDC, 0x26, 0x26)),
            ReportTone.Warn => findResource("Warn") as Media.Brush
                               ?? new Media.SolidColorBrush(Media.Color.FromRgb(0xD9, 0x77, 0x06)),
            ReportTone.Note => findResource("Blue") as Media.Brush ?? Media.Brushes.DodgerBlue,
            ReportTone.Muted or ReportTone.Guide => findResource("Muted") as Media.Brush ?? Media.Brushes.Gray,
            _ => text
        };
}
