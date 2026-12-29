using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace FlyScreen.Services.Network.Wol;

/// <summary>一项唤醒能力检查结果。</summary>
public sealed record WolCheckItem(
    string Title,
    bool Ok,
    string Detail,
    bool Fixable,
    string? Guide = null,
    bool AlwaysShowGuide = false);

/// <summary>本机唤醒能力体检报告。</summary>
public sealed class WolCheckReport
{
    public List<WolCheckItem> Items { get; } = [];

    public bool AllOk => Items.Count > 0 && Items.All(i => i.Ok);

    /// <summary>有可自动修复项（网卡/快速启动），BIOS、插网线等只能提示用户手改。</summary>
    public bool HasFixable => Items.Any(i => !i.Ok && i.Fixable);

    /// <summary>
    /// 生成帮助页报告。
    /// <paramref name="afterRepair"/> 为 true 时，自动修复后仍失败的项也附上手工步骤。
    /// </summary>
    public string FormatText(bool afterRepair = false)
        => ToReport(afterRepair).ToPlainText();

    /// <summary>生成通用富文本报告，供帮助页按标题/状态/颜色渲染。</summary>
    public Report.ReportDocument ToReport(bool afterRepair = false)
    {
        var doc = new Report.ReportDocument();
        doc.AddTitle(Helpers.Localization.Loc.T("Help.Wol.ReportTitle"));
        var passed = Items.Count(i => i.Ok);
        var failed = Items.Count - passed;
        if (AllOk)
        {
            doc.AddStatus(Helpers.Localization.Loc.T("Help.Wol.ResultPass"), Report.ReportTone.Ok);
            doc.AddStatus(Helpers.Localization.Loc.T("Help.Wol.StatusReady"), Report.ReportTone.Ok);
        }
        else
        {
            doc.AddStatus(Helpers.Localization.Loc.T("Help.Wol.ResultFail"), Report.ReportTone.Fail);
            doc.AddStatus(
                HasFixable && !afterRepair
                    ? Helpers.Localization.Loc.T("Help.Wol.StatusFixable")
                    : Helpers.Localization.Loc.T("Help.Wol.StatusManual"),
                HasFixable && !afterRepair ? Report.ReportTone.Warn : Report.ReportTone.Fail);
        }

        doc.AddMeta(Helpers.Localization.Loc.T("Help.Wol.CountLine", passed, failed));
        doc.AddBlank();
        doc.AddParagraph(Helpers.Localization.Loc.T("Help.Wol.Layers"));
        doc.AddBlank();
        foreach (var item in Items)
        {
            var mark = item.AlwaysShowGuide ? "●" : item.Ok ? "✔" : "✘";
            var tone = item.AlwaysShowGuide
                ? Report.ReportTone.Note
                : item.Ok ? Report.ReportTone.Ok : Report.ReportTone.Fail;
            doc.AddItem(mark, item.Title, item.Detail, tone);
            if (!ShouldShowGuide(item, afterRepair)) continue;
            doc.AddGuide(Helpers.Localization.Loc.T("Help.Wol.HowTo"));
            doc.AddGuide(item.Guide);
            doc.AddBlank();
        }

        doc.AddParagraph(AllOk
            ? Helpers.Localization.Loc.T("Help.Wol.AllOk")
            : afterRepair || !HasFixable
                ? Helpers.Localization.Loc.T("Help.Wol.NeedManual")
                : Helpers.Localization.Loc.T("Help.Wol.HasProblem"));
        return doc;
    }

    private static bool ShouldShowGuide(WolCheckItem item, bool afterRepair)
    {
        if (string.IsNullOrWhiteSpace(item.Guide)) return false;
        if (item.AlwaysShowGuide) return true;
        if (item.Ok) return false;
        return !item.Fixable || afterRepair;
    }
}

/// <summary>一次修复的结果（含需要用户手改的 BIOS 项提示）。</summary>
public sealed record WolRepairResult(bool Ran, string Message);

