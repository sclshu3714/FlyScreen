using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using FlyScreen.Native;
using FlyScreen.Services;

namespace FlyScreen.Input;

/// <summary>
/// 靠近屏幕外缘时放一条接收区，读出正在拖的文件和文件夹。
/// <para>
/// 切勿在「左键按下后的任意移动」就 Arm：顶层接收条一碰到拖放就会 GetData，
/// 与资源管理器拖影抢 IDataObject，偶发只剩空矩形框。
/// DragEnter 只探测格式，真正 GetData 推迟到消息队列，减轻拖影空白。
/// Windows 11 在拖动过程中对 CF_HDROP 做 GetData，会得到拖影 preview-dark-256.png，
/// 而不是用户选中的文件；拖动中优先读 Shell IDList。
/// </para>
/// </summary>
public static class EdgeFileDragCapture
{
    private const int WmArm = 0x8000 + 41;
    private const int WmDisarm = 0x8000 + 42;
    private const int WmDeferredRead = 0x8000 + 43;
    private const int Strip = 12;

    private static readonly object Gate = new();
    private static readonly WndProcDelegate Proc = WndProc;
    private static string[] _paths = [];
    private static Thread? _thread;
    private static IntPtr _signal;
    private static int _wantShown;
    private static int _dropFailed;
    private static DropSink? _sink;
    private static IntPtr _pendingData;

    public static bool HasPaths
    {
        get { lock (Gate) return _paths.Length > 0; }
    }

    /// <summary>只清掉上次记住的拖放路径，不收起接收条；新一次按下时调用，避免沿用旧路径。</summary>
    public static void ClearPaths()
    {
        lock (Gate) _paths = [];
    }

    public static void Arm()
    {
        Interlocked.Exchange(ref _wantShown, 1);
        EnsureThread();
        if (_signal != IntPtr.Zero)
            PostMessage(_signal, WmArm, IntPtr.Zero, IntPtr.Zero);
    }

    public static void Disarm()
    {
        // 只收起接收条。拖向边缘时游标可能短暂离开近边带；若这里清空路径，
        // 管理员下 OLE 刚读到的项会丢，Shell 快照又还没好，WPF 就会按纯鼠标穿边。
        // 路径由 ClearPaths（新一次按下 / 松手）作废。
        if (Interlocked.Exchange(ref _wantShown, 0) == 0)
            return;
        if (_signal != IntPtr.Zero)
            PostMessage(_signal, WmDisarm, IntPtr.Zero, IntPtr.Zero);
    }

    public static bool TryCopyPaths(out string[] paths)
    {
        lock (Gate)
        {
            if (_paths.Length == 0)
            {
                paths = [];
                return false;
            }

            paths = _paths.ToArray();
            return true;
        }
    }

