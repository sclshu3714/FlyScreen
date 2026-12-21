using FlyScreen.Models;

namespace FlyScreen.Services.Input;

/// <summary>
/// 布局里沿某一边找下一台已占用的机器。空位跳过。
/// 1×4 时 A 的右侧邻居是 B，再向右才是 C、D；2×2 时上下边同样只走一格。
/// </summary>
public static class LayoutEdge
{
    /// <summary>该格的身份键（<c>dev:{deviceId}</c>，旧配置回退机器名）：穿边目标按它定位。</summary>
    public static string? SlotKeyAt(AppSettings settings, int index)
    {
        if (index < 0 || index >= settings.MachineSlots.Count) return null;
        var name = (settings.MachineSlots[index] ?? "").Trim();
        if (name.Length == 0) return null;
        var key = settings.SlotPeerId(index);
        return key.Length > 0 ? key : name;
    }

    /// <summary>按机器名或身份键找格位。</summary>
    public static int FindIndex(AppSettings settings, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return -1;
        var n = Math.Min(4, settings.MachineSlots.Count);
        for (var i = 0; i < n; i++)
        {
            if (string.Equals(settings.SlotPeerId(i), name, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        for (var i = 0; i < n; i++)
        {
            if (string.Equals((settings.MachineSlots[i] ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    /// <param name="exitSide">-1 左、+1 右、-2 上、+2 下。</param>
    public static string? Neighbor(AppSettings settings, string? fromMachine, int exitSide)
    {
        var from = FindIndex(settings, fromMachine);
        if (from < 0 || exitSide == 0) return null;
        var horizontal = exitSide is -1 or 1;
        var dir = exitSide < 0 ? -1 : 1;
        return Neighbor(settings, from, horizontal, dir);
    }

    public static string? Neighbor(AppSettings settings, int fromIndex, bool horizontal, int dir)
    {
        var slots = new string?[4];
        var n = Math.Min(4, settings.MachineSlots.Count);
        for (var i = 0; i < n; i++)
            slots[i] = SlotKeyAt(settings, i);
        return Neighbor(slots, settings.TwoRow, settings.WrapMouse, fromIndex, horizontal, dir);
    }

    /// <summary>
    /// 使用已解析的 4 格名称（可含投影改写后的远程名）找邻居。
    /// </summary>
    public static string? Neighbor(
        string?[] slots, bool twoRow, bool wrapMouse, int fromIndex, bool horizontal, int dir)
    {
        if (slots == null || slots.Length < 4 || fromIndex < 0 || dir == 0) return null;

        var cols = twoRow ? 2 : 4;
        var rows = twoRow ? 2 : 1;
        if (fromIndex >= cols * rows) return null;
        var row = fromIndex / cols;
        var col = fromIndex % cols;

        var occupied = new List<int>();
        if (horizontal)
        {
            for (var c = 0; c < cols; c++)
            {
                if (!string.IsNullOrWhiteSpace(slots[row * cols + c]))
                    occupied.Add(c);
            }
        }
        else
        {
            for (var r = 0; r < rows; r++)
            {
                if (!string.IsNullOrWhiteSpace(slots[r * cols + col]))
                    occupied.Add(r);
            }
        }

        if (occupied.Count == 0) return null;
        var current = horizontal ? col : row;
        var myPos = occupied.IndexOf(current);
        if (myPos < 0) return null;

        int nextPos;
        if (wrapMouse)
        {
            if (occupied.Count < 2) return null;
            nextPos = (myPos + dir + occupied.Count) % occupied.Count;
        }
        else
        {
            // 未开环形：到头即止，不回绕（与设置「环形鼠标」严格一致）
            nextPos = myPos + dir;
            if (nextPos < 0 || nextPos >= occupied.Count) return null;
        }

        var target = occupied[nextPos];
        return horizontal
            ? slots[row * cols + target]
            : slots[target * cols + col];
    }
}
