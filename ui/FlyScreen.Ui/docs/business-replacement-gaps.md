# 业务 UI → FlyScreen.Ui 替换台账

> **目标库**：`ui/FlyScreen.Ui`（命名空间 `FlyScreen.Ui*` 归属本库）。  
> **待删**：`src/Controls`、`src/Theme`（过渡实现，终态移除）。  
> **验收**：替换后视觉与现网一致；达不到则「需迁移」记为阻塞。  
> **本文**：只做方案记录，不改业务代码。对标见 [wpfui-parity.md](wpfui-parity.md)。

---

## 列说明

| 列 | 含义 |
| --- | --- |
| 现网名称 | 业务 / 旧 Controls / 旧 Theme 中的控件或 Style |
| 库内是否存在 | 本库是否有**同名**类型 |
| 库内平替 | 有则可直接或改名使用的本库类型；无则 `-` |
| 是否需要迁移 | **是** = 删旧库前必须处理（切引用 / 补库 / 挪平台）；**否** = 不进库或不属替换范围；**验收后切** = 已有平替，须视觉对齐后再切 |

---

## 1. 结论

| 项 | 结论 |
| --- | --- |
| 今日能否删 `src/Controls` + `src/Theme` 且视觉不变 | **否** |
| 阻塞 | 无平替须迁入本库的控件；Style 外观未对齐；领域表面不进库 |
| 终态 | App/Tools/Setup 只引用本库；旧两目录删除 |

---

## 2. 旧 `src/Controls` 控件

| 现网名称 | 库内是否存在 | 库内平替 | 是否需要迁移 | 备注 |
| --- | :---: | --- | :---: | --- |
| SecurePasswordBox | 否 | PasswordBox | 验收后切 | 左输入右眼结构相近；尺寸/Tip 须对齐 |
| FlyPathBreadcrumbBar | 否 | PathBreadcrumbBar | 验收后切 | 改名 + 事件 API |
| ButtonEdit | 否 | - | 是 | 单边框 + 多尾钮（选文件/夹）；须迁入本库三端 |
| LoadingOverlay | 否 | - | 是 | 遮罩 + 短弧旋转；勿用 ProgressRing 冒充 |
| MauiDialogShell / MauiDialogLayout | 否 | ContentDialog（不等价） | 是 | 须迁入或把 ContentDialog 宿主做到现网视觉 |
| ButtonHelper / ButtonChrome | 否 | Button.Icon（部分） | 是 | Maui 附加图标；不足则补 API |
| FlyTheme（Maui 资源入口） | 否 | ThemesDictionary / ThemeService | 是 | 随 Theme 删除一起切 |
| OsPictureInPictureBridge | 否 | - | 是 | **不进控件库**；挪到 App/工具平台层后删 Controls |
| IconCodeToGeometryConverter | 否 | Icons + SymbolIcon | 验收后切 | 随图标迁到 `FlyScreen.Ui.Icons` |

---

## 3. App 内嵌 / 业务自研（非旧 Controls 工程）

| 现网名称 | 库内是否存在 | 库内平替 | 是否需要迁移 | 备注 |
| --- | :---: | --- | :---: | --- |
| FlyBreadcrumbBar | 否 | CapsuleBreadcrumbBar | 验收后切 | 三端主窗；切完删 App 副本 |
| 自绘 TitleBarBtn / ChromeBtn | 否 | TitleBar + FluentWindow | 验收后切 | 主壳换壳单独验收 |
| TrayContextMenuWindow / Maui Tray Popup | 否 | NotifyIcon（仅托盘钩子） | 否 | 菜单体留 App；NotifyIcon 可选接入 |
| RemoteCompositionHost / 组字浮层 | 否 | - | 否 | 协议领域，不进库 |
| PhoneTouchpadPage | 否 | - | 否 | 触控板领域 |
| ScreenExtend Sink / 投影帧表面 | 否 | - | 否 | 会话/视频宿主 |
| EdgeFileDrag overlay | 否 | - | 否 | 拖拽提示层 |
| AvalonEdit / AvaloniaEdit TextEditor | 否 | - | 否 | 第三方编辑器；周边钮用本库 |
| VideoWall 播放器 / VLC / PiP / DLNA | 否 | - | 否 | 媒体表面；周边 Loading 等见上表 |
| FileVault 资源管理壳 | 否 | - | 否 | 业务壳；路径栏用 PathBreadcrumbBar |
| Installer CarouselView | 否 | - | 否 | Setup 自留 |

