namespace FlyScreen.Services.Messaging;

/// <summary>应用内消息类型。</summary>
public enum AppMessageKind
{
    /// <summary>投影从机申请同步声音或远程控制。</summary>
    ProjectionFeatureRequest = 1
}

/// <summary>一条待处理或历史消息。</summary>
public sealed class AppMessageItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public AppMessageKind Kind { get; init; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    /// <summary>投影功能申请：对端机器名。</summary>
    public string? Peer { get; set; }
    public string? SessionId { get; set; }
    public string? RequestId { get; set; }
    public int Feature { get; set; }
    public bool Handled { get; set; }
}

/// <summary>
/// 主窗消息收件箱：角标未读数、列表、处理移除。
/// 进程内共享；不落盘。
/// </summary>
public sealed class AppMessageInbox
{
    private readonly object _gate = new();
    private readonly List<AppMessageItem> _items = new();

    public static AppMessageInbox Shared { get; } = new();

    /// <summary>未处理条数变化；参数为当前未读数。</summary>
    public event Action<int>? Changed;

    /// <summary>新消息加入（供右下角 Toast）。</summary>
    public event Action<AppMessageItem>? Added;

    public int UnreadCount
    {
        get
        {
            lock (_gate)
                return _items.Count(i => !i.Handled);
        }
    }

    public IReadOnlyList<AppMessageItem> Snapshot()
    {
        lock (_gate)
            return _items.ToList();
    }

    public AppMessageItem Add(AppMessageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (_gate)
        {
            // 同 RequestId 去重
            if (!string.IsNullOrEmpty(item.RequestId))
            {
                var exist = _items.FindIndex(i =>
                    !i.Handled
                    && string.Equals(i.RequestId, item.RequestId, StringComparison.OrdinalIgnoreCase));
                if (exist >= 0)
                    return _items[exist];
            }

            _items.Insert(0, item);
        }

        try { Added?.Invoke(item); } catch { /* ignore */ }
        RaiseChanged();
        return item;
    }

    public bool TryGet(string id, out AppMessageItem? item)
    {
        lock (_gate)
        {
            item = _items.FirstOrDefault(i =>
                string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            return item != null;
        }
    }

    public bool TryGetByRequestId(string requestId, out AppMessageItem? item)
    {
        lock (_gate)
        {
            item = _items.FirstOrDefault(i =>
                !i.Handled
                && string.Equals(i.RequestId, requestId, StringComparison.OrdinalIgnoreCase));
            return item != null;
        }
    }

    /// <summary>处理并移除；返回是否找到。</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            var idx = _items.FindIndex(i =>
                string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;
            _items.RemoveAt(idx);
        }

        RaiseChanged();
        return true;
    }

    public bool RemoveByRequestId(string requestId)
    {
        lock (_gate)
        {
            var idx = _items.FindIndex(i =>
                string.Equals(i.RequestId, requestId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return false;
            _items.RemoveAt(idx);
        }

        RaiseChanged();
        return true;
    }

    public void ClearHandled()
    {
        lock (_gate)
            _items.RemoveAll(i => i.Handled);
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        var n = UnreadCount;
        try { Changed?.Invoke(n); } catch { /* ignore */ }
    }
}
