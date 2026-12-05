# 业务 UI → FlyScreen.Ui 替换可行性（方案验证）

> **范围**：`src/FlyScreen.App.Windows` / `Maui` / `Desktop`、`src/Tools/*/Ui.*`、`setup/*`，以及过渡期仍被引用的 `src/Controls`、`src/Theme`。  
> **唯一目标库**：本仓库 `ui/FlyScreen.Ui`。命名空间 `FlyScreen.Ui*` **一律按本库理解**（替换目标）；`src/Controls` / `src/Theme` 仅为历史实现落点，**计划移除**，不是长期双轨。  
> **验收约束**：替换后 **视觉保持不变**；达不到则记入本文，**不假装可替换**。  
> **本文性质**：只做方案与缺口记录；不修改业务代码。对标 WPF-UI 进度见 [wpfui-parity.md](wpfui-parity.md)。

---

## 0. 迁移前提（必读）

| 项 | 约定 |
| --- | --- |
| `src/Controls` | **待移除**。其中的控件能力须迁入 `ui/FlyScreen.Ui`（或确认由已有库控件等价承接）后删除工程引用与目录。 |
| `src/Theme` | **待移除**。色板 / Style Key / 图标目录须由本库 `ThemeService` + 控件默认模板承接（或先在本库内补齐视觉对齐能力）后删除。 |
| 命名空间 | `FlyScreen.Ui` / `FlyScreen.Ui.Wpf` / `Maui` / `Avalonia` / `FlyScreen.Ui.Theme*` 等 **以 `ui/FlyScreen.Ui` 为归属**。阅读业务代码时，把这些命名空间当作「应指向本库」的替换面，不要当成「旧库永久 API」。 |
| 成功标准 | App / Tools / Setup **零引用** `src/Controls` 与 `src/Theme`，且主路径 UI **视觉与现网一致**。 |
| 非目标 | 领域表面（编辑器、投影帧、托盘菜单体、媒体播放器等）不强制「整页进库」；周边表单控件仍须改用本库。 |

```text
过渡期（现状）                         目标态
App ──► src/Theme + src/Controls  →  App ──► ui/FlyScreen.Ui.*（同名命名空间）
     └► App 内嵌领域表面                   └► App 内嵌领域表面（保留）
                                        src/Theme、src/Controls 删除
```

---

## 1. 结论（一句话）

在「视觉零变化」前提下：**尚不能**仅靠现有 `ui/FlyScreen.Ui` 能力立刻删掉 `src/Theme` / `src/Controls` 并完成全部替换。  
标准表单/部分导航可迁；但 **Theme 里的业务 Style Key**、**Controls 里的复合控件**、以及 **App 内嵌定制条** 仍有缺口——这些缺口必须先补进本库（或明确接受改版），才能移除旧目录。

| 判定 | 含义 |
| --- | --- |
| 可替换（需皮肤/API 对齐） | 本库已有对等控件；须把现网色板/圆角/高度对齐到库主题后像素级验收，再切引用 |
| 须迁入本库（旧 Controls/Theme 能力） | 现网依赖、本库暂无；**移除旧目录前的阻塞项** |
| 不可进库（领域/宿主） | 非通用控件职责；旧 Theme/Controls 移除后仍留在 App/平台，库只提供周边控件 |
| 布局容器 | `Grid` / `StackPanel` / `Border` / `Canvas` 等不属「控件库替换」范围 |

---

## 2. 命名空间与工程对照（按「替换目标」阅读）

业务 csproj **当前仍引用** `src/Controls` / `src/Theme`，但命名空间与本库冲突/同名——文档与后续迁移一律按下表理解：

| 命名空间 / 能力（阅读时） | 过渡期落点（待删） | 替换目标（本库） |
| --- | --- | --- |
| `FlyScreen.Ui.Wpf` / `Maui` / `Avalonia` 控件 | `src/Controls/FlyScreen.Ui.*` | `ui/FlyScreen.Ui/src/FlyScreen.Ui.*` |
| 主题字典 / 色板 / Style | `src/Theme/FlyScreen.Ui.Theme*` | 本库 `ThemesDictionary` / `ThemeService` / 控件模板 |
| 图标 `IconCodes` / Path | `src/Theme/.../Icons` | 本库 `FlyScreen.Ui.Icons` |
| `SecurePasswordBox` | 旧 Controls | 本库 `PasswordBox`（须视觉对齐）或迁实现 |
| `FlyPathBreadcrumbBar` | 旧 Controls | 本库 `PathBreadcrumbBar` |
| `ButtonEdit` / `LoadingOverlay` / `MauiDialogShell` / `ButtonHelper` | 旧 Controls | **本库尚缺** → 见 §5（迁入后再删旧工程） |
| App `FlyBreadcrumbBar` | App 内嵌 | 本库 `CapsuleBreadcrumbBar` |

