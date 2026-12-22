// Costa Neon '86: an open-world driving game in plain WebGL 1 and ES5, written for the Lumia 950 (EdgeHTML WebView).
(function () {
'use strict';

// ===================== constants and helpers =====================
var N = 10, BLOCK = 56, ROAD = 16, CELL = 72, WORLD = N * CELL + ROAD, LANE = 2.6, KERB = 6.6;
var TAU = Math.PI * 2;
function clamp(v, a, b) { return v < a ? a : (v > b ? b : v); }
function wrap(a) { while (a > Math.PI) a -= TAU; while (a < -Math.PI) a += TAU; return a; }
function sgn(v) { return v < 0 ? -1 : (v > 0 ? 1 : 0); }
function rnd(a, b) { return a + Math.random() * (b - a); }
function rint(n) { return Math.floor(Math.random() * n); }
var seed = 19860704;
function srnd() { seed = (seed * 1664525 + 1013904223) % 4294967296; return seed / 4294967296; }
function nodeC(i) { return i * CELL + ROAD / 2; }
function $(id) { return document.getElementById(id); }

// ===================== GL =====================
var canvas = $('c');
var glOpts = { antialias: false, alpha: false, depth: true, stencil: false };
var gl = null;
try { gl = canvas.getContext('webgl', glOpts) || canvas.getContext('experimental-webgl', glOpts); } catch (e) { gl = null; }
if (!gl) { $('nogl').style.display = 'block'; return; }

var VS = 'attribute vec3 aPos;attribute vec2 aUV;attribute vec4 aCol;uniform mat4 uMVP;uniform vec3 uTint;uniform vec2 uFog;' +
  'varying vec3 vCol;varying vec2 vUV;varying float vFlag;varying float vFog;' +
  'void main(){gl_Position=uMVP*vec4(aPos,1.0);vCol=aCol.rgb*mix(vec3(1.0),uTint,step(0.75,aCol.a));vFlag=aCol.a;vUV=aUV;' +
  'vFog=clamp((gl_Position.w-uFog.x)*uFog.y,0.0,1.0);}';
var FS = 'precision mediump float;varying vec3 vCol;varying vec2 vUV;varying float vFlag;varying float vFog;uniform vec3 uFogCol;' +
  'void main(){vec3 c=vCol;' +
  'if(vFlag>0.4&&vFlag<0.6){vec2 f=fract(vUV);vec2 g=floor(vUV);float w=step(0.18,f.x)*step(f.x,0.82)*step(0.25,f.y)*step(f.y,0.8);' +
  'float lit=step(0.68,fract(g.x*0.618+g.y*0.317+g.x*g.y*0.211));c=mix(c,mix(vec3(0.09,0.09,0.2),vec3(1.0,0.8,0.42),lit),w);}' +
  'else if(vFlag>0.15&&vFlag<0.4){float d=abs(vUV.x-0.5);c=mix(c,vec3(0.85,0.72,0.3),step(d,0.012)*step(fract(vUV.y*0.125),0.5));}' +
  'gl_FragColor=vec4(mix(c,uFogCol,vFog),1.0);}';
function shader(type, src) {
  var s = gl.createShader(type); gl.shaderSource(s, src); gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
  return s;
}
var prog = gl.createProgram();
gl.attachShader(prog, shader(gl.VERTEX_SHADER, VS)); gl.attachShader(prog, shader(gl.FRAGMENT_SHADER, FS));
gl.bindAttribLocation(prog, 0, 'aPos'); gl.bindAttribLocation(prog, 1, 'aUV'); gl.bindAttribLocation(prog, 2, 'aCol');
gl.linkProgram(prog);
if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(prog));
gl.useProgram(prog);
var uMVP = gl.getUniformLocation(prog, 'uMVP'), uTint = gl.getUniformLocation(prog, 'uTint'),
    uFog = gl.getUniformLocation(prog, 'uFog'), uFogCol = gl.getUniformLocation(prog, 'uFogCol');
gl.enableVertexAttribArray(0); gl.enableVertexAttribArray(1); gl.enableVertexAttribArray(2);
var FOG = [0.96, 0.56, 0.47], FOG0 = 70, FOG1 = 300;
gl.uniform3f(uFogCol, FOG[0], FOG[1], FOG[2]);
gl.uniform2f(uFog, FOG0, 1 / (FOG1 - FOG0));
gl.clearColor(FOG[0], FOG[1], FOG[2], 1);
gl.disable(gl.CULL_FACE);

// ---- matrices (column-major)
function m4() { return new Float32Array(16); }
function m4mul(a, b, o) {
  for (var c = 0; c < 4; c++) for (var r = 0; r < 4; r++)
    o[c * 4 + r] = a[r] * b[c * 4] + a[4 + r] * b[c * 4 + 1] + a[8 + r] * b[c * 4 + 2] + a[12 + r] * b[c * 4 + 3];
}
function m4trs(o, x, y, z, yaw, sx, sy, sz) {
  var s = Math.sin(yaw), c = Math.cos(yaw);
  o[0] = c * sx; o[1] = 0; o[2] = -s * sx; o[3] = 0;
  o[4] = 0; o[5] = sy; o[6] = 0; o[7] = 0;
  o[8] = s * sz; o[9] = 0; o[10] = c * sz; o[11] = 0;
  o[12] = x; o[13] = y; o[14] = z; o[15] = 1;
}
function m4offRotX(o, x, y, z, a) { // translate(x,y,z) * rotX(a)
  var s = Math.sin(a), c = Math.cos(a);
  o[0] = 1; o[1] = 0; o[2] = 0; o[3] = 0;
  o[4] = 0; o[5] = c; o[6] = s; o[7] = 0;
  o[8] = 0; o[9] = -s; o[10] = c; o[11] = 0;
  o[12] = x; o[13] = y; o[14] = z; o[15] = 1;
}
function m4persp(o, fovy, asp, n, f) {
  var t = 1 / Math.tan(fovy / 2);
  for (var i = 0; i < 16; i++) o[i] = 0;
  o[0] = t / asp; o[5] = t; o[10] = (f + n) / (n - f); o[11] = -1; o[14] = 2 * f * n / (n - f);
}
function m4look(o, ex, ey, ez, cx, cy, cz) {
  var zx = ex - cx, zy = ey - cy, zz = ez - cz, l = Math.sqrt(zx * zx + zy * zy + zz * zz) || 1;
  zx /= l; zy /= l; zz /= l;
  var xx = zz, xz = -zx; l = Math.sqrt(xx * xx + xz * xz) || 1; xx /= l; xz /= l;
  var yx = zy * xz, yy = zz * xx - zx * xz, yz = -zy * xx;
  o[0] = xx; o[1] = yx; o[2] = zx; o[3] = 0;
  o[4] = 0; o[5] = yy; o[6] = zy; o[7] = 0;
  o[8] = xz; o[9] = yz; o[10] = zz; o[11] = 0;
  o[12] = -(xx * ex + xz * ez); o[13] = -(yx * ex + yy * ey + yz * ez); o[14] = -(zx * ex + zy * ey + zz * ez); o[15] = 1;
}
var mP = m4(), mV = m4(), mVP = m4(), mM = m4(), mT = m4(), mT2 = m4(), mMVP = m4(), mI = m4();
mI[0] = mI[5] = mI[10] = mI[15] = 1;

// ---- mesh builder: 24 bytes per vertex (xyz, uv as floats; rgba as bytes). The alpha byte is a flag:
// 0 plain, 0.25 road markings, 0.5 building windows, 1 tinted by uTint.
function MB() { this.f = []; this.c = []; this.i = []; this.n = 0; }
MB.prototype.vert = function (x, y, z, u, v, r, g, b, a) { this.f.push(x, y, z, u, v); this.c.push(r, g, b, a); return this.n++; };
MB.prototype.quad = function (ax, ay, az, bx, by, bz, cx, cy, cz, dx, dy, dz, r, g, b, fl, u0, v0, u1, v1) {
  this.quad2(ax, ay, az, bx, by, bz, cx, cy, cz, dx, dy, dz, r, g, b, r, g, b, fl, u0, v0, u1, v1);
};
MB.prototype.quad2 = function (ax, ay, az, bx, by, bz, cx, cy, cz, dx, dy, dz, r, g, b, r2, g2, b2, fl, u0, v0, u1, v1) {
  var n = this.n; fl = fl || 0; u0 = u0 || 0; v0 = v0 || 0; u1 = u1 || 0; v1 = v1 || 0;
  this.vert(ax, ay, az, u0, v0, r, g, b, fl); this.vert(bx, by, bz, u1, v0, r, g, b, fl);
  this.vert(cx, cy, cz, u1, v1, r2, g2, b2, fl); this.vert(dx, dy, dz, u0, v1, r2, g2, b2, fl);
  this.i.push(n, n + 1, n + 2, n, n + 2, n + 3);
};
MB.prototype.tri = function (ax, ay, az, bx, by, bz, cx, cy, cz, r, g, b, fl) {
  var n = this.n; fl = fl || 0;
  this.vert(ax, ay, az, 0, 0, r, g, b, fl); this.vert(bx, by, bz, 0, 0, r, g, b, fl); this.vert(cx, cy, cz, 0, 0, r, g, b, fl);
  this.i.push(n, n + 1, n + 2);
};
function makeMesh(mb) {
  if (mb.n > 65535) throw new Error('mesh too big: ' + mb.n);
  var buf = new ArrayBuffer(mb.n * 24), f32 = new Float32Array(buf), u8 = new Uint8Array(buf), i, k;
  for (i = 0; i < mb.n; i++) {
    for (k = 0; k < 5; k++) f32[i * 6 + k] = mb.f[i * 5 + k];
    for (k = 0; k < 4; k++) u8[i * 24 + 20 + k] = Math.round(clamp(mb.c[i * 4 + k], 0, 1) * 255);
  }
  var m = { vbo: gl.createBuffer(), ibo: gl.createBuffer(), count: mb.i.length };
  gl.bindBuffer(gl.ARRAY_BUFFER, m.vbo); gl.bufferData(gl.ARRAY_BUFFER, buf, gl.STATIC_DRAW);
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, m.ibo); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, new Uint16Array(mb.i), gl.STATIC_DRAW);
  return m;
}
var boundMesh = null;
function bindMesh(m) {
  if (boundMesh === m) return; boundMesh = m;
  gl.bindBuffer(gl.ARRAY_BUFFER, m.vbo); gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, m.ibo);
  gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 24, 0);
  gl.vertexAttribPointer(1, 2, gl.FLOAT, false, 24, 12);
  gl.vertexAttribPointer(2, 4, gl.UNSIGNED_BYTE, true, 24, 20);
}
function drawMesh(m) { bindMesh(m); gl.drawElements(gl.TRIANGLES, m.count, gl.UNSIGNED_SHORT, 0); }
function setTint(t) { gl.uniform3f(uTint, t[0], t[1], t[2]); }
function drawTRS(m, x, y, z, yaw, sx, sy, sz) {
  m4trs(mM, x, y, z, yaw, sx, sy, sz); m4mul(mVP, mM, mMVP); gl.uniformMatrix4fv(uMVP, false, mMVP); drawMesh(m);
}

// face shading: the sun sits low in the west (-x), so west faces are warm and east faces cool
var SUN = { t: [1, 0.94, 0.88], nx: [1, 0.84, 0.7], px: [0.52, 0.48, 0.68], pz: [0.76, 0.66, 0.74], nz: [0.68, 0.6, 0.72] };
var DYN = { t: [1, 1, 1], nx: [0.8, 0.8, 0.8], px: [0.8, 0.8, 0.8], pz: [0.66, 0.66, 0.66], nz: [0.66, 0.66, 0.66] };
var EMIS = { t: [1, 1, 1], nx: [1, 1, 1], px: [1, 1, 1], pz: [1, 1, 1], nz: [1, 1, 1] };
function box(mb, x0, y0, z0, x1, y1, z1, col, fl, S, win) {
  var r = col[0], g = col[1], b = col[2], sf = win ? 0.5 : fl;
  var ux = win ? Math.max(1, Math.round((x1 - x0) / 3)) : 0, uz = win ? Math.max(1, Math.round((z1 - z0) / 3)) : 0,
      uy = win ? Math.max(1, Math.round((y1 - y0) / 3.2)) : 0;
  mb.quad(x0, y1, z0, x1, y1, z0, x1, y1, z1, x0, y1, z1, r * S.t[0], g * S.t[1], b * S.t[2], fl);
  mb.quad(x0, y0, z0, x1, y0, z0, x1, y1, z0, x0, y1, z0, r * S.nz[0], g * S.nz[1], b * S.nz[2], sf, 0, 0, ux, uy);
  mb.quad(x1, y0, z1, x0, y0, z1, x0, y1, z1, x1, y1, z1, r * S.pz[0], g * S.pz[1], b * S.pz[2], sf, 0, 0, ux, uy);
  mb.quad(x0, y0, z1, x0, y0, z0, x0, y1, z0, x0, y1, z1, r * S.nx[0], g * S.nx[1], b * S.nx[2], sf, 0, 0, uz, uy);
  mb.quad(x1, y0, z0, x1, y0, z1, x1, y1, z1, x1, y1, z0, r * S.px[0], g * S.px[1], b * S.px[2], sf, 0, 0, uz, uy);
}

