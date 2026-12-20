namespace FlyScreen.Services.Input;

/// <summary>硬排除原因：命中任意一条就确定「不是游戏」，不再看其他证据。</summary>
public enum GameExclusion
{
    None = 0,
    SelfProcess,
    Cloaked,
    ToolWindow,
    Presentation,
    Browser,
    MediaPlayer,
    Meeting,
    RemoteDesktop,
    Recorder,
    AuthoringTool,
    Terminal
}

/// <summary>
/// 硬排除表：把「全屏但不是游戏」的程序挡在判定之前。
/// 只收高置信项；拿不准的一律不列（宁可多一次误判，也不要漏掉真游戏）。
/// </summary>
public static class GameModeClassifier
{
    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "iexplore", "chromium",
        "vivaldi", "yandex", "maxthon", "theworld", "liebao",
        "360se", "360se6", "360chrome", "360chromex", "qqbrowser", "sogouexplorer", "2345explorer", "ucbrowser"
    };

    private static readonly HashSet<string> MediaPlayerProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "potplayer", "potplayermini", "potplayermini64", "kmplayer", "kmp64", "mpv",
        "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "wmplayer", "video.ui",
        "qqplayer", "qqlive", "qyclient", "iqiyi", "youku", "bilibili"
    };

    private static readonly HashSet<string> PresentationProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "powerpnt", "wpp", "impress"
    };

    private static readonly HashSet<string> MeetingProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "zoom", "teams", "ms-teams", "wemeetapp", "wemeet", "dingtalk", "feishu", "lark",
        "webex", "webexmta", "gotomeeting"
    };

    private static readonly HashSet<string> RemoteDesktopProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "mstsc", "sunloginclient", "sunloginremote", "todesk", "anydesk", "parsec", "rustdesk",
        "teamviewer", "vncviewer", "winvnc4", "radmin"
    };

    private static readonly HashSet<string> RecorderProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "obs", "obs32", "obs64", "streamlabs obs", "bandicam", "bdcam", "action", "camtasia",
        "camtasiostudio", "snagit", "snagit32", "fraps"
    };

    private static readonly HashSet<string> AuthoringProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "photoshop", "illustrator", "indesign", "adobe premiere pro", "afterfx", "resolve",
        "fusion", "blender", "3dsmax", "maya", "houdini", "unity", "unrealeditor"
    };

    private static readonly HashSet<string> TerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal", "wt", "conhost", "cmd", "powershell", "pwsh", "alacritty", "mobaxterm",
        "devenv", "code", "idea", "idea64", "rider", "rider64", "pycharm64", "webstorm64",
        "goland64", "clion64", "studio64", "sublime_text", "notepad++",
        "explorer", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp"
    };

    /// <summary>Electron/Gecko 窗口类：浏览器内核宿主（含 Discord、VS Code 等）。</summary>
    private static readonly HashSet<string> BrowserWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Chrome_WidgetWin_1", "MozillaWindowClass"
    };

    /// <summary>
    /// 高置信游戏进程：UE/Unity 打包的通用名 + 常见大作。
    /// 命中且前台是全屏/独占全屏就直接进游戏模式——不用光标证据，
    /// 因为多数游戏走 Raw Input 接管鼠标，系统仍报「光标显示」且不做 ClipCursor。
    /// </summary>
    private static readonly HashSet<string> KnownGameProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        // UE 打包通用名（鸣潮、多数国产 UE 游戏都在其中）
        "client-win64-shipping", "win64-shipping", "game-win64-shipping",
        // Unity 打包默认宿主
        "unityplayer",
        // 常见大作（只收不会与办公软件重名的）
        "genshinimpact", "yuanshen", "starrail", "zenlesszonezero", "wutheringwaves",
        "gta5", "gtav", "rdr2", "cs2", "csgo", "valorant", "valorant-win64-shipping",
        "league of legends", "leagueclient", "leagueclientux", "tslgame", "pubg",
        "escapefromtarkov", "arena breakout", "overwatch", "diablo iv", "wow",
        "dnf", "crossfire", "cfhd", "nz", "r5apex", "apex_legends",
        "rainbowsix", "rainbowsix_dx11", "rainbowsix_vulkan", "destiny2", "warframe",
        "honkai3rd", "bh3", "pgr"
    };

    /// <summary>归一化进程名：取文件名、去 .exe、转小写（与 Core 名单规则同一实现）。</summary>
    public static string Normalize(string? processName) => GameProcessNames.Normalize(processName);

    /// <summary>UE 约定后缀：xxx-Win64-Shipping / xxx-Win32-Shipping。</summary>
    private static bool LooksLikeUeShipping(string name)
        => name.Contains("win64-shipping", StringComparison.Ordinal)
           || name.Contains("win32-shipping", StringComparison.Ordinal);

    /// <summary>是否高置信游戏进程（内置表或 UE 命名约定）。</summary>
    public static bool IsKnownGame(string? normalizedProcessName)
    {
        var name = Normalize(normalizedProcessName);
        if (name.Length == 0) return false;
        return KnownGameProcesses.Contains(name) || LooksLikeUeShipping(name);
    }

    public static bool IsListed(IReadOnlyCollection<string>? names, string normalizedProcessName)
    {
        if (names is null || names.Count == 0 || normalizedProcessName.Length == 0) return false;
        foreach (var raw in names)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (string.Equals(Normalize(raw), normalizedProcessName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static GameExclusion Classify(in GameProbeSample sample)
    {
        if (sample.ForegroundOwnedBySelf) return GameExclusion.SelfProcess;
        if (sample.WindowCloaked) return GameExclusion.Cloaked;
        if (sample.PresentationMode) return GameExclusion.Presentation;
        if (sample.ToolWindow) return GameExclusion.ToolWindow;

        if (!string.IsNullOrEmpty(sample.WindowClass) && BrowserWindowClasses.Contains(sample.WindowClass))
            return GameExclusion.Browser;

        var name = Normalize(sample.ProcessName);
        if (name.Length == 0) return GameExclusion.None;

        if (BrowserProcesses.Contains(name)) return GameExclusion.Browser;
        if (MediaPlayerProcesses.Contains(name)) return GameExclusion.MediaPlayer;
        if (PresentationProcesses.Contains(name)) return GameExclusion.Presentation;
        if (MeetingProcesses.Contains(name)) return GameExclusion.Meeting;
        if (RemoteDesktopProcesses.Contains(name)) return GameExclusion.RemoteDesktop;
        if (RecorderProcesses.Contains(name)) return GameExclusion.Recorder;
        if (AuthoringProcesses.Contains(name)) return GameExclusion.AuthoringTool;
        if (TerminalProcesses.Contains(name)) return GameExclusion.Terminal;
        return GameExclusion.None;
    }
}