/// <summary>
/// 本机 WOL 自检与修复：Windows 检查有线网卡连接、魔术包/模式/关机唤醒、设备武装、快速启动；
/// Linux / macOS 走 <see cref="WakeOnLanHelper"/> 读网卡层开关。
/// BIOS 与插网线只能引导用户手改。Windows 修复用提权 PowerShell，不重启应用。
/// </summary>
public static class WolSelfCheck
{
    public static string RepairLogPath =>
        Path.Combine(FlyScreenDataPaths.Root, "Logs", "wol-fix.log");

    /// <summary>
    /// 本机有线网卡 MAC（规范化 AA-BB-…）。用于向其他设备宣告「可唤醒」。
    /// 网线暂时没插也要带上：睡眠/关机后对端只能靠这份缓存发包。
    /// 不宣告无线 MAC——绝大多数无线网卡不能远程唤醒。
    /// </summary>
    public static List<string> LocalPhysicalMacs()
    {
        var wired = new List<string>();
        try
        {
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsWakeableWiredNic(nic)) continue;
                var raw = nic.GetPhysicalAddress()?.ToString() ?? "";
                if (raw.Length != 12) continue;
                if (raw.All(c => c == '0')) continue;
                var mac = string.Join("-", Enumerable.Range(0, 6)
                    .Select(i => raw.Substring(i * 2, 2).ToUpperInvariant()));
                if (!wired.Contains(mac, StringComparer.OrdinalIgnoreCase))
                    wired.Add(mac);
            }
        }
        catch
        {
            // 取不到就当作未告知，安全侧
        }

        return wired;
    }

    /// <summary>真正能收魔术包的有线网卡。蓝牙 PAN / 虚拟口在 Windows 上也会报成 Ethernet。</summary>
    internal static bool IsWakeableWiredNic(System.Net.NetworkInformation.NetworkInterface nic)
    {
        if (nic.NetworkInterfaceType is not (
                System.Net.NetworkInformation.NetworkInterfaceType.Ethernet or
                System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet))
            return false;
        if (nic.OperationalStatus is System.Net.NetworkInformation.OperationalStatus.Unknown)
            return false;

        var text = nic.Name + " " + nic.Description;
        foreach (var key in NonWakeNicKeywords)
        {
            if (text.Contains(key, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static readonly string[] NonWakeNicKeywords =
    [
        "Bluetooth", "蓝牙", "Virtual", "vEthernet", "Hyper-V", "HyperV",
        "VMware", "VirtualBox", "Docker", "WSL", "WAN Miniport", "Teredo",
        "ISATAP", "Loopback", "Pseudo", "Npcap", "Wi-Fi Direct", "WiFi Direct",
        "Kernel Debug", "TAP-Windows", "TAP Adapter",
        "Tailscale", "ZeroTier", "WireGuard", "OpenVPN", "Hamachi",
        "Oray", "OrayBox", "Pgyer", "PgyVisitor", "蒲公英", "VPN"
    ];

    public static async Task<WolCheckReport> CheckAsync(CancellationToken ct = default)
    {
        var report = new WolCheckReport();
        if (OperatingSystem.IsLinux())
            return await CheckLinuxAsync(report, ct).ConfigureAwait(false);
        if (OperatingSystem.IsMacOS())
            return await CheckMacAsync(report, ct).ConfigureAwait(false);
        if (!OperatingSystem.IsWindows())
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.Platform"), false,
                Helpers.Localization.Loc.T("Help.Wol.UnsupportedOs"), false,
                Helpers.Localization.Loc.T("Help.Wol.Guide.UnsupportedOs")));
            return report;
        }

        await AddMotherboardItemAsync(report, ct).ConfigureAwait(false);

        List<NicSnap> nics;
        try
        {
            nics = await ListPhysicalAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            nics = [];
        }

        var wired = nics.Where(n => n.Wired).ToList();
        var wiredUp = wired.Where(n => n.Up).ToList();
        var checkNics = wiredUp.Count > 0 ? wiredUp : wired;
        var nicLabel = checkNics.Count == 0
            ? ""
            : string.Join("、", checkNics.Select(NicLabel));

        if (wired.Count == 0)
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.NicOnline"), false,
                Helpers.Localization.Loc.T("Help.Wol.NicNoWired"), false,
                Helpers.Localization.Loc.T("Help.Wol.Guide.NicNoWired")));
        }
        else if (wiredUp.Count == 0)
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.NicOnline"), false,
                Helpers.Localization.Loc.T("Help.Wol.NicUnplugged", nicLabel), false,
                Helpers.Localization.Loc.T("Help.Wol.Guide.NicUnplugged", nicLabel)));
        }
        else
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.NicOnline"), true,
                string.Join("、", wiredUp.Select(NicLabel)), false));
        }

        List<NicWolInfo> helperNics = [];
        try
        {
            helperNics = await WakeOnLanHelper.QueryAllNicWolStatusAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // 辅助查询失败时仍走下面的高级属性检查
        }

        // —— 有线网卡是否支持 / 已打开魔术包唤醒 ——
        foreach (var nic in checkNics)
        {
            var info = helperNics.FirstOrDefault(n =>
                string.Equals(n.Name, nic.Name, StringComparison.OrdinalIgnoreCase));
            var value = await ReadAdvancedAsync(nic, "*WakeOnMagicPacket", ct).ConfigureAwait(false);
            var supports = info?.SupportsWol ?? value is not null;
            report.Items.Add(new WolCheckItem(
                $"{Helpers.Localization.Loc.T("Help.Wol.NicSupport")} · {nic.Name}",
                supports,
                supports
                    ? Helpers.Localization.Loc.T("Help.Wol.NicSupportOk")
                    : Helpers.Localization.Loc.T("Help.Wol.NicNoSupport", NicLabel(nic)),
                false,
                supports ? null : Helpers.Localization.Loc.T("Help.Wol.Guide.MagicMissing", NicLabel(nic))));

            var magicOk = value == "1";
            report.Items.Add(new WolCheckItem(
                $"{Helpers.Localization.Loc.T("Help.Wol.MagicPacket")} · {nic.Name}",
                magicOk,
                value switch
                {
                    "1" => Helpers.Localization.Loc.T("Help.Wol.Enabled"),
                    null => Helpers.Localization.Loc.T("Help.Wol.NotSupported"),
                    _ => Helpers.Localization.Loc.T("Help.Wol.Disabled")
                },
                Fixable: value is not null and not "1",
                Guide: magicOk
                    ? null
                    : value is null
                        ? Helpers.Localization.Loc.T("Help.Wol.Guide.MagicMissing", NicLabel(nic))
                        : Helpers.Localization.Loc.T("Help.Wol.Guide.MagicOff", NicLabel(nic))));

            var pattern = await ReadAdvancedAsync(nic, "*WakeOnPattern", ct).ConfigureAwait(false);
            if (pattern is not null and not "1")
            {
                report.Items.Add(new WolCheckItem(
                    $"{Helpers.Localization.Loc.T("Help.Wol.Pattern")} · {nic.Name}",
                    false,
                    Helpers.Localization.Loc.T("Help.Wol.Disabled"),
                    Fixable: true,
                    Guide: Helpers.Localization.Loc.T("Help.Wol.Guide.PatternOff", NicLabel(nic))));
            }

            var s5 = await ReadAdvancedAsync(nic, "S5WakeOnLan", ct).ConfigureAwait(false);
            if (s5 is not null and not "1")
            {
                report.Items.Add(new WolCheckItem(
                    $"{Helpers.Localization.Loc.T("Help.Wol.S5Wake")} · {nic.Name}",
                    false,
                    Helpers.Localization.Loc.T("Help.Wol.Disabled"),
                    Fixable: true,
                    Guide: Helpers.Localization.Loc.T("Help.Wol.Guide.S5Off", NicLabel(nic))));
            }

            var pnp = await ReadPnpCapabilitiesAsync(nic, ct).ConfigureAwait(false);
            var keepPowered = pnp is int bits && (bits & 0x18) == 0x18;
            report.Items.Add(new WolCheckItem(
                $"{Helpers.Localization.Loc.T("Help.Wol.NicStayOn")} · {nic.Name}",
                keepPowered,
                keepPowered
                    ? Helpers.Localization.Loc.T("Help.Wol.NicStayOnOk")
                    : Helpers.Localization.Loc.T("Help.Wol.NicStayOnFail"),
                Fixable: !keepPowered,
                Guide: keepPowered
                    ? null
                    : Helpers.Localization.Loc.T("Help.Wol.Guide.NicStayOn", NicLabel(nic))));
        }

        // —— Windows 允许该设备唤醒（powercfg 列出的是驱动描述名，不是「以太网 / WLAN」） ——
        if (checkNics.Count > 0)
        {
            var armed = await QueryDevicesAsync("wake_armed", ct).ConfigureAwait(false);
            var programmable = await QueryDevicesAsync("wake_programmable", ct).ConfigureAwait(false);
            var anyArmed = checkNics.Any(n => Listed(armed, n));
            var anyProgrammable = checkNics.Any(n => Listed(programmable, n) || Listed(armed, n));
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.WakeArmed"),
                anyArmed,
                anyArmed
                    ? Helpers.Localization.Loc.T("Help.Wol.WakeArmedOk", nicLabel)
                    : anyProgrammable
                        ? Helpers.Localization.Loc.T("Help.Wol.WakeArmedFail", nicLabel)
                        : Helpers.Localization.Loc.T("Help.Wol.WakeArmedUnsupported", nicLabel),
                Fixable: !anyArmed && anyProgrammable,
                Guide: anyArmed
                    ? null
                    : anyProgrammable
                        ? Helpers.Localization.Loc.T("Help.Wol.Guide.WakeArmed", nicLabel)
                        : Helpers.Localization.Loc.T("Help.Wol.Guide.WakeArmedUnsupported", nicLabel)));
        }

        // —— 快速启动（会跳过网卡初始化，是 WOL 最常见的失败原因） ——
        string? fastStartup = null;
        try
        {
            var (_, stdout, _) = await RunPowerShellAsync(
                "(Get-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power' " +
                "-Name HiberbootEnabled -ErrorAction SilentlyContinue).HiberbootEnabled", ct).ConfigureAwait(false);
            var text = stdout.Trim();
            if (text is "0" or "1") fastStartup = text;
        }
        catch
        {
            // ignore
        }

        var fastOk = fastStartup == "0";
        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.FastStartup"),
            fastOk,
            fastStartup switch
            {
                "0" => Helpers.Localization.Loc.T("Help.Wol.FastStartupOff"),
                "1" => Helpers.Localization.Loc.T("Help.Wol.FastStartupOn"),
                _ => Helpers.Localization.Loc.T("Help.Wol.Unknown")
            },
            Fixable: !fastOk,
            Guide: fastOk ? null : Helpers.Localization.Loc.T("Help.Wol.Guide.FastStartup")));

        var board = await WakeOnLanHelper.GetMotherboardInfoAsync(ct).ConfigureAwait(false);
        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.Bios"), true,
            Helpers.Localization.Loc.T("Help.Wol.BiosManual"), false,
            BuildBiosGuide(board),
            AlwaysShowGuide: true));

        return report;
    }

    private static async Task AddMotherboardItemAsync(WolCheckReport report, CancellationToken ct)
    {
        var board = await WakeOnLanHelper.GetMotherboardInfoAsync(ct).ConfigureAwait(false);
        var name = board.DisplayName;
        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.Board"),
            true,
            string.IsNullOrWhiteSpace(name)
                ? Helpers.Localization.Loc.T("Help.Wol.BoardUnknown")
                : name,
            false));
    }

    private static string BuildBiosGuide(MotherboardInfo board)
    {
        var key = WakeOnLanHelper.GuessBiosSetupKey(board);
        var head = string.IsNullOrWhiteSpace(board.DisplayName)
            ? Helpers.Localization.Loc.T("Help.Wol.Guide.BiosBoardUnknown")
            : Helpers.Localization.Loc.T("Help.Wol.Guide.BiosBoard", board.DisplayName, key);
        return head + "\n" + Helpers.Localization.Loc.T("Help.Wol.Guide.Bios");
    }

    private static async Task<WolCheckReport> CheckLinuxAsync(WolCheckReport report, CancellationToken ct)
    {
        await AddMotherboardItemAsync(report, ct).ConfigureAwait(false);
        var nics = await WakeOnLanHelper.QueryAllNicWolStatusAsync(ct).ConfigureAwait(false);
        AddNicLayerItems(report, nics, linux: true);
        var board = await WakeOnLanHelper.GetMotherboardInfoAsync(ct).ConfigureAwait(false);
        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.Bios"), true,
            Helpers.Localization.Loc.T("Help.Wol.BiosManual"), false,
            BuildBiosGuide(board),
            AlwaysShowGuide: true));
        return report;
    }

    private static async Task<WolCheckReport> CheckMacAsync(WolCheckReport report, CancellationToken ct)
    {
        await AddMotherboardItemAsync(report, ct).ConfigureAwait(false);
        var nics = await WakeOnLanHelper.QueryAllNicWolStatusAsync(ct).ConfigureAwait(false);
        AddNicLayerItems(report, nics, linux: false);
        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.MacWake"), true,
            Helpers.Localization.Loc.T("Help.Wol.MacWakeManual"), false,
            Helpers.Localization.Loc.T("Help.Wol.Guide.MacWake"),
            AlwaysShowGuide: true));
        return report;
    }

    private static void AddNicLayerItems(WolCheckReport report, List<NicWolInfo> nics, bool linux)
    {
        var wired = nics.Where(n => n.IsWired).ToList();
        var wiredUp = wired.Where(n => n.IsUp).ToList();
        var check = wiredUp.Count > 0 ? wiredUp : wired;
        var label = check.Count == 0 ? "" : string.Join("、", check.Select(n => n.Label));

        if (wired.Count == 0)
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.NicOnline"), false,
                Helpers.Localization.Loc.T("Help.Wol.NicNoWired"), false,
                Helpers.Localization.Loc.T(linux ? "Help.Wol.Guide.NicNoWired.Linux" : "Help.Wol.Guide.NicNoWired.Mac")));
        }
        else if (wiredUp.Count == 0)
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.NicOnline"), false,
                Helpers.Localization.Loc.T("Help.Wol.NicUnplugged", label), false,
                Helpers.Localization.Loc.T(linux ? "Help.Wol.Guide.NicUnplugged.Linux" : "Help.Wol.Guide.NicUnplugged.Mac", label)));
        }
        else
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.NicOnline"), true,
                string.Join("、", wiredUp.Select(n => n.Label)), false));
        }

        foreach (var nic in check)
        {
            if (!nic.SupportsWol)
            {
                var missingTool = linux && nic.RawStatus.Contains("ethtool-missing", StringComparison.OrdinalIgnoreCase);
                report.Items.Add(new WolCheckItem(
                    $"{Helpers.Localization.Loc.T("Help.Wol.NicSupport")} · {nic.Name}",
                    false,
                    missingTool
                        ? Helpers.Localization.Loc.T("Help.Wol.EthtoolMissing")
                        : Helpers.Localization.Loc.T("Help.Wol.NicNoSupport", nic.Label),
                    false,
                    missingTool
                        ? Helpers.Localization.Loc.T("Help.Wol.Guide.EthtoolMissing")
                        : Helpers.Localization.Loc.T(
                            linux ? "Help.Wol.Guide.NicNoSupport.Linux" : "Help.Wol.Guide.NicNoSupport.Mac",
                            nic.Label)));
                continue;
            }

            report.Items.Add(new WolCheckItem(
                $"{Helpers.Localization.Loc.T("Help.Wol.NicSupport")} · {nic.Name}",
                true,
                Helpers.Localization.Loc.T("Help.Wol.NicSupportOk"),
                false));

            report.Items.Add(new WolCheckItem(
                $"{Helpers.Localization.Loc.T("Help.Wol.MagicPacket")} · {nic.Name}",
                nic.WolEnabled,
                nic.WolEnabled
                    ? Helpers.Localization.Loc.T("Help.Wol.Enabled")
                    : Helpers.Localization.Loc.T("Help.Wol.Disabled"),
                Fixable: !nic.WolEnabled,
                Guide: nic.WolEnabled
                    ? null
                    : Helpers.Localization.Loc.T(
                        linux ? "Help.Wol.Guide.LinuxWolOff" : "Help.Wol.Guide.MacWolOff",
                        nic.Name)));
        }
    }

    /// <summary>
    /// 一键修复：以管理员身份运行脚本，改网卡唤醒属性、武装设备唤醒、关闭快速启动、
    /// 允许网卡在待机时保持供电。返回前等待脚本结束（用户取消 UAC 时立即返回）。
    /// </summary>
    public static async Task<WolRepairResult> RepairAsync(CancellationToken ct = default)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            return await RepairUnixAsync(ct).ConfigureAwait(false);
        if (!OperatingSystem.IsWindows())
            return new WolRepairResult(false, Helpers.Localization.Loc.T("Help.Wol.UnsupportedOs"));

        var script = BuildRepairScript();
        string path;
        try
        {
            path = Path.Combine(Path.GetTempPath(), "flyscreen-wol-fix.ps1");
            File.WriteAllText(path, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex)
        {
            return new WolRepairResult(false, ex.Message);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{path}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            if (proc is null)
                return new WolRepairResult(false, Helpers.Localization.Loc.T("Help.Wol.FixStartFail"));

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            var detail = ReadRepairLog();
            return new WolRepairResult(true, string.IsNullOrWhiteSpace(detail)
                ? Helpers.Localization.Loc.T("Help.Wol.FixDone")
                : detail);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new WolRepairResult(false, Helpers.Localization.Loc.T("Help.Wol.FixCancelled"));
        }
        catch (Exception ex)
        {
            return new WolRepairResult(false, ex.Message);
        }
    }

    private static async Task<WolRepairResult> RepairUnixAsync(CancellationToken ct)
    {
        var result = await WakeOnLanHelper.SetNicWolAsync(null, enable: true, ct).ConfigureAwait(false);
        if (result.Ok)
            return new WolRepairResult(true, Helpers.Localization.Loc.T("Help.Wol.FixDone"));
        if (result.NeedsPrivilege)
        {
            return new WolRepairResult(false, Helpers.Localization.Loc.T(
                OperatingSystem.IsMacOS() ? "Help.Wol.Guide.MacWolOff" : "Help.Wol.Guide.LinuxNeedRoot",
                OperatingSystem.IsMacOS() ? "en0" : "eth0"));
        }

        return new WolRepairResult(false, string.IsNullOrWhiteSpace(result.Message)
            ? Helpers.Localization.Loc.T("Help.Wol.FixStartFail")
            : result.Message);
    }

    public static string? ReadRepairLog()
    {
        try
        {
            if (!File.Exists(RepairLogPath)) return null;
            var text = File.ReadAllText(RepairLogPath);
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static string BuildRepairScript()
    {
        var log = RepairLogPath.Replace("'", "''");
        return $$"""
$ErrorActionPreference = 'Continue'
$log = '{{log}}'
$dir = Split-Path -Parent $log
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
"=== $(Get-Date -Format o) ===" | Out-File -FilePath $log -Encoding utf8
function Log($m) { $m | Out-File -FilePath $log -Append -Encoding utf8 }

$adapters = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object {
  $_.MediaType -eq '802.3' -or [int]$_.InterfaceType -eq 6
})
if ($adapters.Count -eq 0) {
  $adapters = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Up' })
  Log '没有有线网卡，改为处理当前已连接的物理网卡'
}
if ($adapters.Count -eq 0) { Log '没有可处理的物理网卡' }

foreach ($a in $adapters) {
  foreach ($kw in @('*WakeOnMagicPacket','*WakeOnPattern','S5WakeOnLan')) {
    try {
      $prop = Get-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -ErrorAction SilentlyContinue
      if (-not $prop) { continue }
      Set-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -RegistryValue 1 -NoRestart -ErrorAction Stop
      Log "OK  $($a.Name) $kw=1"
    } catch { Log "FAIL $($a.Name) $kw : $($_.Exception.Message)" }
  }
  try {
    Set-NetAdapterPowerManagement -Name $a.Name -WakeOnMagicPacket Enabled -ErrorAction Stop
    Log "OK  $($a.Name) 允许魔术包唤醒"
  } catch { Log "FAIL $($a.Name) 允许魔术包唤醒 : $($_.Exception.Message)" }
  try {
    $class = 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}'
    $guid = [string]$a.InterfaceGuid
    $hit = $false
    Get-ChildItem $class -ErrorAction SilentlyContinue | ForEach-Object {
      $p = Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue
      if (-not $p) { return }
      if ($guid -and [string]$p.NetCfgInstanceId -eq $guid) {
        $cur = 0
        if ($null -ne $p.PnPCapabilities) { $cur = [int]$p.PnPCapabilities }
        $next = $cur -bor 0x18
        Set-ItemProperty -Path $_.PSPath -Name PnPCapabilities -Value $next -Type DWord -ErrorAction Stop
        Log "OK  $($a.Name) 禁止Windows关闭网卡供电 PnPCapabilities=$next"
        $hit = $true
      }
    }
    if (-not $hit) { Log "FAIL $($a.Name) 关闭节能断电 : 找不到网卡注册表项" }
  } catch { Log "FAIL $($a.Name) 关闭节能断电 : $($_.Exception.Message)" }
  $desc = [string]$a.InterfaceDescription
  powercfg.exe -deviceenablewake "$desc" | Out-Null
  if ($LASTEXITCODE -eq 0) { Log "OK  $($a.Name) 允许此设备唤醒计算机 ($desc)" }
  else { Log "FAIL $($a.Name) 允许此设备唤醒计算机 ($desc) exit=$LASTEXITCODE" }
}

try {
  Set-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -Name HiberbootEnabled -Value 0 -Type DWord -ErrorAction Stop
  Log 'OK  快速启动已关闭'
} catch { Log "FAIL 关闭快速启动 : $($_.Exception.Message)" }

Log '提示：请确认有线网卡已插上网线。'
Log '提示：BIOS/UEFI 里的 Wake on LAN / PCIe 断电唤醒需要手动开启；若有 ErP / Deep Sleep 请关闭。'
Log '提到“网卡驱动不支持该设置”表示该网卡本身没有魔术包唤醒能力。'
""";
    }

    private sealed record NicSnap(string Name, string Description, string Status, bool Wired)
    {
        public bool Up => string.Equals(Status, "Up", StringComparison.OrdinalIgnoreCase);
    }

    private static string NicLabel(NicSnap nic)
        => string.IsNullOrWhiteSpace(nic.Description) ||
           string.Equals(nic.Name, nic.Description, StringComparison.OrdinalIgnoreCase)
            ? nic.Name
            : $"{nic.Name}（{nic.Description}）";

    private static bool Listed(string haystack, NicSnap nic)
    {
        if (string.IsNullOrWhiteSpace(haystack)) return false;
        foreach (var line in SplitLines(haystack))
        {
            if (line.Equals(nic.Name, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrWhiteSpace(nic.Description) &&
                line.Equals(nic.Description, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(nic.Description) &&
                line.Contains(nic.Description, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static async Task<List<NicSnap>> ListPhysicalAsync(CancellationToken ct)
    {
        var (_, stdout, _) = await RunPowerShellAsync(
            "Get-NetAdapter -Physical | ForEach-Object { " +
            "[pscustomobject]@{ Name=$_.Name; InterfaceDescription=$_.InterfaceDescription; " +
            "Status=$_.Status.ToString(); MediaType=[string]$_.MediaType; InterfaceType=[int]$_.InterfaceType } } | " +
            "ConvertTo-Json -Compress", ct).ConfigureAwait(false);
        return ParseAdapters(stdout);
    }

    private static List<NicSnap> ParseAdapters(string json)
    {
        var list = new List<NicSnap>();
        json = (json ?? "").Trim();
        if (json.Length == 0) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                    TryAddAdapter(list, el);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                TryAddAdapter(list, doc.RootElement);
            }
        }
        catch
        {
            // 解析失败按没有网卡处理
        }

        return list;
    }

    private static void TryAddAdapter(List<NicSnap> list, JsonElement el)
    {
        var name = ReadJsonString(el, "Name");
        if (string.IsNullOrWhiteSpace(name)) return;
        var desc = ReadJsonString(el, "InterfaceDescription");
        var status = ReadJsonString(el, "Status");
        var media = ReadJsonString(el, "MediaType");
        var ifType = ReadJsonInt(el, "InterfaceType");
        var wired = media.Contains("802.3", StringComparison.OrdinalIgnoreCase) || ifType == 6;
        list.Add(new NicSnap(name, desc, status, wired));
    }

    private static string ReadJsonString(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return "";
        return p.ValueKind switch
        {
            JsonValueKind.String => p.GetString() ?? "",
            JsonValueKind.Number => p.ToString(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            _ => p.ToString()
        };
    }

    private static int ReadJsonInt(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n)) return n;
        return int.TryParse(p.ToString(), out n) ? n : 0;
    }

    private static async Task<string> QueryDevicesAsync(string query, CancellationToken ct)
    {
        try
        {
            var (_, stdout, _) = await RunPowerShellAsync($"powercfg.exe -devicequery {query}", ct)
                .ConfigureAwait(false);
            return stdout;
        }
        catch
        {
            return "";
        }
    }

    /// <summary>读网卡 PnPCapabilities。0x18 表示不允许 Windows 为节能关闭该设备。</summary>
    private static async Task<int?> ReadPnpCapabilitiesAsync(NicSnap nic, CancellationToken ct)
    {
        try
        {
            var desc = nic.Description.Replace("'", "''");
            var (_, stdout, _) = await RunPowerShellAsync(
                "$class = 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e972-e325-11ce-bfc1-08002be10318}'; " +
                "$adapter = Get-NetAdapter -Physical -ErrorAction SilentlyContinue | " +
                "Where-Object { $_.InterfaceDescription -eq '" + desc + "' } | Select-Object -First 1; " +
                "if (-not $adapter) { return }; " +
                "$guid = [string]$adapter.InterfaceGuid; " +
                "foreach ($key in Get-ChildItem $class -ErrorAction SilentlyContinue) { " +
                "$p = Get-ItemProperty $key.PSPath -ErrorAction SilentlyContinue; " +
                "if ($p -and [string]$p.NetCfgInstanceId -eq $guid) { " +
                "if ($null -eq $p.PnPCapabilities) { '0' } else { [string][int]$p.PnPCapabilities }; return } }",
                ct).ConfigureAwait(false);
            var text = stdout.Trim();
            return int.TryParse(text, out var value) ? value : 0;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> ReadAdvancedAsync(NicSnap nic, string keyword, CancellationToken ct)
    {
        try
        {
            var name = nic.Name.Replace("'", "''");
            var desc = nic.Description.Replace("'", "''");
            var kw = keyword.Replace("'", "''");
            var (_, stdout, _) = await RunPowerShellAsync(
                "$adapter = Get-NetAdapter -Name '" + name + "' -ErrorAction SilentlyContinue; " +
                "if (-not $adapter -and '" + desc + "') { " +
                "$adapter = Get-NetAdapter -Physical -ErrorAction SilentlyContinue | " +
                "Where-Object { $_.InterfaceDescription -eq '" + desc + "' } | Select-Object -First 1 }; " +
                "if (-not $adapter) { return }; " +
                "$prop = Get-NetAdapterAdvancedProperty -Name $adapter.Name -RegistryKeyword '" + kw + "' " +
                "-ErrorAction SilentlyContinue | Select-Object -First 1; " +
                "if (-not $prop) { return }; " +
                "$v = $prop.RegistryValue; " +
                "if ($v -is [System.Array]) { $v = @($v)[0] }; " +
                "[string]$v", ct).ConfigureAwait(false);
            var text = stdout.Trim();
            if (text.Length == 0) return null;
            if (text.StartsWith('{') && text.EndsWith('}') && text.Length > 2)
                text = text[1..^1].Trim();
            return text.Length == 0 ? null : text;
        }
        catch
        {
            return null;
        }
    }

    private static List<string> SplitLines(string text)
        => (text ?? "")
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 0)
            .ToList();

    private static async Task<(int Code, string StdOut, string StdErr)> RunPowerShellAsync(
        string command,
        CancellationToken ct)
    {
        var wrapped =
            "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false; " +
            "$OutputEncoding = [Console]::OutputEncoding; " +
            command;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped));
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("powershell 启动失败");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }
}
