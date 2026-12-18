/* 房间网络拓扑视图（原生 SVG，零依赖）。
   数据：GET /api/rooms/{roomId}/topology + SSE /api/rooms/{roomId}/topology/stream
   入口：window.FlyTopo.attach(container, roomId) / window.FlyTopo.destroy() */
(function () {
  "use strict";

  var NS = "http://www.w3.org/2000/svg";
  var CARD_W = 150;
  var CARD_H = 54;
  var GAP_X = 40;
  var GAP_Y = 26;
  var PAD = 18;
  var SERVICE_W = 250;
  var SERVICE_H = 58;
  var SERVICE_TOP = 8;
  var GRID_TOP = SERVICE_TOP + SERVICE_H + 46;
  var KINDS = ["lan", "overlay", "relay-node", "relay-node-via-service", "service", "signaling", "unreachable"];
  var REACHABLE = { "lan": 1, "overlay": 1, "relay-node": 1, "relay-node-via-service": 1, "service": 1 };
  var EDGE_BUDGET = 600;

  var S = null;

  /* ---------- i18n ---------- */

  function lang() {
    var saved = "";
    try { saved = localStorage.getItem("flyrelay.lang") || ""; } catch (e) { /* ignore */ }
    if (saved) return saved;
    var html = (document.documentElement.lang || "").toLowerCase();
    return html.indexOf("zh") === 0 ? "zh" : "en";
  }

  function tt(key, vars) {
    var dicts = window.FLY_TOPO_I18N || {};
    var cur = dicts[lang()] || {};
    var s = cur[key];
    if (s == null) s = (dicts.zh || {})[key];
    if (s == null) s = (dicts.en || {})[key];
    if (s == null) s = key;
    if (vars) {
      Object.keys(vars).forEach(function (k) { s = s.replace("{" + k + "}", String(vars[k])); });
    }
    return s;
  }

  /* ---------- 小工具 ---------- */

  function mk(tag, attrs, parent) {
    var n = document.createElementNS(NS, tag);
    if (attrs) Object.keys(attrs).forEach(function (k) {
      if (attrs[k] != null) n.setAttribute(k, attrs[k]);
    });
    if (parent) parent.appendChild(n);
    return n;
  }

  function txt(parent, x, y, value, cls, anchor) {
    var n = mk("text", { x: x, y: y, "class": cls || "", "text-anchor": anchor || "start" }, parent);
    n.textContent = value == null ? "" : String(value);
    return n;
  }

  function h(tag, cls, html) {
    var n = document.createElement(tag);
    if (cls) n.className = cls;
    if (html != null) n.innerHTML = html;
    return n;
  }

  function esc(s) {
    return String(s == null ? "" : s)
      .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function clip(s, max) {
    s = String(s == null ? "" : s);
    return s.length <= max ? s : s.slice(0, max - 1) + "…";
  }

  function fmtBytes(n) {
    if (n == null) return "—";
    var v = Number(n);
    if (!isFinite(v) || v <= 0) return "0 B";
    var u = ["B", "KB", "MB", "GB", "TB"];
    var i = 0;
    while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
    return (i === 0 ? v.toFixed(0) : v.toFixed(1)) + " " + u[i];
  }

  function offsetKey(roomId) { return "flyrelay.topo.offsets." + roomId; }

  function loadOffsets(roomId) {
    try {
      var raw = localStorage.getItem(offsetKey(roomId));
      return raw ? JSON.parse(raw) : {};
    } catch (e) { return {}; }
  }

  function saveOffsets(roomId, offsets) {
    try { localStorage.setItem(offsetKey(roomId), JSON.stringify(offsets)); } catch (e) { /* ignore */ }
  }

  /* ---------- 外壳 ---------- */

  function ensureShell(host) {
    host.innerHTML = "";
    host.classList.add("topo-block");

    var head = h("div", "topo-head");
    var main = h("div", "topo-head-main");
    main.appendChild(h("h2", "", esc(tt("topo.title"))));
    main.appendChild(h("p", "topo-sub", esc(tt("topo.sub"))));
    head.appendChild(main);

    var actions = h("div", "topo-actions");
    [["refresh", "topo.act.refresh"], ["fit", "topo.act.fit"], ["reset", "topo.act.reset"], ["full", "topo.act.full"]].forEach(function (it) {
      var b = h("button", "ghost", esc(tt(it[1])));
      b.type = "button";
      b.dataset.topoAct = it[0];
      actions.appendChild(b);
    });
    head.appendChild(actions);
    host.appendChild(head);

    var stat = h("div", "topo-stat");
    host.appendChild(stat);

    var legend = h("div", "topo-legend");
    legend.appendChild(h("span", "topo-legend-title", esc(tt("topo.legend"))));
    host.appendChild(legend);

    var body = h("div", "topo-body");
    var canvas = h("div", "topo-canvas");
    body.appendChild(canvas);
    var side = h("aside", "topo-side");
    side.hidden = true;
    body.appendChild(side);
    host.appendChild(body);

    var warn = h("div", "topo-warn");
    warn.hidden = true;
    host.appendChild(warn);

    return { head: head, stat: stat, legend: legend, canvas: canvas, side: side, warn: warn, actions: actions };
  }

  function setMessage(kind, text) {
    if (!S) return;
    var c = S.refs.canvas;
    c.innerHTML = "";
    var box = h("div", "topo-msg " + (kind || ""));
    box.innerHTML = "<span>" + esc(text) + "</span>";
    c.appendChild(box);
  }

  /* ---------- 布局 ---------- */

  function primaryNet(node) {
    if (node.lanNetworkId) return node.lanNetworkId;
    if (node.overlayNetworkIds && node.overlayNetworkIds.length) return node.overlayNetworkIds[0];
    return "~";
  }

  function computeLayout(snap, width, minInner) {
    var nodes = (snap.nodes || []).slice();
    var innerW = Math.max(minInner || 520, width - PAD * 2);
    var cols = Math.max(1, Math.floor((innerW + GAP_X) / (CARD_W + GAP_X)));
    var order = {};
    (snap.networks || []).forEach(function (n, i) { order[n.id] = i; });

    nodes.sort(function (a, b) {
      var pa = primaryNet(a);
      var pb = primaryNet(b);
      if (pa !== pb) {
        var oa = order[pa] == null ? 1e6 : order[pa];
        var ob = order[pb] == null ? 1e6 : order[pb];
        if (oa !== ob) return oa - ob;
        return pa < pb ? -1 : 1;
      }
      return String(a.name).localeCompare(String(b.name), "zh-Hans-CN");
    });

    var base = {};
    nodes.forEach(function (n, i) {
      var r = Math.floor(i / cols);
      var c = i % cols;
      var rowCount = Math.min(cols, nodes.length - r * cols);
      var rowW = rowCount * CARD_W + (rowCount - 1) * GAP_X;
      var x0 = PAD + Math.max(0, (innerW - rowW) / 2);
      base[n.id] = { x: x0 + c * (CARD_W + GAP_X), y: GRID_TOP + r * (CARD_H + GAP_Y) };
    });

    var rows = Math.max(1, Math.ceil(nodes.length / cols));
    var widthOut = Math.max(innerW + PAD * 2, SERVICE_W + PAD * 2);
    var heightOut = GRID_TOP + rows * CARD_H + (rows - 1) * GAP_Y + PAD + 6;
    return { nodes: nodes, base: base, cols: cols, width: widthOut, height: heightOut };
  }

  /** 全屏：在框内挑排版宽度，使 min(boxW/lw, boxH/lh) 最大，等价于「铺满且居中」。 */
  function pickLayout(snap, boxW, boxH) {
    var best = null;
    var max = Math.max(300, boxW);
    for (var lw = 300; lw <= max; lw += 40) {
      var L = computeLayout(snap, lw, 300);
      var s = Math.min(boxW / L.width, boxH / L.height);
      if (!best || s > best.s + 1e-6) best = { L: L, s: s };
    }
    return best ? best.L : computeLayout(snap, max, 300);
  }

  function nodeBadge(node) {
    if (!node.online) return { key: "topo.node.offlineShort", cls: "off" };
    if (node.isProxied) return { key: "topo.node.proxiedShort", cls: "proxied" };
    if (node.isRelayNode) return { key: "topo.node.relayShort", cls: "relay" };
    return null;
  }

  function edgeTitle(edge, byId) {
    var a = byId[edge.from] || { name: edge.from };
    var b = byId[edge.to] || { name: edge.to };
    var parts = [a.name + " ↔ " + b.name, tt("topo.kind." + edge.kind)];
    if (edge.evidence) parts.push(tt("topo.evidence." + edge.evidence));
    if (edge.viaNodeName) parts.push(tt("topo.side.via", { name: edge.viaNodeName }));
    if (edge.rttMs != null) parts.push(tt("topo.side.rtt", { ms: edge.rttMs }));
    if (edge.address) parts.push(tt("topo.side.address", { addr: edge.address }));
    return parts.join(" · ");
  }

  /* ---------- 渲染 ---------- */

  function render() {
    if (!S || !S.snap) return;
    var snap = S.snap;
    if (!(snap.nodes || []).length) {
      setMessage("", tt("topo.empty"));
      drawStat(snap);
      drawLegend(snap);
      drawWarnings(snap);
      return;
    }
    var cw = S.refs.canvas.clientWidth || 900;
    var ch = S.refs.canvas.clientHeight || 0;
    // 全屏时在可用宽度里挑一个「放大倍数最大」的排版宽度，再由 SVG 等比铺满并居中
    var layout = S.full && ch > 80 ? pickLayout(snap, cw, ch) : computeLayout(snap, Math.max(520, cw));

    S.layout = layout;
    S.pos = {};
    layout.nodes.forEach(function (n) {
      var o = (S.offsets[n.id] || { dx: 0, dy: 0 });
      var b = layout.base[n.id];
      S.pos[n.id] = { x: b.x + (o.dx || 0), y: b.y + (o.dy || 0) };
    });
    S.byId = {};
    layout.nodes.forEach(function (n) { S.byId[n.id] = n; });

    var canvas = S.refs.canvas;
    canvas.innerHTML = "";
    var svg = mk("svg", {
      "class": "topo-svg",
      viewBox: "0 0 " + layout.width + " " + layout.height,
      width: "100%",
      "preserveAspectRatio": "xMidYMid meet"
    }, canvas);

    var defs = mk("defs", null, svg);
    ["fwd", "back"].forEach(function (id) {
      var m = mk("marker", {
        id: "topo-arrow-" + id,
        viewBox: "0 0 10 10",
        refX: 9, refY: 5,
        markerWidth: 6, markerHeight: 6,
        orient: "auto-start-reverse"
      }, defs);
      mk("path", { d: "M0,0 L10,5 L0,10 z", fill: "context-stroke" }, m);
    });

    var gNets = mk("g", { "class": "topo-nets" }, svg);
    var gTrunk = mk("g", { "class": "topo-trunk" }, svg);
    var gEdges = mk("g", { "class": "topo-edges" }, svg);
    var gNodes = mk("g", { "class": "topo-nodes" }, svg);

    drawService(svg, layout, gTrunk);
    drawNetworks(gNets, snap, layout);
    S.gEdges = gEdges;
    drawEdges();
    drawNodes(gNodes, snap, layout);
    drawLegend(snap);
    drawWarnings(snap);
    drawStat(snap);
    drawSide();
  }

  function drawStat(snap) {
    if (!S.refs.stat) return;
    S.refs.stat.textContent = tt("topo.stat", {
      online: snap.onlineCount || 0,
      total: snap.totalCount || 0,
      reach: snap.reachablePairs || 0,
      pairs: snap.totalPairs || 0,
      rev: snap.revision || 0
    });
  }

  function drawService(svg, layout, gTrunk) {
    var svc = S.snap.service || {};
    var cx = layout.width / 2;
    var x = cx - SERVICE_W / 2;
    var g = mk("g", { "class": "topo-service" }, svg);
    var rect = mk("rect", {
      x: x, y: SERVICE_TOP, width: SERVICE_W, height: SERVICE_H, rx: 12,
      "class": "topo-service-card"
    }, g);
    var tip = mk("title", null, rect);
    var info = [svc.name || "flyscreen-relay", "edge:" + (svc.edgePort || "—"), "admin:" + (svc.adminPort || "—")];
    if (svc.publicEdgeUrl) info.push(svc.publicEdgeUrl);
    tip.textContent = info.join(" · ");

    txt(g, cx, SERVICE_TOP + 24, tt("topo.service"), "topo-service-title", "middle");
    var sub = (svc.name || "flyscreen-relay") + " · WS :" + (svc.edgePort || "—") + " · STUN :" + (svc.stunPort || "—");
    txt(g, cx, SERVICE_TOP + 43, clip(sub, 46), "topo-service-sub", "middle");

    // 主干：服务 → 设备区，表示所有设备都由该服务注册（数据面不一定经过它）
    var y0 = SERVICE_TOP + SERVICE_H;
    var y1 = GRID_TOP - 12;
    mk("path", {
      d: "M" + cx + "," + y0 + " L" + cx + "," + y1,
      "class": "topo-trunk-line"
    }, gTrunk);
    mk("circle", { cx: cx, cy: y1, r: 3, "class": "topo-trunk-dot" }, gTrunk);
  }

  function drawNetworks(g, snap, layout) {
    var byId = S.byId;
    (snap.networks || []).forEach(function (net) {
      var pts = (net.memberIds || []).map(function (id) { return S.pos[id]; }).filter(Boolean);
      if (pts.length < 2) return;
      var minX = 1e9, minY = 1e9, maxX = -1e9, maxY = -1e9;
      pts.forEach(function (p) {
        minX = Math.min(minX, p.x); minY = Math.min(minY, p.y);
        maxX = Math.max(maxX, p.x + CARD_W); maxY = Math.max(maxY, p.y + CARD_H);
      });
      var isLan = net.kind === "lan";
      var pad = isLan ? 10 : 16;
      var x = minX - pad, y = minY - pad;
      var w = maxX - minX + pad * 2, hh = maxY - minY + pad * 2;

      var rect = mk("rect", {
        x: x, y: y, width: w, height: hh, rx: 14,
        "class": "topo-net " + (isLan ? "lan" : "overlay")
      }, g);
      var tip = mk("title", null, rect);
      tip.textContent = net.label + " · " + tt("topo.evidence." + (net.evidence || "inferred"));

      var label = net.label || (isLan ? "LAN" : "Overlay");
      var labelNode = txt(g, isLan ? x + 2 : x + w - 2, y - 5, clip(label, 34),
        "topo-net-label " + (isLan ? "lan" : "overlay"), isLan ? "start" : "end");
      labelNode.setAttribute("pointer-events", "none");
    });
  }

  /** 从卡片中心朝目标点方向，取卡片边框上的出线点（线不穿卡片）。 */
  function rectExit(p, tx, ty) {
    var cx = p.x + CARD_W / 2, cy = p.y + CARD_H / 2;
    var dx = tx - cx, dy = ty - cy;
    if (dx === 0 && dy === 0) return { x: cx, y: cy };
    var sx = dx === 0 ? Infinity : (CARD_W / 2) / Math.abs(dx);
    var sy = dy === 0 ? Infinity : (CARD_H / 2) / Math.abs(dy);
    var s = Math.min(sx, sy);
    return { x: cx + dx * s, y: cy + dy * s };
  }

  function edgePath(from, to, idx) {
    var c1 = { x: from.x + CARD_W / 2, y: from.y + CARD_H / 2 };
    var c2 = { x: to.x + CARD_W / 2, y: to.y + CARD_H / 2 };
    var a = rectExit(from, c2.x, c2.y);
    var b = rectExit(to, c1.x, c1.y);
    var dx = b.x - a.x, dy = b.y - a.y;
    var len = Math.sqrt(dx * dx + dy * dy) || 1;
    var bend = Math.min(26, 5 + len / 40) * (idx % 2 === 0 ? 1 : -1);
    var mx = (a.x + b.x) / 2 - (dy / len) * bend;
    var my = (a.y + b.y) / 2 + (dx / len) * bend;
    return "M" + a.x + "," + a.y + " Q" + mx + "," + my + " " + b.x + "," + b.y;
  }

  function drawEdges() {
    if (!S || !S.gEdges || !S.snap) return;
    var g = S.gEdges;
    g.innerHTML = "";
    var byId = S.byId;
    var all = S.snap.edges || [];
    // 大房间：选中设备时只画与它相关的边，避免 2000 条 path 互相压线
    var isolate = S.selectedId && all.length > 200;
    var index = [];
    var i = 0;
    all.forEach(function (edge) {
      var a = S.pos[edge.from];
      var b = S.pos[edge.to];
      if (!a || !b) return;
      if (S.hidden[edge.kind]) return;
      if (isolate && edge.from !== S.selectedId && edge.to !== S.selectedId) return;
      var idx = i++;
      var path = mk("path", {
        d: edgePath(a, b, idx),
        "class": "topo-edge " + edge.kind + " d-" + (edge.direction || "none"),
        "marker-end": edge.forward ? "url(#topo-arrow-fwd)" : null,
        "marker-start": edge.backward ? "url(#topo-arrow-back)" : null,
        "data-edge": edge.from + "|" + edge.to
      }, g);
      var tip = mk("title", null, path);
      tip.textContent = edgeTitle(edge, byId);
      if (S.selectedId && (edge.from === S.selectedId || edge.to === S.selectedId)) {
        path.classList.add("hi");
      }
      index.push({ el: path, edge: edge, idx: idx });
    });
    S.edgeIndex = index;
  }

  /** 拖动时只更新与拖动节点相关的边，避免整层重建。 */
  function updateEdgesFor(id) {
    var index = S.edgeIndex || [];
    for (var i = 0; i < index.length; i++) {
      var it = index[i];
      if (it.edge.from !== id && it.edge.to !== id) continue;
      var a = S.pos[it.edge.from];
      var b = S.pos[it.edge.to];
      if (a && b) it.el.setAttribute("d", edgePath(a, b, it.idx));
    }
  }

  function drawNodes(g, snap, layout) {
    layout.nodes.forEach(function (node) {
      var p = S.pos[node.id];
      var cards = mk("g", {
        "class": "topo-node" + (node.online ? "" : " off")
          + (node.isRelayNode ? " relay" : "")
          + (node.isProxied ? " proxied" : "")
          + (S.selectedId === node.id ? " sel" : ""),
        transform: "translate(" + p.x + "," + p.y + ")",
        "data-node": node.id
      }, g);

      var tip = mk("title", null, cards);
      var info = [node.name];
      if (node.platform) info.push(node.platform);
      if (node.addresses && node.addresses.length) info.push(node.addresses.join(", "));
      if (node.tcpPort) info.push(tt("topo.node.port", { port: node.tcpPort }));
      if (node.isRelayNode) info.push(tt("topo.node.relay"));
      if (node.isProxied && node.proxiedByNodeName) info.push(tt("topo.node.proxied", { name: node.proxiedByNodeName }));
      if (!node.hasReport) info.push(tt("topo.node.noReport"));
      tip.textContent = info.join(" · ");

      mk("rect", { x: 0, y: 0, width: CARD_W, height: CARD_H, rx: 10, "class": "topo-card" }, cards);
      if (node.isRelayNode) {
        mk("rect", { x: 0, y: 0, width: 4, height: CARD_H, rx: 2, "class": "topo-card-bar relay" }, cards);
      } else if (node.isProxied) {
        mk("rect", { x: 0, y: 0, width: 4, height: CARD_H, rx: 2, "class": "topo-card-bar proxied" }, cards);
      }
      mk("circle", {
        cx: CARD_W - 12, cy: 13, r: 4,
        "class": "topo-dot " + (node.online ? "on" : "off")
      }, cards);

      txt(cards, 12, 20, clip(node.name, 15), "topo-card-name");
      var meta = [];
      if (node.platform) meta.push(clip(node.platform, 10));
      if (node.tcpPort) meta.push(":" + node.tcpPort);
      txt(cards, 12, 34, clip(meta.join(" "), 24), "topo-card-meta");

      var badge = nodeBadge(node);
      var addr = (node.addresses && node.addresses.length) ? node.addresses[0] : "";
      txt(cards, 12, 47, clip(addr || "—", badge ? 15 : 22), "topo-card-addr");
      if (badge) {
        var b = txt(cards, CARD_W - 10, 47, tt(badge.key), "topo-card-badge " + badge.cls, "end");
        b.setAttribute("pointer-events", "none");
      }
    });
  }

  function drawLegend(snap) {
    if (!S.refs.legend) return;
    var legend = S.refs.legend;
    legend.innerHTML = "";
    legend.appendChild(h("span", "topo-legend-title", esc(tt("topo.legend"))));
    var counts = {};
    (snap.edges || []).forEach(function (e) { counts[e.kind] = (counts[e.kind] || 0) + 1; });
    KINDS.forEach(function (kind) {
      var n = counts[kind] || 0;
      if (!n) return;
      var b = h("button", "topo-legend-item k-" + kind + (S.hidden[kind] ? " off" : ""));
      b.type = "button";
      b.dataset.kind = kind;
      b.innerHTML = "<i class=\"topo-swatch\"></i><span>" + esc(tt("topo.kind." + kind))
        + "</span><em>" + n + "</em>";
      legend.appendChild(b);
    });
  }

  function drawWarnings(snap) {
    var box = S.refs.warn;
    var list = (snap.warnings || []).map(function (w) {
      var idx = w.lastIndexOf(":");
      var key = idx > 0 ? w.slice(0, idx) : w;
      var arg = idx > 0 ? w.slice(idx + 1) : "";
      var text = tt(key, { n: arg });
      return text === key ? "" : text;
    }).filter(Boolean);
    if (S.dense) {
      var denseText = tt("topo.dense", { n: S.densePairs || (snap.edges || []).length });
      if (denseText && denseText !== "topo.dense") list.push(denseText);
    }
    if (!list.length) { box.hidden = true; box.innerHTML = ""; return; }
    box.hidden = false;
    box.innerHTML = list.map(function (s) {
      return "<div class=\"topo-warn-item\">" + esc(s) + "</div>";
    }).join("");
  }

  function networkLabelsOf(node) {
    var out = [];
    (S.snap.networks || []).forEach(function (net) {
      if ((net.memberIds || []).indexOf(node.id) >= 0) out.push(net.label);
    });
    return out;
  }

  function drawSide() {
    var side = S.refs.side;
    if (!S.selectedId || !S.byId || !S.byId[S.selectedId]) {
      side.hidden = true;
      side.innerHTML = "";
      return;
    }
    var node = S.byId[S.selectedId];
    var byId = S.byId;
    var edges = (S.snap.edges || []).filter(function (e) {
      return e.from === node.id || e.to === node.id;
    });

    var rows = edges.map(function (e) {
      var other = byId[e.from === node.id ? e.to : e.from] || { name: "?" };
      var dir = tt("topo.side.direction." + (e.direction || "none"), { from: node.name, to: other.name });
      var bits = [tt("topo.kind." + e.kind), dir];
      if (e.evidence) bits.push(tt("topo.evidence." + e.evidence));
      if (e.viaNodeName) bits.push(tt("topo.side.via", { name: e.viaNodeName }));
      if (e.rttMs != null) bits.push(tt("topo.side.rtt", { ms: e.rttMs }));
      if (e.address) bits.push(tt("topo.side.address", { addr: e.address }));
      if (e.bytes) bits.push(tt("topo.side.bytes", { n: fmtBytes(e.bytes) }));
      return "<li class=\"topo-side-row k-" + esc(e.kind) + "\">"
        + "<div class=\"topo-side-peer\">" + esc(other.name) + "</div>"
        + "<div class=\"topo-side-meta\">" + esc(bits.join(" · ")) + "</div></li>";
    });

    var nets = networkLabelsOf(node);
    side.hidden = false;
    side.innerHTML =
      "<div class=\"topo-side-h\"><strong>" + esc(node.name) + "</strong>"
      + "<button type=\"button\" class=\"ghost\" data-topo-close aria-label=\"" + esc(tt("topo.act.close")) + "\">×</button></div>"
      + "<div class=\"topo-side-sub\">" + esc([node.platform || "", node.online ? "" : tt("topo.node.offline"),
        node.hasReport ? tt("topo.evidence.reported") : tt("topo.node.noReport")].filter(Boolean).join(" · ")) + "</div>"
      + "<div class=\"topo-side-k\">" + esc(tt("topo.side.addresses")) + "</div>"
      + "<div class=\"topo-side-v mono\">" + esc((node.addresses || []).join(", ") || "—") + "</div>"
      + "<div class=\"topo-side-k\">" + esc(tt("topo.side.networks")) + "</div>"
      + "<div class=\"topo-side-v\">" + esc(nets.join(" / ") || "—") + "</div>"
      + "<div class=\"topo-side-k\">" + esc(tt("topo.side.edges")) + "</div>"
      + (rows.length ? "<ul class=\"topo-side-list\">" + rows.join("") + "</ul>"
        : "<div class=\"topo-side-v\">" + esc(tt("topo.side.noEdges")) + "</div>");
  }

  /* ---------- 数据 ---------- */

  function applySnapshot(snap) {
    if (!S) return;
    S.snap = snap;
    applyDensityGuard(snap);
    render();
  }

  /** 大房间守卫：边数超预算时默认只画可达路径，避免上千条「仅信令可达」把图糊死。 */
  function applyDensityGuard(snap) {
    var pairs = (snap.edges || []).length;
    S.dense = pairs > EDGE_BUDGET;
    if (!S.dense) {
      if (S.denseApplied) {
        delete S.hidden.signaling;
        delete S.hidden.unreachable;
        S.denseApplied = false;
      }
      return;
    }
    if (!S.denseApplied) {
      S.hidden.signaling = true;
      S.hidden.unreachable = true;
      S.denseApplied = true;
    }
    S.densePairs = pairs;
  }

  async function load(showLoading) {
    if (!S) return;
    if (showLoading) setMessage("", tt("topo.loading"));
    try {
      var res = await fetch("/api/rooms/" + encodeURIComponent(S.roomId) + "/topology", {
        headers: { "Accept": "application/json" },
        credentials: "same-origin"
      });
      if (res.status === 404) {
        S.snap = null;
        setMessage("error", tt("topo.gone"));
        return;
      }
      if (!res.ok) throw new Error("HTTP " + res.status);
      var snap = await res.json();
      applySnapshot(snap);
    } catch (e) {
      S.snap = null;
      setMessage("error", tt("topo.error", { msg: e.message || String(e) }));
    }
  }

  function openStream() {
    if (!S || S.es) return;
    try {
      S.es = new EventSource("/api/rooms/" + encodeURIComponent(S.roomId) + "/topology/stream");
      S.es.addEventListener("topology", function (ev) {
        try { applySnapshot(JSON.parse(ev.data)); } catch (e) { /* ignore */ }
      });
      S.es.addEventListener("gone", function () {
        if (!S) return;
        S.snap = null;
        setMessage("error", tt("topo.gone"));
        closeStream();
      });
    } catch (e) { /* ignore */ }
  }

  function closeStream() {
    if (S && S.es) {
      try { S.es.close(); } catch (e) { /* ignore */ }
      S.es = null;
    }
  }

  /* ---------- 交互 ---------- */

  function onCanvasClick(ev) {
    if (!S) return;
    if (S.suppressClick) { S.suppressClick = false; return; }
    var close = ev.target.closest("[data-topo-close]");
    if (close) { S.selectedId = null; render(); return; }

    var legendBtn = ev.target.closest(".topo-legend-item");
    if (legendBtn) {
      var kind = legendBtn.dataset.kind;
      if (S.hidden[kind]) delete S.hidden[kind];
      else S.hidden[kind] = true;
      drawLegend(S.snap);
      drawEdges();
      return;
    }

    var nodeEl = ev.target.closest("[data-node]");
    if (nodeEl && S.refs.canvas.contains(nodeEl)) {
      var id = nodeEl.dataset.node;
      S.selectedId = S.selectedId === id ? null : id;
      render();
      return;
    }

    if (ev.target.closest(".topo-svg") && !ev.target.closest("[data-node]")) {
      if (S.selectedId) { S.selectedId = null; render(); }
    }
  }

  function onAction(ev) {
    var btn = ev.target.closest("[data-topo-act]");
    if (!btn || !S) return;
    var act = btn.dataset.topoAct;
    if (act === "refresh") load(true);
    else if (act === "fit") render();
    else if (act === "full") setFull(!S.full);
    else if (act === "reset") {
      S.offsets = {};
      saveOffsets(S.roomId, S.offsets);
      render();
    }
  }

  function setFull(on) {
    if (!S) return;
    S.full = !!on;
    S.host.classList.toggle("topo-fs", S.full);
    document.body.classList.toggle("topo-fs-lock", S.full);
    var btn = S.host.querySelector('[data-topo-act="full"]');
    if (btn) btn.textContent = tt(S.full ? "topo.act.exitFull" : "topo.act.full");
    // 等浏览器应用 topo-fs 的尺寸后再排一次版，否则读到的还是旧画布宽高
    requestAnimationFrame(function () { if (S) render(); });
  }

  function onKeydown(ev) {
    if (!S || !S.full) return;
    if (ev.key === "Escape") {
      ev.preventDefault();
      setFull(false);
    }
  }

  function beginDrag(ev) {
    if (!S || ev.button !== 0) return;
    S.suppressClick = false;
    var nodeEl = ev.target.closest("[data-node]");
    if (!nodeEl) return;
    var id = nodeEl.dataset.node;
    var p = S.pos[id];
    if (!p) return;
    S.drag = { id: id, startX: ev.clientX, startY: ev.clientY, baseX: p.x, baseY: p.y, moved: false, el: nodeEl };
    try { nodeEl.setPointerCapture(ev.pointerId); } catch (e) { /* ignore */ }
  }

  function onDrag(ev) {
    if (!S || !S.drag) return;
    var d = S.drag;
    var scale = 1;
    var svg = S.refs.canvas.querySelector("svg");
    if (svg) {
      var vb = svg.viewBox && svg.viewBox.baseVal;
      if (vb && vb.width > 0 && svg.clientWidth > 0) scale = vb.width / svg.clientWidth;
    }
    var dx = (ev.clientX - d.startX) * scale;
    var dy = (ev.clientY - d.startY) * scale;
    if (!d.moved && Math.abs(dx) + Math.abs(dy) < 3) return;
    d.moved = true;
    var nx = Math.max(4, d.baseX + dx);
    var ny = Math.max(4, d.baseY + dy);
    S.pos[d.id] = { x: nx, y: ny };
    d.el.setAttribute("transform", "translate(" + nx + "," + ny + ")");
    S.refs.canvas.classList.add("dragging");
    scheduleEdgeUpdate(d.id);
    ev.preventDefault();
  }

  /** 一帧最多重算一次边，且只重算碰到拖动节点的那些边。 */
  function scheduleEdgeUpdate(id) {
    S.dirtyEdgeId = id;
    if (S.edgeRaf) return;
    S.edgeRaf = requestAnimationFrame(function () {
      if (!S) return;
      S.edgeRaf = 0;
      var target = S.dirtyEdgeId;
      S.dirtyEdgeId = null;
      if (target) updateEdgesFor(target);
    });
  }

  function endDrag() {
    if (!S || !S.drag) return;
    var d = S.drag;
    S.drag = null;
    S.refs.canvas.classList.remove("dragging");
    if (!d.moved) {
      S.selectedId = S.selectedId === d.id ? null : d.id;
      render();
      return;
    }
    // 拖动结束后浏览器还会补一个 click，别让它把选择状态再切一次
    S.suppressClick = true;
    var base = S.layout && S.layout.base[d.id];
    var p = S.pos[d.id];
    if (base && p) {
      S.offsets[d.id] = { dx: Math.round(p.x - base.x), dy: Math.round(p.y - base.y) };
      saveOffsets(S.roomId, S.offsets);
    }
    if (S.selectedId === d.id) drawSide();
  }

  var resizeTimer = 0;
  function onResize() {
    if (!S) return;
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(function () { render(); }, 180);
  }

  /* ---------- 生命周期 ---------- */

  function destroy() {
    if (!S) return;
    closeStream();
    window.removeEventListener("resize", onResize);
    document.removeEventListener("visibilitychange", onVisibility);
    document.removeEventListener("keydown", onKeydown);
    S.host.classList.remove("topo-fs");
    document.body.classList.remove("topo-fs-lock");
    if (S.edgeRaf) { try { cancelAnimationFrame(S.edgeRaf); } catch (e) { /* ignore */ } }
    S = null;
  }

  function onVisibility() {
    if (!S) return;
    if (document.visibilityState === "hidden") closeStream();
    else openStream();
  }

  function attach(host, roomId) {
    if (!host || !roomId) return;
    if (S && S.host === host && S.roomId === roomId) {
      // 已挂载同一房间：若从未拿到快照（例如 SSE 断流）补一次
      if (!S.snap) load(true);
      return;
    }
    destroy();
    var refs = ensureShell(host);
    S = {
      host: host,
      roomId: roomId,
      snap: null,
      es: null,
      refs: refs,
      hidden: {},
      dense: false,
      denseApplied: false,
      densePairs: 0,
      edgeIndex: [],
      edgeRaf: 0,
      dirtyEdgeId: null,
      offsets: loadOffsets(roomId),
      selectedId: null,
      byId: {},
      pos: {},
      layout: null,
      full: false,
      drag: null
    };
    refs.canvas.addEventListener("click", onCanvasClick);
    refs.legend.addEventListener("click", onCanvasClick);
    refs.actions.addEventListener("click", onAction);
    refs.side.addEventListener("click", onCanvasClick);
    refs.canvas.addEventListener("pointerdown", beginDrag);
    refs.canvas.addEventListener("pointermove", onDrag);
    refs.canvas.addEventListener("pointerup", endDrag);
    refs.canvas.addEventListener("pointercancel", endDrag);
    window.addEventListener("resize", onResize);
    document.addEventListener("visibilitychange", onVisibility);
    document.addEventListener("keydown", onKeydown);
    setMessage("", tt("topo.loading"));
    load(false);
    openStream();
  }

  window.FlyTopo = {
    attach: attach,
    destroy: destroy,
    has: function () { return !!S; },
    roomId: function () { return S ? S.roomId : null; }
  };
})();
