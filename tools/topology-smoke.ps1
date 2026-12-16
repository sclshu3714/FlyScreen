# 中继拓扑冒烟测试：起一个独立端口的 Relay，模拟 3 台设备（A=中继节点、B=同局域网、C=由 A 代注册）
# 断言：hello 携带 nics/lanEpochIds/roles/proxyNode → 服务端聚合出 lan / lan(代持) / relay-node-via-service
# 用法：pwsh -File tools\topology-smoke.ps1 [-KeepRun]
param(
    [switch]$KeepRun
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dll = Join-Path $root "src\FlyScreen.Relay\bin\Debug\net10.0\FlyScreen.Relay.dll"
if (-not (Test-Path $dll)) { throw "先执行 dotnet build src\FlyScreen.Relay" }

$edgePort = 18443
$adminPort = 19080
$work = Join-Path $env:TEMP ("flyscreen-topo-smoke-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $work -Force | Out-Null

$envs = @{
    "Relay__EdgeListen"              = "127.0.0.1:$edgePort"
    "Relay__AdminListen"             = "127.0.0.1:$adminPort"
    "Relay__StunUdpPort"             = "18444"
    "Relay__PeerTcpPort"             = "25155"
    "Relay__DiscoveryUdpPort"        = "25156"
    "Relay__Database__EmbeddedPath"  = (Join-Path $work "relay.db")
    "Logging__LogLevel__Default"     = "Warning"
}
$logFile = Join-Path $work "relay.log"
$proc = Start-Process -FilePath "dotnet" -ArgumentList @($dll) -WorkingDirectory $work `
    -Environment $envs -RedirectStandardOutput $logFile -RedirectStandardError "$logFile.err" `
    -PassThru -WindowStyle Hidden

function Wait-Port([int]$port, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $c = [System.Net.Sockets.TcpClient]::new()
            $c.Connect("127.0.0.1", $port)
            $c.Close()
            return $true
        } catch { Start-Sleep -Milliseconds 250 }
    }
    return $false
}

