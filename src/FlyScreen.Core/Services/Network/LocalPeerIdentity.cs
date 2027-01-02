using System.Runtime.InteropServices;

namespace FlyScreen.Services.Network;

/// <summary>
/// 本机在握手中宣告的平台 / 形态 / 能力。各 App 可覆盖 Caps（例如 Mac 权限未授予时去掉 CaptureInput）。
/// </summary>
public static class LocalPeerIdentity
{
    private static string[]? _capsOverride;
    private static string[]? _extraCaps;
    private static string[]? _featureCaps;
    private static string? _machineNameOverride;
    private static string? _resolvedMachineName;
    private static Func<string?>? _machineNameResolver;
    private static string? _deviceId;

    public static string Platform { get; private set; } = DetectPlatform();
    public static string DeviceClass { get; private set; } = PeerDeviceClass.Desktop;
    public static int ProtocolVersion { get; } = 2;

    /// <summary>
    /// 对端可见的本机名。WSL 下 Environment.MachineName 常等于 Windows 主机名，
    /// 会导致发现包被双方当作「自己」丢弃，故自动加发行版后缀。
    /// Android 上 Environment.MachineName 常为 localhost，需通过 SetMachineNameResolver 注入设备名。
    /// </summary>
    public static string MachineName =>
        _machineNameOverride
        ?? _resolvedMachineName
        ?? (_resolvedMachineName = ResolveMachineName());

    /// <summary>无效本机名（如 Android 的 localhost），不可用于发现/槽位身份。空串不算（空位另判）。</summary>
    public static bool IsBogusMachineName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.Trim();
        return n.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || n.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
               || n.Equals("::1", StringComparison.OrdinalIgnoreCase)
               || n.Equals("(none)", StringComparison.OrdinalIgnoreCase)
               || n.Equals("unknown", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>平台注入友好设备名（Android 型号/蓝牙名等）。在 Load 设置前调用。</summary>
    public static void SetMachineNameResolver(Func<string?>? resolver)
    {
        _machineNameResolver = resolver;
        _resolvedMachineName = null;
    }
    public static string AppVersion => Helpers.AppVersionDisplay.Current;

    public static string[] Caps => MergeCaps(
        MergeCaps(_capsOverride ?? DefaultCapsForPlatform(), _featureCaps),
        _extraCaps);

    public static void Configure(
        string? platform = null,
        string? deviceClass = null,
        string[]? caps = null,
        string? machineName = null)
    {
        if (!string.IsNullOrWhiteSpace(platform))
            Platform = platform;
        if (!string.IsNullOrWhiteSpace(deviceClass))
            DeviceClass = deviceClass;
        _capsOverride = caps;
        if (!string.IsNullOrWhiteSpace(machineName))
        {
            _machineNameOverride = machineName.Trim();
            _resolvedMachineName = null;
        }
    }

    /// <summary>合并已安装工具等附加 Caps（不覆盖平台基线；不进 BehaviorSync）。</summary>
    public static void SetExtraCaps(IEnumerable<string>? caps)
        => _extraCaps = NormalizeCapArray(caps);

    /// <summary>平台功能 Caps（如控制增强服务助手），与工具 Caps 独立，避免互相覆盖。</summary>
    public static void SetFeatureCaps(IEnumerable<string>? caps)
        => _featureCaps = NormalizeCapArray(caps);

    /// <summary>打开或关闭单个功能 Cap。</summary>
    public static void SetFeatureCap(string cap, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(cap)) return;
        var set = new HashSet<string>(_featureCaps ?? [], StringComparer.OrdinalIgnoreCase);
        if (enabled) set.Add(cap.Trim());
        else set.Remove(cap.Trim());
        _featureCaps = set.Count == 0 ? null : set.ToArray();
    }

    private static string[]? NormalizeCapArray(IEnumerable<string>? caps)
    {
        if (caps == null) return null;
        var arr = caps
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return arr.Length == 0 ? null : arr;
    }

