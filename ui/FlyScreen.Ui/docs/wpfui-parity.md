# WPF-UI 对标进度表

对照项目：[lepoco/wpfui](https://github.com/lepoco/wpfui)（`Wpf.Ui.Controls` / Themes）。

状态约定：

| 状态 | 含义 |
| --- | --- |
| 已对齐 | 首期 API/用法可对标，可在 Gallery 演示 |
| 已对齐 * | 已覆盖对标能力，并有本地扩展（见备注） |
| 未开始 | 尚未实现 |
| 骨架 | 仅工程/主题挂接，无控件 |

端列：`WPF` / `MAUI` / `Avalonia`。

---

## 主题与基础设施

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| ThemesDictionary | ThemesDictionary | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Light/Dark/Wallpaper；含现网别名 Blue/CardBg/Warn/SuccessSoft/…；MAUI/Avalonia 经 ThemeService 写入 |
| — | BusinessChrome / FlyTheme | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 现网 Style 键 PrimaryBtn/Card/SegBtn/NetIconOp/Dlg*；Avalonia Classes dlg*/netIconOp |
| ApplicationTheme.Custom/Wallpaper | ApplicationTheme.Wallpaper | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 | WPF 壁纸窗体完整；MAUI/Avalonia 令牌含 Wallpaper |
| ControlsDictionary | ControlsDictionary | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 | WPF Generic；Avalonia ControlsDictionary；MAUI 代码控件 |
| ApplicationThemeManager | ThemeService | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Apply / Toggle；含 ListView* 语义刷别名 |
| ControlAppearance | ControlAppearance | 已对齐 | 共享枚举 | 共享枚举 | 已对齐 | Core 枚举 |
| FontTypography | FontTypography + Typography.xaml | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Caption…Display；两端以代码映射平台字体尺寸/字重 |
| SymbolRegular / SymbolFilled | Symbol + SymbolGlyph | 已对齐 * | 共享 | 共享 | 已对齐 * | Path 图标；Filled 透明度加重；非 Fluent 字体 glyph |
| SymbolIcon / IconElement | SymbolIcon / IconElement | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | MarkupExtension 可用；两端使用共享 Path 数据 |

---

## Shell

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| FluentWindow | FluentWindow | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Avalonia 无边框 + TransparencyLevelHint；MAUI 为 ContentPage 近似 |
| TitleBar | TitleBar | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Bracket 系统按钮贴顶共边；最大化/还原图标互切；Avalonia 原生命令/拖拽；MAUI 请求事件 + IsMaximized |
| ClientAreaBorder | ClientAreaBorder | 已对齐 | 已对齐 * | 已对齐 | 已对齐 * | Avalonia 最大化安全边距；MAUI 固定客户区边框 |
| WindowBackdrop | WindowBackdropType | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Avalonia 映射 Mica/Acrylic 提示；MAUI 保留宿主可消费状态 |

---

## 基础控件

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| Button | Button | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Appearance 含 SoftPrimary/SoftCaution；圆角 8；Bracket 8 种；**勿全局 MinWidth/Height**（壳层标题钮/侧栏） |
| HyperlinkButton | HyperlinkButton | 已对齐 | 已对齐 | 已对齐 | 已对齐 | NavigateUri |
| ToggleSwitch | ToggleSwitch | 已对齐 | 已对齐 | 已对齐 | 已对齐 | |
| TextBox | TextBox | 已对齐 | 已对齐 | 已对齐 | 已对齐 | PlaceholderText |
| PasswordBox | PasswordBox | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 高 36 / 圆角 6；ShowPasswordTip/HidePasswordTip/IsRevealed/Placeholder 别名；peek 按平台近似 |
| NumberBox | NumberBox | 已对齐 | 已对齐 | 已对齐 | 已对齐 | 增减按钮 + FormatString |
| CheckBox | CheckBox | 已对齐 | 已对齐 | 已对齐 | 已对齐 | |
| ComboBox | ComboBox / ComboBoxItem | 已对齐 | 已对齐 * | 已对齐 | 已对齐 * | 实心下拉；MAUI 基于 Picker |
| DropDownButton | DropDownButton | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Flyout ContextMenu + IsDropDownOpen |
| SplitButton | SplitButton | 已对齐 | 已对齐 | 已对齐 | 已对齐 | 主区点击 + 右侧下拉 |
| Anchor | Anchor | 已对齐 | 已对齐 | 已对齐 | 已对齐 | 基于 HyperlinkButton |
| RichTextBox | RichTextBox | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | PlaceholderText + CornerRadius；MAUI 为 Editor 近似 |
| AutoSuggestBox | AutoSuggestBox | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 建议过滤；Icon + IconPlacement |
| CalendarDatePicker | CalendarDatePicker | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | SelectedDate；跨端日期选择器近似 |
| TimePicker | TimePicker | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | SelectedTime；跨端时间选择器近似 |
| ToolBar | ToolBar / ToolBarItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 左右停靠；统一 ButtonAppearance |
| — | ButtonEdit | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 业务迁入；尾钮 OpenFile/OpenFolder/Custom |
| — | SegmentedControl | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 对标 SegBtn；选中 SoftPrimary |

---

## 表面 / 卡片

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| Card | Card | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Content + Footer；Avalonia `UiCard` 现为 Card 子类 |
| CardControl | CardControl | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Header + Icon |
| CardAction | CardAction | 已对齐 | 已对齐 * | 已对齐 | 已对齐 | Chevron；MAUI 扩展 Text / Command / Clicked |
| CardExpander | CardExpander | 已对齐 | 已对齐 | 已对齐 | 已对齐 | IsExpanded |
| CardColor | CardColor | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Color / Title / Subtitle |

---

## 反馈

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| InfoBar | InfoBar | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Severity / IsOpen |
| Snackbar | Snackbar | 已对齐 | 已对齐 | 已对齐 | 已对齐 | ShowAsync + Timeout + Appearance + 关闭按钮；MAUI 扩展 Message |
| SnackbarPresenter | SnackbarPresenter | 已对齐 | 已对齐 | 已对齐 | 已对齐 | |
| ProgressRing | ProgressRing | 已对齐 | 已对齐 * | 已对齐 | 已对齐 | 不确定动画 + Progress 确定弧；MAUI 用 GraphicsView 绘制近似 |
| ProgressBar | ProgressBar | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Value 确定进度 + IsIndeterminate |
| — | LoadingOverlay | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 业务迁入；短弧旋转 + 遮罩 + Message |
| — | PlaybackSlider | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | VideoWall Seek/Volume；PlaybackAccent / PlaybackTrackBg |
| ContentDialog | ContentDialog + ContentDialogHost / Service | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | ShowAsync；Host 隔离浮层；**Dlg\* 度量**：壳圆角 12 / 标题栏 36 / Footer 分区 / 钮高 34 |
| — | DialogChrome（WPF Styles） | 已对齐 * | — | 已对齐 * | 已对齐 * | DlgCard/TitleBar/Footer/Btn；Avalonia 同名 Style；MAUI 用 DialogShell |
| — | DialogShell（MAUI） | — | 已对齐 * | — | 已对齐 * | 对标 MauiDialogShell；Title/Body/Footer；PrepareOverlayPage；标题栏 36 / 壳圆角 12 |
| MessageBox | MessageBox | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | ShowDialogAsync；扩展 Severity / ShowAsync；WPF 为 Window，Avalonia/MAUI 为 Overlay 覆盖层 |
| Badge | Badge | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Appearance；扩展 CornerRadius |
| InfoBadge | InfoBadge | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Severity + Value |
| Flyout | Flyout | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | IsOpen/Placement；扩展 PlacementTarget + 实心浮层；MAUI Placement 为 FlyoutPlacementMode |
| ThumbRate | ThumbRate | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Liked/Disliked；State 双向绑定 |
| RatingControl | RatingControl | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Value/半星；扩展 MaxRating / IsReadOnly |

---

## 导航

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| NavigationView | NavigationView | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Left/Top/Compact/Minimal + BackStack；跨端代码布局 |
| NavigationViewItem | NavigationViewItem | 已对齐 | 已对齐 | 已对齐 | 已对齐 | TargetPageType |
| NavigationViewItemHeader | NavigationViewItemHeader | 已对齐 | 已对齐 | 已对齐 | 已对齐 | |
| NavigationViewItemSeparator | NavigationViewItemSeparator | 已对齐 | 已对齐 | 已对齐 | 已对齐 | |
| — | SideNav / SideNavItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 现网主壳侧栏；宽 168 / 行高 40 / 圆角 8；选中 AccentLight，不洗图标色 |
| BreadcrumbBar | BreadcrumbBar | 已对齐 | 已对齐 | 已对齐 | 已对齐 | ItemClicked.Index + MaxDisplayedItems（斜杠分隔） |
| CapsuleBreadcrumb / FlyBreadcrumbBar | CapsuleBreadcrumbBar | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 胶囊芯片；激活 AccentLight/Accent；Chevron；内嵌关闭；主题悬停 |
| PathBreadcrumb / FlyPathBreadcrumbBar | PathBreadcrumbBar | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 透明导航 + 单层地址栏描边；› 同级 / … 折叠；空白编辑无嵌套输入框；ControlFillHover |
| TabView / TabViewItem | TabView / TabViewItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 向日葵条带；可选 Icon；溢出「⋯」更多（选中移最左）；Close 模式/位置；WPF 可拖拽重排 |
| MenuItem (Symbol) | MenuItem | 已对齐 | 已对齐 * | 已对齐 | 已对齐 * | Icon 属性；MAUI 基于 Button 近似 |

---

## 列表 / 数据 / 滚动

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| — | ListBox / ListBoxItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | HandyControl 结构；主题色板；悬停/选中；Small/Custom |
| ListView / ListViewItem | ListView / ListViewItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 表头区分 + 行分割线；ListViewRowHover；选中无整表重建 |
| GridView / Column | GridView + GridViewColumn + GridViewAttach | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | ListView 多列；三端 Gallery 同款 Demo |
| DataGrid | DataGrid + DataGridAttach | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 表头/行线/行号；ListView* 令牌 + 行悬停；主题切换不闪烁 |
| TreeViewItem | TreeView / TreeViewItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 展开/缩进/选中/悬停/Small；三端 Gallery 同款 Demo |
| TreeGrid / Header / Item | TreeGrid + TreeGridHeader + TreeGridItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 表头/行线；ListViewRowHover；主题 Changed 刷新 |
| — | PaginationBar | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 独立控件，不挂接列表模板 |
| — | PageIndicator | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Carousel / VideoWall 圆点 |
| DynamicScrollBar / Viewer | DynamicScrollBar + DynamicScrollViewer | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | ScrollBarInteracted / IsScrolling；MAUI 滚动条以 Slider 近似 |
| Virtualizing* | VirtualizingPanelHelpers | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | IsVirtualizing 附加属性；平台容器决定实际回收 |
| VirtualizingWrapPanel | VirtualizingWrapPanel | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Avalonia WrapPanel / MAUI FlexLayout；虚拟化为平台近似 |

---

## 其它

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| Arc | Arc | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | StartAngle / EndAngle / SweepAngle；MAUI GraphicsView 绘制 |
| Image / ImageIcon | Image / ImageIcon | 已对齐 | 已对齐 | 已对齐 | 已对齐 | 圆角 Image + 图标尺寸 |
| FontIcon | FontIcon | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Glyph + Fluent/MDL2 字体 |
| TextBlock (Typography) | TextBlock + FontTypography | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Caption…Display；代码映射字体尺寸/字重 |
| NotifyIcon / Tray | NotifyIcon | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | Avalonia 运行时接 TrayIcon；MAUI 为宿主接入占位（移动端无系统托盘） |
| — | Carousel | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Installer 轮播 + VideoWall 箭头/圆点；AutoPlay / Hover 导航 |
| — | EmptyState | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 标题/说明/图标/操作 |
| — | ToolCard | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 主壳工具卡；配 ToolCardMore* Style |
| — | ActionToast | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 可操作浮层（主/次/超时） |
| — | MediaTransportChrome | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 播放器顶/底运输条壳 |
| — | MediaDesktopFloatHost | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 桌面 PiP/最大化/全屏浮窗（无 Owner、置顶） |
| — | LoadingOverlay / PlaybackSlider / ButtonEdit / SegmentedControl | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 业务扩展 |

---

## 首期已完成（三端 Gallery 可演示）

- ThemesDictionary / ControlsDictionary / ThemeService
- SymbolIcon / FontIcon / ImageIcon / Image / Arc
- FluentWindow（WindowBackdropType） / TitleBar / ClientAreaBorder
- Button / HyperlinkButton / Anchor / DropDownButton / SplitButton / ToolBar
- ToggleSwitch / TextBox / PasswordBox / NumberBox / RichTextBox
- MAUI 单行输入垂直居中：`FlyInput.Configure` + Gallery `EntryVerticalCenter`（WinUI ContentElement / Placeholder）
- AutoSuggestBox / CalendarDatePicker / TimePicker / MenuItem
- Card / CardControl / CardAction / CardExpander / CardColor
- InfoBar / Snackbar / ProgressRing / ProgressBar / ContentDialog（Host / Dlg 度量）/ DialogChrome
- MessageBox / Badge / InfoBadge / Flyout / ThumbRate / RatingControl / LoadingOverlay / PlaybackSlider
- Carousel / PageIndicator / EmptyState / ToolCard / ActionToast / MediaTransportChrome
- NavigationView / SideNav / BreadcrumbBar / CapsuleBreadcrumbBar / PathBreadcrumbBar / TabView
- ListBox / ListView / GridView / DataGrid / TreeGrid / TreeView / VirtualizingWrapPanel
- PaginationBar / DynamicScrollBar / DynamicScrollViewer
- NotifyIcon
- Avalonia / MAUI Gallery：与 WPF 同名同序 Demo（导航轨 + DemoLayout 预览/属性面板）

## 更新规则

每完成一项对齐：将对应行的端状态与「状态」列改为 **已对齐** 或 **已对齐 ***，并在 Gallery 增加/更新 Demo 页。禁止使用「部分对齐」。
