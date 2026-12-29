using BreadcrumbSegment = FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment;
using FlyScreen.AppMaui.Helpers;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.ViewModels;
using FlyScreen.AppMaui.Views.Controls;
using FlyScreen.AppMaui.Views.Dialogs;
using FlyScreen.Helpers;
using FlyScreen.Helpers.Localization;
using FlyScreen.Models;
using FlyScreen.Services;
using FlyScreen.Services.Idle;
using FlyScreen.Services.Messaging;
using FlyScreen.Services.Network;
using FlyScreen.Services.Programs;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Services.Tools;
using FlyScreen.Services.Tools.Hosting;
using FlyScreen.Services.Update;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Theme;
using MauiUiProfile = FlyScreen.AppMaui.Helpers.MauiUiProfile;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace FlyScreen.AppMaui.Views.Pages;

public partial class ToolsPageView : Grid
{
    public ToolsPageView()
    {
        InitializeComponent();
    }
    private MainPage? Host => this.FindMainPage();
    private async void ToolsHelp_Clicked(object? sender, EventArgs e)
        => await PageHintHelp.ShowAsync(Host, ToolsTitleText?.Text, ToolsHintText?.Text);
    internal async void ToolsImport_Clicked(object? sender, EventArgs e)
    {
        try
        {
            string? path;
#if WINDOWS
            // unpackaged / 管理员下 MAUI FilePicker 常 COMException，并弹出空警告框
            path = await MainThread.InvokeOnMainThreadAsync(() =>
                Platforms.Windows.Win32PathPicker.PickSingleFile(
                    title: Loc.T("Tool.ImportTitle"),
                    filter: "玄鸟工具包 (*.flytool)\0*.flytool\0可执行程序 (*.exe;*.bat;*.cmd)\0*.exe;*.bat;*.cmd\0所有文件 (*.*)\0*.*\0\0"));
#else
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = Loc.T("Tool.ImportTitle"),
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.Android, new[] { "application/octet-stream", "*/*" } },
                    { DevicePlatform.iOS, new[] { "public.data" } },
                    { DevicePlatform.MacCatalyst, new[] { "public.data", "public.unix-executable" } }
                })
            });
            if (result == null) return;

            path = result.FullPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                await using var stream = await result.OpenReadAsync();
                path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), result.FileName);
                await using (var fs = File.Create(path))
                    await stream.CopyToAsync(fs);
            }
