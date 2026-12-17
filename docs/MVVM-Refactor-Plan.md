# 三端统一 MVVM 重构方案（FlyScreen / 玄鸟）

> 目标：WPF（`FlyScreen.App.Windows`）、MAUI（`FlyScreen.App.Maui`）、Avalonia（`FlyScreen.App.Desktop`）以及各工具面板，统一按 MVVM 分层；单文件不再承载整页逻辑。
> 约束：不改协议、不改服务层行为、不改控件库公开 API；每一步都必须能编译 + 跑通现有单测。

---

## 1. 现状盘点（重构前实测行数）

| 文件 | 行数 | 承载职责 |
| --- | --- | --- |
| `App.Maui/MainPage.xaml.cs` | 7045 | 全站：布局、导航、机器矩阵拖拽、工具页、程序页、日志页、设置、网络、连接配置、设备管理、帮助、主题壁纸 |
| `App.Desktop/MainWindow.axaml.cs` | 4462 | 同上（Avalonia） |
| `App.Windows/MainWindow.xaml.cs` | 4280 | 同上（WPF），另含托盘原生菜单 |
| `App.Windows/MainWindow.xaml` | 1556 | 全部页面 XAML 集中在单文件 |
| `App.Windows/Services/ScreenExtend/ScreenExtendSinkWindow.xaml.cs` | 1831 | 扩展屏接收窗口 |
| `App.Desktop/ScreenExtendSinkWindow.axaml.cs` | 1434 | 同上（Avalonia） |
| `App.Maui/Platforms/Windows/MauiScreenExtendController.cs` | 2466 | Windows 抓屏/编码/送流 |
| `App.Maui/ProjectionDialogPage.cs` | 1302 | 投影对话框（代码构建 UI） |
| `Core/Services/Network/ConnectionManager.cs` | 3018 | 连接、发现、中继、拓扑、入站分发 |
| `Core/Services/Clipboard/FileTransferService.cs` | 2975 | 文件传输 |
| `Core/Services/ScreenExtend/ScreenExtendService.cs` | 2519 | 扩展屏会话 |
| 工具面板 | 1200–2000 / 个 | VideoWall、FileVault、SharedDevices、PortProxy、ColorPicker、DeveloperTools 均有 Win/Maui/Desktop 三份 UI 代码 |

结论：三端主窗口都是「一个文件一个应用」，页面、事件、业务判定、平台调用混在同一类里；工具面板同样如此，且三端各写一遍。

---

## 2. 目标分层

```
FlyScreen.Core               领域与基础设施服务（已有，保持）
FlyScreen.Presentation       跨端 ViewModel 层（新增，纯 .NET，无 WPF/Avalonia/MAUI 引用）
FlyScreen.Ui.*               控件库（已有，保持）
FlyScreen.App.Windows        View 层：XAML + 极薄 code-behind + 平台适配器
FlyScreen.App.Desktop        View 层：同上
FlyScreen.App.Maui           View 层：同上
Tools/*.Ui.*                 View 层：同上
```

`FlyScreen.Presentation` 的规则：

- 只依赖 `FlyScreen.Core`、`System.Windows.Input`（`ICommand`）、`ObservableObject`（自建基类，不引入 CommunityToolkit，避免三端包版本漂移）。
- 异步动作一律 `AsyncCommand`（防重入、可 `CanExecute`、异常统一走 `IStatusSink`）。
- 平台相关能力通过接口注入：`IUiDispatcher`、`IStatusSink`、`IDialogService`、`IFilePickerService`、`IPlatformInfo`、`IShellNavigator`。
- 每个页面一个 VM：`OptionsViewModel`、`NetworkViewModel`、`DeviceInventoryViewModel`、`ConnectionConfigViewModel`、`LayoutMatrixViewModel`、`ProgramsViewModel`、`LogViewModel`、`ToolsViewModel`、`AboutHelpViewModel`、`TransfersViewModel`、`ProjectionViewModel`、`ScreenExtendViewModel`。
- 行级数据用行 VM（本项目已落地 `EndpointRowViewModel` 模式：属性 + 命令，模型变化转 `PropertyChanged`）。

