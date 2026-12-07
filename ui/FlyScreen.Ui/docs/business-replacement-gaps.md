# 业务 UI → FlyScreen.Ui 完整替换：方案验证台账

> **验证目标**：在 **视觉与现网一致** 的前提下，业务（App / Tools / Setup）能否 **完全** 使用 `ui/FlyScreen.Ui` 自定义控件库替换 `src/Theme` + `src/Controls`。  
> **本次范围**：硬缺口 + 业务 Style 键/兼容层已迁入本库；**尚未切业务 ProjectReference、不删旧库**。  
> **终态**：能进控件库的能力 **完整迁入本库**；领域壳（投影 / 触控板 / 编辑器等）保留在业务，但周边控件与主题一律本库。

---

## 1. 总判定

| 问题 | 判定 |
| --- | --- |
| 今日能否 **完整替换且视觉不变**？ | **否**（业务仍引用旧库；切引用后需逐页回归） |
| 主要阻塞 | 业务仍 100% 引用旧 `src/Theme`/`src/Controls`（程序集名冲突）；切库后逐页验收 |
| 终态能否完整替换？ | **能**（领域 UI 除外）：库侧可替换 chrome **已齐**（含 Carousel / EmptyState / ToolCard / ActionToast / MediaTransportChrome / NavBtn·ToolCard 菜单 Style / MauiDialogLayout） |
| 领域 UI 是否进库？ | **否**：组字浮层、投影 Sink、触控板、程序编辑器宿主、文件柜业务壳、托盘菜单体、边缘拖、PiP 桥等 **保留业务** |

### 引用现状（验证基线）

| 工程族 | 现用 | `ui/FlyScreen.Ui` |
| --- | --- | :---: |
| App.Windows / Maui / Desktop（Mac/Linux 宿主经 Desktop） | `src/Controls` + `src/Theme` | 无 |
| Tools（VideoWall / FileVault / PortProxy / …） | 同上 | 无 |
| Setup / Uninstaller | 旧 Controls（+ Theme.Wpf） | 无 |
| Gallery（`ui/FlyScreen.Ui/samples`） | — | **是** |

> 两套工程均产出 `FlyScreen.Ui.Wpf` 等 **同名程序集**，业务切库时只能二选一，不可并存输出。

---

## 2. 列说明

| 列 | 含义 |
| --- | --- |
| 现网名称 | 业务 / 旧 Controls / 旧 Theme 中的控件、Style、色键 |
| 库内是否存在 | 本库是否有同名类型或等价 Appearance |
| 库内平替 | 建议替换目标；无则 `-` |
| 视觉不变？ | **是** = Gallery/对照现网可达到像素级一致；**条件是** = 宿主补度量/别名后可达；**否** = 当前达不到，须进库补齐 |
| 须进库？ | **是** = 能力应完整迁入本库后才能删旧 Theme/Controls；**否** = 领域保留或平台层 |
| 说明 | 验收注意点 / 缺口 |

---

## 3. 旧 `src/Controls` → 本库

| 现网名称 | 库内是否存在 | 库内平替 | 视觉不变？ | 须进库？ | 说明 |
| --- | :---: | --- | :---: | :---: | --- |
| SecurePasswordBox | **是**（别名） | PasswordBox / SecurePasswordBox | 条件是 | 否（已进库） | 三端类型别名 |
| FlyPathBreadcrumbBar | **是**（别名） | PathBreadcrumbBar | 条件是 | 否（已进库） | |
| FlyBreadcrumbBar | **是**（别名） | CapsuleBreadcrumbBar | 条件是 | 否（已进库） | 业务三端分叉切库后删除 |
| ButtonEdit | 是 | ButtonEdit | 条件是 | 否（已在库） | |
| LoadingOverlay | 是 | LoadingOverlay | 条件是 | 否（已在库） | |
| MauiDialogShell | 是 | DialogShell / MauiDialogShell | 条件是 | 否（已在库） | |
| MauiDialogLayout | **是** | `FlyScreen.Ui.Maui.MauiDialogLayout` | 是 | 否（已进库） | 公开 API，供 DirectTransfer 等 |
| ButtonHelper / ButtonChrome | **是** | ButtonHelper + ButtonChrome | 条件是 | 否（已进库） | |
| FlyTheme（Maui） | **是** | `FlyScreen.Ui.Maui.FlyTheme` | 条件是 | 否（已进库） | |
| IconCodeToGeometryConverter | **是** | 三端 Converter | 条件是 | 否（已进库） | |
| ComboBoxWheelGuard | **是** | ThemeService 附件属性 | 条件是 | 否（已进库） | |
| OsPictureInPictureBridge | 否 | - | — | **否** | **不进库** |

