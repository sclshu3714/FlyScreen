using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 列表分页宿主：拦截 ItemsSource、客户端切片、同步 PaginationBar。
/// </summary>
internal sealed class ListPagingHost
{
    private readonly Func<bool> _isEnabled;
    private readonly Func<int> _getPageSize;
    private readonly Func<int> _getPageIndex;
    private readonly Action<int> _setPageIndex;
    private readonly Action<int> _setPageCount;
    private readonly Action<int> _setTotalCount;
    private readonly Action<IEnumerable?> _setItemsSource;
    private readonly Func<IEnumerable?> _getItemsSource;
    private readonly PagingController _controller = new();
    private IEnumerable? _rawSource;
    private PaginationBar? _pager;
    private bool _applying;
    private bool _wiredPager;

    public ListPagingHost(
        Func<bool> isEnabled,
        Func<int> getPageSize,
        Func<int> getPageIndex,
        Action<int> setPageIndex,
        Action<int> setPageCount,
        Action<int> setTotalCount,
        Action<IEnumerable?> setItemsSource,
        Func<IEnumerable?> getItemsSource)
    {
        _isEnabled = isEnabled;
        _getPageSize = getPageSize;
        _getPageIndex = getPageIndex;
        _setPageIndex = setPageIndex;
        _setPageCount = setPageCount;
        _setTotalCount = setTotalCount;
        _setItemsSource = setItemsSource;
        _getItemsSource = getItemsSource;
        _controller.RawCollectionChanged += (_, _) => Refresh();
    }

    public void AttachPager(PaginationBar? pager)
    {
        if (ReferenceEquals(_pager, pager)) return;
        if (_pager is not null && _wiredPager)
        {
            _pager.PageIndexChanged -= OnPagerIndexChanged;
            _wiredPager = false;
        }

        _pager = pager;
        if (_pager is not null)
        {
            _pager.PageIndexChanged += OnPagerIndexChanged;
            _wiredPager = true;
        }

        SyncChrome();
    }

    public void OnExternalItemsSourceChanged(IEnumerable? newValue)
    {
        if (_applying) return;
        if (ReferenceEquals(newValue, _controller.PageItems)) return;
        _rawSource = newValue;
        _controller.SetRawSource(newValue);
        Refresh();
    }

    public void Refresh()
    {
        var enabled = _isEnabled();
        var pageSize = Math.Max(1, _getPageSize());
        var pageIndex = Math.Max(1, _getPageIndex());

        _controller.SetRawSource(_rawSource);
        _controller.Refresh(enabled, pageSize, pageIndex);

        if (pageIndex > _controller.PageCount)
        {
            pageIndex = _controller.PageCount;
            _setPageIndex(pageIndex);
            _controller.Refresh(enabled, pageSize, pageIndex);
        }

        _applying = true;
        try
        {
            if (enabled)
                _setItemsSource(_controller.PageItems);
            else if (!ReferenceEquals(_getItemsSource(), _rawSource))
                _setItemsSource(_rawSource);
        }
        finally
        {
            _applying = false;
        }

        _setPageCount(_controller.PageCount);
        _setTotalCount(_controller.TotalCount);
        SyncChrome();
    }

    private void SyncChrome()
    {
        PagingChrome.Sync(_pager, _controller, _isEnabled(), Math.Max(1, _getPageSize()), Math.Max(1, _getPageIndex()));
    }

    private void OnPagerIndexChanged(object sender, RoutedPropertyChangedEventArgs<int> e)
    {
        if (_getPageIndex() != e.NewValue)
            _setPageIndex(e.NewValue);
        else
            Refresh();
    }
}