#endif
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;

            var plan = ToolService.Instance.AnalyzeImport(path);
            if (!plan.Ok)
            {
                await AskAsync(Loc.T("Tool.ImportTitle"),
                    string.IsNullOrWhiteSpace(plan.Message) ? "无法导入所选文件" : plan.Message, "OK");
                return;
            }

            var overwrite = true;
            if (plan.HasConflict)
            {
                overwrite = await AskAsync(
                    Loc.T("Tool.ImportTitle"),
                    string.Format(Loc.T("Tool.ImportOverwrite"), plan.DisplayName),
                    Loc.T("Tool.Overwrite"),
                    Loc.T("Tool.Discard"));
                if (!overwrite)
                {
                    Host!.SetStatusText(Loc.T("Tool.ImportDiscarded"));
                    return;
                }
            }

            var r = await ToolService.Instance.CommitImportAsync(plan, overwrite);
            Host!.SetStatusText(r.Message);
            if (!r.Success)
            {
                await AskAsync(Loc.T("Tool.ImportTitle"),
                    string.IsNullOrWhiteSpace(r.Message) ? "导入失败" : r.Message, "OK");
            }
            RefreshToolsPage();
        }
        catch (Exception ex)
        {
            var msg = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            await AskAsync(Loc.T("Tool.ImportTitle"), msg, "OK");
        }
    }

    internal void RegisterToolUiBridge()
    {
        if (_toolUiBridgeRegistered) return;
        _toolUiBridgeRegistered = true;
        FlyScreen.AppMaui.Tools.Ui.ToolUiBootstrap.RegisterAll(() => Navigation);
    }

    internal async Task HandleToolActionAsync(ToolCardRow row, bool primary, bool fromMenu = false)
    {
        try
        {
            if (row.IsLocalProgram)
            {
                if (primary)
                {
                    var (ok, message) = ToolService.Instance.LaunchLocalProgram(row.Id);
                    if (!string.IsNullOrWhiteSpace(message))
                        Host!.SetStatusText(message);
                    if (!ok && !string.IsNullOrWhiteSpace(message))
                        await AskAsync(Loc.T("Tool.Title"), message, "OK");
                }
                else
                {
                    var r = ToolService.Instance.RemoveLocalProgram(row.Id);
                    Host!.SetStatusText(r.Message);
                    RefreshToolsPage();
                }
                return;
            }

            if (!row.IsInstalled && primary)
            {
                if (row.IsInstalling) return;
                var r = await ToolService.Instance.InstallAsync(row.Id);
                if (r.Success)
                    Host!.SetStatusText(r.Message);
                else
                    await AskAsync(Loc.T("Tool.Install"), r.Message, "OK");
                RefreshToolsPage();
                return;
            }

            if (!primary && row.IsInstalled)
            {
                var r = await ToolService.Instance.UninstallAsync(row.Id);
                if (r.Success)
                    Host!.SetStatusText(r.Message);
                else
                    await AskAsync(Loc.T("Tool.Install"), r.Message, "OK");
                RefreshToolsPage();
                return;
            }

            if (primary)
            {
                var (ok, message) = await ToolService.Instance.PrimaryAsync(row, fromMenu);
                if (!string.IsNullOrWhiteSpace(message))
                    Host!.SetStatusText(message);
                if (!ok && !string.IsNullOrWhiteSpace(message))
                    await AskAsync(Loc.T("Tool.Title"), message, "OK");
                RefreshToolsPage();
            }
        }
        catch (Exception ex)
        {
            await AskAsync(Loc.T("Tool.Title"), ex.Message, "OK");
        }
    }
    internal View CreateToolCard(ToolCardRow row, double cardWidth, bool fillWidth)
    {
        var dark = MauiThemeService.IsDark(MauiThemeService.Current);
        var line = ResolveThemeColor("Line") ?? Color.FromArgb(dark ? "#334155" : "#E5E7EB");
        // 卡片自带底色：深色主题用深底+浅字，避免浅底配浅字看不清
        var text = Color.FromArgb(dark ? "#E2E8F0" : "#111827");
        var muted = Color.FromArgb(dark ? "#94A3B8" : "#6B7280");
        var subtle = ResolveThemeColor("SubtleBg") ?? Color.FromArgb(dark ? "#0F172A" : "#F3F4F6");
        var blue = ResolveThemeColor("Blue") ?? Color.FromArgb("#2563EB");
        var blueHover = ResolveThemeColor("BlueHover") ?? Color.FromArgb(dark ? "#243447" : "#EFF6FF");
        var progressColor = ResolveThemeColor("BlueSoft") ?? Color.FromArgb(dark ? "#3B82F6" : "#93C5FD");
        var baseBg = Color.FromArgb(ResolveToolCardBgHex(row.VisualState, dark));

        var progress = new BoxView
        {
            Color = progressColor,
            Opacity = 0.55,
            InputTransparent = true,
            IsVisible = row.IsInstalling,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Fill,
            WidthRequest = Math.Max(0, cardWidth * row.InstallProgressRatio)
        };

        var hoverWash = new BoxView
        {
            Color = blueHover,
            Opacity = 0.32,
            InputTransparent = true,
            IsVisible = false
        };

        View iconContent;
        if (GetToolIconImage(row.IconKey) is { } toolIcon)
        {
            iconContent = new Image
            {
                Source = toolIcon,
                WidthRequest = 36,
                HeightRequest = 36,
                Aspect = Aspect.AspectFit,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
        }
        else
        {
            iconContent = MauiIcon.Create(IconCodes.Placeholder, text, 22);
        }

        var iconTile = new Border
        {
            WidthRequest = 48,
            HeightRequest = 48,
            Stroke = line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = subtle,
            VerticalOptions = LayoutOptions.Center,
            Content = iconContent
        };

        var titleRow = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new Label
                {
                    Text = row.Name,
                    FontAttributes = FontAttributes.Bold,
                    FontSize = 15,
                    TextColor = text,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    VerticalOptions = LayoutOptions.Center
                },
                new Label
                {
                    Text = row.StatusText,
                    FontSize = 11,
                    TextColor = muted,
                    VerticalOptions = LayoutOptions.Center
                }
            }
        };

        var summary = new Label
        {
            Text = row.Summary,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
            TextColor = muted,
            LineBreakMode = LineBreakMode.WordWrap,
            MaxLines = 2,
            HorizontalOptions = LayoutOptions.Fill
        };

        var textCol = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Fill,
            Children = { titleRow, summary }
        };

        var moreBtn = new Button
        {
            Text = string.Empty,
            FontSize = 16,
            FontAttributes = FontAttributes.Bold,
            TextColor = muted,
            BackgroundColor = Colors.Transparent,
            BorderWidth = 0,
            WidthRequest = 28,
            HeightRequest = 28,
            Padding = 0,
            Margin = new Thickness(0, -2, 0, 0),
            VerticalOptions = LayoutOptions.Start,
            HorizontalOptions = LayoutOptions.End
        };
        MauiAppIcons.SetIconOnly(moreBtn, IconCodes.More, 16);
        ToolTipProperties.SetText(moreBtn, "更多操作");
        moreBtn.Clicked += async (_, _) => await ShowToolCardMenuAsync(moreBtn, row);

        var body = new Grid
        {
            Padding = new Thickness(12, 10, 8, 10),
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            ],
            Children = { iconTile, textCol, moreBtn }
        };
        Grid.SetColumn(iconTile, 0);
        Grid.SetColumn(textCol, 1);
        Grid.SetColumn(moreBtn, 2);
        textCol.Margin = new Thickness(12, 0, 6, 0);

        var border = new Border
        {
            HeightRequest = 104,
            Margin = new Thickness(6),
            Stroke = line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = baseBg,
            Content = new Grid { Children = { progress, hoverWash, body } }
        };
        if (fillWidth)
        {
            border.HorizontalOptions = LayoutOptions.Fill;
            border.WidthRequest = -1;
        }
        else
        {
            border.WidthRequest = cardWidth;
            border.HorizontalOptions = LayoutOptions.Start;
        }
        // 工具卡片不显示悬停说明（状态已在卡片内展示）

        // Win 提权指针拖拽会自己处理单击，避免与 Capture/Handled 双触发
#if WINDOWS
        var usePointerToolDrag = row.IsInstalled && !LayoutPageView.SupportsNativeDragDrop;
#else
        const bool usePointerToolDrag = false;
