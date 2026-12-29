using System.Runtime.InteropServices;
using FlyScreen.Helpers.Localization;
using FlyScreen.Tool.FileVault.Store;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Maui;
using UiButton = FlyScreen.Ui.Maui.Controls.Button;
using UiPasswordBox = FlyScreen.Ui.Maui.Controls.PasswordBox;
using UiTextBlock = FlyScreen.Ui.Maui.Controls.TextBlock;
using UiTextBox = FlyScreen.Ui.Maui.Controls.TextBox;

namespace FlyScreen.Tool.FileVault.Ui.Maui;

internal static class FileVaultMauiDialogs
{
    /// <summary>
    /// 单页展示恢复密钥并校验末 5 位；不符可重试，仅取消返回 false。
    /// （勿用 DisplayAlert+DisplayPrompt：空点确定会回滚建库，表现为「启用→密钥→确认→又回到启用」死循环。）
    /// </summary>
    public static async Task<bool> ConfirmRecoveryKeyAsync(Page host, VaultRecoveryMaterial material)
    {
        var tcs = new TaskCompletionSource<bool>();
        var closing = false;

        var keyBox = new UiTextBox
        {
            Text = material.FormattedKey,
            IsEnabled = false,
            MinimumHeightRequest = 64
        };
        var confirm = new UiTextBox
        {
            PlaceholderText = Loc.T("Tool.FileVault.RecoveryConfirm"),
            HeightRequest = 40
        };
        var error = new UiTextBlock
        {
            TextColor = Colors.IndianRed,
            FontSize = 12,
            IsVisible = false,
            LineBreakMode = LineBreakMode.WordWrap
        };

        var body = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                new UiTextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryHint"),
                    FontSize = 13,
                    LineBreakMode = LineBreakMode.WordWrap
                },
                keyBox,
                new UiTextBlock
                {
                    Text = Loc.T("Tool.FileVault.RecoveryConfirm"),
                    FontSize = 13,
                    LineBreakMode = LineBreakMode.WordWrap
                },
                confirm,
                error
            }
        };

        var ok = new UiButton { Text = Loc.T("Tool.FileVault.RecoveryContinue"), Appearance = ControlAppearance.Primary };
        var cancel = new UiButton { Text = Loc.T("Tool.FileVault.Cancel"), Appearance = ControlAppearance.Secondary };

        var footer = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.End,
            Children = { cancel, ok }
        };

        var shell = new MauiDialogShell
        {
            Title = Loc.T("Tool.FileVault.RecoveryTitle"),
            ShowClose = true,
            SizeMode = MauiDialogSize.Form,
            Body = body,
            Footer = footer
        };

        var dialogPage = new ContentPage
        {
            Title = shell.Title,
            Content = shell
        };
        MauiDialogShell.PrepareOverlayPage(dialogPage);

        void ApplyShellSize()
        {
            var w = dialogPage.Width > 1 ? dialogPage.Width : 520;
            var h = dialogPage.Height > 1 ? dialogPage.Height : 420;
            shell.ApplyHostSize(w, h);
        }

        dialogPage.SizeChanged += (_, _) => ApplyShellSize();
        dialogPage.Appearing += (_, _) => ApplyShellSize();

        async Task CloseAsync(bool result)
        {
            if (closing) return;
            closing = true;
            try
            {
                if (host.Navigation.ModalStack.Contains(dialogPage))
                    await host.Navigation.PopModalAsync(animated: false).ConfigureAwait(true);
            }
            catch { /* ignore */ }
            tcs.TrySetResult(result);
        }

        shell.CloseRequested += async (_, _) => await CloseAsync(false).ConfigureAwait(true);
        cancel.Clicked += async (_, _) => await CloseAsync(false).ConfigureAwait(true);
        ok.Clicked += async (_, _) =>
        {
            if (!ConfirmTail(material.FormattedKey, confirm.Text))
            {
                error.Text = Loc.T("Tool.FileVault.RecoveryConfirmMismatch");
                error.IsVisible = true;
                return;
            }
            await CloseAsync(true).ConfigureAwait(true);
        };

        dialogPage.Disappearing += (_, _) =>
        {
            if (!closing)
                tcs.TrySetResult(false);
        };

        try
        {
            await host.Navigation.PushModalAsync(dialogPage, animated: false).ConfigureAwait(true);
            ApplyShellSize();
            return await tcs.Task.ConfigureAwait(true);
        }
        catch
        {
            return false;
        }
    }

    public static Task AlertAsync(Page host, string message)
        => ShowFormAsync(host, Loc.T("Tool.FileVault.Name"), message, initial: null, password: false, acceptOnly: true);

    public static Task<string?> PromptTextAsync(Page host, string title, string? message = null, string? initial = null)
        => ShowFormAsync(host, title, message, initial, password: false, acceptOnly: false);

    public static Task<string?> PromptPasswordAsync(Page host, string title, string? message = null)
        => ShowFormAsync(host, title, message, initial: null, password: true, acceptOnly: false);

    private static async Task<string?> ShowFormAsync(
        Page host, string title, string? message, string? initial, bool password, bool acceptOnly)
    {
        var tcs = new TaskCompletionSource<string?>();
        var closing = false;
        UiTextBox? text = null;
        UiPasswordBox? secret = null;
        var body = new VerticalStackLayout { Spacing = 10 };
        if (!string.IsNullOrWhiteSpace(message) && !string.Equals(message, title, StringComparison.Ordinal))
        {
            body.Children.Add(new UiTextBlock
            {
                Text = message,
                FontSize = 13,
                LineBreakMode = LineBreakMode.WordWrap
            });
        }
        if (!acceptOnly)
        {
            if (password)
            {
                secret = new UiPasswordBox
                {
                    PlaceholderText = Loc.T("Tool.FileVault.PasswordPlaceholder"),
                    HeightRequest = 40
                };
                body.Children.Add(secret);
            }
            else
            {
                text = new UiTextBox
                {
                    Text = initial ?? "",
                    HeightRequest = 40
                };
                body.Children.Add(text);
            }
        }

        var ok = new UiButton { Text = Loc.T("Tool.FileVault.Ok"), Appearance = ControlAppearance.Primary };
        var cancel = new UiButton { Text = Loc.T("Tool.FileVault.Cancel"), Appearance = ControlAppearance.Secondary };
        var footer = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End
        };
        if (!acceptOnly)
            footer.Children.Add(cancel);
        footer.Children.Add(ok);

        var shell = new MauiDialogShell
        {
            Title = title,
            ShowClose = true,
            SizeMode = MauiDialogSize.Form,
            Body = body,
            Footer = footer
        };
        var dialogPage = new ContentPage { Title = title, Content = shell };
        MauiDialogShell.PrepareOverlayPage(dialogPage);

        void ApplyShellSize()
        {
            var w = dialogPage.Width > 1 ? dialogPage.Width : 420;
            var h = dialogPage.Height > 1 ? dialogPage.Height : 240;
            shell.ApplyHostSize(w, h);
        }

        dialogPage.SizeChanged += (_, _) => ApplyShellSize();
        dialogPage.Appearing += (_, _) => ApplyShellSize();

        async Task CloseAsync(string? result)
        {
            if (closing) return;
            closing = true;
            try
            {
                if (host.Navigation.ModalStack.Contains(dialogPage))
                    await host.Navigation.PopModalAsync(animated: false).ConfigureAwait(true);
            }
            catch { /* ignore */ }
            tcs.TrySetResult(result);
        }

        shell.CloseRequested += async (_, _) => await CloseAsync(acceptOnly ? "" : null).ConfigureAwait(true);
        cancel.Clicked += async (_, _) => await CloseAsync(null).ConfigureAwait(true);
        ok.Clicked += async (_, _) =>
        {
            var value = acceptOnly ? "" : password ? secret?.Password : text?.Text;
            await CloseAsync(value).ConfigureAwait(true);
        };
        dialogPage.Disappearing += (_, _) =>
        {
            if (!closing)
                tcs.TrySetResult(acceptOnly ? "" : null);
        };

        try
        {
            await host.Navigation.PushModalAsync(dialogPage, animated: false).ConfigureAwait(true);
            ApplyShellSize();
            return await tcs.Task.ConfigureAwait(true);
        }
        catch
        {
            return acceptOnly ? "" : null;
        }
    }

    internal static bool ConfirmTail(string formattedKey, string? input)
    {
        var raw = formattedKey.Replace("-", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal);
        if (raw.Length < 5) return false;
        var typed = (input ?? "").Trim()
            .Replace("-", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal);
        return string.Equals(raw[^5..], typed, StringComparison.OrdinalIgnoreCase);
    }

    private const uint FosPickFolders = 0x20;
    private const uint FosForceFileSystem = 0x40;
    private const uint FosAllowMultiSelect = 0x200;
    private const uint FosPathMustExist = 0x800;
    private const uint FosFileMustExist = 0x1000;
    private const uint SigdnFileSysPath = 0x80058000;
    private const int HrCancelled = unchecked((int)0x800704C7);

    public static Task<string?> PickFolderAsync(string title, Window? owner)
    {
        if (!OperatingSystem.IsWindows())
            return Task.FromResult<string?>(null);
        var path = Pick(OwnerHwnd(owner), title, folders: true, filter: null).FirstOrDefault();
        return Task.FromResult(path);
    }

    public static Task<IReadOnlyList<string>> PickFilesAsync(Window? owner, string title, string? filterName = null, string? filterSpec = null)
    {
        if (!OperatingSystem.IsWindows())
            return Task.FromResult<IReadOnlyList<string>>([]);
        (string Name, string Spec)? filter = string.IsNullOrWhiteSpace(filterSpec)
            ? null
            : (filterName ?? filterSpec, filterSpec);
        return Task.FromResult(Pick(OwnerHwnd(owner), title, folders: false, filter));
    }

    private static IntPtr OwnerHwnd(Window? owner)
    {
        var native = owner?.Handler?.PlatformView;
        var prop = native?.GetType().GetProperty("WindowHandle");
        return prop?.GetValue(native) switch
        {
            IntPtr p => p,
            long l => new IntPtr(l),
            _ => IntPtr.Zero
        };
    }

    private static IReadOnlyList<string> Pick(IntPtr owner, string title, bool folders, (string Name, string Spec)? filter)
    {
        var dlg = (IFileOpenDialog)new FileOpenDialogRcw();
        dlg.GetOptions(out var options);
        options |= FosForceFileSystem | FosPathMustExist;
        options |= folders ? FosPickFolders : FosAllowMultiSelect | FosFileMustExist;
        dlg.SetOptions(options);
        if (!string.IsNullOrWhiteSpace(title))
            dlg.SetTitle(title);
        if (filter is { } spec)
        {
            var specs = new[]
            {
                new FilterSpec { Name = spec.Name, Spec = spec.Spec },
                new FilterSpec { Name = "所有文件", Spec = "*.*" }
            };
            dlg.SetFileTypes((uint)specs.Length, specs);
        }

        var hr = dlg.Show(owner);
        if (hr == HrCancelled)
            return [];
        Marshal.ThrowExceptionForHR(hr);

        if (folders)
        {
            dlg.GetResult(out var item);
            item.GetDisplayName(SigdnFileSysPath, out var path);
            return string.IsNullOrEmpty(path) ? [] : [path];
        }

        dlg.GetResults(out var items);
        items.GetCount(out var count);
        var paths = new List<string>();
        for (uint i = 0; i < count; i++)
        {
            items.GetItemAt(i, out var item);
            item.GetDisplayName(SigdnFileSysPath, out var path);
            if (!string.IsNullOrEmpty(path))
                paths.Add(path);
        }
        return paths;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FilterSpec
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Spec;
    }

    [ComImport]
    [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogRcw
    {
    }

    [ComImport]
    [Guid("d57c7288-d4ad-4768-be02-9d969532d960")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, [MarshalAs(UnmanagedType.LPArray)] FilterSpec[] specs);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint fos);
        void GetOptions(out uint fos);
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        void GetFolder(out IShellItem item);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
        void AddPlace(IShellItem item, uint fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
        void GetResults(out IShellItemArray items);
        void GetSelectedItems(out IShellItemArray items);
    }

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bindCtx, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attrs);
        void Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport]
    [Guid("b63ea76d-1f85-456f-a19c-48159efa858b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(IntPtr bindCtx, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(ref PropertyKey key, ref Guid riid, out IntPtr ppv);
        void GetAttributes(int flags, uint mask, out uint attrs);
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
        void EnumItems(out IntPtr enumerator);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }
}
