# 中继管理 ·「房间内容」网络拓扑视图：实现方案

| 项 | 内容 |
|----|------|
| 性质 | 设计 + 实施方案（待确认后实施） |
| 目标模块 | `FlyScreen.Relay` 管理端「房间内容」页 + 客户端 `FlyScreen.Core` 拓扑上报 |
| 日期 | 2026-12-16 |
| 一句话 | 给房间页加一张自动生成的拓扑图，按「局域网 / 虚拟局域网 / 中继节点 / 信令中继服务」分层，逐对展示设备之间**实际走的是哪条路、是否可达、走的哪个节点** |

---

## 1. 目标与非目标

### 1.1 目标

1. 在房间详情页（`#/room/{roomId}`）新增「网络拓扑」区块，自动画出该房间全部设备的关系图。
2. 图中同时表达三层语义：
   - **介质层**：物理局域网段、虚拟局域网络（Tailscale / ZeroTier / 蒲公英 / 企业 VPN）、公网出口（NAT）、信令中继服务、中继节点；
   - **访问路径**：任意两台设备之间走的是 局域网 / 虚拟局域网 / 经中继节点 / 经中继节点+信令服务 / 仅经信令中继服务 / 仅信令可达；
   - **实时状态**：在线离线、RTT、中继会话流量、单向/双向可达。
3. 明确区分**实测**（客户端上报）与**推断**（服务端启发式），绝不把推断当事实展示。
4. 零构建依赖：不引入 d3 / vis / cytoscape，保持现有 vanilla SPA（`index.html` + `app.js` + `style.css`）架构。

### 1.2 非目标

- 不做历史拓扑回放、不做拓扑告警、不做带宽时序图。
- 不改变现有数据面（中继转发、信令转发）行为。
- 不在客户端 UI 里显示房间拓扑（本方案只做服务端管理页）。

---

## 2. 现状：服务端现在知道什么、缺什么

### 2.1 已有数据（证据）

| 数据 | 来源 | 说明 |
|------|------|------|
| 设备身份、名称、平台、房间 | `DeviceRegistry.Register` + `RelayStore` | `deviceId/name/platform/roomId`，房间 = `SHA256(roomKey)[..16]` |
| 候选地址 `Candidates[{kind,address,priority}]` | `hello.candidates` / `candidates` 消息 | kind 支持 `host/srflx/ipv6/relay`，客户端由 `RelayClient.CollectLocalCandidates` 采集 |
| WS 源地址 | `ctx.Connection.RemoteIpAddress` | 存在 Docker NAT 下是 `172.17.0.1` 的问题，代码里已多处规避 |
| TCP 端口 | `hello.tcpPort` | 默认 15155 |
| 中继会话 | `RelaySessionManager._sessions`（A↔B、双向字节数、LastActivity） | TURN 类会话，仅表示「这两台正在经服务转发」 |
| 信令记录 | `SignalLog`（环缓冲 500） | 能反映 `signal/relay-request` 的收发与失败原因 |
| 房间 / 设备持久化 | SQLite `rooms`、`devices` 表 | 只有上表字段，**没有网卡、没有网段、没有可达性** |

客户端侧其实已经有完整的路径判定能力（`PeerPathContext`、`PeerPathKind.PhysicalLan/VirtualOverlay/Signaling`、`NicService.IsTailscaleCgNat`、`LanEpoch` 广播域世代、`ConnectionEndpoint.ActAsRelayNode`、`RegisteredViaRelayNode`），但这些信息从未上报给中继服务。

### 2.2 缺口（这是本方案的核心工作量）

| 要展示的信息 | 服务端现有来源 | 结论 |
|---|---|---|
| 设备属于哪个物理局域网段 | 无 | **缺**（只能靠候选 IP 与掩码猜，且客户端只报 IP 不报掩码） |
| 设备是否在同一个虚拟局域网 | 无（无网卡名、无 overlay 归属） | **缺** |
| A 能否直连 B、走 LAN 还是 overlay、RTT 多少 | 无 | **缺**（这是最关键的实测数据） |
| 谁是中继节点、谁是被代注册方 | 只能看 WS 源地址与候选 IP 是否重合 | **弱**（Docker/NAT 下会误判） |
| 当前这对设备是否正在经服务转发 | `RelaySessionManager` | **有** |
| 单向可达（A→B 通、B→A 不通） | 无 | **缺** |

因此方案分两层：
- **推断层**（不改客户端，仅用现有字段）：先让图能出来，标注「推断」；
- **实测层**（新增客户端上报）：图变成权威数据，标注「实测」。

### 2.3 注册链路身份核对（逐字段 + 源码位置）

`hello` 由 `RelayClient.RunSessionAsync`（`Services/Network/Relay/RelayClient.cs:356-367`）构造，参数来自 `RelaySessionHub.EnsureAsync`（`RelaySessionHub.cs:75-84`）。

| hello 字段 | 客户端来源 | 服务端落点 | 正确性 |
|---|---|---|---|
| `deviceId` | `AppSettings.EnsureRelayDeviceId()`（`AppSettings.cs:281`，32 位 GUID-N，持久化） | `DeviceConnection.DeviceId` + `devices.device_id` | **值正确，但生命周期是「安装级」不是「设备级」**；服务端无格式/长度校验（MySQL 列 `VARCHAR(64)`） |
| `name` | `LocalPeerIdentity.MachineName`（WSL/Android 有专门处理，≤48 字符） | `Name` + `rooms.room_no`（房间首台设备的名称） | 值正确；但**非唯一**，同时被当成"对端主键"（客户端 `TryFindDevice` 按名匹配）和"房间号" |
| `roomKey` | `settings.SecurityKey`，为空回落字符串 `"default"` | `HashRoomKey()` → `roomId` | 语义正确；**空密钥 = 全员进同一房间** |
| `platform` | `LocalPeerIdentity.Platform` | `Platform` | 直连正确；**代注册时会错**（见缺陷 d） |
| `tcpPort` | `settings.TcpPort`，实际监听口同值（`ConnectionManager.cs:186-189` 绑定 `_settings.TcpPort`） | `TcpPort` | 正确 |
| `candidates[{kind,address,priority}]` | `RelayClient.CollectLocalCandidates(tcpPort)`（`:1095`），枚举全部 `Up` 网卡的 IPv4/IPv6，排除 loopback / `169.254` / `172.17` / ≥224 | `Candidates` + `devices.candidates_json` | 地址正确；**但只有地址，没有掩码、没有网卡名/类型/provider，也没有广播域**；且只在 hello + 注册后各发一次，**此后永不更新** |
| `publicKey` | 未见赋值路径（`RelayWireMessage` 无此字段） | `devices.public_key` | **服务端存但从不校验**，身份不可证明 |

