# 拓扑压测用设备种子：注册 N 台模拟设备并保持在线（用于浏览器实测大房间渲染）
# 用法：pwsh -File tools\topology-seed.ps1 [-Edge http://127.0.0.1:18443] [-Count 64] [-Hold 600]
param(
    [string]$Edge = "127.0.0.1:18443",
    [int]$Count = 64,
    [int]$Hold = 600,
    [string]$RoomKey = "topo-dense"
)

$ErrorActionPreference = "Stop"
$wsUrl = "ws://$Edge/ws"

function New-Ws([string]$url) {
    $ws = [System.Net.WebSockets.ClientWebSocket]::new()
    $null = $ws.ConnectAsync([Uri]$url, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
    return $ws
}

function Send-Json($ws, $obj) {
    $json = $obj | ConvertTo-Json -Depth 12 -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($json)
    $null = $ws.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
}

function Receive-Json($ws) {
    $buf = New-Object byte[] 262144
    $ms = [IO.MemoryStream]::new()
    do {
        $res = $ws.ReceiveAsync([ArraySegment[byte]]::new($buf), [Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($res.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) { return $null }
        $ms.Write($buf, 0, $res.Count)
    } while (-not $res.EndOfMessage)
    return ([Text.Encoding]::UTF8.GetString($ms.ToArray()) | ConvertFrom-Json)
}

$lanCount = [int]($Count * 0.6)
$overlayCount = [int]($Count * 0.2)
$devices = @()

for ($i = 0; $i -lt $Count; $i++) {
    $name = "PC-{0:D3}" -f $i
    $devId = "dev-{0:D3}" -f $i
    $hello = @{
        type = "hello"; deviceId = $devId; name = $name; roomKey = $RoomKey
        platform = if ($i % 7 -eq 0) { "android" } else { "windows" }
        tcpPort = 15155
        candidates = @(@{ kind = "lan"; address = "192.168.9.$($i + 10):15155" })
        nics = @()
        lanEpochIds = @()
        roles = @{}
    }
    if ($i -eq 0) {
        $hello.nics = @(@{ kind = "physical"; name = "以太网"; ipv4 = "192.168.9.10"; prefix = 24; mac = "aa-bb-cc-00-00-00" })
        $hello.lanEpochIds = @("epoch-1")
        $hello.roles = @{ relayNode = $true; serviceAddress = $Edge }
    } elseif ($i -lt $lanCount) {
        $hello.nics = @(@{ kind = "physical"; name = "以太网"; ipv4 = "192.168.9.$($i + 10)"; prefix = 24; mac = ("aa-bb-cc-00-01-{0:x2}" -f $i) })
        $hello.lanEpochIds = @("epoch-1")
    } elseif ($i -lt ($lanCount + $overlayCount)) {
        $hello.nics = @(@{ kind = "overlay"; name = "Tailscale"; ipv4 = "100.64.1.$($i)"; prefix = 32; provider = "tailscale"; overlay = $true })
    }
    $devices += @{ name = $name; id = $devId; hello = $hello; ws = $null }
}

for ($i = 0; $i -lt $devices.Count; $i++) {
    $d = $devices[$i]
    $ws = New-Ws $wsUrl
    $d.ws = $ws
    $null = Receive-Json $ws
    Send-Json $ws $d.hello
    $null = Receive-Json $ws
}

# LAN 内互报实测
for ($i = 0; $i -lt $lanCount; $i++) {
    $peers = @()
    for ($j = 0; $j -lt $lanCount; $j++) {
        if ($i -eq $j) { continue }
        $peers += @{ peerName = $devices[$j].name; path = "lan"; host = "192.168.9.$($j + 10)"; state = "ok"; rttMs = (1 + (($i + $j) % 5)) }
    }
    Send-Json $devices[$i].ws @{ type = "topology.report"; topology = @{
            seq = 1; ts = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds(); peers = $peers
        } }
}

Write-Host ("seeded {0} devices (lan={1}, overlay={2}, bare={3}) hold={4}s" -f $Count, $lanCount, $overlayCount, ($Count - $lanCount - $overlayCount), $Hold)
Start-Sleep -Seconds $Hold

foreach ($d in $devices) {
    try { if ($d.ws.State -eq "Open") { $null = $d.ws.CloseAsync([System.Net.WebSockets.WebSocketCloseStatus]::NormalClosure, "bye", [Threading.CancellationToken]::None).GetAwaiter().GetResult() } } catch { }
    try { $d.ws.Dispose() } catch { }
}