// ===================== car models =====================
var CHROME = [0.72, 0.73, 0.76], BLACK = [0.07, 0.07, 0.08], WHITE = [0.93, 0.93, 0.95];
function wheel(mb, x, y, z, R, side) {
  var x0 = side > 0 ? x - 0.28 : x, x1 = side > 0 ? x : x + 0.28, xo = side > 0 ? x1 : x0, k, a0, a1;
  for (k = 0; k < 8; k++) {
    a0 = k / 8 * TAU; a1 = (k + 1) / 8 * TAU;
    var y0 = y + Math.sin(a0) * R, z0 = z + Math.cos(a0) * R, y1 = y + Math.sin(a1) * R, z1 = z + Math.cos(a1) * R;
    mb.quad(x0, y0, z0, x1, y0, z0, x1, y1, z1, x0, y1, z1, 0.06, 0.06, 0.07, 0);
    mb.tri(xo, y, z, xo, y0, z0, xo, y1, z1, 0.1, 0.1, 0.11, 0);
  }
  var h = R * 0.5, xe = xo + side * 0.015;
  mb.quad(xe, y - h, z - h, xe, y - h, z + h, xe, y + h, z + h, xe, y + h, z - h, 0.68, 0.69, 0.72, 0);
}
function cabin(mb, wb, wt, z0b, z1b, z0t, z1t, y0, y1, roof) {
  var gb = [0.06, 0.08, 0.15], gt = [0.5, 0.32, 0.5];
  function side(ax, az, bx, bz, cx, cz, dx, dz, sh) {
    mb.quad2(ax, y0, az, bx, y0, bz, cx, y1, cz, dx, y1, dz, gb[0] * sh, gb[1] * sh, gb[2] * sh, gt[0] * sh, gt[1] * sh, gt[2] * sh, 0);
  }
  side(-wb, z1b, wb, z1b, wt, z1t, -wt, z1t, 1);
  side(wb, z0b, -wb, z0b, -wt, z0t, wt, z0t, 0.75);
  side(wb, z1b, wb, z0b, wt, z0t, wt, z1t, 0.85);
  side(-wb, z0b, -wb, z1b, -wt, z1t, -wt, z0t, 0.85);
  if (roof) box(mb, -wt, y1, z0t, wt, y1 + 0.05, z1t, roof, 0, DYN);
  else box(mb, -wt, y1, z0t, wt, y1 + 0.05, z1t, [1, 1, 1], 1, DYN);
  // pillars in body colour at the four top corners, so the cabin does not read as a glass box
  var p = 0.07, c = roof || [1, 1, 1], f = roof ? 0 : 1;
  mb.quad(-wb, y0, z1b, -wb + p, y0, z1b, -wt + p, y1, z1t, -wt, y1, z1t, c[0] * 0.8, c[1] * 0.8, c[2] * 0.8, f);
  mb.quad(wb - p, y0, z1b, wb, y0, z1b, wt, y1, z1t, wt - p, y1, z1t, c[0] * 0.8, c[1] * 0.8, c[2] * 0.8, f);
  mb.quad(-wb, y0, z0b, -wb + p, y0, z0b, -wt + p, y1, z0t, -wt, y1, z0t, c[0] * 0.6, c[1] * 0.6, c[2] * 0.6, f);
  mb.quad(wb - p, y0, z0b, wb, y0, z0b, wt, y1, z0t, wt - p, y1, z0t, c[0] * 0.6, c[1] * 0.6, c[2] * 0.6, f);
}
function buildCar(s) {
  var mb = new MB(), hw = s.W / 2, hl = s.L / 2, y0 = s.clr, y1 = s.clr + s.bodyH, T = [1, 1, 1], yt = y1 + s.cabH;
  mb.quad(-hw - 0.15, 0.03, -hl - 0.1, hw + 0.15, 0.03, -hl - 0.1, hw + 0.15, 0.03, hl + 0.1, -hw - 0.15, 0.03, hl + 0.1, 0.07, 0.06, 0.09, 0);
  box(mb, -hw, y0, -hl, hw, y1, hl, T, 1, DYN);
  cabin(mb, hw - 0.05, hw - 0.24, s.cab[0], s.cab[1], s.cab[0] + s.cab[2], s.cab[1] - s.cab[3], y1, yt, s.roof || null);
  box(mb, -hw - 0.04, y0 + 0.02, hl - 0.05, hw + 0.04, y0 + 0.24, hl + 0.14, CHROME, 0, DYN);
  box(mb, -hw - 0.04, y0 + 0.02, -hl - 0.14, hw + 0.04, y0 + 0.24, -hl + 0.05, CHROME, 0, DYN);
  box(mb, -hw + 0.55, y1 - 0.3, hl, hw - 0.55, y1 - 0.08, hl + 0.02, BLACK, 0, DYN);
  box(mb, -hw + 0.1, y1 - 0.3, hl, -hw + 0.5, y1 - 0.08, hl + 0.03, [1, 0.97, 0.7], 0, EMIS);
  box(mb, hw - 0.5, y1 - 0.3, hl, hw - 0.1, y1 - 0.08, hl + 0.03, [1, 0.97, 0.7], 0, EMIS);
  box(mb, -hw + 0.08, y1 - 0.28, -hl - 0.03, -hw + 0.7, y1 - 0.1, -hl, [0.9, 0.08, 0.08], 0, EMIS);
  box(mb, hw - 0.7, y1 - 0.28, -hl - 0.03, hw - 0.08, y1 - 0.1, -hl, [0.9, 0.08, 0.08], 0, EMIS);
  var wz = s.wb / 2, k;
  for (k = 0; k < 4; k++) wheel(mb, (k & 1 ? 1 : -1) * (hw + 0.02), s.R, (k & 2 ? 1 : -1) * wz, s.R, k & 1 ? 1 : -1);
  var kind = s.kind;
  if (kind === 'muscle') {
    box(mb, -hw + 0.05, y1 + 0.16, -hl + 0.05, hw - 0.05, y1 + 0.22, -hl + 0.45, T, 1, DYN);
    box(mb, -hw + 0.1, y1, -hl + 0.15, -hw + 0.2, y1 + 0.16, -hl + 0.3, BLACK, 0, DYN);
    box(mb, hw - 0.2, y1, -hl + 0.15, hw - 0.1, y1 + 0.16, -hl + 0.3, BLACK, 0, DYN);
    box(mb, -0.3, y1, 0.9, 0.3, y1 + 0.09, 1.7, BLACK, 0, DYN);
    box(mb, -hw - 0.01, y0 + 0.12, -hl + 0.3, -hw, y0 + 0.2, hl - 0.3, BLACK, 0, DYN);
    box(mb, hw, y0 + 0.12, -hl + 0.3, hw + 0.01, y0 + 0.2, hl - 0.3, BLACK, 0, DYN);
  } else if (kind === 'wagon') {
    box(mb, -hw - 0.02, y0 + 0.14, -hl + 0.2, -hw, y1 - 0.08, hl - 0.9, [0.5, 0.33, 0.17], 0, DYN);
    box(mb, hw, y0 + 0.14, -hl + 0.2, hw + 0.02, y1 - 0.08, hl - 0.9, [0.5, 0.33, 0.17], 0, DYN);
    box(mb, -hw + 0.35, yt + 0.05, -2.2, hw - 0.35, yt + 0.1, 0.2, CHROME, 0, DYN);
  } else if (kind === 'pickup') {
    box(mb, -hw + 0.14, y1, -hl + 0.14, hw - 0.14, y1 + 0.02, s.cab[0] - 0.1, [0.12, 0.12, 0.13], 0, DYN);
    box(mb, -hw, y1, -hl, -hw + 0.12, y1 + 0.3, s.cab[0], T, 1, DYN);
    box(mb, hw - 0.12, y1, -hl, hw, y1 + 0.3, s.cab[0], T, 1, DYN);
    box(mb, -hw, y1, -hl, hw, y1 + 0.3, -hl + 0.1, T, 1, DYN);
    box(mb, -hw + 0.2, yt + 0.05, s.cab[0] + 0.3, hw - 0.2, yt + 0.17, s.cab[0] + 0.42, [1, 0.9, 0.5], 0, EMIS);
  } else if (kind === 'lux') {
    box(mb, -hw, y1, -hl, -hw + 0.1, y1 + 0.12, -hl + 1.1, T, 1, DYN);
    box(mb, hw - 0.1, y1, -hl, hw, y1 + 0.12, -hl + 1.1, T, 1, DYN);
    box(mb, -hw - 0.012, y0 + 0.3, -hl + 0.2, -hw, y0 + 0.36, hl - 0.2, CHROME, 0, DYN);
    box(mb, hw, y0 + 0.3, -hl + 0.2, hw + 0.012, y0 + 0.36, hl - 0.2, CHROME, 0, DYN);
    box(mb, -0.04, y1, hl - 0.12, 0.04, y1 + 0.14, hl - 0.06, CHROME, 0, DYN);
  } else if (kind === 'van') {
    box(mb, -hw - 0.015, y0 + 0.55, -hl + 0.1, -hw, y0 + 0.8, hl - 0.1, [0.85, 0.12, 0.1], 0, DYN);
    box(mb, hw, y0 + 0.55, -hl + 0.1, hw + 0.015, y0 + 0.8, hl - 0.1, [0.85, 0.12, 0.1], 0, DYN);
    box(mb, -hw + 0.1, yt + 0.05, -hl + 0.05, hw - 0.1, yt + 0.2, -hl + 0.5, BLACK, 0, DYN);
  } else if (kind === 'sport') {
    box(mb, -hw + 0.02, y1 + 0.2, -hl + 0.02, hw - 0.02, y1 + 0.25, -hl + 0.4, T, 1, DYN);
    box(mb, -hw + 0.02, y1, -hl + 0.1, -hw + 0.1, y1 + 0.2, -hl + 0.3, T, 1, DYN);
    box(mb, hw - 0.1, y1, -hl + 0.1, hw - 0.02, y1 + 0.2, -hl + 0.3, T, 1, DYN);
    box(mb, -hw + 0.08, y1 - 0.2, -hl - 0.035, hw - 0.08, y1 - 0.12, -hl, [0.9, 0.08, 0.08], 0, EMIS);
  } else if (kind === 'suv') {
    box(mb, -hw + 0.3, yt + 0.05, -1.9, hw - 0.3, yt + 0.12, 0.3, BLACK, 0, DYN);
    box(mb, -0.38, y0 + 0.2, -hl - 0.3, 0.38, y1 + 0.3, -hl - 0.1, BLACK, 0, DYN);
    box(mb, -hw - 0.03, y0, -hl + 0.2, -hw, y0 + 0.18, hl - 0.2, BLACK, 0, DYN);
    box(mb, hw, y0, -hl + 0.2, hw + 0.03, y0 + 0.18, hl - 0.2, BLACK, 0, DYN);
  } else if (kind === 'cop') {
    box(mb, -hw - 0.012, y0 + 0.08, -0.9, -hw, y1 - 0.04, 0.9, WHITE, 0, DYN);
    box(mb, hw, y0 + 0.08, -0.9, hw + 0.012, y1 - 0.04, 0.9, WHITE, 0, DYN);
    box(mb, -0.55, yt + 0.05, -0.5, 0.55, yt + 0.1, -0.2, BLACK, 0, DYN);
  } else if (kind === 'taxi') {
    box(mb, -0.3, yt + 0.05, -0.45, 0.3, yt + 0.24, -0.25, [1, 0.95, 0.6], 0, EMIS);
    box(mb, -hw - 0.012, y1 - 0.2, -hl + 0.3, -hw, y1 - 0.08, hl - 0.3, BLACK, 0, DYN);
    box(mb, hw, y1 - 0.2, -hl + 0.3, hw + 0.012, y1 - 0.08, hl - 0.3, BLACK, 0, DYN);
  }
  return makeMesh(mb);
}
var SEDAN = { L: 5.4, W: 2.0, clr: 0.28, bodyH: 0.58, cabH: 0.56, cab: [-1.5, 0.9, 0.5, 0.6], R: 0.34, wb: 3.3 };
function spec(base, o) { var r = {}, k; for (k in base) r[k] = base[k]; for (k in o) r[k] = o[k]; return r; }
var MODELS = [
  spec(SEDAN, { name: "Sabre GT '84", kind: 'muscle', L: 4.9, W: 1.92, clr: 0.26, bodyH: 0.52, cabH: 0.5, cab: [-1.7, 0.5, 0.9, 0.7], wb: 2.9, max: 40, acc: 10, grip: 7, steer: 2.3 }),
  spec(SEDAN, { name: "Regent '87", kind: 'sedan', max: 31, acc: 6.5, grip: 8, steer: 2.1 }),
  spec(SEDAN, { name: "Woody Wagon '82", kind: 'wagon', L: 5.5, cab: [-2.6, 0.9, 0.25, 0.6], cabH: 0.58, max: 28, acc: 5.5, grip: 7.5, steer: 2.0 }),
  spec(SEDAN, { name: "Rancher '89", kind: 'pickup', L: 5.6, W: 2.05, clr: 0.38, bodyH: 0.62, cabH: 0.62, cab: [-0.5, 1.0, 0.1, 0.45], R: 0.4, wb: 3.5, max: 30, acc: 6.5, grip: 6.5, steer: 2.0 }),
  spec(SEDAN, { name: "Baron Brougham '90", kind: 'lux', L: 5.9, W: 2.05, bodyH: 0.56, cabH: 0.54, cab: [-1.6, 0.8, 0.35, 0.6], roof: [0.92, 0.9, 0.85], wb: 3.6, max: 33, acc: 6, grip: 6.5, steer: 1.9 }),
  spec(SEDAN, { name: "Vandal '85", kind: 'van', L: 5.2, W: 2.05, clr: 0.32, bodyH: 1.0, cabH: 0.75, cab: [-2.55, 2.0, 0.05, 0.5], R: 0.37, wb: 3.2, max: 27, acc: 5, grip: 6.5, steer: 1.9 }),
  spec(SEDAN, { name: "Stinger '91", kind: 'sport', L: 4.5, W: 1.9, clr: 0.2, bodyH: 0.42, cabH: 0.42, cab: [-1.3, 0.3, 1.0, 0.8], R: 0.33, wb: 2.6, max: 46, acc: 12, grip: 8.5, steer: 2.5 }),
  spec(SEDAN, { name: "Mesa 4x4 '94", kind: 'suv', L: 4.6, W: 1.95, clr: 0.42, bodyH: 0.66, cabH: 0.66, cab: [-2.2, 0.7, 0.12, 0.4], R: 0.42, wb: 2.8, max: 30, acc: 7, grip: 7, steer: 2.1 }),
  spec(SEDAN, { name: 'Regent da Polícia', kind: 'cop', roof: [0.93, 0.93, 0.95], max: 39, acc: 9.5, grip: 8.5, steer: 2.3 }),
  spec(SEDAN, { name: 'Táxi Regent', kind: 'taxi', max: 31, acc: 6.5, grip: 8, steer: 2.1 })
];
var COP = 8, TAXI = 9, m_i;
for (m_i = 0; m_i < MODELS.length; m_i++) { MODELS[m_i].mesh = buildCar(MODELS[m_i]); MODELS[m_i].brake = 22; }
var TINTS = [[0.78, 0.1, 0.1], [0.92, 0.92, 0.93], [0.09, 0.09, 0.1], [0.1, 0.2, 0.5], [0.1, 0.55, 0.55], [0.8, 0.7, 0.5], [0.4, 0.25, 0.15],
  [0.68, 0.7, 0.74], [0.45, 0.08, 0.15], [0.9, 0.72, 0.1], [0.95, 0.3, 0.6], [0.5, 0.85, 0.7], [0.95, 0.45, 0.1], [0.3, 0.1, 0.45]];