**结论**：注册时"是谁"（id/名/平台/端口）携带正确，"在哪张网里、能不能互通"完全没携带。所以上一节的缺口判断成立，且不是服务端漏存——是客户端从来没算/没发。

### 2.4 核对中发现的缺陷（直接影响拓扑可信度）

| 编号 | 缺陷 | 证据 | 对拓扑的后果 |
|---|---|---|---|
| **a** | **同 deviceId 双连接互踢**：B 自己直连服务 + C 代持 B 的注册，两条 WS 都用 B 的 `deviceId` | `DeviceRegistry.Register` 第 136-143 行"同 deviceId 重连：踢掉旧连接" | "经中继节点 + 信令服务"这条边会周期性闪断，无法稳定观测；也解释不了"同一台设备两条通路" |
| **b** | **候选永不刷新**：`candidates` 消息只在注册后发一次，注释明确"不按心跳周期性重报"（`RelayClient.cs:372`） | 网卡切换/Tailscale 上线/DHCP 换 IP 后，服务端地址全旧 | 推断层把设备画在错误的网段里 |
| **c** | **deviceId 无长度/格式校验** | `Register` 只 `Trim()`；MySQL 列 64 字符 | 超长 id 写库抛异常被 catch 成 warning → 内存有、库没有，重启后设备"消失" |
| **d** | **代注册 platform 回退错误**：对端 `PeerRemoteInfo.Platform` 为空时用节点自身平台 | `ConnectionManager.cs:2562-2564` | 拓扑卡片平台标识错（不影响连通判断） |
| **e** | **身份不可验证**：任何知道 roomKey 的客户端都能用别人的 `deviceId` 注册 | `Register` 不校验 `publicKey`/签名 | 拓扑可能展示"别人冒名"的设备；`roomKey` 缺省 `default` 时更严重（陌生设备同图，内网 IP 直接暴露） |

---

## 3. 术语与路径判定口径

### 3.1 节点类型

| 类型 | 图形 | 说明 |
|------|------|------|
| `device` | 设备卡片 | 房间内一台电脑/手机 |
| `relayNode` | 设备卡片 + 「中继节点」徽标 | 勾选了「作为中继节点」的设备，可为对端代注册/代转发 |
| `proxied` | 设备卡片 + 「经节点注册」徽标 + 虚线边框 | 自己连不上信令服务、由中继节点代注册的设备 |
| `service` | 顶部大节点 | 本中继服务实例（`Relay:ServerName` + 端口） |
| `lan` | 圆角容器（簇） | 一个物理局域网段 |
| `overlay` | 圆角容器（簇，虚线边框） | 一个虚拟局域网络（同一 provider 同一网段） |

### 3.2 路径类型（边）

| 枚举 | 中文 | 判定条件（实测优先，括号内为推断兜底） | 线型 |
|------|------|--------------------------------------|------|
| `Lan` | 局域网直连 | 双方上报 `path=lan` 且互相出现在 peers（双方共享 `lanEpochId` 或同网段 TCP 探测成功） | 实线，粗 |
| `Overlay` | 虚拟局域网直连 | 双方上报 `path=overlay`（或两侧 overlay 网卡同 provider 同网段） | 实线，中 |
| `RelayNode` | 经中继节点 | A 上报经节点 C 可达 B（C 与 B 同 LAN，C 与 A 为 Lan/Overlay） | 实线 + 中间小节点标记 |
| `RelayNodeViaService` | 经中继节点 + 信令中继服务 | B 的注册连接由 C 代持（`proxyNode`），A↔B 的数据需 A→S→C→B | 点划线，橙色 |
| `Service` | 仅经信令中继服务 | 存在 `RelaySession(A,B)`，且双方无 Lan/Overlay/RelayNode 路径 | 虚线，蓝色 |
| `SignalingOnly` | 仅信令可达 | 双方都在线、同房间，但无任何数据面证据 | 细虚线，灰色 + 警示角标 |
| `Unreachable` | 不可达 | 一方离线，或实测双方互相 `fail` | 点线，红色 |

### 3.3 合并规则

- 同一对设备存在多条路径时，**全部保留**，按上表优先级排序；主路径粗线、备路径细线，图例可勾选只看某一类。
- 单向可达（A→B ok，B→A fail）合并为一条边，标注 `单向 A→B`，并在详情里给出两个方向。
- 一方离线时保留边但降级为 `Unreachable` + 虚线，节点置灰（便于看清"曾经怎么连的"）。

---

## 4. 数据获取：客户端上报协议

### 4.0 分发原则（基于 2.3 核对结果）

身份核对暴露出一个关键点：**注册是唯一"设备必然在场"的时机**，而网卡/广播域属于"设备静态身份"，因此拆成两段，而不是全部塞进一条周期消息：

| 时机 | 消息 | 携带 | 理由 |
|---|---|---|---|
| 注册 | `hello`（扩展） | `nics[]`、`lanEpochIds[]`、`roles{relayNode,proxyNode}` | 让首帧拓扑就是正确的；离线设备也能保留最后一次网卡信息 |
| 注册后 / 周期 30s / 变化时 | `topology.report` | `peers[]`（可达性、RTT）、`nat`、`lanEpochIds` 增量、`roles` | 动态量频繁刷新，且体积可控 |

`hello` 扩展（全部可选字段，老服务忽略、老客户端不发）：

