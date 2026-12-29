using FlyScreen.AppMaui.Helpers;
namespace FlyScreen.AppMaui.Views.Pages;

/// <summary>
/// 页视图：结构在 XAML，页面内逻辑归本类或页视图模型，不再散落在 MainPage 的 partial 里。
/// </summary>
public partial class SecurityPageView : Grid
{
    public SecurityPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    private async void SecurityHelp_Clicked(object? sender, EventArgs e)
        => await PageHintHelp.ShowAsync(Host, SecurityTitleText?.Text, SecurityHintText?.Text, SecuritySyncHintText?.Text);
    private void NewKey_Clicked(object? sender, EventArgs e) => Host!.PageOptions.NewKey_Clicked(sender, e);
    private void SyncKey_Clicked(object? sender, EventArgs e) => Host!.PageOptions.SyncKey_Clicked(sender, e);
}
