# 已实现功能与完成状态

| 项 | 内容 |
|----|------|
| 基准 | Windows WPF（`FlyScreen.App.Windows`）为 stable 交付 |
| 统计日 | 2026-12-31 |
| 总览 | [overview.md](overview.md) |
| 未完成项 | [pending.md](pending.md) |

图例：**完整** = 主路径可用，对齐 Win · **可用** = 已接线，效果受系统权限或会话限制 · **半通** = 能传，但不能像本机一样挂系统剪贴板或穿边 · **占位** = 有入口，主路径未落地 · **—** = 不适用 · **未做** = 无实现

能力是否对某对端生效，以握手 `Caps` 交集为准。宣告了某能力位，不等于本机已经实现对应捕获路径。

## 1. 平台总览

| 平台 | 工程 | 交付 | 现状 |
|------|------|------|------|
| Windows WPF | `App.Windows` | stable | 完整产品：键鼠、布局、剪贴板、文件、投影、穿边拖、工具、中继客户端、更新、诊断 |
| Maui-Win | `App.Maui` | beta | 与 WPF 主路径对齐：全格式剪贴板、投影 Host/Sink、穿边拖、工具页 |
| Maui-Android | `App.Maui` | beta | 触控板与远程输入法控桌面；文/HTML/图剪贴板；复制投屏；无障碍被控；用户程序 Fly/OCR |
| macOS Avalonia | `App.Mac` | beta | 被控注入、剪贴板、直传、穿边拖、投影 Host/Sink 已接线。本机边缘捕获仍是占位 |
| Linux | `App.Linux` | beta | GUI / CLI / Daemon。X11 可注入。本机边缘捕获未实现。投影可 Host/Sink |
| 信令中继 | `FlyScreen.Relay` | beta | 自托管注册、房间发现、STUN、中继、管理站 |
| Maui iOS / Mac Catalyst | `App.Maui` | 壳 | 使用 `NullMauiPlatformServices`，平台能力为空实现 |
| Android Kotlin | `mobile/android` | 遗留 | 触控板、文本、直传。未对齐当前 Caps 与通道 |
| 鸿蒙 ArkTS | `mobile/harmony` | 遗留 | 连接壳。手机未宣告大块/投影/续传；电脑无注入捕获 |
| Android TV | — | 未做 | 无工程 |

## 2. 能力对照

| 能力 | Win | Maui-Win | Maui-Android | Mac | Linux X11 | Linux Wayland+XWayland | Linux 纯 Wayland | Linux 无头 |
|------|-----|----------|--------------|-----|-----------|------------------------|------------------|------------|
| 发现、握手、布局、中继客户端 | 完整 | 完整 | 完整 | 完整 | 完整 | 完整 | 可用 | CLI 可用 |
| 本机捕获键鼠当主机（Easy Mouse） | 完整 | 完整 | — | 占位 | 未做 | 未做 | 未做 | — |
| 被控注入键鼠 | 完整 | 完整 | 可用（须无障碍） | 可用（须辅助功能） | 可用 | 可用（走 X11） | 占位 | — |
| 手机触控板 AbsPointer | 可收 | 可收 | 完整（发出） | 可收 | 可收 | 可收 | 不可注入 | — |
| 剪贴板 文/HTML/RTF/CSV/图 | 完整 | 完整 | 文/HTML/图；RTF·CSV 降文本 | 完整 | 完整 | 完整 | 可用 | 文本宣告 |
| 文件剪贴板 | 完整（虚拟粘贴） | 完整 | 半通（可宣告物化路径） | 完整（Files） | 完整 | 完整 | 可用 | Inbox |
| 直接传输 / 收件箱 / 续传重试 | 完整 | 完整 | 完整 | 完整 | 完整 | 完整 | 完整 | CLI `send`/`inbox` |
| 穿边拖文件 | 完整 | 完整 | — | 可用 | 可用 | 可用（XWayland） | 半通 | — |
| 投影 Host 复制 | 完整 | 完整 | 复制投屏 | 可用 | 可用 | 视抓屏后端 | 视 grim/PipeWire | — |
| 投影 Host 扩展 | 完整（MTT VDD） | 完整 | — | 可用（CGVirtualDisplay） | 须已有第二屏 | 同左 | 同左 | — |
| 投影 Sink | 完整 | 完整 | 完整（JPEG/H.264） | 完整 | 完整 | 完整 | 完整 | — |
| 托盘 | 完整 | 完整 | — | 有 | 有 | 有 | 有 | — |
| 开机自启 | 完整（应用后回读真实开关，状态栏写明已开/已关或失败原因） | 完整（同左） | — | 未接 | 未接 | 未接 | 未接 | systemd 示例 |
| 主题 / 多语言 / 更新 / 诊断 | 完整 | 完整 | 部分 | 完整 | 完整 | 完整 | 完整 | 部分 |
| 用户程序编辑共享 | 完整 | 完整 | 完整 | 完整 | 完整 | 完整 | 完整 | — |
| 用户程序 `Fly.*` / OCR | — | — | 完整（须无障碍） | — | — | — | — | — |
| 工具宿主 | 完整 | 完整 | 完整 | 完整 | 完整 | 完整 | 完整 | — |
| 锁屏后继续注入 | 完整（Guard） | 完整 | — | 可用 | 可用 | 可用 | 受限 | — |

