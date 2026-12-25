# 穿边拖文件（跨屏拖放）

| 项 | 内容 |
|----|------|
| 文档版本 | 1.2 |
| 状态 | 电脑四端完整：Win(WPF) / Maui-Win / Mac / Linux |
| Core | `EdgeFileDragService` + `MessageType.EdgeDrag*` |
| 统计日 | 2026-11-23 |

**模型：** 源机拖文件 → 穿边 → 跟手提示 → 松开 → 目标目录直传。扩展屏对端不参与。关联 [clipboard.md](clipboard.md)。

---

## 1. 协议

| MessageType | 值 | 说明 |
|-------------|----|------|
| `EdgeDragHover` | 88 | 跟手提示 |
| `EdgeDragPull` | 108 | 控制端请被控源端交出正在拖的文件 |
| `EdgeDragOffer` | 109 | 源端对 Pull 的回执 |
| `EdgeDragRelease` | 110 | 控制端松手或取消 |
| `EdgeDragRetarget` | 111 | 被控拖出后光标换到另一台 |
| `EdgeDragQuery` | 85 | 询放下目录 + 同名元数据 |
| `EdgeDragPlace` | 86 | 目录 + Action |

---

## 2. 各端落点

| 端 | 捕获 | 跟手 | 冲突 | 放下目录 |
|----|------|------|------|----------|
| Win(WPF) | `EdgeFileDragCapture` | `EdgeFileDragCue` | 冲突对话框 | `WindowsDropFolder` |
| Maui-Win | 同 Win | 同左 | 同语义 | `WindowsDropFolder` |
| Mac | `EdgeFileDragOverlay` | `MacEdgeDragPointer` | 冲突对话框 | `MacDropFolder`（Finder） |
| Linux | `LinuxXdndEdgeCapture`（原生 XDND 贴边条） | `X11EdgeDragPointer`（含 XWayland） | 同左 | `LinuxDropFolder` |

---

## 3. 电脑端 × 电脑端（全部完整）

| 源 \\ 目标 | Win(WPF) | Maui-Win | Mac | Linux |
|------------|----------|----------|-----|-------|
| **Win(WPF)** | 完整 | 完整 | 完整 | 完整 |
| **Maui-Win** | 完整 | 完整 | 完整 | 完整 |
| **Mac** | 完整 | 完整 | 完整 | 完整 |
| **Linux** | 完整 | 完整 | 完整 | 完整 |

实现要点：

- Mac：始终挂 `MacEdgeDragPointer`；未授辅助功能时打开系统设置引导，仍跟手。  
- Linux Wayland：工厂优先 `X11InputInjector`（XWayland），跟手与 X11 同等完整。  
- 落点：Win 资源管理器；Mac Finder 前窗；Linux Nautilus/Dolphin/Thunar 尽力解析后回落桌面。

---

## 4. 行为

1. 松开才传文件体。  
2. 同名冲突在目标机。  
3. 占用：FileAbort / 等待 Accept。  
4. 投影会话对端拒绝拖入。  
5. 松开后本次拖拽结束：须重新按下左键才会再捕获/穿边复制（避免吞掉 UP 后键态粘滞导致空移再穿边误触发）。
6. 管理员进程下 OLE 接收条经常读不到资源管理器拖放，改读按下时所在窗口的**当前活动标签**选中项；Win11 多标签共用 HWND，禁止串读其它标签里上次留下的选中项。放下目录同样只认光标下窗口的活动标签。
7. 人坐在 A 上、鼠标已穿到 B：B 必须记下注入鼠标拖起的文件。光标带着左键离开 B 时，A 向 B 发 `EdgeDragPull`，B 接手为源端。之后光标可再跨过 C、D 等中间电脑，A 每次换机发 `EdgeDragRetarget`；松手时 `EdgeDragRelease` 带上最终停留机器，B 向那一台询问放下目录。布局里任意一台都可以这样拖到任意另一台。

---

## 5. 修订记录

| 日期 | 说明 |
|------|------|
| 2026-12-25 | 被控拖出后可再跨过多台电脑：Retarget 跟手，Release 按最终停留机器放下 |
| 2026-12-25 | 被控端捕获注入拖拽；控制端回本机时 Pull，源端 Offer 后再由控制端 Release 放下 |
| 2026-12-25 | Linux 改用原生 XDND 贴边条捕获拖出文件；Avalonia 11.3 在 X11 上接不到系统文件拖放 |
| 2026-12-25 | Mac Overlay 同时读 DataTransfer / Drop，避免 DragOver 尚未给出路径时拖不出本机 |
| 2026-12-25 | Maui 放下时跳过本进程 WinUI 窗口，避免 WPF→Maui 得到空目录 |
| 2026-12-25 | WPF 键鼠钩子改到独立泵线程；贴边等路径 1.8s；收起接收条不清已捕获路径 |
| 2026-12-25 | WPF 钩子线程不再同步扫 Shell；选中项只走后台预读，避免拖不出本机 |
| 2026-12-25 | Win11 多标签只读活动标签选中项与放下目录，避免沿用其它标签旧选择 |
| 2026-11-24 | 松手后结束拖拽会话；钩子维护左键态，禁止空移再穿边二次复制 |
| 2026-11-23 | 四端互拖全部完整；Wayland→XWayland；Mac 始终跟手 |
| 2026-11-03 | 首版 |
