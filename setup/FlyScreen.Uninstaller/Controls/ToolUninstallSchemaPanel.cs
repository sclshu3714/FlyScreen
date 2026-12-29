using System.Windows;
using System.Windows.Controls;
using FlyScreen.Helpers.Localization;
using FlyScreen.ToolSdk;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Typography;
using Microsoft.Win32;

using TextBlock = FlyScreen.Ui.Controls.TextBlock;
using TextBox = FlyScreen.Ui.Controls.TextBox;
using RadioButton = FlyScreen.Ui.Controls.RadioButton;
using SecurePasswordBox = FlyScreen.Ui.Controls.SecurePasswordBox;

namespace FlyScreen.Uninstaller.Controls;

/// <summary>按 schema 嵌入卸载器窗口的通用决策表单。</summary>
public sealed class ToolUninstallSchemaPanel : StackPanel
{
    private readonly ToolUninstallUiSchema _schema;
    private readonly Dictionary<string, string> _values;
    private readonly StackPanel _fields = new();
    private bool _rebuilding;

    public ToolUninstallSchemaPanel(ToolUninstallUiSchema schema)
    {
        _schema = schema;
        _values = new Dictionary<string, string>(schema.Defaults, StringComparer.OrdinalIgnoreCase);
        Margin = new Thickness(0, 8, 0, 0);
        if (!string.IsNullOrWhiteSpace(schema.Description))
        {
            var desc = new TextBlock
            {
                Text = schema.Description,
                TextWrapping = TextWrapping.Wrap,
                FontTypography = FontTypography.Caption,
                Margin = new Thickness(0, 0, 0, 6)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Children.Add(desc);
        }
        Children.Add(_fields);
        Rebuild();
    }

    public IReadOnlyDictionary<string, string> Values => _values;

    public string? Validate() => ToolUninstallUiEvaluator.ValidateRequired(_schema, _values);

    private void Rebuild()
    {
        if (_rebuilding) return;
        _rebuilding = true;
        try
        {
            _fields.Children.Clear();
            foreach (var field in _schema.Fields)
            {
                if (!ToolUninstallUiEvaluator.IsVisible(field, _values))
                    continue;

                _fields.Children.Add(new TextBlock
                {
                    Text = field.Label,
                    TextWrapping = TextWrapping.Wrap,
                    FontTypography = FontTypography.BodyStrong,
                    Margin = new Thickness(0, 6, 0, 2)
                });

                switch (field.Type.ToLowerInvariant())
                {
                    case "choice":
                        var panel = new StackPanel();
                        var radios = new List<RadioButton>();
                        foreach (var opt in field.Options ?? [])
                        {
                            var rb = new RadioButton
                            {
                                Content = opt.Label,
                                Tag = opt.Value,
                                GroupName = "schema_" + _schema.Title + "_" + field.Id,
                                Margin = new Thickness(0, 2, 0, 2)
                            };
                            radios.Add(rb);
                            panel.Children.Add(rb);
                        }
                        if (!_values.ContainsKey(field.Id) && field.Options is { Count: > 0 })
                            _values[field.Id] = field.Options[0].Value;
                        _values.TryGetValue(field.Id, out var selected);
                        foreach (var rb in radios)
                        {
                            rb.IsChecked = rb.Tag is string v
                                && string.Equals(selected, v, StringComparison.OrdinalIgnoreCase);
                            rb.Checked += (_, _) =>
                            {
                                if (_rebuilding) return;
                                if (rb.Tag is string chosen)
                                {
                                    _values[field.Id] = chosen;
                                    Rebuild();
                                }
                            };
                        }
                        _fields.Children.Add(panel);
                        break;

                    case "password":
                        var pwd = new SecurePasswordBox
                        {
                            Height = 36,
                            Placeholder = field.Label,
                            ShowPasswordTip = Loc.T("Sec.ShowPassword"),
                            HidePasswordTip = Loc.T("Sec.HidePassword")
                        };
                        if (_values.TryGetValue(field.Id, out var pv))
                            pwd.Password = pv;
                        pwd.PasswordChanged += (_, _) => _values[field.Id] = pwd.Password;
                        _fields.Children.Add(pwd);
                        break;

                    case "folder":
                        var pathEdit = new ButtonEdit
                        {
                            Text = _values.TryGetValue(field.Id, out var fv) ? fv : "",
                            Placeholder = field.Label,
                            Height = 36
                        };
                        pathEdit.Buttons.Add(new ButtonEditItem
                        {
                            Content = "…",
                            Mode = ButtonEditMode.OpenFolder,
                            Tip = field.Label
                        });
                        pathEdit.TextChanged += (_, _) => _values[field.Id] = pathEdit.Text?.Trim() ?? "";
                        _fields.Children.Add(pathEdit);
                        break;

                    case "confirm":
                        var box = new TextBox
                        {
                            MinHeight = 32,
                            PlaceholderText = field.Label
                        };
                        if (_values.TryGetValue(field.Id, out var cv))
                            box.Text = cv;
                        box.TextChanged += (_, _) => _values[field.Id] = box.Text;
                        _fields.Children.Add(box);
                        break;
                }
            }
        }
        finally
        {
            _rebuilding = false;
        }
    }
}
