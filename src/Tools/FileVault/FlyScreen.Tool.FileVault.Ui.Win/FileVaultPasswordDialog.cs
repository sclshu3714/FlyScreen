using System.Windows;
using System.Windows.Controls;
using FlyScreen.Helpers.Localization;
using FlyScreen.Ui.Appearance;

using SecurePasswordBox = FlyScreen.Ui.Controls.PasswordBox;
using Button = FlyScreen.Ui.Controls.Button;

namespace FlyScreen.Tool.FileVault.Ui.Win;

internal static class FileVaultPasswordDialog
{
    public static string? Show(Window? owner, string? title)
    {
        var win = FileVaultWinDialogTheme.Create(
            owner,
            title ?? Loc.T("Tool.FileVault.Password"),
            360,
            160);

        var pwd = new SecurePasswordBox
        {
            Margin = new Thickness(16, 16, 16, 8),
            Height = 36,
            Placeholder = Loc.T("Tool.FileVault.PasswordPlaceholder"),
            ShowPasswordTip = Loc.T("Sec.ShowPassword"),
            HidePasswordTip = Loc.T("Sec.HidePassword")
        };
        var ok = new Button
        {
            Content = Loc.T("Tool.FileVault.Ok"),
            Appearance = ControlAppearance.Primary,
            IsDefault = true
        };
        var cancel = new Button
        {
            Content = Loc.T("Tool.FileVault.Cancel"),
            Appearance = ControlAppearance.Secondary,
            IsCancel = true
        };
        string? result = null;
        ok.Click += (_, _) =>
        {
            result = pwd.Password;
            win.DialogResult = true;
        };
        cancel.Click += (_, _) => win.DialogResult = false;

        ok.Margin = new Thickness(0, 0, 8, 0);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 8, 16, 16),
            Children = { ok, cancel }
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        win.Content = new DockPanel
        {
            LastChildFill = true,
            Children = { buttons, pwd }
        };

        return win.ShowDialog() == true ? result : null;
    }

    public static string? PromptText(Window? owner, string title, string? initial = null)
    {
        var win = FileVaultWinDialogTheme.Create(owner, title, 360, 140);
        var box = new FlyScreen.Ui.Controls.TextBox
        {
            Margin = new Thickness(16),
            Text = initial ?? ""
        };
        var ok = new Button
        {
            Content = Loc.T("Tool.FileVault.Ok"),
            Appearance = ControlAppearance.Primary,
            IsDefault = true
        };
        var cancel = new Button
        {
            Content = Loc.T("Tool.FileVault.Cancel"),
            Appearance = ControlAppearance.Secondary,
            IsCancel = true
        };
        string? result = null;
        ok.Margin = new Thickness(0, 0, 8, 0);
        ok.Click += (_, _) => { result = box.Text; win.DialogResult = true; };
        cancel.Click += (_, _) => win.DialogResult = false;
        win.Content = new StackPanel
        {
            Children =
            {
                box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(16),
                    Children = { ok, cancel }
                }
            }
        };
        box.SelectAll();
        box.Focus();
        return win.ShowDialog() == true ? result : null;
    }
}
