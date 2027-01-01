using System.Collections.ObjectModel;
using System.Windows.Input;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Network;

namespace FlyScreen.AppMaui.Presentation.Network;

/// <summary>
/// 网络 → 连接配置页的视图模型。页内所有增删、类型切换、测试、中继开关、
/// 端口与网卡选择都在这里，View 只做绑定，code-behind 不再出现业务分支。
/// </summary>
public sealed class ConnectionConfigViewModel : ObservableObject
{
    private readonly IConnectionConfigHost _host;
    private bool _relayNodeEnabled;
    private NicInfo? _selectedNic;
    private string _tcpPortText = "";
    private string _udpPortText = "";
    private string _browserPortText = "";
    private bool _loading;

    public ConnectionConfigViewModel(IConnectionConfigHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        AddCommand = new RelayCommand(AddEndpoint);
        RefreshNicsCommand = new RelayCommand(RefreshNics);
        ToggleRelayCommand = new RelayCommand(() => RelayNodeEnabled = !RelayNodeEnabled);
    }

    /// <summary>端点行集合（模板绑定源；增删只动集合，不重建视图）。</summary>
    public ObservableCollection<EndpointRowViewModel> Rows { get; } = [];

    public ObservableCollection<NicInfo> Nics { get; } = [];

    /// <summary>端侧行工厂：需要图标的端返回自己的行视图模型子类。</summary>
    public Func<ConnectionEndpoint, EndpointRowViewModel>? RowFactory { get; set; }

    public ICommand AddCommand { get; }

    public ICommand RefreshNicsCommand { get; }

    public ICommand ToggleRelayCommand { get; }

    public string Title => Loc.T("Net.ConnConfigTitle");

    public string Hint => Loc.T("Net.ConnConfigHint");

    public string ColumnType => Loc.T("Net.Col.Type");

    public string ColumnAddress => Loc.T("Net.Col.Address");

    public string ColumnAction => Loc.T("Net.Col.Action");

    public string NicTitle => Loc.T("Net.NicTitle");

    public string RelayText => "作为中继节点";

    public string TcpLabel => "TCP";

    public string DiscoveryLabel => "发现";

    public string BrowserLabel => Loc.T("Net.BrowserPortShort");

    public bool ShowBrowserPort => DeviceInfo.Platform != DevicePlatform.Android;

    /// <summary>本机级中继开关：与是否配置服务/远程无关。</summary>
    public bool RelayNodeEnabled
    {
        get => _relayNodeEnabled;
        set
        {
            if (!SetProperty(ref _relayNodeEnabled, value)) return;
            if (_loading) return;

            var settings = _host.Settings;
            if (settings.ActAsRelayNode == value) return;
            settings.ActAsRelayNode = value;
            // 本机级开关取代旧的逐行标记
            foreach (var row in Rows) row.Ep.ActAsRelayNode = false;
            _host.Save(settings);
            _host.ApplyRelayNode(value);
            _host.SetStatus(value ? "已启用本机中继节点" : "已关闭本机中继节点");
        }
    }

    public NicInfo? SelectedNic
    {
        get => _selectedNic;
        set
        {
            if (!SetProperty(ref _selectedNic, value)) return;
            if (_loading || value is null) return;
            _host.SelectNic(value);
        }
    }

    public string TcpPortText
    {
        get => _tcpPortText;
        set
        {
            if (!SetProperty(ref _tcpPortText, value)) return;
            if (_loading) return;
            CommitPorts();
        }
    }

    public string UdpPortText
    {
        get => _udpPortText;
        set
        {
            if (!SetProperty(ref _udpPortText, value)) return;
            if (_loading) return;
            CommitPorts();
        }
    }

    public string BrowserPortText
    {
        get => _browserPortText;
        set
        {
            if (!SetProperty(ref _browserPortText, value)) return;
            if (_loading) return;
            CommitPorts();
        }
    }