#endif
        if (!usePointerToolDrag)
        {
            var tap = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
            tap.Tapped += async (_, _) =>
            {
                // 已打开则跳转工作区；停止仍走 ⋯ 菜单
                await HandleToolActionAsync(row, primary: true);
            };
            border.GestureRecognizers.Add(tap);
        }

        if (row.IsInstalled)
        {
#if WINDOWS
            // 提权进程禁用 WinUI DnD；指针 + Capture 拖到快捷栏
            if (LayoutPageView.SupportsNativeDragDrop)
            {
                var drag = new DragGestureRecognizer();
                drag.DragStarting += (_, e) =>
                {
                    e.Data.Properties["toolId"] = row.Id;
                    e.Data.Text = row.Id;
                };
                border.GestureRecognizers.Add(drag);
            }
            else
            {
                WireWindowsToolCardDrag(border, row);
            }
#else
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, e) =>
            {
                e.Data.Properties["toolId"] = row.Id;
                e.Data.Text = row.Id;
            };
            border.GestureRecognizers.Add(drag);
#endif
        }

        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) =>
        {
            border.Stroke = blue;
            hoverWash.IsVisible = true;
        };
        pointer.PointerExited += (_, _) =>
        {
            border.Stroke = line;
            hoverWash.IsVisible = false;
        };
        border.GestureRecognizers.Add(pointer);

        // 手机无三点时仍可用左滑卸载
        if (DeviceInfo.Platform == DevicePlatform.Android
            || DeviceInfo.Platform == DevicePlatform.iOS)
        {
            var swipe = new SwipeGestureRecognizer { Direction = SwipeDirection.Left };
            swipe.Swiped += async (_, _) =>
            {
                if (!row.IsInstalled) return;
                var action = row.IsLocalProgram ? Loc.T("Tool.Remove") : Loc.T("Tool.Uninstall");
                var ok = await AskAsync(
                    action,
                    row.Name,
                    action,
                    Loc.T("Tool.Cancel"));
                if (ok)
                    await HandleToolActionAsync(row, primary: false);
            };
            border.GestureRecognizers.Add(swipe);
        }

        return border;
    }

    internal static IEnumerable<(string Text, string Action)> EnumerateToolMenuActions(ToolCardRow row)
    {
        if (row.IsLocalProgram)
        {
            if (row.CanStart)
                yield return (Loc.T("Tool.Start"), "primary");
            yield return (Loc.T("Tool.Remove"), "uninstall");
            yield break;
        }

        if (!row.IsInstalled)
        {
            yield return (Loc.T("Tool.Install"), "primary");
            yield break;
        }

        if (row.CanStart)
            yield return (Loc.T("Tool.Start"), "primary");

        foreach (var contrib in ToolService.Instance.GetMenuContributions(row))
            yield return (contrib.Label, "menu:" + contrib.ActionId);

        if (row.SecondaryEnabled || row.IsInstalled)
            yield return (Loc.T("Tool.Uninstall"), "uninstall");
    }

    /// <summary>三点按钮弹出操作菜单。</summary>
    internal async Task ShowToolCardMenuAsync(View anchor, ToolCardRow row)
    {
#if WINDOWS
        if (anchor.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native)
        {
            var flyout = new Microsoft.UI.Xaml.Controls.MenuFlyout();
            foreach (var (text, action) in EnumerateToolMenuActions(row))
            {
                var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = text };
                var act = action;
                item.Click += async (_, _) => await InvokeToolMenuActionAsync(row, act);
                flyout.Items.Add(item);
            }

            flyout.ShowAt(native);
            return;
        }
#endif
        var actions = EnumerateToolMenuActions(row).Select(a => a.Text).ToArray();
        if (actions.Length == 0) return;
        var pick = await Host!.ActionSheetAsync(
            row.Name,
            Loc.T("Tool.Cancel"),
            actions);
        if (string.IsNullOrEmpty(pick) || pick == Loc.T("Tool.Cancel"))
            return;
        foreach (var (text, action) in EnumerateToolMenuActions(row))
        {
            if (string.Equals(text, pick, StringComparison.Ordinal))
            {
                await InvokeToolMenuActionAsync(row, action);
                break;
            }
        }
    }

    internal async Task InvokeToolMenuActionAsync(ToolCardRow row, string action)
    {
        if (action.StartsWith("menu:", StringComparison.Ordinal))
        {
            await ToolService.Instance.InvokeMenuAsync(row.Id, action["menu:".Length..]);
            RefreshToolsPage();
            return;
        }

        await HandleToolActionAsync(row, primary: action != "uninstall");
    }

    internal static Color? ResolveThemeColor(string key)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c)
            return c;
        return null;
    }

    internal static string ResolveToolCardBgHex(string visualState, bool dark)
        => visualState switch
        {
            ToolVisualStates.Running => dark ? "#1E3A5F" : "#DBEAFE",
            ToolVisualStates.Installed => dark ? "#0F3D2E" : "#ECFDF5",
            ToolVisualStates.LocalProgram => dark ? "#0F3D2E" : "#ECFDF5",
            ToolVisualStates.Installing => dark ? "#243447" : "#EFF6FF",
            _ => dark ? "#1E293B" : "#F3F4F6"
        };
