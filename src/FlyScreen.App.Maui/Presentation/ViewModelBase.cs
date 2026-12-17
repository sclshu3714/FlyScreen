namespace FlyScreen.AppMaui.Presentation;

/// <summary>
/// 页面 VM 基类：统一 忙碌 / 初始化 / 提示。
/// 子类只重写 <see cref="OnInitializeAsync"/>，避免每个页面自己写一遍加载样板。
/// </summary>
public abstract class ViewModelBase : ObservableObject
{
    private bool _isBusy;
    private bool _initialized;
    private string _status = string.Empty;

    protected ViewModelBase(IStatusSink? status = null, IUiDispatcher? dispatcher = null)
    {
        Sink = status;
        Dispatcher = dispatcher;
    }

    protected IStatusSink? Sink { get; }

    protected IUiDispatcher? Dispatcher { get; }

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public string Status
    {
        get => _status;
        protected set => SetProperty(ref _status, value);
    }

    /// <summary>幂等初始化：页面加载、数据变更后重新进入都可安全调用。</summary>
    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        await OnInitializeAsync().ConfigureAwait(true);
    }

    /// <summary>强制重载（例如设置被对端同步覆盖后）。</summary>
    public async Task ReloadAsync()
    {
        _initialized = true;
        await OnInitializeAsync().ConfigureAwait(true);
    }

    protected virtual Task OnInitializeAsync() => Task.CompletedTask;

    protected void ReportStatus(string message)
    {
        Status = message;
        Sink?.Show(message);
    }

    protected void ReportError(string message)
    {
        Status = message;
        Sink?.ShowError(message);
    }
}
