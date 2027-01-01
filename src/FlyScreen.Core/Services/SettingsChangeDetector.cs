using System.Reflection;
using System.Text.Json;
using FlyScreen.Models;

namespace FlyScreen.Services;

/// <summary>「应用」时真正发生变化的设置分区。用于只重刷、只广播受影响的子系统。</summary>
[Flags]
public enum SettingsChange
{
    None = 0,
    /// <summary>主题/壁纸：需要重刷整窗资源与壁纸层。</summary>
    Appearance = 1,
    /// <summary>界面语言：需要重刷全部本地化文案（最重的一段）。</summary>
    Language = 2,
    /// <summary>功能/行为：需要开关能力并跨机广播 BehaviorSync。</summary>
    Behavior = 4,
    /// <summary>电脑布局：需要跨机广播 LayoutSync。</summary>
    Layout = 8,
    /// <summary>端口/网卡/网段：可能需要重启网络栈。</summary>
    Networking = 16,
    /// <summary>安全密钥：必须重启网络栈。</summary>
    SecurityKey = 32,
    /// <summary>开机自启：需要走一次 schtasks。</summary>
    AutoStart = 64,
    /// <summary>附加连接配置/远程绑定：需要重新评估对端连接。</summary>
    Endpoints = 128,
    All = Appearance | Language | Behavior | Layout | Networking | SecurityKey | AutoStart | Endpoints
}

public static class SettingsChangeExtensions
{
    public static bool Has(this SettingsChange value, SettingsChange flag) => (value & flag) != 0;
}

/// <summary>
/// 设置前后快照对比：把字段变化折算成 <see cref="SettingsChange"/> 分区。
/// 供三端「应用」共用，避免每次点击都无条件重刷主题/语言/工具页并整组广播。
/// </summary>
public sealed class SettingsSnapshot
{
    private static readonly PropertyInfo[] Props = typeof(AppSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
        .ToArray();

    /// <summary>字段 → 分区。未列出的字段按 <see cref="SettingsChange.Behavior"/> 处理。</summary>
    private static readonly Dictionary<string, SettingsChange> Groups = new(StringComparer.Ordinal)
    {
        ["UiTheme"] = SettingsChange.Appearance,
        ["UiWallpaperPath"] = SettingsChange.Appearance,
        ["UiWallpaperCleared"] = SettingsChange.Appearance,
        ["UiLanguage"] = SettingsChange.Language,
        ["MachineSlots"] = SettingsChange.Layout,
        ["TwoRow"] = SettingsChange.Layout,
        ["MachineNameOverride"] = SettingsChange.Layout,
        ["TcpPort"] = SettingsChange.Networking,
        ["UdpPort"] = SettingsChange.Networking,
        ["BrowserPort"] = SettingsChange.None,
        ["PreferredNicId"] = SettingsChange.Networking,
        ["PreferredLocalIp"] = SettingsChange.Networking,
        ["SameSubnetOnly"] = SettingsChange.Networking | SettingsChange.Behavior,
        ["LanEpochByNicId"] = SettingsChange.Networking,
        ["SecurityKey"] = SettingsChange.SecurityKey,
        ["AutoStart"] = SettingsChange.AutoStart,
        ["ConnectionEndpoints"] = SettingsChange.Endpoints,
        ["RemoteBindings"] = SettingsChange.Endpoints,
        ["ActiveRemoteByLocalDevice"] = SettingsChange.Endpoints,

        // 修订号由同步自身维护，不参与差异判定
        ["LayoutRevision"] = SettingsChange.None,
        ["BehaviorRevision"] = SettingsChange.None,
        ["RemoteBindingRevision"] = SettingsChange.None,

        // 本机记忆项：改动不需要重刷界面、也不需要广播
        ["RelayDeviceId"] = SettingsChange.None,
        ["ScreenExtendPeer"] = SettingsChange.None,
        ["ScreenExtendProjectionMode"] = SettingsChange.None,
        ["ScreenExtendDisplaySource"] = SettingsChange.None,
        ["ScreenExtendWidth"] = SettingsChange.None,
        ["ScreenExtendHeight"] = SettingsChange.None,
        ["ScreenExtendScalePercent"] = SettingsChange.None,
        ["ScreenExtendFps"] = SettingsChange.None,
        ["ScreenExtendJpegQuality"] = SettingsChange.None,
        ["ScreenExtendAudioSync"] = SettingsChange.None,
        ["ScreenExtendRemoteControl"] = SettingsChange.None,
        ["ScreenExtendCropBlackBars"] = SettingsChange.None,
        ["ScreenExtendCaptureMonitor"] = SettingsChange.None,
        ["ProjectionOperatorRelay"] = SettingsChange.None,
        ["ProjectionPrivacyHostShield"] = SettingsChange.None,
        ["ProjectionPrivacyHostShieldStyle"] = SettingsChange.None,
        ["MttVddInstalledByApp"] = SettingsChange.None,
        ["LockTurnOffDisplay"] = SettingsChange.None,
        ["CheckUpdatesOnStartup"] = SettingsChange.None,
        ["NotificationInject"] = SettingsChange.None,

        // 本机项：不随 BehaviorSync 下发（下发的是原始空闲秒数），但改动仍要刷新屏保策略
        ["IdleActiveSeconds"] = SettingsChange.Behavior,
        ["ReleaseWhenAllIdle"] = SettingsChange.Behavior
    };

    private readonly Dictionary<string, string> _values;

    private SettingsSnapshot(Dictionary<string, string> values) => _values = values;

    public static SettingsSnapshot Capture(AppSettings settings)
    {
        var values = new Dictionary<string, string>(Props.Length, StringComparer.Ordinal);
        foreach (var p in Props)
        {
            try
            {
                values[p.Name] = Encode(p.GetValue(settings));
            }
            catch
            {
                values[p.Name] = "";
            }
        }
        return new SettingsSnapshot(values);
    }

    /// <summary>与快照比较，返回发生变化的分区集合。</summary>
    public SettingsChange Diff(AppSettings current)
    {
        var result = SettingsChange.None;
        foreach (var p in Props)
        {
            var before = _values.TryGetValue(p.Name, out var s) ? s : "";
            string after;
            try
            {
                after = Encode(p.GetValue(current));
            }
            catch
            {
                after = "";
            }
            if (string.Equals(before, after, StringComparison.Ordinal)) continue;
            result |= Groups.TryGetValue(p.Name, out var group) ? group : SettingsChange.Behavior;
        }
        return result;
    }

    private static string Encode(object? value) => value switch
    {
        null => "",
        string str => str,
        bool b => b ? "1" : "0",
        int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture),
        long l => l.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => JsonSerializer.Serialize(value, value.GetType())
    };
}