```json
{
  "type": "hello",
  "deviceId": "…", "name": "…", "roomKey": "…", "platform": "…", "tcpPort": 15155,
  "candidates": [ … 保持原样不动 … ],
  "nics": [
    { "name": "以太网", "kind": "physical", "ipv4": "10.10.1.15", "prefix": 23, "provider": null },
    { "name": "Tailscale", "kind": "overlay", "ipv4": "100.101.102.103", "prefix": 32, "provider": "tailscale" }
  ],
  "lanEpochIds": ["3f2a…"],
  "roles": { "relayNode": true, "proxiedBy": { "deviceId": "d3f1…", "name": "STUDY-PC" } }
}
```

> `roles.proxiedBy` 由**代注册方**填入（`RelayNodeProxyHub` 发 hello 时带真实节点身份），解决缺陷 a 的归因问题：服务端见到两条同 `deviceId` 连接时，靠它区分"本机直连"与"经 C 代持"。

### 4.1 兼容协商

`welcome` 增加能力声明（老客户端忽略未知字段）：

```json
{ "type": "welcome", "serverId": "...", "serverName": "...", "capabilities": ["topology.v1"] }
```

客户端只有在 `capabilities` 含 `topology.v1` 时才发送上报，避免老服务返回 `unknown_type` 噪声。

### 4.2 新增消息 `topology.report`（客户端 → 服务端）

```json
{
  "type": "topology.report",
  "ts": 1765000000000,
  "seq": 12,
  "nics": [
    { "id": "{GUID}", "name": "以太网", "kind": "physical", "ipv4": "10.10.1.15", "prefix": 23,
      "mac": "5E-05-42-43-AA-BF", "overlay": false, "provider": null },
    { "id": "{GUID}", "name": "Tailscale", "kind": "overlay", "ipv4": "100.101.102.103", "prefix": 32,
      "mac": null, "overlay": true, "provider": "tailscale" },
    { "id": "{GUID}", "name": "OrayBox", "kind": "overlay", "ipv4": "172.16.8.20", "prefix": 24,
      "mac": null, "overlay": true, "provider": "oray" }
  ],
  "lanEpochIds": ["3f2a...", "9c1b..."],
  "nat": { "publicIp": "2a03:90c0:2a1::3fb", "srflx": "203.0.113.7:51234" },
  "peers": [
    { "peerId": "d3f1...", "peerName": "STUDY-PC", "path": "lan",
      "host": "10.10.1.20", "rttMs": 2, "state": "ok", "lastOkAt": "2026-12-16T10:00:00Z", "error": null },
    { "peerId": "aa01...", "peerName": "HOME-MAC", "path": "overlay",
      "host": "100.88.1.7", "rttMs": 18, "state": "ok", "lastOkAt": "2026-12-16T09:58:00Z", "error": null },
    { "peerId": "7b22...", "peerName": "OFFICE-NB", "path": "relay-node",
      "viaNodeId": "d3f1...", "host": "10.10.1.33", "rttMs": 6, "state": "ok" },
    { "peerName": "LAB-PC", "path": "none", "state": "fail", "error": "tcp timeout 3s" }
  ],
  "relayNode": { "enabled": true, "serviceAddress": "wss://relay.example.com:8443", "serves": ["aa01..."] },
  "registeredVia": { "nodeDeviceId": "d3f1...", "nodeName": "STUDY-PC", "serviceAddress": "wss://relay.example.com:8443" }
}
```

字段口径：

- `nics[].prefix`：CIDR 前缀长度（客户端有 `SubnetMask`，可直接换算；不要上报掩码字符串，避免解析歧义）。
- `kind`：`physical | wifi | overlay | vpn | virtual`；`provider`：`tailscale | zerotier | oray | wireguard | openvpn | other`。
- `lanEpochIds`：复用 `DiscoveryService.GetLocalPhysicalLanEpochIds()`，是**广播域世代**（同一物理网段内互相听得到的同一 GUID），比"网段数字相同"可靠（避免两个公司都用 192.168.1.0/24 被误并）。
- `nat`：`srflx` 取自已上报的 srflx 候选；`publicIp` 可选（客户端已有 IPv6 探测逻辑）。用于把设备归入同一「公网出口」分组。
- `peers[]`：**只上报本房间内的对端**；`peerId` 未知时按 `peerName` 匹配；`path` 取值 `lan | overlay | relay-node | service | none`。
- `seq`：单调递增，服务端据此丢弃乱序包。

### 4.3 上报时机

| 触发 | 说明 |
|---|---|
| 注册成功后 | 首次全量上报 |
| 周期 30s | 保底刷新 RTT / 可达性 |
| 网卡或 `LanEpoch` 变化 | `NicService.InvalidateNetworkInterfaceCache` / `SettingsChangeDetector` 已有事件，debounce 2s |
| 可达性变化 | `ConnectionManager` 连通状态变化事件（已有 `ScheduleReachablePeersBroadcast` 挂点）→ 5s 节流 |
| 中继节点勾选变化 | `ActAsRelayNode` / `RegisteredViaRelayNode` 变化 |

负载约 1–3 KB / 次 / 设备，房间上限 64 台时为 64×3KB/30s ≈ 6KB/s，可忽略。

### 4.4 客户端改动点（`FlyScreen.Core`）

| 文件 | 改动 |
|---|---|
| `Services/Network/Relay/RelayWire.cs` | 增加 `TopologyReport` 及子类型；`RelayWireMessage` 增加 `Capabilities/Topology/ProxyNode` 字段 |
| `Services/Network/Relay/RelayClient.cs` | `ReceiveWelcome` 解析 `capabilities`；新增 `TopologyReporter`（采集 + 节流 + 发送）；注册成功后启动 |
| `Services/Network/Topology/TopologyReporter.cs`（新增） | 从 `NicService` / `DiscoveryService` / `ConnectionManager` / `AppSettings.ConnectionEndpoints` 组装上报包 |
| `Services/Network/Relay/RelayNodeProxiedSession.cs` | `hello` 增加 `proxyNode: { deviceId, name }`，让服务端确知「B 的连接由 C 代持」 |
| `Services/Network/Relay/RelayNodeProxyHub.cs` | 传递本机 `LocalPeerIdentity` 作为节点身份 |
| `Services/Network/PeerNetworkIdentity.cs` | 暴露 `PeerPathKind` 到 wire 字符串的映射（`PhysicalLan→lan` 等），避免两处各写一套 |

