using FlyScreen.Services.Report;

namespace FlyScreen.AppMaui.Helpers;

/// <summary>把通用报告模板渲染成带颜色的 Label 富文本。</summary>
internal static class HelpReportRenderer
{
    public static IEnumerable<View> Render(ReportDocument report)
    {
        foreach (var line in report.Lines)
        {
            if (line.Spans.Count == 0)
            {
                yield return new Label { Text = " ", FontSize = 8, HeightRequest = 8 };
                continue;
            }

            var formatted = new FormattedString();
            var title = line.Spans.Any(s => s.Tone == ReportTone.Title);
            foreach (var span in line.Spans)
            {
                formatted.Spans.Add(new Span
                {
                    Text = span.Text,
                    TextColor = ColorFor(span.Tone),
                    FontAttributes = span.Bold || span.Tone is ReportTone.Title or ReportTone.Heading
                        ? FontAttributes.Bold
                        : FontAttributes.None,
                    FontSize = title ? 18 : span.Tone == ReportTone.Heading ? 15 : 13
                });
            }

            yield return new Label
            {
                FormattedText = formatted,
                LineBreakMode = LineBreakMode.WordWrap,
                Margin = title ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 0, 2)
            };
        }
    }

    private static Color ColorFor(ReportTone tone)
    {
        var res = Application.Current?.Resources;
        return tone switch
        {
            ReportTone.Ok => TryColor(res, "Success", "#059669"),
            ReportTone.Fail => Color.FromArgb("#DC2626"),
            ReportTone.Warn => TryColor(res, "Warn", "#D97706"),
            ReportTone.Note => TryColor(res, "Blue", "#2563EB"),
            ReportTone.Muted or ReportTone.Guide => TryColor(res, "Muted", "#6B7280"),
            _ => TryColor(res, "Text", "#111827")
        };
    }

    private static Color TryColor(ResourceDictionary? res, string key, string fallback)
    {
        if (res != null && res.TryGetValue(key, out var value) && value is Color color)
            return color;
        return Color.FromArgb(fallback);
    }
}
