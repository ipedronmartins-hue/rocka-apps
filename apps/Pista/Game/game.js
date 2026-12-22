// Pista 95: an arcade racer in pseudo-3D, in the spirit of the circuit and rally games of the 90s. Original code and art, drawn with canvas shapes.
// The road is a list of short segments projected one by one; cars and scenery are drawn back to front. Fixed 60 Hz steps.
(function () {
'use strict';
var cv = document.getElementById('c'), ctx = cv.getContext('2d', { alpha: false });
var W = 480, H = 270;
function fit() {
  var a = innerWidth / Math.max(1, innerHeight);
  H = 270; W = Math.max(360, Math.min(640, Math.round(H * a)));
  cv.width = W; cv.height = H; cv.style.width = innerWidth + 'px'; cv.style.height = innerHeight + 'px';
}
fit(); addEventListener('resize', fit);

// ---- constants ----
var STEP = 1 / 60, SEG = 200, ROAD = 2000, CAMH = 1000, FOV = 100, CAMD = 1 / Math.tan(FOV / 2 * Math.PI / 180);
var DRAW = 110, LANES = 3, RUMBLE = 3, CENTRI = 0.3;
var MAXSPD = SEG / STEP, ACCEL = MAXSPD / 5, BRAKE = -MAXSPD, DECEL = -MAXSPD / 5, OFFDECEL = -MAXSPD / 2, OFFLIMIT = MAXSPD / 4;
var PLAYERZ = CAMH * CAMD, CARW = 0.22;

// ---- themes ----
var THEMES = {
  praia: { sky: ['#4fb4ff', '#bfe9ff'], sun: '#fff2a8', hill: ['#3f9a8a', '#2b7a78'], road: ['#6b6b6b', '#636363'], grass: ['#10aa50', '#009a40'], rumble: ['#ffffff', '#d02020'], lane: '#e8e8e8', fog: '#bfe9ff' },
  serra: { sky: ['#6a8fb0', '#d8c9a8'], sun: '#ffe9b0', hill: ['#5a6e4a', '#46583a'], road: ['#9a7a52', '#907048'], grass: ['#4f7a2c', '#456f26'], rumble: ['#d8d0b8', '#8a5a2a'], lane: null, fog: '#d8c9a8' },
  neon:  { sky: ['#0b0630', '#5a1a7a'], sun: '#ff4fa8', hill: ['#1c0f4a', '#160a3a'], road: ['#2a2740', '#262338'], grass: ['#0d0a22', '#0a081c'], rumble: ['#00e5ff', '#ff2d95'], lane: '#ffe45e', fog: '#2a1050' }
};
var TRACKS = [
  { id: 'praia', name: 'COSTA SOL', kind: 'circuit', laps: 3, theme: 'praia', rivals: 9, pace: 0.80, dirt: false },
  { id: 'serra', name: 'SERRA DOURADA', kind: 'rally', laps: 1, theme: 'serra', rivals: 4, pace: 0.70, dirt: true },
  { id: 'neon',  name: 'NOITE NEON', kind: 'circuit', laps: 3, theme: 'neon', rivals: 9, pace: 0.88, dirt: false }
];

// ---- track building ----
var segs = [], trackLen = 0, theme, track;
function lastY() { return segs.length ? segs[segs.length - 1].p2.world.y : 0; }
function addSeg(curve, y) {
  var n = segs.length;
  segs.push({ index: n, p1: { world: { y: lastY(), z: n * SEG }, camera: {}, screen: {} }, p2: { world: { y: y, z: (n + 1) * SEG }, camera: {}, screen: {} },
    curve: curve, sprites: [], cars: [], alt: Math.floor(n / RUMBLE) % 2, clip: 0 });
}
function easeIn(a, b, p) { return a + (b - a) * p * p; }
function easeInOut(a, b, p) { return a + (b - a) * (-Math.cos(p * Math.PI) / 2 + 0.5); }
function road(enter, hold, leave, curve, hill) {
  var sy = lastY(), ey = sy + hill * SEG, total = enter + hold + leave, n;
  for (n = 0; n < enter; n++) addSeg(easeIn(0, curve, n / enter), easeInOut(sy, ey, n / total));
  for (n = 0; n < hold; n++) addSeg(curve, easeInOut(sy, ey, (enter + n) / total));
  for (n = 0; n < leave; n++) addSeg(easeInOut(curve, 0, n / leave), easeInOut(sy, ey, (enter + hold + n) / total));
}
var S = 25;
function straight(n) { road(n, n, n, 0, 0); }
function bend(c, n) { road(n || 25, n || 25, n || 25, c, 0); }
function rnd(a, b) { return a + Math.random() * (b - a); }

function scenery(kind) {
  var i, n, o;
  for (i = 8; i < segs.length; i += (kind === 'neon' ? 5 : 4)) {
    var side = Math.random() < 0.5 ? -1 : 1;
    if (kind === 'praia') {
      n = Math.random(); o = side * rnd(1.4, 3.2);
      segs[i].sprites.push({ type: n < 0.5 ? 'palm' : (n < 0.8 ? 'bush' : 'sign'), offset: o, solid: n < 0.8, color: n > 0.8 ? ['#ff4d4d', '#ffcc00', '#2d7dff'][i % 3] : null });
    } else if (kind === 'serra') {
      n = Math.random(); o = side * rnd(1.3, 3.5);
      segs[i].sprites.push({ type: n < 0.6 ? 'pine' : (n < 0.85 ? 'rock' : 'sign'), offset: o, solid: n < 0.85, color: '#ffd23c' });
      if (Math.random() < 0.3) segs[i].sprites.push({ type: 'pine', offset: -side * rnd(1.5, 3.8), solid: true });
    } else {
      o = side * rnd(1.3, 2.4);
      segs[i].sprites.push({ type: i % 15 === 0 ? 'tower' : 'lamp', offset: o, solid: true, color: i % 2 ? '#00e5ff' : '#ff2d95' });
    }
  }
}

function build(t) {
  segs = []; track = t; theme = THEMES[t.theme];
  var n;
  if (t.id === 'praia') {
    straight(S); bend(3, S); road(20, 20, 20, 0, 18); road(20, 20, 20, -2, -18); bend(-4, 30); straight(S);
    road(15, 25, 15, 5, 10); road(25, 15, 25, -3, -10); bend(2, 20); road(10, 40, 10, 0, 24); road(20, 10, 20, 0, -24);
    bend(-5, 25); straight(20); bend(4, 35); road(20, 30, 20, -2, 0);
  } else if (t.id === 'serra') {
    straight(S); road(20, 30, 20, 3, 20); bend(-5, 22); road(18, 20, 18, 4, -14); road(14, 14, 14, -6, 12); bend(5, 18);
    road(25, 25, 25, 0, 30); road(14, 18, 14, -4, -30); bend(6, 20); road(20, 20, 20, -2, 14); bend(-7, 16); road(20, 30, 20, 3, -14);
    bend(4, 25); straight(S);
  } else {
    straight(S); bend(4, 22); bend(-5, 22); road(18, 30, 18, 3, 16); road(18, 20, 18, -6, -16); bend(6, 20); straight(20);
    road(14, 20, 14, -4, 10); bend(-7, 18); road(16, 24, 16, 5, -10); bend(8, 16); straight(S); road(20, 30, 20, -3, 0);
  }
  // the road ends where it began: flat, at height zero
  road(30, 30, 30, 0, -lastY() / SEG);
  trackLen = segs.length * SEG;
  scenery(t.theme);
  for (n = 0; n < 6; n++) segs[n].alt = 0;
}

// ---- helpers ----
function findSeg(z) { return segs[Math.floor(z / SEG) % segs.length]; }
function incr(v, d, max) { var r = v + d; while (r >= max) r -= max; while (r < 0) r += max; return r; }
function pctRem(n, total) { return (n % total) / total; }
function interp(a, b, p) { return a + (b - a) * p; }
function overlap(x1, w1, x2, w2, pc) { var h = (pc || 1) / 2; return !((x1 + w1 * h) < (x2 - w2 * h) || (x1 - w1 * h) > (x2 + w2 * h)); }

// ---- game state ----
var state = 'menu', pos = 0, speed = 0, px = 0, steer = 0, skid = 0, shake = 0;
var cars = [], lap = 1, lapStart = 0, raceTime = 0, timeLeft = 0, countdown = 0, boost = 0, boostOn = 0, drift = 0, draftT = 0;
var msg = '', msgT = 0, checkpoints = [], nextCp = 0, finishInfo = null, bestLap = 0, sel = 0, passed = 0;
var keys = { l: 0, r: 0, brake: 0, turbo: 0 }, touch = { l: 0, r: 0, brake: 0, turbo: 0 };
var best = {};
try { best = JSON.parse(localStorage.getItem('pista.best') || '{}'); } catch (e) { best = {}; }
function saveBest() { try { localStorage.setItem('pista.best', JSON.stringify(best)); } catch (e) {} }

function say(t, s) { msg = t; msgT = s || 1.6; }

function startRace(i) {
  sel = i; build(TRACKS[i]);
  var k, c;
  pos = 0; speed = 0; px = 0; steer = 0; lap = 1; lapStart = 0; raceTime = 0; boost = 0; boostOn = 0; passed = 0; finishInfo = null; bestLap = 0;
  cars = [];
  for (k = 0; k < segs.length; k++) { segs[k].cars = []; }
  for (k = 0; k < track.rivals; k++) {
    c = { offset: [-0.7, 0, 0.7][k % 3] + rnd(-0.1, 0.1), z: (k + 1) * (track.kind === 'rally' ? 9000 : 2600) + rnd(0, 800), speed: MAXSPD * (track.pace + rnd(-0.12, 0.1)),
      color: ['#ffd400', '#2d7dff', '#2bd96b', '#ff7a1a', '#c64dff', '#ffffff', '#00d0d0', '#ff5aa8', '#9aa8b8'][k % 9], lap: 1 };
    c.z = c.z % trackLen; findSeg(c.z).cars.push(c); cars.push(c);
  }
  checkpoints = [];
  if (track.kind === 'rally') { var q; for (q = 1; q <= 4; q++) checkpoints.push(Math.floor(trackLen * q / 5)); timeLeft = 55; }
  else timeLeft = 0;
  nextCp = 0; countdown = 3.2; state = 'ready';
}

function ranking() {
  var me = (lap - 1) * trackLen + pos, r = 1, k;
  for (k = 0; k < cars.length; k++) if ((cars[k].lap - 1) * trackLen + cars[k].z > me) r++;
  return r;
}

// ---- update ----
function carOffset(car, carSeg, playerSeg) {
  var i, j, seg, other, dir, carW = CARW;
  if (carSeg.index - playerSeg.index > DRAW) return 0;
  for (i = 1; i < 20; i++) {
    seg = segs[(carSeg.index + i) % segs.length];
    if (seg === playerSeg && car.speed > speed && overlap(px, CARW, car.offset, carW, 1.2)) {
      dir = px > 0.5 ? -1 : (px < -0.5 ? 1 : (car.offset > px ? 1 : -1));
      return dir / i * (car.speed - speed) / MAXSPD;
    }
    for (j = 0; j < seg.cars.length; j++) {
      other = seg.cars[j];
      if (car.speed > other.speed && overlap(car.offset, carW, other.offset, carW, 1.2)) {
        dir = other.offset > 0.5 ? -1 : (other.offset < -0.5 ? 1 : (car.offset > other.offset ? 1 : -1));
        return dir / i * (car.speed - other.speed) / MAXSPD;
      }
    }
  }
  if (car.offset < -0.9) return 0.1;
  if (car.offset > 0.9) return -0.1;
  return 0;
}

function update(dt) {
  var k, c, oldSeg, newSeg, pSeg = findSeg(pos + PLAYERZ), spPct = speed / MAXSPD, dx = dt * 2 * spPct;
  // rivals
  for (k = 0; k < cars.length; k++) {
    c = cars[k]; oldSeg = findSeg(c.z);
    var nz = c.z + dt * c.speed;
    if (nz >= trackLen) { nz -= trackLen; c.lap++; }
    c.z = nz; c.offset += carOffset(c, oldSeg, pSeg);
    newSeg = findSeg(c.z);
    if (oldSeg !== newSeg) { oldSeg.cars.splice(oldSeg.cars.indexOf(c), 1); newSeg.cars.push(c); }
  }
  if (state === 'ready') { countdown -= dt; if (countdown <= 0) { state = 'play'; say('GO!', 1); } return; }
  if (state !== 'play') return;

  raceTime += dt;
  var s = (keys.l || touch.l ? -1 : 0) + (keys.r || touch.r ? 1 : 0);
  steer += (s - steer) * Math.min(1, dt * 7);
  var oldPos = pos;
  pos = incr(pos, dt * speed, trackLen);

  // grip: dirt lets the rear step out more
  var centri = track.dirt ? 0.4 : CENTRI;
  px += dx * steer * (track.dirt ? 1.15 : 1);
  px -= dx * spPct * pSeg.curve * centri;

  var limit = MAXSPD * (boostOn > 0 ? 1.3 : 1) * (draftT > 0 ? 1.04 : 1);
  if (keys.brake || touch.brake) speed = Math.max(0, speed + BRAKE * dt);
  else speed = speed + ACCEL * dt * (speed < limit ? 1 : -0.6);
  if ((px < -1 || px > 1) ) {
    if (speed > OFFLIMIT * (track.dirt ? 1.5 : 1)) speed += OFFDECEL * dt;
    shake = 1;
    var sp, i, hit;
    for (i = 0; i < pSeg.sprites.length; i++) {
      sp = pSeg.sprites[i];
      if (!sp.solid) continue;
      var sw = sp.type === 'rock' ? 0.18 : 0.14;
      if (overlap(px, CARW, sp.offset + sw / 2 * (sp.offset > 0 ? 1 : -1), sw)) { speed = MAXSPD / 6; pos = incr(pSeg.p1.world.z, -PLAYERZ, trackLen); say('CRASH', 1); boost = 0; break; }
    }
  } else shake = 0;
  px = Math.max(-2.2, Math.min(2.2, px));

  // cars ahead: bump, or slipstream behind one
  draftT = Math.max(0, draftT - dt);
  for (k = 0; k < pSeg.cars.length; k++) { /* the player's own segment */ }
  for (i = 0; i < 4; i++) {
    var sg = segs[(pSeg.index + i) % segs.length], j;
    for (j = 0; j < sg.cars.length; j++) {
      c = sg.cars[j];
      if (i === 0 && speed > c.speed && overlap(px, CARW, c.offset, CARW, 0.8)) {
        speed = c.speed * (c.speed / Math.max(1, speed)); pos = incr(c.z, -PLAYERZ, trackLen); say('CONTACTO', 0.8); boost = Math.max(0, boost - 0.3);
      } else if (i >= 1 && overlap(px, CARW, c.offset, CARW, 0.9)) draftT = 0.3;
    }
  }
  speed = Math.max(0, Math.min(speed, MAXSPD * 1.32));

  // drift: a hard turn at speed charges the turbo
  var turning = Math.abs(steer) > 0.6 && spPct > 0.7 && Math.abs(pSeg.curve) > 1.5 && (steer * pSeg.curve) > 0;
  if (turning) { boost = Math.min(1, boost + dt * 0.35); skid = Math.min(1, skid + dt * 3); } else skid = Math.max(0, skid - dt * 3);
  if (draftT > 0) boost = Math.min(1, boost + dt * 0.12);
  if ((keys.turbo || touch.turbo) && boost > 0.25 && boostOn <= 0) { boostOn = 2.2; boost = 0; say('TURBO', 1); }
  if (boostOn > 0) boostOn -= dt;

  // laps and checkpoints
  if (track.kind === 'circuit') {
    if (pos < oldPos) {
      var lt = raceTime - lapStart; lapStart = raceTime;
      if (bestLap === 0 || lt < bestLap) bestLap = lt;
      lap++;
      if (lap > track.laps) return finish();
      say(lap === track.laps ? 'ULTIMA VOLTA' : 'VOLTA ' + lap, 1.6);
    }
  } else {
    timeLeft -= dt;
    if (nextCp < checkpoints.length && pos >= checkpoints[nextCp]) { nextCp++; timeLeft += 22; say('CHECKPOINT +22s', 1.8); }
    if (pos < oldPos) return finish();
    if (timeLeft <= 0) { timeLeft = 0; return finish(true); }
  }
  if (msgT > 0) msgT -= dt;
}

function finish(timeout) {
  state = 'end';
  var info = { time: raceTime, place: ranking(), timeout: !!timeout, record: false };
  if (!timeout) {
    var key = track.id, prev = best[key];
    if (track.kind === 'circuit') { if (!prev || raceTime < prev) { best[key] = raceTime; info.record = true; } }
    else if (!prev || raceTime < prev) { best[key] = raceTime; info.record = true; }
    saveBest();
  }
  finishInfo = info; boostOn = 0; speed *= 0.5;
}

// ---- drawing ----
function project(p, cx, cy, cz) {
  p.camera.x = (p.world.x || 0) - cx; p.camera.y = (p.world.y || 0) - cy; p.camera.z = p.world.z - cz;
  p.screen.scale = CAMD / p.camera.z;
  p.screen.x = Math.round(W / 2 + p.screen.scale * p.camera.x * W / 2);
  p.screen.y = Math.round(H / 2 - p.screen.scale * p.camera.y * H / 2);
  p.screen.w = Math.round(p.screen.scale * ROAD * W / 2);
}
function poly(x1, y1, x2, y2, x3, y3, x4, y4, col) {
  ctx.fillStyle = col; ctx.beginPath(); ctx.moveTo(x1, y1); ctx.lineTo(x2, y2); ctx.lineTo(x3, y3); ctx.lineTo(x4, y4); ctx.closePath(); ctx.fill();
}

var bgOff = 0;
function drawBackground() {
  var g = ctx.createLinearGradient(0, 0, 0, H * 0.6);
  g.addColorStop(0, theme.sky[0]); g.addColorStop(1, theme.sky[1]);
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  // sun and two layers of hills that slide with the bends
  ctx.fillStyle = theme.sun; ctx.beginPath(); ctx.arc(W * 0.72 - bgOff * 0.05, H * 0.28, H * 0.09, 0, 6.3); ctx.fill();
  var l, x, y, hh;
  for (l = 0; l < 2; l++) {
    ctx.fillStyle = theme.hill[l]; ctx.beginPath(); ctx.moveTo(0, H);
    for (x = 0; x <= W + 20; x += 20) {
      hh = Math.sin((x + bgOff * (0.1 + l * 0.18)) * (0.012 + l * 0.01) + l * 2) * (12 + l * 8) + (22 + l * 12);
      y = H * 0.55 - hh; ctx.lineTo(x, y);
    }
    ctx.lineTo(W + 20, H); ctx.fill();
  }
  if (track.theme === 'neon') {
    ctx.fillStyle = '#fff'; var s; for (s = 0; s < 30; s++) ctx.fillRect((s * 97 + 13) % W, (s * 53) % (H * 0.4), 1, 1);
  }
}

function drawSeg(s1, s2, seg, fog) {
  var x1 = s1.x, y1 = s1.y, w1 = s1.w, x2 = s2.x, y2 = s2.y, w2 = s2.w, a = seg.alt;
  ctx.fillStyle = theme.grass[a]; ctx.fillRect(0, y2, W, y1 - y2);
  var r1 = w1 / Math.max(6, 2 * LANES), r2 = w2 / Math.max(6, 2 * LANES);
  poly(x1 - w1 - r1, y1, x1 - w1, y1, x2 - w2, y2, x2 - w2 - r2, y2, theme.rumble[a]);
  poly(x1 + w1 + r1, y1, x1 + w1, y1, x2 + w2, y2, x2 + w2 + r2, y2, theme.rumble[a]);
  poly(x1 - w1, y1, x1 + w1, y1, x2 + w2, y2, x2 - w2, y2, theme.road[a]);
  if (theme.lane && a) {
    var l1 = w1 / 40, l2 = w2 / 40, lw1 = w1 * 2 / LANES, lw2 = w2 * 2 / LANES, lx1 = x1 - w1 + lw1, lx2 = x2 - w2 + lw2, l;
    for (l = 1; l < LANES; lx1 += lw1, lx2 += lw2, l++) poly(lx1 - l1 / 2, y1, lx1 + l1 / 2, y1, lx2 + l2 / 2, y2, lx2 - l2 / 2, y2, theme.lane);
  }
  if (fog > 0.03) { ctx.globalAlpha = fog; ctx.fillStyle = theme.fog; ctx.fillRect(0, y2, W, y1 - y2); ctx.globalAlpha = 1; }
}

function drawCar(cx, base, pw, color, tilt, glow) {
  var ph = pw * 0.5, x = cx - pw / 2, y = base - ph;
  ctx.save(); if (tilt) { ctx.translate(cx, base); ctx.transform(1, 0, tilt * 0.08, 1, 0, 0); ctx.translate(-cx, -base); }
  ctx.fillStyle = 'rgba(0,0,0,0.35)'; ctx.fillRect(x - pw * 0.04, base - ph * 0.08, pw * 1.08, ph * 0.12);
  ctx.fillStyle = '#16161c'; ctx.fillRect(x - pw * 0.03, base - ph * 0.42, pw * 0.2, ph * 0.42); ctx.fillRect(x + pw * 0.83, base - ph * 0.42, pw * 0.2, ph * 0.42);
  ctx.fillStyle = color; ctx.fillRect(x, y + ph * 0.3, pw, ph * 0.5);
  ctx.fillStyle = shade(color, -0.25); ctx.fillRect(x, y + ph * 0.72, pw, ph * 0.12);
  ctx.fillStyle = color; ctx.fillRect(x + pw * 0.16, y, pw * 0.68, ph * 0.38);
  ctx.fillStyle = '#243040'; ctx.fillRect(x + pw * 0.22, y + ph * 0.06, pw * 0.56, ph * 0.24);
  ctx.fillStyle = '#ff2a2a'; ctx.fillRect(x + pw * 0.04, y + ph * 0.42, pw * 0.2, ph * 0.12); ctx.fillRect(x + pw * 0.76, y + ph * 0.42, pw * 0.2, ph * 0.12);
  if (glow) { ctx.fillStyle = '#ffb030'; ctx.fillRect(x + pw * 0.38, base - ph * 0.14, pw * 0.24, ph * 0.12); }
  ctx.restore();
}
function shade(hex, f) {
  var n = parseInt(hex.slice(1), 16), r = n >> 16, g = (n >> 8) & 255, b = n & 255;
  function c(v) { return Math.max(0, Math.min(255, Math.round(v + 255 * f))); }
  return 'rgb(' + c(r) + ',' + c(g) + ',' + c(b) + ')';
}

function drawSprite(sp, scale, sx, sy, clipY) {
  var u = scale * W / 2, x = sx + scale * sp.offset * ROAD * W / 2, h, w;
  if (clipY !== null && clipY < sy) { ctx.save(); ctx.beginPath(); ctx.rect(0, 0, W, clipY); ctx.clip(); }
  switch (sp.type) {
    case 'palm':
      h = 900 * u; ctx.fillStyle = '#8a5a2a'; ctx.fillRect(x - 28 * u, sy - h, 56 * u, h);
      ctx.fillStyle = '#1fa84a'; ctx.beginPath(); ctx.ellipse(x, sy - h, 260 * u, 90 * u, 0, 0, 6.3); ctx.fill();
      ctx.fillStyle = '#188a3c'; ctx.beginPath(); ctx.ellipse(x, sy - h - 50 * u, 140 * u, 80 * u, 0, 0, 6.3); ctx.fill(); break;
    case 'bush':
      ctx.fillStyle = '#1b8c3e'; ctx.beginPath(); ctx.ellipse(x, sy - 110 * u, 190 * u, 120 * u, 0, 0, 6.3); ctx.fill(); break;
    case 'pine':
      h = 1100 * u; ctx.fillStyle = '#4a3320'; ctx.fillRect(x - 25 * u, sy - 220 * u, 50 * u, 220 * u);
      ctx.fillStyle = '#1f5a2a'; ctx.beginPath(); ctx.moveTo(x - 230 * u, sy - 180 * u); ctx.lineTo(x + 230 * u, sy - 180 * u); ctx.lineTo(x, sy - h); ctx.fill();
      ctx.fillStyle = '#2a7236'; ctx.beginPath(); ctx.moveTo(x - 170 * u, sy - 500 * u); ctx.lineTo(x + 170 * u, sy - 500 * u); ctx.lineTo(x, sy - h - 60 * u); ctx.fill(); break;
    case 'rock':
      ctx.fillStyle = '#7d7468'; ctx.beginPath(); ctx.ellipse(x, sy - 120 * u, 200 * u, 130 * u, 0, 0, 6.3); ctx.fill();
      ctx.fillStyle = '#948a7c'; ctx.beginPath(); ctx.ellipse(x - 40 * u, sy - 160 * u, 110 * u, 70 * u, 0, 0, 6.3); ctx.fill(); break;
    case 'sign':
      ctx.fillStyle = '#d0d0d0'; ctx.fillRect(x - 12 * u, sy - 520 * u, 24 * u, 520 * u);
      ctx.fillStyle = sp.color || '#ffcc00'; ctx.fillRect(x - 150 * u, sy - 760 * u, 300 * u, 260 * u);
      ctx.fillStyle = 'rgba(0,0,0,0.6)'; ctx.fillRect(x - 100 * u, sy - 690 * u, 200 * u, 40 * u); break;
    case 'lamp':
      ctx.fillStyle = '#2a2440'; ctx.fillRect(x - 14 * u, sy - 800 * u, 28 * u, 800 * u);
      ctx.fillStyle = sp.color; ctx.fillRect(x - 70 * u, sy - 830 * u, 140 * u, 36 * u);
      ctx.globalAlpha = 0.25; ctx.beginPath(); ctx.arc(x, sy - 810 * u, 180 * u, 0, 6.3); ctx.fill(); ctx.globalAlpha = 1; break;
    case 'tower':
      ctx.fillStyle = '#17123a'; ctx.fillRect(x - 220 * u, sy - 1900 * u, 440 * u, 1900 * u);
      ctx.fillStyle = sp.color; var r; for (r = 0; r < 7; r++) { ctx.fillRect(x - 160 * u, sy - (240 + r * 240) * u, 90 * u, 70 * u); ctx.fillRect(x + 40 * u, sy - (240 + r * 240) * u, 90 * u, 70 * u); }
      break;
  }
  if (clipY !== null && clipY < sy) ctx.restore();
}

function render() {
  var base = findSeg(pos), bp = pctRem(pos, SEG), pSeg = findSeg(pos + PLAYERZ), pp = pctRem(pos + PLAYERZ, SEG);
  var playerY = interp(pSeg.p1.world.y, pSeg.p2.world.y, pp);
  var maxy = H, x = 0, dx = -(base.curve * bp), n, seg, i, k, c, sp, fog;
  bgOff += base.curve * (speed / MAXSPD) * 3; drawBackground();
  var sx = shake ? (Math.random() - 0.5) * 4 : 0, sy = shake ? (Math.random() - 0.5) * 3 : 0;
  ctx.save(); ctx.translate(sx, sy);
  for (n = 0; n < DRAW; n++) {
    seg = segs[(base.index + n) % segs.length];
    seg.looped = seg.index < base.index;
    fog = 1 - 1 / Math.pow(2.718, (n / DRAW) * (n / DRAW) * 4.5);
    project(seg.p1, px * ROAD - x, playerY + CAMH, pos - (seg.looped ? trackLen : 0));
    project(seg.p2, px * ROAD - x - dx, playerY + CAMH, pos - (seg.looped ? trackLen : 0));
    x += dx; dx += seg.curve;
    seg.clip = maxy;
    if (seg.p1.camera.z <= CAMD || seg.p2.screen.y >= seg.p1.screen.y || seg.p2.screen.y >= maxy) continue;
    drawSeg(seg.p1.screen, seg.p2.screen, seg, fog);
    maxy = seg.p1.screen.y;
  }
  for (n = DRAW - 1; n > 0; n--) {
    seg = segs[(base.index + n) % segs.length];
    for (i = 0; i < seg.cars.length; i++) {
      c = seg.cars[i];
      var sc = interp(seg.p1.screen.scale, seg.p2.screen.scale, pctRem(c.z, SEG));
      var cxp = interp(seg.p1.screen.x, seg.p2.screen.x, pctRem(c.z, SEG)) + sc * c.offset * ROAD * W / 2;
      var cyp = interp(seg.p1.screen.y, seg.p2.screen.y, pctRem(c.z, SEG));
      if (cyp > seg.clip + 1) { ctx.save(); ctx.beginPath(); ctx.rect(0, 0, W, seg.clip); ctx.clip(); drawCar(cxp, cyp, CARW * ROAD * sc * W / 2, c.color, 0, false); ctx.restore(); }
      else drawCar(cxp, cyp, CARW * ROAD * sc * W / 2, c.color, 0, false);
    }
    for (i = 0; i < seg.sprites.length; i++) {
      sp = seg.sprites[i];
      drawSprite(sp, seg.p1.screen.scale, seg.p1.screen.x, seg.p1.screen.y, seg.clip);
    }
  }
  ctx.restore();
  // the player: the car leans with the steering and bounces with the road
  var psc = CAMD / PLAYERZ, bounce = (Math.random() - 0.5) * (speed / MAXSPD) * 1.5 * (shake ? 3 : 1);
  var pw = CARW * ROAD * psc * W / 2;
  if (skid > 0.2) { ctx.fillStyle = 'rgba(230,230,230,' + (0.3 * skid) + ')'; ctx.fillRect(W / 2 - pw * 0.7, H - 26, pw * 0.4, 8); ctx.fillRect(W / 2 + pw * 0.3, H - 26, pw * 0.4, 8); }
  drawCar(W / 2, H - 14 + bounce, pw, boostOn > 0 ? '#ff5a1f' : '#e63946', steer * (skid > 0.2 ? 1.6 : 1), boostOn > 0);
  if (boostOn > 0) { ctx.fillStyle = 'rgba(255,170,40,0.5)'; ctx.fillRect(W / 2 - 10, H - 12, 20, 10 + Math.random() * 10); }
}

// ---- HUD and menus ----
function text(t, x, y, size, col, align) { ctx.font = 'bold ' + size + 'px "Segoe UI",sans-serif'; ctx.fillStyle = col || '#fff'; ctx.textAlign = align || 'left'; ctx.fillText(t, x, y); }
function shadowText(t, x, y, size, col, align) { text(t, x + 1, y + 1, size, 'rgba(0,0,0,0.7)', align); text(t, x, y, size, col, align); }
function fmt(t) { var m = Math.floor(t / 60), s = t - m * 60; return m + ':' + (s < 10 ? '0' : '') + s.toFixed(2); }

function hud() {
  var kmh = Math.round(speed / MAXSPD * 260);
  shadowText(kmh + '', W - 14, H - 34, 34, boostOn > 0 ? '#ffa030' : '#fff', 'right'); shadowText('km/h', W - 14, H - 14, 13, '#ddd', 'right');
  var m = track.kind === 'circuit';
  shadowText(m ? 'VOLTA ' + Math.min(lap, track.laps) + '/' + track.laps : 'ETAPA', 12, 24, 17, '#fff');
  shadowText(m ? 'POS ' + ranking() + '/' + (cars.length + 1) : Math.round(pos / trackLen * 100) + '%', 12, 46, 17, '#ffd23c');
  if (m) shadowText(fmt(raceTime), W - 12, 24, 17, '#fff', 'right');
  else shadowText('TEMPO ' + Math.ceil(timeLeft), W - 12, 24, 20, timeLeft < 10 ? '#ff5a5a' : '#fff', 'right');
  // turbo meter
  ctx.fillStyle = 'rgba(0,0,0,0.5)'; ctx.fillRect(W / 2 - 50, 10, 100, 8);
  ctx.fillStyle = boost > 0.25 ? '#ffa030' : '#4fc3ff'; ctx.fillRect(W / 2 - 50, 10, 100 * boost, 8);
  if (msgT > 0 && msg) shadowText(msg, W / 2, H * 0.36, 26, '#fff', 'center');
  if (state === 'ready') shadowText(countdown > 0.8 ? Math.ceil(countdown - 0.2) + '' : 'GO', W / 2, H * 0.45, 64, '#ffd23c', 'center');
  // touch buttons
  btn(46, H - 46, 'TRAVAR', touch.brake); btn(W - 46 - 70, H - 46, 'TURBO', touch.turbo || boost > 0.25);
}
function btn(x, y, label, on) {
  ctx.globalAlpha = on ? 0.55 : 0.25; ctx.fillStyle = '#fff'; ctx.beginPath(); ctx.arc(x, y, 28, 0, 6.3); ctx.fill(); ctx.globalAlpha = 1;
  text(label, x, y + 4, 10, '#fff', 'center');
}

var uiBtns = [];
function menu() {
  var g = ctx.createLinearGradient(0, 0, 0, H); g.addColorStop(0, '#1b0a40'); g.addColorStop(1, '#ff4d6d');
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  ctx.fillStyle = 'rgba(255,255,255,0.06)'; var i; for (i = 0; i < 12; i++) ctx.fillRect(0, H * 0.55 + i * i * 1.6, W, 2 + i * 0.4);
  shadowText('PISTA 95', W / 2, 52, 40, '#ffd23c', 'center');
  shadowText('toca numa corrida', W / 2, 74, 13, '#fff', 'center');
  uiBtns = [];
  for (i = 0; i < TRACKS.length; i++) {
    var t = TRACKS[i], bw = Math.min(W - 40, 360), bx = (W - bw) / 2, by = 92 + i * 52;
    ctx.fillStyle = 'rgba(0,0,0,0.45)'; ctx.fillRect(bx, by, bw, 44);
    ctx.fillStyle = ['#ffd23c', '#ff9a3c', '#00e5ff'][i]; ctx.fillRect(bx, by, 5, 44);
    text(t.name, bx + 16, by + 20, 16, '#fff');
    text((t.kind === 'circuit' ? t.laps + ' voltas, ' + (t.rivals + 1) + ' carros' : 'etapa contra o relógio, terra') + (best[t.id] ? '   melhor ' + fmt(best[t.id]) : ''), bx + 16, by + 37, 11, '#ddd');
    uiBtns.push({ x: bx, y: by, w: bw, h: 44, f: (function (n) { return function () { startRace(n); }; })(i) });
  }
}

function overlay(title, lines, hint) {
  ctx.fillStyle = 'rgba(0,0,0,0.6)'; ctx.fillRect(0, 0, W, H);
  shadowText(title, W / 2, 70, 34, '#ffd23c', 'center');
  var i; for (i = 0; i < lines.length; i++) shadowText(lines[i], W / 2, 108 + i * 24, 17, '#fff', 'center');
  shadowText(hint, W / 2, H - 28, 13, '#ccc', 'center');
}

function draw() {
  if (state === 'menu') { menu(); return; }
  render();
  hud();
  if (state === 'pause') { overlay('PAUSA', ['toca para continuar'], 'volta atrás: menu'); }
  if (state === 'end') {
    var f = finishInfo, lines = [];
    if (f.timeout) lines.push('Sem tempo!');
    else { lines.push(track.kind === 'circuit' ? 'Posição ' + f.place + ' de ' + (cars.length + 1) : 'Etapa concluída'); lines.push('Tempo ' + fmt(f.time)); if (track.kind === 'circuit' && bestLap) lines.push('Melhor volta ' + fmt(bestLap)); if (f.record) lines.push('RECORDE!'); }
    overlay(f.timeout ? 'FIM' : (f.place === 1 || track.kind === 'rally' ? 'VITÓRIA' : 'FIM'), lines, 'toca para o menu');
  }
}

// ---- engine sound ----
var ac = null, osc = null, gain = null;
function audio() {
  if (ac) return;
  try {
    ac = new (window.AudioContext || window.webkitAudioContext)();
    osc = ac.createOscillator(); gain = ac.createGain(); osc.type = 'sawtooth'; gain.gain.value = 0; osc.connect(gain); gain.connect(ac.destination); osc.start();
  } catch (e) { ac = null; }
}
function sound() {
  if (!ac) return;
  var run = state === 'play' || state === 'ready';
  osc.frequency.value = 55 + (speed / MAXSPD) * 150 + (boostOn > 0 ? 40 : 0);
  gain.gain.value = run ? 0.025 : 0;
}

// ---- input ----
var pointers = {};
function zones() {
  touch.l = touch.r = touch.brake = touch.turbo = 0;
  var id, p;
  for (id in pointers) {
    p = pointers[id];
    var dB = Math.hypot(p.x - 46, p.y - (H - 46)), dT = Math.hypot(p.x - (W - 116), p.y - (H - 46));
    if (dB < 40) touch.brake = 1; else if (dT < 40) touch.turbo = 1; else if (p.x < W / 2) touch.l = 1; else touch.r = 1;
  }
}
function pt(e) { var r = cv.getBoundingClientRect(); return { x: (e.clientX - r.left) / r.width * W, y: (e.clientY - r.top) / r.height * H }; }
cv.addEventListener('pointerdown', function (e) {
  audio(); var p = pt(e); e.preventDefault();
  if (state === 'menu') { var i, b; for (i = 0; i < uiBtns.length; i++) { b = uiBtns[i]; if (p.x >= b.x && p.x <= b.x + b.w && p.y >= b.y && p.y <= b.y + b.h) { b.f(); return; } } return; }
  if (state === 'pause') { state = 'play'; return; }
  if (state === 'end') { state = 'menu'; return; }
  pointers[e.pointerId] = p; zones();
});
cv.addEventListener('pointermove', function (e) { if (pointers[e.pointerId]) { pointers[e.pointerId] = pt(e); zones(); } });
function up(e) { delete pointers[e.pointerId]; zones(); }
cv.addEventListener('pointerup', up); cv.addEventListener('pointercancel', up);
addEventListener('keydown', function (e) {
  audio();
  if (e.key === 'ArrowLeft' || e.key === 'a') keys.l = 1; if (e.key === 'ArrowRight' || e.key === 'd') keys.r = 1;
  if (e.key === 'ArrowDown' || e.key === 's') keys.brake = 1; if (e.key === ' ' || e.key === 'Shift') keys.turbo = 1;
  if (e.key === 'Escape') window.gameBack();
  if (state === 'end' && e.key === 'Enter') state = 'menu';
});
addEventListener('keyup', function (e) {
  if (e.key === 'ArrowLeft' || e.key === 'a') keys.l = 0; if (e.key === 'ArrowRight' || e.key === 'd') keys.r = 0;
  if (e.key === 'ArrowDown' || e.key === 's') keys.brake = 0; if (e.key === ' ' || e.key === 'Shift') keys.turbo = 0;
});

// ---- the host page's hooks: the back button and leaving the app ----
window.gamePause = function () { if (state === 'play') state = 'pause'; };
// true when the game took the back press itself; false means the host may close the app
window.gameBack = function () {
  if (state === 'play') { state = 'pause'; return true; }
  if (state === 'pause' || state === 'ready' || state === 'end') { state = 'menu'; return true; }
  return false;
};
window.pista = { state: function () { return state; } };

// ---- loop ----
var last = 0, acc = 0;
function frame(t) {
  requestAnimationFrame(frame);
  var dt = Math.min(0.1, (t - last) / 1000); last = t; acc += dt;
  if (state === 'ready' || state === 'play') { while (acc >= STEP) { update(STEP); acc -= STEP; } } else { acc = 0; if (state !== 'menu') update(0); }
  draw(); sound();
}
build(TRACKS[0]);
requestAnimationFrame(frame);
})();