    /// <summary>从设置装载：行、中继开关、网卡、端口。可重复调用（外部改了设置后重载）。</summary>
    public void Load()
    {
        var settings = _host.Settings;
        settings.EnsureCollections();

        _loading = true;
        try
        {
            foreach (var row in Rows) row.Detach();
            Rows.Clear();
            foreach (var ep in settings.ConnectionEndpoints)
                Rows.Add(CreateRow(ep));
            _relayNodeEnabled = settings.ActAsRelayNode;
            OnPropertyChanged(nameof(RelayNodeEnabled));

            _tcpPortText = settings.TcpPort > 0 ? settings.TcpPort.ToString() : "15155";
            _udpPortText = settings.UdpPort > 0 ? settings.UdpPort.ToString() : "15156";
            _browserPortText = FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(settings).ToString();
            OnPropertyChanged(nameof(TcpPortText));
            OnPropertyChanged(nameof(UdpPortText));
            OnPropertyChanged(nameof(BrowserPortText));
        }
        finally
        {
            _loading = false;
        }

        RefreshNics();
        RefreshLocalized();
        // Picker 首次装载可能先报 -1，随后显示被拉回第一项；装载完成后按模型值再对齐一次
        _host.Post(RefreshRowKinds);
        _ = Task.Delay(1200).ContinueWith(_ => _host.Post(RefreshRowKinds), TaskScheduler.Default);
        AppLog.Info($"连接配置：载入 {settings.ConnectionEndpoints.Count} 个端点 → {Rows.Count} 行");
    }

    /// <summary>整表把模型里的类型重新推给各行 Picker（控件被动回写时用来纠偏显示）。</summary>
    private void RefreshRowKinds()
    {
        foreach (var row in Rows) row.RefreshKind();
    }

