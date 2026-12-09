namespace FlyScreen.Services.Input;

/// <summary>
/// 跟踪已转发/已注入仍处于 Down 的按键；离开对端、断线、关闭回控时补发 KeyUp，避免 Ctrl/Alt/Shift/Win 粘滞。
/// Fn 多数笔记本不产生标准 VK，仅在能解析为 VK 时随普通键一并跟踪。
/// </summary>
public sealed class RemoteKeyboardState
{
    /// <summary>左右 Ctrl/Alt/Shift/Win 及通用 VK（与 Windows ModifierKeyRelease.All 对齐）。</summary>
    public static readonly (ushort Vk, bool Extended)[] Modifiers =
    [
        (0xA2, false), // VK_LCONTROL
        (0xA3, true),  // VK_RCONTROL
        (0x11, false), // VK_CONTROL
        (0xA4, false), // VK_LMENU
        (0xA5, true),  // VK_RMENU
        (0x12, false), // VK_MENU
        (0xA0, false), // VK_LSHIFT
        (0xA1, false), // VK_RSHIFT
        (0x10, false), // VK_SHIFT
        (0x5B, true),  // VK_LWIN
        (0x5C, true),  // VK_RWIN
    ];

    /// <summary>
    /// 穿边切入对端时同步「仍按住」的修饰键（仅左右键，避免与通用 VK 重复 Down）。
    /// </summary>
    public static readonly (ushort Vk, bool Extended)[] SyncModifiers =
    [
        (0xA2, false), // VK_LCONTROL
        (0xA3, true),  // VK_RCONTROL
        (0xA4, false), // VK_LMENU
        (0xA5, true),  // VK_RMENU
        (0xA0, false), // VK_LSHIFT
        (0xA1, false), // VK_RSHIFT
        (0x5B, true),  // VK_LWIN
        (0x5C, true),  // VK_RWIN
    ];

    private readonly object _gate = new();
    private readonly HashSet<(ushort Vk, bool Extended)> _down = new();

    public void Observe(ushort vk, bool down, bool extended)
    {
        if (vk == 0) return;
        lock (_gate)
        {
            var key = (vk, extended);
            if (down) _down.Add(key);
            else _down.Remove(key);
        }
    }

    public void Clear()
    {
        lock (_gate) _down.Clear();
    }

    public bool HasDown
    {
        get { lock (_gate) return _down.Count > 0; }
    }

    /// <summary>是否仍按下指定 VK（忽略 Extended 差异，便于 Ctrl/C/X 判定）。</summary>
    public bool IsDown(ushort vk)
    {
        if (vk == 0) return false;
        lock (_gate)
        {
            foreach (var (downVk, _) in _down)
            {
                if (downVk == vk) return true;
            }
        }

        return false;
    }

    /// <summary>取出当前 Down 集合并清空；再与修饰键并集，供补发 KeyUp。</summary>
    public List<(ushort Vk, bool Extended)> DrainForRelease(bool includeAllModifiers = true)
    {
        List<(ushort Vk, bool Extended)> tracked;
        lock (_gate)
        {
            tracked = _down.ToList();
            _down.Clear();
        }

        if (!includeAllModifiers)
            return tracked;

        var set = new HashSet<(ushort Vk, bool Extended)>(tracked);
        foreach (var m in Modifiers)
            set.Add(m);
        return set.ToList();
    }

    /// <summary>补发 KeyUp（down=false）。</summary>
    public void Flush(Action<ushort, bool, bool> sendKey, bool includeAllModifiers = true)
    {
        foreach (var (vk, ext) in DrainForRelease(includeAllModifiers))
        {
            try { sendKey(vk, false, ext); }
            catch { /* ignore */ }
        }
    }
}
