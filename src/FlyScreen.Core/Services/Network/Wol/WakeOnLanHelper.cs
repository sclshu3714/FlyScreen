using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;

namespace FlyScreen.Services.Network.Wol;

/// <summary>主板 / 整机标识。程序读得到型号，读不到、也改不了 BIOS 里的网络唤醒开关。</summary>
public sealed class MotherboardInfo
{
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? SerialNumber { get; set; }
    public string? SystemManufacturer { get; set; }
    public string? SystemModel { get; set; }

    public string DisplayName
    {
        get
        {
            var board = Join(Manufacturer, Model);
            var system = Join(SystemManufacturer, SystemModel);
            if (board.Length == 0) return system;
            if (system.Length == 0 || board.Contains(system, StringComparison.OrdinalIgnoreCase))
                return board;
            return $"{system} / {board}";
        }
    }

    private static string Join(string? a, string? b)
        => string.Join(" ", new[] { a, b }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
}

/// <summary>一块网卡的 WOL 能力与当前开关。</summary>
public sealed class NicWolInfo
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string MacAddress { get; set; } = "";
    public bool IsWired { get; set; }
    public bool IsWireless { get; set; }
    public bool IsUp { get; set; }
    public bool SupportsWol { get; set; }
    public bool WolEnabled { get; set; }
    public string RawStatus { get; set; } = "";

    public string Label
        => string.IsNullOrWhiteSpace(Description) ||
           string.Equals(Name, Description, StringComparison.OrdinalIgnoreCase)
            ? Name
            : $"{Name}（{Description}）";
}

/// <summary>一次设置 WOL 的结果。NeedsPrivilege 表示要管理员 / root。</summary>
public sealed record WolSetResult(bool Ok, bool NeedsPrivilege, string Message);

/// <summary>
/// 跨平台 Wake-on-LAN 能力封装：
/// 主板信息、网卡是否支持/已开启 WOL、以及按平台打开网卡层开关。
/// 三层控制里代码只能动「网卡驱动」这一层；BIOS 与网线/待机供电必须人工确认。
/// </summary>
public static class WakeOnLanHelper
{
    public static Task<MotherboardInfo> GetMotherboardInfoAsync(CancellationToken ct = default)
        => Task.Run(() => GetMotherboardInfo(), ct);

    public static MotherboardInfo GetMotherboardInfo()
    {
        var info = new MotherboardInfo();
        try
        {
            if (OperatingSystem.IsWindows())
                FillWindowsBoard(info);
            else if (OperatingSystem.IsLinux())
                FillLinuxBoard(info);
            else if (OperatingSystem.IsMacOS())
                FillMacBoard(info);
        }
        catch
        {
            // 读不到就留空，报告里照样提示要进 BIOS
        }

        return info;
    }

    public static Task<List<NicWolInfo>> QueryAllNicWolStatusAsync(CancellationToken ct = default)
        => QueryAllNicWolStatusCoreAsync(ct);

    public static List<NicWolInfo> QueryAllNicWolStatus()
        => QueryAllNicWolStatusAsync().GetAwaiter().GetResult();

    /// <summary>按当前系统打开或关闭网卡层 WOL。成功也不代表 BIOS 已打开。</summary>
    public static Task<WolSetResult> SetNicWolAsync(
        string? nicName,
        bool enable,
        CancellationToken ct = default)
    {
        if (OperatingSystem.IsWindows())
            return SetWindowsNicWolAsync(nicName, enable, ct);
        if (OperatingSystem.IsLinux())
            return SetLinuxNicWolAsync(nicName, enable, ct);
        if (OperatingSystem.IsMacOS())
            return SetMacWolAsync(enable, ct);
        return Task.FromResult(new WolSetResult(false, false, "当前系统不支持设置网络唤醒"));
    }

    public static bool SetLinuxNicWol(string interfaceName, bool enable)
        => SetLinuxNicWolAsync(interfaceName, enable).GetAwaiter().GetResult().Ok;

    public static bool SetWindowsNicWolByPowershell(string nicName, bool enable)
        => SetWindowsNicWolAsync(nicName, enable).GetAwaiter().GetResult().Ok;

    public static bool SetMacWol(bool enable)
        => SetMacWolAsync(enable).GetAwaiter().GetResult().Ok;

