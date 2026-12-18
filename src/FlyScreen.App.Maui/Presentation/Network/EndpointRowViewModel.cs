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
    private Func<EndpointRowViewModel, Task>? _wake;
    private Action<EndpointRowViewModel>? _delete;

    public EndpointRowViewModel(ConnectionEndpoint ep)
    {
        Ep = ep ?? throw new ArgumentNullException(nameof(ep));
        TestCommand = new AsyncCommand(_ => _test is null ? Task.CompletedTask : _test(this));
        WakeCommand = new AsyncCommand(_ => _wake is null ? Task.CompletedTask : _wake(this));
        DeleteCommand = new RelayCommand(() => _delete?.Invoke(this));
        Ep.PropertyChanged += OnEndpointPropertyChanged;
    }

    public ConnectionEndpoint Ep { get; }

    public IReadOnlyList<EndpointKindChoice> KindChoices => Ep.KindChoices;

    public string AddressPlaceholder => Ep.AddressPlaceholder;

    public string StatusText => Ep.StatusText;

    public bool ShowTestAction => Ep.ShowTestAction;

    /// <summary>⚡ 注册按钮提示：注册成功后才进入设备管理。</summary>
    public string TestTip => FlyScreen.Helpers.Localization.Loc.T("Net.RegisterTip");

    /// <summary>唤醒按钮可见性（禁用行不显示）。</summary>
    public bool ShowWakeAction => Ep.ShowWakeAction;

    /// <summary>是否已有可唤醒的 MAC；false 时按钮仍可点，由端点给出补录提示。</summary>
    public bool CanWake => Ep.CanWake;

    public string WakeTip => Ep.WakeTip;

    public ICommand TestCommand { get; }

    public ICommand WakeCommand { get; }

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
        Action<EndpointRowViewModel>? delete,
        Func<EndpointRowViewModel, Task>? wake = null)
    {
        _kindChanged = kindChanged;
        _addressChanged = addressChanged;
        _test = test;
        _delete = delete;
        _wake = wake;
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
            case nameof(ConnectionEndpoint.ShowWakeAction):
                OnPropertyChanged(nameof(ShowWakeAction));
                break;
            case nameof(ConnectionEndpoint.CanWake):
                OnPropertyChanged(nameof(CanWake));
                break;
            case nameof(ConnectionEndpoint.Kind):
                OnPropertyChanged(nameof(KindIndex));
                break;
            case nameof(ConnectionEndpoint.WakeTip):
                OnPropertyChanged(nameof(WakeTip));
                break;
            case nameof(ConnectionEndpoint.Address):
                OnPropertyChanged(nameof(Address));
                break;
        }
    }

    /// <summary>行被移出列表后解绑，避免模型常驻事件。</summary>
    public void Detach() => Ep.PropertyChanged -= OnEndpointPropertyChanged;
}
