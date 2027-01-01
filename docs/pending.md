# 待开发与待优化

| 项 | 内容 |
|----|------|
| 统计日 | 2026-12-31 |
| 已实现 | [implemented.md](implemented.md) |
| 总览 | [overview.md](overview.md) |

本文只列当前代码仍缺、或已宣告但未落地的项。已完成的能力不重复展开。优先级按「先让桌面互控闭环，再补移动和工具」排列，可按发布需要调整。

## 1. 桌面键鼠主路径

这是 Mac / Linux 相对 Win 最大的缺口。

| 项 | 现状 | 要做成 |
|----|------|--------|
| macOS 本机捕获 | `MacInputCapture` 可启停，没有 CGEventTap 循环 | 真机边缘切换、轻松鼠标、热键切机；复用 Core 的 `EdgeMouseVirtualCursor` 粘滞语义 |
| Linux 本机捕获 | 没有 InputRouter / 捕获实现 | X11 边缘捕获与注入闭环；Wayland 在有 XWayland 时与 X11 对齐 |
| Caps 与实现一致 | Mac / Linux X11 仍宣告 `EdgeMouse`、`CaptureInput` | 捕获未实现前不要宣告这两位，避免对端以为可以切过去 |
| 纯 Wayland 注入 | `WaylandInputInjector.IsAvailable = false` | 无 XWayland 时的注入方案，或明确降级并去掉相关 Caps |
| Mac 注入精度 | 绝对坐标按主屏近似，多显示器后补 CGDisplay | 多屏坐标与穿边落点准确 |
| Mac / Linux 开机自启 | 壳层 `SupportsAutoStart = false` | 登录自启，行为对齐 Win |

## 2. 移动端与壳

| 项 | 现状 | 要做成 |
|----|------|--------|
| Maui iOS | `NullMauiPlatformServices`；身份还按 AndroidMobile / macOS 宣告 | 先改成不宣告未实现能力；真机键鼠、剪贴板、投屏另立项 |
| Maui Mac Catalyst | 同样走 Null 平台服务，却宣告 `MacDesktopW1` | 与正式 Avalonia Mac 分工：要么接平台服务，要么降级 Caps |
| Android 文件剪贴板 | 可宣告物化路径，系统粘贴半通；Caps 未含 `ClipboardFiles` | 粘贴体验对齐电脑，或在文档和 Caps 上保持半通 |
| Android 后台剪贴板 | Android 10+ 仅前台可读 | 可接受的前台策略与用户提示 |
| Android TV | 无工程 | 未开工 |
| Kotlin `mobile/android` | 触控板遗留，Caps 只有 AbsPointer / 文本 / 直传 | 停更或删除；新装走 MAUI |
| 鸿蒙 | ArkTS 壳，协议落后于 Core（无大块/媒体/续传/投影位） | 决定继续对齐还是冻结遗留 |

## 3. 文件传输剩余项

P0–P3 已在 Core 落地：有界队列、完成确认、续传重试、64 MB 交互分流、投影独立通道、中继优先。仍未做或做不完整的：

| 项 | 说明 |
|----|------|
| 分块缓冲池 | 优化方案第四期。当前每块仍有额外拷贝 |
| 内容 Hash | 续传用大小和 TransferKey，没有整文件哈希校验 |
| 独立应急通道 | 只有 Interactive / Large 两级，没有第三条应急队列或第三 TCP |
| 文件夹重试跨进程 | 发送计划在内存。进程重启后，文件夹任务可能提示没有可重试计划。单文件在源路径仍在时可重建 |
| 剪贴板图片/富文本续传 | 优化范围明确不做，维持现状即可 |
| 遗留端 | Harmony / Kotlin 未宣告 `FileResume`、`MediaChannel`、`AudioChannel`、`BulkTransfer`，互传走旧路径 |

验收仍以局域网大文件、中断续传、只断大块通道时键鼠可用、投影不被大文件拖住为准。

## 4. 投影

