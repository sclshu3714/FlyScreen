using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

// 全部 Win32 调用都在 OperatingSystem.IsWindows() 之后，且工具 DLL 只随 Windows 宿主加载
#pragma warning disable CA1416

namespace FlyScreen.ToolSdk.Security;

/// <summary>
/// DPAPI「当前用户」加解密（工具模块专用）。
/// <para>
/// 玄鸟在登录前就由「玄鸟·守护」以 SYSTEM 身份拉起主程序，并<b>全程不换进程</b>（换进程会断远程连接）。
/// 这种进程里 <see cref="DataProtectionScope.CurrentUser"/> 指的是 SYSTEM 自己的 profile，
/// 与用户本人加密的密文对不上，会抛 <see cref="CryptographicException"/>（系统找不到指定的路径）。
/// 因此：当前是 SYSTEM、且控制台已有登录用户时，借用该登录用户的令牌做加解密，其余情况直连。
/// </para>
/// </summary>
public static class UserDpapi
{
    /// <summary>用「当前交互用户」的密钥加密；SYSTEM 托管进程里自动借用登录用户令牌。</summary>
    public static byte[] Protect(byte[] data, byte[]? entropy = null)
        => RunInUserContext(() => ProtectedData.Protect(data, entropy, DataProtectionScope.CurrentUser));

    /// <summary>用「当前交互用户」的密钥解密；SYSTEM 托管进程里自动借用登录用户令牌。</summary>
    public static byte[] Unprotect(byte[] data, byte[]? entropy = null)
        => RunInUserContext(() => ProtectedData.Unprotect(data, entropy, DataProtectionScope.CurrentUser));

    private static byte[] RunInUserContext(Func<byte[]> body)
    {
        if (!OperatingSystem.IsWindows() || !IsLocalSystem())
            return body();

        // 不在登录状态（登录界面阶段）就没有用户密钥可用，按原样执行并抛出真实原因
        var sessionId = WTSGetActiveConsoleSessionId();
        if (sessionId == 0xFFFFFFFF)
            return body();

        // SYSTEM 自带 SeTcbPrivilege，可以取到控制台用户的登录令牌
        if (!WTSQueryUserToken(sessionId, out var userToken) || userToken == IntPtr.Zero)
            return body();

        try
        {
            // 2 = SecurityImpersonation，令牌必须可冒充
            if (!DuplicateToken(userToken, 2, out var dupToken) || dupToken == IntPtr.Zero)
                return body();

            // SafeAccessTokenHandle 接管 dupToken 的生命周期
            using var safe = new SafeAccessTokenHandle(dupToken);
            byte[]? result = null;
            WindowsIdentity.RunImpersonated(safe, () => result = body());
            return result ?? body();
        }
        finally
        {
            CloseHandle(userToken);
        }
    }

    private static bool IsLocalSystem()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return id.User?.IsWellKnown(WellKnownSidType.LocalSystemSid) == true;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr phToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateToken(
        IntPtr existingTokenHandle,
        int impersonationLevel,
        out IntPtr duplicateTokenHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