| 项 | 过渡期现状 | 目标（本库） |
| --- | --- | --- |
| 主题接入 | `WpfTheme` / `FlyTheme` / Avalonia 合并字典 | `ThemesDictionary` + `ControlsDictionary` / `ThemeService` |
| 按钮外观 | `PrimaryBtn` / `NormalBtn` / `SoftBlueBtn` / `SoftWarnBtn` / `NetIconOpBtn`… | `ControlAppearance` + 必要时扩展 Appearance/模板以贴合现网 |
| 色板键名 | `Blue` `Text` `Line` `CardBg` `WinBg`… | `AccentBrush` `TextPrimaryBrush` `ControlStrokeBrush`…（可在本库内做别名，但旧 Theme 工程仍要删） |
| 默认按钮尺寸 | 高约 34、圆角 8（`Fly.Button`） | 须校准到现网；禁止未对齐的 Fluent 默认尺寸直接上线 |

**关键风险**：只改 ProjectReference、不把 Style/复合控件能力收进本库，**观感必漂或编译缺口**。Light 色板数值大体同源，但资源名与模板不同，不能假设「换引用即等价」。

---

## 3. 业务 UI 面清单（摘要）

### 3.1 Windows（WPF）

| 面 | 路径 | 职责 |
| --- | --- | --- |
| 主窗 | `MainWindow.xaml` | 侧栏导航、设备墙、网络/共享/安全/程序/工具/日志/关于；自绘标题栏 |
| 对话框/子窗 | `ConfirmDialog` `ProjectionDialog` `RemoteBindDialog` `ProgramAdd*` `ProgramSettings*` `ProgramEditor*` `ProgramFlySettings*` `LogDateRangeDialog` `DirectTransferWindow` `AppMessageWindow` `ProjectionFeatureToastWindow` | 表单/投影/编辑器/Toast |
| 屏扩 | `Services/ScreenExtend/ScreenExtendSinkWindow.xaml` | 扩展屏接收表面 |
| 托盘 | `Tray/TrayContextMenuWindow.cs` `UnlockPasswordsDialog.cs` | 自定义托盘菜单、解锁密码 |
| 工具壳 | `Tools/Ui/*` | 卸载对话框、Tool 宿主 bootstrap |
| 组字 | `Services/Input/RemoteCompositionHost.cs` | 远程 IME 浮层（非库控件） |

**主窗 XAML 控件量级（约）**：`Button` 118、`TextBlock` 187、`Path` 69、`ComboBox` 23、`CheckBox` 25、`TextBox` 27、`RadioButton` 23、`ListBox`/`ListView`/`DataGrid` 少量、`avalonedit:TextEditor` 1。

### 3.2 Desktop（Avalonia）

与 Win 镜像的 `*.axaml` 面 + `WinParity` / `ComboBoxWheel` 主题；过渡期依赖 `src/Controls` + `src/Theme.Avalonia`（均待删）。含 `TextEditor`（AvaloniaEdit）。

### 3.3 Maui

| 面 | 说明 |
| --- | --- |
| `MainPage.xaml` + 大体积 code-behind | 主壳；大量运行时拼装 |
| `ProgramEditorPage` / `ProgramAddPage` / `ConfirmPage` / `DirectTransferPage` / `PhoneTouchpadPage` | 编辑器、对话框页、触控板 |
| `*Page.cs` 对话框 | `ProjectionDialogPage` `RemoteProjectDialogPage` `LogDateRangePage` `ProgramSettingsPage` 等，普遍包 `MauiDialogShell`（须迁本库或改用 ContentDialog 宿主且视觉对齐） |
| Platforms/Windows | 托盘 Popup、窗口 chrome、投影 TitleBar、剪贴板 |
| Platforms/Android | 投影 Sink、IME Proxy、MediaProjection |

### 3.4 Tools / Setup（同属替换范围）

| 区域 | 过渡期依赖（须由本库承接后删旧库） |
| --- | --- |
| FileVault 三端 UI | `SecurePasswordBox`、`FlyPathBreadcrumbBar`、`MauiDialogShell` |
| VideoWall 三端 UI | `LoadingOverlay`、播放 Slider 主题（`PlaybackSeekSlider` 等）、媒体表面 |
| PortProxy / SharedDevices Maui | 对话框壳、下拉自绘 |
| `setup/FlyScreen.Setup` / Installer / Uninstaller | `ButtonEdit`、`SecurePasswordBox`、旧 `WpfTheme`、安装向导 `CarouselView` |

---

## 4. 可替换候选（须视觉验收后再切引用）

下列本库已有对等类型；**仅当**主题/尺寸对齐 + 并排验收通过后，才可从旧 Theme 样式迁走。

