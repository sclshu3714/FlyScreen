using System.ComponentModel;
using System.Runtime.CompilerServices;
using FlyScreen.Helpers.Localization;

namespace FlyScreen.Models;

public sealed class MachineSlot : INotifyPropertyChanged
{
    private string _name = "";
    private bool _enabled;
    private bool _isLocal;
    private bool _isSelected;
    private bool _isDropTarget;
    private string _statusText = Loc.T("Slot.RetryConnect");
    private bool _outboundOk;
    private bool _inboundOk;
    private string _resolvedIp = "";

    private int _index;
    /// <summary>本机卡槽 Index；用于单向连接箭头相对布局左右摆放。</summary>
    private int _localLayoutIndex = -1;

    public int Index
    {
        get => _index;
        set
        {
            if (_index == value) return;
            _index = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PositionLabel));
            if (!IsLocal && IsLinkOneWay)
                RefreshStatus();
        }
    }

    private bool _twoRow;

    /// <summary>单行：左→右；双行：左上/右上/左下/右下。</summary>
    public string PositionLabel
    {
        get
        {
            if (_twoRow)
            {
                return Index switch
                {
                    0 => "左上",
                    1 => "右上",
                    2 => "左下",
                    3 => "右下",
                    _ => $"#{Index + 1}"
                };
            }

            return Index switch
            {
                0 => "最左",
                1 => "中左",
                2 => "中右",
                3 => "最右",
                _ => $"#{Index + 1}"
            };
        }
    }

    public bool IsTwoRow => _twoRow;

    public void SetLayoutHint(bool twoRow)
    {
        if (_twoRow == twoRow) return;
        _twoRow = twoRow;
        OnPropertyChanged(nameof(PositionLabel));
        OnPropertyChanged(nameof(IsTwoRow));
        if (!IsLocal && IsLinkOneWay)
            RefreshStatus();
    }

    /// <summary>同步各槽「本机所在 Index」，供单向箭头按左右邻位摆放。</summary>
    public static void SyncLocalLayoutIndices(IEnumerable<MachineSlot> slots)
    {
        var list = slots as IList<MachineSlot> ?? slots.ToList();
        var localIndex = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].IsLocal)
            {
                localIndex = list[i].Index;
                break;
            }
        }

        foreach (var slot in list)
            slot.SetLocalLayoutIndex(localIndex);
    }

    private void SetLocalLayoutIndex(int localIndex)
    {
        if (_localLayoutIndex == localIndex) return;
        _localLayoutIndex = localIndex;
        if (!IsLocal && IsLinkOneWay)
            RefreshStatus();
    }

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(CanRemove));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(ShowRetryConnect));
            OnPropertyChanged(nameof(ShowStatusPlain));
            NotifyCardComputed();
        }
    }

    /// <summary>只读展示用；空位显示占位文案。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(_name) ? "（空位）" : _name;

    private string _deviceId = "";

    /// <summary>
    /// 该格绑定的对端身份键（<c>dev:{deviceId}</c>，旧配置等于机器名）。
    /// 同名同 IP 的两台机器靠它各自占一格；显示仍用 <see cref="Name"/>。
    /// </summary>
    public string DeviceId
    {
        get => _deviceId;
        set
        {
            var v = value ?? "";
            if (_deviceId == v) return;
            _deviceId = v;
            OnPropertyChanged();
        }
    }

    private string _addressHint = "";

    /// <summary>布局里出现同名机器时，名称下方的小字地址（IP），用于区分是哪一台。</summary>
    public string AddressHint
    {
        get => _addressHint;
        set
        {
            var v = value ?? "";
            if (_addressHint == v) return;
            _addressHint = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasAddressHint));
        }
    }

    public bool HasAddressHint => !string.IsNullOrWhiteSpace(_addressHint);

    /// <summary>按同名组重算小字地址：只有同名机器才显示，其它保持干净。</summary>
    public static void SyncAddressHints(IEnumerable<MachineSlot> slots)
    {
        var list = slots as IList<MachineSlot> ?? slots.ToList();
        var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in list)
        {
            if (slot.IsLocal || slot.IsEmpty) continue;
            groups.TryGetValue(slot.Name, out var count);
            groups[slot.Name] = count + 1;
        }

        foreach (var slot in list)
        {
            if (slot.IsLocal || slot.IsEmpty)
            {
                slot.AddressHint = "";
                continue;
            }

            slot.AddressHint = groups.TryGetValue(slot.Name, out var count) && count > 1
                ? HostOf(slot.ResolvedIp)
                : "";
        }
    }

    /// <summary>地址里只取主机部分：IPv6 去方括号、IPv4 去端口。</summary>
    public static string HostOf(string? address)
    {
        var text = (address ?? "").Trim();
        if (text.Length == 0 || text == "—") return "";
        if (text.StartsWith('['))
        {
            var end = text.IndexOf(']');
            return end > 0 ? text[1..end] : text;
        }

        var colon = text.LastIndexOf(':');
        var first = text.IndexOf(':');
        return colon > 0 && colon == first ? text[..colon] : text;
    }

    public bool IsEmpty => string.IsNullOrWhiteSpace(_name);

    /// <summary>本机不可移除；有名称的对端可从布局中拿掉，之后可从发现再添加。</summary>
    public bool CanRemove => !IsLocal && !string.IsNullOrWhiteSpace(_name);

    public bool Enabled
    {
        get => _enabled;
        set { if (_enabled != value) { _enabled = value; OnPropertyChanged(); } }
    }

    public bool IsLocal
    {
        get => _isLocal;
        set
        {
            if (_isLocal == value) return;
            _isLocal = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplaySubtitle));
            OnPropertyChanged(nameof(CanRemove));
            OnPropertyChanged(nameof(ShowRetryConnect));
            OnPropertyChanged(nameof(ShowStatusPlain));
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    /// <summary>布局拖拽时，指针下方的可交换目标格高亮。</summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        set
        {
            if (_isDropTarget == value) return;
            _isDropTarget = value;
            OnPropertyChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (_statusText == value) return;
            _statusText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CardStatus));
        }
    }

    public bool OutboundOk
    {
        get => _outboundOk;
        set { if (_outboundOk != value) { _outboundOk = value; OnPropertyChanged(); RefreshStatus(); } }
    }

    public bool InboundOk
    {
        get => _inboundOk;
        set { if (_inboundOk != value) { _inboundOk = value; OnPropertyChanged(); RefreshStatus(); } }
    }

    /// <summary>未连接的布局对端：显示「未连接」可点重试。</summary>
    public bool ShowRetryConnect =>
        !IsLocal && !IsEmpty && !OutboundOk && !InboundOk && !ShowAsRemotePrimary;

    /// <summary>与 <see cref="ShowRetryConnect"/> 互斥，供 Avalonia/绑定无需取反。</summary>
    public bool ShowStatusPlain => !ShowRetryConnect;

    /// <summary>卡片状态色：本机 / 双向已连接 → 绿色。</summary>
    public bool IsLinkActive => IsLocal || (OutboundOk && InboundOk);

    /// <summary>卡片状态色：仅单向连通 → 蓝色。</summary>
    public bool IsLinkOneWay => !IsLocal && (OutboundOk ^ InboundOk);

    /// <summary>卡片状态色：未连接 → 灰色。</summary>
    public bool IsLinkIdle => !IsLinkActive && !IsLinkOneWay;

    public string ResolvedIp
    {
        get => _resolvedIp;
        set { if (_resolvedIp != value) { _resolvedIp = value; OnPropertyChanged(); } }
    }

    private string _boundRemotesText = "";
    private bool _hasActiveRemote;
    private string _activeRemoteId = "";
    private string _activeRemoteName = "";
    private string _activeRemoteStatusText = "";
    private string _activeRemoteModeLabel = "";
    private string _activeRemoteBindHint = "";
    private bool _activeRemoteIsProjecting;
    private bool _canSwitchRemote;
    private int _boundRemoteCount;
    private bool _showAsRemotePrimary;

    /// <summary>挂在本槽位下的远程/中转设备摘要（仅本机展示）。</summary>
    public string BoundRemotesText
    {
        get => _boundRemotesText;
        set
        {
            var v = value ?? "";
            if (_boundRemotesText == v) return;
            _boundRemotesText = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasBoundRemotes));
        }
    }

    public bool HasBoundRemotes => !string.IsNullOrWhiteSpace(_boundRemotesText);

    public bool HasActiveRemote
    {
        get => _hasActiveRemote;
        set
        {
            if (_hasActiveRemote == value) return;
            _hasActiveRemote = value;
            OnPropertyChanged();
            NotifyCardComputed();
        }
    }

    public string ActiveRemoteId
    {
        get => _activeRemoteId;
        set { if (_activeRemoteId == value) return; _activeRemoteId = value ?? ""; OnPropertyChanged(); }
    }

    public string ActiveRemoteName
    {
        get => _activeRemoteName;
        set
        {
            var v = value ?? "";
            if (_activeRemoteName == v) return;
            _activeRemoteName = v;
            OnPropertyChanged();
            NotifyCardComputed();
        }
    }

    public string ActiveRemoteStatusText
    {
        get => _activeRemoteStatusText;
        set
        {
            var v = value ?? "";
            if (_activeRemoteStatusText == v) return;
            _activeRemoteStatusText = v;
            OnPropertyChanged();
            NotifyCardComputed();
        }
    }

    public string ActiveRemoteModeLabel
    {
        get => _activeRemoteModeLabel;
        set { if (_activeRemoteModeLabel == value) return; _activeRemoteModeLabel = value ?? ""; OnPropertyChanged(); }
    }

    public string ActiveRemoteBindHint
    {
        get => _activeRemoteBindHint;
        set { if (_activeRemoteBindHint == value) return; _activeRemoteBindHint = value ?? ""; OnPropertyChanged(); }
    }

    public bool ActiveRemoteIsProjecting
    {
        get => _activeRemoteIsProjecting;
        set
        {
            if (_activeRemoteIsProjecting == value) return;
            _activeRemoteIsProjecting = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowAsRemotePrimary));
            NotifyCardComputed();
        }
    }

    public bool CanSwitchRemote
    {
        get => _canSwitchRemote;
        set { if (_canSwitchRemote == value) return; _canSwitchRemote = value; OnPropertyChanged(); }
    }

    public int BoundRemoteCount
    {
        get => _boundRemoteCount;
        set { if (_boundRemoteCount == value) return; _boundRemoteCount = value; OnPropertyChanged(); }
    }

    /// <summary>投影中：远程升为主卡内容。</summary>
    public bool ShowAsRemotePrimary
    {
        get => _showAsRemotePrimary;
        set
        {
            if (_showAsRemotePrimary == value) return;
            _showAsRemotePrimary = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowRetryConnect));
            OnPropertyChanged(nameof(ShowStatusPlain));
            NotifyCardComputed();
        }
    }

    public bool ShowRemoteSubCard => HasActiveRemote && !ShowAsRemotePrimary;
    public bool ShowHostHint => ShowAsRemotePrimary;
    public string CardTitle => ShowAsRemotePrimary ? ActiveRemoteName : DisplayName;
    public string CardStatus => ShowAsRemotePrimary
        ? (string.IsNullOrWhiteSpace(ActiveRemoteStatusText) ? Loc.T("Remote.Projecting") : ActiveRemoteStatusText)
        : StatusText;
    public string CardHostHint => ShowAsRemotePrimary && !string.IsNullOrWhiteSpace(Name)
        ? string.Format(Loc.T("Remote.BoundHost"), Name)
        : "";
    public string CardEdgeHint => ShowAsRemotePrimary ? Loc.T("Remote.EdgeToRemote") : "";

    public void ClearRemoteCard()
    {
        BoundRemotesText = "";
        HasActiveRemote = false;
        ActiveRemoteId = "";
        ActiveRemoteName = "";
        ActiveRemoteStatusText = "";
        ActiveRemoteModeLabel = "";
        ActiveRemoteBindHint = "";
        ActiveRemoteIsProjecting = false;
        CanSwitchRemote = false;
        BoundRemoteCount = 0;
        ShowAsRemotePrimary = false;
    }

    private void NotifyCardComputed()
    {
        OnPropertyChanged(nameof(ShowRemoteSubCard));
        OnPropertyChanged(nameof(ShowHostHint));
        OnPropertyChanged(nameof(CardTitle));
        OnPropertyChanged(nameof(CardStatus));
        OnPropertyChanged(nameof(CardHostHint));
        OnPropertyChanged(nameof(CardEdgeHint));
        OnPropertyChanged(nameof(IsLinkActive));
        OnPropertyChanged(nameof(IsLinkOneWay));
        OnPropertyChanged(nameof(IsLinkIdle));
    }

    public string DisplaySubtitle => IsLocal ? Loc.T("Slot.Local") : StatusText;

    public void RefreshStatus()
    {
        if (IsLocal)
        {
            StatusText = Loc.T("Slot.Local");
            OnPropertyChanged(nameof(DisplaySubtitle));
            OnPropertyChanged(nameof(ShowRetryConnect));
            OnPropertyChanged(nameof(ShowStatusPlain));
            OnPropertyChanged(nameof(IsLinkActive));
            OnPropertyChanged(nameof(IsLinkOneWay));
            OnPropertyChanged(nameof(IsLinkIdle));
            return;
        }

        // 双向 TCP 都通才是「双向已连接」；只通一侧是「单向已连接」并按卡槽相对位置标方向
        if (OutboundOk && InboundOk)
            StatusText = Loc.T("Slot.Both");
        else if (InboundOk || OutboundOk)
            StatusText = FormatOneWayStatus(inboundTowardLocal: InboundOk && !OutboundOk);
        else if (IsEmpty)
            StatusText = Loc.T("Slot.Disconnected");
        else
            StatusText = Loc.T("Slot.RetryConnect");

        OnPropertyChanged(nameof(DisplaySubtitle));
        OnPropertyChanged(nameof(ShowRetryConnect));
        OnPropertyChanged(nameof(ShowStatusPlain));
        OnPropertyChanged(nameof(IsLinkActive));
        OnPropertyChanged(nameof(IsLinkOneWay));
        OnPropertyChanged(nameof(IsLinkIdle));
    }

    /// <summary>
    /// 单向箭头画在朝向本机的一侧：对端在本机左侧则箭头在文案右侧，反之在左侧。
    /// 箭头指向表示连接流向（入站朝本机 / 出站朝对端）。
    /// </summary>
    private string FormatOneWayStatus(bool inboundTowardLocal)
    {
        var label = Loc.T("Slot.OneWay");
        var peerOnLeft = IsPeerOnLeftOfLocal();
        // 入站：流向本机；出站：流向对端
        var flowRight = inboundTowardLocal ? peerOnLeft : !peerOnLeft;
        var arrow = flowRight ? "->" : "<-";
        return peerOnLeft ? $"{label} {arrow}" : $"{arrow} {label}";
    }

    /// <summary>对端是否在本机布局左侧（或同列偏上，箭头仍落在文案右侧）。</summary>
    private bool IsPeerOnLeftOfLocal()
    {
        if (_localLayoutIndex < 0)
            return true;

        if (_twoRow)
        {
            var peerCol = Index & 1;
            var localCol = _localLayoutIndex & 1;
            if (peerCol != localCol)
                return peerCol < localCol;
            return Index < _localLayoutIndex;
        }

        return Index < _localLayoutIndex;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
