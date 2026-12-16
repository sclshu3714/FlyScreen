# 「阻止其他机器屏保」空闲聚合策略

## 背景

旧逻辑只有两个输入：「有没有存活对端」和「本机是否锁屏」。只要组内有一台电脑忘锁屏，
所有机器都会一直 `SystemAndDisplay`，整组无法锁屏、息屏、睡眠。

新逻辑引入第三个维度——**用户是否真的在用**（最近一次真实键鼠输入距今多久），
并把它做成全组聚合：**组内有一台在用，全组阻止；全组都不在用，放行**。

## 判定模型

每台电脑（本机 + 每个存活对端）维护：

| 字段 | 来源 | 说明 |
| --- | --- | --- |
| `Locked` | 本机 `LockScreenSession.IsLocked`；对端 `ScreenLockState` / `ActivityState` | 失败或未知时为 `null` |
| `Idle` | 本机 `ILocalIdleSource`；对端 `ActivityState.IdleSeconds`（自报原始秒数） | `null` = 从未上报 |

「在用途」`IsInUse`：

- 锁屏状态未知（手机端 / 从未上报）→ 否（不参与唤醒，避免不报状态的设备把整组钉在长亮）
- 已锁屏 → 否
- 心跳过期（> 15s 未刷新）→ 否（防止崩溃端把整组钉在长亮）
- 上报过空闲时长 → `Idle ≤ 阈值`
- 上报过锁屏但不上报空闲（旧桌面对端）→ 未锁屏即视为在用途

聚合决策（`IdleBlockPolicy.Evaluate`）：

| 条件 | 结果 |
| --- | --- |
| 无存活对端 | `Off` |
| 有对端，未开「阻止其他机器屏保」 | `SystemOnly`（只保连接，允许息屏） |
| 有对端且开启，组内至少一台在用途 | `SystemAndDisplay` |
| 有对端且开启，全组都不在用途 | `ReleaseWhenAllIdle` ? `Off` : `SystemOnly` |

阈值只在本机生效：对端推送的是**原始空闲秒数**，各机用自己的阈值判定，因此
`IdleActiveSeconds` 不参与 `BehaviorSync`。

## 关键实现点

1. **自身噪声过滤**：Windows 侧为压屏保每 30s 发一次零位移 `SendInput`，会重置系统
   `LastInput`。`WindowsIdleInhibit` 每次注入前记录 `LastNudgeTick`，
   `WindowsIdleSource` 丢弃落在该 tick ±5ms 内的输入变化。不做这步会自锁死
   （被抑制的机器永远「刚有输入」，全组永不空闲）。
2. **心跳**：`ActivityBeaconService` 每 5s 广播 `MessageType.ActivityState (105)`；
   锁屏/解锁时立即补发。采样不可用的平台不发包（对端按回落处理）。
3. **本地判定周期**：`ScreenSaverBlockService` 每 2s 重算一次，不依赖事件，
   对端离开后能及时放行。
4. **下发**：`SetThreadExecutionState` 仍只在 `WindowsIdleInhibit` 的专用线程执行，
   策略类只切换模式，不直接调用系统 API。

## 平台采样

| 平台 | 方式 | 不可用场景 |
| --- | --- | --- |
| Windows | `GetLastInputInfo`（32 位 tick，处理 49.7 天回绕） | 极少失败 |
| macOS | IOKit `IOHIDSystem.HIDIdleTime`（纳秒） | 非 macOS |
| Linux | X11 `XScreenSaverQueryInfo`（libXss） | Wayland / 无 X / 缺库 |
| Android / iOS | 无 | 一律返回 `null` |

## 已知边界

- 阻塞期间系统空闲计时被持续重置，**释放后屏保/息屏按系统自身周期重新计时**
  （最多再等一个屏保周期）。要立刻锁屏只能调 `LockWorkStation`，属于强制行为，不做。
- 对端睡眠后无法远程唤醒。若需要常连，可关闭「全组空闲时允许睡眠」，退到 `SystemOnly`。
- 锁屏但仍在被远程输入（穿边/投影回控）的机器：输入事件本身会刷新其空闲时长，
  记录为「在用途」，符合预期。

## 设置项

- `AppSettings.BlockScreenSaver`（默认 `true`，参与 `BehaviorSync`）
- `AppSettings.ReleaseWhenAllIdle`（默认 `true`，本机项）
- `AppSettings.IdleActiveSeconds`（默认 120，范围 30–1800，本机项）

## 验证

```powershell
dotnet test tests\FlyScreen.Core.Tests\FlyScreen.Core.Tests.csproj --filter IdleBlockPolicyTests
```

覆盖：无对端、未开启、本机忙、对端忙、全空闲（两种释放策略）、已锁屏、
心跳过期、旧端未上报、阈值边界、阈值收敛。
