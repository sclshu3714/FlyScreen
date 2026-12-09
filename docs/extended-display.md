# 电脑扩展屏（迭代说明）

| 项 | 内容 |
|----|------|
| 文档版本 | 1.5 |
| 状态 | E1 已交付；**目标态**：整包投影为独立工具 `projection`（复制+扩展）；VDD 为其依赖（文档已写，代码未迁） |
| 范围 | **电脑↔电脑**真扩展屏；**手机↔电脑**：手机可 Host 复制投屏，亦可 Sink 全屏收流 |
| 统计日 | 2026-11-03 |

相关：[tools.md](tools.md)（权威：工具 `projection`、依赖 `virtual-display`、标题栏单入口）、[mtt_vdd/README.md](mtt_vdd/README.md)。

## 1. 产品逻辑

1. **标题栏**（最小化左侧）投影按钮 → 弹窗：先选 **投影方式**（复制 / 扩展），再选 **目标**（本机真副屏 + 双向已连接电脑）。扩展且本机缺可用 MTT / 管道未就绪时显示 **环境修复**。本机作 **Host**。
2. 投影中标题栏变为「投影中」，再点即 **停止**。
3. A **采集**（复制=所选物理屏；扩展=新建虚拟屏）经局域网推到 B；B **全屏显示**。物理屏只走复制；扩展专为多屏（虚拟桌面）。
4. 会话期内，B 从 **穿边拓扑摘除**。手机可作 Host（复制→电脑）或 Sink（全屏收电脑/其它端画面）。Mac / Linux 可发起复制（Mac 扩展走 CGVirtualDisplay；Linux 扩展能力因平台而异）。Windows 扩展用 MTT VDD。
5. **设备管理**（控制端主动）：远程 / 信令已连通机 / **电脑布局中的局域网电脑** 主按钮均为「投影」→ 弹窗按 **Host 可达** 选 Sink（直连邻居；可选「经本机中继」并入操作机邻居）→ `RequestPeerBecomeHostAsync`（可带 `RelayPeer`）请对端作 Host。本机行仍为「定位」；未入布局的局域网发现仍为「添加」。
6. **投影拓扑**：除纯信令服务外，已连通设备可互投。Host↔Sink **直连优先**；未直连但二者都连着**当前操作机**时，可启用操作机作**媒体中继**（透明转发帧/声/回控，操作机不全屏）。选择列表不展示不可达目标。多局域网前提：各网至少有一台桥接连通；不通且未开中继则不可选。

> 真扩展 ≠ 把所有电脑当成扩展屏。扩展须虚拟显示驱动新建输出；物理多屏请用复制采集。复制模式不强制 MTT。

**目标态（工具系统，见 [tools.md](tools.md) 1.0）：**

- 投影（复制+扩展）为独立工具 `projection`；**未安装则无标题栏投影入口**，不宣告投影 Caps。
- **发起端与目标端都必须已安装** `projection`，否则不能完成跨机投影（见 tools.md §2.1）。
- 每个工具标题栏只注入一项；复制/扩展/停止等为下拉；手机无「扩展」。
- VDD 为 `projection` 的 Desktop/Windows 依赖，打进同一 `.flytool`；「环境修复」只调用同一修复 API。
- 可将工具分享到布局内已连接且设备形态匹配的对端（tools.md §4.1）。
- 现网仍内置投影；迁移完成前以现网代码为准。

## 2. 分期

| 阶段 | 目标 | 验收 |
|------|------|------|
| **E0** | 协议 + 会话信令 + 文档 | Offer/Accept/Reject/Stop；Caps；未知消息忽略 |
| **E1**（本期） | Win ↔ Win / Maui-Win：第二输出 + JPEG 推流 + 从机全屏 + 穿边排除 | 有 MTT VDD 时可扩展（物理屏用复制）；停止后恢复穿边 |
| **E2** | 更低延迟（可选 H.264）、分辨率/帧率协商、失败提示完善 | 延迟与带宽可配置 |
| **E3** | Mac/Linux 从机或主机（按平台采集能力） | 能力位降级，不拖垮 Win |
| **E3b**（进行中） | Mac CG 抓屏+箭头光标；Linux X11 / Wayland(grim·PipeWire) 可作 Host | JPEG + H.264（Win MF / 跨端 SoftH264 / Mac VideoToolbox） |

