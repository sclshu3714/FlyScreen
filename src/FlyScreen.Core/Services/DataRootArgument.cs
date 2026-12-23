namespace FlyScreen.Services;

/// <summary>
/// 桌面启动参数 <c>--data-root &lt;绝对路径&gt;</c>：指定本进程使用哪份数据根（设置 / 日志 / 台账）。
/// <para>
/// 只有一个真实用途：登录前宿主由「玄鸟·守护」以 SYSTEM 拉起时，把数据根指到<b>最后登录用户</b>的
/// <c>%APPDATA%\FlyScreen</c>，否则 SYSTEM 会读 systemprofile 下那套默认配置，
/// 表现为「登录前端口/密钥跟自己的设置不一样、远端连不上」。
/// </para>
/// </summary>
public static class DataRootArgument
{
    public const string Name = "--data-root";

    /// <summary>解析并应用；没有该参数或路径非法时返回 false（保持默认数据根）。</summary>
    public static bool TryApply(IEnumerable<string>? args)
    {
        var path = Parse(args);
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            FlyScreenDataPaths.SetDataRoot(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>取出 <c>--data-root</c> 的值；只接受绝对路径（相对路径一律忽略，避免被工作目录带偏）。</summary>
    public static string? Parse(IEnumerable<string>? args)
    {
        if (args == null)
            return null;

        var list = args as IList<string> ?? args.ToList();
        for (var i = 0; i < list.Count - 1; i++)
        {
            if (!string.Equals(list[i], Name, StringComparison.OrdinalIgnoreCase))
                continue;

            var value = (list[i + 1] ?? "").Trim().Trim('"');
            if (value.Length == 0 || !Path.IsPathRooted(value))
                return null;

            return value;
        }

        return null;
    }
}
