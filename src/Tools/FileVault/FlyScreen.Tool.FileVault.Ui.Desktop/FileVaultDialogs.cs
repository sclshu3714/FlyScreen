using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Helpers.Localization;
using FlyScreen.Tool.FileVault.Store;
using FlyScreen.Ui.Avalonia;

namespace FlyScreen.Tool.FileVault.Ui.Desktop;

internal static class FileVaultDialogs
{
    public static async Task<bool> ConfirmRecoveryKeyAsync(Window owner, VaultRecoveryMaterial material)
    {
        var win = new Window
        {
            Title = Loc.T("Tool.FileVault.RecoveryTitle"),
            Width = 480,
            Height = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var keyBox = new TextBox
        {
            Text = material.FormattedKey,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 8),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 14
        };
        var confirm = new TextBox { Margin = new Thickness(16, 8), MaxLength = 8 };
        var error = new TextBlock { Foreground = Brushes.IndianRed, Margin = new Thickness(16, 0, 16, 8) };
        var ok = false;
        var cont = new Button { Content = Loc.T("Tool.FileVault.RecoveryContinue"), Width = 160 };
        cont.Click += (_, _) =>
        {
            var raw = material.FormattedKey.Replace("-", "").Replace(" ", "");
            var typed = (confirm.Text ?? "").Trim().Replace("-", "").Replace(" ", "");
            if (raw.Length < 5 || !string.Equals(raw[^5..], typed, StringComparison.OrdinalIgnoreCase))
            {
                error.Text = Loc.T("Tool.FileVault.RecoveryConfirmMismatch");
                return;
            }
            ok = true;
            win.Close();
        };
        var cancel = new Button { Content = Loc.T("Tool.FileVault.Cancel"), Width = 80, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => win.Close();
        win.Content = new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryHint"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16)
                },
                keyBox,
                new TextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryConfirm"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16, 8, 16, 0)
                },
                confirm,
                error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(16),
                    Children = { cont, cancel }
                }
            }
        };
        await win.ShowDialog(owner);
        return ok;
    }

    public static async Task<string?> PromptRecoveryKeyAsync(Window owner)
    {
        var win = new Window
        {
            Title = Loc.T("Tool.FileVault.RecoveryPrompt"),
            Width = 420,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var box = new TextBox { Margin = new Thickness(16), FontFamily = new FontFamily("Consolas") };
        string? result = null;
        var ok = new Button { Content = Loc.T("Tool.FileVault.Ok"), Width = 80 };
        ok.Click += (_, _) => { result = box.Text; win.Close(); };
        var cancel = new Button { Content = Loc.T("Tool.FileVault.Cancel"), Width = 80, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => win.Close();
        win.Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = Loc.T("Tool.FileVault.RecoveryPrompt"), Margin = new Thickness(16, 16, 16, 0) },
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
        await win.ShowDialog(owner);
        return result;
    }

    public static async Task<string?> PromptPassword(Window owner)
    {
        var win = new Window
        {
            Title = Loc.T("Tool.FileVault.Password"),
            Width = 360,
            Height = 170,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var box = new SecurePasswordBox
        {
            Margin = new Avalonia.Thickness(16),
            Placeholder = Loc.T("Tool.FileVault.PasswordPlaceholder"),
            ShowPasswordTip = Loc.T("Sec.ShowPassword"),
            HidePasswordTip = Loc.T("Sec.HidePassword")
        };
        string? result = null;
        var ok = new Button { Content = Loc.T("Tool.FileVault.Ok"), Width = 80 };
        ok.Click += (_, _) => { result = box.Password; win.Close(); };
        win.Content = new StackPanel
        {
            Children =
            {
                box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Avalonia.Thickness(16),
                    Children = { ok }
                }
            }
        };
        await win.ShowDialog(owner);
        return result;
    }

    public static Task<string?> PromptText(Window owner, string message)
        => PromptText(owner, message, null);

    public static async Task<string?> PromptText(Window owner, string message, string? initial)
    {
        var win = new Window
        {
            Title = Loc.T("Tool.FileVault.Name"),
            Width = 400,
            Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var box = new TextBox { Margin = new Avalonia.Thickness(16, 8, 16, 8), Text = initial ?? "" };
        string? result = null;
        var ok = new Button { Content = Loc.T("Tool.FileVault.Ok"), Width = 80 };
        ok.Click += (_, _) => { result = box.Text; win.Close(); };
        win.Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(16, 16, 16, 0) },
                box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Avalonia.Thickness(16),
                    Children = { ok }
                }
            }
        };
        await win.ShowDialog(owner);
        return result;
    }
}
