// Вход в комнату — перенесено из design/join.html; занятые зверьки и места приходят с сервера и обновляются через RoomHub
const KM=window.KM,$=id=>document.getElementById(id);
const A=KM.avatars,C=KM.colors.map(c=>'--'+c),main=document.querySelector('main');
const ME=KM.me,REG=!!(ME&&ME.avatarId&&!ME.ownBlocked);
let P=KM.participants.slice(),own=REG;
const taken=()=>Object.fromEntries(P.map(p=>[p.avatarId,p.nick]));
const free=()=>A.filter(a=>!taken()[a.id]);
let pick=(free()[Math.floor(Math.random()*Math.max(1,free().length))]||A[0]).id,color=C[Math.floor(Math.random()*C.length)];
if(ME&&ME.avatarId&&!taken()[ME.avatarId]){pick=ME.avatarId;color='--'+ME.color}
const grid=$('grid'),me=$('me'),meImg=$('meImg'),byId=id=>A.find(a=>a.id===id);
function drawGrid(){const t=taken();if(t[pick]&&!(own&&pick===ME.avatarId))pick=(free()[0]||A[0]).id;grid.innerHTML='';
  A.forEach(a=>{const b=document.createElement('button');b.type='button';b.className='pick';b.setAttribute('aria-label',a.name+(t[a.id]?', занят':''));
    b.innerHTML=`<img src="/avatars/${a.code}.svg" alt="">`+(t[a.id]?`<span class="tag">${kmEsc(t[a.id])}</span>`:'')+(ME&&a.id===ME.avatarId&&!ME.ownBlocked?'<span class="lock">🔒</span>':'');
    if(t[a.id])b.disabled=true;b.setAttribute('aria-pressed',a.id===pick);
    b.onclick=()=>{pick=a.id;grid.querySelectorAll('.pick').forEach(x=>x.setAttribute('aria-pressed',x===b));meImg.src=`/avatars/${a.code}.svg`};
    grid.appendChild(b)});
  meImg.src=`/avatars/${byId(own?ME.avatarId:pick).code}.svg`}
const cs=$('colors');
C.forEach(v=>{const b=document.createElement('button');b.type='button';b.className='sw';b.style.background=`var(${v})`;b.setAttribute('aria-label','Цвет фона');
  b.setAttribute('aria-pressed',v===color);b.onclick=()=>{color=v;cs.querySelectorAll('.sw').forEach(x=>x.setAttribute('aria-pressed',x===b));me.style.background=`var(${v})`};cs.appendChild(b)});
me.style.background=`var(${color})`;
function seats(){const N=P.length,s=$('seats');s.textContent=`${Math.min(N,16)}/16`;s.classList.toggle('few',N>=13&&N<16);if(N>=13&&N<16)s.textContent=`осталось ${16-N}`;
  if(N>=KM.max){main.classList.add('isfull');$('seatgrid').innerHTML=P.slice(0,16).map(p=>`<i style="--bg:var(--${p.color});background-image:url(/avatars/${p.avatar}.svg)"></i>`).join('')}}
if(REG){main.classList.add('reg');const a=byId(ME.avatarId);
  $('mineAv').style.background=`var(--${ME.color})`;$('mineImg').src=`/avatars/${a.code}.svg`;$('mineName').textContent=`🔒 ${a.name} закреплён за тобой`;
  me.style.background=`var(--${ME.color})`;
  $('other').onclick=()=>{main.classList.add('other');$('other').textContent='';own=false;if(taken()[pick])pick=(free()[0]||A[0]).id;drawGrid()}}
drawGrid();seats();
const nick=$('nick'),left=$('left'),hint=$('hint');
nick.value=ME?ME.nick:(localStorage.getItem('km_nick')||'');
function check(){const v=nick.value.trim();left.textContent=`${nick.value.length}/16`;
  if(!v){hint.textContent='Введи ник, чтобы войти';hint.className='hint err';return false}
  if(P.some(p=>p.nick.toLowerCase()===v.toLowerCase())){hint.textContent=`${v} уже в комнате — добавь букву или эмодзи`;hint.className='hint err';return false}
  hint.textContent='Так тебя увидят в лобби и на проекторе';hint.className='hint';return true}
nick.addEventListener('input',check);left.textContent=`${nick.value.length}/16`;
if(KM.status!=='Lobby'){hint.textContent='Игра уже началась — дождись следующей';hint.className='hint err';$('go').disabled=true}

const upsert=p=>{const i=P.findIndex(x=>x.id===p.id);i<0?P.push(p):P[i]={...P[i],...p};drawGrid();seats()};
const ready=KMHub.connect(KM.code,{
  ParticipantJoined:upsert,
  AvatarBumped:b=>{const p=P.find(x=>x.id===b.id);if(p){p.avatarId=b.avatarId;p.avatar=b.avatar;drawGrid()}},
  SwipingStarted:()=>{hint.textContent='Игра уже началась — дождись следующей';hint.className='hint err';$('go').disabled=true}
},s=>{if(s.ok){P=s.participants;drawGrid();seats()}});
$('go').onclick=async()=>{if(!check()){nick.focus();return}
  const go=$('go');go.disabled=true;go.textContent='Входим…';
  try{const conn=await ready;
    const r=await conn.invoke('JoinRoom',KM.code,nick.value.trim(),pick,color.slice(2),own);
    if(r.ok){if(!ME)localStorage.setItem('km_nick',nick.value.trim());location.href='/room/'+KM.code;return}
    if(r.kind==='full'){main.classList.add('isfull');seats()}
    hint.textContent=r.error;hint.className='hint err'}
  catch{hint.textContent='Нет связи с сервером — попробуй ещё раз';hint.className='hint err'}
  go.disabled=false;go.textContent='Войти в лобби'};
