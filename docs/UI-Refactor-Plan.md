# UI 重构基线（FlyScreen.Ui 全量替换）

> 目标：三端所有界面只用 `FlyScreen.Ui` 控件构建，端内自绘控件与自绘样式全部下线；业务逻辑、事件名、控件 `x:Name`、绑定路径保持不变。
> 顺序：WPF（`FlyScreen.App.Windows` + `Tools\*.Ui.Win`）→ MAUI（`FlyScreen.App.Maui`）→ Desktop（`FlyScreen.App.Desktop` + `Tools\*.Ui.Desktop`）。
> 包源：`D:\Source\Repos\FlyScreen.Ui\artifacts\nuget`（本地源 `flyscreen-local`，版本 0.1.0）。

---

## 1. 控件库支持的控件（三端对照）

命名空间约定：
- WPF：`clr-namespace:FlyScreen.Ui.Controls;assembly=FlyScreen.Ui.Wpf`（前缀 `ui`）
- Avalonia：`using:FlyScreen.Ui.Avalonia.Controls`（前缀 `ui`）
- MAUI：`clr-namespace:FlyScreen.Ui.Maui.Controls;assembly=FlyScreen.Ui.Maui`（前缀 `ui`；`FlyTheme`/`ButtonHelper`/`MauiIcon` 在根命名空间 `FlyScreen.Ui.Maui`）

### 1.1 布局与外壳

| 控件 | 说明 |
| --- | --- |
| `FluentWindow` | 无边框窗口根（WPF/Avalonia/MAUI），含 `WallpaperSource`/`SurfaceOpacity`/`ApplyThemeChrome` |
| `TitleBar` | 客户区标题栏，`Title`/`Icon`/`TrailingContent`，系统键内建 |
| `ClientAreaBorder` | 窗口外框圆角/描边 |
| `GalleryNav` | 左栏导航，`LayoutMode`（Expanded 200 / Fluent 88 / Compact 56）、`Items`、`SelectedKey`、`ItemInvoked` |
| `NavigationView`（+`NavigationViewItem`/`Header`/`Separator`） | 内建侧边导航，`PaneDisplayMode` |
| `SideNav`（+`SideNavItem`） | 轻量侧栏 |
| `TabView`（+`TabViewItem`） | 多页签 |
| `Card`（`CornerRadius`/`Footer`）/ `CardControl`（`Header`/`Icon`）/ `CardAction` / `CardExpander` / `ToolCard` | 卡片容器族 |
| `EmptyState` | 空列表占位 |
| `Anchor` / `Arc` | 定位与弧线绘制 |

### 1.2 命令与按钮

| 控件 | 说明 |
| --- | --- |
| `Button` | `Appearance`（`Primary/Secondary/Info/Success/Caution/Danger/Light/Dark/Transparent/SoftPrimary/SoftCaution`）、`Icon`、`ShowContent` |
| `ButtonGroup`（+`ButtonGroupSeparator`） | `Layout`(Stack/Uniform)、`Orientation`、`Spacing`（0 = 连体单元）、`ItemCornerRadius`、`BeginGroup` |
| `SegmentedControl`（+`SegmentedControlItem`） | 单选/分段按钮组，`SelectedIndex`/`SelectedItem`/`SelectionChanged` |
| `DropDownButton` / `SplitButton` | 带菜单的命令按钮 |
| `HyperlinkButton` / `MenuItem` | 链接与菜单项 |
| `ToolBar`（+`ToolBarItem`） | `DisplayMode`(IconAndText/IconOnly/Auto)、`ButtonAppearance`、`Dock`、溢出「更多」 |
| `CommandControls`（Avalonia 聚合文件内） | 命令类控件集合 |

### 1.3 输入

| 控件 | 说明 |
| --- | --- |
| `TextBox` | `PlaceholderText`、`FontTypography`、校验状态 |
| `PasswordBox` / `SecurePasswordBox`（别名） | `IsPasswordRevealed` |
| `NumberBox`（+校验） | 数值输入，`ValueChanged` |
| `AutoSuggestBox` | 建议列表，`QuerySubmitted`/`SuggestionChosen` |
| `ComboBox`（+`ComboBoxItem`） | 下拉选择 |
| `ButtonEdit`（+`ButtonEditItem`） | 输入框内嵌按钮，`ButtonEditMode` |
| `CheckBox` / `ToggleSwitch` | 勾选与开关 |
| `RatingControl` / `ThumbRate` | 评分 |
| `CalendarDatePicker` / `TimePicker` / `Calendar` | 日期时间 |
| `RichTextBox` | 富文本 |
| `PlaybackSlider` | 媒体播放进度条，`Kind` |
| `PropertyGrid`（`PropertyEditorBase`） | 属性表 |

### 1.4 列表与数据

| 控件 | 说明 |
| --- | --- |
| `ListView`/`ListViewItem`、`ListBox`/`ListBoxItem`、`GridView`/`GridViewColumn` | 列表族 |
| `DataGrid`（WPF 另含 `DataGridAttach`；Avalonia `DataGridColumnDef`/`DataGridColumnKind`；MAUI `DataGridColumn`） | 表格 |
| `TreeView`/`TreeViewItem`、`TreeGrid`/`TreeGridHeader`/`TreeGridItem` | 树与树表 |
| `PaginationBar`、`PageIndicator`、`VirtualizingWrapPanel` | 分页、指示器、虚拟化面板 |
| `Carousel` | 轮播 |
| `ScrollViewer`/`DynamicScrollViewer`/`ScrollBar`/`DynamicScrollBar` | 滚动族（端内滚动条样式可下线） |

### 1.5 反馈与浮层

