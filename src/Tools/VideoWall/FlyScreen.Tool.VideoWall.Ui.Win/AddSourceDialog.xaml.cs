using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlyScreen.Helpers.Localization;
using FlyScreen.Tool.VideoWall.Contracts;
using FlyScreen.Tool.VideoWall.Sources;
using FlyScreen.Tool.VideoWall.Wall;
using FlyScreen.Ui.Themes;
using Microsoft.Win32;

using FlyUi = FlyScreen.Ui.Controls;
using SecurePasswordBox = FlyScreen.Ui.Controls.PasswordBox;

namespace FlyScreen.Tool.VideoWall.Ui.Win;

public partial class AddSourceDialog : Window
{
    private readonly IVideoWallService _service;
    private readonly string? _editingId;
    private VideoSourceKind _kind = VideoSourceKind.Camera;
    private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);

    public AddSourceDialog(IVideoWallService service, Window? owner)
        : this(service, owner, null)
    {
    }

    public AddSourceDialog(IVideoWallService service, Window? owner, VideoSourceDescriptor? edit)
    {
        InitializeComponent();
        _service = service;
        _editingId = edit?.Id;
        if (edit is not null)
        {
            _kind = edit.Kind;
            _values["name"] = edit.Name;
            _values["address"] = edit.Endpoint.Address;
            if (edit.Kind == VideoSourceKind.LocalFile)
                _values["path"] = edit.Endpoint.Address;
            _values["groupId"] = edit.GroupId;
            _values["decode"] = edit.DecodePreference;
            _values["note"] = edit.Note;
            if (edit.Endpoint.BufferMs is int buf)
                _values["bufferMs"] = buf.ToString();
            if (!string.IsNullOrWhiteSpace(edit.Endpoint.Transport))
                _values["transport"] = edit.Endpoint.Transport;
            if (edit.Endpoint.Headers.Count > 0)
                _values["headers"] = SourceHeaderText.Format(edit.Endpoint.Headers);
            LoadCredentialFields(edit);
        }

        if (owner is not null)
            Owner = owner;

        // 弹窗用 ForDialog 实心色板；勿拷主窗半透明壁纸色
        WpfDialogTheme.ApplyTo(this);
        Loaded += (_, _) =>
        {
            WpfDialogTheme.ApplyTo(this);
            BuildTypeRadios();
        };
        ApplyLoc();
    }

    public bool Saved { get; private set; }

    private void ApplyLoc()
    {
        Title = _editingId is null ? Loc.T("Tool.VideoWall.AddSource") : Loc.T("Tool.VideoWall.Editing");
        TypeLabel.Text = Loc.T("Tool.VideoWall.SelectType");
        CancelBtn.Content = Loc.T("Tool.VideoWall.Cancel");
        SaveBtn.Content = Loc.T("Tool.VideoWall.Save");
    }

    private void BuildTypeRadios()
    {
        TypePanel.Children.Clear();
        var kinds = SourceFormSchema.Types
            .Where(t => t.Implemented && t.Kind != VideoSourceKind.NvrChannel)
            .ToList();

        var seg = new FlyUi.SegmentedControl
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = _editingId is null
        };
        foreach (var spec in kinds)
            seg.Items.Add(new FlyUi.SegmentedControlItem { Content = Loc.T(spec.LabelKey), Tag = spec.Kind });

        var index = kinds.FindIndex(t => t.Kind == _kind);
        if (index >= 0)
            seg.SelectedIndex = index;

        seg.SelectionChanged += (_, _) =>
        {
            if (seg.SelectedItem is FlyUi.SegmentedControlItem { Tag: VideoSourceKind kind })
            {
                _kind = kind;
                RebuildFields();
            }
        };
        TypePanel.Children.Add(seg);

        RebuildFields();
    }

    private void LoadCredentialFields(VideoSourceDescriptor edit)
    {
        var credRef = edit.Endpoint.CredentialRef;
        if (string.IsNullOrWhiteSpace(credRef)) return;
        var cred = _service.Credentials.Get(credRef);
        if (cred is null) return;

        _values["credentialRef"] = credRef;
        _values["auth"] = string.IsNullOrWhiteSpace(cred.AuthKind)
            ? SourceFormSchema.AuthBasic
            : cred.AuthKind;
        _values["username"] = cred.Username;
        _values["password"] = cred.Password;
    }

    private void RebuildFields()
    {
        FieldsPanel.Children.Clear();
        var spec = SourceFormSchema.For(_kind);
        if (spec is null) return;

        // 先写入缺省值，再算显隐（否则 auth 未写入时 username/password 会误显示）
        foreach (var field in spec.Fields)
        {
            if (!_values.ContainsKey(field.Key) && field.DefaultValue is not null)
                _values[field.Key] = field.DefaultValue;
        }

        foreach (var field in SourceFieldVisibility.VisibleFields(spec, _values))
        {
            var label = new TextBlock
            {
                Text = Loc.T(field.LabelKey),
                Margin = new Thickness(0, 8, 0, 4),
                FontSize = 12
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            FieldsPanel.Children.Add(label);

            if (!string.IsNullOrEmpty(field.HintKey))
            {
                var hint = new TextBlock
                {
                    Text = Loc.T(field.HintKey),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 4)
                };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                FieldsPanel.Children.Add(hint);
            }

            UIElement editor = field.Kind switch
            {
                SourceFieldKind.Password => CreatePassword(field),
                SourceFieldKind.Number => CreateNumber(field),
                SourceFieldKind.Select or SourceFieldKind.Radio => CreateSelect(field),
                SourceFieldKind.Checkbox => CreateCheck(field),
                SourceFieldKind.File => CreateFile(field),
                SourceFieldKind.KeyValueList => CreateKeyValueList(field),
                _ => CreateText(field)
            };
            FieldsPanel.Children.Add(editor);
        }
    }

    /// <summary>给输入控件套端内主题色（插件 ALC 下库隐式样式偶发失效时的兜底，色值仍走主题键）。</summary>
    private static T Themed<T>(T element) where T : Control
    {
        element.SetResourceReference(Control.BackgroundProperty, "ControlBg");
        element.SetResourceReference(Control.ForegroundProperty, "Text");
        element.SetResourceReference(Control.BorderBrushProperty, "ControlBorder");
        return element;
    }

    private TextBox CreateText(SourceFieldSpec field)
    {
        var tb = Themed(new FlyUi.TextBox { Tag = field.Key });
        if (field.Placeholder is not null)
            tb.PlaceholderText = Loc.T(field.Placeholder);
        if (_values.TryGetValue(field.Key, out var v))
            tb.Text = v ?? "";
        tb.TextChanged += (_, _) => _values[field.Key] = tb.Text;
        return tb;
    }

    private TextBox CreateKeyValueList(SourceFieldSpec field)
    {
        var tb = Themed(new FlyUi.TextBox
        {
            Tag = field.Key,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 72,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        if (field.Placeholder is not null)
            tb.PlaceholderText = Loc.T(field.Placeholder);
        if (_values.TryGetValue(field.Key, out var v))
            tb.Text = v ?? "";
        tb.TextChanged += (_, _) => _values[field.Key] = tb.Text;
        return tb;
    }

    private UIElement CreatePassword(SourceFieldSpec field)
    {
        var initial = _values.TryGetValue(field.Key, out var v) ? v ?? "" : "";
        var box = new SecurePasswordBox
        {
            Tag = field.Key,
            Password = initial,
            Placeholder = field.Placeholder is null ? "" : Loc.T(field.Placeholder),
            ShowPasswordTip = Loc.T("Tool.VideoWall.ShowPassword"),
            HidePasswordTip = Loc.T("Tool.VideoWall.HidePassword")
        };
        box.PasswordChanged += (_, _) => _values[field.Key] = box.Password;
        return box;
    }

    private TextBox CreateNumber(SourceFieldSpec field)
    {
        var tb = CreateText(field);
        return tb;
    }

    private UIElement CreateSelect(SourceFieldSpec field)
    {
        if (field.AllowCustomValue)
            return CreateEditableSelect(field);

        var combo = Themed(new FlyUi.ComboBox { Tag = field.Key });
        foreach (var opt in field.Options)
            combo.Items.Add(new FlyUi.ComboBoxItem { Content = Loc.T(opt.LabelKey), Tag = opt.Value });
        var current = _values.GetValueOrDefault(field.Key) ?? field.DefaultValue;
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is FlyUi.ComboBoxItem item &&
                string.Equals(item.Tag as string, current, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                break;
            }
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is FlyUi.ComboBoxItem item)
            {
                _values[field.Key] = item.Tag as string;
                RebuildFields();
            }
        };
        return combo;
    }

    /// <summary>可输入可下拉：选已有分组，或在下方文本框键入新名称（非空时优先）。</summary>
    private UIElement CreateEditableSelect(SourceFieldSpec field)
    {
        var panel = new StackPanel();
        var combo = Themed(new FlyUi.ComboBox { Tag = field.Key });
        foreach (var g in _service.Catalog.Groups)
            combo.Items.Add(new FlyUi.ComboBoxItem { Content = g.Name, Tag = g.Name });

        var newBox = Themed(new FlyUi.TextBox { Tag = field.Key + ":new", Margin = new Thickness(0, 6, 0, 0) });
        if (field.Placeholder is not null)
            newBox.PlaceholderText = Loc.T(field.Placeholder);

        var current = _values.GetValueOrDefault(field.Key) ?? field.DefaultValue ?? "";
        if (!string.IsNullOrWhiteSpace(current))
        {
            var hit = -1;
            for (var i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is FlyUi.ComboBoxItem item &&
                    string.Equals(item.Tag as string, current, StringComparison.OrdinalIgnoreCase))
                {
                    hit = i;
                    break;
                }
            }
            if (hit >= 0)
                combo.SelectedIndex = hit;
            else
                newBox.Text = current;
        }

        void Sync()
        {
            var typed = (newBox.Text ?? "").Trim();
            if (typed.Length > 0)
            {
                _values[field.Key] = typed;
                return;
            }
            _values[field.Key] = (combo.SelectedItem as FlyUi.ComboBoxItem)?.Tag as string;
        }

        combo.SelectionChanged += (_, _) => Sync();
        newBox.TextChanged += (_, _) => Sync();

        panel.Children.Add(combo);
        panel.Children.Add(newBox);
        return panel;
    }

    private UIElement CreateCheck(SourceFieldSpec field)
    {
        var cb = new FlyUi.CheckBox { Tag = field.Key };
        var on = string.Equals(_values.GetValueOrDefault(field.Key) ?? field.DefaultValue, "true", StringComparison.OrdinalIgnoreCase);
        cb.IsChecked = on;
        _values[field.Key] = on ? "true" : "false";
        cb.Checked += (_, _) => _values[field.Key] = "true";
        cb.Unchecked += (_, _) => _values[field.Key] = "false";
        return cb;
    }

    private Grid CreateFile(SourceFieldSpec field)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tb = Themed(new FlyUi.TextBox
        {
            Tag = field.Key,
            IsReadOnly = true
        });
        if (_values.TryGetValue(field.Key, out var v))
            tb.Text = v ?? "";
        tb.TextChanged += (_, _) => _values[field.Key] = tb.Text;
        Grid.SetColumn(tb, 0);
        grid.Children.Add(tb);

        var btn = new FlyUi.Button
        {
            Appearance = FlyScreen.Ui.Appearance.ControlAppearance.Secondary,
            Margin = new Thickness(6, 0, 0, 0),
            MinWidth = 40,
            Content = "…"
        };
        btn.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = "Video|*.mp4;*.mkv;*.avi;*.mov;*.ts|All|*.*" };
            if (dlg.ShowDialog() != true) return;
            tb.Text = dlg.FileName;
            _values[field.Key] = dlg.FileName;
            SuggestNameFromPath(dlg.FileName);
        };
        Grid.SetColumn(btn, 1);
        grid.Children.Add(btn);
        return grid;
    }

    private void FlushEditableFields()
    {
        // 可编辑下拉已改为 ComboBox + TextBox 组合，输入即时写入 _values，无需回填
    }

    /// <summary>选本地文件后，若名称为空则用文件名（不含扩展名）。</summary>
    private void SuggestNameFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!string.IsNullOrWhiteSpace(_values.GetValueOrDefault("name"))) return;
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(name)) return;
        _values["name"] = name;
        foreach (var child in FieldsPanel.Children)
        {
            if (child is TextBox { Tag: "name" } tb)
            {
                tb.Text = name;
                break;
            }
        }
    }

    private async void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        SaveBtn.IsEnabled = false;
        try
        {
            FlushEditableFields();
            var descriptor = SourceDescriptorBuilder.TryBuild(_kind, _values, _service.Credentials, out var err);
            if (descriptor is null)
            {
                ErrorText.Text = err ?? "无法保存";
                return;
            }

            if (_editingId is not null)
                descriptor = descriptor with { Id = _editingId };

            _service.Credentials.Save();

            var add = _editingId is null
                ? await _service.AddSourceAsync(descriptor)
                : await _service.UpdateSourceAsync(descriptor);
            if (!add.Added)
            {
                ErrorText.Text = add.Reason;
                return;
            }

            SaveBtn.Content = Loc.T("Tool.VideoWall.Capturing");
            var cover = await _service.RefreshCoverAsync(descriptor);
            if (!cover.Ok)
                ErrorText.Text = Loc.T("Tool.VideoWall.CaptureFailed");

            // await 期间用户可能已 Esc/关窗；此时再设 DialogResult 会抛 InvalidOperationException
            Saved = true;
            TrySetDialogResult(true);
        }
        finally
        {
            if (IsLoaded)
                SaveBtn.IsEnabled = true;
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
        => TrySetDialogResult(false);

    /// <summary>
    /// ShowDialog 路径设 DialogResult（自动关窗）；非模态或已关闭时退回 Close。
    /// </summary>
    private void TrySetDialogResult(bool? value)
    {
        try
        {
            DialogResult = value;
        }
        catch (InvalidOperationException)
        {
            if (IsVisible)
                Close();
        }
    }
}