# 玄鸟总览

| 项 | 内容 |
|----|------|
| 产品 | 玄鸟（FlyScreen）：跨设备键鼠、剪贴板、文件、投影与可选工具 |
| 基准 | 以当前源码为准，统计日 2026-12-29 |
| 配套 | [已实现功能与完成状态](implemented.md)、[待开发与待优化](pending.md) |

本文说明产品是什么、工程怎么拆、设备怎么连、协议怎么协商。具体能力是否落地见已实现文档；缺口与后续项见待办文档。

## 1. 产品做什么

局域网内最多约 4 台电脑共用一套键鼠。手机和平板用触控板控制电脑。各端共用安全密钥，复制内容先宣告、进入目标机后再拉取。另有直接传输、穿边拖文件、电脑扩展屏/投影，以及可安装的 `.flytool` 工具。跨网时可自建信令中继 `FlyScreen.Relay`。

灵感来自 Mouse without Borders，未纳入其代码。源码许可 Apache-2.0。联系邮箱 `sclshu3714@163.com`。发布页 <https://github.com/sclshu3714/FlyScreen/releases>。

界面默认简体中文，支持多语言；主题有淡色、深色，以及壁纸主题。交互控件走旁路仓库 `FlyScreen.Ui` 的 NuGet 包。

## 2. 工程与角色

| 工程 | 职责 |
|------|------|
| `FlyScreen.Core` | 协议、发现、连接、布局、剪贴板/文件、投影会话、工具宿主。无 UI |
| `FlyScreen.Windows` + `FlyScreen.App.Windows` | Windows 适配 + WPF。当前 stable 交付，产物 `FlyScreen.exe` |
| `FlyScreen.App.Maui` | MAUI 跨平台 UI。Windows / Android 接真实平台能力；iOS / Mac Catalyst 目前是壳 |
| `FlyScreen.App.Desktop` | Avalonia 共用桌面壳，供 Mac / Linux 引用 |
| `FlyScreen.Mac` + `FlyScreen.App.Mac` | macOS 适配与入口 |
| `FlyScreen.Linux` + `FlyScreen.App.Linux` | Linux：有图形会话走 GUI，否则 CLI / Daemon |
| `FlyScreen.Relay` | 自托管信令、STUN、房间发现、中继转发。边缘口另提供浏览器投影页 |
| `FlyScreen.WebGateway` | 浏览器投影 HTTP/WebSocket 网关。Core 不引用 ASP.NET Core |
| `FlyScreen.Guard` | Windows 守护：服务本体「玄鸟·守护」，会话代理「玄鸟·锁屏输入」，拓扑监视「玄鸟·拓扑收拢」。原 `LockInputHelper`、`TopologyGuard` 已并入 |
| `FlyScreen.ToolSdk` + `src/Tools/*` | 工具契约与插件 |
| `FlyScreen.Ui`（旁路仓库） | 共享控件库，本仓通过本地 NuGet 引用 |
| `setup/*` | 打包、安装、卸载 |
| `mobile/android`、`mobile/harmony` | 旧 Kotlin / ArkTS 壳，不是当前主线 |

分层约束：Core 只依赖 BCL；各端适配工程处理本机键鼠、剪贴板、抓屏；UI 工程不把平台原生细节写进 Core。

## 3. 使用路径

1. 各机安装并启动，Windows / Maui-Win 需要管理员权限（全局键鼠钩子）。
2. 填写相同安全密钥。跨网走中继时，密钥同时作为房间 `roomKey`。
3. 网络页选择通信网卡。跨网可添加「远程」一对一，或「服务」中继。
4. 基础页把电脑加入布局，选 1×4 或 2×2，点应用。远程/服务设备不进布局槽，可在设备管理里投影。
5. 状态到「双向已连接」后，开启轻松鼠标，移出屏幕边缘即可切换。

侧栏当前为：基础、网络、共享、设置、帮助、程序、工具。设置、高级与安全在设置页；日志与关于在帮助页。

## 4. 端口与连接

Win、MAUI、Mac、Linux 共用 `ConnectionManager`。对等 TCP / UDP 当前绑 IPv4（`0.0.0.0`）；Android 同样绑 `0.0.0.0`。IPv6 现状与缺口见已实现文档第 3 节、待办文档第 9 节。

