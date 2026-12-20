using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FlyScreen.DesktopUi.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现，事件转给主窗口既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class OptionsPageView : Grid
{
    public OptionsPageView()
    {
        InitializeComponent();
    }

    private FlyScreen.DesktopUi.MainWindow? Host => this.FindAncestorOfType<FlyScreen.DesktopUi.MainWindow>();
    private void OptionsFeatGrid_SizeChanged(object? sender, SizeChangedEventArgs e) => Host?.OptionsFeatGrid_SizeChanged(sender, e);
    private void EdgeCrossMode_Changed(object? sender, RoutedEventArgs e) => Host?.EdgeCrossMode_Changed(sender, e);
    private void GameModeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e) => Host?.GameModeCombo_SelectionChanged(sender, e);
    private void GameModeAllow_Click(object? sender, RoutedEventArgs e) => Host?.GameModeAllow_Click(sender, e);
    private void GameModeDeny_Click(object? sender, RoutedEventArgs e) => Host?.GameModeDeny_Click(sender, e);
    private void ThemeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e) => Host?.ThemeCombo_SelectionChanged(sender, e);
    private void WallpaperPick_Click(object? sender, RoutedEventArgs e) => Host?.WallpaperPick_Click(sender, e);
    private void WallpaperClear_Click(object? sender, RoutedEventArgs e) => Host?.WallpaperClear_Click(sender, e);
}
