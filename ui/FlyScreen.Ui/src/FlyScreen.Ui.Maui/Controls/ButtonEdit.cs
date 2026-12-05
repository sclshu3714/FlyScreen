using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FlyScreen.Ui.Controls;
using FlyScreen.Ui.Maui;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Storage;

namespace FlyScreen.Ui.Maui.Controls;

/// <summary>可配置的尾部按钮项（数量可变，模式可切换）。</summary>
public sealed class ButtonEditItem : BindableObject
{
    public static readonly BindableProperty ContentProperty = BindableProperty.Create(
        nameof(Content), typeof(object), typeof(ButtonEditItem), "…");

    public static readonly BindableProperty ModeProperty = BindableProperty.Create(
        nameof(Mode), typeof(ButtonEditMode), typeof(ButtonEditItem), ButtonEditMode.None);

    public static readonly BindableProperty FileFilterProperty = BindableProperty.Create(
        nameof(FileFilter), typeof(string), typeof(ButtonEditItem), "所有文件|*.*");

    public static readonly BindableProperty TipProperty = BindableProperty.Create(
        nameof(Tip), typeof(string), typeof(ButtonEditItem), "");

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public ButtonEditMode Mode
    {
        get => (ButtonEditMode)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public string FileFilter
    {
        get => (string)GetValue(FileFilterProperty);
        set => SetValue(FileFilterProperty, value ?? "所有文件|*.*");
    }

    public string Tip
    {
        get => (string)GetValue(TipProperty);
        set => SetValue(TipProperty, value ?? "");
    }
}

/// <summary>
/// 单边框多按钮编辑框：左侧可编辑（可密码），右侧可配置若干按钮（选文件/选文件夹/自定义）。
/// </summary>
public sealed class ButtonEdit : ContentView
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(
        nameof(Text), typeof(string), typeof(ButtonEdit), string.Empty,
        BindingMode.TwoWay, propertyChanged: OnTextChanged);

    public static readonly BindableProperty PlaceholderProperty = BindableProperty.Create(
        nameof(Placeholder), typeof(string), typeof(ButtonEdit), string.Empty,
        propertyChanged: OnPlaceholderChanged);

    public static readonly BindableProperty IsPasswordProperty = BindableProperty.Create(
        nameof(IsPassword), typeof(bool), typeof(ButtonEdit), false,
        propertyChanged: OnIsPasswordChanged);

    public static readonly BindableProperty ButtonsProperty = BindableProperty.Create(
        nameof(Buttons), typeof(ObservableCollection<ButtonEditItem>), typeof(ButtonEdit),
        defaultValueCreator: _ => new ObservableCollection<ButtonEditItem>(),
        propertyChanged: OnButtonsChanged);

    private readonly Border _chrome;
    private readonly Entry _entry;
    private readonly HorizontalStackLayout _buttonHost;
    private bool _syncing;
    private bool _focused;
    private ObservableCollection<ButtonEditItem>? _hookedButtons;

    public ButtonEdit()
    {
        _entry = new Entry
        {
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Fill,
            Margin = new Thickness(0)
        };
        _entry.TextChanged += (_, e) =>
        {
            if (_syncing) return;
            _syncing = true;
            Text = e.NewTextValue ?? "";
            _syncing = false;
            TextChanged?.Invoke(this, EventArgs.Empty);
        };
        _entry.Focused += (_, _) =>
        {
            _focused = true;
            ApplyFocusChrome(true);
        };
        _entry.Unfocused += (_, _) =>
        {
            _focused = false;
            ApplyFocusChrome(false);
        };

        _buttonHost = new HorizontalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(4, 0, 0, 0)
        };

