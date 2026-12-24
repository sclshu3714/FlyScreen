using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.Views.Dialogs;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Services;
using FlyScreen.Services.Network;
using FlyScreen.Ui.Icons;

namespace FlyScreen.AppMaui.Views.Controls;

/// <summary>
/// 手机端托盘气泡的菜单项（控件库 <see cref="UiBubbleMenu"/> 的 <see cref="UiBubbleMenuItem"/>）：
/// 切机 / 锁屏 / 解锁 / 关机，全部作用在电脑端；手机自身不作为目标。
/// <para>气泡只显示图标，具体电脑走系统文本选择单（<see cref="Page.DisplayActionSheet"/>），
/// 因为多台电脑的图标无法区分。</para>
/// </summary>
internal static class PhoneTrayMenu
{
    /// <summary>「全部」占位：目标为 null 时表示布局内所有可操作电脑。</summary>
    private const string CancelLabel = "取消";
    private const string AllLabel = "全部";

    public static IReadOnlyList<UiBubbleMenuItem> Build(MauiAppHost host, Page page) =>
    [
        new UiBubbleMenuItem
        {
            Icon = Symbol.SwapHorizontal,
            ToolTip = Loc.T("Tray.Switch"),
            Tag = new Action(() => _ = SwitchAsync(host, page))
        },
        new UiBubbleMenuItem
        {
            Icon = Symbol.Lock,
            ToolTip = TrayLockMenu.LockLabel,
            Tag = new Action(() => _ = LockAsync(host, page))
        },
        new UiBubbleMenuItem
        {
            Icon = Symbol.Unlock,
            ToolTip = TrayLockMenu.UnlockLabel,
            Tag = new Action(() => _ = UnlockAsync(host, page))
        },
        new UiBubbleMenuItem
        {
            Icon = Symbol.Power,
            ToolTip = TrayLockMenu.ShutdownLabel,
            Tag = new Action(() => _ = ShutdownAsync(host, page))
        }
    ];

    /// <summary>布局里可操作的电脑（已排除手机/平板与未连通对端，再排除本机）。</summary>
    private static List<(string Machine, string Label)> Targets(MauiAppHost host)
    {
        var list = new List<(string, string)>();
        foreach (var (machine, label, isLocal) in TrayLockMenu.BuildItems(host.Settings, host.Connections))
        {
            if (isLocal) continue;
            list.Add((machine, label));
        }

        return list;
    }

    private readonly record struct PickResult(bool Ok, string? Machine, bool All);

    /// <summary>只有一台就直接用；多台弹文本选择单，末项为「全部」。</summary>
    private static async Task<PickResult> PickAsync(Page page, string title, IReadOnlyList<(string Machine, string Label)> targets)
    {
        if (targets.Count == 0)
        {
            await page.DisplayAlert(title, "布局中没有可操作的电脑", "确定").ConfigureAwait(true);
            return new PickResult(false, null, false);
        }

        if (targets.Count == 1)
            return new PickResult(true, targets[0].Machine, false);

        var labels = targets.Select(t => t.Label).ToList();
        labels.Add(AllLabel);

        var pick = await page.DisplayActionSheet(title, CancelLabel, null, labels.ToArray()).ConfigureAwait(true);
        if (string.IsNullOrEmpty(pick) || pick == CancelLabel)
            return new PickResult(false, null, false);

        if (pick == AllLabel)
            return new PickResult(true, null, true);

        var hit = targets.FirstOrDefault(t => t.Label == pick);
        return hit.Machine is null ? new PickResult(false, null, false) : new PickResult(true, hit.Machine, false);
    }

    private static async Task SwitchAsync(MauiAppHost host, Page page)
    {
        var targets = Targets(host);
        var pick = await PickAsync(page, Loc.T("Tray.Switch"), targets).ConfigureAwait(true);
        if (!pick.Ok) return;

        foreach (var (machine, _) in pick.All ? targets : targets.Where(t => t.Machine == pick.Machine))
        {
            try
            {
                await host.Connections.SendToAsync(machine, MessageType.SwitchFocus,
                    MessageCodec.JsonBytes(new SwitchFocusPayload
                    {
                        TargetMachine = machine,
                        EntryX = 0.5,
                        EntryY = 0.5
                    })).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"气泡托盘切机失败（{machine}）：{ex.Message}");
            }
        }
    }

    private static async Task LockAsync(MauiAppHost host, Page page)
    {
        var targets = Targets(host);
        var pick = await PickAsync(page, TrayLockMenu.LockLabel, targets).ConfigureAwait(true);
        if (!pick.Ok) return;

        if (pick.All)
            TrayLockMenu.LockAll(host.Settings, host.Connections, _ => { }, false);
        else
            TrayLockMenu.LockMachine(host.Connections, pick.Machine!, _ => { }, false);
    }

    private static async Task UnlockAsync(MauiAppHost host, Page page)
    {
        var targets = Targets(host);
        var pick = await PickAsync(page, TrayLockMenu.UnlockLabel, targets).ConfigureAwait(true);
        if (!pick.Ok) return;

        try
        {
            await TrayLockMenu.UnlockAllWithRetryAsync(
                host.Settings,
                host.Connections,
                MachineUnlockCredentialStore.Shared,
                missing => PhoneUnlockPasswordPrompt.PromptAsync(page, missing),
                onlyMachineName: pick.All ? null : pick.Machine).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"气泡托盘解锁失败：{ex.Message}");
        }
    }

    private static async Task ShutdownAsync(MauiAppHost host, Page page)
    {
        var targets = Targets(host);
        var pick = await PickAsync(page, TrayLockMenu.ShutdownLabel, targets).ConfigureAwait(true);
        if (!pick.Ok) return;

        if (pick.All)
            TrayLockMenu.ShutdownAll(host.Settings, host.Connections, () => { });
        else
            TrayLockMenu.ShutdownMachine(host.Connections, pick.Machine!, () => { });
    }
}
