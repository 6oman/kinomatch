(() => {
const room = parent.KMRound;
if (!room) return;
const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
const INK = css('--ink'), RED = css('--ketchup'), QC = ['#FFC23A', '#9ED9C0', '#FF8A76', '#8EC5FF'];
const MOV = !matchMedia('(prefers-reduced-motion: reduce)').matches;
const an = (values, duration, begin) => MOV ? `<animate attributeName="stop-color" values="${values}" dur="${duration}s" begin="${begin}s" repeatCount="indefinite"/>` : '';
const escape = parent.kmEsc;
const av = (avatar, color) => `<div class="av" style="background:var(${color})"><img src="/avatars/${avatar}.svg" alt=""></div>`;
let P = [], val = [], ax, deckName = '';
// Итоги на ноутбуке (results-host.html) подключают этот же файл с data-final: смена вкладок раз в 8 с до первого клика.
const FINAL = 'final' in document.body.dataset;
// Итоги на телефоне (results.html, data-phone): та же графика в вертикальной раскладке
const PHONE = 'phone' in document.body.dataset;
let manual = false;
let sparse = false, cur = 'graph', auto, deadline, duration, dirty = true, busy = false, snapshot;
const AXES=[{id:"pop",a:"Мейнстрим",b:"Нишевое",how:"популярности"},{id:"mood",a:"Лёгкое",b:"Тяжёлое",how:"настроению"},{id:"era",a:"Классика",b:"Новинки",how:"году выпуска"},
{id:"len",a:"Короткое",b:"Длинное",how:"длительности"},{id:"real",a:"Жизненное",b:"Фантазия",how:"реалистичности"},{id:"geo",a:"Наше",b:"Зарубежное",how:"стране"}];
const NAMES={"Мейнстрим|Лёгкое":"Попкорн","Нишевое|Лёгкое":"Чудаки","Мейнстрим|Тяжёлое":"Эпики","Нишевое|Тяжёлое":"Синефилы",
"Классика|Лёгкое":"Ностальгики","Новинки|Лёгкое":"Трендсеттеры","Классика|Тяжёлое":"Архивариусы","Новинки|Тяжёлое":"Фестивальщики",
"Мейнстрим|Длинное":"Марафонцы","Нишевое|Длинное":"Медитаторы","Мейнстрим|Короткое":"Спринтеры","Нишевое|Короткое":"Охотники за редкостями",
"Наше|Классика":"Хранители","Зарубежное|Классика":"Голливуд-олды","Наше|Новинки":"Патриоты премьер","Зарубежное|Новинки":"Глобалисты",
"Мейнстрим|Жизненное":"Реалисты","Мейнстрим|Фантазия":"Мечтатели","Нишевое|Жизненное":"Документалисты","Нишевое|Фантазия":"Сказочники",
"Лёгкое|Жизненное":"Ситкомщики","Тяжёлое|Жизненное":"Драматурги","Лёгкое|Фантазия":"Мультяшки","Тяжёлое|Фантазия":"Мрачные мечтатели",
"Классика|Жизненное":"Летописцы","Новинки|Фантазия":"Футуристы","Классика|Фантазия":"Сказочники старой школы","Новинки|Жизненное":"Хроникёры",
"Наше|Мейнстрим":"Народный зритель","Зарубежное|Мейнстрим":"Блокбастерщики","Наше|Нишевое":"Знатоки отечественного","Зарубежное|Нишевое":"Импортные гурманы",
"Лёгкое|Наше":"Новогодний зритель","Лёгкое|Зарубежное":"Ромком-фанаты","Тяжёлое|Наше":"Душевные","Тяжёлое|Зарубежное":"Нуарщики",
"Классика|Короткое":"Кинолюбители старой школы","Новинки|Короткое":"Скроллеры","Классика|Длинное":"Эпопейщики","Новинки|Длинное":"Сериальщики"};
const nameOf=(x,y)=>NAMES[x+"|"+y]||NAMES[y+"|"+x]||`${x} + ${y.toLowerCase()}`;
const GDEFS=`<defs><linearGradient id="gBest" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="#B5230F">${an('#B5230F;#E8412C;#FF8A76;#E8412C;#B5230F',4,0)}</stop><stop offset=".5" stop-color="#E8412C">${an('#E8412C;#FF8A76;#E8412C;#B5230F;#E8412C',4,0)}</stop><stop offset="1" stop-color="#FF8A76">${an('#FF8A76;#E8412C;#B5230F;#E8412C;#FF8A76',4,0)}</stop></linearGradient>
 <linearGradient id="gHalo" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#FF8A76"/><stop offset=".5" stop-color="#FFC23A"/><stop offset="1" stop-color="#E8412C"/>${MOV?'<animateTransform attributeName="gradientTransform" type="rotate" from="0 .5 .5" to="360 .5 .5" dur="6s" repeatCount="indefinite"/>':''}</linearGradient></defs>`;
/* ---------- 2D-компас ---------- */
const csv=document.getElementById('compass'),C0=PHONE?[260,235]:[380,235],HX=PHONE?205:330,HY=200;   // на проекторе компас шире, чем выше: экран горизонтальный
const center=()=>ax.map(a=>P.reduce((s,_,i)=>s+val[i][a.id],0)/Math.max(1,P.length));
function drawCompass(){const[X,Y]=ax,toX=v=>C0[0]+v*HX,toY=v=>C0[1]-v*HY;
  const q=[[X.a,Y.a,-1,1],[X.b,Y.a,1,1],[X.a,Y.b,-1,-1],[X.b,Y.b,1,-1]];
  let s='';q.forEach(([,,sx,sy],k)=>s+=`<rect x="${sx<0?C0[0]-HX:C0[0]}" y="${sy>0?C0[1]-HY:C0[1]}" width="${HX}" height="${HY}" fill="${QC[k]}" opacity=".22"/>`);
  s+=`<rect x="${C0[0]-HX}" y="${C0[1]-HY}" width="${HX*2}" height="${HY*2}" fill="none" stroke="${INK}" stroke-width="2.5" rx="6"/>`;
  [-.5,.5].forEach(t=>{s+=`<line x1="${toX(t)}" y1="${C0[1]-HY}" x2="${toX(t)}" y2="${C0[1]+HY}" stroke="#D9CBA8" stroke-dasharray="3 5"/><line x1="${C0[0]-HX}" y1="${toY(t)}" x2="${C0[0]+HX}" y2="${toY(t)}" stroke="#D9CBA8" stroke-dasharray="3 5"/>`});
  s+=`<line x1="${C0[0]}" y1="${C0[1]-HY}" x2="${C0[0]}" y2="${C0[1]+HY}" stroke="${INK}" stroke-width="2"/><line x1="${C0[0]-HX}" y1="${C0[1]}" x2="${C0[0]+HX}" y2="${C0[1]}" stroke="${INK}" stroke-width="2"/>`;
  const pole=(t,x,y,anc)=>`<text x="${x}" y="${y}" text-anchor="${anc}" font-family="Unbounded" font-weight="800" font-size="13" fill="${INK}">${t}</text>`;
  s+=pole(Y.a,C0[0],C0[1]-HY-10,"middle")+pole(Y.b,C0[0],C0[1]+HY+22,"middle")+pole(X.a,C0[0]-HX+8,C0[1]-8,"start")+pole(X.b,C0[0]+HX-8,C0[1]-8,"end");
  q.forEach(([x,y,sx,sy])=>s+=`<text x="${sx<0?C0[0]-HX+12:C0[0]+HX-12}" y="${sy>0?C0[1]-HY+24:C0[1]+HY-12}" text-anchor="${sx<0?'start':'end'}" font-family="Unbounded" font-weight="800" font-size="12" fill="${INK}" opacity=".5">${nameOf(x,y)}</text>`);
  const cc=center();s+=`<circle cx="${toX(cc[0])}" cy="${toY(cc[1]*(Y.id==="era"?-1:1))}" r="42" fill="${RED}" opacity=".12"/><circle cx="${toX(cc[0])}" cy="${toY(cc[1]*(Y.id==="era"?-1:1))}" r="9" fill="${RED}" stroke="${INK}" stroke-width="2"/>`;
  P.forEach((p,i)=>{const x=toX(val[i][X.id]),y=toY(val[i][Y.id]*(Y.id==="era"?-1:1));s+=`<g data-tip="c${i}" style="transition:transform .8s"><circle cx="${x}" cy="${y}" r="20" fill="${css(p[2])}" stroke="${INK}" stroke-width="2.5"/><image href="/avatars/${p[1]}.svg" x="${x-19}" y="${y-19}" width="38" height="38"/></g>`});
  csv.innerHTML=s;}

/* ---------- 3D-куб ---------- */
const ksv=document.getElementById('cube');let ry=.6,rx=-.35,drag=null;
const V=[[-1,-1,-1],[1,-1,-1],[1,1,-1],[-1,1,-1],[-1,-1,1],[1,-1,1],[1,1,1],[-1,1,1]],ED=[[0,1],[1,2],[2,3],[3,0],[4,5],[5,6],[6,7],[7,4],[0,4],[1,5],[2,6],[3,7]];
function pr([x,y,z]){let c=Math.cos(ry),s=Math.sin(ry);[x,z]=[x*c+z*s,-x*s+z*c];c=Math.cos(rx);s=Math.sin(rx);[y,z]=[y*c-z*s,y*s+z*c];const f=4.6/(4.6+z);return[C0[0]+x*(PHONE?118:132)*f,238-y*(PHONE?118:132)*f,z,f]}
function drawCube(){let s='';const fl=[[-1,-1,-1],[1,-1,-1],[1,-1,1],[-1,-1,1]].map(pr);
  s+=`<polygon points="${fl.map(p=>p[0]+','+p[1]).join(' ')}" fill="${css('--butter')}" stroke="none"/>`;
  ED.forEach(([a,b])=>{const p=pr(V[a]),q=pr(V[b]);s+=`<line x1="${p[0]}" y1="${p[1]}" x2="${q[0]}" y2="${q[1]}" stroke="${INK}" stroke-width="2" opacity="${.25+.4*((2-p[2]-q[2])/4)}"/>`});
  ax.forEach((a,k)=>{[[-1.32,a.a],[1.32,a.b]].forEach(([t,lab])=>{const v=[0,0,0];v[k]=t;const p=pr(v);s+=`<text x="${p[0]}" y="${p[1]}" text-anchor="middle" font-family="Unbounded" font-weight="800" font-size="${12*p[3]+1}" fill="${INK}" opacity="${.5+.5*p[3]}">${lab}</text>`})});
  const pts=P.map((p,i)=>[pr(ax.map(a=>val[i][a.id])),p,i]).sort((a,b)=>b[0][2]-a[0][2]);
  pts.forEach(([q,p,i])=>{const v=ax.map(a=>val[i][a.id]);v[1]=-1;const sh=pr(v);
    s+=`<ellipse cx="${sh[0]}" cy="${sh[1]}" rx="${12*sh[3]}" ry="${4*sh[3]}" fill="${INK}" opacity=".15"/><line x1="${q[0]}" y1="${q[1]}" x2="${sh[0]}" y2="${sh[1]}" stroke="${INK}" stroke-dasharray="2 4" opacity=".3"/>
    <circle data-tip="k${i}" cx="${q[0]}" cy="${q[1]}" r="${20*q[3]}" fill="${css(p[2])}" stroke="${INK}" stroke-width="2.5"/><image href="/avatars/${p[1]}.svg" x="${q[0]-19*q[3]}" y="${q[1]-19*q[3]}" width="${38*q[3]}" height="${38*q[3]}"/>`});
  const g=pr(center());s+=`<circle cx="${g[0]}" cy="${g[1]}" r="${10*g[3]}" fill="${RED}" stroke="${INK}" stroke-width="2"/>`;ksv.innerHTML=s}
ksv.addEventListener('pointerdown',e=>{drag=[e.clientX,e.clientY];ksv.setPointerCapture(e.pointerId)});
ksv.addEventListener('pointermove',e=>{if(!drag)return;ry+=(e.clientX-drag[0])*.01;rx=Math.max(-1.2,Math.min(1.2,rx+(e.clientY-drag[1])*.01));drag=[e.clientX,e.clientY]});
ksv.addEventListener('pointerup',()=>drag=null);
function spin(){if(cur==='cube'&&ksv.getClientRects().length){if(!drag&&!matchMedia('(prefers-reduced-motion: reduce)').matches)ry+=.005;drawCube()}requestAnimationFrame(spin)}

const $ = (id) => document.getElementById(id);
const colorStops = [[233, 223, 198], [255, 194, 58], [255, 138, 118], [232, 65, 44]];
function edgeColor(heat) {
  const pos = Math.min(.999, Math.max(0, heat)) * 3, index = Math.floor(pos);
  return `rgb(${colorStops[index].map((first, i) => Math.round(first + (colorStops[index + 1][i] - first) * (pos - index))).join(',')})`;
}
function drawGraph() {
  const players = snapshot.participants;
  const scale = (players.length > 12 ? 22 : 28) + (PHONE ? 6 : 0);
  const positions = players.map((player, index) => {
    const angle = -Math.PI / 2 + index * 2 * Math.PI / players.length;
    return { player, x: (PHONE ? 260 : 450) + (PHONE ? 190 : 365) * Math.cos(angle), y: (PHONE ? 240 : 242) + (PHONE ? 180 : 168) * Math.sin(angle), angle };
  });
  const point = new Map(positions.map((entry) => [entry.player.id, entry]));
  const graph = snapshot.thermometer ? snapshot.graph.filter((pair) => (FINAL || (point.get(pair.a)?.player.online && point.get(pair.b)?.player.online))) : [];
  const top = graph[0];
  const best = top ? graph.filter((pair) => pair.percent === top.percent && pair.sharedSupers === top.sharedSupers && pair.sharedLikes === top.sharedLikes) : [];
  const featured = best.length <= 2 ? best : best.slice(0, 1);
  const close = new Set(players.flatMap((player) => graph.find((pair) => pair.a === player.id || pair.b === player.id) || []));
  const shown = players.length <= 5 ? graph : players.length > 12 ? graph.filter((pair) => close.has(pair)) : graph.slice(0, Math.ceil(graph.length * .45));
  const min = graph.at(-1)?.percent || 0, span = Math.max(8, (top?.percent || 0) - min);
  const line = (pair, stroke, weight) => {
    const a = point.get(pair.a), b = point.get(pair.b);
    return `<line x1="${a.x}" y1="${a.y}" x2="${b.x}" y2="${b.y}" stroke="${stroke}" stroke-width="${weight}" stroke-linecap="round"/>`;
  };
  let svg = GDEFS;
  [...shown].reverse().forEach((pair) => {
    const hot = Math.max(0, Math.min(1, .75 * (pair.percent - min) / span + .25 * (pair.percent - 20) / 70));
    svg += line(pair, edgeColor(Math.pow(hot, 1.6)), 2.5 + hot * 2.5);
  });
  const strong = new Set(featured.flatMap((pair) => [pair.a, pair.b]));
  if (top) {
    const a = point.get(top.a), b = point.get(top.b);
    svg = svg.replace('id="gBest" gradientUnits', `id="gBest" x1="${a.x}" y1="${a.y}" x2="${b.x}" y2="${b.y}" gradientUnits`);
    featured.forEach((pair) => { svg += line(pair, 'url(#gBest)', 7); });
  }
  positions.forEach(({ player, x, y, angle }) => {
    const short = [...player.nick].length > 12 ? [...player.nick].slice(0, 12).join('') + '…' : player.nick;
    svg += `<g data-tip="g${player.id}" opacity="${FINAL || player.online ? 1 : .35}">`;
    if (strong.has(player.id)) svg += `<circle class="halo" cx="${x}" cy="${y}" r="${scale + 15}" fill="url(#gHalo)" opacity=".75"/>`;
    svg += `<circle cx="${x}" cy="${y}" r="${scale}" fill="${css('--' + player.color)}" stroke="${INK}" stroke-width="2.5"/>
      <image href="/avatars/${player.avatar}.svg" x="${x - scale + 2}" y="${y - scale + 2}" width="${(scale - 2) * 2}" height="${(scale - 2) * 2}"/>`;
    if (players.length <= 12 || strong.has(player.id)) svg += `<text x="${x}" y="${y + (Math.sin(angle) < -.8 ? -scale - 15 : scale + 28)}" text-anchor="middle" font-family="Onest" font-weight="600" font-size="18" fill="${INK}" stroke="#FFFDF7" stroke-width="6" paint-order="stroke">${escape(short)}${FINAL || player.online ? '' : ' · вышел'}</text>`;
    svg += '</g>';
  });
  featured.forEach((pair) => {
    const a = point.get(pair.a), b = point.get(pair.b);
    svg += `<g transform="translate(${(a.x + b.x) / 2},${(a.y + b.y) / 2})"><rect x="-40" y="-20" width="80" height="40" rx="20" fill="#FFFDF7" stroke="#B5230F" stroke-width="3"/><text y="7" text-anchor="middle" font-family="Unbounded" font-weight="800" font-size="19" fill="#B5230F">${pair.percent}%</text></g>`;
  });
  $('graph').innerHTML = svg;
  if (!top) return snapshot.thermometer ? 'Собираем данные… Связь появится после трёх общих оценок' : 'Пока никто ничего не лайкнул';
  const first = point.get(top.a).player, second = point.get(top.b).player;
  const description = players.length === 2 ? 'Вы двое совпали' : best.length === 2
    ? (best[1].a === top.a || best[1].b === top.a || best[1].a === top.b || best[1].b === top.b ? 'Один участник совпал сразу с двумя' : 'Две пары-близнеца')
    : 'Самая сыгранная пара';
  const names = [...strong].map((id) => escape(point.get(id).player.nick)).join(', ');
  return `<div class="duo">${av(first.avatar, '--' + first.color)}${av(second.avatar, '--' + second.color)}</div><div><div class="lab">${description}</div><div class="who">${names}</div></div><div class="pct">${top.percent}%</div>`;
}

function plaque() {
  if (!snapshot) return;
  if (cur === 'graph') { $('plaque').innerHTML = drawGraph(); return; }
  const cc = center(), dim = cur === 'cube' ? 3 : 2;
  const distance = (i) => ax.slice(0, dim).reduce((sum, axis, k) => sum + (val[i][axis.id] - cc[k]) ** 2, 0);
  const indices = [...P.keys()].sort((a, b) => distance(a) - distance(b));
  const near = P[indices[0]], far = P[indices.at(-1)];
  if (!near) return;
  if (sparse) { $('plaque').innerHTML = '<div><div class="lab">Мало общих оценок — позиции приблизительные</div><div class="who">Чем больше лайков, тем точнее карта</div></div>'; return; }
  $('plaque').innerHTML = `<div class="duo">${av(near[1], near[2])}</div><div><div class="lab">Ближе всех к центру вкусов</div><div class="who">${near[0]}</div></div><div style="margin-left:auto;text-align:right"><div class="lab">Дальше всех</div><div class="who">${far[0]}</div></div>`;
}

const tabs = [...document.querySelectorAll('.tabs button')];

// Подсказка по аватару: мышь — при наведении, телефон — по касанию. Ник и что значит его место на схеме.
const tip = document.createElement('div');
tip.className = 'tip'; tip.hidden = true; document.body.append(tip);
function explain(key) {
  const kind = key[0], id = +key.slice(1);
  if (kind === 'g') {
    const me = snapshot.participants.find((p) => p.id === id);
    const best = snapshot.graph.find((pair) => pair.a === id || pair.b === id);   // пары уже отсортированы по проценту
    if (!me) return '';
    if (!best) return `<b>${escape(me.nick)}</b>Пока мало общих оценок с остальными — связь появится после трёх общих фильмов`;
    const other = snapshot.participants.find((p) => p.id === (best.a === id ? best.b : best.a));
    return `<b>${escape(me.nick)}</b>Больше всего совпадает с ${escape(other.nick)}: ${best.percent}% одинаковых оценок по ${best.common} общим фильмам`;
  }
  // компас и куб: «a»-полюс оси — отрицательные значения (см. StatsService.Taste)
  const sides = ax.slice(0, kind === 'k' ? 3 : 2).filter((a) => Math.abs(val[id][a.id]) >= .2).map((a) => `«${val[id][a.id] < 0 ? a.a : a.b}»`);
  return `<b>${P[id][0]}</b>${sides.length ? 'Лайкал скорее ' + sides.join(', ') : 'Ровно посередине — как вся компания в среднем'}`;
}
let tipTimer;
function showTip(event) {
  const target = event.target.closest?.('[data-tip]');
  if (!target || !snapshot) { if (event.type !== 'pointerdown') tip.hidden = true; return; }
  tip.innerHTML = explain(target.dataset.tip);
  tip.hidden = !tip.innerHTML;
  const box = target.getBoundingClientRect(), w = Math.min(260, innerWidth - 16);
  tip.style.maxWidth = w + 'px';
  tip.style.left = Math.max(8, Math.min(innerWidth - w - 8, box.left + box.width / 2 - w / 2)) + 'px';
  tip.style.top = Math.max(8, box.top - tip.offsetHeight - 8) + 'px';
  clearTimeout(tipTimer);
  if (event.pointerType !== 'mouse') tipTimer = setTimeout(() => { tip.hidden = true; }, 3500);
}
document.querySelectorAll('.view svg').forEach((svg) => {
  svg.addEventListener('pointermove', (event) => { if (event.pointerType === 'mouse') showTip(event); });
  svg.addEventListener('pointerdown', showTip);
  svg.addEventListener('pointerleave', () => { tip.hidden = true; });
});
function show(view) {
  cur = view;
  tip.hidden = true;
  tabs.forEach((tab) => tab.setAttribute('aria-selected', tab.dataset.v === view));
  document.querySelectorAll('.view').forEach((panel) => panel.classList.toggle('on', panel.id === 'v-' + view));
  $('legend').style.visibility = view === 'graph' ? 'visible' : 'hidden';
  plaque();
  clearTimeout(auto);
  if ((P.length >= 3 || FINAL) && !manual) {
    const views = tabs.filter((tab) => !tab.hidden).map((tab) => tab.dataset.v);
    auto = setTimeout(() => show(views[(views.indexOf(cur) + 1) % views.length]), FINAL ? 8000 : 15000);
  }
}
tabs.forEach((tab) => { tab.onclick = () => { manual = FINAL; show(tab.dataset.v); }; });
document.addEventListener('keydown', (event) => {
  const tab = tabs[Number(event.key) - 1];
  if (tab && !tab.hidden) show(tab.dataset.v);
});
$('legend').querySelector('svg').outerHTML = '<i class="heat-key"></i>';

function render(data) {
  const initial = !snapshot;
  snapshot = data;
  P = data.participants.map((p) => [escape(p.nick), p.avatar, '--' + p.color]);
  val = data.participants.map((p) => data.taste.val[p.id]);
  // Итоги: без лайков игрок стоит в центре; таких раздвигаем по кругу, чтобы аватары не слиплись.
  const empty = val.map((v, i) => Object.values(v).every((x) => !x) ? i : -1).filter((i) => i >= 0);
  sparse = FINAL && (P.length < 3 || empty.length > 0);
  if (FINAL) empty.forEach((i, k) => { const a = 2 * Math.PI * k / empty.length; const [x, y, z] = data.taste.axes, r = empty.length > 1 ? .18 : 0; val[i] = { [x]: r * Math.cos(a), [y]: r * Math.sin(a), [z]: 0 }; });
  ax = data.taste.axes.map((id) => AXES.find((axis) => axis.id === id));
  deckName = escape(data.deckName);
  tabs.slice(1).forEach((tab) => { tab.hidden = !FINAL && P.length < 3; });
  const likes = data.top.map((entry) => entry.likes);
  if ($('podium')) $('podium').innerHTML = data.top.map((entry, i) => `<div class="place p${i + 1}"><div class="poster" style="background:var(--${entry.color})">${entry.poster ? `<img src="${escape(entry.poster)}" alt="" style="filter:blur(16px)">` : ''}<span>${i + 1}</span></div>
    <div class="likes">♥ ${entry.likes}</div><div class="bar2"><i style="width:${100 * entry.likes / Math.max(1, P.length)}%"></i></div></div>`).join('');
  const gap = (data.top[0]?.points || 0) - (data.top[1]?.points || 0);
  if ($('gap')) $('gap').textContent = likes.some(Boolean) ? gap ? `Лидер отрывается на ${gap} очк.` : 'Борьба за первое место: ничья' : 'Ждём первых оценок';
  $('th').style.width = data.thermometer + '%';
  $('thv').textContent = data.thermometer + '%';
  drawCompass();
  if (initial) show(tabs[0].dataset.v);
  else plaque();
}
function tick() {
  if (!deadline) return;
  const remaining = Math.max(0, Math.ceil((deadline - Date.now()) / 1000));
  $('clock').textContent = Math.floor(remaining / 60) + ':' + String(remaining % 60).padStart(2, '0');
  $('clock').classList.toggle('urgent', remaining <= 10);
  $('tl').style.width = Math.max(0, Math.min(100, 100 * (1 - remaining / duration))) + '%';
}
async function refresh() {
  if (!dirty || busy) return;
  busy = true;
  dirty = false;
  try { await room.invoke('Consensus'); }
  catch { dirty = true; }
  finally { busy = false; }
}
if (FINAL) { window.KMProjector = { render }; spin(); return; }
window.KMScreen = {
  update(data) {
    document.querySelector('.code').textContent = data.code;
    deadline = Date.parse(data.endsAt);
    duration = data.seconds;
    tick();
    dirty = true;
  },
  reconnect() { dirty = true; },
  event(name, value) {
    if (name === 'ConsensusUpdated' && value) render(value);
    else if (['ProgressUpdated', 'ParticipantJoined', 'ParticipantLeft'].includes(name)) dirty = true;
  }
};
setInterval(tick, 250);
setInterval(refresh, 550);
spin();
})();
