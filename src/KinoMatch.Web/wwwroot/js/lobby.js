// Лобби игрока — перенесено из design/lobby.html. Тапы копятся и уходят пачкой раз в 250 мс (TapHamster),
// чужие тапы приходят событием HamsterTapped. Сервер режет до 15 тапов/с на игрока.
const KM=window.KM,$=id=>document.getElementById(id),main=document.querySelector('main');
let P=KM.participants.slice(),newId=null;
const people=$('people'),A=Object.fromEntries(KM.avatars.map(a=>[a.id,a]));
function render(){people.innerHTML='';
  // я первым, дальше — в порядке входа
  [...P.filter(p=>p.id===KM.me),...P.filter(p=>p.id!==KM.me)].forEach(p=>{const d=document.createElement('div');
    d.className='p'+(p.id===newId?' new':'')+(p.online===false&&p.id!==KM.me?' off':'');d.setAttribute('role','listitem');
    d.innerHTML=`<div class="av" style="background:var(--${p.color})"><img src="/avatars/${p.avatar}.svg" alt=""></div><span>${p.id===KM.me?'Ты':kmEsc(p.nick)}</span>`;people.appendChild(d)});
  const n=P.length;$('online').textContent=`${n} в комнате`}
render();
const arena=$('arena'),stage=$('stage'),allEl=$('all'),mineEl=$('mine');
let all=KM.tapsTotal,mine=KM.tapsMine,pending=0,upT;
const mini='<svg viewBox="40 50 140 110"><ellipse cx="110" cy="112" rx="58" ry="46" fill="#F2B27A" stroke="#26221D" stroke-width="5"/><circle cx="70" cy="72" r="14" fill="#F2B27A" stroke="#26221D" stroke-width="5"/><circle cx="150" cy="72" r="14" fill="#F2B27A" stroke="#26221D" stroke-width="5"/><circle cx="92" cy="104" r="7" fill="#26221D"/><circle cx="128" cy="104" r="7" fill="#26221D"/><ellipse cx="110" cy="118" rx="6" ry="4" fill="#E86B6B"/></svg>';
const fmt=n=>n.toLocaleString('ru-RU'),show=()=>{allEl.textContent=fmt(all);mineEl.textContent=fmt(mine)};show();
function spawn(){const f=document.createElement('div');f.className='fly';f.innerHTML=mini;
  f.style.left=(35+Math.random()*30)+'%';f.style.bottom='38%';f.style.setProperty('--dx',(Math.random()*120-60)+'px');
  stage.appendChild(f);setTimeout(()=>f.remove(),1000)}
function tap(){if(main.classList.contains('started'))return;arena.classList.add('up');clearTimeout(upT);upT=setTimeout(()=>arena.classList.remove('up'),160);
  spawn();all++;mine++;pending++;show()}
arena.addEventListener('pointerdown',tap);
arena.addEventListener('keydown',e=>{if(e.key===' '||e.key==='Enter'){e.preventDefault();tap()}});

const bump=b=>{const a=A[b.avatarId],me=P.find(p=>p.id===KM.me);
  $('bumpAv').style.background=`var(--${me?me.color:'sky'})`;$('bumpImg').src=`/avatars/${a.code}.svg`;
  $('bumpT').textContent=`Теперь ты ${a.name}`;
  $('bumpS').textContent=`Твоего зверька забронировал ${b.by} — он зарегистрирован и только что зашёл. Ник и цвет остались твоими`;
  $('bump').classList.add('on')};
function started(endsAt){main.classList.add('started');KMRound.show('swipe',{...KM,endsAt})}
if(KM.status==='Swiping'&&KM.endsAt)started(KM.endsAt);

KMRound.phase(KM.status);
KMHub.connect(KM.code,{
  RoundEnded:()=>KMRound.syncFinal(),
  VoteStarted:()=>KMRound.syncFinal(),
  BallotsUpdated:()=>KMRound.syncFinal(),
  RoomFinished:()=>KMRound.syncFinal(),
  Achievement:value=>KMRound.event('Achievement',value),
  KindredSpirit:value=>KMRound.event('KindredSpirit',value),

  ParticipantJoined:p=>{const i=P.findIndex(x=>x.id===p.id);if(i<0){P.push(p);newId=p.id}else{P[i]={...P[i],...p};newId=null}render()},
  ParticipantLeft:id=>{const p=P.find(x=>x.id===id);if(p){p.online=false;newId=null;render()}},
  AvatarBumped:b=>{if(b.id===KM.me)bump(b);const p=P.find(x=>x.id===b.id);if(p){p.avatarId=b.avatarId;p.avatar=b.avatar;newId=null;render()}},
  // свои тапы уже показаны; у чужих — вылетают хомяки, сколько натапали (до 6 за пачку)
  HamsterTapped:e=>{KMRound.event('HamsterTapped',e);if(e.id===KM.me){mine=e.mine+pending;all=Math.max(all,e.total+pending)}
    else{all=e.total+pending;for(let i=0;i<Math.min(e.count,6);i++)setTimeout(spawn,i*40)}show()},
  SwipingStarted:e=>{KMRound.phase('Swiping');started(e)},
  NextRoom:code=>{KMRound.nextRoom=code;KMRound.event('NextRoom',code)}
},s=>{if(!s.ok){location.href='/404?room=1';return}KMRound.phase(s.status);P=s.participants;newId=null;all=s.tapsTotal+pending;mine=s.tapsMine+pending;show();render();
  if(s.status==='Swiping'&&s.endsAt)started(s.endsAt);KMRound.refresh()},KM.night)
.then(conn=>{KMRound.connect(conn,false);KMRound.refresh();setInterval(()=>{if(pending>0&&conn.state==='Connected'){const n=pending;pending=0;conn.invoke('TapHamster',n).catch(()=>pending+=n)}},250)});