#if WINDOWS
    internal void WireWindowsToolCardDrag(Border border, ToolCardRow row)
    {
        border.HandlerChanged += (_, _) => AttachWindowsToolCardPointer(border, row);
        AttachWindowsToolCardPointer(border, row);
    }

    internal void AttachWindowsToolCardPointer(Border border, ToolCardRow row)
    {
        if (border.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        native.Tag = new ToolWinDragTag { Border = border, Row = row };
        native.PointerPressed -= OnWindowsToolCardPointerPressed;
        native.PointerMoved -= OnWindowsToolCardPointerMoved;
        native.PointerReleased -= OnWindowsToolCardPointerReleased;
        native.PointerCanceled -= OnWindowsToolCardPointerCanceled;
        native.PointerCaptureLost -= OnWindowsToolCardPointerCaptureLost;

        native.PointerPressed += OnWindowsToolCardPointerPressed;
        native.PointerMoved += OnWindowsToolCardPointerMoved;
        native.PointerReleased += OnWindowsToolCardPointerReleased;
        native.PointerCanceled += OnWindowsToolCardPointerCanceled;
        native.PointerCaptureLost += OnWindowsToolCardPointerCaptureLost;
    }

    internal static bool IsWinUiButtonSource(object? source)
    {
        for (var d = source as Microsoft.UI.Xaml.DependencyObject;
             d != null;
             d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
        {
            if (d is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
                return true;
        }

        return false;
    }

    internal static bool TryGetWinElementBounds(VisualElement ve, out Rect bounds)
    {
        bounds = default;
        if (ve.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement fe)
            return false;
        if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0)
            return false;
        var origin = fe.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        bounds = new Rect(origin.X, origin.Y, fe.ActualWidth, fe.ActualHeight);
        return true;
    }

    internal bool TryHitToolShortcut(Windows.Foundation.Point screenPos, out int? replaceIndex)
    {
        replaceIndex = null;
        foreach (var (slot, idx) in _toolShortcutDropTargets)
        {
            if (!TryGetWinElementBounds(slot, out var b))
                continue;
            if (screenPos.X >= b.Left && screenPos.X <= b.Right
                && screenPos.Y >= b.Top && screenPos.Y <= b.Bottom)
            {
                replaceIndex = idx;
                return true;
            }
        }

        // 松在快捷栏空白处：未满则追加
        if (!ToolService.Instance.Shortcuts.IsFull
            && ToolsShortcutHost != null
            && TryGetWinElementBounds(ToolsShortcutHost, out var host)
            && screenPos.X >= host.Left && screenPos.X <= host.Right
            && screenPos.Y >= host.Top && screenPos.Y <= host.Bottom)
        {
            replaceIndex = null;
            return true;
        }

        return false;
    }

    internal Border CreateToolDragGhost(ToolCardRow row)
    {
        var dark = MauiThemeService.IsDark(MauiThemeService.Current);
        var line = ResolveThemeColor("Line") ?? Color.FromArgb(dark ? "#334155" : "#E5E7EB");
        var text = Color.FromArgb(dark ? "#E2E8F0" : "#111827");
        var subtle = ResolveThemeColor("SubtleBg") ?? Color.FromArgb(dark ? "#0F172A" : "#F3F4F6");
        return new Border
        {
            WidthRequest = ToolDragGhostSize,
            HeightRequest = ToolDragGhostSize,
            Stroke = line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = subtle,
            Opacity = 0.96,
            InputTransparent = true,
            Shadow = new Shadow
            {
                Brush = Colors.Black,
                Offset = new Point(0, 2),
                Radius = 6,
                Opacity = 0.28f
            },
            Content = CreateToolShortcutIcon(row.IconKey, text, size: 28)
        };
    }

    internal void EnsureToolDragGhost(ToolCardRow row)
    {
        if (ToolsDragGhostLayer == null)
            return;

        if (_toolWinDragGhost == null)
        {
            _toolWinDragGhost = CreateToolDragGhost(row);
            ToolsDragGhostLayer.Children.Clear();
            ToolsDragGhostLayer.Children.Add(_toolWinDragGhost);
        }

        ToolsDragGhostLayer.IsVisible = true;
        ToolsDragGhostLayer.InputTransparent = true;
        ToolsDragGhostLayer.ZIndex = 1000;
    }

    internal void MoveToolDragGhost(Windows.Foundation.Point screenPos)
    {
        if (_toolWinDragGhost == null || ToolsDragGhostLayer == null)
            return;
        if (!TryGetWinElementBounds(ToolsDragGhostLayer, out var layer))
            return;

        var x = screenPos.X - layer.X - ToolDragGhostSize / 2;
        var y = screenPos.Y - layer.Y - ToolDragGhostSize / 2;
        AbsoluteLayout.SetLayoutFlags(_toolWinDragGhost, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.None);
        AbsoluteLayout.SetLayoutBounds(
            _toolWinDragGhost,
            new Rect(x, y, ToolDragGhostSize, ToolDragGhostSize));
    }

    internal void ResetWindowsToolCardDragVisual()
    {
        if (_toolWinDragSource != null)
        {
            _toolWinDragSource.Opacity = 1;
            _toolWinDragSource = null;
        }

        if (ToolsDragGhostLayer != null)
        {
            ToolsDragGhostLayer.Children.Clear();
            ToolsDragGhostLayer.IsVisible = false;
        }

        _toolWinDragGhost = null;
    }

    internal async void FinishWindowsToolCardDrag(
        Microsoft.UI.Xaml.FrameworkElement native,
        Microsoft.UI.Xaml.Input.Pointer pointer,
        Windows.Foundation.Point screenPos,
        bool cancelled)
    {
        if (_toolWinPointerEnding || _toolWinDragRow == null)
            return;

        _toolWinPointerEnding = true;
        var row = _toolWinDragRow;
        var wasDragging = _toolWinDragging;
        try
        {
            ResetWindowsToolCardDragVisual();
            try { native.ReleasePointerCapture(pointer); } catch { /* ignore */ }

            _toolWinDragRow = null;
            _toolWinDragging = false;

            if (cancelled || row == null)
                return;

            if (wasDragging)
            {
                if (TryHitToolShortcut(screenPos, out var replaceIndex)
                    && row.IsInstalled)
                {
                    ApplyToolShortcutDrop(row.Id, replaceIndex);
                    if (Host != null)
                        Host!.SetStatusText("已加入快捷操作");
                }
                else if (Host != null)
                {
                    Host!.SetStatusText("未放到快捷栏，已取消");
                }
                return;
            }

            // 未拖过阈值：当作单击主操作（原生指针已 Handled，Tap 不会再来）
            await HandleToolActionAsync(row, primary: true);
        }
        finally
        {
            _toolWinPointerEnding = false;
        }
    }

    internal void OnWindowsToolCardPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (native.Tag is not ToolWinDragTag tag || !tag.Row.IsInstalled)
            return;
        if (!e.GetCurrentPoint(native).Properties.IsLeftButtonPressed)
            return;
        if (IsWinUiButtonSource(e.OriginalSource))
            return;

        native.CapturePointer(e.Pointer);
        var screen = e.GetCurrentPoint(null).Position;
        _toolWinDragOrigin = screen;
        _toolWinLastPos = screen;
        _toolWinDragSource = tag.Border;
        _toolWinDragRow = tag.Row;
        _toolWinDragging = false;
        e.Handled = true;
    }

    internal void OnWindowsToolCardPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_toolWinDragRow == null)
            return;

        var screen = e.GetCurrentPoint(null).Position;
        _toolWinLastPos = screen;

        if (!LayoutPageView.IsPhysicalLeftButtonDown())
        {
            FinishWindowsToolCardDrag(native, e.Pointer, screen, cancelled: false);
            e.Handled = true;
            return;
        }

        var dx = screen.X - _toolWinDragOrigin.X;
        var dy = screen.Y - _toolWinDragOrigin.Y;
        if (!_toolWinDragging && (Math.Abs(dx) >= LayoutPageView.PanDragThreshold || Math.Abs(dy) >= LayoutPageView.PanDragThreshold))
        {
            _toolWinDragging = true;
            if (_toolWinDragSource != null)
                _toolWinDragSource.Opacity = 0.55;
            EnsureToolDragGhost(_toolWinDragRow);
            if (Host != null)
                Host!.SetStatusText("拖到快捷操作栏松开");
        }

        if (_toolWinDragging)
            MoveToolDragGhost(screen);

        e.Handled = true;
    }

    internal void OnWindowsToolCardPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_toolWinDragRow == null)
            return;

        if (LayoutPageView.IsPhysicalLeftButtonDown())
        {
            e.Handled = true;
            return;
        }

        var screen = e.GetCurrentPoint(null).Position;
        _toolWinLastPos = screen;
        FinishWindowsToolCardDrag(native, e.Pointer, screen, cancelled: false);
        e.Handled = true;
    }

    internal void OnWindowsToolCardPointerCanceled(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (_toolWinDragRow == null)
            return;

        if (LayoutPageView.IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            e.Handled = true;
            return;
        }

        FinishWindowsToolCardDrag(native, e.Pointer, e.GetCurrentPoint(null).Position, cancelled: true);
        e.Handled = true;
    }

    internal void OnWindowsToolCardPointerCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_toolWinPointerEnding || _toolWinDragRow == null)
            return;
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        if (LayoutPageView.IsPhysicalLeftButtonDown())
        {
            try { native.CapturePointer(e.Pointer); } catch { /* ignore */ }
            return;
        }

        FinishWindowsToolCardDrag(native, e.Pointer, _toolWinLastPos, cancelled: false);
    }
