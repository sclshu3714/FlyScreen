using FlyScreen.Helpers.Localization;
using FlyScreen.ToolSdk;
using FlyScreen.Ui.Maui;
using FlyScreen.Ui.Theme;
#if WINDOWS
using FlyScreen.AppMaui.Platforms.Windows;
#endif

namespace FlyScreen.AppMaui.Tools.Ui;

/// <summary>
/// Maui 卸载决策：先选处置方式，再在同一模态页收集口令/目录/确认字，
/// 避免连续 PushModal 叠层导致 WinUI 卡死。
/// </summary>
internal static class GenericToolUninstallDialog
{
    public static async Task<ToolUninstallAnswers> ShowAsync(string toolId, ToolUninstallUiSchema schema)
    {
        _ = toolId;
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page == null)
            return ToolUninstallAnswers.Cancel();

        var values = new Dictionary<string, string>(schema.Defaults, StringComparer.OrdinalIgnoreCase);

        // 1) 选择处置方式（ActionSheet，非 PushModal）
        var actionField = schema.Fields.FirstOrDefault(f =>
            f.Type.Equals("choice", StringComparison.OrdinalIgnoreCase));
        if (actionField != null)
        {
            var options = (actionField.Options ?? []).Select(o => o.Label).ToArray();
            if (options.Length == 0)
                return ToolUninstallAnswers.Cancel();

            var picked = await page.DisplayActionSheetAsync(
                actionField.Label, "取消", null, options).ConfigureAwait(true);
            if (picked == null || picked == "取消")
                return ToolUninstallAnswers.Cancel();

            var opt = actionField.Options!.FirstOrDefault(o => o.Label == picked);
            if (opt == null)
                return ToolUninstallAnswers.Cancel();
            values[actionField.Id] = opt.Value;
        }

        // 2) 同一模态页收集当前可见的后续字段（口令 / 目录 / 销毁确认）
        var followUps = schema.Fields
            .Where(f => !f.Type.Equals("choice", StringComparison.OrdinalIgnoreCase))
            .Where(f => ToolUninstallUiEvaluator.IsVisible(f, values))
            .ToList();

        if (followUps.Count == 0)
        {
            var missing0 = ToolUninstallUiEvaluator.ValidateRequired(schema, values);
            return missing0 == null
                ? ToolUninstallAnswers.From(values)
                : ToolUninstallAnswers.Cancel();
        }

        var filled = await ShowFollowUpFormAsync(page, schema, followUps, values).ConfigureAwait(true);
        if (filled == null)
            return ToolUninstallAnswers.Cancel();

        foreach (var kv in filled)
            values[kv.Key] = kv.Value;

        var missing = ToolUninstallUiEvaluator.ValidateRequired(schema, values);
        if (missing != null)
            return ToolUninstallAnswers.Cancel();

