# 设备形态 × 功能矩阵

与 [ROADMAP.md](ROADMAP.md) 配套。实现与测试均以本表为准；表中「—」表示非目标，「⚠️」表示降级或二期。

## 1. DeviceClass

| 枚举 | 含义 | 典型设备 |
|------|------|----------|
| `Desktop` | 桌面形态，支持边缘布局 | Windows PC、Mac、Linux PC、**鸿蒙电脑** |
| `Phone` | 手机 | Android 手机、鸿蒙手机 |
| `Tablet` | 平板 | Android 平板、鸿蒙平板 |
| `Tv` | 电视 / 大屏 | Android TV、部分鸿蒙大屏 |
| `Unknown` | 未识别 | 按最低能力处理 |

## 2. Capability 定义

| Cap | 含义 |
|-----|------|
| `EdgeMouse` | 鼠标移出屏幕边缘切换到布局中相邻设备 |
| `AbsPointer` | 绝对指针或触控板相对移动（移动端主路径） |
| `ClipboardText` | 文本 / 富文本（Html/Rtf/Csv）/ 常见图片（PNG）；细表见 [clipboard.md](clipboard.md) |
| `ClipboardFiles` | 文件类剪贴板按需拉取（Win/Maui-Win 虚拟粘贴；其它端可半通） |
| `DirectTransfer` | 直接推送到对端路径或应用收件箱 |
| `LayoutSync` | 1×4 / 2×2 槽位布局同步 |
| `InjectInput` | 允许对端注入本机键鼠 |
| `CaptureInput` | 本机可作为主机捕获键鼠并转发 |
| `ScreenExtendHost` | 可作为投影主机（电脑：复制/扩展采集推流；手机：仅复制 MediaProjection） |
| `ScreenExtendSink` | 可作为投影从机（全屏收流）；手机**不**宣告 |

## 3. 功能矩阵（目标态）

图例：✅ 必须支持 · ⚠️ 降级 / 二期 · ❌ 不支持 · — 不适用

### 3.1 桌面 Desktop

| 能力 | Windows | macOS | Linux X11 | Linux Wayland | 鸿蒙电脑 |
|------|---------|-------|-----------|---------------|----------|
| EdgeMouse | ✅ | ✅（W1） | ✅（W2） | ❌ / ⚠️ | ✅（W5b）或 ⚠️ |
| AbsPointer | ✅ | ✅ | ✅ | ⚠️ | ✅ |
| ClipboardText | ✅ | ✅ | ✅ | ✅ | ✅ |
| ClipboardFiles | ✅ | ✅¹ | ✅¹ | ✅¹ | ⚠️→✅ |
| DirectTransfer | ✅ | ✅ | ✅ | ✅ | ⚠️→✅ |
| LayoutSync | ✅ | ✅ | ✅ | ❌ | ✅ |
| InjectInput | ✅ | ✅ | ✅ | ⚠️ | ✅ / ⚠️ |
| CaptureInput | ✅ | ✅ | ✅ | ⚠️ | ✅ / ⚠️ |
| ScreenExtendHost | ✅ | ⚠️³ | ⚠️³ | ⚠️³ | ⚠️ |
| ScreenExtendSink | ✅ | ✅ | ✅ | ✅ | ⚠️ |

穿边拖文件非独立 Cap，桌面在具备 `EdgeMouse`+文件传输时可用；见 [edge-file-drag.md](edge-file-drag.md)。

### 3.2 移动与 TV

| 能力 | Android Phone | Android Tablet | Android TV | 鸿蒙手机 | 鸿蒙平板 |
|------|---------------|----------------|------------|----------|----------|
| EdgeMouse | ⚠️ 可选² | ⚠️ 可选² | ❌ | ❌ | ❌ |
| AbsPointer（控桌面） | ✅ | ✅ | ✅ 遥控映射 | ✅ | ✅ |
| ClipboardText | ✅ | ✅ | ⚠️ | ✅ | ✅ |
| ClipboardFiles | ⚠️ | ⚠️ | ❌ | ⚠️ | ⚠️ |
| DirectTransfer | ✅ 收件箱 | ✅ | ⚠️ | ✅ | ✅ |
| LayoutSync | ✅ | ✅ | ✅ | ✅ | ✅ |
| InjectInput（被桌面控） | ⚠️→✅² | ⚠️→✅² | ⚠️ | ⚠️ | ⚠️ |
| CaptureInput（当主机） | ❌→触控板充当 | 同左 | 遥控主机 | 同左 | 同左 |
| ScreenExtendHost | ✅ 复制投屏 | ✅ 复制投屏 | — | — | — |
| ScreenExtendSink | ❌ | ❌ | ❌ | ❌ | ❌ |