        var row = new Grid
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            ],
            ColumnSpacing = 0,
            Padding = new Thickness(10, 0, 2, 0)
        };
        row.Children.Add(_entry);
        Grid.SetColumn(_buttonHost, 1);
        row.Children.Add(_buttonHost);

        _chrome = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            MinimumHeightRequest = 36,
            Padding = new Thickness(0),
            VerticalOptions = LayoutOptions.Fill,
            HorizontalOptions = LayoutOptions.Fill,
            Content = row
        };
        Content = _chrome;
        HeightRequest = 36;
        HorizontalOptions = LayoutOptions.Fill;

        HookButtons(Buttons);
        RebuildButtons();
        FlyVisuals.TrackTheme(this, ApplyTheme);
    }

    public event EventHandler? TextChanged;
    public event EventHandler<ButtonEditItem>? CustomButtonClick;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value ?? "");
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value ?? "");
    }

    public bool IsPassword
    {
        get => (bool)GetValue(IsPasswordProperty);
        set => SetValue(IsPasswordProperty, value);
    }

    public ObservableCollection<ButtonEditItem> Buttons
    {
        get => (ObservableCollection<ButtonEditItem>)GetValue(ButtonsProperty);
        set => SetValue(ButtonsProperty, value);
    }

    public Entry InnerEntry => _entry;

    /// <summary>将焦点置于输入框。</summary>
    public void FocusInput() => _entry.Focus();

    private void ApplyTheme()
    {
        _chrome.BackgroundColor = ThemeColors.Get("ControlFill", Colors.White);
        _entry.TextColor = ThemeColors.Get("TextPrimary", Colors.Black);
        _entry.PlaceholderColor = ThemeColors.Get("TextSecondary", Color.FromArgb("#6B7280"));
        ApplyFocusChrome(_focused);
        RebuildButtons();
    }

    private void HookButtons(ObservableCollection<ButtonEditItem>? collection)
    {
        if (_hookedButtons != null)
            _hookedButtons.CollectionChanged -= OnButtonsCollectionChanged;
        _hookedButtons = collection;
        if (_hookedButtons != null)
            _hookedButtons.CollectionChanged += OnButtonsCollectionChanged;
    }

    private void OnButtonsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => RebuildButtons();

    private void RebuildButtons()
    {
        _buttonHost.Children.Clear();
        foreach (var item in Buttons)
            _buttonHost.Children.Add(CreateActionHost(item));
    }

    private View CreateActionHost(ButtonEditItem item)
    {
        var accent = ThemeColors.Get("Accent", Color.FromArgb("#2563EB"));
        var label = new Label
        {
            Text = item.Content?.ToString() ?? "…",
            FontSize = 12,
            TextColor = accent,
            VerticalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(8, 0)
        };
        var host = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Stroke = Colors.Transparent,
            HeightRequest = 28,
            MinimumWidthRequest = 40,
            Padding = new Thickness(2, 0),
            Margin = new Thickness(2, 0, 0, 0),
            Content = label,
            VerticalOptions = LayoutOptions.Center
        };
        if (!string.IsNullOrWhiteSpace(item.Tip))
            ToolTipProperties.SetText(host, item.Tip);

        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await ExecuteItemAsync(item).ConfigureAwait(true);
        host.GestureRecognizers.Add(tap);
        return host;
    }

    private async Task ExecuteItemAsync(ButtonEditItem item)
    {
        switch (item.Mode)
        {
            case ButtonEditMode.OpenFile:
            {
                try
                {
                    var types = ParseFileTypes(item.FileFilter);
                    var result = await FilePicker.Default.PickAsync(new PickOptions
                    {
                        PickerTitle = item.Tip is { Length: > 0 } ? item.Tip : "选择文件",
                        FileTypes = types
                    }).ConfigureAwait(true);
                    if (result != null)
                        Text = result.FullPath;
                }
                catch
                {
                    // 用户取消或平台不支持
                }

                break;
            }
            case ButtonEditMode.OpenFolder:
                CustomButtonClick?.Invoke(this, item);
                break;
            case ButtonEditMode.Custom:
            case ButtonEditMode.None:
            default:
                CustomButtonClick?.Invoke(this, item);
                break;
        }
    }

    private static FilePickerFileType ParseFileTypes(string? filter)
    {
        var exts = new List<string>();
        var parts = (filter ?? "所有文件|*.*").Split('|', StringSplitOptions.TrimEntries);
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            foreach (var p in parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var ext = p.Trim().TrimStart('*');
                if (ext is "." or ".*" or "") continue;
                if (!ext.StartsWith(".", StringComparison.Ordinal))
                    ext = "." + ext.TrimStart('.');
                if (!exts.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    exts.Add(ext);
            }
        }

        if (exts.Count == 0)
            exts.Add(".*");
        return new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            { DevicePlatform.WinUI, exts },
            { DevicePlatform.Android, exts },
            { DevicePlatform.iOS, exts },
            { DevicePlatform.MacCatalyst, exts }
        });
    }

    private void ApplyFocusChrome(bool focused)
    {
        _chrome.Stroke = focused
            ? ThemeColors.Get("Accent", Color.FromArgb("#2563EB"))
            : ThemeColors.Get("ControlStroke", Color.FromArgb("#D1D5DB"));
    }

    private static void OnTextChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (ButtonEdit)bindable;
        if (box._syncing) return;
        var text = newValue as string ?? "";
        if (box._entry.Text == text) return;
        box._syncing = true;
        box._entry.Text = text;
        box._syncing = false;
    }

    private static void OnPlaceholderChanged(BindableObject bindable, object oldValue, object newValue)
        => ((ButtonEdit)bindable)._entry.Placeholder = newValue as string ?? "";

    private static void OnIsPasswordChanged(BindableObject bindable, object oldValue, object newValue)
        => ((ButtonEdit)bindable)._entry.IsPassword = newValue is true;

    private static void OnButtonsChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (ButtonEdit)bindable;
        box.HookButtons(newValue as ObservableCollection<ButtonEditItem>);
        box.RebuildButtons();
    }
}