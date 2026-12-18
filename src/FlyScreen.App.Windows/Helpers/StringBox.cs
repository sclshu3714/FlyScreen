using System.Windows;

namespace FlyScreen;

/// <summary>
/// WPF 本地化字符串壳：避免 XAML 引用 System.String（.NET 10 设计器/加载器均不稳定）。
/// 基类必须是 DependencyObject 而不是 Freezable：放进 Application.Resources 后 Freezable 会被冻结，
/// 本地化刷新时改值会抛「处于只读状态」；DependencyObject 不会被冻结，且 DP 变更仍能通知绑定。
/// </summary>
public sealed class StringBox : DependencyObject
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(
            nameof(Value),
            typeof(string),
            typeof(StringBox),
            new PropertyMetadata(""));

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value ?? "");
    }
}