    /// <summary>语言切换后刷新页内文案（控件库文本不参与 XAML 静态文案）。</summary>
    public void RefreshLocalized()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(ColumnType));
        OnPropertyChanged(nameof(ColumnAddress));
        OnPropertyChanged(nameof(ColumnAction));
        OnPropertyChanged(nameof(NicTitle));
        OnPropertyChanged(nameof(RelayText));
        OnPropertyChanged(nameof(BrowserLabel));
    }

    public void RefreshNics()
    {
        var nics = _host.LoadNics();
        Nics.Clear();
        foreach (var nic in nics) Nics.Add(nic);

        _loading = true;
        try
        {
            SelectedNic = _host.ResolvePreferredNic(nics) ?? nics.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }
    }

    private EndpointRowViewModel CreateRow(ConnectionEndpoint ep)
    {
        var row = RowFactory?.Invoke(ep) ?? new EndpointRowViewModel(ep);
        row.Wire(OnRowKindChanged, _ => SchedulePersist(), OnRowTest, OnRowDelete, OnRowWake);
        return row;
    }

    private void AddEndpoint()
    {
        try
        {
            var settings = _host.Settings;
            settings.EnsureCollections();
            var before = Rows.Count;
            var ep = new ConnectionEndpoint { Kind = ConnectionEndpoint.KindRemote };
            Rows.Add(CreateRow(ep));
            Persist();
            _host.SetStatus(Loc.T("Net.EndpointAdded"));
            System.Diagnostics.Debug.WriteLine($"连接配置：新增一行（{before}→{Rows.Count}）");
            AppLog.Info($"连接配置：新增一行（{before}→{Rows.Count}）");
        }
        catch (Exception ex)
        {
            _host.SetStatus("添加连接配置失败：" + ex.Message);
        }
    }

    private void OnRowKindChanged(EndpointRowViewModel row, int index)
    {
        // 越界索引（Picker 未选中时回写的 -1）不是用户选择，直接忽略
        if (index is < ConnectionEndpoint.KindRemote or > ConnectionEndpoint.KindDisabled) return;

        var kind = index switch
        {
            1 => ConnectionEndpoint.KindRelay,
            2 => ConnectionEndpoint.KindDisabled,
            _ => ConnectionEndpoint.KindRemote
        };
        var ep = row.Ep;
        if (ep.Kind == kind) return;

        try
        {
            ApplyKindChange(ep, kind);
        }
        catch (Exception ex)
        {
            _host.SetStatus("切换类型失败：" + ex.Message);
        }
    }

    private void ApplyKindChange(ConnectionEndpoint ep, int kind)
    {
        var prev = ep.Kind;
        if (prev == kind) return;

        ep.Kind = kind;
        if (kind == ConnectionEndpoint.KindDisabled)
        {
            ep.ApplyDisabledLocalState();
            _host.ReleaseRelayEndpoint(ep.Id);
        }
        else if (prev == ConnectionEndpoint.KindRelay)
        {
            DropRelayRegistration(ep);
        }

        Persist();

        if (kind == ConnectionEndpoint.KindDisabled || prev == ConnectionEndpoint.KindRelay)
            _host.RefreshDiscovery();
    }

    private async Task OnRowTest(EndpointRowViewModel row)
        => await _host.TestEndpointAsync(row.Ep, updateStatusBar: true).ConfigureAwait(true);

    private async Task OnRowWake(EndpointRowViewModel row)
        => await _host.WakeEndpointAsync(row.Ep, updateStatusBar: true).ConfigureAwait(true);

    private void OnRowDelete(EndpointRowViewModel row)
    {
        DropRelayRegistration(row.Ep);
        row.Detach();
        Rows.Remove(row);
        Persist();
        _host.RefreshDiscovery();
    }

    /// <summary>离开服务类型或删除配置：拆掉注册长连接，信令服务随即离线。</summary>
    private void DropRelayRegistration(ConnectionEndpoint ep)
    {
        ep.ClearVerification();
        ep.LastError = "";
        ep.State = ConnectionEndpoint.StateDisconnected;
        _host.ReleaseRelayEndpoint(ep.Id);
    }

    private CancellationTokenSource? _persistCts;

    /// <summary>地址逐字输入时不必每次按键都整份写盘。</summary>
    private void SchedulePersist()
    {
        _persistCts?.Cancel();
        var cts = new CancellationTokenSource();
        _persistCts = cts;
        _ = Task.Delay(400, cts.Token).ContinueWith(
            t =>
            {
                if (!t.IsCanceled) _host.Post(Persist);
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
    }

    /// <summary>外部（测试、中继）改动了端点的验证状态后立即落盘。</summary>
    public void PersistNow() => Persist();

    /// <summary>
    /// 只同步数据，绝不重建 UI 集合：在 Picker/Entry 回调里重建 BindableLayout
    /// 会销毁正在派发事件的那一行。行增删交给 ObservableCollection 自己通知。
    /// </summary>
    private void Persist()
    {
        var settings = _host.Settings;
        settings.EnsureCollections();
        WriteRowsToSettings(settings);

        if (settings.ConnectionEndpoints.Count != Rows.Count)
        {
            // 去重真的删了行：等当前事件派发完再移除对应行（不重建整表）
            var keep = new HashSet<ConnectionEndpoint>(settings.ConnectionEndpoints);
            var dropped = Rows.Where(r => !keep.Contains(r.Ep)).ToList();
            if (dropped.Count > 0)
            {
                _host.Post(() =>
                {
                    foreach (var row in dropped)
                    {
                        row.Detach();
                        Rows.Remove(row);
                    }
                });
            }
        }

        _host.RefreshDiscoveryProbeHosts();
    }

    private void WriteRowsToSettings(AppSettings settings)
    {
        // 防误清：界面行还没装载（Rows 为空）而设置里已有端点时，不能把已保存的配置写没
        if (Rows.Count == 0 && settings.ConnectionEndpoints.Count > 0)
        {
            AppLog.Warn($"连接配置：界面行未装载，跳过落盘（保留设置内 {settings.ConnectionEndpoints.Count} 个端点）");
            return;
        }

        settings.ConnectionEndpoints = Rows.Select(r => r.Ep).ToList();
        RemoteBindingSyncHelper.DeduplicateEndpoints(settings);
        AppLog.Info($"连接配置：落盘 {settings.ConnectionEndpoints.Count} 个端点（界面 {Rows.Count} 行）");
        _host.Save(settings);
    }

    private void CommitPorts()
    {
        var settings = _host.Settings;
        var tcp = int.TryParse(_tcpPortText, out var t) && t is > 0 and <= 65535 ? t : settings.TcpPort;
        var udp = int.TryParse(_udpPortText, out var u) && u is > 0 and <= 65535 ? u : settings.UdpPort;
        var browser = settings.BrowserPort;
        if (ShowBrowserPort)
        {
            browser = int.TryParse(_browserPortText, out var b) && b is > 0 and <= 65535
                ? b
                : FlyScreen.Services.ScreenExtend.BrowserProjectionHub.ResolvePort(settings);
            if (browser == tcp || browser == udp)
            {
                _host.SetStatus("浏览器端口不能与 TCP / 发现端口相同");
                return;
            }
        }

        if (tcp == settings.TcpPort && udp == settings.UdpPort && browser == settings.BrowserPort) return;

        _host.ApplyPorts(tcp, udp, browser);
        _host.SetStatus(ShowBrowserPort
            ? $"端口已保存：TCP {tcp} / 发现 {udp} / 浏览器 {browser}"
            : $"端口已保存：TCP {tcp} / 发现 {udp}");
    }


}