function pickTint(model) { return model === COP ? [0.07, 0.07, 0.08] : (model === TAXI ? [0.95, 0.75, 0.05] : TINTS[rint(TINTS.length)]); }
function civModel() { var r = Math.random(); return r < 0.08 ? TAXI : (r < 0.3 ? 1 : [0, 2, 3, 4, 5, 6, 7, 1, 0, 3][rint(10)]); }

// ---- small meshes
var meshCube, meshPed, meshLeg, meshCash, meshHeart, meshSky, meshSun;
(function () {
  var mb = new MB(); box(mb, -0.5, 0, -0.5, 0.5, 1, 0.5, [1, 1, 1], 1, EMIS);
  mb.quad(-0.5, 0, -0.5, 0.5, 0, -0.5, 0.5, 0, 0.5, -0.5, 0, 0.5, 1, 1, 1, 1); meshCube = makeMesh(mb);
  mb = new MB();
  box(mb, -0.25, 0.85, -0.14, 0.25, 1.45, 0.14, [1, 1, 1], 1, DYN);
  box(mb, -0.36, 0.92, -0.1, -0.25, 1.42, 0.1, [0.85, 0.85, 0.85], 1, DYN);
  box(mb, 0.25, 0.92, -0.1, 0.36, 1.42, 0.1, [0.85, 0.85, 0.85], 1, DYN);
  box(mb, -0.13, 1.47, -0.13, 0.13, 1.74, 0.13, [0.9, 0.7, 0.55], 0, DYN);
  box(mb, -0.14, 1.72, -0.15, 0.14, 1.8, 0.1, [0.2, 0.12, 0.08], 0, DYN);
  meshPed = makeMesh(mb);
  mb = new MB();
  box(mb, -0.1, -0.85, -0.11, 0.1, 0, 0.11, [0.2, 0.25, 0.5], 0, DYN);
  box(mb, -0.1, -0.85, -0.11, 0.1, -0.76, 0.2, [0.1, 0.1, 0.1], 0, DYN);
  meshLeg = makeMesh(mb);
  mb = new MB();
  box(mb, -0.35, 0.3, -0.12, 0.35, 0.75, 0.12, [0.25, 0.8, 0.35], 0, EMIS);
  box(mb, -0.1, 0.75, -0.04, 0.1, 0.85, 0.04, [0.1, 0.3, 0.15], 0, EMIS);
  box(mb, -0.12, 0.42, -0.13, 0.12, 0.63, 0.13, [0.95, 0.95, 0.6], 0, EMIS);
  meshCash = makeMesh(mb);
  mb = new MB();
  box(mb, -0.12, 0.3, -0.12, 0.12, 0.95, 0.12, [1, 0.15, 0.2], 0, EMIS);
  box(mb, -0.33, 0.5, -0.12, 0.33, 0.75, 0.12, [1, 0.15, 0.2], 0, EMIS);
  meshHeart = makeMesh(mb);
  mb = new MB();
  var rows = [[-1, FOG], [0, [1, 0.6, 0.4]], [0.5, [0.72, 0.22, 0.55]], [1.2, [0.15, 0.08, 0.36]]], i;
  for (i = 0; i < 3; i++) {
    var a = rows[i], b = rows[i + 1];
    mb.quad2(-1, a[0], 0, 1, a[0], 0, 1, b[0], 0, -1, b[0], 0, a[1][0], a[1][1], a[1][2], b[1][0], b[1][1], b[1][2], 0);
  }
  meshSky = makeMesh(mb);
  mb = new MB();
  var bands = 16;
  for (i = 0; i < bands; i++) {
    var ya = 1 - i / bands * 2, yb = 1 - (i + 1) / bands * 2;
    if (i > 8 && i % 2 === 0) ya -= (i - 8) * 0.012 + 0.03;
    if (ya <= yb) continue;
    var wa = Math.sqrt(Math.max(0, 1 - ya * ya)), wb = Math.sqrt(Math.max(0, 1 - yb * yb)), ta = (1 - ya) / 2, tb = (1 - yb) / 2;
    mb.quad2(-wb, yb, 0, wb, yb, 0, wa, ya, 0, -wa, ya, 0, 1, 0.95 - tb * 0.7, 0.35 + tb * 0.15, 1, 0.95 - ta * 0.7, 0.35 + ta * 0.15, 0);
  }
  meshSun = makeMesh(mb);
})();

// ===================== the city =====================
var blockBoxes = [], kerbSpots = [], chunks = [], chunkMeshes = [], CH = Math.ceil((N + 1) / 2);
var SPECIAL = { '2_2': { pal: [[0.95, 0.95, 0.97]], h: 22, neon: [1, 0.15, 0.15] }, '7_3': { pal: [[0.35, 0.45, 0.72]], h: 16, neon: [0.3, 0.5, 1] },
  '5_7': { pal: [[0.5, 0.52, 0.56]], h: 7, neon: [0.3, 1, 0.4] }, '8_8': { pal: [[0.45, 0.42, 0.4]], h: 8, neon: [1, 0.6, 0.1] } };
function kerbSpot(bi, bj) { return { x: bi * CELL + ROAD / 2 + KERB, z: bj * CELL + ROAD + BLOCK / 2 }; }
var HOSP = { x: 2 * CELL + ROAD + 2, z: 2 * CELL + ROAD + BLOCK / 2 }, STATION = { x: 7 * CELL + ROAD + 2, z: 3 * CELL + ROAD + BLOCK / 2 },
    SPRAY = kerbSpot(5, 7), GARAGE = kerbSpot(8, 8);
var BOOTHS = [[1, 6], [6, 1], [8, 5], [3, 4]].map(function (b) { return { x: b[0] * CELL + ROAD + 2.2, z: b[1] * CELL + ROAD + 2.2 }; });
var PASTEL = [[0.95, 0.6, 0.7], [0.55, 0.9, 0.8], [0.95, 0.9, 0.75], [0.55, 0.75, 0.95], [1, 0.75, 0.55], [0.75, 0.65, 0.95], [0.92, 0.92, 0.95], [0.95, 0.85, 0.45]];
var GLASS = [[0.3, 0.4, 0.55], [0.45, 0.4, 0.6], [0.25, 0.3, 0.42], [0.55, 0.5, 0.52], [0.6, 0.45, 0.5], [0.35, 0.5, 0.52]];
var NEON = [[1, 0.2, 0.7], [0.2, 1, 0.95], [1, 0.9, 0.2], [0.6, 0.3, 1], [1, 0.45, 0.15]];
function palm(mb, x, z, h) {
  box(mb, x - 0.18, 0.15, z - 0.18, x + 0.18, h, z + 0.18, [0.45, 0.33, 0.2], 0, SUN);
  var k, a0 = srnd() * TAU;
  for (k = 0; k < 6; k++) {
    var a = a0 + k / 6 * TAU, dx = Math.cos(a), dz = Math.sin(a), px = -dz * 0.45, pz = dx * 0.45, g = 0.42 + (k % 3) * 0.1, y = h + 0.15;
    mb.quad(x + px, y, z + pz, x - px, y, z - pz, x + dx * 2.8 - px * 0.3, y - 1, z + dz * 2.8 - pz * 0.3, x + dx * 2.8 + px * 0.3, y - 1, z + dz * 2.8 + pz * 0.3, 0.12, g, 0.22, 0);
  }
}
function tree(mb, x, z) {
  box(mb, x - 0.22, 0.15, z - 0.22, x + 0.22, 2.4, z + 0.22, [0.4, 0.28, 0.18], 0, SUN);
  box(mb, x - 1.6, 2.2, z - 1.6, x + 1.6, 4.4, z + 1.6, [0.18, 0.5, 0.22], 0, SUN);
  box(mb, x - 1, 4.4, z - 1, x + 1, 5.6, z + 1, [0.22, 0.58, 0.25], 0, SUN);
}
function lamp(mb, x, z) {
  box(mb, x - 0.07, 0.15, z - 0.07, x + 0.07, 6, z + 0.07, [0.3, 0.3, 0.34], 0, SUN);
  box(mb, x - 0.3, 6, z - 0.3, x + 0.3, 6.25, z + 0.3, [1, 0.92, 0.6], 0, EMIS);
}
function building(mb, boxes, xa, za, xb, zb, h, pal, sp) {
  var col = pal[Math.floor(srnd() * pal.length)];
  box(mb, xa, 0.15, za, xb, h, zb, col, 0, SUN, true); boxes.push([xa, za, xb, zb]);
  if (h > 34) {
    var t = h * (0.2 + srnd() * 0.2);
    box(mb, xa + 4, h, za + 4, xb - 4, h + t, zb - 4, col, 0, SUN, true);
    if (srnd() < 0.6) {
      var cx = (xa + xb) / 2, cz = (za + zb) / 2;
      box(mb, cx - 0.15, h + t, cz - 0.15, cx + 0.15, h + t + 9, cz + 0.15, [0.3, 0.3, 0.35], 0, SUN);
      box(mb, cx - 0.3, h + t + 9, cz - 0.3, cx + 0.3, h + t + 9.6, cz + 0.3, [1, 0.1, 0.1], 0, EMIS);
    }
  } else {
    var ax = xa + 2 + srnd() * (xb - xa - 7), az = za + 2 + srnd() * (zb - za - 7);
    box(mb, ax, h, az, ax + 3, h + 1.3, az + 3, [0.5, 0.5, 0.55], 0, SUN);
  }
  if (h < 13 || sp) {
    var ne = sp ? sp.neon : NEON[Math.floor(srnd() * NEON.length)];
    box(mb, xa - 0.15, h - 1.2, za - 0.15, xb + 0.15, h - 0.6, zb + 0.15, ne, 0, EMIS);
    var aw = NEON[Math.floor(srnd() * NEON.length)];
    box(mb, xa - 1.3, 3.0, za + 2, xa, 3.25, zb - 2, [aw[0] * 0.8, aw[1] * 0.8, aw[2] * 0.8], 0, SUN);
  }
}
function genBlock(mb, bi, bj) {
  var x0 = bi * CELL + ROAD, z0 = bj * CELL + ROAD, x1 = x0 + BLOCK, z1 = z0 + BLOCK, boxes = [], k, i, j;
  blockBoxes[bi + bj * N] = boxes;
  var sp = SPECIAL[bi + '_' + bj], r = srnd(), lay = srnd();
  var dcx = bi - (N - 1) / 2, dcz = bj - (N - 1) / 2, dist = Math.sqrt(dcx * dcx + dcz * dcz);
  var type = sp ? 'b' : (bj === N - 1 ? 'beach' : (r < 0.1 ? 'park' : (r < 0.17 ? 'lot' : 'b')));
  box(mb, x0, 0, z0, x1, 0.15, z1, type === 'beach' ? [0.88, 0.78, 0.56] : [0.6, 0.58, 0.62], 0, SUN);
  if (type === 'beach') {
    for (k = 0; k < 9; k++) {
      var px = x0 + 4 + srnd() * 48, pz = z0 + 4 + srnd() * 48; palm(mb, px, pz, 5 + srnd() * 3);
      boxes.push([px - 0.3, pz - 0.3, px + 0.3, pz + 0.3]);
    }
    for (k = 0; k < 4; k++) {
      var ux = x0 + 6 + srnd() * 44, uz = z0 + 6 + srnd() * 44, uc = NEON[Math.floor(srnd() * NEON.length)];
      box(mb, ux - 0.05, 0.15, uz - 0.05, ux + 0.05, 2.2, uz + 0.05, [0.8, 0.8, 0.8], 0, SUN);
      box(mb, ux - 1.3, 2.2, uz - 1.3, ux + 1.3, 2.4, uz + 1.3, uc, 0, SUN);
    }
  } else if (type === 'park') {
    box(mb, x0 + 4, 0.15, z0 + 4, x1 - 4, 0.2, z1 - 4, [0.25, 0.55, 0.25], 0, SUN);
    for (k = 0; k < 9; k++) {
      var tx = x0 + 7 + srnd() * 42, tz = z0 + 7 + srnd() * 42;
      if (k < 6) tree(mb, tx, tz); else palm(mb, tx, tz, 6 + srnd() * 2);
      boxes.push([tx - 0.35, tz - 0.35, tx + 0.35, tz + 0.35]);
    }
  } else if (type === 'lot') {
    box(mb, x0 + 4, 0.15, z0 + 4, x1 - 4, 0.17, z1 - 4, [0.2, 0.2, 0.23], 0, SUN);
    for (k = 0; k < 10; k++) if (srnd() < 0.4) kerbSpots.push({ x: x0 + 10 + (k % 5) * 9, z: k < 5 ? z0 + 13 : z1 - 13, h: k < 5 ? 0 : Math.PI });
    building(mb, boxes, x1 - 12, z0 + 22, x1 - 5, z0 + 34, 3.5, PASTEL, null);
  } else {
    var tall = dist < 2.3, mid = dist < 4;
    var pal = sp ? sp.pal : (tall ? GLASS : PASTEL);
    if (!sp && tall && lay < 0.35) {
      building(mb, boxes, x0 + 6, z0 + 6, x1 - 6, z1 - 6, 50 + srnd() * 38, pal, null);
    } else {
      for (j = 0; j < 2; j++) for (i = 0; i < 2; i++) {
        var hh = sp ? sp.h + srnd() * 4 : (tall ? 28 + srnd() * 46 : (mid ? 9 + srnd() * 24 : 5 + srnd() * 10));
        var e = srnd(), gx = 0.6 + srnd() * 2.5, gz = 0.6 + srnd() * 2.5;
        var xa = x0 + 4 + i * 24 + gx, za = z0 + 4 + j * 24 + gz, xb = x0 + 4 + (i + 1) * 24 - 0.6, zb = z0 + 4 + (j + 1) * 24 - 0.6;
        if (!sp && e < 0.1) { palm(mb, (xa + xb) / 2, (za + zb) / 2, 6); boxes.push([(xa + xb) / 2 - 0.3, (za + zb) / 2 - 0.3, (xa + xb) / 2 + 0.3, (za + zb) / 2 + 0.3]); continue; }
        building(mb, boxes, xa, za, xb, zb, hh, pal, sp);
      }
    }
  }
}
function far(x, z) { function d(p) { return Math.abs(p.x - x) + Math.abs(p.z - z) > 14; } return d(SPRAY) && d(GARAGE) && d(HOSP) && d(STATION); }
(function genCity() {
  var bi, bj, k, mb;
  for (k = 0; k < CH * CH; k++) chunks.push(new MB());
  for (bj = 0; bj <= N; bj++) for (bi = 0; bi <= N; bi++) {
    mb = chunks[Math.floor(bi / 2) + Math.floor(bj / 2) * CH];
    var X = bi * CELL, Z = bj * CELL;
    mb.quad(X, 0, Z, X + ROAD, 0, Z, X + ROAD, 0, Z + ROAD, X, 0, Z + ROAD, 0.15, 0.15, 0.18, 0);
    if (bj < N) mb.quad(X, 0, Z + ROAD, X + ROAD, 0, Z + ROAD, X + ROAD, 0, Z + CELL, X, 0, Z + CELL, 0.17, 0.17, 0.2, 0.25, 0, 0, 1, BLOCK);
    if (bi < N) mb.quad(X + ROAD, 0, Z, X + ROAD, 0, Z + ROAD, X + CELL, 0, Z + ROAD, X + CELL, 0, Z, 0.17, 0.17, 0.2, 0.25, 0, 0, 1, BLOCK);
    if (bi < N && bj < N) genBlock(mb, bi, bj);
    var cs = [[X - 1.2, Z - 1.2], [X + ROAD + 1.2, Z - 1.2], [X - 1.2, Z + ROAD + 1.2], [X + ROAD + 1.2, Z + ROAD + 1.2]];
    for (k = 0; k < 4; k++) if (cs[k][0] > ROAD && cs[k][1] > ROAD && cs[k][0] < WORLD - ROAD && cs[k][1] < WORLD - ROAD && ((bi + bj + k) & 1)) lamp(mb, cs[k][0], cs[k][1]);
    // cars parked along the kerbs
    if (bj < N) {
      var pz = Z + ROAD + 9 + srnd() * 38;
      if (srnd() < 0.08 && bi > 0 && far(X + ROAD / 2 - KERB, pz)) kerbSpots.push({ x: X + ROAD / 2 - KERB, z: pz, h: 0 });
      if (srnd() < 0.08 && bi < N && far(X + ROAD / 2 + KERB, pz)) kerbSpots.push({ x: X + ROAD / 2 + KERB, z: pz, h: Math.PI });
    }
    if (bi < N) {
      var px = X + ROAD + 9 + srnd() * 38;
      if (srnd() < 0.08 && bj < N && far(px, Z + ROAD / 2 + KERB)) kerbSpots.push({ x: px, z: Z + ROAD / 2 + KERB, h: Math.PI / 2 });
      if (srnd() < 0.08 && bj > 0 && far(px, Z + ROAD / 2 - KERB)) kerbSpots.push({ x: px, z: Z + ROAD / 2 - KERB, h: -Math.PI / 2 });
    }
  }
  for (k = 0; k < BOOTHS.length; k++) {
    var b = BOOTHS[k]; mb = chunks[Math.floor(Math.floor(b.x / CELL) / 2) + Math.floor(Math.floor(b.z / CELL) / 2) * CH];
    box(mb, b.x - 0.5, 0.15, b.z - 0.5, b.x + 0.5, 2.4, b.z + 0.5, [0.15, 0.6, 0.75], 0, SUN);
    box(mb, b.x - 0.6, 2.4, b.z - 0.6, b.x + 0.6, 2.65, b.z + 0.6, [0.3, 1, 1], 0, EMIS);
  }
  for (bj = 0; bj < CH; bj++) for (bi = 0; bi < CH; bi++) {
    mb = chunks[bi + bj * CH];
    chunkMeshes.push({ mesh: makeMesh(mb), x: Math.min(WORLD, (bi * 2 + 1) * CELL), z: Math.min(WORLD, (bj * 2 + 1) * CELL) });
  }
  // the island: a ring of sand, then the sea
  mb = new MB();
  var S = [0.88, 0.78, 0.56], E = 26;
  mb.quad(-E, 0, -E, WORLD + E, 0, -E, WORLD + E, 0, 0, -E, 0, 0, S[0], S[1], S[2], 0);
  mb.quad(-E, 0, WORLD, WORLD + E, 0, WORLD, WORLD + E, 0, WORLD + E, -E, 0, WORLD + E, S[0], S[1], S[2], 0);
  mb.quad(-E, 0, 0, 0, 0, 0, 0, 0, WORLD, -E, 0, WORLD, S[0] * 0.95, S[1] * 0.95, S[2], 0);
  mb.quad(WORLD, 0, 0, WORLD + E, 0, 0, WORLD + E, 0, WORLD, WORLD, 0, WORLD, S[0] * 0.95, S[1] * 0.95, S[2], 0);
  mb.quad(-900, -0.4, -900, WORLD + 900, -0.4, -900, WORLD + 900, -0.4, WORLD + 900, -900, -0.4, WORLD + 900, 0.1, 0.42, 0.55, 0);
  chunkMeshes.push({ mesh: makeMesh(mb), x: 0, z: 0, always: true });
  chunks = null;
})();