## 3. 连接、布局与安全

各端共用 Core：双向 TCP、UDP 发现、心跳、同名去重、网卡绑定、安全密钥校验。安全密钥只在首次安装（尚无设置文件）或用户主动「生成新密钥」时生成；升级、重装、读盘失败都保留原密钥，不得重写设置文件。安全密钥落盘后不得为空：界面空串、同步、临时设置对象补设备 Id 都不得把空密钥写进 `settings.json`。设备管理区分本地、远程、服务：信令转发的观测地址即使落在本机网段，也不得把服务电脑标成有线/无线本地。布局 1×4 / 2×2，应用后向已连通对端同步；远程和服务设备不进槽位。

Windows 需要管理员权限才能装全局钩子。守护服务 `FlyScreen.Guard` 负责保活、登录前拉起；会话代理 `FlyScreen.Guard.Agent` 负责锁屏、UAC 下的注入协助；拓扑监视 `FlyScreen.Guard.Topology` 在主程序异常退出时收回扩展屏。任务管理器分别显示「玄鸟·守护」「玄鸟·锁屏输入」「玄鸟·拓扑收拢」，后两者仍由服务或主程序拉起。Mac / Linux 在辅助服务可用时宣告 `LockScreenInput`。

「阻止其他机器屏保」按全组空闲聚合：组内有一台在用则全组阻止；全组都不在用则按设置放行或只保连接。

跨网：信令注册、STUN 收集公网映射、失败后 WebSocket 中继，或经布局内中继节点。详见工程 README。对等会话主路径目前按 IPv4 监听和发现；IPv6 只落到信令候选与部分出站拨号，入站尚未接通。

### IPv6 现状

对等业务仍以 IPv4 为主。下面是代码里已经落地、但还不能单独构成 IPv6 连通的部分。缺口见 [pending.md](pending.md) 第 9 节。

