// /auth — перенесено из design/auth.html; демо-проверки заменены отправкой формы на сервер
const $=id=>document.getElementById(id);
const page=$('page'),after=page.classList.contains('after');
const T={login:['С возвращением','Войди, чтобы видеть свои списки и вкус','Войти','Нет аккаунта? <button type="button" data-m="register">Зарегистрируйся</button>','current-password'],
  register:['Новый аккаунт','Сохраняй фильмы и смотри, как меняется твой вкус','Создать аккаунт','Уже есть аккаунт? <button type="button" data-m="login">Войди</button>','new-password']};
let mode=page.dataset.mode;
function set(m,clear=true){mode=m;const t=[...T[m]];page.classList.toggle('login',m==='login');$('mode').value=m;
  if(after&&m==='register'){t[0]='Сохрани этот вечер';t[1]='Один шаг — и итоги не пропадут'}
  $('title').textContent=t[0];$('sub').textContent=t[1];$('go').textContent=t[2];$('alt').innerHTML=t[3];$('pass').autocomplete=t[4];
  document.querySelectorAll('.tabs button').forEach(b=>b.setAttribute('aria-selected',b.dataset.m===m));
  if(clear){document.querySelectorAll('.f').forEach(f=>f.classList.remove('bad'));$('formerr').classList.remove('on')}}
document.addEventListener('click',e=>{const m=e.target.dataset&&e.target.dataset.m;if(m)set(m)});
$('eye').onclick=()=>{const p=$('pass'),show=p.type==='password';p.type=show?'text':'password';$('eye').setAttribute('aria-label',show?'Скрыть пароль':'Показать пароль')};
function strength(v){return !v?0:v.length<8?1:(/[0-9]/.test(v)+/[^A-Za-zА-Яа-я0-9]/.test(v)+/[A-ZА-Я]/.test(v))>=2&&v.length>=10?3:2}
$('pass').addEventListener('input',()=>{$('meter').dataset.s=strength($('pass').value)});
function mark(id,msg){const f=$(id);f.classList.toggle('bad',!!msg);if(msg)f.querySelector('small').textContent=msg;else if(id==='fNick')f.querySelector('small').textContent='До 16 символов';else f.querySelector('small').textContent='';return !msg}
// «Сменить» аватар: следующий зверёк по кругу (закрепится за аккаунтом)
const AV=window.KM_AVATARS||[];
$('avNext').onclick=e=>{e.preventDefault();if(!AV.length)return;const i=AV.findIndex(a=>a.id===+$('avatarId').value),a=AV[(i+1)%AV.length];
  $('avatarId').value=a.id;$('avImg').src=`/avatars/${a.code}.svg`;$('avName').textContent=a.name};
$('form').onsubmit=e=>{$('formerr').classList.remove('on');
  const em=$('email').value.trim(),pw=$('pass').value,nk=$('nick').value.trim();
  let ok=mark('fEmail',!em?'Введи почту':/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(em)?'':'Похоже, в почте опечатка');
  ok=mark('fPass',!pw?'Введи пароль':mode==='register'&&pw.length<8?'Нужно хотя бы 8 символов':'')&&ok;
  if(mode==='register')ok=mark('fNick',!nk?'Придумай ник':'')&&ok;
  if(!ok){e.preventDefault();document.querySelector('.f.bad input').focus();return}
  $('go').textContent=mode==='login'?'Входим…':'Создаём…'};
set(mode,false);
