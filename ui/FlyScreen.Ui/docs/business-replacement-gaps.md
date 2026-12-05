# 业务 UI → FlyScreen.Ui 替换可行性（方案验证）

> **范围**：`src/FlyScreen.App.Windows` / `Maui` / `Desktop`、`src/Controls`、`src/Theme`、`src/Tools/*/Ui.*`、`setup/*`。  
> **目标库**：本仓库 `ui/FlyScreen.Ui`（与业务当前引用的 `src/Controls` / `src/Theme` **同名不同工程**）。  
> **验收约束**：替换后 **视觉保持不变**；达不到则记入本文，**不假装可替换**。  
> **本文性质**：只做方案与缺口记录；不修改业务代码。对标 WPF-UI 进度见 [wpfui-parity.md](wpfui-parity.md)。

---

## 1. 结论（一句话）

**不能**在「视觉零变化」前提下，用 `ui/FlyScreen.Ui` **完全**替换当前业务全部 UI。  
标准表单/对话框/部分导航可迁移，但依赖 **`src/Theme` 业务 Style Key 体系**、**旧复合控件**、以及大量 **领域专用表面**；这些在新库中缺失或仅「跨端近似」，直接替换会改观感。

| 判定 | 含义 |
| --- | --- |
| 可替换（需皮肤/API 对齐） | 有对等控件；须把业务色板/圆角/高度/Style 映射到库主题后像素级验收 |
| 库缺口（须先补库） | 业务强依赖控件/样式，新库无对等或视觉不等价 |
| 不可替换（领域/宿主） | 非通用控件职责；应保留原生/第三方/自研表面，库只提供周边按钮等 |
| 布局容器 | `Grid` / `StackPanel` / `Border` / `Canvas` 等不属「控件库替换」范围 |

---

## 2. 现状架构对照

```text
业务当前：
  App ──► src/Theme（给原生控件套 Style Key）
       └► src/Controls（SecurePasswordBox / ButtonEdit / LoadingOverlay / FlyPathBreadcrumbBar / MauiDialogShell / ButtonHelper…）
       └► App 内嵌（FlyBreadcrumbBar、TitleBar 自绘、Tray、投影窗、编辑器…）

目标：
  App ──► ui/FlyScreen.Ui.{Wpf|Maui|Avalonia}（自研控件 + ThemeService 令牌）
```

| 项 | 业务现状 | 新库 |
| --- | --- | --- |
| 程序集路径 | `src/Controls/FlyScreen.Ui.*` + `src/Theme/*` | `ui/FlyScreen.Ui/src/FlyScreen.Ui.*` |
| 主题接入 | `WpfTheme` / `FlyTheme` / Avalonia 合并字典 | `ThemesDictionary` + `ControlsDictionary` / `ThemeService` |
| 按钮外观 | `PrimaryBtn` / `NormalBtn` / `SoftBlueBtn` / `SoftWarnBtn` / `NetIconOpBtn`… | `ControlAppearance`（Primary/Secondary/Info/Success/Caution/Danger/…） |
| 色板键名 | `Blue` `Text` `Line` `CardBg` `WinBg`… | `AccentBrush` `TextPrimaryBrush` `ControlStrokeBrush`… |
| 默认按钮尺寸 | 高约 34、圆角 8（`Fly.Button`） | Gallery/Fluent 默认（如 PasswordBox MinHeight 32 等），**未保证与业务 Style 一致** |
| 业务引用新库？ | **否**（csproj 均指向 `src/Controls` / `src/Theme`） | — |

**关键风险**：即便控件类型可换，若不同步迁主题字典与 Style 映射，**观感必然漂移**。色板数值在 Light 下大体同源（Accent `#2563EB` 等），但资源名、控件模板、浮层/滚动条实现不同，不可假设「换类型即等价」。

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

与 Win 镜像的 `*.axaml` 面 + `WinParity` / `ComboBoxWheel` 主题；同样依赖 `src/Controls` + `src/Theme.Avalonia`。含 `TextEditor`（AvaloniaEdit）。

### 3.3 Maui

