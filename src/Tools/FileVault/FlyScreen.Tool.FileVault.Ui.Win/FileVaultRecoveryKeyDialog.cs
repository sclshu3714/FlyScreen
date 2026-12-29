using System.IO;
using System.Windows;
using System.Windows.Controls;
using FlyScreen.Helpers.Localization;
using FlyScreen.Tool.FileVault.Store;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Typography;
using Microsoft.Win32;

using TextBlock = FlyScreen.Ui.Controls.TextBlock;
using TextBox = FlyScreen.Ui.Controls.TextBox;
using Button = FlyScreen.Ui.Controls.Button;

namespace FlyScreen.Tool.FileVault.Ui.Win;

internal static class FileVaultRecoveryKeyDialog
{
    /// <summary>展示恢复密钥并强制校验末 5 位。取消返回 false。</summary>
    public static bool ShowAndConfirm(Window? owner, VaultRecoveryMaterial material)
    {
        var win = FileVaultWinDialogTheme.Create(owner, Loc.T("Tool.FileVault.RecoveryTitle"), 560, 320);

        var keyBox = new TextBox
        {
            Text = material.FormattedKey,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 8, 16, 8),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 14,
            AcceptsReturn = true,
            MinHeight = 64
        };
        var confirm = new TextBox { Margin = new Thickness(16, 8, 16, 8), MaxLength = 8 };
        var error = new TextBlock
        {
            Margin = new Thickness(16, 0, 16, 8),
            FontTypography = FontTypography.Caption
        };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        var ok = false;

        var save = new Button
        {
            Content = Loc.T("Tool.FileVault.RecoverySave"),
            Appearance = ControlAppearance.Secondary
        };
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

        var cont = new Button
        {
            Content = Loc.T("Tool.FileVault.RecoveryContinue"),
            Appearance = ControlAppearance.Primary,
            IsDefault = true
        };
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
        var cancel = new Button
        {
            Content = Loc.T("Tool.FileVault.Cancel"),
            Appearance = ControlAppearance.Secondary,
            IsCancel = true
        };
        cancel.Click += (_, _) => win.DialogResult = false;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16)
        };
        save.Margin = new Thickness(0, 0, 8, 0);
        cont.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(save);
        buttons.Children.Add(cont);
        buttons.Children.Add(cancel);

        win.Content = new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryHint"),
                    TextWrapping = TextWrapping.Wrap,
                    FontTypography = FontTypography.Body,
                    Margin = new Thickness(16, 16, 16, 8)
                },
                keyBox,
                new TextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryConfirm"),
                    TextWrapping = TextWrapping.Wrap,
                    FontTypography = FontTypography.Body,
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
        var win = FileVaultWinDialogTheme.Create(owner, Loc.T("Tool.FileVault.RecoveryPrompt"), 420, 180);

        var box = new TextBox
        {
            Margin = new Thickness(16),
            FontFamily = new System.Windows.Media.FontFamily("Consolas")
        };
        string? result = null;
        var ok = new Button
        {
            Content = Loc.T("Tool.FileVault.Ok"),
            Appearance = ControlAppearance.Primary,
            IsDefault = true
        };
        ok.Click += (_, _) => { result = box.Text; win.DialogResult = true; };
        ok.Margin = new Thickness(0, 0, 8, 0);
        var cancel = new Button
        {
            Content = Loc.T("Tool.FileVault.Cancel"),
            Appearance = ControlAppearance.Secondary,
            IsCancel = true
        };
        cancel.Click += (_, _) => win.DialogResult = false;
        win.Content = new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryPrompt"),
                    FontTypography = FontTypography.Body,
                    Margin = new Thickness(16, 16, 16, 0)
                },
                box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(16),
                    Children =
                    {
                        ok,
                        cancel
                    }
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