| 项 | 说明 |
|----|------|
| Linux 虚拟副屏 | 扩展投影要求已有第二块物理屏，没有等价于 MTT / CGVirtualDisplay 的方案 |
| 纯 Wayland 隐私遮盖 | Host 全屏遮盖依赖 X11 窗，无 XWayland 时是空操作 |
| Android Host | 仅复制投屏，没有扩展 |
| 延迟与帧率 | 协商和可配置项仍可继续收 |
| 浏览器投影 | 已落地，见 [implemented.md](implemented.md) 第 8 节。Android Host 浏览器投影、主机 UI 二维码、WebRTC 仍后置 |

## 5. 浏览器投影

主路径已落地：主窗投影目标含「浏览器」；开启后本机监听连接配置中的浏览器端口（默认 `15157`）；观看前必须输入安全密码。实现与入口见 [implemented.md](implemented.md) 第 8 节。下面只保留仍缺的项。

| 项 | 现状 | 要做成 |
|----|------|--------|
| Android Host | 手机投影目标不出现「浏览器」 | 电脑端闭环后再接同一网关 |
| 主机二维码 | 开启后状态条和对话框给出观看地址 | 主机 UI 生成二维码。扫码后仍须输入安全密码 |
| 踢人面板 | 状态条提示观众接入；会话结束即断开 | 主机列出观众并可单独踢下线 |
| 跨网 HTTPS | 快速隧道已落地，见 [implemented.md](implemented.md) 第 8 节。账号 + 自有域名的命名隧道未做 | 稳定域名与固定主机名；公网观看保持 HTTPS/WSS，密码不明文过公网 |
| WebRTC | 未做 | 仅当信令转发带宽不够时再做 |
| iOS / Catalyst | 不支持 | 不做 |

## 6. 工具

| 工具 | 待做 |
|------|------|
| 共享设备 | Mac / Linux 硬件枚举目前返回空。申请端把对端扬声器变成系统可选用的虚拟播放设备尚未做。清单写了桌面可 consume/provide，Mac/Linux 实际选不到设备 |
| 颜色拾取 | 仅本机取色。跨屏取色未做。Maui 包与清单平台不完全一致 |
| 端口代理 | 仅 Windows。Maui-Win 有 UI 工程，清单仍只写 Windows |
| 视频墙 | 无 FFmpeg 后端，不能把合流编码成单流。GB28181 / ONVIF 等未按旧规划矩阵交付。Desktop UI 工程存在，清单未列 macOS / Linux |
| 文件保险箱 | 「绑定本机」高级选项明确后置 |
| 开发者工具脚手架 | 工具包内仍会生成自己的 `docs/manifest.md`、`docs/ui-modes.md`，那是脚手架产物，不是本仓库 `docs/` |

工具不能做无障碍注入。跨屏工具仍要求两端都安装。

## 7. 剪贴板与穿边拖

| 项 | 说明 |
|----|------|
| Android RTF / CSV | 写入时降成文本 |
| Android 作为穿边拖目标 | 不做 |
| 纯 Wayland 穿边拖跟手 | 依赖 X11 注入，无 XWayland 时半通 |
| iOS 剪贴板 | 无 |

电脑四端主路径已齐，后续以真机回归和权限提示为主。

## 8. 协议与兼容

| 项 | 说明 |
|----|------|
| 遗留协议 | Harmony / Kotlin 消息集和 Caps 落后于 `Protocol.cs` |
| 旧端交叉 | 无 Bulk / Media / FileResume 的客户端应继续能传文件，投影回退大块通道 |
| 身份宣告 | iOS / Catalyst 的 Platform、Caps 与空平台服务不一致 |
| 对等加密 | 局域网 TCP 用安全密钥校验，不是 TLS。跨网依赖 `wss` |

## 9. 工程与文档债