分端适配器（每端各一份，薄）：

| 接口 | WPF | Avalonia | MAUI |
| --- | --- | --- | --- |
| `IUiDispatcher` | `Dispatcher.InvokeAsync` | `Dispatcher.UIThread` | `IDispatcher.Dispatch` |
| `IDialogService` | 现有 `UiConfirmDialog` | `Dialogs/` | `DisplayAlertAsync` |
| `IFilePickerService` | `OpenFileDialog` | `IStorageProvider` | `FilePicker` |
| `IPlatformInfo` | `FlyScreen.Windows` | `FlyScreen.Linux/Mac` | `DeviceInfo` |

---

## 3. 文件拆分规范（硬约束）

1. 单个 `.cs` ≤ 400 行，单个 `.xaml/.axaml` ≤ 600 行；超限必须拆。
2. code-behind 只允许：`InitializeComponent()`、把控件事件转成 VM 命令、控件尺寸/可视状态这类纯视图逻辑。业务判定一律进 VM。
3. 页面 XAML 按页面拆文件：`Views/<Page>View.xaml` + `Views/<Page>View.xaml.cs`，主窗口只留 Shell（导航栏 + 内容宿主）。
4. 巨型服务按职责拆 `partial` 或子服务：`ConnectionManager` → 发现 / 连接 / 中继 / 拓扑 / 入站分发；`FileTransferService` → 会话 / 通道 / 目录 / 剪贴板；`ScreenExtendService` → 会话 / 抓屏 / 编码 / 输入。
5. 命名：`XxxViewModel.cs`、`XxxRowViewModel.cs`、`XxxCommands.cs`（同一 VM 的命令集合较大时单列）。

---

## 4. 实施顺序（每步独立可交付）

### 阶段 A：拆文件（机械行为等价，零逻辑改动）✅ 已完成

| 端 | 结果 |
| --- | --- |
| MAUI | `MainPage.xaml.cs` 7045 行 → 26 个 `MainPage.*.cs`：主文件仅 197 行（字段/构造/生命周期）；Slots 再拆 Cards / Cards.Menus / DragVisual / DragInput / Selection；Tools 再拆 Cards / Shortcuts / Drag |
| WPF | `MainWindow.xaml.cs` 4280 行 → 19 个 `MainWindow.*.cs`，主文件 289 行 |
| Avalonia | `MainWindow.axaml.cs` 4462 行 → 24 个 `MainWindow.*.cs`，主文件 371 行 |

拆分后仍有 7 个文件在 400–600 行之间（`MainPage.About/Host/Programs/ProgramsPage.Log/Settings/Layout/Devices`、`MainWindow.LoadUi/Tools/TitleBar`），属于下一批收尾对象；`MainPage.xaml`、`MainWindow.xaml` 两个巨型 XAML 与工具面板尚未拆。

验收：三端工程 Debug 编译通过、`FlyScreen.Core.Tests` 115 项全过、MAUI-Win 实际启动无异常。

### 阶段 B：建立 `FlyScreen.Presentation`（一次性）

1. 新建工程 `src/FlyScreen.Presentation`（`net8.0;net10.0` 双目标，与 Core 对齐；不引用任何 UI 框架）。
2. 基类：`ObservableObject`、`AsyncCommand`、`RelayCommand`、`ViewModelBase`（`IsBusy`/`Status`/`InitializeAsync`）。
3. 抽象：上述 6 个平台接口 + `IStatusSink`。
4. 先在 **日志页**（只读 + 过滤 + 分页，三方逻辑几乎一致）落地第一个 VM，验证分层可行、收益最高、回归风险最低。

### 阶段 C：逐端接 VM（一个端一个端交付）

顺序：**MAUI → WPF → Avalonia**（MAUI 已在连接配置上用模板 + 行 VM，改造阻力最小；WPF/Avalonia 结构相近，可复用同一批 VM）。

