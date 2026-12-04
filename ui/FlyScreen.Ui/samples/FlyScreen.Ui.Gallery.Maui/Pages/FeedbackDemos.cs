using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Maui.Demo;
using Fui = FlyScreen.Ui.Maui.Controls;

namespace FlyScreen.Ui.Gallery.Maui.Pages;

/// <summary>「反馈」分类：InfoBar / Snackbar / Progress / 对话框 / Badge / Flyout / Rating。</summary>
internal static class FeedbackDemos
{
    public static View InfoBar()
    {
        var bar = new Fui.InfoBar
        {
            WidthRequest = 480,
            Title = "Update available",
            Message = "A new version of FlyScreen.Ui is ready.",
            Severity = Fui.InfoBarSeverity.Informational,
            IsOpen = true
        };
        return DemoUi.Build(
            bar,
            DemoUi.Stack(
                DemoUi.Label("Severity"),
                DemoUi.EnumPicker(bar.Severity, s => bar.Severity = s),
                DemoUi.BoundCheck("IsOpen", bar, Fui.InfoBar.IsOpenProperty),
                DemoUi.BoundCheck("IsClosable", bar, Fui.InfoBar.IsClosableProperty)),
            () => $"""<ui:InfoBar Title="{bar.Title}" Message="{bar.Message}" Severity="{bar.Severity}" IsOpen="{bar.IsOpen}" />""",
            () => """var bar = new InfoBar { Title = "Update available", Message = "..." };""");
    }

    public static View Snackbar()
    {
        var presenter = new Fui.SnackbarPresenter { HeightRequest = 80, MinimumWidthRequest = 320 };
        var appearance = ControlAppearance.Success;
        var button = new Fui.Button { Text = "Show Snackbar", Appearance = ControlAppearance.Primary, HorizontalOptions = LayoutOptions.Center };
        button.Clicked += async (_, _) =>
        {
            var snackbar = new Fui.Snackbar(presenter)
            {
                Title = "Saved",
                Message = "Settings written.",
                Appearance = appearance,
                Timeout = TimeSpan.FromSeconds(2)
            };
            await snackbar.ShowAsync();
        };
        return DemoUi.Build(
            DemoUi.Stack(button, presenter),
            DemoUi.Stack(
                DemoUi.Hint("Click to show temporary snackbar"),
                DemoUi.Label("Appearance", 12),
                DemoUi.EnumPicker(appearance, a => appearance = a)),
            () => """
                  <ui:SnackbarPresenter x:Name="RootSnackbar"/>
                  <!-- code: await new Snackbar(RootSnackbar){ Title="Saved" }.ShowAsync(); -->
                  """,
            () => """
                  var snackbar = new Snackbar(presenter) { Title = "Saved", Message = "Settings written." };
                  await snackbar.ShowAsync();
                  """);
    }

    public static View ProgressBar()
    {
        var bar = new Fui.ProgressBar { WidthRequest = 280, Minimum = 0, Maximum = 100, Value = 65, IsIndeterminate = false };
        return DemoUi.Build(
            bar,
            DemoUi.Stack(
                DemoUi.BoundCheck("IsIndeterminate", bar, Fui.ProgressBar.IsIndeterminateProperty, 0),
                DemoUi.Label("Value", 12),
                DemoUi.NumberEditor(bar.Value, 0, 100, v => bar.Value = v, 5)),
            () => $"""<ui:ProgressBar Value="{bar.Value}" Minimum="0" Maximum="100" WidthRequest="280" IsIndeterminate="{bar.IsIndeterminate}"/>""",
            () => """var bar = new ProgressBar { Value = 65, IsIndeterminate = false };""");
    }

    public static View ProgressRing()
    {
        var ring = new Fui.ProgressRing { WidthRequest = 48, HeightRequest = 48, IsIndeterminate = false, Progress = 65 };
        return DemoUi.Build(
            ring,
            DemoUi.Stack(
                DemoUi.BoundCheck("IsIndeterminate", ring, Fui.ProgressRing.IsIndeterminateProperty, 0),
                DemoUi.Hint("默认 Progress=65 确定弧；勾选 IsIndeterminate 看不确定动画", 8),
                DemoUi.Label("Progress", 12),
                DemoUi.NumberEditor(ring.Progress, 0, 100, v => ring.Progress = v, 5)),
            () => $"""<ui:ProgressRing IsIndeterminate="{ring.IsIndeterminate}" Progress="{ring.Progress}" WidthRequest="48" HeightRequest="48"/>""",
            () => """var ring = new ProgressRing { IsIndeterminate = false, Progress = 65 };""");
    }

    public static View ContentDialog()
    {
        var host = new Fui.ContentDialogHost();
        var result = DemoUi.Hint("", 12);
        result.HorizontalOptions = LayoutOptions.Center;
        var open = new Fui.Button { Text = "Open dialog", Appearance = ControlAppearance.Danger, HorizontalOptions = LayoutOptions.Center };
        open.Clicked += async (_, _) =>
        {
            var dialog = new Fui.ContentDialog
            {
                Title = "Confirm delete",
                Message = "This action cannot be undone.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel"
            };
            var r = await dialog.ShowAsync(host);
            result.Text = $"Result: {r}";
        };

        var root = new Grid
        {
            MinimumHeightRequest = 260,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill
        };
        root.Children.Add(new VerticalStackLayout
        {
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { open, result }
        });
        root.Children.Add(host);

        return DemoUi.Build(
            root,
            "ContentDialogHost.ShowAsync 隔离浮层",
            () => """<ui:ContentDialogHost x:Name="DialogHost"/>""",
            () => """var result = await dialog.ShowAsync(dialogHost);""");
    }

