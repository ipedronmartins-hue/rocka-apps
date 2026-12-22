// Marginal: the city. A grid of 8 x 8 blocks between roads; every block is made from its own seed, drawn once into a cached tile, and asked
// about only where something touches it.
(function () {
'use strict';
var PITCH = 520, RW = 140, N = 8, BS = PITCH - RW, SW = 20;
G.PITCH = PITCH; G.RW = RW; G.N = N; G.BS = BS; G.SW = SW; G.WORLD = N * PITCH;

var blocks = {}, tiles = {}, tileOrder = [];
var ZONES = {
  down: ['#5b7794', '#4b6a8c', '#6e8199', '#3f5b75'],
  res: ['#b5654a', '#c47a5a', '#a85a44', '#d6d0c2', '#8d98a3'],
  ind: ['#8a9097', '#9aa0a6', '#7b8189']
};
var CARCOL = ['#c0392b', '#2c6fbb', '#e0b020', '#e8e8e8', '#2e8b57', '#7d3c98', '#d35400', '#34495e'];

function split(r, list, x, y, w, h, depth, zone) {
  var gap = 14, canX = w > 150, canY = h > 150;
  if ((!canX && !canY) || (depth > 0 && r() < 0.18) || depth > 2) {
    var z = zone === 'down' ? 70 + r() * 110 : (zone === 'ind' ? 28 + r() * 20 : 24 + r() * 36);
    var cols = ZONES[zone];
    list.push({ x: x, y: y, w: w, h: h, z: z, col: cols[Math.floor(r() * cols.length)], zone: zone, seed: Math.floor(r() * 1e6) });
    return;
  }
  var alongX = canX && (!canY || w >= h);
  var t = 0.38 + r() * 0.24;
  if (alongX) { var w1 = (w - gap) * t; split(r, list, x, y, w1, h, depth + 1, zone); split(r, list, x + w1 + gap, y, w - gap - w1, h, depth + 1, zone); }
  else { var h1 = (h - gap) * t; split(r, list, x, y, w, h1, depth + 1, zone); split(r, list, x, y + h1 + gap, w, h - gap - h1, depth + 1, zone); }
}

function blockAt(i, j) {
  var k = i + ',' + j;
  if (blocks[k]) return blocks[k];
  var r = G.rng(i * 7919 + j * 104729 + 12345), cx = i + 0.5 - N / 2, cy = j + 0.5 - N / 2, d = Math.sqrt(cx * cx + cy * cy);
  var b = { i: i, j: j, rects: [], circles: [], type: 'bldg', zone: d < 1.9 ? 'down' : (((i * 3 + j * 5) % 7 === 0) ? 'ind' : 'res'), signs: [], trees: [] };
  var t = r();
  if (i === 3 && j === 3) b.type = 'park'; else if (t < 0.13) b.type = 'park'; else if (t < 0.21) b.type = 'lot';
  var inner = BS - 2 * SW, k2;
  if (b.type === 'bldg') {
    split(r, b.rects, SW, SW, inner, inner, 0, b.zone);
    for (k2 = 0; k2 < b.rects.length; k2++) {
      var q = b.rects[k2];
      if (b.zone === 'down' && r() < 0.6) b.signs.push({ x: q.x + 8, y: q.y + q.h - 2, w: Math.min(q.w - 16, 70), h: 4, col: ['#00e5ff', '#ff2d95', '#ffe45e', '#7dff6a'][Math.floor(r() * 4)] });
    }
  } else if (b.type === 'park') {
    b.circles.push({ x: BS / 2, y: BS / 2, r: 24 });   // fountain
    var n = 14, a;
    for (a = 0; a < n; a++) {
      var tx = SW + 18 + r() * (inner - 36), ty = SW + 18 + r() * (inner - 36);
      if (G.dist(tx, ty, BS / 2, BS / 2) < 60) continue;
      var tr = 11 + r() * 8; b.circles.push({ x: tx, y: ty, r: tr * 0.55, tree: tr }); b.trees.push({ x: tx, y: ty, r: tr });
    }
  } else {
    // parking lot: rows of parked cars, solid
    var row, col;
    for (row = 0; row < 2; row++) for (col = 0; col < 9; col++) {
      if (r() < 0.35) continue;
      b.rects.push({ x: SW + 14 + col * 34, y: row === 0 ? SW + 20 : SW + inner - 66, w: 24, h: 46, z: 8, parked: true, col: CARCOL[Math.floor(r() * CARCOL.length)], zone: 'lot' });
    }
  }
  blocks[k] = b;
  return b;
}
G.blockAt = blockAt;

// where is this point: the road, a pavement, grass, a lot
G.surfaceAt = function (x, y) {
  var rx = Math.abs(x - Math.round(x / PITCH) * PITCH), ry = Math.abs(y - Math.round(y / PITCH) * PITCH);
  if (rx < RW / 2 || ry < RW / 2) return 'road';
  var bi = Math.floor((x - RW / 2) / PITCH), bj = Math.floor((y - RW / 2) / PITCH);
  if (bi < 0 || bj < 0 || bi >= N || bj >= N) return 'road';
  var b = blockAt(bi, bj), lx = x - (bi * PITCH + RW / 2), ly = y - (bj * PITCH + RW / 2);
  if (lx < SW || ly < SW || lx > BS - SW || ly > BS - SW) return 'walk';
  return b.type === 'park' ? 'grass' : (b.type === 'lot' ? 'lot' : 'walk');
};

// the deepest thing a circle touches: the edge of the city, a building, a tree, a parked car
G.contact = function (x, y, r) {
  var best = null;
  function add(nx, ny, pen, kind) { if (!best || pen > best.pen) best = { nx: nx, ny: ny, pen: pen, kind: kind }; }
  var lo = -RW / 2, hi = N * PITCH + RW / 2;
  if (x - r < lo) add(1, 0, lo - (x - r), 'wall'); if (x + r > hi) add(-1, 0, (x + r) - hi, 'wall');
  if (y - r < lo) add(0, 1, lo - (y - r), 'wall'); if (y + r > hi) add(0, -1, (y + r) - hi, 'wall');
  var i0 = Math.floor((x - r - RW / 2) / PITCH), i1 = Math.floor((x + r - RW / 2) / PITCH), j0 = Math.floor((y - r - RW / 2) / PITCH), j1 = Math.floor((y + r - RW / 2) / PITCH), bi, bj, k;
  for (bi = i0; bi <= i1; bi++) for (bj = j0; bj <= j1; bj++) {
    if (bi < 0 || bj < 0 || bi >= N || bj >= N) continue;
    var b = blockAt(bi, bj), lx = x - (bi * PITCH + RW / 2), ly = y - (bj * PITCH + RW / 2);
    for (k = 0; k < b.rects.length; k++) {
      var q = b.rects[k];
      if (lx + r < q.x || lx - r > q.x + q.w || ly + r < q.y || ly - r > q.y + q.h) continue;
      var cx = G.clamp(lx, q.x, q.x + q.w), cy = G.clamp(ly, q.y, q.y + q.h), dx = lx - cx, dy = ly - cy, d2 = dx * dx + dy * dy;
      if (d2 >= r * r) continue;
      if (d2 > 1e-6) { var d = Math.sqrt(d2); add(dx / d, dy / d, r - d, 'solid'); }
      else {
        var l = lx - q.x, rr = q.x + q.w - lx, t = ly - q.y, bt = q.y + q.h - ly, m = Math.min(l, rr, t, bt);
        if (m === l) add(-1, 0, m + r, 'solid'); else if (m === rr) add(1, 0, m + r, 'solid'); else if (m === t) add(0, -1, m + r, 'solid'); else add(0, 1, m + r, 'solid');
      }
    }
    for (k = 0; k < b.circles.length; k++) {
      var c = b.circles[k], ddx = lx - c.x, ddy = ly - c.y, dd = Math.sqrt(ddx * ddx + ddy * ddy), rad = c.r + r;
      if (dd < rad) { if (dd > 1e-6) add(ddx / dd, ddy / dd, rad - dd, 'solid'); else add(1, 0, rad, 'solid'); }
    }
  }
  return best;
};
G.rayClear = function (x1, y1, x2, y2) {
  var d = G.dist(x1, y1, x2, y2), n = Math.ceil(d / 26), k;
  for (k = 1; k < n; k++) { var t = k / n; if (G.contact(x1 + (x2 - x1) * t, y1 + (y2 - y1) * t, 5)) return false; }
  return true;
};

// ---- the road graph: intersections at (i, j) ----
G.node = function (i, j) { return { x: i * PITCH, y: j * PITCH }; };
G.nearestNode = function (x, y) { return { i: G.clamp(Math.round(x / PITCH), 0, N), j: G.clamp(Math.round(y / PITCH), 0, N) }; };
// one lane's centre line: dir 0 east, 1 south, 2 west, 3 north; line is the road's index (the row for east/west, the column for south/north)
G.laneCoord = function (dir, line, off) {
  var q = RW / 4 * (off === undefined ? 1 : off);
  return dir === 0 ? line * PITCH + q : (dir === 2 ? line * PITCH - q : (dir === 1 ? line * PITCH - q : line * PITCH + q));
};
G.DX = [1, 0, -1, 0]; G.DY = [0, 1, 0, -1];
// the next intersection on a road the car is on, and how far
G.bfsNext = function (from, to) {
  // breadth-first over the grid of intersections: the first step of the shortest way
  if (from.i === to.i && from.j === to.j) return null;
  var seen = {}, queue = [{ i: from.i, j: from.j, first: null }], head = 0, c, d, ni, nj, key;
  seen[from.i + ',' + from.j] = 1;
  while (head < queue.length) {
    c = queue[head++];
    for (d = 0; d < 4; d++) {
      ni = c.i + G.DX[d]; nj = c.j + G.DY[d];
      if (ni < 0 || nj < 0 || ni > N || nj > N) continue;
      key = ni + ',' + nj; if (seen[key]) continue; seen[key] = 1;
      var first = c.first === null ? d : c.first;
      if (ni === to.i && nj === to.j) return first;
      queue.push({ i: ni, j: nj, first: first });
    }
  }
  return null;
};

// ---- lamps ----
G.lamps = function (i, j) {
  var ox = i * PITCH + RW / 2, oy = j * PITCH + RW / 2, out = [], k;
  for (k = 0; k < 3; k++) {
    var p = 65 + k * 130;
    out.push({ x: ox + p, y: oy + 4 }, { x: ox + p, y: oy + BS - 4 }, { x: ox + 4, y: oy + p }, { x: ox + BS - 4, y: oy + p });
  }
  return out;
};

// ---- tile drawing ----
function noiseDots(x, r, w, h, n, base) {
  var k;
  for (k = 0; k < n; k++) { x.fillStyle = r() < 0.5 ? 'rgba(255,255,255,' + (r() * 0.03) + ')' : 'rgba(0,0,0,' + (r() * 0.08) + ')'; x.fillRect(base.x + r() * w, base.y + r() * h, 1 + r() * 3, 1 + r() * 3); }
}

function drawBuilding(x, q, r) {
  var e = Math.min(9, 3 + q.z / 20), sh = Math.min(SW - 4, q.z * 0.28 + 3);
  x.fillStyle = 'rgba(0,0,0,0.30)'; G.rr(x, q.x + sh, q.y + sh, q.w, q.h, 3); x.fill();          // the shadow it throws
  x.fillStyle = G.shade(q.col, -0.38); G.rr(x, q.x + e * 0.6, q.y + e, q.w, q.h, 3); x.fill();      // the wall seen at a slant
  var g = x.createLinearGradient(q.x, q.y, q.x + q.w, q.y + q.h);
  g.addColorStop(0, G.shade(q.col, 0.10)); g.addColorStop(1, G.shade(q.col, -0.08));
  x.fillStyle = g; G.rr(x, q.x, q.y, q.w, q.h, 3); x.fill();
  x.strokeStyle = 'rgba(255,255,255,0.22)'; x.lineWidth = 1; x.beginPath(); x.moveTo(q.x + 3, q.y + 0.5); x.lineTo(q.x + q.w - 3, q.y + 0.5); x.moveTo(q.x + 0.5, q.y + 3); x.lineTo(q.x + 0.5, q.y + q.h - 3); x.stroke();
  x.strokeStyle = 'rgba(0,0,0,0.25)'; x.beginPath(); x.moveTo(q.x + 3, q.y + q.h - 0.5); x.lineTo(q.x + q.w - 3, q.y + q.h - 0.5); x.moveTo(q.x + q.w - 0.5, q.y + 3); x.lineTo(q.x + q.w - 0.5, q.y + q.h - 3); x.stroke();
  var rr = G.rng(q.seed), k, ix = q.x + 8, iy = q.y + 8, iw = q.w - 16, ih = q.h - 16;
  if (q.zone === 'down') {
    // glass tower: a grid of panes, a lighter core, now a helipad now an antenna
    x.strokeStyle = 'rgba(255,255,255,0.13)'; x.lineWidth = 1; x.beginPath();
    for (k = 0; k <= iw; k += 14) { x.moveTo(ix + k, iy); x.lineTo(ix + k, iy + ih); }
    for (k = 0; k <= ih; k += 14) { x.moveTo(ix, iy + k); x.lineTo(ix + iw, iy + k); }
    x.stroke();
    x.fillStyle = 'rgba(255,255,255,0.10)'; G.rr(x, ix + iw * 0.25, iy + ih * 0.25, iw * 0.5, ih * 0.5, 3); x.fill();
    if (rr() < 0.3 && Math.min(iw, ih) > 60) {
      var cx = ix + iw / 2, cy = iy + ih / 2; x.strokeStyle = '#f2f2f2'; x.lineWidth = 3; x.beginPath(); x.arc(cx, cy, 20, 0, 6.3); x.stroke();
      x.fillStyle = '#f2f2f2'; x.font = 'bold 22px sans-serif'; x.textAlign = 'center'; x.fillText('H', cx, cy + 8);
    } else { x.fillStyle = '#c9ced4'; x.fillRect(ix + iw / 2 - 2, iy + ih / 2 - 2, 4, 4); x.fillStyle = '#ff3b30'; x.fillRect(ix + iw / 2 - 1, iy + ih / 2 - 1, 2, 2); }
  } else if (q.zone === 'res') {
    // pitched roof: a lit side and a shaded side along a ridge, with a chimney or an air-conditioning box
    var horiz = q.w >= q.h;
    x.fillStyle = 'rgba(255,255,255,0.10)'; if (horiz) x.fillRect(q.x + 2, q.y + 2, q.w - 4, q.h / 2 - 2); else x.fillRect(q.x + 2, q.y + 2, q.w / 2 - 2, q.h - 4);
    x.fillStyle = 'rgba(0,0,0,0.13)'; if (horiz) x.fillRect(q.x + 2, q.y + q.h / 2, q.w - 4, q.h / 2 - 2); else x.fillRect(q.x + q.w / 2, q.y + 2, q.w / 2 - 2, q.h - 4);
    x.strokeStyle = 'rgba(0,0,0,0.25)'; x.lineWidth = 1.5; x.beginPath(); if (horiz) { x.moveTo(q.x + 3, q.y + q.h / 2); x.lineTo(q.x + q.w - 3, q.y + q.h / 2); } else { x.moveTo(q.x + q.w / 2, q.y + 3); x.lineTo(q.x + q.w / 2, q.y + q.h - 3); } x.stroke();
    x.strokeStyle = 'rgba(0,0,0,0.07)'; x.lineWidth = 1; x.beginPath();
    if (horiz) for (k = 8; k < q.w - 4; k += 9) { x.moveTo(q.x + k, q.y + 3); x.lineTo(q.x + k, q.y + q.h - 3); } else for (k = 8; k < q.h - 4; k += 9) { x.moveTo(q.x + 3, q.y + k); x.lineTo(q.x + q.w - 3, q.y + k); }
    x.stroke();
    x.fillStyle = '#6b4a3a'; x.fillRect(q.x + q.w * (0.2 + rr() * 0.5), q.y + q.h * (0.2 + rr() * 0.5), 9, 9);
    if (rr() < 0.5) { x.fillStyle = '#cfd3d8'; x.fillRect(q.x + q.w - 22, q.y + 8, 14, 10); x.fillStyle = '#9ea3a9'; x.beginPath(); x.arc(q.x + q.w - 15, q.y + 13, 3.5, 0, 6.3); x.fill(); }
  } else {
    // industrial: corrugated metal, vents, a tank, a few containers on the side
    x.strokeStyle = 'rgba(0,0,0,0.10)'; x.lineWidth = 1; x.beginPath(); for (k = 6; k < q.w - 4; k += 7) { x.moveTo(q.x + k, q.y + 3); x.lineTo(q.x + k, q.y + q.h - 3); } x.stroke();
    for (k = 0; k < 3; k++) { var vx = q.x + 14 + rr() * (q.w - 28), vy = q.y + 14 + rr() * (q.h - 28); x.fillStyle = '#5f656c'; x.beginPath(); x.arc(vx, vy, 6, 0, 6.3); x.fill(); x.fillStyle = '#2d3034'; x.beginPath(); x.arc(vx, vy, 3, 0, 6.3); x.fill(); }
    if (q.w > 70) { x.fillStyle = '#d8dce0'; x.beginPath(); x.arc(q.x + q.w - 26, q.y + q.h - 26, 15, 0, 6.3); x.fill(); x.strokeStyle = 'rgba(0,0,0,0.3)'; x.stroke(); }
  }
}

function drawTree(x, t) {
  x.fillStyle = 'rgba(0,0,0,0.28)'; x.beginPath(); x.ellipse(t.x + 6, t.y + 7, t.r, t.r * 0.85, 0, 0, 6.3); x.fill();
  var g = x.createRadialGradient(t.x - t.r * 0.3, t.y - t.r * 0.3, 2, t.x, t.y, t.r);
  g.addColorStop(0, '#5fae4f'); g.addColorStop(0.6, '#2f7a34'); g.addColorStop(1, '#215c2a');
  x.fillStyle = g; x.beginPath(); x.arc(t.x, t.y, t.r, 0, 6.3); x.fill();
  x.fillStyle = 'rgba(255,255,255,0.10)'; x.beginPath(); x.arc(t.x - t.r * 0.35, t.y - t.r * 0.35, t.r * 0.35, 0, 6.3); x.fill();
}

function makeTile(i, j) {
  var TS = 1.4, c = document.createElement('canvas'); c.width = c.height = Math.ceil(PITCH * TS);
  var x = c.getContext('2d'), r = G.rng(i * 31 + j * 17 + 9), k, w = i === N ? RW : PITCH, h = j === N ? RW : PITCH;
  x.scale(TS, TS);
  // asphalt, with a little grain, patches and cracks so it is not a flat fill
  x.fillStyle = '#31343b'; x.fillRect(0, 0, w, h);
  var base = { x: 0, y: 0 }; noiseDots(x, r, w, h, 700, base);
  for (k = 0; k < 14; k++) { x.fillStyle = 'rgba(0,0,0,' + (0.04 + r() * 0.05) + ')'; x.beginPath(); x.ellipse(r() * w, r() * h, 8 + r() * 26, 4 + r() * 12, r() * 3, 0, 6.3); x.fill(); }
  x.strokeStyle = 'rgba(0,0,0,0.25)'; x.lineWidth = 1;
  for (k = 0; k < 6; k++) { var cx0 = r() * w, cy0 = r() * h; x.beginPath(); x.moveTo(cx0, cy0); x.lineTo(cx0 + (r() - 0.5) * 40, cy0 + (r() - 0.5) * 40); x.lineTo(cx0 + (r() - 0.5) * 70, cy0 + (r() - 0.5) * 70); x.stroke(); }
  var markCol = 'rgba(235,235,235,0.75)', zebra = 'rgba(240,240,240,0.82)';
  // horizontal road (east of the intersection)
  if (i < N) {
    x.fillStyle = '#e8b923'; x.fillRect(RW, RW / 2 - 3, PITCH - RW, 2); x.fillRect(RW, RW / 2 + 1, PITCH - RW, 2);
    x.fillStyle = markCol; x.fillRect(RW, 5, PITCH - RW, 2); x.fillRect(RW, RW - 7, PITCH - RW, 2);
    x.fillStyle = zebra; var ys;
    for (ys = 10; ys < RW - 10; ys += 12) { x.fillRect(RW + 6, ys, 14, 7); x.fillRect(PITCH - 20, ys, 14, 7); }
  }
  if (j < N) {
    x.fillStyle = '#e8b923'; x.fillRect(RW / 2 - 3, RW, 2, PITCH - RW); x.fillRect(RW / 2 + 1, RW, 2, PITCH - RW);
    x.fillStyle = markCol; x.fillRect(5, RW, 2, PITCH - RW); x.fillRect(RW - 7, RW, 2, PITCH - RW);
    x.fillStyle = zebra; var xs;
    for (xs = 10; xs < RW - 10; xs += 12) { x.fillRect(xs, RW + 6, 7, 14); x.fillRect(xs, PITCH - 20, 7, 14); }
  }
  if (i < N && j < N) {
    var b = blockAt(i, j), bx = RW, by = RW;
    // pavement
    x.fillStyle = '#a0a2a8'; G.rr(x, bx, by, BS, BS, 16); x.fill();
    x.strokeStyle = 'rgba(0,0,0,0.10)'; x.lineWidth = 1; x.beginPath();
    for (k = 20; k < BS; k += 20) { x.moveTo(bx + k, by); x.lineTo(bx + k, by + BS); x.moveTo(bx, by + k); x.lineTo(bx + BS, by + k); }
    x.stroke();
    x.strokeStyle = '#d0d2d6'; x.lineWidth = 2; G.rr(x, bx + 1, by + 1, BS - 2, BS - 2, 15); x.stroke();
    x.strokeStyle = 'rgba(0,0,0,0.45)'; x.lineWidth = 2; G.rr(x, bx - 1, by - 1, BS + 2, BS + 2, 17); x.stroke();
    x.save(); x.translate(bx, by);
    if (b.type === 'park') {
      var g = x.createLinearGradient(0, 0, BS, BS); g.addColorStop(0, '#4a8c40'); g.addColorStop(1, '#3a7436');
      x.fillStyle = g; G.rr(x, SW, SW, BS - 2 * SW, BS - 2 * SW, 10); x.fill();
      for (k = 0; k < 90; k++) { x.fillStyle = 'rgba(' + (r() < 0.5 ? '255,255,255' : '0,0,0') + ',' + (0.03 + r() * 0.05) + ')'; x.fillRect(SW + r() * (BS - 2 * SW), SW + r() * (BS - 2 * SW), 2, 2 + r() * 3); }
      x.strokeStyle = '#cdbf94'; x.lineWidth = 12; x.lineCap = 'round'; x.beginPath(); x.moveTo(SW + 10, BS / 2); x.lineTo(BS - SW - 10, BS / 2); x.moveTo(BS / 2, SW + 10); x.lineTo(BS / 2, BS - SW - 10); x.stroke(); x.lineCap = 'butt';
      x.strokeStyle = 'rgba(0,0,0,0.12)'; x.lineWidth = 1; x.beginPath(); x.moveTo(SW + 10, BS / 2 + 6); x.lineTo(BS - SW - 10, BS / 2 + 6); x.moveTo(BS / 2 + 6, SW + 10); x.lineTo(BS / 2 + 6, BS - SW - 10); x.stroke();
      x.fillStyle = '#b9bcc2'; x.beginPath(); x.arc(BS / 2, BS / 2, 26, 0, 6.3); x.fill();
      var wg = x.createRadialGradient(BS / 2, BS / 2, 2, BS / 2, BS / 2, 21); wg.addColorStop(0, '#9be2ff'); wg.addColorStop(1, '#2f8fc4');
      x.fillStyle = wg; x.beginPath(); x.arc(BS / 2, BS / 2, 21, 0, 6.3); x.fill();
      x.strokeStyle = 'rgba(255,255,255,0.55)'; x.lineWidth = 1.5; x.beginPath(); x.arc(BS / 2, BS / 2, 9, 0, 6.3); x.stroke(); x.beginPath(); x.arc(BS / 2, BS / 2, 15, 0, 5); x.stroke();
      for (k = 0; k < b.trees.length; k++) drawTree(x, b.trees[k]);
    } else if (b.type === 'lot') {
      x.fillStyle = '#2a2d33'; G.rr(x, SW, SW, BS - 2 * SW, BS - 2 * SW, 8); x.fill();
      x.strokeStyle = 'rgba(255,255,255,0.45)'; x.lineWidth = 2; x.beginPath();
      var row, col;
      for (row = 0; row < 2; row++) for (col = 0; col <= 9; col++) { var lx = SW + 12 + col * 34, ly = row === 0 ? SW + 16 : SW + (BS - 2 * SW) - 70; x.moveTo(lx, ly); x.lineTo(lx, ly + 54); }
      x.stroke();
      for (k = 0; k < b.rects.length; k++) { var pc = b.rects[k]; if (G.drawParked) G.drawParked(x, pc.x + pc.w / 2, pc.y + pc.h / 2, pc.w, pc.h, pc.col); }
    } else {
      for (k = 0; k < b.rects.length; k++) drawBuilding(x, b.rects[k], r);
      for (k = 0; k < b.signs.length; k++) {
        var s = b.signs[k]; x.shadowColor = s.col; x.shadowBlur = 8; x.fillStyle = s.col; x.fillRect(s.x, s.y, s.w, s.h); x.shadowBlur = 0;
      }
    }
    x.restore();
    // lamp heads on the kerb
    var lp = G.lamps(i, j); x.fillStyle = '#e6e2c8';
    for (k = 0; k < lp.length; k++) { x.beginPath(); x.arc(lp[k].x - (i * PITCH - RW / 2), lp[k].y - (j * PITCH - RW / 2), 3, 0, 6.3); x.fill(); }
  }
  // the edge of the city: a barrier along the last road
  x.fillStyle = '#c9ccd2';
  if (i === 0) x.fillRect(0, 0, 5, PITCH); if (j === 0) x.fillRect(0, 0, PITCH, 5);
  if (i === N) x.fillRect(RW - 5, 0, 5, h); if (j === N) x.fillRect(0, RW - 5, w, 5);
  return c;
}

G.tile = function (i, j) {
  var k = i + ',' + j, t = tiles[k];
  if (t) return t;
  t = tiles[k] = makeTile(i, j); tileOrder.push(k);
  if (tileOrder.length > 14) { var old = tileOrder.shift(); delete tiles[old]; }
  return t;
};

// ---- the overview map, drawn once ----
G.buildMini = function () {
  var s = 0.055, size = Math.ceil((N * PITCH + RW) * s), c = document.createElement('canvas'), x, i, j, k;
  c.width = c.height = size; x = c.getContext('2d'); G.miniScale = s; G.mini = c;
  x.fillStyle = '#0d1a2b'; x.fillRect(0, 0, size, size);
  x.translate(RW / 2 * s, RW / 2 * s); x.scale(s, s);
  x.fillStyle = '#2b2f38'; x.fillRect(-RW / 2, -RW / 2, N * PITCH + RW, N * PITCH + RW);
  for (i = 0; i < N; i++) for (j = 0; j < N; j++) {
    var b = blockAt(i, j), ox = i * PITCH + RW / 2, oy = j * PITCH + RW / 2;
    x.fillStyle = b.type === 'park' ? '#2f6b34' : (b.type === 'lot' ? '#3a3e46' : (b.zone === 'down' ? '#4f6f8f' : (b.zone === 'ind' ? '#6c7178' : '#7a6a5e')));
    x.fillRect(ox, oy, BS, BS);
  }
};
})();
