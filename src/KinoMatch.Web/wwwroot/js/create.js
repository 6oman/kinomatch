// /create — перенесено из design/create.html. Демо-данные заменены каталогом из БД (window.KM),
// подсчёт «подходит N фильмов» повторяет SQL-фильтры MovieRepo.AddFilters, колоду собирает сервер.
const $=id=>document.getElementById(id);
const KM=window.KM,M=KM.movies,TOTAL=M.length;
const QS=new URLSearchParams(location.search),PRE=(QS.get('picks')||'').split(',').map(Number).filter(Boolean);
const FROM=QS.get('from')==='catalog'||PRE.length>0;
const fromQuery=name=>(QS.get(name)||'').split(',').filter(Boolean).map(Number);
const one=(name,fallback,max)=>{const [v]=fromQuery(name);return Number.isInteger(v)&&v>=0&&v<=max?v:fallback};
const word=(n,a,b,c)=>n%10===1&&n%100!==11?a:n%10>=2&&n%10<=4&&(n%100<10||n%100>=20)?b:c;
const esc=s=>String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const RANDOM_OK=M.filter(m=>m.ok&&m.rating>=KM.randomMinRating).length;
// колоды: [название, сколько фильмов, фон, веер ('?' — рубашки, массив фильмов, null — «+»), 2 фильма для боковых карт превью]
const DECKS=[['Наугад',RANDOM_OK,'--pink','?'],...KM.collections.map(c=>[c.name,c.count,'--'+c.color,c.fan,c.extra,c.featured]),...(KM.personal?[['Новое для тебя',KM.personal.count,'--soda',KM.personal.fan,KM.personal.extra]]:[]),['Своя колода',0,'--paper',null]];
const OWN=DECKS.length-1;
// «Актуальная» подборка сайта (collection.featured_until): лёгкий снег на плитке
const SNOW='<span class="snow" aria-hidden="true">'+'<i></i>'.repeat(9)+'</span>';
const SIZES=[10,15,20,25,30,40];
// постер или цветная заглушка с названием (как в дизайне для фильмов без картинки)
const card=m=>m.poster?`<img src="${m.poster}" alt="" loading="lazy" decoding="async">`:`<i class="back" style="background:var(--${m.color});color:var(--ink);-webkit-text-stroke:0;font:800 9px/1.1 var(--display);padding:4px;place-items:end start;overflow:hidden">${esc(m.title)}</i>`;
DECKS.forEach(([n,c,bg,im,,hot],i)=>$('decks').insertAdjacentHTML('beforeend',`<label><input class="sr" type="radio" name="deck" value="${i}"${i===(FROM?OWN:0)?' checked':''}><span class="deck${hot?' hot':''}">${hot?SNOW+'<span class="tag">Актуально</span>':''}<div class="fan" style="--bg:var(${bg})">${im==='?'?'<i class="back">?</i><i class="back">?</i><i class="back">?</i>':im?im.map(m=>card(m)).join(''):'<span class="plus">+</span>'}</div><div><b>${esc(n)}</b><small>${im==='?'?'случайные хорошие фильмы':im?c+' '+word(c,'фильм','фильма','фильмов'):'жанры, годы, оценка, возраст'}</small></div></span></label>`));
if(DECKS.length>6)$('decks').classList.add('seven');
const chips=(id,name,list,type='checkbox',on=[])=>list.forEach((t,i)=>$(id).insertAdjacentHTML('beforeend',`<label><input class="sr" type="${type}" name="${name}" value="${i}"${on.includes(i)?' checked':''}><span class="chip">${esc(t)}</span></label>`));
chips('genres','g',KM.genres.map(g=>g.name),'checkbox',fromQuery('g'));
chips('years','y',['до 1990','90-е','2000-е','2010-е','2020-е'],'checkbox',fromQuery('y'));
const seg=(id,name,list,on)=>list.forEach((t,i)=>$(id).insertAdjacentHTML('beforeend',`<label><input class="sr" type="radio" name="${name}" value="${i}"${i===on?' checked':''}><span>${t}</span></label>`));
seg('len','l',['до 1,5 ч','до 2 ч','любая'],one('l',2,2));seg('rate','r',['любая','★ 6','★ 7','★ 8'],one('r',0,3));seg('age','a',['0+','6+','12+','16+','18+'],one('a',4,4));seg('size','s',SIZES.map(String),one('s',2,5));

