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
| ThemesDictionary | ThemesDictionary | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 | Light/Dark/Wallpaper 色板；MAUI/Avalonia 经 ThemeService 写入资源 |
| ApplicationTheme.Custom/Wallpaper | ApplicationTheme.Wallpaper | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 | WPF 壁纸窗体完整；MAUI/Avalonia 令牌含 Wallpaper |
| ControlsDictionary | ControlsDictionary | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 | WPF Generic；Avalonia ControlsDictionary；MAUI 代码控件 |
| ApplicationThemeManager | ThemeService | 已对齐 | 已对齐 | 已对齐 | 已对齐 | Apply / Toggle；含 ListView* 语义刷别名 |
| ControlAppearance | ControlAppearance | 已对齐 | 共享枚举 | 共享枚举 | 已对齐 | Core 枚举 |
| FontTypography | FontTypography + Typography.xaml | 已对齐 | 未开始 | 未开始 | 已对齐 | Caption…Display |
| SymbolRegular / SymbolFilled | Symbol + SymbolGlyph | 已对齐 * | 共享 | 共享 | 已对齐 * | Path 图标；Filled 透明度加重；非 Fluent 字体 glyph |
| SymbolIcon / IconElement | SymbolIcon / IconElement | 已对齐 | 未开始 | 未开始 | 已对齐 | MarkupExtension 可用 |

---

## Shell

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| FluentWindow | FluentWindow | 已对齐 | 未开始 | 未开始 | 已对齐 | WindowChrome；WindowBackdropType（Mica DWM / Acrylic 模糊） |
| TitleBar | TitleBar | 已对齐 | 未开始 | 未开始 | 已对齐 | 最小化/最大化/关闭/拖拽；标题栏按钮主题悬停（关闭为 Danger） |
| ClientAreaBorder | ClientAreaBorder | 已对齐 | 未开始 | 未开始 | 已对齐 | 最大化自动补非客户区 Padding |
| WindowBackdrop | WindowBackdropType | 已对齐 | 未开始 | 未开始 | 已对齐 | 挂在 FluentWindow |

---

## 基础控件

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| Button | Button | 已对齐 | 未开始 | 未开始 | 已对齐 | Appearance + Icon + CornerRadius + ShowContent |
| HyperlinkButton | HyperlinkButton | 已对齐 | 未开始 | 未开始 | 已对齐 | NavigateUri |
| ToggleSwitch | ToggleSwitch | 已对齐 | 未开始 | 未开始 | 已对齐 | |
| TextBox | TextBox | 已对齐 | 未开始 | 未开始 | 已对齐 | PlaceholderText |
| PasswordBox | PasswordBox | 已对齐 | 未开始 | 未开始 | 已对齐 | 眼睛显隐 + 末位 1s peek + Placeholder |
| NumberBox | NumberBox | 已对齐 | 未开始 | 未开始 | 已对齐 | 增减按钮 + FormatString |
| CheckBox | CheckBox | 已对齐 | 未开始 | 未开始 | 已对齐 | |
| ComboBox | ComboBox / ComboBoxItem | 已对齐 | 未开始 | 未开始 | 已对齐 | 实心下拉；可选 Icon（列表+选中共用） |
| DropDownButton | DropDownButton | 已对齐 | 未开始 | 未开始 | 已对齐 | Flyout ContextMenu + IsDropDownOpen |
| SplitButton | SplitButton | 已对齐 | 未开始 | 未开始 | 已对齐 | 主区点击 + 右侧下拉 |
| Anchor | Anchor | 已对齐 | 未开始 | 未开始 | 已对齐 | 基于 HyperlinkButton |
| RichTextBox | RichTextBox | 已对齐 | 未开始 | 未开始 | 已对齐 | PlaceholderText + CornerRadius |
| AutoSuggestBox | AutoSuggestBox | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 建议过滤；Icon + IconPlacement 左/右 |
| CalendarDatePicker | CalendarDatePicker | 已对齐 * | 未开始 | 未开始 | 已对齐 * | SelectedDate + 主题化 Calendar 浮层 |
| TimePicker | TimePicker | 已对齐 * | 未开始 | 未开始 | 已对齐 * | SelectedTime + 主题按钮/下拉均分布局 |
| ToolBar | ToolBar / ToolBarItem | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 左右停靠；Auto=图文→仅图标→更多；统一 ButtonAppearance |

