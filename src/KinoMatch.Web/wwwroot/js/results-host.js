// Итоги вечера на ноутбуке организатора: визуализации из projector.js по финальным данным + победитель, роли, повтор.
(() => {
  const ui = window.KMFinalUi;
  if (!parent.KMRound || !window.KMProjector) return;
  const $ = (id) => document.getElementById(id);
  let night;
  // Края панели и стрелки ←/→ листают вкладки Связи/Компас/Куб по кругу; tab.click() выключает авто-смену.
  ui.edgeNav(document.querySelector('.stage'), .2, (delta) => {
    const tabs = [...document.querySelectorAll('.tabs button:not([hidden])')];
    const at = tabs.findIndex((tab) => tab.getAttribute('aria-selected') === 'true');
    if (tabs.length > 1) tabs[(at + delta + tabs.length) % tabs.length].click();
  });
  function render(data) {
    const result = data?.results;
    if (!result?.live || night === result.nightId) return;
    night = result.nightId;
    const people = new Map(data.participants.map((p) => [p.id, p]));
    document.querySelector('.code').textContent = data.code;
    window.KMProjector.render(result.live);
    const movie = data.winner;
    $('poster').innerHTML = movie ? ui.poster(movie) : '';
    $('title').textContent = movie?.title || 'Ничего не зашло';
    $('how').textContent = !movie ? 'Итоги вечера' : data.outcome === 'full' ? 'Полный мэтч — сегодня смотрим' : data.outcome === 'majority' ? 'Больше всех лайков — сегодня смотрим' : data.outcome === 'roulette' ? 'Решила рулетка' : 'Решили голосованием';
    $('liked').textContent = movie ? `${result.liked} из ${data.participants.length} лайкнули в раунде · раунд ${ui.clock(data.seconds)}` : 'Попробуйте другую колоду';
    $('roles').classList.toggle('two', result.roles.length > 5);
    $('roles').innerHTML = result.roles.map((entry) => {
      const player = people.get(entry.id);
      return player ? `<div class="row">${ui.avatar(player)}<span class="nick">${ui.esc(player.nick)}</span><span class="chip" style="background:${ui.color(entry.color)}">${entry.emoji} ${ui.esc(entry.role)}</span></div>` : '';
    }).join('');
    const best = result.hasLikes ? result.pairs[0] : null, a = best && people.get(best.a), b = best && people.get(best.b);
    $('duo').innerHTML = a && b ? `Самая сыгранная пара: <b>${ui.esc(a.nick)} и ${ui.esc(b.nick)}</b> · ${best.percent}%${best.common < 3 ? ' (мало данных)' : ''}` : '';
    const again = $('again');
    again.onclick = (event) => {
      event.preventDefault();
      if (again.dataset.busy) return;
      again.dataset.busy = '1';
      again.textContent = 'Создаём комнату…';
      const form = document.createElement('form');
      form.method = 'post';
      form.target = '_top';
      form.action = `/room/${encodeURIComponent(data.code)}/host?handler=Replay&night=${result.nightId}`;
      document.body.append(form);
      form.submit();
    };
    if (movie && Date.now() - Date.parse(data.finishedAt) < 10000) ui.fanfare();
  }
  window.KMScreen = { update: render };
})();
