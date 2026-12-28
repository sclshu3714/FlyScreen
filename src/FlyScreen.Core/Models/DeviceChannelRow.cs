using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FlyScreen.Models;

/// <summary>
/// 设备管理里的一条发现通道行。同一设备的多行共用设备名与操作格。
/// </summary>
public sealed class DeviceChannelRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public DeviceInventoryItem Device { get; set; } = null!;

    private int _channel;
    public int Channel
    {
        get => _channel;
        set => Set(ref _channel, value);
    }

    private string _kindLabel = "";
    public string KindLabel
    {
        get => _kindLabel;
        set => Set(ref _kindLabel, value ?? "");
    }

    private int _kind;
    /// <summary>兼容旧配色：0 本地 / 1 远程 / 2 服务。</summary>
    public int Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            Notify(nameof(IsKindRemote));
            Notify(nameof(IsKindService));
        }
    }

    public bool IsKindRemote => Kind == DeviceInventoryItem.KindRemote;
    public bool IsKindService => Kind == DeviceInventoryItem.KindService;

    private string _address = "—";
    public string Address
    {
        get => _address;
        set => Set(ref _address, string.IsNullOrWhiteSpace(value) ? "—" : value);
    }

    private string _addressDisplay = "";
    public string AddressDisplay
    {
        get => string.IsNullOrWhiteSpace(_addressDisplay) ? _address : _addressDisplay;
        set => Set(ref _addressDisplay, value ?? "");
    }

    private string _statusText = "";
    public string StatusText
    {
        get => _statusText;
        set => Set(ref _statusText, value ?? "");
    }

    private bool _isFirst = true;
    public bool IsFirst
    {
        get => _isFirst;
        set
        {
            if (!Set(ref _isFirst, value)) return;
            Notify(nameof(ShowDeviceChrome));
        }
    }

    private bool _isLast = true;
    public bool IsLast
    {
        get => _isLast;
        set
        {
            if (!Set(ref _isLast, value)) return;
            Notify(nameof(HasChannelSeparator));
        }
    }

    /// <summary>设备名与操作只画在该设备的第一行，形成合并单元格。</summary>
    public bool ShowDeviceChrome => IsFirst;

    /// <summary>同一设备的通道行之间画分隔，最后一行交给设备底边。</summary>
    public bool HasChannelSeparator => !IsLast;

    public bool MatchesFilter(int filterIndex)
        => DeviceChannelKind.MatchesFilter([Channel], filterIndex);

    public void CopyFrom(DeviceChannelRow other)
    {
        Device = other.Device;
        Channel = other.Channel;
        KindLabel = other.KindLabel;
        Kind = other.Kind;
        Address = other.Address;
        AddressDisplay = other.AddressDisplay;
        StatusText = other.StatusText;
        IsFirst = other.IsFirst;
        IsLast = other.IsLast;
    }

    public static bool RowEqual(DeviceChannelRow a, DeviceChannelRow b)
        => a.Channel == b.Channel
           && a.Kind == b.Kind
           && string.Equals(a.KindLabel, b.KindLabel, StringComparison.Ordinal)
           && string.Equals(a.Address, b.Address, StringComparison.Ordinal)
           && string.Equals(a.AddressDisplay, b.AddressDisplay, StringComparison.Ordinal)
           && string.Equals(a.StatusText, b.StatusText, StringComparison.Ordinal)
           && a.IsFirst == b.IsFirst
           && a.IsLast == b.IsLast;

    private void Notify(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Notify(name!);
        return true;
    }
}