| 现网用法（命名空间按本库理解） | 本库对应 | 视觉/API 注意 |
| --- | --- | --- |
| `PrimaryBtn` / 默认按钮 | `Button` + `Appearance=Primary` / `Secondary` | 高度 34、圆角 8、Padding 须对齐现网 `Fly.Button` |
| `TextBox` + 主题 | `TextBox` | Placeholder、边框色、聚焦描边 |
| `SecurePasswordBox` | `PasswordBox` | 结构相近；Tip、Height 36/圆角 6 等需对齐 |
| `CheckBox` / `ComboBox` | 同名 | 下拉须 `PopupBackground` 实心；Maui Combo 为自绘近似 |
| 开关类 | `ToggleSwitch` | — |
| 通用进度 | `ProgressBar` / `ProgressRing` | VideoWall 短弧 Loading 见 §5 |
| `FlyPathBreadcrumbBar` | `PathBreadcrumbBar` | 类名/事件迁移；地址栏描边与折叠须对比 |
| App `FlyBreadcrumbBar` | `CapsuleBreadcrumbBar` | `BreadcrumbSegment` → `CapsuleBreadcrumbSegment` |
| 简单确认框 | `ContentDialog` / `MessageBox` | 现网 `DlgCard`/`DlgTitleBar`/`DlgFooter` 须在本库复刻或扩展 |
| 图标 Path | `SymbolIcon` / `FontIcon` | `Geo*` 须迁入 `FlyScreen.Ui.Icons`（随 Theme 删除） |
| 列表壳 | `ListBox`/`ListView`/`DataGrid` | 行悬停、传输列表项、表头分割线 |
| 滚动条 | `DynamicScrollBar`/`Viewer` | 对齐现网滚动条；Maui 近似 → 风险 |
| 窗壳（长期） | `FluentWindow` + `TitleBar` | 现网自绘 `TitleBarBtn`/`ChromeBtn`；换壳单独验收 |

**不可靠映射（迁库前须先补 Appearance/模板）：**

| 现网 Style（出自待删 Theme） | 本库现状 | 原因 |
| --- | --- | --- |
| `SoftBlueBtn` | 无同名 Appearance | 浅蓝底 + 蓝描边 + 蓝字 |
| `SoftWarnBtn` | `Caution` 不等价 | 黄底描边需扩展 |
| `NetIconOpBtn` / `Warn` | 无 | 行内 28px 级图标钮 |
| `SegBtn` / `SegBtnActive` | 无分段控件 | 布局模式切换条 |
| `SideNavBtn*` / `NavBtn` | `NavigationView` 默认不等价 | 业务侧栏 Radio+图标定制 |
| `Dlg*` 整套 | ContentDialog 默认模板 | 对话框壳须对齐现网 |
| `PlaybackSeekSlider` / Volume | 无 | VideoWall 播放条 |
| `EditorToolBtn` / `LogToolBtn` 等 | ToolBar 不等价 | compact 图标工具条 |

---

## 5. 移除 `src/Controls` / `src/Theme` 前的阻塞缺口

下列能力目前只在待删工程中；**必须迁入本库或由本库已有控件证明视觉等价**，否则不能删除旧目录。

### 5.1 待迁入本库的 Controls 能力

| 缺口 | 使用处 | 视觉/行为要点 | 移除旧库前动作 |
| --- | --- | --- | --- |
| **ButtonEdit** | Setup、卸载 Schema、部分工具对话框 | 单边框；左 Text/Password；右多按钮（OpenFile/OpenFolder/Custom） | 迁入本库三端 |
| **LoadingOverlay** | VideoWall 等 | 半透明遮罩 + 短弧旋转 + 可选文案 | 迁入本库；勿用 ProgressRing 自拼冒充 |
| **MauiDialogShell** / **MauiDialogLayout** | Maui 模态页 | 页底透明 + 壳内遮罩 + 顶栏标题一次出现 | 迁入本库或扩展 ContentDialog 宿主至视觉等价 |
| **ButtonHelper** + **ButtonChrome** | Maui 编辑器工具条等 | 原生 Button 附加 Icon/ContentLayout/TextMode | 用本库 `Button.Icon` 等全面替换并验收；不足则补 API |
| **OsPictureInPictureBridge** | Maui 视频 PiP | 系统画中画桥接 | **不进通用控件库**；迁到 App/工具平台层后随 Controls 删除 |
| App **FlyBreadcrumbBar** | 三端主窗面包屑 | 胶囊 + Chevron | 改为本库 `CapsuleBreadcrumbBar`，删除 App 副本 |

### 5.2 待迁入本库的 Theme / Style 能力

删除 `src/Theme` 前，下列现网 Style Key **不能悬空**——须变为本库控件默认外观、Appearance 扩展，或本库内的兼容资源（仍属本库，不是保留 Theme 工程）：

