using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FlyScreen.Guard;

/// <summary>
/// 服务在 Session 0；键鼠注入须在交互会话的 SYSTEM 进程中打开 Winlogon 桌面。
/// 把锁屏输入宿主拉进活动控制台会话（SYSTEM 令牌 + TokenSessionId）。
/// 优先 FlyScreen.Guard.Agent.exe，旧部署回退同目录 FlyScreen.Guard.exe --session-agent。
/// </summary>
internal static class SessionAgent
{
    private static Process? _agent;
    private static readonly object Gate = new();

    public static void EnsureRunning()
    {
        lock (Gate)
        {
            if (_agent is { HasExited: false })
                return;

            try { _agent?.Dispose(); } catch { /* ignore */ }
            _agent = null;

            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                return;

            // 优先用独立宿主，任务管理器显示「玄鸟·锁屏输入」；旧部署仍回退同 exe。
            var agentExe = FlyScreen.LockInput.GuardPayload.ResolveAgentExe(exe);
            if (string.IsNullOrWhiteSpace(agentExe) || !File.Exists(agentExe))
                agentExe = exe;

            // 本助手要在 winlogon 桌面上做键鼠注入，必须 SYSTEM：不走用户令牌分支。
            var sessionId = WTSGetActiveConsoleSessionId();
            if (sessionId == 0xFFFFFFFF)
                return;
            if (!TryLaunchSystemInSession(agentExe, "--session-agent", sessionId, out var proc) || proc == null)
                return;

            _agent = proc;
        }
    }

    /// <summary>当前活动控制台会话；尚未建立时返回 0xFFFFFFFF。</summary>
    internal static uint ActiveConsoleSessionId() => WTSGetActiveConsoleSessionId();

    /// <summary>
    /// 把任意程序拉进活动控制台会话：<b>优先用该会话登录用户的提升令牌</b>。
    /// 主程序清单是 requireAdministrator，过滤后的用户令牌会 CreateProcess 失败（740）。
    /// 登录后禁止回退 SYSTEM：SYSTEM 实例没有托盘，随后又会被让位逻辑杀掉，表现为「开启无法启动」。
    /// 登录前控制台会话是登录界面（winlogon/LogonUI），此时无用户令牌，走 SYSTEM；会话未就绪返回 false 由调用方重试。
    /// </summary>
    internal static bool TryLaunchInConsoleSession(string exe, string args, out Process? process)
    {
        process = null;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            return false;

        var sessionId = WTSGetActiveConsoleSessionId();
        if (sessionId == 0xFFFFFFFF)
            return false;

        if (TryLaunchUserInSession(exe, args, sessionId, out process))
            return true;

        // 已登录时主程序必须以当前用户身份起来，不能再用 SYSTEM 顶上。
        if (FlyScreen.Helpers.ConsoleSessionWatcher.IsSessionLoggedOn(sessionId))
            return false;

        return TryLaunchSystemInSession(exe, args, sessionId, out process);
    }

