#if WINDOWS
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
#endif

namespace FlyScreen.AppMaui.Helpers;

/// <summary>
/// 设备行悬停。WinUI 上不用手势识别器（只触发一次），直接听平台指针。
/// 指针在行内的子控件之间移动时保持悬停，离开整行才恢复。
/// </summary>
public sealed class RowHoverBehavior : Behavior<View>
{
    public static readonly BindableProperty NormalKeyProperty =
        BindableProperty.Create(nameof(NormalKey), typeof(string), typeof(RowHoverBehavior), "CardBg");

    public static readonly BindableProperty HoverKeyProperty =
        BindableProperty.Create(nameof(HoverKey), typeof(string), typeof(RowHoverBehavior), "BlueHover");

    public string NormalKey
    {
        get => (string)GetValue(NormalKeyProperty);
        set => SetValue(NormalKeyProperty, value);
    }

    public string HoverKey
    {
        get => (string)GetValue(HoverKeyProperty);
        set => SetValue(HoverKeyProperty, value);
    }

    private View? _root;
    private bool _hover;
    private int _epoch;
#if WINDOWS
    private readonly HashSet<UIElement> _native = [];
#endif

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);
        _root = bindable;
        bindable.SetDynamicResource(VisualElement.BackgroundColorProperty, NormalKey);
        bindable.Loaded += OnLoaded;
        HookTree(bindable);
    }

    protected override void OnDetachingFrom(View bindable)
    {
        bindable.Loaded -= OnLoaded;
        Unhook();
        _root = null;
        _hover = false;
        base.OnDetachingFrom(bindable);
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (_root != null)
            HookTree(_root);
    }

    private void HookTree(View el)
    {
        Hook(el);
        if (el is not Layout layout)
            return;
        layout.ChildAdded -= OnChildAdded;
        layout.ChildAdded += OnChildAdded;
        foreach (var child in layout.Children)
        {
            if (child is View view)
                HookTree(view);
        }
    }

    private void OnChildAdded(object? sender, ElementEventArgs e)
    {
        if (_root != null && e.Element is View view)
            HookTree(view);
    }

    private void Hook(View el)
    {
#if WINDOWS
        void TryHook()
        {
            if (el.Handler?.PlatformView is UIElement native)
                HookNative(native);
        }

        el.HandlerChanged -= OnHandlerChanged;
        el.HandlerChanged += OnHandlerChanged;
        TryHook();
#else
        if (el.GestureRecognizers.OfType<PointerGestureRecognizer>().Any(p => p.ClassId == "row-hover"))
            return;
        var pointer = new PointerGestureRecognizer { ClassId = "row-hover" };
        pointer.PointerEntered += (_, _) =>
        {
            _epoch++;
            Apply(true);
        };
        pointer.PointerExited += (_, _) => ScheduleClear();
        el.GestureRecognizers.Add(pointer);
#endif
    }

#if WINDOWS
    private void OnHandlerChanged(object? sender, EventArgs e)
    {
        if (sender is View view && view.Handler?.PlatformView is UIElement native)
            HookNative(native);
    }

    private void HookNative(UIElement native)
    {
        if (!_native.Add(native))
            return;
        native.PointerEntered += OnPointerEntered;
        native.PointerExited += OnPointerExited;
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _epoch++;
        Apply(true);
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_root?.Handler?.PlatformView is not FrameworkElement root)
        {
            Apply(false);
            return;
        }

        // 事件里的坐标在离开时仍落在行内。延后看真实光标：已进入本行其他子控件则作废，否则按光标是否还在行内决定。
        var epoch = ++_epoch;
        root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (epoch != _epoch || _root?.Handler?.PlatformView is not FrameworkElement fe)
                return;
            Apply(IsCursorInside(fe));
        });
    }

    private static bool IsCursorInside(FrameworkElement fe)
    {
        try
        {
            if (!GetCursorPos(out var pt))
                return false;
            var window = FindWinuiWindow(fe);
            if (window == null)
                return false;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (hwnd == 0 || !ScreenToClient(hwnd, ref pt))
                return false;
            if (fe.XamlRoot?.Content is not UIElement content)
                return false;
            var scale = fe.XamlRoot.RasterizationScale;
            if (scale <= 0)
                scale = 1;
            var origin = fe.TransformToVisual(content).TransformPoint(new Windows.Foundation.Point(0, 0));
            var x = pt.X / scale - origin.X;
            var y = pt.Y / scale - origin.Y;
            return x >= 0 && y >= 0 && x < fe.ActualWidth && y < fe.ActualHeight;
        }
        catch
        {
            return false;
        }
    }

    private static Microsoft.UI.Xaml.Window? FindWinuiWindow(FrameworkElement fe)
    {
        var app = Microsoft.Maui.Controls.Application.Current;
        if (app == null)
            return null;
        foreach (var window in app.Windows)
        {
            if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window native
                && ReferenceEquals(native.Content?.XamlRoot, fe.XamlRoot))
                return native;
        }

        return null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ScreenToClient(nint hwnd, ref CursorPoint point);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    private void Unhook()
    {
        foreach (var native in _native)
        {
            native.PointerEntered -= OnPointerEntered;
            native.PointerExited -= OnPointerExited;
        }

        _native.Clear();
    }
#else
    private void Unhook()
    {
    }

    private void ScheduleClear()
    {
        var epoch = ++_epoch;
        var root = _root;
        root?.Dispatcher.Dispatch(() =>
        {
            if (epoch != _epoch || _root == null)
                return;
            Apply(false);
        });
    }
#endif

    private void Apply(bool hover)
    {
        if (_root == null || hover == _hover)
            return;
        if (!TryThemeColor(hover ? HoverKey : NormalKey, out var color))
            return;
        _hover = hover;
        _root.RemoveDynamicResource(VisualElement.BackgroundColorProperty);
        _root.BackgroundColor = color;
    }

    private static bool TryThemeColor(string key, out Color color)
    {
        if (Microsoft.Maui.Controls.Application.Current?.Resources.TryGetValue(key, out var value) == true
            && value is Color found)
        {
            color = found;
            return true;
        }

        color = default;
        return false;
    }
}