| 项 | 说明 |
|----|------|
| 旁路 UI 库 | 业务继续用 `FlyScreen.Ui` NuGet，不在本仓复制一套控件 |
| 许可全文 | 摘要在总览；许可全文仍在 `third_party/licenses/` 与 `NOTICE.txt` |
| 非 Markdown 资产 | `docs/linux_fonts/`、`docs/mtt_vdd/` 下的拉取脚本和图片可留作维护资料，不再作为产品说明 |
| 发布说明 | 版本规则、rid、Setup 仍以根 `README.md`、`build/README.md`、`setup/README.md`、`src/FlyScreen.Relay/README.md` 为准 |

## 10. IPv6

已落地的信令字段、候选解析和部分出站拨号见 [implemented.md](implemented.md) 第 3 节。对等入站、发现和地址取值仍按 IPv4。设置页「启用 IPv6」只占位。

地址规则做成后须与 IPv4 相同：哪张网卡实际收发包，就用该网卡上实际使用的地址。不上报本机枚举到的其它地址。

| 项 | 现状 | 要做成 |
|----|------|--------|
| 启用 IPv6 开关 | 复选框仅占位，默认不勾选、不持久化 | 写入 `AppSettings` 并在「应用」后生效。关闭时发现、监听、连接、信令只走 IPv4 |
| 对等 TCP 监听 | 客户端 `15155` 绑 `0.0.0.0` | 开启后双栈监听，IPv6 入站能进握手 |
| UDP 发现 | 客户端发现绑 `0.0.0.0`，只认 IPv4 | 开启后按收到报文的网卡取本机 IPv6；宣告与回拨使用该地址 |
| 信令注册地址 | 记下连信令 WebSocket 时的本机 IPv4；hello 另枚举宣告口上的全局 IPv6 | 注册取发起连接所用网卡上实际使用的 IPv6，不再枚举其它网卡的 IPv6 |
| 代注册地址 | 取连中继节点时的本机 IPv4；候选同样可能带上枚举到的 IPv6 | 取与中继节点连接所用网卡上实际使用的 IPv6 |
| 信令 P2P | 会拨对端 IPv6 候选，但对端入站仍是 IPv4，连不通就回落中继 | 双方都开启且都有实际使用的 IPv6 时，P2P 可走 IPv6 直连 |
| 代注册回拨 | 中继节点 `DialProxiedPeerAsync` 只接受可用局域网 IPv4 | 开启后按候选里实际使用的 IPv6 回拨被代设备 |
| 主机名解析 | `NicService.ResolveHostAsync` 只取 IPv4 | 开启后可解析并拨 IPv6；关闭时保持只走 IPv4 |
| 展示 | 设备管理、信令管理页设备 IP 列只显示 IPv4 | 开启后展示实际使用的 IPv6 |
| 防火墙 / 诊断 | 一键放行按现有 TCP/UDP 端口处理 | 开启后确认 IPv6 入站也被放行，诊断能看出 IPv6 监听与拨号结果 |

## 11. 建议顺序

1. Mac / Linux：先让 Caps 反映真实能力，再补本机边缘捕获。
2. 文件传输：缓冲池、文件夹跨重启重试、遗留端通道。
3. Android：文件粘贴与前台剪贴板体验。
4. 浏览器投影：主机二维码、踢人面板；Android Host 仍后置。
5. 共享设备：Mac / Linux 枚举，以及系统虚拟播放设备。
6. 视频墙：平台清单与 FFmpeg 合流按需要再开。
7. iOS、Catalyst、Android TV、鸿蒙：先降级错误宣告，再决定是否投入。

## 12. 明确后置或不做

- 现有键鼠、发现、对等会话不新增对外端口。浏览器投影仅在功能开启后增加独立 HTTP 网关口，默认 `15157`，可在连接配置中修改。
- 投影画面不做可靠逐帧重传。
- 剪贴板图片和富文本不做断点续传。
- 应急分流不做第三条对外 TCP，除非实测单个大分块仍堵住交互。
- 键鼠、布局、剪贴板、文件、用户程序、投影都留在主程序。投影保持标题栏入口和现有 Caps。浏览器投影作为主程序内的新模式，不拆成独立工具。
