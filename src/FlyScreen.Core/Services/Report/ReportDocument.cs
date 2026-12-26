using System.Text;

namespace FlyScreen.Services.Report;

/// <summary>报告着色语义。界面按主题把色调映射成实际颜色。</summary>
public enum ReportTone
{
    Body,
    Title,
    Heading,
    Muted,
    Ok,
    Fail,
    Warn,
    Note,
    Guide
}

/// <summary>一行里的一段着色文字。</summary>
public sealed class ReportSpan
{
    public string Text { get; init; } = "";
    public ReportTone Tone { get; init; } = ReportTone.Body;
    public bool Bold { get; init; }
}

/// <summary>报告中的一行，可含多段不同颜色。</summary>
public sealed class ReportLine
{
    public List<ReportSpan> Spans { get; } = [];

    public ReportLine Add(string? text, ReportTone tone = ReportTone.Body, bool bold = false)
    {
        if (!string.IsNullOrEmpty(text))
            Spans.Add(new ReportSpan { Text = text, Tone = tone, Bold = bold });
        return this;
    }

    public string PlainText => string.Concat(Spans.Select(s => s.Text));
}

/// <summary>
/// 通用报告模板：标题、状态、计数、正文、检查项、引导步骤。
/// 唤醒检查、问题检查以及后续报告都走这一份结构，各端只负责按色调渲染。
/// </summary>
public sealed class ReportDocument
{
    public List<ReportLine> Lines { get; } = [];

    public ReportDocument AddTitle(string title)
        => AddLine(title, ReportTone.Title, bold: true);

    public ReportDocument AddStatus(string text, ReportTone tone)
        => AddLine(text, tone, bold: true);

    public ReportDocument AddMeta(string text)
        => AddLine(text, ReportTone.Muted);

    public ReportDocument AddHeading(string text)
        => AddLine(text, ReportTone.Heading, bold: true);

    public ReportDocument AddParagraph(string? text, ReportTone tone = ReportTone.Muted)
    {
        foreach (var line in Split(text))
            AddLine(line, tone);
        return this;
    }

    public ReportDocument AddItem(string mark, string title, string detail, ReportTone tone)
    {
        var line = new ReportLine();
        line.Add(mark + " ", tone, bold: true);
        line.Add(title, ReportTone.Body, bold: true);
        if (!string.IsNullOrWhiteSpace(detail))
            line.Add("：" + detail, ReportTone.Body);
        Lines.Add(line);
        return this;
    }

    public ReportDocument AddGuide(string? text)
    {
        foreach (var line in Split(text))
            AddLine(string.IsNullOrWhiteSpace(line) ? "" : "    " + line, ReportTone.Guide);
        return this;
    }

    public ReportDocument AddBlank()
    {
        Lines.Add(new ReportLine());
        return this;
    }

    public ReportDocument AddLine(string? text, ReportTone tone = ReportTone.Body, bool bold = false)
    {
        var line = new ReportLine();
        line.Add(text ?? "", tone, bold);
        Lines.Add(line);
        return this;
    }

    /// <summary>把普通多行文本收成报告：OK/FAIL 行自动上色，便于修复日志沿用同一模板。</summary>
    public static ReportDocument FromPlain(string? text)
    {
        var doc = new ReportDocument();
        foreach (var raw in Split(text))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("OK", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("✔", StringComparison.Ordinal) ||
                line.StartsWith("✓", StringComparison.Ordinal))
                doc.AddLine(line, ReportTone.Ok);
            else if (line.StartsWith("FAIL", StringComparison.OrdinalIgnoreCase) ||
                     line.StartsWith("✘", StringComparison.Ordinal) ||
                     line.StartsWith("✗", StringComparison.Ordinal))
                doc.AddLine(line, ReportTone.Fail);
            else if (line.StartsWith("提示", StringComparison.Ordinal) ||
                     line.StartsWith("WARN", StringComparison.OrdinalIgnoreCase))
                doc.AddLine(line, ReportTone.Warn);
            else
                doc.AddLine(line, ReportTone.Body);
        }

        return doc;
    }

    public string ToPlainText()
    {
        var sb = new StringBuilder();
        foreach (var line in Lines)
            sb.AppendLine(line.PlainText);
        return sb.ToString();
    }

    private static IEnumerable<string> Split(string? text)
        => (text ?? "").Replace("\r\n", "\n").Split('\n');
}
