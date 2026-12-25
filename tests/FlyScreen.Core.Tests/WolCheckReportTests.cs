using FlyScreen.Helpers.Localization;
using FlyScreen.Services.Network.Wol;
using Xunit;

namespace FlyScreen.Core.Tests;

public class WolCheckReportTests
{
    public WolCheckReportTests()
    {
        Loc.SetCulture("zh-CN");
    }

    [Fact]
    public void NonFixableFailure_ShowsStepByStepGuide()
    {
        var report = new WolCheckReport();
        report.Items.Add(new WolCheckItem(
            "有线网卡", false, "网线没插上", false,
            "1. 把网线插紧。\n2. 再点唤醒检查。"));

        var text = report.FormatText();

        Assert.Contains("远程唤醒要同时满足三层", text);
        Assert.Contains("✘ 有线网卡：网线没插上", text);
        Assert.Contains("请按下面步骤设置：", text);
        Assert.Contains("1. 把网线插紧。", text);
        Assert.Contains("还有项目需要你手动处理", text);
    }

    [Fact]
    public void FixableFailure_HidesManualGuideUntilAfterRepair()
    {
        var report = new WolCheckReport();
        report.Items.Add(new WolCheckItem(
            "快速启动", false, "已开启", true,
            "1. 打开电源选项。\n2. 关闭快速启动。"));

        var before = report.FormatText();
        Assert.DoesNotContain("请按下面步骤设置：", before);
        Assert.Contains("能自动改的", before);

        var after = report.FormatText(afterRepair: true);
        Assert.Contains("请按下面步骤设置：", after);
        Assert.Contains("关闭快速启动。", after);
        Assert.Contains("还有项目需要你手动处理", after);
    }

    [Fact]
    public void BiosGuide_AlwaysShown()
    {
        var report = new WolCheckReport();
        report.Items.Add(new WolCheckItem(
            "BIOS / UEFI", true, "程序改不了", false,
            "1. 重启电脑。\n2. 打开 Wake on LAN。",
            AlwaysShowGuide: true));

        var text = report.FormatText();
        Assert.Contains("● BIOS / UEFI：程序改不了", text);
        Assert.Contains("打开 Wake on LAN。", text);
        Assert.True(report.AllOk);
    }
}