每个端内部的页面顺序（从"纯数据"到"强平台交互"）：

1. 日志页（`LogViewModel`）
2. 设置页（`OptionsViewModel`）
3. 网络 · 连接配置（`ConnectionConfigViewModel` + 已有 `EndpointRowViewModel`）
4. 网络 · 设备管理（`DeviceInventoryViewModel` + `DeviceRowViewModel`）
5. 程序页（`ProgramsViewModel` + `ProgramRowViewModel`）
6. 工具页（`ToolsViewModel` + `ToolCardViewModel`，含快捷方式拖放）
7. 布局矩阵（`LayoutMatrixViewModel`）；拖拽视觉留在 View，落位判定进 VM
8. 投影 / 扩展屏（`ProjectionViewModel`、`ScreenExtendViewModel`）
9. 关于 / 帮助（`AboutHelpViewModel`）
10. 传输列表（`TransfersViewModel`）

每页的验收门槛：该页 code-behind 里不再出现 `_host.Settings`/服务调用；页面行为与旧版逐项对照通过；三端同一 VM 行为一致。

### 阶段 D：工具面板收口

每个工具（VideoWall / FileVault / SharedDevices / PortProxy / ColorPicker / DeveloperTools）：

- `FlyScreen.Tool.Xxx`：逻辑与 VM（跨端共享）
- `Xxx.Ui.Win` / `.Ui.Maui` / `.Ui.Desktop`：只留 XAML + 控件适配
- 三个 UI 工程合计代码目标 ≤ 现有 60%

### 阶段 E：Core 巨型服务拆分

按第 3 节第 4 条拆 `partial`/子服务，公开 API 签名保持不变，仅内部移动；每拆一个跑一次全量单测。

---

## 5. 风险与对策

| 风险 | 对策 |
| --- | --- |
| 拆分引入静默行为差异 | 阶段 A 纯剪切 + 立即编译；阶段 C 每页对照旧行为清单逐条验证 |
| 三端同名控件差异（WPF `TextBlock` / MAUI `Label`） | VM 只暴露数据与命令，控件差异留在各自 XAML |
| `x:Name` 引用在拆文件后失效 | 保持 `x:Name` 不变，partial 类可直接访问 |
| MAUI 模板内资源字典作用域问题（已踩坑） | 模板内不引用页面级 `StaticResource`，图标等由行 VM 提供 `ImageSource` |
| 拖拽/命中区这类平台细节 | 只把"落位判定/结果"上移 VM，指针捕获与视觉留在 View |
| 大改导致无法回滚 | 每个阶段独立提交；阶段 A 的原始文件已备份到 `%TEMP%\MainPage.xaml.cs.bak` 等 |

---

## 6. 当前进度

- 阶段 A：三端全部完成，Debug 编译通过、`FlyScreen.Core.Tests` 115 项全过、MAUI-Win 实际启动无异常。
- 阶段 B：`src/FlyScreen.Presentation` 已建（`net10.0`，只引用 Core，已加入解决方案），内含 `ObservableObject`、`RelayCommand`、`AsyncCommand`（自锁防连点）、`ViewModelBase`（Busy/Status/幂等 Initialize）、6 个平台抽象接口。
- 阶段 C：MAUI 连接配置已按 MVVM 落地（`EndpointRowViewModel` + `DataTemplate` 绑定，无代码构建行）；其余页面仍为 code-behind，等待按第 4 节顺序迁移。

### 下一步（按顺序执行）

1. `LogViewModel`：日志页（过滤/分页/复制/下载）三端共用，先做 MAUI 接入。
2. `ConnectionConfigViewModel`：把 `MainPage.Network.cs` / `MainPage.Endpoints.cs` 的端点增删/类型切换/测试/中继开关搬进 VM，页面只留绑定与 `IConnectionConfigHost` 适配。
3. `OptionsViewModel` → `DeviceInventoryViewModel` → `ProgramsViewModel` → `ToolsViewModel` → `LayoutMatrixViewModel`。
4. WPF / Avalonia 复用同一批 VM，只在各自 XAML 里写控件差异。
5. 拆 `MainPage.xaml` / `MainWindow.xaml` 为按页 View；工具面板阶段 D；Core 阶段 E。
## 当前进度

