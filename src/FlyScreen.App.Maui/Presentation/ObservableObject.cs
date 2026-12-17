using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FlyScreen.AppMaui.Presentation;

/// <summary>VM 基类：属性通知 + 忙碌/提示状态。三端共用，不依赖任何 UI 框架。</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>值有变化才通知，返回是否真的变了。</summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}
