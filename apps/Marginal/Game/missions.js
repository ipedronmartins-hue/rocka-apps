// Marginal: the jobs. Each one is a small script: how it starts, what it asks on every tick, what it shows, how it ends.
(function () {
'use strict';
var P = G.PITCH, RW = G.RW;
function node(i, j) { return { x: i * P, y: j * P }; }
function near(p, pt, r) { return G.dist(p.x, p.y, pt.x, pt.y) < (r || 50); }
function mk(pt, label, col) { return { x: pt.x, y: pt.y, label: label, col: col || '#ffd23c' }; }
G.validDir = function (i, j, d) { var ni = i + G.DX[d], nj = j + G.DY[d]; return ni >= 0 && nj >= 0 && ni <= G.N && nj <= G.N; };
function nearestCop() { var best = 1e9, k, c; for (k = 0; k < G.cars.length; k++) { c = G.cars[k]; if (c.type === 'cop' && !c.dead) best = Math.min(best, G.dist(c.x, c.y, G.player.x, G.player.y)); } return best; }

var M = G.missions = [];

M.push({
  id: 'banco', name: 'O Assalto', sub: 'Apanha-os e foge da polícia', tod: 0.6, start: { i: 2, j: 6, dir: 0 }, traffic: 14,
  brief: ['Boa noite. Tenho dois amigos a sair de um banco no centro e preciso que alguém os leve embora.',
          'Vai ao ponto A, para o carro e deixa-os entrar. Depois a polícia vai aparecer.',
          'Despista-os e leva o carro ao esconderijo, o ponto B. Tens menos de dois minutos.'],
  init: function (m) { m.A = node(5, 2); m.B = node(2, 6); m.phase = 0; m.hold = 0; m.limit = 0; m.markers = [mk(m.A, 'A')]; m.total = 105; },
  update: function (m, dt) {
    var p = G.player;
    if (m.phase === 0) {
      if (near(p, m.A, 60) && p.speed < 70) {
        m.hold += dt;
        if (m.hold > 0.7) { m.phase = 1; m.limit = m.total; G.setHeat(130); m.markers = [mk(m.B, 'B')]; G.say('Entraram! A polícia está atrás de nós!', 3); G.audio.ding(); }
      } else m.hold = 0;
    } else {
      m.limit -= dt;
      if (m.limit <= 0) return G.lose('Chegaste tarde ao esconderijo.');
      if (near(p, m.B, 60)) {
        if (nearestCop() > 260) return G.win(m, Math.min(1, m.limit / m.total));
        if (G.t - (m.warn || 0) > 2) { m.warn = G.t; G.say('Despista primeiro a polícia!', 1.6); }
      }
    }
  },
  hud: function (m) { return m.phase === 0 ? { obj: 'Vai ao ponto A e pára', at: m.A } : { obj: 'Leva-os ao esconderijo B', at: m.B, timer: m.limit }; }
});

M.push({
  id: 'sombra', name: 'Na Sombra', sub: 'Segue o carro sem ser visto', tod: 0.55, start: { i: 3, j: 4, dir: 0 }, traffic: 12,
  brief: ['Aquele sedan verde leva uma mala que não devia sair da cidade. Não o percas e não deixes que te veja.',
          'Fica a uma distância razoável: nem colado, nem longe demais. Quando ele parar, mostra-me onde.'],
  init: function (m) {
    var t = G.newCar('sedan', 3 * P + 330, G.laneCoord(0, 4), 0, '#2f6f4f');
    t.ai = { kind: 'target', dir: 0, line: 4, off: 1, decided: '', turn: 0, cruise: 165 }; t.keep = true; t.vx = 130;
    G.cars.push(t); m.t = t; m.dec = 0; m.dest = null; m.far = 0; m.close = 0; m.done = 0; m.markers = []; m.sus = 0; m.time = 0;
  },
  update: function (m, dt) {
    var t = m.t, p = G.player, d = G.dist(t.x, t.y, p.x, p.y);
    m.time += dt;
    if (!m.dest) { /* the route is chosen at the intersections */ }
    else {
      m.markers = [mk(m.dest, 'X', '#ff5a5a')];
      if (near(t, m.dest, 70)) { t.ai.parked = true; }
    }
    if (d > 560) { m.far += dt; if (m.far > 7) return G.lose('Perdeste-o de vista.'); } else m.far = Math.max(0, m.far - dt);
    if (d < 70) { m.close += dt; if (m.close > 3) return G.lose('Ele viu-te. A missão foi por água abaixo.'); } else m.close = Math.max(0, m.close - dt * 0.7);
    if (t.ai.parked && d < 260) { m.done += dt; if (m.done > 1.5) return G.win(m, 1 - Math.min(1, m.close / 3)); }
    if (t.dead) return G.lose('O carro dele ficou destruído.');
  },
  wantFn: function (m) {
    return function (inter, cur) {
      m.dec++;
      if (m.dec >= 8 && !m.dest) { m.dest = { x: inter.i * P, y: inter.j * P }; }
      return null;
    };
  },
  hud: function (m) { return { obj: m.dest ? 'Ele parou. Chega-te mais perto' : 'Segue o sedan verde', at: m.t, gauge: { v: G.clamp(G.dist(m.t.x, m.t.y, G.player.x, G.player.y) / 520, 0, 1), lo: 0.15, hi: 0.6 } }; }
});

M.push({
  id: 'entrega', name: 'Entrega Expresso', sub: 'Atravessa a cidade com a carga', tod: 0.15, start: { i: 1, j: 2, dir: 0 }, traffic: 26,
  brief: ['Tenho uma encomenda frágil a sair de um armazém e um cliente impaciente do outro lado da cidade.',
          'Apanha-a no ponto A e entrega no B em menos de setenta segundos. O trânsito está um inferno, e a carga parte-se com facilidade.'],
  init: function (m) { m.A = node(1, 2); m.B = node(7, 7); m.A = { x: 2 * P, y: 2 * P }; m.phase = 0; m.hold = 0; m.total = 78; m.limit = m.total; m.markers = [mk(m.A, 'A')]; },
  update: function (m, dt) {
    var p = G.player;
    if (m.phase === 0) {
      if (near(p, m.A, 60) && p.speed < 70) { m.hold += dt; if (m.hold > 0.6) { m.phase = 1; m.markers = [mk(m.B, 'B')]; G.say('Carga a bordo. Vai, vai!', 2); G.audio.ding(); } } else m.hold = 0;
    } else {
      m.limit -= dt;
      if (m.limit <= 0) return G.lose('Chegaste tarde. O cliente cancelou.');
      if (p.hp < 25) return G.lose('A carga partiu-se.');
      if (near(p, m.B, 60)) return G.win(m, G.clamp(m.limit / m.total * 0.6 + p.hp / 100 * 0.4, 0, 1));
    }
  },
  hud: function (m) { return m.phase === 0 ? { obj: 'Apanha a encomenda no ponto A', at: m.A } : { obj: 'Entrega no ponto B', at: m.B, timer: m.limit }; }
});

M.push({
  id: 'derrubar', name: 'Derrubar', sub: 'Pára o fugitivo à força', tod: 0.7, start: { i: 4, j: 4, dir: 2 }, traffic: 14,
  brief: ['Um tipo fugiu com o dinheiro de uma dívida e conduz um carro preto. A pessoa para quem trabalho quer o carro parado.',
          'Não importa como. Encosta-te a ele e bate até não andar mais. Não o deixes escapar.'],
  init: function (m) {
    var t = G.newCar('runner', 4 * P + 400, G.laneCoord(0, 4), 0);
    t.ai = { kind: 'runner', dir: 0, line: 4, off: 1, decided: '', turn: 0, cruise: 345 }; t.keep = true; t.vx = 200; t.hp = 150; t.T = G.TYPES.runner;
    G.cars.push(t); m.t = t; m.far = 0; m.markers = []; m.time = 0; m.total = 110;
  },
  update: function (m, dt) {
    var t = m.t, p = G.player, d = G.dist(t.x, t.y, p.x, p.y);
    m.time += dt;
    if (t.dead) { return G.win(m, G.clamp(1 - m.time / m.total + p.hp / 200, 0.2, 1)); }
    if (m.time > m.total) return G.lose('Perdeste o tempo e o fugitivo.');
    if (d > 1000) { m.far += dt; if (m.far > 8) return G.lose('O fugitivo escapou.'); } else m.far = 0;
  },
  wantFn: function (m) {
    return function (inter, cur) {
      var p = G.player, best = null, bd = -1, k, opts = [cur, (cur + 1) % 4, (cur + 3) % 4];
      for (k = 0; k < 3; k++) {
        if (!G.validDir(inter.i, inter.j, opts[k])) continue;
        var nx = (inter.i + G.DX[opts[k]]) * P, ny = (inter.j + G.DY[opts[k]]) * P, dd = G.dist(nx, ny, p.x, p.y) + (opts[k] === cur ? 80 : 0);
        if (dd > bd) { bd = dd; best = opts[k]; }
      }
      return best;
    };
  },
  hud: function (m) { return { obj: 'Derruba o carro preto', at: m.t, timer: m.total - m.time, bar: { v: m.t.hp / 150, label: 'Fugitivo' } }; }
});

M.push({
  id: 'cerco', name: 'Cerco', sub: 'Aguenta o calor e chega ao porto', tod: 0.5, start: { i: 4, j: 4, dir: 1 }, traffic: 12,
  brief: ['Correu mal. Toda a polícia da cidade sabe quem és e onde estás.',
          'Aguenta noventa segundos, depois foge para o porto, ao canto sudeste do mapa. Não pares: se te cercarem, acabou.'],
  init: function (m) { m.phase = 0; m.timer = 90; m.markers = []; m.B = node(8, 8); G.setHeat(170); G.coolOff = true; },
  update: function (m, dt) {
    var p = G.player;
    if (m.phase === 0) {
      m.timer -= dt; G.setHeatMin(150);
      if (m.timer <= 0) { m.phase = 1; G.coolOff = false; m.markers = [mk(m.B, 'Porto', '#4fc3ff')]; G.say('Agora corre para o porto!', 2.4); G.audio.ding(); }
    } else if (near(p, m.B, 90)) return G.win(m, G.clamp(p.hp / 100, 0.2, 1));
  },
  hud: function (m) { return m.phase === 0 ? { obj: 'Aguenta o cerco', timer: m.timer } : { obj: 'Foge para o porto', at: m.B }; }
});

M.push({
  id: 'livre', name: 'Passeio Livre', sub: 'A cidade é tua. Cuidado com a polícia', tod: 0.45, start: { i: 3, j: 3, dir: 0 }, traffic: 18,
  brief: ['Sem missão, sem relógio. Anda pela cidade, derrapa nas esquinas, aprende os atalhos.', 'Se fizeres asneira, a polícia aparece. Rouba-lhes o gosto de te apanhar.'],
  init: function (m) { m.markers = []; },
  update: function () {},
  hud: function () { return { obj: 'Anda à vontade' }; }
});
})();