    public static View MessageBox()
    {
        var log = DemoUi.Hint("", 12);
        log.HorizontalOptions = LayoutOptions.Center;
        var severity = Fui.InfoBarSeverity.Warning;
        var open = new Fui.Button { Text = "打开 MessageBox", Appearance = ControlAppearance.Primary, HorizontalOptions = LayoutOptions.Center };
        open.Clicked += async (_, _) =>
        {
            var box = new Fui.MessageBox
            {
                Title = "确认操作",
                Message = "是否保存当前更改？",
                PrimaryButtonText = "保存",
                SecondaryButtonText = "不保存",
                CloseButtonText = "取消",
                Severity = severity
            };
            var r = await box.ShowDialogAsync();
            log.Text = $"Result: {r}";
        };
        return DemoUi.Build(
            DemoUi.Stack(open, log),
            DemoUi.Stack(
                DemoUi.Hint("ShowDialogAsync + Primary/Secondary/Close；扩展 Severity。"),
                DemoUi.Label("Severity", 12),
                DemoUi.EnumPicker(severity, s => severity = s)),
            () => """
                  var box = new MessageBox { Title = "确认", Message = "...", PrimaryButtonText = "确定" };
                  var result = await box.ShowDialogAsync();
                  """,
            () => """await MessageBox.ShowAsync("标题", "内容");""");
    }

    public static View Badge()
    {
        var badge = new Fui.Badge { Text = "NEW", Appearance = ControlAppearance.Primary };
        return DemoUi.Build(
            badge,
            DemoUi.Stack(
                DemoUi.Label("Appearance"),
                DemoUi.EnumPicker(ControlAppearance.Primary, a => badge.Appearance = a, 180),
                DemoUi.Label("Content", 12),
                DemoUi.TextEditor("NEW", t => badge.Text = t, 180)),
            () => $"""<ui:Badge Appearance="{badge.Appearance}" Text="{badge.Text}"/>""",
            () => """var badge = new Badge { Text = "NEW", Appearance = ControlAppearance.Primary };""");
    }

    public static View Flyout()
    {
        var btn = new Fui.Button { Text = "打开 Flyout", Appearance = ControlAppearance.Secondary };
        var flyout = new Fui.Flyout
        {
            Content = DemoUi.Body("这是 Flyout 内容，点击外部关闭。"),
            Placement = Fui.FlyoutPlacementMode.Bottom,
            PlacementTarget = btn
        };
        btn.Clicked += (_, _) => flyout.IsOpen = true;
        return DemoUi.Build(
            DemoUi.Stack(btn, flyout),
            DemoUi.Stack(
                DemoUi.BoundCheck("IsOpen", flyout, Fui.Flyout.IsOpenProperty, 0),
                DemoUi.Label("Placement", 12),
                DemoUi.EnumPicker(flyout.Placement, p => flyout.Placement = p, 180)),
            () => $$"""
                    <ui:Button x:Name="Anchor" Text="打开"/>
                    <ui:Flyout PlacementTarget="{x:Reference Anchor}" Placement="{{flyout.Placement}}" IsOpen="True">...</ui:Flyout>
                    """,
            () => """
                  flyout.PlacementTarget = button;
                  flyout.IsOpen = true;
                  """);
    }

    public static View InfoBadge()
    {
        var badge = new Fui.InfoBadge { Value = "3", Severity = Fui.InfoBadgeSeverity.Critical };
        return DemoUi.Build(
            badge,
            DemoUi.Stack(
                DemoUi.Hint("Severity + Value"),
                DemoUi.Label("Severity", 12),
                DemoUi.EnumPicker(badge.Severity, s => badge.Severity = s, 180),
                DemoUi.Label("Value", 12),
                DemoUi.TextEditor(badge.Value, t => badge.Value = t, 180)),
            () => $"""<ui:InfoBadge Value="{badge.Value}" Severity="{badge.Severity}"/>""",
            () => """var badge = new InfoBadge { Value = "3", Severity = InfoBadgeSeverity.Critical };""");
    }

    public static View ThumbRate()
    {
        var rate = new Fui.ThumbRate { State = Fui.ThumbRateState.None, HorizontalOptions = LayoutOptions.Center };
        var log = DemoUi.Hint("State: None", 12);
        log.HorizontalOptions = LayoutOptions.Center;
        rate.StateChanged += (_, _) => log.Text = $"State: {rate.State}";
        return DemoUi.Build(
            DemoUi.Stack(rate, log),
            "点击切换 Liked / Disliked；再点取消。",
            () => $"""<ui:ThumbRate State="{rate.State}"/>""",
            () => """var rate = new ThumbRate { State = ThumbRateState.None };""");
    }

    public static View RatingControl()
    {
        var rating = new Fui.RatingControl { Value = 3.5, HalfStarEnabled = true };
        return DemoUi.Build(
            rating,
            DemoUi.Stack(
                DemoUi.BoundCheck("HalfStarEnabled", rating, Fui.RatingControl.HalfStarEnabledProperty, 0),
                DemoUi.BoundCheck("IsReadOnly", rating, Fui.RatingControl.IsReadOnlyProperty)),
            () => $"""<ui:RatingControl Value="{rating.Value}" HalfStarEnabled="{rating.HalfStarEnabled}"/>""",
            () => """var rating = new RatingControl { Value = 3.5, MaxRating = 5 };""");
    }
}
