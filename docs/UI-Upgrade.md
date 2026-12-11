# FlyScreen 控件与主题升级说明（FlyScreen.Ui 控件库）

本文档记录本次把 FlyScreen 仓库内自带控件/主题（原 `src\Controls`、`src\Theme`）迁移到独立控件库 **FlyScreen.Ui** 的过程、各端主界面升级方式，以及**哪些控件已升级、哪些没有升级**。

- 迁移目标：只替换控件与主题，**业务逻辑与功能仍保留在 FlyScreen 仓库内**。
- 控件库来源：`D:\Source\Repos\FlyScreen.Ui`，本地包目录 `D:\Source\Repos\FlyScreen.Ui\artifacts\nuget`，版本统一 `0.1.0`。
- 覆盖端：WPF（App.Windows + 三个 `*.Ui.Win` 工具）、Avalonia（App.Desktop / App.Linux / App.Mac + 全部 `*.Ui.Desktop` 工具）、MAUI（App.Maui + 全部 `*.Ui.Maui` 工具），以及 `setup\FlyScreen.Setup`、`setup\FlyScreen.Uninstaller`。

---

## 1. 依赖与包源

控件库发布为 5 个 NuGet 包，**没有独立的 Theme 包**（主题色板并入 `FlyScreen.Ui`，各平台包带自己的 Themes 资源）：

| 包 | 内容 |
| --- | --- |
| `FlyScreen.Ui` | 主题（`ApplicationTheme` / `ThemePalette` / `ThemeService`）、外观枚举、导航模型、图标目录 `IconCatalog` |
| `FlyScreen.Ui.Icons` | 图标路径/符号枚举（`Symbol`、`IconCatalog`） |
| `FlyScreen.Ui.Wpf` | WPF 控件 + `Themes/ThemesDictionary`、`ControlsDictionary`、`WpfDialogTheme` |
| `FlyScreen.Ui.Avalonia` | Avalonia 控件 + `Themes/Business{Action,Dialog,Shell}Styles.axaml` |
| `FlyScreen.Ui.Maui` | MAUI 控件 + `ThemeService`、`MauiIcon`、`DialogShell` |

`NuGet.Config` 新增本地源：

```xml
<add key="flyscreen-local" value="..\FlyScreen.Ui\artifacts\nuget" />
```

**已删除的仓库内项目（可用 git 恢复）**

- `src\Controls\FlyScreen.Ui.Wpf`、`src\Controls\FlyScreen.Ui.Avalonia`、`src\Controls\FlyScreen.Ui.Maui`
- `src\Theme\FlyScreen.Ui.Theme`、`src\Theme\FlyScreen.Ui.Theme.Wpf`、`src\Theme\FlyScreen.Ui.Theme.Maui`、`src\Theme\FlyScreen.Ui.Theme.Avalonia`

**新增的仓库内项目**

- `src\FlyScreen.MauiCompat`：控件库新版不再提供的 MAUI 端能力补齐（`MauiIconImage` 图标栅格化、`OsPictureInPictureBridge`）。仅搬运原实现，不改行为。

Docker 打包（Relay 镜像）需要控件库包，因此新增：