| 面 | 说明 |
| --- | --- |
| `MainPage.xaml` + 大体积 code-behind | 主壳；大量运行时拼装 |
| `ProgramEditorPage` / `ProgramAddPage` / `ConfirmPage` / `DirectTransferPage` / `PhoneTouchpadPage` | 编辑器、对话框页、触控板 |
| `*Page.cs` 对话框 | `ProjectionDialogPage` `RemoteProjectDialogPage` `LogDateRangePage` `ProgramSettingsPage` 等，普遍包 `MauiDialogShell` |
| Platforms/Windows | 托盘 Popup、窗口 chrome、投影 TitleBar、剪贴板 |
| Platforms/Android | 投影 Sink、IME Proxy、MediaProjection |

### 3.4 Tools / Setup（同属产品 UI）

| 区域 | 依赖旧库要点 |
| --- | --- |
| FileVault 三端 UI | `SecurePasswordBox`、`FlyPathBreadcrumbBar`、`MauiDialogShell` |
| VideoWall 三端 UI | `LoadingOverlay`、播放 Slider 主题（`PlaybackSeekSlider` 等）、媒体表面 |
| PortProxy / SharedDevices Maui | 对话框壳、下拉自绘 |
| `setup/FlyScreen.Setup` / Installer / Uninstaller | `ButtonEdit`、`SecurePasswordBox`、`WpfTheme`、安装向导 `CarouselView` |

---

## 4. 可替换候选（须视觉验收）

下列在新库有对等类型；**仅当**完成主题键映射 + Gallery/主窗并排验收后，才可标为「视觉等价」。

| 业务用法 | 新库对应 | 视觉/API 注意 |
| --- | --- | --- |
| `PrimaryBtn` / 默认按钮 | `Button` + `Appearance=Primary` / `Secondary` | 高度 34、圆角 8、Padding 须对齐 `Fly.Button`；禁止默认 Fluent 尺寸直接顶替 |
| `TextBox` + 主题 | `TextBox` | Placeholder、边框色、聚焦描边 |
| `SecurePasswordBox` | `PasswordBox` | 结构相近（左输入右眼）；业务 Tip 文案属性、Height 36/圆角 6 等需对齐；不可默认当已等价 |
| `CheckBox` / `ComboBox` | 同名 | 下拉须 `PopupBackground` 实心；Maui Combo 为自绘近似 |
| `Toggle`/开关类 | `ToggleSwitch` | — |
| 通用进度 | `ProgressBar` / `ProgressRing` | VideoWall 的短弧 Loading 见缺口 |
| `FlyPathBreadcrumbBar` | `PathBreadcrumbBar` | 类名/事件迁移；须对比地址栏单层描边与折叠 |
| App `FlyBreadcrumbBar` | `CapsuleBreadcrumbBar` | 段模型从 `BreadcrumbSegment` → `CapsuleBreadcrumbSegment` |
| 简单确认框 | `ContentDialog` / `MessageBox` | 业务 `DlgCard`/`DlgTitleBar`/`DlgFooter` 布局需复刻或扩展 |
| 图标 Path | `SymbolIcon` / `FontIcon` | 业务大量 `Geo*` Geometry 资源；须迁到 `FlyScreen.Ui.Icons` 或保留 Path 数据源 |
| 列表壳 | `ListBox`/`ListView`/`DataGrid` | 行悬停、`TransferListItemStyle`、表头分割线须对齐 |
| 滚动条 | `DynamicScrollBar`/`Viewer` | 对齐 `FlyScrollThumb` 等；Maui 为 Slider 近似 → **Maui 标风险** |
| 窗壳（长期） | `FluentWindow` + `TitleBar` | 业务现为自绘 `TitleBarBtn`/`ChromeBtn`；整窗换壳改造量大 |

**明确不可靠映射（勿直接当可替换）：**

