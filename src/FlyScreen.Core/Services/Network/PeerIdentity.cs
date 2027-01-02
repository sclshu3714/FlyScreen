namespace FlyScreen.Services.Network;

/// <summary>
/// 对端身份比较：布局 / 穿边目标用 <c>dev:{deviceId}</c>，
/// CursorOwner、断线、组字回执等线路事件仍可能带机器名。
/// 只做字符串相等会把同一台机器判成两台，控制端误放下远端控制（表现为穿不回来、鼠标自己跳回本机）。
/// </summary>
public static class PeerIdentity
{
    public static bool EqualsKey(string? a, string? b)
    {
        var x = (a ?? "").Trim();
        var y = (b ?? "").Trim();
        if (x.Length == 0 || y.Length == 0) return false;
        return string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 已解析出的设备 Id / 显示名是否指向同一台。
    /// 两边都有设备 Id 时只比 Id（同名两台不能靠显示名合并）；否则退回显示名。
    /// </summary>
    public static bool SameResolved(
        string? a, string? b,
        string? deviceIdA, string? deviceIdB,
        string? displayA, string? displayB)
    {
        if (EqualsKey(a, b)) return true;

        var ida = (deviceIdA ?? "").Trim();
        var idb = (deviceIdB ?? "").Trim();
        if (ida.Length > 0 && idb.Length > 0)
            return string.Equals(ida, idb, StringComparison.OrdinalIgnoreCase);

        var da = (displayA ?? "").Trim();
        var db = (displayB ?? "").Trim();
        if (da.Length == 0 || db.Length == 0) return false;
        // 显示名若仍是身份键，不能当机器名互比
        if (PeerId.IsDeviceKey(da) || PeerId.IsDeviceKey(db))
            return EqualsKey(da, db);
        return string.Equals(da, db, StringComparison.OrdinalIgnoreCase);
    }
}
