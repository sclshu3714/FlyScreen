# FlyScreen.Ui 架构说明

独立、可迁移、可 NuGet 发布的跨平台控件库（能力对标 [lepoco/wpfui](https://github.com/lepoco/wpfui)）。

## 目录

```text
src/FlyScreen.Ui/
  FlyScreen.Ui.sln
  Directory.Build.props
  docs/
  src/
    FlyScreen.Ui/           # 无 UI 依赖：主题令牌 / Typography / Appearance / 契约
    FlyScreen.Ui.Icons/     # 图标码表与 Path（框架无关）
    FlyScreen.Ui.Wpf/       # WPF：Themes/Controls.xaml 总引入；Controls/<Name>/ 每控件独立 .cs+.xaml
    FlyScreen.Ui.Maui/      # MAUI：主题 + ListBox/ListView 等控件
    FlyScreen.Ui.Avalonia/  # Avalonia：主题 + ControlTheme + 控件
  samples/
    FlyScreen.Ui.Gallery/            # WPF Gallery（Windows）
    FlyScreen.Ui.Gallery.Avalonia/   # Avalonia Gallery（Windows 桌面）
    FlyScreen.Ui.Gallery.Maui/       # MAUI Gallery（Windows）
```

## 依赖

```text
FlyScreen.Ui.Icons  → FlyScreen.Ui
FlyScreen.Ui.Wpf    → FlyScreen.Ui + Icons
FlyScreen.Ui.Maui   → FlyScreen.Ui + Icons
FlyScreen.Ui.Avalonia → FlyScreen.Ui + Icons
Gallery             → FlyScreen.Ui.Wpf
```

本库 **不** 引用仓库内 `src/Theme/*` 或 `src/Controls/*`。

### 与仓库过渡工程的关系

- `src/Theme`、`src/Controls` 为业务过渡期实现，**计划移除**；终态只保留本库（`ui/FlyScreen.Ui`）。
- 命名空间 `FlyScreen.Ui*` **归属本库**。阅读或迁移业务代码时，将这些命名空间视为对本库的引用目标，而不是旧目录的永久 API。
- 移除旧目录前须先完成本库能力承接与视觉验收，台账见 [business-replacement-gaps.md](business-replacement-gaps.md)。

## WPF 接入

```xml
<Application.Resources>
  <ResourceDictionary>
    <ResourceDictionary.MergedDictionaries>
      <ui:ThemesDictionary Theme="Light"/>
      <ui:ControlsDictionary/>
    </ResourceDictionary.MergedDictionaries>
  </ResourceDictionary>
</Application.Resources>
```

运行时切换：

```csharp
ThemeService.Apply(ApplicationTheme.Dark);
```

## 图标

所有图标经 `FlyScreen.Ui.Icons`（`Symbol` / `IconCodes` / `IconCatalog`）提供；WPF 使用 `SymbolIcon`。

## 演示（均在 Windows 可运行）

```bash
dotnet run --project samples/FlyScreen.Ui.Gallery
dotnet run --project samples/FlyScreen.Ui.Gallery.Avalonia
dotnet run --project samples/FlyScreen.Ui.Gallery.Maui -f net10.0-windows10.0.19041.0
```

- **WPF Gallery**：`[DemoPage]` 自动发现；预览 / 属性面板 / 示例代码。
- **Avalonia Gallery**：主题色板、SymbolIcon、UiButton、UiCard、ListBox、ListView、Typography。
- **MAUI Gallery**：主题令牌、图标目录、按钮 Appearance、卡片、ListBox、ListView、字体层级。

## 对标进度

见 [wpfui-parity.md](wpfui-parity.md)。

## 业务替换可行性

目标：业务 App / Tools / Setup 全部改用本库，并 **删除** `src/Theme` 与 `src/Controls`；命名空间按本库理解。  
**方案验证结论（视觉须与现网一致）**：可迁移 chrome（SideNav、Dlg、PlaybackSlider、Carousel/EmptyState/ToolCard/ActionToast/MediaTransportChrome、色键别名、PrimaryBtn/NavBtn/ToolCard* Style、Secure*/Fly* 别名、MauiDialogLayout、Icon 转换器等）**已迁入本库**；业务仍引用旧 `src/Theme`/`src/Controls`，切 ProjectReference 前须 Gallery/现网对照验收。台账见 [business-replacement-gaps.md](business-replacement-gaps.md)。
