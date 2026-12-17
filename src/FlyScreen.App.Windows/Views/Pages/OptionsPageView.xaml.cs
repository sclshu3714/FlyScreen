using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyScreen.Views.Pages;

/// <summary>
/// 页视图：只负责本页结构与呈现；事件转发给主窗口的既有逻辑，后续按页迁入页视图模型。
/// </summary>
public partial class OptionsPageView : Grid
{
    private FlyScreen.MainWindow? Host => System.Windows.Window.GetWindow(this) as FlyScreen.MainWindow;

    public OptionsPageView()
    {
        InitializeComponent();
    }
    private void OptionsFeatGrid_SizeChanged(object sender, SizeChangedEventArgs e) => Host?.OptionsFeatGrid_SizeChanged(sender, e);
    private void EdgeCrossMode_Changed(object sender, RoutedEventArgs e) => Host?.EdgeCrossMode_Changed(sender, e);
    private void WallpaperPick_Click(object sender, RoutedEventArgs e) => Host?.WallpaperPick_Click(sender, e);
    private void WallpaperClear_Click(object sender, RoutedEventArgs e) => Host?.WallpaperClear_Click(sender, e);
}



