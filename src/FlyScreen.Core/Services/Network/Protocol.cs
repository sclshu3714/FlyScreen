using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace FlyScreen.Services.Network;

public enum MessageType : byte
{
    Handshake = 1,
    HandshakeAck = 2,
    Heartbeat = 3,
    HeartbeatAck = 4,
    MouseMove = 10,
    MouseButton = 11,
    MouseWheel = 12,
    KeyEvent = 20,
    ClipboardText = 30,
    FileOffer = 40,
    FileAccept = 41,
    FileChunk = 42,
    FileComplete = 43,
    FileAbort = 44,
    /// <summary>删除传输列表项：对端同步删记录；接收侧同时删已收文件。</summary>
    FileTransferRemove = 59,
    /// <summary>复制时仅广播文件元数据，不传内容。</summary>
    ClipboardFilesAnnounce = 45,
    /// <summary>粘贴机请求拉取；源端只向请求方发送。</summary>
    ClipboardFilesPull = 46,
    /// <summary>截图/图片：仅宣告元数据（兼容旧版）。</summary>
    ClipboardImageAnnounce = 47,
    /// <summary>粘贴机请求拉取图片（兼容旧版）。</summary>
    ClipboardImagePull = 48,
    /// <summary>图片分块（兼容旧版）。</summary>
    ClipboardImageChunk = 49,
    /// <summary>图片发送完毕（兼容旧版）。</summary>
    ClipboardImageComplete = 52,
    /// <summary>内联剪贴板（文本/HTML/RTF/CSV/图片）宣告。</summary>
    ClipboardInlineAnnounce = 53,
    /// <summary>粘贴机请求拉取内联剪贴板。</summary>
    ClipboardInlinePull = 54,
    /// <summary>内联剪贴板分块（8字节seq + 8字节offset + data）。</summary>
    ClipboardInlineChunk = 55,
    /// <summary>内联剪贴板发送完毕。</summary>
    ClipboardInlineComplete = 56,
    /// <summary>查询对端常用目录（桌面/文档/下载等）。</summary>
    RemoteFoldersQuery = 57,
    /// <summary>对端常用目录应答。</summary>
    RemoteFoldersReply = 58,
    SwitchFocus = 50,
    PeerInfo = 60,
    /// <summary>电脑布局同步（槽位 + 1×4/2×2）。</summary>
    LayoutSync = 61,
    /// <summary>当前应显示光标的电脑（其它机器隐藏光标）。</summary>
    CursorOwner = 62,
    /// <summary>高级「功能 / 行为」选项同步。</summary>
    BehaviorSync = 63,
    /// <summary>把本机程序发给已连接电脑；对端已有同名或相同 Id 则跳过。</summary>
    ProgramShare = 64,
    /// <summary>安全密钥同步（布局内已连接 + 密钥不同未连上的发现实例）。</summary>
    SecurityKeySync = 65,
    /// <summary>查询对端主屏分辨率/缩放。</summary>
    DisplayInfoQuery = 66,
    /// <summary>对端主屏分辨率/缩放应答。</summary>
    DisplayInfoReply = 67,
    /// <summary>远程连接配置 + 绑定池同步（布局内电脑；旧端忽略）。</summary>
    RemoteBindingSync = 68,
    /// <summary>请对端锁屏（旧端忽略未知类型）。</summary>
    LockScreen = 69,
    /// <summary>请对端用密码解锁登录界面（旧端忽略未知类型）。</summary>
    UnlockScreen = 74,
    /// <summary>本机锁屏状态广播（Locked）；旧端忽略。</summary>
    ScreenLockState = 75,
    /// <summary>本机使用状态心跳（空闲时长 + 锁屏），供「阻止其他机器屏保」聚合判定；旧端忽略。</summary>
    ActivityState = 105,
    /// <summary>请对端关机（旧端忽略未知类型）。</summary>
    ShutdownComputer = 76,
    /// <summary>电脑→手机：跨屏中文组字状态（拼音 + 候选）。</summary>
    CompositionUpdate = 70,
    /// <summary>电脑→手机：取消组字浮层。</summary>
    CompositionCancel = 71,
    /// <summary>电脑→手机：已确认文本（插入目标）。</summary>
    TextInput = 72,
    /// <summary>手机→电脑：点选候选（Index 或直接 Text）。</summary>
    CompositionSelect = 73,

    /// <summary>电脑扩展屏：主机→从机发起会话。</summary>
    ScreenExtendOffer = 80,
    /// <summary>电脑扩展屏：从机接受。</summary>
    ScreenExtendAccept = 81,
    /// <summary>电脑扩展屏：从机拒绝。</summary>
    ScreenExtendReject = 82,
    /// <summary>电脑扩展屏：任一方结束会话。</summary>
    ScreenExtendStop = 83,
    /// <summary>电脑扩展屏：JPEG 帧（Bulk；见 ScreenExtendFrameCodec）。</summary>
    ScreenExtendFrame = 84,

    /// <summary>穿边拖文件：光标所在机器请回报放下目录。</summary>
    EdgeDragQuery = 85,
    /// <summary>穿边拖文件：放下目录（接收端绝对路径）。</summary>
    EdgeDragPlace = 86,

    /// <summary>投影声音：PCM s16le 分块。新端走独立声音通道，旧端仍走媒体通道。</summary>
    ScreenExtendAudio = 87,

    /// <summary>穿边拖文件：光标所在机器显示或收起拖拽提示。</summary>
    EdgeDragHover = 88,

    /// <summary>投影回控：从机播放器 → 主机采集区键鼠（勿与普通 MouseMove/KeyEvent 混用）。</summary>
    ScreenExtendInput = 89,

    /// <summary>
    /// 远程影子投影：请对端作为 Host，向 SinkPeer 发起 ScreenExtendOffer。
    /// 旧端忽略未知类型即可。
    /// </summary>
    ScreenExtendHostRequest = 90,
    /// <summary>对 ScreenExtendHostRequest 的结果回执。</summary>
    ScreenExtendHostRequestResult = 91,

    /// <summary>投影中途热更：分辨率/帧率/画质/去黑边/已授权功能开关。旧端忽略。</summary>
    ScreenExtendSettingsUpdate = 92,
    /// <summary>对 ScreenExtendSettingsUpdate 的回执。</summary>
    ScreenExtendSettingsAck = 93,
    /// <summary>投影从机申请开启同步声音或远程控制。旧端忽略。</summary>
    ScreenExtendFeatureRequest = 94,
    /// <summary>对 ScreenExtendFeatureRequest 的同意/拒绝。</summary>
    ScreenExtendFeatureResponse = 95,
    /// <summary>Host→Sink 会话能力快照（供智能菜单勾选态）。旧端忽略。</summary>
    ScreenExtendSessionState = 96,

    /// <summary>
    /// 投影回控剪贴板（内联 Text/Html/Rtf/Csv/Png）。
    /// 仅会话对端点对点，不走穿边共享剪贴板宣告。旧端忽略。
    /// </summary>
    ScreenExtendClipboard = 97,

    /// <summary>通用工具信令（JSON 信封，见 ToolEnvelope）。</summary>
    ToolSignal = 100,
    /// <summary>通用工具媒体/二进制（Bulk；信封头 + 载荷）。</summary>
    ToolData = 101,

    /// <summary>请布局内中继节点代本机向信令服务注册（旧端忽略）。</summary>
    RelayNodeRegisterRequest = 102,
    /// <summary>中继节点代注册结果（设备列表 + RTT）。</summary>
    RelayNodeRegisterReply = 103,
    /// <summary>
    /// 经中继节点代发「请对端作 Host」：本机仅经节点注册、无法直连代注册设备时使用。旧端忽略。
    /// </summary>
    RelayForwardHostRequest = 104,
    /// <summary>中继节点代发投影请求的结果回执。</summary>
    RelayForwardHostRequestResult = 105,
    /// <summary>
    /// 经中继节点代发 WOL 唤醒：本机未直连信令服务（代注册）时，由节点替本机向服务发 wol.request。旧端忽略。
    /// </summary>
    RelayNodeWakeRequest = 106,
    /// <summary>中继节点代发唤醒的结果回执。</summary>
    RelayNodeWakeReply = 107,

