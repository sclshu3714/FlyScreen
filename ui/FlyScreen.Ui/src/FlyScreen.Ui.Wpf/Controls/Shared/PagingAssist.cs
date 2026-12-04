using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;

namespace FlyScreen.Ui.Controls;

/// <summary>客户端分页切片：原始源 → 当前页 ObservableCollection。</summary>
public sealed class PagingController
{
    private IEnumerable? _rawSource;
    private INotifyCollectionChanged? _rawNotify;
    private readonly ObservableCollection<object?> _pageItems = new();
    private EventHandler? _rawChanged;

    public int TotalCount { get; private set; }
    public int PageCount { get; private set; } = 1;
    public IEnumerable PageItems => _pageItems;

    public event EventHandler? RawCollectionChanged
    {
        add => _rawChanged += value;
        remove => _rawChanged -= value;
    }

    public void SetRawSource(IEnumerable? source)
    {
        if (ReferenceEquals(_rawSource, source)) return;
        if (_rawNotify is not null)
            _rawNotify.CollectionChanged -= OnRawChanged;
        _rawSource = source;
        _rawNotify = source as INotifyCollectionChanged;
        if (_rawNotify is not null)
            _rawNotify.CollectionChanged += OnRawChanged;
    }

    public void Refresh(bool enabled, int pageSize, int pageIndex)
    {
        pageSize = Math.Max(1, pageSize);
        var list = Materialize(_rawSource);
        TotalCount = list.Count;
        PageCount = TotalCount == 0 ? 1 : (int)Math.Ceiling(TotalCount / (double)pageSize);
        pageIndex = Math.Clamp(pageIndex, 1, Math.Max(1, PageCount));

        _pageItems.Clear();
        if (!enabled)
        {
            foreach (var item in list)
                _pageItems.Add(item);
            return;
        }

        var skip = (pageIndex - 1) * pageSize;
        foreach (var item in list.Skip(skip).Take(pageSize))
            _pageItems.Add(item);
    }

    private void OnRawChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => _rawChanged?.Invoke(this, EventArgs.Empty);

    private static List<object?> Materialize(IEnumerable? source)
    {
        if (source is null) return [];
        var list = new List<object?>();
        foreach (var item in source)
            list.Add(item);
        return list;
    }
}

/// <summary>PaginationBar 与分页状态同步。</summary>
public static class PagingChrome
{
    public static void Sync(PaginationBar? pager, PagingController controller, bool enabled, int pageSize, int pageIndex)
    {
        if (pager is null) return;
        pager.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled) return;
        pager.SyncFromTotal(controller.TotalCount, pageSize);
        if (pager.PageIndex != pageIndex)
            pager.PageIndex = pageIndex;
    }
}
