# 业务 UI → FlyScreen.Ui 替换台账

> **目标库**：`ui/FlyScreen.Ui`（命名空间 `FlyScreen.Ui*` 归属本库）。  
> **待删**：`src/Controls`、`src/Theme`（过渡实现，终态移除）。  
> **验收**：替换后视觉与现网一致；达不到则「需迁移」记为阻塞。  
> **阶段**：当前 **只扩展/优化控件库**，业务引用切换待 Gallery 验收后再做。

---

## 列说明

| 列 | 含义 |
| --- | --- |
| 现网名称 | 业务 / 旧 Controls / 旧 Theme 中的控件或 Style |
| 库内是否存在 | 本库是否有**同名**类型 |
| 库内平替 | 有则可直接或改名使用的本库类型；无则 `-` |
| 是否需要迁移 | **是** = 删旧库前必须处理；**否** = 不进库；**验收后切** = 库已具备，业务切引用前做视觉验收 |
| 库侧状态 | 本轮控件库准备进度 |

---

## 1. 结论

| 项 | 结论 |
| --- | --- |
| 今日能否删 `src/Controls` + `src/Theme` | **否**（业务尚未切引用） |
| 控件库本轮 | 缺失控件已补齐一批；平替已按现网度量优化；**待 Gallery 视觉验收** |
| 下一步 | Gallery 验收 Soft*/PasswordBox/ButtonEdit/LoadingOverlay/Segmented/DialogShell → 再开业务迁移 |

---

## 2. 旧 `src/Controls` 控件

| 现网名称 | 库内是否存在 | 库内平替 | 是否需要迁移 | 库侧状态 |
| --- | :---: | --- | :---: | --- |
| SecurePasswordBox | 否 | PasswordBox | 验收后切 | **已优化**：高 36、圆角 6、Tip/IsRevealed/Placeholder/FocusInput |
| FlyPathBreadcrumbBar | 否 | PathBreadcrumbBar | 验收后切 | 已有（此前） |
| ButtonEdit | 是 | ButtonEdit | 验收后切 | **已迁入** 三端 |
| LoadingOverlay | 是 | LoadingOverlay | 验收后切 | **已迁入** 三端 |
| MauiDialogShell | 否（同名别名有） | DialogShell（Maui） | 验收后切 | **已迁入** Maui（含 `MauiDialogShell` 别名） |
| ButtonHelper / ButtonChrome | 否 | Button.Icon | 验收后切 | 用本库 Button；业务切时验收编辑器工具条 |
| FlyTheme | 否 | ThemeService | 验收后切 | 业务切接入时处理 |
| OsPictureInPictureBridge | 否 | - | 是 | **不进库**；业务迁移时挪平台层 |
| IconCodeToGeometryConverter | 否 | Icons + SymbolIcon | 验收后切 | Icons 已在本库 |

---

## 3. App 内嵌 / 领域（不整页进库）

| 现网名称 | 库内是否存在 | 库内平替 | 是否需要迁移 | 库侧状态 |
| --- | :---: | --- | :---: | --- |
| FlyBreadcrumbBar | 否 | CapsuleBreadcrumbBar | 验收后切 | 已有 |
| 自绘 TitleBar | 否 | TitleBar + FluentWindow | 验收后切 | 已有 |
| 托盘菜单体 / 组字 / 投影 / 触控板 / 编辑器 / 媒体播放器 / 文件柜壳 / CarouselView | 否 | - | 否 | 领域保留；周边用本库 |
| 布局 Grid/StackPanel/Border/… | 布局 | - | 否 | — |

---

## 4. 旧 Theme Style / 外观

| 现网名称 | 库内是否存在 | 库内平替 | 是否需要迁移 | 库侧状态 |
| --- | :---: | --- | :---: | --- |
| PrimaryBtn | 否（Style） | Button Primary | 验收后切 | **已对齐度量** 高 34 / 圆角 8 / MinWidth 88 |
| NormalBtn | 否（Style） | Button Secondary | 验收后切 | 同上 |
| SoftBlueBtn | 否（Style） | SoftPrimary | 验收后切 | **已扩 Appearance** 三端 |
| SoftWarnBtn | 否（Style） | SoftCaution | 验收后切 | **已扩 Appearance** 三端 |
| SegBtn* | 否（Style） | SegmentedControl | 验收后切 | **已新增** 三端 |
| Dlg* 壳 | 否（Style） | ContentDialog / DialogShell | 验收后切 | Maui DialogShell 已补；WPF Dlg 像素对齐仍待细化 |
| Card / CardList | 否（Style） | Card | 验收后切 | 已有 |
| NetIconOpBtn* / Editor* / Log* / Prog* | 否（Style） | Button+Icon Soft/Transparent | 验收后切 | 依赖 Soft* + Icon；切时逐页验收 |
| SideNav* / NavBtn | 否（Style） | NavigationView（不等价） | 是 | **仍缺口**：侧栏定制模板未完全进库 |
| PlaybackSeekSlider* | 否 | - | 是 | **仍缺口**：VideoWall 播放条未进库 |
| 色板旧键 / Geo* | 否 | ThemeTokens / Icons | 是 | 色值已同源；旧键别名 / 全量 Geo 迁移待业务阶段 |
| 滚动条 | 否（Style） | DynamicScrollBar | 验收后切 | 已有 |

---

## 5. 本轮控件库变更清单（已完成）

| 项 | 说明 |
| --- | --- |
| `ControlAppearance.SoftPrimary` / `SoftCaution` | 对标 SoftBlueBtn / SoftWarnBtn |
| Button 默认度量 | Height/MinHeight 34、CornerRadius 8、MinWidth 88、FontSize 13 |
| `MetricTokens.ControlHeight` / Metrics.xaml | 32 → 34 |
| PasswordBox | 对齐 SecurePasswordBox 视觉与 Tip/别名 API（WPF；其它端沿既有） |
| ButtonEdit | 三端迁入 |
| LoadingOverlay | 三端迁入 |
| SegmentedControl | 三端新增 |
| DialogShell | Maui 迁入（`MauiDialogShell` 别名） |
| Gallery | LoadingOverlay / ButtonEdit / SegmentedControl 演示页 |

**编译**：`FlyScreen.Ui.Wpf` / `Maui` / `Avalonia` / WPF Gallery 已通过。

---

## 6. 仍阻塞（库侧未完，或仅业务阶段）

| 项 | 说明 |
| --- | --- |
| SideNav / NavBtn 完整视觉 | 主壳侧栏 Radio 定制 |
| PlaybackSeekSlider | VideoWall |
| WPF DlgCard 像素级对齐 | ContentDialog 模板细化 |
| 色板旧键别名（可选） | `Blue`→`Accent` 等，业务切主题时决定 |
| OsPictureInPictureBridge | 挪 App/工具平台，不进库 |
| 业务 ProjectReference 切换 | **本阶段不做** |

---

## 7. 建议下一步

| 步 | 内容 |
| --- | --- |
| 1 | Gallery 验收 Soft*、PasswordBox、ButtonEdit、LoadingOverlay、Segmented、DialogShell |
| 2 | 按需补 SideNav 样式 / PlaybackSlider / Dlg 像素 |
| 3 | 再开业务迁移（切 `ui/FlyScreen.Ui` 引用） |
| 4 | 零引用后删除 `src/Controls`、`src/Theme` |

---

## 8. 相关文档

| 文档 | 职责 |
| --- | --- |
| [architecture.md](architecture.md) | 本库结构 |
| [wpfui-parity.md](wpfui-parity.md) | 对标 WPF-UI + 本轮新增行 |
| 本文 | 替换台账与库侧准备进度 |
