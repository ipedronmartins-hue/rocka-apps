// Marginal: core. One shared object, G, holds the canvas, the small maths helpers, the input and the sound.
(function () {
'use strict';
var G = window.G = {};
var cv = document.getElementById('c'), ctx = cv.getContext('2d', { alpha: false });
G.cv = cv; G.ctx = ctx; G.W = 640; G.H = 360; G.t = 0;

function fit() {
  var a = innerWidth / Math.max(1, innerHeight);
  G.H = G.low ? 270 : 360; G.W = Math.max(390, Math.min(820, Math.round(G.H * a)));
  cv.width = G.W; cv.height = G.H; cv.style.width = innerWidth + 'px'; cv.style.height = innerHeight + 'px';
  if (G.onResize) G.onResize();
}
G.fit = fit; fit(); addEventListener('resize', fit);

// ---- maths ----
G.clamp = function (v, a, b) { return v < a ? a : (v > b ? b : v); };
G.lerp = function (a, b, t) { return a + (b - a) * t; };
G.dist = function (x1, y1, x2, y2) { var dx = x2 - x1, dy = y2 - y1; return Math.sqrt(dx * dx + dy * dy); };
G.angDiff = function (a, b) { var d = (b - a) % 6.283185307; if (d > 3.141592653) d -= 6.283185307; if (d < -3.141592653) d += 6.283185307; return d; };
G.rng = function (seed) {
  var s = seed >>> 0;
  return function () { s += 0x6D2B79F5; var t = s; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
};
G.rand = function (a, b) { return a + Math.random() * (b - a); };
G.pick = function (arr) { return arr[Math.floor(Math.random() * arr.length)]; };
G.rr = function (c, x, y, w, h, r) {
  r = Math.min(r, w / 2, h / 2);
  c.beginPath(); c.moveTo(x + r, y); c.lineTo(x + w - r, y); c.arcTo(x + w, y, x + w, y + r, r); c.lineTo(x + w, y + h - r); c.arcTo(x + w, y + h, x + w - r, y + h, r);
  c.lineTo(x + r, y + h); c.arcTo(x, y + h, x, y + h - r, r); c.lineTo(x, y + r); c.arcTo(x, y, x + r, y, r); c.closePath();
};
G.shade = function (hex, f) {
  var n = parseInt(hex.slice(1), 16), r = n >> 16, g = (n >> 8) & 255, b = n & 255;
  function k(v) { return Math.max(0, Math.min(255, Math.round(v + 255 * f))); }
  return 'rgb(' + k(r) + ',' + k(g) + ',' + k(b) + ')';
};
G.fmt = function (t) { t = Math.max(0, t); var m = Math.floor(t / 60), s = Math.floor(t % 60); return m + ':' + (s < 10 ? '0' : '') + s; };
G.store = {
  get: function (k, d) { try { var v = localStorage.getItem('marginal.' + k); return v === null ? d : JSON.parse(v); } catch (e) { return d; } },
  set: function (k, v) { try { localStorage.setItem('marginal.' + k, JSON.stringify(v)); } catch (e) {} }
};

// ---- input: a drag on the left steers, buttons on the right drive; the keyboard does the same ----
var inp = G.input = { steer: 0, gas: 0, brake: 0, hand: 0, force: null };
var pointers = {}, keys = {}, steerStart = {};
function buttons() {
  var W = G.W, H = G.H;
  return { gas: { x: W - 62, y: H - 64, r: 46 }, brake: { x: W - 152, y: H - 46, r: 34 }, hand: { x: W - 62, y: H - 160, r: 30 } };
}
G.buttons = buttons;
G.touchDown = {};
function pt(e) { var r = cv.getBoundingClientRect(); return { x: (e.clientX - r.left) / r.width * G.W, y: (e.clientY - r.top) / r.height * G.H }; }
function recompute() {
  var b = buttons(), id, p, gas = 0, brake = 0, hand = 0, steer = 0;
  G.touchDown = {};
  for (id in pointers) {
    p = pointers[id];
    if (G.dist(p.x, p.y, b.gas.x, b.gas.y) < b.gas.r + 10) { gas = 1; G.touchDown.gas = 1; }
    else if (G.dist(p.x, p.y, b.brake.x, b.brake.y) < b.brake.r + 10) { brake = 1; G.touchDown.brake = 1; }
    else if (G.dist(p.x, p.y, b.hand.x, b.hand.y) < b.hand.r + 10) { hand = 1; G.touchDown.hand = 1; }
    else if (p.x < G.W * 0.55) { var s0 = steerStart[id]; if (s0) steer = G.clamp((p.x - s0.x) / 46, -1, 1); }
  }
  inp.tGas = gas; inp.tBrake = brake; inp.tHand = hand; inp.tSteer = steer;
}
cv.addEventListener('pointerdown', function (e) {
  if (G.audio) G.audio.init();
  var p = pt(e); e.preventDefault();
  if (G.onTap && G.onTap(p.x, p.y)) return;
  pointers[e.pointerId] = p; if (p.x < G.W * 0.55) steerStart[e.pointerId] = { x: p.x, y: p.y };
  try { cv.setPointerCapture(e.pointerId); } catch (x) {}
  recompute();
});
cv.addEventListener('pointermove', function (e) { if (pointers[e.pointerId]) { pointers[e.pointerId] = pt(e); recompute(); } });
function up(e) { delete pointers[e.pointerId]; delete steerStart[e.pointerId]; recompute(); }
cv.addEventListener('pointerup', up); cv.addEventListener('pointercancel', up);
G.steerAnchor = function () { var id; for (id in steerStart) return { s: steerStart[id], p: pointers[id] }; return null; };
addEventListener('keydown', function (e) {
  if (G.audio) G.audio.init();
  keys[e.key] = 1;
  if (e.key === 'Escape' && window.gameBack) window.gameBack();
  if (G.onKey) G.onKey(e.key);
});
addEventListener('keyup', function (e) { keys[e.key] = 0; });
inp.update = function () {
  if (inp.force) { inp.steer = inp.force.steer || 0; inp.gas = inp.force.gas || 0; inp.brake = inp.force.brake || 0; inp.hand = inp.force.hand || 0; return; }
  var ks = (keys.ArrowRight || keys.d ? 1 : 0) - (keys.ArrowLeft || keys.a ? 1 : 0);
  var target = ks !== 0 ? ks : (inp.tSteer || 0);
  inp.steer += (target - inp.steer) * Math.min(1, 12 * (1 / 60));
  inp.gas = (keys.ArrowUp || keys.w || inp.tGas) ? 1 : 0;
  inp.brake = (keys.ArrowDown || keys.s || inp.tBrake) ? 1 : 0;
  inp.hand = (keys[' '] || inp.tHand) ? 1 : 0;
};

// ---- sound: all synthesised, nothing to load ----
var A = G.audio = { ac: null };
A.init = function () {
  if (A.ac) { if (A.ac.state === 'suspended') try { A.ac.resume(); } catch (e) {} return; }
  try {
    var ac = A.ac = new (window.AudioContext || window.webkitAudioContext)();
    A.master = ac.createGain(); A.master.gain.value = 0.7; A.master.connect(ac.destination);
    // engine: two detuned oscillators through a low-pass filter
    A.e1 = ac.createOscillator(); A.e2 = ac.createOscillator(); A.e1.type = 'sawtooth'; A.e2.type = 'square';
    A.ef = ac.createBiquadFilter(); A.ef.type = 'lowpass'; A.ef.frequency.value = 600; A.eg = ac.createGain(); A.eg.gain.value = 0;
    A.e1.connect(A.ef); A.e2.connect(A.ef); A.ef.connect(A.eg); A.eg.connect(A.master); A.e1.start(); A.e2.start();
    // white noise, shared by the squeal and the crashes
    var len = ac.sampleRate, buf = ac.createBuffer(1, len, ac.sampleRate), d = buf.getChannelData(0), i;
    for (i = 0; i < len; i++) d[i] = Math.random() * 2 - 1;
    A.noise = buf;
    A.sq = ac.createBufferSource(); A.sq.buffer = buf; A.sq.loop = true;
    A.sqf = ac.createBiquadFilter(); A.sqf.type = 'bandpass'; A.sqf.frequency.value = 1700; A.sqf.Q.value = 3; A.sqg = ac.createGain(); A.sqg.gain.value = 0;
    A.sq.connect(A.sqf); A.sqf.connect(A.sqg); A.sqg.connect(A.master); A.sq.start();
    // siren: a triangle wave that swings between two notes
    A.s1 = ac.createOscillator(); A.s1.type = 'triangle'; A.sg = ac.createGain(); A.sg.gain.value = 0; A.s1.connect(A.sg); A.sg.connect(A.master); A.s1.start();
  } catch (e) { A.ac = null; }
};
A.engine = function (frac, gas, on) {
  if (!A.ac) return;
  var t = A.ac.currentTime;
  var f = 48 + frac * 150 + (gas ? 10 : 0);
  A.e1.frequency.setTargetAtTime(f, t, 0.05); A.e2.frequency.setTargetAtTime(f * 1.5, t, 0.05);
  A.ef.frequency.setTargetAtTime(350 + frac * 900 + (gas ? 300 : 0), t, 0.08);
  A.eg.gain.setTargetAtTime(on ? 0.05 + frac * 0.04 : 0, t, 0.1);
};
A.squeal = function (level) { if (A.ac) A.sqg.gain.setTargetAtTime(G.clamp(level, 0, 1) * 0.07, A.ac.currentTime, 0.05); };
A.siren = function (level) {
  if (!A.ac) return;
  var t = A.ac.currentTime, ph = (G.t * 1.6) % 1;
  A.s1.frequency.setTargetAtTime(ph < 0.5 ? 640 : 860, t, 0.03);
  A.sg.gain.setTargetAtTime(G.clamp(level, 0, 1) * 0.045, t, 0.1);
};
A.crash = function (power) {
  if (!A.ac) return;
  var ac = A.ac, s = ac.createBufferSource(), f = ac.createBiquadFilter(), g = ac.createGain(), t = ac.currentTime;
  s.buffer = A.noise; f.type = 'lowpass'; f.frequency.value = 500 + power * 1500; g.gain.setValueAtTime(G.clamp(power, 0.1, 1) * 0.35, t); g.gain.exponentialRampToValueAtTime(0.001, t + 0.35);
  s.connect(f); f.connect(g); g.connect(A.master); s.start(t, Math.random() * 0.5, 0.4);
};
A.tone = function (freq, dur, vol, type) {
  if (!A.ac) return;
  var ac = A.ac, o = ac.createOscillator(), g = ac.createGain(), t = ac.currentTime;
  o.type = type || 'sine'; o.frequency.setValueAtTime(freq, t); g.gain.setValueAtTime(vol || 0.1, t); g.gain.exponentialRampToValueAtTime(0.001, t + dur);
  o.connect(g); g.connect(A.master); o.start(t); o.stop(t + dur);
};
A.ding = function () { A.tone(880, 0.25, 0.1); setTimeout(function () { A.tone(1320, 0.35, 0.1); }, 110); };
A.fail = function () { A.tone(220, 0.5, 0.12, 'sawtooth'); setTimeout(function () { A.tone(165, 0.7, 0.12, 'sawtooth'); }, 180); };
A.quiet = function () { if (A.ac) { A.eg.gain.setTargetAtTime(0, A.ac.currentTime, 0.05); A.sqg.gain.setTargetAtTime(0, A.ac.currentTime, 0.05); A.sg.gain.setTargetAtTime(0, A.ac.currentTime, 0.05); } };
})();