#endif
    internal static readonly Dictionary<string, ImageSource> ToolIconCache = new(StringComparer.OrdinalIgnoreCase);

    internal static ImageSource? GetToolIconImage(string? iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey)) return null;
        var key = iconKey.Trim();
        lock (ToolIconCache)
        {
            if (ToolIconCache.TryGetValue(key, out var hit))
                return hit;
        }

        ToolBundledCatalogAssets.Ensure();
        ToolIconRegistry.EnsureFromLoadedAssemblies();
        var bytes = ToolIconRegistry.TryReadBitmapBytes(key);
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            var src = ImageSource.FromStream(() => new MemoryStream(bytes));
            lock (ToolIconCache) ToolIconCache[key] = src;
            return src;
        }
        catch
        {
            return null;
        }
    }

    internal const double ToolCardMinSlot = 240;
#if WINDOWS
    /// <summary>提权 WinUI 不能用 DragGestureRecognizer；工具→快捷栏走指针命中。</summary>
    internal const double ToolDragGhostSize = 40;

    internal sealed class ToolWinDragTag
    {
        public required Border Border { get; init; }
        public required ToolCardRow Row { get; init; }
    }
#endif

    internal void RefreshToolsPage()
    {
        if (ToolsStack == null) return;
        EnsureToolsStackLayoutHook();
        try
        {
            ToolIconRegistry.EnsureFromLoadedAssemblies();
            lock (ToolIconCache) ToolIconCache.Clear();

            var host = ResolveToolsHostWidth();
            var cols = ResolveToolColumns(host);
            _toolsColumnsTracked = cols;
            _toolsHostWidthTracked = host;

            ToolsStack.Children.Clear();
            ToolsStack.ColumnDefinitions.Clear();
            ToolsStack.RowDefinitions.Clear();
            for (var c = 0; c < cols; c++)
                ToolsStack.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            var rows = ToolCardRows.Build();
            RefreshToolsShortcuts(rows);
            var cardW = ResolveToolCardWidth(host, cols);
            for (var i = 0; i < rows.Count; i++)
            {
                var r = i / cols;
                var c = i % cols;
                while (ToolsStack.RowDefinitions.Count <= r)
                    ToolsStack.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var card = CreateToolCard(rows[i], cardW, fillWidth: true);
                Grid.SetRow(card, r);
                Grid.SetColumn(card, c);
                ToolsStack.Children.Add(card);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("刷新工具页失败: " + ex.Message);
        }

        RefreshToolsWorkspace();

        // 首次进入时宿主宽度可能尚未测到：布局后再刷一次
        if (IsVisible && _toolsHostWidthTracked < 8)
            QueueToolsRefreshAfterLayout();
    }

    internal void OnToolsWorkspaceChanged()
        => MainThread.BeginInvokeOnMainThread(RefreshToolsWorkspace);

    internal void OnToolsDisplayInfoChanged(object? sender, DisplayInfoChangedEventArgs e)
    {
        if (!IsVisible) return;
        MainThread.BeginInvokeOnMainThread(RefreshToolsPage);
    }

    internal void RefreshToolsWorkspace()
    {
        if (ToolsWorkspaceNavPanel == null || ToolsScroll == null || ToolsWorkspaceHost == null)
            return;

        var ws = ToolService.Instance.Workspace;
        var hasTabs = ws.HasOpenTabs;
        ToolsHintText.IsVisible = false;
        if (ToolsHelpBtn != null)
            ToolsHelpBtn.IsVisible = !hasTabs || ws.IsShowingCatalog;
        ToolsTitleText.IsVisible = !hasTabs;

        if (!_toolsBreadcrumbWired)
        {
            _toolsBreadcrumb.SegmentClicked += (_, e) =>
            {
                var seg = e.Segment;
                if (string.IsNullOrEmpty(seg.Id))
                    ToolService.Instance.Workspace.ShowCatalog();
                else
                    ToolService.Instance.Workspace.Activate(seg.Id);
            };
            _toolsBreadcrumb.SegmentCloseClicked += async (_, e) =>
            {
                var seg = e.Segment;
                if (string.IsNullOrEmpty(seg.Id)) return;
                var module = ToolService.Instance.Host.Get(seg.Id);
                if (module != null)
                    await module.StopAsync();
                else
                    ToolService.Instance.Workspace.Close(seg.Id);
                RefreshToolsPage();
            };
            _toolsBreadcrumbWired = true;
        }

        // 先从旧父级卸下，再 Clear：避免 Clear 后 Parent 残留导致 Add 失败、面包屑空白
        if (_toolsBreadcrumb.Parent is Layout oldParent)
            oldParent.Children.Remove(_toolsBreadcrumb);
        ToolsWorkspaceNavPanel.Children.Clear();
        ToolsWorkspaceNavPanel.IsVisible = true;
        if (hasTabs)
        {
            var crumbs = new List<BreadcrumbSegment>
            {
                new()
                {
                    Id = "",
                    Title = Loc.T("Tool.Workspace.Catalog"),
                    IsActive = ws.IsShowingCatalog,
                    IsClickable = true
                }
            };
            foreach (var tab in ws.OpenTabs)
            {
                var active = !ws.IsShowingCatalog
                    && string.Equals(ws.ActiveToolId, tab.ToolId, StringComparison.OrdinalIgnoreCase);
                crumbs.Add(new BreadcrumbSegment
                {
                    Id = tab.ToolId,
                    Title = tab.Title,
                    IsActive = active,
                    IsClickable = true,
                    ShowClose = true
                });
            }
            _toolsBreadcrumb.SetItems(crumbs);
            _toolsBreadcrumb.IsVisible = true;
            ToolsWorkspaceNavPanel.Children.Add(_toolsBreadcrumb);
        }

        var showCatalog = ws.IsShowingCatalog || !hasTabs;
        if (ToolsShortcutHost != null)
            ToolsShortcutHost.IsVisible = showCatalog;

        if (showCatalog)
        {
            ToolsScroll.IsVisible = true;
            ToolsWorkspaceHost.IsVisible = false;
            // 有打开页签时保留 Content：视频墙画中画等浮窗依赖工具页未卸载。
            // 全部关闭或 Content 对应工具已关时再清空。
            if (!hasTabs
                || (!string.IsNullOrEmpty(_toolsWorkspaceContentToolId)
                    && !ws.OpenTabs.Any(t =>
                        string.Equals(t.ToolId, _toolsWorkspaceContentToolId, StringComparison.OrdinalIgnoreCase))))
            {
                ToolsWorkspaceHost.Content = null;
                _toolsWorkspaceContentToolId = null;
            }
        }
        else
        {
            ToolsScroll.IsVisible = false;
            ToolsWorkspaceHost.IsVisible = true;
            var activeId = ws.ActiveToolId;
            if (string.IsNullOrEmpty(activeId))
                return;

            // 安装/ALC 加载后补扫；避免工厂未注册时 Content 一直为 null 只剩空白
            ToolService.Instance.RefreshToolUiContributors();
            View? content = null;
            try
            {
                content = ToolService.Instance.CreateWorkspaceContent(activeId) as View;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"创建工具工作区失败 {activeId}: {ex.Message}");
            }

            if (content == null)
            {
                content = new Label
                {
                    Text = Loc.T("Tool.Workspace.NoUi"),
                    Margin = new Thickness(8),
                    FontSize = 13,
                    LineBreakMode = LineBreakMode.WordWrap
                };
            }

            if (ToolsWorkspaceHost.Content == null
                || ToolsWorkspaceHost.Content.GetType() != content.GetType())
            {
                ToolsWorkspaceHost.Content = content;
            }

            _toolsWorkspaceContentToolId = activeId;
        }
    }

    internal void EnsureToolsStackLayoutHook()
    {
        if (ToolsStack == null || _toolsStackHooked) return;
        _toolsStackHooked = true;
        ToolsStack.SizeChanged += (_, _) => OnToolsHostSizeChanged();
        if (ToolsScroll != null)
            ToolsScroll.SizeChanged += (_, _) => OnToolsHostSizeChanged();
    }

    internal void OnToolsHostSizeChanged()
    {
        if (!IsVisible) return;
        var w = ResolveToolsHostWidth();
        var cols = ResolveToolColumns(w);
        if (w < 8) return;
        if (Math.Abs(w - _toolsHostWidthTracked) < 12 && cols == _toolsColumnsTracked)
            return;
        _toolsHostWidthTracked = w;
        _toolsColumnsTracked = cols;
        RefreshToolsPage();
    }

    internal void QueueToolsRefreshAfterLayout()
    {
        if (_toolsRefreshQueued) return;
        _toolsRefreshQueued = true;
        Dispatcher.Dispatch(async () =>
        {
            try
            {
                await Task.Delay(32);
                if (!IsVisible) return;
                RefreshToolsPage();
            }
            finally
            {
                _toolsRefreshQueued = false;
            }
        });
    }

    internal double ResolveToolsHostWidth()
    {
        if (ToolsScroll?.Width > 8) return ToolsScroll.Width;
        if (ToolsStack?.Width > 8) return ToolsStack.Width;
        if (Width > 8) return Math.Max(0, Width - 32);
        if (Host!.MainPaneWidth is > 8 and var w) return Math.Max(0, w - (CompactLayout ? 40 : 64));
        return 0;
    }

    /// <summary>手机竖屏 1 列；电脑宽度够时至少 2 列；更宽/横屏继续加列。</summary>
    internal int ResolveToolColumns(double hostWidth)
    {
        if (Ui.Kind == MauiUiProfileKind.PhonePortrait)
            return 1;
        if (Ui.Kind == MauiUiProfileKind.PhoneLandscape)
            return hostWidth >= 520 ? 2 : 1;

        if (hostWidth < 40)
            return Ui.CompactNav ? 1 : 2;

        var byWidth = Math.Max(1, (int)Math.Floor(hostWidth / ToolCardMinSlot));
        // 电脑 / 平板 / 横屏：≥400 时默认至少两列
        if (hostWidth >= 400)
            return Math.Max(2, byWidth);
        return byWidth;
    }

    internal double ResolveToolCardWidth(double host, int cols)
    {
        if (host < 40)
            return cols <= 1 ? 360 : ToolCardMinSlot;
        return Math.Max(140, Math.Floor(host / cols) - 12);
    }

    /// <summary>桌面（Maui-Win 等）：单击主操作、右上角三点菜单、悬停；手机：单击 + 左滑卸载。</summary>
    internal void RefreshToolsShortcuts(IReadOnlyList<ToolCardRow>? rows = null)
    {
        if (ToolsShortcutBar == null) return;
        ToolsShortcutBar.Children.Clear();
#if WINDOWS
        _toolShortcutDropTargets.Clear();
#endif
        rows ??= ToolCardRows.Build();
        var occupied = ToolService.Instance.Shortcuts.Occupied;
        var dark = MauiThemeService.IsDark(MauiThemeService.Current);
        var muted = Color.FromArgb(dark ? "#94A3B8" : "#6B7280");
        var line = Color.FromArgb(dark ? "#334155" : "#E5E7EB");
        var text = Color.FromArgb(dark ? "#E2E8F0" : "#111827");
        var subtle = ResolveThemeColor("SubtleBg") ?? Color.FromArgb(dark ? "#0F172A" : "#F3F4F6");

        for (var i = 0; i < occupied.Count; i++)
        {
            var index = i;
            var id = occupied[i];
            var row = rows.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
            if (row == null) continue;

            var border = new Border
            {
                WidthRequest = 64,
                BackgroundColor = Colors.Transparent,
                VerticalOptions = LayoutOptions.Start
            };
            border.Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    new Border
                    {
                        WidthRequest = 40,
                        HeightRequest = 40,
                        Stroke = line,
                        StrokeThickness = 1,
                        StrokeShape = new RoundRectangle { CornerRadius = 8 },
                        BackgroundColor = subtle,
                        HorizontalOptions = LayoutOptions.Center,
                        Content = CreateToolShortcutIcon(row.IconKey, text, size: 28)
                    },
                    new Label
                    {
                        Text = row.Name,
                        FontSize = 11,
                        TextColor = text,
                        HorizontalTextAlignment = TextAlignment.Center,
                        LineBreakMode = LineBreakMode.TailTruncation,
                        MaxLines = 1
                    }
                }
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await HandleToolActionAsync(row, primary: true);
            border.GestureRecognizers.Add(tap);
#if WINDOWS
            // 对齐 Win 桌面右键移除；原先只有上滑，鼠标右键无效
            WireWindowsToolShortcutContextMenu(border, index);
#else
            var longPress = new SwipeGestureRecognizer { Direction = SwipeDirection.Up };
            longPress.Swiped += (_, _) =>
            {
                ToolService.Instance.Shortcuts.SetSlot(index, null);
                RefreshToolsShortcuts();
            };
            border.GestureRecognizers.Add(longPress);
#endif
            WireToolsShortcutDrop(border, rows, replaceIndex: index);
            ToolsShortcutBar.Children.Add(border);
        }

        if (!ToolService.Instance.Shortcuts.IsFull)
        {
            var placeholder = new Border
            {
                WidthRequest = 64,
                BackgroundColor = Colors.Transparent,
                VerticalOptions = LayoutOptions.Start
            };
            placeholder.Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    new Border
                    {
                        WidthRequest = 40,
                        HeightRequest = 40,
                        Stroke = muted,
                        StrokeThickness = 1.5,
                        StrokeDashArray = [3, 2],
                        StrokeShape = new RoundRectangle { CornerRadius = 8 },
                        BackgroundColor = Colors.Transparent,
                        HorizontalOptions = LayoutOptions.Center
                    },
                    new Label
                    {
                        Text = Loc.T("Tool.Shortcut.DragHere"),
                        FontSize = 11,
                        TextColor = muted,
                        HorizontalTextAlignment = TextAlignment.Center
                    }
                }
            };
            WireToolsShortcutDrop(placeholder, rows, replaceIndex: null);
            ToolsShortcutBar.Children.Add(placeholder);
        }
    }

    internal static View CreateToolShortcutIcon(string? iconKey, Color text, double size)
    {
        if (GetToolIconImage(iconKey) is { } toolIcon)
        {
            return new Image
            {
                Source = toolIcon,
                WidthRequest = size,
                HeightRequest = size,
                Aspect = Aspect.AspectFit,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
        }

        return MauiIcon.Create(IconCodes.Placeholder, text, size * 0.7);
    }

    internal void WireToolsShortcutDrop(Border border, IReadOnlyList<ToolCardRow> rows, int? replaceIndex)
    {
#if WINDOWS
        if (!LayoutPageView.SupportsNativeDragDrop)
        {
            // 提权下无 OLE Drop；松手时按屏幕坐标命中此槽
            _toolShortcutDropTargets.Add((border, replaceIndex));
            return;
        }
#endif
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) => e.AcceptedOperation = DataPackageOperation.Copy;
        drop.Drop += (_, e) =>
        {
            if (!e.Data.Properties.TryGetValue("toolId", out var v) || v is not string toolId)
                return;
            if (!rows.Any(r => string.Equals(r.Id, toolId, StringComparison.OrdinalIgnoreCase) && r.IsInstalled))
                return;
            ApplyToolShortcutDrop(toolId, replaceIndex);
        };
        border.GestureRecognizers.Add(drop);
    }