---

## 4. 旧 `src/Theme` Style / 外观（套在原生控件上）

删 Theme 前：下列须变成**本库控件默认外观或 Appearance 扩展**（能力进本库，不是保留 Theme 工程）。

| 现网名称 | 库内是否存在 | 库内平替 | 是否需要迁移 | 备注 |
| --- | :---: | --- | :---: | --- |
| PrimaryBtn | 否（Style） | Button Appearance=Primary | 验收后切 | 高度 34、圆角 8 须对齐 |
| NormalBtn / Fly.Button | 否（Style） | Button Appearance=Secondary | 验收后切 | 同上 |
| SoftBlueBtn | 否（Style） | - | 是 | 浅蓝底+蓝边+蓝字；须扩 Appearance/模板 |
| SoftWarnBtn | 否（Style） | Caution（不等价） | 是 | 黄底描边须单独对齐 |
| IconActionBtn / NetIconOpBtn* | 否（Style） | Button+Icon（部分） | 是 | 行内 28px 图标钮须验收/补样式 |
| SegBtn / SegBtnActive | 否（Style） | - | 是 | 分段切换；库无专用控件 |
| SideNavBtn* / NavBtn（Radio） | 否（Style） | NavigationView（不等价） | 是 | 业务侧栏定制；对齐或保留 App 模板但资源进本库 |
| DlgCard / DlgTitleBar / DlgFooter / Dlg*Btn | 否（Style） | ContentDialog / MessageBox | 是 | 对话框壳视觉须对齐现网 |
| Card / CardList | 否（Style） | Card | 验收后切 | 圆角/边距对齐 |
| ListRow / TransferListItemStyle / XferRowProgressBar | 否（Style） | ListView / ProgressBar | 验收后切 | 行悬停与传输条 |
| PlaybackSeekSlider / PlaybackVolume* | 否（Style） | - | 是 | VideoWall 播放条；迁入本库或工具自留样式进本库资源 |
| EditorToolBtn / LogToolBtn / ProgIconBtn 等 | 否（Style） | ToolBar / Button+Icon | 是 | compact 工具条须验收 |
| 色板 Blue/Text/Line/CardBg… | 否（旧键名） | AccentBrush / TextPrimaryBrush… | 是 | 可在本库做别名；旧 Theme 仍删 |
| Geo* 图标 Geometry | 否（旧资源） | FlyScreen.Ui.Icons | 是 | 图标目录迁入本库 |
| FlyScrollThumb 等滚动条 | 否（Style） | DynamicScrollBar | 验收后切 | Maui 为近似，须验收 |

---

## 5. 业务常用原生控件 → 本库

| 现网名称 | 库内是否存在 | 库内平替 | 是否需要迁移 | 备注 |
| --- | :---: | --- | :---: | --- |
| Button | 是 | Button | 验收后切 | 弃用 Theme Style，改 Appearance |
| TextBox | 是 | TextBox | 验收后切 | |
| PasswordBox（系统） | 是 | PasswordBox | 验收后切 | 业务多用 SecurePasswordBox，见 §2 |
| CheckBox | 是 | CheckBox | 验收后切 | |
| ComboBox | 是 | ComboBox | 验收后切 | Maui 自绘近似 |
| ToggleSwitch / Switch | 是 | ToggleSwitch | 验收后切 | |
| TextBlock / Label | 是 | TextBlock | 验收后切 | Typography |
| ProgressBar | 是 | ProgressBar | 验收后切 | |
| ListBox / ListView / DataGrid | 是 | 同名 | 验收后切 | |
| TreeView | 是 | TreeView | 验收后切 | |
| ScrollViewer | 是 | DynamicScrollViewer | 验收后切 | |
| DatePicker / Calendar | 是 | CalendarDatePicker / Calendar | 验收后切 | Calendar 偏 WPF |
| RichTextBox | 是 | RichTextBox | 验收后切 | Maui/Avalonia 近似 |
| ContextMenu / MenuItem | 部分 | MenuItem / Flyout | 验收后切 | |
| Grid / StackPanel / Border / Canvas / Path / Image | 布局/装饰 | Image 等可选 | 否 | 布局容器不强制换库类型 |

