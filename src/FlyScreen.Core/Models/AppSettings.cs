using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlyScreen.Models;

public sealed class AppSettings
{
    /// <summary>安全密钥。禁止在属性初始化时生成：反序列化缺字段或读盘失败时会悄悄换成新密钥。</summary>
    public string SecurityKey { get; set; } = "";
    /// <summary>中转边缘 WebSocket 注册用的稳定设备 Id（首次连接时生成并持久化）。</summary>
    public string RelayDeviceId { get; set; } = "";
    /// <summary>
    /// 本机物理/无线网卡 Id → 广播域世代 LanEpochId（随机 GUID，经 UDP 宣告；勿用网段数字）。
    /// </summary>
    public Dictionary<string, string> LanEpochByNicId { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> MachineSlots { get; set; } = ["", "", "", ""];
    /// <summary>
    /// 布局槽位身份（PeerId：<c>dev:{deviceId}</c>，旧配置留空 → 按机器名）。
    /// 与 <see cref="MachineSlots"/> 等长：同名同 IP 的两台机器靠它各占一格，显示名仍然可以相同。
    /// </summary>
    public List<string> MachineSlotIds { get; set; } = ["", "", "", ""];
    public bool TwoRow { get; set; }
    /// <summary>最近一次布局修订（UTC 毫秒），用于跨机同步去重。</summary>
    public long LayoutRevision { get; set; }
    /// <summary>最近一次功能/行为修订（UTC 毫秒），用于跨机同步去重。</summary>
    public long BehaviorRevision { get; set; }
    /// <summary>最近一次远程绑定/连接配置修订（UTC 毫秒），布局电脑之间同步去重。</summary>
    public long RemoteBindingRevision { get; set; }
    public bool WrapMouse { get; set; }
    public bool ShareClipboard { get; set; } = true;
    public bool TransferFile { get; set; } = true;
    /// <summary>
    /// 隐藏光标：启用时同一时刻仅活动电脑显示光标，其余隐藏；
    /// 关闭时非活动电脑光标居中可见（仍钉中采集位移）。属性名历史兼容。
    /// </summary>
    public bool HideMouseAtEdge { get; set; } = true;
    public bool DrawMouseCursor { get; set; } = true;
    public bool SameSubnetOnly { get; set; }
    /// <summary>
    /// 有存活对端时，组内至少一台「在用途」则全组阻止屏保/息屏。
    /// 未开启时仍阻止空闲睡眠/休眠（保证可远程唤醒）。
    /// </summary>
    public bool BlockScreenSaver { get; set; } = true;
    /// <summary>
    /// 「在用途」判定：本机（及对端自报）空闲超过该秒数视为已离开。
    /// 本机项，不参与 BehaviorSync：推送的是原始空闲秒数，各机用自己阈值判定。
    /// </summary>
    public int IdleActiveSeconds { get; set; } = FlyScreen.Services.Idle.IdleBlockPolicy.DefaultActiveIdleSeconds;
    /// <summary>
    /// 全组都不在用途时是否完全放行（允许系统锁屏、息屏、睡眠）。
    /// 关闭则退到「只阻止睡眠」，保住连接以便随时远程唤醒。
    /// </summary>
    public bool ReleaseWhenAllIdle { get; set; } = true;
    public bool MoveMouseRelatively { get; set; }
    public bool BlockMouseAtCorners { get; set; }
    public bool ShowStatusMessages { get; set; } = true;
    public bool EasyMouse { get; set; } = true;
    /// <summary>
    /// 手机通知注入（本机项，不参与 BehaviorSync）。
    /// Android：启用且有用户子程序运行时以前台通知保活；无子程序时不占通知。
    /// iOS：有子程序时发本地通知（无 FGS，不能强制保活）。
    /// </summary>
    public bool NotificationInject { get; set; }
    /// <summary>穿边模式：0 无障碍 / 1 双击 / 2 极速 / 3 快捷键（见 <see cref="FlyScreen.Services.Input.EdgeCrossMode"/>）。</summary>
    public int EdgeCrossMode { get; set; }
    /// <summary>
    /// 游戏模式：0 自动识别 / 1 始终暂停穿边 / 2 关闭（见 <see cref="FlyScreen.Services.Input.GameModePolicy"/>）。
    /// 自动档识别到前台游戏时暂停穿边跨屏并摘除键鼠钩子。
    /// </summary>
    public int GameMode { get; set; }
    /// <summary>用户确认过的游戏进程名（小写、无 .exe）：命中即视为游戏，跳过证据确认。</summary>
    public List<string> GameModeAllowList { get; set; } = [];
    /// <summary>用户否定的非游戏进程名：永不进入游戏模式（优先于一切证据）。</summary>
    public List<string> GameModeDenyList { get; set; } = [];
    /// <summary>最近一次投影目标机器名（弹窗默认项；须双向已连接的电脑/大屏）。</summary>
    public string ScreenExtendPeer { get; set; } = "";
    /// <summary>最近一次投影方式：0 仅电脑 / 1 复制 / 2 扩展 / 3 仅第二屏。</summary>
    public int ScreenExtendProjectionMode { get; set; } = 2;
    /// <summary>投影分辨率来源：0 本机主屏 / 1 目标电脑 / 2 自定义。</summary>
    public int ScreenExtendDisplaySource { get; set; }
    public int ScreenExtendWidth { get; set; }
    public int ScreenExtendHeight { get; set; }
    /// <summary>投影缩放百分比；0 表示跟随来源自动。</summary>
    public int ScreenExtendScalePercent { get; set; }
    /// <summary>上次投影帧率；0 表示尚未选择，弹窗用默认档。</summary>
    public int ScreenExtendFps { get; set; }
    /// <summary>上次 JPEG 画质档：0=原画；默认 70=标准（尚未改过时）。</summary>
    public int ScreenExtendJpegQuality { get; set; } = 70;
    /// <summary>上次是否开启声音同步。</summary>
    public bool ScreenExtendAudioSync { get; set; }
    /// <summary>上次是否开启投影远程控制（从机播放器回控主机）。</summary>
    public bool ScreenExtendRemoteControl { get; set; }
    /// <summary>上次是否开启去黑边。</summary>
    public bool ScreenExtendCropBlackBars { get; set; }
    /// <summary>浏览器投影是否同时开 Cloudflare 快速隧道外网入口。默认关，避免密码页直接挂到公网。</summary>
    public bool BrowserProjectionCloudflareWan { get; set; }
    /// <summary>外网入口可选邮箱限制，对应 cloudflared --allowed-mail。空则仅靠安全密码。</summary>
    public string BrowserProjectionCloudflareMail { get; set; } = "";
    /// <summary>
    /// 上次采集屏键：primary / monitor:… / bounds:… / virtual-new；空=按模式默认。
    /// 仅本机记忆，不进 BehaviorSync。
    /// </summary>
    public string ScreenExtendCaptureMonitor { get; set; } = "";
    /// <summary>
    /// 设备管理请对端投影时：是否经本机作媒体中继（Host 与 Sink 未直连时）。
    /// </summary>
    public bool ProjectionOperatorRelay { get; set; }
    /// <summary>
    /// 设备管理请对端投影时：是否在 Host 源机启用隐私屏保（本机记忆，不进 BehaviorSync）。
    /// </summary>
    public bool ProjectionPrivacyHostShield { get; set; }
    /// <summary>
    /// 隐私屏保外观：0=风景图 1=深黑（见 <c>PrivacyHostShieldStyles</c>；本机记忆）。
    /// </summary>
    public int ProjectionPrivacyHostShieldStyle { get; set; }
    /// <summary>
    /// 镜像：MTT/VDD 是否由本程序环境修复安装（权威标记见 Windows 侧 mtt-vdd-installed-by-app.flag）。
    /// </summary>
    public bool MttVddInstalledByApp { get; set; }
    /// <summary>开机自动启动并连接（写入当前用户启动项）。</summary>
    public bool AutoStart { get; set; }
    /// <summary>
    /// 控制增强服务助手偏好（经 BehaviorSync 同步；各端在本机 Apply 安装/启用）。
    /// 开启后允许对端在本机锁屏/登录界面与 UAC 安全桌面继续键鼠注入。
    /// 默认开启。
    /// </summary>
    public bool LockScreenInputHelper { get; set; } = true;
    /// <summary>
    /// 托盘锁屏时是否同时息屏（本机偏好，不参与 BehaviorSync；单机/全部锁屏共用）。
    /// </summary>
    public bool LockTurnOffDisplay { get; set; }
    /// <summary>启动时静默检查更新（GitHub，失败改用 Gitee）。</summary>
    public bool CheckUpdatesOnStartup { get; set; } = true;
    /// <summary>界面主题：Light / Dark / Custom（可扩展注册）。</summary>
    public string UiTheme { get; set; } = "Light";
    /// <summary>
    /// 主界面背景图路径（相对路径如 <c>Ui/Wallpaper/wallpaper.jpg</c>，相对安装目录或 AppData）。
    /// 导入优先写安装目录，无权限则回退 AppData。仅自定义主题生效；清除会删两边副本。
    /// </summary>
    public string UiWallpaperPath { get; set; } = "";
    /// <summary>
    /// 用户在自定义主题下点过「清除」：保持无图，直到再选图或重新切入自定义主题（将恢复默认图）。
    /// </summary>
    public bool UiWallpaperCleared { get; set; }
    /// <summary>界面语言文化代码，默认 zh-CN。</summary>
    public string UiLanguage { get; set; } = "zh-CN";
    public int TcpPort { get; set; } = 15155;
    public int UdpPort { get; set; } = 15156;
    /// <summary>浏览器投影 HTTP / WebSocket 端口，默认 15157。旧配置缺字段时保持默认。</summary>
    public int BrowserPort { get; set; } = 15157;
    /// <summary>绑定的本地 IPv4；空表示自动选择。</summary>
    public string PreferredLocalIp { get; set; } = "";
    public string PreferredNicId { get; set; } = "";
    /// <summary>对本机发现/握手名的覆盖；空则自动（WSL 会加发行版后缀避免与宿主机撞名）。</summary>
    public string MachineNameOverride { get; set; } = "";
    /// <summary>
    /// 本机是否作为中继节点（本机级开关，与是否配置了服务/远程无关）。
    /// 有已注册的服务行时，用该服务做代注册/中转；没有服务行也允许打开，
    /// 后续接入服务即自动生效。
    /// </summary>
    public bool ActAsRelayNode { get; set; }
    /// <summary>
    /// 本机 WOL 能力已就绪（自检通过或修复成功）：发现包里带上物理网卡 MAC，
    /// 其他设备才把它标成「可唤醒」。未就绪时宣告为空，对端唤醒置灰。
    /// </summary>
    public bool WolAdvertised { get; set; }
    /// <summary>
    /// 连接配置附加行（远程设备 / 中转服务）。只保存在本机，不随布局同步。
    /// </summary>
    public List<ConnectionEndpoint> ConnectionEndpoints { get; set; } = [];
    /// <summary>
    /// 远程设备绑定池（按 BoundLocalDeviceId 归属本地电脑）。经 <c>RemoteBindingSync</c> 同步到布局电脑。
    /// </summary>
    public List<RemoteBinding> RemoteBindings { get; set; } = [];
    /// <summary>各本地设备当前展示的远程 Id（LocalDeviceId → RemoteId）。</summary>
    public Dictionary<string, string> ActiveRemoteByLocalDevice { get; set; } = new();
    public int SwitchHotkeyMode { get; set; } // 0=F1-F4, 1=1-4, 2=禁用
    /// <summary>禁用前的切换热键模式（0/1），取消禁用时恢复。</summary>
    public int SwitchHotkeyModeBeforeOff { get; set; }
    public string HotkeySettings { get; set; } = "M";
    public string HotkeyLock { get; set; } = "L";
    public string HotkeyReconnect { get; set; } = "R";
    public string HotkeyExit { get; set; } = "Q";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string SettingsPath => FlyScreen.Services.FlyScreenDataPaths.SettingsFile;

    /// <summary>读盘失败时禁止落盘，避免把仍在磁盘上的旧配置覆盖成默认值（含新密钥）。</summary>
    [JsonIgnore]
    public bool PersistBlocked { get; private set; }

    public static AppSettings Load()
    {
        var path = SettingsPath;
        if (!File.Exists(path))
            return CreateFirstInstallSettings();

        if (TryReadSettings(path, out var loaded))
            return RecoverSecurityKey(loaded, path);

        var bak = path + ".bak";
        if (File.Exists(bak) && TryReadSettings(bak, out loaded))
        {
            FlyScreen.Services.AppLog.Warn("设置文件损坏，已从备份恢复");
            return RecoverSecurityKey(loaded, path);
        }

        FlyScreen.Services.AppLog.Error("设置文件无法读取，本次不覆盖磁盘上的原文件，也不重新生成安全密钥");
        var blocked = new AppSettings { PersistBlocked = true };
        blocked.EnsureCollections();
        blocked.EnsureLocalMachineSlot();
        return blocked;
    }

    /// <summary>仅在没有任何设置文件时视为首次安装，生成并落盘安全密钥。</summary>
    private static AppSettings CreateFirstInstallSettings()
    {
        var s = new AppSettings();
        s.SecurityKey = GenerateKey();
        s.EnsureCollections();
        s.EnsureLocalMachineSlot();
        try { s.SaveNow(); } catch { /* 首次落盘失败时内存里仍保留本次密钥 */ }
        return s;
    }

    /// <summary>安全密钥一旦生成就不得为空。空白视为无效，禁止当合法配置使用。</summary>
    public static bool IsUsableSecurityKey(string? key)
        => !string.IsNullOrWhiteSpace(key);

    /// <summary>
    /// 已有设置文件里密钥为空是损坏状态：优先从备份取回原密钥，不得当成首次安装重新生成。
    /// </summary>
    private static AppSettings RecoverSecurityKey(AppSettings loaded, string path)
    {
        if (IsUsableSecurityKey(loaded.SecurityKey))
            return loaded;

        var bak = path + ".bak";
        if (File.Exists(bak)
            && TryReadSettings(bak, out var bakLoaded)
            && IsUsableSecurityKey(bakLoaded.SecurityKey))
        {
            loaded.SecurityKey = bakLoaded.SecurityKey.Trim();
            FlyScreen.Services.AppLog.Warn("设置中的安全密钥为空，已从备份恢复");
            try { loaded.SaveNow(); } catch { /* 恢复落盘失败时内存里仍保留备份密钥 */ }
            return loaded;
        }

        FlyScreen.Services.AppLog.Error("设置中的安全密钥为空，本次不把空密钥写回磁盘");
        return loaded;
    }

    private static bool TryReadPersistedSecurityKey(string path, out string key)
    {
        key = "";
        if (!File.Exists(path) || !TryReadSettings(path, out var loaded))
            return false;
        if (!IsUsableSecurityKey(loaded.SecurityKey))
            return false;
        key = loaded.SecurityKey.Trim();
        return true;
    }

    private static bool TryReadSettings(string path, out AppSettings loaded)
    {
        loaded = null!;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (parsed == null)
                    return false;
                parsed.EnsureCollections();
                parsed.MarkRelayKnownDevicesOfflineUntilSnapshot();
                loaded = parsed;
                return true;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(40);
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>落盘的 KnownDevices.Online 可能是上次在线残留；进房间快照前不得当成当前「服务」。</summary>
    public void MarkRelayKnownDevicesOfflineUntilSnapshot()
    {
        foreach (var ep in ConnectionEndpoints ?? [])
        {
            if (ep.Kind == ConnectionEndpoint.KindRelay)
                ep.MarkAllKnownDevicesOffline();
        }
    }

    /// <summary>反序列化后补齐新增集合，避免旧 JSON 缺字段导致 null。</summary>
    public void EnsureCollections()
    {
        ConnectionEndpoints ??= [];
        // 旧版「作为中继节点」是逐行的，迁移为本机级开关
        if (!ActAsRelayNode && ConnectionEndpoints.Any(e => e is { ActAsRelayNode: true }))
        {
            ActAsRelayNode = true;
            foreach (var e in ConnectionEndpoints) e.ActAsRelayNode = false;
        }
        RemoteBindings ??= [];
        ActiveRemoteByLocalDevice ??= new Dictionary<string, string>();
        MachineSlots ??= ["", "", "", ""];
        MachineSlotIds ??= ["", "", "", ""];
        LanEpochByNicId ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        GameModeAllowList ??= [];
        GameModeDenyList ??= [];
        if (BrowserPort is <= 0 or > 65535)
            BrowserPort = 15157;
    }

    private int _saveSuspend;
    private int _savePending;

    /// <summary>
    /// 批量保存：期间 <see cref="Save"/> 只标脏不落盘，作用域结束一次性写盘。
    /// 用于「应用」这类一次点击会触发多次 Save 的路径，避免 UI 线程反复整份重写。
    /// </summary>
    public IDisposable BeginBatchSave() => new SaveBatch(this);

    private void EndBatchSave()
    {
        if (Interlocked.Decrement(ref _saveSuspend) > 0) return;
        if (Volatile.Read(ref _savePending) != 0) SaveNow();
    }

    private sealed class SaveBatch(AppSettings owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            owner.EndBatchSave();
        }
    }

    public void Save()
    {
        if (Volatile.Read(ref _saveSuspend) > 0)
        {
            Volatile.Write(ref _savePending, 1);
            return;
        }

        SaveNow();
    }

    /// <summary>落盘完成后触发：已落盘的设置即新的差异基线（控件可能直接改设置对象后自行保存）。</summary>
    public event Action<AppSettings>? Saved;

    /// <summary>立即落盘（退出、重启网络等不可延后的路径用）。</summary>
    public void SaveNow()
    {
        Volatile.Write(ref _savePending, 0);
        if (PersistBlocked)
        {
            FlyScreen.Services.AppLog.Warn("设置未成功载入，跳过落盘以免覆盖原配置");
            return;
        }

        if (!IsUsableSecurityKey(SecurityKey))
        {
            if (TryReadPersistedSecurityKey(SettingsPath, out var diskKey)
                || TryReadPersistedSecurityKey(SettingsPath + ".bak", out diskKey))
            {
                SecurityKey = diskKey;
                FlyScreen.Services.AppLog.Warn("内存中的安全密钥为空，已改用磁盘上的原密钥落盘");
            }
            else
            {
                FlyScreen.Services.AppLog.Error("拒绝把空安全密钥写入设置文件");
                return;
            }
        }
        else
        {
            SecurityKey = SecurityKey.Trim();
        }

        var path = SettingsPath;
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(this, JsonOptions);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        try
        {
            if (File.Exists(path))
                File.Copy(path, path + ".bak", overwrite: true);
        }
        catch
        {
            // 备份失败不阻断落盘
        }

        File.Copy(tmp, path, overwrite: true);
        try { File.Delete(tmp); } catch { /* ignore */ }
        try { Saved?.Invoke(this); } catch { /* ignore */ }
    }

    public void EnsureLocalMachineSlot()
    {
        // 应用覆盖名（须在首次解析本机名前）
        FlyScreen.Services.Network.LocalPeerIdentity.SetMachineNameOverride(
            string.IsNullOrWhiteSpace(MachineNameOverride) ? null : MachineNameOverride);

        var local = FlyScreen.Services.Network.LocalPeerIdentity.MachineName;
        while (MachineSlots.Count < 4)
            MachineSlots.Add("");

        // 迁移历史错误本机名（Android 曾把 localhost 写入槽位）
        for (var i = 0; i < MachineSlots.Count; i++)
        {
            var m = MachineSlots[i]?.Trim() ?? "";
            if (FlyScreen.Services.Network.LocalPeerIdentity.IsBogusMachineName(m)
                && !string.Equals(m, local, StringComparison.OrdinalIgnoreCase))
            {
                MachineSlots[i] = local;
            }
        }

        // 只保证本机名在槽位中。绝不能按 Environment.MachineName 清空/改写其它槽：
        // 本机显示名与系统名不同时（/etc/hostname、发行版后缀等），同名槽往往是
        // 局域网里另一台真实机器（例如 WSL 测试时的 Windows 宿主机）。
        if (!MachineSlots.Any(m => string.Equals(m, local, StringComparison.OrdinalIgnoreCase)))
        {
            var empty = MachineSlots.FindIndex(string.IsNullOrWhiteSpace);
            if (empty >= 0)
                MachineSlots[empty] = local;
            else
                MachineSlots[0] = local;
        }

        EnsureSlotIdentity();
    }

    /// <summary>把槽位身份列表补齐到与名字列表等长，并让本机格带上本机设备 Id。</summary>
    /// <returns>身份列是否被改写（含修复串台）。</returns>
    public bool EnsureSlotIdentity()
    {
        var changed = false;
        while (MachineSlotIds.Count < MachineSlots.Count)
        {
            MachineSlotIds.Add("");
            changed = true;
        }

        while (MachineSlotIds.Count > MachineSlots.Count)
        {
            MachineSlotIds.RemoveAt(MachineSlotIds.Count - 1);
            changed = true;
        }

        // 空位上的身份列一律清空：残留的身份会让「看不见的格子」参与判重/建链
        for (var i = 0; i < MachineSlots.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(MachineSlots[i])) continue;
            if (string.IsNullOrEmpty(MachineSlotIds[i])) continue;
            MachineSlotIds[i] = "";
            changed = true;
        }

        var local = FlyScreen.Services.Network.LocalPeerIdentity.MachineName;
        var localId = ResolveLocalDeviceId();
        var localKey = localId.Length > 0
            ? FlyScreen.Services.Network.PeerId.For(localId, local)
            : "";

        if (localKey.Length > 0)
        {
            for (var i = 0; i < MachineSlots.Count; i++)
            {
                if (!string.Equals((MachineSlots[i] ?? "").Trim(), local, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.Equals(MachineSlotIds[i], localKey, StringComparison.OrdinalIgnoreCase))
                {
                    MachineSlotIds[i] = localKey;
                    changed = true;
                }

                break;
            }

            // 布局只改了名字、身份列没跟着走时，对端格会残留本机 Id。
            // 穿边会把邻居解析成本机，表现为能托盘切换、无法跨屏。
            for (var i = 0; i < MachineSlots.Count; i++)
            {
                var name = (MachineSlots[i] ?? "").Trim();
                if (name.Length == 0) continue;
                if (string.Equals(name, local, StringComparison.OrdinalIgnoreCase)) continue;
                // 显示名仍是身份键的幽灵格留给 RepairDeviceKeySlotNames 合并，这里先别拆掉它的 Id
                if (FlyScreen.Services.Network.PeerId.IsDeviceKey(name)) continue;
                if (!string.Equals((MachineSlotIds[i] ?? "").Trim(), localKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                MachineSlotIds[i] = "";
                changed = true;
            }
        }

        return changed;
    }

    private string ResolveLocalDeviceId()
    {
        var live = (FlyScreen.Services.Network.LocalPeerIdentity.DeviceId ?? "").Trim();
        if (live.Length > 0) return live;
        return (RelayDeviceId ?? "").Trim();
    }

    /// <summary>
    /// 第 <paramref name="index"/> 格的布局身份键：已绑定设备 Id 用 <c>dev:{id}</c>，旧配置退回机器名。
    /// 判重、建链、穿边目标都用它，界面仍显示 <see cref="MachineSlots"/> 里的名字。
    /// </summary>
    public string SlotPeerId(int index)
    {
        if (index < 0 || index >= MachineSlots.Count) return "";
        var name = (MachineSlots[index] ?? "").Trim();

        // 空位一律没有身份。历史上出现过「名字被布局同步清空、身份列残留」的脏数据，
        // 会让一个看不见的格子参与判重，添加设备时误报「已在布局中」。
        if (name.Length == 0) return "";

        var id = index < MachineSlotIds.Count ? (MachineSlotIds[index] ?? "").Trim() : "";
        return id.Length > 0 ? id : name;
    }

    /// <summary>
    /// 把误写入显示名的身份键（<c>dev:{id}</c>）还原成机器名。
    /// 同一身份若已有真实名字的格子，删掉重复的幽灵格并把 Id 绑回那一格。
    /// </summary>
    public bool RepairDeviceKeySlotNames(Func<string, string?>? resolveDisplayName = null)
    {
        EnsureSlotIdentity();
        var changed = false;

        string Resolve(string key)
        {
            var display = (resolveDisplayName?.Invoke(key) ?? "").Trim();
            return display.Length > 0
                   && !FlyScreen.Services.Network.PeerId.IsDeviceKey(display)
                ? display
                : "";
        }

        for (var i = 0; i < MachineSlots.Count; i++)
        {
            var name = (MachineSlots[i] ?? "").Trim();
            if (name.Length == 0 || !FlyScreen.Services.Network.PeerId.IsDeviceKey(name))
                continue;

            var id = i < MachineSlotIds.Count ? (MachineSlotIds[i] ?? "").Trim() : "";
            if (!FlyScreen.Services.Network.PeerId.IsDeviceKey(id))
                id = name;

            var display = Resolve(id);
            if (display.Length == 0) display = Resolve(name);

            var duplicate = -1;
            for (var j = 0; j < MachineSlots.Count; j++)
            {
                if (j == i) continue;
                var other = (MachineSlots[j] ?? "").Trim();
                if (other.Length == 0 || FlyScreen.Services.Network.PeerId.IsDeviceKey(other))
                    continue;

                var otherId = SlotPeerId(j);
                if (string.Equals(otherId, id, StringComparison.OrdinalIgnoreCase)
                    || (display.Length > 0
                        && string.Equals(other, display, StringComparison.OrdinalIgnoreCase)))
                {
                    duplicate = j;
                    break;
                }
            }

            if (duplicate >= 0)
            {
                var bound = duplicate < MachineSlotIds.Count ? (MachineSlotIds[duplicate] ?? "").Trim() : "";
                if (!FlyScreen.Services.Network.PeerId.IsDeviceKey(bound))
                    MachineSlotIds[duplicate] = id;
                MachineSlots[i] = "";
                MachineSlotIds[i] = "";
                changed = true;
                continue;
            }

            if (display.Length == 0) continue;

            MachineSlots[i] = display;
            MachineSlotIds[i] = id;
            changed = true;
        }

        if (changed) EnsureSlotIdentity();
        return changed;
    }

    /// <summary>在布局里找该设备所在格（按身份键优先、退回机器名）；找不到返回 -1。</summary>
    public int FindSlotIndex(string? peerIdOrName)
    {
        var key = (peerIdOrName ?? "").Trim();
        if (key.Length == 0) return -1;

        EnsureSlotIdentity();

        // 本机设备 Id 只能指向本机格。对端格若被错误写成同一 Id，绝不能先命中对端。
        var localId = ResolveLocalDeviceId();
        if (localId.Length > 0)
        {
            var localKey = FlyScreen.Services.Network.PeerId.For(localId, null);
            if (string.Equals(key, localKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, localId, StringComparison.OrdinalIgnoreCase))
            {
                var local = FlyScreen.Services.Network.LocalPeerIdentity.MachineName;
                for (var i = 0; i < MachineSlots.Count; i++)
                {
                    if (string.Equals((MachineSlots[i] ?? "").Trim(), local, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
            }
        }

        for (var i = 0; i < MachineSlots.Count; i++)
        {
            if (string.Equals(SlotPeerId(i), key, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        if (FlyScreen.Services.Network.PeerId.IsDeviceKey(key)) return -1;
        for (var i = 0; i < MachineSlots.Count; i++)
        {
            if (string.Equals((MachineSlots[i] ?? "").Trim(), key, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    /// <summary>写入一格：名字用于显示，<paramref name="peerId"/> 用于身份（空则解除绑定）。</summary>
    public void SetMachineSlot(int index, string name, string? peerId = null)
    {
        while (MachineSlots.Count <= index)
            MachineSlots.Add("");
        while (MachineSlotIds.Count < MachineSlots.Count)
            MachineSlotIds.Add("");

        MachineSlots[index] = (name ?? "").Trim();
        MachineSlotIds[index] = (peerId ?? "").Trim();
    }

    /// <summary>把一组槽位名字投影成对应的身份列（同名多台按出现顺序各取一个 Id）。</summary>
    public List<string> ProjectSlotIds(IReadOnlyList<string?> names)
    {
        EnsureSlotIdentity();
        var result = new List<string>(names.Count);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in names)
        {
            var name = (raw ?? "").Trim();
            var id = "";
            if (name.Length > 0)
            {
                for (var i = 0; i < MachineSlots.Count; i++)
                {
                    if (!string.Equals((MachineSlots[i] ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var candidate = SlotPeerId(i);
                    if (candidate.Length == 0 || used.Contains(candidate)) continue;
                    id = candidate;
                    break;
                }
            }

            if (id.Length > 0) used.Add(id);
            result.Add(id);
        }

        return result;
    }

    /// <summary>
    /// 槽位名字变了以后重算身份列：同格位同名字的 Id 原地保留，
    /// 其次按「同名字且未被占用」补齐，最后从对端同步过来的 Id 里按同名字取。
    /// 这样同名两台的绑定不会因为格位交换/合并而互相串。
    /// </summary>
    public static List<string> ReconcileSlotIds(
        IReadOnlyList<string?> oldNames,
        IReadOnlyList<string?> oldIds,
        IReadOnlyList<string?> newNames,
        IReadOnlyList<string?>? remoteNames = null,
        IReadOnlyList<string?>? remoteIds = null)
    {
        var result = new List<string>(newNames.Count);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string IdAt(IReadOnlyList<string?> ids, int i)
            => i >= 0 && i < ids.Count ? (ids[i] ?? "").Trim() : "";

        for (var i = 0; i < newNames.Count; i++)
        {
            var name = (newNames[i] ?? "").Trim();
            var id = "";
            if (name.Length > 0)
            {
                if (i < oldNames.Count
                    && string.Equals((oldNames[i] ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                    id = IdAt(oldIds, i);

                if (id.Length == 0)
                {
                    for (var j = 0; j < oldNames.Count; j++)
                    {
                        if (!string.Equals((oldNames[j] ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                            continue;
                        var candidate = IdAt(oldIds, j);
                        if (candidate.Length == 0 || used.Contains(candidate)) continue;
                        id = candidate;
                        break;
                    }
                }

                if (id.Length == 0 && remoteNames != null && remoteIds != null)
                {
                    for (var j = 0; j < remoteNames.Count && j < remoteIds.Count; j++)
                    {
                        if (!string.Equals((remoteNames[j] ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                            continue;
                        var candidate = IdAt(remoteIds, j);
                        if (candidate.Length == 0 || used.Contains(candidate)) continue;
                        id = candidate;
                        break;
                    }
                }
            }

            if (id.Length > 0) used.Add(id);
            result.Add(id);
        }

        return result;
    }

    /// <summary>
    /// 按新名字重排身份列。界面互换格子后必须走这里，禁止只改 <see cref="MachineSlots"/>。
    /// <paramref name="uiIds"/> 有值时覆盖对应格（空串表示沿用重算结果，本机格界面常留空）。
    /// </summary>
    public void ReplaceLayoutSlots(IReadOnlyList<string?> names, IReadOnlyList<string?>? uiIds = null)
    {
        var prevNames = (MachineSlots ?? []).ToList();
        var prevIds = (MachineSlotIds ?? []).ToList();
        var nextNames = new List<string>(4);
        for (var i = 0; i < 4; i++)
            nextNames.Add(i < names.Count ? (names[i] ?? "").Trim() : "");

        var nextIds = ReconcileSlotIds(prevNames, prevIds, nextNames);
        if (uiIds != null)
        {
            while (nextIds.Count < nextNames.Count) nextIds.Add("");
            for (var i = 0; i < nextNames.Count && i < uiIds.Count; i++)
            {
                if (nextNames[i].Length == 0)
                {
                    nextIds[i] = "";
                    continue;
                }

                var id = (uiIds[i] ?? "").Trim();
                if (id.Length > 0) nextIds[i] = id;
            }
        }

        MachineSlots = nextNames;
        MachineSlotIds = nextIds;
        EnsureLocalMachineSlot();
    }

    /// <summary>确保 <see cref="RelayDeviceId"/> 为 N 格式 GUID 并已写入设置。</summary>
    public string EnsureRelayDeviceId()
    {
        var id = (RelayDeviceId ?? "").Trim();
        if (id.Length == 32 && Guid.TryParseExact(id, "N", out _))
            return id;

        id = Guid.NewGuid().ToString("N");
        RelayDeviceId = id;
        // 临时对象（测试、预览）没有安全密钥，禁止整份落盘覆盖用户配置
        if (!PersistBlocked && IsUsableSecurityKey(SecurityKey))
        {
            try { Save(); } catch { /* ignore */ }
        }

        return id;
    }

    public static string GenerateKey()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var rng = Random.Shared;
        return string.Create(16, chars, (span, c) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = c[rng.Next(c.Length)];
        });
    }
}
