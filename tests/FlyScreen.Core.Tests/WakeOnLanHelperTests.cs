using FlyScreen.Services.Network.Wol;
using Xunit;

namespace FlyScreen.Core.Tests;

public class WakeOnLanHelperTests
{
    [Fact]
    public void ParseEthtool_ReadsSupportsAndCurrentWakeOn()
    {
        const string output = """
            Settings for eth0:
            	Supports Wake-on: pumbg
            	Wake-on: g
            	Link detected: yes
            """;

        var parsed = WakeOnLanHelper.ParseEthtool(output);
        Assert.True(parsed.SupportsMagic);
        Assert.True(parsed.Enabled);
        Assert.Equal("g", parsed.Raw);
    }

    [Fact]
    public void ParseEthtool_DisabledWhenWakeOnIsD()
    {
        var parsed = WakeOnLanHelper.ParseEthtool("Supports Wake-on: g\nWake-on: d\n");
        Assert.True(parsed.SupportsMagic);
        Assert.False(parsed.Enabled);
    }

    [Fact]
    public void ParseMacWomp_ReadsOnOff()
    {
        Assert.True(WakeOnLanHelper.ParseMacWomp(" sleep 10\n womp 1\n"));
        Assert.False(WakeOnLanHelper.ParseMacWomp(" womp                 0\n"));
        Assert.Null(WakeOnLanHelper.ParseMacWomp(" sleep 10\n"));
    }

    [Fact]
    public void ParseMacHardwarePorts_MarksWifiAndEthernet()
    {
        const string text = """
            Hardware Port: Ethernet
            Device: en0
            Ethernet Address: aa:bb:cc:dd:ee:ff

            Hardware Port: Wi-Fi
            Device: en1
            Ethernet Address: 11:22:33:44:55:66
            """;

        var nics = WakeOnLanHelper.ParseMacHardwarePorts(text);
        Assert.Equal(2, nics.Count);
        Assert.True(nics[0].IsWired);
        Assert.Equal("en0", nics[0].Name);
        Assert.Equal("AA-BB-CC-DD-EE-FF", nics[0].MacAddress);
        Assert.True(nics[1].IsWireless);
        Assert.False(nics[1].IsWired);
    }

    [Theory]
    [InlineData("LENOVO", "F1 或 F2")]
    [InlineData("Dell Inc.", "F2")]
    [InlineData("HP", "F10，或先按 Esc 再按 F10")]
    [InlineData("ASUSTeK", "Del 或 F2")]
    public void GuessBiosSetupKey_UsesVendor(string vendor, string expected)
    {
        var key = WakeOnLanHelper.GuessBiosSetupKey(new MotherboardInfo { SystemManufacturer = vendor });
        Assert.Equal(expected, key);
    }
}