#if WINDOWS
    internal void WireWindowsToolShortcutContextMenu(Border border, int index)
    {
        border.HandlerChanged += (_, _) => AttachWindowsToolShortcutContextMenu(border, index);
        AttachWindowsToolShortcutContextMenu(border, index);
    }

    internal void AttachWindowsToolShortcutContextMenu(Border border, int index)
    {
        if (border.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)
            return;

        native.Tag = index;
        native.RightTapped -= OnWindowsToolShortcutRightTapped;
        native.RightTapped += OnWindowsToolShortcutRightTapped;
    }

    internal void OnWindowsToolShortcutRightTapped(
        object sender,
        Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if (sender is not Microsoft.UI.Xaml.FrameworkElement native)
            return;
        if (native.Tag is not int index)
            return;

        e.Handled = true;
        var flyout = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        var clear = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem
        {
            Text = Loc.T("Tool.Shortcut.Clear")
        };
        var slotIndex = index;
        clear.Click += (_, _) =>
        {
            ToolService.Instance.Shortcuts.SetSlot(slotIndex, null);
            RefreshToolsShortcuts();
        };
        flyout.Items.Add(clear);
        var pos = e.GetPosition(native);
        flyout.ShowAt(
            native,
            new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = pos });
    }
#endif

    internal void ApplyToolShortcutDrop(string toolId, int? replaceIndex)
    {
        if (replaceIndex is int idx)
            ToolService.Instance.Shortcuts.SetSlot(idx, toolId);
        else
            ToolService.Instance.Shortcuts.TryAppend(toolId);
        RefreshToolsShortcuts();
    }
    internal readonly FlyBreadcrumbBar _toolsBreadcrumb = FlyScreen.AppMaui.MainPage.CreateBreadcrumb();
    internal bool _toolsBreadcrumbWired;
    internal string? _toolsWorkspaceContentToolId;
    internal bool _toolUiBridgeRegistered;
    internal bool _toolsStackHooked;
    internal double _toolsHostWidthTracked;
    internal bool _toolsRefreshQueued;
    internal int _toolsColumnsTracked;
    internal readonly List<(Border Border, int? ReplaceIndex)> _toolShortcutDropTargets = new();
    internal Border? _toolWinDragSource;
    internal Border? _toolWinDragGhost;
    internal ToolCardRow? _toolWinDragRow;
#if WINDOWS
    internal Windows.Foundation.Point _toolWinDragOrigin;
    internal Windows.Foundation.Point _toolWinLastPos;
#endif
    internal bool _toolWinDragging;
    internal bool _toolWinPointerEnding;

    private Task<bool> AskAsync(string title, string message, string accept, string cancel) =>
        Host!.ConfirmAsync(title, message, accept, cancel);

    private Task AskAsync(string title, string message, string ok) => Host!.NotifyAsync(title, message);

    /// <summary>宿主服务入口。</summary>
    private MauiAppHost? AppHost => Host?.Services;

    /// <summary>当前 UI 度量（桌面/紧凑由宿主决定）。</summary>
    private MauiUiMetrics Ui => Host?.Ui ?? FlyScreen.AppMaui.Helpers.MauiUiProfile.Desktop();

    /// <summary>是否紧凑布局。</summary>
    private bool CompactLayout => Host?.CompactLayout ?? false;
}