| 控件 | 说明 |
| --- | --- |
| `InfoBar`（`InfoBarSeverity`）、`InfoBadge`（`InfoBadgeSeverity`）、`Badge` | 提示条与角标 |
| `MessageBox`（`MessageBoxButton`/`MessageBoxResult`） | 消息框 |
| `ContentDialog`（`ContentDialogButton`/`ContentDialogResult`/`ContentDialogHost`/`ContentDialogService`） | 内容对话框 |
| `DialogShell`/`MauiDialogShell`/`OverlayDialogBase`/`DialogSize`（MAUI） | 弹层外壳 |
| `Flyout` | 浮出面板 |
| `Growl`（`GrowlCard`/`GrowlWindow`/`GrowlCommands`） | 通知卡片 |
| `Snackbar`（`SnackbarPresenter`）、`ActionToast` | 轻提示 |
| `LoadingOverlay` / `LoadingBase` / `LoadingCircle` / `LoadingLine` | 加载态 |
| `ProgressBar` / `ProgressRing` | 进度 |

### 1.6 图标与图像

| 控件 | 说明 |
| --- | --- |
| `SymbolIcon`（`Symbol` 枚举，WPF 另有 `SymbolIconExtension`、`Data` 可直给 `Geometry`） | 内置矢量图标 |
| `FontIcon`、`ImageIcon`、`Image` | 字体图标、图像图标、图片 |
| `IconCodeToGeometryConverter`、`IconPlacement`、`IconVisibilityConverter`、`ObjectToSymbolConverter` | 图标相关转换器 |

### 1.7 媒体

`MediaTransportChrome`（播放控制条）、`MediaDesktopFloatHost`（桌面悬浮窗）。`PlaybackSlider` 见输入族。

### 1.8 系统集成

`NotifyIcon`（托盘）、`WindowBackdropType` / `ClientAreaBorder`（窗口材质）。

### 1.9 主题与外观

- `ThemesDictionary Theme="Light|Dark|Wallpaper"` + `ControlsDictionary`（WPF），Avalonia/MAUI 由 `FlyTheme` 统一注册业务样式键。
- `ControlAppearance` 枚举仅：`Primary / Secondary / Info / Success / Caution / Danger / Light / Dark / Transparent / SoftPrimary / SoftCaution`。
- 颜色键沿用 `Blue/CardBg/PopupBg/WinBg/Text/Muted/Line/SubtleBg/ListBg/PaneBg/ScrollThumb*` 等，端内旧引用可不动。

---

## 2. 待重构界面清单

### 2.1 WPF（`src\FlyScreen.App.Windows`，16 个）

`MainWindow`(134KB) · `ProgramEditorWindow`(13KB，已完成) · `ProgramFlySettingsDesignerWindow` · `ProgramFlySettingsFieldDialog` · `ProjectionDialog` · `LogDateRangeDialog` · `DirectTransferWindow` · `ProgramAddDialog` · `ProgramSettingsWindow` · `RemoteBindDialog` · `AppMessageWindow` · `ConfirmDialog` · `ProjectionFeatureToastWindow` · `Services\ScreenExtend\ScreenExtendSinkWindow`

工具（`src\Tools\*.Ui.Win`）：`VideoWallPanel`(32KB) · `VideoWallPlayerControl`(33KB) · `FileVaultPanel`(29KB) · `DlnaBrowseDialog` · `ScanDevicesDialog` · `AddSourceDialog` · `PortProxyPanel` · `PortProxyRuleDialog` · `PortProxyDumpDialog` · `SharedDevicesTestDialog` · `SharedDevicesManageDialog` · `SharedDevicesStartDialog` · `SharedDevicesIncomingDialog` · `ColorPickerPanel`

### 2.2 MAUI（`src\FlyScreen.App.Maui`，7 个页面）

`MainPage`(80KB) · `ProgramEditorPage`(5KB，已完成) · `ProgramAddPage` · `DirectTransferPage` · `ConfirmPage` · `PhoneTouchpadPage` · `AppShell`

### 2.3 Desktop / Avalonia（`src\FlyScreen.App.Desktop`，18 个）

`MainWindow`(86KB) · `ProgramEditorWindow`(10KB，已完成) · `ProgramAddDialog` · `ProgramFlySettingsDesignerWindow` · `ProgramFlySettingsFieldDialog` · `LogDateRangeDialog` · `ProjectionDialog` · `DirectTransferWindow` · `ProgramSettingsWindow` · `RemoteBindDialog` · `AppMessageWindow` · `ConfirmDialog` · `ProjectionFeatureToastWindow` · `ScreenExtendSinkWindow`

工具（`src\Tools\*.Ui.Desktop`）：`VideoWallPanel` · `VideoWallPlayerControl` · `DlnaBrowseWindow` · `ScanDevicesWindow` · `AddSourceWindow` · `SharedDevicesTestWindow` · `SharedDevicesManageWindow` · `SharedDevicesIncomingWindow` · `ColorPickerPanel`

---

## 3. 替换规则（逐条执行）