| 端口 | 协议 | 谁在听 | 用途 |
|------|------|--------|------|
| `15155` | TCP | 各端；信令服务也听 | 对等会话。服务端此口只做 ProbeOnly 探测 |
| `15156` | UDP | 各端；信令服务也听 | 发现、回拨、安全密钥同步 |
| `8443` | TCP / WebSocket | 信令服务 | 注册、信令、中继、`/v1/*`、浏览器 `/view`。`/v1/info` 的 `viewUrls` 列出局域网与 overlay 等观看入口 |
| `8443` | UDP | 信令服务 | STUN |
| `9080` | HTTP | 信令服务 | 管理页与 REST |
| `15157`（默认可改） | HTTP / WebSocket | 开启浏览器投影的主机或中继节点 | 安全密码页与观看通道。连接配置可改浏览器端口。未开启不监听。可选外网访问先试 Cloudflare 快速隧道，受限时改走备用 HTTPS 入口，只反向代理本机该口 |

两台已连通设备之间最多四条同端口 TCP：

| 通道 | 握手 | 承载 |
|------|------|------|
| 控制 | `Channel=0` | 键鼠、心跳、布局、剪贴板/拖放信令、投影开始停止与回控 |
| 大块 | `Channel=1` | 文件分块、剪贴板正文、工具数据 |
| 投影画面 | `Channel=2` | 画面。旧端无此通道时，画面回退大块通道 |
| 投影声音 | `Channel=3` | 声音。须对端宣告 `AudioChannel`；宣告后只走声音通道，通道未接通则等待。未宣告时声音仍走画面通道 |

直连失败时，上述字节可改走信令 WebSocket 中继，或经布局内的中继节点回拨。控制面走中继时，大块通道、投影画面通道和投影声音通道也走中继。

路径优先级：局域网或 overlay 直连 → 信令后的 P2P → 信令服务中继 → 中继节点。对等 TCP 用安全密钥校验，会话本身不是 TLS；跨网是否加密取决于是否使用 `wss`。

| 寿命 | 含义 |
|------|------|
| 长连接 | 联网、配置有效或页面打开期间保持 |
| 短连接 | 一次请求或握手后关闭，如探测、STUN、检查更新 |
| 临时连接 | 回拨、唤醒、中继等待配对 |

发现大约每 2 秒宣告一次；约 8 秒未见则剔除。控制面大约 12 秒无收包则拆；大块、投影画面和投影声音通道大约 90 秒无收发则拆。心跳走已有 TCP，不新开端口。

## 5. 协议与能力位

实现以 `src/FlyScreen.Core/Services/Network/Protocol.cs` 为准。

兼容规则：

1. 新增字段必须可选。
2. 不得复用旧字段含义；破坏性变更须升 `ProtocolVersion`。
3. 对端发来未知 `MessageType` 时忽略，不断开。
4. 实际能力取双方 `Caps` 交集。旧端 `Caps` 为空时，按本机能力兼容处理。建立大块、投影画面或投影声音通道时，必须对端显式宣告对应能力。

握手扩展字段：`Platform`、`DeviceClass`、`Caps`、`AppVersion`、`Channel`。

| 能力位 | 含义 |
|--------|------|
| `EdgeMouse` | 鼠标移出边缘切到相邻设备 |
| `AbsPointer` | 绝对指针或触控板相对移动 |
| `ClipboardText` / `ClipboardFiles` | 文本类剪贴板 / 文件剪贴板 |
| `DirectTransfer` | 直传到对端目录或收件箱 |
| `LayoutSync` | 布局槽位同步 |
| `InjectInput` / `CaptureInput` | 接受对端注入 / 本机可当主机捕获 |
| `BulkTransfer` / `MediaChannel` / `AudioChannel` / `FileResume` | 大块通道 / 投影画面通道 / 投影声音通道 / 文件续传 |
| `ScreenExtendHost` / `ScreenExtendSink` | 投影主机 / 从机 |
| `LockScreenInput` | 锁屏、登录界面、UAC 下仍可注入 |

设备形态：`Desktop`、`Phone`、`Tablet`、`Tv`、`Unknown`。平台：Windows、macOS、Linux、Android、HarmonyOS。

剪贴板和文件的主模型：本机复制只宣告元数据；进入目标机后再拉取。直传、穿边拖落盘、剪贴板粘贴文件进入同一套管线，用 `FileOffer.DirectToPath` 区分落盘位置。分块 512 KB。两端都支持 `FileResume` 时，接收端写 `.flypart`，可从已落盘位置续传。

