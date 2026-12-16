# 大房间压测：64 台设备的拓扑聚合与推送
# 断言/度量：REST 首次耗时与体积、缓存命中耗时、SSE 帧体积、拓扑无变化时不推帧
# 用法：pwsh -File tools\topology-load.ps1 [-Count 64] [-KeepRun]
param(
    [int]$Count = 64,
    [switch]$KeepRun
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dll = Join-Path $root "src\FlyScreen.Relay\bin\Debug\net10.0\FlyScreen.Relay.dll"
if (-not (Test-Path $dll)) { throw "先执行 dotnet build src\FlyScreen.Relay" }

$edgePort = 28443
$adminPort = 29080
$work = Join-Path $env:TEMP ("flyscreen-topo-load-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $work -Force | Out-Null

$envs = @{
    "Relay__EdgeListen"             = "127.0.0.1:$edgePort"
    "Relay__AdminListen"            = "127.0.0.1:$adminPort"
    "Relay__StunUdpPort"            = "28444"
    "Relay__PeerTcpPort"            = "35155"
    "Relay__DiscoveryUdpPort"       = "35156"
    "Relay__Database__EmbeddedPath" = (Join-Path $work "relay.db")
    "Logging__LogLevel__Default"    = "Warning"
}
$logFile = Join-Path $work "relay.log"
$proc = Start-Process -FilePath "dotnet" -ArgumentList @($dll) -WorkingDirectory (Split-Path -Parent $dll) `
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
    $buf = New-Object byte[] 1048576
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
try {
    if (-not (Wait-Port $adminPort 25)) { throw "管理口未启动，见 $logFile" }
    $base = "http://127.0.0.1:$adminPort"
    $wsUrl = "ws://127.0.0.1:$edgePort/ws"
    $roomKey = "topo-load"

    # 拓扑构成：1 台中继节点 + (Count-1) 台同房间设备
    # 前 60% 在同一个物理 LAN（epoch-1），接下来 20% 在同一 overlay（tailscale 100.64/32，各自 /32），其余无 nic（只能靠信令推断）
    $lanCount = [int]($Count * 0.6)
    $overlayCount = [int]($Count * 0.2)
    $devices = @()
    for ($i = 0; $i -lt $Count; $i++) {
        $name = "PC-{0:D3}" -f $i
        $devId = "dev-{0:D3}" -f $i
        $hello = @{
            type = "hello"; deviceId = $devId; name = $name; roomKey = $roomKey
            platform = if ($i % 7 -eq 0) { "android" } else { "windows" }
            tcpPort = 35155
            candidates = @(@{ kind = "lan"; address = "192.168.9.$($i + 10):35155" })
            nics = @()
            lanEpochIds = @()
            roles = @{}
        }
        if ($i -eq 0) {
            $hello.nics = @(@{ kind = "physical"; name = "以太网"; ipv4 = "192.168.9.10"; prefix = 24; mac = "aa-bb-cc-00-00-00" })
            $hello.lanEpochIds = @("epoch-1")
            $hello.roles = @{ relayNode = $true; serviceAddress = "127.0.0.1:$edgePort" }
        } elseif ($i -lt $lanCount) {
            $hello.nics = @(@{ kind = "physical"; name = "以太网"; ipv4 = "192.168.9.$($i + 10)"; prefix = 24; mac = ("aa-bb-cc-00-01-{0:x2}" -f $i) })
            $hello.lanEpochIds = @("epoch-1")
        } elseif ($i -lt ($lanCount + $overlayCount)) {
            $hello.nics = @(@{ kind = "overlay"; name = "Tailscale"; ipv4 = "100.64.1.$($i)"; prefix = 32; provider = "tailscale"; overlay = $true })
        }
        $devices += @{ name = $name; id = $devId; hello = $hello }
    }

    $sw = [Diagnostics.Stopwatch]::StartNew()
    foreach ($d in $devices) {
        $ws = New-Ws $wsUrl
        $wsList += $ws
        $null = Receive-Json $ws
        Send-Json $ws $d.hello
        $null = Receive-Json $ws
    }
    $sw.Stop()
    Write-Host ("register {0} devices: {1} ms" -f $Count, $sw.ElapsedMilliseconds)

    # 只有 LAN 内设备真的互达；报告里带 seq 以便后面做「无变化不推帧」检查
    $wsLan = $wsList[0..($lanCount - 1)]
    for ($i = 0; $i -lt $wsLan.Count; $i++) {
        $peers = @()
        for ($j = 0; $j -lt $wsLan.Count; $j++) {
            if ($i -eq $j) { continue }
            $peers += @{ peerName = $devices[$j].name; path = "lan"; host = "192.168.9.$($j + 10)"; state = "ok"; rttMs = (1 + (($i + $j) % 5)) }
        }
        Send-Json $wsLan[$i] @{ type = "topology.report"; topology = @{
                seq = 1; ts = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                peers = $peers
            } }
    }
    Start-Sleep -Milliseconds 1500

    $rooms = Invoke-RestMethod "$base/api/rooms"
    $room = $rooms.rooms | Where-Object { $_.roomNo -eq "PC-000" } | Select-Object -First 1
    if (-not $room) { throw "未找到房间" }
    $url = "$base/api/rooms/$($room.roomId)/topology"

    $handler = [System.Net.Http.HttpClientHandler]::new()
    $handler.AutomaticDecompression = [System.Net.DecompressionMethods]::GZip -bor [System.Net.DecompressionMethods]::Deflate
    $http = [System.Net.Http.HttpClient]::new($handler)
    $http.Timeout = [TimeSpan]::FromSeconds(60)

    # 不声明解压的客户端：用来量 gzip 后的线上体积
    $rawHandler = [System.Net.Http.HttpClientHandler]::new()
    $rawHandler.AutomaticDecompression = [System.Net.DecompressionMethods]::None
    $rawHttp = [System.Net.Http.HttpClient]::new($rawHandler)
    $rawHttp.Timeout = [TimeSpan]::FromSeconds(60)
    $null = $rawHttp.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Encoding", "gzip")

    function Get-WireBytes([string]$u) {
        $sw3 = [Diagnostics.Stopwatch]::StartNew()
        $resp = $rawHttp.GetAsync($u, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
        $stream = $resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
        $buffer = New-Object byte[] 65536
        $total = 0
        while ($true) {
            $n = $stream.Read($buffer, 0, $buffer.Length)
            if ($n -le 0) { break }
            $total += $n
        }
        $stream.Dispose(); $resp.Dispose()
        $sw3.Stop()
        return @{ bytes = $total; ms = $sw3.ElapsedMilliseconds }
    }

    # 首次（构建快照）与二次（缓存命中）都按「解压后」大小衡量，另测一次 gzip 线上体积
    $sw.Restart()
    $text = $http.GetStringAsync($url).GetAwaiter().GetResult()
    $sw.Stop()
    $first = $sw.ElapsedMilliseconds
    $topo = $text | ConvertFrom-Json
    $kb = [math]::Round([Text.Encoding]::UTF8.GetByteCount($text) / 1024, 1)

    $sw.Restart()
    $null = $http.GetStringAsync($url).GetAwaiter().GetResult()
    $sw.Stop()
    $second = $sw.ElapsedMilliseconds

    $wire = Get-WireBytes $url
    $wireKb = [math]::Round($wire.bytes / 1024, 1)

    Write-Host ("topology: nodes={0} edges={1} reachable={2} payload={3} KB (gzip {4} KB) first={5} ms cached={6} ms" -f `
            $topo.nodes.Count, $topo.edges.Count, $topo.reachablePairs, $kb, $wireKb, $first, $second)

    $kinds = $topo.edges | Group-Object kind | ForEach-Object { "{0}={1}" -f $_.Name, $_.Count }
    Write-Host ("edge kinds: " + ($kinds -join ", "))

    # SSE：首帧体积 + 拓扑无变化时不得再推帧
    $sseHandler = [System.Net.Http.HttpClientHandler]::new()
    $sseHandler.AutomaticDecompression = [System.Net.DecompressionMethods]::GZip -bor [System.Net.DecompressionMethods]::Deflate
    $sse = [System.Net.Http.HttpClient]::new($sseHandler)
    $sse.Timeout = [TimeSpan]::FromSeconds(30)
    $req = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, "$url/stream")
    $resp = $sse.SendAsync($req, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
    $stream = $resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
    $reader = [IO.StreamReader]::new($stream)

    function Read-SseFrame([IO.StreamReader]$r, [int]$timeoutMs) {
        $sb = [Text.StringBuilder]::new()
        $deadline = (Get-Date).AddMilliseconds($timeoutMs)
        $gotData = $false
        while ((Get-Date) -lt $deadline) {
            $task = $r.ReadLineAsync()
            if (-not $task.Wait([math]::Max(50, [int]($deadline - (Get-Date)).TotalMilliseconds))) { return $null }
            $line = $task.Result
            if ($null -eq $line) { return $null }
            if ($line.StartsWith("data:")) { $null = $sb.Append($line.Substring(5).Trim()); $gotData = $true }
            elseif ($line -eq "" -and $gotData) { return $sb.ToString() }
        }
        return $null
    }

    $frame = Read-SseFrame $reader 8000
    if (-not $frame) { Write-Host "FAIL SSE 首帧未收到" -ForegroundColor Red }
    else {
        $frameKb = [math]::Round([Text.Encoding]::UTF8.GetByteCount($frame) / 1024, 1)
        Write-Host ("SSE first frame decoded = {0} KB" -f $frameKb)
    }

    # 另开一条不解压的 SSE 连接，量首帧线上字节（空闲 1.2s 视为首帧结束）
    $rawResp = $rawHttp.SendAsync([System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, "$url/stream"), [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
    $rawStream = $rawResp.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
    $buf2 = New-Object byte[] 65536
    $wireSse = 0
    while ($true) {
        $readTask = $rawStream.ReadAsync($buf2, 0, $buf2.Length)
        if (-not $readTask.Wait(1200)) { break }
        $n = $readTask.Result
        if ($n -le 0) { break }
        $wireSse += $n
    }
    Write-Host ("SSE first frame wire = {0} KB (gzip {1})" -f ([math]::Round($wireSse / 1024, 1)), $(if ($wireSse -lt ($frameKb * 1024 / 2)) { "on" } else { "off" }))
    $rawStream.Dispose(); $rawResp.Dispose()

    # 重发完全相同的报告（只有 seq 递增）：指纹未变，不应推帧
    for ($i = 0; $i -lt $wsLan.Count; $i++) {
        $peers = @()
        for ($j = 0; $j -lt $wsLan.Count; $j++) {
            if ($i -eq $j) { continue }
            $peers += @{ peerName = $devices[$j].name; path = "lan"; host = "192.168.9.$($j + 10)"; state = "ok"; rttMs = (1 + (($i + $j) % 5)) }
        }
        Send-Json $wsLan[$i] @{ type = "topology.report"; topology = @{
                seq = 2; ts = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                peers = $peers
            } }
    }
    $pushed = 0
    $idle = Read-SseFrame $reader 3000
    if ($idle) { $pushed++ }
    Write-Host $(if ($pushed -eq 0) { "OK   拓扑无变化时不推帧（信令抖动不再刷 SSE）" } else { "WARN 拓扑无变化仍推了帧" })

    $reader.Dispose(); $resp.Dispose(); $sse.Dispose()
    if ($pushed -gt 0) { exit 1 }
    Write-Host "LOAD DONE" -ForegroundColor Green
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
}