| 项 | 状态 | 说明 |
|---|---|---|
| 根目录散落 UI 文件归位（三端） | 完成 | MAUI：`App/`（App/AppShell/MauiProgram）、`Views/Dialogs`（13）、`Views/Pages`（2 页）、`Views/Controls`（4）、`build/`（原 Directory.Build.*，csproj 显式 Import）；WPF：`App/`（显式 ApplicationDefinition）、`Views/Dialogs`（24）；Avalonia：`Dialogs/`（24）、`Converters/` |
| 页级 XAML 拆分（三端各 10 页） | 完成 | MAUI `MainPage.xaml` 879→182 行；WPF `MainWindow.xaml` 1556→376 行；Avalonia `MainWindow.axaml` 同法拆分，各生成 `Views/Pages/*` 页视图类 |
| 三端编译 | 通过 | MAUI-Win / MAUI-Android / WPF / Avalonia 分项目 `dotnet build` 全绿 |
| 单测 | 通过 | 120 个，含 5 个连接配置 VM 用例 |
| 连接配置页 View+VM | 完成 | `ConnectionConfigView` + `ConnectionConfigViewModel` + `IConnectionConfigHost`，三端范式已跑通 |
| 页内业务逻辑迁移到页 VM | MAUI 完成（10/10 页） | 每页逻辑落在 `Views/Pages/<页>PageView.*.cs`（`*.Logic/State/…`），宿主 `MainPage` 只留门面接线 |
| 消灭 `MainPage.*.cs` / `MainWindow.*.cs` | MAUI 完成 15/15；WPF、Avalonia 未开始 | MAUI 根目录已只剩 `MainPage.xaml.cs`（code-behind）；导航/页切换抽为 `Host/PageNavigator.cs` 独立类，托盘/退出/壁纸合入门面；WPF 20 文件/5938 行、Avalonia 25/6703 待做 |
| 工具面板三份 UI 收口 | 未开始（MAUI 工具页状态/逻辑已迁 `ToolsPageView.*`） | VideoWall / FileVault / SharedDevices / PortProxy / ColorPicker / DeveloperTools |
| Core 巨型服务拆分 | 未开始 | `ConnectionManager` 3018 行、`FileTransferService` 2975、`ScreenExtendService` 2519 |

### 下一步（按端推进，顺序固定）

1. **MAUI**：逐页建 `ViewModels/{Page}ViewModel`（放 `FlyScreen.Presentation`），页视图只留 `BindingContext` 与命令接线；宿主能力通过 `Views/Pages` 的宿主接口注入（照搬 `IConnectionConfigHost` 范式），页内控件不再对 `MainPage` 暴露 `public`。
2. **WPF**：同法，删除页视图里的"事件转发成员"，改为页 VM 命令绑定。
3. **Avalonia**：同上。
4. 每页完成后删除对应 `MainPage.*.cs` / `MainWindow.*.cs` 分片，`Host` 只保留跨页共享服务（传输、投影、发现）。
5. 全部迁移完再拆分 Core 巨型服务与工具面板。

验证方式：仅编译 + 单测（用户要求重构完成度 ≥90% 前不启动应用）。





## 2026-12-17 本轮结果：`partial` 拆分清零（三端）

硬规则：除 `.xaml`/`.axaml` 与其 `.xaml.cs`/`.axaml.cs` 外，任何文件不得再用 `partial class` 拆分。已按「碎片内容归属回视图/类自身的代码文件」执行完毕。

