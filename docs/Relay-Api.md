# FlyScreen.Relay 服务端 API（ASP.NET Core Web API）

`FlyScreen.Relay` 已按 RESTful Web API 组织：全部 HTTP 资源端点由 **Controller** 承载（`Controllers/Admin`、`Controllers/Edge`），`Program.cs` 只负责宿主装配（Kestrel 双端口、DI、管线、静态资源、WebSocket）。

- 监听口：**边缘口**（默认 `0.0.0.0:8443`，客户端用）与**管理口**（默认 `0.0.0.0:9080`，Web 控制台用）。
- 两个口共用同一管线，用 `[RelayScope(RelayScope.Admin|Edge)]` 过滤器按实际监听端口隔离；跨口访问一律返回 **404**（不暴露资源是否存在）。

## 管理口 `/api`（`RelayScope.Admin`）

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/api/health` | 服务健康与计数（设备/房间/会话/流量） |
| GET | `/api/dashboard` | 看板快照 |
| GET | `/api/dashboard/stream` | SSE 实时看板（注册/离线/会话变化立即推，指标 1s 兜底） |
| GET | `/api/rooms` | 房间列表（不含设备明细） |
| GET | `/api/rooms/{roomId}` | 房间详情（含设备） |
| DELETE | `/api/rooms/{roomId}` | 删除房间 |
| POST | `/api/rooms/batch-delete` | 批量删除房间，体 `{ "ids": [] }` |
| POST | `/api/rooms/clear` | 清空房间 |
| POST | `/api/devices/{deviceId}/kick` | 设备踢下线 |
| DELETE | `/api/devices/{deviceId}` | 删除设备记录 |
| POST | `/api/devices/batch-delete` | 批量删除设备 |
| POST | `/api/sessions/{sessionId}/close` | 关闭会话 |
| POST | `/api/sessions/batch-close` | 批量关闭会话 |
| POST | `/api/sessions/clear` | 关闭全部会话 |
| GET | `/api/signals?limit=100` | 信令摘要列表 |
| GET | `/api/signals/{id}` | 信令详情 |
| POST | `/api/signals/batch-delete` | 批量删除信令 |
| POST | `/api/signals/clear` | 清空信令 |
| GET | `/api/icons` | 控件库图标清单（id/path/中英文名） |

管理页静态资源（`index.html`、`app.js` 等）仍由同一口提供，路径与响应结构未变。

## 边缘口（`RelayScope.Edge`）

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/health` | 存活探测 |
| GET | `/v1/info` | 入口信息（edgeUrl、wsPath、STUN/Peer/发现端口） |
| GET | `/v1/devices?roomKey=...` | 指定房间在线设备（也支持 `X-Room-Key` 头） |
| GET | `/v1/discover` | 全部在线设备（局域网发现） |
| GET（升级） | `/ws` | **信令 WebSocket 通道**；实时双向收发，REST 不适用，作为专用端点保留 |

## 代码结构

```
Program.cs                             宿主装配（Kestrel / DI / 管线 / 静态资源 / WS）
Infrastructure/RelayScope.cs            端口归属 record + [RelayScope] 过滤器
Infrastructure/RelayServiceCollectionExtensions.cs  AddRelayCore() + ParseListen()
Infrastructure/SignalEndpointExtensions.cs          MapSignalWebSocket()
Controllers/Admin/*.cs                 Health/Dashboard/Rooms/Devices/Sessions/Signals/Icons
Controllers/Edge/*.cs                  EdgeInfo(/health,/v1/info) + EdgeDevices(/v1/devices,/v1/discover)
Models/BatchIdsBody.cs                 批量操作请求体
```

## 已验证（本机 18443 边缘 / 19080 管理）

- 管理口全部 GET/POST/DELETE 返回 200，错误分支返回 `404 {"error":"not_found",...}`。
- SSE `/api/dashboard/stream` 正常下发 `event: dashboard` 帧。
- `/ws` WebSocket 握手成功（边缘口），管理口访问 `/ws` 与边缘口访问 `/api/*` 均 404。