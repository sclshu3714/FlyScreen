using System.Windows;
using System.Windows.Controls;
using FlyScreen.Helpers.Localization;
using FlyScreen.ToolSdk;
using FlyScreen.Ui.Themes;
using TextBlock = System.Windows.Controls.TextBlock;
using MessageBoxButton = System.Windows.MessageBoxButton;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;
using VerticalAlignment = System.Windows.VerticalAlignment;

using SecurePasswordBox = FlyScreen.Ui.Controls.PasswordBox;
using ButtonEdit = FlyScreen.Ui.Controls.ButtonEdit;
using ButtonEditItem = FlyScreen.Ui.Controls.ButtonEditItem;
using ButtonEditMode = FlyScreen.Ui.Controls.ButtonEditMode;

namespace FlyScreen.Tools.Ui;

/// <summary>按 <see cref="ToolUninstallUiSchema"/> 动态生成的通用卸载决策框。</summary>
internal static class GenericToolUninstallDialog
{
    public static ToolUninstallAnswers Show(Window? owner, string toolId, ToolUninstallUiSchema schema)
    {
        var values = new Dictionary<string, string>(schema.Defaults, StringComparer.OrdinalIgnoreCase);

        var win = new Window
        {
            Title = string.IsNullOrWhiteSpace(schema.Title) ? "卸载决策" : schema.Title,
            Width = 520,
            MinHeight = 220,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 640,
            WindowStartupLocation = owner == null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Owner = owner,
            ShowInTaskbar = false
        };

        var root = new StackPanel { Margin = new Thickness(16) };
        if (!string.IsNullOrWhiteSpace(schema.Description))
        {
            root.Children.Add(new TextBlock
            {
                Text = schema.Description,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
                Opacity = 0.85
            });
        }

        var fieldHost = new StackPanel();
        root.Children.Add(fieldHost);

        var controls = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);
        var rebuilding = false;
        void Rebuild()
        {
            if (rebuilding) return;
            rebuilding = true;
            try
            {
                // 重建前同步已有密码/目录，避免切选项后丢失
                SyncControlValues();

                fieldHost.Children.Clear();
                controls.Clear();
                foreach (var field in schema.Fields)
                {
                    if (!ToolUninstallUiEvaluator.IsVisible(field, values))
                        continue;

                    fieldHost.Children.Add(new TextBlock
                    {
                        Text = field.Label,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 8, 0, 4),
                        FontWeight = FontWeights.SemiBold
                    });

                    switch (field.Type.ToLowerInvariant())
                    {
                        case "choice":
                        {
                            var panel = new StackPanel();
                            foreach (var opt in field.Options ?? [])
                            {
                                var rb = new RadioButton
                                {
                                    Content = opt.Label,
                                    Tag = opt.Value,
                                    GroupName = "f_" + field.Id + "_" + toolId,
                                    Margin = new Thickness(0, 2, 0, 2)
                                };
                                rb.Checked += (_, _) =>
                                {
                                    if (rebuilding) return;
                                    if (rb.Tag is string v)
                                    {
                                        values[field.Id] = v;
                                        Rebuild();
                                    }
                                };
                                rb.IsChecked = values.TryGetValue(field.Id, out var cur)
                                    && string.Equals(cur, opt.Value, StringComparison.OrdinalIgnoreCase);
                                panel.Children.Add(rb);
                            }
                            if (!values.ContainsKey(field.Id) && field.Options is { Count: > 0 })
                            {
                                values[field.Id] = field.Options[0].Value;
                                if (panel.Children[0] is RadioButton first)
                                    first.IsChecked = true;
                            }
                            controls[field.Id] = panel;
                            fieldHost.Children.Add(panel);
                            break;
                        }
                        case "password":
                        {
                            var box = new SecurePasswordBox
                            {
                                Height = 36,
                                Margin = new Thickness(0, 0, 0, 4),
                                Placeholder = field.Label,
                                ShowPasswordTip = Loc.T("Sec.ShowPassword"),
                                HidePasswordTip = Loc.T("Sec.HidePassword")
                            };
                            if (values.TryGetValue(field.Id, out var pv))
                                box.Password = pv;
                            box.PasswordChanged += (_, _) => values[field.Id] = box.Password;
                            controls[field.Id] = box;
                            fieldHost.Children.Add(box);
                            break;
                        }
                        case "folder":
                        {
                            var pathEdit = new ButtonEdit
                            {
                                Text = values.TryGetValue(field.Id, out var fv) ? fv : "",
                                Placeholder = Loc.T("Tool.FileVault.PickDecryptDir"),
                                Height = 36,
                                Margin = new Thickness(0, 0, 0, 4)
                            };
                            pathEdit.Buttons.Add(new ButtonEditItem
                            {
                                Content = "…",
                                Mode = ButtonEditMode.OpenFolder,
                                Tip = Loc.T("Tool.FileVault.PickDecryptDir")
                            });
                            pathEdit.TextChanged += (_, _) => values[field.Id] = pathEdit.Text?.Trim() ?? "";
                            controls[field.Id] = pathEdit;
                            fieldHost.Children.Add(pathEdit);
                            break;
                        }
                        case "confirm":
                        {
                            var box = new TextBox { Margin = new Thickness(0, 0, 0, 4), MinHeight = 28 };
                            if (values.TryGetValue(field.Id, out var cv))
                                box.Text = cv;
                            box.TextChanged += (_, _) => values[field.Id] = box.Text;
                            controls[field.Id] = box;
                            fieldHost.Children.Add(box);
                            break;
                        }
                        default:
                            fieldHost.Children.Add(new TextBlock { Text = $"不支持的字段类型: {field.Type}" });
                            break;
                    }
                }
            }
            finally
            {
                rebuilding = false;
            }
        }

        void SyncControlValues()
        {
            foreach (var field in schema.Fields)
            {
                if (!controls.TryGetValue(field.Id, out var el)) continue;
                switch (el)
                {
                    case SecurePasswordBox spb:
                        values[field.Id] = spb.Password;
                        break;
                    case ButtonEdit be:
                        values[field.Id] = be.Text?.Trim() ?? "";
                        break;
                    case TextBox plain:
                        values[field.Id] = plain.Text ?? "";
                        break;
                }
            }
        }

        Rebuild();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };
        var cancel = new Button { Content = "取消", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 6, 14, 6), IsCancel = true };
        var ok = new Button { Content = "确定", Padding = new Thickness(14, 6, 14, 6), IsDefault = true };
        ToolUninstallAnswers result = ToolUninstallAnswers.Cancel();
        var closing = false;

        cancel.Click += (_, _) =>
        {
            if (closing) return;
            result = ToolUninstallAnswers.Cancel();
            closing = true;
            try { win.DialogResult = false; }
            catch { win.Close(); }
        };
        ok.Click += (_, _) =>
        {
            if (closing) return;
            SyncControlValues();

            var missing = ToolUninstallUiEvaluator.ValidateRequired(schema, values);
            if (missing != null)
            {
                MessageBox.Show(win, $"请填写：{missing}", win.Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 额外兜底：解密保留必须有目录（即使 schema 漏标 Required）
            if (values.TryGetValue("action", out var action)
                && string.Equals(action, "decryptKeep", StringComparison.OrdinalIgnoreCase)
                && schema.Fields.Any(f => string.Equals(f.Id, "decryptDir", StringComparison.OrdinalIgnoreCase)))
            {
                values.TryGetValue("decryptDir", out var dir);
                if (string.IsNullOrWhiteSpace(dir))
                {
                    MessageBox.Show(win,
                        Loc.T("Tool.FileVault.PickDecryptDir"),
                        win.Title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }

            result = ToolUninstallAnswers.From(values);
            closing = true;
            ok.IsEnabled = false;
            try { win.DialogResult = true; }
            catch { win.Close(); }
        };

        win.Closed += (_, _) =>
        {
            if (result.Cancelled && win.DialogResult != true)
                result = ToolUninstallAnswers.Cancel();
        };

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        win.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        WpfDialogTheme.ApplyTo(win);

        win.ShowDialog();
        return result;
    }
}
