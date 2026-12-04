using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Avalonia.Demo;
using Fui = FlyScreen.Ui.Avalonia.Controls;

namespace FlyScreen.Ui.Gallery.Avalonia.Pages;

/// <summary>「反馈」分类：InfoBar / Snackbar / Progress / 对话框 / Badge / Flyout / Rating。</summary>
internal static class FeedbackDemos
{
    public static Control InfoBar()
    {
        var bar = new Fui.InfoBar
        {
            Width = 480,
            Title = "Update available",
            Message = "A new version of FlyScreen.Ui is ready.",
            Severity = Fui.InfoBarSeverity.Informational,
            IsOpen = true
        };
        return DemoUi.Build(
            bar,
            DemoUi.Stack(
                DemoUi.Label("Severity"),
                DemoUi.EnumCombo(bar.Severity, s => bar.Severity = s),
                DemoUi.BoundCheck("IsOpen", bar, Fui.InfoBar.IsOpenProperty),
                DemoUi.BoundCheck("IsClosable", bar, Fui.InfoBar.IsClosableProperty)),
            () => $"""<ui:InfoBar Title="{bar.Title}" Message="{bar.Message}" Severity="{bar.Severity}" />""",
            () => """var bar = new InfoBar { Title = "Update available", Message = "..." };""");
    }

    public static Control Snackbar()
    {
        var presenter = new Fui.SnackbarPresenter { Height = 80, MinWidth = 320 };
        var appearance = ControlAppearance.Success;
        var button = new Fui.Button { Content = "Show Snackbar", Appearance = ControlAppearance.Primary };
        button.Click += async (_, _) =>
        {
            var snackbar = new Fui.Snackbar(presenter)
            {
                Title = "Saved",
                Content = "Settings written.",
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
                DemoUi.EnumCombo(appearance, a => appearance = a)),
            () => """
                  <ui:SnackbarPresenter x:Name="RootSnackbar"/>
                  <!-- code: await new Snackbar(RootSnackbar){ Title="Saved" }.ShowAsync(); -->
                  """,
            () => """
                  var snackbar = new Snackbar(presenter) { Title = "Saved", Content = "Settings written." };
                  await snackbar.ShowAsync();
                  """);
    }

    public static Control ProgressBar()
    {
        var bar = new Fui.ProgressBar { Width = 280, Minimum = 0, Maximum = 100, Value = 65, IsIndeterminate = false };
        return DemoUi.Build(
            bar,
            DemoUi.Stack(
                DemoUi.BoundCheck("IsIndeterminate", bar, Fui.ProgressBar.IsIndeterminateProperty, 0),
                DemoUi.Label("Value", 12),
                DemoUi.NumberEditor(bar.Value, 0, 100, v => bar.Value = v, 5)),
            () => $"""<ui:ProgressBar Value="{bar.Value}" Minimum="0" Maximum="100" Width="280" IsIndeterminate="{bar.IsIndeterminate}"/>""",
            () => """var bar = new ProgressBar { Value = 65, IsIndeterminate = false };""");
    }

    public static Control ProgressRing()
    {
        var ring = new Fui.ProgressRing { Width = 48, Height = 48, IsIndeterminate = false, Progress = 65 };
        return DemoUi.Build(
            ring,
            DemoUi.Stack(
                DemoUi.BoundCheck("IsIndeterminate", ring, Fui.ProgressRing.IsIndeterminateProperty, 0),
                DemoUi.Hint("默认 Progress=65 确定弧；勾选 IsIndeterminate 看不确定动画", 8),
                DemoUi.Label("Progress", 12),
                DemoUi.NumberEditor(ring.Progress, 0, 100, v => ring.Progress = v, 5)),
            () => $"""<ui:ProgressRing IsIndeterminate="{ring.IsIndeterminate}" Progress="{ring.Progress}" Width="48" Height="48"/>""",
            () => """var ring = new ProgressRing { IsIndeterminate = false, Progress = 65 };""");
    }

    public static Control ContentDialog()
    {
        var host = new Fui.ContentDialogHost();
        var result = DemoUi.Hint("", 12);
        result.HorizontalAlignment = HorizontalAlignment.Center;
        var open = new Fui.Button { Content = "Open dialog", Appearance = ControlAppearance.Danger };
        open.Click += async (_, _) =>
        {
            var dialog = new Fui.ContentDialog
            {
                Title = "Confirm delete",
                Content = DemoUi.Body("This action cannot be undone."),
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel"
            };
            var r = await dialog.ShowAsync(host);
            result.Text = $"Result: {r}";
        };

        var root = new Grid
        {
            MinHeight = 260,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        root.Children.Add(new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { open, result }
        });
        root.Children.Add(host);

        return DemoUi.Build(
            root,
            DemoUi.Hint("ContentDialogHost.ShowAsync 隔离浮层"),
            () => """<ui:ContentDialogHost x:Name="DialogHost"/>""",
            () => """var result = await dialog.ShowAsync(dialogHost);""");
    }