    /// <summary>根据厂商给出进 BIOS 的常用按键，便于引导文案带上本机信息。</summary>
    public static string GuessBiosSetupKey(MotherboardInfo? info)
    {
        var text = $"{info?.SystemManufacturer} {info?.Manufacturer} {info?.SystemModel} {info?.Model}";
        if (ContainsAny(text, "LENOVO", "ThinkPad", "ThinkCentre")) return "F1 或 F2";
        if (ContainsAny(text, "DELL", "Alienware")) return "F2";
        if (ContainsAny(text, "HP", "Hewlett", "Compaq")) return "F10，或先按 Esc 再按 F10";
        if (ContainsAny(text, "ASUS", "ASUSTEK")) return "Del 或 F2";
        if (ContainsAny(text, "MSI", "MICRO-STAR")) return "Del";
        if (ContainsAny(text, "GIGABYTE", "GIGA-BYTE")) return "Del";
        if (ContainsAny(text, "ASROCK")) return "F2 或 Del";
        if (ContainsAny(text, "ACER")) return "F2 或 Del";
        if (ContainsAny(text, "APPLE")) return "";
        return "Del / F2 / F10 / Esc（看开机画面底部提示）";
    }

    internal static EthtoolWol ParseEthtool(string output)
    {
        string? supports = null;
        string? wakeOn = null;
        foreach (var raw in (output ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Supports Wake-on:", StringComparison.OrdinalIgnoreCase))
                supports = line.Split(':', 2)[1].Trim();
            else if (line.StartsWith("Wake-on:", StringComparison.OrdinalIgnoreCase))
                wakeOn = line.Split(':', 2)[1].Trim();
        }

        var supportsMagic = !string.IsNullOrWhiteSpace(supports) &&
                            supports.Contains('g', StringComparison.OrdinalIgnoreCase);
        var enabled = !string.IsNullOrWhiteSpace(wakeOn) &&
                      wakeOn.Contains('g', StringComparison.OrdinalIgnoreCase);
        return new EthtoolWol(supportsMagic, enabled, wakeOn ?? supports ?? "");
    }

    internal static bool? ParseMacWomp(string pmsetOutput)
    {
        foreach (var raw in (pmsetOutput ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("womp", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (parts[^1] == "1") return true;
            if (parts[^1] == "0") return false;
        }

        return null;
    }

    internal readonly record struct EthtoolWol(bool SupportsMagic, bool Enabled, string Raw);

    private static async Task<List<NicWolInfo>> QueryAllNicWolStatusCoreAsync(CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
            return await QueryWindowsNicWolAsync(ct).ConfigureAwait(false);
        if (OperatingSystem.IsLinux())
            return await QueryLinuxNicWolAsync(ct).ConfigureAwait(false);
        if (OperatingSystem.IsMacOS())
            return QueryMacNicWol();
        return QueryFallbackNics();
    }

    private static void FillWindowsBoard(MotherboardInfo info)
    {
        var json = RunPowerShell(
            "Get-CimInstance Win32_BaseBoard | Select-Object Manufacturer,Product,SerialNumber | ConvertTo-Json -Compress");
        FillFromJson(info, json, board: true);
        var sys = RunPowerShell(
            "Get-CimInstance Win32_ComputerSystem | Select-Object Manufacturer,Model | ConvertTo-Json -Compress");
        FillFromJson(info, sys, board: false);
    }

    private static void FillLinuxBoard(MotherboardInfo info)
    {
        info.Manufacturer = ReadSysFile("/sys/class/dmi/id/board_vendor")
                            ?? ReadSysFile("/sys/devices/virtual/dmi/id/board_vendor");
        info.Model = ReadSysFile("/sys/class/dmi/id/board_name")
                     ?? ReadSysFile("/sys/devices/virtual/dmi/id/board_name");
        info.SerialNumber = ReadSysFile("/sys/class/dmi/id/board_serial")
                            ?? ReadSysFile("/sys/devices/virtual/dmi/id/board_serial");
        info.SystemManufacturer = ReadSysFile("/sys/class/dmi/id/sys_vendor")
                                  ?? ReadSysFile("/sys/devices/virtual/dmi/id/sys_vendor");
        info.SystemModel = ReadSysFile("/sys/class/dmi/id/product_name")
                           ?? ReadSysFile("/sys/devices/virtual/dmi/id/product_name");
    }

    private static void FillMacBoard(MotherboardInfo info)
    {
        info.Manufacturer = "Apple Inc.";
        info.SystemManufacturer = "Apple Inc.";
        info.Model = RunProcess("sysctl", "-n hw.model")?.Trim();
        info.SystemModel = info.Model;
        var profiler = RunProcess("system_profiler", "SPHardwareDataType", timeoutMs: 4000);
        if (string.IsNullOrWhiteSpace(profiler)) return;
        foreach (var raw in profiler.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Model Identifier:", StringComparison.OrdinalIgnoreCase))
                info.Model = line.Split(':', 2)[1].Trim();
            else if (line.StartsWith("Model Name:", StringComparison.OrdinalIgnoreCase))
                info.SystemModel = line.Split(':', 2)[1].Trim();
        }
    }

    private static void FillFromJson(MotherboardInfo info, string? json, bool board)
    {
        json = json?.Trim();
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var el = doc.RootElement;
            if (el.ValueKind == JsonValueKind.Array && el.GetArrayLength() > 0)
                el = el[0];
            if (el.ValueKind != JsonValueKind.Object) return;
            if (board)
            {
                info.Manufacturer = ReadJson(el, "Manufacturer");
                info.Model = ReadJson(el, "Product");
                info.SerialNumber = ReadJson(el, "SerialNumber");
            }
            else
            {
                info.SystemManufacturer = ReadJson(el, "Manufacturer");
                info.SystemModel = ReadJson(el, "Model");
            }
        }
        catch
        {
            // ignore
        }
    }

    private static async Task<List<NicWolInfo>> QueryWindowsNicWolAsync(CancellationToken ct)
    {
        var json = await RunPowerShellAsync(
            "Get-NetAdapter -Physical | ForEach-Object { " +
            "$magic = Get-NetAdapterAdvancedProperty -Name $_.Name -RegistryKeyword '*WakeOnMagicPacket' -ErrorAction SilentlyContinue | Select-Object -First 1; " +
            "$v = $null; if ($magic) { $v = $magic.RegistryValue; if ($v -is [System.Array]) { $v = @($v)[0] } }; " +
            "[pscustomobject]@{ Name=$_.Name; InterfaceDescription=$_.InterfaceDescription; Status=$_.Status.ToString(); " +
            "MediaType=[string]$_.MediaType; InterfaceType=[int]$_.InterfaceType; MacAddress=$_.MacAddress; " +
            "Magic=$(if ($null -eq $v) { '' } else { [string]$v }) } } | ConvertTo-Json -Compress",
            ct).ConfigureAwait(false);

        var list = new List<NicWolInfo>();
        json = json.Trim();
        if (json.Length == 0) return QueryFallbackNics();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                    TryAddWindowsNic(list, el);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                TryAddWindowsNic(list, doc.RootElement);
            }
        }
        catch
        {
            return QueryFallbackNics();
        }

        return list;
    }

