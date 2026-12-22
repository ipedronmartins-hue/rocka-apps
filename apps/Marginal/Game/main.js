// Marginal: the game loop. States: title (menu over a cruising car), brief (the call), play, pause, result.
(function () {
'use strict';
var ctx = G.ctx, P = G.PITCH, RW = G.RW, N = G.N;
var cam = { x: G.WORLD / 2, y: G.WORLD / 2, zoom: 1.2 };
G.cam = cam; G.state = 'title'; G.mission = null; G.player = null; G.shake = 0; G.heat = 0; G.wanted = 0; G.bust = 0; G.tod = 0.5; G.night = 0.6; G.rain = false;
G.coolOff = false; G.toast = { t: '', life: 0 }; G.result = null; G.armor = 1;
var spawnT = 0, copT = 0, pedT = 0, coolT = 0, deadT = 0, stepAcc = 0, missionT = 0;

G.say = function (t, s) { G.toast = { t: t, life: s || 2 }; };
G.setHeat = function (v) { G.heat = Math.max(G.heat, v); };
G.setHeatMin = function (v) { if (G.heat < v) G.heat = v; };
G.crime = function (pts) { G.heat = Math.min(250, G.heat + pts); };

G.win = function (m, score) {
  if (G.state !== 'play') return;
  var medal = score >= 0.72 ? 3 : (score >= 0.45 ? 2 : 1), medals = G.store.get('medals', {});
  if (!medals[m.def.id] || medals[m.def.id] < medal) { medals[m.def.id] = medal; G.store.set('medals', medals); }
  G.result = { ok: true, medal: medal, text: 'Missão cumprida' }; G.state = 'result'; G.audio.ding(); G.audio.quiet();
};
G.lose = function (text) {
  if (G.state !== 'play') return;
  G.result = { ok: false, text: text }; G.state = 'result'; G.audio.fail(); G.audio.quiet();
};

// ---- starting things ----
function laneStart(i, j, dir) {
  if (dir === 0) return { x: i * P + 120, y: G.laneCoord(0, j) };
  if (dir === 2) return { x: i * P - 120, y: G.laneCoord(2, j) };
  if (dir === 1) return { x: G.laneCoord(1, i), y: j * P + 120 };
  return { x: G.laneCoord(3, i), y: j * P - 120 };
}
function resetWorld() {
  G.cars = []; G.peds = []; G.parts = []; G.skids = []; G.heat = 0; G.wanted = 0; G.bust = 0; G.coolOff = false; G.toast = { t: '', life: 0 };
  spawnT = copT = pedT = coolT = deadT = missionT = 0;
}
function fill(count, near) {
  var k;
  G.spawnMin = near ? 260 : 620;
  for (k = 0; k < count * 3 && G.cars.length < count; k++) G.spawnTraffic(G.player.x, G.player.y);
  G.spawnMin = 620;
  for (k = 0; k < 18; k++) G.spawnPed(G.player.x, G.player.y);
}
function startTitle() {
  resetWorld(); G.state = 'title';
  var c = G.newCar('gt', 3 * P + 100, G.laneCoord(0, 3), 0); c.isPlayer = true; c.vx = 200;
  c.ai = { kind: 'demo', dir: 0, line: 3, off: 1, decided: '', turn: 0, cruise: 240 };
  G.player = c; G.tod = 0.52; G.rain = false; fill(16, true);
  cam.x = c.x; cam.y = c.y; cam.zoom = 1.15;
}
G.startMission = function (idx) {
  var def = G.missions[idx]; resetWorld();
  var s = def.start, pos = laneStart(s.i, s.j, s.dir), c = G.newCar('gt', pos.x, pos.y, s.dir * Math.PI / 2);
  c.isPlayer = true; G.player = c; G.tod = def.tod; G.rain = def.id === 'cerco' || def.id === 'derrubar';
  G.mission = { def: def, markers: [] }; def.init(G.mission);
  fill(def.traffic, true);
  cam.x = c.x; cam.y = c.y; cam.zoom = 1.2; G.state = 'play'; G.input.force = null;
};
G.toTitle = function () { G.mission = null; G.audio.quiet(); startTitle(); };

// ---- events ----
G.onPedHit = function () { G.crime(45); G.say('Atropelaste alguém!', 1.4); };
G.onCarHit = function (a, b, impact) {
  var p = G.player, o = a === p ? b : (b === p ? a : null);
  if (!o) return;
  if (o.type === 'cop') G.crime(16); else if (impact > 120 && o.ai && o.ai.kind === 'traffic') G.crime(14);
};
G.onCarDead = function (c) {
  var k; for (k = 0; k < 24; k++) G.fire(c.x, c.y);
  G.spark(c.x, c.y, 0, -1); G.audio.crash(1);
  if (c === G.player) deadT = 0;
};

// ---- update ----
function nearestCopDist() { var best = 1e9, k, c; for (k = 0; k < G.cars.length; k++) { c = G.cars[k]; if (c.type === 'cop' && !c.dead) best = Math.min(best, G.dist(c.x, c.y, G.player.x, G.player.y)); } return best; }

function aiCar(c, dt) {
  var ai = c.ai, m = G.mission && G.mission.def;
  if (!ai) return;
  if (c.reverseT > 0) { c.reverseT -= dt; c.gas = 0; c.brake = 1; c.steerIn = -(c.revSteer || 1); return; }
  if (ai.kind === 'traffic' || ai.kind === 'demo') G.laneDrive(c, dt, ai.cruise);
  else if (ai.kind === 'cop') G.updateCop(c, dt, G.player);
  else if (ai.kind === 'target') {
    if (ai.parked) { c.gas = 0; c.brake = 1; c.steerIn = 0; } else G.laneDrive(c, dt, ai.cruise, m.wantFn(G.mission));
  } else if (ai.kind === 'runner') {
    var d = G.dist(c.x, c.y, G.player.x, G.player.y); ai.cruise = d < 320 ? 352 : 300;
    G.laneDrive(c, dt, ai.cruise, m.wantFn(G.mission));
  }
}

function updatePlay(dt) {
  var p = G.player, k, c, j, i;
  G.input.update();
  if (G.state === 'play') {
    if (!p.dead) { p.steerIn = G.input.steer; p.gas = G.input.gas; p.brake = G.input.brake; p.hand = G.input.hand; }
  }
  G.stepCar(p, dt); G.collideWorld(p);
  for (k = 0; k < G.cars.length; k++) {
    c = G.cars[k]; aiCar(c, dt); G.stepCar(c, dt); G.collideWorld(c);
    if (!c.dead && c.ai && c.speed < 14 && c.ai.kind !== 'target') {
      c.stuck += dt;
      if (c.stuck > 2.2 && !c.reverseT) { c.reverseT = 1.1; c.revSteer = Math.random() < 0.5 ? 1 : -1; c.stuck = 0; c.stuckN = (c.stuckN || 0) + 1; }
    } else c.stuck = 0;
  }
  // cars against cars (the player included)
  var list = G.allCars();
  for (i = 0; i < list.length; i++) for (j = i + 1; j < list.length; j++) G.collideCars(list[i], list[j]);
  // pedestrians, traffic, police
  G.updatePeds(dt, p);
  pedT -= dt; if (pedT <= 0) { pedT = 0.5; if (G.peds.length < 24) G.spawnPed(p.x, p.y); }
  var want = G.mission ? G.mission.def.traffic : 16, traffic = 0;
  for (k = 0; k < G.cars.length; k++) if (G.cars[k].ai && G.cars[k].ai.kind === 'traffic') traffic++;
  spawnT -= dt; if (spawnT <= 0) { spawnT = 0.5; if (traffic < want) G.spawnTraffic(p.x, p.y); }
  for (k = G.cars.length - 1; k >= 0; k--) {
    c = G.cars[k];
    var d = G.dist(c.x, c.y, p.x, p.y);
    if (!c.keep && (d > 1600 || (c.dead && c.deadT > 14) || (c.stuckN || 0) > 3)) G.cars.splice(k, 1);
  }
  updateWanted(dt);
  // the mission
  if (G.state === 'play' && G.mission) {
    G.mission.def.update(G.mission, dt);
    if (p.dead) { deadT += dt; if (deadT > 1.6) G.lose('O teu carro ficou destruído.'); }
  }
  // time of day, camera, effects
  if (!G.mission || G.mission.def.id === 'livre') G.tod = (G.tod + dt / 420) % 1;
  G.shake = Math.max(0, G.shake - dt * 2.4);
  if (G.toast.life > 0) G.toast.life -= dt;
  for (k = G.parts.length - 1; k >= 0; k--) {
    var q = G.parts[k]; q.life += dt; q.x += q.vx * dt; q.y += q.vy * dt;
    if (q.type === 's') { q.r += dt * 6; q.vx *= 0.97; q.vy *= 0.97; }
    if (q.life >= q.max) G.parts.splice(k, 1);
  }
  for (k = 0; k < G.skids.length; k++) G.skids[k].age += dt;
  // sound
  if (G.state === 'play') {
    G.audio.engine(Math.min(1, p.speed / p.T.max), p.gas > 0, !p.dead);
    G.audio.squeal(p.sliding ? Math.min(1, p.slip / 160) : 0);
    var nc = nearestCopDist(); G.audio.siren(G.wanted > 0 && nc < 900 ? 1 - nc / 900 : 0);
  }
}

function updateWanted(dt) {
  var p = G.player, k, c, cops = 0, seen = false, busting = false;
  G.wanted = Math.min(5, Math.ceil(G.heat / 40));
  for (k = 0; k < G.cars.length; k++) {
    c = G.cars[k]; if (c.type !== 'cop' || c.dead) continue;
    cops++; if (c.los) seen = true;
    if (G.dist(c.x, c.y, p.x, p.y) < 52 && p.speed < 50) busting = true;
  }
  if (G.wanted > 0) {
    var target = G.wanted + (G.wanted >= 3 ? 1 : 0);
    copT -= dt; if (copT <= 0 && cops < target) { copT = 1.3; G.spawnCop(p.x, p.y); }
    for (k = G.cars.length - 1; k >= 0; k--) { c = G.cars[k]; if (c.type === 'cop' && !c.dead && cops > target + 1 && G.dist(c.x, c.y, p.x, p.y) > 1100 && !c.los) { G.cars.splice(k, 1); cops--; } }
    if (seen) coolT = 0; else coolT += dt;
    if (!G.coolOff && coolT > 4) G.heat = Math.max(0, G.heat - dt * 14);
    if (G.heat <= 0 && G.wanted === 0) G.say('Despistaste a polícia.', 2);
  } else {
    for (k = G.cars.length - 1; k >= 0; k--) { c = G.cars[k]; if (c.type === 'cop' && G.dist(c.x, c.y, p.x, p.y) > 700) G.cars.splice(k, 1); }
  }
  if (busting && G.state === 'play') { G.bust += dt / 2.4; if (G.bust >= 1) { G.bust = 1; G.lose('A polícia apanhou-te.'); } } else G.bust = Math.max(0, G.bust - dt * 0.8);
  if (G.state === 'play' && p.speed > 70 && G.bust > 0) G.bust = Math.max(0, G.bust - dt * 1.5);
}

function updateTitle(dt) {
  G.input.force = null;
  var p = G.player, k, c;
  aiCar(p, dt); G.stepCar(p, dt); G.collideWorld(p);
  for (k = 0; k < G.cars.length; k++) { c = G.cars[k]; aiCar(c, dt); G.stepCar(c, dt); G.collideWorld(c); }
  var list = G.allCars(), i, j; for (i = 0; i < list.length; i++) for (j = i + 1; j < list.length; j++) G.collideCars(list[i], list[j]);
  G.updatePeds(dt, p);
  spawnT -= dt; if (spawnT <= 0) { spawnT = 0.6; if (G.cars.length < 16) G.spawnTraffic(p.x, p.y); }
  for (k = G.cars.length - 1; k >= 0; k--) if (G.dist(G.cars[k].x, G.cars[k].y, p.x, p.y) > 1500) G.cars.splice(k, 1);
  G.tod = (G.tod + dt / 300) % 1;
  for (k = G.parts.length - 1; k >= 0; k--) { var q = G.parts[k]; q.life += dt; q.x += q.vx * dt; q.y += q.vy * dt; if (q.life >= q.max) G.parts.splice(k, 1); }
}

function updateCamera(dt) {
  var p = G.player, z = G.lerp(1.5, 1.05, Math.min(1, p.speed / 430));
  var tx = p.x + p.vx * 0.42, ty = p.y + p.vy * 0.42, f = Math.min(1, dt * 4.2);
  cam.x += (tx - cam.x) * f; cam.y += (ty - cam.y) * f; cam.zoom += (z - cam.zoom) * Math.min(1, dt * 2);
}

// ---- drawing the world ----
var glow = (function () {
  var c = document.createElement('canvas'); c.width = c.height = 64; var x = c.getContext('2d'), g = x.createRadialGradient(32, 32, 0, 32, 32, 32);
  g.addColorStop(0, 'rgba(255,255,255,1)'); g.addColorStop(0.35, 'rgba(255,255,255,0.35)'); g.addColorStop(1, 'rgba(255,255,255,0)'); x.fillStyle = g; x.fillRect(0, 0, 64, 64); return c;
})();
var cone = (function () {
  var c = document.createElement('canvas'); c.width = 160; c.height = 96; var x = c.getContext('2d'), g = x.createRadialGradient(0, 48, 2, 0, 48, 160);
  g.addColorStop(0, 'rgba(255,244,200,0.85)'); g.addColorStop(0.5, 'rgba(255,240,190,0.28)'); g.addColorStop(1, 'rgba(255,240,190,0)');
  x.fillStyle = g; x.beginPath(); x.moveTo(0, 44); x.lineTo(160, 0); x.lineTo(160, 96); x.lineTo(0, 52); x.closePath(); x.fill(); return c;
})();
function lightAt(x, y, r, col, a) {
  ctx.globalAlpha = a; ctx.save(); ctx.translate(x, y); ctx.fillStyle = col; ctx.drawImage(glow, -r, -r, r * 2, r * 2);
  // tint: the sprite is white, so a coloured copy is made with source-atop on a tiny scratch canvas only when needed
  ctx.restore(); ctx.globalAlpha = 1;
}
var tint = {};
function tinted(col) {
  if (tint[col]) return tint[col];
  var c = document.createElement('canvas'); c.width = c.height = 64; var x = c.getContext('2d'); x.drawImage(glow, 0, 0);
  x.globalCompositeOperation = 'source-in'; x.fillStyle = col; x.fillRect(0, 0, 64, 64); tint[col] = c; return c;
}
function glowAt(x, y, r, col, a) { ctx.globalAlpha = a; ctx.drawImage(tinted(col), x - r, y - r, r * 2, r * 2); ctx.globalAlpha = 1; }

G.renderWorld = function () {
  var W = G.W, H = G.H, z = cam.zoom, hx = W / 2 / z + 60, hy = H / 2 / z + 60, k, i, j, c;
  G.night = Math.max(0, Math.min(1, 0.5 - 0.62 * Math.cos(G.tod * 6.2832)));
  // the water around the city
  var wg = ctx.createLinearGradient(0, 0, 0, H); wg.addColorStop(0, '#0e2a44'); wg.addColorStop(1, '#0a1c30');
  ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillStyle = wg; ctx.fillRect(0, 0, W, H);
  ctx.strokeStyle = 'rgba(120,180,230,0.10)'; ctx.lineWidth = 1; ctx.beginPath();
  for (k = 0; k < 14; k++) { var wy = ((k * 29 + G.t * 6 + cam.y * 0.3) % H); ctx.moveTo(0, wy); for (i = 0; i <= W; i += 40) ctx.lineTo(i, wy + Math.sin(i * 0.05 + G.t * 1.5 + k) * 2); }
  ctx.stroke();
  var sx = G.shake ? (Math.random() - 0.5) * G.shake * 12 : 0, sy = G.shake ? (Math.random() - 0.5) * G.shake * 12 : 0;
  ctx.setTransform(z, 0, 0, z, W / 2 - cam.x * z + sx, H / 2 - cam.y * z + sy);
  var i0 = Math.max(0, Math.floor((cam.x - hx + RW / 2) / P)), i1 = Math.min(N, Math.floor((cam.x + hx + RW / 2) / P));
  var j0 = Math.max(0, Math.floor((cam.y - hy + RW / 2) / P)), j1 = Math.min(N, Math.floor((cam.y + hy + RW / 2) / P));
  for (i = i0; i <= i1; i++) for (j = j0; j <= j1; j++) ctx.drawImage(G.tile(i, j), i * P - RW / 2, j * P - RW / 2, P, P);
  // tyre marks
  ctx.lineWidth = 3; ctx.lineCap = 'round';
  for (k = 0; k < G.skids.length; k++) {
    var s = G.skids[k]; if (s.x < cam.x - hx || s.x > cam.x + hx || s.y < cam.y - hy || s.y > cam.y + hy) continue;
    ctx.strokeStyle = 'rgba(8,8,10,' + Math.max(0, 0.45 - s.age * 0.012) + ')'; ctx.beginPath(); ctx.moveTo(s.px, s.py); ctx.lineTo(s.x, s.y); ctx.stroke();
  }
  ctx.lineCap = 'butt';
  // mission markers: a ring that breathes and a column of light
  var m = G.mission;
  if (m) for (k = 0; k < m.markers.length; k++) {
    var mk = m.markers[k], pu = 0.5 + 0.5 * Math.sin(G.t * 4);
    ctx.strokeStyle = mk.col; ctx.lineWidth = 4; ctx.globalAlpha = 0.9; ctx.beginPath(); ctx.arc(mk.x, mk.y, 46 + pu * 5, 0, 6.3); ctx.stroke();
    ctx.globalAlpha = 0.18; ctx.fillStyle = mk.col; ctx.beginPath(); ctx.arc(mk.x, mk.y, 46, 0, 6.3); ctx.fill(); ctx.globalAlpha = 1;
    ctx.fillStyle = mk.col; ctx.font = 'bold 22px "Segoe UI",sans-serif'; ctx.textAlign = 'center'; ctx.fillText(mk.label || '', mk.x, mk.y + 8);
  }
  for (k = 0; k < G.peds.length; k++) G.drawPed(ctx, G.peds[k]);
  var all = G.allCars();
  all.sort(function (a, b) { return (a.dead ? 0 : 1) - (b.dead ? 0 : 1); });
  for (k = 0; k < all.length; k++) { c = all[k]; if (Math.abs(c.x - cam.x) < hx + 40 && Math.abs(c.y - cam.y) < hy + 40) G.drawCar(ctx, c); }
  for (k = 0; k < G.parts.length; k++) {
    var q = G.parts[k], t = q.life / q.max;
    ctx.fillStyle = 'rgba(' + q.col + ',' + (q.type === 's' ? 0.35 * (1 - t) : (1 - t)) + ')';
    ctx.beginPath(); ctx.arc(q.x, q.y, q.type === 'f' ? q.r * (1 - t) : q.r, 0, 6.3); ctx.fill();
  }
  // night: a dark wash, then light added back where there is light
  if (G.night > 0.02) {
    ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillStyle = 'rgba(6,10,36,' + (G.night * (G.low ? 0.55 : 0.6)) + ')'; ctx.fillRect(0, 0, W, H);
    ctx.setTransform(z, 0, 0, z, W / 2 - cam.x * z + sx, H / 2 - cam.y * z + sy);
    ctx.globalCompositeOperation = 'lighter';
    for (i = i0; i <= i1; i++) for (j = j0; j <= j1; j++) {
      if (i >= N || j >= N) continue;
      var lamps = G.lamps(i, j), b = G.blockAt(i, j);
      if (!G.low) for (k = 0; k < lamps.length; k++) glowAt(lamps[k].x, lamps[k].y, 62, '#ffd890', 0.6 * G.night);
      for (k = 0; k < b.signs.length; k++) { var sg = b.signs[k], ox = i * P + RW / 2, oy = j * P + RW / 2; glowAt(ox + sg.x + sg.w / 2, oy + sg.y + 10, 46, sg.col, 0.8 * G.night); }
    }
    for (k = 0; k < all.length; k++) {
      c = all[k]; if (c.dead || Math.abs(c.x - cam.x) > hx + 160 || Math.abs(c.y - cam.y) > hy + 160) continue;
      ctx.save(); ctx.translate(c.x, c.y); ctx.rotate(c.a); ctx.globalAlpha = 0.9 * G.night;
      ctx.drawImage(cone, c.T.len / 2 - 4, -26, 150, 52); ctx.restore(); ctx.globalAlpha = 1;
      var cs = Math.cos(c.a), sn = Math.sin(c.a);
      if (c.braking) glowAt(c.x - cs * 24, c.y - sn * 24, 20, '#ff2a2a', 0.8);
      if (c.type === 'cop') { var ph = (G.t * 7 + c.flash) % 2; glowAt(c.x, c.y, 54, ph < 1 ? '#ff2a2a' : '#2a6bff', 0.95); }
    }
    ctx.globalCompositeOperation = 'source-over';
  } else {
    // by day the police lights still glow a little
    ctx.globalCompositeOperation = 'lighter';
    for (k = 0; k < all.length; k++) { c = all[k]; if (c.type === 'cop' && !c.dead) { var ph2 = (G.t * 7 + c.flash) % 2; glowAt(c.x, c.y, 34, ph2 < 1 ? '#ff2a2a' : '#2a6bff', 0.6); } }
    ctx.globalCompositeOperation = 'source-over';
  }
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  if (G.rain && !G.low) {
    ctx.strokeStyle = 'rgba(190,210,235,0.35)'; ctx.lineWidth = 1; ctx.beginPath();
    for (k = 0; k < 90; k++) { var rx = (k * 71 + G.t * 90) % (W + 40) - 20, ry = (k * 37 + G.t * 520) % (H + 20) - 10; ctx.moveTo(rx, ry); ctx.lineTo(rx - 4, ry + 12); }
    ctx.stroke();
    ctx.fillStyle = 'rgba(20,30,50,0.12)'; ctx.fillRect(0, 0, W, H);
  }
};

// ---- the loop ----
G.onResize = function () { };
G.onTap = function (x, y) { return G.ui.tap(x, y); };
G.onKey = function (key) { if (G.ui.key) G.ui.key(key); };
window.gamePause = function () { if (G.state === 'play') G.state = 'pause'; G.audio.quiet(); };
window.gameBack = function () {
  if (G.state === 'play') { G.state = 'pause'; G.audio.quiet(); return true; }
  if (G.state === 'pause') { G.state = 'play'; return true; }
  if (G.state === 'brief' || G.state === 'result') { G.toTitle(); return true; }
  return false;
};
window.marginal = { state: function () { return G.state; } };

var last = 0, slowAvg = 0.016;
function frame(t) {
  requestAnimationFrame(frame);
  var dt = Math.min(0.1, (t - last) / 1000); last = t; G.t += dt; stepAcc += dt;
  slowAvg += (dt - slowAvg) * 0.02; if (!G.low && slowAvg > 0.030 && G.t > 4) { G.low = true; G.fit(); }
  var STEP = 1 / 60, n = 0;
  while (stepAcc >= STEP && n < 3) {
    if (G.state === 'play') updatePlay(STEP);
    else if (G.state === 'title' || G.state === 'brief') updateTitle(STEP);
    stepAcc -= STEP; n++;
  }
  if (n === 3) stepAcc = 0;
  updateCamera(dt);
  G.renderWorld();
  G.ui.draw(dt);
}
G.buildMini();
startTitle();
requestAnimationFrame(frame);
})();
