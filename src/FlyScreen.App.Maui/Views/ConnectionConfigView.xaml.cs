using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Presentation.Network;
using FlyScreen.Helpers.Localization;
using FlyScreen.Ui.Icons;

namespace FlyScreen.AppMaui.Views;

/// <summary>
/// 网络 → 连接配置页的视图。这里只留两件视图自己该管的事：
/// 图标取主题色、按档位调整列宽；任何业务分支都不允许出现在 code-behind。
/// </summary>
public partial class ConnectionConfigView : ContentView
{
    public ConnectionConfigView()
    {
        InitializeComponent();
        // 「添加」是工具条按钮（控件库 Button），软底外观用强调色图标
        AddEndpointBtn.Icon = MauiAppIcons.CreateThemedIcon(IconCodes.Add, "Blue", 16);
    }

    async void ConnConfigHelp_Clicked(object? sender, EventArgs e)
    {
        var title = ViewModel?.Title ?? Loc.T("Net.ConnConfigTitle");
        var hint = ViewModel?.Hint ?? Loc.T("Net.ConnConfigHint");
        await PageHintHelp.ShowAsync(this.FindMainPage(), title, hint);
    }

    public ConnectionConfigViewModel? ViewModel => BindingContext as ConnectionConfigViewModel;

    /// <summary>按 UiProfile 收放列宽（随窗口尺寸由宿主调用，视图自己算自己的布局）。</summary>
    public void ApplyMetrics(MauiUiMetrics m)
    {
        if (ListHeaderGrid == null || NicRowGrid == null || RefreshNicsBtn == null)
            return;

        var dense = m.Kind != MauiUiProfileKind.Desktop;
        var typeW = m.ConnTypeCol;
        var opW = m.ConnOpCol;
        var spacing = m.ConnSpacing;
        var pad = m.ConnPad;
        var btn = m.ConnBtn;
        var gap = m.ConnGap;

        ListHeaderGrid.ColumnDefinitions =
        [
            new(new GridLength(typeW)),
            new(GridLength.Star),
            new(new GridLength(opW))
        ];
        ListHeaderGrid.ColumnSpacing = spacing;
        ListHeaderGrid.Padding = dense ? new Thickness(8, 6) : new Thickness(12, 8);

        NicRowGrid.ColumnDefinitions =
        [
            new(new GridLength(typeW)),
            new(GridLength.Star),
            new(new GridLength(opW))
        ];
        NicRowGrid.ColumnSpacing = spacing;
        if (NicRowBorder != null)
            NicRowBorder.Padding = pad;

        NicTitleText.FontSize = dense ? 12 : 14;
        NicTitleText.HorizontalOptions = dense ? LayoutOptions.Fill : LayoutOptions.Center;

        // 刷新本机网卡：与「设备管理」的单操作按钮一致，通栏一颗、32 高、6 圆角
        RefreshNicsBtn.HeightRequest = dense ? btn : 32;

        if (AddEndpointBtn != null) AddEndpointBtn.HeightRequest = dense ? 34 : 30;
        if (RelayHit != null) RelayHit.HeightRequest = dense ? 34 : 30;

        if (EndpointList == null) return;
        foreach (var child in EndpointList.Children)
            ApplyRowLayout(child, dense, typeW, opW, spacing, pad, btn, gap);
    }

    private static void ApplyRowLayout(
        IView child,
        bool dense,
        double typeW,
        double opW,
        double spacing,
        Thickness pad,
        double phoneBtn,
        double phoneGap)
    {
        if (child is not Border border) return;
        border.Padding = pad;
        if (border.Content is not Grid root) return;

        root.ColumnDefinitions =
        [
            new(new GridLength(typeW)),
            new(GridLength.Star),
            new(new GridLength(opW))
        ];
        root.ColumnSpacing = spacing;

        foreach (var el in root.Children)
        {
            if (el is Picker kindPicker && kindPicker.ClassId == "ConnKindPicker")
            {
                kindPicker.FontSize = dense ? 12 : 14;
                kindPicker.HorizontalOptions = LayoutOptions.Fill;
            }
            else if (el is Grid statusRow && statusRow.ClassId == "ConnStatusRow")
            {
                // 窄档：状态整行显示；桌面仍贴在地址列下
                Grid.SetColumn(statusRow, dense ? 0 : 1);
                Grid.SetColumnSpan(statusRow, dense ? 3 : 1);
            }
            else if (el is Grid opGrid && opGrid.ClassId == "ConnOpGrid")
            {
                opGrid.ColumnDefinitions = dense
                    ?
                    [
                        new(new GridLength(phoneBtn)),
                        new(new GridLength(phoneGap)),
                        new(new GridLength(phoneBtn))
                    ]
                    :
                    [
                        new(GridLength.Star),
                        new(new GridLength(6)),
                        new(GridLength.Star)
                    ];

                foreach (var op in opGrid.Children)
                {
                    if (op is not View opBtn || opBtn.ClassId != "ConnOpBtn")
                        continue;

                    if (dense)
                    {
                        opBtn.WidthRequest = phoneBtn;
                        opBtn.HeightRequest = phoneBtn;
                        opBtn.MinimumWidthRequest = phoneBtn;
                    }
                    else
                    {
                        // 桌面档与「设备管理」一致：32 高、6 圆角、两颗各占半格
                        opBtn.ClearValue(VisualElement.WidthRequestProperty);
                        opBtn.HeightRequest = 32;
                        opBtn.MinimumWidthRequest = 32;
                    }
                }
            }
        }
    }
}