| 位置 | 已落地 |
|------|--------|
| 设置页 | 「设置」子页基础设置有「启用 IPv6」复选框，仅占位。默认不勾选，不写入 `AppSettings`，勾选不改变网络行为 |
| 信令协议 | 候选 `kind` 含 `ipv6`。地址写成 `[ipv6]:port`。`RelayClient.TryParseEndpoint`、连接配置解析都认这种写法 |
| hello / 代注册候选 | `CollectLocalCandidates` 会把宣告口上的全局 IPv6 写入候选，链路本地和组播丢弃。当前按网卡枚举收集，还不是「哪张网卡实际收发包就报该网卡 IPv6」 |
| 信令 P2P 拨号 | `ListP2PTargets` 会把对端 `ipv6` 候选排进拨号列表。顺序是：私网 IPv4 `host` → IPv6 → 公网 IPv4 → STUN `srflx`。出站按地址族建 `TcpClient` 并 `ConnectAsync` |
| 地址归一 | 发现、STUN、信令路径上会把 IPv4 映射的 IPv6（`::ffff:a.b.c.d`）还原成 IPv4 |
| STUN 客户端 | 能解析 IPv6 STUN 地址并发 Binding。主机名解析仍优先 IPv4。映射地址若是 IPv4 映射形式会改回 IPv4 再上报 `srflx` |
| 信令服务监听 | STUN UDP、发现桥接 UDP、探测 TCP `15155` 绑 `IPv6Any`，探测口开 DualMode。边缘口 / 管理口默认 `0.0.0.0`，可配成 `::` |
| 发现桥接宣告 | 从设备候选里挑宣告地址时，允许非链路本地的 IPv6。管理页设备 IP 列仍只显示 IPv4 |

当前对等入站：客户端 TCP `15155` 绑 `IPAddress.Any`（`0.0.0.0`），UDP 发现绑 `0.0.0.0`。对端即使拿到 IPv6 候选并出站去连，本机也接不到 IPv6 入站，所以 IPv6 直连建不成 P2P。

## 4. 键鼠与触控

Windows / Maui-Win：`InputRouter` / `MauiInputRouter` 做边缘切换、轻松鼠标、双击穿边、热键 F1–F4、环形鼠标、穿边粘滞。被控端收到注入后移动系统光标并派发按键。扩展投影建/撤虚拟屏时先保住光标位置，并短暂忽略贴边穿边。正在控对端时若对端链路短暂断开，先保持控屏等待重连，重连后恢复穿入，避免停止投影时鼠标被拉回本机。

Mac：`MacInputInjector` 用 CGEvent 注入，须辅助功能授权。`MacInputCapture` 仍是占位，真机 macOS 不能作为 Easy Mouse 主机把键鼠送到对端。开发时若在 Windows 上跑 Mac 工程，会挂 `WindowsEdgeInputRouter` 本机钩子。

Linux：`X11InputInjector` 用 XWarpPointer / XTest。Wayland 会话若有 XWayland，工厂优先走 X11。纯 Wayland 注入器不可用。没有 Linux 本机捕获/钩子，Linux 不能作为 Easy Mouse 主机。

Android：手机 `PhoneTouchpadPage` 发出相对移动、左右键、中键和滚轮；远程输入法整段直发对端。电脑穿入手机后，须开启「玄鸟键鼠注入」无障碍，点击和滑动为主；组字走 `Composition*` 浮层。

## 5. 剪贴板

模型：本机复制只发宣告；焦点或鼠标进入目标机后再拉取。图片文件源端补 PNG。内联格式：Text、Html、Rtf、Csv、Png。

| 端 | 监视与写入 |
|----|------------|
| Win / Maui-Win | Win32 多格式；纯图写 HDROP+DIB；其它文件走虚拟剪贴板，粘贴时再拉 |
| Mac / Linux | `DesktopClipboardCoordinator` + Avalonia 多 MIME；文件宣告后拉取并挂 Files |
| Android | 前台可读剪贴板。写入文、HTML、PNG。RTF/CSV 落到文本。可宣告已物化的文件路径，系统级文件粘贴半通 |
| iOS / Mac Catalyst | 空实现 |

电脑四端之间，文本、富文本、位图、复制图片、普通文件的跨屏粘贴按当前实现为完整。Android 与电脑互通文本、HTML、图片。目标文件被占用时，接收失败并通知发送端。

## 6. 文件传输

直传、穿边拖落盘、剪贴板粘贴文件共用 `FileTransferService`，用 `FileOffer.DirectToPath` 区分落点。多文件共用序号，逐文件 `Offer → Accept → 512 KB Chunk → Complete`。

当前已落地：