    /// <summary>穿边拖文件：控制端请被控源端交出当前拖着的文件。</summary>
    EdgeDragPull = 108,
    /// <summary>穿边拖文件：源端对 EdgeDragPull 的回执。</summary>
    EdgeDragOffer = 109,
    /// <summary>穿边拖文件：控制端松手或取消，源端放下或取消。</summary>
    EdgeDragRelease = 110,
    /// <summary>穿边拖文件：控制端光标换到另一台，源端改跟手目标。</summary>
    EdgeDragRetarget = 111,
    /// <summary>接收端已落盘字节。旧端忽略。</summary>
    FileProgressAck = 112,
    /// <summary>接收端已核对长度并落到最终路径。旧端忽略。</summary>
    FileCompleteAck = 113,
    /// <summary>主机向中继节点宣告浏览器投影已开启或关闭。旧端忽略。</summary>
    BrowserProjectionAnnounce = 114,
    /// <summary>中继节点订阅主机浏览器投影媒体。旧端忽略。</summary>
    BrowserProjectionSubscribe = 115,
    /// <summary>中继节点把浏览器安全密码交给主机校验。旧端忽略。</summary>
    BrowserProjectionAuth = 116,
    /// <summary>主机对浏览器安全密码校验的回执。旧端忽略。</summary>
    BrowserProjectionAuthResult = 117,
    /// <summary>中继节点转发浏览器回控。旧端忽略。</summary>
    BrowserProjectionInput = 118,
    /// <summary>主机推给中继节点的浏览器画面/声音。走媒体通道。旧端忽略。</summary>
    BrowserProjectionMedia = 119,
    /// <summary>中继节点转发浏览器剪贴板文本。旧端忽略。</summary>
    BrowserProjectionClipboard = 120,
    /// <summary>浏览器投影控制 JSON（状态、统计、智能热更）。旧端忽略。</summary>
    BrowserProjectionControl = 121
}

public readonly struct NetMessage
{
    public MessageType Type { get; init; }
    public byte[] Payload { get; init; }

    public NetMessage(MessageType type, byte[]? payload = null)
    {
        Type = type;
        Payload = payload ?? [];
    }
}

public static class MessageCodec
{
    public const int HeaderSize = 5; // 1 type + 4 length
    public const int MaxPayload = 8 * 1024 * 1024; // 单帧最大 8MB（文件分块）

    public static byte[] Encode(MessageType type, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayload)
            throw new InvalidOperationException("载荷过大");

        var buffer = new byte[HeaderSize + payload.Length];
        buffer[0] = (byte)type;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1, 4), payload.Length);
        payload.CopyTo(buffer.AsSpan(HeaderSize));
        return buffer;
    }

    public static byte[] EncodeJson<T>(MessageType type, T obj)
        => Encode(type, JsonBytes(obj));

    public static byte[] JsonBytes<T>(T obj)
        => JsonSerializer.SerializeToUtf8Bytes(obj);

    public static T? DecodeJson<T>(ReadOnlySpan<byte> payload)
        => JsonSerializer.Deserialize<T>(payload);
}

public sealed class HandshakePayload
{
    public string MachineName { get; set; } = "";
    public string SecurityKey { get; set; } = "";
    public string LocalIp { get; set; } = "";
    /// <summary>1 = 现网 Win；≥2 携带 Platform / DeviceClass / Caps（缺省兼容 v1）。</summary>
    public int ProtocolVersion { get; set; } = 1;
    public bool IsReply { get; set; }
    /// <summary>发起方刚刚把对端加入布局，请对端在密钥一致且有空位时把本机加进布局。</summary>
    public bool RequestLayoutJoin { get; set; }
    /// <summary>
    /// 临时会话（设备管理远程投影等）：密钥正确即可建链，不要求双方同在电脑布局，也不请求加布局。
    /// 旧端忽略未知字段时仍按「未授权」拒绝。
    /// </summary>
    public bool AdHocConnect { get; set; }
    /// <summary>
    /// 仅身份探测：密钥正确则回 Ack 后断开，不要求已在布局、不建链路。
    /// 旧端忽略未知字段时仍走原「未授权」拒绝（探测方视为失败）。
    /// </summary>
    public bool ProbeOnly { get; set; }
    /// <summary>拒绝原因：key=安全密钥不一致，full=对端布局已满。空表示接受。</summary>
    public string? RejectReason { get; set; }

    /// <summary>
    /// 连接通道：0=<see cref="PeerChannel.Control"/> 键鼠/信令；
    /// 1=<see cref="PeerChannel.Bulk"/> 文件与剪贴板分块；
    /// 2=<see cref="PeerChannel.Media"/> 投影画面；
    /// 3=<see cref="PeerChannel.Audio"/> 投影声音。旧端忽略则按控制面处理，因此新端只在对端宣告对应能力后才拨这条通道。
    /// </summary>
    public int Channel { get; set; }

    // --- ProtocolVersion ≥ 2 可选扩展（旧端忽略未知 JSON 字段）---
    public string? Platform { get; set; }
    public string? DeviceClass { get; set; }
    public string[]? Caps { get; set; }
    public string? AppVersion { get; set; }
    /// <summary>
    /// 本机当前可直连投影的对端机名（已连通且可作投影端；不含本机、不含纯信令服务）。
    /// 旧端忽略；缺省 null 表示未宣告。
    /// </summary>
    public string[]? ReachablePeers { get; set; }

    /// <summary>
    /// 本机已勾选「作为中继节点」且对应服务仍已注册。旧端忽略。
    /// </summary>
    public bool IsRelayNode { get; set; }

    /// <summary>
    /// 本机作为中继节点所对应的信令服务地址（与连接配置服务行一致）。旧端忽略。
    /// </summary>
    public string? RelayServiceAddress { get; set; }

    /// <summary>本机物理/无线广播域世代 Id；旧端忽略。</summary>
    public List<string>? LanEpochIds { get; set; }

    /// <summary>
    /// 本机物理/无线网卡 MAC（AA-BB-CC-DD-EE-FF）。供同布局对端做 WOL 唤醒；旧端忽略。
    /// </summary>
    public string? Mac { get; set; }

    /// <summary>
    /// 本机设备唯一 Id（32 位 hex，与信令服务 / 台账同一身份）。
    /// 机器名与 IP 都可能重复，跨端区分同名设备只能靠它；旧端忽略。
    /// </summary>
    public string? DeviceId { get; set; }
}

