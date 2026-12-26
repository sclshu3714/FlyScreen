using FlyScreen.Helpers.Localization;

namespace FlyScreen.Services.Report;

/// <summary>检查项：标记、标题、说明、着色。</summary>
public readonly record struct ReportCheckItem(
    string Mark,
    string Title,
    string Detail,
    ReportTone Tone);

/// <summary>问题检查等报告共用的标题/状态/计数骨架。</summary>
public static class ReportTemplates
{
    public static ReportDocument Diagnostics(
        string title,
        string summary,
        IEnumerable<ReportCheckItem> items,
        string? extraFooter = null)
    {
        var list = items.ToList();
        var failed = list.Count(i => i.Tone is ReportTone.Fail or ReportTone.Warn);
        var passed = list.Count - failed;
        var doc = new ReportDocument();
        doc.AddTitle(title);
        if (failed == 0)
        {
            doc.AddStatus(Loc.T("Help.Wol.ResultPass"), ReportTone.Ok);
            doc.AddStatus(Loc.T("Help.Diag.StatusReady"), ReportTone.Ok);
        }
        else
        {
            doc.AddStatus(Loc.T("Help.Wol.ResultFail"), ReportTone.Fail);
            doc.AddStatus(Loc.T("Help.Diag.StatusNeedFix"), ReportTone.Warn);
        }

        doc.AddMeta(Loc.T("Help.Wol.CountLine", passed, failed));
        if (!string.IsNullOrWhiteSpace(summary))
        {
            doc.AddBlank();
            doc.AddParagraph(summary, ReportTone.Muted);
        }

        doc.AddBlank();
        foreach (var item in list)
            doc.AddItem(item.Mark, item.Title, item.Detail, item.Tone);

        if (!string.IsNullOrWhiteSpace(extraFooter))
        {
            doc.AddBlank();
            doc.AddParagraph(extraFooter, ReportTone.Ok);
        }

        return doc;
    }
}