- 独立大块通道，旧端回退控制通道。
- 发送/接收队列有上限，发送端等待对端 `FileProgressAck` / `FileCompleteAck`，避免假完成和内存膨胀。
- 两端都支持 `FileResume` 时，接收写 `.flypart`，可从已落盘位置续传。
- `FileOffer.Sha256` 携带源文件哈希。接收按顺序落盘，完成时核对哈希；同尺寸但哈希不同则重新接收，避免把空洞文件当成已完成。
- 自动重试最多 5 次，失败后可手动重试。文件夹任务依赖内存中的发送计划。
- 不超过 64 MB 的文件走大块通道的交互级别；更大的文件走大文件级别。剪贴板内联也走交互级别。
- 投影画面走独立媒体通道，投影声音走独立声音通道。对端已宣告 `AudioChannel` 时，声音只走声音通道，通道未接通则等待，不回退到画面通道。旧端未宣告声音通道时，声音仍走媒体通道。
- 中继路径上，信令优先，其次投影声音，再投影画面，最后其余二进制。

传输列表在共享页：方向、文件名、对端、大小、进度、状态。打开收件箱只打开本机 Inbox；清除已完成只删接收方缓存。

Android 直传落到 `下载/XuanNiao/Inbox` 后，会把 File 直写的文件改经 MediaStore 重新发布，并回读校验哈希。Download 里直写文件权限是 660，安装器读不到就会报 `packageInfo is null`。收到 `.apk` 后拷到应用缓存，哈希一致才用 FileProvider 打开系统安装界面。

Linux CLI 提供 `send`、`inbox`、`clip`。

## 7. 穿边拖文件

电脑之间：拖着文件或文件夹移出边缘，到对端松开后复制。同名冲突在目标机选择替换、跳过或取消。投影占用对端时不能拖入。

Win / Maui-Win 用系统拖放钩子。Linux 用 XDND 边缘捕获。Mac / Linux 桌面壳用边缘浮层收集拖放路径。Android 不是穿边拖目标。

## 8. 投影

入口在标题栏。同一时刻每台最多一条会话。会话期内对端从穿边拓扑摘除。可选声音同步、远程回控、去黑边。设备管理可请已连通对端当 Host；未直连时可经操作机转发媒体。

控制、文件、投影画面和投影声音通道只要旧会话还在收发，后到的同向连接会被丢掉，避免把正在播的套接字顶掉。同向已有活会话时，入站握手先丢弃新连接再决定是否应答，避免对端把一次失败重拨记成已连通。会话是否存活以收发循环为准，不看 `TcpClient.Connected`。同名链路按设备 Id 与机器名归到同一条。每一路投影的画面走该对端的媒体通道，声音走该对端的声音通道。对端已宣告声音通道时，声音通道接通后只在声音通道上收发；收包丢掉走错轨的画面或声音。声音发送队列不丢 PCM，通道未就绪时重试直到会话结束。从机按到达节奏播放声音，不再等画面时间戳。心跳不占画面发送槽，避免画面堵住时控制面心跳停发。声音按序号去重，同一链路出站与入站声音套接字都写入。Android 上 Host 只采集、Sink 只播放，同一进程同时只开一路播放采集，避免两路 PCM 叠在一起把到达码率抬成约两倍。采集用约 1 秒内部缓冲、每次读 10ms，再拼成 20ms 连续帧送出；压低媒体音量不占用采集线程。Windows / Mac / Linux / Android 播放队列积压时继续收包，不再丢最旧 PCM。播放端遇到短空档先等下一包，欠载恢复时淡入，避免重新蓄水造成空洞和噗声。

| 端 | Host | Sink |
|----|------|------|
| Win / Maui-Win | 复制物理屏；扩展用 MTT 虚拟副屏。可协商 H.264 | 全屏收流 |
| Mac | 复制抓屏；扩展用 CGVirtualDisplay。JPEG 或 VideoToolbox/平台 H.264 | Avalonia 全屏窗 |
| Linux | 复制抓屏（X11 或 Wayland grim/PipeWire）。扩展要求已有第二块物理屏，没有虚拟副屏 | Avalonia 全屏窗 |
| Android | MediaProjection 复制投到电脑，可选声音和回控 | 全屏 JPEG / H.264 |
| iOS / Catalyst | 不支持 | 不支持 |

