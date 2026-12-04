using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FlyScreen.Ui.Controls;

/// <summary>
/// 浮层统一收回：窗口失活（切应用）必关；StaysOpen 浮层点击外部也关。
/// 挂到 <see cref="Popup"/> / <see cref="ContextMenu"/>。
/// </summary>
public static class PopupAssist
{
    private static readonly List<WeakReference<Popup>> OpenPopups = new();
    private static readonly List<WeakReference<ContextMenu>> OpenMenus = new();

    private static readonly DependencyProperty HostWindowProperty =
        DependencyProperty.RegisterAttached(
            "HostWindow",
            typeof(Window),
            typeof(PopupAssist));

    public static readonly DependencyProperty AutoDismissProperty =
        DependencyProperty.RegisterAttached(
            "AutoDismiss",
            typeof(bool),
            typeof(PopupAssist),
            new PropertyMetadata(false, OnAutoDismissChanged));

    public static bool GetAutoDismiss(DependencyObject obj) =>
        (bool)obj.GetValue(AutoDismissProperty);

    public static void SetAutoDismiss(DependencyObject obj, bool value) =>
        obj.SetValue(AutoDismissProperty, value);

    private static void OnAutoDismissChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var enable = (bool)e.NewValue;
        switch (d)
        {
            case Popup popup:
                popup.Opened -= OnPopupOpened;
                popup.Closed -= OnPopupClosed;
                if (enable)
                {
                    popup.Opened += OnPopupOpened;
                    popup.Closed += OnPopupClosed;
                    if (popup.IsOpen)
                        AttachWindow(popup);
                }
                else
                {
                    DetachWindow(popup);
                    Untrack(popup);
                }

                break;

            case ContextMenu menu:
                menu.Opened -= OnContextMenuOpened;
                menu.Closed -= OnContextMenuClosed;
                if (enable)
                {
                    menu.Opened += OnContextMenuOpened;
                    menu.Closed += OnContextMenuClosed;
                    if (menu.IsOpen)
                        AttachWindow(menu);
                }
                else
                {
                    DetachWindow(menu);
                    Untrack(menu);
                }

                break;
        }
    }

    private static void OnPopupOpened(object? sender, EventArgs e)
    {
        if (sender is not Popup popup)
            return;
        Track(popup);
        AttachWindow(popup);
    }

    private static void OnPopupClosed(object? sender, EventArgs e)
    {
        if (sender is not Popup popup)
            return;
        Untrack(popup);
        DetachWindow(popup);
    }

    private static void OnContextMenuOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu)
            return;
        Track(menu);
        AttachWindow(menu);
    }

    private static void OnContextMenuClosed(object? sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu)
            return;
        Untrack(menu);
        DetachWindow(menu);
    }

    private static void Track(Popup popup)
    {
        Untrack(popup);
        OpenPopups.Add(new WeakReference<Popup>(popup));
    }

    private static void Track(ContextMenu menu)
    {
        Untrack(menu);
        OpenMenus.Add(new WeakReference<ContextMenu>(menu));
    }

    private static void Untrack(Popup popup) =>
        OpenPopups.RemoveAll(w => !w.TryGetTarget(out var p) || ReferenceEquals(p, popup));

    private static void Untrack(ContextMenu menu) =>
        OpenMenus.RemoveAll(w => !w.TryGetTarget(out var m) || ReferenceEquals(m, menu));

    private static void AttachWindow(DependencyObject flyout)
    {
        DetachWindow(flyout);

        var window = ResolveWindow(flyout);
        if (window is null)
            return;

        flyout.SetValue(HostWindowProperty, window);
        window.Deactivated += OnHostDeactivated;

        if (flyout is Popup { StaysOpen: true })
            window.PreviewMouseDown += OnHostPreviewMouseDown;
    }

    private static void DetachWindow(DependencyObject flyout)
    {
        if (flyout.GetValue(HostWindowProperty) is not Window window)
            return;

        window.Deactivated -= OnHostDeactivated;
        window.PreviewMouseDown -= OnHostPreviewMouseDown;
        flyout.ClearValue(HostWindowProperty);
    }

    private static Window? ResolveWindow(DependencyObject flyout) =>
        flyout switch
        {
            Popup popup => Window.GetWindow(popup.PlacementTarget as DependencyObject ?? popup) ??
                           Window.GetWindow(popup),
            ContextMenu menu => Window.GetWindow(menu.PlacementTarget as DependencyObject ?? menu) ??
                                Window.GetWindow(menu),
            _ => Window.GetWindow(flyout)
        };

    private static void OnHostDeactivated(object? sender, EventArgs e)
    {
        if (sender is not Window window)
            return;

        foreach (var popup in SnapshotPopups())
        {
            if (!GetAutoDismiss(popup) || !popup.IsOpen)
                continue;
            if (!ReferenceEquals(popup.GetValue(HostWindowProperty), window))
                continue;
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
        }

        foreach (var menu in SnapshotMenus())
        {
            if (!GetAutoDismiss(menu) || !menu.IsOpen)
                continue;
            if (!ReferenceEquals(menu.GetValue(HostWindowProperty), window))
                continue;
            menu.IsOpen = false;
        }
    }

    private static void OnHostPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Window window)
            return;
        if (e.OriginalSource is not DependencyObject source)
            return;

        foreach (var popup in SnapshotPopups())
        {
            if (!GetAutoDismiss(popup) || !popup.StaysOpen || !popup.IsOpen)
                continue;
            if (!ReferenceEquals(popup.GetValue(HostWindowProperty), window))
                continue;

            if (IsClickInsidePopup(popup, source) ||
                IsClickOnPlacementTarget(popup, source) ||
                IsClickInNestedPopup(popup, source))
                continue;

            popup.SetCurrentValue(Popup.IsOpenProperty, false);
        }
    }

    private static List<Popup> SnapshotPopups()
    {
        var list = new List<Popup>();
        OpenPopups.RemoveAll(w =>
        {
            if (!w.TryGetTarget(out var p))
                return true;
            list.Add(p);
            return false;
        });
        return list;
    }

    private static List<ContextMenu> SnapshotMenus()
    {
        var list = new List<ContextMenu>();
        OpenMenus.RemoveAll(w =>
        {
            if (!w.TryGetTarget(out var m))
                return true;
            list.Add(m);
            return false;
        });
        return list;
    }

    private static bool IsClickOnPlacementTarget(Popup popup, DependencyObject source)
    {
        if (popup.PlacementTarget is not DependencyObject target)
            return false;
        return IsDescendantOf(source, target) || ReferenceEquals(source, target);
    }

    private static bool IsClickInsidePopup(Popup popup, DependencyObject source)
    {
        if (popup.Child is not DependencyObject child)
            return false;
        return IsDescendantOf(source, child) || ReferenceEquals(source, child);
    }

    /// <summary>点在嵌套下拉（如 TimePicker 内 ComboBox 的 Popup）上时勿关外层。</summary>
    private static bool IsClickInNestedPopup(Popup owner, DependencyObject source)
    {
        var parentPopup = FindOwningPopup(source);
        if (parentPopup is not null && !ReferenceEquals(parentPopup, owner))
        {
            if (parentPopup.PlacementTarget is DependencyObject pt &&
                (IsClickInsidePopup(owner, pt) || IsClickOnPlacementTarget(owner, pt)))
                return true;
        }

        if (owner.Child is null)
            return false;

        foreach (var nested in EnumerateVisualTree(owner.Child).OfType<System.Windows.Controls.ComboBox>())
        {
            if (!nested.IsDropDownOpen)
                continue;
            if (IsDescendantOf(source, nested) || ReferenceEquals(source, nested) || nested.IsMouseOver)
                return true;
        }

        return false;
    }

    private static Popup? FindOwningPopup(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Popup popup)
                return popup;

            var parent = VisualTreeHelper.GetParent(source);
            if (parent is null && source is FrameworkElement fe)
                parent = fe.Parent;
            source = parent;
        }

        return null;
    }

    private static IEnumerable<DependencyObject> EnumerateVisualTree(DependencyObject root)
    {
        yield return root;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            foreach (var d in EnumerateVisualTree(child))
                yield return d;
        }
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject root)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, root))
                return true;
            var parent = VisualTreeHelper.GetParent(source);
            if (parent is null && source is FrameworkElement fe)
                parent = fe.Parent;
            source = parent;
        }

        return false;
    }
}