function onBlock(x, z) {
  if (x < 0 || z < 0 || x >= N * CELL || z >= N * CELL) return false;
  return (x % CELL) > ROAD && (z % CELL) > ROAD;
}
// pushes the circle p (fields x, z) out of the buildings of its block; the last contact normal is left in hitNx, hitNz
var hitNx = 0, hitNz = 0;
function pushOut(p, r) {
  var bi = Math.floor(p.x / CELL), bj = Math.floor(p.z / CELL);
  if (bi < 0 || bj < 0 || bi >= N || bj >= N) return false;
  var boxes = blockBoxes[bi + bj * N], hit = false, k;
  for (k = 0; k < boxes.length; k++) {
    var b = boxes[k], nx = clamp(p.x, b[0], b[2]), nz = clamp(p.z, b[1], b[3]), dx = p.x - nx, dz = p.z - nz, d2 = dx * dx + dz * dz;
    if (d2 >= r * r) continue;
    hit = true;
    if (d2 > 1e-6) { var d = Math.sqrt(d2); hitNx = dx / d; hitNz = dz / d; p.x = nx + hitNx * r; p.z = nz + hitNz * r; }
    else {
      var l = p.x - b[0], rr = b[2] - p.x, t = p.z - b[1], bo = b[3] - p.z, m = Math.min(l, rr, t, bo);
      if (m === l) { p.x = b[0] - r; hitNx = -1; hitNz = 0; } else if (m === rr) { p.x = b[2] + r; hitNx = 1; hitNz = 0; }
      else if (m === t) { p.z = b[1] - r; hitNx = 0; hitNz = -1; } else { p.z = b[3] + r; hitNx = 0; hitNz = 1; }
    }
  }
  return hit;
}
function insideBuilding(x, z) {
  var bi = Math.floor(x / CELL), bj = Math.floor(z / CELL);
  if (bi < 0 || bj < 0 || bi >= N || bj >= N) return false;
  var boxes = blockBoxes[bi + bj * N], k;
  for (k = 0; k < boxes.length; k++) if (x > boxes[k][0] - 0.6 && x < boxes[k][2] + 0.6 && z > boxes[k][1] - 0.6 && z < boxes[k][3] + 0.6) return true;
  return false;
}

// ===================== audio =====================
var AC = null, master = null, engOsc = null, engGain = null, sirOsc = null, sirGain = null, noiseBuf = null, soundOn = true, radioOn = true;
function initAudio() {
  if (AC) { try { if (AC.resume) AC.resume(); } catch (e0) {} return; }
  try {
    var Ctor = window.AudioContext || window.webkitAudioContext; if (!Ctor) return;
    AC = new Ctor(); master = AC.createGain(); master.gain.value = 0.5; master.connect(AC.destination);
    engOsc = AC.createOscillator(); engOsc.type = 'sawtooth'; engOsc.frequency.value = 50;
    var lp = AC.createBiquadFilter(); lp.type = 'lowpass'; lp.frequency.value = 420;
    engGain = AC.createGain(); engGain.gain.value = 0; engOsc.connect(lp); lp.connect(engGain); engGain.connect(master); engOsc.start(0);
    sirOsc = AC.createOscillator(); sirOsc.type = 'square'; sirGain = AC.createGain(); sirGain.gain.value = 0;
    sirOsc.connect(sirGain); sirGain.connect(master); sirOsc.start(0);
    noiseBuf = AC.createBuffer(1, 11025, 22050); var d = noiseBuf.getChannelData(0), i;
    for (i = 0; i < d.length; i++) d[i] = (Math.random() * 2 - 1) * (1 - i / d.length);
  } catch (e) { AC = null; }
}
function tone(freq, dur, type, vol, slide) {
  if (!AC || !soundOn) return;
  try {
    var o = AC.createOscillator(), g = AC.createGain(), t = AC.currentTime; o.type = type || 'square'; o.frequency.setValueAtTime(freq, t);
    if (slide) o.frequency.linearRampToValueAtTime(slide, t + dur);
    g.gain.setValueAtTime(vol || 0.2, t); g.gain.linearRampToValueAtTime(0.0001, t + dur);
    o.connect(g); g.connect(master); o.start(t); o.stop(t + dur + 0.02);
  } catch (e) {}
}
function bang(vol, rate) {
  if (!AC || !soundOn || !noiseBuf) return;
  try {
    var s = AC.createBufferSource(), g = AC.createGain(); s.buffer = noiseBuf; s.playbackRate.value = rate || 1; g.gain.value = vol;
    s.connect(g); g.connect(master); s.start(0);
  } catch (e) {}
}
// the car radio: a small synth loop (bass, arpeggio, kick)
var radioStep = 0, radioT = 0, BASS = [55, 55, 43.65, 49], ARP = [0, 3, 7, 12, 7, 3, 10, 7];
function radioTick(dt) {
  radioT -= dt; if (radioT > 0) return; radioT += 0.136;
  var bar = Math.floor(radioStep / 16) % 4, st = radioStep % 16, root = BASS[bar];
  if (st % 4 === 0) tone(110, 0.12, 'sine', 0.5, 40);
  if (st % 2 === 0) tone(root, 0.13, 'sawtooth', 0.16);
  tone(root * 4 * Math.pow(2, ARP[st % 8] / 12), 0.1, 'square', 0.05);
  if (st === 4 || st === 12) bang(0.12, 2.5);
  radioStep++;
}

// ===================== game state =====================
var cars = [], peds = [], fx = [], pickups = [];
var P = { x: HOSP.x, z: HOSP.z, h: Math.PI / 2, car: null, hp: 100, money: 0, phase: 0, fireT: 0, moving: false, y: 0.15 };
var wanted = 0, escapeT = 0, bustT = 0, copShootT = 0, jobs = 0;
var state = 'title', deadT = 0, time = 0, frame = 0;
var mission = null, boothArmed = true, msgT = 0;
var camYaw = Math.PI / 2, camX = 0, camY = 3, camZ = 0, camFx = 0, camFz = 1;

try { var sv = JSON.parse(window.localStorage.getItem('costaneon') || '{}'); P.money = sv.money || 0; jobs = sv.jobs || 0; } catch (e1) {}
function save() { try { window.localStorage.setItem('costaneon', JSON.stringify({ money: P.money, jobs: jobs })); } catch (e) {} }