投影是主程序内置能力，入口固定在标题栏。

### 浏览器投影

主窗「选择目标电脑」含「浏览器」。选中后开始投影，本机作为 Host 采集，并在连接配置的浏览器端口（默认 `15157`）提供网页。开启后弹出地址列表，每条可单独复制。勾选外网时列表先显示「正在建立外网地址…」，隧道就绪后自动补上可复制的外网 HTTPS 地址。Windows 会放行该入站 TCP 口，局域网设备可打开本机 IPv4 地址。观众打开局域网地址、信令 `/view` 或中继节点 `/?host=主机名` 后，必须先输入与本机安全密钥相同的安全密码。信令在 `/v1/info` 与 welcome 里公布 `viewUrls`（本机各 IPv4、当前请求入口、`PublicEdgeUrl`）；投影复制列表按这些入口生成多条信令地址，主机上行仍走本机连接配置。这样投影端经贝锐等 overlay 连信令、观众与信令同局域网时，可改用局域网 `/view` 地址。错误或空密码看不到画面。通过后发短期 token。勾选远程控制后，浏览器键鼠/触摸按画面内容区 `0..1` 回控。支持 WebCodecs 时走 H.264，否则回 JPEG。多观众共用一路采集。回控开启时可同步 PCM 声音和文本剪贴板。

观看页在出画后提供可拖动工具条：信号弹窗（质量、通道、速度曲线、延迟、帧率、画面、线路、对方负载、复制信息）和智能菜单（分辨率、帧率、画质、同步声音、远程控制、隐私屏保、去除黑边）。工具条可拖、可收起，点空白处关闭弹层，避免挡住桌面回控。画面支持按钮与双指缩放 `1×`～`5×`，放大后出现滚动条，可拖动滚动条、滚轮或拖动画布查看屏外区域；坐标按当前缩放反算。手机浏览器单指回控、双指缩放。局域网、中继节点和信令入口共用同一页。页面约每 30 秒发 `ping`，通道断开后在会话仍有效时自动重连。声音包单独排队，不被画面帧覆盖；网页按连续时间轴播放 PCM，积压时继续排队，不再丢包。

投影弹窗选项里可选「外网访问」。默认关闭。局域网入口就绪后即可开始观看；先在后台启动 Cloudflare 快速隧道（优先 `--protocol http2`，`cloudflared tunnel --url http://127.0.0.1:<浏览器端口>`），成功后把 `https://*.trycloudflare.com/` 写到状态栏。可不填邮箱；填写则附加 `--allowed-mail`，观众先过邮箱验证码再进安全密码页。429 或未给出地址时会重试，仍失败再改试默认线路。不再改走 localhost.run 免费入口：该入口会把流量限到几 KB/s，不能看桌面。失败时提示改用信令或局域网地址。投影结束时结束 `cloudflared`。首次使用会下载钉死版本 `2026.12.2` 到本机缓存并校验哈希；GitHub 不可达时改走镜像。对等端口 `15155` 不经隧道暴露。Android 仍不做浏览器投影 Host。

| 端 | 浏览器投影 Host |
|----|-----------------|
| Win / Maui-Win / Mac / Linux | 可用。网关工程 `FlyScreen.WebGateway` |
| 信令 `FlyScreen.Relay` | 边缘口 `/view`、`/view/ws`、`/view/uplink`。管理口 `9080` 不提供投影页 |
| 中继节点 | 收到主机宣告后，本机浏览器端口（默认 `15157`）提供 `/?host=` 入口，经玄鸟会话向主机取流 |
| Android / iOS / Catalyst | 不做 |

## 9. 用户程序

Win、Desktop、MAUI 都可编辑、保存、共享用户程序（C# / JS）。设备控制只在 MAUI Android 上可用：`Fly.*` 读界面、点击、滑动、OCR。须开启无障碍。OCR 默认用 ML Kit，Android 11+。电脑端调用 `Fly.*` 会失败。内置「通用识别操作」不可删除。