---

## 4. 旧 Theme Style / 色板 → 本库

| 现网名称 | 库内是否存在 | 库内平替 | 视觉不变？ | 须进库？ | 说明 |
| --- | :---: | --- | :---: | :---: | --- |
| PrimaryBtn / NormalBtn / Soft* / IconActionBtn | **是** | BusinessChrome / Maui FlyTheme | **条件是** | 否（已进库） | |
| SegBtn / Card / CardList | **是** | 同上 + SegmentedControl | **条件是** | 否（已进库） | |
| Dlg* | **是** | DialogChrome + ContentDialog | **条件是** | 否（已进库） | |
| SideNav* / **NavBtn** / NavLabel / NavIconHost | **是** | SideNav + BusinessChrome `NavBtn*` | **条件是** | 否（已进库） | 主窗内联可删，改 StaticResource |
| NetIconOpBtn* / ProgIconBtn / WorkspaceCloseBtn | **是** | BusinessChrome | **条件是** | 否（已进库） | |
| **ToolCardMoreBtn / ContextMenu / MenuItem** | **是** | BusinessChrome | **条件是** | 否（已进库） | 自主窗迁入 |
| PlaybackSeekSlider* | **是** | PlaybackSlider | **条件是** | 否（已进库） | |
| Fly.DataGrid* / TransferList* | 部分 | DataGrid / ListView + BusinessListStyles | 条件是 | 条件是 | 行模板可业务保留 |
| 色键 Blue / CardBg / Warn / Danger / Playback* / ToolCard* | **是** | ThemePalette + Colors.*.xaml | **条件是** | 否（已进库） | 含 DangerHover、PlaybackAccent/TrackBg/VolumeGradient |
| ThemeMetrics / Geo* | **是** | ThemeMetrics / Icons | 是 | 否（已进库） | |

---

## 5. 主壳 / 对话框 / Tool（按 UI 面）

| 现网名称 | 库内是否存在 | 库内平替 | 视觉不变？ | 须进库？ | 说明 |
| --- | :---: | --- | :---: | :---: | --- |
| Win/Desktop/Maui 主设置壳 | 组合 | FluentWindow + TitleBar + SideNav + Card + BusinessChrome | **条件是** | 否 | 切引用后主壳回归 |
| 对话框族 | 是 | ContentDialog / DialogShell + Dlg* | **条件是** | 否 | |
| VideoWall 播放器条 | 是 | PlaybackSlider + **MediaTransportChrome** + **MediaDesktopFloatHost** | **条件是** | 否（已进库） | PiP/最大化/全屏桌面浮窗 |
| Installer 轮播 / VideoWall 圆点箭头 | 是 | **Carousel** + **PageIndicator** | **条件是** | 否（已进库） | 切库后删 `CarouselView` 副本 |
| 列表空态 | 是 | **EmptyState** | **条件是** | 否（已进库） | |
| 主壳工具卡 | 是 | **ToolCard** + ToolCard* Style/色 | **条件是** | 否（已进库） | |
| 投影请求浮层（通用壳） | 是 | **ActionToast** | **条件是** | 否（已进库） | 现网 ProjectionFeatureToast* 仍含领域逻辑，壳可换 |
| Tools MAUI 下拉 | 是 | 库 **ComboBox** + Flyout/OverlayHost | **条件是** | 否 | 勿再建 DropDownList；删 VideoWall/PortProxy DropDown 分叉 |
| FileVault / PortProxy / … | 组合 | 库控件 + 业务布局 | 条件是 | 否 | |
| 托盘 / 组字 / 投影 Sink / 触控板 / 编辑器宿主 / 边缘拖文件 | 否 | - | — | **否** | **领域保留** |
| 布局 Grid/StackPanel/Border… | 布局 | - | 是 | 否 | 不替换 |