    public static void DismissLocalDrag()
    {
        var down = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT { wVk = 0x1B, dwExtraInfo = new IntPtr(0xF15C) }
            }
        };
        var up = down;
        up.U.ki.dwFlags = NativeMethods.KEYEVENTF_KEYUP;
        NativeMethods.SendInput(1, [down], Marshal.SizeOf<NativeMethods.INPUT>());
        NativeMethods.SendInput(1, [up], Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static void Remember(string[] paths)
    {
        lock (Gate) _paths = paths;
    }

    private static void EnsureThread()
    {
        lock (Gate)
        {
            if (_thread != null) return;
            _thread = new Thread(ThreadMain) { IsBackground = true, Name = "FlyScreen.EdgeDrag" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }
    }

    private static void ThreadMain()
    {
        OleInitialize(IntPtr.Zero);
        _sink = new DropSink();
        var hInstance = NativeMethods.GetModuleHandle(null);
        var cls = new WndClass
        {
            lpfnWndProc = Proc,
            hInstance = hInstance,
            lpszClassName = "FlyScreenEdgeDrag"
        };
        RegisterClass(ref cls);

        var hwnds = new IntPtr[4];
        for (var i = 0; i < hwnds.Length; i++)
        {
            hwnds[i] = CreateWindowEx(
                0x00000008 | 0x00000080 | 0x08000000 | 0x00080000,
                cls.lpszClassName, "",
                unchecked((int)0x80000000),
                0, 0, Strip, Strip,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (hwnds[i] != IntPtr.Zero)
            {
                SetLayeredWindowAttributes(hwnds[i], 0, 1, 2);
                var hr = RegisterDragDrop(hwnds[i], _sink);
                if (hr < 0 && Interlocked.Exchange(ref _dropFailed, 1) == 0)
                    AppLog.Warn($"穿边拖放接收条注册失败 0x{hr:X8}");
            }
        }

        _signal = hwnds.FirstOrDefault(h => h != IntPtr.Zero);
        if (Volatile.Read(ref _wantShown) == 1)
            Place(hwnds, show: true);
        var msg = new Msg();
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WmArm)
                Place(hwnds, show: true);
            else if (msg.message == WmDisarm)
            {
                ClearPendingData();
                Place(hwnds, show: false);
            }
            else if (msg.message == WmDeferredRead)
                ConsumePendingData();

            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
    }

    private static void ClearPendingData()
    {
        var p = Interlocked.Exchange(ref _pendingData, IntPtr.Zero);
        if (p != IntPtr.Zero)
        {
            try { Marshal.Release(p); }
            catch { /* ignore */ }
        }
    }

    private static void QueueDeferredRead(IntPtr data)
    {
        if (data == IntPtr.Zero) return;
        Marshal.AddRef(data);
        var prev = Interlocked.Exchange(ref _pendingData, data);
        if (prev != IntPtr.Zero)
        {
            try { Marshal.Release(prev); }
            catch { /* ignore */ }
        }

        if (_signal != IntPtr.Zero)
            PostMessage(_signal, WmDeferredRead, IntPtr.Zero, IntPtr.Zero);
    }

    private static void ConsumePendingData()
    {
        var data = Interlocked.Exchange(ref _pendingData, IntPtr.Zero);
        if (data == IntPtr.Zero) return;
        try
        {
            var paths = DropSink.ReadFiles(data);
            if (paths.Length > 0)
                Remember(paths);
        }
        finally
        {
            try { Marshal.Release(data); }
            catch { /* ignore */ }
        }
    }

    private static void Place(IntPtr[] hwnds, bool show)
    {
        var x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        var y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        var w = Math.Max(Strip, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN));
        var h = Math.Max(Strip, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));
        Move(hwnds, 0, x, y, Strip, h, show);
        Move(hwnds, 1, x + w - Strip, y, Strip, h, show);
        Move(hwnds, 2, x, y, w, Strip, show);
        Move(hwnds, 3, x, y + h - Strip, w, Strip, show);
    }

    private static void Move(IntPtr[] hwnds, int index, int x, int y, int w, int h, bool show)
    {
        if ((uint)index >= (uint)hwnds.Length || hwnds[index] == IntPtr.Zero) return;
        SetWindowPos(hwnds[index], new IntPtr(-1), x, y, w, h, 0x0010);
        ShowWindow(hwnds[index], show ? 8 : 0);
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        => DefWindowProc(hwnd, msg, wParam, lParam);

    private sealed class DropSink : IDropTarget
    {
        public int DragEnter(IntPtr data, uint keyState, long pt, ref uint effect)
        {
            // 勿在 DragEnter 同步 GetData：会与源端拖影抢 IDataObject。
            if (!QueryHasHdrop(data))
            {
                effect = 0;
                return 0;
            }

            QueueDeferredRead(data);
            effect = 1;
            return 0;
        }

        public int DragOver(uint keyState, long pt, ref uint effect)
        {
            // 若推迟读取尚未完成，仍允许继续悬停（路径稍后补齐）
            effect = HasPaths || Volatile.Read(ref _pendingData) != IntPtr.Zero ? 1u : 0u;
            return 0;
        }

        public int DragLeave()
        {
            ClearPendingData();
            return 0;
        }

        public int Drop(IntPtr data, uint keyState, long pt, ref uint effect)
        {
            ClearPendingData();
            var paths = ReadFiles(data);
            if (paths.Length > 0) Remember(paths);
            effect = 0;
            return 0;
        }

        private static bool QueryHasHdrop(IntPtr data)
        {
            if (data == IntPtr.Zero) return false;
            var obj = (IDataObject)Marshal.GetObjectForIUnknown(data);
            try
            {
                var format = HdropFormat();
                return obj.QueryGetData(ref format) == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                Marshal.ReleaseComObject(obj);
            }
        }

        internal static string[] ReadFiles(IntPtr data)
        {
            if (data == IntPtr.Zero) return [];
            // 拖动中先读 Shell 真实项。此时读 CF_HDROP 会拿到资源管理器拖影图。
            var fromShell = ReadShellIdList(data);
            if (fromShell.Length > 0)
            {
                try { AppLog.Info($"穿边拖放：OLE-ShellIDList 原始 [{FormatRaw(fromShell)}]"); } catch { /* ignore */ }
                return FilterBareDrive(fromShell);
            }
            var hdrop = WithoutDragPreview(ReadHdrop(data));
            if (hdrop.Length > 0)
            {
                try { AppLog.Info($"穿边拖放：OLE-HDROP 原始 [{FormatRaw(hdrop)}]"); } catch { /* ignore */ }
            }
            return FilterBareDrive(hdrop);
        }

        private static string FormatRaw(string[] paths)
            => string.Join(", ", paths.Select(p => $"'{p}'(len={p.Length})"));

        /// <summary>丢弃裸盘符 drive-relative 串（如 "D:"），它不是完整可传输路径。</summary>
        private static string[] FilterBareDrive(string[] paths)
        {
            var real = new List<string>(paths.Length);
            foreach (var p in paths)
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                if (IsBareDriveRoot(p)) continue;
                real.Add(p);
            }
            return real.ToArray();
        }

        /// <summary>裸盘符 / 盘根（"D:"、"D:\"、"D:/"）不是完整路径。</summary>
        private static bool IsBareDriveRoot(string path)
        {
            var p = path.Trim();
            if (p.Length < 2 || p[1] != ':' || !char.IsAsciiLetter(p[0])) return false;
            if (p.Length == 2) return true;
            return p.Length == 3 && (p[2] == '\\' || p[2] == '/');
        }

        private static string[] ReadHdrop(IntPtr data)
        {
            var obj = (IDataObject)Marshal.GetObjectForIUnknown(data);
            var format = HdropFormat();
            STGMEDIUM medium = default;
            try
            {
                obj.GetData(ref format, out medium);
            }
            catch
            {
                Marshal.ReleaseComObject(obj);
                return [];
            }

            try
            {
                if (medium.unionmember == IntPtr.Zero) return [];
                var count = DragQueryFile(medium.unionmember, 0xFFFFFFFF, null, 0);
                var list = new List<string>();
                for (uint i = 0; i < count; i++)
                {
                    var need = DragQueryFile(medium.unionmember, i, null, 0);
                    if (need == 0) continue;
                    var buf = new StringBuilder((int)need + 1);
                    if (DragQueryFile(medium.unionmember, i, buf, (uint)buf.Capacity) == 0) continue;
                    var path = buf.ToString();
                    if (File.Exists(path) || Directory.Exists(path))
                        list.Add(path);
                }

                return list.ToArray();
            }
            finally
            {
                ReleaseStgMedium(ref medium);
                Marshal.ReleaseComObject(obj);
            }
        }

        /// <summary>Shell IDList Array：父 PIDL + 相对子项，得到用户实际拖动的路径。</summary>
        private static string[] ReadShellIdList(IntPtr data)
        {
            var formatId = ShellIdListFormat();
            if (formatId == 0) return [];
            var obj = (IDataObject)Marshal.GetObjectForIUnknown(data);
            var format = HglobalFormat(formatId);
            try
            {
                if (obj.QueryGetData(ref format) != 0)
                    return [];
            }
            catch
            {
                Marshal.ReleaseComObject(obj);
                return [];
            }

            STGMEDIUM medium = default;
            try
            {
                obj.GetData(ref format, out medium);
            }
            catch
            {
                Marshal.ReleaseComObject(obj);
                return [];
            }

            try
            {
                if (medium.unionmember == IntPtr.Zero) return [];
                var ptr = GlobalLock(medium.unionmember);
                if (ptr == IntPtr.Zero) return [];
                try
                {
                    var bytes = (long)GlobalSize(medium.unionmember);
                    if (bytes < 8) return [];
                    var cidl = Marshal.ReadInt32(ptr);
                    if (cidl <= 0 || cidl > 500) return [];
                    if (bytes < 4L * (cidl + 2)) return [];

                    var parentOffset = Marshal.ReadInt32(ptr, 4);
                    if (parentOffset < 0 || parentOffset >= bytes) return [];
                    var parent = IntPtr.Add(ptr, parentOffset);
                    var list = new List<string>(cidl);
                    for (var i = 1; i <= cidl; i++)
                    {
                        var childOffset = Marshal.ReadInt32(ptr, 4 * (i + 1));
                        if (childOffset < 0 || childOffset >= bytes) continue;
                        var child = IntPtr.Add(ptr, childOffset);
                        var absolute = ILCombine(parent, child);
                        if (absolute == IntPtr.Zero) continue;
                        try
                        {
                            var buf = new StringBuilder(1024);
                            if (!SHGetPathFromIDList(absolute, buf)) continue;
                            var path = buf.ToString();
                            if (File.Exists(path) || Directory.Exists(path))
                                list.Add(path);
                        }
                        finally
                        {
                            ILFree(absolute);
                        }
                    }

                    return list.ToArray();
                }
                finally
                {
                    GlobalUnlock(medium.unionmember);
                }
            }
            finally
            {
                ReleaseStgMedium(ref medium);
                Marshal.ReleaseComObject(obj);
            }
        }

        private static short _shellIdListFormat;

        private static short ShellIdListFormat()
        {
            if (_shellIdListFormat != 0) return _shellIdListFormat;
            var id = RegisterClipboardFormat("Shell IDList Array");
            _shellIdListFormat = (short)id;
            return _shellIdListFormat;
        }

        private static string[] WithoutDragPreview(string[] paths)
        {
            if (paths.Length == 0) return paths;
            var real = new List<string>(paths.Length);
            foreach (var path in paths)
            {
                if (!IsShellDragPreview(path))
                    real.Add(path);
            }

            return real.Count == 0 ? [] : real.ToArray();
        }

        /// <summary>资源管理器拖影：%TEMP% 或 Explorer 缓存里的 preview-dark-256.png。</summary>
        private static bool IsShellDragPreview(string path)
        {
            var name = Path.GetFileName(path);
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return false;
            var prefix = name.StartsWith("preview-dark-", StringComparison.OrdinalIgnoreCase) ? 13
                : name.StartsWith("preview-light-", StringComparison.OrdinalIgnoreCase) ? 14
                : 0;
            if (prefix == 0 || name.Length <= prefix + 4) return false;
            var digits = name.AsSpan(prefix, name.Length - prefix - 4);
            foreach (var c in digits)
            {
                if (c is < '0' or > '9') return false;
            }

            string full;
            try { full = Path.GetFullPath(path); }
            catch { return false; }

            var temp = Path.GetTempPath();
            if (full.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return true;
            var explorer = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "Windows", "Explorer");
            return full.StartsWith(explorer, StringComparison.OrdinalIgnoreCase);
        }

        private static FORMATETC HdropFormat() => HglobalFormat(15);

        private static FORMATETC HglobalFormat(short format) => new()
        {
            cfFormat = format,
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            tymed = TYMED.TYMED_HGLOBAL
        };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x;
        public int y;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [ComImport]
    [Guid("00000122-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig] int DragEnter(IntPtr pDataObj, uint grfKeyState, long pt, ref uint pdwEffect);
        [PreserveSig] int DragOver(uint grfKeyState, long pt, ref uint pdwEffect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(IntPtr pDataObj, uint grfKeyState, long pt, ref uint pdwEffect);
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr hMem);
    [DllImport("shell32.dll")] private static extern IntPtr ILCombine(IntPtr pidl1, IntPtr pidl2);
    [DllImport("shell32.dll")] private static extern void ILFree(IntPtr pidl);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHGetPathFromIDList(IntPtr pidl, StringBuilder pszPath);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);
    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr pvReserved);
    [DllImport("ole32.dll")] private static extern int RegisterDragDrop(IntPtr hwnd, IDropTarget target);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? name, uint cch);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClass(ref WndClass lpWndClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Msg msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref Msg msg);
}
