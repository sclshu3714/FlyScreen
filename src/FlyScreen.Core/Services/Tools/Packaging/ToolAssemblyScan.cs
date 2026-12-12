using System.Reflection;

namespace FlyScreen.Services.Tools;

/// <summary>安全枚举程序集类型（ALC 探测包常缺依赖，GetTypes 会抛 <see cref="ReflectionTypeLoadException"/>）。</summary>
internal static class ToolAssemblyScan
{
    public static IEnumerable<Type> GetLoadableTypes(Assembly asm)
    {
        // 插件包内同时带 Ui.Win / Ui.Maui / Ui.Desktop 三份 UI 卫星程序集；
        // 非当前宿主栈的那份（如 WPF 进程里的 Ui.Maui）依赖 Microsoft.Maui.* 无法解析，
        // 直接 GetTypes 必然抛 ReflectionTypeLoadException（调试器里表现为「引发的异常」）。
        // 这类程序集对宿主无用，直接跳过，既避免噪音也省一次全量类型扫描。
        var asmName = asm.GetName().Name;
        if (asmName != null
            && asmName.StartsWith("FlyScreen.Tool.", StringComparison.OrdinalIgnoreCase)
            && asmName.Contains(".Ui.", StringComparison.OrdinalIgnoreCase)
            && !ToolUiHostKind.IsPreferredUiAssembly(asmName))
            yield break;

        Type?[] types;
        try
        {
            types = asm.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types;
        }
        catch
        {
            yield break;
        }

        foreach (var t in types)
        {
            if (t != null)
                yield return t;
        }
    }

    /// <summary>
    /// Android Release 等宿主上，插件 DLL 的 typeref（如 <c>IAsyncEnumerator&lt;&gt;</c>）可能无法解析；
    /// <see cref="Type.IsAssignableFrom"/> 会抛 <see cref="TypeLoadException"/>，必须吞掉以免闪退。
    /// </summary>
    public static bool IsSafeAssignableFrom(Type baseType, Type type)
    {
        try
        {
            return baseType.IsAssignableFrom(type);
        }
        catch (TypeLoadException)
        {
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (Exception)
        {
            // Mono 偶发把解析失败包成其它异常
            return false;
        }
    }
}