| 范围 | 处理前 | 处理后 | 编译 |
| --- | --- | --- | --- |
| MAUI 页视图（`Views\Pages`） | 9 组 29 个 `*PageView.*.cs` | 全部并入各自 `*PageView.xaml.cs` | net10.0-windows 0 error |
| MAUI Android 无障碍服务 | 4 个 `FlyScreen*.cs` 碎片 | 并入 `FlyScreenInputAccessibilityService.cs`（3908 行） | net10.0-android 0 error |
| WPF 主窗口 | 18 个 `MainWindow.*.cs` | 并入 `MainWindow.xaml.cs`（4680 行） | 0 error |
| Avalonia 主窗口 | 23 个 `MainWindow.*.cs` | 并入 `MainWindow.axaml.cs`（4922 行） | 0 error |
| 单元测试 | — | — | 120/120 通过 |

全仓库剩余 `partial class`（均不在三端 UI 内，需另外定方案）：

- `src\FlyScreen.Core\Helpers\Localization\LocCatalogs*.cs`：1 + 18 个语言目录分片，合并会产出上万行单文件，建议改为「每语言独立类 + 注册表」。
- `FlyScreen.Core\Services\Network\LanNeighborScanner.cs`、`Programs\ProgramSettingsSchema.cs`、`ProgramUiScaffold.cs`、`Tools\**` 各 1 处。

### 下一步

1. 两个窗口代码后置已消除碎片但偏大（WPF 4680 / Avalonia 4922 行），按功能抽成独立控制器类（非 `partial`，参照 `Host\PageNavigator.cs` 的 `internal sealed class` + 持有宿主引用范式）。
2. `LocCatalogs` 18 分片改为独立目录类 + 注册表。
3. 工具面板三份 UI 收口（见下节：VM 层已并入 App.Maui，不再有 `FlyScreen.Presentation`）。

## 2026-12-17 项目结构收敛：删掉两个「非共享层」项目

判定标准：只有三端真正共享的才独立成项目；只在 MAUI 内用的并入应用，属于平台适配层的搬进控件库。

| 项目 | 原状 | 处置 |
| --- | --- | --- |
| `FlyScreen.Presentation` | 只有 `App.Maui` + 测试引用，WPF/Avalonia 从未接入 | 7 个文件并入 `src\FlyScreen.App.Maui\Presentation`，命名空间改 `FlyScreen.AppMaui.Presentation(.Network)`；项目与解决方案条目删除；`ConnectionConfigViewModelTests`（5 例）随之移除 |
| `FlyScreen.MauiCompat` | App.Maui + 6 个工具 UI 共用，但属 MAUI 平台适配层 | `MauiIconImage`（Path→位图）与 `OsPictureInPictureBridge`（PiP 桥）搬入 `FlyScreen.Ui.Maui`（源码仓 `D:\Source\Repos\FlyScreen.Ui`），控件库版本保持 0\.1\.0（未在 GitHub 发布，不擅自升版本号），仅用 `pack-local` 重打本地包；本仓库项目删除，应用与 6 个插件统一走 NuGet `FlyScreen.Ui.Maui` 0.1.0；`xmlns:compat` 指向 `clr-namespace:FlyScreen.Ui.Maui;assembly=FlyScreen.Ui.Maui` |

结果：解决方案 51 → 49 个项目，MAUI-Win / MAUI-Android / WPF / Avalonia 全部 0 error，单测 115/115（原 120，减去随 `Presentation` 移除的 5 个 VM 用例）。

## 2026-12-17 修复：删除设备抛 System.IO.IOException（Sockets 中断读取）

现象：电脑布局页「删除设备」/ 双击卡片删除时报 `System.IO.IOException`：`Unable to read data from the transport connection: 由于线程退出或应用程序请求，已中止 I/O 操作。`

根因：`PeerSession.RaiseDisconnected` 直接 `Close()` 套接字，此时 `RecvLoopAsync` 里挂起的 `NetworkStream.ReadAsync` 被 `SocketError.OperationAborted`(995) 打断，必然构造出该 IOException。删除设备走 `DropPeerAsync → PeerLink.DisposeAsync → PeerSession.DisposeAsync`，正好踩在这条路径上。

