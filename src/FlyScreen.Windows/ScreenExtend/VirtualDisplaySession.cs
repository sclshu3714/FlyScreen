using FlyScreen.Services.Input;

namespace FlyScreen.ScreenExtend;

/// <summary>
/// 为主机扩展会话准备采集目标：按需创建 MTT 虚拟屏（附加，不打断已有物理扩展）。
/// </summary>
public sealed class VirtualDisplaySession : IAsyncDisposable
{
    public const string InstallHint =
        "请安装 Virtual Display Driver（可在投影弹窗点「自动修复环境」），或使用复制模式采集物理屏。";

    private bool _createdVirtual;
    private bool _manageVirtualCount;
    private MonitorRect? _target;

    public MonitorRect? Target => _target;
    /// <summary>本会话通过 MTT 管道创建/占用了虚拟屏（停止时需收拢）。</summary>
    public bool UsedVirtualDriver => _createdVirtual || _manageVirtualCount;
    /// <summary>建虚拟屏前本机已有物理副屏（停投禁止 /internal）。</summary>
    public bool HadPhysicalSecondaryAtStart { get; private set; }

    public void RefreshTarget(MonitorRect rect) => _target = rect;

    /// <summary>仅绑定已有监视器，不创建虚拟屏、不改拓扑（复制模式）。</summary>
    public void BindExisting(MonitorRect monitor)
    {
        _target = monitor;
        _createdVirtual = false;
        _manageVirtualCount = false;
        HadPhysicalSecondaryAtStart = false;
    }

    public async Task<(bool Ok, string? Error)> EnsureAsync(
        CancellationToken ct = default,
        Services.ScreenExtend.LayoutEdgeSide layoutSide = Services.ScreenExtend.LayoutEdgeSide.Unknown,
        int? secondaryWidth = null,
        int? secondaryHeight = null,
        int? secondaryRefreshHz = null)
    {
        if (_target != null
            && layoutSide == Services.ScreenExtend.LayoutEdgeSide.Unknown
            && secondaryWidth == null
            && UsedVirtualDriver)
            return (true, null);

        var beforeKeys = SnapshotSecondaryKeys();
        HadPhysicalSecondaryAtStart = DisplayMonitorEnum.GetAll()
            .Any(m => !m.IsPrimary && !m.IsVirtual);

        var pipeOk = await MttVddPipeClient.IsPipePresentAsync(ct).ConfigureAwait(false)
                     || await MttVddPipeClient.PingAsync(ct).ConfigureAwait(false);
        if (!pipeOk)
        {
            try
            {
                await MttVddInstaller.TryPrepareDriverChannelAsync(ct: ct).ConfigureAwait(false);
            }
            catch
            {
                // ignore
            }

            pipeOk = await MttVddPipeClient.IsPipePresentAsync(ct).ConfigureAwait(false)
                     || await MttVddPipeClient.PingAsync(ct).ConfigureAwait(false);
        }

        if (!pipeOk)
        {
            var compete = MttVddInstaller.DetectCompetingVirtualDisplayHint();
            return (false,
                "虚拟显示驱动已安装，但控制台管道未就绪（设备管理器中 Virtual Display Driver 若有黄叹号，或存在向日葵等其它虚拟屏，需先修复/禁用冲突项）。"
                + "请点「自动修复环境」后再试。"
                + compete);
        }

        EdgeCrossSuppress.SuppressFor();
        var cursor = DisplayTopologyGuard.CaptureCursor();
        try
        {
            // 扩展=虚拟新建：附加 VDD；已有物理副屏时不走 DisplaySwitch /extend
            if (!await MttVddEnvironment.EnsureVirtualMonitorVisibleAsync(
                        ct: ct,
                        layoutSide: layoutSide,
                        secondaryWidth: secondaryWidth,
                        secondaryHeight: secondaryHeight,
                        secondaryRefreshHz: secondaryRefreshHz,
                        forceVirtualDriver: true)
                    .ConfigureAwait(false))
            {
                try
                {
                    await MttVddInstaller.TryEnsureConsoleAsync(ct, waitAttempts: 12, delayMs: 600)
                        .ConfigureAwait(false);
                }
                catch { /* ignore */ }

                if (!await MttVddEnvironment.EnsureVirtualMonitorVisibleAsync(
                            ct: ct,
                            layoutSide: layoutSide,
                            secondaryWidth: secondaryWidth,
                            secondaryHeight: secondaryHeight,
                            secondaryRefreshHz: secondaryRefreshHz,
                            forceVirtualDriver: true)
                        .ConfigureAwait(false))
                {
                    // 可能已 Mark / SETDISPLAYCOUNT / 临时 /extend：失败也要收拢，避免 Win+P 残留扩展
                    await CollapseFailedEnsureAsync(ct).ConfigureAwait(false);
                    return (false,
                        HadPhysicalSecondaryAtStart
                            ? "已有物理副屏时未能附加虚拟屏（未改系统扩展以免打断真屏）。请检查虚拟显示驱动，或先在「设置→系统→显示」确认虚拟屏。"
                            : "已连接虚拟显示驱动，但未能出现可采集的副屏（请在「设置→系统→显示」确认虚拟屏已启用）。"
                              + InstallHint);
                }
            }

            _createdVirtual = true;
            _manageVirtualCount = true;
            DisplayTopologyDirty.Mark(HadPhysicalSecondaryAtStart);

            for (var i = 0; i < 20; i++)
            {
                ct.ThrowIfCancellationRequested();
                EdgeCrossSuppress.SuppressFor();
                var created = MttVddEnvironment.FindNewSecondary(beforeKeys)
                              ?? (HadPhysicalSecondaryAtStart ? null : DisplayMonitorEnum.FindBestExtendTarget());
                if (created != null)
                {
                    _target = created;
                    return (true, null);
                }

                await Task.Delay(200, ct).ConfigureAwait(false);
            }

            await CollapseFailedEnsureAsync(ct).ConfigureAwait(false);
            return (false,
                HadPhysicalSecondaryAtStart
                    ? "已请求附加虚拟屏，但系统未枚举到新增显示器（物理副屏保持不变）。"
                    : "已请求虚拟显示器，但系统仍未枚举到扩展屏（可打开「设置 → 系统 → 显示」检查）。" + InstallHint);
        }
        finally
        {
            DisplayTopologyGuard.RestoreCursor(cursor);
            EdgeCrossSuppress.SuppressFor();
        }
    }

