namespace FlyScreen.WebGateway;

/// <summary>浏览器播放器静态页。密码只在页面输入，不写入链接。</summary>
public static class BrowserViewAssets
{
    public const string Html = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width,initial-scale=1"/>
<title>玄鸟浏览器投影</title>
<style>
html,body{margin:0;height:100%;background:#111;color:#eee;font-family:Segoe UI,sans-serif}
#gate{max-width:360px;margin:12vh auto;padding:24px;background:#1c1c1c;border-radius:12px}
#gate h1{font-size:20px;margin:0 0 12px}
#gate p{color:#aaa;font-size:13px}
#pwd{width:100%;box-sizing:border-box;padding:10px;margin:12px 0;border-radius:8px;border:1px solid #444;background:#111;color:#eee}
#go{width:100%;padding:10px;border:0;border-radius:8px;background:#2563eb;color:#fff;font-size:15px}
#err{color:#f87171;min-height:1.2em;font-size:13px}
#stage{display:none;position:relative;height:100%;background:#000}
#view{width:100%;height:100%;object-fit:contain;display:block;touch-action:none}
#bar{position:absolute;left:8px;top:8px;background:rgba(0,0,0,.55);padding:4px 8px;border-radius:6px;font-size:12px}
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
  <canvas id="view"></canvas>
  <div id="bar">连接中…</div>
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
const bar = document.getElementById('bar');
const ctx = canvas.getContext('2d');
let token = '';
let ws = null;
let remote = false;
let clipOk = false;
let decoder = null;
let needKey = true;
let audioCtx = null;
let lastNx = 0, lastNy = 0;

function wsUrl(){
  const proto = location.protocol === 'https:' ? 'wss://' : 'ws://';
  let u = proto + location.host + prefix + '/ws?token=' + encodeURIComponent(token);
  if (hostKey) u += (viaSignal ? '&device=' : '&host=') + encodeURIComponent(hostKey);
  return u;
}

async function auth(){
  err.textContent = '';
  const password = document.getElementById('pwd').value;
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

function connect(password){
  ws = new WebSocket(wsUrl());
  ws.binaryType = 'arraybuffer';
  ws.onopen = () => {
    bar.textContent = '已连接，等待画面';
    if (viaSignal) ws.send(JSON.stringify({type:'auth', password: password || ''}));
  };
  ws.onclose = () => { bar.textContent = '已断开'; };
  ws.onmessage = async (ev) => {
    if (typeof ev.data === 'string') { onText(ev.data); return; }
    await onBinary(ev.data);
  };
}

function onText(text){
  let msg; try { msg = JSON.parse(text); } catch { return; }
  if (msg.type === 'hello'){
    remote = !!msg.remoteControl;
    clipOk = !!msg.clipboard;
    bar.textContent = remote ? '可观看 · 可回控' : '仅观看';
  } else if (msg.type === 'clipboard' && clipOk && msg.text){
    navigator.clipboard && navigator.clipboard.writeText(msg.text).catch(()=>{});
  } else if (msg.type === 'bye'){
    bar.textContent = msg.reason || '主机已结束投影';
    try { ws.close(); } catch {}
  } else if ((msg.type === 'auth' || msg.type === 'authResult') && !msg.ok){
    bar.textContent = msg.error || '校验失败';
    stage.style.display = 'none';
    gate.style.display = 'block';
    err.textContent = msg.error || '安全密码不正确';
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

async function onBinary(buf){
  const h = parseHeader(buf);
  if (!h) return;
  if (h.kind === 1){
    const blob = new Blob([h.payload], {type:'image/jpeg'});
    const bmp = await createImageBitmap(blob);
    canvas.width = bmp.width; canvas.height = bmp.height;
    ctx.drawImage(bmp, 0, 0);
    bmp.close();
    bar.textContent = remote ? '可观看 · 可回控' : '仅观看';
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
          frame.close();
        },
        error: () => { needKey = true; ws.send(JSON.stringify({type:'needJpeg'})); }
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
    } catch { needKey = true; }
    return;
  }
  if (h.kind === 3){
    playPcm(h.payload, h.rate || 48000, h.ch || 2);
  }
}

function playPcm(buf, rate, ch){
  if (!audioCtx) audioCtx = new AudioContext({ sampleRate: rate });
  const samples = buf.byteLength / 2 / ch;
  const audio = audioCtx.createBuffer(ch, samples, rate);
  const view = new DataView(buf);
  for (let c=0;c<ch;c++){
    const data = audio.getChannelData(c);
    for (let i=0;i<samples;i++) data[i] = view.getInt16((i*ch+c)*2, true) / 32768;
  }
  const src = audioCtx.createBufferSource();
  src.buffer = audio; src.connect(audioCtx.destination); src.start();
}

function contentPos(ev){
  const r = canvas.getBoundingClientRect();
  const cw = canvas.width || 1, ch = canvas.height || 1;
  const scale = Math.min(r.width / cw, r.height / ch);
  const dw = cw * scale, dh = ch * scale;
  const ox = r.left + (r.width - dw) / 2;
  const oy = r.top + (r.height - dh) / 2;
  const x = (ev.clientX - ox) / dw;
  const y = (ev.clientY - oy) / dh;
  return { nx: Math.min(1, Math.max(0, x)), ny: Math.min(1, Math.max(0, y)) };
}

function sendInput(obj){
  if (!remote || !ws || ws.readyState !== 1) return;
  ws.send(JSON.stringify(Object.assign({type:'input'}, obj)));
}

canvas.addEventListener('pointermove', ev => {
  const p = contentPos(ev); lastNx = p.nx; lastNy = p.ny;
  sendInput({ kind:0, nx:p.nx, ny:p.ny });
});
canvas.addEventListener('pointerdown', ev => {
  canvas.setPointerCapture(ev.pointerId);
  const p = contentPos(ev); lastNx = p.nx; lastNy = p.ny;
  sendInput({ kind:1, nx:p.nx, ny:p.ny, button: ev.button, down:true });
  canvas.focus();
});
canvas.addEventListener('pointerup', ev => {
  const p = contentPos(ev);
  sendInput({ kind:1, nx:p.nx, ny:p.ny, button: ev.button, down:false });
});
canvas.addEventListener('wheel', ev => {
  ev.preventDefault();
  sendInput({ kind:2, nx:lastNx, ny:lastNy, delta: ev.deltaY > 0 ? -120 : 120, horizontal: Math.abs(ev.deltaX) > Math.abs(ev.deltaY) });
}, {passive:false});
canvas.tabIndex = 0;
canvas.addEventListener('keydown', ev => {
  sendInput({ kind:3, virtualKey: ev.keyCode, down:true, text: ev.key.length===1 ? ev.key : null });
  if (ev.key === 'Tab') ev.preventDefault();
});
canvas.addEventListener('keyup', ev => {
  sendInput({ kind:3, virtualKey: ev.keyCode, down:false });
});
canvas.addEventListener('paste', ev => {
  if (!clipOk) return;
  const text = ev.clipboardData && ev.clipboardData.getData('text');
  if (text) ws.send(JSON.stringify({type:'clipboard', text}));
});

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
