using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using FlyScreen.Services.Report;

namespace FlyScreen.DesktopUi.Helpers;

/// <summary>把通用报告模板渲染成带颜色的 Avalonia 富文本。</summary>
internal static class HelpReportRenderer
{
    public static IEnumerable<Control> Render(ReportDocument report, Func<string, IBrush?> findBrush)
    {
        var text = findBrush("Text") ?? Brushes.Black;
        foreach (var line in report.Lines)
        {
            var block = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 3)
            };

            if (line.Spans.Count == 0)
            {
                block.Text = " ";
                block.Height = 8;
                yield return block;
                continue;
            }

            var title = line.Spans.Any(s => s.Tone == ReportTone.Title);
            if (title)
            {
                block.FontSize = 16;
                block.FontWeight = FontWeight.SemiBold;
                block.Margin = new Thickness(0, 0, 0, 8);
            }

            foreach (var span in line.Spans)
            {
                block.Inlines!.Add(new Run(span.Text)
                {
                    Foreground = BrushFor(span.Tone, findBrush, text),
                    FontWeight = span.Bold || span.Tone is ReportTone.Title or ReportTone.Heading
                        ? FontWeight.SemiBold
                        : FontWeight.Normal,
                    FontSize = title ? 16 : span.Tone == ReportTone.Heading ? 14 : 13
                });
            }

            yield return block;
        }
    }

    private static IBrush BrushFor(ReportTone tone, Func<string, IBrush?> findBrush, IBrush text)
        => tone switch
        {
            ReportTone.Ok => findBrush("Success") ?? new SolidColorBrush(Color.Parse("#059669")),
            ReportTone.Fail => new SolidColorBrush(Color.Parse("#DC2626")),
            ReportTone.Warn => findBrush("Warn") ?? new SolidColorBrush(Color.Parse("#D97706")),
            ReportTone.Note => findBrush("Blue") ?? Brushes.DodgerBlue,
            ReportTone.Muted or ReportTone.Guide => findBrush("Muted") ?? Brushes.Gray,
            _ => text
        };
}