> 客户端旧版本（未升级）不发上报，服务端走推断层，功能不缺失但精度较低，UI 明确提示。

---

## 5. 服务端聚合：`RoomTopologyBuilder`

### 5.1 新增文件

```
src/FlyScreen.Relay/Models/Topology.cs                 // 传输/计算模型 + 枚举
src/FlyScreen.Relay/Services/RoomTopologyBuilder.cs    // 纯函数式聚合（可单测）
src/FlyScreen.Relay/Controllers/Admin/TopologyController.cs
src/FlyScreen.Relay/wwwroot/topology.js                // 前端渲染（约 600 行）
src/FlyScreen.Relay/wwwroot/topology.i18n.js           // 独立语言包（不动生成的 locales.js）
```

### 5.2 模型

```csharp
public enum TopologyPathKind { None, Lan, Overlay, RelayNode, RelayNodeViaService, Service, SignalingOnly, Unreachable }
public enum TopologyNodeKind { Device, RelayNodeProxy }   // 是否中继节点由 flags 表示
public enum TopologyEvidence { Reported, Inferred, Mixed }

public sealed class TopologyNode {
    public string Id; public string Name; public bool Online; public string? Platform;
    public string[] Addresses;        // 展示用（候选 + 上报网卡，去重，去 127/169.254/172.17）
    public bool IsRelayNode;          // 作为中继节点
    public bool IsProxied;            // 经节点注册
    public string? ProxiedByNodeId;
    public string? LanSegmentId;      // 主局域网段
    public string[] OverlayIds;
    public DateTimeOffset LastSeen;
    public bool HasReport;            // 是否有实测数据
}

public sealed class TopologyNetwork {
    public string Id; public string Kind;   // "lan" | "overlay"
    public string Label;                    // "10.10.0.0/23"、"Tailscale 100.64/10"
    public string? Provider; public string[] MemberIds;
    public TopologyEvidence Evidence;
    public string? GatewayNodeId;           // 中继节点所在
}

public sealed class TopologyEdge {
    public string From; public string To;
    public TopologyPathKind Kind;
    public TopologyEvidence Evidence;
    public bool AtoB; public bool BtoA;     // 双向可达
    public int? RttMs; public int? RttMsBack;
    public string? ViaNodeId; public string? SessionId;
    public long? Bytes; public string? Address;  // 实际使用的 IP:port
    public DateTimeOffset UpdatedAt; public string? Error;
}

public sealed class RoomTopologySnapshot {
    public string RoomId; public string RoomNo; public long Revision;
    public DateTimeOffset GeneratedAt;
    public TopologyNode[] Nodes; public TopologyNetwork[] Networks; public TopologyEdge[] Edges;
    public object Service;                  // 本服务：name/edgeUrl/publicEdgeUrl/stun
    public string[] Warnings;               // 如「3 台设备客户端未上报网络信息（推断）」
    public int OnlineCount; public int TotalCount; public int ReachablePairs; public int TotalPairs;
}
```

### 5.3 构建流水线

```
1. 取设备        registry.ListRoom(roomId) ∪ store.ListDevices(roomId)  → 合并在线状态
2. 建节点        每台设备一个节点；标记 IsRelayNode / IsProxied（来源见下）
3. 建网络域      LAN：按共享 lanEpoch 聚簇；无 epoch 时按 physical nic CIDR 聚簇（推断）
                Overlay：按 provider + CIDR 聚簇（推断/实测）
4. 建边          逐对 (A,B)：先查实测 peers → 再走推断链（见 3.2）
5. 附加会话      有 RelaySession 的对端补 Service 边（带 SessionId/Bytes）
6. 附加代理关系  B.IsProxied → 边 C–B 记 Lan/Overlay（C 的上报或候选判断），A–B 记 RelayNodeViaService
7. 统计          ReachablePairs / TotalPairs、Warnings、Revision++
```

中继节点与代注册的识别来源（按可信度）：

| 来源 | 可信度 | 说明 |
|---|---|---|
| `topology.report.relayNode / registeredVia` | 实测 | 首选 |
| `hello.proxyNode`（代注册会话携带） | 实测 | 知道 B 由 C 代持 WS |
| WS `RemoteAddress` 落在另一台设备的候选 IP 上 | 推断 | Docker NAT 下 `172.17.0.1` 直接排除（已有 `IsUnusableAnnounceHost` 逻辑可复用） |
| 候选 IP 与另一设备的候选 IP 完全重合 | 推断 | 只在同房间内有效 |

### 5.4 判定优先级（单对设备）

```
实测 peers 命中（任一方向）
  ├── path=lan                → Lan
  ├── path=overlay            → Overlay
  ├── path=relay-node         → RelayNode（viaNodeId）
  └── path=service / none     → 继续往下，交给会话/信令判断
否则（推断）
  ├── 共享 lanEpoch            → Lan   (high)
  ├── 同物理子网                → Lan   (medium)
  ├── 同 overlay 网段            → Overlay (medium)
  ├── 存在中继会话              → Service
  ├── 一方被另一方代注册         → RelayNodeViaService
  └── 都在线同房间              → SignalingOnly（灰虚线 + 提示「无数据面证据」）
```

### 5.5 计算复杂度与性能

- 房间上限 64（`MaxDevicesPerRoom`）→ 2016 对，纯内存计算 < 5ms。
- **快照缓存**：`RoomTopologyBuilder` 内部按 `(roomId, revision)` 缓存；`revision` 由 `AdminChangeNotifier.Version` + 拓扑数据版本（最后一次 `topology.report` 时间）合成，避免 SSE 每秒重算。

### 5.6 必需的连接模型调整（对应缺陷 a）

现状 `DeviceRegistry.Register` 对同 `deviceId` 无条件踢旧连接。要展示"同一设备同时存在直连与代持两条注册"，必须改成**带角色的并行连接**：

```csharp
// DeviceConnection 增加
public string? ProxyNodeId { get; init; }   // 非空 = 该连接由节点代持
public string? ProxyNodeName { get; init; }

// Register 逻辑
// 1) 同 deviceId + 同 ProxyNodeId（都为 null 视为同一路径）→ 仍踢旧（保持原重连语义）
// 2) 同 deviceId + 不同 ProxyNodeId → 允许并存；"在线"取直连优先，其次任一
// 3) 直连连接建立后抵达 → 直连优先用于信令/中继数据面，代持连接保留为备份（仅展示）
```