function newCar(model, x, z, h, tint) {
  var m = MODELS[model];
  return { m: model, x: x, z: z, y: 0, h: h, vx: 0, vz: 0, hp: 100, tint: tint || pickTint(model), ai: null, cop: model === COP, parked: false,
    wreck: false, burn: 0, exploded: false, steer: 0, thr: 0, hb: false, r: m.W * 0.55, half: m.L * 0.28, stuck: 0, rev: 0, gone: false, mission: false, deadT: 0, smoke: 0 };
}
var DIRS = [[0, 1], [1, 0], [0, -1], [-1, 0]];
function aiTarget(a) {
  var s = a.phase === 0 ? -10 : 10;
  a.tx = nodeC(a.nx) + a.dx * s - a.dz * LANE; a.tz = nodeC(a.nz) + a.dz * s + a.dx * LANE;
}
function chooseDir(a, chase) {
  var opts = [], k, best = null, bd = 1e9;
  for (k = 0; k < 4; k++) {
    var d = DIRS[k], nx = a.nx + d[0], nz = a.nz + d[1];
    if (d[0] === -a.dx && d[1] === -a.dz) continue;
    if (nx < 0 || nz < 0 || nx > N || nz > N) continue;
    opts.push(d); if (d[0] === a.dx && d[1] === a.dz) opts.push(d);
    var dd = Math.abs(nodeC(nx) - P.x) + Math.abs(nodeC(nz) - P.z); if (dd < bd) { bd = dd; best = d; }
  }
  var pick = opts.length === 0 ? [-a.dx, -a.dz] : (chase ? best : opts[rint(opts.length)]);
  a.dx = pick[0]; a.dz = pick[1];
}
function placeOnRoad(c, minD, maxD) {
  for (var t = 0; t < 30; t++) {
    var i = rint(N + 1), j = rint(N + 1), d = DIRS[rint(4)], ni = i + d[0], nj = j + d[1];
    if (ni < 0 || nj < 0 || ni > N || nj > N) continue;
    var x = nodeC(i) + d[0] * 10 - d[1] * LANE, z = nodeC(j) + d[1] * 10 + d[0] * LANE, dx = x - P.x, dz = z - P.z, dist = Math.sqrt(dx * dx + dz * dz);
    if (dist < minD || dist > maxD) continue;
    var ok = true, k;
    for (k = 0; k < cars.length; k++) if (cars[k] !== c && Math.abs(cars[k].x - x) + Math.abs(cars[k].z - z) < 12) { ok = false; break; }
    if (!ok) continue;
    c.x = x; c.z = z; c.h = Math.atan2(d[0], d[1]); c.vx = d[0] * 8; c.vz = d[1] * 8;
    c.ai = { nx: ni, nz: nj, dx: d[0], dz: d[1], phase: 0, tx: 0, tz: 0, chase: c.cop, ghost: 0 }; aiTarget(c.ai);
    return true;
  }
  return false;
}
function spawnTraffic(minD) {
  var c = newCar(civModel(), 0, 0, 0);
  if (placeOnRoad(c, minD, 215)) cars.push(c);
}
function pedPos(p) {
  var xa = p.bi * CELL + ROAD + 2, za = p.bj * CELL + ROAD + 2, L = BLOCK - 4, s = p.s;
  if (s < L) { p.x = xa + s; p.z = za; } else if (s < 2 * L) { p.x = xa + L; p.z = za + s - L; }
  else if (s < 3 * L) { p.x = xa + L - (s - 2 * L); p.z = za + L; } else { p.x = xa; p.z = za + L - (s - 3 * L); }
  p.x += p.ox; p.z += p.oz;
}
function placePed(p, minD, maxD) {
  for (var t = 0; t < 20; t++) {
    p.bi = rint(N); p.bj = rint(N); p.s = Math.random() * 4 * (BLOCK - 4); p.ox = 0; p.oz = 0; pedPos(p);
    var dx = p.x - P.x, dz = p.z - P.z, d = Math.sqrt(dx * dx + dz * dz);
    if (d >= minD && d <= maxD) break;
  }
  p.dir = Math.random() < 0.5 ? 1 : -1; p.speed = rnd(1.1, 1.7); p.state = 0; p.t = 0; p.h = 0; p.phase = Math.random() * 6;
  p.tint = TINTS[rint(TINTS.length)];
}
function attachPed(p, x, z) { // the nearest point of the nearest block's pavement, keeping the offset to walk it off
  p.bi = clamp(Math.floor(x / CELL), 0, N - 1); p.bj = clamp(Math.floor(z / CELL), 0, N - 1);
  var xa = p.bi * CELL + ROAD + 2, za = p.bj * CELL + ROAD + 2, L = BLOCK - 4, lx = clamp(x - xa, 0, L), lz = clamp(z - za, 0, L);
  var m = Math.min(lz, L - lx, L - lz, lx);
  p.s = m === lz ? lx : (m === L - lx ? L + lz : (m === L - lz ? 2 * L + (L - lx) : 3 * L + (L - lz)));
  p.ox = 0; p.oz = 0; pedPos(p); p.ox = x - p.x; p.oz = z - p.z; pedPos(p);
}
function addFx(x, y, z, size, life, tint, vy, grow) { if (fx.length < 60) fx.push({ x: x, y: y, z: z, sx: size, sy: size, sz: size, yaw: Math.random() * 3, life: life, max: life, tint: tint, vy: vy || 0, grow: grow || 0 }); }
function initWorld() {
  var k;
  cars = []; peds = []; fx = []; pickups = [];
  for (k = 0; k < kerbSpots.length; k++) {
    var s = kerbSpots[k], c = newCar(civModel(), s.x, s.z, s.h); c.parked = true; if (c.m === TAXI) { c.m = 1; c.tint = pickTint(1); }
    c.y = onBlock(s.x, s.z) ? 0.15 : 0; cars.push(c);
  }
  var first = newCar(0, 2 * CELL + ROAD / 2 + KERB, HOSP.z + 8, Math.PI, [0.95, 0.3, 0.6]); first.parked = true; cars.push(first);
  for (k = 0; k < 20; k++) spawnTraffic(35);
  for (k = 0; k < 26; k++) { var p = {}; placePed(p, 10, 130); peds.push(p); }
  seed = 77;
  for (k = 0; k < 30; k++) {
    var bi = Math.floor(srnd() * N), bj = Math.floor(srnd() * N), side = Math.floor(srnd() * 4), t = 6 + srnd() * 44;
    var x0 = bi * CELL + ROAD, z0 = bj * CELL + ROAD;
    var x = side === 0 ? x0 + t : (side === 1 ? x0 + BLOCK - 2.6 : (side === 2 ? x0 + t : x0 + 2.6));
    var z = side === 0 ? z0 + 2.6 : (side === 1 ? z0 + t : (side === 2 ? z0 + BLOCK - 2.6 : z0 + t));
    pickups.push({ x: x, z: z, type: k % 6 === 5 ? 1 : 0, t: 0 });
  }
}

// ===================== crime and punishment =====================
function crime(n) { wanted = Math.min(5, wanted + n); escapeT = 0; }
function say(text, secs) { $('msg').textContent = text; msgT = secs || 3; }
function big(text, colour) { var b = $('big'); b.textContent = text; b.style.color = colour; b.style.display = 'block'; }
function copCount() { var n = 0, k; for (k = 0; k < cars.length; k++) if (cars[k].cop && cars[k].ai && !cars[k].wreck) n++; return n; }
function nearestCopDist() {
  var best = 1e9, k;
  for (k = 0; k < cars.length; k++) { var c = cars[k]; if (!c.cop || !c.ai || c.wreck) continue; var d = Math.abs(c.x - P.x) + Math.abs(c.z - P.z); if (d < best) best = d; }
  return best;
}
function hurtPlayer(n) {
  if (state !== 'play') return;
  P.hp -= n;
  if (P.hp <= 0) { P.hp = 0; state = 'dead'; deadT = 3.5; big('MORRESTE', '#ff3b5c'); tone(220, 1.2, 'sawtooth', 0.3, 50); failMission('Missão falhada'); }
}
function busted() { state = 'dead'; deadT = 3.5; big('APANHADO', '#4da3ff'); tone(330, 1, 'square', 0.2, 110); failMission('Missão falhada'); P.busted = true; }
function respawn() {
  var at = P.busted ? STATION : HOSP, fee = P.busted ? Math.floor(P.money * 0.1) + 50 : 100;
  P.money = Math.max(0, P.money - fee); P.busted = false;
  if (P.car) { P.car.thr = 0; P.car = null; }
  P.x = at.x; P.z = at.z; P.hp = 100; P.y = 0.15; wanted = 0; state = 'play'; $('big').style.display = 'none';
  for (var k = 0; k < cars.length; k++) if (cars[k].cop && cars[k].ai) cars[k].gone = true;
  say(at === HOSP ? 'Hospital: -$' + fee : 'Esquadra: -$' + fee, 4); save();
}
function explode(c) {
  c.exploded = true; c.wreck = true; c.burn = 0; c.tint = [0.06, 0.06, 0.06]; c.ai = null; c.deadT = 30;
  var k; for (k = 0; k < 9; k++) addFx(c.x + rnd(-1.5, 1.5), rnd(0.3, 1.5), c.z + rnd(-1.5, 1.5), rnd(1, 2.4), rnd(0.4, 0.9), k % 2 ? [1, 0.6, 0.1] : [1, 0.9, 0.3], 4, 3);
  bang(0.9, 0.35);
  for (k = 0; k < cars.length; k++) {
    var o = cars[k]; if (o === c) continue; var dx = o.x - c.x, dz = o.z - c.z, d = Math.sqrt(dx * dx + dz * dz);
    if (d < 9) { o.hp -= 70 * (1 - d / 9) + 10; o.vx += dx / (d + 0.1) * 8; o.vz += dz / (d + 0.1) * 8; o.parked = false; }
  }
  for (k = 0; k < peds.length; k++) { var p = peds[k]; if (p.state !== 2 && Math.abs(p.x - c.x) + Math.abs(p.z - c.z) < 9) killPed(p, false); }
  var pd = Math.sqrt((P.x - c.x) * (P.x - c.x) + (P.z - c.z) * (P.z - c.z));
  if (P.car === c) hurtPlayer(200); else if (pd < 9) hurtPlayer(80 * (1 - pd / 9) + 10);
  if (mission && mission.car === c) failMission('O carro ficou destruído');
}
function killPed(p, byPlayer) {
  p.state = 2; p.t = 12;
  if (Math.random() < 0.6) pickups.push({ x: p.x, z: p.z, type: 0, t: 0, temp: 25 });
  if (byPlayer) crime(1);
  tone(500, 0.25, 'sawtooth', 0.15, 150);
}
function scarePeds(x, z, r) { for (var k = 0; k < peds.length; k++) { var p = peds[k]; if (p.state === 0 && Math.abs(p.x - x) + Math.abs(p.z - z) < r) { p.state = 1; p.t = 8; } } }

// ===================== missions =====================
function roadPointFar(minD) {
  for (var t = 0; t < 40; t++) {
    var i = rint(N + 1), j = rint(N), x = nodeC(i) + KERB * (Math.random() < 0.5 ? 1 : -1), z = j * CELL + ROAD + 10 + Math.random() * 36;
    if (Math.abs(x - P.x) + Math.abs(z - P.z) > minD) return { x: x, z: z };
  }
  return { x: nodeC(0) + KERB, z: 40 };
}
function startMission() {
  var kind = (jobs + rint(2)) % 3, t;
  if (kind === 0) {
    t = roadPointFar(260);
    mission = { name: 'Entrega expresso', stage: 0, tx: t.x, tz: t.z, time: (Math.abs(t.x - P.x) + Math.abs(t.z - P.z)) / 10 + 22, reward: 300, kind: 0 };
    say('Entrega expresso: chega ao destino antes do tempo acabar', 5);
  } else if (kind === 1) {
    t = roadPointFar(200);
    var model = [0, 6, 4, 7][rint(4)], c = newCar(model, t.x, t.z, 0, [0.95, 0.3, 0.6]); c.parked = true; c.mission = true; cars.push(c);
    mission = { name: 'Carro por encomenda', stage: 0, tx: t.x, tz: t.z, time: 0, reward: 600, kind: 1, car: c };
    say('Rouba o ' + MODELS[model].name + ' cor-de-rosa e leva-o à garagem', 6);
  } else {
    var pts = [], k, x = P.x, z = P.z, total = 0;
    for (k = 0; k < 5; k++) {
      var best = null;
      for (t = 0; t < 30 && !best; t++) { var i = rint(N + 1), j = rint(N + 1), d = Math.abs(nodeC(i) - x) + Math.abs(nodeC(j) - z); if (d > 130 && d < 330) { best = { x: nodeC(i), z: nodeC(j) }; total += d; } }
      if (!best) best = { x: nodeC(rint(N + 1)), z: nodeC(rint(N + 1)) };
      pts.push(best); x = best.x; z = best.z;
    }
    mission = { name: 'Corrida de rua', stage: 0, pts: pts, tx: pts[0].x, tz: pts[0].z, time: total / 11 + 20, reward: 450, kind: 2 };
    say('Corrida de rua: passa pelos 5 pontos a tempo', 5);
  }
  tone(660, 0.1, 'square', 0.2); tone(880, 0.2, 'square', 0.2);
}
function failMission(why) {
  if (!mission) return;
  if (mission.car) mission.car.mission = false;
  mission = null; say(why, 4); boothArmed = false;
}
function winMission() {
  P.money += mission.reward; jobs++; say('Trabalho feito! +$' + mission.reward, 5); big('MISSÃO CUMPRIDA', '#ffd84d');
  setTimeout(function () { if (state === 'play') $('big').style.display = 'none'; }, 2500);
  tone(523, 0.12, 'square', 0.2); setTimeout(function () { tone(784, 0.3, 'square', 0.2); }, 130);
  mission = null; boothArmed = false; save();
}
function updateMission(dt) {
  var k, near = false;
  for (k = 0; k < BOOTHS.length; k++) if (Math.abs(BOOTHS[k].x - P.x) + Math.abs(BOOTHS[k].z - P.z) < 4.5) near = true;
  if (!near) boothArmed = true;
  if (!mission) { if (near && boothArmed && !P.car) startMission(); return; }
  var m = mission;
  if (m.time > 0) { m.time -= dt; if (m.time <= 0) { failMission('Acabou o tempo'); return; } }
  if (m.kind === 1 && m.stage === 0) { m.tx = m.car.x; m.tz = m.car.z; if (P.car === m.car) { m.stage = 1; m.tx = GARAGE.x; m.tz = GARAGE.z; say('Leva-o à garagem (G no mapa)', 4); } return; }
  var d = Math.abs(m.tx - P.x) + Math.abs(m.tz - P.z);
  if (m.kind === 0 && d < 7) winMission();
  else if (m.kind === 1 && P.car === m.car && d < 6 && Math.abs(P.car.vx) + Math.abs(P.car.vz) < 5) {
    var c = m.car; P.car = null; P.x = c.x + 2.5; P.z = c.z; c.gone = true; winMission();
  } else if (m.kind === 2 && d < 11) {
    m.stage++; tone(880, 0.12, 'square', 0.2);
    if (m.stage >= m.pts.length) winMission(); else { m.tx = m.pts[m.stage].x; m.tz = m.pts[m.stage].z; }
  }
}

