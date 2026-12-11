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
const mini='<svg viewBox="0 0 40 40"><g stroke="#26221D" stroke-width="2.5"><circle cx="14" cy="22" r="9" fill="#FFFDF7"/><circle cx="26" cy="22" r="9" fill="#FFF1C7"/><circle cx="20" cy="13" r="9" fill="#FFFDF7"/><circle cx="20" cy="27" r="6" fill="#FFC23A"/></g></svg>';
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
  // свои тапы уже показаны; у чужих — вылетают попкорнинки, сколько натапали (до 6 за пачку)
  HamsterTapped:e=>{KMRound.event('HamsterTapped',e);if(e.id===KM.me){mine=e.mine+pending;all=Math.max(all,e.total+pending)}
    else{all=e.total+pending;for(let i=0;i<Math.min(e.count,6);i++)setTimeout(spawn,i*40)}show()},
  SwipingStarted:e=>{KMRound.phase('Swiping');started(e)},
  NextRoom:code=>{KMRound.nextRoom=code;KMRound.event('NextRoom',code)}
},s=>{if(!s.ok){location.href='/404?room=1';return}KMRound.phase(s.status);P=s.participants;newId=null;all=s.tapsTotal+pending;mine=s.tapsMine+pending;show();render();
  if(s.status==='Swiping'&&s.endsAt)started(s.endsAt);KMRound.refresh()},KM.night)
.then(conn=>{KMRound.connect(conn,false);
  if(KM.organizer){const st=$('start');st.onclick=async()=>{st.disabled=true;st.textContent='Поехали!';
    try{const r=await conn.invoke('StartGame');if(!r.ok){$('hint').textContent=r.error;st.disabled=false;st.textContent='Старт'}}
    catch{$('hint').textContent='Нет связи — попробуй ещё раз';st.disabled=false;st.textContent='Старт'}}}KMRound.refresh();setInterval(()=>{if(pending>0&&conn.state==='Connected'){const n=pending;pending=0;conn.invoke('TapHamster',n).catch(()=>pending+=n)}},250)});

// QR-код комнаты у каждого игрока: картинка загружается только при первом открытии
$('qrbtn').onclick=()=>{const img=$('qrimg');if(!img.src)img.src=`/room/${encodeURIComponent(KM.code)}?handler=Qr`;$('qrdlg').showModal()};
$('qrclose').onclick=()=>$('qrdlg').close();
KMRound.organizer=!!KM.organizer;
