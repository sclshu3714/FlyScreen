using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlyScreen.Helpers.Localization;
using FlyScreen.Tool.FileVault.Store;
using Microsoft.Win32;

namespace FlyScreen.Tool.FileVault.Ui.Win;

internal static class FileVaultRecoveryKeyDialog
{
    /// <summary>展示恢复密钥并强制校验末 5 位。取消返回 false。</summary>
    public static bool ShowAndConfirm(Window? owner, VaultRecoveryMaterial material)
    {
        var win = new Window
        {
            Title = Loc.T("Tool.FileVault.RecoveryTitle"),
            Width = 480,
            Height = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Owner = owner,
            ShowInTaskbar = false
        };

        var keyBox = new TextBox
        {
            Text = material.FormattedKey,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 8, 16, 8),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 14
        };
        var confirm = new TextBox { Margin = new Thickness(16, 8, 16, 8), MaxLength = 8 };
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.IndianRed, Margin = new Thickness(16, 0, 16, 8) };
        var ok = false;

        var save = new Button { Content = Loc.T("Tool.FileVault.RecoverySave"), Width = 110, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Text|*.txt|All|*.*",
                FileName = "flyscreen-vault-recovery.txt"
            };
            if (dlg.ShowDialog(win) == true)
                File.WriteAllText(dlg.FileName, material.FormattedKey + Environment.NewLine);
        };

        var cont = new Button { Content = Loc.T("Tool.FileVault.RecoveryContinue"), IsDefault = true, Width = 140, Margin = new Thickness(0, 0, 8, 0) };
        cont.Click += (_, _) =>
        {
            if (!ConfirmTail(material.FormattedKey, confirm.Text))
            {
                error.Text = Loc.T("Tool.FileVault.RecoveryConfirmMismatch");
                return;
            }
            ok = true;
            win.DialogResult = true;
        };
        var cancel = new Button { Content = Loc.T("Tool.FileVault.Cancel"), IsCancel = true, Width = 80 };
        cancel.Click += (_, _) => win.DialogResult = false;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16),
            Children = { save, cont, cancel }
        };

        win.Content = new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryHint"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16, 16, 16, 8)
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
                buttons
            }
        };

        return win.ShowDialog() == true && ok;
    }

    public static string? PromptRecoveryKey(Window? owner)
    {
        var win = new Window
        {
            Title = Loc.T("Tool.FileVault.RecoveryPrompt"),
            Width = 420,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Owner = owner,
            ShowInTaskbar = false
        };
        var box = new TextBox { Margin = new Thickness(16), FontFamily = new System.Windows.Media.FontFamily("Consolas") };
        string? result = null;
        var ok = new Button { Content = Loc.T("Tool.FileVault.Ok"), IsDefault = true, Width = 80, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => { result = box.Text; win.DialogResult = true; };
        var cancel = new Button { Content = Loc.T("Tool.FileVault.Cancel"), IsCancel = true, Width = 80 };
        cancel.Click += (_, _) => win.DialogResult = false;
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
        return win.ShowDialog() == true ? result : null;
    }

    internal static bool ConfirmTail(string formattedKey, string? input)
    {
        var raw = formattedKey.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (raw.Length < 5) return false;
        var tail = raw[^5..];
        var typed = (input ?? "").Trim().Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        return string.Equals(tail, typed, StringComparison.OrdinalIgnoreCase);
    }
}