// ===================== input =====================
var keys = {}, stick = { id: null, ox: 0, oy: 0, x: 0, y: 0 }, btn = { A: 0, B: 0, C: 0 }, tapD = false;
window.addEventListener('keydown', function (e) {
  keys[e.keyCode] = 1;
  if (e.keyCode === 69 || e.keyCode === 13) tapD = true;
  if (e.keyCode === 27 || e.keyCode === 80) togglePause();
  if (e.keyCode === 82) radioOn = !radioOn;
  if (e.keyCode >= 32 && e.keyCode <= 40) e.preventDefault();
});
window.addEventListener('keyup', function (e) { keys[e.keyCode] = 0; });
var PE = !!window.PointerEvent;
function onPress(el, down, move, up) {
  if (PE) {
    el.addEventListener('pointerdown', function (e) { e.preventDefault(); try { el.setPointerCapture(e.pointerId); } catch (x) {} down(e.pointerId, e.clientX, e.clientY); });
    if (move) el.addEventListener('pointermove', function (e) { move(e.pointerId, e.clientX, e.clientY); });
    var end = function (e) { up(e.pointerId); };
    el.addEventListener('pointerup', end); el.addEventListener('pointercancel', end);
  } else {
    var each = function (e, f) { e.preventDefault(); for (var i = 0; i < e.changedTouches.length; i++) { var t = e.changedTouches[i]; f(t.identifier, t.clientX, t.clientY); } };
    el.addEventListener('touchstart', function (e) { each(e, down); });
    if (move) el.addEventListener('touchmove', function (e) { each(e, move); });
    el.addEventListener('touchend', function (e) { each(e, up); }); el.addEventListener('touchcancel', function (e) { each(e, up); });
    el.addEventListener('mousedown', function (e) { down('m', e.clientX, e.clientY); });
    if (move) window.addEventListener('mousemove', function (e) { move('m', e.clientX, e.clientY); });
    window.addEventListener('mouseup', function () { up('m'); });
  }
}
var knob = $('knob'), base = $('base');
onPress($('zone'), function (id, x, y) {
  if (stick.id !== null) return; stick.id = id; stick.ox = x; stick.oy = y; stick.x = stick.y = 0;
  base.style.display = 'block'; base.style.left = (x - 55) + 'px'; base.style.top = (y - 55) + 'px'; knob.style.left = '30px'; knob.style.top = '30px';
}, function (id, x, y) {
  if (id !== stick.id) return;
  var dx = (x - stick.ox) / 50, dy = (y - stick.oy) / 50, l = Math.sqrt(dx * dx + dy * dy); if (l > 1) { dx /= l; dy /= l; }
  stick.x = dx; stick.y = -dy; knob.style.left = (30 + dx * 40) + 'px'; knob.style.top = (30 + dy * 40) + 'px';
}, function (id) { if (id !== stick.id) return; stick.id = null; stick.x = stick.y = 0; base.style.display = 'none'; });
function holdBtn(id, name) { var el = $(id); onPress(el, function () { btn[name] = 1; el.className = 'btn on'; }, null, function () { btn[name] = 0; el.className = 'btn'; }); }
holdBtn('bA', 'A'); holdBtn('bB', 'B'); holdBtn('bC', 'C');
onPress($('bD'), function () { tapD = true; }, null, function () {});
onPress($('bP'), function () { togglePause(); }, null, function () {});
onPress($('bR'), function () { radioOn = !radioOn; $('bR').style.opacity = radioOn ? 1 : 0.4; }, null, function () {});
function clickBtn(id, f) { $(id).addEventListener('click', f); }
clickBtn('start', function () { initAudio(); $('title').style.display = 'none'; state = 'play'; say('Encontra uma cabine telefónica (T no mapa) para arranjar trabalho', 6); });
clickBtn('resume', function () { togglePause(); });
clickBtn('qual', function () { quality = quality === 1 ? 1.5 : (quality === 1.5 ? 2 : 1); labelMenu(); resize(); });
clickBtn('snd', function () { soundOn = !soundOn; labelMenu(); });
clickBtn('reset', function () { P.money = 0; jobs = 0; save(); labelMenu(); });
function labelMenu() {
  $('qual').textContent = 'Qualidade: ' + (quality === 1 ? 'rápida' : (quality === 1.5 ? 'média' : 'alta'));
  $('snd').textContent = 'Som: ' + (soundOn ? 'ligado' : 'desligado');
  $('stats').textContent = 'Dinheiro $' + P.money + '  ·  Trabalhos feitos: ' + jobs;
}
function togglePause() {
  if (state === 'play') { state = 'pause'; labelMenu(); $('pause').style.display = 'block'; if (engGain) { engGain.gain.value = 0; sirGain.gain.value = 0; } }
  else if (state === 'pause') { state = 'play'; $('pause').style.display = 'none'; }
}
window.gamePause = function () { if (state === 'play') togglePause(); return state; };
document.addEventListener('visibilitychange', function () { if (document.hidden) window.gamePause(); });
document.addEventListener('contextmenu', function (e) { e.preventDefault(); });

// ===================== simulation =====================
var tmpC = { x: 0, z: 0 };
function carPhys(c, dt) {
  var m = MODELS[c.m], s = Math.sin(c.h), co = Math.cos(c.h);
  var vf = c.vx * s + c.vz * co, vl = c.vx * co - c.vz * s, t = c.wreck ? 0 : c.thr;
  if (t > 0) { if (vf < -0.5) vf += m.brake * dt; else vf += m.acc * t * dt * (1 - clamp(vf / m.max, 0, 1)); }
  else if (t < 0) { if (vf > 0.5) vf += m.brake * t * dt; else vf += m.acc * 0.7 * t * dt * (1 - clamp(-vf / (m.max * 0.35), 0, 1)); }
  else { var dr = 3 * dt; if (vf > dr) vf -= dr; else if (vf < -dr) vf += dr; else vf = 0; }
  vf -= vf * 0.12 * dt;
  if (c.hb) { var hb = 9 * dt; if (vf > hb) vf -= hb; else if (vf < -hb) vf += hb; else vf = 0; }
  vl *= Math.exp(-(c.hb ? 1.6 : m.grip) * dt);
  c.vx = s * vf + co * vl; c.vz = co * vf - s * vl;
  c.h -= c.steer * m.steer * (c.hb ? 1.5 : 1) / (1 + Math.abs(vf) * 0.035) * dt * clamp(vf / 5, -1, 1);
  c.x += c.vx * dt; c.z += c.vz * dt;
  if (c.x < -22) { c.x = -22; c.vx = 0; } else if (c.x > WORLD + 22) { c.x = WORLD + 22; c.vx = 0; }
  if (c.z < -22) { c.z = -22; c.vz = 0; } else if (c.z > WORLD + 22) { c.z = WORLD + 22; c.vz = 0; }
  s = Math.sin(c.h); co = Math.cos(c.h);
  for (var k = -1; k <= 1; k += 2) {
    var ox = c.x + s * c.half * k, oz = c.z + co * c.half * k; tmpC.x = ox; tmpC.z = oz;
    if (pushOut(tmpC, c.r)) {
      c.x += tmpC.x - ox; c.z += tmpC.z - oz;
      var vn = c.vx * hitNx + c.vz * hitNz;
      if (vn < 0) { c.vx -= 1.25 * vn * hitNx; c.vz -= 1.25 * vn * hitNz; if (vn < -5) { damageCar(c, (-vn - 5) * 3); if (c === P.car) bang(Math.min(0.6, -vn * 0.03), 0.8); } }
      c.h += k * 0.6 * dt * (hitNx * co - hitNz * s) * sgn(vf);
    }
  }
  var ty = onBlock(c.x, c.z) ? 0.15 : 0; c.y += (ty - c.y) * Math.min(1, dt * 14);
}
function damageCar(c, n) {
  if (c.exploded) return;
  c.hp -= n;
  if (c.hp <= 0 && !c.wreck) { c.wreck = true; c.burn = 4.5; if (c === P.car) say('O carro vai explodir, sai!', 3); if (mission && mission.car === c) failMission('O carro ficou destruído'); }
}
function carPairs() {
  var n = cars.length, i, j, a, b, ka, kb;
  for (i = 0; i < n; i++) {
    a = cars[i];
    for (j = i + 1; j < n; j++) {
      b = cars[j];
      var dx = a.x - b.x, dz = a.z - b.z, reach = a.half + a.r + b.half + b.r;
      if (dx > reach || dx < -reach || dz > reach || dz < -reach) continue;
      if (a.parked && b.parked) continue;
      var sa = Math.sin(a.h), ca = Math.cos(a.h), sb = Math.sin(b.h), cb = Math.cos(b.h);
      for (ka = -1; ka <= 1; ka += 2) for (kb = -1; kb <= 1; kb += 2) {
        var ax = a.x + sa * a.half * ka, az = a.z + ca * a.half * ka, bx = b.x + sb * b.half * kb, bz = b.z + cb * b.half * kb;
        var ex = ax - bx, ez = az - bz, d2 = ex * ex + ez * ez, rr = a.r + b.r;
        if (d2 >= rr * rr || d2 < 1e-6) continue;
        var d = Math.sqrt(d2), nx = ex / d, nz = ez / d, pen = (rr - d) * 0.5;
        a.x += nx * pen; a.z += nz * pen; b.x -= nx * pen; b.z -= nz * pen;
        var vr = (a.vx - b.vx) * nx + (a.vz - b.vz) * nz;
        if (vr < 0) {
          var jimp = -1.3 * vr * 0.5;
          a.vx += nx * jimp; a.vz += nz * jimp; b.vx -= nx * jimp; b.vz -= nz * jimp;
          a.parked = false; b.parked = false;
          if (vr < -4) {
            damageCar(a, (-vr - 4) * 2.2); damageCar(b, (-vr - 4) * 2.2);
            if (a === P.car || b === P.car) { bang(Math.min(0.6, -vr * 0.04), 0.9); var o = a === P.car ? b : a; if (o.cop && o.ai) crime(0.5); else if (o.ai && vr < -9) crime(0.25); }
          }
        }
      }
    }
  }
}
function aiDrive(c, dt) {
  var a = c.ai, m = MODELS[c.m], s = Math.sin(c.h), co = Math.cos(c.h), vf = c.vx * s + c.vz * co, tx, tz, direct = false, k;
  var chasing = a.chase && wanted > 0 && state === 'play';
  if (chasing) { var pdx = P.x - c.x, pdz = P.z - c.z; if (pdx * pdx + pdz * pdz < 45 * 45) { direct = true; tx = P.x; tz = P.z; a.wasDirect = true; } }
  if (!direct) {
    if (a.wasDirect) { a.wasDirect = false; a.nx = clamp(Math.round((c.x - ROAD / 2) / CELL), 0, N); a.nz = clamp(Math.round((c.z - ROAD / 2) / CELL), 0, N); a.phase = 0; aiTarget(a); }
    var ex = a.tx - c.x, ez = a.tz - c.z;
    if (ex * ex + ez * ez < 12 || ex * a.dx + ez * a.dz < 0.5) {
      if (a.phase === 0) { chooseDir(a, chasing); a.phase = 1; } else { a.nx += a.dx; a.nz += a.dz; a.phase = 0; }
      aiTarget(a);
    }
    tx = a.tx; tz = a.tz;
  }
  var diff = wrap(Math.atan2(tx - c.x, tz - c.z) - c.h);
  var cruise = chasing ? m.max * (direct ? 0.75 : 0.9) : 10;
  if (Math.abs(diff) > 0.5) cruise = Math.min(cruise, chasing ? 11 : 6);
  if (!chasing && a.ghost <= 0) {
    for (k = 0; k < cars.length; k++) {
      var o = cars[k]; if (o === c) continue;
      var rx = o.x - c.x, rz = o.z - c.z; if (rx > 20 || rx < -20 || rz > 20 || rz < -20) continue;
      var f = rx * s + rz * co, l = rx * co - rz * s;
      if (f > 0 && f < 7 + vf * 0.9 && Math.abs(l) < 1.8) { cruise = 0; break; }
    }
    if (!P.car) { var qx = P.x - c.x, qz = P.z - c.z, qf = qx * s + qz * co, ql = qx * co - qz * s; if (qf > 0 && qf < 6 + vf * 0.9 && Math.abs(ql) < 1.5) cruise = 0; }
  }
  if (a.ghost > 0) a.ghost -= dt;
  c.steer = clamp(-diff * 2.2, -1, 1);
  if (vf < cruise - 0.5) c.thr = chasing ? 1 : 0.6; else if (vf > cruise + 1.5) c.thr = -0.6; else c.thr = 0;
  if (cruise === 0 && Math.abs(vf) < 0.3) { c.thr = 0; c.vx = 0; c.vz = 0; }
  // stuck: wait a little, then back off, then give up waiting
  if (Math.abs(vf) < 0.6) c.stuck += dt; else if (c.rev <= 0) c.stuck = 0;
  if (c.stuck > (cruise === 0 ? 7 : 2.2) && c.rev <= 0) { c.rev = 1.3; a.ghost = 3; }
  if (c.rev > 0) { c.rev -= dt; c.thr = -0.8; c.steer = -c.steer; if (c.rev <= 0) c.stuck = 0; }
}
function nearestCar(maxD) {
  var best = null, bd = maxD * maxD, k;
  for (k = 0; k < cars.length; k++) { var c = cars[k]; if (c.exploded) continue; var dx = c.x - P.x, dz = c.z - P.z, d = dx * dx + dz * dz; if (d < bd) { bd = d; best = c; } }
  return best;
}
function enterCar(c) {
  if (c.ai) {
    var p = {}; placePed(p, 0, 9999); attachPed(p, c.x + Math.cos(c.h) * 2, c.z - Math.sin(c.h) * 2); p.state = 1; p.t = 10; peds.push(p);
    crime(c.cop ? 1.5 : 0.6); scarePeds(c.x, c.z, 25);
  }
  c.ai = null; c.parked = false; P.car = c; c.stuck = 0; c.rev = 0;
  say(MODELS[c.m].name, 2.5); tone(180, 0.08, 'square', 0.15);
}
function exitCar() {
  var c = P.car, vf = Math.abs(c.vx) + Math.abs(c.vz);
  if (vf > 9) { say('Abranda para sair', 1.5); return; }
  c.thr = 0; c.steer = 0; c.hb = true;
  var k, side;
  for (k = 0; k < 2; k++) {
    side = k ? -1 : 1; P.x = c.x + Math.cos(c.h) * 1.9 * side; P.z = c.z - Math.sin(c.h) * 1.9 * side;
    if (!insideBuilding(P.x, P.z)) break;
  }
  P.h = c.h; P.car = null;
}
function fire() {
  P.fireT = 0.3;
  var fxd = Math.sin(P.h), fzd = Math.cos(P.h), best = null, bd = 45, isPed = false, k, dx, dz, d;
  for (k = 0; k < peds.length; k++) {
    var p = peds[k]; if (p.state === 2) continue; dx = p.x - P.x; dz = p.z - P.z; d = Math.sqrt(dx * dx + dz * dz);
    if (d < bd && d > 0.5 && (dx * fxd + dz * fzd) / d > 0.6) { bd = d; best = p; isPed = true; }
  }
  for (k = 0; k < cars.length; k++) {
    var c = cars[k]; if (c.exploded) continue; dx = c.x - P.x; dz = c.z - P.z; d = Math.sqrt(dx * dx + dz * dz);
    if (d < bd && d > 1 && (dx * fxd + dz * fzd) / d > 0.75) { bd = d; best = c; isPed = false; }
  }
  var hx = P.x + fxd * 45, hz = P.z + fzd * 45;
  if (best) {
    hx = best.x; hz = best.z; P.h = Math.atan2(hx - P.x, hz - P.z);
    if (isPed) killPed(best, true);
    else { damageCar(best, 14); best.parked = false; addFx(hx, 1, hz, 0.4, 0.2, [1, 0.9, 0.4], 2, 1); if (best.cop && best.ai) crime(0.6); }
  }
  dx = hx - P.x; dz = hz - P.z; d = Math.sqrt(dx * dx + dz * dz);
  fx.push({ x: P.x + dx / 2, y: 1.3, z: P.z + dz / 2, sx: 0.05, sy: 0.05, sz: d, yaw: Math.atan2(dx, dz), life: 0.07, max: 0.07, tint: [1, 0.95, 0.6], vy: 0, grow: 0 });
  bang(0.5, 1.6); crime(nearestCopDist() < 90 || wanted > 0 ? 0.12 : 0.04); scarePeds(P.x, P.z, 40);
}