    /// <summary>
    /// 用该会话登录用户的令牌拉起。优先 <c>TokenLinkedToken</c>（UAC 提升令牌），
    /// 否则退回 <c>WTSQueryUserToken</c> 原令牌。需要 SeTcbPrivilege（LocalSystem 具备）；未登录会话返回 false。
    /// </summary>
    private static bool TryLaunchUserInSession(string exe, string args, uint sessionId, out Process? process)
    {
        process = null;
        if (!WTSQueryUserToken(sessionId, out var userToken) || userToken == IntPtr.Zero)
            return false;

        var linked = IntPtr.Zero;
        var primary = IntPtr.Zero;
        try
        {
            var source = userToken;
            if (TryGetLinkedToken(userToken, out linked) && linked != IntPtr.Zero)
                source = linked;

            if (!DuplicateTokenEx(source, TokenAllAccess, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primary))
                return false;

            if (CreateProcessInSession(primary, exe, args, out process))
                return true;

            // 提升令牌仍失败时，再试一次原始用户令牌（未开 UAC / 清单未要求提升）
            if (source != userToken)
            {
                if (primary != IntPtr.Zero)
                {
                    CloseHandle(primary);
                    primary = IntPtr.Zero;
                }

                if (!DuplicateTokenEx(userToken, TokenAllAccess, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primary))
                    return false;

                return CreateProcessInSession(primary, exe, args, out process);
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (primary != IntPtr.Zero) CloseHandle(primary);
            if (linked != IntPtr.Zero) CloseHandle(linked);
            CloseHandle(userToken);
        }
    }

    /// <summary>取 UAC 链接的提升令牌；没有链接令牌时返回 false。</summary>
    private static bool TryGetLinkedToken(IntPtr token, out IntPtr linked)
    {
        linked = IntPtr.Zero;
        var size = IntPtr.Size;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetTokenInformation(token, TokenLinkedToken, buffer, size, out _))
                return false;

            linked = Marshal.ReadIntPtr(buffer);
            return linked != IntPtr.Zero;
        }
        catch
        {
            linked = IntPtr.Zero;
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            try
            {
                if (_agent is { HasExited: false })
                    _agent.Kill(entireProcessTree: true);
            }
            catch { /* ignore */ }

            try { _agent?.Dispose(); } catch { /* ignore */ }
            _agent = null;
        }
    }

    private static bool TryLaunchSystemInSession(string exe, string args, uint sessionId, out Process? process)
    {
        process = null;
        IntPtr selfToken = IntPtr.Zero;
        IntPtr primary = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(
                    GetCurrentProcess(),
                    TokenDuplicate | TokenAssignPrimary | TokenQuery | TokenAdjustDefault | TokenAdjustSessionId,
                    out selfToken))
                return false;

            if (!DuplicateTokenEx(selfToken, TokenAllAccess, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primary))
                return false;

            if (!SetTokenInformation(primary, TokenSessionIdClass, ref sessionId, sizeof(uint)))
                return false;

            return CreateProcessInSession(primary, exe, args, out process);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (selfToken != IntPtr.Zero) CloseHandle(selfToken);
            if (primary != IntPtr.Zero) CloseHandle(primary);
        }
    }

    /// <summary>以给定主令牌在该令牌所属会话的默认桌面上创建进程。</summary>
    private static bool CreateProcessInSession(IntPtr token, string exe, string args, out Process? process)
    {
        process = null;
        var si = new STARTUPINFO
        {
            cb = Marshal.SizeOf<STARTUPINFO>(),
            lpDesktop = "winsta0\\default"
        };
        var cmd = $"\"{exe}\" {args}";
        if (!CreateProcessAsUser(
                token,
                null,
                cmd,
                IntPtr.Zero,
                IntPtr.Zero,
                false,
                CreateUnicodeEnvironment | CreateNewProcessGroup | CreateNoWindow,
                IntPtr.Zero,
                Path.GetDirectoryName(exe),
                ref si,
                out var pi))
            return false;

        CloseHandle(pi.hThread);
        try
        {
            process = Process.GetProcessById(pi.dwProcessId);
        }
        catch
        {
            CloseHandle(pi.hProcess);
            return false;
        }

        CloseHandle(pi.hProcess);
        return true;
    }

    private const uint TokenDuplicate = 0x0002;
    private const uint TokenAssignPrimary = 0x0001;
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustDefault = 0x0080;
    private const uint TokenAdjustSessionId = 0x0100;
    private const uint TokenAllAccess = 0x000F01FF;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const int TokenSessionIdClass = 12;
    private const int TokenLinkedToken = 19;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateNewProcessGroup = 0x00000200;
    private const uint CreateNoWindow = 0x08000000;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(
        IntPtr hExistingToken,
        uint dwDesiredAccess,
        IntPtr lpTokenAttributes,
        int impersonationLevel,
        int tokenType,
        out IntPtr phNewToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        ref uint tokenInformation,
        int tokenInformationLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        IntPtr tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(
        IntPtr hToken,
        string? lpApplicationName,
        string lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }
}
