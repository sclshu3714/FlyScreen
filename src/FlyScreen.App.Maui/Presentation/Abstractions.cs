namespace FlyScreen.AppMaui.Presentation;

/// <summary>VM 需要的平台能力。每个端实现一份薄适配器，VM 本身不感知 UI 框架。</summary>
public interface IUiDispatcher
{
    /// <summary>切回 UI 线程执行（后续的 await 不再保证回到 UI 线程）。</summary>
    Task InvokeAsync(Action action);

    /// <summary>延迟一次执行，用于合并高频刷新。</summary>
    void Post(Action action);
}

/// <summary>状态栏/提示出口，替代各端直接写 StatusLabel。</summary>
public interface IStatusSink
{
    void Show(string message);

    void ShowError(string message);
}

/// <summary>确认框与提示框。</summary>
public interface IDialogService
{
    /// <summary>返回 true 表示用户确认。</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText);

    Task AlertAsync(string title, string message, string closeText);
}

/// <summary>选择文件/目录，返回绝对路径；取消返回 null。</summary>
public interface IFilePickerService
{
    Task<string?> PickFileAsync(string title, IReadOnlyList<string>? extensions = null);

    Task<string?> PickFolderAsync(string title);
}

/// <summary>平台信息（决定控件密度、是否支持托盘/自动启动等）。</summary>
public interface IPlatformInfo
{
    string PlatformName { get; }

    bool IsDesktop { get; }

    bool SupportsTray { get; }

    bool SupportsAutoStart { get; }
}
