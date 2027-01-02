namespace FlyScreen.WebGateway;

/// <summary>浏览器播放器静态页。密码只在页面输入，不写入链接。</summary>
public static class BrowserViewAssets
{
    public const string Html = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no"/>
<title>玄鸟浏览器投影</title>
<style>
html,body{margin:0;height:100%;background:#111;color:#eee;font-family:Segoe UI,sans-serif;overflow:hidden;touch-action:none}
#gate{max-width:360px;margin:12vh auto;padding:24px;background:#1c1c1c;border-radius:12px}
#gate h1{font-size:20px;margin:0 0 12px}
#gate p{color:#aaa;font-size:13px}
#pwd{width:100%;box-sizing:border-box;padding:10px;margin:12px 0;border-radius:8px;border:1px solid #444;background:#111;color:#eee}
#go{width:100%;padding:10px;border:0;border-radius:8px;background:#2563eb;color:#fff;font-size:15px}
#err{color:#f87171;min-height:1.2em;font-size:13px}
#stage{display:none;position:relative;height:100%;background:#000;overflow:hidden}
#viewport{position:absolute;inset:0;overflow:hidden;background:#000}
#viewport.zoomed{overflow:scroll;scrollbar-width:auto;scrollbar-color:#9ca3af #1a1a1a}
#viewport::-webkit-scrollbar{width:14px;height:14px}
#viewport::-webkit-scrollbar-thumb{background:#9ca3af;border-radius:7px;border:3px solid #1a1a1a}
#viewport::-webkit-scrollbar-track{background:#1a1a1a}
#viewport::-webkit-scrollbar-corner{background:#1a1a1a}
#sizer{position:relative;min-width:100%;min-height:100%}
#view{position:absolute;left:50%;top:50%;transform-origin:center center;display:block;touch-action:none;background:#000}
#ime{position:absolute;left:-9999px;width:1px;height:1px;opacity:0}
#dock{position:absolute;z-index:20;display:flex;align-items:center;gap:4px;padding:4px 6px;background:rgba(26,26,30,.92);border:1px solid rgba(255,255,255,.18);border-radius:10px;user-select:none;touch-action:none}
#dock button,#resetZoom,#sigClose{border:0;background:transparent;color:#e5e7eb;font-size:12px;padding:6px 8px;border-radius:6px;cursor:pointer}
#dock button:hover,#resetZoom:hover{background:#2a2a30}
#grip{cursor:move;color:#c8c8ce;padding:6px 8px;letter-spacing:1px}
#sigBtn .bars{display:inline-flex;align-items:flex-end;gap:2px;height:14px;margin-right:4px;vertical-align:middle}
#sigBtn .bars i{display:block;width:3px;background:#6b7280;border-radius:1px}
#sigBtn .bars i:nth-child(1){height:6px}#sigBtn .bars i:nth-child(2){height:9px}#sigBtn .bars i:nth-child(3){height:13px}
#sigPanel,#smartPanel,#smartSub{position:absolute;z-index:21;display:none;background:#f21a1a1e;background:#1a1a1e;border:1px solid rgba(255,255,255,.18);border-radius:10px;box-shadow:0 8px 24px rgba(0,0,0,.45);color:#e5e7eb}
#sigPanel{width:min(336px,calc(100vw - 16px));padding:0}
#sigHead{display:flex;gap:10px;padding:10px 12px 8px;align-items:flex-start}
#sigHead .icon{width:34px;height:34px;border-radius:17px;background:#2a2a30;display:flex;align-items:flex-end;justify-content:center;gap:2px;padding-bottom:8px}
#sigHead .icon i{display:block;width:3px;background:#22c55e;border-radius:1px}
#sigQuality{font-size:14px;font-weight:600}
#sigChannel{font-size:11px;color:#9ca3af;margin-top:3px}
#sigBody{padding:0 12px 12px}
#sigBody h3{margin:8px 0 4px;font-size:12px}
#sigBody .hint{float:right;font-size:10px;color:#6b7280;font-weight:400}
.row{display:flex;justify-content:space-between;font-size:12px;margin:4px 0;color:#9ca3af}
.row b{color:#e5e7eb;font-weight:600}
#spark{width:100%;height:36px;display:block;margin:2px 0 6px}
.metrics{display:grid;grid-template-columns:1fr 1fr;gap:8px 12px;margin-top:6px}
.metrics span{display:block;font-size:10.5px;color:#6b7280}
.metrics b{display:block;font-size:12px;color:#e5e7eb;margin-top:2px;font-weight:500}
#sigCopy{width:100%;margin-top:12px;height:28px;border:0;border-radius:6px;background:#2a2a30;color:#e5e7eb;cursor:pointer}
#smartPanel,#smartSub{min-width:226px;padding:6px}
.menuLabel{font-size:11px;color:#9ca3af;padding:8px 10px 4px;font-weight:600}
.menuItem{display:flex;justify-content:space-between;align-items:center;padding:8px 10px;border-radius:6px;cursor:pointer;font-size:13px}
.menuItem:hover{background:#2a2a30}
.menuItem.on{font-weight:600}
.menuSplit{height:1px;background:#2a2a30;margin:6px 8px}
#resetZoom{position:absolute;right:12px;bottom:12px;z-index:19;background:rgba(26,26,30,.88);border:1px solid rgba(255,255,255,.18)}
#hint{position:absolute;left:8px;top:8px;background:rgba(0,0,0,.55);padding:4px 8px;border-radius:6px;font-size:12px;z-index:18;pointer-events:none}
#toast{position:absolute;left:50%;bottom:64px;transform:translateX(-50%);background:rgba(0,0,0,.75);padding:6px 10px;border-radius:8px;font-size:12px;display:none;z-index:22}
@media (max-width:720px){
  #sigPanel{left:8px!important;right:8px;bottom:64px;top:auto!important;width:auto}
  #smartPanel,#smartSub{left:8px!important;right:8px;bottom:64px;top:auto!important;min-width:0}
}
</style>
</head>
<body>
<div id="gate">
  <h1>浏览器投影</h1>
  <p>请输入本机安全密码。密码正确后才能观看桌面。</p>
  <input id="pwd" type="password" autocomplete="current-password" placeholder="安全密码"/>
  <button id="go">进入</button>
  <div id="err"></div>
</div>
<div id="stage">
  <div id="viewport">
    <div id="sizer">
      <canvas id="view"></canvas>
    </div>
  </div>
  <input id="ime" autocomplete="off"/>
  <div id="hint">连接中…</div>
  <div id="dock">
    <span id="grip" title="拖动工具条">⠿</span>
    <button id="sigBtn" type="button"><span class="bars"><i></i><i></i><i></i></span>信号</button>
    <button id="smartBtn" type="button">智能</button>
    <button id="zoomOut" type="button">−</button>
    <button id="zoomPct" type="button">100%</button>
    <button id="zoomIn" type="button">+</button>
    <button id="foldBtn" type="button" title="收起">收起</button>
  </div>
  <button id="resetZoom" type="button">1:1</button>
  <div id="sigPanel">
    <div id="sigHead">
      <div class="icon" id="sigIcon"><i style="height:7px"></i><i style="height:11px"></i><i style="height:15px"></i></div>
      <div style="flex:1">
        <div id="sigQuality">正在测量…</div>
        <div id="sigChannel">—</div>
      </div>
      <button id="sigClose" type="button">收起</button>
    </div>
    <div id="sigBody">
      <h3>网络探测 <span class="hint">实时统计当前链路</span></h3>
      <div class="row"><span>速度</span><b id="sigSpeed">—</b></div>
      <canvas id="spark"></canvas>
      <div class="metrics">
        <div><span>延迟</span><b id="sigLatency">—</b></div>
        <div><span>帧率</span><b id="sigFps">—</b></div>
        <div><span>画面</span><b id="sigFrame">—</b></div>
        <div><span>线路</span><b id="sigRoute">—</b></div>
      </div>
      <h3>系统性能 <span class="hint">对方数据由推流端上报</span></h3>
      <div class="row"><span>本地/对方 CPU 占用率</span><b id="sigCpu">— / —</b></div>
      <div class="row"><span>本地/对方 内存占用率</span><b id="sigMem">— / —</b></div>
      <div class="row"><span>本地/对方 GPU 占用率</span><b id="sigGpu">— / —</b></div>
      <button id="sigCopy" type="button">复制信息</button>
    </div>
  </div>
  <div id="smartPanel"></div>
  <div id="smartSub"></div>
  <div id="toast"></div>
</div>
<script>
const params = new URLSearchParams(location.search);
const hostKey = params.get('host') || params.get('device') || '';
const viaSignal = location.pathname.indexOf('/view') === 0;
const prefix = viaSignal ? '/view' : '';
const gate = document.getElementById('gate');
const stage = document.getElementById('stage');
const err = document.getElementById('err');
const canvas = document.getElementById('view');
const viewport = document.getElementById('viewport');
const sizer = document.getElementById('sizer');
const hint = document.getElementById('hint');
const dock = document.getElementById('dock');
const ime = document.getElementById('ime');
const ctx = canvas.getContext('2d');
let token = '';
let lastPassword = '';
let sessionOn = false;
let pingTimer = 0;
let reconnectTimer = 0;
let ws = null;
let remote = false;
let clipOk = false;
let decoder = null;
let needKey = true;
let audioCtx = null;
let audioNext = 0;
let lastNx = 0, lastNy = 0;
let viewScale = 1;
let panDrag = null;
let fitW = 0, fitH = 0;
let frameW = 0, frameH = 0, codecName = '';
let hostState = {};
let sendStats = { kbps:0, fps:0, width:0, height:0, codec:'' };
let latencyMs = 0, latencyEma = 0, skew = Number.MIN_SAFE_INTEGER;
let localFrames = 0, localBytes = 0, localTick = performance.now();
let localFps = 0, localKbps = 0;
const speedHist = [];
let pointers = new Map();
let pinch = null;
let dragDock = null;
let controlling = false;

function wsUrl(){
  const proto = location.protocol === 'https:' ? 'wss://' : 'ws://';
  let u = proto + location.host + prefix + '/ws?token=' + encodeURIComponent(token);
  if (hostKey) u += (viaSignal ? '&device=' : '&host=') + encodeURIComponent(hostKey);
  return u;
}

async function auth(){
  err.textContent = '';
  ensureAudio();
  const password = document.getElementById('pwd').value;
  lastPassword = password;
  if (viaSignal){
    gate.style.display = 'none';
    stage.style.display = 'block';
    connect(password);
    return;
  }
  const body = { password, host: hostKey };
  try {
    const res = await fetch(prefix + '/auth', { method:'POST', headers:{'Content-Type':'application/json'}, body: JSON.stringify(body) });
    const data = await res.json();
    if (!data.ok){ err.textContent = data.error || '安全密码不正确'; return; }
    token = data.token;
    gate.style.display = 'none';
    stage.style.display = 'block';
    connect();
  } catch {
    err.textContent = '无法连接投影主机，请确认地址可访问且投影仍在进行';
  }
}

function stopPing(){
  if (pingTimer){ clearInterval(pingTimer); pingTimer = 0; }
}

function startPing(){
  stopPing();
  pingTimer = setInterval(() => {
    if (ws && ws.readyState === 1) ws.send(JSON.stringify({type:'ping'}));
  }, 30000);
}

async function refreshLanToken(){
  if (viaSignal || !lastPassword) return true;
  const body = { password: lastPassword, host: hostKey };
  const res = await fetch(prefix + '/auth', { method:'POST', headers:{'Content-Type':'application/json'}, body: JSON.stringify(body) });
  const data = await res.json();
  if (!data.ok) return false;
  token = data.token;
  return true;
}

function scheduleReconnect(){
  if (reconnectTimer) return;
  hint.textContent = '连接断开，正在重连…';
  reconnectTimer = setTimeout(async () => {
    reconnectTimer = 0;
    if (!sessionOn) return;
    try {
      if (!viaSignal){
        const ok = await refreshLanToken();
        if (!ok){ sessionOn = false; hint.textContent = '已断开'; return; }
      }
      connect(lastPassword);
    } catch {
      scheduleReconnect();
    }
  }, 1500);
}

function connect(password){
  if (password) lastPassword = password;
  sessionOn = true;
  needKey = true;
  audioNext = 0;
  if (reconnectTimer){ clearTimeout(reconnectTimer); reconnectTimer = 0; }
  stopPing();
  ws = new WebSocket(wsUrl());
  ws.binaryType = 'arraybuffer';
  ws.onopen = () => {
    hint.textContent = '已连接，等待画面';
    placeDock();
    if (viaSignal) ws.send(JSON.stringify({type:'auth', password: lastPassword || ''}));
    startPing();
  };
  ws.onclose = () => {
    stopPing();
    if (sessionOn) scheduleReconnect();
    else hint.textContent = '已断开';
  };
  ws.onmessage = (ev) => {
    if (typeof ev.data === 'string') { onText(ev.data); return; }
    enqueueBinary(ev.data);
  };
}

let pendingJpeg = null;
let jpegBusy = false;
function enqueueBinary(buf){
  const h = parseHeader(buf);
  if (h && h.kind === 1){
    pendingJpeg = buf;
    pumpJpeg();
    return;
  }
  onBinary(buf);
}
async function pumpJpeg(){
  if (jpegBusy) return;
  jpegBusy = true;
  try {
    while (pendingJpeg){
      const buf = pendingJpeg;
      pendingJpeg = null;
      await onBinary(buf);
    }
  } finally {
    jpegBusy = false;
    if (pendingJpeg) pumpJpeg();
  }
}

function onText(text){
  let msg; try { msg = JSON.parse(text); } catch { return; }
  if (msg.type === 'pong') return;
  if (msg.type === 'hello'){
    remote = !!msg.remoteControl;
    clipOk = !!msg.clipboard;
    refreshHint();
  } else if (msg.type === 'state'){
    hostState = msg;
    if (typeof msg.remoteControl === 'boolean') remote = !!msg.remoteControl;
    refreshHint();
    refreshSignal();
    if (document.getElementById('smartPanel').style.display === 'block') renderSmart();
  } else if (msg.type === 'stats'){
    sendStats = msg;
    refreshSignal();
  } else if (msg.type === 'settingsAck' && !msg.ok){
    toast(msg.error || '设置未生效');
  } else if (msg.type === 'clipboard' && clipOk && msg.text){
    navigator.clipboard && navigator.clipboard.writeText(msg.text).catch(()=>{});
  } else if (msg.type === 'bye'){
    sessionOn = false;
    hint.textContent = msg.reason || '主机已结束投影';
    try { ws.close(); } catch {}
  } else if ((msg.type === 'auth' || msg.type === 'authResult') && !msg.ok){
    sessionOn = false;
    hint.textContent = msg.error || '校验失败';
    stage.style.display = 'none';
    gate.style.display = 'block';
    err.textContent = msg.error || '安全密码不正确';
  } else if ((msg.type === 'auth' || msg.type === 'authResult') && msg.ok && msg.token){
    token = msg.token;
  }
}

function parseHeader(buf){
  const v = new DataView(buf);
  if (buf.byteLength < 24) return null;
  const mag = String.fromCharCode(v.getUint8(0),v.getUint8(1),v.getUint8(2),v.getUint8(3));
  if (mag !== 'FSV1') return null;
  return {
    kind: v.getUint8(4),
    key: (v.getUint8(5) & 1) !== 0,
    w: v.getUint16(6, true),
    h: v.getUint16(8, true),
    rate: v.getInt32(10, true),
    ch: v.getUint8(14),
    ts: Number(v.getBigInt64(16, true)),
    payload: buf.slice(24)
  };
}

function codecFromSps(bytes){
  const u8 = new Uint8Array(bytes);
  for (let i=0;i<u8.length-5;i++){
    let sc = 0;
    if (u8[i]===0 && u8[i+1]===0 && u8[i+2]===1) sc = 3;
    else if (u8[i]===0 && u8[i+1]===0 && u8[i+2]===0 && u8[i+3]===1) sc = 4;
    if (!sc) continue;
    const nal = u8[i+sc] & 31;
    if (nal === 7 && i+sc+3 < u8.length){
      const p = u8[i+sc+1].toString(16).padStart(2,'0');
      const c = u8[i+sc+2].toString(16).padStart(2,'0');
      const l = u8[i+sc+3].toString(16).padStart(2,'0');
      return 'avc1.' + p + c + l;
    }
    i += sc;
  }
  return 'avc1.42E01E';
}

function noteFrame(bytes, w, h, codec, ts){
  frameW = w; frameH = h; codecName = codec;
  localFrames++; localBytes += bytes;
  const now = performance.now();
  if (now - localTick >= 500){
    const dt = now - localTick;
    localFps = localFrames * 1000 / dt;
    localKbps = localBytes * 8 / dt;
    localFrames = 0; localBytes = 0; localTick = now;
    speedHist.push(localKbps);
    if (speedHist.length > 40) speedHist.shift();
  }
  noteLatency(ts);
  layoutCanvas();
  refreshHint();
  refreshSignal();
}

function noteLatency(ts){
  if (!ts) return;
  const now = Date.now();
  const raw = now - ts;
  if (raw < -120000 || raw > 120000) return;
  if (skew === Number.MIN_SAFE_INTEGER || raw < skew) skew = raw;
  else if (raw - skew > 30000) skew += (raw - skew) / 8;
  let one = raw - skew;
  if (one < 0) one = 0;
  if (one > 15000) return;
  if (one === 0) one = 1;
  latencyEma = latencyEma <= 0 ? one : latencyEma * 0.65 + one * 0.35;
  latencyMs = Math.round(latencyEma);
}

async function onBinary(buf){
  const h = parseHeader(buf);
  if (!h) return;
  if (h.kind === 1){
    const blob = new Blob([h.payload], {type:'image/jpeg'});
    const bmp = await createImageBitmap(blob);
    canvas.width = bmp.width; canvas.height = bmp.height;
    ctx.drawImage(bmp, 0, 0);
    bmp.close();
    noteFrame(buf.byteLength, bmp.width, bmp.height, 'JPEG', h.ts);
    return;
  }
  if (h.kind === 2){
    if (!window.VideoDecoder){
      ws.send(JSON.stringify({type:'needJpeg'}));
      return;
    }
    if (!decoder){
      decoder = new VideoDecoder({
        output: (frame) => {
          canvas.width = frame.displayWidth; canvas.height = frame.displayHeight;
          ctx.drawImage(frame, 0, 0);
          noteFrame(0, frame.displayWidth, frame.displayHeight, 'H264', h.ts);
          frame.close();
        },
        error: () => { needKey = true; }
      });
    }
    if (decoder.state === 'unconfigured'){
      try {
        decoder.configure({ codec: codecFromSps(h.payload), optimizeForLatency: true });
      } catch {
        ws.send(JSON.stringify({type:'needJpeg'}));
        return;
      }
    }
    if (needKey && !h.key) return;
    needKey = false;
    try {
      decoder.decode(new EncodedVideoChunk({ type: h.key ? 'key' : 'delta', timestamp: performance.now()*1000, data: h.payload }));
      localBytes += buf.byteLength;
    } catch { needKey = true; }
    return;
  }
  if (h.kind === 3){
    playPcm(h.payload, h.rate || 48000, h.ch || 2);
  }
}

function ensureAudio(){
  if (!audioCtx) audioCtx = new (window.AudioContext || window.webkitAudioContext)();
  if (audioCtx.state === 'suspended') audioCtx.resume().catch(()=>{});
  return audioCtx;
}

function playPcm(buf, rate, ch){
  rate = rate || 48000;
  ch = ch || 2;
  if (!buf || buf.byteLength < ch * 2) return;
  const ctx = ensureAudio();
  const samples = Math.floor(buf.byteLength / 2 / ch);
  if (samples <= 0) return;
  const audio = ctx.createBuffer(ch, samples, rate);
  const view = new DataView(buf);
  for (let c=0;c<ch;c++){
    const data = audio.getChannelData(c);
    for (let i=0;i<samples;i++) data[i] = view.getInt16((i*ch+c)*2, true) / 32768;
  }
  const now = ctx.currentTime;
  if (audioNext < now + 0.02) audioNext = now + 0.06;
  const src = ctx.createBufferSource();
  src.buffer = audio;
  src.connect(ctx.destination);
  src.start(audioNext);
  audioNext += audio.duration;
}

function layoutCanvas(){
  const sw = viewport.clientWidth || stage.clientWidth || 1;
  const sh = viewport.clientHeight || stage.clientHeight || 1;
  const cw = canvas.width || 1, ch = canvas.height || 1;
  const fit = Math.min(sw / cw, sh / ch);
  fitW = cw * fit; fitH = ch * fit;
  canvas.style.width = fitW + 'px';
  canvas.style.height = fitH + 'px';
  applyView();
}

function applyView(){
  const zoomed = viewScale > 1.001;
  viewport.classList.toggle('zoomed', zoomed);
  const sw = viewport.clientWidth || 1, sh = viewport.clientHeight || 1;
  sizer.style.width = Math.max(sw, fitW * viewScale) + 'px';
  sizer.style.height = Math.max(sh, fitH * viewScale) + 'px';
  canvas.style.transform = 'translate(-50%,-50%) scale(' + viewScale + ')';
  document.getElementById('zoomPct').textContent = Math.round(viewScale * 100) + '%';
  if (!zoomed){ viewport.scrollLeft = 0; viewport.scrollTop = 0; }
}

function canvasAnchor(cx, cy){
  const r = canvas.getBoundingClientRect();
  return {
    nx: (cx - r.left) / Math.max(1, r.width),
    ny: (cy - r.top) / Math.max(1, r.height)
  };
}

function keepAnchor(nx, ny, cx, cy){
  const r = canvas.getBoundingClientRect();
  viewport.scrollLeft += r.left + nx * r.width - cx;
  viewport.scrollTop += r.top + ny * r.height - cy;
}

function setScale(next, cx, cy){
  const rect = viewport.getBoundingClientRect();
  const ax = cx != null ? cx : rect.left + rect.width / 2;
  const ay = cy != null ? cy : rect.top + rect.height / 2;
  const anchor = canvasAnchor(ax, ay);
  viewScale = Math.min(5, Math.max(1, next));
  applyView();
  if (viewScale > 1.001) keepAnchor(anchor.nx, anchor.ny, ax, ay);
}

function resetZoom(){
  viewScale = 1;
  applyView();
}

function onScrollbar(ev){
  return ev.target === viewport && (ev.offsetX >= viewport.clientWidth || ev.offsetY >= viewport.clientHeight);
}

function contentPos(ev){
  const r = canvas.getBoundingClientRect();
  const x = (ev.clientX - r.left) / Math.max(1, r.width);
  const y = (ev.clientY - r.top) / Math.max(1, r.height);
  return { nx: Math.min(1, Math.max(0, x)), ny: Math.min(1, Math.max(0, y)), inside: x >= 0 && x <= 1 && y >= 0 && y <= 1 };
}

function sendInput(obj){
  if (!remote || !ws || ws.readyState !== 1) return;
  ws.send(JSON.stringify(Object.assign({type:'input'}, obj)));
}

function sendSettings(payload){
  if (!ws || ws.readyState !== 1) return;
  ws.send(JSON.stringify(Object.assign({type:'settings'}, payload)));
}

function refreshHint(){
  if (!remote) hint.textContent = viewScale > 1 ? '仅观看 · 滚动条或拖动查看放大区域' : '仅观看 · 可缩放';
  else hint.textContent = viewScale > 1 ? '远程控制 · 用滚动条查看放大区域' : '单指远程控制 · 双指缩放/平移';
}

function qualityOf(ms){
  if (!ms) return { text:'正在测量…', color:'#9CA3AF', bars:0 };
  if (ms < 100) return { text:'画面流畅', color:'#22C55E', bars:3 };
  if (ms < 250) return { text:'画面一般', color:'#EAB308', bars:2 };
  if (ms < 500) return { text:'画面偏慢', color:'#F59E0B', bars:2 };
  return { text:'画面卡顿', color:'#EF4444', bars:1 };
}

function speedText(kbps){
  if (!kbps || kbps <= 0) return '0 KB/s';
  if (kbps < 8000) return Math.round(kbps / 8) + ' KB/s';
  return (kbps / 8 / 1024).toFixed(1) + ' MB/s';
}

function pct(v){ return (v == null || v < 0) ? '—' : Math.round(v) + '%'; }

function refreshSignal(){
  const q = qualityOf(latencyMs);
  document.getElementById('sigQuality').textContent = q.text;
  document.getElementById('sigQuality').style.color = q.color;
  const bars = document.querySelectorAll('#sigBtn .bars i, #sigIcon i');
  bars.forEach((el, i) => { el.style.background = (i % 3) < q.bars ? q.color : '#4b5563'; });
  const host = hostState.hostName || '主机';
  const route = (viaSignal || hostKey) ? '中继' : '直连';
  document.getElementById('sigChannel').textContent = '本机 → ' + host;
  document.getElementById('sigSpeed').textContent = speedText(localKbps || sendStats.kbps || 0);
  document.getElementById('sigLatency').textContent = latencyMs ? latencyMs + ' ms' : '—';
  const fps = localFps || sendStats.fps || 0;
  const target = hostState.fps || 0;
  document.getElementById('sigFps').textContent = Math.round(fps) + ' fps' + (target ? ' / 目标 ' + target + ' fps' : '');
  const w = frameW || sendStats.width || 0, h = frameH || sendStats.height || 0;
  document.getElementById('sigFrame').textContent = w ? (w + 'x' + h + ' · ' + (codecName || sendStats.codec || '—')) : '—';
  document.getElementById('sigRoute').textContent = route;
  document.getElementById('sigCpu').textContent = '— / ' + pct(hostState.cpuPercent);
  document.getElementById('sigMem').textContent = '— / ' + pct(hostState.memPercent);
  document.getElementById('sigGpu').textContent = '— / ' + pct(hostState.gpuPercent);
  drawSpark();
}

function drawSpark(){
  const c = document.getElementById('spark');
  const g = c.getContext('2d');
  const w = c.clientWidth || 300, h = 36;
  c.width = w; c.height = h;
  g.clearRect(0,0,w,h);
  if (!speedHist.length) return;
  const max = Math.max(2000, ...speedHist);
  g.strokeStyle = '#22C55E'; g.lineWidth = 1.6; g.beginPath();
  speedHist.forEach((v,i) => {
    const x = speedHist.length === 1 ? 0 : i * w / (speedHist.length - 1);
    const y = h - (v / max) * (h - 4) - 2;
    if (i === 0) g.moveTo(x,y); else g.lineTo(x,y);
  });
  g.stroke();
}

function toast(text){
  const el = document.getElementById('toast');
  el.textContent = text; el.style.display = 'block';
  clearTimeout(toast._t); toast._t = setTimeout(() => el.style.display = 'none', 2200);
}

function hideMenus(){
  document.getElementById('sigPanel').style.display = 'none';
  document.getElementById('smartPanel').style.display = 'none';
  document.getElementById('smartSub').style.display = 'none';
}

function placeNearDock(el){
  const r = dock.getBoundingClientRect();
  const sw = stage.clientWidth, sh = stage.clientHeight;
  el.style.display = 'block';
  const ew = el.offsetWidth || 240, eh = el.offsetHeight || 200;
  let left = r.left, top = r.top - eh - 8;
  if (top < 8) top = r.bottom + 8;
  left = Math.min(Math.max(8, left), Math.max(8, sw - ew - 8));
  top = Math.min(Math.max(8, top), Math.max(8, sh - eh - 8));
  el.style.left = left + 'px';
  el.style.top = top + 'px';
}

function jpegLabel(q){
  return ({100:'高画质',95:'清晰',0:'原画',70:'标准',45:'流畅'})[q] || String(q);
}

function renderSmart(){
  const p = document.getElementById('smartPanel');
  const res = (hostState.preferredWidth && hostState.preferredHeight)
    ? ('分辨率 · ' + hostState.preferredWidth + '×' + hostState.preferredHeight) : '分辨率';
  const fps = hostState.fps ? ('帧率 · ' + hostState.fps + ' 帧') : '帧率';
  const qty = '画质 · ' + jpegLabel(hostState.jpegQuality ?? 70);
  p.innerHTML = '';
  p.appendChild(label('画面选项'));
  p.appendChild(item(res, true, () => openSub('resolution')));
  p.appendChild(item(fps, true, () => openSub('fps')));
  p.appendChild(item(qty, true, () => openSub('quality')));
  p.appendChild(split());
  p.appendChild(label('功能选项'));
  p.appendChild(toggle('同步声音', !!hostState.audioSync, hostState.audioSyncAllowed || hostState.audioSync, () =>
    sendSettings({ flags:16, audioSync: !hostState.audioSync })));
  p.appendChild(toggle('远程控制', !!hostState.remoteControl, hostState.remoteControlAllowed || hostState.remoteControl, () =>
    sendSettings({ flags:32, remoteControl: !hostState.remoteControl })));
  p.appendChild(toggle('隐私屏保', !!hostState.privacyHostShield, true, () =>
    sendSettings({ flags:64, privacyHostShield: !hostState.privacyHostShield })));
  p.appendChild(toggle('去除黑边', !!hostState.cropBlackBars, true, () =>
    sendSettings({ flags:8, cropBlackBars: !hostState.cropBlackBars })));
  placeNearDock(p);
}

function label(t){ const d = document.createElement('div'); d.className = 'menuLabel'; d.textContent = t; return d; }
function split(){ const d = document.createElement('div'); d.className = 'menuSplit'; return d; }
function item(text, sub, click){
  const d = document.createElement('div'); d.className = 'menuItem';
  d.innerHTML = '<span>' + text + '</span><span>' + (sub ? '▸' : '') + '</span>';
  d.onclick = (e) => { e.stopPropagation(); click(); };
  return d;
}
function toggle(text, on, allowed, click){
  const d = document.createElement('div'); d.className = 'menuItem' + (on ? ' on' : '');
  d.innerHTML = '<span>' + (on ? '✓ ' : '') + text + '</span><span>' + (on ? '开' : '关') + '</span>';
  d.onclick = (e) => {
    e.stopPropagation();
    if (!allowed && !on){ toast('需要在被投电脑上先授权' + text); return; }
    click(); hideMenus();
  };
  return d;
}

function openSub(kind){
  const sub = document.getElementById('smartSub');
  sub.innerHTML = '';
  if (kind === 'resolution'){
    (hostState.resolutions || []).forEach(r => {
      const on = hostState.preferredWidth === r.w && hostState.preferredHeight === r.h;
      sub.appendChild(item((on ? '✓ ' : '') + r.w + '×' + r.h, false, () => {
        sendSettings({ flags:1, preferredWidth:r.w, preferredHeight:r.h }); hideMenus();
      }));
    });
  } else if (kind === 'fps'){
    (hostState.frameRates || []).forEach(f => {
      const on = hostState.fps === f;
      sub.appendChild(item((on ? '✓ ' : '') + f + ' 帧' + (f === 60 ? '（推荐）' : ''), false, () => {
        sendSettings({ flags:2, fps:f }); hideMenus();
      }));
    });
  } else {
    (hostState.qualities || [100,95,0,70,45]).forEach(q => {
      const on = (hostState.jpegQuality ?? 70) === q;
      sub.appendChild(item((on ? '✓ ' : '') + jpegLabel(q), false, () => {
        sendSettings({ flags:4, jpegQuality:q }); hideMenus();
      }));
    });
  }
  placeNearDock(sub);
}

function placeDock(){
  let x = 0, y = 0;
  try {
    const saved = JSON.parse(localStorage.getItem('fsBrowserDock') || '');
    if (saved && typeof saved.x === 'number'){ x = saved.x; y = saved.y; }
  } catch {}
  if (!x && !y){
    x = Math.max(8, (stage.clientWidth - dock.offsetWidth) / 2);
    y = Math.max(8, stage.clientHeight - dock.offsetHeight - 16);
  }
  moveDock(x, y);
}

function moveDock(x, y){
  const maxX = Math.max(8, stage.clientWidth - dock.offsetWidth - 8);
  const maxY = Math.max(8, stage.clientHeight - dock.offsetHeight - 8);
  x = Math.min(maxX, Math.max(8, x));
  y = Math.min(maxY, Math.max(8, y));
  dock.style.left = x + 'px';
  dock.style.top = y + 'px';
  try { localStorage.setItem('fsBrowserDock', JSON.stringify({x,y})); } catch {}
}

function overlayHit(ev){
  const t = ev.target;
  return t.closest && (t.closest('#dock') || t.closest('#sigPanel') || t.closest('#smartPanel') || t.closest('#smartSub') || t.closest('#resetZoom'));
}

viewport.addEventListener('pointerdown', ev => {
  if (overlayHit(ev) || onScrollbar(ev)) return;
  viewport.setPointerCapture(ev.pointerId);
  pointers.set(ev.pointerId, { x: ev.clientX, y: ev.clientY });
  if (pointers.size === 2){
    if (controlling){
      sendInput({ kind:1, nx:lastNx, ny:lastNy, button:0, down:false });
      controlling = false;
    }
    panDrag = null;
    const pts = [...pointers.values()];
    pinch = { dist: Math.hypot(pts[0].x-pts[1].x, pts[0].y-pts[1].y), scale: viewScale, cx:(pts[0].x+pts[1].x)/2, cy:(pts[0].y+pts[1].y)/2 };
    return;
  }
  if (pointers.size === 1){
    const p = contentPos(ev); lastNx = p.nx; lastNy = p.ny;
    if (remote && p.inside){
      controlling = true;
      sendInput({ kind:1, nx:p.nx, ny:p.ny, button: ev.pointerType === 'mouse' ? ev.button : 0, down:true });
    } else if (!remote && viewScale > 1.001){
      panDrag = { x: ev.clientX, y: ev.clientY, sl: viewport.scrollLeft, st: viewport.scrollTop };
    }
    canvas.focus();
    if (ev.pointerType !== 'mouse') ime.focus();
  }
});
viewport.addEventListener('pointermove', ev => {
  if (!pointers.has(ev.pointerId)) return;
  pointers.set(ev.pointerId, { x: ev.clientX, y: ev.clientY });
  if (pointers.size >= 2 && pinch){
    const pts = [...pointers.values()];
    const dist = Math.hypot(pts[0].x-pts[1].x, pts[0].y-pts[1].y);
    const cx = (pts[0].x+pts[1].x)/2, cy = (pts[0].y+pts[1].y)/2;
    if (pinch.dist > 0) setScale(pinch.scale * (dist / pinch.dist), pinch.cx, pinch.cy);
    viewport.scrollLeft -= cx - pinch.cx;
    viewport.scrollTop -= cy - pinch.cy;
    pinch.cx = cx; pinch.cy = cy;
    return;
  }
  if (panDrag && pointers.size <= 1){
    viewport.scrollLeft = panDrag.sl - (ev.clientX - panDrag.x);
    viewport.scrollTop = panDrag.st - (ev.clientY - panDrag.y);
    return;
  }
  if (pointers.size <= 1){
    const p = contentPos(ev); lastNx = p.nx; lastNy = p.ny;
    if (p.inside) sendInput({ kind:0, nx:p.nx, ny:p.ny });
  }
});
function endPointer(ev){
  if (!pointers.has(ev.pointerId)) return;
  pointers.delete(ev.pointerId);
  if (pointers.size < 2) pinch = null;
  if (pointers.size === 0) panDrag = null;
  if (controlling && pointers.size === 0){
    const p = contentPos(ev);
    sendInput({ kind:1, nx:p.nx, ny:p.ny, button: ev.pointerType === 'mouse' ? ev.button : 0, down:false });
    controlling = false;
  }
}
viewport.addEventListener('pointerup', endPointer);
viewport.addEventListener('pointercancel', endPointer);
viewport.addEventListener('wheel', ev => {
  if (overlayHit(ev)) return;
  if (ev.ctrlKey || ev.metaKey){
    ev.preventDefault();
    setScale(viewScale * (ev.deltaY > 0 ? 0.9 : 1.1), ev.clientX, ev.clientY);
    return;
  }
  if (viewScale > 1.001 && !remote){
    ev.preventDefault();
    viewport.scrollLeft += ev.deltaX;
    viewport.scrollTop += ev.deltaY;
    return;
  }
  ev.preventDefault();
  sendInput({ kind:2, nx:lastNx, ny:lastNy, delta: ev.deltaY > 0 ? -120 : 120, horizontal: Math.abs(ev.deltaX) > Math.abs(ev.deltaY) });
}, {passive:false});
viewport.addEventListener('contextmenu', ev => ev.preventDefault());
canvas.tabIndex = 0;
function onKey(ev, down){
  if (overlayHit(ev) || document.activeElement === ime && ev.key.length !== 1 && ev.key !== 'Backspace' && ev.key !== 'Enter') {
    if (document.activeElement !== ime && document.activeElement !== canvas) return;
  }
  sendInput({ kind:3, virtualKey: ev.keyCode, down, text: down && ev.key.length===1 ? ev.key : null });
  if (ev.key === 'Tab') ev.preventDefault();
}
canvas.addEventListener('keydown', ev => onKey(ev, true));
canvas.addEventListener('keyup', ev => onKey(ev, false));
ime.addEventListener('keydown', ev => onKey(ev, true));
ime.addEventListener('keyup', ev => onKey(ev, false));
canvas.addEventListener('paste', ev => {
  if (!clipOk) return;
  const text = ev.clipboardData && ev.clipboardData.getData('text');
  if (text) ws.send(JSON.stringify({type:'clipboard', text}));
});

document.getElementById('grip').addEventListener('pointerdown', ev => {
  ev.preventDefault(); ev.stopPropagation();
  dragDock = { x: ev.clientX, y: ev.clientY, l: dock.offsetLeft, t: dock.offsetTop };
  dock.setPointerCapture(ev.pointerId);
});
dock.addEventListener('pointermove', ev => {
  if (!dragDock) return;
  moveDock(dragDock.l + ev.clientX - dragDock.x, dragDock.t + ev.clientY - dragDock.y);
});
dock.addEventListener('pointerup', () => { dragDock = null; });
document.getElementById('sigBtn').onclick = (e) => {
  e.stopPropagation();
  const p = document.getElementById('sigPanel');
  const open = p.style.display === 'block';
  hideMenus();
  if (!open){ refreshSignal(); placeNearDock(p); }
};
document.getElementById('sigClose').onclick = hideMenus;
document.getElementById('smartBtn').onclick = (e) => {
  e.stopPropagation();
  const p = document.getElementById('smartPanel');
  const open = p.style.display === 'block';
  hideMenus();
  if (!open) renderSmart();
};
document.getElementById('zoomIn').onclick = () => setScale(viewScale + 0.25);
document.getElementById('zoomOut').onclick = () => setScale(viewScale - 0.25);
document.getElementById('zoomPct').onclick = resetZoom;
document.getElementById('resetZoom').onclick = resetZoom;
document.getElementById('foldBtn').onclick = () => {
  const extra = dock.querySelectorAll('button');
  const hide = extra[0].style.display !== 'none';
  extra.forEach(b => b.style.display = hide ? 'none' : '');
  document.getElementById('foldBtn').style.display = '';
  document.getElementById('foldBtn').textContent = hide ? '展开' : '收起';
  hideMenus();
};
document.getElementById('sigCopy').onclick = async () => {
  const text = [
    '玄鸟投影链路信息',
    '质量：' + document.getElementById('sigQuality').textContent,
    '通道：' + document.getElementById('sigChannel').textContent,
    '延迟：' + document.getElementById('sigLatency').textContent,
    '速率：' + document.getElementById('sigSpeed').textContent,
    '帧率：' + document.getElementById('sigFps').textContent,
    '画面：' + document.getElementById('sigFrame').textContent,
    '线路：' + document.getElementById('sigRoute').textContent,
    '对方 CPU/内存/GPU：' + pct(hostState.cpuPercent) + ' / ' + pct(hostState.memPercent) + ' / ' + pct(hostState.gpuPercent)
  ].join('\n');
  try { await navigator.clipboard.writeText(text); toast('已复制信息'); } catch { toast('复制失败'); }
};
stage.addEventListener('pointerdown', ev => { if (!overlayHit(ev)) hideMenus(); }, true);
window.addEventListener('resize', () => { layoutCanvas(); placeDock(); });

document.getElementById('go').onclick = () => auth().catch(e => err.textContent = e.message);
document.getElementById('pwd').addEventListener('keydown', e => { if (e.key==='Enter') auth().catch(ex => err.textContent = ex.message); });
</script>
</body>
</html>
""";

    public const string SignalingIndexHtml = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width,initial-scale=1"/>
<title>玄鸟浏览器投影</title>
<style>
body{font-family:Segoe UI,sans-serif;background:#111;color:#eee;margin:40px}
a{color:#93c5fd}
li{margin:8px 0}
</style>
</head>
<body>
<h1>浏览器投影</h1>
<p>选择已开启浏览器投影的主机。打开后仍须输入该主机的安全密码。</p>
<ul id="list"></ul>
<script>
async function load(){
  const res = await fetch('/view/hosts');
  const data = await res.json();
  const ul = document.getElementById('list');
  ul.innerHTML = '';
  (data.hosts || []).forEach(h => {
    const li = document.createElement('li');
    const a = document.createElement('a');
    a.href = '/view?device=' + encodeURIComponent(h.deviceId);
    a.textContent = (h.name || h.deviceId);
    li.appendChild(a);
    ul.appendChild(li);
  });
  if (!ul.children.length) ul.textContent = '当前没有开启浏览器投影的主机。';
}
load();
</script>
</body>
</html>
""";
}