1. **样式键 → 控件属性**：`DlgPrimaryBtn/DlgNormalBtn/DlgDangerBtn` → `ui:Button Appearance`；`EditorToolBtn` 之类 → `ui:ToolBar`/`ui:Button`；`card`/`CardList` → `ui:Card`；`DlgCard`/`DlgFooter`/`DlgHint`/`DlgSectionTitle` → `ui:Card` + `ui:TextBlock FontTypography`。
2. **容器**：自绘 `Border` + `CornerRadius` + `CardBg` → `ui:Card`；分组标题 `TextBlock` → `ui:TextBlock`（`FontTypography="Subtitle|BodyStrong|Caption"`）。
3. **按钮组**：并列同权重按钮 → `ui:ButtonGroup`（默认连体 `Spacing="0"`，独立动作 `Spacing="6~8"`）；单选/分段 → `ui:SegmentedControl`。
4. **工具条**：成排图标/文字动作 → `ui:ToolBar` + `ui:ToolBarItem`（WPF XAML 直填；Avalonia/MAUI code-behind 构建）；主操作移出工具条，用 `ui:Button Appearance="Primary"` 或并入 `ui:ButtonGroup`。
5. **输入**：`TextBox`→`ui:TextBox`（`PlaceholderText` 取代 `Tag` 占位）、`ComboBox`→`ui:ComboBox`、`CheckBox`→`ui:CheckBox`、自绘开关→`ui:ToggleSwitch`、`PasswordBox`→`ui:PasswordBox`。
6. **列表/表格**：`ListView/ListBox/DataGrid/TreeView` 一律换库同名控件；`ItemsControl` + 自绘行模板可保留（属数据模板），但行内交互件必须是库控件。
7. **提示与弹层**：端内 Toast 浮层 → `ui:Snackbar`/`ui:ActionToast`；自绘遮罩弹层 → `ui:ContentDialog`/`ui:Flyout`；消息框 → `ui:MessageBox`。
8. **图标**：`Path Data="{StaticResource GeoXxx}"` → `ui:SymbolIcon Symbol="Xxx"`（`Symbol` 有对应项时）；无对应项保留 `Geo*` 资源但走 `ui:SymbolIcon.Data`。
9. **删除端内样式**：替换后逐项确认无引用，再删除 `Window.Resources`/`App.xaml` 中自绘 `Style`、`ControlTemplate`、端内滚动条主题、`ScrollBarStyles.xaml`。
10. **不动的东西**：`x:Name`、事件处理函数名与签名、绑定路径、`Tag`、可见性/启用态逻辑、`DataTemplate` 的数据字段。

## 4. 验收

每端每完成一批：`dotnet build`（Avalonia 追加 `-p:UsedAvaloniaProducts=`；MAUI 指定 `-f net10.0-windows10.0.19041.0`）必须 0 错误；启动后主窗标题/句柄有效；批内自查是否还有残留自绘样式键。

---

## 5. 执行记录（已完成）

### 5.1 包引用方式修正（关键）

控件库 0.1.1 起把 `FlyScreen.Ui.dll`、`FlyScreen.Ui.Icons.dll` 内嵌进 `FlyScreen.Ui.Wpf / .Avalonia / .Maui` 三个包，不再单独发 `FlyScreen.Ui`、`FlyScreen.Ui.Icons`。仓库侧相应调整：

- 所有 csproj 只保留对应平台包（`FlyScreen.Ui.Wpf` / `.Avalonia` / `.Maui`），版本与 `artifacts\nuget` 目录中的实际版本一致（当前 0.1.0）。
- 删除全部 `FlyScreen.Ui` / `FlyScreen.Ui.Icons` 包引用（否则 CS1704：同名程序集重复导入）。
- 纯共享库 `FlyScreen.Core`、`FlyScreen.Relay` 只需 `Symbol` 等图标类型，改为 `ProjectReference` 指向 `FlyScreen.Ui.Icons.csproj` 并加 `PrivateAssets="all"`，避免向 App 传递第二份程序集。
- `FlyScreen.Tool.ColorPicker.Ui.Desktop`、`FlyScreen.Tool.SharedDevices.Ui.Desktop` 原缺 Avalonia 包（有 `using:` 命名空间却无引用），已补 `FlyScreen.Ui.Avalonia`。

### 5.2 WPF 端

- `MainWindow.xaml`：15 处 `<Border Style="Card">` → `ui:Card`；139 处原生控件 → `ui:Button / TextBlock / TextBox / PasswordBox / ComboBox / CheckBox / ListBox / ListView / ProgressBar / MenuItem`；删除端内样式 `SlotRetryLinkBtn / ToolCardMoreBtn / ToolCardContextMenu / ToolCardMenuItem / NavLinkBtn / TitleBarBtn / TitleBarCloseBtn`（改为 `Appearance="Transparent"` 等库属性）。
- 其余 13 个窗口 + 14 个 `Tools\*.Ui.Win` 面板同规则转换（共约 300 处控件替换），并移除窗口级重复的 `ThemesDictionary/ControlsDictionary` 合并（`App.xaml` 已统一合并）。
- 端内样式 `IconOpBtn / ToolBtn / EditorToolBtn` 全部删除；`ProgramEditorWindow` 残留原生 `Button` 一并转换。
- code-behind 兼容调整：`SetOpt(...)`、`ConfigureKind(...)` 形参由 `CheckBox` 放宽为 `ToggleButton`（库 `CheckBox : ToggleButton`）；`LogDateRangeDialog.TryGetDate` 形参改 `CalendarDatePicker` 并去掉 `Text` 兜底（库控件无 `Text`）。
- 库中不存在 `ui:ScrollViewer`、`ui:ScrollBar` 类型（只有样式），已回退为原生 `ScrollViewer`。

### 5.3 MAUI 端

- `MainPage.xaml`：113 处 `Label → ui:TextBlock`、`Button → ui:Button`；6 个页面共 69 处；库样式键 `NormalBtn → Appearance="Secondary"`、`PrimaryBtn → Primary`、`SoftBlueBtn → SoftPrimary`、`NetIconOpBtn(Warn) → Transparent`。
- 库 `Button : Border`，没有 `TextColor / FontSize / FontAttributes / LineBreakMode / TextTransform / CharacterSpacing`，转换时已剥离这些属性（否则运行期 `XamlParseException`）。
- `MauiAppIcons` 增加 `ui:Button` 重载：图标写入 `Button.Icon`（`MauiIcon.Create` + 主题 `Text` 前景），`ShowContent` 控制是否显示文字。

### 5.4 Desktop（Avalonia）端

- 14 个窗口 + 9 个工具面板共约 500 处控件替换为 `ui:Button / TextBlock / TextBox / ComboBox / CheckBox / ToggleSwitch / ProgressBar / ListBox / ScrollBar`（Avalonia 库控件均派生自原生控件，属性兼容，无需剥离）。
- 补齐 `xmlns:ui="using:FlyScreen.Ui.Avalonia.Controls"`。

