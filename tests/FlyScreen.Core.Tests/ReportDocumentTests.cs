using FlyScreen.Helpers.Localization;
using FlyScreen.Services.Network.Wol;
using FlyScreen.Services.Report;
using Xunit;

namespace FlyScreen.Core.Tests;

public class ReportDocumentTests
{
    public ReportDocumentTests()
    {
        Loc.SetCulture("zh-CN");
    }

    [Fact]
    public void WolReport_HasTitleStatusAndColoredItems()
    {
        var report = new WolCheckReport();
        report.Items.Add(new WolCheckItem("有线网卡", false, "网线没插上", false, "1. 插网线。"));

        var doc = report.ToReport();

        Assert.Equal("唤醒检查报告", doc.Lines[0].PlainText);
        Assert.Equal(ReportTone.Title, doc.Lines[0].Spans[0].Tone);
        Assert.Contains(doc.Lines, l => l.Spans.Any(s => s.Tone == ReportTone.Fail && s.Text.Contains("检查结果")));
        Assert.Contains(doc.Lines, l => l.Spans.Any(s => s.Text.Contains("✘") && s.Tone == ReportTone.Fail));
        Assert.Contains("网线没插上", doc.ToPlainText());
    }

    [Fact]
    public void FromPlain_ColorsOkAndFailLines()
    {
        var doc = ReportDocument.FromPlain("OK 已改网卡\nFAIL 权限不足\n普通说明");
        Assert.Equal(ReportTone.Ok, doc.Lines[0].Spans[0].Tone);
        Assert.Equal(ReportTone.Fail, doc.Lines[1].Spans[0].Tone);
        Assert.Equal(ReportTone.Body, doc.Lines[2].Spans[0].Tone);
    }

    [Fact]
    public void DiagnosticsTemplate_ShowsPassStatusWhenNoProblems()
    {
        var doc = ReportTemplates.Diagnostics(
            "问题检查报告",
            "本机连接正常",
            [new ReportCheckItem("✓", "发现", "已启动", ReportTone.Ok)]);

        var text = doc.ToPlainText();
        Assert.Contains("问题检查报告", text);
        Assert.Contains("检查结果：通过", text);
        Assert.Contains("状态：未发现问题", text);
        Assert.Contains("✓ 发现：已启动", text);
    }
}
