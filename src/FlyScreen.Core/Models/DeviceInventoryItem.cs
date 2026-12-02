using System.Collections.ObjectModel;
using FlyScreen.Services.Network;

namespace FlyScreen.Models;

/// <summary>
/// 设备管理全量清单行（本地 / 远程 / 服务）。纯 UI 模型，不进协议。
/// </summary>
public sealed class DeviceInventoryItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>0=本地 1=远程 2=服务。</summary>
    public int Kind { get; set; }
    public string Address { get; set; } = "—";
    public string StatusText { get; set; } = "";
    public bool IsOnline { get; set; }
    public bool IsLocalMachine { get; set; }
    /// <summary>本地：布局槽位索引；-1 未加入。</summary>
    public int LayoutSlotIndex { get; set; } = -1;
    public string LayoutPositionLabel { get; set; } = "";
    /// <summary>远程：是否已绑定到布局（旧路径；设备管理直接投影不再依赖）。</summary>
    public bool IsBound { get; set; }
    /// <summary>远程：当前是否正在向本机投影。</summary>
    public bool IsProjecting { get; set; }
    public string BoundPositionLabel { get; set; } = "";
    public string BoundLocalDeviceId { get; set; } = "";
    /// <summary>服务：ConnectionEndpoint.Id。</summary>
    public string EndpointId { get; set; } = "";
    public int? RttMs { get; set; }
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

    /// <summary>
    /// 内容未变则跳过。变更时用 Replace/Add/Remove 差分更新，避免 Clear（Reset）
    /// 与 ListBox CollectionView 枚举冲突，也避免 DeferRefresh 期间改集合抛错。
    /// </summary>
    public static bool ReplaceIfChanged(
        ObservableCollection<DeviceInventoryItem> dest,
        IReadOnlyList<DeviceInventoryItem> next)
    {
        if (RowsEqual(dest, next))
            return false;

        var i = 0;
        for (; i < next.Count; i++)
        {
            if (i < dest.Count)
            {
                if (!RowEqual(dest[i], next[i]))
                    dest[i] = next[i];
            }
            else
                dest.Add(next[i]);
        }

        while (dest.Count > next.Count)
            dest.RemoveAt(dest.Count - 1);

        return true;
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
           && string.Equals(x.PrimaryActionText, y.PrimaryActionText, StringComparison.Ordinal)
           && string.Equals(x.SecondaryActionText, y.SecondaryActionText, StringComparison.Ordinal);
}
