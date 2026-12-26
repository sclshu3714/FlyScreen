using System.Runtime.InteropServices;

namespace FlyScreen.LockInput;

/// <summary>
/// Win11 登录页是 XAML。锁屏欢迎页的自动化树里也会预装密码框，
/// 不能只看树里有没有 Edit。登录页要看到登录按钮，或密码框已经聚焦。
/// </summary>
internal static class LogonUiAutomation
{
    private const int UiaProcessIdPropertyId = 30002;
    private const int UiaControlTypePropertyId = 30003;
    private const int UiaNamePropertyId = 30005;
    private const int UiaHasKeyboardFocusPropertyId = 30008;
    private const int UiaIsPasswordPropertyId = 30019;
    private const int UiaIsOffscreenPropertyId = 30022;
    private const int UiaBoundingRectanglePropertyId = 30001;
    private const int UiaButtonControlTypeId = 50000;
    private const int UiaEditControlTypeId = 50004;
    private const int TreeScopeDescendants = 4;

    private static readonly Guid ClsidCuiAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
    private static readonly Guid ClsidCuiAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");

    public static bool HasVisibleCredential(HashSet<int> logonPids)
    {
        if (logonPids.Count == 0)
            return false;

        IUIAutomation? uia = null;
        try
        {
            uia = CreateAutomation();
            if (uia == null)
                return false;

            if (uia.GetFocusedElement(out var focused) >= 0 && focused != null
                && IsCredentialElement(focused, logonPids, requireFocus: false))
                return true;

            foreach (var hwnd in CollectLogonWindows(logonPids))
            {
                if (uia.ElementFromHandle(hwnd, out var element) < 0 || element == null)
                    continue;
                try
                {
                    if (WindowShowsLoginView(uia, element, logonPids))
                        return true;
                }
                finally
                {
                    try { Marshal.ReleaseComObject(element); } catch { /* ignore */ }
                }
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            if (uia != null)
            {
                try { Marshal.ReleaseComObject(uia); } catch { /* ignore */ }
            }
        }

        return false;
    }

    /// <summary>登录页才有登录按钮，或密码框已经拿到键盘焦点。欢迎页即使树里有密码框也不算。</summary>
    private static bool WindowShowsLoginView(IUIAutomation uia, IUIAutomationElement root, HashSet<int> logonPids)
    {
        if (FindVisible(uia, root, UiaIsPasswordPropertyId, true, logonPids, requireFocus: true))
            return true;
        if (FindVisible(uia, root, UiaControlTypePropertyId, UiaEditControlTypeId, logonPids, requireFocus: true))
            return true;
        return HasVisibleSignInButton(uia, root, logonPids);
    }

    private static bool HasVisibleSignInButton(IUIAutomation uia, IUIAutomationElement root, HashSet<int> logonPids)
    {
        IUIAutomationCondition? condition = null;
        IUIAutomationElementArray? found = null;
        try
        {
            if (uia.CreatePropertyCondition(UiaControlTypePropertyId, UiaButtonControlTypeId, out condition) < 0
                || condition == null)
                return false;
            if (root.FindAll(TreeScopeDescendants, condition, out found) < 0 || found == null)
                return false;
            if (found.get_Length(out var length) < 0 || length <= 0)
                return false;

            for (var i = 0; i < length; i++)
            {
                if (found.GetElement(i, out var element) < 0 || element == null)
                    continue;
                try
                {
                    if (!BelongsToLogon(element, logonPids) || !IsOnScreen(element))
                        continue;
                    if (LooksLikeSignInName(TryGetString(element, UiaNamePropertyId)))
                        return true;
                }
                finally
                {
                    try { Marshal.ReleaseComObject(element); } catch { /* ignore */ }
                }
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            if (found != null)
            {
                try { Marshal.ReleaseComObject(found); } catch { /* ignore */ }
            }

            if (condition != null)
            {
                try { Marshal.ReleaseComObject(condition); } catch { /* ignore */ }
            }
        }

        return false;
    }

    private static bool LooksLikeSignInName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        return name.Contains("登录", StringComparison.OrdinalIgnoreCase)
               || name.Contains("登陆", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Sign in", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Sign-in", StringComparison.OrdinalIgnoreCase)
               || name.Equals("Submit", StringComparison.OrdinalIgnoreCase);
    }

    private static List<IntPtr> CollectLogonWindows(HashSet<int> logonPids)
    {
        var windows = new List<IntPtr>();
        EnumWindowsProc callback = (hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
                return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (logonPids.Contains(unchecked((int)pid)))
                windows.Add(hwnd);
            return true;
        };
        EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return windows;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private static IUIAutomation? CreateAutomation()
    {
        foreach (var clsid in new[] { ClsidCuiAutomation8, ClsidCuiAutomation })
        {
            try
            {
                var type = Type.GetTypeFromCLSID(clsid, throwOnError: false);
                if (type == null)
                    continue;
                if (Activator.CreateInstance(type) is IUIAutomation uia)
                    return uia;
            }
            catch
            {
                // 本机未注册该版本时试下一个
            }
        }

        return null;
    }

    private static bool FindVisible(
        IUIAutomation uia,
        IUIAutomationElement root,
        int propertyId,
        object value,
        HashSet<int> logonPids,
        bool requireFocus)
    {
        IUIAutomationCondition? condition = null;
        IUIAutomationElementArray? found = null;
        try
        {
            if (uia.CreatePropertyCondition(propertyId, value, out condition) < 0 || condition == null)
                return false;
            if (root.FindAll(TreeScopeDescendants, condition, out found) < 0 || found == null)
                return false;
            if (found.get_Length(out var length) < 0 || length <= 0)
                return false;

            for (var i = 0; i < length; i++)
            {
                if (found.GetElement(i, out var element) < 0 || element == null)
                    continue;
                try
                {
                    if (IsCredentialElement(element, logonPids, requireFocus))
                        return true;
                }
                finally
                {
                    try { Marshal.ReleaseComObject(element); } catch { /* ignore */ }
                }
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            if (found != null)
            {
                try { Marshal.ReleaseComObject(found); } catch { /* ignore */ }
            }

            if (condition != null)
            {
                try { Marshal.ReleaseComObject(condition); } catch { /* ignore */ }
            }
        }

        return false;
    }

    private static bool IsCredentialElement(IUIAutomationElement element, HashSet<int> logonPids, bool requireFocus)
    {
        try
        {
            if (!BelongsToLogon(element, logonPids) || !IsOnScreen(element))
                return false;
            if (requireFocus
                && !(TryGetBool(element, UiaHasKeyboardFocusPropertyId, out var focused) && focused))
                return false;

            if (TryGetBool(element, UiaIsPasswordPropertyId, out var password) && password)
                return true;
            if (TryGetInt(element, UiaControlTypePropertyId, out var controlType)
                && controlType == UiaEditControlTypeId)
                return true;

            var name = TryGetString(element, UiaNamePropertyId);
            return name.Contains("密码", StringComparison.OrdinalIgnoreCase)
                   || name.Contains("Password", StringComparison.OrdinalIgnoreCase)
                   || name.Contains("PIN", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool BelongsToLogon(IUIAutomationElement element, HashSet<int> logonPids)
        => TryGetInt(element, UiaProcessIdPropertyId, out var pid) && logonPids.Contains(pid);

    private static bool IsOnScreen(IUIAutomationElement element)
    {
        if (TryGetBool(element, UiaIsOffscreenPropertyId, out var offscreen) && offscreen)
            return false;
        return HasVisibleBounds(element);
    }

    private static bool HasVisibleBounds(IUIAutomationElement element)
    {
        try
        {
            if (element.GetCurrentPropertyValue(UiaBoundingRectanglePropertyId, out var raw) < 0 || raw == null)
                return true;
            if (raw is double[] rect && rect.Length >= 4)
                return rect[2] >= 8 && rect[3] >= 8;
            if (raw is object[] boxed && boxed.Length >= 4)
            {
                var w = Convert.ToDouble(boxed[2]);
                var h = Convert.ToDouble(boxed[3]);
                return w >= 8 && h >= 8;
            }
        }
        catch
        {
            // 拿不到矩形时，只要控件未离屏就继续看类型
        }

        return true;
    }

    private static bool TryGetInt(IUIAutomationElement element, int propertyId, out int value)
    {
        value = 0;
        if (element.GetCurrentPropertyValue(propertyId, out var raw) < 0 || raw == null)
            return false;
        try
        {
            value = Convert.ToInt32(raw);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetBool(IUIAutomationElement element, int propertyId, out bool value)
    {
        value = false;
        if (element.GetCurrentPropertyValue(propertyId, out var raw) < 0 || raw == null)
            return false;
        try
        {
            value = Convert.ToBoolean(raw);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string TryGetString(IUIAutomationElement element, int propertyId)
    {
        if (element.GetCurrentPropertyValue(propertyId, out var raw) < 0 || raw == null)
            return "";
        return raw.ToString() ?? "";
    }

    [ComImport]
    [Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        [PreserveSig] int CompareElements(IntPtr el1, IntPtr el2, out int areSame);
        [PreserveSig] int CompareRuntimeIds(IntPtr runtimeId1, IntPtr runtimeId2, out int areSame);
        [PreserveSig] int GetRootElement(out IUIAutomationElement root);
        [PreserveSig] int ElementFromHandle(IntPtr hwnd, out IUIAutomationElement element);
        [PreserveSig] int ElementFromPoint(long pt, out IUIAutomationElement element);
        [PreserveSig] int GetFocusedElement(out IUIAutomationElement element);
        [PreserveSig] int GetRootElementBuildCache(IntPtr cacheRequest, out IUIAutomationElement root);
        [PreserveSig] int ElementFromHandleBuildCache(IntPtr hwnd, IntPtr cacheRequest, out IUIAutomationElement element);
        [PreserveSig] int ElementFromPointBuildCache(long pt, IntPtr cacheRequest, out IUIAutomationElement element);
        [PreserveSig] int GetFocusedElementBuildCache(IntPtr cacheRequest, out IUIAutomationElement element);
        [PreserveSig] int CreateTreeWalker(IntPtr condition, out IntPtr walker);
        [PreserveSig] int get_ControlViewWalker(out IntPtr walker);
        [PreserveSig] int get_ContentViewWalker(out IntPtr walker);
        [PreserveSig] int get_RawViewWalker(out IntPtr walker);
        [PreserveSig] int get_RawViewCondition(out IntPtr condition);
        [PreserveSig] int get_ControlViewCondition(out IntPtr condition);
        [PreserveSig] int get_ContentViewCondition(out IntPtr condition);
        [PreserveSig] int CreateCacheRequest(out IntPtr cacheRequest);
        [PreserveSig] int CreateTrueCondition(out IntPtr condition);
        [PreserveSig] int CreateFalseCondition(out IntPtr condition);
        [PreserveSig] int CreatePropertyCondition(
            int propertyId,
            [MarshalAs(UnmanagedType.Struct)] object value,
            out IUIAutomationCondition newCondition);
    }

    [ComImport]
    [Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        [PreserveSig] int SetFocus();
        [PreserveSig] int GetRuntimeId(out IntPtr runtimeId);
        [PreserveSig] int FindFirst(int scope, IUIAutomationCondition condition, out IUIAutomationElement found);
        [PreserveSig] int FindAll(int scope, IUIAutomationCondition condition, out IUIAutomationElementArray found);
        [PreserveSig] int FindFirstBuildCache(int scope, IntPtr condition, IntPtr cacheRequest, out IUIAutomationElement found);
        [PreserveSig] int FindAllBuildCache(int scope, IntPtr condition, IntPtr cacheRequest, out IUIAutomationElementArray found);
        [PreserveSig] int BuildUpdatedCache(IntPtr cacheRequest, out IUIAutomationElement updated);
        [PreserveSig] int GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object retVal);
    }

    [ComImport]
    [Guid("352ffba8-0973-437c-a61f-f64cafd81df9")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationCondition
    {
    }

    [ComImport]
    [Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElementArray
    {
        [PreserveSig] int get_Length(out int length);
        [PreserveSig] int GetElement(int index, out IUIAutomationElement element);
    }
}
