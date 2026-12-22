// Marginal: cars. Arcade physics (a bicycle model that slides when the handbrake is on), the shapes of the cars, the traffic that follows
// lanes, the police that follow the player, the pedestrians, and the smoke and sparks.
(function () {
'use strict';
var PITCH = G.PITCH, RW = G.RW, N = G.N, DX = G.DX, DY = G.DY;
var TYPES = {
  gt:     { len: 46, wid: 22, max: 450, acc: 400, grip: 8.5, steer: 0.62, mass: 1.0, hp: 100, kind: 'gt' },
  sedan:  { len: 46, wid: 22, max: 215, acc: 210, grip: 8, steer: 0.6, mass: 1.0, hp: 80, kind: 'sedan' },
  taxi:   { len: 46, wid: 22, max: 230, acc: 220, grip: 8, steer: 0.6, mass: 1.0, hp: 80, kind: 'taxi' },
  van:    { len: 54, wid: 24, max: 190, acc: 170, grip: 7, steer: 0.5, mass: 1.5, hp: 110, kind: 'van' },
  truck:  { len: 74, wid: 27, max: 160, acc: 130, grip: 6.5, steer: 0.42, mass: 2.6, hp: 160, kind: 'truck' },
  cop:    { len: 46, wid: 22, max: 400, acc: 360, grip: 8.5, steer: 0.62, mass: 1.05, hp: 90, kind: 'cop' },
  runner: { len: 46, wid: 22, max: 360, acc: 320, grip: 8, steer: 0.6, mass: 1.0, hp: 130, kind: 'runner' }
};
var CIV = ['#c0392b', '#2c6fbb', '#e8e8e8', '#2e8b57', '#7d3c98', '#d35400', '#34495e', '#8e9aa6', '#b8860b'];
G.TYPES = TYPES;

G.cars = [];       // every car but the player: traffic, police, the mission's cars
G.parts = [];      // smoke, sparks
G.skids = [];      // marks on the road
G.peds = [];

G.newCar = function (type, x, y, a, col) {
  var T = TYPES[type];
  return { T: T, type: type, x: x, y: y, a: a, vx: 0, vy: 0, w: 0, steerIn: 0, gas: 0, brake: 0, hand: 0, hp: T.hp, dead: false, deadT: 0, speed: 0,
    col: col || (type === 'taxi' ? '#f1c40f' : (type === 'van' ? '#e8e8e8' : (type === 'truck' ? '#2c6fbb' : (type === 'cop' ? '#1b1f27' : (type === 'gt' ? '#c8202b' : (type === 'runner' ? '#16181d' : G.pick(CIV))))))),
    surf: 'road', steerVis: 0, braking: false, ai: null, isPlayer: false, slip: 0, flash: Math.random() * 6, lastHit: 0, smokeT: 0, stuck: 0 };
};

// ---- particles and marks ----
G.smoke = function (x, y, big) {
  if (G.parts.length > 160) return;
  G.parts.push({ x: x, y: y, vx: G.rand(-14, 14), vy: G.rand(-14, 14), life: 0, max: G.rand(0.8, 1.5), r: G.rand(3, 6) * (big ? 1.6 : 1), type: 's', col: big ? '70,70,75' : '210,210,210' });
};
G.spark = function (x, y, nx, ny) {
  var k;
  for (k = 0; k < 5; k++) { var a = Math.atan2(ny, nx) + G.rand(-1.2, 1.2), s = G.rand(60, 200); G.parts.push({ x: x, y: y, vx: Math.cos(a) * s, vy: Math.sin(a) * s, life: 0, max: G.rand(0.15, 0.4), r: 1.5, type: 'k', col: '255,200,80' }); }
};
G.fire = function (x, y) {
  if (G.parts.length > 160) return;
  G.parts.push({ x: x + G.rand(-4, 4), y: y + G.rand(-4, 4), vx: G.rand(-10, 10), vy: G.rand(-30, -10), life: 0, max: G.rand(0.3, 0.6), r: G.rand(3, 6), type: 'f', col: '255,140,30' });
};
G.skidMark = function (x, y, px, py) {
  G.skids.push({ x: x, y: y, px: px, py: py, age: 0 });
  if (G.skids.length > 420) G.skids.shift();
};

// ---- physics ----
function hurt(c, amount, loud) {
  if (c.dead || amount <= 0) return;
  c.hp -= amount * (c.isPlayer ? (G.armor || 1) : 1);
  if (c.hp <= 0) { c.hp = 0; c.dead = true; c.deadT = 0; c.gas = 0; c.brake = 0; if (G.onCarDead) G.onCarDead(c); }
}
G.hurt = hurt;

G.stepCar = function (c, dt) {
  var T = c.T, fx = Math.cos(c.a), fy = Math.sin(c.a), rx = -fy, ry = fx, k;
  if (c.dead) { c.gas = 0; c.steerIn = 0; c.hand = 0; c.brake = 0.4; c.deadT += dt; }
  var vF = c.vx * fx + c.vy * fy, vL = c.vx * rx + c.vy * ry, sp = Math.abs(vF);
  var surf = G.surfaceAt(c.x, c.y); c.surf = surf;
  var gripMul = 1, dragMul = 1;
  if (surf === 'grass') { gripMul = 0.55; dragMul = 3.4; } else if (surf === 'walk' || surf === 'lot') { gripMul = 0.9; dragMul = 1.4; }
  var accel = T.acc * (c.boost || 1);
  if (c.gas > 0) vF += accel * c.gas * (1 - Math.max(0, vF) / (T.max * (c.boost || 1))) * dt * (vF < -5 ? 2.5 : 1);
  c.braking = false;
  if (c.brake > 0) {
    if (vF > 10) { vF -= T.acc * 2.1 * c.brake * dt; c.braking = true; }
    else { vF -= T.acc * 0.55 * c.brake * dt; if (vF < -T.max * 0.32) vF = -T.max * 0.32; if (vF < -4) c.reversing = true; }
  } else c.reversing = false;
  vF -= vF * 0.32 * dragMul * dt;
  if (c.gas === 0 && c.brake === 0) vF -= Math.sign(vF) * Math.min(sp, 26 * dt);
  var sf = Math.min(1, sp / T.max), maxSt = T.steer * (1 - 0.62 * sf), st = c.steerIn * maxSt;
  c.steerVis += (st - c.steerVis) * Math.min(1, dt * 12);
  var yaw = vF / 34 * Math.tan(st) * (c.hand ? 1.55 : 1);
  var grip = T.grip * gripMul * (c.hand ? 0.13 : 1);
  vL *= Math.exp(-grip * dt);
  if (c.hand) vF -= vF * 0.55 * dt;
  c.slip = Math.abs(vL);
  c.vx = fx * vF + rx * vL; c.vy = fy * vF + ry * vL;
  c.a += (yaw + c.w) * dt; c.w *= Math.exp(-4.5 * dt);
  c.x += c.vx * dt; c.y += c.vy * dt;
  c.speed = Math.sqrt(c.vx * c.vx + c.vy * c.vy);
  c.fwdSpeed = vF;

  // tyre marks and smoke when the car slides
  if ((c.slip > 52 || (c.hand && sp > 120)) && surf !== 'grass') {
    var nfx = Math.cos(c.a), nfy = Math.sin(c.a), nrx = -nfy, nry = nfx;
    var b1x = c.x - nfx * 15 + nrx * 9, b1y = c.y - nfy * 15 + nry * 9, b2x = c.x - nfx * 15 - nrx * 9, b2y = c.y - nfy * 15 - nry * 9;
    if (c.lastSk) { G.skidMark(b1x, b1y, c.lastSk[0], c.lastSk[1]); G.skidMark(b2x, b2y, c.lastSk[2], c.lastSk[3]); }
    c.lastSk = [b1x, b1y, b2x, b2y];
    if (Math.random() < 0.5) G.smoke(c.x - nfx * 15, c.y - nfy * 15, false);
    c.sliding = true;
  } else { c.lastSk = null; c.sliding = false; }
  if (surf === 'grass' && sp > 80 && Math.random() < 0.3) G.smoke(c.x, c.y, false);
  // damage shows: smoke from the bonnet, then fire
  if (c.hp < c.T.hp * 0.4 || c.dead) {
    c.smokeT -= dt;
    if (c.smokeT <= 0) { c.smokeT = c.hp < c.T.hp * 0.18 || c.dead ? 0.05 : 0.14; G.smoke(c.x + fx * 14, c.y + fy * 14, true); if (c.hp < c.T.hp * 0.18 || c.dead) G.fire(c.x + fx * 12, c.y + fy * 12); }
  }
};

// the world pushes back
G.collideWorld = function (c) {
  var T = c.T, r = T.wid / 2 + 1.5, offs = [-(T.len / 2 - r), 0, T.len / 2 - r], k, it, hit = false;
  for (it = 0; it < 2; it++) for (k = 0; k < 3; k++) {
    var fx = Math.cos(c.a), fy = Math.sin(c.a), ox = fx * offs[k], oy = fy * offs[k];
    var pc = G.contact(c.x + ox, c.y + oy, r);
    if (!pc) continue;
    c.x += pc.nx * pc.pen; c.y += pc.ny * pc.pen;
    var vn = c.vx * pc.nx + c.vy * pc.ny;
    if (vn < 0) {
      var J = -(1.25) * vn; c.vx += pc.nx * J; c.vy += pc.ny * J;
      c.vx *= 0.96; c.vy *= 0.96;
      c.w += (ox * pc.ny * J - oy * pc.nx * J) * 0.010;
      var impact = -vn;
      if (impact > 90) {
        hurt(c, (impact - 90) * 0.07 / T.mass * (c.isPlayer ? 1 : 0.8));
        G.spark(c.x + ox, c.y + oy, pc.nx, pc.ny);
        if (G.shake !== undefined) G.shake = Math.max(G.shake, Math.min(1, impact / 300) * (c.isPlayer ? 1 : 0.4));
        if (c.isPlayer && G.audio) G.audio.crash(Math.min(1, impact / 280));
        c.lastHit = G.t; if (G.onWorldHit) G.onWorldHit(c, impact);
      }
      hit = true;
    }
  }
  return hit;
};

// two cars
G.collideCars = function (a, b) {
  var dx = b.x - a.x, dy = b.y - a.y;
  if (dx * dx + dy * dy > 3400) return;
  var ra = a.T.wid / 2 + 1.5, rb = b.T.wid / 2 + 1.5, i, j, best = null;
  var afx = Math.cos(a.a), afy = Math.sin(a.a), bfx = Math.cos(b.a), bfy = Math.sin(b.a);
  var ao = [-(a.T.len / 2 - ra), 0, a.T.len / 2 - ra], bo = [-(b.T.len / 2 - rb), 0, b.T.len / 2 - rb];
  for (i = 0; i < 3; i++) for (j = 0; j < 3; j++) {
    var ax = a.x + afx * ao[i], ay = a.y + afy * ao[i], bx = b.x + bfx * bo[j], by = b.y + bfy * bo[j];
    var ddx = ax - bx, ddy = ay - by, d = Math.sqrt(ddx * ddx + ddy * ddy), pen = ra + rb - d;
    if (pen > 0 && (!best || pen > best.pen)) best = { pen: pen, nx: d > 1e-6 ? ddx / d : 1, ny: d > 1e-6 ? ddy / d : 0, ax: ax - a.x, ay: ay - a.y, bx: bx - b.x, by: by - b.y, px: (ax + bx) / 2, py: (ay + by) / 2 };
  }
  if (!best) return;
  var ma = a.T.mass, mb = b.T.mass, tot = ma + mb;
  a.x += best.nx * best.pen * mb / tot; a.y += best.ny * best.pen * mb / tot;
  b.x -= best.nx * best.pen * ma / tot; b.y -= best.ny * best.pen * ma / tot;
  var rvx = a.vx - b.vx, rvy = a.vy - b.vy, vn = rvx * best.nx + rvy * best.ny;
  if (vn >= 0) return;
  var J = -(1.35) * vn / (1 / ma + 1 / mb);
  a.vx += best.nx * J / ma; a.vy += best.ny * J / ma; b.vx -= best.nx * J / mb; b.vy -= best.ny * J / mb;
  a.w += (best.ax * best.ny * J - best.ay * best.nx * J) * 0.006 / ma; b.w -= (best.bx * best.ny * J - best.by * best.nx * J) * 0.006 / mb;
  var impact = -vn;
  if (impact > 70) {
    hurt(a, (impact - 70) * 0.06 * mb / ma); hurt(b, (impact - 70) * 0.06 * ma / mb);
    G.spark(best.px, best.py, best.nx, best.ny);
    if ((a.isPlayer || b.isPlayer)) { if (G.audio) G.audio.crash(Math.min(1, impact / 260)); G.shake = Math.max(G.shake || 0, Math.min(1, impact / 280)); }
    a.lastHit = b.lastHit = G.t;
    if (G.onCarHit) G.onCarHit(a, b, impact);
  }
};

// ---- the shapes ----
function body(x, T, col, c, dead) {
  var L = T.len, W = T.wid, hl = L / 2, hw = W / 2;
  var g = x.createLinearGradient(0, -hw, 0, hw);
  g.addColorStop(0, G.shade(col, -0.18)); g.addColorStop(0.35, G.shade(col, 0.10)); g.addColorStop(0.65, G.shade(col, 0.04)); g.addColorStop(1, G.shade(col, -0.22));
  x.fillStyle = g; G.rr(x, -hl, -hw, L, W, 6); x.fill();
  x.strokeStyle = 'rgba(0,0,0,0.38)'; x.lineWidth = 1; G.rr(x, -hl, -hw, L, W, 6); x.stroke();
}
G.drawCarShape = function (x, c, parked, mode) {
  var stat = mode !== 2, dyn = mode !== 1;
  var T = c.T, L = T.len, W = T.wid, hl = L / 2, hw = W / 2, kind = T.kind, col = c.col;
  var nose = hl, i;
  // wheels
  x.fillStyle = '#101114';
  var wx = L * 0.3;
  if (stat) { G.rr(x, -wx - 5, -hw - 1.5, 10, 5, 1.5); x.fill(); G.rr(x, -wx - 5, hw - 3.5, 10, 5, 1.5); x.fill(); }
  if (dyn) {
  x.save(); x.translate(wx, -hw + 1); x.rotate(c.steerVis || 0); G.rr(x, -5, -2.5, 10, 5, 1.5); x.fill(); x.restore();
  x.save(); x.translate(wx, hw - 1); x.rotate(c.steerVis || 0); G.rr(x, -5, -2.5, 10, 5, 1.5); x.fill(); x.restore();
  }
  if (stat && kind === 'truck') { G.rr(x, -L * 0.1, -hw - 1.5, 10, 5, 1.5); x.fill(); G.rr(x, -L * 0.1, hw - 3.5, 10, 5, 1.5); x.fill(); }
  if (!stat) { }
  else if (kind === 'truck') {
    // cab at the front, a long box behind it
    body(x, { len: L, wid: W }, '#3b3f47', c);
    var bg = x.createLinearGradient(0, -hw, 0, hw); bg.addColorStop(0, G.shade(col, -0.1)); bg.addColorStop(0.5, G.shade(col, 0.15)); bg.addColorStop(1, G.shade(col, -0.2));
    x.fillStyle = bg; G.rr(x, -hl, -hw, L * 0.68, W, 3); x.fill();
    x.strokeStyle = 'rgba(0,0,0,0.25)'; x.lineWidth = 1; x.beginPath(); for (i = 1; i < 6; i++) { x.moveTo(-hl + i * L * 0.11, -hw + 2); x.lineTo(-hl + i * L * 0.11, hw - 2); } x.stroke();
    x.fillStyle = '#c9d3dc'; G.rr(x, hl - L * 0.28, -hw + 3, L * 0.22, W - 6, 3); x.fill();
    x.fillStyle = '#1a2733'; G.rr(x, hl - L * 0.12, -hw + 4, L * 0.1, W - 8, 2); x.fill();
  } else if (kind === 'van') {
    body(x, T, col, c);
    x.fillStyle = 'rgba(255,255,255,0.18)'; G.rr(x, -hl + 3, -hw + 3, L * 0.62, W - 6, 3); x.fill();
    x.strokeStyle = 'rgba(0,0,0,0.18)'; x.beginPath(); x.moveTo(-hl + L * 0.33, -hw + 3); x.lineTo(-hl + L * 0.33, hw - 3); x.stroke();
    x.fillStyle = '#1a2733'; G.rr(x, hl - L * 0.3, -hw + 3, L * 0.17, W - 6, 3); x.fill();
  } else {
    body(x, T, col, c);
    // bonnet and boot
    x.fillStyle = 'rgba(255,255,255,0.10)'; G.rr(x, hl - L * 0.3, -hw + 3, L * 0.26, W - 6, 4); x.fill();
    x.fillStyle = 'rgba(0,0,0,0.12)'; G.rr(x, -hl + 2, -hw + 3, L * 0.18, W - 6, 4); x.fill();
    // cabin
    x.fillStyle = G.shade(col, 0.14); G.rr(x, -L * 0.22, -hw + 2.5, L * 0.3, W - 5, 4); x.fill();
    // windscreen and rear window
    var wg = x.createLinearGradient(0, -hw, 0, hw); wg.addColorStop(0, '#0f1a24'); wg.addColorStop(0.5, '#2c4259'); wg.addColorStop(1, '#0f1a24');
    x.fillStyle = wg; x.beginPath(); x.moveTo(L * 0.1, -hw + 3.5); x.lineTo(L * 0.22, -hw + 5.5); x.lineTo(L * 0.22, hw - 5.5); x.lineTo(L * 0.1, hw - 3.5); x.closePath(); x.fill();
    x.beginPath(); x.moveTo(-L * 0.2, -hw + 4.5); x.lineTo(-L * 0.3, -hw + 6.5); x.lineTo(-L * 0.3, hw - 6.5); x.lineTo(-L * 0.2, hw - 4.5); x.closePath(); x.fill();
    x.fillStyle = 'rgba(255,255,255,0.18)'; x.beginPath(); x.moveTo(L * 0.12, -hw + 4); x.lineTo(L * 0.2, -hw + 5.8); x.lineTo(L * 0.2, -hw + 8); x.lineTo(L * 0.12, -hw + 6.5); x.closePath(); x.fill();
    if (kind === 'gt') {
      x.fillStyle = 'rgba(255,255,255,0.85)'; x.fillRect(-hl + 2, -3.2, L - 4, 2.1); x.fillRect(-hl + 2, 1.1, L - 4, 2.1);
      x.fillStyle = 'rgba(0,0,0,0.35)'; G.rr(x, -hl - 1, -hw + 2, 4, W - 4, 1.5); x.fill();
    } else if (kind === 'taxi') {
      x.fillStyle = '#111'; for (i = 0; i < 6; i++) { x.fillRect(-hl + 3 + i * 7, -hw + 1, 3.5, 2); x.fillRect(-hl + 3 + i * 7, hw - 3, 3.5, 2); }
      x.fillStyle = '#fff6b0'; G.rr(x, -3, -4.5, 7, 9, 2); x.fill(); x.fillStyle = '#e67e22'; x.fillRect(-1, -3, 3, 6);
    } else if (kind === 'cop') {
      x.fillStyle = '#f3f5f7'; G.rr(x, -L * 0.28, -hw + 1.5, L * 0.34, 4, 1.5); x.fill(); G.rr(x, -L * 0.28, hw - 5.5, L * 0.34, 4, 1.5); x.fill();
      x.fillStyle = '#f3f5f7'; x.fillRect(-hl + 4, -hw + 2, 5, W - 4);
    } else if (kind === 'runner') {
      x.fillStyle = 'rgba(255,45,149,0.9)'; x.fillRect(-hl + 2, -1, L - 4, 2);
    }
  }
  if (dyn && kind === 'cop') {
    var ph = (G.t * 7 + c.flash) % 2, red = ph < 1;
    x.fillStyle = '#222'; G.rr(x, -5, -hw + 3, 8, W - 6, 2); x.fill();
    x.fillStyle = red ? '#ff2a2a' : '#5a1111'; x.fillRect(-4, -hw + 3.5, 6, (W - 7) / 2);
    x.fillStyle = red ? '#112a5a' : '#2a6bff'; x.fillRect(-4, 0.5, 6, (W - 7) / 2);
  }
  if (!dyn) return;
  // lights
  var braking = c.braking || c.dead, reversing = c.reversing;
  x.fillStyle = '#fff4c2'; x.fillRect(hl - 2.5, -hw + 1.5, 3, 4); x.fillRect(hl - 2.5, hw - 5.5, 3, 4);
  x.fillStyle = braking ? '#ff3b30' : (reversing ? '#f4f4f4' : '#8e1a14'); x.fillRect(-hl - 0.5, -hw + 1.5, 3, 4); x.fillRect(-hl - 0.5, hw - 5.5, 3, 4);
  // damage: scratches, then a darkened bonnet
  if (c.hp < T.hp * 0.65) { x.strokeStyle = 'rgba(0,0,0,0.38)'; x.lineWidth = 1; x.beginPath(); x.moveTo(hl - 8, -hw + 4); x.lineTo(hl - 14, -2); x.lineTo(hl - 10, 4); x.moveTo(-hl + 6, hw - 5); x.lineTo(-hl + 14, hw - 9); x.stroke(); }
  if (c.hp < T.hp * 0.35) { x.fillStyle = 'rgba(0,0,0,0.30)'; G.rr(x, hl - L * 0.3, -hw + 2, L * 0.26, W - 4, 4); x.fill(); }
};
var sprites = {}, shadows = {}, SPR = 2, PAD = 6;
function carSprite(c) {
  var T = c.T, key = T.kind + c.col, s = sprites[key];
  if (s) return s;
  var cv = document.createElement('canvas'); cv.width = Math.ceil((T.len + PAD * 2) * SPR); cv.height = Math.ceil((T.wid + PAD * 2) * SPR);
  var x = cv.getContext('2d'); x.scale(SPR, SPR); x.translate(cv.width / SPR / 2, cv.height / SPR / 2);
  G.drawCarShape(x, { T: T, col: c.col, hp: T.hp, steerVis: 0, flash: 0 }, false, 1);
  var sh = document.createElement('canvas'); sh.width = cv.width; sh.height = cv.height; var sx = sh.getContext('2d'); sx.scale(SPR, SPR); sx.translate(cv.width / SPR / 2, cv.height / SPR / 2);
  sx.fillStyle = 'rgba(0,0,0,0.32)'; G.rr(sx, -T.len / 2, -T.wid / 2, T.len, T.wid, 7); sx.fill();
  return (sprites[key] = { img: cv, shadow: sh, w: cv.width / SPR, h: cv.height / SPR });
}
G.drawCar = function (x, c) {
  var s = carSprite(c);
  x.save(); x.translate(c.x + 3.5, c.y + 4.5); x.rotate(c.a); x.drawImage(s.shadow, -s.w / 2, -s.h / 2, s.w, s.h); x.restore();
  x.save(); x.translate(c.x, c.y); x.rotate(c.a); x.drawImage(s.img, -s.w / 2, -s.h / 2, s.w, s.h); G.drawCarShape(x, c, false, 2); x.restore();
};
// a parked car in the cached tile, seen from above with its nose up
G.drawParked = function (x, cx, cy, w, h, col) {
  var c = { T: { len: h, wid: w, kind: 'sedan', hp: 80 }, col: col, hp: 80, steerVis: 0 };
  x.save(); x.translate(cx + 2, cy + 3); x.rotate(1.5708); x.fillStyle = 'rgba(0,0,0,0.3)'; G.rr(x, -h / 2, -w / 2, h, w, 6); x.fill(); x.restore();
  x.save(); x.translate(cx, cy); x.rotate(1.5708); G.drawCarShape(x, c); x.restore();
};

// ---- traffic ----
function laneAim(c, look) {
  var ai = c.ai, d = ai.dir, lc = G.laneCoord(d, ai.line, ai.off);
  return (d === 0 || d === 2) ? { x: c.x + DX[d] * look, y: lc } : { x: lc, y: c.y + DY[d] * look };
}
function nextInter(c) {
  var d = c.ai.dir, k, dist;
  if (d === 0) { k = Math.floor(c.x / PITCH) + 1; dist = k * PITCH - c.x; }
  else if (d === 2) { k = Math.ceil(c.x / PITCH) - 1; dist = c.x - k * PITCH; }
  else if (d === 1) { k = Math.floor(c.y / PITCH) + 1; dist = k * PITCH - c.y; }
  else { k = Math.ceil(c.y / PITCH) - 1; dist = c.y - k * PITCH; }
  return { k: k, dist: dist, i: (d === 0 || d === 2) ? k : c.ai.line, j: (d === 0 || d === 2) ? c.ai.line : k };
}
function validDir(i, j, d) { var ni = i + DX[d], nj = j + DY[d]; return ni >= 0 && nj >= 0 && ni <= N && nj <= N; }

function chooseTurn(c, inter, want) {
  var d = c.ai.dir, opts = [d, (d + 1) % 4, (d + 3) % 4], valid = [], k;
  for (k = 0; k < 3; k++) if (validDir(inter.i, inter.j, opts[k])) valid.push(opts[k]);
  if (!valid.length) valid.push((d + 2) % 4);
  if (want !== undefined && want !== null) { for (k = 0; k < valid.length; k++) if (valid[k] === want) return want; }
  var r = Math.random();
  if (valid.indexOf(d) >= 0 && r < 0.55) return d;
  return valid[Math.floor(Math.random() * valid.length)];
}

// follows the lane, takes turns at intersections; `want` lets police and the mission's cars steer their route
G.laneDrive = function (c, dt, cruise, wantFn) {
  var ai = c.ai, inter = nextInter(c);
  if (inter.dist < 120) {
    var key = ai.dir + ':' + inter.k + ':' + ai.line;
    if (ai.decided !== key) { ai.decided = key; ai.turn = chooseTurn(c, inter, wantFn ? wantFn(inter, ai.dir) : null); ai.inter = inter; }
    if (ai.turn !== ai.dir && inter.dist < (((ai.turn + 3) % 4 === ai.dir) ? 64 : 42)) {
      var nd = ai.turn, node = ai.inter;
      ai.dir = nd; ai.line = (nd === 0 || nd === 2) ? node.j : node.i; ai.decided = ai.dir + ':x:' + ai.line;
    }
  }
  var aim = laneAim(c, 105), want = Math.atan2(aim.y - c.y, aim.x - c.x), diff = G.angDiff(c.a, want);
  c.steerIn = G.clamp(diff * 2.2, -1, 1);
  var target = cruise * (1 - Math.min(0.55, Math.abs(diff) * 0.7));
  // something in front: slow to its speed, stop if it is close
  var fx = Math.cos(c.a), fy = Math.sin(c.a), rx = -fy, ry = fx, hold = false, k, o, list = G.allCars(), look = 40 + c.speed * 0.45;
  for (k = 0; k < list.length; k++) {
    o = list[k]; if (o === c) continue;
    var dx = o.x - c.x, dy = o.y - c.y;
    if (dx > 160 || dx < -160 || dy > 160 || dy < -160) continue;
    var f = dx * fx + dy * fy, l = dx * rx + dy * ry;
    if (f > 4 && f < look + 30 && Math.abs(l) < 21) { target = Math.min(target, Math.max(0, o.speed * 0.8)); if (f < 36) hold = true; }
  }
  c.gas = 0; c.brake = 0;
  if (c.speed < target - 6) c.gas = 1; else if (c.speed > target + 22 || hold) c.brake = hold ? 1 : 0.45;
  return diff;
};
G.allCars = function () { return G.player ? G.cars.concat([G.player]) : G.cars; };

G.spawnTraffic = function (px, py) {
  var tries, ni, nj, d, off, x, y, k, list = G.allCars();
  for (tries = 0; tries < 8; tries++) {
    var nn = G.nearestNode(px + G.rand(-1700, 1700), py + G.rand(-1700, 1700));
    ni = nn.i; nj = nn.j; d = Math.floor(Math.random() * 4); off = G.rand(140, 330);
    var line = (d === 0 || d === 2) ? nj : ni;
    if (!validDir(ni, nj, d)) continue;
    x = ni * PITCH + DX[d] * off; y = nj * PITCH + DY[d] * off;
    if (d === 0 || d === 2) y = G.laneCoord(d, nj); else x = G.laneCoord(d, ni);
    if (x < 0 || y < 0 || x > N * PITCH || y > N * PITCH) continue;
    if (G.dist(x, y, px, py) < (G.spawnMin || 620)) continue;
    var ok = true; for (k = 0; k < list.length; k++) if (G.dist(x, y, list[k].x, list[k].y) < 90) { ok = false; break; }
    if (!ok) continue;
    var r = Math.random(), type = r < 0.62 ? 'sedan' : (r < 0.78 ? 'taxi' : (r < 0.92 ? 'van' : 'truck'));
    var c = G.newCar(type, x, y, d * Math.PI / 2);
    c.ai = { kind: 'traffic', dir: d, line: line, off: 1, decided: '', turn: d, cruise: G.rand(120, 190) };
    c.vx = Math.cos(c.a) * 100; c.vy = Math.sin(c.a) * 100;
    G.cars.push(c); return c;
  }
  return null;
};

// ---- police ----
G.spawnCop = function (px, py) {
  var tries, k, list = G.allCars();
  for (tries = 0; tries < 10; tries++) {
    var nn = G.nearestNode(px + G.rand(-1500, 1500), py + G.rand(-1500, 1500)), d = Math.floor(Math.random() * 4);
    if (!validDir(nn.i, nn.j, d)) continue;
    var line = (d === 0 || d === 2) ? nn.j : nn.i, off = G.rand(120, 300), x = nn.i * PITCH + DX[d] * off, y = nn.j * PITCH + DY[d] * off;
    if (d === 0 || d === 2) y = G.laneCoord(d, nn.j); else x = G.laneCoord(d, nn.i);
    if (x < 0 || y < 0 || x > N * PITCH || y > N * PITCH) continue;
    var dd = G.dist(x, y, px, py); if (dd < 560 || dd > 1500) continue;
    var ok = true; for (k = 0; k < list.length; k++) if (G.dist(x, y, list[k].x, list[k].y) < 90) { ok = false; break; }
    if (!ok) continue;
    var c = G.newCar('cop', x, y, d * Math.PI / 2);
    c.ai = { kind: 'cop', dir: d, line: line, off: 0.2, decided: '', turn: d, cruise: 330, replan: 0, route: null, bust: 0 };
    c.vx = Math.cos(c.a) * 160; c.vy = Math.sin(c.a) * 160;
    G.cars.push(c); return c;
  }
  return null;
};

function updateCop(c, dt, player) {
  var ai = c.ai, d = G.dist(c.x, c.y, player.x, player.y);
  ai.los = d < 520 && G.rayClear(c.x, c.y, player.x, player.y);
  c.los = ai.los;
  if (ai.los && d < 600) {
    // in sight: straight at where the player is going
    var lead = Math.min(0.5, d / 700), tx = player.x + player.vx * lead, ty = player.y + player.vy * lead;
    var want = Math.atan2(ty - c.y, tx - c.x), diff = G.angDiff(c.a, want);
    c.steerIn = G.clamp(diff * 2.6, -1, 1);
    var tgt = d < 90 ? Math.max(player.speed * 1.05, 120) : 400;
    c.gas = c.speed < tgt ? 1 : 0; c.brake = (c.speed > tgt + 40) ? 0.6 : 0;
    // keep the lane model in step so that it can pick up the road again
    var nn = G.nearestNode(c.x, c.y), dir = Math.round((((c.a % 6.2832) + 6.2832) % 6.2832) / 1.5708) % 4;
    ai.dir = dir; ai.line = (dir === 0 || dir === 2) ? nn.j : nn.i; ai.decided = '';
  } else {
    var pn = G.nearestNode(player.x, player.y);
    G.laneDrive(c, dt, ai.cruise, function (inter, curDir) {
      var step = G.bfsNext({ i: inter.i, j: inter.j }, pn);
      if (step === null) return null;
      return step === (curDir + 2) % 4 ? null : step;
    });
  }
}

G.updateCop = updateCop;

// ---- pedestrians ----
var SKIN = ['#e8b894', '#c68a63', '#8d5a3b', '#f1cba5'], SHIRT = ['#d9534f', '#5bc0de', '#f0ad4e', '#5cb85c', '#9b59b6', '#ecf0f1', '#34495e', '#e67e22'];
G.spawnPed = function (px, py) {
  var nn = G.nearestNode(px + G.rand(-900, 900), py + G.rand(-900, 900)), bi = Math.min(N - 1, nn.i - (Math.random() < 0.5 ? 1 : 0)), bj = Math.min(N - 1, nn.j - (Math.random() < 0.5 ? 1 : 0));
  if (bi < 0 || bj < 0) return;
  var S = G.BS - 20, p = { bi: bi, bj: bj, s: Math.random() * 4 * S, dir: Math.random() < 0.5 ? 1 : -1, sp: G.rand(20, 34), skin: G.pick(SKIN), shirt: G.pick(SHIRT), state: 'walk', t: 0, x: 0, y: 0, ang: 0, hat: Math.random() < 0.2 };
  pedPos(p);
  if (G.dist(p.x, p.y, px, py) < 380) return;
  G.peds.push(p);
};
function pedPos(p) {
  var S = G.BS - 20, ox = p.bi * PITCH + RW / 2 + 10, oy = p.bj * PITCH + RW / 2 + 10, s = ((p.s % (4 * S)) + 4 * S) % (4 * S), seg = Math.floor(s / S), u = s - seg * S;
  if (seg === 0) { p.x = ox + u; p.y = oy; p.ang = p.dir > 0 ? 0 : 3.1416; }
  else if (seg === 1) { p.x = ox + S; p.y = oy + u; p.ang = p.dir > 0 ? 1.5708 : -1.5708; }
  else if (seg === 2) { p.x = ox + S - u; p.y = oy + S; p.ang = p.dir > 0 ? 3.1416 : 0; }
  else { p.x = ox; p.y = oy + S - u; p.ang = p.dir > 0 ? -1.5708 : 1.5708; }
}
G.updatePeds = function (dt, player) {
  var k, p;
  for (k = G.peds.length - 1; k >= 0; k--) {
    p = G.peds[k];
    if (p.state === 'hit') { p.t += dt; p.x += p.vx * dt; p.y += p.vy * dt; p.ang += 9 * dt; if (p.t > 0.7) G.peds.splice(k, 1); continue; }
    var d = G.dist(p.x, p.y, player.x, player.y);
    if (d > 1400) { G.peds.splice(k, 1); continue; }
    var run = d < 110 && player.speed > 60;
    p.s += p.dir * p.sp * (run ? 3.2 : 1) * dt; pedPos(p); p.run = run;
    if (d < 15 && player.speed > 55) {
      p.state = 'hit'; p.t = 0; p.vx = player.vx * 0.55 + G.rand(-30, 30); p.vy = player.vy * 0.55 + G.rand(-30, 30);
      G.spark(p.x, p.y, 0, -1); if (G.audio) G.audio.tone(180, 0.12, 0.08, 'square');
      if (G.onPedHit) G.onPedHit(p);
    }
  }
};
G.drawPed = function (x, p) {
  x.save(); x.translate(p.x, p.y);
  if (p.state === 'hit') { var a = 1 - p.t / 0.7; x.globalAlpha = Math.max(0, a); x.rotate(p.ang); }
  else x.rotate(p.ang);
  x.fillStyle = 'rgba(0,0,0,0.28)'; x.beginPath(); x.ellipse(1.5, 2, 5, 3.5, 0, 0, 6.3); x.fill();
  var sw = Math.sin(G.t * (p.run ? 16 : 7) + p.s) * (p.run ? 3 : 1.8);
  x.fillStyle = '#2b2d33'; x.fillRect(-2 + sw, -3.4, 3.6, 2); x.fillRect(-2 - sw, 1.4, 3.6, 2);
  x.fillStyle = p.shirt; x.beginPath(); x.ellipse(0, 0, 3.3, 5, 0, 0, 6.3); x.fill();
  x.fillStyle = p.skin; x.beginPath(); x.arc(0.5, 0, 2.7, 0, 6.3); x.fill();
  if (p.hat) { x.fillStyle = '#3a3a3a'; x.beginPath(); x.arc(0.5, 0, 2.7, 0, 6.3); x.fill(); }
  x.restore();
};
})();