这条改动只影响"同 id 多连接"这一种情形，普通重连行为不变；但它是**语义变更**，需要你确认（见第 13 节第 7 项）。

---

## 6. API 与实时推送

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/rooms/{roomId}/topology` | 单次快照，供首次渲染与手动刷新 |
| GET | `/api/rooms/{roomId}/topology/stream` | SSE，`event: topology`；节点/边变化立即推，RTT 等指标 2s 兜底 |

都不进 `/api/dashboard` 主快照——避免全量房间拓扑塞进每 1s 的看板帧（当前 `AdminDashboard.Build` 会被 SSE 每秒调用）。

`TopologyController` 遵循现有约定：`[RelayScope(RelayScope.Admin)]`（端口隔离）、`roomId` 不存在返回 `404 {error:"not_found"}`、序列化用 `JsonSerializerDefaults.Web`。

### 6.1 服务端接收上报

`EdgeWebSocketHandler.DispatchAsync` 增加分支：

```csharp
case "topology.report":
    _devices.UpdateTopology(device, msg.Topology);   // 内存快照 + 通知 AdminChangeNotifier
    break;
```

`DeviceConnection` 增加 `TopologySnapshot? Topology`、`DateTimeOffset TopologyAt`；`DeviceRegistry` 增加：

```csharp
public void UpdateTopology(DeviceConnection conn, TopologyDtos report);   // 校验房间/上限/seq，超 32KB 丢弃
public TopologySnapshot? GetTopology(string deviceId);
```

**不落库**：拓扑是秒级实时数据，写 SQLite 会造成不必要的写放大；离线设备用 `devices` 表里的候选地址渲染「上次已知地址」，并标注「无最新网络信息」。

---

## 7. 前端：拓扑视图

### 7.1 页面结构

房间页（`roomShell`）在设备表上方插入：

```html
<section class="block topo-block">
  <h2>网络拓扑 <span class="topo-sub" data-topo-summary>在线 4 / 注册 5 · 直连 3 对 · 经服务 1 对</span></h2>
  <div class="topo-toolbar">
    <div class="topo-legend">…图例…</div>
    <label><input type="checkbox" data-topo-filter="online" checked>只看在线</label>
    <label><input type="checkbox" data-topo-filter="direct" checked>直连路径</label>
    <label><input type="checkbox" data-topo-filter="relay" checked>中继路径</label>
    <button data-topo-fit>适应视图</button>
    <button data-topo-export hidden>导出 SVG</button>
  </div>
  <div class="topo-canvas" data-topo-canvas>
    <svg class="topo-svg" role="img" aria-label="房间网络拓扑"></svg>
  </div>
  <aside class="topo-detail" data-topo-detail hidden></aside>
