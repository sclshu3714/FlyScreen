using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlyScreen.Helpers.Localization;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Theme;
using FlyScreen.Ui.Themes;

using UiButton = FlyScreen.Ui.Controls.Button;
using UiTextBlock = FlyScreen.Ui.Controls.TextBlock;

namespace FlyScreen.Tool.FileVault.Ui.Win;

/// <summary>保险箱独立弹窗：控件库窗体 + 实心色板。</summary>
internal static class FileVaultWinDialogTheme
{
    public static FlyWindow Create(Window? owner, string title, double width, double minHeight = 0)
    {
        var win = new FlyWindow
        {
            Title = title,
            Width = width,
            MinHeight = minHeight,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowMinimize = false,
            ShowMaximize = false,
            Owner = owner,
            WindowStartupLocation = owner == null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner
        };
        Apply(win);
        return win;
    }

    public static void Apply(Window win)
    {
        win.FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        win.FontSize = 13;
        ApplyPalette(win);
        win.Loaded += (_, _) => ApplyPalette(win);
    }

    public static void Alert(Window? owner, string title, string message)
    {
        var win = Create(owner, title, 420, 140);
        var ok = new UiButton
        {
            Content = Loc.T("Tool.FileVault.Ok"),
            Appearance = ControlAppearance.Primary,
            IsDefault = true,
            IsCancel = true
        };
        ok.Click += (_, _) => win.DialogResult = true;
        win.Content = BuildMessageBody(message, ok);
        win.ShowDialog();
    }

    public static bool Confirm(Window? owner, string title, string message)
    {
        var win = Create(owner, title, 420, 150);
        var accepted = false;
        var ok = new UiButton
        {
            Content = Loc.T("Tool.FileVault.Ok"),
            Appearance = ControlAppearance.Primary,
            IsDefault = true
        };
        var cancel = new UiButton
        {
            Content = Loc.T("Tool.FileVault.Cancel"),
            Appearance = ControlAppearance.Secondary,
            IsCancel = true
        };
        ok.Click += (_, _) =>
        {
            accepted = true;
            win.DialogResult = true;
        };
        cancel.Click += (_, _) => win.DialogResult = false;
        win.Content = BuildMessageBody(message, cancel, ok);
        win.ShowDialog();
        return accepted;
    }

    private static StackPanel BuildMessageBody(string message, params UiButton[] buttons)
    {
        var group = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16)
        };
        for (var i = 0; i < buttons.Length; i++)
        {
            if (i < buttons.Length - 1)
                buttons[i].Margin = new Thickness(0, 0, 8, 0);
            group.Children.Add(buttons[i]);
        }

        return new StackPanel
        {
            Children =
            {
                new UiTextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16, 16, 16, 0)
                },
                group
            }
        };
    }

    private static void ApplyPalette(Window win)
    {
        WpfDialogTheme.ApplyTo(win);
        var theme = WpfDialogTheme.ResolveTheme();
        var map = ThemePalette.ToColorMap(ThemePalette.ForDialog(theme));
        foreach (var (key, hex) in map)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex)!;
            var brush = new SolidColorBrush(color);
            win.Resources[key] = brush;
            win.Resources[key + "Brush"] = brush;
        }

        win.Background = (Brush)win.Resources["WinBg"];
        win.Foreground = (Brush)win.Resources["Text"];
        if (win is FluentWindow fluent)
        {
            fluent.SurfaceOpacity = 1;
            fluent.ApplyThemeChrome(theme, null);
        }
    }
}
