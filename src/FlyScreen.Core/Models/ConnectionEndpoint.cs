using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using FlyScreen.Helpers.Localization;

namespace FlyScreen.Models;

/// <summary>
/// 连接配置表中的可添加行。
/// 远程=一对一探测地址（Tailscale/VPN 等）；「测试」仅测连通，不进设备管理。
/// 刷新发现时把远程地址当作 UDP/握手探测目标，对端以「本地」出现在设备管理。
/// 服务=一对多；仅扫描到的真实设备可进设备管理。
/// </summary>
public sealed class ConnectionEndpoint : INotifyPropertyChanged
{
    private string _address = "";
    private string _displayName = "";
    private string _verifiedPeerName = "";
    private int? _lastRttMs;
    private int _state;
    private int _kind = KindRemote;
    private string _lastError = "";
    private bool _actAsRelayNode;
    private bool _registeredViaRelayNode;
    private List<RelayDiscoveredDevice> _discoveredDevices = [];

    /// <summary>稳定 Id（本机生成，不参与跨机协议）。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>0=远程（一对一） 1=服务（一对多中转） 2=禁用（不测不注册）。</summary>
    public int Kind
    {
        get => _kind;
        set
        {
            // ComboBox SelectedIndex=-1 等非法值钳到远程，避免行“空白/不可用”
            var v = value is KindRelay or KindDisabled ? value : KindRemote;
            if (_kind == v) return;
            _kind = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(KindLabel));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(HasInventoryDevices));
            OnPropertyChanged(nameof(ShowRelayNodeOption));
            OnPropertyChanged(nameof(ShowTestAction));
            OnPropertyChanged(nameof(DeleteOpColumn));
            OnPropertyChanged(nameof(DeleteOpColumnSpan));
            OnPropertyChanged(nameof(IsDisabled));
            OnPropertyChanged(nameof(KindChoice));
            OnPropertyChanged(nameof(KindIndex));
        }
    }

    /// <summary>兼容旧点击切换：远程 ↔ 服务（不含禁用）。</summary>
    public void ToggleKind()
        => Kind = Kind == KindRelay ? KindRemote : KindRelay;

    /// <summary>地址：远程为 host:port / IP；中转为 wss://… 或中继入口。</summary>
    public string Address
    {
        get => _address;
        set
        {
            if (_address == value) return;
            _address = value ?? "";
            OnPropertyChanged();
            // 地址形态变化时提示类型，不强制改用户已选手动值以外的推断仅在为空地址时
            TryInferKindFromAddress();
        }
    }

    /// <summary>用户备注名（可选）。</summary>
    public string DisplayName
    {
        get => _displayName;
        set { if (_displayName == value) return; _displayName = value ?? ""; OnPropertyChanged(); }
    }

    /// <summary>远程一对一：测试通过后解析到的对端真实名。</summary>
    public string VerifiedPeerName
    {
        get => _verifiedPeerName;
        set { if (_verifiedPeerName == value) return; _verifiedPeerName = value ?? ""; OnPropertyChanged(); }
    }

    /// <summary>中转一对多：最近一次刷新/测试扫描到的设备（空=尚未发现，不进设备管理）。</summary>
    public List<RelayDiscoveredDevice> DiscoveredDevices
    {
        get => _discoveredDevices;
        set
        {
            _discoveredDevices = value ?? [];
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(HasInventoryDevices));
        }
    }

    /// <summary>最近一次测试延迟（毫秒）；null 表示未测。</summary>
    public int? LastRttMs
    {
        get => _lastRttMs;
        set { if (_lastRttMs == value) return; _lastRttMs = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusText)); }
    }

    /// <summary>0=未知 1=已连接 2=未连接 3=错误。</summary>
    public int State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(ShowRelayNodeOption));
        }
    }

    /// <summary>本机作为中继节点。服务已注册或远程已测通时可勾选，断线后保留意向。</summary>
    public bool ActAsRelayNode
    {
        get => _actAsRelayNode;
        set { if (_actAsRelayNode == value) return; _actAsRelayNode = value; OnPropertyChanged(); }
    }

    /// <summary>
    /// 本机无法直连信令、经布局内中继节点代注册成功。仅影响状态文案「中继注册」；不持久化。
    /// </summary>
    [JsonIgnore]
    public bool RegisteredViaRelayNode
    {
        get => _registeredViaRelayNode;
        set
        {
            if (_registeredViaRelayNode == value) return;
            _registeredViaRelayNode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>服务已注册，或远程已测通时显示「作为中继节点」。</summary>
    [JsonIgnore]
    public bool ShowRelayNodeOption =>
        !IsDisabled
        && State == StateConnected
        && (Kind == KindRelay || Kind == KindRemote);

    /// <summary>禁用行不显示测试/注册按钮。</summary>
    [JsonIgnore]
    public bool ShowTestAction => Kind != KindDisabled;

    [JsonIgnore]
    public bool IsDisabled => Kind == KindDisabled;

    /// <summary>操作列删除钮：有测试钮时占右格，禁用时占满。</summary>
    [JsonIgnore]
    public int DeleteOpColumn => ShowTestAction ? 2 : 0;

    [JsonIgnore]
    public int DeleteOpColumnSpan => ShowTestAction ? 1 : 3;

    [JsonIgnore]
    public string RelayNodeLabel => Loc.T("Net.RelayNode");

    [JsonIgnore]
    public string RelayNodeTip => Loc.T("Net.RelayNodeTip");

    [JsonIgnore]
    public string KindLabel => Kind switch
    {
        KindRelay => Loc.T("Net.Kind.Service"),
        KindDisabled => Loc.T("Net.Kind.Disabled"),
        _ => Loc.T("Net.Kind.Remote")
    };

    /// <summary>下拉选项（按语言缓存，避免 ItemsSource 反复重建）。</summary>
    [JsonIgnore]
    public IReadOnlyList<EndpointKindChoice> KindChoices => SharedKindChoices();

    /// <summary>供 ComboBox SelectedItem 双向绑定。</summary>
    [JsonIgnore]
    public EndpointKindChoice KindChoice
    {
        get => KindChoices.FirstOrDefault(c => c.Value == Kind) ?? KindChoices[0];
        set
        {
            if (value == null) return;
            Kind = value.Value;
        }
    }

    /// <summary>供 MAUI Picker SelectedIndex（与 KindChoices 顺序一致：远程/服务/禁用）。</summary>
    [JsonIgnore]
    public int KindIndex
    {
        get => Kind switch
        {
            KindRelay => 1,
            KindDisabled => 2,
            _ => 0
        };
        set => Kind = value switch
        {
            1 => KindRelay,
            2 => KindDisabled,
            _ => KindRemote
        };
    }

    [JsonIgnore]
    public string AddressPlaceholder => Loc.T("Net.AddressPlaceholder");

    [JsonIgnore]
    public string KindToggleTip => Loc.T("Net.KindToggleTip");

    [JsonIgnore]
    public string AddressTip => Loc.T("Net.AddressTip");

    /// <summary>最近一次失败原因（仅 UI）。</summary>
    public string LastError
    {
        get => _lastError;
        set { if (_lastError == value) return; _lastError = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(StatusText)); }
    }

    /// <summary>
    /// 测试状态文案。● 仅表示探测通过，真正会话要等加入/绑定布局后由 ConnectionManager 建连。
    /// </summary>
    [JsonIgnore]
    public string StatusText => Kind == KindDisabled
        ? Loc.T("Net.Status.Disabled")
        : State switch
        {
            StateConnected when Kind == KindRelay
                => FormatRelayConnectedStatus(),
            StateConnected => LastRttMs is int ms
                ? Loc.T("Net.Status.TestOkMs", ms)
                : Loc.T("Net.Status.TestOk"),
            StateDisconnected => Loc.T("Net.Status.Untested"),
            StateError => string.IsNullOrWhiteSpace(LastError)
                ? Loc.T("Net.Status.CannotConnect")
                : $"○ {LastError}",
            _ => Loc.T("Net.Status.Untested")
        };

    /// <summary>中转是否已扫到可进设备管理的设备。远程配置永不直接进清单。</summary>
    [JsonIgnore]
    public bool HasInventoryDevices =>
        Kind == KindRelay
        && State == StateConnected
        && DiscoveredDevices is { Count: > 0 };

    public const int KindRemote = 0;
    public const int KindRelay = 1;
    public const int KindDisabled = 2;

    public const int StateUnknown = 0;
    public const int StateConnected = 1;
    public const int StateDisconnected = 2;
    public const int StateError = 3;

    public void ClearVerification()
    {
        VerifiedPeerName = "";
        DiscoveredDevices = [];
        LastRttMs = null;
        RegisteredViaRelayNode = false;
    }

    /// <summary>语言切换后刷新绑定文案。</summary>
    public void RefreshLocalized()
    {
        OnPropertyChanged(nameof(KindLabel));
        InvalidateKindChoicesCache();
        OnPropertyChanged(nameof(KindChoices));
        OnPropertyChanged(nameof(KindChoice));
        OnPropertyChanged(nameof(KindIndex));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(AddressPlaceholder));
        OnPropertyChanged(nameof(KindToggleTip));
        OnPropertyChanged(nameof(AddressTip));
        OnPropertyChanged(nameof(RelayNodeLabel));
        OnPropertyChanged(nameof(RelayNodeTip));
    }

    /// <summary>进入禁用：清验证态并断开服务注册。</summary>
    public void ApplyDisabledLocalState()
    {
        ActAsRelayNode = false;
        ClearVerification();
        LastError = "";
        State = StateDisconnected;
    }

    private static EndpointKindChoice[]? _kindChoicesCache;
    private static string? _kindChoicesLang;

    private static IReadOnlyList<EndpointKindChoice> SharedKindChoices()
    {
        var lang = Loc.Culture;
        if (_kindChoicesCache != null
            && string.Equals(_kindChoicesLang, lang, StringComparison.OrdinalIgnoreCase))
            return _kindChoicesCache;

        _kindChoicesLang = lang;
        _kindChoicesCache =
        [
            new(KindRemote, Loc.T("Net.Kind.Remote")),
            new(KindRelay, Loc.T("Net.Kind.Service")),
            new(KindDisabled, Loc.T("Net.Kind.Disabled"))
        ];
        return _kindChoicesCache;
    }

    private static void InvalidateKindChoicesCache()
    {
        _kindChoicesCache = null;
        _kindChoicesLang = null;
    }

    private string FormatRelayConnectedStatus()
    {
        var n = DiscoveredDevices?.Count ?? 0;
        // 「中继注册」= 经中继节点代注册成功的对端电脑；勾选「作为中继节点」的本机仍显示「已注册」
        var viaNode = RegisteredViaRelayNode;
        if (n > 0)
        {
            return LastRttMs is int ms
                ? Loc.T(viaNode
                    ? "Net.Status.RelayNodeRegisteredDevicesMs"
                    : "Net.Status.RelayRegisteredDevicesMs", n, ms)
                : Loc.T(viaNode
                    ? "Net.Status.RelayNodeRegisteredDevices"
                    : "Net.Status.RelayRegisteredDevices", n);
        }

        return LastRttMs is int rtt
            ? Loc.T(viaNode
                ? "Net.Status.RelayNodeRegisteredWaitMs"
                : "Net.Status.RelayRegisteredWaitMs", rtt)
            : Loc.T(viaNode
                ? "Net.Status.RelayNodeRegisteredWait"
                : "Net.Status.RelayRegisteredWait");
    }

    public void TryInferKindFromAddress()
    {
        if (Kind == KindDisabled) return;
        var raw = (_address ?? "").Trim();
        if (raw.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
            Kind = KindRelay;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>连接配置类型下拉项。</summary>
public sealed record EndpointKindChoice(int Value, string Label)
{
    public override string ToString() => Label;
}
