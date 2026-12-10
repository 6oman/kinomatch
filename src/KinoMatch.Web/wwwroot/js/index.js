// уменьшаем настоящие экраны продукта под размер рамок
function fit(){document.querySelectorAll('.frame').forEach(f=>{const box=f.parentElement,w=f.offsetWidth;f.style.transform=`scale(${box.clientWidth/w})`})}
addEventListener('resize',fit);fit();
const code=document.getElementById('code'),err=document.getElementById('err');
code.addEventListener('input',()=>{code.value=code.value.toUpperCase().replace(/[^A-Z]/g,'');err.textContent=''});
document.getElementById('join').onsubmit=e=>{e.preventDefault();
  err.textContent=code.value.length<4?'Код — это 4 латинские буквы, например KINO':'';
  if(code.value.length===4)location.href='/j/'+code.value};

// «А после — итоги вечера»: каждые 3 с листаем экраны итогов (Связи → Компас → Куб → Роли)
(function(){
  const frame=document.querySelector('.shot .frame'),dots=[...document.querySelectorAll('#shotdots button')],roles=document.querySelector('.roles');
  if(!frame||!dots.length)return;
  roles&&[...roles.children].forEach((c,i)=>c.style.setProperty('--i',i));
  let i=0,paused=false,timer;
  function go(n){i=n;const v=dots[i].dataset.v;
    dots.forEach((d,k)=>d.setAttribute('aria-current',k===i));
    if(roles)roles.classList.toggle('hot',v==='roles');
    try{frame.contentWindow.show(v==='roles'?'cube':v)}catch(e){}}
  dots.forEach((d,k)=>d.onclick=()=>go(k));
  go(0);
  if(matchMedia('(prefers-reduced-motion:reduce)').matches)return;
  timer=setInterval(()=>{if(!paused)go((i+1)%dots.length)},3000);
  for(const el of [document.querySelector('.shot'),document.getElementById('shotdots')]){
    el.addEventListener('mouseenter',()=>paused=true);el.addEventListener('mouseleave',()=>paused=false)}
})();
