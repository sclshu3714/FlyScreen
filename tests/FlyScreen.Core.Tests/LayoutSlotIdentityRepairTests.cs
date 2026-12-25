using FlyScreen.Models;
using FlyScreen.Services.Network;
using Xunit;

namespace FlyScreen.Core.Tests;

/// <summary>
/// 布局显示名只能是机器名。身份键 <c>dev:{id}</c> 一旦写进格子，
/// 手机端会多出一张设备管理里没有的幽灵卡。
/// </summary>
public sealed class LayoutSlotIdentityRepairTests
{
    private const string DeviceId = "7636aaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string DeviceKey = "dev:" + DeviceId;

    [Fact]
    public void Repair_renames_lone_identity_key_slot_to_machine_name()
    {
        var settings = new AppSettings
        {
            MachineSlots = [DeviceKey, "Mi 10", "", ""],
            MachineSlotIds = [DeviceKey, "", "", ""]
        };

        Assert.True(settings.RepairDeviceKeySlotNames(key =>
            string.Equals(key, DeviceKey, StringComparison.OrdinalIgnoreCase) ? "WUXUEZHI" : key));

        Assert.Equal(["WUXUEZHI", "Mi 10", "", ""], settings.MachineSlots);
        Assert.Equal(DeviceKey, settings.MachineSlotIds[0]);
    }

    [Fact]
    public void Repair_drops_duplicate_identity_key_slot_when_machine_already_in_layout()
    {
        var settings = new AppSettings
        {
            MachineSlots = [DeviceKey, "WUXUEZHI", "Mi 10", ""],
            MachineSlotIds = [DeviceKey, "", "", ""]
        };

        Assert.True(settings.RepairDeviceKeySlotNames(key =>
            string.Equals(key, DeviceKey, StringComparison.OrdinalIgnoreCase) ? "WUXUEZHI" : key));

        Assert.Equal(["", "WUXUEZHI", "Mi 10", ""], settings.MachineSlots);
        Assert.Equal("", settings.MachineSlotIds[0]);
        Assert.Equal(DeviceKey, settings.MachineSlotIds[1]);
    }

    [Fact]
    public void Repair_drops_duplicate_by_bound_id_even_without_resolver()
    {
        var settings = new AppSettings
        {
            MachineSlots = [DeviceKey, "WUXUEZHI", "Mi 10", ""],
            MachineSlotIds = [DeviceKey, DeviceKey, "", ""]
        };

        Assert.True(settings.RepairDeviceKeySlotNames());

        Assert.Equal(["", "WUXUEZHI", "Mi 10", ""], settings.MachineSlots);
        Assert.Equal(DeviceKey, settings.MachineSlotIds[1]);
    }

    [Fact]
    public void Repair_leaves_unresolved_identity_key_when_it_is_the_only_slot()
    {
        var settings = new AppSettings
        {
            MachineSlots = [DeviceKey, "Mi 10", "", ""],
            MachineSlotIds = [DeviceKey, "", "", ""]
        };

        Assert.False(settings.RepairDeviceKeySlotNames());
        Assert.Equal(DeviceKey, settings.MachineSlots[0]);
    }

    [Fact]
    public void DisplayNameOf_does_not_treat_identity_key_slot_as_machine_name()
    {
        Assert.True(PeerId.IsDeviceKey(DeviceKey));
        Assert.Equal(DeviceId, PeerId.DeviceIdOf(DeviceKey));
    }
}
