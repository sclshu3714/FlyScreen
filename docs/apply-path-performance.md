# 「应用」卡顿：差量提交与幂等同步

点一次「应用」原本会做大量与本次修改无关的工作，导致本机 UI 线程连续冻结、整组电脑同时被惊动。现已改为**差量提交**：只重刷、只持久化、只广播真正变化的子系统。

## 一、原实现的问题

| 位置 | 原行为 | 代价 |
| --- | --- | --- |
| `ApplySettingsFromUi` | 无条件调用 `ThemeService.Apply`（主窗 Resources 全量改色 + 遍历整棵可视化树 + `InvalidateVisual/Arrange`） | 整窗重排版重绘 |
| `ThemeService.ApplyWallpaper` | 每次 `new BitmapImage{OnLoad}` 重新解码壁纸 | 4K 图百毫秒级 + 内存抖动 |
| `ApplySettingsFromUi` | 无条件 `Loc.SetCulture` + `ApplyLocalizedUi`（导航重建、关于页重建、工具页 `ToolCardRows.Build()`×2 + 图标缓存清空 + `ItemsSource` 重设） | 数百个控件重建 |
| `ApplyAutoStartAsync` | `AutoStartHelper.IsEnabled()` 在 UI 线程同步跑（内含 2 次 `schtasks` 进程） | 实测 60~100 ms/次 |
| `Apply_Click` | 无条件 `BroadcastLayoutSyncAsync` + `ApplyNetworkingAsync` + `BroadcastBehaviorSyncAsync` | 每次 `Settings.Save()` 4 次、全组回流 |
| 对端收到 `BehaviorSync` | `LockScreenInputHost.Apply(true)` → `RepairAndRestart()`：停服务 → 强制重写 `FlyScreen.Guard.bin` → `sc config` → 启服务 | 全组每台机器重启守护服务 |

## 二、现在的实现

1. **差量检测**（`src/FlyScreen.Core/Services/SettingsChangeDetector.cs`）
   `SettingsSnapshot.Capture` 记录全部可写属性的取值，提交后 `Diff` 折算成 `SettingsChange` 分区：`Appearance / Language / Behavior / Layout / Networking / SecurityKey / AutoStart / Endpoints`。
   修订号（`*Revision`）与投影记忆项等本机字段显式排除，不会误触发广播。

2. **只重刷变化的部分**（三端同构）
   - `Appearance` 变化才 `ThemeService.Apply` + `RefreshWallpaperUi`
   - `Language` 变化才 `Loc.SetCulture` + 全量本地化
   - 主题/壁纸未变时 `ThemeService.Apply` 内部直接短路（`App/Desktop/Maui` 一致），壁纸位图按 `路径+时间戳+长度` 缓存并 `Freeze`

3. **只提交变化的部分**
   - `Layout` 变化才 `BroadcastLayoutSync`
   - `Networking | SecurityKey | Endpoints` 变化才 `ApplyNetworkingAsync`
   - `Behavior` 变化才 `BroadcastBehaviorSync`
   - `AutoStart` 变化才走 `schtasks`，且查询已移出 UI 线程
   - 全都没变 → 不广播、不写盘，状态栏提示「设置无变化，无需应用」

4. **写盘合并**（`AppSettings.BeginBatchSave`）
   一次「应用」内的多次 `Save()` 合并为一次落盘。

5. **广播指纹**（`BehaviorSyncHelper` / `LayoutSyncHelper`）
   载荷内容未变化时不升修订、不写盘、不发包；新链路仍由 `SendToPeerAsync` 补发。

6. **守护服务幂等**（`LockScreenInputHost.Apply`）
   能力位、服务运行状态、已部署组件（`FlyScreen.Guard.bin.ver` 标记，含程序版本+资源长度）都符合目标时直接返回；只有组件缺失/版本不符或点「重置服务」才 `RepairAndRestart`。

7. **设备清单刷新合并**
   `RefreshDiscovery` 改为 `DispatcherPriority.Background` 单帧合并，一次握手引发的多次刷新只重建一次。

## 三、验证

- 单机：点「应用」后 `AppLog` 有 `[Apply] UI 提交 xx ms` 与 `[Apply] 总耗时 xx ms（变化：…）`；未改任何项时应 < 20 ms 且不写盘。
- 双机：A 点「应用」改任意非行为项，B 的守护服务 PID 应保持不变，事件日志不再出现 7036 的 Stop/Start。
- 单测：`dotnet test tests\FlyScreen.Core.Tests\FlyScreen.Core.Tests.csproj -c Debug`（含 `SettingsChangeDetectorTests`）。

## 四、差异基线的取法（重要）

差量检测只有在**基线正确**时才有意义。基线在「界面加载完成」时取（`LoadUiFromSettings` / `LoadUi` 末尾），并且**任何一次写盘之后自动刷新**（`AppSettings.Saved` 事件 → 三端 UI 重取 `_settingsBaseline`）。

原因是本仓库有一批**即时生效控件**会直接改设置对象本身，而不是改一个待提交的副本：

| 控件/入口 | 写入字段 | 落盘 |
| --- | --- | --- |
| 连接配置行「作为中继节点」 | `ConnectionEndpoint.ActAsRelayNode`（列表内元素） | `Settings.Save()` |
| 连接配置行类型/地址、添加/删除配置 | `ConnectionEndpoints` | `PersistEndpoints()` |
| 拖拽/启停机器槽位 | `MachineSlots` | `PersistSlots()` |
| 壁纸导入/清除 | `UiWallpaperPath` / `UiWallpaperCleared` | `Settings.Save()` |
| 帮助页「重置服务」 | `LockScreenInputHelper` | `Settings.Save()` |

若像早期实现那样「点应用时才 `Capture` 基线」，上面这些改动在点击时已被写进设置对象，`Diff` 恒为 `None`，就会出现「勾选了作为中继节点，点应用却说『设置无变化，无需应用』」。

另有两处顺序问题（已修）：`ApplySettingsFromUi` 里的差异比较必须排在 `MachineSlots`（以及 MAUI 里的 `ConnectionEndpoints`、网卡）写入**之后**，否则本页改动同样会被判成「无变化」。

## 五、注意

- `SettingsChangeDetector.Groups` 是字段→分区的白名单；新增设置项若忘记登记，会落到 `Behavior`（最保守：会重刷行为并尝试广播，指纹会挡掉实际无变化的包）。
- 主题短路依赖 `_appliedKey`（主题+壁纸+根元素）；若以后需要强制重刷外观，请用 `Apply(..., force: true)`。
- 新增「即时生效」控件时必须在该控件里自行 `Save()`，这样基线会随 `Saved` 事件自动刷新；否则下一次「应用」会把它当成待提交改动。
