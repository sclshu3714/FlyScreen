# 玄鸟文档索引

| 文档 | 说明 |
|------|------|
| [ROADMAP.md](ROADMAP.md) | **多端迭代总规划**（周期、阶段、Win 零回退） |
| [status.md](status.md) | **各端完成情况表**（以 Windows 为基准） |
| [clipboard.md](clipboard.md) | **共享剪贴板**：宣告/粘贴行为与各端格式对标表；文件占用语义 |
| [edge-file-drag.md](edge-file-drag.md) | **穿边拖文件**：跨屏拖放、跟手提示、同名冲突 |
| [extended-display.md](extended-display.md) | **电脑扩展屏 / 投影**：真扩展、声音同步、远程回控、1 对 1 互斥、VDD |
| [tools.md](tools.md) | **工具系统规格**：宿主 / `.flytool` / 哈希信任 / 信封；真包骨架已编码（共享设备、取色、端口代理、视频墙、保险箱） |
| [file-vault.md](file-vault.md) | **文件保险箱**：加密对象库、挂载、迁移、卸载解密/销毁 |
| [color-picker.md](color-picker.md) | **颜色拾取器**：本机滴管与内嵌工作区 |
| [shared-devices.md](shared-devices.md) | **共享摄像头 / 麦克风 / 扬声器**：合并为 `shared-devices`；申请→授权流程（会话细节） |
| [video-wall.md](video-wall.md) | **视频墙**：规格与分期；实现见 `src/Tools/VideoWall/`；配套 [可行性](video-wall-feasibility.md) / [原型](video-wall-prototype.md) / [源矩阵](video-wall-sources.md) |
| [relay-service.md](relay-service.md) | **自托管信令中继摘要**；完整协议见 [../src/FlyScreen.Relay/README.md](../src/FlyScreen.Relay/README.md) |
| [network-connections.md](network-connections.md) | **各端、中继节点与信令服务的连接清单**：长连接、短连接、临时连接 |
| [file-transfer-optimization.md](file-transfer-optimization.md) | **文件传输问题与优化方案**：假完成、内存、卡住、续传、优先级 |
| [remote-relay-architecture.md](remote-relay-architecture.md) | 跨网 NAT / 中继架构方案（背景） |
| [THIRD_PARTY.md](THIRD_PARTY.md) | **第三方依赖与许可**：开源清单、专有依赖（ML Kit）、Linux 字体 |
| [../setup/README.md](../setup/README.md) | **Setup 发布工具**：各端客户端、`.flytool`、中继 zip / Docker tar |
| [../third_party/licenses/](../third_party/licenses/) | Monaco / VDD 等 MIT 许可文本 |
| [device-matrix.md](device-matrix.md) | 设备形态（手机/平板/电视/桌面/鸿蒙电脑）× 功能矩阵 |
| [protocol.md](protocol.md) | 协议版本与能力位协商概要 |
| [idle-block-policy.md](idle-block-policy.md) | **阻止其他机器屏保**：空闲聚合判定、`ActivityState` 心跳、自身噪声过滤 |
| [apply-path-performance.md](apply-path-performance.md) | **「应用」差量提交**：只重刷/只广播变化的子系统、壁纸缓存、守护服务幂等 |
| [compatibility.md](compatibility.md) | 产品版本、协议兼容、分发包命名 |
| [runbooks/regression-windows.md](runbooks/regression-windows.md) | Windows stable 回归门禁清单 |
| [runbooks/release-windows.md](runbooks/release-windows.md) | Windows 发版步骤 |
| [runbooks/build-macos.md](runbooks/build-macos.md) | macOS（W1）工程与构建 |
| [runbooks/build-linux.md](runbooks/build-linux.md) | Linux（W2）GUI / CLI / Daemon；**中文字体**（Noto / Fonts/） |
| [runbooks/build-android.md](runbooks/build-android.md) | Android Kotlin 骨架（W3）；日常请用 MAUI |
| [runbooks/build-harmony.md](runbooks/build-harmony.md) | 鸿蒙（W5）手机/平板 + 电脑 |
| [runbooks/build-maui.md](runbooks/build-maui.md) | **MAUI 跨平台 UI（W7）**：Win/Android 触控板、无障碍、APK 签名、发布 |
| [runbooks/programs-android.md](runbooks/programs-android.md) | **用户程序 / Fly API**：无障碍读写界面、OCR、DrawRect、程序共享 |
| [../build/README.md](../build/README.md) | **VS 发布项目**：`build/FlyScreen.Publish.*` 右键生成即发布各端 |

当前产品仍以 **Windows 桌面（WPF）** 为唯一 stable 交付；Mac / Linux / Android / 鸿蒙 / MAUI 按 ROADMAP 分期，独立工程与独立安装包。

**UI 同构（Win / Avalonia Desktop / MAUI）：** 侧栏（基础·网络·共享·安全·高级·关于·帮助·程序·**工具**）、彩色 Path 图标、安全密钥在安全页（生成按钮在标题工具栏）、高级顶栏功能/行为/穿边三列（窄屏堆叠）、共享传输列表列对齐、关于/帮助为页内内容；三端均有**程序**编辑器与**工具**页。全铺表格容器用主题 **`CardList`**（直角边框，避免圆角被表头/行盖住断裂）；普通内容卡仍用 `Card`。Linux GUI 细节见 [runbooks/build-linux.md](runbooks/build-linux.md)。进度见 [status.md](status.md)。共享剪贴板见 [clipboard.md](clipboard.md)。穿边拖文件见 [edge-file-drag.md](edge-file-drag.md)。投影 / 扩展屏见 [extended-display.md](extended-display.md)（仍主程序内置，不经工具页）。工具系统见 [tools.md](tools.md)；取色 [color-picker.md](color-picker.md)；共享设备 [shared-devices.md](shared-devices.md)；视频墙 [video-wall.md](video-wall.md)。跨网中继见 [relay-service.md](relay-service.md)。各端、中继节点与信令服务之间的连接见 [network-connections.md](network-connections.md)。文件传输的问题与优化方案见 [file-transfer-optimization.md](file-transfer-optimization.md)。