- `src\nuget-local\`：`FlyScreen.Ui.0.1.0.nupkg`、`FlyScreen.Ui.Icons.0.1.0.nupkg`
- `src\NuGet.docker.config`：docker 构建专用源配置（Dockerfile 内改名为 `NuGet.config`）

---

## 2. 主题系统迁移

| 原实现 | 现实现 |
| --- | --- |
| `<theme:WpfTheme/>` 合并字典 | `<uis:ThemesDictionary Theme="Light"/>` + `<uis:ControlsDictionary/>`（`xmlns:uis="clr-namespace:FlyScreen.Ui.Themes;assembly=FlyScreen.Ui.Wpf"`） |
| `ThemePalette.All`、`ThemePalette.SupportsWallpaper` | `ThemeService.Options` / `DesktopThemeService.Options`、`SupportsWallpaper` |
| 字符串主题 id（`Light`/`Dark`/`Custom`） | 保留业务 id，新增 `ResolveTheme(string) → ApplicationTheme`、`ThemeId(ApplicationTheme) → string` 双向映射；`Custom` 映射到库的 `ApplicationTheme.Wallpaper` |
| 对话框配色 | WPF `WpfDialogTheme.ApplyTo/ActiveTheme`、`ThemePalette.ForDialog(...)` |
| MAUI `MauiTheme.ApplyColors` | 应用侧 `MauiThemeService.ApplyColors(ResourceDictionary?, IReadOnlyDictionary<string,string>)`，写入 `key` 与 `key+"Brush"` |
| MAUI 面板逐控件 `ApplyTheme(...)` | 删除，控件库控件自动跟随 `Application.Resources` / `Page.Resources` |

库色板保留了全部 legacy 键（`Blue/CardBg/PopupBg/WinBg/Text/Muted/Line/SubtleBg/ListBg/PaneBg/ScrollThumb*` 等），因此端内既有 `{DynamicResource Muted}` 一类引用无需改键；壁纸层改由 `FluentWindow.ApplyThemeChrome` / `WallpaperSource` 统一绘制。

**端内保留（非控件库能力，未升级）**

| 文件 | 原因 |
| --- | --- |
| `src\FlyScreen.App.Desktop\Themes\ScrollBar.axaml` | AValonia 控件库无等价滚动条样式；颜色仍取库键 `ScrollTrack/ScrollThumb/ScrollThumbHover/ScrollThumbDrag` |
| `src\FlyScreen.App.Windows\Helpers\WpfIcon.cs`、`src\Tools\FileVault\FlyScreen.Tool.FileVault.Ui.Win\WpfIcon.cs` | 控件库无 WPF `Geometry` 工厂，按 `IconCatalog.GetPath(code)` 构造 `Geometry` 的薄封装 |
| `src\FlyScreen.MauiCompat\MauiIconImage.cs` | 库新版不再提供图标→`ImageSource` 栅格化 |
| `src\FlyScreen.MauiCompat\OsPictureInPictureBridge.cs` | 库新版不再提供画中画桥接 |
| `src\FlyScreen.App.Maui\Platforms\Windows\WinUiPathGeometry.cs` | 库包内该类型被条件编译包裹未导出，按原逻辑在应用侧重写 |
| 各端业务样式（`NavBtn`、`PrimaryBtn`、`TitleBarBtn`、`card`、`*.Brush` 等） | 属业务外观与版式，不属控件库替换范围；仅确保颜色来自库色板 |

---

## 3. 各端主界面升级

### 3.1 WPF（`src\FlyScreen.App.Windows\MainWindow.xaml`）

- 根元素 `Window` → **`ui:FluentWindow`**，删除手写 `WindowChrome`、外层 1px 描边 `Border`、`WallpaperImage`/`WallpaperScrim` 图层。
- 手写标题栏（自绘最小化/最大化/关闭、拖拽、双击最大化）→ **`ui:TitleBar`**：`Title="玄鸟"`、`Icon` 为应用图标、业务入口（投影、消息+未读角标）移入 `TrailingContent`。
- 壁纸与半透明衬底由 `FluentWindow.WallpaperSource` / `SurfaceOpacity` 承担，`ThemeService` 在 `root is FluentWindow` 时走 `ApplyThemeChrome`。
- 代码后置删除 `TitleBar_MouseLeftButtonDown`、`UpdateTitleMaxGlyph`、`UpdateWindowOuterBorder`，保留窗口阴影 `ApplyWindowRoundedShadow`。
- 左侧工具操作栏 `RadioButton` 栈（基础/网络/共享/安全/高级/程序/工具 + 日志/关于/帮助页脚）→ **`ui:GalleryNav`**（`ShellNav`，`LayoutMode="Expanded"`）：条目由 `GalleryNavEntry.Create(key, header, icon, footer)` 在 `BuildNavItems()` 里构建，`ItemInvoked` 映射到 `ShowPage(index)`，`SelectedKey` 与页面双向同步；搜索框宽度绑定 `PaneWidth`，导航列改为 `Auto` 宽。
- 文字动作按钮 → **`ui:Button`**（`Appearance` 取代 `PrimaryBtn`/`NormalBtn`/`SoftBlueBtn`/`SoftWarnBtn` 样式），相邻按钮收进 **`ui:ButtonGroup`**：底部「应用/隐藏到托盘/退出」、安全密钥「生成/同步」、传输「直接传输/打开收件箱/接收剪贴板/清除已完成」、帮助「帮助文本/检查更新/问题检查/重置服务」、电脑列「添加/移除/刷新连接」（纵向）、壁纸「选择/清除」。
- 程序页与日志页工具条 → **`ui:ToolBar` + `ui:ToolBarItem`**（`DisplayMode=Auto`、`ButtonAppearance` 对齐原 SoftBlue/透明样式）；`UpdateProgToolMode`/`UpdateLogToolMode`、`ProgToolsCompact`/`LogToolsCompact` 等手写窄屏逻辑删除；日志级别下拉框留在 ToolBar 左侧同排。两处工具条均 `HorizontalAlignment="Left"`，不再横向撑满；日志页工具条另设 `Background=Transparent`/`BorderThickness=0`/`Padding=0`/`MinHeight=0`，只保留图标项本身。
- **单选按钮组 → `ui:SegmentedControl`**：右上「1×4 / 2×2」布局切换（`LayoutSeg`）与设备筛选「全部/本地/远程/服务」（`DevFilterSeg`）由端内 `RadioButton`+`SegBtn` 样式改为库分段控件，`SelectedIndex` 与业务状态双向同步（`LayoutSeg_SelectionChanged`、`DevFilterSeg_SelectionChanged`），`ApplyLayoutGrid`/`LoadUiFromSettings`/`RefreshPositionLabels`/`RedrawArrows` 等改为读 `SelectedIndex`。
- 按钮组改为**连体单元**：安全密钥、电脑列（纵向）、壁纸、传输、帮助共 5 处 `ui:ButtonGroup` 由 `Spacing="8"` 改为 `Spacing="0"`（段内共边、首尾圆角）；底部「应用/隐藏到托盘/退出」是主次分明的独立动作，保留 `Spacing="8"`。
- 修复：后端端点列表里 `<ComboBox Style="{StaticResource ConnKindCombo}">` 引用的端内样式在迁移中丢失，切到网络页时抛 `XamlParseException: 无法找到名为"ConnKindCombo"的资源` 导致崩溃；已去掉该 `Style` 引用，改用控件库 `ComboBox` 默认样式。
- **程序编辑器窗口（`ProgramEditorWindow.xaml`）**：原 `WrapPanel` + `EditorToolBtn`/`EditorRunBtn` 自制钮 + `ToolsCompact` 手动藏字 → `ui:ToolBar`（新建/保存/依赖/配置/查找/生成/调试，`DisplayMode="Auto"`、透明底、零边框、零内边距）+ `ui:ButtonGroup`（运行 `Appearance="Primary"` + 停止），文件切换按钮留在同一行第三列。删除 `EditorRunBtn`/`EditorToolIcon`/`EditorToolLabel` 样式、`ToolsCompact` DP、`ToolBarHost_SizeChanged`/`UpdateToolMode`/`SetToolButton`；调试钮图标改为切 `Symbol`（Play/Pause）。

### 3.2 Avalonia（`src\FlyScreen.App.Desktop\MainWindow.axaml`，Linux/Mac 共用）

- 客户端标题栏 `Border`（自绘拖拽 + 自绘系统键）→ **`ui:TitleBar`**，保留 Linux/Mac 平台操作区（`TitlePlatformActionsPanel`）、投影、消息角标。
- 窗口根仍为 `Window`（`ExtendClientAreaToDecorationsHint="False"`，Windows 端继续使用系统标题栏与 DWM 边框），**未**切换为 `ui:FluentWindow`；这是与 Gallery 的差异项，见第 6 节。
- 左侧导航 `RadioButton` 组 → **`ui:GalleryNav`**（`LayoutMode="Expanded"`，同一套 `GalleryNavEntry` 构建 + `ItemInvoked` → `ShowPage`），`Nav_Changed`/`NavPageIndex` 删除；搜索框宽度绑定 `PaneWidth`，导航列改为 `Auto`。
- 按钮与按钮组：底部动作、安全密钥、传输、帮助、电脑列、壁纸改用 **`ui:Button`**（保留端内 `primary/normal/softBlue/softWarn` 类名以维持原有配色）并包进 **`ui:ButtonGroup`**（`Layout="Stack"` 按内容宽堆叠）。
- 程序页、日志页工具条 → **`ui:ToolBar`**（代码构建条目），`UpdateProgToolMode`/`UpdateLogToolMode`/`Set*ToolCompact` 删除；日志级别下拉框放在 ToolBar 左侧同一行（`Grid ColumnDefinitions="Auto,*"`）；两处工具条 `HorizontalAlignment="Left"`，日志页另设透明背景/零边框/零内边距。
- 「1×4 / 2×2」与「全部/本地/远程/服务」由 `RadioButton.seg` 改为 **`ui:SegmentedControl`**（`<ui:SegmentedControl.Items>` 属性元素，`SelectionChanged` 为普通 `EventHandler`，`_syncingLayout` 防重入）。
- `ui:ButtonGroup` 5 处改 `Spacing="0"` 连体（底部动作组保留 8）。
- **程序编辑器窗口（`ProgramEditorWindow.axaml`）**：`WrapPanel` + `Button.editorTool`/`editorRun` → `ui:ToolBar`（条目在 code-behind 构建，`Items` 只读）+ `ui:ButtonGroup`（运行 Primary + 停止）；删除 `ToolBarHost_SizeChanged`/`UpdateToolMode`/`SetToolsCompact` 与 `*Text` 文案切换，调试钮改切 `Symbol`。

### 3.3 MAUI（`src\FlyScreen.App.Maui\MainPage.xaml`）

- 根元素 `ContentPage` → **`ui:FluentWindow`**；删除端内 `WallpaperImage` / `WallpaperScrim` 图层。
- `MainPage.ApplyWallpaper(string?)` 改为设置 `WallpaperSource`（衬底 `SurfaceOpacity="0.62"`），不再操作 `Image.Source`。
- 手机顶栏（汉堡/标题/投影/消息）与电脑布局沿用原业务结构，控件均来自控件库。
- 左侧抽屉导航（`SideNavBtn`/`SideNavLabel` 双层 Button+Label）→ **`ui:GalleryNav`**（`LayoutMode="Expanded"`，抽屉宽度与主区左边距都改读 `ShellNav.PaneWidth`）；`Nav_Clicked`、`SetNav(...)` 样式切换删除。
- 按钮/按钮组：底部「应用/隐藏到托盘/退出」、安全密钥、传输工具、壁纸、帮助动作改用 **`ui:Button` + `ui:ButtonGroup`**（`HelpUpdateBtn`/`HelpDiagBtn` 的状态色由 `Style` 切换改为 `Appearance` 切换）。
- 程序页、日志页工具条 → **`ui:ToolBar`**（代码构建条目）；`ApplyProgToolbarLabels`/`ApplyLogToolbarLabels` 删除，传输工具条的图标化压缩逻辑简化为文案刷新；两处工具条 `HorizontalAlignment="Left"`。
- 「1×4 / 2×2」与「全部/本地/远程/服务」由 `SegBtn`/`SegBtnActive` 样式切换改为 **`ui:SegmentedControl`**（条目文本用 `Text=`，`SelectedIndex` 驱动，`_syncingLayoutSeg` 防重入）。
- `ui:ButtonGroup` 4 处（安全密钥、壁纸、传输、帮助）改 `Spacing="0"` 连体（底部动作组保留 8）。
- **程序编辑器页（`ProgramEditorPage.xaml`）**：`FlexLayout` + 原生 `Button` + `ui:ButtonHelper.Icon`（11 个按钮）→ `ui:ToolBar`（返回/新建/保存/依赖/配置/查找/粘贴/生成/调试，条目 code-behind 构建）+ `ui:ButtonGroup`（运行 Primary + 停止）+ 文件切换 `ui:Button`。原来的崩溃即出在这里：`ui:ButtonHelper` 前缀指向 `FlyScreen.Ui.Maui.Controls`，而 `ButtonHelper` 实际在 `FlyScreen.Ui.Maui`，运行时抛 `XamlParseException: Type ButtonHelper not found … Position 16:17`；改为库 `ToolBar` 后不再使用 `ButtonHelper`。

### 3.4 Setup / Uninstaller

- `FlyScreen.Setup\MainWindow.xaml`：`theme:WpfTheme` → `ThemesDictionary Theme="Light"` + `ControlsDictionary`；控件前缀统一为 `uic:`（避免与 `Themes` 命名空间前缀冲突）。
- `FlyScreen.Uninstaller`：`using FlyScreen.Ui.Wpf` 改为按类型别名引用 `FlyScreen.Ui.Controls.SecurePasswordBox`。

---

## 4. 控件升级对照总表

图例：**✅ 已升级**（端内实际使用控件库控件）｜**➖ 未接入**（业务无该场景，未引入）｜**⚠ 端内实现**（库无等价或由业务样式承担）。

| 控件 | WPF | Avalonia | MAUI | 备注 |
| --- | --- | --- | --- | --- |
| `GalleryNav` | ✅ | ✅ | ✅ | 主界面左侧导航（Fluent/Expanded/Compact 三态、页脚项沉底），取代端内 `RadioButton`/自绘导航 |
| `FluentWindow` | ✅ | ⚠ | ✅ | Avalonia 端仍用 `Window` + 系统标题栏 |
| `TitleBar` | ✅ | ✅ | ✅ | 系统键/拖拽由控件内建 |
| `SymbolIcon` / `FontIcon` | ✅ | ✅（`AvaloniaIcon`） | ✅（`MauiIcon`） | 图标取 `IconCatalog` |
| `Button` / `TextBlock` / `TextBox` | ✅ | ✅ | ✅ | 含 `Appearance`、`FontTypography`、`PlaceholderText` 等库 API |
| `PasswordBox`（`SecurePasswordBox` 别名） | ✅ | ✅ | ✅ | 库版 `ApplyTheme()` 为 protected 无参，端内调用已删除 |
| `ButtonEdit` / `ButtonEditItem` | ✅ | ✅ | ✅ | `ButtonEditMode` 使用 `FlyScreen.Ui.Controls.ButtonEditMode` |
| `Card` / `ToolCard` | ✅ | ✅ | ✅ | 卡片底色/描边走库键 |
| `ListView` / `ListBox` / `GridView` | ✅ | ✅ | ✅ | — |
| `DataGrid` | ✅ | ✅ | ➖ | MAUI 端无表格场景 |
| `TreeView` | ✅ | ✅ | ➖ | — |
| `ToolBar` / `ToolBarItem` | ✅ | ✅ | ✅ | 程序页、日志页工具条（`DisplayMode=Auto`：图文 → 仅图标 → 更多）；左对齐、去内边距，端内自适应代码已删除 |
| `Carousel` | ✅ | ✅ | ✅ | 多视频流轮播 |
| `LoadingOverlay` | ✅ | ✅ | ✅ | — |
| `MessageBox` | ✅ | ➖ | ✅ | Avalonia 端用自建对话框流程，未接库 `MessageBox` |
| `ContentDialog` / `DialogShell` | ➖ | ➖ | ✅ | WPF/Avalonia 端沿用既有 `*DialogWindow` 业务弹窗 |
| `SideNav` | ✅ | ✅ | ✅ | 左侧导航 |
| `TabView` | ➖ | ➖ | ✅ | — |
| `ToggleSwitch` | ✅ | ✅ | ✅ | — |
| `PathBreadcrumbBar`（`FlyPathBreadcrumbBar` 别名） | ✅ | ✅ | ✅ | 事件签名 `(_, e) => e.Item/e.Path` |
| `CapsuleBreadcrumbBar`（`FlyBreadcrumbBar` 别名） | ✅ | ✅ | ✅ | 事件参数 `CapsuleBreadcrumbSegmentEventArgs` |
| `EmptyState` | ✅ | ➖ | ➖ | — |
| `RichTextBox` | ✅ | ➖ | ➖ | 帮助页富文本 |
| `PlaybackSlider` | ✅ | ➖ | ➖ | — |
| `NotifyIcon` | ✅ | ➖ | ✅ | 托盘 |
| `HyperlinkButton` | ➖ | ✅ | ➖ | — |
| `NavigationView` | ➖ | ➖ | ➖ | 业务使用自建侧栏 + `SideNav` |
| `InfoBar` / `Growl` / `Snackbar` / `ActionToast` | ➖ | ➖ | ➖ | 未接入（现用端内 Toast 浮层） |
| `ButtonGroup` | ✅ | ✅ | ✅ | 底部动作组、安全密钥、传输工具、帮助动作、电脑列按钮、壁纸按钮；除底部动作组外均 `Spacing="0"` 连体（段内共边、首尾圆角） |
| `SegmentedControl` | ✅ | ✅ | ✅ | 布局「1×4 / 2×2」切换、设备筛选「全部/本地/远程/服务」 |
| `DropDownButton` / `SplitButton` | ➖ | ➖ | ➖ | 未接入 |
| `NumberBox` / `AutoSuggestBox` / `RatingControl` / `PropertyGrid` / `TreeGrid` / `PaginationBar` / `PageIndicator` / `InfoBadge` | ➖ | ➖ | ➖ | 未接入 |
| `DynamicScrollBar` | ⚠ | ⚠ | ➖ | 端内滚动条样式（见第 2 节保留项） |

---

## 5. 升级时的 API 兼容要点（供后续维护参考）

1. **命名空间**：`FlyScreen.Ui.Theme.Icons` → `FlyScreen.Ui.Icons`；`FlyScreen.Ui.Wpf` → `FlyScreen.Ui.Controls`；Avalonia/MAUI 同理加 `.Controls`。为避免与 `System.Windows.Controls` / `Avalonia.Controls` / `Microsoft.Maui.Controls` 同名类型冲突，端内 `.cs` **不再 `using` 整命名空间**，改用单类型别名。
2. **面包屑事件**：由 `Action<Segment>` 改为 `EventHandler<...SegmentEventArgs>`，取 `e.Item`（Path）或 `e.Segment`（Capsule）。
3. **面包屑模型**：`FlyScreen.Core.Models.BreadcrumbSegment` 与端内 `FlyBreadcrumbBar` 已删除，统一使用 `FlyScreen.Ui.Navigation.CapsuleBreadcrumbSegment`、`FlyScreen.Ui.Navigation.PathBreadcrumbItem`；Core 的 `PathBreadcrumbItem`（Id/Title/ParentId）保留，交给库控件前需 `Select` 映射。
4. **MAUI `PasswordBox`**：无 `InnerEntry`、无 `FontSize`、无 `IsRevealed`（用 `IsPasswordRevealed`）、`Placeholder` 代替 Watermark 之外的旧属性；`ApplyTheme` 不可外部调用。
5. **MAUI `Button` 继承 `Border`**：无 `TextColor`，用 `TextColor` 替代方案为 `Appearance` + 子元素着色。
6. **MAUI `MauiIcon` 为静态类**：`SetData`/`Pause` 不存在，用 `MauiIcon.Parse(code)` 与具名 `Geometry`。
7. **MAUI 主题服务**：库 `ThemeService` 无 `ActiveThemeId`，端内 `MauiThemeService.Current` 为唯一来源。
8. **别名迁移**：`SecurePasswordBox`→`PasswordBox`、`FlyPathBreadcrumbBar`→`PathBreadcrumbBar`、`FlyBreadcrumbBar`→`CapsuleBreadcrumbBar`（库内 `CompatAliases.cs` 保留旧名，可逐步替换）。
9. **MAUI `FlyTheme` 命名空间变了**：库内 `FlyTheme : ResourceDictionary`（业务 Style 键总入口：`PrimaryBtn`/`Card`/`SegBtn`/`Dlg*`/`NetIconOpBtn`…）位于 **`FlyScreen.Ui.Maui`**，不在 `FlyScreen.Ui.Maui.Controls`。合并写法：
   ```xml
   xmlns:ui="clr-namespace:FlyScreen.Ui.Maui;assembly=FlyScreen.Ui.Maui"
   ...
   <ui:FlyTheme />
   ```
   写成 `.Controls` 会在运行时抛 `XamlParseException: Type FlyTheme not found`（App 构造阶段即崩溃）。
10. **`MauiIconImage` 属于应用侧兼容层**：它是 `FlyScreen.MauiCompat` 里的类型，**不在** `FlyScreen.Ui.Maui`。XAML 需要单独前缀：
    ```xml
    xmlns:compat="clr-namespace:FlyScreen.MauiCompat;assembly=FlyScreen.MauiCompat"
    ...
    compat:MauiIconImage.IconDisplaySize="16"
    ```
    误把 `MauiIconImage` 挂在 `FlyScreen.Ui.Maui`（`mauiIcons:`）下，会在 `DataTemplate` 实例化时抛 `Type MauiIconImage not found`——注意该前缀同时在用库的 `MauiIcon`，不能整体改前缀。
11. **`GalleryNav` 三端事件与类型不统一**：条目模型统一为 `FlyScreen.Ui.Navigation.GalleryNavEntry`（`Create(key, header, icon, footer:=false)`、`Icon` 收 `FlyScreen.Ui.Icons.Symbol`），但事件参数 WPF 是 `FlyScreen.Ui.Controls.GalleryNavItemRoutedEventArgs`（路由事件 `ItemInvoked`），Avalonia/MAUI 是 `FlyScreen.Ui.Navigation.GalleryNavItemEventArgs`（普通事件），三者都从 `e.Entry` 取条目。`PaneWidth` 为只读/样式属性，随 `LayoutMode` 在 200（Expanded）/88（Fluent）/56（Compact）间变化，需要宽度联动时绑定它而不是写死 168。
12. **`ToolBar.Items` 只有 WPF 可在 XAML 填**：WPF 直接写 `<ui:ToolBarItem>` 子元素；Avalonia/MAUI 的 `Items` 是只读/需代码加入，必须在 code-behind 构建条目并挂事件（MAUI `ToolBarItem.Clicked`，WPF `ToolBarItem.Click`）。另外 WPF/Avalonia 用 `ui:SymbolIcon`/`Symbol` 传图标，MAUI 的 `ToolBarItem` 继承库 `Button`。
13. **`ButtonGroup` 的写法差异**：WPF 直接子元素集合；Avalonia 用 `<ui:ButtonGroup.Items>` 属性元素（`Layout="Stack|Uniform"`）；MAUI 同样用 `Items` 属性元素，条目是 `View`（放 `ui:Button`）。MAUI 库 `Button` 继承 `Border`，**不能**套原生 `Style`（类型不匹配），状态色一律用 `Appearance`（`Primary`/`Secondary`/`SoftPrimary`/`SoftCaution`）切换——WPF/Avalonia 端内旧样式名可保留为等价映射。`Spacing="0"` 得到连体单元按钮组（段内直角、首尾圆角）。
14. **`SegmentedControl` 三端写法差异**：WPF 是 `ItemsControl`，`Items` 直接写子元素（可写字符串），`SelectionChanged` 是路由事件；Avalonia 是 `Border`，`Items` 为 `DirectProperty<AvaloniaList<SegmentedControlItem>>`，必须用 `<ui:SegmentedControl.Items>` 属性元素，事件是普通 `EventHandler`；MAUI 是 `Border`，`Items` 为 `ObservableCollection<SegmentedControlItem>`，条目是库 `Button` 子类，文本用 **`Text`**（不是 `Content`）。三端都靠 `SelectedIndex` 驱动，程序内改选中态需加防重入标志（`_syncingLayout` / `_syncingLayoutSeg`）。
15. **端内样式键可能已随旧主题项目删除**：迁移后若 XAML 仍写 `Style="{StaticResource 旧样式名}"`，编译不报错，运行到该页面才抛 `XamlParseException: 无法找到名为"…"的资源`。已用脚本核对 WPF 端全部 `StaticResource` 引用：仅 `ConnKindCombo` 一处失配（已修复），其余 `Dlg*`/`NetIconOpBtn`/`TransferListItemStyle`/`Card` 等键由库 `BusinessChrome.xaml`、`BusinessListStyles.xaml`、`Controls.xaml` 提供，`Geo*` 由 `IconResources.RegisterTo` 运行时注册。
16. **MAUI `ButtonHelper` 在 `FlyScreen.Ui.Maui`，不在 `.Controls`**：`ui:ButtonHelper.Icon` 之类附加属性必须用指向 `clr-namespace:FlyScreen.Ui.Maui;assembly=FlyScreen.Ui.Maui` 的前缀（本仓库里是 `mauiIcons`）。写成 `FlyScreen.Ui.Maui.Controls.ButtonHelper` 编译不报错（XAML 属性是字符串解析），运行到该页 `InitializeComponent` 才抛 `XamlParseException: Type ButtonHelper not found … Position 16:17`。程序编辑器页已整体改用库 `ToolBar`，不再依赖 `ButtonHelper`。
17. **`ToolBarItem` 没有单项外观**：`ButtonAppearance` 是 `ToolBar` 级属性，模板用 `RelativeSource AncestorType=ToolBar` 绑定，无法给单个条目单独设色。需要在工具条里突出「主操作」时，把它移出 `ToolBar`，与相邻按钮放进 `ui:ButtonGroup`（WPF/Avalonia）或直接用 `ui:Button Appearance="Primary"`（MAUI）。另外 `ToolBarItem` 模板把 `ToolTip` 绑到 `Header`，改提示文案就是改 `Header`。

---

## 6. 已知差异与后续可选

- **Avalonia 主窗未使用 `FluentWindow`**：Windows 端沿用系统标题栏 + DWM 圆角边框，仅标题栏控件升级为库 `TitleBar`。若要与 Gallery 完全一致（无边框 + 客户区标题栏），需同时调整窗口透明、拖拽区域与 DWM 调用，属外观行为变更，本次未做。
- **MAUI `SurfaceOpacity`**：壁纸主题下衬底透明度取 0.62（原实现为 0.10 压噪层），需实际观感确认后微调。
- **未接入控件**：`InfoBar`、`Growl`、`Snackbar`、`ActionToast`、`NavigationView`、`DropDownButton`、`SplitButton`、`PropertyGrid` 等仍为端内自建实现；如需统一视觉，可按端逐步替换，不影响业务逻辑。
- **导航栏宽度已统一为 `Expanded`**：三端 `GalleryNav` 均显式 `LayoutMode="Expanded"`（200px，接近原 168px 的观感）。控件库默认是 `Fluent`（88px），实测该宽度下左栏 10 个条目会滚出可视区、搜索框占位文字被截断，因此显式改为 `Expanded`；`PaneWidth` 随模式联动（Expanded 200 / Fluent 88 / Compact 56），搜索框宽度绑定它，不再写死 168。
- **`Appearance` 取值必须与库枚举一致**：`ControlAppearance` 只有 `Primary/Secondary/Info/Success/Caution/Danger/Light/Dark/Transparent/SoftPrimary/SoftCaution`，**没有** WPF-UI 的 `Subtle`。写错不会编译报错，而是在 `InitializeComponent` 时抛 `XamlParseException`（`Subtle is not a valid value for ControlAppearance`）。标题栏两个图标按钮已改为 `Transparent`。
- **端内旧样式残留**：WPF 的 `NavBtn`/`LogToolBtn` 等样式与 Avalonia 的 `RadioButton.nav` 选择器已无引用，保留未删，便于回退对比。

---

## 7. 构建验证

| 工程 | 结果 |
| --- | --- |
| `FlyScreen.sln`（全量，含 `-p:UsedAvaloniaProducts=`） | 0 错误 |
| `FlyScreen.App.Windows` + `Tools\*.Ui.Win`（3 个） | 0 错误 |
| `FlyScreen.App.Desktop` / `.Linux` / `.Mac` + `Tools\*.Ui.Desktop` | 0 错误 |
| `FlyScreen.App.Maui`（`net10.0-windows10.0.19041.0`、`net10.0-android`） | 0 错误 |
| `Tools\*.Ui.Maui`（6 个） | 0 错误 |
| `setup\FlyScreen.Setup` / `setup\FlyScreen.Uninstaller` | 0 错误 |

运行时验证（MAUI Windows）：`FlyScreen.App.Maui.exe` 启动后主窗「玄鸟」完整渲染（标题栏、左侧导航、电脑布局、底部操作条），且 `PrepareHeavyUi → LoadUi → BindEndpointList` 的连接列表 `DataTemplate` 正常实例化，无 XAML 解析异常。本轮改造后又实测：左侧 `GalleryNav`（Expanded）条目与页脚分隔正常、点击切换页面与选中高亮同步；底部「应用/隐藏到托盘/退出」为库按钮组；程序页 4 个 `ToolBarItem`（添加/删除/启动/停止）与日志页「级别下拉 + 7 个 ToolBarItem」均按图文渲染，窄窗口下折叠为图标。

运行时验证（WPF Windows）：`FlyScreen.exe` 启动后主窗「玄鸟」正常创建并渲染，左侧 `GalleryNav`（Expanded）10 个条目、搜索框、内容页与底部按钮组均正常显示。过程中修掉两个只在运行期暴露的缺陷：① 标题栏按钮写成 `Appearance="Subtle"`（库枚举无此值，编译期不报错），导致 `InitializeComponent` 抛 `XamlParseException`，已改为 `Transparent`；② 网络页端点列表的 `ComboBox` 引用已删除的端内样式 `ConnKindCombo`，切换到网络页时抛 `XamlParseException: 无法找到名为"ConnKindCombo"的资源`（崩溃报告见 `%APPDATA%\FlyScreen\Logs\crash-*.log`），已去掉该引用改用库 `ComboBox` 默认样式。

未做运行验证：Avalonia 端在 Windows 上没有可执行宿主（`App.Desktop` 仅为共享库，宿主为 `App.Linux` / `App.Mac`），只完成编译验证。MAUI 端本轮无法单独运行验证：`FlyScreen.Core.Helpers.SingleInstanceHelper` 使用与宿主无关的互斥量 `Local\FlyScreen.SingleInstance.Mutex`，桌面已有 WPF 实例在运行时 MAUI 进程会立即让位退出（日志 `Warn … Maui-Win 键鼠钩子线程未能及时退出`），这属于单实例设计行为，不是崩溃；验证 MAUI 需先退出 WPF 实例。