| 业务 Style | 新库 | 原因 |
| --- | --- | --- |
| `SoftBlueBtn` | 无同名 Appearance | 浅蓝底 + 蓝描边 + 蓝字；`Secondary`/`Info` 模板不同 |
| `SoftWarnBtn` | `Caution` 不等价 | 黄底描边样式需单独 Appearance 或 Style 桥 |
| `NetIconOpBtn` / `Warn` | 无 | 28px 级网络行内图标钮 |
| `SegBtn` / `SegBtnActive` | 无分段控件 | 布局模式切换条 |
| `SideNavBtn*` / `NavBtn`（Radio） | `NavigationView` | 业务侧栏是自定义 Radio+图标+文案，非 NavigationView 默认轨 |
| `Dlg*` 整套 | ContentDialog 默认模板 | 标题栏/页脚/分区标题样式是业务专用 |
| `PlaybackSeekSlider` / Volume | 无 | VideoWall 青强调色播放条 |
| `EditorToolBtn` / `LogToolBtn` 等 | ToolBar 不等价 | 编辑器工具条 compact 图标钮 |

---

## 5. 库缺口（须在 `ui/FlyScreen.Ui` 补齐或放弃视觉不变）

### 5.1 旧 `src/Controls` 无对等实现

| 缺口 | 业务使用处 | 视觉/行为要点 | 建议 |
| --- | --- | --- | --- |
| **ButtonEdit** | Setup Docker 密钥路径、卸载 Schema、部分工具对话框 | 单边框；左 Text/Password；右多按钮（OpenFile/OpenFolder/Custom） | 迁入新库三端，或声明 Setup 不纳入「完全替换」 |
| **LoadingOverlay** | VideoWall 等 | 半透明遮罩 + 短弧旋转 + 可选文案；非标准 ProgressRing | 新增控件；`ProgressRing` 自拼 **不保证** 同观感 |
| **MauiDialogShell** / **MauiDialogLayout** | Maui 几乎所有模态页 | 页底透明 + 壳内半透明遮罩 + 顶栏标题一次出现 | ContentDialog 宿主模型不同；须补 Maui 壳或接受改版 |
| **ButtonHelper** + **ButtonChrome** | Maui `ProgramEditorPage` 等 | 挂在原生 `Button` 上的 Icon/ContentLayout/TextMode | 新库 `Button.Icon` 可部分替代，但编辑器工具条「仅图标正方形」行为要逐钮验收 |
| **OsPictureInPictureBridge** | Maui 视频全屏/PiP | 系统画中画桥接 | **不属于**通用控件库；保留平台桥 |
| App 内 **FlyBreadcrumbBar** | 三端主窗网络/工具面包屑 | 胶囊 + Chevron；主题 DynamicResource | 应对齐到 `CapsuleBreadcrumbBar` 并删 App 副本；迁移前算缺口 |

### 5.2 主题 / Style 体系缺口

新库提供 Light/Dark/Wallpaper 令牌，**不提供**业务下列 Style Key 的即用等价物：

- 按钮：`PrimaryBtn` `NormalBtn` `SoftBlueBtn` `SoftWarnBtn` `IconActionBtn` `NetIconOpBtn*` `SegBtn*` `SideNav*` `TitleBarBtn*` `ChromeBtn*` `Dlg*Btn` `Editor*Btn` `LogTool*` `ProgIconBtn`…
- 表面：`Card` `CardList` `DlgCard` `DlgTitleBar` `DlgFooter`…
- 列表：`ListRow` `TransferListItemStyle` `XferRowProgressBar`
- 播放：`PlaybackSeekSlider` `PlaybackVolumeVerticalSlider` 及色刷
- 几何图标资源：`Geo*`（业务/主题内 Geometry）

**在未提供「业务兼容 Style 桥」或「像素对齐的 Appearance 扩展」前，全面替换原生 Button 会改变 UI。**

### 5.3 跨端「已对齐 *」但视觉不等价（替换业务时视为风险）

摘自 [wpfui-parity.md](wpfui-parity.md) 与实现注释，对业务验收特别敏感：

| 能力 | 风险端 | 说明 |
| --- | --- | --- |
| Password peek / 眼睛 | Maui / Avalonia | 平台近似 |
| ComboBox / Date / Time | Maui | 自绘或组合壳，非 Win 像素同 |
| RichTextBox | Maui / Avalonia | Editor / TextBox 近似 |
| ProgressRing / Arc / 滚动条 | Maui | GraphicsView / Slider 近似 |
| ContentDialog / MessageBox | Maui / Avalonia | Overlay，非独立 Window |
| NotifyIcon | Maui | 占位；业务托盘仍靠宿主自绘 |
| FluentWindow / 壁纸材质 | Maui | 页面近似，无对等 Mica 客户区 |
| TabView 拖拽重排 | 非 WPF | 能力子集 |