    public static Control MessageBox()
    {
        var log = DemoUi.Hint("", 12);
        log.HorizontalAlignment = HorizontalAlignment.Center;
        var severity = Fui.InfoBarSeverity.Warning;
        var open = new Fui.Button { Content = "打开 MessageBox", Appearance = ControlAppearance.Primary };
        open.Click += async (_, _) =>
        {
            var box = new Fui.MessageBox
            {
                Title = "确认操作",
                Content = "是否保存当前更改？",
                PrimaryButtonText = "保存",
                SecondaryButtonText = "不保存",
                CloseButtonText = "取消",
                Severity = severity
            };
            var r = await box.ShowDialogAsync(TopLevel.GetTopLevel(open) as Window);
            log.Text = $"Result: {r}";
        };
        return DemoUi.Build(
            DemoUi.Stack(open, log),
            DemoUi.Stack(
                DemoUi.Hint("ShowDialogAsync + Primary/Secondary/Close；扩展 Severity。"),
                DemoUi.Label("Severity", 12),
                DemoUi.EnumCombo(severity, s => severity = s)),
            () => """
                  var box = new MessageBox { Title = "确认", Content = "...", PrimaryButtonText = "确定" };
                  var result = await box.ShowDialogAsync();
                  """,
            () => """await MessageBox.ShowAsync("标题", "内容");""");
    }

    public static Control Badge()
    {
        var badge = new Fui.Badge { Content = "NEW", Appearance = ControlAppearance.Primary };
        return DemoUi.Build(
            badge,
            DemoUi.Stack(
                DemoUi.Label("Appearance"),
                DemoUi.EnumCombo(ControlAppearance.Primary, a => badge.Appearance = a, 180),
                DemoUi.Label("Content", 12),
                DemoUi.TextEditor("NEW", t => badge.Content = t, 180)),
            () => $"""<ui:Badge Appearance="{badge.Appearance}" Content="{badge.Content}"/>""",
            () => """var badge = new Badge { Content = "NEW", Appearance = ControlAppearance.Primary };""");
    }

    public static Control Flyout()
    {
        var btn = new Fui.Button { Content = "打开 Flyout", Appearance = ControlAppearance.Secondary };
        var flyout = new Fui.Flyout
        {
            Content = DemoUi.Body("这是 Flyout 内容，点击外部关闭。"),
            Placement = PlacementMode.Bottom,
            PlacementTarget = btn
        };
        btn.Click += (_, _) => flyout.IsOpen = true;
        return DemoUi.Build(
            DemoUi.Stack(btn, flyout),
            DemoUi.Stack(DemoUi.BoundCheck("IsOpen", flyout, Fui.Flyout.IsOpenProperty, 0)),
            () => """
                  <ui:Button x:Name="Anchor" Content="打开"/>
                  <ui:Flyout PlacementTarget="{Binding ElementName=Anchor}" IsOpen="True">...</ui:Flyout>
                  """,
            () => """
                  flyout.PlacementTarget = button;
                  flyout.IsOpen = true;
                  """);
    }

    public static Control InfoBadge()
    {
        var badge = new Fui.InfoBadge { Value = "3", Severity = Fui.InfoBadgeSeverity.Critical };
        return DemoUi.Build(
            badge,
            DemoUi.Stack(
                DemoUi.Hint("Severity + Value"),
                DemoUi.Label("Severity", 12),
                DemoUi.EnumCombo(badge.Severity, s => badge.Severity = s, 180),
                DemoUi.Label("Value", 12),
                DemoUi.TextEditor(badge.Value, t => badge.Value = t, 180)),
            () => $"""<ui:InfoBadge Value="{badge.Value}" Severity="{badge.Severity}"/>""",
            () => """var badge = new InfoBadge { Value = "3", Severity = InfoBadgeSeverity.Critical };""");
    }

    public static Control ThumbRate()
    {
        var rate = new Fui.ThumbRate { State = Fui.ThumbRateState.None };
        var log = DemoUi.Hint("State: None", 12);
        log.HorizontalAlignment = HorizontalAlignment.Center;
        rate.StateChanged += (_, _) => log.Text = $"State: {rate.State}";
        return DemoUi.Build(
            DemoUi.Stack(rate, log),
            DemoUi.Hint("点击切换 Liked / Disliked；再点取消。"),
            () => $"""<ui:ThumbRate State="{rate.State}"/>""",
            () => """var rate = new ThumbRate { State = ThumbRateState.None };""");
    }

    public static Control RatingControl()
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
