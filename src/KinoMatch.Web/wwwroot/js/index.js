// уменьшаем настоящие экраны продукта под размер рамок
function fit(){document.querySelectorAll('.frame').forEach(f=>{const box=f.parentElement,w=f.offsetWidth;f.style.transform=`scale(${box.clientWidth/w})`})}
addEventListener('resize',fit);fit();
const code=document.getElementById('code'),err=document.getElementById('err');
code.addEventListener('input',()=>{code.value=code.value.toUpperCase().replace(/[^A-Z]/g,'');err.textContent=''});
document.getElementById('join').onsubmit=e=>{e.preventDefault();
  err.textContent=code.value.length<4?'Код — это 4 латинские буквы, например KINO':'';
  if(code.value.length===4)location.href='/j/'+code.value};