---

## 6. 硬缺口 / 兼容层汇总（进库进度）

| 项 | 库内现状 | 状态 |
| --- | --- | --- |
| SideNav | 三端 + Gallery | **已进库** |
| Dlg 像素壳 | DialogChrome / DialogStyles / ContentDialog | **已进库** |
| PlaybackSlider | 三端 + Gallery | **已进库** |
| Carousel / PageIndicator | 三端 + Gallery | **已进库** |
| EmptyState / ToolCard / ActionToast | 三端 + Gallery | **已进库** |
| MediaTransportChrome | 三端 + Gallery | **已进库** |
| NavBtn* / ToolCardMore* Style | BusinessChrome | **已进库** |
| MauiDialogLayout | 公开静态类 | **已进库** |
| 旧色键（含 Danger/Playback/ToolCard） | ThemePalette + Colors.*.xaml | **已进库** |
| 业务 Style 键（PrimaryBtn/Card/SegBtn/…） | WPF BusinessChrome；Maui FlyTheme；Avalonia Classes | **已进库** |
| 类型别名 Secure*/Fly*Breadcrumb | 三端 | **已进库** |
| IconCodeToGeometryConverter / ComboBoxWheelGuard / ThemeMetrics | 三端 / Core | **已进库** |
| Geo* / ButtonHelper / WpfDialogTheme / 传输行 Style | 已进库 | **已进库** |
| 图标缺码 | Icons Symbol/IconCodes | **随切页补** |

---

## 7. 已具备、验收后可切

| 项 | 库侧状态 |
| --- | --- |
| Soft* Appearance + BusinessChrome Soft* / NavBtn / ToolCard 菜单 | 三端 / WPF Style |
| PasswordBox / SecurePasswordBox / ButtonEdit / LoadingOverlay / SegmentedControl | 三端 |
| SideNav / PlaybackSlider / Carousel / EmptyState / ToolCard / ActionToast / MediaTransportChrome | 已有 + Gallery |
| PathBreadcrumbBar / CapsuleBreadcrumbBar / Card / TitleBar / FluentWindow | 已有 |
| Legacy 色键 + IconCodes + Converter | 已有 |
| Gallery | 含上述业务扩展 Demo |

---

## 8. 建议实施顺序

| 步 | 内容 | 出门标准 |
| --- | --- | --- |
| 1 | Gallery 对照现网（含 Carousel / ToolCard / SideNav / Playback / Dialog / Soft*） | 截图/目视一致 |
| 2 | ~~进库硬缺口与 Style 兼容层~~ **已完成** | §6 除图标缺码外全部「已进库」 |
| 3 | 业务切 `ui/FlyScreen.Ui` ProjectReference（先一 App 端试点） | 主壳+一对话框视觉回归 |
| 4 | Tools → Setup（Installer `CarouselView`→`Carousel`；Tools MAUI DropDown→库 ComboBox）→ 清零旧引用 | 无 `src/Theme`/`src/Controls` 引用 |
| 5 | 删除 `src/Theme`、`src/Controls` | CI 全绿 |

---

## 9. 相关文档

| 文档 | 职责 |
| --- | --- |
| [architecture.md](architecture.md) | 本库结构与接入 |
| [wpfui-parity.md](wpfui-parity.md) | 对标 WPF-UI 与业务扩展控件行 |
| **本文** | **完整替换方案验证**：视觉不变约束、硬缺口、须进库清单 |

---

*验证/回写日期：2026-12-05。库侧可迁移 chrome（含轮播/空态/工具卡/ActionToast/运输条壳/Nav·ToolCard Style/MauiDialogLayout/Playback·Danger 色键）已齐；业务引用仍指向旧库。*