function update(dt) {
  time += dt; frame++;
  var k, c, p, dx, dz, d;
  var sx = clamp(stick.x + (keys[39] || keys[68] ? 1 : 0) - (keys[37] || keys[65] ? 1 : 0), -1, 1);
  var sy = clamp(stick.y + (keys[38] || keys[87] ? 1 : 0) - (keys[40] || keys[83] ? 1 : 0), -1, 1);
  var alive = state === 'play';
  if (!alive) { sx = sy = 0; tapD = false; }

  // ---- the player
  var near = null;
  if (P.car) {
    c = P.car;
    c.steer = sx; c.hb = !!(btn.C || keys[32]);
    var gas = Math.max(btn.A, sy > 0.3 ? sy : 0), brk = Math.max(btn.B, sy < -0.3 ? -sy : 0);
    c.thr = alive ? gas - brk : 0;
    if (tapD) exitCar();
    if (P.car) { P.x = c.x; P.z = c.z; P.h = c.h; }
  } else {
    var mag = Math.sqrt(sx * sx + sy * sy);
    P.moving = mag > 0.15;
    if (P.moving) {
      var run = btn.B || keys[16] || mag > 0.95, sp = (run ? 7 : 3.6) * Math.min(1, mag);
      var mx = (Math.sin(camYaw) * sy - Math.cos(camYaw) * sx) / mag, mz = (Math.cos(camYaw) * sy + Math.sin(camYaw) * sx) / mag;
      P.x += mx * sp * dt; P.z += mz * sp * dt;
      P.h += wrap(Math.atan2(mx, mz) - P.h) * Math.min(1, dt * 12); P.phase += sp * dt * 2.2;
    }
    P.x = clamp(P.x, -22, WORLD + 22); P.z = clamp(P.z, -22, WORLD + 22);
    pushOut(P, 0.45);
    for (k = 0; k < cars.length; k++) {
      c = cars[k]; dx = P.x - c.x; dz = P.z - c.z; if (dx > 5 || dx < -5 || dz > 5 || dz < -5) continue;
      var s = Math.sin(c.h), co = Math.cos(c.h), e;
      for (e = -1; e <= 1; e++) {
        var ex = P.x - (c.x + s * c.half * e), ez = P.z - (c.z + co * c.half * e), ed = Math.sqrt(ex * ex + ez * ez), rr = c.r + 0.4;
        if (ed < rr && ed > 1e-4) {
          P.x += ex / ed * (rr - ed); P.z += ez / ed * (rr - ed);
          var cs = Math.sqrt(c.vx * c.vx + c.vz * c.vz);
          if (cs > 6 && (c.vx * ex + c.vz * ez) > 0) hurtPlayer(cs * 2.5 * dt * 10);
        }
      }
    }
    P.y += ((onBlock(P.x, P.z) ? 0.15 : 0) - P.y) * Math.min(1, dt * 14);
    near = nearestCar(3.6);
    if (tapD && near && alive) enterCar(near);
    P.fireT -= dt;
    if (alive && (btn.A || keys[70]) && P.fireT <= 0) fire();
  }
  tapD = false;

  // ---- cars
  var traffic = 0, cops = 0;
  for (k = 0; k < cars.length; k++) {
    c = cars[k];
    dx = c.x - P.x; dz = c.z - P.z; d = Math.abs(dx) + Math.abs(dz);
    if (c.ai) {
      if (c.cop) cops++; else traffic++;
      if (d > 300 || (c.cop && wanted <= 0 && d > 140)) { if (c.cop) c.gone = true; else if (!placeOnRoad(c, 80, 215)) c.gone = true; continue; }
      if (c.wreck) c.ai = null; else aiDrive(c, dt);
    } else if (c !== P.car) {
      c.thr = 0; c.steer = 0;
      if (!c.parked && !c.mission && d > 170) c.gone = true;
    }
    if (c.exploded) { c.deadT -= dt; if (c.deadT <= 0 && d > 60) c.gone = true; }
    if (c.burn > 0) {
      c.burn -= dt; c.smoke -= dt;
      if (c.smoke <= 0) { c.smoke = 0.12; addFx(c.x + Math.sin(c.h) * 1.4, 1, c.z + Math.cos(c.h) * 1.4, 0.7, 0.5, Math.random() < 0.5 ? [1, 0.5, 0.1] : [0.15, 0.15, 0.15], 3, 1.5); }
      if (c.burn <= 0) explode(c);
    } else if (c.hp < 40 && !c.wreck) { c.smoke -= dt; if (c.smoke <= 0) { c.smoke = 0.3; addFx(c.x + Math.sin(c.h) * 1.6, 1.1, c.z + Math.cos(c.h) * 1.6, 0.22, 0.6, [0.3, 0.3, 0.32], 3.5, 0.5); } }
    if (c.parked && c !== P.car && c.vx === 0 && c.vz === 0) continue;
    if (!c.ai && c !== P.car && Math.abs(c.vx) + Math.abs(c.vz) < 0.05) { c.vx = c.vz = 0; continue; }
    carPhys(c, dt);
  }
  carPairs();
  for (k = cars.length - 1; k >= 0; k--) if (cars[k].gone && cars[k] !== P.car) { if (mission && mission.car === cars[k]) mission = null; cars.splice(k, 1); }
  if (traffic < 20 && frame % 20 === 0) spawnTraffic(90);

  // ---- police
  if (alive && wanted > 0) {
    if (cops < Math.ceil(wanted) && frame % 45 === 0) { c = newCar(COP, 0, 0, 0); if (placeOnRoad(c, 80, 170)) cars.push(c); }
    var nd = nearestCopDist();
    if (nd > 110) { escapeT += dt; if (escapeT > 8 + 4 * Math.ceil(wanted)) { wanted = 0; say('Despistaste a polícia', 3); } } else escapeT = 0;
    var slow = P.car ? Math.abs(P.car.vx) + Math.abs(P.car.vz) < 2 : true;
    if (nd < 7 && slow) { bustT += dt; if (bustT > (P.car ? 2.5 : 1.6)) busted(); } else bustT = 0;
    if (wanted >= 2 && nd < 30) { copShootT -= dt; if (copShootT <= 0) { copShootT = 0.9 - wanted * 0.1; bang(0.25, 1.8); if (Math.random() < 0.35) { if (P.car) damageCar(P.car, 5); else hurtPlayer(7); } } }
  } else { bustT = 0; }

  // ---- pedestrians
  for (k = peds.length - 1; k >= 0; k--) {
    p = peds[k];
    if (p.state === 2) { p.t -= dt; if (p.t <= 0) { if (peds.length > 26) peds.splice(k, 1); else placePed(p, 70, 140); } continue; }
    var v = p.state === 1 ? 5.5 : p.speed; if (p.state === 1) { p.t -= dt; if (p.t <= 0) p.state = 0; }
    var ox = p.x, oz = p.z;
    p.s += v * p.dir * dt; var per = 4 * (BLOCK - 4); if (p.s < 0) p.s += per; else if (p.s >= per) p.s -= per;
    p.ox *= Math.exp(-dt * 1.5); p.oz *= Math.exp(-dt * 1.5);
    pedPos(p); p.phase += v * dt * 2.2;
    dx = p.x - ox; dz = p.z - oz; if (dx * dx + dz * dz > 1e-8) p.h = Math.atan2(dx, dz);
    dx = p.x - P.x; dz = p.z - P.z;
    if (Math.abs(dx) + Math.abs(dz) > 190) { placePed(p, 70, 140); continue; }
  }
  for (k = 0; k < cars.length; k++) {
    c = cars[k]; var sp2 = c.vx * c.vx + c.vz * c.vz; if (sp2 < 20) continue;
    for (var q = 0; q < peds.length; q++) {
      p = peds[q]; if (p.state === 2) continue; dx = p.x - c.x; dz = p.z - c.z;
      if (dx * dx + dz * dz < (c.r + 0.9) * (c.r + 0.9)) { killPed(p, c === P.car); if (c === P.car) bang(0.3, 0.6); }
      else if (c === P.car && p.state === 0 && dx * dx + dz * dz < 144) { p.state = 1; p.t = 4; }
    }
  }

  // ---- pickups and services
  for (k = pickups.length - 1; k >= 0; k--) {
    var u = pickups[k];
    if (u.temp) { u.temp -= dt; if (u.temp <= 0) { pickups.splice(k, 1); continue; } }
    if (u.t > 0) { u.t -= dt; continue; }
    if (alive && Math.abs(u.x - P.x) + Math.abs(u.z - P.z) < 2.4) {
      if (u.type === 0) { var amt = 20 + rint(8) * 10; P.money += amt; say('+$' + amt, 1.5); tone(1200, 0.08, 'square', 0.15); tone(1600, 0.12, 'square', 0.15); }
      else if (P.hp < 100) { P.hp = 100; say('Saúde reposta', 1.5); tone(700, 0.2, 'sine', 0.3, 1400); } else continue;
      if (u.temp) pickups.splice(k, 1); else u.t = 150;
    }
  }
  if (alive && P.car && Math.abs(SPRAY.x - P.x) + Math.abs(SPRAY.z - P.z) < 5 && Math.abs(P.car.vx) + Math.abs(P.car.vz) < 4 && (wanted > 0 || P.car.hp < 70)) {
    if (P.money >= 100) { P.money -= 100; wanted = 0; P.car.hp = 100; P.car.wreck = false; P.car.burn = 0; P.car.tint = TINTS[rint(TINTS.length)]; if (P.car.cop) { P.car.m = 1; P.car.cop = false; } say('Pintura nova: -$100', 3); tone(400, 0.3, 'sine', 0.3, 900); for (k = 0; k < cars.length; k++) if (cars[k].cop && cars[k].ai) cars[k].ai.chase = false; }
    else if (msgT <= 0) say('A pintura custa $100', 2);
  }
  if (alive) updateMission(dt);

  // ---- effects
  for (k = fx.length - 1; k >= 0; k--) { var f = fx[k]; f.life -= dt; f.y += f.vy * dt; if (f.grow) { f.sx += f.grow * dt; f.sy += f.grow * dt; f.sz += f.grow * dt; } if (f.life <= 0) fx.splice(k, 1); }
  if (state === 'dead') { deadT -= dt; if (deadT <= 0) respawn(); }
  if (msgT > 0) { msgT -= dt; if (msgT <= 0) $('msg').textContent = ''; }

  // ---- camera
  var tyaw = P.h, dist, height, lookAhead;
  if (P.car) { var vfc = P.car.vx * Math.sin(P.h) + P.car.vz * Math.cos(P.h); dist = 8.5 + Math.abs(vfc) * 0.09; height = 3.3; lookAhead = 4; camYaw += wrap(tyaw - camYaw) * Math.min(1, dt * 4.5); }
  else { dist = 5.2; height = 2.7; lookAhead = 2; if (P.moving) camYaw += wrap(tyaw - camYaw) * Math.min(1, dt * 1.6); }
  camFx = Math.sin(camYaw); camFz = Math.cos(camYaw);
  var steps = 6, cd = dist;
  for (k = 1; k <= steps; k++) { var t2 = dist * k / steps; if (insideBuilding(P.x - camFx * t2, P.z - camFz * t2)) { cd = Math.max(1.6, dist * (k - 1) / steps); break; } }
  var cxw = P.x - camFx * cd, czw = P.z - camFz * cd, chh = height + (dist - cd) * 0.25;
  var lerpK = Math.min(1, dt * 12); camX += (cxw - camX) * lerpK; camZ += (czw - camZ) * lerpK; camY += (chh - camY) * lerpK;
  if (Math.abs(camX - cxw) > 30 || Math.abs(camZ - czw) > 30) { camX = cxw; camZ = czw; }
  m4look(mV, camX, camY, camZ, P.x + camFx * lookAhead, 1.3, P.z + camFz * lookAhead);
  m4mul(mP, mV, mVP);

  // ---- audio
  if (AC && engGain) {
    var on = soundOn && alive && P.car && !P.car.wreck;
    if (on) { var sp3 = Math.sqrt(P.car.vx * P.car.vx + P.car.vz * P.car.vz); engOsc.frequency.value = 45 + sp3 * 4.2 + Math.abs(P.car.thr) * 12; engGain.gain.value = 0.1 + Math.abs(P.car.thr) * 0.07; }
    else engGain.gain.value = 0;
    var sir = soundOn && alive && wanted > 0 && nearestCopDist() < 150;
    sirGain.gain.value = sir ? 0.05 : 0; if (sir) sirOsc.frequency.value = (time % 0.9) < 0.45 ? 660 : 880;
    if (on && radioOn) radioTick(dt);
  }
  hud(near);
}