        return ToolUninstallAnswers.From(values);
    }

    private static async Task<Dictionary<string, string>?> ShowFollowUpFormAsync(
        Page host,
        ToolUninstallUiSchema schema,
        IReadOnlyList<ToolUninstallUiField> fields,
        IReadOnlyDictionary<string, string> seed)
    {
        var tcs = new TaskCompletionSource<Dictionary<string, string>?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = false;

        var values = new Dictionary<string, string>(seed, StringComparer.OrdinalIgnoreCase);
        var editors = new Dictionary<string, View>(StringComparer.OrdinalIgnoreCase);
        var error = new Label
        {
            FontSize = 12,
            TextColor = Color.FromArgb("#EF4444"),
            IsVisible = false,
            LineBreakMode = LineBreakMode.WordWrap
        };

        var body = new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(20, 16, 20, 8)
        };

        foreach (var field in fields)
        {
            body.Children.Add(new Label
            {
                Text = field.Label,
                FontSize = 13,
                LineBreakMode = LineBreakMode.WordWrap
            });

            switch (field.Type.ToLowerInvariant())
            {
                case "password":
                {
                    var pwd = new SecurePasswordBox
                    {
                        HeightRequest = 40,
                        Placeholder = field.Label,
                        ShowPasswordTip = Loc.T("Sec.ShowPassword"),
                        HidePasswordTip = Loc.T("Sec.HidePassword")
                    };
                    if (values.TryGetValue(field.Id, out var pv))
                        pwd.Password = pv;
                    TryThemePassword(pwd);
                    editors[field.Id] = pwd;
                    body.Children.Add(pwd);
                    break;
                }
                case "folder":
                {
                    var pathEdit = new ButtonEdit
                    {
                        Placeholder = Loc.T("Tool.FileVault.PickDecryptDir"),
                        Text = values.TryGetValue(field.Id, out var fv) ? fv : "",
                        HeightRequest = 40,
                        HorizontalOptions = LayoutOptions.Fill
                    };
                    pathEdit.Buttons.Add(new ButtonEditItem
                    {
                        Content = "…",
                        Mode = ButtonEditMode.OpenFolder,
                        Tip = Loc.T("Tool.FileVault.PickDecryptDir")
                    });
                    // WinUI FolderPicker 在部分宿主不可用时，回退 Win32 选夹
                    pathEdit.CustomButtonClick += async (_, _) =>
                    {
                        var picked = await PickFolderPathAsync(field.Label).ConfigureAwait(true);
                        if (!string.IsNullOrWhiteSpace(picked))
                            pathEdit.Text = picked;
                    };
                    editors[field.Id] = pathEdit;
                    body.Children.Add(pathEdit);
                    break;
                }
                case "confirm":
                default:
                {
                    var box = new Entry
                    {
                        FontSize = 14,
                        HeightRequest = 40,
                        Text = values.TryGetValue(field.Id, out var cv) ? cv : ""
                    };
                    editors[field.Id] = box;
                    body.Children.Add(box);
                    break;
                }
            }
        }

        body.Children.Add(error);

        var ok = new Button { Text = "确定" };
        var cancel = new Button { Text = "取消" };
        ApplyDlgButtonStyles(ok, cancel);

        var footer = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.End,
            Children = { cancel, ok }
        };

        var shell = new MauiDialogShell
        {
            Title = string.IsNullOrWhiteSpace(schema.Title) ? "卸载决策" : schema.Title,
            ShowClose = true,
            SizeMode = MauiDialogSize.Form,
            Body = body,
            Footer = footer
        };

        var dialogPage = new ContentPage
        {
            Title = shell.Title,
            BackgroundColor = Colors.Transparent,
            Content = shell
        };
        Helpers.MauiThemeService.PrepareOverlayPage(dialogPage);

        void ApplyShellSize()
        {
            var w = dialogPage.Width > 1 ? dialogPage.Width : 520;
            var h = dialogPage.Height > 1 ? dialogPage.Height : 420;
            shell.ApplyHostSize(w, h);
        }
        dialogPage.SizeChanged += (_, _) => ApplyShellSize();
        dialogPage.Appearing += (_, _) => ApplyShellSize();

        async Task CloseAsync(Dictionary<string, string>? result)
        {
            if (closing) return;
            closing = true;
            try
            {
                // 先弹掉模态，再完成等待者，避免 WinUI 上「未 Pop 完又继续」卡死
                if (host.Navigation.ModalStack.Contains(dialogPage))
                    await host.Navigation.PopModalAsync(animated: false).ConfigureAwait(true);
            }
            catch { /* ignore */ }
            tcs.TrySetResult(result);
        }

        shell.CloseRequested += async (_, _) => await CloseAsync(null).ConfigureAwait(true);
        cancel.Clicked += async (_, _) => await CloseAsync(null).ConfigureAwait(true);
        ok.Clicked += async (_, _) =>
        {
            error.IsVisible = false;
            var next = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields)
            {
                if (!editors.TryGetValue(field.Id, out var view))
                    continue;
                var text = view switch
                {
                    SecurePasswordBox spb => spb.Password ?? "",
                    ButtonEdit be => be.Text?.Trim() ?? "",
                    Entry en => en.Text?.Trim() ?? "",
                    _ => ""
                };
                if (field.Required && string.IsNullOrWhiteSpace(text))
                {
                    error.Text = "请填写：" + field.Label;
                    error.IsVisible = true;
                    return;
                }
                next[field.Id] = text;
            }

            // decryptKeep 目录兜底
            if (next.TryGetValue("action", out var action)
                && string.Equals(action, "decryptKeep", StringComparison.OrdinalIgnoreCase)
                && fields.Any(f => string.Equals(f.Id, "decryptDir", StringComparison.OrdinalIgnoreCase)))
            {
                next.TryGetValue("decryptDir", out var dir);
                if (string.IsNullOrWhiteSpace(dir))
                {
                    error.Text = Loc.T("Tool.FileVault.PickDecryptDir");
                    error.IsVisible = true;
                    return;
                }
            }

            ok.IsEnabled = false;
            cancel.IsEnabled = false;
            await CloseAsync(next).ConfigureAwait(true);
        };

        dialogPage.Disappearing += (_, _) =>
        {
            if (!closing)
                tcs.TrySetResult(null);
        };

        try
        {
            await host.Navigation.PushModalAsync(dialogPage, animated: false).ConfigureAwait(true);
            ApplyShellSize();
            return await tcs.Task.ConfigureAwait(true);
        }
        catch
        {
            return null;
        }
    }

    private static void TryThemePassword(SecurePasswordBox pwd)
    {
        try
        {
            var themeId = string.IsNullOrWhiteSpace(MauiDialogShell.ActiveThemeId)
                ? ThemePalette.LightName
                : MauiDialogShell.ActiveThemeId;
            var colors = ThemePalette.ForDialog(themeId, maui: true);
            pwd.ApplyTheme(
                Color.FromArgb(colors.Text),
                Color.FromArgb(colors.Muted),
                Color.FromArgb(colors.Line),
                Color.FromArgb(colors.CardBg));
        }
        catch { /* ignore */ }
    }

    private static void ApplyDlgButtonStyles(Button ok, Button cancel)
    {
        if (Application.Current?.Resources.TryGetValue("DlgPrimaryBtn", out var primaryStyle) == true
            && primaryStyle is Style ps)
            ok.Style = ps;
        if (Application.Current?.Resources.TryGetValue("DlgNormalBtn", out var normalStyle) == true
            && normalStyle is Style ns)
            cancel.Style = ns;
    }

    private static async Task<string?> PickFolderPathAsync(string title)
    {
#if WINDOWS
        try
        {
            return await MainThread.InvokeOnMainThreadAsync(() =>
                Win32PathPicker.PickFolder(title));
        }
        catch
        {
            return null;
        }
#else
        await Task.CompletedTask;
        _ = title;
        return null;
#endif
    }
}