---

## 6. 不可替换（领域 / 第三方 / 宿主）

这些 **不应**期望由控件库「完全替换」；库最多提供周边按钮、对话框、图标。

| 类别 | 代表 | 原因 |
| --- | --- | --- |
| 代码编辑器 | AvalonEdit / AvaloniaEdit `TextEditor`、断点边距、补全、高亮主题 | 第三方编辑器表面 |
| 投影 / 屏扩 | Sink 窗口、帧表面、投影 TitleBar、冲突提示 | 视频/会话宿主，非表单控件 |
| 远程输入 | `RemoteCompositionHost`、触控板页、IME Proxy | 协议驱动浮层与命中测试 |
| 托盘 | `TrayContextMenuWindow`、Maui Tray Popup | 系统托盘 + 自绘菜单；新库 `NotifyIcon` 不能覆盖现有菜单视觉 |
| 拖拽叠加 | EdgeFileDrag overlay / cue | 跨屏文件拖拽提示层 |
| 媒体墙 | VideoWall 播放器、VLC/后端、PiP、DLNA 浏览 | 媒体控件 + 平台 PiP |
| 文件柜资源管理 | FileVault 列表/拖放/窗 chrome | 复合业务壳；路径栏可换库控件，整体不可「一键换库」 |
| 安装器轮播 | `CarouselView` | Setup 专用；库无对等 |
| 布局与装饰 | `Grid`/`StackPanel`/`Border`/`Path`/`Canvas`/`Image` | 布局/矢量装饰，保留 |

---

## 7. 分端可行性矩阵

| 端 | 表单/对话框可迁移度 | 主壳可迁移度 | 领域表面 | 总体「完全替换且视觉不变」 |
| --- | --- | --- | --- | --- |
| WPF App | 中高（补 Soft*/Dlg/ButtonEdit 后） | 中（TitleBar/侧栏定制重） | 低（编辑器/投影/托盘） | **否** |
| Avalonia Desktop | 同 WPF，另加 WinParity 差异 | 中 | 低 | **否** |
| Maui | 中低（DialogShell/滚动/输入近似） | 低 | 低（PiP/投影/托盘） | **否** |
| Tools | 依赖旧复合控件最多 | — | 媒体/文件柜 | **否**（先补库） |
| Setup | ButtonEdit/SecurePassword 强依赖 | 安装向导专用 | — | **否**（除非迁复合控件） |

---

## 8. 推荐迁移顺序（若后续实施；本文不实施）

1. **主题桥**：新库增加业务兼容资源别名，或文档化 `Blue→Accent` 等映射，并校准 Control 高度/圆角到现网。  
2. **补库**：`ButtonEdit`、`LoadingOverlay`、Maui `DialogShell`；扩展 `Soft`/`WarnSoft` Appearance 或 Style。  
3. **高频替换**：对话框内 Button/TextBox/Password/CheckBox/ComboBox。  
4. **面包屑**：`FlyPath*` → `PathBreadcrumbBar`；App `FlyBreadcrumbBar` → `CapsuleBreadcrumbBar`。  
5. **主壳**：侧栏与 TitleBar（高风险，单独验收）。  
6. **领域表面**：永不「整页换库」；仅替换周边控件。  

每步验收标准：与现网截图 **并排对比**（Light；若启用 Dark/Wallpaper 再扩）。

---

## 9. 与其它文档分工

| 文档 | 职责 |
| --- | --- |
| [architecture.md](architecture.md) | 库工程结构与接入 |
| [wpfui-parity.md](wpfui-parity.md) | 对外对标 lepoco/wpfui 完成度 |
| **本文** | 业务 `src/Theme`+`src/Controls` → 本库 的替换可行性与缺口台账 |

---

## 10. 记录维护

- 新库补上某缺口并经业务视觉验收后，将对应行移入「已关闭」小节（日期 + 验收端）。  
- 禁止仅因 Gallery 可演示或 parity 表「已对齐 *」就删除缺口行。