/// <summary>经中继节点代注册信令：请求方 → 中继节点。</summary>
public sealed class RelayNodeRegisterRequestPayload
{
    public string EndpointId { get; set; } = "";
    public string ServiceAddress { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string MachineName { get; set; } = "";
    public string RoomKey { get; set; } = "";
    public int TcpPort { get; set; }
    public List<FlyScreen.Services.Network.Relay.RelayAddressCandidate>? Candidates { get; set; }
    /// <summary>请求方有线网卡 MAC：节点代注册时写入 hello.wakeMacs，目标睡眠后信令仍能代发唤醒。旧端忽略。</summary>
    public List<string>? Macs { get; set; }
}

/// <summary>经中继节点代注册信令：中继节点 → 请求方。</summary>
public sealed class RelayNodeRegisterReplyPayload
{
    public string EndpointId { get; set; } = "";
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public int? RttMs { get; set; }
    public List<FlyScreen.Services.Network.Relay.RelayDeviceDto>? Devices { get; set; }
}

/// <summary>请中继节点代向信令代注册设备发起投影 Host 请求。</summary>
public sealed class RelayForwardHostRequestPayload
{
    public string RequestId { get; set; } = "";
    /// <summary>真正要作 Host 的设备机名（如代注册的 WUXUEZHI）。</summary>
    public string TargetPeer { get; set; } = "";
    public string SinkPeer { get; set; } = "";
    public string? RelayPeer { get; set; }
    public int PreferredWidth { get; set; } = 1920;
    public int PreferredHeight { get; set; } = 1080;
    public int Fps { get; set; } = 12;
    public int JpegQuality { get; set; }
    public bool AudioSync { get; set; }
    public bool RemoteControl { get; set; } = true;
    public bool PrivacyHostShield { get; set; }
    /// <summary>隐私屏保外观：0=风景图 1=深黑；旧端忽略。</summary>
    public int PrivacyHostShieldStyle { get; set; }
}

/// <summary>中继节点代发投影请求的结果。</summary>
public sealed class RelayForwardHostRequestResultPayload
{
    public string RequestId { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// 请中继节点代发 WOL 唤醒（本机只经节点代注册、没有直连信令的 WS 时使用）。
/// </summary>
public sealed class RelayNodeWakeRequestPayload
{
    public string RequestId { get; set; } = "";
    /// <summary>连接配置行 Id：节点据此找对应的信令服务注册。</summary>
    public string EndpointId { get; set; } = "";
    public string ServiceAddress { get; set; } = "";
    /// <summary>信令侧目标设备 Id（可空：只按 MAC 唤醒时留空）。</summary>
    public string DeviceId { get; set; } = "";
    /// <summary>目标设备机名（仅用于回执文案）。</summary>
    public string DeviceName { get; set; } = "";
    /// <summary>目标 MAC（任意写法）；节点优先用这里，为空再由中继按设备快照兜底。</summary>
    public List<string>? Macs { get; set; }
}

/// <summary>中继节点代发唤醒的结果。</summary>
public sealed class RelayNodeWakeReplyPayload
{
    public string RequestId { get; set; } = "";
    public bool Ok { get; set; }
    public int Sent { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>能力位常量。各端完成状态见 docs/implemented.md。</summary>
public static class PeerCaps
{
    public const string EdgeMouse = "EdgeMouse";
    public const string AbsPointer = "AbsPointer";
    public const string ClipboardText = "ClipboardText";
    public const string ClipboardFiles = "ClipboardFiles";
    public const string DirectTransfer = "DirectTransfer";
    public const string LayoutSync = "LayoutSync";
    public const string InjectInput = "InjectInput";
    public const string CaptureInput = "CaptureInput";
    /// <summary>支持独立大块传输连接（文件/剪贴板分块），与键鼠控制面分离。</summary>
    public const string BulkTransfer = "BulkTransfer";
    /// <summary>支持独立投影画面连接，与文件大块通道、声音通道分离。</summary>
    public const string MediaChannel = "MediaChannel";
    /// <summary>支持独立投影声音连接。未宣告时声音仍走媒体通道，不走控制面。</summary>
    public const string AudioChannel = "AudioChannel";
    /// <summary>支持文件断点续传、落盘进度和完成确认。</summary>
    public const string FileResume = "FileResume";
    /// <summary>可作为扩展屏主机（占用第二输出并推流）。</summary>
    public const string ScreenExtendHost = "ScreenExtendHost";
    /// <summary>可作为扩展屏从机（全屏收流）。</summary>
    public const string ScreenExtendSink = "ScreenExtendSink";

    /// <summary>本机控制增强服务助手已启用：对端可在锁屏/登录界面与 UAC 安全桌面继续注入键鼠。</summary>
    public const string LockScreenInput = "LockScreenInput";

    /// <summary>已安装共享设备工具（扬声器/麦克风/摄像头）。</summary>
    public const string ToolSharedDevices = "Tool:shared-devices";

    /// <summary>对端会按实机枚举宣告 <c>Tool:shared-devices:speaker|microphone|camera</c>。</summary>
    public const string ToolSharedDevicesKindsV1 = "Tool:shared-devices:kinds-v1";

    /// <summary>子程序宿主形态（区分同为 Windows 的 WPF 桌面与 Maui-Win）。</summary>
    public const string ProgHostWinWpf = "ProgHost:win-wpf";
    public const string ProgHostMauiWin = "ProgHost:maui-win";
    public const string ProgHostMauiMobile = "ProgHost:maui-mobile";
    public const string ProgHostMauiMac = "ProgHost:maui-mac";
    public const string ProgHostAvalonia = "ProgHost:avalonia";

    public static string ToolCap(string toolId) => "Tool:" + toolId;

    public static string ToolSharedDevicesKindCap(string kind)
        => ToolSharedDevices + ":" + kind.Trim().ToLowerInvariant();

    public static readonly string[] DesktopFull =
    [
        EdgeMouse, AbsPointer, ClipboardText, ClipboardFiles,
        DirectTransfer, LayoutSync, InjectInput, CaptureInput, BulkTransfer,
        MediaChannel, AudioChannel, FileResume,
        ScreenExtendHost, ScreenExtendSink
    ];

    /// <summary>macOS 桌面：与 Win 对齐（键鼠 + 剪贴板文本/文件 + 直传 + 布局）。</summary>
    public static readonly string[] MacDesktopW1 =
    [
        EdgeMouse, AbsPointer, ClipboardText, ClipboardFiles,
        DirectTransfer, LayoutSync, InjectInput, CaptureInput, BulkTransfer,
        MediaChannel, AudioChannel, FileResume,
        ScreenExtendHost, ScreenExtendSink
    ];

    /// <summary>Linux X11 桌面：与 Win 对齐。</summary>
    public static readonly string[] LinuxDesktopX11 =
    [
        EdgeMouse, AbsPointer, ClipboardText, ClipboardFiles,
        DirectTransfer, LayoutSync, InjectInput, CaptureInput, BulkTransfer,
        MediaChannel, AudioChannel, FileResume,
        ScreenExtendHost, ScreenExtendSink
    ];

    /// <summary>Linux Wayland：无 EdgeMouse/捕获；剪贴板文本/文件 + 直传 + 有限注入。</summary>
    public static readonly string[] LinuxDesktopWayland =
    [
        AbsPointer, ClipboardText, ClipboardFiles, DirectTransfer, LayoutSync, InjectInput, BulkTransfer,
        MediaChannel, AudioChannel, FileResume,
        ScreenExtendHost, ScreenExtendSink
    ];

    /// <summary>无图形会话：直传落盘 + 文本通道（无系统粘贴体验）；ClipboardFiles 表示可收文件到 Inbox。</summary>
    public static readonly string[] LinuxHeadless =
    [
        ClipboardText, ClipboardFiles, DirectTransfer, BulkTransfer, FileResume
    ];

    /// <summary>
    /// Android 手机/平板：触控板控桌面 + 文本剪贴板 + 收文件；
    /// 另宣告 EdgeMouse/InjectInput，便于桌面边缘切入并由无障碍服务注入键鼠（须用户授权）。
    /// ScreenExtendHost：可「复制」投屏到电脑（MediaProjection）；
    /// ScreenExtendSink：可全屏接收电脑/其它端投影（JPEG）。
    /// LayoutSync：参与「电脑布局」槽位顺序双向同步（须已在布局成员中）。
    /// </summary>
    public static readonly string[] AndroidMobile =
    [
        EdgeMouse, AbsPointer, ClipboardText, DirectTransfer, LayoutSync, InjectInput, BulkTransfer,
        MediaChannel, AudioChannel, FileResume,
        ScreenExtendHost, ScreenExtendSink
    ];

    /// <summary>鸿蒙手机/平板（W5a）：对标 AndroidMobile。</summary>
    public static readonly string[] HarmonyMobile =
    [
        EdgeMouse, AbsPointer, ClipboardText, DirectTransfer, LayoutSync, InjectInput, BulkTransfer,
        MediaChannel, AudioChannel, FileResume,
        ScreenExtendHost, ScreenExtendSink
    ];

    /// <summary>鸿蒙电脑（W5b）：对标桌面；API 不足时由宿主降级去掉 EdgeMouse/Capture。</summary>
    public static readonly string[] HarmonyDesktop =
    [
        EdgeMouse, AbsPointer, ClipboardText, ClipboardFiles,
        DirectTransfer, LayoutSync, InjectInput, CaptureInput, BulkTransfer,
        MediaChannel, AudioChannel, FileResume,
        ScreenExtendHost, ScreenExtendSink
    ];
}

/// <summary>握手通道类型：控制面 / 大块传输面 / 投影画面面 / 投影声音面。</summary>
public static class PeerChannel
{
    public const int Control = 0;
    public const int Bulk = 1;
    public const int Media = 2;
    public const int Audio = 3;
}

/// <summary>大块通道内的发送级别。数值越小越先发。</summary>
public enum BulkSendClass
{
    Interactive = 0,
    Large = 1
}

/// <summary>文件传输分流与队列上限。</summary>
public static class FileTransferLimits
{
    public const long SmallFileBytes = 64L * 1024 * 1024;
    public const int BulkQueueFrames = 24;
    /// <summary>
    /// 媒体通道上 <see cref="PeerSession.SendAsync"/> 的在途上限。
    /// 画面走 <see cref="PeerSession.SendLatest"/>，不占槽。
    /// </summary>
    public const int MediaQueueFrames = 48;
    /// <summary>声音通道在途上限。约 20ms 一包时接近 1 秒，只约束声音自己的发送循环。</summary>
    public const int AudioQueueFrames = 48;
    public const int DiskQueueJobs = 32;
    public const int ReceiveIdleSeconds = 45;
    public const int AutoRetryLimit = 5;
}

/// <summary>应走 bulk 连接的消息（大块数据）；宣告/拉取信令仍走控制面。</summary>
public static class BulkMessageTypes
{
    public static bool IsBulk(MessageType type) => type switch
    {
        MessageType.FileOffer or MessageType.FileAccept or MessageType.FileChunk
            or MessageType.FileComplete or MessageType.FileAbort
            or MessageType.ClipboardInlineChunk or MessageType.ClipboardInlineComplete
            or MessageType.ClipboardImageChunk or MessageType.ClipboardImageComplete
            or MessageType.FileProgressAck or MessageType.FileCompleteAck
            or MessageType.ScreenExtendClipboard
            or MessageType.ToolData
            => true,
        _ => false
    };
}

/// <summary>投影画面。有独立媒体通道时不走文件大块通道，也不走声音通道。</summary>
public static class MediaMessageTypes
{
    public static bool IsMedia(MessageType type) => type switch
    {
        MessageType.ScreenExtendFrame or MessageType.BrowserProjectionMedia => true,
        _ => false
    };
}

/// <summary>投影声音。新端走独立声音通道，不占用控制面。</summary>
public static class AudioMessageTypes
{
    public static bool IsAudio(MessageType type) => type == MessageType.ScreenExtendAudio;
}

/// <summary>通用工具信封（ToolSignal / ToolData）。</summary>
public sealed class ToolEnvelope
{
    public string ToolId { get; set; } = "";
    public string Op { get; set; } = "";
    public int SchemaVersion { get; set; } = 1;
    public string SessionId { get; set; } = "";
    public string? BodyJson { get; set; }
}

public static class PeerPlatform
{
    public const string Windows = "Windows";
    public const string MacOS = "macOS";
    public const string Linux = "Linux";
    public const string Android = "Android";
    public const string HarmonyOS = "HarmonyOS";
}

public static class PeerDeviceClass
{
    public const string Desktop = "Desktop";
    public const string Phone = "Phone";
    public const string Tablet = "Tablet";
    public const string Tv = "Tv";
    public const string Unknown = "Unknown";
}

public sealed class MouseMovePayload
{
    public double Nx { get; set; } // 0..1 归一化
    public double Ny { get; set; }
    public bool Relative { get; set; }
    public int Dx { get; set; }
    public int Dy { get; set; }
}

public sealed class MouseButtonPayload
{
    public int Button { get; set; } // 0 left 1 right 2 middle
    public bool Down { get; set; }
}

public sealed class MouseWheelPayload
{
    public int Delta { get; set; }
    public bool Horizontal { get; set; }
}

public sealed class KeyEventPayload
{
    public ushort VirtualKey { get; set; }
    public bool Down { get; set; }
    public bool Extended { get; set; }

    /// <summary>
    /// 非空时按 Unicode 插入到焦点处，忽略 VirtualKey。
    /// 不经剪贴板，避免盖掉对端剪贴板，也避免字母被对端输入法再组字。
    /// </summary>
    public string? Text { get; set; }
}

/// <summary>跨屏中文组字：拼音行 + 候选列表（手机置顶展示）。</summary>
public sealed class CompositionUpdatePayload
{
    /// <summary>正在组字的拼音/中间串，如 shi'fou'ke'yi。</summary>
    public string Reading { get; set; } = "";
    /// <summary>当前页候选（已是汉字词组）。</summary>
    public List<string> Candidates { get; set; } = [];
    /// <summary>高亮项 0-based（相对当前 Candidates）；-1 表示无。</summary>
    public int Highlight { get; set; }
    /// <summary>候选起始编号（单行通常为 1）。</summary>
    public int NumberBase { get; set; } = 1;
    public bool CanPagePrev { get; set; }
    public bool CanPageNext { get; set; }
    /// <summary>多行候选模式（逻辑上按 GridColumns 分行，数字键 1–N 只作用于当前行）。</summary>
    public bool MultiLine { get; set; }
    /// <summary>每行逻辑列数（默认 5；手机纵向展示时按此分行与编号）。</summary>
    public int GridColumns { get; set; } = 5;
}

public sealed class TextInputPayload
{
    public string Text { get; set; } = "";
}

public sealed class CompositionSelectPayload
{
    /// <summary>点选的候选下标（相对当前 Candidates）；优先于 Text。</summary>
    public int Index { get; set; } = -1;
    /// <summary>直接提交的汉字（手机点选时带上，避免 Imm 选词失败）。</summary>
    public string? Text { get; set; }
}

/// <summary>对端是否需要电脑侧组字再下发候选（手机/平板）。</summary>
public static class PeerComposition
{
    public static bool NeedsHostComposition(PeerRemoteInfo? info)
    {
        if (info == null) return false;
        if (string.Equals(info.Platform, PeerPlatform.Android, StringComparison.OrdinalIgnoreCase)
            || string.Equals(info.Platform, PeerPlatform.HarmonyOS, StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(info.DeviceClass, PeerDeviceClass.Phone, StringComparison.OrdinalIgnoreCase)
            || string.Equals(info.DeviceClass, PeerDeviceClass.Tablet, StringComparison.OrdinalIgnoreCase))
            return true;
        // Caps 兜底：有绝对指针、无桌面捕获 ≈ 手机/平板（防握手漏 Platform）
        var caps = info.Caps;
        if (caps.Length == 0) return false;
        var abs = false;
        var capture = false;
        foreach (var c in caps)
        {
            if (string.Equals(c, PeerCaps.AbsPointer, StringComparison.OrdinalIgnoreCase)) abs = true;
            if (string.Equals(c, PeerCaps.CaptureInput, StringComparison.OrdinalIgnoreCase)) capture = true;
        }
        return abs && !capture;
    }
}

public sealed class ClipboardTextPayload
{
    public string Text { get; set; } = "";
    public long Sequence { get; set; }
}

public sealed class ClipboardFileAnnounceItem
{
    public string FileName { get; set; } = "";
    public long TotalBytes { get; set; }
    /// <summary>是否为文件夹（旧端忽略未知字段；新端占位/展开传输用）。</summary>
    public bool IsDirectory { get; set; }
}

public sealed class ClipboardFilesAnnouncePayload
{
    public long Sequence { get; set; }
    public string SourceMachine { get; set; } = "";
    public List<ClipboardFileAnnounceItem> Files { get; set; } = [];
}

public sealed class ClipboardFilesPullPayload
{
    public long Sequence { get; set; }
    public string RequesterMachine { get; set; } = "";
}

public sealed class ClipboardImageAnnouncePayload
{
    public long Sequence { get; set; }
    public string SourceMachine { get; set; } = "";
    public long TotalBytes { get; set; }
    public string Format { get; set; } = "png";
}

public sealed class ClipboardImagePullPayload
{
    public long Sequence { get; set; }
    public string RequesterMachine { get; set; } = "";
}

public sealed class ClipboardImageCompletePayload
{
    public long Sequence { get; set; }
    public long TotalBytes { get; set; }
}

public sealed class ClipboardInlineAnnouncePayload
{
    public long Sequence { get; set; }
    public string SourceMachine { get; set; } = "";
    public long TotalBytes { get; set; }
    public bool HasText { get; set; }
    public bool HasHtml { get; set; }
    public bool HasRtf { get; set; }
    public bool HasCsv { get; set; }
    public bool HasImage { get; set; }
    public string Summary { get; set; } = "";
}

public sealed class ClipboardInlinePullPayload
{
    public long Sequence { get; set; }
    public string RequesterMachine { get; set; } = "";
}

public sealed class ClipboardInlineCompletePayload
{
    public long Sequence { get; set; }
    public long TotalBytes { get; set; }
}

public sealed class FileOfferPayload
{
    public Guid TransferId { get; set; }
    public string FileName { get; set; } = "";
    public long TotalBytes { get; set; }
    public long Sequence { get; set; }
    public int FileIndex { get; set; }
    public int FileCount { get; set; }
    /// <summary>直接传输：对端绝对目录；空则写入收件箱（剪贴板粘贴模式）。</summary>
    public string? TargetDirectory { get; set; }
    /// <summary>相对路径（含文件名），用于保留文件夹结构。</summary>
    public string? RelativePath { get; set; }
    /// <summary>是否直接落到指定目录（不进粘贴批处理）。</summary>
    public bool DirectToPath { get; set; }
    /// <summary>传输列表分组键（文件夹名）；空=独立文件一行。</summary>
    public string? GroupKey { get; set; }
    /// <summary>组内序号（0 起）。</summary>
    public int GroupIndex { get; set; }
    /// <summary>组内文件总数；&gt;1 时列表合并为一行并显示 1/N。</summary>
    public int GroupCount { get; set; }
    /// <summary>续传键。旧端忽略。</summary>
    public string? TransferKey { get; set; }
    /// <summary>允许从对端已落盘位置继续。</summary>
    public bool Resume { get; set; }
    public long SourceSize { get; set; }
    public long SourceWriteUtc { get; set; }
    /// <summary>源文件 SHA-256（小写 hex）。旧端忽略；有值时接收端按内容跳过/验收。</summary>
    public string? Sha256 { get; set; }
}

public sealed class RemoteFoldersPayload
{
    public string Desktop { get; set; } = "";
    public string Documents { get; set; } = "";
    public string Downloads { get; set; } = "";
    public string Inbox { get; set; } = "";
    public string MachineName { get; set; } = "";
}

public sealed class FileChunkPayload
{
    public Guid TransferId { get; set; }
    public long Offset { get; set; }
    public byte[] Data { get; set; } = [];
}

public sealed class FileControlPayload
{
    public Guid TransferId { get; set; }
    public string? Reason { get; set; }
    /// <summary>接收端已连续落盘的字节。续传时发送端从这里继续。</summary>
    public long ResumeOffset { get; set; }
    /// <summary>已落盘字节，供发送端进度使用。</summary>
    public long BytesWritten { get; set; }
}

/// <summary>任一侧删除传输列表项时通知对端同步清理。</summary>
public sealed class FileTransferRemovePayload
{
    public long Sequence { get; set; }
    /// <summary>文件夹批量键；空表示单文件。</summary>
    public string? GroupKey { get; set; }
    /// <summary>单文件 TransferId（与双方列表项 Id 一致）；文件夹批量为 Empty。</summary>
    public Guid TransferId { get; set; }
    public string? FileName { get; set; }
}

public sealed class SwitchFocusPayload
{
    public string TargetMachine { get; set; } = "";
    public double EntryX { get; set; }
    public double EntryY { get; set; }
}

public sealed class LayoutSyncPayload
{
    public string SourceMachine { get; set; } = "";
    public List<string> MachineSlots { get; set; } = ["", "", "", ""];

    /// <summary>
    /// 每格身份键（<c>dev:{deviceId}</c>），与 <see cref="MachineSlots"/> 等长、同索引。
    /// 同名同 IP 的两台机器靠它各占一格；旧端没有这一项，为空数组时按机器名匹配。
    /// </summary>
    public List<string> MachineSlotDeviceIds { get; set; } = ["", "", "", ""];
    public bool TwoRow { get; set; }
    /// <summary>UTC 毫秒时间戳，用于忽略过期布局。</summary>
    public long Revision { get; set; }
    /// <summary>
    /// 0=<see cref="LayoutSyncModes.Replace"/> 权威替换；
    /// 1=<see cref="LayoutSyncModes.Merge"/> 并集；
    /// 2=<see cref="LayoutSyncModes.MergeReject"/> 合并失败。
    /// </summary>
    public int Mode { get; set; }
}

/// <summary>
/// 远程投影关联在布局电脑之间同步。Endpoints 不再携带连接配置，接收方忽略该字段。
/// </summary>
public sealed class RemoteBindingSyncPayload
{
    public string SourceMachine { get; set; } = "";
    /// <summary>UTC 毫秒；更大者覆盖。</summary>
    public long Revision { get; set; }
    public List<RemoteEndpointSyncItem> Endpoints { get; set; } = [];
    public List<RemoteBindingSyncItem> Bindings { get; set; } = [];
    public Dictionary<string, string> ActiveRemoteByLocalDevice { get; set; } = new();
}

public sealed class RemoteEndpointSyncItem
{
    public string Id { get; set; } = "";
    public int Kind { get; set; }
    public string Address { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>期望对端名（建连提示）；接收方不得据此显示「测试通过」。</summary>
    public string VerifiedPeerName { get; set; } = "";
    /// <summary>已废弃同步：接收方忽略，发送方应置 0。</summary>
    public int State { get; set; }
    /// <summary>已废弃同步：接收方忽略。</summary>
    public int? LastRttMs { get; set; }
}

public sealed class RemoteBindingSyncItem
{
    public string RemoteId { get; set; } = "";
    public string RemoteName { get; set; } = "";
    public string BoundLocalDeviceId { get; set; } = "";
    public string EndpointId { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public int Mode { get; set; }
    public int State { get; set; }
    public int? RttMs { get; set; }
}

/// <summary>高级页「功能 / 行为」跨机同步（不含开机自启、本机快捷键字母、主题语言等）。</summary>
public sealed class BehaviorSyncPayload
{
    public string SourceMachine { get; set; } = "";
    /// <summary>UTC 毫秒时间戳，用于忽略过期设置。</summary>
    public long Revision { get; set; }

    public bool WrapMouse { get; set; }
    public bool ShareClipboard { get; set; } = true;
    public bool TransferFile { get; set; } = true;
    public bool HideMouseAtEdge { get; set; } = true;
    public bool DrawMouseCursor { get; set; } = true;
    public bool SameSubnetOnly { get; set; }
    public bool ShowStatusMessages { get; set; } = true;
    public bool BlockScreenSaver { get; set; } = true;
    public bool MoveMouseRelatively { get; set; }
    public bool BlockMouseAtCorners { get; set; }
    public bool EasyMouse { get; set; } = true;
    /// <summary>
    /// 控制增强服务助手偏好。可空：旧端未发此字段时对端不改本地服务状态。
    /// 各端收到后在本机 Apply（Win 装服务 / Mac·Linux 开 uinput 等）。
    /// </summary>
    public bool? LockScreenInputHelper { get; set; }
    /// <summary>0 无障碍 / 1 双击 / 2 极速 / 3 快捷键。</summary>
    public int EdgeCrossMode { get; set; }
    /// <summary>0=F1–F4 / 1=1–4 / 2=禁用；托盘「切换机器→禁用」需跨机一致。</summary>
    public int SwitchHotkeyMode { get; set; }
    /// <summary>游戏模式：0 自动 / 1 始终暂停穿边 / 2 关闭。可空：旧端未发此字段时保留本地值。</summary>
    public int? GameMode { get; set; }
    /// <summary>游戏肯定名单（小写、无 .exe）。可空：旧端未发时保留本地名单。</summary>
    public List<string>? GameModeAllowList { get; set; }
    /// <summary>游戏否定名单。可空：旧端未发时保留本地名单。</summary>
    public List<string>? GameModeDenyList { get; set; }
}

public sealed class CursorOwnerPayload
{
    /// <summary>当前操作/应显示光标的机器名。</summary>
    public string OwnerMachine { get; set; } = "";
}

/// <summary>请对端锁屏；可选同时息屏。旧端无 Payload / 忽略未知字段。</summary>
public sealed class LockScreenPayload
{
    public bool TurnOffDisplay { get; set; }
}

/// <summary>请对端在登录/锁屏界面注入密码并回车解锁。</summary>
public sealed class UnlockScreenPayload
{
    public string Password { get; set; } = "";
}

/// <summary>本机锁屏/解锁状态（供「全部解锁」跳过已解锁电脑）。</summary>
public sealed class ScreenLockStatePayload
{
    public string MachineName { get; set; } = "";
    public bool Locked { get; set; }
}

/// <summary>
/// 本机使用状态心跳：空闲时长 + 锁屏。接收方用**本机**阈值判定是否「在用途」，
/// 因此阈值本身不参与同步。旧端忽略未知类型即可。
/// </summary>
public sealed class ActivityStatePayload
{
    public string MachineName { get; set; } = "";

    /// <summary>距最近一次真实用户输入的秒数（已滤掉本应用自身的抑制噪声）。</summary>
    public int IdleSeconds { get; set; }

    public bool Locked { get; set; }
}

/// <summary>布局内同步安全密钥（TCP 已连接；UDP 给密钥不同尚未握手成功的实例）。</summary>
public sealed class SecurityKeySyncPayload
{
    /// <summary>UDP 包判别；TCP JSON 可省略。</summary>
    public string? Kind { get; set; }
    public string SourceMachine { get; set; } = "";
    public string SecurityKey { get; set; } = "";
    /// <summary>UTC 毫秒时间戳，忽略过期推送。</summary>
    public long Revision { get; set; }
    /// <summary>发送方当前电脑布局槽位（接收方校验是否同布局）。</summary>
    public List<string> LayoutSlots { get; set; } = [];
    /// <summary>UDP 可选：发送方宣告 IP。</summary>
    public string? Ip { get; set; }
    /// <summary>UDP 可选：发送方 TCP 端口。</summary>
    public int TcpPort { get; set; }
}

/// <summary>出站 TCP 失败时，请对端主动连回本机（发现口 UDP）。</summary>
public sealed class DialRequestPayload
{
    public string? Kind { get; set; }
    public string SourceMachine { get; set; } = "";
    public string? Ip { get; set; }
    public int TcpPort { get; set; }
}

public sealed class ScreenExtendOfferPayload
{
    public string SessionId { get; set; } = "";
    public int PreferredWidth { get; set; } = 1920;
    public int PreferredHeight { get; set; } = 1080;
    public int Fps { get; set; } = 12;
    /// <summary>JPEG 画质 0=原画 / 1–100；旧端缺省 0 按采集端默认。</summary>
    public int JpegQuality { get; set; }
    /// <summary>为 true 时主机静音，把正在播放的声音送到从机播放。旧端忽略。</summary>
    public bool AudioSync { get; set; }
    /// <summary>为 true 时从机全屏播放器内键鼠可回控主机采集区。旧端忽略。</summary>
    public bool RemoteControl { get; set; }
    /// <summary>裁掉画面四周黑边。旧端忽略。</summary>
    public bool CropBlackBars { get; set; }
    /// <summary>主机可发送的视频编码（位标志，见 <see cref="ScreenExtendVideoCodecFlags"/>）。旧端缺省 0 视为仅 JPEG。</summary>
    public int VideoCodecs { get; set; }
    /// <summary>
    /// 最终画面接收端。非空且与直连对端不同时，表示收 Offer 的一方作透明中继，再投到该机。
    /// 旧端忽略（按普通从机 Accept，中继不会建立）。
    /// </summary>
    public string? FinalSinkPeer { get; set; }
    /// <summary>
    /// 原始投影主机名。中继向最终从机转发 Offer 时填写上游 Host；从机设备列表用此名显示「投影中」。
    /// 旧端忽略。
    /// </summary>
    public string? SourceHostPeer { get; set; }
}

/// <summary>
/// 投影回控输入。Kind：0 移动，1 按键（鼠标），2 滚轮，3 键盘。
/// Nx/Ny 相对播放器画面内容区 0..1。
/// </summary>
public sealed class ScreenExtendInputPayload
{
    public const int KindMove = 0;
    public const int KindButton = 1;
    public const int KindWheel = 2;
    public const int KindKey = 3;

    public string SessionId { get; set; } = "";
    public int Kind { get; set; }
    public double Nx { get; set; }
    public double Ny { get; set; }
    public int Button { get; set; }
    public bool Down { get; set; }
    public int Delta { get; set; }
    public bool Horizontal { get; set; }
    public ushort VirtualKey { get; set; }
    public bool Extended { get; set; }
    public string? Text { get; set; }
}

/// <summary>
/// 投影回控专用剪贴板：PackedInline = <c>ClipboardInlineData.Pack()</c> 的 Base64。
/// FromSink=true：播放器→主机（粘贴到被控端）；false：主机→播放器（回控复制后同步到本机）。
/// </summary>
public sealed class ScreenExtendClipboardPayload
{
    public string SessionId { get; set; } = "";
    public bool FromSink { get; set; }
    public string? PackedInlineBase64 { get; set; }
}

/// <summary>主机浏览器投影开关，供中继节点代为提供网页入口。旧端忽略。</summary>
public sealed class BrowserProjectionAnnouncePayload
{
    public bool Active { get; set; }
    public int Port { get; set; }
    public string? DeviceId { get; set; }
    public string? MachineName { get; set; }
    public List<string>? LanUrls { get; set; }
}

public sealed class BrowserProjectionSubscribePayload
{
    public bool Active { get; set; }
}

public sealed class BrowserProjectionAuthPayload
{
    public string RequestId { get; set; } = "";
    public string? Password { get; set; }
}

public sealed class BrowserProjectionAuthResultPayload
{
    public string RequestId { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Token { get; set; }
}

public sealed class BrowserProjectionClipboardPayload
{
    public string? Text { get; set; }
}

/// <summary>浏览器投影控制通道：网页与主机之间的 JSON 原文。旧端忽略。</summary>
public sealed class BrowserProjectionControlPayload
{
    public string? Json { get; set; }
}

public sealed class ScreenExtendAcceptPayload
{
    public string SessionId { get; set; } = "";
    public int SinkWidth { get; set; }
    public int SinkHeight { get; set; }
    /// <summary>从机主屏缩放百分比（100=100%）；旧端缺省 0 表示未知。</summary>
    public int SinkScalePercent { get; set; }
    /// <summary>从机可解码的视频编码（位标志）。旧端缺省 0 视为仅 JPEG。</summary>
    public int VideoCodecs { get; set; }
}

/// <summary>投影帧编码。协议 int 值写入 v3 帧头。</summary>
public enum ScreenExtendVideoCodec
{
    Jpeg = 0,
    H264 = 1
}

/// <summary>Offer/Accept 协商用编码能力位。</summary>
[Flags]
public enum ScreenExtendVideoCodecFlags
{
    None = 0,
    Jpeg = 1,
    H264 = 2
}

/// <summary>对端主屏显示信息（投影弹窗默认值 / 扩展副屏对齐）。</summary>
public sealed class DisplayInfoPayload
{
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>100 / 125 / 150 / 175 / 200 …</summary>
    public int ScalePercent { get; set; } = 100;
    public int RefreshHz { get; set; } = 60;
}

public sealed class ScreenExtendRejectPayload
{
    public string SessionId { get; set; } = "";
    public string Reason { get; set; } = "";
}

/// <summary>穿边拖放时，源端一项的大小和日期，供对端「比较两个文件的信息」。</summary>
public sealed class EdgeDragItemInfo
{
    public string Name { get; set; } = "";
    public long Size { get; set; } = -1;
    public long LastWriteUtcTicks { get; set; }
    public bool IsDirectory { get; set; }
}

public sealed class EdgeDragQueryPayload
{
    public string SessionId { get; set; } = "";
    /// <summary>源端顶层文件名和文件夹名，供对端检查同名。</summary>
    public string[] Names { get; set; } = [];
    /// <summary>源端所在文件夹名，弹窗「从 xxx 复制到」用。</summary>
    public string SourceFolder { get; set; } = "";
    /// <summary>与 Names 对应的大小/日期；旧端可为空。</summary>
    public EdgeDragItemInfo[] Items { get; set; } = [];
}

public sealed class EdgeDragPlacePayload
{
    public string SessionId { get; set; } = "";
    /// <summary>接收端上的绝对目录。空表示放不了。</summary>
    public string Directory { get; set; } = "";
    /// <summary>0 直接传，1 替换同名，2 跳过同名，3 取消。</summary>
    public int Action { get; set; }
    /// <summary>Action 为跳过时，这些顶层名称不传。</summary>
    public string[] SkipNames { get; set; } = [];
}

/// <summary>拖拽经过某台机器时，让那台画出跟手的文件提示。</summary>
public sealed class EdgeDragHoverPayload
{
    public string SessionId { get; set; } = "";
    /// <summary>false：收起这台机器上的提示。</summary>
    public bool Active { get; set; }
    /// <summary>源端选中的文件和文件夹个数。</summary>
    public int Count { get; set; }
    /// <summary>展示用名称，不含路径。</summary>
    public string[] Names { get; set; } = [];
}

/// <summary>控制端从被控机器拖出文件时，请源端交出路径并把提示跟到 HoverPeer。</summary>
public sealed class EdgeDragPullPayload
{
    /// <summary>光标即将进入的机器；空表示控制端本机。</summary>
    public string HoverPeer { get; set; } = "";
}

/// <summary>源端是否已经开始一次被控拖出。</summary>
public sealed class EdgeDragOfferPayload
{
    public bool Ok { get; set; }
    public string SessionId { get; set; } = "";
    public int Count { get; set; }
    public string[] Names { get; set; } = [];
}

/// <summary>控制端松手：源端按当前悬停目标询问放下；Cancel 则整次取消。</summary>
public sealed class EdgeDragReleasePayload
{
    public bool Cancel { get; set; }
    /// <summary>松手时光标所在机器；空则沿用源端当前悬停目标。</summary>
    public string HoverPeer { get; set; } = "";
}

/// <summary>被控拖出后光标又穿到另一台：源端把跟手提示改到 HoverPeer。</summary>
public sealed class EdgeDragRetargetPayload
{
    /// <summary>光标当前所在机器；空表示控制端本机。</summary>
    public string HoverPeer { get; set; } = "";
}

public sealed class ScreenExtendStopPayload
{
    public string SessionId { get; set; } = "";
    public string Reason { get; set; } = "";
}

/// <summary>
/// 请对端成为投影 Host：把对端画面推到 <see cref="SinkPeer"/>（空=回推请求方）。
/// <see cref="Stop"/> 为 true 时表示请对端结束当前 Host 会话。
/// </summary>
public sealed class ScreenExtendHostRequestPayload
{
    public string RequestId { get; set; } = "";
    /// <summary>画面接收端机器名；空则回推给请求方。</summary>
    public string SinkPeer { get; set; } = "";
    /// <summary>
    /// 可选媒体中继机（通常为请求方/操作机）。Sink 与 Host 未直连时经此机转发。
    /// 空=直连 Sink。旧端忽略。
    /// </summary>
    public string? RelayPeer { get; set; }
    public int PreferredWidth { get; set; } = 1920;
    public int PreferredHeight { get; set; } = 1080;
    public int Fps { get; set; } = 12;
    /// <summary>JPEG 画质 0=原画 / 1–100；旧端缺省 0 按采集端默认。</summary>
    public int JpegQuality { get; set; }
    public bool AudioSync { get; set; }
    public bool RemoteControl { get; set; } = true;
    /// <summary>裁掉画面四周黑边。旧端忽略。</summary>
    public bool CropBlackBars { get; set; }
    /// <summary>
    /// Host 源机显示隐私全屏壁纸（不进捕获）；会话结束锁屏。旧端忽略。
    /// </summary>
    public bool PrivacyHostShield { get; set; }
    /// <summary>隐私屏保外观：0=风景图 1=深黑；旧端缺省 0。</summary>
    public int PrivacyHostShieldStyle { get; set; }
    /// <summary>true：结束 Host；false：开始向 Sink 推流。</summary>
    public bool Stop { get; set; }
}

public sealed class ScreenExtendHostRequestResultPayload
{
    public string RequestId { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
}

/// <summary>投影热更字段位标志：哪些属性在本次 Update 中有效。</summary>
[Flags]
public enum ScreenExtendSettingsFlags
{
    None = 0,
    Size = 1,
    Fps = 2,
    JpegQuality = 4,
    CropBlackBars = 8,
    AudioSync = 16,
    RemoteControl = 32,
    /// <summary>Host 源机隐私屏保开关。旧端忽略。</summary>
    PrivacyHostShield = 64
}

/// <summary>投影功能申请类型。</summary>
public static class ScreenExtendFeatureKind
{
    public const int AudioSync = 1;
    public const int RemoteControl = 2;
}

/// <summary>Sink→Host（或本机应用后广播）：中途改画面/已授权功能，不断开会话。</summary>
public sealed class ScreenExtendSettingsUpdatePayload
{
    public string SessionId { get; set; } = "";
    /// <summary>见 <see cref="ScreenExtendSettingsFlags"/>。</summary>
    public int Flags { get; set; }
    public int PreferredWidth { get; set; }
    public int PreferredHeight { get; set; }
    public int Fps { get; set; }
    public int JpegQuality { get; set; }
    public bool CropBlackBars { get; set; }
    public bool AudioSync { get; set; }
    public bool RemoteControl { get; set; }
    /// <summary>Host 源机隐私屏保。旧端忽略。</summary>
    public bool PrivacyHostShield { get; set; }
}

public sealed class ScreenExtendSettingsAckPayload
{
    public string SessionId { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
}

/// <summary>Sink→Host：申请开启同步声音或远程控制。</summary>
public sealed class ScreenExtendFeatureRequestPayload
{
    public string RequestId { get; set; } = "";
    public string SessionId { get; set; } = "";
    /// <summary>见 <see cref="ScreenExtendFeatureKind"/>。</summary>
    public int Feature { get; set; }
    /// <summary>可选展示文案。</summary>
    public string Message { get; set; } = "";
}

public sealed class ScreenExtendFeatureResponsePayload
{
    public string RequestId { get; set; } = "";
    public string SessionId { get; set; } = "";
    public int Feature { get; set; }
    public bool Accepted { get; set; }
    public string? Reason { get; set; }
}

/// <summary>Host→Sink：当前会话画面与功能状态。</summary>
public sealed class ScreenExtendSessionStatePayload
{
    public string SessionId { get; set; } = "";
    public int PreferredWidth { get; set; }
    public int PreferredHeight { get; set; }
    public int Fps { get; set; }
    public int JpegQuality { get; set; }
    public bool CropBlackBars { get; set; }
    public bool AudioSync { get; set; }
    public bool RemoteControl { get; set; }
    /// <summary>true 表示 Host 已授权声音，Sink 可直接开关而无需再申请。</summary>
    public bool AudioSyncAllowed { get; set; }
    /// <summary>true 表示 Host 已授权远程控制，Sink 可直接开关而无需再申请。</summary>
    public bool RemoteControlAllowed { get; set; }
    /// <summary>Host 源机隐私屏保是否开启。旧端缺省 false。</summary>
    public bool PrivacyHostShield { get; set; }
    /// <summary>Host 本机 CPU 占用率（0–100）；旧端不填 = -1（未知）。</summary>
    public double CpuPercent { get; set; } = -1;
    /// <summary>Host 本机内存占用率（0–100）；旧端不填 = -1（未知）。</summary>
    public double MemPercent { get; set; } = -1;
    /// <summary>Host 本机 GPU 占用率（0–100）；旧端不填或无计数器 = -1（未知）。</summary>
    public double GpuPercent { get; set; } = -1;
}

/// <summary>
/// ScreenExtendFrame 二进制：
/// v3：16 字节 SessionId + int32 W + int32 H + int32 Seq + int64 CapturedUnixMs + int32 Codec + 载荷；
/// v2：头 36 字节后直接 JPEG（无 Codec）；
/// v1（旧）：无 CapturedUnixMs，头 28 字节。
/// </summary>
public static class ScreenExtendFrameCodec
{
    public const int HeaderSizeV3 = 40;
    public const int HeaderSize = 36;
    public const int LegacyHeaderSize = 28;

    public static byte[] Encode(Guid sessionId, int width, int height, int seq, ReadOnlySpan<byte> jpeg,
        long capturedUnixMs = 0)
        => Encode(sessionId, width, height, seq, jpeg, capturedUnixMs, ScreenExtendVideoCodec.Jpeg);

    public static byte[] Encode(Guid sessionId, int width, int height, int seq, ReadOnlySpan<byte> payload,
        long capturedUnixMs, ScreenExtendVideoCodec codec)
    {
        if (capturedUnixMs <= 0)
            capturedUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // JPEG 保持 v2 头，兼容旧从机；H.264 用 v3。
        if (codec == ScreenExtendVideoCodec.Jpeg)
        {
            var buf = new byte[HeaderSize + payload.Length];
            sessionId.TryWriteBytes(buf.AsSpan(0, 16));
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(16, 4), width);
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(20, 4), height);
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(24, 4), seq);
            BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(28, 8), capturedUnixMs);
            payload.CopyTo(buf.AsSpan(HeaderSize));
            return buf;
        }

        var v3 = new byte[HeaderSizeV3 + payload.Length];
        sessionId.TryWriteBytes(v3.AsSpan(0, 16));
        BinaryPrimitives.WriteInt32LittleEndian(v3.AsSpan(16, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(v3.AsSpan(20, 4), height);
        BinaryPrimitives.WriteInt32LittleEndian(v3.AsSpan(24, 4), seq);
        BinaryPrimitives.WriteInt64LittleEndian(v3.AsSpan(28, 8), capturedUnixMs);
        BinaryPrimitives.WriteInt32LittleEndian(v3.AsSpan(36, 4), (int)codec);
        payload.CopyTo(v3.AsSpan(HeaderSizeV3));
        return v3;
    }

    public static bool TryDecode(ReadOnlySpan<byte> payload,
        out Guid sessionId, out int width, out int height, out int seq, out ReadOnlySpan<byte> jpeg)
        => TryDecode(payload, out sessionId, out width, out height, out seq, out _, out jpeg, out _);

    public static bool TryDecode(ReadOnlySpan<byte> payload,
        out Guid sessionId, out int width, out int height, out int seq, out long capturedUnixMs,
        out ReadOnlySpan<byte> jpeg)
        => TryDecode(payload, out sessionId, out width, out height, out seq, out capturedUnixMs, out jpeg,
            out _);

    public static bool TryDecode(ReadOnlySpan<byte> payload,
        out Guid sessionId, out int width, out int height, out int seq, out long capturedUnixMs,
        out ReadOnlySpan<byte> body, out ScreenExtendVideoCodec codec)
    {
        sessionId = default;
        width = height = seq = 0;
        capturedUnixMs = 0;
        body = default;
        codec = ScreenExtendVideoCodec.Jpeg;
        if (payload.Length < LegacyHeaderSize) return false;
        sessionId = new Guid(payload[..16]);
        width = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(16, 4));
        height = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(20, 4));
        seq = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(24, 4));

        // v3：offset 40 起是载荷；Codec 在 36。H.264 Annex-B 以 00 00 00 01 / 00 00 01 开头。
        if (payload.Length >= HeaderSizeV3 + 1)
        {
            var codecVal = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(36, 4));
            if (codecVal == (int)ScreenExtendVideoCodec.H264
                && IsAnnexBStart(payload[HeaderSizeV3..]))
            {
                capturedUnixMs = BinaryPrimitives.ReadInt64LittleEndian(payload.Slice(28, 8));
                if (capturedUnixMs < 0) capturedUnixMs = 0;
                body = payload[HeaderSizeV3..];
                codec = ScreenExtendVideoCodec.H264;
                return true;
            }
        }

        // 优先认 v2：offset 36 起是 JPEG SOI（时间戳低字节偶发 FF D8，不能只看 offset 28）。
        if (payload.Length >= HeaderSize + 2
            && payload[HeaderSize] == 0xFF
            && payload[HeaderSize + 1] == 0xD8)
        {
            capturedUnixMs = BinaryPrimitives.ReadInt64LittleEndian(payload.Slice(28, 8));
            if (capturedUnixMs < 0) capturedUnixMs = 0;
            body = payload[HeaderSize..];
            return true;
        }

        // v1 旧头：offset 28 起即 JPEG。
        if (payload.Length >= LegacyHeaderSize + 2
            && payload[LegacyHeaderSize] == 0xFF
            && payload[LegacyHeaderSize + 1] == 0xD8)
        {
            body = payload[LegacyHeaderSize..];
            return true;
        }

        if (payload.Length < HeaderSize) return false;
        capturedUnixMs = BinaryPrimitives.ReadInt64LittleEndian(payload.Slice(28, 8));
        if (capturedUnixMs < 0) capturedUnixMs = 0;
        body = payload[HeaderSize..];
        return true;
    }

    private static bool IsAnnexBStart(ReadOnlySpan<byte> data)
        => data.Length >= 4
           && ((data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 1)
               || (data[0] == 0 && data[1] == 0 && data[2] == 1));

    /// <summary>Annex-B 里是否含 SPS 或 IDR。从机解码器要先拿到关键帧才能解后续 P 帧。</summary>
    public static bool IsH264KeyAccessUnit(ReadOnlySpan<byte> annexB)
    {
        for (var i = 0; i + 3 < annexB.Length; i++)
        {
            var sc = 0;
            if (annexB[i] == 0 && annexB[i + 1] == 0 && annexB[i + 2] == 1)
                sc = 3;
            else if (i + 4 < annexB.Length
                     && annexB[i] == 0 && annexB[i + 1] == 0 && annexB[i + 2] == 0 && annexB[i + 3] == 1)
                sc = 4;
            if (sc == 0) continue;
            var nal = annexB[i + sc] & 0x1F;
            if (nal is 5 or 7) return true;
            i += sc;
        }

        return false;
    }

    /// <summary>
    /// 发送槽里还没写出的 H.264 关键帧，不能被后到的 P 帧覆盖。
    /// 60 帧时采集循环经常在发送循环写出前就交出下一帧；关键帧一旦被盖掉，从机解码器起不来。
    /// </summary>
    public static bool ShouldKeepUnsentH264KeyFrame(ReadOnlySpan<byte> pendingPayload,
        ReadOnlySpan<byte> incomingPayload)
    {
        if (!TryDecode(pendingPayload, out _, out _, out _, out _, out _, out var pendingBody, out var pendingCodec)
            || pendingCodec != ScreenExtendVideoCodec.H264
            || !IsH264KeyAccessUnit(pendingBody))
            return false;

        if (!TryDecode(incomingPayload, out _, out _, out _, out _, out _, out var incomingBody, out var incomingCodec)
            || incomingCodec != ScreenExtendVideoCodec.H264)
            return false;

        return !IsH264KeyAccessUnit(incomingBody);
    }
}

/// <summary>
/// ScreenExtendAudio 二进制：16 字节 SessionId + int32 采样率 + int16 声道 + int16 保留 + int32 序号 + PCM s16le。
/// 保留字段为 <see cref="TimedFlag"/> 时，序号后追加 int64 采集 UTC 毫秒，头长 <see cref="TimedHeaderSize"/>。
/// 旧端按 28 字节头把后续字节当 PCM，因此带时间戳的包只发到已宣告 <see cref="PeerCaps.AudioChannel"/> 的对端。
/// </summary>
public static class ScreenExtendAudioCodec
{
    public const int HeaderSize = 28;
    public const int TimedHeaderSize = 36;
    public const short TimedFlag = 1;

    public static byte[] Encode(Guid sessionId, int sampleRate, int channels, int seq, ReadOnlySpan<byte> pcm)
        => Encode(sessionId, sampleRate, channels, seq, pcm, capturedUnixMs: 0);

    public static byte[] Encode(Guid sessionId, int sampleRate, int channels, int seq, ReadOnlySpan<byte> pcm,
        long capturedUnixMs)
    {
        var timed = capturedUnixMs > 0;
        var header = timed ? TimedHeaderSize : HeaderSize;
        var buf = new byte[header + pcm.Length];
        sessionId.TryWriteBytes(buf.AsSpan(0, 16));
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(16, 4), sampleRate);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(20, 2), (short)channels);
        if (timed)
            BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(22, 2), TimedFlag);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(24, 4), seq);
        if (timed)
            BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(28, 8), capturedUnixMs);
        pcm.CopyTo(buf.AsSpan(header));
        return buf;
    }