---

## 6. 按「是否需要迁移」汇总

### 6.1 需要迁移（删旧库阻塞）

| 现网名称 | 库内平替 | 动作 |
| --- | --- | --- |
| ButtonEdit | - | 迁入本库 |
| LoadingOverlay | - | 迁入本库 |
| MauiDialogShell / Layout | ContentDialog 不等价 | 迁入或扩宿主至视觉等价 |
| ButtonHelper / ButtonChrome | Button.Icon 部分 | 全量改用本库 Button 并补齐缺口 |
| SoftBlueBtn / SoftWarnBtn | - | 本库扩 Appearance/模板 |
| SegBtn* | - | 本库补分段或固化等价模板 |
| SideNav* / NavBtn | NavigationView 不等价 | 侧栏视觉进本库或 App 保留结构+本库资源 |
| Dlg* 壳与按钮 | ContentDialog 默认不等价 | 对齐现网对话框壳 |
| NetIconOpBtn* / Editor* / Log* / Prog* 等专用钮 | 部分 Button | 样式进本库并验收 |
| PlaybackSeekSlider 等 | - | 迁入本库或工具资源进本库 |
| 色板旧键 / Geo* | ThemeTokens / Icons | 迁入本库后删 Theme |
| OsPictureInPictureBridge | - | 挪出 Controls 到平台层 |
| FlyTheme / WpfTheme 入口 | ThemeService | 切本库接入 |

### 6.2 有平替、验收后切引用

| 现网名称 | 库内平替 |
| --- | --- |
| SecurePasswordBox | PasswordBox |
| FlyPathBreadcrumbBar | PathBreadcrumbBar |
| FlyBreadcrumbBar | CapsuleBreadcrumbBar |
| PrimaryBtn / NormalBtn | Button Appearance |
| Card / CardList | Card |
| 列表/滚动/表单原生控件 | 本库同名或 Dynamic* |
| 自绘标题栏 | TitleBar + FluentWindow |
| Icon 转换器 / Geo | SymbolIcon + Icons |

### 6.3 不需要迁入控件库

| 现网名称 | 说明 |
| --- | --- |
| 编辑器 / 投影 / 触控板 / 组字 / 拖拽层 / 媒体播放器 / 文件柜壳 / 托盘菜单体 / CarouselView | 领域或第三方；周边表单仍用本库 |
| Grid/StackPanel/Border/Canvas 等 | 布局容器 |

---

## 7. 建议顺序

| 步 | 内容 |
| --- | --- |
| 1 | 本库补齐 §6.1 阻塞项（含 Soft*/Dlg/ButtonEdit/LoadingOverlay/DialogShell） |
| 2 | §6.2 视觉并排验收后，App/Tools/Setup 改引用 `ui/FlyScreen.Ui` |
| 3 | 确认零引用，删除 `src/Controls`、`src/Theme` |
| 4 | 领域表面只换周边控件，不整页进库 |

---

## 8. 相关文档

| 文档 | 职责 |
| --- | --- |
| [architecture.md](architecture.md) | 本库结构；旧 Theme/Controls 待删 |
| [wpfui-parity.md](wpfui-parity.md) | 对标 WPF-UI |
| 本文 | 替换台账（上表） |