    private static string[] MergeCaps(string[] baseline, string[]? extra)
    {
        if (extra == null || extra.Length == 0)
            return baseline;
        return baseline.Concat(extra).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>从设置覆盖本机名（空则恢复自动探测）。</summary>
    public static void SetMachineNameOverride(string? name)
    {
        _machineNameOverride = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        _resolvedMachineName = null;
    }

    private static string ResolveMachineName()
    {
        if (_machineNameResolver != null)
        {
            try
            {
                var resolved = _machineNameResolver()?.Trim();
                if (!string.IsNullOrWhiteSpace(resolved) && !IsBogusMachineName(resolved))
                    return SanitizeMachineName(resolved);
            }
            catch
            {
                // ignore
            }
        }

        var envName = Environment.MachineName?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(envName) || IsBogusMachineName(envName))
            envName = "FlyScreen";

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return envName;
        // 优先 /etc/hostname（若与 Windows 主机名不同，可直接区分）
        try
        {
            if (File.Exists("/etc/hostname"))
            {
                var host = File.ReadAllText("/etc/hostname").Trim();
                if (!string.IsNullOrWhiteSpace(host)
                    && !host.Equals(envName, StringComparison.OrdinalIgnoreCase))
                    return host;
            }
        }
        catch
        {
            // ignore
        }

        if (!IsWsl())
            return envName;

        // WSL：与宿主机同名时加发行版后缀，保证发现/握手身份唯一
        var distro = Environment.GetEnvironmentVariable("WSL_DISTRO_NAME")?.Trim();
        if (string.IsNullOrWhiteSpace(distro))
            distro = "WSL";
        distro = new string(distro.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (string.IsNullOrWhiteSpace(distro))
            distro = "WSL";

        var candidate = $"{envName}-{distro}";
        return candidate.Length > 63 ? $"{envName}-WSL" : candidate;
    }

    /// <summary>发现/握手用主机名：去空白，限制长度。</summary>
    public static string SanitizeMachineName(string name)
    {
        var cleaned = new string(name.Trim()
            .Where(c => !char.IsControl(c))
            .ToArray())
            .Replace('\u00A0', ' ');
        while (cleaned.Contains("  ", StringComparison.Ordinal))
            cleaned = cleaned.Replace("  ", " ", StringComparison.Ordinal);
        if (cleaned.Length > 48)
            cleaned = cleaned[..48].TrimEnd();
        return string.IsNullOrWhiteSpace(cleaned) ? "FlyScreen" : cleaned;
    }

    public static bool IsWsl()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WSL_DISTRO_NAME")))
            return true;
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WSL_INTEROP")))
            return true;
        try
        {
            if (!File.Exists("/proc/version")) return false;
            var v = File.ReadAllText("/proc/version");
            return v.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
                   || v.Contains("WSL", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从设置注入本机设备 Id（与信令注册同一身份），握手/发现时宣告给对端。</summary>
    public static void SetDeviceId(string? deviceId)
        => _deviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim().ToLowerInvariant();

    /// <summary>当前宣告的设备 Id；未注入时为空（发现包此时不发，对端退回用 MAC 判重）。</summary>
    public static string? DeviceId => _deviceId;

    /// <summary>
    /// 本机在 CursorOwner 等活动权宣告里使用的身份键：有设备 Id 时为 <c>dev:{id}</c>，否则机器名。
    /// 与布局槽位 / SwitchToPeer 的 <c>_activePeer</c> 口径一致。
    /// </summary>
    public static string LocalOwnerKey()
        => PeerId.For(_deviceId, MachineName);

    /// <summary>
    /// 线路上的名字是不是本机：机器名，或布局/穿边使用的 <c>dev:{本机设备Id}</c>。
    /// 对端格已改存身份键，SwitchFocus / CursorOwner 会带 <c>dev:</c> 键；只比机器名会丢掉切入。
    /// </summary>
    public static bool MatchesLocal(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.Trim();
        if (string.Equals(n, MachineName, StringComparison.OrdinalIgnoreCase))
            return true;
        var env = Environment.MachineName;
        if (!IsBogusMachineName(env)
            && string.Equals(n, env, StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.IsNullOrWhiteSpace(_deviceId)) return false;
        if (string.Equals(n, _deviceId, StringComparison.OrdinalIgnoreCase))
            return true;
        return PeerId.IsDeviceKey(n)
               && string.Equals(PeerId.DeviceIdOf(n), _deviceId, StringComparison.OrdinalIgnoreCase);
    }

    public static HandshakePayload Enrich(HandshakePayload payload)
    {
        payload.ProtocolVersion = ProtocolVersion;
        payload.Platform = Platform;
        payload.DeviceClass = DeviceClass;
        payload.Caps = Caps;
        payload.AppVersion = AppVersion;
        payload.Mac = string.IsNullOrWhiteSpace(payload.Mac) ? Mac : payload.Mac;
        if (string.IsNullOrWhiteSpace(payload.DeviceId))
            payload.DeviceId = _deviceId;
        return payload;
    }

    private static string? _localMac;

    /// <summary>
    /// 本机物理/无线网卡 MAC（AA-BB-CC-DD-EE-FF）：随握手/发现宣告给对端，供其本机广播唤醒。
    /// 网卡切换后由 <see cref="RefreshMac"/> 清缓存。
    /// </summary>
    public static string? Mac => _localMac ??= ResolveLocalMac();

    public static void RefreshMac() => _localMac = null;

    private static string? ResolveLocalMac()
    {
        try
        {
            var wired = Wol.WolSelfCheck.LocalPhysicalMacs();
            if (wired.Count > 0) return wired[0];
            return Topology.NetworkTopologyCollector.CollectNics()
                .FirstOrDefault(n => n.Mac is { Length: > 0 } && n.Kind is "physical")
                ?.Mac;
        }
        catch
        {
            return null;
        }
    }

    public static string[] IntersectCaps(string[]? remote)
    {
        if (remote == null || remote.Length == 0)
            return Caps; // 旧端无 Caps：按本机能力继续，消息级降级
        return Caps.Intersect(remote, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string DetectPlatform()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return PeerPlatform.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return PeerPlatform.MacOS;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return PeerPlatform.Linux;
        return "Unknown";
    }

    private static string[] DefaultCapsForPlatform()
        => Platform switch
        {
            PeerPlatform.MacOS => PeerCaps.MacDesktopW1,
            PeerPlatform.Windows => PeerCaps.DesktopFull,
            // Linux 具体 Caps 由 FlyScreen.Linux 按 X11/Wayland/无头覆盖
            PeerPlatform.Linux => PeerCaps.LinuxDesktopX11,
            _ => PeerCaps.DesktopFull
        };
}
