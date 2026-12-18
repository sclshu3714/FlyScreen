using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace FlyScreen.Services.Network.Wol;

/// <summary>一项唤醒能力检查结果。</summary>
public sealed record WolCheckItem(string Title, bool Ok, string Detail, bool Fixable);

/// <summary>本机唤醒能力体检报告。</summary>
public sealed class WolCheckReport
{
    public List<WolCheckItem> Items { get; } = [];

    public bool AllOk => Items.Count > 0 && Items.All(i => i.Ok);

    /// <summary>有可自动修复项（网卡/快速启动），BIOS 项只能提示用户手改。</summary>
    public bool HasFixable => Items.Any(i => !i.Ok && i.Fixable);

    public string FormatText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Helpers.Localization.Loc.T("Help.Wol.ReportTitle"));
        sb.AppendLine();
        foreach (var item in Items)
            sb.AppendLine($"{(item.Ok ? "✔" : "✘")} {item.Title}：{item.Detail}");
        sb.AppendLine();
        sb.AppendLine(AllOk
            ? Helpers.Localization.Loc.T("Help.Wol.AllOk")
            : Helpers.Localization.Loc.T("Help.Wol.HasProblem"));
        return sb.ToString();
    }
}

/// <summary>一次修复的结果（含需要用户手改的 BIOS 项提示）。</summary>
public sealed record WolRepairResult(bool Ran, string Message);

/// <summary>
/// 本机 WOL 自检与修复（仅 Windows 有效）：
/// 网卡 WakeOnMagicPacket/WakeOnPattern、设备唤醒武装、快速启动、网卡节能断电。
/// 修复需要管理员权限，用「以管理员运行一次 PowerShell 脚本」完成，不重启应用。
/// </summary>
public static class WolSelfCheck
{
    public static string RepairLogPath =>
        Path.Combine(FlyScreenDataPaths.Root, "Logs", "wol-fix.log");

