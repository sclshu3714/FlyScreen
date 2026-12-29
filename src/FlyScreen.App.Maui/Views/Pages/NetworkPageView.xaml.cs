using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;
using FlyScreen.AppMaui;
using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.ViewModels;
using FlyScreen.AppMaui.Views.Controls;
using FlyScreen.AppMaui.Views.Dialogs;
using FlyScreen.AppMaui.Views.Pages;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Services.Tools;
using FlyScreen.Services.Tools.Hosting;
using FlyScreen.Services.Update;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Theme;
using MauiUiProfile = FlyScreen.AppMaui.Helpers.MauiUiProfile;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;
using System.Collections.ObjectModel;
using System.Text;

namespace FlyScreen.AppMaui.Views.Pages;

public partial class NetworkPageView : Grid
{
    public NetworkPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    internal readonly HashSet<string> _deviceMgmtProjectRemotes = new(StringComparer.OrdinalIgnoreCase);
    internal readonly Dictionary<string, string> _deviceMgmtMediaToRemote =
        new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyCollection<string> CollectDeviceProjectingPeers()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in _deviceMgmtProjectRemotes)
        {
            var t = (n ?? "").Trim();
            if (t.Length > 0) set.Add(t);
        }

        foreach (var p in Host!._host.ScreenExtend.GetSinkProjectingPeers())
        {
            var t = (p ?? "").Trim();
            if (t.Length > 0) set.Add(t);
        }

        if (Host!._host.ScreenExtend.TryGetRelayPeers(out var upstream, out _)
            && !string.IsNullOrWhiteSpace(upstream))
            set.Add(upstream.Trim());

        return set;
    }

    internal bool IsDeviceProjectingPeer(string remote)
        => CollectDeviceProjectingPeers().Contains(remote);

    internal void RememberDeviceProjectMediaPeer(string? mediaPeer)
    {
        var media = (mediaPeer ?? "").Trim();
        if (media.Length == 0 || _deviceMgmtMediaToRemote.ContainsKey(media)) return;
        foreach (var remote in _deviceMgmtProjectRemotes)
        {
            if (_deviceMgmtMediaToRemote.Values.Any(v =>
                    string.Equals(v, remote, StringComparison.OrdinalIgnoreCase)))
                continue;
            _deviceMgmtMediaToRemote[media] = remote;
            return;
        }
    }

    internal void ClearDeviceProjectRemoteAlias(string? peer)
    {
        if (string.IsNullOrWhiteSpace(peer)) return;
        _deviceMgmtProjectRemotes.Remove(peer);
        if (_deviceMgmtMediaToRemote.TryGetValue(peer, out var logical))
        {
            _deviceMgmtMediaToRemote.Remove(peer);
            _deviceMgmtProjectRemotes.Remove(logical);
            _ = Host!._host.Connections.ReleaseAdHocPeerAsync(logical);
        }

        foreach (var key in _deviceMgmtMediaToRemote
                     .Where(kv => string.Equals(kv.Value, peer, StringComparison.OrdinalIgnoreCase))
                     .Select(kv => kv.Key)
                     .ToList())
            _deviceMgmtMediaToRemote.Remove(key);
    }

    internal void OnDeviceProjectSessionEndedIfNeeded(string? peer = null)
    {
        if (Host!._host.ScreenExtend.IsRelaying) return;

        if (!string.IsNullOrWhiteSpace(peer))
        {
            ClearDeviceProjectRemoteAlias(peer);
            _ = Host!._host.Connections.ReleaseAdHocPeerAsync(peer);
            return;
        }

        // Host!.Host/Sink 仍有会话时不要整表清
        if (Host!._host.ScreenExtend.IsActive || Host!._host.ScreenExtend.GetSinkPeers().Count > 0) return;

        foreach (var item in Host!._deviceInventory.Where(i => i.IsProjecting).ToList())
            _ = Host!._host.Connections.ReleaseAdHocPeerAsync(item.Name);
        foreach (var n in _deviceMgmtProjectRemotes.ToList())
            _ = Host!._host.Connections.ReleaseAdHocPeerAsync(n);
        _deviceMgmtProjectRemotes.Clear();
        _deviceMgmtMediaToRemote.Clear();
    }

    internal async Task ToggleDeviceProjectAsync(DeviceInventoryItem item)
    {
        var remote = (item.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(remote)) return;

        if (item.IsProjecting || IsDeviceProjectingPeer(remote))
        {
            try
            {
                await Host!._host.ScreenExtend.RequestPeerEndHostAsync(remote).ConfigureAwait(true);
                await Host!._host.ScreenExtend.StopSessionAsync(remote, "device-mgmt-stop").ConfigureAwait(true);
            }
            catch { /* ignore */ }
            await Host!._host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            Host!.PageNetwork.RefreshDiscovery();
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectStopped"), remote);
            return;
        }

        if (Host!._host.ScreenExtend.IsRelaying)
        {
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectFail"), "本机正在中继投影，请先结束");
            Host!.PageNetwork.RefreshDiscovery();
            return;
        }

        IReadOnlyList<RemoteBindingHelper.LayoutTarget> BuildTargets(bool relayOn)
        {
            var cands = ProjectionRoutePolicy.ListSinkCandidatesForHost(
                Host!._host.Connections, remote, relayOn);
            return cands.Select(c => new RemoteBindingHelper.LayoutTarget(
                c.PeerName,
                c.Label,
                c.ViaOperatorRelay ? "relay" : "")).ToList();
        }

        var relayOn = Host!._host.Settings.ProjectionOperatorRelay;
        var targets = BuildTargets(relayOn);
        if (targets.Count == 0 && !relayOn)
            targets = BuildTargets(true);
        if (targets.Count == 0)
        {
            Host!.StatusMarquee.Text = "无可达接收端";
            return;
        }

        var page = new RemoteProjectDialogPage(
            remote, targets, LocalPeerIdentity.MachineName, Host!._host.Settings, BuildTargets);
        await Navigation.PushModalAsync(page).ConfigureAwait(true);
        var choice = await page.WaitAsync().ConfigureAwait(true);
        if (choice == null || string.IsNullOrWhiteSpace(choice.DeviceId)) return;

        choice.WriteRemembered(Host!._host.Settings);
        Host!._host.Settings.Save();

        var sink = choice.DeviceId.Trim();
        if (string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase)
            || Host!.PageBasic.Slots.FirstOrDefault(s =>
                   string.Equals(s.Name, sink, StringComparison.OrdinalIgnoreCase))?.IsLocal == true)
            sink = LocalPeerIdentity.MachineName;

        var route = ProjectionRoutePolicy.ResolveRoute(
            Host!._host.Connections, remote, sink, choice.OperatorRelay);
        if (route.Kind == ProjectionRouteKind.None)
        {
            Host!.StatusMarquee.Text = "所选接收端当前不可达";
            return;
        }
        var relayPeer = route.Kind == ProjectionRouteKind.ViaOperatorRelay
            ? (route.RelayPeer ?? LocalPeerIdentity.MachineName)
            : null;

        try
        {
            Host!.StatusMarquee.Text = Loc.T("Remote.Projecting") + " · " + remote;
            await Host!._host.Connections.EnsureAdHocPeerAsync(remote).ConfigureAwait(true);
            var st = Host!._host.Connections.GetPeerStatus(remote);
            if (!st.AnyAlive && !st.Bidirectional
                && string.IsNullOrWhiteSpace(Host!._host.Connections.FindRelayNodeForServicePeer(remote)))
            {
                await Host!._host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectNeedPeer"), remote);
                return;
            }

            var (ok, err) = await Host!._host.ScreenExtend.RequestPeerBecomeHostAsync(
                remote,
                sink,
                preferredWidth: choice.Width,
                preferredHeight: choice.Height,
                fps: choice.Fps,
                remoteControl: true,
                jpegQuality: choice.JpegQuality,
                relayPeer: relayPeer,
                privacyHostShield: choice.PrivacyHostShield,
                privacyHostShieldStyle: choice.PrivacyHostShieldStyle).ConfigureAwait(true);
            if (!ok)
            {
                await Host!._host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
                ClearDeviceProjectRemoteAlias(remote);
                Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
                Host!.PageNetwork.RefreshDiscovery();
                return;
            }

            _deviceMgmtProjectRemotes.Add(remote);
            Host!.PageNetwork.RefreshDiscovery();
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectStarted"), remote, sink);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
        {
            await Host!._host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectFail"), "操作超时或已取消");
            Host!.PageNetwork.RefreshDiscovery();
        }
        catch (Exception ex)
        {
            await Host!._host.Connections.ReleaseAdHocPeerAsync(remote).ConfigureAwait(true);
            ClearDeviceProjectRemoteAlias(remote);
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectFail"), ex.Message);
            Host!.PageNetwork.RefreshDiscovery();
        }
    }

    internal async Task PromptUnbindDeviceAsync(DeviceInventoryItem item)
    {
        var page = new ConfirmPage(
            Loc.T("Net.BindTitle"),
            string.Format(Loc.T("Net.UnbindConfirm"), item.Name),
            Loc.T("Dlg.Ok"));
        var choice = await Host!.PageLog.ShowConfirmAsync(page).ConfigureAwait(true);
        if (choice != UiConfirmChoice.Primary) return;

        RemoteBindingHelper.Unbind(Host!._host.Settings, item);
        Host!._host.Settings.Save();
        RefreshSlotBoundRemotes();
        Host!.PageBasic.RebuildMatrix();
        Host!.PageNetwork.RefreshDiscovery();
        _ = Host!._host.Connections.RefreshConfiguredPeersAsync();
        _ = Host!._host.BroadcastRemoteBindingSyncAsync("远程投影关联已同步到布局内电脑");
        Host!.StatusMarquee.Text = string.Format(Loc.T("Net.UnbindDone"), item.Name);
    }

    internal void RefreshSlotBoundRemotes()
        => RemoteBindingHelper.ApplyToSlots(Host!.PageBasic.Slots, Host!._host.Settings);

    internal async Task OpenRemoteShadowMenuAsync(MachineSlot slot)
    {
        if (!slot.HasActiveRemote) return;
        var options = new List<string>();
        if (slot.CanSwitchRemote)
            options.Add(Loc.T("Remote.Switch"));
        options.Add(Loc.T("Remote.Rebind"));
        options.Add(slot.ActiveRemoteIsProjecting ? Loc.T("Remote.StopProject") : Loc.T("Remote.Project"));

        var choice = await Host!.ShowActionSheetAsync(
            slot.ActiveRemoteName,
            Loc.T("Dlg.Cancel"),
            null,
            options.ToArray()).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(choice) || choice == Loc.T("Dlg.Cancel"))
            return;

        if (choice == Loc.T("Remote.Switch"))
            await PromptSwitchRemoteAsync(slot).ConfigureAwait(true);
        else if (choice == Loc.T("Remote.Rebind"))
            await PromptRebindRemoteAsync(slot).ConfigureAwait(true);
        else if (choice == Loc.T("Remote.Project"))
            await StartRemoteProjectAsync(slot).ConfigureAwait(true);
        else if (choice == Loc.T("Remote.StopProject"))
            await StopRemoteProjectAsync(slot).ConfigureAwait(true);
    }

    internal async Task PromptSwitchRemoteAsync(MachineSlot slot)
    {
        if (slot.ActiveRemoteIsProjecting)
        {
            Host!.StatusMarquee.Text = Loc.T("Remote.SwitchNeedStop");
            return;
        }

        var pool = RemoteBindingHelper.ListPool(Host!._host.Settings, slot.Name);
        if (pool.Count <= 1) return;

        var labels = pool.Select(b =>
        {
            var mode = b.Mode == RemoteBinding.ModeP2P ? "P2P" : "中转";
            var mark = string.Equals(b.RemoteId, slot.ActiveRemoteId, StringComparison.OrdinalIgnoreCase) ? "● " : "○ ";
            var rtt = b.RttMs is int ms ? $" {ms}ms" : "";
            return $"{mark}{b.RemoteName}  [{mode}]{rtt}";
        }).ToArray();

        var choice = await Host!.ShowActionSheetAsync(
            Loc.T("Remote.SwitchTitle"),
            Loc.T("Dlg.Cancel"),
            null,
            labels).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(choice) || choice == Loc.T("Dlg.Cancel"))
            return;

        var idx = Array.IndexOf(labels, choice);
        if (idx < 0 || idx >= pool.Count) return;
        var pick = pool[idx];
        if (!RemoteBindingHelper.SetActive(Host!._host.Settings, slot.Name, pick.RemoteId))
        {
            Host!.StatusMarquee.Text = Loc.T("Remote.SwitchNeedStop");
            return;
        }

        Host!._host.Settings.Save();
        RefreshSlotBoundRemotes();
        Host!.PageBasic.RebuildMatrix();
        _ = Host!._host.BroadcastRemoteBindingSyncAsync();
        Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.Switched"), pick.RemoteName);
    }

    internal async Task PromptRebindRemoteAsync(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(Host!._host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(Host!._host.Settings, slot.Name);
        if (binding == null) return;

        if (binding.State == RemoteBinding.StateProjecting)
            await StopRemoteProjectAsync(slot).ConfigureAwait(true);

        var targets = RemoteBindingHelper.ListLayoutTargets(Host!.PageBasic.Slots);
        if (targets.Count == 0)
        {
            Host!.StatusMarquee.Text = Loc.T("Net.BindNoLayout");
            return;
        }

        var labels = targets.Select(t => t.Label).ToArray();
        var choice = await Host!.ShowActionSheetAsync(
            Loc.T("Net.BindTitle"),
            Loc.T("Dlg.Cancel"),
            null,
            labels).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(choice) || choice == Loc.T("Dlg.Cancel"))
            return;

        var selected = targets.FirstOrDefault(t => t.Label == choice);
        if (string.IsNullOrWhiteSpace(selected.DeviceId)) return;
        if (string.Equals(selected.DeviceId, binding.BoundLocalDeviceId, StringComparison.OrdinalIgnoreCase))
            return;

        RemoteBindingHelper.Rebind(Host!._host.Settings, binding, selected.DeviceId);
        Host!._host.Settings.Save();
        RefreshSlotBoundRemotes();
        Host!.PageBasic.RebuildMatrix();
        Host!.PageNetwork.RefreshDiscovery();
        _ = Host!._host.Connections.RefreshConfiguredPeersAsync();
        _ = Host!._host.BroadcastRemoteBindingSyncAsync("远程投影关联已同步到布局内电脑");
        Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.Rebound"), binding.RemoteName, selected.Label);
    }

    internal async Task StartRemoteProjectAsync(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(Host!._host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(Host!._host.Settings, slot.Name);
        if (binding == null) return;

        await Host!._host.Connections.RefreshConfiguredPeersAsync().ConfigureAwait(true);
        var remote = binding.RemoteName.Trim();
        var st = Host!._host.Connections.GetPeerStatus(remote);
        if (!st.AnyAlive && !st.Bidirectional)
        {
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectNeedPeer"), remote);
            return;
        }

        var sink = binding.BoundLocalDeviceId.Trim();
        var localSlot = Host!.PageBasic.Slots.FirstOrDefault(s =>
            string.Equals(s.Name, sink, StringComparison.OrdinalIgnoreCase));
        if (localSlot?.IsLocal == true
            || string.Equals(sink, LocalPeerIdentity.MachineName, StringComparison.OrdinalIgnoreCase))
            sink = LocalPeerIdentity.MachineName;
        try
        {
            var remembered = RemoteProjectChoice.FromSettings(Host!._host.Settings, sink);
            var (ok, err) = await Host!._host.ScreenExtend.RequestPeerBecomeHostAsync(
                remote,
                sink,
                preferredWidth: remembered.Width,
                preferredHeight: remembered.Height,
                fps: remembered.Fps,
                remoteControl: true,
                jpegQuality: remembered.JpegQuality,
                privacyHostShield: remembered.PrivacyHostShield,
                privacyHostShieldStyle: remembered.PrivacyHostShieldStyle).ConfigureAwait(true);
            if (!ok)
            {
                Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectFail"), err ?? "");
                return;
            }

            RemoteBindingHelper.SetProjecting(Host!._host.Settings, binding, true);
            Host!._host.Settings.Save();
            RefreshSlotBoundRemotes();
            Host!.PageBasic.RebuildMatrix();
            _ = Host!._host.BroadcastRemoteBindingSyncAsync();
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectStarted"), remote, sink);
        }
        catch (Exception ex)
        {
            Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectFail"),
                ex is OperationCanceledException or TaskCanceledException ? "操作超时或已取消" : ex.Message);
        }
    }

    internal async Task StopRemoteProjectAsync(MachineSlot slot)
    {
        var binding = RemoteBindingHelper.FindById(Host!._host.Settings, slot.ActiveRemoteId)
                      ?? RemoteBindingHelper.GetActive(Host!._host.Settings, slot.Name);
        if (binding == null) return;

        var remote = binding.RemoteName.Trim();
        var sink = binding.BoundLocalDeviceId.Trim();
        try
        {
            if (Host!._host.ScreenExtend.IsActive)
                await Host!._host.StopProjectionAsync().ConfigureAwait(true);
            else
                await Host!._host.ScreenExtend.RequestPeerEndHostAsync(remote, sink).ConfigureAwait(true);
        }
        catch
        {
            // ignore
        }

        RemoteBindingHelper.SetProjecting(Host!._host.Settings, binding, false);
        Host!._host.Settings.Save();
        RefreshSlotBoundRemotes();
        Host!.PageBasic.RebuildMatrix();
        _ = Host!._host.BroadcastRemoteBindingSyncAsync();
        Host!.StatusMarquee.Text = string.Format(Loc.T("Remote.ProjectStopped"), binding.RemoteName);
    }

    internal int ReadUiTcpPort()
        => Host!._host.Settings.TcpPort > 0 ? Host!._host.Settings.TcpPort : 15155;

    internal async Task RevalidateEndpointsAsync()
    {
        foreach (var ep in Host!.Endpoints.ToList())
        {
            if (ep.Kind == ConnectionEndpoint.KindDisabled) continue;
            if (string.IsNullOrWhiteSpace(ep.Address)) continue;
            await Host!.PageNetwork.TestEndpointAsync(ep, updateStatusBar: false).ConfigureAwait(true);
        }
    }

    /// <summary>唤醒该行对应电脑：本机广播、信令服务代发或经中继节点转发，由 ConnectionManager 分流。</summary>
    internal Task WakeEndpointAsync(ConnectionEndpoint ep, bool updateStatusBar = true)
        => WakeEndpointAsync(ep, null, updateStatusBar);

    internal async Task WakeEndpointAsync(ConnectionEndpoint ep, string? deviceName, bool updateStatusBar = true)
    {
        if (ep.Kind == ConnectionEndpoint.KindDisabled) return;

        if (updateStatusBar)
            Host!.StatusMarquee.Text = Loc.T("Net.WakeSending");

        try
        {
            var result = await Host!._host.Connections.WakeEndpointAsync(ep.Id, deviceName).ConfigureAwait(true);
            ep.LastError = result.Ok ? "" : result.Message;
            if (updateStatusBar)
                Host!.StatusMarquee.Text = result.Message;
            AppLog.Info($"唤醒：{ep.Address} → {result.Message}（{result.Sent} 包）");
        }
        catch (Exception ex)
        {
            ep.LastError = ex.Message;
            if (updateStatusBar)
                Host!.StatusMarquee.Text = "唤醒失败：" + ex.Message;
            AppLog.Warn($"唤醒异常：{ep.Address} · {ex}");
        }
    }

    /// <summary>唤醒设备管理里的一行（含历史台账离线行）。</summary>
    internal async Task WakeInventoryDeviceAsync(DeviceInventoryItem item)
    {
        Host!.StatusMarquee.Text = Loc.T("Net.WakeSending");
        try
        {
            var result = await Host!._host.Connections.WakeInventoryDeviceAsync(item).ConfigureAwait(true);
            Host!.StatusMarquee.Text = result.Message;
            AppLog.Info($"唤醒设备：{item.Name} · {item.Address} → {result.Message}（{result.Sent} 包）");
        }
        catch (Exception ex)
        {
            Host!.StatusMarquee.Text = "唤醒失败：" + ex.Message;
            AppLog.Warn($"唤醒设备异常：{item.Name} · {ex}");
        }
    }

    internal async Task TestEndpointAsync(ConnectionEndpoint ep, bool updateStatusBar = true)
    {        if (ep.Kind == ConnectionEndpoint.KindDisabled) return;

        if (updateStatusBar)
            Host!.StatusMarquee.Text = Loc.T("Net.TestingEndpoint");

        bool ok;
        string message;
        if (ep.Kind == ConnectionEndpoint.KindRelay)
        {
            var relay = await Host!._host.Connections.ConnectRelayEndpointAsync(ep).ConfigureAwait(true);
            ok = relay.Ok;
            message = relay.Message;
        }
        else
        {
            var result = await ConnectionEndpointProbe.TestAsync(ep, ReadUiTcpPort()).ConfigureAwait(true);
            ok = result.Ok;
            message = result.Message;
            if (result.Ok)
            {
                ep.LastError = "";
                ep.LastRttMs = result.RttMs;
                ep.DiscoveredDevices = [];
                ep.VerifiedPeerName = result.VerifiedPeerName?.Trim() ?? "";
                ep.State = ConnectionEndpoint.StateConnected;
            }
            else
            {
                ep.ClearVerification();
                ep.LastError = result.Message;
                ep.State = ConnectionEndpoint.StateError;
            }
        }

        Host!._connConfigVm.PersistNow();
        if (updateStatusBar)
        {
            // 服务行是真发 hello 注册；远程行只是 TCP 探测。两者必须用不同措辞，
            // 否则「测试成功」会被误读成「设备已在中继注册」。
            var isRelay = ep.Kind == ConnectionEndpoint.KindRelay;
            var prefix = Loc.T(ok
                ? (isRelay ? "Net.RegisterOk" : "Net.TestOk")
                : (isRelay ? "Net.RegisterFail" : "Net.TestFail"));
            Host!.StatusMarquee.Text = $"{prefix}: {message}";
            AppLog.Info(isRelay
                ? $"中继注册{(ok ? "成功" : "失败")} · {ep.Address} · {message}"
                : $"远程探测{(ok ? "成功" : "失败")} · {ep.Address} · {message}");
        }
        Host!.PageNetwork.RefreshDiscovery();
    }

    internal void DevicePrimaryAction_Clicked(object? sender, EventArgs e)
        => RunDevicePrimaryAction(ResolveDeviceInventoryItem(sender));

    internal void DevicePrimaryAction_Tapped(object? sender, TappedEventArgs e)
        => RunDevicePrimaryAction(ResolveDeviceInventoryItem(sender));

    internal void DeviceSecondaryAction_Clicked(object? sender, EventArgs e)
        => RunDeviceSecondaryAction(ResolveDeviceInventoryItem(sender));

    internal void DeviceSecondaryAction_Tapped(object? sender, TappedEventArgs e)
        => RunDeviceSecondaryAction(ResolveDeviceInventoryItem(sender));

    internal void DeviceWake_Tapped(object? sender, TappedEventArgs e)
        => RunDeviceWake(ResolveDeviceInventoryItem(sender));

    internal void DeviceWake_Clicked(object? sender, EventArgs e)
        => RunDeviceWake(ResolveDeviceInventoryItem(sender));

    internal void RunDeviceWake(DeviceInventoryItem? item)
    {
        if (item == null || item.IsLocalMachine) return;
        if (!item.CanWake)
        {
            // 未告知可唤醒：提示到对端做一次「唤醒检查与修复」
            Host!.StatusMarquee.Text = item.Macs.Count > 0
                ? Loc.T("Net.WakeNoMac")
                : Loc.T("Net.WakeNotAnnounced");
            return;
        }

        _ = Host!.PageNetwork.WakeInventoryDeviceAsync(item);
    }

    internal static DeviceInventoryItem? ResolveDeviceInventoryItem(object? sender)
    {
        if (sender is TapGestureRecognizer tap)
        {
            if (tap.CommandParameter is DeviceInventoryItem fromParam)
                return fromParam;
            if (tap.CommandParameter is DeviceChannelRow fromRowParam)
                return fromRowParam.Device;
            if (tap.Parent is BindableObject { BindingContext: DeviceInventoryItem fromParent })
                return fromParent;
            if (tap.Parent is BindableObject { BindingContext: DeviceChannelRow fromParentRow })
                return fromParentRow.Device;
        }

        if (sender is Button btn)
        {
            if (btn.CommandParameter is DeviceInventoryItem fromCmd)
                return fromCmd;
            if (btn.BindingContext is DeviceInventoryItem fromBtn)
                return fromBtn;
            if (btn.BindingContext is DeviceChannelRow fromBtnRow)
                return fromBtnRow.Device;
        }

        if (sender is BindableObject { BindingContext: DeviceInventoryItem fromBo })
            return fromBo;
        if (sender is BindableObject { BindingContext: DeviceChannelRow fromBoRow })
            return fromBoRow.Device;

        if (sender is Element el)
        {
            for (var n = el; n != null; n = n.Parent)
            {
                if (n.BindingContext is DeviceInventoryItem item)
                    return item;
                if (n.BindingContext is DeviceChannelRow channel)
                    return channel.Device;
            }
        }

        return null;
    }

    internal void RunDevicePrimaryAction(DeviceInventoryItem? item)
    {
        if (item == null) return;
        if (item.HasLocalChannel)
        {
            if (!item.IsLocalMachine && item.LayoutSlotIndex >= 0)
            {
                _ = Host!.PageNetwork.ToggleDeviceProjectAsync(item);
                return;
            }

            if (item.LayoutSlotIndex >= 0)
            {
                Host!.Nav.ShowPage(0);
                if (item.LayoutSlotIndex < Host!.PageBasic.Slots.Count)
                {
                    foreach (var s in Host!.PageBasic.Slots) s.IsSelected = false;
                    Host!.PageBasic.Slots[item.LayoutSlotIndex].IsSelected = true;
                    Host!.PageBasic.Selected = Host!.PageBasic.Slots[item.LayoutSlotIndex];
                }
                Host!.StatusMarquee.Text = string.Format(Loc.T("Net.LocatedSlot"), item.LayoutPositionLabel);
            }
            else if (item.Peer != null)
                Host!.PageTransfer.TryAddPeer(item.Peer.MachineName, item.DeviceId, item.Peer.Ip);
            return;
        }

        _ = Host!.PageNetwork.ToggleDeviceProjectAsync(item);
    }

    internal void RunDeviceSecondaryAction(DeviceInventoryItem? item)
    {
        if (item == null) return;
        if (item.IsHistorical)
        {
            // 删除台账：本次移除；之后再被发现会重新入库
            if (DeviceLedger.Current.Forget(item.Id))
            {
                Host!.StatusMarquee.Text = string.Format(Loc.T("Net.LedgerDeleted"), item.Name);
                Host!.PageNetwork.RefreshDiscovery();
            }
            return;
        }

        if (item.HasLocalChannel && item.LayoutSlotIndex >= 0 && !item.IsLocalMachine)
        {
            var slot = Host!.PageBasic.Slots.ElementAtOrDefault(item.LayoutSlotIndex);
            if (slot != null) Host!.PageTransfer.RemoveSlot(slot);
        }
        else if (!item.HasLocalChannel)
            _ = Host!.PageNetwork.PromptUnbindDeviceAsync(item);
    }


    internal void RefreshListeningStatusLabel()
    {
        var endpoint = $"{Host!._host.Connections.BindIp}:{Host!._host.Settings.TcpPort}";
        var text = Host!.StatusMarquee.Text ?? "";
        if (text.Contains(endpoint, StringComparison.Ordinal)
            || text.Contains(Host!._host.Connections.BindIp, StringComparison.Ordinal))
            Host!.StatusMarquee.Text = Loc.T("Status.Listening", endpoint);
    }

    internal async void DiscoveryHelp_Clicked(object? sender, EventArgs e)
    {
        var title = Host!.PageNetwork.DiscoveryTitleText?.Text ?? Loc.T("Net.DeviceMgmtTitle");
        var hint = Host!.PageNetwork.DiscoveryHintText?.Text ?? Loc.T("Net.DeviceMgmtHint");
        await PageHintHelp.ShowAsync(Host, title, hint);
    }

    internal async void RefreshDiscovery_Clicked(object? sender, EventArgs e)
    {
        Host!.StatusMarquee.Text = Loc.T("Net.RefreshDiscovery");
        try
        {
            await RevalidateEndpointsAsync().ConfigureAwait(true);
            await Host!._host.Connections.RefreshDiscoveryProbeAsync().ConfigureAwait(true);
        }
        catch
        {
            // 探测失败仍刷新清单
        }

        Host!.PageNetwork.RefreshDiscovery();
        Host!.StatusMarquee.Text = Loc.T("Net.DeviceMgmtTitle") + " · " + Loc.T("Net.RefreshDiscovery");
    }

    internal void RefreshDiscovery()
    {
        foreach (var slot in Host!.PageBasic.Slots.Where(s => s.Enabled && !s.IsLocal))
        {
            var ip = Host!._host.Connections.Discovery.FindIp(slot.Name);
            if (ip != null) slot.ResolvedIp = ip;
        }

        var items = DeviceInventoryBuilder.Build(
            Host!._host.Connections.Discovery.GetPeers(),
            Host!.PageBasic.Slots.ToList(),
            Host!.Endpoints.ToList(),
            Host!._host.Settings.RemoteBindings,
            LocalPeerIdentity.MachineName,
            Host!.PageNetwork.CollectDeviceProjectingPeers(),
            Host!._host.Connections.LocalAnnounceIp,
            Host!._host.Connections.BuildPeerPathContext(),
            DeviceLedger.Current);

        // 设备管理只列本机发现的数据（台账离线行归「历史设备」，布局槽位占位不是本机发现，也不列）
        var liveItems = items.Where(i => !i.IsHistorical && !i.IsSlotOnly).ToList();
        var filtered = Host!._devFilterIndex <= 0
            ? liveItems
            : liveItems.Where(i => i.MatchesDeviceFilter(Host!._devFilterIndex)).ToList();
        foreach (var item in filtered)
            item.RestrictChannelRows(Host!._devFilterIndex);
        DeviceInventoryItem.ReplaceIfChanged(Host!._deviceInventory, filtered);
        // 历史设备：只读台账。在线与否按设备管理当前清单判定，这里不再发起发现。
        DeviceInventoryItem.ReplaceIfChanged(Host!._deviceHistory, DeviceLedger.Current.History(liveItems));
        // BindableLayout 重建行后按当前档位收窄列
        ApplyDeviceListSource();
        Dispatcher.Dispatch(Host!.PageBasic.ApplyDeviceListColumns);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            LocalPeerIdentity.MachineName,
            Environment.MachineName
        };
        foreach (var s in Host!.PageBasic.Slots)
            if (!string.IsNullOrWhiteSpace(s.Name)) used.Add(s.Name);

        var peers = Host!._host.Connections.Discovery.GetPeers()
            .Where(p => !string.IsNullOrWhiteSpace(p.MachineName) && !used.Contains(p.MachineName))
            .ToList();
        Host!._discovery = new ObservableCollection<DiscoveredPeer>(peers);
    }

    internal void EnsureNetworkBreadcrumb()
    {
        if (Host!._networkBreadcrumbWired || Host!.PageNetwork.NetworkBreadcrumbHost == null) return;
        Host!.PageNetwork.NetworkBreadcrumbHost.Children.Clear();
        Host!.PageNetwork.NetworkBreadcrumbHost.Children.Add(Host!._networkBreadcrumb);
        Host!._networkBreadcrumb.SegmentClicked += (_, e) =>
        {
            var seg = e.Segment;
            if (seg.Id is "network" or "conn")
                Host!.PageNetwork.ShowNetworkSubPage("conn");
            else if (seg.Id == "devices")
                Host!.PageNetwork.ShowNetworkSubPage("devices");
            else if (seg.Id == "history")
                Host!.PageNetwork.ShowNetworkSubPage("history");
        };
        Host!._networkBreadcrumbWired = true;
    }

    internal void RefreshNetworkBreadcrumb()
    {
        Host!.PageNetwork.EnsureNetworkBreadcrumb();
        var page = Host!._networkSubPage;
        var onDevices = page == "devices";
        var onHistory = page == "history";
        Host!._networkBreadcrumb.SetItems(
        [
            new BreadcrumbSegment { Id = "network", Title = Loc.T("Nav.Network"), IsActive = false, IsClickable = true },
            new BreadcrumbSegment { Id = "conn", Title = Loc.T("Net.ConnConfigTitle"), IsActive = page == "conn", IsClickable = true },
            new BreadcrumbSegment { Id = "devices", Title = Loc.T("Net.DeviceMgmtTitle"), IsActive = onDevices, IsClickable = true },
            new BreadcrumbSegment { Id = "history", Title = Loc.T("Net.DeviceHistoryTitle"), IsActive = onHistory, IsClickable = true }
        ]);
    }

    internal void ShowNetworkSubPage(string page)
    {
        Host!._networkSubPage = page is "devices" or "history" ? page : "conn";
        var onDevicePanel = Host!._networkSubPage is "devices" or "history";
        var onHistory = Host!._networkSubPage == "history";
        if (Host!.PageNetwork.PanelConnConfig != null)
            Host!.PageNetwork.PanelConnConfig.IsVisible = Host!._networkSubPage == "conn";
        if (Host!.PageNetwork.PanelDeviceMgmt != null)
            Host!.PageNetwork.PanelDeviceMgmt.IsVisible = onDevicePanel;
        // 历史设备不分本地/远程/服务，隐藏过滤胶囊；标题与说明跟着子页走
        ApplyDevicePageChrome();
        ApplyDeviceListSource();
        Host!.PageNetwork.RefreshNetworkBreadcrumb();
        // 历史页不刷新发现：台账由设备管理写入，这里只按当前清单重算在线/离线。
        if (onHistory)
            Host!.PageNetwork.RefreshHistory();
        else if (onDevicePanel)
            Host!.PageNetwork.QueueDiscoveryRefresh();
    }

    /// <summary>设备管理 / 历史设备共用一个面板：标题、说明与过滤胶囊按当前子页切换。</summary>
    internal void ApplyDevicePageChrome()
    {
        var onHistory = Host!._networkSubPage == "history";
        // 历史设备没有刷新/过滤：整行工具条收起，列表顶上去填满剩余高度
        if (Host!.PageNetwork.DeviceToolbarHost != null)
        {
            Host!.PageNetwork.DeviceToolbarHost.IsVisible = !onHistory;
            // 历史页连 40 高工具条行一起收掉，避免空行把列表顶下去
            Host!.PageNetwork.DeviceToolbarHost.HeightRequest = onHistory ? 0 : 40;
        }
        if (Host!.PageNetwork.DeviceMgmtToolBar != null)
            Host!.PageNetwork.DeviceMgmtToolBar.IsVisible = !onHistory;
        if (Host!.PageNetwork.RefreshDiscoveryBtn != null)
            Host!.PageNetwork.RefreshDiscoveryBtn.IsVisible = !onHistory;
        if (Host!.PageNetwork.DeviceFilterToolBar != null)
            Host!.PageNetwork.DeviceFilterToolBar.IsVisible = !onHistory;
        if (Host!.PageNetwork.DeviceToolbarDivider != null)
            Host!.PageNetwork.DeviceToolbarDivider.IsVisible = !onHistory;
        if (Host!.PageNetwork.DiscoveryTitleText != null)
            Host!.PageNetwork.DiscoveryTitleText.Text = Loc.T(onHistory ? "Net.DeviceHistoryTitle" : "Net.DeviceMgmtTitle");
        if (Host!.PageNetwork.DiscoveryHintText != null)
            Host!.PageNetwork.DiscoveryHintText.Text = Loc.T(onHistory ? "Net.DeviceHistoryHint" : "Net.DeviceMgmtHint");
    }

    /// <summary>设备管理列表绑定实时发现，历史设备页绑定整本台账。</summary>
    internal void ApplyDeviceListSource()
    {
        var list = Host!.PageNetwork.DeviceInventoryList;
        if (list == null) return;
        var source = Host!._networkSubPage == "history" ? Host!._deviceHistory : Host!._deviceInventory;
        if (!ReferenceEquals(BindableLayout.GetItemsSource(list), source))
            BindableLayout.SetItemsSource(list, source);
    }

    internal void DevFilter_Clicked(object? sender, EventArgs e)
    {
        var index = sender switch
        {
            _ when ReferenceEquals(sender, Host!.PageNetwork.DevFilterLocal) => 1,
            _ when ReferenceEquals(sender, Host!.PageNetwork.DevFilterRemote) => 2,
            _ when ReferenceEquals(sender, Host!.PageNetwork.DevFilterService) => 3,
            _ => 0
        };
        SetDeviceFilter(index);
    }

    /// <summary>设备筛选当前项（0 全部 / 1 本地 / 2 远程 / 3 服务）。</summary>
    internal void SetDeviceFilter(int index)
    {
        Host!._devFilterIndex = index;
        var map = new[] { Host!.PageNetwork.DevFilterAll, Host!.PageNetwork.DevFilterLocal, Host!.PageNetwork.DevFilterRemote, Host!.PageNetwork.DevFilterService };
        for (var i = 0; i < map.Length; i++)
        {
            if (map[i] is { } btn)
                btn.Appearance = i == index ? ControlAppearance.SoftPrimary : ControlAppearance.Secondary;
        }
        if (IsLoaded) Host!.PageNetwork.QueueDiscoveryRefresh();
    }

    /// <summary>历史设备页只按设备管理当前清单重算在线/离线，不扫描网络。</summary>
    internal void RefreshHistory()
    {
        // 设备管理列表可能被筛选过，在线判定必须用未筛选的当前发现结果。
        RefreshDiscovery();
        ApplyDeviceListSource();
    }

    internal void QueueDiscoveryRefresh()
    {
        var gen = Interlocked.Increment(ref Host!._discoveryRefreshQueued);
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(DiscoveryService.UiSettleMs), () =>
        {
            if (gen != Host!._discoveryRefreshQueued) return;
            Host!.PageNetwork.RefreshDiscovery();
        });
    }
}

