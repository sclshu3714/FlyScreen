using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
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

    /// <summary>0=本地 1=远程 2=服务。</summary>
    private int _kind;
    public int Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            Notify(nameof(KindLabel));
            Notify(nameof(IsKindRemote));
            Notify(nameof(IsKindService));
            NotifyActions();
        }
    }

    private string _address = "—";
    public string Address { get => _address; set => Set(ref _address, value); }

    private string _statusText = "";
    public string StatusText { get => _statusText; set => Set(ref _statusText, value); }

    private bool _isOnline;
    public bool IsOnline { get => _isOnline; set => Set(ref _isOnline, value); }

    private bool _isLocalMachine;
    public bool IsLocalMachine
    {
        get => _isLocalMachine;
        set
        {
            if (!Set(ref _isLocalMachine, value)) return;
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

    private int? _rttMs;
    public int? RttMs { get => _rttMs; set => Set(ref _rttMs, value); }

    public DiscoveredPeer? Peer { get; set; }

    public const int KindLocal = 0;
    public const int KindRemote = 1;
    public const int KindService = 2;

    public string KindLabel => Kind switch
    {
        KindRemote => "远程",
        KindService => "服务",
        _ => "本地"
    };

    public bool IsKindRemote => Kind == KindRemote;
    public bool IsKindService => Kind == KindService;

    /// <summary>
    /// 主操作按钮文案（ToolTip / 无障碍）。
    /// 布局中的局域网电脑与远程/服务一样走「投影」：请对端作 Host，推到所选 Sink。
    /// </summary>
    public string PrimaryActionText
    {
        get
        {
            if (Kind == KindLocal)
            {
                if (IsLocalMachine) return "定位";
                // 已在布局：控制端可主动请对端投影（与远程/服务同一套 Toggle）
                if (LayoutSlotIndex >= 0)
                    return IsProjecting ? "停止投影" : "投影";
                return "添加";
            }
            if (Kind is KindRemote or KindService)
                return IsProjecting ? "停止投影" : "投影";
            return "测试";
        }
    }

    public string SecondaryActionText
    {
        get
        {
            if (Kind == KindLocal && LayoutSlotIndex >= 0 && !IsLocalMachine)
                return "移除";
            // 设备管理直接投影不再走布局绑定；旧绑定仍可「解除」
            if ((Kind == KindRemote || Kind == KindService) && IsBound && !IsProjecting)
                return "解除";
            return "";
        }
    }

    /// <summary>主操作 Theme 图标码（<c>icon.*</c>）。</summary>
    public string PrimaryActionIcon
    {
        get
        {
            if (Kind == KindLocal)
            {
                if (IsLocalMachine) return Ui.Theme.Icons.IconCodes.Target;
                if (LayoutSlotIndex >= 0)
                    return IsProjecting ? Ui.Theme.Icons.IconCodes.Stop : Ui.Theme.Icons.IconCodes.CircleOutline;
                return Ui.Theme.Icons.IconCodes.Add;
            }
            if (Kind is KindRemote or KindService)
                return IsProjecting ? Ui.Theme.Icons.IconCodes.Stop : Ui.Theme.Icons.IconCodes.CircleOutline;
            return Ui.Theme.Icons.IconCodes.Bolt;
        }
    }

    public string SecondaryActionIcon
    {
        get
        {
            if (string.IsNullOrEmpty(SecondaryActionText)) return "";
            return Ui.Theme.Icons.IconCodes.Minus;
        }
    }

    public bool PrimaryActionVisible =>
        Kind != KindLocal || !IsLocalMachine || LayoutSlotIndex >= 0;

    public bool SecondaryActionVisible => !string.IsNullOrEmpty(SecondaryActionText);

    /// <summary>仅一个操作时，主按钮拉满与双按钮同宽。</summary>
    public bool PrimaryActionStretch => PrimaryActionVisible && !SecondaryActionVisible;

    /// <summary>操作区 3 列网格中主按钮的 ColumnSpan（单钮=3，双钮=1）。</summary>
    public int PrimaryActionColumnSpan => PrimaryActionStretch ? 3 : 1;

    /// <summary>同一 Id 的行只改字段，不换对象。</summary>
    public void CopyFrom(DeviceInventoryItem other)
    {
        Id = other.Id;
        Name = other.Name;
        Kind = other.Kind;
        Address = other.Address;
        StatusText = other.StatusText;
        IsOnline = other.IsOnline;
        IsLocalMachine = other.IsLocalMachine;
        LayoutSlotIndex = other.LayoutSlotIndex;
        LayoutPositionLabel = other.LayoutPositionLabel;
        IsBound = other.IsBound;
        IsProjecting = other.IsProjecting;
        BoundPositionLabel = other.BoundPositionLabel;
        BoundLocalDeviceId = other.BoundLocalDeviceId;
        EndpointId = other.EndpointId;
        RttMs = other.RttMs;
        Peer = other.Peer;
    }

    /// <summary>
    /// 内容未变则跳过。同一 Id 原地改属性；只在增删或换行时改集合，避免整行重画闪烁。
    /// </summary>
    public static bool ReplaceIfChanged(
        ObservableCollection<DeviceInventoryItem> dest,
        IReadOnlyList<DeviceInventoryItem> next)
    {
        if (RowsEqual(dest, next))
            return false;

        var changed = false;
        for (var i = 0; i < next.Count; i++)
        {
            var incoming = next[i];
            if (i < dest.Count && string.Equals(dest[i].Id, incoming.Id, StringComparison.Ordinal))
            {
                if (!RowEqual(dest[i], incoming))
                {
                    dest[i].CopyFrom(incoming);
                    changed = true;
                }
                continue;
            }

            var found = -1;
            for (var j = i + 1; j < dest.Count; j++)
            {
                if (string.Equals(dest[j].Id, incoming.Id, StringComparison.Ordinal))
                {
                    found = j;
                    break;
                }
            }

            if (found >= 0)
            {
                var item = dest[found];
                dest.RemoveAt(found);
                if (!RowEqual(item, incoming))
                    item.CopyFrom(incoming);
                dest.Insert(i, item);
            }
            else if (i < dest.Count)
                dest[i] = incoming;
            else
                dest.Add(incoming);

            changed = true;
        }

        while (dest.Count > next.Count)
        {
            dest.RemoveAt(dest.Count - 1);
            changed = true;
        }

        return changed;
    }

    private static bool RowsEqual(
        IReadOnlyList<DeviceInventoryItem> a,
        IReadOnlyList<DeviceInventoryItem> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (!RowEqual(a[i], b[i]))
                return false;
        }

        return true;
    }

    private static bool RowEqual(DeviceInventoryItem x, DeviceInventoryItem y)
        => string.Equals(x.Id, y.Id, StringComparison.Ordinal)
           && string.Equals(x.Name, y.Name, StringComparison.Ordinal)
           && x.Kind == y.Kind
           && string.Equals(x.Address, y.Address, StringComparison.Ordinal)
           && string.Equals(x.StatusText, y.StatusText, StringComparison.Ordinal)
           && x.IsOnline == y.IsOnline
           && x.IsBound == y.IsBound
           && x.IsProjecting == y.IsProjecting
           && x.LayoutSlotIndex == y.LayoutSlotIndex
           && x.IsLocalMachine == y.IsLocalMachine
           && string.Equals(x.PrimaryActionText, y.PrimaryActionText, StringComparison.Ordinal)
           && string.Equals(x.SecondaryActionText, y.SecondaryActionText, StringComparison.Ordinal);

    private void NotifyActions()
    {
        Notify(nameof(PrimaryActionText));
        Notify(nameof(SecondaryActionText));
        Notify(nameof(PrimaryActionIcon));
        Notify(nameof(SecondaryActionIcon));
        Notify(nameof(PrimaryActionVisible));
        Notify(nameof(SecondaryActionVisible));
        Notify(nameof(PrimaryActionStretch));
        Notify(nameof(PrimaryActionColumnSpan));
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
