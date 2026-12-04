namespace FlyScreen.Ui.Avalonia.Controls;

/// <summary>兼容旧名：等同 <see cref="Card"/>（Footer / CornerRadius / Padding 与 WPF Card 一致）。</summary>
public class UiCard : Card
{
    protected override Type StyleKeyOverride => typeof(Card);
}