## 3. 协议（`Protocol.cs`）

| MessageType | 值 | 通道 | 说明 |
|-------------|----|------|------|
| `ScreenExtendOffer` | 80 | Control | A→B 发起 |
| `ScreenExtendAccept` | 81 | Control | B→A 接受（可带从机分辨率） |
| `ScreenExtendReject` | 82 | Control | B→A 拒绝 |
| `ScreenExtendStop` | 83 | Control | 任一方结束 |
| `ScreenExtendFrame` | 84 | **Bulk** | 二进制帧：16B SessionId + w/h/seq + JPEG |
| `ScreenExtendAudio` | 87 | Bulk | PCM（声音同步） |
| `ScreenExtendInput` | 89 | Control | 从机播放器→主机回控（不复用穿边 MouseMove/KeyEvent） |

`ScreenExtendOffer` 可选字段：`AudioSync`、`RemoteControl`（旧端忽略）。

能力位（桌面 `DesktopFull` 等宣告）：

- `ScreenExtendHost`：可作为主机（创建/占用扩展输出并推流）
- `ScreenExtendSink`：可作为从机（全屏收流）

手机 Caps 宣告 **`ScreenExtendHost` + `ScreenExtendSink`**（复制投出 + 全屏接收）。

## 4. 主机第二输出策略（Windows）

业务规则：**复制** = 采集本机物理屏（主/副）；**扩展** = 仅新建虚拟屏（多屏推流），弹窗不再列出物理屏。

### 4.0 软方案：Win+P 与推流两层

Win+P「扩展」是**整机一份**拓扑（本机多块屏拼成大桌面）；飞鸟「扩展投影」是**只截取虚拟屏那一块**推到对端。二者不要混成「扩展=整机都投出去」。

| 场景 | 程序怎么做 |
|------|------------|
| 已有物理副屏 | **禁止** `DisplaySwitch /extend`；只 `SETDISPLAYCOUNT` 附加虚拟，等 IDD 自挂；真屏布局尽量不动 |
| 无物理副屏 | 虚拟进不了桌面时，才允许**一次** `/extend` 挂虚拟 |
| 投影中再插真屏 | **接受系统限制**：若 Win+P 已是扩展，真屏可能并入本机大桌面；程序**不**用 CCD 拆真屏（硬方案以后再说） |
| 推流 | 始终只采**虚拟屏** bounds；真屏进桌面 ≠ 推到对端 |
| 停投 / 任一中断 | 先撤 VDD；若本会话可能切过 Win+P 扩展且**无真屏** → `/internal` 收回「仅电脑屏幕」；**仍有物理副屏则禁止** `/internal`（含启动失败、对端断开、退出、崩溃兜底） |

```text
有真屏:  [真副屏尽量不动] + [附加虚拟] ──采虚拟──► 对端
无真屏:  必要时 /extend 挂虚拟 ──采虚拟──► 对端
         （之后若插真屏，系统可能把它并进扩展 —— 属系统行为）
```

1. 扩展开始时走 **MTT Virtual Display Driver** 管道 `\\.\pipe\MTTVirtualDisplayPipe`：`PING` → `SETDISPLAYCOUNT N`（即使已有物理副屏也**附加**虚拟屏，期望主屏+物理副屏+虚拟屏共存）。
2. **已有物理副屏时禁止** `DisplaySwitch /extend`（避免打断真屏扩展、防止虚拟屏抢 Win+P 优先级）；仅无物理副屏且虚拟屏未进桌面时才允许一次 `/extend`。分辨率/方位只改新建虚拟屏设备，不碰物理副屏。
3. 管道不可用 → 返回 `NeedEnvironmentRepair`（弹窗环境修复 → **目标态调用工具「虚拟扩展屏」的修复**）。物理副屏**不能**充当扩展就绪捷径。
4. 安装 / 修复路径（工具与弹窗共用）：离线 `v25.05.03` setup（`/VERYSILENT`）→ `winget --silent` → 启动 `VDDControl-v25.05.03` 拉管道。发布进包仅 **setup + VDDControl**（`tools/VddOffline/`；清单 [mtt_vdd/README.md](mtt_vdd/README.md)）。**不再下载** `Driver.Only`。**仅管道真正就绪**才写入 `%AppData%/FlyScreen/mtt-vdd-installed-by-app.flag`。
5. **卸载**：目标态在工具页；仅本程序安装标记存在时可「卸载并清理」。现网仍可能在投影弹窗显示卸载，迁移后弹窗不再承担卸载入口（可保留「去工具页管理」链接）。