const val=n=>+(document.querySelector(`input[name="${n}"]:checked`)||{value:-1}).value;
const vals=n=>[...document.querySelectorAll(`input[name="${n}"]:checked`)].map(i=>+i.value);
// Фильтры считает сервер (MovieRepo.AddFilters, тот же запрос, что в каталоге). FIT — id фильмов, годных в колоду.
let FIT=null,FITALL=0,fitSeq=0,fitKey='';
function matches(m){return m.ok&&(!FIT||FIT.has(m.id))}
async function refilter(){const q=new URLSearchParams({handler:'Filter',g:vals('g').map(i=>KM.genres[i].id).join(','),y:vals('y').join(','),l:val('l'),r:val('r'),a:val('a')});
  if(q+''===fitKey)return;fitKey=q+'';const seq=++fitSeq;
  try{const res=await fetch('/catalog?'+q);if(!res.ok||seq!==fitSeq)return;const d=await res.json();FIT=new Set(d.deck);FITALL=d.ids.length;update()}catch{}}
function update(){refilter();
  const d=val('deck'),own=d===OWN;$('filters').classList.toggle('on',own);
  FILL=(document.querySelector('input[name="fill"]:checked')||{value:'rand'}).value;
  document.querySelectorAll('.otabs button').forEach(b=>b.setAttribute('aria-selected',b.dataset.t===TAB));
  $('paneF').hidden=TAB!=='f';$('paneP').hidden=TAB!=='p';$('tab').value=TAB;$('picks').value=[...SEL].map(i=>M[i].id).join(',');
  // одна разметка фильтров: на своей вкладке или внутри «добрать по фильтрам»
  const fb=$('fblock'),slot=TAB==='p'&&FILL==='filters'?$('fillF'):$('paneF');if(fb.parentElement!==slot)slot.appendChild(fb);
  let fit=own?M.filter(matches).length:DECKS[d][1];
  let want=SIZES[val('s')],n=Math.min(want,fit);
  const P=SEL.size,pickMode=own&&TAB==='p';
  document.querySelector(`input[name="deck"][value="${OWN}"] + .deck small`).textContent=TAB==='p'&&P?`${P} ${word(P,'фильм выбран','фильма выбрано','фильмов выбрано')}`:'фильтры или свои фильмы';
  if(pickMode){$('fill').hidden=P>=want||P===0;
    $('fillT').textContent=`Выбрано ${P} из ${want}. Чем добрать ещё ${want-P}?`;
    const rest=FILL==='filters'?M.filter((m,i)=>!SEL.has(i)&&matches(m)).length:TOTAL-P;
    n=P>=want?Math.min(P,40):FILL==='none'?P:Math.min(want,P+rest);fit=Math.max(n,P)}
  const f=$('found');f.className='found'+(fit<want?' warn':'');
  f.innerHTML=fit<5?`<b>${fit?'Подходит только '+fit+' '+word(fit,'фильм','фильма','фильмов'):'Не подходит ни один фильм'}</b> — нужно хотя бы 5, убери пару условий`:fit<want?`<b>Подходит только ${fit} ${word(fit,'фильм','фильма','фильмов')}</b> — колода будет короче или ослабь фильтры`:`Под фильтры подходит <b>${fit} ${word(fit,'фильм','фильма','фильмов')} из ${TOTAL}</b> — в колоду попадут ${want} случайных из них`;
  if(own&&FIT&&FITALL>fit)f.insertAdjacentHTML('beforeend',`<br><small>В каталоге под эти фильтры ${FITALL} ${word(FITALL,'фильм','фильма','фильмов')}: в игру берём только с постером и достаточным числом оценок</small>`);
  f.hidden=!own&&fit>=want;
  if(pickMode){f.className='found';f.hidden=false;f.innerHTML=!P?'Пока ничего не выбрано':P>=want?(P>want?`<b>${P} ${word(P,'фильм','фильма','фильмов')}</b> — колода вырастет до ${Math.min(P,40)}${P>40?', лишние не войдут':''}`:`<b>Ровно ${P}</b> — колода собрана`):FILL==='none'?`Колода будет из <b>${P} ${word(P,'фильма','фильмов','фильмов')}</b>`:`<b>${P} твоих</b> + ${n-P} ${FILL==='rand'?'случайных из всего каталога':'случайных по фильтрам'}`}
  const T=Math.min(180,Math.max(60,n*6));$('time').textContent=Math.floor(T/60)+':'+String(T%60).padStart(2,'0');
  $('tnote').textContent=n?`на всю колоду — около ${Math.round(T/n)} ${word(Math.round(T/n),'секунды','секунд','секунд')} на фильм`:'колода пустая';
  $('meter').classList.toggle('warn',n*6<60&&n>0);if(n*6<60&&n>0)$('tnote').textContent=`фильмов мало, поэтому минимум минута — по ${Math.round(T/n)} с на фильм`;
  renderPv(d,n);$('go').disabled=n<5;if(n<5){$('tnote').textContent='колоду из меньше чем 5 фильмов не собрать';$('meter').classList.add('warn')}
  if(n<5){$('time').textContent='—';$('after').textContent='Ослабь фильтры, чтобы создать комнату';return}
  $('after').textContent=KM.error||(document.querySelector('input[name="mode"][value="phone"]').checked?'Дальше выберешь ник и зверька — и покажешь друзьям QR':'Откроется сцена с QR-кодом для друзей')}