### 5.5 验证结果

| 项目 | 编译 | 运行 |
| --- | --- | --- |
| FlyScreen.App.Windows | 0 错误 | 启动成功，标题「玄鸟」，句柄有效 |
| 14 个 `*.Ui.Win` | 0 错误 | 由主程序宿主 |
| FlyScreen.App.Maui（Windows 目标） | 0 错误 | 启动成功，标题「玄鸟 Maui (调试)」，句柄有效 |
| FlyScreen.App.Desktop（Avalonia 共享库） | 0 错误 | Windows 无宿主，仅编译 |
| 9 个 `*.Ui.Desktop` | 0 错误 | 同上 |
| Relay / Guard / Setup | 0 错误 | — |

仅 `net10.0-android` 目标仍缺 `FlyScreen.Ui.Maui` 的 Android 程序集（库包只含 `net8.0` 与 `net8.0-windows`），与本次 UI 重构无关。

---

## 6. 主题接入核查与修复

### 6.1 结论：三端接入状态不一致，两端的主题实际上没生效

| 端 | 库色板字典 | 库主题服务 | 库样式入口 | 结论 |
| --- | --- | --- | --- | --- |
| WPF | `App.xaml` 已合并 `ThemesDictionary` + `ControlsDictionary` | **从未调用** `FlyScreen.Ui.Themes.ThemeService.Apply` | 已合并 | ❌ 主题未真正切换（本次修复） |
| MAUI | `App.xaml` 已合并 `ui:FlyTheme` | 已调用 `FlyScreen.Ui.Maui.ThemeService.Apply` | 由 `FlyTheme` 覆盖 | ✅ 本来就正确 |
| Desktop(Avalonia) | 只有端内 `WinParity.axaml`（仅现网别名键） | **从未调用** `FlyScreen.Ui.Avalonia.ThemeService.Apply` | **未注册 `themes:ControlsDictionary`** | ❌ 控件拿不到样式和令牌（本次修复） |

### 6.2 根因：写的是「现网别名键」，库控件吃的是「令牌 + Brush」键

库控件样式一律 `{DynamicResource TextPrimaryBrush}` / `{DynamicResource AccentBrush}` / `{DynamicResource CardBackgroundBrush}`，而端内 `ThemeService` 只往资源里写了 `Text` / `Blue` / `CardBg` 这类**现网别名**（`ThemePalette.ToColorMap` 的键名不带 `Brush` 后缀）。
结果：别名类控件还能变色，库控件（`ui:TextBlock`、`ui:Card`、`ui:Button`、`ScrollBar`、`DataGrid`、`TabView`…）拿不到令牌——
深色主题下卡片无底、无描边、次级文字色停在浅色，正是「主题样式混乱」的表现。Avalonia 端更彻底：`*Brush` 键根本没被写入过。

### 6.3 修复

1. WPF `Helpers/ThemeService.cs`：`Apply` 第一步改为调用库主题服务 `FlyScreen.Ui.Themes.ThemeService.Apply(appTheme, root)`，由库完成 `ThemesDictionary.Theme` 切换（`Colors.Light/Dark/Wallpaper.xaml`）与 `*Color` / `*Brush` 双键重写；并把壁纸交给 `ThemeService.SetWallpaper(path)`，让 `Custom` 主题按壁纸亮度重算高对比文字色。弹窗 `ApplyToChildWindow` 额外写入 `key + "Brush"`，避免对话框里库控件仍是主窗的半透明色。
2. Avalonia `Helpers/DesktopThemeService.cs`：同理调用 `FlyScreen.Ui.Avalonia.ThemeService.Apply(appTheme, app)`（写 `*Brush` 双键、列表别名、尺寸令牌、`RequestedThemeVariant`），弹窗补 `key + "Brush"`。
3. Avalonia `App.Linux/Gui/App.axaml`、`App.Mac/App.axaml`：`Application.Styles` 增加 `<themes:ControlsDictionary />`（命名空间声明放在根元素）。此前只有 `BusinessDialogStyles.axaml`，库控件的默认模板全部缺失。
4. WPF `App.xaml`：补 `<Style TargetType="{x:Type ui:SegmentedControlItem}" BasedOn="{StaticResource {x:Type ui:Button}}"/>`。库的 `SegmentedControlItem : Button` 没有自己的隐式样式，WPF 隐式样式按精确类型匹配，于是分段项没有模板 → 界面只剩一个空圆角框（库侧应内置该样式，端内先兜住）。

### 6.4 验证

- WPF 深色：卡片/描边/次级文字/分段控件（1×4｜2×2 可选中）全部正确；
- WPF 浅色：白卡 + 浅灰底 + 蓝色主按钮，正常；
- MAUI 深色：与 WPF 同色板，工具条、分段控件正常；
- Avalonia：Windows 无宿主，`App.Desktop` / `App.Linux` / `App.Mac` / 9 个工具面板全部编译通过。
---

## 7. 分段→ButtonGroup、按钮集合→ToolBar（三端统一，2026-12-11）

### 7.1 改造点

1. 基础页布局选择：`1×4 / 2×2` 由 `SegmentedControl` 改为库 `ButtonGroup`，两枚 `ui:Button` 用 `SoftPrimary` / `Secondary` 表示选中。
2. 网络页设备过滤：`全部/本地/远程/服务` 改为 `ButtonGroup`，代码改用 `SetDeviceFilter(int)` 维护选中态（MAUI 无 `Tag`，用 `ReferenceEquals` 判索引）。
3. 基础页操作组：原矩阵右侧竖排按钮改为矩阵上方的库 `ToolBar`（`DisplayMode="IconAndText"`、透明底、无边框），左侧图标+文字，右侧保留「按住拖拽互换」提示。
4. 传输页操作组：外层 `Card`/`Border` 包裹的分段按钮换成无背景 `ToolBar`，去掉外层卡片底色与描边（对应批注 ×）。
5. 网络页 `RefreshDiscoveryBtn`：去掉内嵌 `Path` 与 `Foreground` 绑定，改为 `Appearance="Transparent" ShowContent="False"` + `SymbolIcon`，恢复主题色（对应批注 ○）。