</section>
```

### 7.2 布局算法（确定性、无物理仿真）

1. **行分层**：`service` 置顶居中；`relayNode` 与各 `lan/overlay` 簇一行；设备簇内按 2 列网格。
2. **簇排布**：按成员数降序、从左到右排；簇宽 = `ceil(n/2) * 176 + 32`，簇高 = `ceil(n/2) * 72 + 44`。
3. **边路由**：同簇内直线；跨簇用三次贝塞尔（控制点取两端中点上下偏移，避免与节点重叠）；同对多路径按 8px 平行偏移展开。
4. **坐标稳定性**：首次进入写入 `localStorage["flyrelay.topo.<roomId>"]`（拖拽后的节点偏移），房间成员变化时仅新增节点追加，不清空用户手动布局。

### 7.3 视觉

全部使用现有 CSS 变量（`--panel`、`--line`、`--accent`、`--ok`、`--bad`、`--muted`），深浅色主题自适应：

| 元素 | 样式 |
|---|---|
| 局域网簇 | `rx=14` 圆角矩形，`fill: var(--panel-2)`，描边 `var(--line)`，左上角标签「局域网 · 10.10.0.0/23」 |
| 虚拟局域网簇 | 描边虚线 `stroke-dasharray: 6 4`，标签「虚拟局域网 · Tailscale」 |
| 设备节点 | 88×56 圆角卡片：图标 + 名称（截断）+ 平台小字 + 在线圆点 |
| 中继节点徽标 | 卡片右上角 12px 圆标 + 底部小字「中继节点」 |
| 被代注册 | 卡片描边虚线 + 小字「经 <节点名> 注册」 |
| 服务节点 | 大圆角矩形，标题「信令中继服务 · <serverName>」，下方列出 `edge/admin/stun` 端口 |
| 边标签 | 路径中文名 + RTT（如「局域网 2ms」）；证据为推断时前缀 `~` 并降低不透明度 |
| 箭头 | `Lan/Overlay/RelayNode` 双箭头；`Service/RelayNodeViaService` 单箭头指向数据流方向 |

### 7.4 交互

| 操作 | 行为 |
|---|---|
| hover 节点 | tooltip：名称、平台、全部地址、所在网段、角色、最后心跳 |
| 点击节点 | 右侧详情面板：网卡列表、可达矩阵（本机 → 房间其他设备 + 路径 + RTT）、正在使用的中继会话 |
| 点击边 | 详情面板：路径类型、证据（实测/推断）、双向状态、实测 IP、RTT、会话 ID 与字节数 |
| 拖拽节点 / 滚轮缩放 / 空白拖拽平移 | 纯 SVG transform，无第三方库 |
| 双击簇标题 | 折叠/展开该簇 |
| 表格行 ↔ 节点 | 点击设备表行高亮对应节点（`data-device` 复用） |

### 7.5 国际化

`locales.js` 头部注明「Generated … do not edit by hand」，且仓库内**没有** `_gen_locales.mjs`（已全仓搜索确认）。因此不手改生成文件，新增 `wwwroot/topology.i18n.js`：

```js
window.FLY_TOPO_I18N = { zh: {...}, en: {...} };  // 其余语言回退 en
```

`topology.js` 内 `tt(key, vars)`：`FLY_TOPO_I18N[lang] ?? FLY_TOPO_I18N.en`，与现有 `t()` 行为一致（现有 `langMeta` 支持 16 种语言，回退策略沿用）。

新增键（约 40 个）：`topo.title/legend.lan/legend.overlay/legend.relayNode/legend.relayNodeService/legend.service/legend.signaling/legend.unreachable/evidence.reported/evidence.inferred/role.relayNode/role.proxied/role.proxiedBy/path.lan/path.overlay/.../panel.nics/panel.matrix/panel.sessions/empty.noData/warn.oldClient/...`

### 7.6 接入现有渲染管线

`app.js` 的 `applySnap` → `room` 分支目前只 `patchRoom`。改为：

```js
if (mountedKey !== key) { view.innerHTML = roomShell(room); mountTopology(room.roomId); }
patchRoom(room);
window.FlyTopo?.update(room);   // 设备增删/在线态变化时增量刷新节点
```

`topology.js` 自带 SSE（`/api/rooms/{id}/topology/stream`），只在房间页挂载时连接、离开时关闭（`stopTopologyStream`），与现有 `syncStream` 的可见性逻辑一致。

`index.html` 增加 `<script src="/topology.i18n.js?v=1"></script>` 与 `<script src="/topology.js?v=1"></script>`，`style.css` 版本号同步 `?v=19`。

---

## 8. 兼容与降级

| 场景 | 表现 |
|---|---|
| 老客户端（无 `topology.v1`） | 只发候选 → 图走推断层；设备卡加「推断」角标；页顶提示「N 台设备客户端未上报网络信息，拓扑为推断结果」 |
| 老服务 + 新客户端 | `welcome` 无 `capabilities` → 客户端不上报，无副作用 |
| 房间只有 1 台设备 | 只画服务节点 + 单设备，提示「房间内暂无其它设备」 |
| 全部离线 | 用注册库候选渲染，边全部 `Unreachable`，提示「数据为历史快照」 |
| 上报异常（超 32KB / seq 回退 / 未知枚举） | 丢弃该次上报并记 `LogDebug`，沿用上一次快照（不超过 `DeviceOfflineAfterSeconds`） |

---

## 9. 安全与隐私

- 拓扑包含内网 IP、网卡名、MAC、公网出口 → **仅管理口可见**（`RelayScope.Admin` 端口隔离已是现状，继续保持）。
- 不把 A 的内网网段回投给 B：`topology.report` 只上行，服务端不下发他人网络信息给客户端（`devices` 消息维持原样）。
- MAC 只在管理页详情里展示，不落库、不进 SSE 全量帧以外的日志。
- 上报按连接级限流：≥1s 一次，超限丢弃（防恶意客户端刷）。
- 房间隔离不变：上报的 `peers` 若指向其他房间设备，直接忽略。

---

## 10. 文件改动清单

### 服务端 `src/FlyScreen.Relay`

| 文件 | 类型 | 内容 |
|---|---|---|
| `Models/Protocol.cs` | 改 | `WireMessage` 加 `Capabilities`、`Topology`、`ProxyNode` |
| `Models/Topology.cs` | 新增 | 枚举 + 节点/网络/边/快照模型 + 上报 DTO |
| `Services/DeviceRegistry.cs` | 改 | `DeviceConnection.Topology`、`ProxyNodeId`、`UpdateTopology`、`GetTopology`、`TopologyRevision`、`Register` 并行连接判定、`deviceId` 限长校验（缺陷 a/c） |
| `Services/EdgeWebSocketHandler.cs` | 改 | welcome 带 `capabilities`；`topology.report` 分发；注册时记录 `ProxyNodeId` |
| `Services/RoomTopologyBuilder.cs` | 新增 | 聚合算法 + 缓存 |
| `Controllers/Admin/TopologyController.cs` | 新增 | REST + SSE |
| `Infrastructure/RelayServiceCollectionExtensions.cs` | 改 | 注册 `RoomTopologyBuilder` |
| `wwwroot/topology.js` / `topology.i18n.js` | 新增 | 渲染与文案 |
| `wwwroot/app.js` | 改 | 房间页挂载/卸载拓扑、`roomShell` 增加区块 |
| `wwwroot/style.css` | 改 | `.topo-*` 样式（约 180 行） |
| `wwwroot/index.html` | 改 | 脚本引入 + 版本号 |
| `README.md` | 改 | 协议章节补 `topology.report` 与两个新接口 |

### 客户端 `src/FlyScreen.Core`

见 4.4。改动集中在 `Services/Network/Relay/*` 与新增 `Services/Network/Topology/TopologyReporter.cs`，不动 `ConnectionManager` 的建连逻辑（只读它的可达性状态）。

### 测试

| 文件 | 内容 |
|---|---|
| `tests/FlyScreen.Core.Tests/RelayTopologyReportTests.cs` | 上报包组装：网卡分类、CIDR 换算、peers 过滤、节流 |
| `src/FlyScreen.Relay/tools/smoke-test.ps1` | 追加：起 2 个模拟 WS 客户端 + 一条 `topology.report`，断言 `/api/rooms/{id}/topology` 出现 `Lan` 边与 `IsRelayNode` |

> Relay 工程当前没有测试项目；聚合逻辑做成纯静态函数，放在 `FlyScreen.Core.Tests` 里引用 Relay 源码不方便，因此**建议**新建 `tests/FlyScreen.Relay.Tests`（xUnit，引用 Relay 工程），只测 `RoomTopologyBuilder`。

---

## 11. 分期与验收

| 阶段 | 内容 | 工期 | 验收 |
|---|---|---|---|
| **P1 推断层** | 模型 + `RoomTopologyBuilder`（仅用现有字段）+ REST + 前端只读图 | 2.5 天 | 真实房间（3 台同 LAN + 1 台经服务）能画出正确的簇与边；旧客户端不报错；页面首帧 < 300ms |
| **P2 实测层** | `topology.report` 协议（服务端 + 客户端）+ 中继节点/代注册识别 | 2 天 | 勾选「作为中继节点」后，管理页 5s 内出现「中继节点」徽标与 `RelayNodeViaService` 边；拔掉 overlay 网卡后边自动降级 |
| **P3 交互** | 拖拽/缩放/详情面板/过滤/图例/表格联动/i18n | 1.5 天 | 深浅色主题下均可读；16 种语言回退 en 不出现空白文案 |
| **P4 收尾** | SSE 实时、缓存与性能、单测、README、smoke 脚本 | 1 天 | 64 台模拟房间 SSE 帧 < 50KB、重算 < 10ms；`smoke-test.ps1` 全绿 |

合计约 **7 天**（单人）。

### 明确的验收场景（必须全部跑通）

1. **同局域网**：A、B、C 同一台交换机 → 一个 LAN 簇，两两实线，标注 RTT。
2. **跨网络**：D 只有 Tailscale → 单独 overlay 簇，D 与 A 之间 `Overlay` 边。
3. **仅经服务**：E 在公司只允许 443 出站，与 A 无任何直连证据 → `Service` 边 + 会话字节数。
4. **经中继节点**：F 连不上服务，由 C 代注册 → F 卡片「经 C 注册」，A→F 显示 `RelayNodeViaService`，C→F 显示 `Lan`。
5. **中继节点直连**：A 与 C 同 LAN、C 与 G 同 LAN、A 与 G 不同网段 → A 经 C 访问 G，显示 `RelayNode`（via C）。
6. **单向可达**：人为封 B 的入站 → 边标「单向 A→B」，详情给出失败原因。
7. **降级**：把客户端换回旧版本 → 图仍在，全部标「推断」并给出提示。

---

## 12. 风险

| 风险 | 影响 | 对策 |
|---|---|---|
| Docker/NAT 下 WS 源地址失真 | 推断层把同宿主机设备误并 | 复用 `IsUnusableAnnounceHost` 排除 `172.17.x`；服务端只用源地址做「弱证据」，实测上报优先 |
| 客户端版本碎片 | 大部分房间只能推断 | 上报是增量能力；推断层已能覆盖主要形态；UI 明示证据级别 |
| 网卡频繁抖动 | 上报风暴 / 图抖动 | 服务端 ≥1s 限流 + 前端 300ms 节流重绘 + 坐标稳定（不清用户布局） |
| 房间设备多（64 台） | 边数 2016，SVG 卡顿 | 默认只渲染「在线 + 有路径」的边，跨簇边按对聚合；超出 32 台时默认折叠非本簇 |
| 隐私 | 内网信息泄露 | 仅管理口、不落库、不下发客户端 |

---

## 13. 待确认（确认后即开工）

1. **拓扑图位置**：房间页设备表**上方新增区块**（推荐，一屏可见）还是新增独立标签页 `#/room/{id}/topology`？
2. **是否允许改客户端**（`FlyScreen.Core` 上报）？若只做服务端，则只能交付「推断版」（P1+P3），中继节点识别会有误判。
3. **是否新建 `tests/FlyScreen.Relay.Tests`** 项目（当前 Relay 无测试工程）？
4. **是否需要导出 SVG/PNG**（P3 可选，约 +0.5 天）？
5. **虚拟局域网归类口径**：蒲公英（Oray）、企业 VPN（Sangfor/iNode）是否统一算「虚拟局域网」，还是单列「VPN」类型？
6. **中继节点口径**：只认客户端显式勾选「作为中继节点」，还是也把「WS 源地址落在同房间另一台设备候选 IP 上」的推断结果展示出来（带推断角标）？
7. **是否允许调整 `DeviceRegistry.Register` 的踢连接语义**（同 deviceId 的「直连 + 代持」连接并存）？不调整的话，"经中继节点+信令服务"这条边只能显示「最近 30s 出现过」，无法稳定呈现。
8. **是否顺手修 3 个既有缺陷**：候选不再刷新（b）、`deviceId` 无长度校验（c）、`roomKey` 缺省 `default`（e，建议至少加管理页黄色警示）。

---

## 14. 实施记录（2026-12-16）

用户批复：**只排除「roomKey 是唯一凭证、身份不可证明」（后续统一改）**，其余缺陷全修、注册/代注册补齐参数、按方案实施。

### 14.1 已落地

| 层 | 文件 | 内容 |
|---|---|---|
| 服务端 | `Models/Protocol.cs` | `WireMessage` 增 `Nics/LanEpochIds/Roles/ProxyNode/Topology/Capabilities`；新增 `NicDescriptor/RelayRoles/ProxyNodeRef/TopologyReport/NatInfo/PeerReachability`；`MessageTypes.TopologyReport`、`WireCapabilities.TopologyV1` |
| 服务端 | `Services/DeviceRegistry.cs` | `DeviceConnection` 增 `ProxyNodeId/ProxyNodeName/Nics/LanEpochIds/Roles/Topology/TopologyAt`；`Register` 重写（deviceId 限长 64、同路径踢旧/异路径并存、主连接直连优先、仅主连接落库）；`ListConnections/FindConnections/TopologyRevision/UpdateTopology`；`Unregister` 提升备份连接；`KickAsync` 关闭全部连接；`ListAll` 每设备一行 |
| 服务端 | `Models/Topology.cs` | 拓扑快照模型（nodes/networks/edges/service/warnings + revision） |
| 服务端 | `Services/RoomTopologyBuilder.cs` | epoch 并查集聚 LAN 簇、overlay 按 provider+CIDR 聚簇、实测优先再推断、会话字节合并、按 `adminRevision*1_000_003+TopologyRevision` 缓存、warnings 用 i18n 键 |
| 服务端 | `Controllers/Admin/TopologyController.cs` | `GET /api/rooms/{roomId}/topology`、`GET …/stream`（`event: topology` / `gone`） |
| 服务端 | `Services/EdgeWebSocketHandler.cs` | welcome 带 `capabilities`；`topology.report` 分发（800ms 限流、seq 单调、peers 截断 128） |
| 客户端 | `Services/Network/Topology/NetworkTopologyCollector.cs` | 网卡/广播域/对端/角色采集与上报打包（先排 VM/容器再判 overlay） |
| 客户端 | `Services/Network/Relay/RelayClient.cs` | hello 补 `nics/lanEpochIds/roles`；welcome 能力解析；注册后立即上报 + 30s 周期 + `RequestTopologyFlush()`；**候选变化增量重发**（修缺陷 b） |
| 客户端 | `Services/Network/Relay/RelayNodeProxiedSession.cs`、`RelayNodeProxyHub.cs` | 代注册 hello 带 `proxyNode` 与 `roles.proxiedBy`；`platform` 改可空（修缺陷 d） |
| 客户端 | `Services/Network/ConnectionManager.cs`、`RelaySessionHub.cs` | 注入网卡/广播域/对端/角色数据源；连通变化触发拓扑补帧 |
| 前端 | `wwwroot/topology.js`、`topology.i18n.js`、`style.css`、`app.js`、`index.html` | SVG 分层拓扑（信令服务 → 设备区）、网络成员框（LAN 实线/overlay 虚框）、边按类型着色+方向箭头、图例即过滤器、详情面板、拖拽+坐标持久化、SSE 订阅；房间页设备表上方区块 |

### 14.2 实施中的修正（方案里没写到）

1. **`AdminCatalog` 500**：并行连接后 `_devices.ListAll()` 返回同 deviceId 两行，`ToDictionary` 抛「同键已存在」→ 改为按主连接每设备一行。
2. `TopologyEdge.ViaNodeName` 之前从未赋值（只有 id）→ 聚合时按房间节点表回填。
3. 卡片徽标改为「中继/代持/离线」短标签，避免代持节点长名压住地址行。
4. 边从卡片边框出线（不再穿卡），线宽 1.8。
5. 图例点击原绑在 canvas 上，图例在 canvas 外不触发 → 补绑 `legend`。

### 14.3 验证

- `dotnet build src\FlyScreen.Relay`、`src\FlyScreen.Core`：0 警告 0 错误。
- `tools/topology-smoke.ps1`（独立端口起服务 + 3 台模拟设备）：`PC-A|PC-B = lan`、`PC-A|Phone-C = lan`（代持方）、`PC-B|Phone-C = relay-node-via-service`（via PC-A），且「同 deviceId 直连 + 代持」两条连接并存不互踢 → **SMOKE PASS**。
- 浏览器实测（3 台设备：中继节点 + 同 LAN 设备 + 被代持设备），深浅色主题均正常：

![房间网络拓扑](images/relay-room-topology.png)

### 14.4 大房间（64 台）优化与压测（2026-12-16 追加）

**服务端**

| 改动 | 位置 | 效果 |
| --- | --- | --- |
| 拓扑指纹去抖 | `RoomTopologyBuilder`（`Fingerprint` + `CacheEntry{Fingerprint}`） | 只有拓扑相关字段变化（节点在线态、边种类/证据/方向/RTT/经节点、网络成员、会话字节）才更新 `Revision`；信令握手等每秒抖动不再刷 SSE 帧 |
| 响应压缩 | `Program.cs`（`AddResponseCompression`，`UseResponseCompression`） | REST 快照 607 KB → **32.7 KB**；SSE 逐帧 `FlushAsync` 同步刷出，首帧 390.6 KB → **30.3 KB** |

**前端**（`topology.js`）

- 边密度守卫：边数 > `EDGE_BUDGET = 600` 时首次渲染自动把 `signaling` / `unreachable` 置为隐藏（图例可再次打开），并在警告条追加 `topo.dense` 提示；边数回落到预算内自动恢复。
- 选中隔离：已选设备且边数 > 200 时只绘制与它相关的路径（详情面板仍列全部对端）。
- 拖动增量重算：`S.edgeIndex` 记录 `{path, edge}`，`requestAnimationFrame` 每帧只更新碰到拖动节点的边，不再整层重建。
- 自适应高度：区块去掉 `height: clamp(280px,42vh,540px)`，SVG 只给 `width: 100%` + `viewBox`（不再写死 `height` 属性），由 aspect-ratio 按容器宽度等比出高；`.topo-canvas` 改为 `flex: 1 1 auto`（吃满宽度）+ `max-height: min(760px, max(320px, 72vh))`，小房间贴合内容、大房间内部滚动。3 台设备实测画布 148px（SVG 146px + 边框 2px），不再出现 540px 区块里 190px 图的空白。
- 居中与全屏：`preserveAspectRatio` 改 `xMidYMid meet`，正常模式按容器宽度排版、逐行居中；新增「全屏」按钮（Esc 退出，`body` 锁滚动），进全屏后 `pickLayout()` 在可用宽度内试算 300→boxW、步长 40 的候选排版，取 `min(boxW/lw, boxH/lh)` 最大的那一档，再由 SVG 等比铺满并居中。4 台设备全屏实测：卡片宽 150 → 300（2×），viewBox 556×270 → 380×270，画布 763×854 四周留白各 1px。

**压测数据**（`tools/topology-load.ps1`，64 设备 / 2016 对 / 其中 703 对 LAN 实测、1313 对仅信令）

| 指标 | 数值 |
| --- | --- |
| 注册 64 台耗时 | 1.1 s |
| 快照 REST 首次 / 缓存命中 | 107 ms / 12 ms |
| 快照体积（解压 / gzip） | 607.1 KB / 32.7 KB |
| SSE 首帧（解压 / 线上） | 390.6 KB / 30.3 KB |
| 默认绘制边数 / 全量 | 703（signaling 折叠）/ 2016 |
| 全量 2016 条边一次性构建 | 40.5 ms（opt-in，仅在手动打开隐藏类型时） |
| 选中隔离后边数 | 37 |
| 拓扑无变化时推帧 | 0 帧（PASS） |

**实测**：浏览器打开 64 设备房间，警告条出现「设备较多（2016 对）…」、图例中 signaling 置灰、SVG 仅 703 条 lan 边；点选设备后边数降到 37、详情面板列出全部对端与 RTT；控制台无 error。

### 14.5 仍未做

- SVG/PNG 导出、`tests/FlyScreen.Relay.Tests` 未落地（方案第 13 节第 3、4 项仍待定）。
- `publicKey` 仍未参与鉴权；`roomKey` 身份不可证明按用户要求排除。
- overlay 仍按 provider + CIDR 聚簇，Tailscale 常见的 /32 不会形成「虚拟局域网」成员框（宁缺不误报）。
- 跨簇边折叠未做几何级优化：64 台房间接受「默认折叠 + 选中隔离」，超过 64 台（当前房间上限）未设计。
