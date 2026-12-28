using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using FlyScreen.Helpers.Localization;

namespace FlyScreen.Models;

/// <summary>
/// 连接配置表中的可添加行。
/// 远程=真正远程、可直接访问的一对一地址；「测试」仅测连通。
/// 虚拟局域网由本机 overlay 网卡自动发现，不必在此配置。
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
    private string _mac = "";
    private List<RelayDiscoveredDevice> _knownDevices = [];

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
            OnPropertyChanged(nameof(ShowWakeAction));
            OnPropertyChanged(nameof(CanWake));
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
            OnPropertyChanged(nameof(CanWake));
            RememberDevices(_discoveredDevices);
        }
    }

    /// <summary>
    /// 本行历史设备（含已离线的）：唤醒按钮按这里的 MAC 发魔术包。
    /// 设备睡眠后不会出现在 <see cref="DiscoveredDevices"/>，离线信息只能靠这份缓存。
    /// </summary>
    public List<RelayDiscoveredDevice> KnownDevices
    {
        get => _knownDevices;
        set
        {
            _knownDevices = value ?? [];
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanWake));
        }
    }

    /// <summary>
    /// 远程行的目标机 MAC（AA-BB-CC-DD-EE-FF）。发现/心跳上报到 MAC 时自动学习，也可手填。
    /// 为空时远程行唤醒会先尝试同网段 ARP 反查。
    /// </summary>
    public string Mac
    {
        get => _mac;
        set
        {
            // 只保留规范化 MAC：乱填的文本留在模型里会让唤醒按钮亮起却必然发不出去
            var normalized = FlyScreen.Services.Network.Wol.MagicPacket.Normalize(value) ?? "";
            if (_mac == normalized) return;
            _mac = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanWake));
            OnPropertyChanged(nameof(MacTip));
            OnPropertyChanged(nameof(ShowWakeAction));
            OnPropertyChanged(nameof(ShowTestAction));
        }
    }

    /// <summary>
    /// 行上是否显示唤醒按钮：只给「远程行、当前离线、已录到 MAC」的电脑。
    /// 与 <see cref="ShowTestAction"/> 互斥：同一小按钮槽只放一颗，永远不会出现三颗。
    /// </summary>
    [JsonIgnore]
    public bool ShowWakeAction => Kind == KindRemote
        && State != StateConnected
        && !string.IsNullOrWhiteSpace(Mac);

    /// <summary>
    /// 现在能不能直接唤醒：远程行有 MAC，或服务行缓存过带 MAC 的设备。
    /// 不满足时按钮仍可点，由端点逻辑提示补 MAC 或先让对端在线一次。
    /// </summary>
    [JsonIgnore]
    public bool CanWake => Kind switch
    {
        KindRemote => !string.IsNullOrWhiteSpace(Mac),
        KindRelay => KnownDevices.Any(d => d.Macs.Count > 0 || d.CandidateAddresses.Count > 0),
        _ => false
    };

    /// <summary>唤醒按钮提示文案。</summary>
    [JsonIgnore]
    public string WakeTip => Loc.T("Net.WakeTip");

    /// <summary>置灰强度：不可唤醒时 0.35（与设备台账保持一致的观感）。</summary>
    [JsonIgnore]
    public double WakeOpacity => CanWake ? 1.0 : 0.35;

    /// <summary>MAC 说明文案（远程行状态区/输入提示）。</summary>
    [JsonIgnore]
    public string MacTip => Loc.T("Net.MacTip");

    /// <summary>
    /// 用完整房间快照刷新历史缓存：仍在房间的更新在线态，已离开/离线的只标离线，条目留给唤醒。
    /// 不能拿过滤后的 DiscoveredDevices 调用：局域网设备会被滤掉，会被误标成离线。
    /// </summary>
    public void ApplyRoomSnapshot(IEnumerable<RelayDiscoveredDevice>? devices)
    {
        var snapshot = devices?.Where(d => d != null).ToList() ?? [];
        RememberDevices(snapshot);
        MarkKnownDevicesMissingFromRoom(snapshot);
    }

    /// <summary>服务断开后，历史缓存全部离线；MAC/地址仍保留给唤醒。</summary>
    public void MarkAllKnownDevicesOffline()
    {
        var changed = false;
        foreach (var known in _knownDevices ?? [])
        {
            if (!known.Online) continue;
            known.Online = false;
            changed = true;
        }

        if (!changed) return;
        OnPropertyChanged(nameof(KnownDevices));
        OnPropertyChanged(nameof(CanWake));
    }

    /// <summary>把一次发现的设备并入历史缓存：同名/同 Id 更新地址与 MAC，从不删除。</summary>
    public void RememberDevices(IEnumerable<RelayDiscoveredDevice>? devices)
    {
        if (devices is null) return;
        var changed = false;
        var list = _knownDevices ?? [];

        foreach (var device in devices)
        {
            if (device is null) continue;
            if (string.IsNullOrWhiteSpace(device.Name) && string.IsNullOrWhiteSpace(device.Id)) continue;

            var existing = list.FirstOrDefault(d =>
                (device.Id.Length > 0 && string.Equals(d.Id, device.Id, StringComparison.OrdinalIgnoreCase))
                || (device.Name.Length > 0 && string.Equals(d.Name, device.Name, StringComparison.OrdinalIgnoreCase)));
            if (existing is null)
            {
                list.Add(new RelayDiscoveredDevice
                {
                    Id = device.Id,
                    Name = device.Name,
                    Online = device.Online,
                    RttMs = device.RttMs,
                    TcpPort = device.TcpPort,
                    RemoteAddress = device.RemoteAddress,
                    CandidateAddresses = [.. device.CandidateAddresses],
                    Macs = [.. device.Macs]
                });
                changed = true;
                continue;
            }

            if (!string.Equals(existing.Name, device.Name, StringComparison.Ordinal) && device.Name.Length > 0)
            {
                existing.Name = device.Name;
                changed = true;
            }

            if (existing.Online != device.Online)
            {
                existing.Online = device.Online;
                changed = true;
            }

            if (existing.TcpPort != device.TcpPort)
            {
                existing.TcpPort = device.TcpPort;
                changed = true;
            }

            if (device.Macs.Count > 0 && !existing.Macs.SequenceEqual(device.Macs, StringComparer.OrdinalIgnoreCase))
            {
                existing.Macs = [.. device.Macs];
                changed = true;
            }

            if (device.CandidateAddresses.Count > 0
                && !existing.CandidateAddresses.SequenceEqual(device.CandidateAddresses, StringComparer.OrdinalIgnoreCase))
            {
                existing.CandidateAddresses = [.. device.CandidateAddresses];
                changed = true;
            }
        }

        if (!changed) return;
        _knownDevices = list;
        OnPropertyChanged(nameof(KnownDevices));
        OnPropertyChanged(nameof(CanWake));
    }

    private void MarkKnownDevicesMissingFromRoom(IReadOnlyList<RelayDiscoveredDevice> snapshot)
    {
        var changed = false;
        foreach (var known in _knownDevices ?? [])
        {
            var live = snapshot.FirstOrDefault(d => SameRelayDevice(known, d));
            var online = live is { Online: true };
            if (known.Online == online) continue;
            known.Online = online;
            changed = true;
        }

        if (!changed) return;
        OnPropertyChanged(nameof(KnownDevices));
        OnPropertyChanged(nameof(CanWake));
    }

    private static bool SameRelayDevice(RelayDiscoveredDevice left, RelayDiscoveredDevice right)
    {
        if (left.Id.Length > 0 && right.Id.Length > 0
            && string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase))
            return true;
        return left.Name.Length > 0
               && string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按机名从历史缓存里选一台设备作唤醒目标；不指定则取最近一次看到的那台。</summary>
    public RelayDiscoveredDevice? ResolveWakeTarget(string? deviceName)
    {
        var key = (deviceName ?? "").Trim();
        var list = _knownDevices ?? [];
        if (list.Count == 0) return null;
        if (key.Length == 0)
            return list.LastOrDefault(d => d.Online) ?? list[^1];
        return list.FirstOrDefault(d => string.Equals(d.Name, key, StringComparison.OrdinalIgnoreCase))
               ?? list.FirstOrDefault(d => string.Equals(d.Id, key, StringComparison.OrdinalIgnoreCase));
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
            OnPropertyChanged(nameof(ShowWakeAction));
            OnPropertyChanged(nameof(ShowTestAction));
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

    /// <summary>禁用行不显示测试/注册按钮；出现唤醒按钮时它让位（两者互斥）。</summary>
    [JsonIgnore]
    public bool ShowTestAction => Kind != KindDisabled && !ShowWakeAction;

    [JsonIgnore]
    public bool IsDisabled => Kind == KindDisabled;

    /// <summary>操作列删除钮：有注册/唤醒钮时占最右格，只剩删除时独占整宽（=两颗小按钮+间距）。</summary>
    [JsonIgnore]
    public int DeleteOpColumn => ShowTestAction || ShowWakeAction ? 2 : 0;

    [JsonIgnore]
    public int DeleteOpColumnSpan => ShowTestAction || ShowWakeAction ? 1 : 3;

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

    /// <summary>
    /// 供 MAUI Picker SelectedIndex（与 KindChoices 顺序一致：远程/服务/禁用）。
    /// 越界（-1 等控件初始化值）一律忽略：写成远程会把已保存的类型冲掉。
    /// </summary>
    [JsonIgnore]
    public int KindIndex
    {
        get => Kind switch
        {
            KindRelay => 1,
            KindDisabled => 2,
            _ => 0
        };
        set
        {
            if (value is < KindRemote or > KindDisabled) return;
            Kind = value;
        }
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
        MarkAllKnownDevicesOffline();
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
        OnPropertyChanged(nameof(WakeTip));
        OnPropertyChanged(nameof(MacTip));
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