function New-Ws([string]$url) {
    $ws = [System.Net.WebSockets.ClientWebSocket]::new()
    $null = $ws.ConnectAsync([Uri]$url, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
    return $ws
}

function Send-Json($ws, $obj) {
    $json = $obj | ConvertTo-Json -Depth 12 -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($json)
    $seg = [ArraySegment[byte]]::new($bytes)
    $null = $ws.SendAsync($seg, [System.Net.WebSockets.WebSocketMessageType]::Text, $true, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
}

function Receive-Json($ws) {
    $buf = New-Object byte[] 262144
    $ms = [IO.MemoryStream]::new()
    do {
        $seg = [ArraySegment[byte]]::new($buf)
        $res = $ws.ReceiveAsync($seg, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($res.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) { return $null }
        $ms.Write($buf, 0, $res.Count)
    } while (-not $res.EndOfMessage)
    return ([Text.Encoding]::UTF8.GetString($ms.ToArray()) | ConvertFrom-Json)
}

$wsList = @()
$fail = 0
try {
    if (-not (Wait-Port $adminPort 20)) { throw "管理口未启动，见 $logFile" }
    $base = "http://127.0.0.1:$adminPort"
    $wsUrl = "ws://127.0.0.1:$edgePort/ws"
    $roomKey = "topo-smoke"

    $deviceA = @{
        type = "hello"; deviceId = "dev-a"; name = "PC-A"; roomKey = $roomKey; platform = "windows"; tcpPort = 25155
        candidates = @(@{ kind = "lan"; address = "192.168.1.10:25155" })
        nics = @(@{ kind = "physical"; name = "以太网"; ipv4 = "192.168.1.10"; prefix = 24; mac = "aa-bb-cc-00-00-01" })
        lanEpochIds = @("epoch-1")
        roles = @{ relayNode = $true; serviceAddress = "127.0.0.1:$edgePort" }
    }
    $deviceB = @{
        type = "hello"; deviceId = "dev-b"; name = "PC-B"; roomKey = $roomKey; platform = "windows"; tcpPort = 25155
        candidates = @(@{ kind = "lan"; address = "192.168.1.11:25155" })
        nics = @(@{ kind = "physical"; name = "以太网"; ipv4 = "192.168.1.11"; prefix = 24; mac = "aa-bb-cc-00-00-02" })
        lanEpochIds = @("epoch-1")
    }
    $deviceC = @{
        type = "hello"; deviceId = "dev-c"; name = "Phone-C"; roomKey = $roomKey; platform = "android"; tcpPort = 25155
        nics = @(@{ kind = "overlay"; name = "Tailscale"; ipv4 = "100.64.0.5"; prefix = 32; provider = "tailscale"; overlay = $true })
        proxyNode = @{ deviceId = "dev-a"; name = "PC-A"; serviceAddress = "127.0.0.1:$edgePort" }
        roles = @{ proxiedBy = @{ deviceId = "dev-a"; name = "PC-A"; serviceAddress = "127.0.0.1:$edgePort" } }
    }

    $wsA = New-Ws $wsUrl; $wsList += $wsA
    $welcomeA = Receive-Json $wsA
    Send-Json $wsA $deviceA
    $regA = Receive-Json $wsA
    Write-Host ("welcome.capabilities = " + ($welcomeA.capabilities -join ","))
    Write-Host ("A registered = " + $regA.type)

    $wsB = New-Ws $wsUrl; $wsList += $wsB
    $null = Receive-Json $wsB
    Send-Json $wsB $deviceB
    $regB = Receive-Json $wsB

    $wsC = New-Ws $wsUrl; $wsList += $wsC
    $null = Receive-Json $wsC
    Send-Json $wsC $deviceC
    $regC = Receive-Json $wsC

    # A 实测到 B 走局域网；B 反向实测
    Send-Json $wsA @{ type = "topology.report"; topology = @{
            seq = 1; ts = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            peers = @(@{ peerName = "PC-B"; path = "lan"; host = "192.168.1.11"; state = "ok"; rttMs = 3 })
        } }
    Send-Json $wsB @{ type = "topology.report"; topology = @{
            seq = 1; ts = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            peers = @(@{ peerName = "PC-A"; path = "lan"; host = "192.168.1.10"; state = "ok"; rttMs = 4 })
        } }

    Start-Sleep -Milliseconds 900

    $rooms = Invoke-RestMethod "$base/api/rooms"
    $room = $rooms.rooms | Where-Object { $_.roomNo -eq "PC-A" } | Select-Object -First 1
    if (-not $room) { throw "未找到房间，rooms=" + ($rooms.rooms | ConvertTo-Json -Depth 4) }
    $topo = Invoke-RestMethod "$base/api/rooms/$($room.roomId)/topology"

    Write-Host ("room={0} nodes={1} edges={2} reachable={3}/{4} warnings={5}" -f `
            $topo.roomNo, $topo.nodes.Count, $topo.edges.Count, $topo.reachablePairs, $topo.totalPairs, ($topo.warnings -join ","))

    $byPair = @{}
    foreach ($e in $topo.edges) {
        $a = ($topo.nodes | Where-Object { $_.id -eq $e.from }).name
        $b = ($topo.nodes | Where-Object { $_.id -eq $e.to }).name
        $byPair["$a|$b"] = $e
        Write-Host ("  {0} --{1}({2})--> {3} fwd={4} back={5} via={6} rtt={7}" -f $a, $e.kind, $e.evidence, $b, $e.forward, $e.backward, $e.viaNodeName, $e.rttMs)
    }

    function Assert-Edge([string]$pair, [string]$kind) {
        $e = $byPair[$pair]
        if (-not $e) { Write-Host "FAIL 缺边 $pair" -ForegroundColor Red; $script:fail++; return }
        if ($e.kind -ne $kind) { Write-Host "FAIL $pair 期望 $kind 实际 $($e.kind)" -ForegroundColor Red; $script:fail++; return }
        Write-Host "OK   $pair = $kind" -ForegroundColor Green
    }

    Assert-Edge "PC-A|PC-B" "lan"
    Assert-Edge "PC-A|Phone-C" "lan"
    Assert-Edge "PC-B|Phone-C" "relay-node-via-service"

    # 同设备双连接：B 直连仍在，另一条由 A 代持注册；两条必须并存（不再互相踢）
    $wsDup = New-Ws $wsUrl; $wsList += $wsDup
    $null = Receive-Json $wsDup
    Send-Json $wsDup @{
        type = "hello"; deviceId = "dev-b"; name = "PC-B"; roomKey = $roomKey; platform = "windows"; tcpPort = 25155
        proxyNode = @{ deviceId = "dev-a"; name = "PC-A"; serviceAddress = "127.0.0.1:$edgePort" }
    }
    $null = Receive-Json $wsDup
    Start-Sleep -Milliseconds 800
    if ($wsB.State -ne "Open") { Write-Host "FAIL 直连 B 被代持连接踢掉" -ForegroundColor Red; $fail++ }
    elseif ($wsDup.State -ne "Open") { Write-Host "FAIL 代持连接未保持" -ForegroundColor Red; $fail++ }
    else { Write-Host "OK   直连 + 代持两条连接并存" -ForegroundColor Green }

    $topo2 = Invoke-RestMethod "$base/api/rooms/$($room.roomId)/topology"
    Write-Host ("after-dual: nodes={0} edges={1} warnings={2}" -f $topo2.nodes.Count, $topo2.edges.Count, ($topo2.warnings -join ","))

    if ($fail -eq 0) { Write-Host "SMOKE PASS" -ForegroundColor Green } else { Write-Host "SMOKE FAIL ($fail)" -ForegroundColor Red }
}
finally {
    foreach ($ws in $wsList) {
        try { if ($ws.State -eq "Open") { $null = $ws.CloseAsync([System.Net.WebSockets.WebSocketCloseStatus]::NormalClosure, "bye", [Threading.CancellationToken]::None).GetAwaiter().GetResult() } } catch { }
        try { $ws.Dispose() } catch { }
    }
    if (-not $KeepRun) {
        try { $proc | Stop-Process -Force } catch { }
    } else {
        Write-Host "server pid=$($proc.Id) workdir=$work"
    }
    if ($fail -ne 0 -and (Test-Path $logFile)) {
        Write-Host "--- relay.log ---"
        Get-Content $logFile -Tail 40
        if (Test-Path "$logFile.err") { Get-Content "$logFile.err" -Tail 40 }
    }
}
exit $fail
