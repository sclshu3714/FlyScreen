namespace FlyScreen.Services.Network;

/// <summary>布局槽位并集 / 规范化（最多 4 台）。</summary>
public static class LayoutSlotMerge
{
    public const int MaxSlots = 4;

    public static IEnumerable<string> NonEmptyNames(IEnumerable<string?> slots)
    {
        foreach (var s in slots)
        {
            var t = s?.Trim() ?? "";
            if (!string.IsNullOrEmpty(t))
                yield return t;
        }
    }

    public static int CountUnique(IEnumerable<string?> slots)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in NonEmptyNames(slots))
            set.Add(n);
        return set.Count;
    }

    /// <summary>
    /// 合并两套槽位：保留 <paramref name="primary"/> 中已有顺序，再追加 secondary 中尚未出现的名字。
    /// 唯一名超过 <see cref="MaxSlots"/> 时失败。
    /// </summary>
    public static bool TryMerge(
        IReadOnlyList<string?> primary,
        IReadOnlyList<string?> secondary,
        out List<string> result)
    {
        var names = new List<string>(MaxSlots);
        void AddRange(IEnumerable<string?> src)
        {
            foreach (var n in NonEmptyNames(src))
            {
                if (names.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)))
                    continue;
                names.Add(n);
            }
        }

        AddRange(primary);
        AddRange(secondary);
        if (names.Count > MaxSlots)
        {
            result = [];
            return false;
        }

        while (names.Count < MaxSlots)
            names.Add("");
        result = names;
        return true;
    }

    public static bool ContainsName(IEnumerable<string?> slots, string name)
        => NonEmptyNames(slots).Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>布局为空，或唯一非空槽位就是本机。</summary>
    public static bool IsOnlyLocal(IEnumerable<string?> slots, string localMachine)
    {
        var names = NonEmptyNames(slots).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return true;
        return names.Count == 1
               && string.Equals(names[0], localMachine, StringComparison.OrdinalIgnoreCase);
    }

    public static bool SameSet(IEnumerable<string?> a, IEnumerable<string?> b)
    {
        var sa = new HashSet<string>(NonEmptyNames(a), StringComparer.OrdinalIgnoreCase);
        var sb = new HashSet<string>(NonEmptyNames(b), StringComparer.OrdinalIgnoreCase);
        return sa.SetEquals(sb);
    }

    /// <summary>非空名序列是否完全一致（大小写不敏感，含顺序）。</summary>
    public static bool SameSequence(IEnumerable<string?> a, IEnumerable<string?> b)
    {
        using var ea = NonEmptyNames(a).GetEnumerator();
        using var eb = NonEmptyNames(b).GetEnumerator();
        while (true)
        {
            var ha = ea.MoveNext();
            var hb = eb.MoveNext();
            if (ha != hb) return false;
            if (!ha) return true;
            if (!string.Equals(ea.Current, eb.Current, StringComparison.OrdinalIgnoreCase))
                return false;
        }
    }

    /// <summary>四槽逐位一致（含空位；绝对格位比较，空位挪动也算变化）。</summary>
    public static bool SameSlots(IReadOnlyList<string?> a, IReadOnlyList<string?> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals((a[i] ?? "").Trim(), (b[i] ?? "").Trim(),
                    StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 面向指定对端裁剪布局：只保留本机、对端，以及 <paramref name="includeThirdParty"/> 认可的互通第三方。
    /// 被裁掉的名字留成空位，<b>绝对格位不变</b>——对端按同一格位落座，卡片位置才与发起方一致。
    /// </summary>
    public static List<string> FilterForPeer(
        IReadOnlyList<string?> slots,
        string localName,
        string peerName,
        Func<string, bool>? includeThirdParty = null)
    {
        var local = (localName ?? "").Trim();
        var peer = (peerName ?? "").Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var filtered = new List<string>(MaxSlots);
        for (var i = 0; i < MaxSlots; i++)
        {
            var n = i < slots.Count ? (slots[i] ?? "").Trim() : "";
            var keep = n.Length > 0
                       && (string.Equals(n, local, StringComparison.OrdinalIgnoreCase)
                           || string.Equals(n, peer, StringComparison.OrdinalIgnoreCase)
                           || (includeThirdParty?.Invoke(n) ?? false))
                       && seen.Add(n);
            filtered.Add(keep ? n : "");
        }

        return filtered;
    }

    /// <summary>
    /// 按原索引补齐到 4 槽：空位保留，重复名只保留首次出现。
    /// 布局同步载荷一律走这里，避免把空位压掉导致对端位置整体前移。
    /// </summary>
    public static List<string> PadTo4(IEnumerable<string?> slots)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(MaxSlots);
        foreach (var raw in slots)
        {
            if (result.Count >= MaxSlots) break;
            var n = raw?.Trim() ?? "";
            if (n.Length == 0 || !seen.Add(n))
            {
                result.Add("");
                continue;
            }

            result.Add(n);
        }

        while (result.Count < MaxSlots)
            result.Add("");
        return result;
    }

    /// <summary>
    /// 以对端槽位为绝对坐标落座：远端给出的名字占各自格位（空位保留），
    /// 本机额外成员由 <paramref name="keepIfNotInRemote"/> 决定是否塞进剩余空位。
    /// </summary>
    public static List<string> ApplyAbsoluteOrder(
        IReadOnlyList<string?> localSlots,
        IReadOnlyList<string?> remoteSlots,
        Func<string, bool>? keepIfNotInRemote = null)
    {
        var result = PadTo4(remoteSlots).ToArray();
        var used = new HashSet<string>(NonEmptyNames(result), StringComparer.OrdinalIgnoreCase);

        foreach (var raw in NonEmptyNames(localSlots))
        {
            var n = raw.Trim();
            if (used.Contains(n)) continue;
            if (!(keepIfNotInRemote?.Invoke(n) ?? false)) continue;
            var idx = Array.IndexOf(result, "");
            if (idx < 0) break;
            result[idx] = n;
            used.Add(n);
        }

        return [.. result];
    }
}

/// <summary><see cref="LayoutSyncPayload.Mode"/> 取值。</summary>
public static class LayoutSyncModes
{
    /// <summary>权威替换（移除电脑后）；不在槽位中的本机视为被踢出。</summary>
    public const int Replace = 0;

    /// <summary>并集合并（添加电脑 / 集群互联）。</summary>
    public const int Merge = 1;

    /// <summary>合并失败（并集将超过 4 台），通知发起方回滚。</summary>
    public const int MergeReject = 2;
}