### 4.1 工具页与感叹号（目标态）

设备管理器 → 显示适配器里，`Virtual Display Driver` 带黄色感叹号表示驱动未正常启动，工具卡片状态为 **需修复**，提供 **修复** 与 **卸载**。未出现该适配器或无安装标记时为 **未安装**（仅安装）。旁路的 `Todesk Virtual Display Adapter`、`OraylddDriver Device` 等第三方项与本工具无关，禁止当作本工具去卸。

投影扩展时的自动 / 一键「环境修复」= 触发工具 `virtual-display` 的修复实现，参数与结果一致。用户也可先在工具页手动修复再点投影开始。

### 如何在本机确认 VDD

| 位置 | 看什么 |
|------|--------|
| 工具页 → 虚拟扩展屏 | 未安装 / 已安装 / 需修复 |
| 设置 → 应用 → 已安装的应用 | `Virtual Display Driver` |
| 设备管理器 → 显示适配器 | `Virtual Display Driver` / `MttVDD`；**感叹号 = 需修复** |
| 设置 → 系统 → 显示 | 扩展后应出现额外显示器 |
| 开始菜单 | Virtual Display Driver / VDD.Control（管道常由此进程提供） |

> 说明：统一使用离线包 **v25.05.03**（`Virtual.Display.Driver-v25.05.03-setup-x64.exe` + `VDDControl-v25.05.03.exe`）。历史误下的 `VirtualDisplayDriver-*-Driver.Only.zip` 会在检测/修复时自动清理。

**投影与 Win+P（软解耦）：** 「复制 / 扩展」是网络推流语义，**不**调用 `DisplaySwitch /clone`。扩展固定「新建虚拟屏」并创建 MTT VDD；**有物理副屏时绝不** `/extend`。仅当无真副屏、虚拟头进不了桌面时，才临时一次 `/extend`（此时整机 Win+P 会变成扩展——属软方案取舍，不是「鼓励真屏并入」）。

虚拟副屏创建后会：写入 `vdd_settings.xml`（主屏分辨率置顶、`HardwareCursor=false`）→ `SETDISPLAYCOUNT` →（无真副屏时）必要时 `DisplaySwitch /extend` → **仅临时**调整该虚拟屏分辨率/方位（不写注册表、不改主屏 DPI）。

**严禁影响主屏/真副屏：** 自建虚拟屏会话停止时：先 `count→0` + `SETDISPLAYCOUNT 0`。若停后**仍无物理副屏**（含真屏已拔、或 xml 已是 0 但拓扑仍挂着虚拟屏），再用 `/internal` 拆掉残留虚拟桌面；**当前仍有物理副屏则禁止** `/internal`。复制（物理屏）会话不接管拓扑。

**安装路径说明：** MTT 官方 setup 默认装到 `C:\VirtualDisplayDriver`（非本程序自选）。本程序离线包/控制台在 `%AppData%\FlyScreen\VddOffline`。勿手动删 `C:\VirtualDisplayDriver`，易导致驱动残缺；卸载请走投影环境修复里的卸载或系统「已安装的应用」。

**环境检测只读：** 打开投影弹窗时的检查不得调用 `DisplaySwitch` / `EnsureVirtualMonitorVisible`；虚拟屏仅在用户点「开始」且选扩展时创建。检测阶段反复改拓扑会导致 DWM/显示驱动卡死至需重启。

**扩展方位：** 新建虚拟屏时，以连接布局中「投影目标电脑」相对本机的槽位为准（`LayoutPeerDirection`）临时摆放。

采集：按用户所选监视器边界抓取（DXGI H.264 或 GDI JPEG）→ **叠加软件光标**（BitBlt 本身不含指针）。

投影弹窗提供**采集显示器**与**分辨率/缩放**：复制默认主屏（可选各物理屏）；扩展仅「新建虚拟屏」。手机端仅「复制」：系统 MediaProjection 授权 → 前台采集 → Offer/Accept → JPEG 推到电脑全屏；无扩展/环境修复。

