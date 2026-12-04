using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DrawingIcon = System.Drawing.Icon;
using WinForms = System.Windows.Forms;

namespace FlyScreen.Ui.Controls;

/// <summary>系统托盘图标，对标 WPF-UI NotifyIcon / Tray。</summary>
public class NotifyIcon : FrameworkElement, IDisposable
{
    private WinForms.NotifyIcon? _notifyIcon;

    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(ImageSource), typeof(NotifyIcon),
            new PropertyMetadata(null, OnIconSourceChanged));

    public static readonly DependencyProperty IconPathProperty =
        DependencyProperty.Register(nameof(IconPath), typeof(string), typeof(NotifyIcon),
            new PropertyMetadata(null, OnIconSourceChanged));

    public static readonly DependencyProperty TooltipTextProperty =
        DependencyProperty.Register(nameof(TooltipText), typeof(string), typeof(NotifyIcon),
            new PropertyMetadata(string.Empty, OnTooltipChanged));

    public static readonly DependencyProperty MenuProperty =
        DependencyProperty.Register(nameof(Menu), typeof(ContextMenu), typeof(NotifyIcon));

    public static readonly DependencyProperty ShowInTrayProperty =
        DependencyProperty.Register(nameof(ShowInTray), typeof(bool), typeof(NotifyIcon),
            new PropertyMetadata(true, OnShowInTrayChanged));

    public ImageSource? Icon
    {
        get => (ImageSource?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? IconPath
    {
        get => (string?)GetValue(IconPathProperty);
        set => SetValue(IconPathProperty, value);
    }

    public string TooltipText
    {
        get => (string)GetValue(TooltipTextProperty);
        set => SetValue(TooltipTextProperty, value);
    }

    public ContextMenu? Menu
    {
        get => (ContextMenu?)GetValue(MenuProperty);
        set => SetValue(MenuProperty, value);
    }

    public bool ShowInTray
    {
        get => (bool)GetValue(ShowInTrayProperty);
        set => SetValue(ShowInTrayProperty, value);
    }

    public new ContextMenu? ContextMenu
    {
        get => Menu;
        set => Menu = value;
    }

    public new bool IsVisible
    {
        get => ShowInTray;
        set => ShowInTray = value;
    }

    public event EventHandler? Click;
    public event EventHandler? DoubleClick;
    public event EventHandler? RightClick;

    public NotifyIcon()
    {
        Loaded += (_, _) => EnsureIcon();
        Unloaded += (_, _) => Dispose();
    }

    private static void OnTooltipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NotifyIcon { _notifyIcon: { } ni })
            ni.Text = TruncateTip((string?)e.NewValue);
    }

    private static void OnShowInTrayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NotifyIcon icon)
            icon.ApplyVisibility();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == VisibilityProperty)
            ApplyVisibility();
    }

    private static void OnIconSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NotifyIcon { _notifyIcon: not null } icon)
            icon._notifyIcon.Icon = icon.ResolveDrawingIcon();
    }

    private void EnsureIcon()
    {
        if (_notifyIcon is not null) return;

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = ResolveDrawingIcon(),
            Text = TruncateTip(TooltipText),
            Visible = ComputeTrayVisible()
        };
        _notifyIcon.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
                Click?.Invoke(this, EventArgs.Empty);
            else if (args.Button == WinForms.MouseButtons.Right)
            {
                RightClick?.Invoke(this, EventArgs.Empty);
                OpenContextMenu();
            }
        };
        _notifyIcon.DoubleClick += (_, _) => DoubleClick?.Invoke(this, EventArgs.Empty);
    }

    private void OpenContextMenu()
    {
        if (Menu is null) return;
        Menu.Placement = PlacementMode.MousePoint;
        Menu.IsOpen = true;
    }

    private void ApplyVisibility()
    {
        if (_notifyIcon is not null)
            _notifyIcon.Visible = ComputeTrayVisible();
    }

    private bool ComputeTrayVisible() =>
        ShowInTray && Visibility == Visibility.Visible;

    private DrawingIcon ResolveDrawingIcon()
    {
        if (!string.IsNullOrWhiteSpace(IconPath) && File.Exists(IconPath))
        {
            try { return new DrawingIcon(IconPath); }
            catch { }
        }

        var fromSource = ConvertImageSourceToIcon(Icon);
        if (fromSource is not null)
            return fromSource;

        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                return DrawingIcon.ExtractAssociatedIcon(exe) ?? SystemIcons.Application;
        }
        catch { }

        return SystemIcons.Application;
    }

    private static DrawingIcon? ConvertImageSourceToIcon(ImageSource? source)
    {
        if (source is not BitmapSource bitmap)
            return null;
        try
        {
            using var ms = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(ms);
            ms.Position = 0;
            using var bmp = new Bitmap(ms);
            var handle = bmp.GetHicon();
            try { return (DrawingIcon)DrawingIcon.FromHandle(handle).Clone(); }
            finally { DestroyIcon(handle); }
        }
        catch { return null; }
    }

    private static string TruncateTip(string? text)
    {
        text ??= string.Empty;
        return text.Length <= 63 ? text : text[..63];
    }

    public void Dispose()
    {
        if (_notifyIcon is null) return;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _notifyIcon = null;
        GC.SuppressFinalize(this);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);
}