    /// <summary>
    /// 本机已连接物理网卡的 MAC（规范化 AA-BB-…）。用于向其他设备宣告「可唤醒」。
    /// 取不到（虚拟网卡 / 移动端无权限）时返回空列表，对端就不给可用唤醒入口。
    /// </summary>
    public static List<string> LocalPhysicalMacs()
    {
        var list = new List<string>();
        try
        {
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType is not (
                        System.Net.NetworkInformation.NetworkInterfaceType.Ethernet or
                        System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211 or
                        System.Net.NetworkInformation.NetworkInterfaceType.GigabitEthernet))
                    continue;
                var raw = nic.GetPhysicalAddress()?.ToString() ?? "";
                if (raw.Length != 12) continue;
                if (raw.All(c => c == '0')) continue;
                var mac = string.Join("-", Enumerable.Range(0, 6)
                    .Select(i => raw.Substring(i * 2, 2).ToUpperInvariant()));
                if (!list.Contains(mac, StringComparer.OrdinalIgnoreCase))
                    list.Add(mac);
            }
        }
        catch
        {
            // 取不到就当作未告知，安全侧
        }

        return list;
    }

    public static async Task<WolCheckReport> CheckAsync(CancellationToken ct = default)
    {
        var report = new WolCheckReport();
        if (!OperatingSystem.IsWindows())
        {
            report.Items.Add(new WolCheckItem(
                Helpers.Localization.Loc.T("Help.Wol.Platform"), false,
                Helpers.Localization.Loc.T("Help.Wol.WindowsOnly"), false));
            return report;
        }

        List<string> upNics;
        try
        {
            var (_, stdout, _) = await RunPowerShellAsync(
                "Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' } | " +
                "Select-Object -ExpandProperty Name", ct).ConfigureAwait(false);
            upNics = SplitLines(stdout);
        }
        catch
        {
            upNics = [];
        }

        report.Items.Add(upNics.Count > 0
            ? new WolCheckItem(Helpers.Localization.Loc.T("Help.Wol.NicOnline"), true,
                string.Join("、", upNics), false)
            : new WolCheckItem(Helpers.Localization.Loc.T("Help.Wol.NicOnline"), false,
                Helpers.Localization.Loc.T("Help.Wol.NicOnlineFail"), false));

        // —— 每块在连网卡的魔术包唤醒 ——
        foreach (var nic in upNics)
        {
            var value = await ReadAdvancedAsync(nic, "*WakeOnMagicPacket", ct).ConfigureAwait(false);
            report.Items.Add(new WolCheckItem(
                $"{Helpers.Localization.Loc.T("Help.Wol.MagicPacket")} · {nic}",
                value == "1",
                value switch
                {
                    "1" => Helpers.Localization.Loc.T("Help.Wol.Enabled"),
                    null => Helpers.Localization.Loc.T("Help.Wol.NotSupported"),
                    _ => Helpers.Localization.Loc.T("Help.Wol.Disabled")
                },
                Fixable: value is not null and not "1"));

            var pattern = await ReadAdvancedAsync(nic, "*WakeOnPattern", ct).ConfigureAwait(false);
            if (pattern is not null and not "1")
            {
                report.Items.Add(new WolCheckItem(
                    $"{Helpers.Localization.Loc.T("Help.Wol.Pattern")} · {nic}",
                    false,
                    Helpers.Localization.Loc.T("Help.Wol.Disabled"),
                    Fixable: true));
            }
        }

        // —— Windows 允许该设备唤醒 ——
        var armed = "";
        try
        {
            var (_, stdout, _) = await RunPowerShellAsync("powercfg.exe -devicequery wake_armed", ct)
                .ConfigureAwait(false);
            armed = stdout;
        }
        catch
        {
            // 读取失败按未武装处理
        }

        var anyArmed = upNics.Any(n => armed.Contains(n, StringComparison.OrdinalIgnoreCase));
        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.WakeArmed"),
            anyArmed,
            anyArmed
                ? Helpers.Localization.Loc.T("Help.Wol.Enabled")
                : Helpers.Localization.Loc.T("Help.Wol.WakeArmedFail"),
            Fixable: !anyArmed));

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

        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.FastStartup"),
            fastStartup == "0",
            fastStartup switch
            {
                "0" => Helpers.Localization.Loc.T("Help.Wol.FastStartupOff"),
                "1" => Helpers.Localization.Loc.T("Help.Wol.FastStartupOn"),
                _ => Helpers.Localization.Loc.T("Help.Wol.Unknown")
            },
            Fixable: fastStartup != "0"));

        report.Items.Add(new WolCheckItem(
            Helpers.Localization.Loc.T("Help.Wol.Bios"), true,
            Helpers.Localization.Loc.T("Help.Wol.BiosManual"), false));

        return report;
    }

    /// <summary>
    /// 一键修复：以管理员身份运行脚本，改网卡唤醒属性、武装设备唤醒、关闭快速启动、
    /// 允许网卡在待机时保持供电。返回前等待脚本结束（用户取消 UAC 时立即返回）。
    /// </summary>
    public static async Task<WolRepairResult> RepairAsync(CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            return new WolRepairResult(false, Helpers.Localization.Loc.T("Help.Wol.WindowsOnly"));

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

$adapters = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Up' })
if ($adapters.Count -eq 0) { Log '没有已连接的物理网卡' }

foreach ($a in $adapters) {
  foreach ($kw in @('*WakeOnMagicPacket','*WakeOnPattern')) {
    try {
      Set-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -RegistryValue 1 -NoRestart -ErrorAction Stop
      Log "OK  $($a.Name) $kw=1"
    } catch { Log "FAIL $($a.Name) $kw : $($_.Exception.Message)" }
  }
  try {
    Set-NetAdapterPowerManagement -Name $a.Name -WakeOnMagicPacket Enabled -ErrorAction Stop
    Log "OK  $($a.Name) 允许魔术包唤醒"
  } catch { Log "FAIL $($a.Name) 允许魔术包唤醒 : $($_.Exception.Message)" }
  try {
    Set-NetAdapterPowerManagement -Name $a.Name -AllowComputerToTurnOffDevice Disabled -ErrorAction Stop
    Log "OK  $($a.Name) 关闭节能断电"
  } catch { Log "FAIL $($a.Name) 关闭节能断电 : $($_.Exception.Message)" }
  try {
    powercfg.exe -deviceenablewake "$($a.InterfaceDescription)" | Out-Null
    Log "OK  $($a.Name) 允许此设备唤醒计算机"
  } catch { Log "FAIL $($a.Name) 允许此设备唤醒计算机 : $($_.Exception.Message)" }
}

try {
  Set-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -Name HiberbootEnabled -Value 0 -Type DWord -ErrorAction Stop
  Log 'OK  快速启动已关闭'
} catch { Log "FAIL 关闭快速启动 : $($_.Exception.Message)" }

Log '提示：BIOS/UEFI 里的 Wake on LAN / PCIe 断电唤醒需要手动开启。'
Log '提到“网卡驱动不支持该设置”表示该网卡本身没有魔术包唤醒能力。'
""";
    }

    private static async Task<string?> ReadAdvancedAsync(string nic, string keyword, CancellationToken ct)
    {
        try
        {
            var (_, stdout, _) = await RunPowerShellAsync(
                $"(Get-NetAdapterAdvancedProperty -Name '{nic.Replace("'", "''")}' " +
                $"-RegistryKeyword '{keyword}' -ErrorAction SilentlyContinue | " +
                "Select-Object -First 1 -ExpandProperty RegistryValue)", ct).ConfigureAwait(false);
            var text = stdout.Trim();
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
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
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