处置（`src\FlyScreen.Core\Services\Network\PeerSession.cs`）：

- `RaiseDisconnected` 不再关套接字，改用 `Socket.Shutdown(SocketShutdown.Both)` 唤醒挂起读，使其返回 0 走正常收尾；
- 真正的 `_stream.Dispose()` / `_client.Close()` 移到 `DisposeAsync` 里，等收发循环退出（或 2s 兜底超时）之后再执行，避免打断仍在挂起的读写。

## 2026-12-17 调整：布局「刷新」只补未连接/单向连接

`ConnectionManager.ReconnectNowAsync` 返回 `LayoutRefreshResult(Skipped, Retried)`：出站与入站控制面都活着（`IsDualLinkConnected`，即卡片上的「双向已连接」）的对端直接跳过——不 `ArmLayoutJoin`、不清暂停计数、不重拨；只对未连接/单向连接的对端补出站与 bulk。状态栏改为先置「正在刷新连接…」，完成后按结果提示「N 台重连，M 台已连接保持不变」。



## 2026-12-17 修复：电脑布局同步后对端位置错位 / 布局形态（2×2 ↔ 1×4）不生效

现象（双机实测）：

1. 发送端 2×2 为 `[SCLSHU3714, 空, DESKTOP, 空]`（DESKTOP 在左下），点「应用」后对端把 DESKTOP 放到了右上（索引 1），Mi 10 反而占了左下；
2. 从 2×2 切到 1×4 点「应用」，对端仍显示 2×2。

根因（三处）：

1. `LayoutSlotMerge.FilterForPeer` 与 `HandleIncoming` 里的 `Normalize` 都把非空名**压缩到前面**、空位丢到末尾，绝对格位在发送端就被抹掉，对端只能按「共有名相对顺序」重排 → 卡片位置必然漂移；
2. 接收侧 `ApplyRelativeOrder` 只重排共有名子序列（本机多出来的 Mi 10 留在原位），于是出现 DESKTOP 被顶到右上、Mi 10 占左下的错位；
3. `LayoutSyncHelper` 的 Merge 分支写的是 `if (sync.TwoRow) _settings.TwoRow = true;`——只能置 true 不能回落，而「只改布局形态、成员不变」走的正是 Merge（`Apply` 判定 `layoutMerge`），所以 1×4 永远推不过去；另外修订号用 `DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()` 做**跨机器时钟比较**，对端时钟超前时会永久丢弃发送端的包。

处置（`src\FlyScreen.Core\Services\Network\LayoutSlotMerge.cs`、`LayoutSyncHelper.cs`）：

- 新增 `PadTo4`（按原索引补 4 槽，空位保留）与 `ApplyAbsoluteOrder`（以对端槽位为绝对坐标落座，本机额外成员只填剩余空位）；`FilterForPeer` 改为保留被裁掉名字的格位（留空而不前移）；删除 `Normalize` / `ApplyRelativeOrder`；
- `HandleIncoming` 的 Replace / Merge 两条分支统一走 `PadTo4 → ApplyAbsoluteOrder`；Merge 分支的 `TwoRow` 改为直接赋值（可回落 false），并以 `SameSlots`（含空位的逐位比较）判断「真的没变」；
- 修订号比较由「全局单值」改为**按来源单调**（`_lastIncomingRevision[source]`），本机修订统一由 `NextRevision()` = `max(上次+1, now)` 产生，跨机时钟不再影响接受/丢弃；`MergeReject` 回滚改为只清空被拒机器所在格位；
- 单测 `LayoutSlotMergeTests` 按新契约重写（含 2×2 实测复现用例 `ApplyAbsoluteOrder_follows_remote_slot_positions`、`SameSlots` 空位挪动用例）。

验证：MAUI-Win / MAUI-Android / WPF / Avalonia 四端 0 error，`FlyScreen.Core.Tests` 117/117 通过。
