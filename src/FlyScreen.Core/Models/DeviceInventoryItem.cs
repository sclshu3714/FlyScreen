using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using FlyScreen.Helpers.Localization;
using FlyScreen.Services.Network;

namespace FlyScreen.Models;

/// <summary>
/// 设备管理全量清单行（本地 / 远程 / 服务）。纯 UI 模型，不进协议。
/// 同一行原地改属性，避免列表把整行拆掉重画导致闪烁。
/// </summary>
public sealed class DeviceInventoryItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private string _id = "";
    public string Id { get => _id; set => Set(ref _id, value); }

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    /// <summary>
    /// 名称下方的小字地址：只有「同名多台」时才填（用 IP 区分是哪一台），其余为空。
    /// 显示名始终保持原样，不因同名而改写。
    /// </summary>
    private string _nameHint = "";
    public string NameHint
    {
        get => _nameHint;
        set
        {
            if (!Set(ref _nameHint, value)) return;
            Notify(nameof(HasNameHint));
        }
    }

    public bool HasNameHint => !string.IsNullOrWhiteSpace(_nameHint);

    /// <summary>0=本地 1=远程 2=服务。由 <see cref="Kinds"/> 的最优通道推导，兼容旧操作逻辑。</summary>
    private int _kind;
    public int Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            if (_kinds.Length == 0)
                _kinds = DeviceChannelKind.FromLegacyKind(value);
            Notify(nameof(KindLabel));
            Notify(nameof(Kinds));
            Notify(nameof(HasLocalChannel));
            Notify(nameof(IsKindRemote));
            Notify(nameof(IsKindService));
            NotifyActions();
        }
    }

    /// <summary>
    /// 本机与该设备之间真实发现到的通道（可多条）：
    /// 1 有线本地 / 2 无线本地 / 3 中继 / 4 远程 / 5 服务 / 6 中继 · 服务 / 7 其他。
    /// </summary>
    private int[] _kinds = [];
    public int[] Kinds
    {
        get => _kinds.Length > 0 ? _kinds : DeviceChannelKind.FromLegacyKind(_kind);
        set
        {
            var next = DeviceChannelKind.Normalize(value);
            if (_kinds.SequenceEqual(next)) return;
            _kinds = next;
            var legacy = DeviceChannelKind.ToLegacyKind(next);
            _kind = legacy;
            Notify(nameof(Kinds));
            Notify(nameof(Kind));
            Notify(nameof(KindLabel));
            Notify(nameof(HasLocalChannel));
            Notify(nameof(IsKindRemote));
            Notify(nameof(IsKindService));
            NotifyActions();
        }
    }

    /// <summary>只要存在本地通道，就可以加入电脑布局。</summary>
    public bool HasLocalChannel => DeviceChannelKind.HasLocal(Kinds);

    private string _address = "—";
    /// <summary>规范地址（ip:port）。身份去重与台账仍用它，不掺展示用的有线/无线分行。</summary>
    public string Address
    {
        get => _address;
        set
        {
            if (!Set(ref _address, value)) return;
            Notify(nameof(AddressDisplay));
        }
    }

    private string _addressDisplay = "";
    /// <summary>
    /// 地址列展示。只留 host:port；本机双网时两行分别是有线与无线地址。
    /// </summary>
    public string AddressDisplay
    {
        get => string.IsNullOrWhiteSpace(_addressDisplay) ? _address : _addressDisplay;
        set => Set(ref _addressDisplay, value ?? "");
    }

    private string _statusText = "";
    public string StatusText { get => _statusText; set => Set(ref _statusText, value); }

    private bool _isOnline;
    public bool IsOnline
    {
        get => _isOnline;
        set
        {
            if (!Set(ref _isOnline, value)) return;
            NotifyActions();
        }
    }

    private bool _isLocalMachine;
    public bool IsLocalMachine
    {
        get => _isLocalMachine;
        set
        {
            if (!Set(ref _isLocalMachine, value)) return;
            Notify(nameof(KindLabel));
            Notify(nameof(AddressDisplay));
            NotifyActions();
        }
    }

    /// <summary>本地：布局槽位索引；-1 未加入。</summary>
    private int _layoutSlotIndex = -1;
    public int LayoutSlotIndex
    {
        get => _layoutSlotIndex;
        set
        {
            if (!Set(ref _layoutSlotIndex, value)) return;
            NotifyActions();
        }
    }

    private string _layoutPositionLabel = "";
    public string LayoutPositionLabel { get => _layoutPositionLabel; set => Set(ref _layoutPositionLabel, value); }

    /// <summary>远程：是否已绑定到布局（旧路径；设备管理直接投影不再依赖）。</summary>
    private bool _isBound;
    public bool IsBound
    {
        get => _isBound;
        set
        {
            if (!Set(ref _isBound, value)) return;
            NotifyActions();
        }
    }

    /// <summary>远程：当前是否正在向本机投影。</summary>
    private bool _isProjecting;
    public bool IsProjecting
    {
        get => _isProjecting;
        set
        {
            if (!Set(ref _isProjecting, value)) return;
            NotifyActions();
        }
    }

    private string _boundPositionLabel = "";
    public string BoundPositionLabel { get => _boundPositionLabel; set => Set(ref _boundPositionLabel, value); }

    private string _boundLocalDeviceId = "";
    public string BoundLocalDeviceId { get => _boundLocalDeviceId; set => Set(ref _boundLocalDeviceId, value); }

    /// <summary>服务：ConnectionEndpoint.Id。</summary>
    private string _endpointId = "";
    public string EndpointId { get => _endpointId; set => Set(ref _endpointId, value); }

    /// <summary>
    /// 对端设备唯一 Id（32 位 hex）。机器名与 IP 都会重复，同名设备只能靠它区分；
    /// 旧端未宣告时为空，此时才回退「名字 + 主机」。
    /// </summary>
    private string _deviceId = "";
    public string DeviceId { get => _deviceId; set => Set(ref _deviceId, value); }

    /// <summary>展示地址的来源与可信度，见 <see cref="DeviceAddressSource"/>。</summary>
    private int _addressSource;
    public int AddressSource
    {
        get => _addressSource;
        set
        {
            if (!Set(ref _addressSource, value)) return;
            Notify(nameof(AddressSourceLabel));
            Notify(nameof(AddressUnverified));
        }
    }

    private int? _rttMs;
    public int? RttMs { get => _rttMs; set => Set(ref _rttMs, value); }

    public DiscoveredPeer? Peer { get; set; }

    /// <summary>
    /// 只是布局槽位占位：名字来自（可能从对端同步来的）电脑布局，本机既没发现它、
    /// 也没有任何链路/服务/绑定证据。这种行不是「本机发现的数据」，不进台账、不在设备管理里显示。
    /// </summary>
    public bool IsSlotOnly { get; set; }

    /// <summary>已知 MAC（信令服务下发的网卡快照 / 历史台账）；唤醒优先用它。</summary>
    public List<string> Macs { get; set; } = [];

    /// <summary>来自历史台账（当前未发现）：只保留唤醒 / 删除，不参与投影。</summary>
    private bool _isHistorical;
    public bool IsHistorical
    {
        get => _isHistorical;
        set
        {
            if (!Set(ref _isHistorical, value)) return;
            Notify(nameof(IsLive));
            NotifyActions();
        }
    }

    public bool IsLive => !IsHistorical;

    private DateTime _lastSeenUtc;
    public DateTime LastSeenUtc
    {
        get => _lastSeenUtc;
        set => Set(ref _lastSeenUtc, value);
    }

    public const int KindLocal = 0;
    public const int KindRemote = 1;
    public const int KindService = 2;

    /// <summary>
    /// 展示地址来源。数值越小越可信：实测链路 &gt; 中继节点实测 &gt; 设备自报 &gt; 服务端观测出口。
    /// 出口/NAT/虚拟网卡地址不能顶替设备真实 IP 展示，只作兜底并标注。
    /// </summary>
    public string AddressSourceLabel => AddressSource switch
    {
        DeviceAddressSource.Link => "实测地址",
        DeviceAddressSource.ProxyObserved => "节点实测",
        DeviceAddressSource.SelfReported => "设备自报",
        DeviceAddressSource.ServerExit => "服务端观测",
        _ => ""
    };

    /// <summary>地址不是链路实测（可能指向虚拟网卡或 NAT 出口），UI 可加提示。</summary>
    public bool AddressUnverified => AddressSource >= DeviceAddressSource.SelfReported;

    /// <summary>界面「类型」列。本机无论接了几口都显示「本地」，其它设备按发现通道格式化。</summary>
    public string KindLabel => IsLocalMachine
        ? Loc.T("Net.Channel.Local")
        : DeviceChannelKind.FormatLabel(Kinds);

    public bool IsKindRemote => !HasLocalChannel && Kind == KindRemote;
    public bool IsKindService => !HasLocalChannel && Kind == KindService;

    public bool MatchesDeviceFilter(int filterIndex)
        => DeviceChannelKind.MatchesFilter(Kinds, filterIndex);

    private readonly ObservableCollection<DeviceChannelRow> _channelRows = [];
    /// <summary>设备管理拆行：一台设备的每个发现通道各占一行。</summary>
    public ObservableCollection<DeviceChannelRow> ChannelRows => _channelRows;

    public void SetChannelRows(IEnumerable<DeviceChannelRow> rows)
    {
        var next = rows?.ToList() ?? [];
        for (var i = 0; i < next.Count; i++)
        {
            next[i].Device = this;
            next[i].IsFirst = i == 0;
            next[i].IsLast = i == next.Count - 1;
        }

        if (_channelRows.Count == next.Count
            && _channelRows.Zip(next).All(p => DeviceChannelRow.RowEqual(p.First, p.Second)))
            return;

        _channelRows.Clear();
        foreach (var row in next)
            _channelRows.Add(row);
        Notify(nameof(ChannelRows));
    }

    /// <summary>筛选时只保留命中的通道行；设备名仍合并显示。</summary>
    public void RestrictChannelRows(int filterIndex)
    {
        if (filterIndex <= 0 || _channelRows.Count == 0) return;
        var kept = _channelRows.Where(r => r.MatchesFilter(filterIndex)).ToList();
        if (kept.Count == 0) return;
        SetChannelRows(kept);
    }

    /// <summary>
    /// 主操作按钮文案（ToolTip / 无障碍）。
    /// 布局中的局域网电脑与远程/服务一样走「投影」：请对端作 Host，推到所选 Sink。
    /// </summary>
    public string PrimaryActionText
    {
        get
        {
            if (IsHistorical) return "";
            if (HasLocalChannel)
            {
                if (IsLocalMachine) return "定位";
                // 已在布局：控制端可主动请对端投影（与远程/服务同一套 Toggle）
                if (LayoutSlotIndex >= 0)
                    return IsProjecting ? "停止投影" : "投影";
                return "添加";
            }
            return IsProjecting ? "停止投影" : "投影";
        }
    }

    public string SecondaryActionText
    {
        get
        {
            // 历史页只提供删除与唤醒。删除后若设备管理再次发现，会重新记一条。
            if (IsHistorical) return "删除";
            if (HasLocalChannel && LayoutSlotIndex >= 0 && !IsLocalMachine)
                return "移除";
            // 设备管理直接投影不再走布局绑定；旧绑定仍可「解除」
            if (!HasLocalChannel && IsBound && !IsProjecting)
                return "解除";
            return "";
        }
    }

    /// <summary>主操作 Theme 图标码（<c>icon.*</c>）。</summary>
    public string PrimaryActionIcon
    {
        get
        {
            if (IsHistorical) return "";
            if (HasLocalChannel)
            {
                if (IsLocalMachine) return Ui.Icons.IconCodes.Target;
                if (LayoutSlotIndex >= 0)
                    return IsProjecting ? Ui.Icons.IconCodes.Stop : Ui.Icons.IconCodes.CircleOutline;
                return Ui.Icons.IconCodes.Add;
            }
            return IsProjecting ? Ui.Icons.IconCodes.Stop : Ui.Icons.IconCodes.CircleOutline;
        }
    }

    public string SecondaryActionIcon
    {
        get
        {
            if (string.IsNullOrEmpty(SecondaryActionText)) return "";
            return Ui.Icons.IconCodes.Minus;
        }
    }

    /// <summary>
    /// 主操作（投影/加入布局）：离线时让位给唤醒——一个槽位只放一颗，永远不会出现三颗。
    /// </summary>
    public bool PrimaryActionVisible =>
        !WakeVisible && !IsHistorical && (!HasLocalChannel || !IsLocalMachine || LayoutSlotIndex >= 0);

    public bool SecondaryActionVisible => !string.IsNullOrEmpty(SecondaryActionText);

    /// <summary>
    /// 唤醒入口：只给「已发现过、当前离线」的电脑。在线的不需要唤醒（不显示），
    /// 本机自己不显示。
    /// </summary>
    public bool WakeVisible => !IsLocalMachine && !IsOnline;

    /// <summary>
    /// 现在能不能发魔术包：只认对端宣告过 MAC（= 对端自检通过并告知支持唤醒）。
    /// 没有告知的一律不可点，避免点了没反应。
    /// </summary>
    public bool CanWake => !IsLocalMachine && !IsOnline && Macs.Count > 0;

    public bool WakeEnabled => CanWake;

    /// <summary>置灰强度：不可唤醒时 0.35。</summary>
    public double WakeOpacity => CanWake ? 1.0 : 0.35;

    public string WakeTip => CanWake
        ? Loc.T("Net.WakeDeviceTip")
        : Loc.T("Net.WakeNotAnnounced");

    /// <summary>唤醒按钮图标码。</summary>
    public string WakeIconCode => Ui.Icons.IconCodes.Power;

    /// <summary>地址里的 IPv4 主机（供 WOL 单播 / ARP 反查）。</summary>
    public System.Net.IPAddress? WakeHost
    {
        get
        {
            var raw = (Address ?? "").Trim();
            if (raw.Length == 0 || raw == "—") return null;
            var colon = raw.LastIndexOf(':');
            if (colon > 0 && raw.IndexOf(':') == colon)
                raw = raw[..colon];
            if (!System.Net.IPAddress.TryParse(raw, out var ip)) return null;
            if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
            if (System.Net.IPAddress.IsLoopback(ip)) return null;
            return ip;
        }
    }

    /// <summary>
    /// 操作区按可见按钮数量均分整宽：1 个占满，2 个各占一半，3 个各占三分之一。
    /// 三端 XAML 用 6 等分星列，按此处的列/跨列摆放，保证单钮、双钮都填满整宽。
    /// </summary>
    private (int Column, int Span) ActionPlacement(int slot)
    {
        var visible = new[] { PrimaryActionVisible, WakeVisible, SecondaryActionVisible };
        var index = 0;
        var total = 0;
        for (var i = 0; i < visible.Length; i++)
        {
            if (!visible[i]) continue;
            if (i == slot) index = total;
            total++;
        }

        return total switch
        {
            <= 1 => (0, 6),
            2 => (index * 3, 3),
            _ => (index * 2, 2)
        };
    }

    public int PrimaryActionColumn => ActionPlacement(0).Column;
    public int PrimaryActionColumnSpan => ActionPlacement(0).Span;
    public int WakeActionColumn => ActionPlacement(1).Column;
    public int WakeActionColumnSpan => ActionPlacement(1).Span;
    public int SecondaryActionColumn => ActionPlacement(2).Column;
    public int SecondaryActionColumnSpan => ActionPlacement(2).Span;

    /// <summary>
    /// 三格固定槽（*,6,*）下的跨列：
    /// 主操作/唤醒与移除并排时各占一格（正方形），只剩一颗时独占三格（宽度=两颗+间距）。
    /// </summary>
    public int PrimaryOpColumnSpan => SecondaryActionVisible ? 1 : 3;

    /// <summary>移除/删除：主操作与唤醒都不显示时独占整宽。</summary>
    public int SecondaryOpColumnSpan => PrimaryActionVisible || WakeVisible ? 1 : 3;

    /// <summary>同一 Id 的行只改字段，不换对象。</summary>
    public void CopyFrom(DeviceInventoryItem other)
    {
        Id = other.Id;
        Name = other.Name;
        NameHint = other.NameHint;
        Kinds = other.Kinds;
        Kind = other.Kind;
        Address = other.Address;
        AddressDisplay = other.AddressDisplay;
        StatusText = other.StatusText;
        IsOnline = other.IsOnline;
        IsHistorical = other.IsHistorical;
        LastSeenUtc = other.LastSeenUtc;
        Macs = [.. other.Macs];
        IsLocalMachine = other.IsLocalMachine;
        LayoutSlotIndex = other.LayoutSlotIndex;
        LayoutPositionLabel = other.LayoutPositionLabel;
        IsBound = other.IsBound;
        IsProjecting = other.IsProjecting;
        BoundPositionLabel = other.BoundPositionLabel;
        BoundLocalDeviceId = other.BoundLocalDeviceId;
        EndpointId = other.EndpointId;
        DeviceId = other.DeviceId;
        AddressSource = other.AddressSource;
        RttMs = other.RttMs;
        Peer = other.Peer;
        IsSlotOnly = other.IsSlotOnly;
        SetChannelRows(other.ChannelRows.Select(r =>
        {
            var copy = new DeviceChannelRow();
            copy.CopyFrom(r);
            copy.Device = this;
            return copy;
        }));
        NotifyActions();
    }

    /// <summary>
    /// 内容未变则跳过。同一 Id 原地改属性；只在增删或换行时改集合，避免整行重画闪烁。
    /// </summary>
    public static bool ReplaceIfChanged(
        ObservableCollection<DeviceInventoryItem> dest,
        IReadOnlyList<DeviceInventoryItem> next)
    {
        // 发现结果每次顺序可能不同。已在列表里的行保持原位，只更新内容；新设备追加到末尾。
        var changed = false;
        var matchedDest = new bool[dest.Count];
        var matchedNext = new bool[next.Count];

        int FindDest(DeviceInventoryItem incoming)
        {
            for (var i = 0; i < dest.Count; i++)
            {
                if (matchedDest[i]) continue;
                if (!string.IsNullOrWhiteSpace(incoming.Id)
                    && string.Equals(dest[i].Id, incoming.Id, StringComparison.Ordinal))
                    return i;
            }

            var incomingDev = (incoming.DeviceId ?? "").Trim();
            if (incomingDev.Length > 0)
            {
                for (var i = 0; i < dest.Count; i++)
                {
                    if (matchedDest[i]) continue;
                    if (string.Equals((dest[i].DeviceId ?? "").Trim(), incomingDev, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }

            return -1;
        }

        for (var n = 0; n < next.Count; n++)
        {
            var incoming = next[n];
            var idx = FindDest(incoming);
            if (idx < 0) continue;
            matchedDest[idx] = true;
            matchedNext[n] = true;
            if (!RowEqual(dest[idx], incoming)
                || !string.Equals(dest[idx].Id, incoming.Id, StringComparison.Ordinal))
            {
                dest[idx].CopyFrom(incoming);
                changed = true;
            }
        }

        for (var i = dest.Count - 1; i >= 0; i--)
        {
            if (matchedDest[i]) continue;
            dest.RemoveAt(i);
            changed = true;
        }

        for (var n = 0; n < next.Count; n++)
        {
            if (matchedNext[n]) continue;
            dest.Add(next[n]);
            changed = true;
        }

        return changed;
    }

    private static bool RowEqual(DeviceInventoryItem x, DeviceInventoryItem y)
        => string.Equals(x.Id, y.Id, StringComparison.Ordinal)
           && string.Equals(x.Name, y.Name, StringComparison.Ordinal)
           && string.Equals(x.NameHint, y.NameHint, StringComparison.Ordinal)
           && x.Kind == y.Kind
           && x.Kinds.SequenceEqual(y.Kinds)
           && string.Equals(x.Address, y.Address, StringComparison.Ordinal)
           && string.Equals(x.AddressDisplay, y.AddressDisplay, StringComparison.Ordinal)
           && string.Equals(x.StatusText, y.StatusText, StringComparison.Ordinal)
           && x.IsOnline == y.IsOnline
           && x.IsHistorical == y.IsHistorical
           && x.Macs.Count == y.Macs.Count
           && x.Macs.SequenceEqual(y.Macs, StringComparer.OrdinalIgnoreCase)
           && string.Equals(x.EndpointId, y.EndpointId, StringComparison.Ordinal)
           && string.Equals(x.DeviceId, y.DeviceId, StringComparison.OrdinalIgnoreCase)
           && x.AddressSource == y.AddressSource
           && x.CanWake == y.CanWake
           && x.IsBound == y.IsBound
           && x.IsProjecting == y.IsProjecting
           && x.LayoutSlotIndex == y.LayoutSlotIndex
           && x.IsLocalMachine == y.IsLocalMachine
           && string.Equals(x.PrimaryActionText, y.PrimaryActionText, StringComparison.Ordinal)
           && string.Equals(x.SecondaryActionText, y.SecondaryActionText, StringComparison.Ordinal)
           && x.ChannelRows.Count == y.ChannelRows.Count
           && x.ChannelRows.Zip(y.ChannelRows).All(p => DeviceChannelRow.RowEqual(p.First, p.Second));

    private void NotifyActions()
    {
        Notify(nameof(PrimaryActionText));
        Notify(nameof(SecondaryActionText));
        Notify(nameof(PrimaryActionIcon));
        Notify(nameof(SecondaryActionIcon));
        Notify(nameof(PrimaryActionVisible));
        Notify(nameof(SecondaryActionVisible));
        Notify(nameof(PrimaryActionColumn));
        Notify(nameof(PrimaryActionColumnSpan));
        Notify(nameof(WakeActionColumn));
        Notify(nameof(WakeActionColumnSpan));
        Notify(nameof(SecondaryActionColumn));
        Notify(nameof(SecondaryActionColumnSpan));
        Notify(nameof(PrimaryOpColumnSpan));
        Notify(nameof(SecondaryOpColumnSpan));
        Notify(nameof(WakeVisible));
        Notify(nameof(CanWake));
        Notify(nameof(WakeEnabled));
        Notify(nameof(WakeOpacity));
        Notify(nameof(WakeTip));
    }

    private void Notify(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Notify(name!);
        return true;
    }
}

/// <summary>
/// 设备展示地址的来源与可信度（数值越小越可信）。
/// 只有 <see cref="Link"/> / <see cref="ProxyObserved"/> 是「与该机实际通信过的地址」；
/// 自报与服务端出口地址只能兜底展示，必须标注。
/// </summary>
public static class DeviceAddressSource
{
    public const int Unknown = 0;
    /// <summary>本机与该设备之间的 TCP socket 实测地址。</summary>
    public const int Link = 1;
    /// <summary>中继节点与被代注册设备之间实测（代注册场景，局域网内可达）。</summary>
    public const int ProxyObserved = 2;
    /// <summary>设备自己上报的网卡候选，可能是虚拟网卡。</summary>
    public const int SelfReported = 3;
    /// <summary>信令服务看到的 WS 出口地址（NAT 后为网关，不是设备 IP）。</summary>
    public const int ServerExit = 4;
}