### 7.2 库约束（踩坑记录）

- `Symbol` 枚举仅 68 项，`FileFolder` 不存在（用 `Message` 代替），写错即 `XamlParseException`；
- `ToolBar` 不写 `DisplayMode` 时会自量内容宽度而误判溢出退化为「仅图标 + ›」，必须 `DisplayMode="IconAndText"` + 横向拉伸；
- Avalonia `ToolBar.ApplyChrome()` 会强制写 `LayerBrush` 底色和 1px 下边线，端内用 `FlattenToolBar` 钩 `PropertyChanged` 实时重置为透明；
- MAUI `ToolBar` 放在 `ColumnDefinitions="Auto,*"` 的 Auto 列里同样会溢出，应放 `*` 列；
- MAUI 库 `Button` 只有 `Icon`（object），写 `ImageSource` 会在 DataTemplate 实例化时抛 `XamlParseException`，图标要用 `Icon="{Binding ...}"`。

### 7.3 验证

- WPF 深色：基础页（工具条横排、按钮组选中态）、网络页（按钮组 + 刷新图标恢复主题色）、传输页（工具条无底色无边框）全部实机截图确认；
- MAUI：基础页实机确认（左侧导航、按钮组、工具条图标+文字）；同时修掉侧栏 `GalleryNav` 塌陷（去掉 `VerticalOptions="Start"` 改为填充）与端点列表模板的 `ImageSource` 崩溃；
- Avalonia：`App.Desktop` / `App.Linux` / `App.Mac` 编译通过（本机无宿主，未运行截图）。

### 7.4 侧栏搜索改用 GalleryNav 自带搜索

- 三端删除端内自绘的搜索框（WPF `SearchBox`+`SearchPlaceholderText`、MAUI `SearchEntry`、Avalonia `SearchBox`），侧栏 Grid 只留 `GalleryNav`，`Grid.RowSpan="2"`；
- `GalleryNav` 开启 `IsHeaderVisible="True" IsSearchEnabled="True"`，占位符由本地化写入 `SearchPlaceholder`；
- 搜索行为不变：WPF `ShellNav_SearchQueryChanged` → `NavigateBySearch`，MAUI/Avalonia 同名方法，关键词映射与原来一致（传输/网络/高级/安全/程序/工具/日志/关于/帮助/布局）；
- 注意：库的 header 固定带一个「布局模式」按钮（☰，Fluent/Expanded/Compact 循环），`IsHeaderVisible` 打开后它必然出现，库未提供隐藏开关。

### 7.5 卡片状态三色 + 命令按钮组去 ButtonGroup（2026-12-11）

**状态配色（本机/双向=绿、单向=蓝、未连接=灰）**

- `FlyScreen.Core\Models\MachineSlot`：`Slot.Both` 判定改为 `OutboundOk && InboundOk`；新增 `Slot.OneWay`（"单向已连接"/"Connected (one way)"）；新增 `IsLinkActive`（本机或双向）/`IsLinkOneWay`（单向）/`IsLinkIdle`，并在 `RefreshStatus()`、`NotifyCardComputed()` 通知。
- WPF：两个卡片模板（`MachineCard`、`MachineCard2x2`）用 `Style.Triggers` 里 `DataTrigger` 上色。
  - **关键坑**：状态文字原来用 `ui:TextBlock`，库 `TextBlock` 在构造与 `OnInitialized` 里 `SetResourceReference(ForegroundProperty, "TextPrimaryBrush")`，这是 local 值，优先级高于 Style setter / DataTrigger，导致三色怎么改都不生效（实机表现为「本机/双向」是白色）。改成原生 `<TextBlock>` + Style 里补 `FontFamily` 后正常。
- Avalonia：新增 `SlotStatusBrushConverter`（`Success`/`Blue`/`Muted`，取不到回落 `#22C55E/#3B82F6/#94A3B8`）；同样把状态文字从 `ui:TextBlock` 换成原生 `TextBlock`，否则库在 `ThemeService.Changed` 时重写 `Foreground` 会覆盖绑定。
- MAUI：`MainPage.xaml.cs` 按 `IsLinkActive`/`IsLinkOneWay` 三段取色，`TextColor` 在控件创建后赋值（local 值胜出），实机确认本机绿、未连接灰。

**命令按钮组去 ButtonGroup**

- 四处「命令按钮集合」不再用 `ui:ButtonGroup`（它是二/四选一的单选组，不是命令容器），改普通横向容器：WPF `StackPanel Orientation="Horizontal"`（子项 `Margin="0,0,8,0"`）、MAUI `HorizontalStackLayout Spacing="8"`、Avalonia `StackPanel Spacing="8"`。
- 位置：安全页「生成新密钥/同步密钥」、高级页壁纸「选择…/清除」、帮助页「帮助文本/检查更新/问题检查/重置服务」、底部「应用/隐藏到托盘/退出」。
- 保留 `ButtonGroup` 的只有真正的二选一：基础页 `LayoutSeg`（1×4 / 2×2）、网络页 `DevFilterSeg`（全部/本地/远程/服务）。

**MAUI 踩坑**：`HorizontalStackLayout` 是定向布局，没有 `Orientation` 属性，写了会在 `MainPage.InitializeComponent()` 抛 `XamlParseException`（Position 66:72）直接闪退。

### 7.6 验证（2026-12-11 实机）

- WPF：基础页截图确认「双向已连接」「本机」为绿色、「未连接」为灰色；底部三按钮独立带间距；网络页刷新按钮为图标+主题色。
- MAUI：基础页截图确认本机绿色、未连接灰色，侧栏 `GalleryNav` 搜索框正常。
- Avalonia：三端编译通过（本机无 Avalonia 宿主，未运行截图）。

