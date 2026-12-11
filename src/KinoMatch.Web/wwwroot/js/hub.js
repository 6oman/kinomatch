// Подключение к RoomHub. handlers — события сервера; onSnapshot вызывается после каждого (пере)подключения
// с ответом WatchRoom(code): {ok, status, endsAt, isHost, me, participants, tapsTotal, tapsMine}.
window.KMHub={
  async connect(code,handlers,onSnapshot,night=null){
    const c=new signalR.HubConnectionBuilder().withUrl('/hubs/room').withAutomaticReconnect([0,1000,3000,5000,5000,10000]).build();
    for(const [name,fn] of Object.entries(handlers))c.on(name,fn);
    const watch=async()=>{const s=await (night == null ? c.invoke('WatchRoom',code) : c.invoke('WatchNight',code,night));onSnapshot&&onSnapshot(s);return s};
    c.onreconnected(watch);
    // телефон «уснул» дольше, чем длятся попытки переподключения, — начинаем заново, иначе свайпы молча теряются
    c.onclose(()=>location.reload());
    for(let i=0;;i++){try{await c.start();break}catch(e){if(i>5)throw e;await new Promise(r=>setTimeout(r,1000*(i+1)))}}
    await watch();
    return c}
};
// склонение: 1 игрок, 2 игрока, 5 игроков
window.kmWord=(n,a,b,c)=>n%10===1&&n%100!==11?a:n%10>=2&&n%10<=4&&(n%100<10||n%100>=20)?b:c;
window.kmEsc=s=>String(s).replace(/[&<>"]/g,ch=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[ch]));
