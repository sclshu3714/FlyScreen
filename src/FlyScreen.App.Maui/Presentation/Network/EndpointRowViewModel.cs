using System.ComponentModel;
using System.Windows.Input;
using FlyScreen.Models;

namespace FlyScreen.AppMaui.Presentation.Network;

/// <summary>
/// 连接配置一行的视图模型：把 <see cref="ConnectionEndpoint"/> 暴露给模板绑定，
/// 动作以命令形式上抛。行视图本体不写代码，图标等外观由端的子类补充。
/// </summary>
public class EndpointRowViewModel : ObservableObject
{
    private Action<EndpointRowViewModel, int>? _kindChanged;
    private Action<EndpointRowViewModel>? _addressChanged;
    private Func<EndpointRowViewModel, Task>? _test;
    private Action<EndpointRowViewModel>? _delete;

    public EndpointRowViewModel(ConnectionEndpoint ep)
    {
        Ep = ep ?? throw new ArgumentNullException(nameof(ep));
        TestCommand = new AsyncCommand(_ => _test is null ? Task.CompletedTask : _test(this));
        DeleteCommand = new RelayCommand(() => _delete?.Invoke(this));
        Ep.PropertyChanged += OnEndpointPropertyChanged;
    }

    public ConnectionEndpoint Ep { get; }

    public IReadOnlyList<EndpointKindChoice> KindChoices => Ep.KindChoices;

    public string AddressPlaceholder => Ep.AddressPlaceholder;

    public string StatusText => Ep.StatusText;

    public bool ShowTestAction => Ep.ShowTestAction;

    public ICommand TestCommand { get; }

    public ICommand DeleteCommand { get; }

    /// <summary>与 Picker.SelectedIndex 双向绑定（0 远程 / 1 服务 / 2 禁用）。</summary>
    public int KindIndex
    {
        get => Ep.KindIndex;
        set
        {
            if (Ep.KindIndex == value) return;
            _kindChanged?.Invoke(this, value);
        }
    }

    /// <summary>与地址输入框双向绑定。</summary>
    public string Address
    {
        get => Ep.Address;
        set
        {
            if (string.Equals(Ep.Address, value, StringComparison.Ordinal)) return;
            Ep.Address = value ?? "";
            _addressChanged?.Invoke(this);
        }
    }

    /// <summary>接上页视图模型的动作（行由端侧工厂创建，动作统一由 VM 提供）。</summary>
    public void Wire(
        Action<EndpointRowViewModel, int>? kindChanged,
        Action<EndpointRowViewModel>? addressChanged,
        Func<EndpointRowViewModel, Task>? test,
        Action<EndpointRowViewModel>? delete)
    {
        _kindChanged = kindChanged;
        _addressChanged = addressChanged;
        _test = test;
        _delete = delete;
    }

    /// <summary>模型侧变化（例如连接状态刷新）转成绑定通知。</summary>
    private void OnEndpointPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ConnectionEndpoint.StatusText):
                OnPropertyChanged(nameof(StatusText));
                break;
            case nameof(ConnectionEndpoint.ShowTestAction):
                OnPropertyChanged(nameof(ShowTestAction));
                break;
            case nameof(ConnectionEndpoint.Kind):
                OnPropertyChanged(nameof(KindIndex));
                break;
            case nameof(ConnectionEndpoint.Address):
                OnPropertyChanged(nameof(Address));
                break;
        }
    }

    /// <summary>行被移出列表后解绑，避免模型常驻事件。</summary>
    public void Detach() => Ep.PropertyChanged -= OnEndpointPropertyChanged;
}