**同源缺陷排查**：WPF 日志页的级别文字（`LevelText`，错误红/警告黄/信息蓝）也用了 `Style` + `DataTrigger` 上色，同样被库 `TextBlock` 的 local `Foreground` 覆盖成白色，已一并换成原生 `TextBlock`。凡「靠 Style/Trigger 上色」的 `ui:TextBlock` 都不可用，必须改用原生 `TextBlock` 或在 XAML 里显式写 `Foreground`。

### 7.7 网络页筛选按钮补图标、刷新发现左移、侧栏底部去缝（2026-12-11）

- 三端「全部/本地/远程/服务」四个筛选按钮补 `SymbolIcon`：全部 `List`、本地 `Computer`、远程 `Connect`、服务 `Network`（`IconSize=14`）。
- 「刷新发现」从标题行右侧移到筛选按钮组左侧起始位（保留 `x:Name="RefreshDiscoveryBtn"` 与 `Click` 处理器，业务不变）：
  - WPF：从 `DockPanel.Dock="Right"` 移出，`Grid.Row="1"` 改为 `StackPanel(Horizontal)` 包「刷新按钮 + `DevFilterSeg`」；按钮 `Appearance="Secondary"`、`32×28`、仅图标。
  - MAUI：`Grid(*,Auto)` 标题行改回纯 `VerticalStackLayout`，`Grid.Row="1"` `HorizontalStackLayout(Spacing=8)` 包「刷新 + 按钮组」；刷新按钮补 `ui:SymbolIcon Symbol="Refresh"`。
  - Avalonia：`DockPanel` 改 `StackPanel`，`DockPanel.Dock="Right"` 移除，按钮内联 `Path(GeoRefresh)` 换成 `ui:Button.Icon` + `ui:SymbolIcon`。
- 侧栏底部缝隙：`GalleryNav` 外层的底部留白去掉（WPF/Avalonia `Margin="0,16,0,8"` → `0,16,0,0`；MAUI 侧栏 `Grid Padding="0,16,0,12"` → `0,16,0,0`），导航栏一直铺到窗口底部。

### 7.8 MAUI 致命崩溃：库 Button 套了 Maui Button 的旧样式（2026-12-11）

**现象**：`InvalidCastException: Unable to cast 'FlyScreen.Ui.Maui.Controls.Button' to 'Microsoft.Maui.Controls.ITextElement'`，栈顶 `MainPage.RefreshPhoneProjectButton()` → `PhoneProjectBtn.Style = …`。

**根因**：端内遗留样式（`NormalBtn`/`SegBtnActive`/`DlgNormalBtn`/`DlgPrimaryBtn`/`DlgDangerBtn`）的 `TargetType="Button"` 指的是 **Microsoft.Maui.Controls.Button**，Setter 里含 `TextColor`/`BorderColor`/`BorderWidth`/`CornerRadius`。库 `Button` 是独立包装控件（不是 Maui Button 派生），套上这些样式时 setter 把 `TextColor` 写到非 `ITextElement` 上 → 直接抛异常。

**修复**：凡是库 `ui:Button` 一律改用库的 `Appearance`，不再套端内 Maui Button 样式：

- `MainPage.RefreshPhoneProjectButton`、`PhoneTouchpadPage.SetKeyboardOpen`/`RefreshProjectButton`：`Style = SegBtnActive/NormalBtn` → `Appearance = SoftPrimary/Secondary`。
- `ConfirmPage.xaml`、`DirectTransferPage.xaml`、`ProgramAddPage.xaml`：`Style="{StaticResource DlgNormalBtn|DlgPrimaryBtn}"` → `Appearance="Secondary|Primary"`，并补回 `HeightRequest="34" Padding="14,0" MinimumWidthRequest="88"` 保持原尺寸。
- 代码里 `TryStyle("DlgPrimaryBtn")` 的那批（`LogDateRangePage`、`ProgramSettingsPage`、`ProjectionDialogPage` 等）目标都是 `new Button`（Maui 原生，`using FlyScreen.Ui.Maui` 不含 Button 类型），保持不动。

**结论性约束**：MAUI 端 `TargetType="Button"` 的样式只能给 `Microsoft.Maui.Controls.Button` 用；库 `ui:Button` 的观感统一走 `Appearance`（`Primary/Secondary/SoftPrimary/SoftCaution/Danger/…`）。

### 7.9 侧栏顶部去缝、卡片悬停、本机卡去绿、刷新发现补文本（2026-12-11）

- **侧栏顶部缝隙**：`GalleryNav` 外层顶部留白清零——WPF/Avalonia `Margin="0,16,0,0"` → `0,0,0,0`；MAUI 侧栏 `Grid Padding="0,16,0,0"` → `0,0,0,0`。与 7.7 的底部去缝一起，导航栏上下都贴边。
- **本机卡片去绿**：三端删除「`IsLocal=True` → 绿边框 + `SuccessSoft` 背景」的特例，本机与普通卡片同观感（`Line` 边框 + `CardBg`）。状态语义只由文字色承载（双向绿 / 单向蓝 / 未连接灰）。
  - WPF：删 `Border.Style` 里 `DataTrigger IsLocal`。
  - MAUI：删 `ApplySlotCardChrome` 的 `if (slot.IsLocal)` 分支。
  - Avalonia：删 `Style Selector="Border.slot.local:not(.selected)…"`（`Classes.local` 绑定保留，无副作用）。
- **卡片鼠标悬停**：三端统一 `IsMouseOver` → 背景 `ControlFillHover`（Dark `#334155`），且不改变选中（蓝框 + BlueHover）与拖拽落点（Blue 3px + BlueSoft）语义。
  - WPF：`Style.Triggers` 首位插 `Trigger IsMouseOver`，后续 `IsSelected`/`IsDropTarget` 触发器照旧覆盖。
  - Avalonia：新增 `Style Selector="Border.slot:pointerover:not(.selected):not(.slot-drop-target):not(.slot-dragging)"`。
  - MAUI：新增 `ApplySlotHoverChrome(Border, MachineSlot)` + `AttachSlotHover`（`PointerGestureRecognizer` 的 `PointerEntered/PointerExited`，拖拽中不触发）。