// ===================== rendering =====================
var quality = 1.5, aspect = 1;
function resize() {
  var w = window.innerWidth, h = window.innerHeight, s = Math.min(window.devicePixelRatio || 1, quality);
  canvas.width = Math.max(2, Math.floor(w * s)); canvas.height = Math.max(2, Math.floor(h * s));
  gl.viewport(0, 0, canvas.width, canvas.height); aspect = canvas.width / canvas.height;
  m4persp(mP, 62 * Math.PI / 180, aspect, 0.5, 340);
}
window.addEventListener('resize', resize);
var WH = [1, 1, 1];
function visible(x, z, maxD, rad) {
  var dx = x - camX, dz = z - camZ;
  if (dx > maxD || dx < -maxD || dz > maxD || dz < -maxD) return false;
  return dx * camFx + dz * camFz > -rad;
}
function drawPerson(x, y, z, h, tint, phase, moving, dead) {
  setTint(tint);
  if (dead) {
    m4trs(mM, x, y + 0.2, z, h, 1, 1, 1); m4offRotX(mT, 0, 0, 0, -Math.PI / 2); m4mul(mM, mT, mT2); m4mul(mVP, mT2, mMVP);
    gl.uniformMatrix4fv(uMVP, false, mMVP); drawMesh(meshPed); return;
  }
  var bob = moving ? Math.abs(Math.sin(phase)) * 0.05 : 0, sw = moving ? Math.sin(phase) * 0.7 : 0;
  drawTRS(meshPed, x, y + bob, z, h, 1, 1, 1);
  m4trs(mM, x, y + bob, z, h, 1, 1, 1);
  m4offRotX(mT, -0.13, 0.85, 0, sw); m4mul(mM, mT, mT2); m4mul(mVP, mT2, mMVP); gl.uniformMatrix4fv(uMVP, false, mMVP); drawMesh(meshLeg);
  m4offRotX(mT, 0.13, 0.85, 0, -sw); m4mul(mM, mT, mT2); m4mul(mVP, mT2, mMVP); gl.uniformMatrix4fv(uMVP, false, mMVP); drawMesh(meshLeg);
}
function pillar(x, z, tint) { if (!visible(x, z, 290, 5)) return; setTint(tint); drawTRS(meshCube, x, 0, z, time, 1.1, 0.25, 1.1); drawTRS(meshCube, x, 0.25, z, 0, 0.16, 60, 0.16); }
function render() {
  gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
  var k, c, p;
  // sky and sun, in clip space
  gl.disable(gl.DEPTH_TEST); gl.depthMask(false); setTint(WH);
  var hx = camX + camFx * 5000, hz = camZ + camFz * 5000;
  var hw = mVP[3] * hx + mVP[11] * hz + mVP[15], hy = (mVP[1] * hx + mVP[9] * hz + mVP[13]) / hw, sc = Math.max(1 - hy, 1 + hy) * 1.05;
  mT[0] = 1; mT[1] = 0; mT[2] = 0; mT[3] = 0; mT[4] = 0; mT[5] = sc; mT[6] = 0; mT[7] = 0; mT[8] = 0; mT[9] = 0; mT[10] = 1; mT[11] = 0; mT[12] = 0; mT[13] = hy; mT[14] = 0; mT[15] = 1;
  gl.uniformMatrix4fv(uMVP, false, mT); drawMesh(meshSky);
  var sxw = camX - 940, syw = camY + 150, szw = camZ + 300;
  var sw = mVP[3] * sxw + mVP[7] * syw + mVP[11] * szw + mVP[15];
  if (sw > 0) {
    mT[0] = 0.24 / aspect; mT[5] = 0.24;
    mT[12] = (mVP[0] * sxw + mVP[4] * syw + mVP[8] * szw + mVP[12]) / sw; mT[13] = (mVP[1] * sxw + mVP[5] * syw + mVP[9] * szw + mVP[13]) / sw;
    gl.uniformMatrix4fv(uMVP, false, mT); drawMesh(meshSun);
  }
  gl.enable(gl.DEPTH_TEST); gl.depthMask(true);

  gl.uniformMatrix4fv(uMVP, false, mVP);
  for (k = 0; k < chunkMeshes.length; k++) {
    var ch = chunkMeshes[k];
    if (!ch.always) { var dx = ch.x - camX, dz = ch.z - camZ; if (dx * dx + dz * dz > 410 * 410 || dx * camFx + dz * camFz < -110) continue; }
    drawMesh(ch.mesh);
  }
  var mi;
  for (mi = 0; mi < MODELS.length; mi++) {
    var mesh = MODELS[mi].mesh;
    for (k = 0; k < cars.length; k++) {
      c = cars[k]; if (c.m !== mi || !visible(c.x, c.z, 280, 6)) continue;
      setTint(c.tint); drawTRS(mesh, c.x, c.y, c.z, c.h, 1, 1, 1);
    }
  }
  var blink = (time * 5) % 2 < 1;
  for (k = 0; k < cars.length; k++) {
    c = cars[k]; if (!c.cop || c.exploded || !visible(c.x, c.z, 250, 6)) continue;
    var on = c.ai && c.ai.chase && wanted > 0, s = Math.sin(c.h), co = Math.cos(c.h), ty = c.y + 1.47, ox = co * 0.3, oz = -s * 0.3, bx = c.x - s * 0.35, bz = c.z - co * 0.35;
    setTint(on && blink ? [1, 0.1, 0.1] : [0.35, 0.03, 0.03]); drawTRS(meshCube, bx + ox, ty, bz + oz, c.h, 0.4, 0.16, 0.25);
    setTint(on && !blink ? [0.2, 0.4, 1] : [0.04, 0.08, 0.35]); drawTRS(meshCube, bx - ox, ty, bz - oz, c.h, 0.4, 0.16, 0.25);
  }
  for (k = 0; k < peds.length; k++) { p = peds[k]; if (visible(p.x, p.z, 120, 2)) drawPerson(p.x, 0.15, p.z, p.h, p.tint, p.phase, true, p.state === 2); }
  if (!P.car) drawPerson(P.x, P.y, P.z, P.h, [0.1, 0.75, 0.8], P.phase, P.moving, state === 'dead' && !P.busted);
  setTint(WH);
  for (k = 0; k < pickups.length; k++) { var u = pickups[k]; if (u.t > 0 || !visible(u.x, u.z, 90, 2)) continue; drawTRS(u.type ? meshHeart : meshCash, u.x, 0.2 + Math.sin(time * 3 + k) * 0.12, u.z, time * 2 + k, 1, 1, 1); }
  for (k = 0; k < BOOTHS.length; k++) if (!mission) pillar(BOOTHS[k].x, BOOTHS[k].z, [0.3, 1, 1]);
  pillar(SPRAY.x, SPRAY.z, [0.3, 1, 0.4]);
  if (mission) pillar(mission.tx, mission.tz, [1, 0.85, 0.2]);
  for (k = 0; k < fx.length; k++) { var f = fx[k]; setTint(f.tint); drawTRS(meshCube, f.x, f.y - f.sy / 2, f.z, f.yaw, f.sx, f.sy, f.sz); }
}

// ===================== HUD =====================
var lastSpd = -1;
var mini = $('mini'), mc = mini.getContext('2d'), lastMoney = -1, lastStars = -1, lastHp = -1, lastMode = '';
function hud(near) {
  if (P.money !== lastMoney) { lastMoney = P.money; $('money').textContent = '$' + ('00000000' + P.money).slice(-8); }
  var st = Math.ceil(wanted);
  if (st !== lastStars) { lastStars = st; var s = '', k; for (k = 0; k < 5; k++) s += k < st ? '★' : '☆'; $('stars').textContent = s; $('stars').style.opacity = st ? 1 : 0.35; }
  var hp = Math.round(P.hp); if (hp !== lastHp) { lastHp = hp; $('hpf').style.width = hp + '%'; }
  var mode = P.car ? 'car' : (near ? 'near' : 'foot');
  if (mode !== lastMode) {
    lastMode = mode;
    $('bA').textContent = P.car ? 'GÁS' : 'FOGO'; $('bB').textContent = P.car ? 'TRAVÃO' : 'CORRER';
    $('bC').style.display = P.car ? 'block' : 'none'; $('bR').style.display = P.car ? 'block' : 'none';
    $('bD').style.display = mode === 'foot' ? 'none' : 'block'; $('bD').textContent = P.car ? 'SAIR' : 'ENTRAR';
  }
  // the speed, in the car; shown only when it changes
  var spd = $('spd');
  if (P.car) {
    var kmh = Math.round(Math.sqrt(P.car.vx * P.car.vx + P.car.vz * P.car.vz) * 3.6);
    if (kmh !== lastSpd) { if (lastSpd < 0) spd.style.display = 'block'; lastSpd = kmh; spd.textContent = kmh + ' km/h'; }
  } else if (lastSpd !== -1) { lastSpd = -1; spd.style.display = 'none'; }
  var mt = $('mis');
  if (mission) {
    var dx = mission.tx - P.x, dz = mission.tz - P.z, d = Math.sqrt(dx * dx + dz * dz);
    mt.textContent = mission.name + (mission.kind === 2 ? ' ' + (mission.stage + 1) + '/5' : '') + (mission.time > 0 ? '  ' + Math.ceil(mission.time) + 's' : '') + '  ' + Math.round(d) + 'm';
    var ang = Math.atan2(-(dx * camFz - dz * camFx), dx * camFx + dz * camFz);
    $('arrow').style.display = 'block'; $('arrow').style.transform = 'rotate(' + ang.toFixed(2) + 'rad)'; $('arrow').style.msTransform = 'rotate(' + ang.toFixed(2) + 'rad)';
  } else if (mt.textContent) { mt.textContent = ''; $('arrow').style.display = 'none'; }
  if (frame % 4 === 0) drawMini();
}
function drawMini() {
  var S = 220, R = 190, sc = S / (2 * R), i, k;
  function mx(x) { return (x - P.x) * sc + S / 2; } function mz(z) { return (z - P.z) * sc + S / 2; }
  mc.fillStyle = '#1b1030'; mc.fillRect(0, 0, S, S);
  mc.fillStyle = '#17485c'; if (mx(-26) > 0) mc.fillRect(0, 0, mx(-26), S); if (mx(WORLD + 26) < S) mc.fillRect(mx(WORLD + 26), 0, S, S);
  if (mz(-26) > 0) mc.fillRect(0, 0, S, mz(-26)); if (mz(WORLD + 26) < S) mc.fillRect(0, mz(WORLD + 26), S, S);
  mc.strokeStyle = '#6b5a8c'; mc.lineWidth = ROAD * sc; mc.beginPath();
  for (i = 0; i <= N; i++) { mc.moveTo(mx(nodeC(i)), mz(0)); mc.lineTo(mx(nodeC(i)), mz(WORLD)); mc.moveTo(mx(0), mz(nodeC(i))); mc.lineTo(mx(WORLD), mz(nodeC(i))); }
  mc.stroke();
  mc.font = 'bold 20px sans-serif'; mc.textAlign = 'center'; mc.textBaseline = 'middle';
  function icon(x, z, ch, col, edge) {
    var px = mx(x), pz = mz(z);
    if (edge) { px = clamp(px, 10, S - 10); pz = clamp(pz, 10, S - 10); } else if (px < 0 || pz < 0 || px > S || pz > S) return;
    mc.fillStyle = col; mc.fillText(ch, px, pz);
  }
  icon(HOSP.x, HOSP.z, 'H', '#ff5a6e'); icon(SPRAY.x, SPRAY.z, 'P', '#5aff7a'); icon(GARAGE.x, GARAGE.z, 'G', '#ffa53a'); icon(STATION.x, STATION.z, 'E', '#6aa8ff');
  if (!mission) for (k = 0; k < BOOTHS.length; k++) icon(BOOTHS[k].x, BOOTHS[k].z, 'T', '#5af', true);
  for (k = 0; k < cars.length; k++) { var c = cars[k]; if (c.cop && c.ai && wanted > 0) { mc.fillStyle = (time * 4) % 2 < 1 ? '#f33' : '#39f'; mc.fillRect(mx(c.x) - 4, mz(c.z) - 4, 8, 8); } }
  if (mission) icon(mission.tx, mission.tz, '●', '#ffd84d', true);
  mc.save(); mc.translate(S / 2, S / 2); mc.rotate(-P.h); mc.fillStyle = '#fff'; mc.beginPath(); mc.moveTo(0, 11); mc.lineTo(-7, -8); mc.lineTo(7, -8); mc.closePath(); mc.fill(); mc.restore();
}

// ===================== main loop =====================
var last = 0;
function tick(now) {
  window.requestAnimationFrame(tick);
  var dt = Math.min(0.05, (now - last) / 1000 || 0.016); last = now;
  if (state === 'pause') return;
  if (state === 'title') { time += dt; P.h += dt * 0.15; camYaw = P.h; update(0.0001); render(); return; }
  update(dt); render();
}
initWorld(); resize();
camX = P.x; camZ = P.z - 6;
window.requestAnimationFrame(tick);
window.costa = { P: P, cars: cars, state: function () { return state; } };
})();
