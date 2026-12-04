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

    public static List<string> Normalize(IEnumerable<string?> slots)
    {
        var names = NonEmptyNames(slots).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxSlots).ToList();
        while (names.Count < MaxSlots)
            names.Add("");
        return names;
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

    /// <summary>
    /// 面向指定对端裁剪布局：只保留本机、对端，以及 <paramref name="includeThirdParty"/> 认可的互通第三方。
    /// 保持源槽位中的相对顺序；不要求绝对槽位一致。
    /// </summary>
    public static List<string> FilterForPeer(
        IReadOnlyList<string?> slots,
        string localName,
        string peerName,
        Func<string, bool>? includeThirdParty = null)
    {
        var local = (localName ?? "").Trim();
        var peer = (peerName ?? "").Trim();
        var filtered = new List<string>(MaxSlots);
        foreach (var n in NonEmptyNames(slots))
        {
            if (string.Equals(n, local, StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, peer, StringComparison.OrdinalIgnoreCase)
                || (includeThirdParty?.Invoke(n) ?? false))
            {
                if (filtered.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)))
                    continue;
                filtered.Add(n);
            }
        }

        while (filtered.Count < MaxSlots)
            filtered.Add("");
        return filtered;
    }

    /// <summary>
    /// 按对端给出的相对顺序更新本机槽位：只调整共有设备次序，可追加对端带来的新名；
    /// 不在对端列表中的本机名，由 <paramref name="keepIfNotInRemote"/> 决定保留或清除（用于清掉不通的陈旧项）。
    /// </summary>
    public static List<string> ApplyRelativeOrder(
        IReadOnlyList<string?> localSlots,
        IReadOnlyList<string?> remoteOrder,
        Func<string, bool>? keepIfNotInRemote = null)
    {
        var remoteNames = NonEmptyNames(remoteOrder)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxSlots)
            .ToList();
        var remoteSet = new HashSet<string>(remoteNames, StringComparer.OrdinalIgnoreCase);

        var kept = new List<string>(MaxSlots);
        foreach (var n in NonEmptyNames(localSlots))
        {
            if (kept.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (remoteSet.Contains(n) || (keepIfNotInRemote?.Invoke(n) ?? true))
                kept.Add(n);
        }

        foreach (var n in remoteNames)
        {
            if (kept.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (kept.Count >= MaxSlots)
                break;
            kept.Add(n);
        }

        // 共有名在 kept 中的子序列改为 remoteNames 顺序；其他名槽位相对位置不变
        var positions = new List<int>();
        for (var i = 0; i < kept.Count; i++)
        {
            if (remoteSet.Contains(kept[i]))
                positions.Add(i);
        }

        var ordered = new List<string>(positions.Count);
        foreach (var n in remoteNames)
        {
            if (kept.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)))
                ordered.Add(n);
        }

        var limit = Math.Min(positions.Count, ordered.Count);
        for (var i = 0; i < limit; i++)
            kept[positions[i]] = ordered[i];

        while (kept.Count < MaxSlots)
            kept.Add("");
        if (kept.Count > MaxSlots)
            kept = kept.Take(MaxSlots).ToList();
        return kept;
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