² **MAUI Android（`App.Maui`）**：握手宣告 `EdgeMouse` + `InjectInput` + `LayoutSync` + `ScreenExtendHost`/`Sink`；桌面边缘切入手机后，经**无障碍服务「玄鸟键鼠注入」**派发点击/滑动（须用户授权）。完整键码注入仍受限。Kotlin 独立工程（`mobile/android`）仍为旧 Caps，不含此项。  
³ Mac/Linux 本期以 **Sink** 为主；电脑发起扩展/VDD 仍以 Windows（含 Maui-Win）为主。详见 [extended-display.md](extended-display.md)。

### 3.3 一期主路径（产品默认）

1. **Desktop ↔ Desktop**：完整键鼠 + 布局（Wayland 除外）。  
2. **Phone/Tablet → Desktop**：触控板控键鼠 + 剪贴板（文/HTML/图）+ 文件接收（MAUI：系统输入法直发对端）。  
3. **Tv → Desktop**：方向键 / 简易指针遥控。  
4. **Desktop → Phone**：MAUI Android 在开启无障碍后支持 Easy Mouse 切入与点击/滑动；完整键盘注入仍为降级。  
5. **本机用户程序（非 Caps）**：MAUI Android 可在无障碍就绪后运行脚本（`Fly.HasText` / `Ocr` / 手势等）；不参与握手能力位。见 [programs-android.md](runbooks/programs-android.md)。

## 4. 布局与槽位

- 具备 `LayoutSync` 的 Desktop / Phone / Tablet 进入 1×4 / 2×2 布局槽并参与布局顺序双向同步（须为布局成员且已连通）。
- 若未来允许多于 4 台桌面，另开版本与协议变更。

## 5. 形态差异验收要点

| 形态 | 必测 |
|------|------|
| Phone | 竖屏触控板、通知栏前台服务、杀后台恢复 |
| Tablet | 横屏触控板、分屏下可用性 |
| Tv | 仅遥控器无触控、焦点模式、无障碍说明 |
| 鸿蒙电脑 | 按 Desktop 清单；与 Win 交叉连接 |
| 鸿蒙手机 | 与 Android Phone 对标，权限文案按鸿蒙体系 |

### 3.4 Linux 无头 / CLI

| 能力 | 行为 |
|------|------|
| ClipboardText | CLI `clip set` 宣告；**无**系统粘贴体验 |
| ClipboardFiles / DirectTransfer | `send` 直传；收到写入 Inbox（`inbox` 命令） |
| EdgeMouse / Inject / Capture / LayoutSync | ❌ 不宣告 |

¹ 桌面 Mac/Linux：文件可宣告，粘贴靠「接收剪贴板文件」落 Inbox/PasteStaging，不做 Win 虚拟 HDROP。内联多格式尽力读写，见 [clipboard.md](clipboard.md)。  
Android `ClipboardFiles`：开启传文件时可物化非图 URI 后宣告；粘贴不挂系统文件剪贴板（半通）。

## 6. 修订记录

| 日期 | 说明 |
|------|------|
| 2026-10-13 | 首版 |
| 2026-10-14 | Mac/Linux 桌面 ClipboardFiles+DirectTransfer 落地；无头仅直传+文本通道 |
| 2026-10-16 | MAUI Android：`AndroidMobile` 含 EdgeMouse/InjectInput；无障碍注入；触控板 AbsPointer 主路径完善 |
| 2026-10-27 | 补充本机用户程序（Fly/OCR）说明；非 Caps |
| 2026-10-29 | 剪贴板实现对齐说明；链到 [clipboard.md](clipboard.md)；Android/Desktop 半通与尽力语义 |
| 2026-11-03 | 增补 ScreenExtendHost/Sink；Android 复制投屏；链到穿边拖 |
| 2026-12-03 | Phone/Tablet 宣告 LayoutSync；电脑↔手机布局顺序双向同步 |