---

## 表面 / 卡片

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| Card | Card | 已对齐 | 未开始 | 未开始 | 已对齐 | Content + Footer |
| CardControl | CardControl | 已对齐 | 未开始 | 未开始 | 已对齐 | Header + Icon |
| CardAction | CardAction | 已对齐 | 未开始 | 未开始 | 已对齐 | Chevron |
| CardExpander | CardExpander | 已对齐 | 未开始 | 未开始 | 已对齐 | IsExpanded |
| CardColor | CardColor | 已对齐 | 未开始 | 未开始 | 已对齐 | Color / Title / Subtitle |

---

## 反馈

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| InfoBar | InfoBar | 已对齐 | 未开始 | 未开始 | 已对齐 | Severity / IsOpen |
| Snackbar | Snackbar | 已对齐 | 未开始 | 未开始 | 已对齐 | ShowAsync + Timeout + Appearance + 关闭按钮 |
| SnackbarPresenter | SnackbarPresenter | 已对齐 | 未开始 | 未开始 | 已对齐 | |
| ProgressRing | ProgressRing | 已对齐 | 未开始 | 未开始 | 已对齐 | 不确定动画 + Progress 确定弧 |
| ProgressBar | ProgressBar | 已对齐 | 未开始 | 未开始 | 已对齐 | Value 确定进度 + IsIndeterminate |
| ContentDialog | ContentDialog + ContentDialogHost / Service | 已对齐 | 未开始 | 未开始 | 已对齐 | ShowAsync；Host 隔离浮层 |
| MessageBox | MessageBox | 已对齐 * | 未开始 | 未开始 | 已对齐 * | ShowDialogAsync；扩展 Severity / ShowAsync |
| Badge | Badge | 已对齐 * | 未开始 | 未开始 | 已对齐 * | Appearance；扩展 CornerRadius |
| InfoBadge | InfoBadge | 已对齐 | 未开始 | 未开始 | 已对齐 | Severity + Value |
| Flyout | Flyout | 已对齐 * | 未开始 | 未开始 | 已对齐 * | IsOpen/Placement；扩展 PlacementTarget + 实心浮层 |
| ThumbRate | ThumbRate | 已对齐 * | 未开始 | 未开始 | 已对齐 * | Liked/Disliked；State 双向绑定 |
| RatingControl | RatingControl | 已对齐 * | 未开始 | 未开始 | 已对齐 * | Value/半星；扩展 MaxRating / IsReadOnly |

---

## 导航

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| NavigationView | NavigationView | 已对齐 | 未开始 | 未开始 | 已对齐 | Left/Top/Compact/Minimal + BackStack |
| NavigationViewItem | NavigationViewItem | 已对齐 | 未开始 | 未开始 | 已对齐 | TargetPageType |
| NavigationViewItemHeader | NavigationViewItemHeader | 已对齐 | 未开始 | 未开始 | 已对齐 | |
| NavigationViewItemSeparator | NavigationViewItemSeparator | 已对齐 | 未开始 | 未开始 | 已对齐 | |
| BreadcrumbBar | BreadcrumbBar | 已对齐 | 未开始 | 未开始 | 已对齐 | ItemClicked.Index + MaxDisplayedItems（斜杠分隔） |
| CapsuleBreadcrumb / FlyBreadcrumbBar | CapsuleBreadcrumbBar | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 自 App FlyBreadcrumbBar 迁移；胶囊段+Chevron+关闭 |
| PathBreadcrumb / FlyPathBreadcrumbBar | PathBreadcrumbBar | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 自 Controls 路径条迁移；导航钮+地址栏+溢出/编辑 |
| TabView / TabViewItem | TabView / TabViewItem | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 关闭/新增/拖拽；视觉对齐投影播放器向日葵式 Tab 条 |
| MenuItem (Symbol) | MenuItem | 已对齐 | 未开始 | 未开始 | 已对齐 | Icon 属性 |

---