const FILMS=M.map(m=>[m.title,m.poster||'--'+m.color]);
const SEL=new Set(PRE.map(id=>M.findIndex(m=>m.id===id)).filter(i=>i>=0));let TAB=PRE.length||QS.get('tab')==='p'?'p':'f',FILL=['rand','filters','none'].includes(QS.get('fill'))?QS.get('fill'):'rand';
const posterHTML=f=>f[1].startsWith('--')?`<div class="ph" style="--bg:var(${f[1]})">${esc(f[0])}</div>`:`<img src="${f[1]}" alt="" loading="lazy" decoding="async" width="154" height="231">`;
function drawPick(){const q=$('ps').value.trim().toLowerCase();
  $('pgrid').innerHTML=FILMS.map((f,i)=>[f,i]).filter(([f])=>!q||f[0].toLowerCase().includes(q)).map(([f,i])=>`<button type="button" class="pf" data-i="${i}" aria-pressed="${SEL.has(i)}"><div class="pp">${posterHTML(f)}<span class="tick">${SEL.has(i)?'✓':'+'}</span></div><span class="t">${esc(f[0])}</span></button>`).join('')||'<p>Не нашли — попробуй в каталоге</p>';
  $('pcount').hidden=!SEL.size;$('pcount').textContent=SEL.size;
  $('mine').innerHTML=SEL.size?`<div class="lbl">Твои фильмы: ${SEL.size}</div><div class="chips">${[...SEL].map(i=>`<span>${esc(FILMS[i][0])}<button type="button" data-x="${i}" aria-label="Убрать ${esc(FILMS[i][0])}">×</button></span>`).join('')}</div>`:'<p>Отметь фильмы выше — они точно попадут в колоду</p>'}
