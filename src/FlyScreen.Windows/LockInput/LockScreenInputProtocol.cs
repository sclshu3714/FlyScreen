using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlyScreen.LockInput;

/// <summary>用户态 ↔ 锁屏助手命名管道协议（每行一条 JSON）。</summary>
public static class LockScreenInputProtocol
{
    public const string PipeName = "FlyScreen.LockInputHelper";
    /// <summary>抓屏/桌面查询专用管道，与键鼠注入分离，避免 JPEG 应答堵住鼠标。</summary>
    public const string MediaPipeName = "FlyScreen.LockInputHelper.Media";
    /// <summary>统一「玄鸟·守护」服务名（升级时删除旧 FlyScreenLockInputHelper）。</summary>
    public const string ServiceName = "FlyScreenGuard";
    public const string LegacyServiceName = "FlyScreenLockInputHelper";
    /// <summary>服务管理器中的显示名。</summary>
    public const string ServiceDisplayName = "玄鸟·守护";
    /// <summary>服务描述：能力说明。</summary>
    public const string ServiceDescription =
        "玄鸟·守护：锁屏/UAC 控制增强、扩展拓扑收拢、主程序异常退出拉起";
    public const string ExeName = "FlyScreen.Guard.exe";
    public const string BinName = "FlyScreen.Guard.bin";
    /// <summary>安装/输出目录中的守护运行文件夹。</summary>
    public const string PayloadFolderName = "FlyScreen.Guard";
    /// <summary>会话代理宿主：锁屏/UAC 抓屏与键鼠。任务管理器显示「玄鸟·锁屏输入」。</summary>
    public const string AgentExeName = "FlyScreen.Guard.Agent.exe";
    public const string AgentProcessName = "FlyScreen.Guard.Agent";
    /// <summary>拓扑监视宿主。任务管理器显示「玄鸟·拓扑收拢」。</summary>
    public const string TopologyExeName = "FlyScreen.Guard.Topology.exe";
    public const string TopologyProcessName = "FlyScreen.Guard.Topology";
    public const string ServiceProcessName = "FlyScreen.Guard";
    /// <summary>过渡兼容：旧嵌入资源名。</summary>
    public const string LegacyExeName = "FlyScreen.LockInputHelper.exe";
    public const string LegacyBinName = "FlyScreen.LockInputHelper.bin";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public sealed class Command
    {
        public string Op { get; set; } = "";
        public double? Nx { get; set; }
        public double? Ny { get; set; }
        public int? Dx { get; set; }
        public int? Dy { get; set; }
        public int? Button { get; set; }
        public bool? Down { get; set; }
        public int? Delta { get; set; }
        public bool? Horizontal { get; set; }
        public ushort? Vk { get; set; }
        public bool? Extended { get; set; }
        public string? Text { get; set; }

        /// <summary>抓屏区域（物理像素）；宽高 ≤0 表示主屏全屏。</summary>
        public int? Left { get; set; }
        public int? Top { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public long? Quality { get; set; }
        public int? MaxEdge { get; set; }
        public bool? DrawCursor { get; set; }
        /// <summary>隐私遮罩外观：0=风景图 1=深黑（privacyShow）。</summary>
        public int? Style { get; set; }
    }

    /// <summary>需应答的操作（desktop / capture）返回一行 JSON。</summary>
    public sealed class Response
    {
        public string Op { get; set; } = "";
        public bool Ok { get; set; }
        public string? Desktop { get; set; }
        public bool? Secure { get; set; }
        /// <summary>登录凭据页已出现。欢迎页 / 屏保为 false，投影走普通录屏。</summary>
        public bool? Login { get; set; }
        public int? Width { get; set; }
        public int? Height { get; set; }
        public string? JpegBase64 { get; set; }
        public string? Error { get; set; }
    }

    public static string Encode(Command cmd)
        => JsonSerializer.Serialize(cmd, JsonOptions);

    public static string Encode(Response resp)
        => JsonSerializer.Serialize(resp, JsonOptions);

    public static Command? Decode(string line)
    {
        try { return JsonSerializer.Deserialize<Command>(line, JsonOptions); }
        catch { return null; }
    }

    public static Response? DecodeResponse(string line)
    {
        try { return JsonSerializer.Deserialize<Response>(line, JsonOptions); }
        catch { return null; }
    }
}