## 列表 / 数据 / 滚动

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| DataGrid | DataGrid | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 主题行/头；固定列；本地扩展 IsPagingEnabled + 外挂 PaginationBar；RowDetails 主题化 |
| — | ListBox / ListBoxItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | 控件结构对标 HandyControl；主题色板；Small/Custom；SelectedItemsSource；Avalonia ControlTheme / MAUI CollectionView |
| ListView / ListViewItem | ListView / ListViewItem | 已对齐 * | 已对齐 * | 已对齐 * | 已对齐 * | Default=HC 卡片；GridView=表头/行；WPF 另含格线固定列分页；Avalonia/MAUI 多列简化 |
| GridView / Column / Presenters | GridView + GridViewColumn + Row/Header Presenter | 已对齐 | 已对齐 * | 已对齐 * | 已对齐 * | WPF 完整 Presenter；Avalonia/MAUI 为 GridViewColumn 集合 |
| TreeViewItem | TreeView / TreeViewItem | 已对齐 | 未开始 | 未开始 | 已对齐 | Icon + 主题展开/选中 |
| TreeGrid / Header / Item | TreeGrid + TreeGridHeader + TreeGridItem | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 多列 Values；固定列；本地扩展 IsPagingEnabled + PaginationBar |
| — | PaginationBar | 已对齐 * | 未开始 | 未开始 | 已对齐 * | 本地扩展：页码胶囊底栏，供列表族挂接 |
| DynamicScrollBar / Viewer | DynamicScrollBar + DynamicScrollViewer | 已对齐 | 未开始 | 未开始 | 已对齐 | 主题细条 + ScrollBarInteracted / IsScrolling |
| Virtualizing* | VirtualizingPanelHelpers | 已对齐 | 未开始 | 未开始 | 已对齐 | IsVirtualizing 附加属性 |
| VirtualizingWrapPanel | VirtualizingWrapPanel | 已对齐 | 未开始 | 未开始 | 已对齐 | WrapPanel + ItemWidth/ItemHeight |

---

## 其它

| WPF-UI 组件 | FlyScreen.Ui 对应 | WPF | MAUI | Avalonia | 状态 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| Arc | Arc | 已对齐 | 未开始 | 未开始 | 已对齐 | StartAngle / EndAngle Shape |
| Image / ImageIcon | Image / ImageIcon | 已对齐 | 未开始 | 未开始 | 已对齐 | 圆角 Image + IconElement |
| FontIcon | FontIcon | 已对齐 | 未开始 | 未开始 | 已对齐 | Glyph + Fluent/MDL2 字体 |
| TextBlock (Typography) | TextBlock + FontTypography | 已对齐 | 未开始 | 未开始 | 已对齐 | Caption…Display；Gallery 标签必须用此控件 |
| NotifyIcon / Tray | NotifyIcon | 已对齐 | 未开始 | 未开始 | 已对齐 | ShowInTray + TooltipText + Menu |

---

## 首期已完成（WPF Gallery 可演示）

- ThemesDictionary / ControlsDictionary / ThemeService
- SymbolIcon / FontIcon / ImageIcon / Image / Arc
- FluentWindow（WindowBackdropType） / TitleBar / ClientAreaBorder
- Button / HyperlinkButton / Anchor / DropDownButton / SplitButton / ToolBar
- ToggleSwitch / TextBox / PasswordBox / NumberBox / RichTextBox
- AutoSuggestBox / CalendarDatePicker / TimePicker / MenuItem
- Card / CardControl / CardAction / CardExpander / CardColor
- InfoBar / Snackbar / ProgressRing / ProgressBar / ContentDialog（Host）
- MessageBox / Badge / InfoBadge / Flyout / ThumbRate / RatingControl
- NavigationView / BreadcrumbBar / CapsuleBreadcrumbBar / PathBreadcrumbBar / TabView
- ListBox / ListView / GridView / DataGrid / TreeGrid / TreeView
- DynamicScrollBar / DynamicScrollViewer / VirtualizingWrapPanel
- NotifyIcon

## 更新规则

每完成一项对齐：将对应行的端状态与「状态」列改为 **已对齐** 或 **已对齐 ***，并在 Gallery 增加/更新 Demo 页。禁止使用「部分对齐」。
