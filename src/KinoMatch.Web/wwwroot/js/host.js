// Проектор: лобби — перенесено из design/host-lobby.html; демо-игроки и демо-тапы заменены событиями RoomHub
const KM=window.KM,$=id=>document.getElementById(id);
const people=$('people'),VIS=21,word=n=>kmWord(n,'игрок','игрока','игроков');
let P=KM.participants.slice(),newId=null,started=KM.status!=='Lobby',endsAt=KM.endsAt?new Date(KM.endsAt):null;
function render(){people.innerHTML='';const show=P.length>VIS+1?P.slice(-VIS):P; // новые — в конце, старые уходят в «+N»
  if(P.length>VIS+1)people.insertAdjacentHTML('beforeend',`<div class="p more" role="listitem"><div class="av">+${P.length-VIS}</div><span>ещё</span></div>`);
  show.forEach(p=>people.insertAdjacentHTML('beforeend',`<div class="p${p.id===newId?' new':''}${p.online===false?' off':''}" role="listitem" data-id="${p.id}"><div class="av" style="background:var(--${p.color})"><img src="/avatars/${p.avatar}.svg" alt=""></div><span>${kmEsc(p.nick)}</span></div>`));
  if(P.length<4)for(let i=P.length;i<6;i++)people.insertAdjacentHTML('beforeend','<div class="p wait" aria-hidden="true"><div class="av"></div><span>&nbsp;</span></div>');
  const n=P.length;$('n').textContent=n;$('nw').textContent=word(n);
  const st=$('start');
  if(started){st.disabled=true;st.textContent='Игра идёт';$('hint').textContent='Свайпы уже начались у всех';$('wall').classList.add('started');return}
  st.disabled=n<2;st.textContent=n<2?'Старт':`Старт · ${n} ${word(n)}`;
  $('hint').textContent=n<2?'Нужно хотя бы 2 игрока':'Свайпы начнутся у всех одновременно';
  $('wall').classList.toggle('solo',n<2)}
render();

// Хомяк с серией: пачки тапов без пауз дольше 4 с; серия видна с 5 пачек, множитель ступенями x5/x10/x20
const stage=$('stage'),cx=$('cx'),heat=$('heat'),allEl=$('all'),comboEl=document.querySelector('.combo');
let streak=0,combo=1,last=0,up,hinted=localStorage.getItem('km-streak-hint')==='1';
const mini='<svg viewBox="40 50 140 110"><ellipse cx="110" cy="112" rx="58" ry="46" fill="#F2B27A" stroke="#26221D" stroke-width="5"/><circle cx="70" cy="72" r="14" fill="#F2B27A" stroke="#26221D" stroke-width="5"/><circle cx="150" cy="72" r="14" fill="#F2B27A" stroke="#26221D" stroke-width="5"/><circle cx="92" cy="104" r="7" fill="#26221D"/><circle cx="128" cy="104" r="7" fill="#26221D"/><ellipse cx="110" cy="118" rx="6" ry="4" fill="#E86B6B"/></svg>';
function setCombo(c){comboEl.hidden=c<5;if(c!==combo&&c>=5){cx.classList.remove('bump');void cx.offsetWidth;cx.classList.add('bump');setTimeout(()=>cx.classList.remove('bump'),160)}
  if(c>=5&&!hinted){hinted=true;localStorage.setItem('km-streak-hint','1');$('comboHint').hidden=false;setTimeout(()=>$('comboHint').hidden=true,2000)}
  combo=c;cx.textContent='x'+c;heat.style.setProperty('--heat',(c>=20?100:c>=10?66:c>=5?33:0)+'%')}
setCombo(1);
function tap(count){const now=performance.now();streak=now-last>4000?1:streak+1;last=now;setCombo(streak>=20?20:streak>=10?10:streak>=5?5:1);
  stage.classList.add('up');clearTimeout(up);up=setTimeout(()=>stage.classList.remove('up'),150);
  for(let i=0;i<Math.min(Math.max(1,combo/5)+count,8);i++){const f=document.createElement('div');f.className='fly';f.innerHTML=mini; // максимум 8 за пачку, иначе тормозит
    f.style.left=(30+Math.random()*40)+'%';f.style.bottom='40%';f.style.setProperty('--s',(50+Math.random()*40)+'px');
    f.style.setProperty('--dx',(Math.random()*500-250)+'px');f.style.setProperty('--dy',-(160+Math.random()*220)+'px');f.style.setProperty('--r',(Math.random()*60-30)+'deg');
    stage.appendChild(f);setTimeout(()=>f.remove(),1300)}}
setInterval(()=>{if(performance.now()-last>4000&&streak){streak=0;setCombo(1)}},500);
const setAll=n=>allEl.textContent=n.toLocaleString('ru-RU');setAll(KM.tapsTotal);

function upsert(p){const i=P.findIndex(x=>x.id===p.id);if(i<0){P.push(p);newId=p.id}else{P[i]={...P[i],...p};newId=null}render()}
function showStarted(){started=true;render();KMRound.show('projector',{...KM,endsAt})}
if(KM.status==='Swiping'&&endsAt)showStarted();

KMRound.phase(KM.status);
KMHub.connect(KM.code,{
  RoundEnded:()=>KMRound.syncFinal(),
  VoteStarted:()=>KMRound.syncFinal(),
  BallotsUpdated:()=>KMRound.syncFinal(),
  RoomFinished:()=>KMRound.syncFinal(),
  ProgressUpdated:value=>KMRound.event('ProgressUpdated',value),
  ConsensusUpdated:value=>KMRound.event('ConsensusUpdated',value),

  ParticipantJoined:p=>{upsert(p);KMRound.event('ParticipantJoined',p)},
  ParticipantLeft:id=>{KMRound.event('ParticipantLeft',id);const p=P.find(x=>x.id===id);if(p){p.online=false;newId=null;render()}},
  AvatarBumped:b=>{const p=P.find(x=>x.id===b.id);if(p){p.avatar=b.avatar;p.avatarId=b.avatarId;newId=null;render()}},
  HamsterTapped:e=>{tap(e.count);setAll(e.total)},
  SwipingStarted:e=>{KMRound.phase('Swiping');endsAt=new Date(e);showStarted()}
},s=>{if(!s.ok){location.href='/404?room=1';return}KMRound.phase(s.status);P=s.participants;newId=null;setAll(s.tapsTotal);if(s.status==='Swiping'){endsAt=new Date(s.endsAt);showStarted()}else render();KMRound.refresh()},KM.night)
.then(conn=>{KMRound.connect(conn,true);KMRound.refresh();$('start').onclick=async e=>{const b=e.currentTarget;b.disabled=true;b.textContent='Поехали!';
  const r=await conn.invoke('StartGame');if(!r.ok){$('hint').textContent=r.error;render()}}})
.catch(()=>{$('hint').textContent='Нет связи с сервером — обнови страницу'});