## 10. 工具

宿主：安装、卸载、导入、Bundled 种子、公开哈希校验、快捷栏、工具信令 `ToolSignal` / 数据 `ToolData`。跨屏工具两端都要安装。

| ToolId | 现状 | 清单平台 |
|--------|------|----------|
| `shared-devices` | 可申请对端扬声器/麦克风/摄像头，对端同意后使用。Windows 与 Android 能枚举本机硬件。Mac / Linux 挂的是空枚举。没有把对端设备注册成本机虚拟扬声器 | Windows、Android、macOS、Linux |
| `color-picker` | 本机取色工作区。跨屏取色未做 | 清单为桌面；另有 Maui UI 工程 |
| `port-proxy` | Windows 端口代理管理 | 仅 Windows。另有 Maui UI 工程 |
| `video-wall` | 源管理、探测、局域网扫描、libVLC 单路与 1×1～4×4、轮播、加载态。合流以布局二次渲染交付，没有 FFmpeg 单流输出。JSON 使用默认编码器，避免 Release Android 裁掉 `UnsafeRelaxedJsonEscaping` 后插件加载失败。Android 工具加载线程先附着 JNI，宿主已探测成功则沿用该结果。播放控件用循环累加宽度，宿主 Release 保留 `System.Linq.Enumerable` | 清单为 Windows、Android；另有 Desktop UI 工程 |
| `file-vault` | 主密码保险箱：Argon2id/PBKDF2 + AES-GCM；锁定后外部见密文 | Windows、macOS、Linux |
| `developer-tools` | 生成工具脚手架 | Windows、macOS、Linux |

组包：`build/Pack-FlyTools.ps1` → `artifacts/flytools/`。视频墙体积大，不进 Bundled 种子。

## 11. 界面与系统集成

侧栏：基础、网络、共享、设置、帮助、程序、工具。设置页含设置、高级与安全；设置子页有基础设置、键盘快捷键与系统设置。「启用 IPv6」仅占位，见第 3 节。帮助页含日志、关于、检查更新、问题检查。

主题：淡色、深色、壁纸。语言默认简体中文，未译词条回退。交互控件来自 `FlyScreen.Ui`。

Windows 单实例、托盘、任务计划自启。Mac / Linux 桌面壳有托盘，自启未接。Android 无托盘。检查更新按 rid 下载本端包。

配置：`%AppData%\FlyScreen\settings.json`。收件箱 `Inbox`，粘贴暂存 `PasteStaging`，传输历史 `transfer-history.json`。工具在程序目录 `Tools/`。

## 12. 遗留客户端能做什么

| 客户端 | 已有 | 没有 |
|--------|------|------|
| Kotlin Android | 发现、握手、触控板、文本剪贴板、直传宣告 | EdgeMouse、大块/投影通道、续传、无障碍被控、投影、工具 |
| 鸿蒙手机/平板 | 连接壳、AbsPointer、文本、直传 | 当前 Core 的通道、投影、工具、完整剪贴板 |
| 鸿蒙电脑 | 设置/槽位壳；可降级 Caps | 注入、捕获、布局主路径 |

新功能以 MAUI Android 和各桌面宿主为准。遗留工程不作为验收面。

## 13. 明确已做、但有条件

- Mac / Linux 宣告了 `EdgeMouse` 和 `CaptureInput`，真机仍不能从本机边缘把鼠标送到对端。被控注入和手机触控板可以工作。
- Mac 未授辅助功能时去掉注入、捕获和 EdgeMouse。Linux 注入器不可用时去掉注入相关能力。
- 纯 Wayland 且无 XWayland 时，注入和穿边拖跟手不可用。
- Android 读剪贴板受系统限制：应用需在前台。
- Linux 扩展投影依赖已连接的第二块屏。
- 对端是旧客户端或遗留客户端时，大块、媒体、续传按 Caps 回退或不可用。