$('fillSeg').innerHTML=[['rand','наугад'],['filters','по фильтрам'],['none','не добирать']].map(([v,t])=>`<label><input class="sr" type="radio" name="fill" value="${v}"${v===FILL?' checked':''}><span>${t}</span></label>`).join('');
$('ps').addEventListener('input',drawPick);
$('ps').addEventListener('keydown',e=>{if(e.key==='Enter')e.preventDefault()});
$('pgrid').addEventListener('click',e=>{const b=e.target.closest('.pf');if(!b)return;const i=+b.dataset.i;SEL.has(i)?SEL.delete(i):SEL.add(i);drawPick();update()});
$('mine').addEventListener('click',e=>{const b=e.target.closest('[data-x]');if(!b)return;SEL.delete(+b.dataset.x);drawPick();update()});
document.querySelectorAll('.otabs button').forEach(b=>b.onclick=()=>{TAB=b.dataset.t;update()});
drawPick();
let lastD='';
function renderPv(d,n){const [name,,bg,im,ex=[]]=DECKS[d],st=$('stack');
  $('pv').style.setProperty('--pbg',`var(${bg==='--paper'?'--soda':bg})`);$('pvName').textContent=name;
  if(d===OWN)$('pvName').textContent=TAB==='p'&&SEL.size?'Твоя подборка':'Своя колода';
  $('pvSum').textContent=n>=5?`${n} ${word(n,'фильм','фильма','фильмов')} · ${$('time').textContent} на всё`:'пока не из чего собрать';
  const own=d===OWN,pick=n=>[...document.querySelectorAll(`input[name="${n}"]:checked`)].map(i=>i.nextElementSibling.textContent);
  const parts=own?[pick('g').join(', ')||'любые жанры',pick('y').join(', ')||'любые годы',...(val('l')<2?[pick('l')[0]]:[]),...(val('r')>0?['от '+pick('r')[0]]:[]),...(val('a')<4?['до '+pick('a')[0]]:[])]:[];
  $('pvf').innerHTML=own&&TAB==='p'?'':own?parts.map(t=>`<span>${esc(t)}</span>`).join('')+'<button type="button" id="reset">Сбросить</button>':'';
  if(own&&TAB!=='p')$('reset').onclick=()=>{document.querySelectorAll('#filters input[type=checkbox]').forEach(i=>i.checked=false);['l','r','a'].forEach((n,k)=>document.querySelector(`input[name="${n}"][value="${[2,0,4][k]}"]`).checked=true);update()};
  const sig=d+'|'+(own&&TAB==='p'?[...SEL].join(','):'');if(sig===lastD)return;lastD=sig;const ks=[-2,-1,0,1,2];
  let L=[];
  if(own&&TAB==='p'&&SEL.size)L=[...SEL].slice(0,5).map(i=>M[i]);
  else if(Array.isArray(im)&&im.length)L=[ex[0],...im,ex[1]].filter(Boolean); // в центре те же 3, что на плитке
  else if(own)L=M.filter(m=>m.poster).concat(M).slice(0,5);
  if(L.length){st.innerHTML=L.map((m,k)=>{const kk=k-(L.length-1)/2;return m.poster?`<img style="--k:${kk}" src="${m.poster}" alt="" decoding="async">`:`<i class="back" style="--k:${kk};background:var(--${m.color});color:var(--ink);-webkit-text-stroke:0;font:800 13px/1.1 var(--display);padding:6px;place-items:end start">${esc(m.title)}</i>`}).join('')}
  else st.innerHTML=ks.map(k=>`<i class="back" style="--k:${k}">?</i>`).join('');
  st.classList.remove('shuffle');void st.offsetWidth;st.classList.add('shuffle')}
const catalogLink=document.querySelector('.tocat');
catalogLink.addEventListener('click',()=>{
  const params=new URLSearchParams({edit:1,back:1,tab:TAB,s:val('s'),fill:FILL,picks:$('picks').value,
    g:vals('g').join(','),y:vals('y').join(','),l:val('l'),r:val('r'),a:val('a')});
  catalogLink.href='/catalog?'+params;
});
// На телефоне проектора нет: сразу «Организую и играю», «Большой экран» — только с ноутбука или ТВ
if(matchMedia('(max-width:899px)').matches){const tv=document.querySelector('input[name="mode"][value="tv"]');tv.disabled=true;
  document.querySelector('input[name="mode"][value="phone"]').checked=true;$('tvNote').textContent='Открой КиноМэтч на ноутбуке или ТВ'}
document.addEventListener('change',update);update();
$('form').addEventListener('submit',e=>{if($('go').disabled){e.preventDefault();return}update();$('go').textContent='Создаём комнату…'});