- 按钮：`PrimaryBtn` `NormalBtn` `SoftBlueBtn` `SoftWarnBtn` `IconActionBtn` `NetIconOpBtn*` `SegBtn*` `SideNav*` `TitleBarBtn*` `ChromeBtn*` `Dlg*Btn` `Editor*Btn` `LogTool*` `ProgIconBtn`…
- 表面：`Card` `CardList` `DlgCard` `DlgTitleBar` `DlgFooter`…
- 列表：`ListRow` `TransferListItemStyle` `XferRowProgressBar`
- 播放：`PlaybackSeekSlider` `PlaybackVolumeVerticalSlider` 及色刷
- 几何图标：`Geo*` → `FlyScreen.Ui.Icons`

### 5.3 跨端近似（切引用时的验收风险）

摘自 [wpfui-parity.md](wpfui-parity.md)：Maui/Avalonia 上 Password、Combo/Date/Time、RichText、ProgressRing、滚动条、Dialog Overlay、NotifyIcon、FluentWindow 等为「已对齐 *」近似实现——**删除旧 Theme 后更依赖本库模板**，须按端做截图验收，不能只编过 WPF。

---

## 6. 不可进库（领域 / 第三方 / 宿主）

这些 **不阻塞** 删除 `src/Controls`/`src/Theme`（除非它们误放在旧 Controls 里，如 PiP 桥应挪到平台层），也 **不应**塞进通用控件库。

| 类别 | 代表 | 说明 |
| --- | --- | --- |
| 代码编辑器 | AvalonEdit / AvaloniaEdit、断点/补全/高亮 | 第三方表面；周边按钮用本库 |
| 投影 / 屏扩 | Sink 窗、帧表面、投影 TitleBar | 会话宿主 |
| 远程输入 | `RemoteCompositionHost`、触控板、IME Proxy | 协议浮层 |
| 托盘菜单体 | `TrayContextMenuWindow`、Maui Tray Popup | 可用本库 `NotifyIcon` 挂托盘，菜单视觉仍属 App |
| 拖拽叠加 | EdgeFileDrag overlay / cue | 跨屏提示层 |
| 媒体墙播放器 | VLC/后端、PiP、DLNA | 媒体表面；Loading/路径栏等周边进库 |
| 文件柜壳 | 列表/拖放/窗 chrome | 业务壳；路径栏等用本库 |
| 安装器轮播 | `CarouselView` | Setup 自留或另议；非 Theme/Controls 核心 |
| 布局与装饰 | `Grid`/`StackPanel`/`Border`/`Path`/`Canvas`/`Image` | 保留 |

---

## 7. 分端：删旧库可行性

| 端 | 表单/对话框 | 主壳 | 领域表面 | 今日能否删 `src/Theme`+`src/Controls` 且视觉不变 |
| --- | --- | --- | --- | --- |
| WPF App | 中高（先补 Soft*/Dlg/ButtonEdit） | 中 | 低 | **否** |
| Avalonia Desktop | 同左 | 中 | 低 | **否** |
| Maui | 中低（DialogShell/滚动/输入） | 低 | 低 | **否** |
| Tools | 复合控件依赖多 | — | 媒体/文件柜 | **否** |
| Setup | ButtonEdit/密码框 | 向导专用 | — | **否** |

---

## 8. 推荐迁移顺序（实施时；本文不改代码）

1. **本库视觉贴合现网**：高度/圆角/Soft* / Dlg 壳 / 色板别名（能力落在本库，不是保留 Theme 工程）。  
2. **迁入阻塞控件**：`ButtonEdit`、`LoadingOverlay`、Maui DialogShell；PiP 桥挪出 Controls。  
3. **切 App/Tools/Setup 引用** → `ui/FlyScreen.Ui`；命名空间保持 `FlyScreen.Ui*`。  
4. **面包屑**：Path / Capsule 全面改用本库；删 App 内 `FlyBreadcrumbBar`。  
5. **主壳** TitleBar/侧栏单独验收。  
6. **确认零引用后删除** `src/Controls`、`src/Theme` 目录与解决方案项。  
7. 领域表面只换周边控件，不整页进库。

验收：与现网截图并排（先 Light，再 Dark/Wallpaper）。

---

## 9. 与其它文档分工

| 文档 | 职责 |
| --- | --- |
| [architecture.md](architecture.md) | 本库工程结构与接入；声明不依赖且终态无 `src/Theme`/`src/Controls` |
| [wpfui-parity.md](wpfui-parity.md) | 对外对标 lepoco/wpfui |
| **本文** | 删除旧 Theme/Controls 的替换可行性、命名空间读法、缺口台账 |

---

## 10. 记录维护

- 缺口迁入本库并经业务视觉验收后，移入「已关闭」并注明日期与端。  
- 旧目录真正删除后，在本文顶部标注删除提交/日期。  
- 禁止仅因 Gallery 可演示或 parity「已对齐 *」就关闭缺口。
