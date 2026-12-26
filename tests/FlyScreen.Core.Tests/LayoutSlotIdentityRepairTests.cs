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

    [Fact]
    public void EnsureSlotIdentity_clears_local_id_copied_onto_remote_slot()
    {
        LocalPeerIdentity.SetMachineNameOverride("WUXUEZHI");
        LocalPeerIdentity.SetDeviceId(DeviceId);
        try
        {
            var settings = new AppSettings
            {
                RelayDeviceId = DeviceId,
                MachineNameOverride = "WUXUEZHI",
                MachineSlots = ["Mi 10", "SCLSHU", "WUXUEZHI", ""],
                MachineSlotIds = ["dev:cbabfbf11a2541e8a98cbfa58aef5eea", DeviceKey, DeviceKey, ""]
            };

            Assert.True(settings.EnsureSlotIdentity());
            Assert.Equal("dev:cbabfbf11a2541e8a98cbfa58aef5eea", settings.MachineSlotIds[0]);
            Assert.Equal("", settings.MachineSlotIds[1]);
            Assert.Equal(DeviceKey, settings.MachineSlotIds[2]);
            Assert.Equal("SCLSHU", settings.SlotPeerId(1));
            Assert.Equal(2, settings.FindSlotIndex(DeviceKey));
        }
        finally
        {
            LocalPeerIdentity.SetMachineNameOverride(null);
            LocalPeerIdentity.SetDeviceId(null);
        }
    }

    [Fact]
    public void ReplaceLayoutSlots_keeps_peer_ids_when_names_swap()
    {
        LocalPeerIdentity.SetMachineNameOverride("WUXUEZHI");
        LocalPeerIdentity.SetDeviceId(DeviceId);
        try
        {
            var settings = new AppSettings
            {
                RelayDeviceId = DeviceId,
                MachineNameOverride = "WUXUEZHI",
                MachineSlots = ["Mi 10", "WUXUEZHI", "SCLSHU", ""],
                MachineSlotIds =
                [
                    "dev:cbabfbf11a2541e8a98cbfa58aef5eea",
                    DeviceKey,
                    "dev:27dc1df5c56342ad89ad370a5684161b",
                    ""
                ]
            };

            settings.ReplaceLayoutSlots(
                ["Mi 10", "SCLSHU", "WUXUEZHI", ""],
                ["dev:cbabfbf11a2541e8a98cbfa58aef5eea", "dev:27dc1df5c56342ad89ad370a5684161b", "", ""]);

            Assert.Equal(["Mi 10", "SCLSHU", "WUXUEZHI", ""], settings.MachineSlots);
            Assert.Equal("dev:cbabfbf11a2541e8a98cbfa58aef5eea", settings.MachineSlotIds[0]);
            Assert.Equal("dev:27dc1df5c56342ad89ad370a5684161b", settings.MachineSlotIds[1]);
            Assert.Equal(DeviceKey, settings.MachineSlotIds[2]);
        }
        finally
        {
            LocalPeerIdentity.SetMachineNameOverride(null);
            LocalPeerIdentity.SetDeviceId(null);
        }
    }
}
