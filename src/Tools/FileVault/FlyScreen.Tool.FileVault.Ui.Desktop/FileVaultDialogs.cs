using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FlyScreen.Helpers.Localization;
using FlyScreen.Tool.FileVault.Store;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Avalonia;
using SecurePasswordBox = FlyScreen.Ui.Avalonia.Controls.SecurePasswordBox;
using UiButton = FlyScreen.Ui.Avalonia.Controls.Button;
using UiTextBlock = FlyScreen.Ui.Avalonia.Controls.TextBlock;
using UiTextBox = FlyScreen.Ui.Avalonia.Controls.TextBox;

namespace FlyScreen.Tool.FileVault.Ui.Desktop;

internal static class FileVaultDialogs
{
    internal static Action<Window>? ApplyTheme { get; set; }

    public static async Task<bool> ConfirmRecoveryKeyAsync(Window owner, VaultRecoveryMaterial material)
    {
        var win = Create(Loc.T("Tool.FileVault.RecoveryTitle"), 560, 320);
        var keyBox = new UiTextBox
        {
            Text = material.FormattedKey,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 8),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 14
        };
        var confirm = new UiTextBox { Margin = new Thickness(16, 8), MaxLength = 8 };
        var error = new UiTextBlock { Margin = new Thickness(16, 0, 16, 8) };
        error.Foreground = Brushes.IndianRed;
        var ok = false;
        var cont = new UiButton
        {
            Content = Loc.T("Tool.FileVault.RecoveryContinue"),
            Appearance = ControlAppearance.Primary,
            MinWidth = 140
        };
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
        var cancel = new UiButton
        {
            Content = Loc.T("Tool.FileVault.Cancel"),
            Appearance = ControlAppearance.Secondary,
            MinWidth = 80,
            Margin = new Thickness(8, 0, 0, 0)
        };
        cancel.Click += (_, _) => win.Close();
        win.Content = new StackPanel
        {
            Children =
            {
                new UiTextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryHint"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16)
                },
                keyBox,
                new UiTextBlock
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
        var win = Create(Loc.T("Tool.FileVault.RecoveryPrompt"), 420, 200);
        var box = new UiTextBox { Margin = new Thickness(16), FontFamily = new FontFamily("Consolas") };
        string? result = null;
        var ok = new UiButton { Content = Loc.T("Tool.FileVault.Ok"), Appearance = ControlAppearance.Primary, MinWidth = 80 };
        ok.Click += (_, _) => { result = box.Text; win.Close(); };
        var cancel = new UiButton
        {
            Content = Loc.T("Tool.FileVault.Cancel"),
            Appearance = ControlAppearance.Secondary,
            MinWidth = 80,
            Margin = new Thickness(8, 0, 0, 0)
        };
        cancel.Click += (_, _) => win.Close();
        win.Content = new StackPanel
        {
            Children =
            {
                new UiTextBlock { Text = Loc.T("Tool.FileVault.RecoveryPrompt"), Margin = new Thickness(16, 16, 16, 0) },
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
        var win = Create(Loc.T("Tool.FileVault.Password"), 360, 170);
        var box = new SecurePasswordBox
        {
            Margin = new Thickness(16),
            Watermark = Loc.T("Tool.FileVault.PasswordPlaceholder")
        };
        string? result = null;
        var ok = new UiButton { Content = Loc.T("Tool.FileVault.Ok"), Appearance = ControlAppearance.Primary, MinWidth = 80 };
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
                    Margin = new Thickness(16),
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
        var win = Create(Loc.T("Tool.FileVault.Name"), 400, 160);
        var box = new UiTextBox { Margin = new Thickness(16, 8, 16, 8), Text = initial ?? "" };
        string? result = null;
        var ok = new UiButton { Content = Loc.T("Tool.FileVault.Ok"), Appearance = ControlAppearance.Primary, MinWidth = 80 };
        ok.Click += (_, _) => { result = box.Text; win.Close(); };
        win.Content = new StackPanel
        {
            Children =
            {
                new UiTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 16, 16, 0) },
                box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(16),
                    Children = { ok }
                }
            }
        };
        await win.ShowDialog(owner);
        return result;
    }

    public static async Task AlertAsync(Window owner, string message)
    {
        var win = Create(Loc.T("Tool.FileVault.Name"), 360, 140);
        var ok = new UiButton
        {
            Content = Loc.T("Tool.FileVault.Ok"),
            Appearance = ControlAppearance.Primary,
            MinWidth = 80,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16)
        };
        ok.Click += (_, _) => win.Close();
        win.Content = new StackPanel
        {
            Children =
            {
                new UiTextBlock { Text = message, Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap },
                ok
            }
        };
        await win.ShowDialog(owner);
    }

    private static FlyScreen.Ui.Avalonia.Controls.FlyWindow Create(string title, double width, double minHeight)
    {
        var win = new FlyScreen.Ui.Avalonia.Controls.FlyWindow
        {
            Title = title,
            Width = width,
            MinHeight = minHeight,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
            ShowMinimize = false,
            ShowMaximize = false,
            SurfaceOpacity = 1
        };
        ApplyTheme?.Invoke(win);
        win.Opened += (_, _) => ApplyTheme?.Invoke(win);
        return win;
    }
}