- **「刷新发现」补文本**：去掉图标型 `Width=32 / ShowContent=False / netIconOp`，改为图标 + 文本的 `Secondary` 按钮（`Padding="12,0"`，宽自适应），文本走 `Loc.T("Net.RefreshDiscovery")`。

验证：WPF 基础页实机截图 `v-fix-hover6.png` 确认侧栏顶部无缝隙、本机卡片已无绿底绿框、状态三色正确；悬停与网络页按钮文本因本机前台窗口被其他程序长期占用，未取得可比截图，以代码为准（三端编译通过）。

### 7.10 程序页操作区统一为库 ToolBar（2026-12-11）

**现象**：程序页「添加程序 / 删除程序 / 启动程序 / 停止程序」四个按钮显示为四个方形蓝底图标格，与基础页、传输页的工具条观感不一致。

**根因**：这三处本来就已经是 `ui:ToolBar`，但都写成 `DisplayMode="Auto" + HorizontalAlignment="Left" + ButtonAppearance="SoftPrimary"`。Auto 模式在可用宽度不足（`Left` 对齐 → 容器不给宽度）时退化为「仅图标」，于是看起来像一排方块按钮，而不是工具条。

**修复**（三端同规则，与 `LayoutActionsBar` / 传输页 `ToolBar` 保持一致）：

- WPF `ProgToolBar`：`DisplayMode="IconAndText"`、`HorizontalAlignment="Stretch"`、`Background="Transparent"`、`BorderThickness="0"`、`Padding="0"`、`MinHeight="0"`，去掉 `ButtonAppearance="SoftPrimary"`。
- MAUI `ProgToolBar`：`DisplayMode="IconAndText"`、`HorizontalOptions="Fill"`、`Padding="0"`、`MinimumHeightRequest="0"`、`BackgroundColor="Transparent"`。
- Avalonia `ProgToolBar`：`DisplayMode="IconAndText"`、`HorizontalAlignment="Stretch"`、`Background="Transparent"`、`BorderThickness="0"`、`Padding="0"`、`MinHeight="0"`。

**约束**：`DisplayMode="Auto"` 必须配 `Stretch` 宽度，否则容器给不到宽度就会退化为仅图标；需要稳定「图标 + 文字」时直接用 `IconAndText`。

验证：三端编译通过（0 错误）。本机桌面被其他程序的 topmost 层长期覆盖（z 序顶部为 explorer / SecureConnect 窗口，`SetWindowPos(HWND_TOPMOST)` 与 `SetForegroundWindow` 均被拒），`PrintWindow(PW_RENDERFULLCONTENT)` 对该 WPF 窗口返回全黑，因此本轮未取得程序页实机截图。


### 7.11 移除布局区「按住拖拽互换」提示（2026-12-11）

用户要求删掉布局工具条右侧的蓝色提示文字，三端一并移除 `LayoutDragTipText` 及其引用：

- WPF：`MainWindow.xaml` 删 `DockPanel` 内 `TextBlock`；`MainWindow.xaml.cs` 删 `LayoutDragTipText.Text = Loc.T("Layout.DragTip");`。
- Avalonia：`MainWindow.axaml` 删同名 `TextBlock`（代码里原本无引用）。
- MAUI：`MainPage.xaml` 删刚补回的 `TextBlock` 并把 `LayoutActions` 的 `ColumnDefinitions="*,Auto"` 简化为单列；`MainPage.xaml.cs` 删 `ApplyLayoutActionsPlacement` 里的 `narrow` 计算与 `IsVisible` 赋值、删本地化赋值。

注：`Loc.T("Layout.DragTip")` 资源键保留未删（当前无引用，不影响运行）。验证：WPF / MAUI（windows + android）/ Avalonia 三端编译 0 错误，源码已无 `LayoutDragTipText` 残留。


### 7.12 ToolBar 背景被库强制覆写（2026-12-11）

**现象**：MAUI 共享/传输页的工具条右侧多出一条浅色背景带，同一端基础页的工具条却与页面同底色。

**根因**：库 `ToolBar` 无条件给自己的背景上色——MAUI `ToolBar.ApplyTheme()` 直接 `BackgroundColor = ThemeColors.Get("Layer")` 并订阅 `ThemeService.Changed`；Avalonia `ApplyChrome()` 直接写 `Background / BorderBrush / BorderThickness`。端内在 XAML 里显式设的 `Transparent` 被随后覆写，于是深色主题下 `Layer(#1E293B)` 在 `CardBg` 卡片内看不出，落到页面底色 `WinBg(#0F172A)` 上就显出一条亮带。

**修复**：库改为「尊重端内显式值」——MAUI 新增 `_applyingChrome` / `_chromeBackgroundOverridden`（构造函数 `PropertyChanged` 里检测外部对 `BackgroundColor` 的赋值并置位），`ApplyTheme()` 只在未显式设置时写 `Layer`；Avalonia 用 `IsSet(BackgroundProperty / BorderBrushProperty / BorderThicknessProperty)` 三者为 false 时才设 chrome。WPF 端本无此问题（模板用 `TemplateBinding`，local 值优先）。

**约束**：库控件不得在主题刷新里无条件覆盖外观属性；需要默认值时只写「未被显式设置」的路径。

验证：重打 `FlyScreen.Ui.Maui.0.1.0` / `FlyScreen.Ui.Avalonia.0.1.0`、清 `~\.nuget\packages\flyscreen.ui.*` 缓存后，MAUI（windows + android）与 Avalonia 重编 0 错误。