## 6. 内置能力与工具的边界

键鼠穿边、布局、剪贴板、文件、投影、用户程序页是主程序内置能力，留在主程序。投影由标题栏入口发起，能力位为 `ScreenExtendHost` / `ScreenExtendSink`。浏览器投影是同一入口下的目标选项；观看前必须输入安全密码，密码不写入链接。

工具页安装、启动、卸载 `.flytool`。安装校验公开的 `contentSha256`。跨屏工具两端都要安装。工具不能自己做无障碍或键鼠注入。组包脚本 `build/Pack-FlyTools.ps1`，产物在 `artifacts/flytools/`。

当前工具：`shared-devices`、`color-picker`、`port-proxy`、`video-wall`、`file-vault`、`developer-tools`。

## 7. 构建与发布

日常 Windows 开发打开 `FlyScreen.sln`。目标框架为 `net10.0` 系列。版本号取最新 Git 标签 `vX.Y.Z` 后 patch+1，minor/patch 大于 9 向高位进位。

发布可用 Visual Studio 中 `build/FlyScreen.Publish.*` 右键生成，或运行 `setup/FlyScreen.Setup`。最终包在 `artifacts/release/`，命名 `FlyScreen-{version}-{rid}`。各端更新器只下载自己的 rid。检查更新优先 GitHub，失败再试 Gitee。

| 发布项 | rid | 形态 |
|--------|-----|------|
| WPF Windows | `win-x64` | `.exe` |
| MAUI Windows | `maui-win-x64` | `.exe` |
| MAUI Android | `maui-android` | `.apk` |
| Linux | `linux-x64` | 可执行文件 |
| macOS Avalonia | `osx-arm64` | 可执行文件 |
| MAUI Mac | `maui-osx-arm64` | 可执行文件 |

自包含包不要求目标机安装 .NET。依赖框架的 Windows 包需要 .NET 10 Desktop Runtime。清单要求管理员权限，不能用 ClickOnce。

Linux 有 `DISPLAY` 或 `WAYLAND_DISPLAY` 时默认 GUI，否则 CLI；`--daemon` 可后台运行。CLI 提供 `send` / `inbox` / `clip`。

信令服务可 `dotnet run` 或 Docker。管理页默认 `http://服务器:9080/`。浏览器投影页在边缘口 `/view`，公网部署须在边缘口前加 HTTPS。细节见 `src/FlyScreen.Relay/README.md`。打包说明见 `setup/README.md`、`build/README.md`。

## 8. 第三方与字体

本仓库自研代码以 Apache-2.0 开源。完整声明见根目录 `NOTICE.txt` 与 `LICENSE.txt`。

| 组件 | 许可 | 用途 |
|------|------|------|
| .NET / MAUI | MIT | 运行时与跨平台 UI |
| Avalonia、AvalonEdit | MIT | Mac / Linux 桌面 UI 与程序编辑 |
| Jint | BSD-3-Clause | 用户程序 JavaScript |
| Roslyn | MIT | 用户程序 C# 编译 |
| Monaco Editor | MIT | MAUI 程序编辑器 |
| MTT Virtual Display Driver | MIT | Windows 虚拟副屏 |
| Noto Sans SC | SIL OFL | Linux 随包中文字体 |

许可全文：`third_party/licenses/`、`tools/linux-fonts/OFL.txt`、`tools/VddOffline/LICENSE.txt`。

Android 用户程序 OCR 使用 Google ML Kit（含中文模型），属专有 SDK，不是 Apache-2.0。默认可启用；`-p:FlyEnableMlKit=false` 可关闭。使用 OCR 须同时遵守 [ML Kit 条款](https://developers.google.com/ml-kit/terms)。

Linux 不随包分发微软雅黑。可安装系统 Noto CJK，或使用仓库附带的 Noto Sans SC。重拉脚本在 `docs/linux_fonts/fetch-noto-sc.ps1`。禁止把 `msyh` / `simhei` 拷进 Linux 包。

## 9. 文档怎么用

旧的分功能文档、路线图百分比和分期 runbook 已收口。以后只维护这三份：

- 本文：产品边界、工程、连接、协议、构建。
- [implemented.md](implemented.md)：各端现在能做什么。
- [pending.md](pending.md)：还没做完、以及明确后置的项。