    private static void TryAddWindowsNic(List<NicWolInfo> list, JsonElement el)
    {
        var name = ReadJson(el, "Name");
        if (string.IsNullOrWhiteSpace(name)) return;
        var media = ReadJson(el, "MediaType") ?? "";
        var ifType = ReadJsonInt(el, "InterfaceType");
        var wireless = media.Contains("802.11", StringComparison.OrdinalIgnoreCase) || ifType == 71;
        var wired = !wireless && (media.Contains("802.3", StringComparison.OrdinalIgnoreCase) || ifType == 6);
        var magic = ReadJson(el, "Magic") ?? "";
        if (magic.StartsWith('{') && magic.EndsWith('}') && magic.Length > 2)
            magic = magic[1..^1];
        list.Add(new NicWolInfo
        {
            Name = name,
            Description = ReadJson(el, "InterfaceDescription") ?? "",
            MacAddress = NormalizeMac(ReadJson(el, "MacAddress")),
            IsWired = wired,
            IsWireless = wireless,
            IsUp = string.Equals(ReadJson(el, "Status"), "Up", StringComparison.OrdinalIgnoreCase),
            SupportsWol = wired && magic.Length > 0,
            WolEnabled = wired && magic == "1",
            RawStatus = wireless
                ? "wireless"
                : magic.Length == 0
                    ? "no-magic-packet-switch"
                    : "WakeOnMagicPacket=" + magic
        });
    }