    /// <summary>Ensure 失败：若已 Mark/建屏，撤 VDD 并按软方案决定是否 /internal 收回仅电脑屏幕。</summary>
    private async Task CollapseFailedEnsureAsync(CancellationToken ct)
    {
        try
        {
            var touched = DisplayTopologyDirty.IsMarked || _createdVirtual || _manageVirtualCount;
            if (!touched)
                return;

            MttVddEnvironment.TrySetXmlMonitorCount(0);
            try
            {
                await MttVddPipeClient.SetDisplayCountAsync(0, ct).ConfigureAwait(false);
            }
            catch { /* ignore */ }

            await DisplayTopologyGuard.FinalizeAfterExtendStopAsync(
                    usedVirtualDriver: true,
                    ct: ct,
                    preservePhysicalSecondary: HadPhysicalSecondaryAtStart)
                .ConfigureAwait(false);
        }
        catch { /* ignore */ }
        finally
        {
            _createdVirtual = false;
            _manageVirtualCount = false;
            _target = null;
        }
    }

    private static HashSet<string> SnapshotSecondaryKeys()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in DisplayMonitorEnum.GetAll())
        {
            if (m.IsPrimary) continue;
            set.Add(m.CaptureKey);
        }

        return set;
    }

    public async ValueTask DisposeAsync()
    {
        var created = _createdVirtual;
        var managed = _manageVirtualCount;
        _createdVirtual = false;
        _manageVirtualCount = false;
        _target = null;
        if (!created && !managed)
            return;

        if (created)
        {
            // 只撤掉本会话新建的虚拟屏；不碰物理副屏
            MttVddEnvironment.TrySetXmlMonitorCount(0);
            try
            {
                await MttVddPipeClient.SetDisplayCountAsync(0).ConfigureAwait(false);
                for (var i = 0; i < 15; i++)
                    await Task.Delay(100).ConfigureAwait(false);
            }
            catch { /* ignore */ }
        }

        try
        {
            await Task.Delay(500).ConfigureAwait(false);
            await MttVddInstaller.TryEnsureConsoleAsync(waitAttempts: 14, delayMs: 700)
                .ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }
}
