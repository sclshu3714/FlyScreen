using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Typography;

using Button = FlyScreen.Ui.Controls.Button;
using TextBlock = FlyScreen.Ui.Controls.TextBlock;

namespace FlyScreen.Uninstaller;

/// <summary>卸载器用主题确认框。</summary>
internal static class UninstallPrompt
{
    public static bool Confirm(Window owner, string message, string title)
    {
        var win = Create(owner, title);
        var accepted = false;
        var ok = new Button { Content = "确定", Appearance = ControlAppearance.Primary, IsDefault = true, MinWidth = 88 };
        var cancel = new Button { Content = "取消", Appearance = ControlAppearance.Secondary, IsCancel = true, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => { accepted = true; win.DialogResult = true; };
        cancel.Click += (_, _) => win.DialogResult = false;
        win.Content = Body(message, cancel, ok);
        win.ShowDialog();
        return accepted;
    }

    public static void Alert(Window owner, string title, string message)
    {
        var win = Create(owner, title);
        var ok = new Button { Content = "确定", Appearance = ControlAppearance.Primary, IsDefault = true, IsCancel = true, MinWidth = 88 };
        ok.Click += (_, _) => win.DialogResult = true;
        win.Content = Body(message, ok);
        win.ShowDialog();
    }

    private static FlyWindow Create(Window owner, string title) => new()
    {
        Title = title,
        Width = 420,
        SizeToContent = SizeToContent.Height,
        ResizeMode = ResizeMode.NoResize,
        ShowInTaskbar = false,
        ShowMinimize = false,
        ShowMaximize = false,
        Owner = owner,
        WindowStartupLocation = WindowStartupLocation.CenterOwner
    };

    private static StackPanel Body(string message, params Button[] buttons)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16)
        };
        foreach (var button in buttons)
            row.Children.Add(button);

        return new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    FontTypography = FontTypography.Body,
                    Margin = new Thickness(16, 16, 16, 0)
                },
                row
            }
        };
    }
}