### 7.13 全端主题接入审计与修补（2026-12-12）

对三端宿主页面、独立窗口与插件工具逐项核对「是否走控件库色键 + 动态资源 + 弹窗是否调用主题应用」，结论与修补如下。

已正确接入、无需改动：

- WPF 主窗与 11 个端内对话框均调 `ThemeService.ApplyToChildWindow`（构造函数 + `Loaded` 各一次），XAML 全 `DynamicResource`，代码无硬编码色。
- Avalonia 端内 12 个窗口同规则（`DesktopThemeService.ApplyToChildWindow`），`Themes/WinParity.axaml` 仅作静态兜底。
- MAUI 端内页面全 `DynamicResource`；弹层走 `MauiThemeService.ApplyToDialog` / `DialogShell.PrepareOverlayPage`；库色板由 `ThemeService.Apply` 逐键写入 `Application.Resources`（写索引器，`DynamicResource` 会实时刷新）。
- 插件：WPF 的 PortProxy / VideoWall 各 Dialog 在自身构造函数里调 `WpfDialogTheme.ApplyTo`；FileVault 三端、SharedDevices 三端经 `context.ApplyWindowTheme` 注入端内主题服务。

本轮修补：

1. MAUI `PhoneTouchpadPage.xaml`：21 处 `{StaticResource 颜色键}` 全改 `{DynamicResource}`（`StaticResource` 在 MAUI 只取一次，切主题/壁纸不刷新）。
2. WPF `ProgramSettingsWindow`：补 `ThemeService.ApplyToChildWindow`（构造函数 + `Loaded`），并把 `Brushes.Gray / LightGray / White` 与 `#F3F4F6` 换成 `TryResourceBrush("Muted"/"Line"/"SubtleBg"/"CardBg")`，原硬编码仅作 fallback。
3. WPF `ProjectionFeatureToastWindow`：补主题调用；`#F21F1F23 / #3F3F46 / #F3F4F6 / #D1D5DB` 换成 `CardBg / Line / Text / Muted`，两个文本改用原生 `TextBlock`（库 `TextBlock` 会 `SetResourceReference` 压掉 XAML 里的前景色）。
4. Avalonia `ProjectionFeatureToastWindow`：同 3（`DesktopThemeService.ApplyToChildWindow` + 四个色键）。
5. Avalonia 插件 `VideoWallDesktopUiContributor` / `SharedDevicesDesktopUiContributor`：弹窗补 `context.ApplyWindowTheme`（构造函数 + `Opened`），`VideoWallPanel` 新增 `WindowThemeApplier` 属性承接；`AddSourceWindow.axaml` 补 `WinBg / Text / UiFont`（原来连窗口背景都没设，深色主题下会露白底）。
6. MAUI 插件 `VideoWallMauiUiContributor` / `PortProxyMauiUiContributor`：模态页补 `context.ApplyWindowTheme`（`DialogShell.PrepareOverlayPage` 遮罩弹层），三个 `VideoWall*Page.ShowAsync` 与 `PortProxyRulePrompt / PortProxyDumpPage.ShowAsync` 增加可选 `preparePage` 参数，面板新增 `WindowThemeApplier` 属性承接。

有意保留、不随主题：

- `VideoWallPlayerControl`（三端）：视频播放覆盖层，黑底 + 深色渐变 + 白色半透明控件，必须固定深色才在任意画面上可读。
- `ScreenExtendSinkWindow`（WPF / Avalonia）：投屏接收沉浸窗，同上。

遗留提示：`src/FlyScreen.App.Maui/Resources/Styles/Styles.xaml`、`Colors.xaml` 未被任何 `App.xaml` / `MauiProgram.cs` 合并（死文件），其中 `Colors.xaml` 里的端内旧 `Blue` 若日后被合并会覆盖库色，清理前不要引用。

验证：WPF / Avalonia / MAUI（windows + android）四组编译 0 错误。

### 7.14 WPF 电脑布局拖拽改为「卡片跟手」（2026-12-12）

**现象**：WPF 基础页拖拽电脑卡片时是系统 OLE 拖放——出现系统拖动快照鬼影、鼠标变成移动光标，与 MAUI 端的「卡片本体跟手、目标格高亮」不一致。

**修复**（WPF 单独）：

- 去掉 `Border Cursor="SizeAll"`，拖拽全程不动鼠标样式（保持箭头）；去掉 `ItemsControl.AllowDrop="True"` 与 `DragOver / DragLeave / Drop` 三个 OLE 事件。
- 改为指针拖拽：`MachineMatrix` 捕获鼠标，超过 10px 阈值进入拖拽态，卡片 `RenderTransform = TranslateTransform(dx, dy)` 跟手、`Opacity=0.88`、`Panel.ZIndex=100` 置顶，与 MAUI `MatrixTouchMoved` 一致；不平移布局，因此不会引起重排。
- 目标格命中用容器（`ContentPresenter`）的布局矩形判断（不含拖拽位移），命中后置 `IsDropTarget`，模板里 3px 蓝框 + `BlueSoft` 底色高亮。
- 松开（`PreviewMouseLeftButtonUp`）命中非源槽则 `SwapSlotData` + `SyncSlotLocalFlags / RefreshPositionLabels / RefreshSlotBoundRemotes / RedrawArrows`，否则取消；`LostMouseCapture` 兜底还原视觉。状态栏提示沿用 MAUI 文案：「拖动 X，放到目标格松开」「未放到其它格子，已取消互换」「已互换位置（请点「应用」同步）」。

验证：WPF 端编译 0 错误。

补充（同轮）：WPF 布局区的环路虚线箭头功能整体删除——移除 'ArrowCanvas'、'RedrawArrows' / 'CellCenter' / 'MachineMatrix_SizeChanged' 及全部调用点（初始化、布局切换、增删槽位、拖拽结束、导航切换）。MAUI / Avalonia 从未有该元素，无需同步。
