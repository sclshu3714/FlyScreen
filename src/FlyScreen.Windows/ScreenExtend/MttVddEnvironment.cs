using System.Xml.Linq;
using FlyScreen.Native;
using FlyScreen.Services.Input;
using Microsoft.Win32;

namespace FlyScreen.ScreenExtend;

/// <summary>扩展投影所需第二输出：真副屏或 MTT 虚拟显示驱动。</summary>
public static class MttVddEnvironment
{
    public static bool HasSecondaryMonitor()
        => DisplayMonitorEnum.FindBestExtendTarget() != null;

    public static async Task<bool> IsDriverReadyAsync(CancellationToken ct = default)
    {
        // 新版 Control 常可连接 MTTVirtualDisplayPipe，但 PING 无 PONG；管道可连即视为控制台已运行。
        // 连不上时不必再走 PING（同样会 Connect 超时），否则投影弹窗检测会多等一轮且调试器刷异常。
        return await MttVddPipeClient.IsPipePresentAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 确保至少 1 块虚拟屏出现在「设置 → 系统 → 显示」的扩展拓扑中，
    /// 并把分辨率对齐主屏、关闭硬件光标（避免扩展屏看不见指针）。
    /// </summary>
    public static async Task<bool> EnsureVirtualMonitorVisibleAsync(
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        Services.ScreenExtend.LayoutEdgeSide layoutSide = Services.ScreenExtend.LayoutEdgeSide.Unknown,
        int? secondaryWidth = null,
        int? secondaryHeight = null,
        int? secondaryRefreshHz = null,
        bool forceVirtualDriver = false)
    {
        // 扩展=虚拟新建：即使已有物理副屏也要走 VDD，不能把物理副屏当成「已就绪」
        if (!await IsDriverReadyAsync(ct).ConfigureAwait(false)
            && !(HasSecondaryMonitor() && !forceVirtualDriver))
            return false;

        // 改拓扑前快照主屏，停止投影时恢复
        DisplayTopologyGuard.CaptureIfEmpty();

        var primary = DisplayModeHelper.GetPrimaryInfo();
        var tw = secondaryWidth is > 0 ? secondaryWidth.Value : primary.Width;
        var th = secondaryHeight is > 0 ? secondaryHeight.Value : primary.Height;
        var tr = secondaryRefreshHz is > 0 ? secondaryRefreshHz.Value : primary.RefreshHz;
        progress?.Report($"正在配置虚拟屏 {tw}x{th}（主屏 {primary.Width}x{primary.Height} 不变）…");
        TryAlignVddSettings(tw, th, tr);

        var beforeKeys = SnapshotSecondaryKeys();
        // 仅真物理副屏才算「已有真屏」；残留虚拟屏不算，否则会误禁 /extend 与误禁停投 /internal
        var hadPhysicalSecondary = DisplayMonitorEnum.GetAll()
            .Any(m => !m.IsPrimary && !m.IsVirtual);
        var needCreate = forceVirtualDriver || !hadPhysicalSecondary;
        if (needCreate)
        {
            progress?.Report("正在创建虚拟显示器…");
            try
            {
                await MttVddPipeClient.SetDisplayCountAsync(1, ct).ConfigureAwait(false);
            }
            catch
            {
                // 部分构建无响应；仍继续尝试扩展拓扑
            }

            // SETDISPLAYCOUNT 会重载驱动并弄掉控制台；先把管道拉回
            progress?.Report("正在恢复虚拟显示控制台…");
            await Task.Delay(400, ct).ConfigureAwait(false);
            await MttVddInstaller.TryEnsureConsoleAsync(ct, waitAttempts: 12, delayMs: 600)
                .ConfigureAwait(false);

            // 先等 IDD 自行进桌面。已有物理副屏时禁止 DisplaySwitch /extend，
            // 否则会打断真屏扩展拓扑，并让虚拟屏抢 Win+P 优先级。
            DisplayTopologyDirty.Mark(hadPhysicalSecondary);
            for (var i = 0; i < 16; i++)
            {
                ct.ThrowIfCancellationRequested();
                EdgeCrossSuppress.SuppressFor();
                await Task.Delay(200, ct).ConfigureAwait(false);
                if (IsVirtualTargetReady(beforeKeys, forceVirtualDriver))
                    break;
                if (i is 6 or 12)
                    await MttVddInstaller.TryEnsureConsoleAsync(ct, waitAttempts: 4, delayMs: 400)
                        .ConfigureAwait(false);
            }

            if (!IsVirtualTargetReady(beforeKeys, forceVirtualDriver))
            {
                if (hadPhysicalSecondary)
                {
                    // 多等一轮让 IDD 自挂；绝不 /extend
                    progress?.Report("已有物理副屏，附加虚拟屏中（不改系统扩展）…");
                    for (var i = 0; i < 24; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        EdgeCrossSuppress.SuppressFor();
                        await Task.Delay(250, ct).ConfigureAwait(false);
                        if (IsVirtualTargetReady(beforeKeys, forceVirtualDriver))
                            break;
                        if (i is 8 or 16)
                            await MttVddInstaller.TryEnsureConsoleAsync(ct, waitAttempts: 4, delayMs: 400)
                                .ConfigureAwait(false);
                    }
                }
                else
                {
                    progress?.Report("正在激活虚拟屏到桌面…");
                    var hadCursor = NativeMethods.GetCursorPos(out var cursorBefore);
                    EdgeCrossSuppress.SuppressFor();
                    DisplayProjection.TryApply(Services.ScreenExtend.DisplayProjectionMode.Extend);
                    if (hadCursor)
                    {
                        try { NativeMethods.SetCursorPos(cursorBefore.X, cursorBefore.Y); }
                        catch { /* ignore */ }
                    }
                    EdgeCrossSuppress.SuppressFor();

                    for (var i = 0; i < 24; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        EdgeCrossSuppress.SuppressFor();
                        await Task.Delay(200, ct).ConfigureAwait(false);
                        if (IsVirtualTargetReady(beforeKeys, forceVirtualDriver))
                            break;
                        if (i is 8 or 16)
                            await MttVddInstaller.TryEnsureConsoleAsync(ct, waitAttempts: 4, delayMs: 400)
                                .ConfigureAwait(false);
                    }
                }
            }
        }
        else
        {
            // 非强制且已有副屏：不要再发 SETDISPLAYCOUNT（会重载驱动、弄掉管道）
            await Task.Delay(150, ct).ConfigureAwait(false);
        }

        if (!IsVirtualTargetReady(beforeKeys, forceVirtualDriver))
            return false;

        var created = FindNewSecondary(beforeKeys);
        var targetDevice = created?.DeviceName;
        if (string.IsNullOrWhiteSpace(targetDevice) && !hadPhysicalSecondary)
            targetDevice = DisplayMonitorEnum.FindBestExtendTarget()?.DeviceName;

        var sideHint = layoutSide switch
        {
            Services.ScreenExtend.LayoutEdgeSide.Left => "左侧",
            Services.ScreenExtend.LayoutEdgeSide.Right => "右侧",
            Services.ScreenExtend.LayoutEdgeSide.Top => "上方",
            Services.ScreenExtend.LayoutEdgeSide.Bottom => "下方",
            _ => null
        };
        progress?.Report(sideHint == null
            ? $"正在将虚拟屏模式设为 {tw}x{th}…"
            : $"正在将虚拟屏放到主屏{sideHint}（{tw}x{th}）…");
        // 只改新建虚拟屏，绝不碰物理副屏
        if (!string.IsNullOrWhiteSpace(targetDevice))
            DisplayModeHelper.TrySetSecondaryMode(tw, th, tr, layoutSide, targetDevice);

        return IsVirtualTargetReady(beforeKeys, forceVirtualDriver);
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

    internal static MonitorRect? FindNewSecondary(HashSet<string> beforeKeys)
    {
        MonitorRect? best = null;
        long bestArea = 0;
        foreach (var m in DisplayMonitorEnum.GetAll())
        {
            if (m.IsPrimary) continue;
            if (beforeKeys.Contains(m.CaptureKey)) continue;
            var area = m.Width * (long)m.Height;
            if (best == null || area > bestArea)
            {
                best = m;
                bestArea = area;
            }
        }

        return best;
    }

    private static bool IsVirtualTargetReady(HashSet<string> beforeKeys, bool forceVirtualDriver)
    {
        if (!forceVirtualDriver || beforeKeys.Count == 0)
            return HasSecondaryMonitor();
        return FindNewSecondary(beforeKeys) != null;
    }

    /// <summary>兼容旧调用：副屏对齐主屏分辨率。</summary>
    public static bool TryAlignVddSettingsWithPrimary(DisplayModeHelper.PrimaryDisplayInfo? primary = null)
    {
        primary ??= DisplayModeHelper.GetPrimaryInfo();
        return TryAlignVddSettings(primary.Value.Width, primary.Value.Height, primary.Value.RefreshHz);
    }

    /// <summary>
    /// 写入 vdd_settings：count≥1、指定分辨率置顶、关闭 HardwareCursor（软件光标，扩展屏可见指针）。
    /// </summary>
    public static bool TryAlignVddSettings(int width, int height, int refreshHz)
    {
        if (width <= 0) width = 1920;
        if (height <= 0) height = 1080;
        if (refreshHz <= 0) refreshHz = 60;
        try
        {
            var path = ResolveVddSettingsPath();
            if (path == null || !File.Exists(path)) return false;
            var doc = XDocument.Load(path);
            if (doc.Root == null) return false;

            var monitors = doc.Root.Element("monitors") ?? new XElement("monitors");
            if (monitors.Parent == null) doc.Root.Add(monitors);
            var countNode = monitors.Element("count") ?? new XElement("count", "1");
            if (countNode.Parent == null) monitors.Add(countNode);
            if (!int.TryParse(countNode.Value, out var c) || c < 1)
                countNode.Value = "1";

            var options = doc.Root.Element("options") ?? new XElement("options");
            if (options.Parent == null) doc.Root.Add(options);
            var hw = options.Element("HardwareCursor") ?? new XElement("HardwareCursor", "false");
            if (hw.Parent == null) options.Add(hw);
            // IDD 硬件光标在扩展虚拟屏上经常不可见；改用软件光标
            hw.Value = "false";

            var resolutions = doc.Root.Element("resolutions") ?? new XElement("resolutions");
            if (resolutions.Parent == null) doc.Root.Add(resolutions);

            // 去掉同尺寸旧项，再把目标分辨率插到最前（驱动优先用列表首项）
            foreach (var old in resolutions.Elements("resolution").ToList())
            {
                var w = (string?)old.Element("width");
                var h = (string?)old.Element("height");
                if (w == width.ToString() && h == height.ToString())
                    old.Remove();
            }

            var preferred = new XElement("resolution",
                new XElement("width", width),
                new XElement("height", height),
                new XElement("refresh_rate", Math.Clamp(refreshHz, 30, 244)));
            resolutions.AddFirst(preferred);

            doc.Save(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>写入 VDD 设置里的 monitors/count（路径来自注册表或官方默认 C:\VirtualDisplayDriver）。</summary>
    public static bool TrySetXmlMonitorCount(int count)
    {
        count = Math.Clamp(count, 0, 8);
        try
        {
            var path = ResolveVddSettingsPath();
            if (path == null || !File.Exists(path)) return false;
            var doc = XDocument.Load(path);
            var node = doc.Root?.Element("monitors")?.Element("count");
            if (node == null)
            {
                var monitors = doc.Root?.Element("monitors");
                if (monitors == null)
                {
                    if (doc.Root == null) return false;
                    monitors = new XElement("monitors");
                    doc.Root.Add(monitors);
                }

                monitors.Add(new XElement("count", count.ToString()));
            }
            else
            {
                node.Value = count.ToString();
            }

            doc.Save(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveVddSettingsPath()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\MikeTheTech\VirtualDisplayDriver");
            var basePath = key?.GetValue("VDDPATH") as string;
            if (!string.IsNullOrWhiteSpace(basePath))
            {
                var p = Path.Combine(basePath.Trim(), "vdd_settings.xml");
                if (File.Exists(p)) return p;
            }
        }
        catch { /* ignore */ }

        var fallback = @"C:\VirtualDisplayDriver\vdd_settings.xml";
        return File.Exists(fallback) ? fallback : null;
    }

    /// <summary>注册表/常见目录是否能看到 Virtual Display Driver 产品（不等于管道已就绪）。</summary>
    public static bool IsProductInstalled()
    {
        try
        {
            string[] roots =
            [
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            ];
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var root in roots)
                {
                    using var key = hive.OpenSubKey(root);
                    if (key == null) continue;
                    foreach (var name in key.GetSubKeyNames())
                    {
                        using var sub = key.OpenSubKey(name);
                        var display = (sub?.GetValue("DisplayName") as string) ?? "";
                        if (LooksLikeVddProduct(display))
                            return true;
                    }
                }
            }

            foreach (var pf in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                     })
            {
                if (string.IsNullOrWhiteSpace(pf) || !Directory.Exists(pf)) continue;
                foreach (var dir in Directory.EnumerateDirectories(pf))
                {
                    if (LooksLikeVddProduct(Path.GetFileName(dir)))
                        return true;
                }
            }
        }
        catch
        {
            // ignore
        }

        return false;
    }

    private static bool LooksLikeVddProduct(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return false;
        var n = displayName.ToLowerInvariant();
        return n.Contains("virtual display", StringComparison.Ordinal)
               || n.Contains("virtual-display", StringComparison.Ordinal)
               || n.Contains("mttvdd", StringComparison.Ordinal)
               || n.Contains("mtt vdd", StringComparison.Ordinal)
               || (n.Contains("vdd") && n.Contains("virtual"));
    }

    /// <summary>
    /// 扩展模式「安装态」是否就绪：只查真副屏 / 驱动是否已装 / 控制台或离线包是否存在。
    /// 不探测、不拉起命名管道（通道在「开始投影」时创建，停止投影时关闭）。
    /// 禁止改显示拓扑。
    /// </summary>
    public static Task<(bool Ready, string Detail)> CheckExtendReadyAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(CheckExtendInstallReady());
    }

    /// <inheritdoc cref="CheckExtendReadyAsync"/>
    public static (bool Ready, string Detail) CheckExtendInstallReady()
    {
        // 扩展=虚拟新建：物理副屏不能充当「扩展已就绪」
        MttVddInstaller.EnsureOfflineMaterialized();
        var product = IsProductInstalled();
        var control = MttVddInstaller.HasAnyControlExecutable()
                      || MttVddInstaller.HasInstalledControlExecutable();
        var setup = MttVddInstaller.FindOfflineSetupExecutables().Any();
        var competing = MttVddInstaller.DetectCompetingVirtualDisplayHint();

        if (product && control)
            return (true, "虚拟显示驱动与控制台已安装（开始投影时再创建通道）");

        if (product && !control)
        {
            return (false,
                "已安装 Virtual Display Driver，但缺少控制台程序。请点「自动修复环境」展开内置离线包，或手动放入 %AppData%\\FlyScreen\\VddOffline\\VDDControl*.exe"
                + competing);
        }

        if (setup || control)
        {
            return (false,
                "未安装 Virtual Display Driver。可点「自动修复环境」安装（优先离线包，其次 winget）"
                + competing);
        }

        return (false,
            "未安装虚拟显示驱动（MTT VDD），也缺少离线安装包。扩展需虚拟屏；物理屏请用复制。可点「自动修复环境」尝试安装"
            + competing);
    }

    /// <summary>供目标下拉：本机副屏条目。</summary>
    public static IReadOnlyList<(string Id, string Label)> ListLocalSecondaryLabels()
    {
        var all = DisplayMonitorEnum.GetAll().Where(m => !m.IsPrimary).ToList();
        var list = new List<(string, string)>();
        for (var i = 0; i < all.Count; i++)
        {
            var m = all[i];
            var id = $"local-sec-{i}:{m.Left},{m.Top},{m.Width}x{m.Height}";
            list.Add((id, $"本机副屏 {m.Width}x{m.Height}"));
        }

        return list;
    }
}