    private static async Task<List<NicWolInfo>> QueryLinuxNicWolAsync(CancellationToken ct)
    {
        var list = new List<NicWolInfo>();
        var root = "/sys/class/net";
        if (!Directory.Exists(root)) return QueryFallbackNics();

        foreach (var dir in Directory.GetDirectories(root))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(dir);
            if (IsIgnoredLinuxNic(name)) continue;
            var wireless = Directory.Exists(Path.Combine(dir, "wireless")) ||
                           Directory.Exists(Path.Combine(dir, "phy80211"));
            var type = ReadSysFile(Path.Combine(dir, "type"));
            var wired = !wireless && type is "1" or null;
            if (!wired && !wireless) continue;

            var item = new NicWolInfo
            {
                Name = name,
                Description = name,
                MacAddress = NormalizeMac(ReadSysFile(Path.Combine(dir, "address"))),
                IsWired = wired,
                IsWireless = wireless,
                IsUp = string.Equals(ReadSysFile(Path.Combine(dir, "operstate")), "up",
                    StringComparison.OrdinalIgnoreCase)
            };

            if (wireless)
            {
                item.SupportsWol = false;
                item.RawStatus = "wireless";
                list.Add(item);
                continue;
            }

            string? ethtool = null;
            try
            {
                ethtool = await RunProcessAsync("ethtool", name, ct).ConfigureAwait(false);
            }
            catch
            {
                ethtool = null;
            }

            if (string.IsNullOrWhiteSpace(ethtool) ||
                ethtool.Contains("process start failed", StringComparison.OrdinalIgnoreCase) ||
                ethtool.Contains("No such file", StringComparison.OrdinalIgnoreCase))
            {
                item.SupportsWol = false;
                item.RawStatus = "ethtool-missing";
            }
            else if (ethtool.Contains("No such device", StringComparison.OrdinalIgnoreCase))
            {
                item.SupportsWol = false;
                item.RawStatus = ethtool.Trim();
            }
            else
            {
                var parsed = ParseEthtool(ethtool);
                item.SupportsWol = parsed.SupportsMagic;
                item.WolEnabled = parsed.Enabled;
                item.RawStatus = string.IsNullOrWhiteSpace(parsed.Raw) ? ethtool.Trim() : parsed.Raw;
            }

            list.Add(item);
        }

