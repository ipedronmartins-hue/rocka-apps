// Marginal: what is drawn over the world: the title, the call before a job, the HUD, the minimap, the pause and result screens.
(function () {
'use strict';
var ctx = G.ctx, FONT = '"Segoe UI",sans-serif', hit = [], brief = { idx: 0, chars: 0 };
var ui = G.ui = {};

function txt(t, x, y, size, col, align, weight) { ctx.font = (weight || 'bold') + ' ' + size + 'px ' + FONT; ctx.fillStyle = col || '#fff'; ctx.textAlign = align || 'left'; ctx.fillText(t, x, y); }
function stxt(t, x, y, size, col, align, weight) { txt(t, x + 1, y + 1, size, 'rgba(0,0,0,0.75)', align, weight); txt(t, x, y, size, col, align, weight); }
function wrap(t, maxW, size) {
  ctx.font = 'normal ' + size + 'px ' + FONT;
  var words = t.split(' '), lines = [], cur = '', k, test;
  for (k = 0; k < words.length; k++) { test = cur ? cur + ' ' + words[k] : words[k]; if (ctx.measureText(test).width > maxW && cur) { lines.push(cur); cur = words[k]; } else cur = test; }
  if (cur) lines.push(cur);
  return lines;
}
function panel(x, y, w, h, a, r) { ctx.fillStyle = 'rgba(8,10,20,' + (a === undefined ? 0.62 : a) + ')'; G.rr(ctx, x, y, w, h, r === undefined ? 10 : r); ctx.fill(); }
function star(cx, cy, r, fill) {
  ctx.beginPath(); var k; for (k = 0; k < 10; k++) { var a = -1.5708 + k * 0.6283, rr = k % 2 ? r * 0.45 : r; ctx.lineTo(cx + Math.cos(a) * rr, cy + Math.sin(a) * rr); } ctx.closePath();
  ctx.fillStyle = fill; ctx.fill(); ctx.strokeStyle = 'rgba(0,0,0,0.6)'; ctx.lineWidth = 1; ctx.stroke();
}
function button(x, y, w, h, label, primary) {
  var g = ctx.createLinearGradient(0, y, 0, y + h);
  if (primary) { g.addColorStop(0, '#ffdf5a'); g.addColorStop(1, '#f0a81c'); } else { g.addColorStop(0, 'rgba(255,255,255,0.18)'); g.addColorStop(1, 'rgba(255,255,255,0.08)'); }
  ctx.fillStyle = g; G.rr(ctx, x, y, w, h, 12); ctx.fill();
  if (!primary) { ctx.strokeStyle = 'rgba(255,255,255,0.35)'; ctx.lineWidth = 1; G.rr(ctx, x + 0.5, y + 0.5, w - 1, h - 1, 12); ctx.stroke(); }
  txt(label, x + w / 2, y + h / 2 + 6, 17, primary ? '#1a1300' : '#fff', 'center');
}

// ---- title ----
var CARDCOL = ['#ff4d6d', '#4fc3ff', '#ffd23c', '#ff9a3c', '#c64dff', '#7dff6a'];
function drawTitle() {
  var W = G.W, H = G.H, k;
  var g = ctx.createLinearGradient(0, 0, 0, H); g.addColorStop(0, 'rgba(4,6,20,0.7)'); g.addColorStop(0.5, 'rgba(4,6,20,0.32)'); g.addColorStop(1, 'rgba(4,6,20,0.75)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
  ctx.save(); ctx.shadowColor = '#ff2d95'; ctx.shadowBlur = 18; txt('MARGINAL', W / 2, 62, 50, '#ffffff', 'center', '900'); ctx.restore();
  txt('MARGINAL', W / 2, 62, 50, 'rgba(255,255,255,0.92)', 'center', '900');
  ctx.fillStyle = '#00e5ff'; ctx.fillRect(W / 2 - 60, 72, 120, 3);
  txt('uma cidade, uma noite, uma fuga', W / 2, 94, 13, '#c9d3ff', 'center', 'normal');
  hit = [];
  var cw = Math.min(300, (W - 60) / 2), ch = 58, x0 = (W - (cw * 2 + 14)) / 2, y0 = 112, medals = G.store.get('medals', {});
  for (k = 0; k < G.missions.length; k++) {
    var m = G.missions[k], x = x0 + (k % 2) * (cw + 14), y = y0 + Math.floor(k / 2) * (ch + 10);
    panel(x, y, cw, ch, 0.66, 12);
    ctx.fillStyle = CARDCOL[k % 6]; G.rr(ctx, x, y, 6, ch, 3); ctx.fill();
    txt(m.name, x + 18, y + 24, 16, '#fff');
    txt(m.sub, x + 18, y + 44, 11.5, '#aab4d8', 'left', 'normal');
    var md = medals[m.id] || 0, q;
    for (q = 0; q < 3; q++) { ctx.fillStyle = q < md ? ['#cd7f32', '#c8d0da', '#ffd23c'][Math.max(0, md - 1)] : 'rgba(255,255,255,0.12)'; ctx.beginPath(); ctx.arc(x + cw - 18 - q * 16, y + 16, 5.5, 0, 6.3); ctx.fill(); }
    hit.push({ x: x, y: y, w: cw, h: ch, f: (function (n) { return function () { brief.idx = n; brief.chars = 0; G.state = 'brief'; }; })(k) });
  }
  stxt('toca numa missão', W / 2, H - 14, 12, '#9fb0ff', 'center', 'normal');
}

// ---- the call before a job ----
function drawBrief(dt) {
  var W = G.W, H = G.H, m = G.missions[brief.idx], all = m.brief.join('\n');
  ctx.fillStyle = 'rgba(2,4,14,0.78)'; ctx.fillRect(0, 0, W, H);
  ctx.fillStyle = '#000'; ctx.fillRect(0, 0, W, 34); ctx.fillRect(0, H - 34, W, 34);
  stxt(m.name.toUpperCase(), 22, 24, 17, '#ffd23c');
  txt('chamada', W - 22, 23, 12, '#7f8cc4', 'right', 'normal');
  brief.chars = Math.min(all.length, brief.chars + 55 * dt);
  var shown = all.substr(0, Math.floor(brief.chars)), paras = shown.split('\n'), y = 82, k, lines, l;
  panel(18, 50, W - 36, H - 110, 0.55, 14);
  for (k = 0; k < paras.length; k++) {
    lines = wrap(paras[k], W - 80, 16);
    for (l = 0; l < lines.length; l++) { txt(lines[l], 38, y, 16, '#e8ecff', 'left', 'normal'); y += 22; }
    y += 8;
  }
  var done = brief.chars >= all.length;
  if (done) { ctx.globalAlpha = 0.6 + 0.4 * Math.sin(G.t * 5); button(W / 2 - 90, H - 82, 180, 40, 'COMEÇAR', true); ctx.globalAlpha = 1; }
  else txt('toca para saltar', W / 2, H - 56, 12, '#7f8cc4', 'center', 'normal');
  txt('esquerda: arrastar para virar   direita: acelerar, travar, mão', W / 2, H - 12, 11, '#6f7bb0', 'center', 'normal');
}

// ---- in play ----
function drawControls() {
  var b = G.buttons(), d = G.touchDown, a = G.steerAnchor();
  function circle(o, label, on, col) {
    ctx.globalAlpha = on ? 0.62 : 0.32; ctx.fillStyle = col; ctx.beginPath(); ctx.arc(o.x, o.y, o.r, 0, 6.3); ctx.fill();
    ctx.globalAlpha = 0.85; ctx.strokeStyle = '#fff'; ctx.lineWidth = 2; ctx.beginPath(); ctx.arc(o.x, o.y, o.r, 0, 6.3); ctx.stroke(); ctx.globalAlpha = 1;
    txt(label, o.x, o.y + 4, o.r > 40 ? 13 : 10.5, '#fff', 'center');
  }
  circle(b.gas, 'ACEL', d.gas, '#2bd96b'); circle(b.brake, 'TRAVÃO', d.brake, '#ff4d4d'); circle(b.hand, 'MÃO', d.hand, '#ffb02e');
  if (a && a.p) {
    ctx.globalAlpha = 0.35; ctx.strokeStyle = '#fff'; ctx.lineWidth = 3; ctx.beginPath(); ctx.arc(a.s.x, a.s.y, 46, 0, 6.3); ctx.stroke();
    ctx.globalAlpha = 0.7; ctx.fillStyle = '#fff'; ctx.beginPath(); ctx.arc(G.clamp(a.p.x, a.s.x - 46, a.s.x + 46), a.s.y, 16, 0, 6.3); ctx.fill(); ctx.globalAlpha = 1;
  } else {
    ctx.globalAlpha = 0.22; txt('◄  VIRAR  ►', 96, G.H - 30, 13, '#fff', 'center'); ctx.globalAlpha = 1;
  }
}
function drawMinimap() {
  var R = 54, cx = 66, cy = G.H - 66, p = G.player, s = G.miniScale, range = 760, sw = range * 2 * s;
  ctx.save(); ctx.beginPath(); ctx.arc(cx, cy, R, 0, 6.3); ctx.clip();
  ctx.fillStyle = '#0d1a2b'; ctx.fillRect(cx - R, cy - R, R * 2, R * 2);
  var sx = (p.x + G.RW / 2) * s - sw / 2, sy = (p.y + G.RW / 2) * s - sw / 2;
  ctx.drawImage(G.mini, sx, sy, sw, sw, cx - R, cy - R, R * 2, R * 2);
  var k, c, f = R / range;
  function blip(x, y, col, r) { var dx = (x - p.x) * f, dy = (y - p.y) * f, d = Math.sqrt(dx * dx + dy * dy); if (d > R - 4) { dx *= (R - 4) / d; dy *= (R - 4) / d; } ctx.fillStyle = col; ctx.beginPath(); ctx.arc(cx + dx, cy + dy, r, 0, 6.3); ctx.fill(); }
  for (k = 0; k < G.cars.length; k++) { c = G.cars[k]; if (c.type === 'cop' && !c.dead) blip(c.x, c.y, (G.t * 7 + c.flash) % 2 < 1 ? '#ff3b30' : '#3b82ff', 3); }
  var hud = G.mission && G.mission.def.hud(G.mission);
  if (hud && hud.at) blip(hud.at.x, hud.at.y, '#ffd23c', 4.5);
  ctx.restore();
  ctx.strokeStyle = 'rgba(255,255,255,0.55)'; ctx.lineWidth = 2; ctx.beginPath(); ctx.arc(cx, cy, R, 0, 6.3); ctx.stroke();
  ctx.save(); ctx.translate(cx, cy); ctx.rotate(p.a); ctx.fillStyle = '#fff'; ctx.beginPath(); ctx.moveTo(7, 0); ctx.lineTo(-5, -4.5); ctx.lineTo(-3, 0); ctx.lineTo(-5, 4.5); ctx.closePath(); ctx.fill(); ctx.restore();
}
function drawHud() {
  var W = G.W, H = G.H, p = G.player, k, z = G.cam.zoom, hud = G.mission ? G.mission.def.hud(G.mission) : null;
  // top-left: what to do
  if (hud) {
    var objLines = wrap(hud.obj, 230, 13), hh = 30 + objLines.length * 16 + (hud.timer !== undefined ? 24 : 0) + (hud.bar || hud.gauge ? 14 : 0);
    var pw = 250; ctx.font = 'normal 13px ' + FONT; for (k = 0; k < objLines.length; k++) pw = Math.max(pw, 0); panel(10, 10, pw, hh, 0.58, 10);
    txt(G.mission.def.name.toUpperCase(), 20, 28, 11.5, '#ffd23c');
    for (k = 0; k < objLines.length; k++) txt(objLines[k], 20, 46 + k * 16, 13, '#fff', 'left', 'normal');
    var yy = 46 + objLines.length * 16;
    if (hud.timer !== undefined) txt(G.fmt(hud.timer), 20, yy + 17, 20, hud.timer < 15 ? '#ff6b5a' : '#fff');
    if (hud.at && G.dist(hud.at.x, hud.at.y, p.x, p.y) > 1) txt(Math.round(G.dist(hud.at.x, hud.at.y, p.x, p.y) * 0.1) + ' m', 250, yy + 17, 13, '#aab4d8', 'right', 'normal');
    if (hud.bar) { ctx.fillStyle = 'rgba(255,255,255,0.15)'; ctx.fillRect(20, yy + 3, 230 - 20, 6); ctx.fillStyle = '#ff5a5a'; ctx.fillRect(20, yy + 3, (230 - 20) * G.clamp(hud.bar.v, 0, 1), 6); }
    if (hud.gauge) {
      var gw = 210; ctx.fillStyle = 'rgba(255,255,255,0.15)'; ctx.fillRect(20, yy + 3, gw, 6);
      ctx.fillStyle = 'rgba(80,220,120,0.5)'; ctx.fillRect(20 + gw * hud.gauge.lo, yy + 3, gw * (hud.gauge.hi - hud.gauge.lo), 6);
      ctx.fillStyle = '#fff'; ctx.fillRect(20 + gw * hud.gauge.v - 2, yy, 4, 12);
    }
    // an arrow around the car, pointing the way
    if (hud.at) {
      var dx = hud.at.x - p.x, dy = hud.at.y - p.y, d = Math.sqrt(dx * dx + dy * dy);
      if (d > 220) {
        var a = Math.atan2(dy, dx), px = W / 2 + (p.x - G.cam.x) * z, py = H / 2 + (p.y - G.cam.y) * z, r = 62;
        ctx.save(); ctx.translate(px + Math.cos(a) * r, py + Math.sin(a) * r); ctx.rotate(a);
        ctx.globalAlpha = 0.85; ctx.fillStyle = '#ffd23c'; ctx.beginPath(); ctx.moveTo(12, 0); ctx.lineTo(-7, -9); ctx.lineTo(-3, 0); ctx.lineTo(-7, 9); ctx.closePath(); ctx.fill();
        ctx.strokeStyle = 'rgba(0,0,0,0.6)'; ctx.lineWidth = 1.5; ctx.stroke(); ctx.restore(); ctx.globalAlpha = 1;
      }
    }
  }
  // top-right: the heat and the car
  var flash = G.wanted > 0 && G.player && G.cars.some(function (c) { return c.los; });
  for (k = 0; k < 5; k++) {
    var on = k < G.wanted, col = on ? (flash && Math.floor(G.t * 5) % 2 ? '#3b82ff' : '#ff3b30') : 'rgba(255,255,255,0.18)';
    star(W - 22 - (4 - k) * 22, 24, 9, col);
  }
  var hp = p.hp / p.T.hp;
  panel(W - 120, 40, 110, 20, 0.58, 8);
  ctx.fillStyle = hp > 0.5 ? '#46d36b' : (hp > 0.25 ? '#ffb02e' : '#ff4d4d'); G.rr(ctx, W - 114, 46, 98 * Math.max(0, hp), 8, 4); ctx.fill();
  txt('CARRO', W - 114, 38, 9.5, '#aab4d8', 'left', 'normal');
  // speed beside the map
  stxt(Math.round(p.speed * 0.36) + '', 128, G.H - 36, 32, '#fff', 'left'); stxt('km/h', 130, G.H - 18, 11, '#aab4d8', 'left', 'normal');
  if (G.bust > 0.02) {
    panel(W / 2 - 90, H - 44, 180, 28, 0.7, 10);
    ctx.fillStyle = '#3b82ff'; G.rr(ctx, W / 2 - 84, H - 38, 168 * G.bust, 8, 4); ctx.fill();
    txt('A SER APANHADO', W / 2, H - 22, 11, '#fff', 'center');
  }
  if (G.toast.life > 0) { ctx.globalAlpha = Math.min(1, G.toast.life * 2); panel(W / 2 - 160, 70, 320, 34, 0.7, 12); txt(G.toast.t, W / 2, 93, 15, '#fff', 'center'); ctx.globalAlpha = 1; }
  drawMinimap(); drawControls();
}

// ---- overlays ----
function drawPause() {
  var W = G.W, H = G.H; ctx.fillStyle = 'rgba(3,5,16,0.72)'; ctx.fillRect(0, 0, W, H);
  stxt('PAUSA', W / 2, 100, 40, '#ffd23c', 'center'); hit = [];
  button(W / 2 - 110, 130, 220, 48, 'Continuar', true); hit.push({ x: W / 2 - 110, y: 130, w: 220, h: 48, f: function () { G.state = 'play'; } });
  button(W / 2 - 110, 192, 220, 48, 'Repetir', false); hit.push({ x: W / 2 - 110, y: 192, w: 220, h: 48, f: function () { G.startMission(G.missions.indexOf(G.mission.def)); } });
  button(W / 2 - 110, 254, 220, 48, 'Menu', false); hit.push({ x: W / 2 - 110, y: 254, w: 220, h: 48, f: function () { G.toTitle(); } });
}
function drawResult() {
  var W = G.W, H = G.H, r = G.result; ctx.fillStyle = 'rgba(3,5,16,0.78)'; ctx.fillRect(0, 0, W, H); hit = [];
  ctx.fillStyle = r.ok ? 'rgba(80,220,120,0.14)' : 'rgba(255,70,70,0.14)'; ctx.fillRect(0, 60, W, 96);
  stxt(r.ok ? 'MISSÃO CUMPRIDA' : 'MISSÃO FALHADA', W / 2, 112, 34, r.ok ? '#7dff9a' : '#ff6b6b', 'center');
  if (r.ok) {
    var k, names = ['bronze', 'prata', 'ouro'], cols = ['#cd7f32', '#d4dbe4', '#ffd23c'];
    for (k = 0; k < 3; k++) { ctx.fillStyle = k < r.medal ? cols[r.medal - 1] : 'rgba(255,255,255,0.14)'; ctx.beginPath(); ctx.arc(W / 2 - 36 + k * 36, 142, 12, 0, 6.3); ctx.fill(); }
    txt('medalha de ' + names[r.medal - 1], W / 2, 184, 14, '#c9d3ff', 'center', 'normal');
  } else txt(r.text, W / 2, 148, 16, '#e8ecff', 'center', 'normal');
  button(W / 2 - 110, 214, 220, 46, 'Repetir', true); hit.push({ x: W / 2 - 110, y: 214, w: 220, h: 46, f: function () { G.startMission(G.missions.indexOf(G.mission.def)); } });
  button(W / 2 - 110, 272, 220, 46, 'Menu', false); hit.push({ x: W / 2 - 110, y: 272, w: 220, h: 46, f: function () { G.toTitle(); } });
}

ui.draw = function (dt) {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  if (G.state === 'title') drawTitle();
  else if (G.state === 'brief') drawBrief(dt);
  else if (G.state === 'play') { hit = []; drawHud(); }
  else if (G.state === 'pause') { drawHud(); drawPause(); }
  else if (G.state === 'result') { drawHud(); drawResult(); }
};
ui.tap = function (x, y) {
  var k, h;
  if (G.state === 'play') return false;
  if (G.state === 'brief') {
    var total = G.missions[brief.idx].brief.join('\n').length;
    if (brief.chars < total) brief.chars = total; else G.startMission(brief.idx);
    return true;
  }
  for (k = 0; k < hit.length; k++) { h = hit[k]; if (x >= h.x && x <= h.x + h.w && y >= h.y && y <= h.y + h.h) { h.f(); return true; } }
  return true;
};
ui.key = function (key) {
  if (G.state === 'title' && key >= '1' && key <= '9') { var n = parseInt(key, 10) - 1; if (G.missions[n]) { brief.idx = n; brief.chars = 0; G.state = 'brief'; } }
  else if (G.state === 'brief' && (key === 'Enter' || key === ' ')) ui.tap(0, 0);
};
})();