## 5. 从机行为（接收投影）

- 桌面端（Win / Maui-Win / Mac / Linux）默认 **自动 Accept** Offer；手机拒绝。
- Accept 时上报本机主屏分辨率；打开 **置顶全屏** 窗，首帧前显示「等待投影画面…」。
- 帧走 Bulk（无 bulk 时回退控制通道）；Esc / Alt+F4 / 关窗发送 `ScreenExtendStop`；进程退出尽力通知，杀进程靠断连。
- 主机收到 Stop/断连：停采集、**恢复本机声音**（若开了声音同步）、释放虚拟副屏并恢复主屏（与本机点「停止」同等）。
- 会话中：**从机**禁用本机 EasyMouse 穿边，并从各端穿边拓扑摘除；穿边拖文件亦拒绝该对端（见 [edge-file-drag.md](edge-file-drag.md)）。**主机**仅摘除 Sink，仍可与布局中其它电脑穿边。
- 断连视为 Stop。验证收流可不装 VDD：主机选「复制」推主屏即可。

### 5.1 声音同步

投影弹窗勾选「声音同步」→ Offer 带 `AudioSync`：

| 角色 | 行为 |
|------|------|
| Host | `IProjectionAudioEngine.TryStartCapture`：采集本机播放 PCM，并尽量让本机扬声器静音；经 Bulk `ScreenExtendAudio` 推送 |
| Sink | `TryStartPlayback` + `SubmitPlayback`：按采样率/声道播放 s16le |
| 结束 | Host/Sink 停采集与播放；**Esc 退出时 Host 声音恢复**（Win / Maui-Win / Android / Mac / Linux 各有引擎） |

实现：`ProjectionAudioBridge` + 各端 `*ProjectionAudio`（如 `WindowsProjectionAudio`、`AndroidProjectionAudio`、`MacProjectionAudio`、`LinuxProjectionAudio`）。

### 5.2 去黑边

弹窗「去黑边」：Sink 播放器裁掉帧四周黑边（`ProjectionBlackBorder` / `ProjectionCropHold`）。开启远程控制时，播放器归一化坐标先按裁切矩形映射回原帧再注入 Host。

## 6. 工程落点