        return list.Count > 0 ? list : QueryFallbackNics();
    }

    private static List<NicWolInfo> QueryMacNicWol()
    {
        var womp = ParseMacWomp(RunProcess("pmset", "-g") ?? "");
        var ports = ParseMacHardwarePorts(RunProcess("networksetup", "-listallhardwareports") ?? "");
        if (ports.Count == 0) return QueryFallbackNics();

        foreach (var nic in ports)
        {
            nic.IsUp = IsMacInterfaceUp(nic.Name);
            if (nic.IsWireless)
            {
                nic.SupportsWol = false;
                nic.RawStatus = "wireless";
                continue;
            }

            nic.SupportsWol = nic.IsWired;
            nic.WolEnabled = womp == true;
            nic.RawStatus = womp switch
            {
                true => "womp=1",
                false => "womp=0",
                _ => "womp=unknown"
            };
        }

        return ports;
    }

    internal static List<NicWolInfo> ParseMacHardwarePorts(string text)
    {
        var list = new List<NicWolInfo>();
        NicWolInfo? current = null;
        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Hardware Port:", StringComparison.OrdinalIgnoreCase))
            {
                current = new NicWolInfo { Description = line.Split(':', 2)[1].Trim() };
                var port = current.Description;
                current.IsWireless = ContainsAny(port, "Wi-Fi", "WiFi", "AirPort", "Wireless");
                current.IsWired = !current.IsWireless &&
                                  ContainsAny(port, "Ethernet", "LAN", "Thunderbolt", "USB");
                list.Add(current);
            }
            else if (current != null && line.StartsWith("Device:", StringComparison.OrdinalIgnoreCase))
            {
                current.Name = line.Split(':', 2)[1].Trim();
            }
            else if (current != null && line.StartsWith("Ethernet Address:", StringComparison.OrdinalIgnoreCase))
            {
                current.MacAddress = NormalizeMac(line.Split(':', 2)[1].Trim());
            }
        }

        return list.Where(n => !string.IsNullOrWhiteSpace(n.Name)).ToList();
    }

    private static List<NicWolInfo> QueryFallbackNics()
    {
        var list = new List<NicWolInfo>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback) continue;
                var wireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                var wired = nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet
                    or NetworkInterfaceType.GigabitEthernet;
                if (!wired && !wireless) continue;
                list.Add(new NicWolInfo
                {
                    Name = nic.Name,
                    Description = nic.Description,
                    MacAddress = NormalizeMac(nic.GetPhysicalAddress()?.ToString()),
                    IsWired = wired,
                    IsWireless = wireless,
                    IsUp = nic.OperationalStatus == OperationalStatus.Up,
                    SupportsWol = false,
                    RawStatus = "fallback"
                });
            }
        }
        catch
        {
            // ignore
        }

        return list;
    }

    private static async Task<WolSetResult> SetWindowsNicWolAsync(
        string? nicName,
        bool enable,
        CancellationToken ct = default)
    {
        var flag = enable ? "1" : "0";
        var enabled = enable ? "Enabled" : "Disabled";
        var filter = string.IsNullOrWhiteSpace(nicName)
            ? "$_.MediaType -eq '802.3' -or [int]$_.InterfaceType -eq 6"
            : "$_.Name -eq '" + nicName.Replace("'", "''") + "'";
        var script =
            "$ErrorActionPreference='Stop'; " +
            "$nics = @(Get-NetAdapter -Physical | Where-Object { " + filter + " }); " +
            "if ($nics.Count -eq 0) { throw '找不到要设置的网卡' }; " +
            "foreach ($a in $nics) { " +
            "  foreach ($kw in @('*WakeOnMagicPacket','*WakeOnPattern','S5WakeOnLan')) { " +
            "    $prop = Get-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -ErrorAction SilentlyContinue; " +
            "    if ($prop) { Set-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $kw -RegistryValue " + flag + " -NoRestart } " +
            "  }; " +
            "  try { Set-NetAdapterPowerManagement -Name $a.Name -WakeOnMagicPacket " + enabled + " } catch {}; " +
            (enable
                ? "  powercfg.exe -deviceenablewake $a.InterfaceDescription | Out-Null; "
                : "  powercfg.exe -devicedisablewake $a.InterfaceDescription | Out-Null; ") +
            "}";

        try
        {
            var (code, stdout, stderr) = await RunPowerShellRawAsync(script, ct).ConfigureAwait(false);
            if (code == 0) return new WolSetResult(true, false, stdout.Trim());
            var msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            var need = msg.Contains("Access", StringComparison.OrdinalIgnoreCase) ||
                       msg.Contains("denied", StringComparison.OrdinalIgnoreCase) ||
                       msg.Contains("权限", StringComparison.OrdinalIgnoreCase);
            return new WolSetResult(false, need || !IsWindowsAdmin(), TrimMsg(msg));
        }
        catch (Exception ex)
        {
            return new WolSetResult(false, !IsWindowsAdmin(), ex.Message);
        }
    }

    private static async Task<WolSetResult> SetLinuxNicWolAsync(
        string? interfaceName,
        bool enable,
        CancellationToken ct = default)
    {
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(interfaceName))
        {
            names.Add(interfaceName.Trim());
        }
        else
        {
            var nics = await QueryLinuxNicWolAsync(ct).ConfigureAwait(false);
            names.AddRange(nics.Where(n => n.IsWired).Select(n => n.Name));
        }

        if (names.Count == 0)
            return new WolSetResult(false, false, "没有可设置的有线网卡");

        var mode = enable ? "g" : "d";
        var errors = new List<string>();
        var needRoot = false;
        foreach (var name in names)
        {
            var (code, _, stderr) = await RunProcessRawAsync("ethtool", $"-s {name} wol {mode}", ct)
                .ConfigureAwait(false);
            if (code == 0)
            {
                await TryPersistLinuxWolAsync(name, enable, ct).ConfigureAwait(false);
                continue;
            }

            var msg = string.IsNullOrWhiteSpace(stderr) ? $"ethtool {name} 失败" : stderr.Trim();
            errors.Add(msg);
            if (msg.Contains("permission", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("Operation not permitted", StringComparison.OrdinalIgnoreCase) ||
                GetUnixUid() != 0)
                needRoot = true;
        }

        return errors.Count == 0
            ? new WolSetResult(true, false, "")
            : new WolSetResult(false, needRoot, string.Join("；", errors));
    }

    private static async Task TryPersistLinuxWolAsync(string iface, bool enable, CancellationToken ct)
    {
        try
        {
            var (code, stdout, _) = await RunProcessRawAsync(
                "nmcli", "-t -f NAME,DEVICE connection show --active", ct).ConfigureAwait(false);
            if (code != 0) return;
            foreach (var line in stdout.Replace("\r\n", "\n").Split('\n'))
            {
                var parts = line.Split(':');
                if (parts.Length < 2) continue;
                if (!string.Equals(parts[^1].Trim(), iface, StringComparison.Ordinal)) continue;
                var con = parts[0].Trim();
                if (con.Length == 0) continue;
                var mode = enable ? "magic" : "ignore";
                await RunProcessRawAsync(
                    "nmcli",
                    $"connection modify \"{con.Replace("\"", "\\\"")}\" 802-3-ethernet.wake-on-lan {mode}",
                    ct).ConfigureAwait(false);
            }
        }
        catch
        {
            // 没有 NetworkManager 时只保留本次 ethtool 结果
        }
    }

    private static async Task<WolSetResult> SetMacWolAsync(bool enable, CancellationToken ct = default)
    {
        var (code, stdout, stderr) = await RunProcessRawAsync("pmset", $"-a womp {(enable ? "1" : "0")}", ct)
            .ConfigureAwait(false);
        if (code == 0) return new WolSetResult(true, false, stdout.Trim());
        var msg = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        var need = GetUnixUid() != 0 ||
                   msg.Contains("must be run as root", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("permission", StringComparison.OrdinalIgnoreCase);
        return new WolSetResult(false, need, TrimMsg(msg));
    }

    private static bool IsIgnoredLinuxNic(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name == "lo") return true;
        return name.StartsWith("docker", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("veth", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("br-", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("virbr", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("tun", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("tap", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("wg", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("oray", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("pgy", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMacInterfaceUp(string name)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(n.Id, name, StringComparison.OrdinalIgnoreCase));
            return nic?.OperationalStatus == OperationalStatus.Up;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadSysFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path).Trim();
            return text.Length == 0 ? null : text;
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeMac(string? raw)
    {
        var hex = new string((raw ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 12) return raw?.Trim() ?? "";
        return string.Join("-", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    private static string? ReadJson(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p) || p.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        var text = p.ValueKind == JsonValueKind.String ? p.GetString() : p.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static int ReadJsonInt(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n)) return n;
        return int.TryParse(p.ToString(), out n) ? n : 0;
    }

    private static bool ContainsAny(string text, params string[] keys)
        => keys.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

    private static string TrimMsg(string? text)
    {
        var s = (text ?? "").Trim();
        return s.Length <= 400 ? s : s[..400];
    }

    private static bool IsWindowsAdmin()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static int GetUnixUid()
    {
        if (OperatingSystem.IsWindows()) return -1;
        try
        {
            var text = RunProcess("id", "-u")?.Trim();
            return int.TryParse(text, out var uid) ? uid : -1;
        }
        catch
        {
            return -1;
        }
    }

    private static string RunPowerShell(string command)
        => RunPowerShellAsync(command, CancellationToken.None).GetAwaiter().GetResult();

    private static async Task<string> RunPowerShellAsync(string command, CancellationToken ct)
    {
        var (_, stdout, _) = await RunPowerShellRawAsync(command, ct).ConfigureAwait(false);
        return stdout;
    }

    private static Task<(int Code, string StdOut, string StdErr)> RunPowerShellRawAsync(
        string command,
        CancellationToken ct)
    {
        var wrapped =
            "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false; " +
            "$OutputEncoding = [Console]::OutputEncoding; " +
            command;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(wrapped));
        return RunProcessRawAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            ct);
    }

    private static string? RunProcess(string file, string args, int timeoutMs = 4000)
    {
        try
        {
            var task = RunProcessRawAsync(file, args, CancellationToken.None);
            if (!task.Wait(timeoutMs)) return null;
            return task.Result.StdOut;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string> RunProcessAsync(string file, string args, CancellationToken ct)
    {
        var (_, stdout, stderr) = await RunProcessRawAsync(file, args, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
    }

    private static async Task<(int Code, string StdOut, string StdErr)> RunProcessRawAsync(
        string file,
        string args,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!OperatingSystem.IsWindows())
        {
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
        }
        else if (file.Contains("powershell", StringComparison.OrdinalIgnoreCase))
        {
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
        }

        using var proc = Process.Start(psi);
        if (proc is null) return (-1, "", "process start failed");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }
}