    public static bool TryDecode(ReadOnlySpan<byte> payload,
        out Guid sessionId, out int sampleRate, out int channels, out int seq, out ReadOnlySpan<byte> pcm)
        => TryDecode(payload, out sessionId, out sampleRate, out channels, out seq, out pcm, out _);

    public static bool TryDecode(ReadOnlySpan<byte> payload,
        out Guid sessionId, out int sampleRate, out int channels, out int seq, out ReadOnlySpan<byte> pcm,
        out long capturedUnixMs)
    {
        sessionId = default;
        sampleRate = channels = seq = 0;
        pcm = default;
        capturedUnixMs = 0;
        if (payload.Length < HeaderSize) return false;
        sessionId = new Guid(payload[..16]);
        sampleRate = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(16, 4));
        channels = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(20, 2));
        var reserved = BinaryPrimitives.ReadInt16LittleEndian(payload.Slice(22, 2));
        seq = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(24, 4));
        if (reserved == TimedFlag)
        {
            if (payload.Length < TimedHeaderSize) return false;
            capturedUnixMs = BinaryPrimitives.ReadInt64LittleEndian(payload.Slice(28, 8));
            if (capturedUnixMs < 0) capturedUnixMs = 0;
            pcm = payload[TimedHeaderSize..];
        }
        else
        {
            pcm = payload[HeaderSize..];
        }

        return sampleRate > 0 && channels is > 0 and <= 8;
    }

    /// <summary>
    /// 丢掉重复或回退的序号。Host 重开会话后序号从 1 再起，回退幅度很大时当作新流。
    /// </summary>
    public static bool IsStaleOrDuplicate(int lastSeq, int seq)
    {
        if (seq <= 0 || lastSeq <= 0) return false;
        if (seq > lastSeq) return false;
        return lastSeq - seq < 10_000;
    }
}

public static class Utf8
{
    public static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
    public static string String(ReadOnlySpan<byte> b) => Encoding.UTF8.GetString(b);
}