| 层 | 路径 |
|----|------|
| 文档 | `docs/extended-display.md`（本文） |
| 协议 / 会话 / 目标模型 | `FlyScreen.Core`：`MessageType`、`ScreenExtendService`、`ProjectionTarget`、`DisplayProjectionMode` |
| Win32 采集 / VDD / 环境 | `FlyScreen.Windows`：`ScreenExtend/*`（含 `MttVddEnvironment`、`MttVddInstaller`） |
| 离线包（共用） | `tools/VddOffline\`（WPF/Maui-Win 全量；Mac/Linux 仅 README） |
| WPF 主机/从机 UI | `FlyScreen.App.Windows`（弹窗 + 标题栏） |
| Maui 电脑端 | `FlyScreen.App.Maui` + `Platforms/Windows` |
| Maui 手机 Host | `Platforms/Android`：`FlyScreenMediaProjectionService` + `AndroidScreenExtendHostController` |
| Mac / Linux UI | `FlyScreen.App.Desktop` + `FlyScreen.App.Mac`（CG 抓屏，可发起）/ `FlyScreen.App.Linux`（X11 / PipeWire-grim，可发起） |
| Linux 采集 | `FlyScreen.Linux/ScreenExtend`：`X11ScreenCapture`、`PipeWireScreenCapture`、`LinuxProjectionHost` |
| Mac 采集 | `FlyScreen.Mac/ScreenExtend`：`MacScreenCapture`（CG）；`MacScreenCaptureKit`（SCKit 占位，待原生桥） |

## 7. 会话互斥（Host 单路 / Sink 多路）

- **Host**：同一时刻本机最多一路推流；再发起或再被投过来 → 拒绝 `busy-host`。
- **Sink（播放器）**：可并发接收多路，一窗多 Tab；标题栏「+」可追加设备（排除本机与已在 Tab 的对端）。本机有 Sink 时不可再作 Host。
- 关 Tab / 非全屏 Esc / 工具条「结束投影」只停当前路；最后一 Tab 关窗。全屏 Esc 仅退全屏；全屏 Tab / 工具条「⇄」循环切 Tab。
- 回控与声音只作用于**当前激活 Tab**。
- 发起端收到拒绝时仍弹窗/状态栏中文提示。旧端 `busy` / `busy-sink` 仍兼容。

## 8. 远程控制（Sink→Host 回控）

投影弹窗「远程控制」与「声音同步」同级；Offer 带 `RemoteControl`。开启后：

- **仅从机全屏播放器**在激活/焦点内采集键鼠，坐标相对 Uniform 画面内容区归一化；黑边不转发；Esc 只停投影。
- 主机把 `ScreenExtendInput` 映射到采集区后注入：**不**走穿边 `EnsureAcceptsRemoteInput`。Win/Maui-Win 注入采集监视器矩形；Android 手机 Host 走无障碍手势（需开启「玄鸟键鼠注入」）。开启「去黑边」时，回控坐标先按裁切矩形映射回全屏再注入。
- **回控剪贴板（非穿边）**：远程控制开启时，播放器内 `Ctrl+V` 先经 `ScreenExtendClipboard` 把本机内联剪贴板推到 Host 再注入粘贴；Host 上经回控 `Ctrl+C`/`Ctrl+X` 后把主机剪贴板回传到播放器本机。不广播布局宣告，与穿边共享剪贴板分离。当前覆盖 Text/Html/Rtf/Csv/Png（Win / Maui-Win）。
- **工具化后（见 [tools.md](tools.md) §5.5.10）：** 无障碍注入仍由**主程序**执行；投影工具只声明会话需要远程控制，MUST NOT 持有无障碍引用。
- Host 回控走独立 `ScreenExtendInput`，**不**整机暂停 EasyMouse；仅 Sink 仍从穿边拓扑摘除，主机可继续穿到其它布局机。Android 回控期间也不被触控板页屏蔽。
- **中途热更（2026-12）：** Sink 播放器 Tab「智能」菜单可改分辨率/帧率/画质/去黑边（`ScreenExtendSettingsUpdate`，不断开）；同步声音/远程控制若会话已开可直接开关，未开则 `ScreenExtendFeatureRequest` 申请，Host 右下角 Toast（5s）+ 主窗消息角标同意后立即启用。Android Sink 全屏收流，远程控制开启时触控回传。Mac/Linux 可作 Sink；Host 回控：Win / Maui-Win / Mac / Linux / Android。

## 9. 非目标（本期）

- 手机作「真扩展」虚拟副屏（仍仅复制 Host + 收流 Sink）、有线 USB 扩展协议、HDR。
- Mac ScreenCaptureKit 原生桥、Linux 完整 libpipewire 拉流。
- 设置页勾选扩展；「仅电脑屏幕 / 仅第二屏幕」作为发起方式（Internal 仅停止时系统侧使用）。
- 用普通 `MouseMove` 冒充穿边被控。
- 多路 Host 推流；多跳网状转投（**操作机一跳媒体中继**已支持，见 §1.5–6）。

## 10. 修订记录

| 日期 | 说明 |
|------|------|
| 2026-12-02 | 投影拓扑：ReachablePeers + 按 Host 可达过滤 Sink；可选操作机一跳媒体中继（Offer.FinalSinkPeer / HostRequest.RelayPeer）；主窗可投已连通信令对端 |
| 2026-12-02 | 设备管理：布局中的局域网电脑也显示「投影」，控制端可主动请对端 Host 推到所选 Sink（与远程/服务同路径） |
| 2026-12-01 | 投影智能菜单热更：SettingsUpdate/FeatureRequest/SessionState；主窗消息中心+角标+5s Toast；推翻「中途改 RC 非目标」 |
| 2026-12-03 | 停投/中断：无真屏时 `/internal` 收回仅电脑屏幕；有真屏禁 `/internal`；修 ProcessExit 误切与 Ensure 失败未收拢 |
| 2026-12-03 | 软方案：有真屏禁 `/extend`；无真屏才临时 `/extend`；推流只采虚拟；文档/弹窗写清 Win+P 全局限制；不做 CCD 拆真屏 |
| 2026-11-30 | Host 投影（含回控）不再整机暂停 EasyMouse；只摘除 Sink，保留与其它布局机穿边 |
| 2026-11-30 | 全端 H.264：`FlyScreen.H264`（OpenH264）+ Mac VideoToolbox；Win 仍 MF 硬编/软解；协商钩子 Jpeg\|H264 |
| 2026-11-30 | Android：停用 OpenH264（探测会 SIGABRT）；Sink 改 MediaCodec 解 H.264；Host 暂 JPEG |
| 2026-11-30 | Android Sink：改回仅 JPEG + Bitmap 原地刷新防闪/花屏；双指缩放拖移、双击复位 |
| 2026-11-13 | Sink 多路并发 + 播放器多 Tab（+ 添加 / 关单路 / 全屏 Tab 切换）；Host 仍单路 |
| 2026-11-03 | 目标态对齐 tools.md 1.0：投影整包独立工具；VDD 为依赖；标题栏单入口 |
| 2026-11-03 | 目标态：VDD 安装/修复/卸载迁工具页；投影环境修复 = 调用工具修复；感叹号 = 需修复；**未改代码** |
| 2026-11-03 | 文档补齐声音同步 / 去黑边 / Esc 恢复声音；链到穿边拖互斥 |
| 2026-11-02 | 投影 1 对 1 互斥：Busy Host/Sink 拒绝与中文提示；禁止接收中再发起、禁止投向忙端 |
| 2026-11-02 | 投影弹窗远程控制：Offer.RemoteControl + ScreenExtendInput；播放器内回控（Host 整机暂停 EasyMouse 已于 2026-11-30 改为仅摘除 Sink） |
| 2026-11-02 | Android 手机 Host 接入 ReverseInput：从机播放器键鼠经无障碍注入本机 |
| 2026-11-02 | 去黑边回控：裁切画面 0..1 映射回原帧，避免指针与画面错位 |
| 2026-10-29 | 首版；对齐产品「真扩展 + 会话摘除穿边」；启动 E1 Win/Maui-Win |
| 2026-10-29 | UI：行为勾选 + 目标下拉 + 四种系统投影；点应用生效 |
| 2026-10-30 | 应用后立刻 Ensure 本机第二输出；缺 MTT 时明确提示 winget 安装；不依赖对端 Accept |
| 2026-10-30 | 取消设置页扩展屏；标题栏投影弹窗（目标+四种方式+开始/取消）；Win/Maui-Win/Desktop 同步 |
| 2026-10-30 | UX 收敛：方式仅复制/扩展；目标=真副屏+双向电脑；扩展按需环境修复（VddOffline→winget）；标题栏投影中可停 |
| 2026-10-30 | 记录本程序是否安装 MTT；仅本程序安装时弹窗可卸载清理；投影弹窗加窗体图标 |
| 2026-10-30 | 扩展到对端电脑时，虚拟副屏方位对齐连接布局（Win/Maui-Win） |
| 2026-10-30 | VddOffline 置于 `tools/VddOffline`；各端独立引用，`src` 保持纯代码 |
| 2026-10-30 | 修复投影破坏主屏：停用 /internal 与 DPI API；主屏快照恢复（Win/Maui-Win） |
| 2026-10-30 | 从机 Esc/关窗/退出/断连时主机同等停止投影并释放副屏 |
| 2026-10-30 | 环境检测改为只读：禁止在弹窗检测时 DisplaySwitch/建副屏（曾导致整机卡死） |
| 2026-10-30 | 扩展采集叠光标；副屏对齐主机主屏分辨率；禁止回退抓主屏 |
| 2026-10-30 | 投影弹窗增加分辨率/缩放；扩展副屏可独立于主屏；手机仅复制 |
| 2026-10-30 | 停投：VDD 释放后 /internal 收回窗口再恢复主屏快照；帧内光标按系统尺寸绘制 |
| 2026-10-30 | Maui-Win 关窗=隐藏托盘；手机投影入口在触控板顶栏（设置页窄屏顶栏亦有） |
| 2026-10-30 | 手机→电脑复制投屏：`ScreenExtendHost` + MediaProjection 采集；仍拒绝作 Sink |
| 2026-11-30 | 手机 Sink：Caps + 全屏 JPEG 收流；Linux Host（X11/grim）；跨端互投（JPEG） |
