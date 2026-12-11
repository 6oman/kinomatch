(() => {
  const ui = window.KMFinalUi, round = parent.KMRound;
  if (!round) return;
  const $ = (id) => document.getElementById(id);
  const reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
  let state, view, renderedFinish = false, spinUntil;
  function show(next, title, caption) {
    view = next;
    document.querySelectorAll('.st').forEach((panel) => panel.classList.toggle('on', panel.id === 's-' + next));
    $('title').textContent = title;
    $('sub').textContent = caption;
    $('clock').style.visibility = next === 'vote' ? '' : 'hidden';
  }
  function ballot(data) {
    const betting = data.phase === 'Betting', people = new Map(data.participants.map((p) => [p.id, p]));
    show('vote', betting ? 'Угадай победителя' : 'Финал: один голос',
      betting ? `Ставки на телефонах · ${data.ready.length} из ${people.size} уже поставили` :
        `Выбирайте на телефонах · ${data.ready.length} из ${people.size} проголосовали`);
    const lead = Math.max(0, ...data.candidates.map((entry) => entry.votes));
    $('s-vote').innerHTML = data.candidates.map(({ movie, likes, votes, voters }) =>
      `<div class="film ${lead && votes === lead ? 'lead' : ''}">${ui.poster(movie)}<b>${ui.esc(movie.title)}</b>
       <span class="from">${likes} «да» в раунде${betting ? '' : ` · ${votes} в финале`}</span>
       <div class="votes">${voters.map((id) => ui.avatar(people.get(id))).join('')}</div></div>`).join('');
  }
  function wheel(data, until) {
    const candidates = data.roulette.map((id) => data.candidates.find((c) => c.movie.id === id)).filter(Boolean);
    if (candidates.length < 2 || !data.winner) return win(data);
    spinUntil = until;
    const svg = $('wheel'), total = candidates.length * (candidates.length === 2 ? 4 : 3);
    const colors = [css('--ketchup'), css('--corn'), css('--sky')];
    const sector = 2 * Math.PI / total;
    const winnerIndex = candidates.findIndex((candidate) => candidate.movie.id === data.winner.id);
    let graphics = '';
    for (let i = 0; i < total; i++) {
      const index = i % candidates.length;
      const a = i * sector - Math.PI / 2, b = a + sector, middle = (a + b) / 2, R = 190;
      const name = candidates[index].movie.title;
      graphics += `<path d="M0 0 L${R * Math.cos(a)} ${R * Math.sin(a)} A${R} ${R} 0 0 1 ${R * Math.cos(b)} ${R * Math.sin(b)}Z" fill="${colors[index]}" stroke="${css('--ink')}" stroke-width="3"/>
        <text transform="rotate(${middle * 180 / Math.PI}) translate(112 0)" text-anchor="middle" dominant-baseline="middle" font-family="Unbounded" font-weight="800" font-size="12" fill="${index ? css('--ink') : css('--paper')}">${ui.esc(name.length > 15 ? name.slice(0, 14) + '…' : name)}</text>`;
    }
    svg.innerHTML = graphics + `<circle r="34" fill="${css('--paper')}" stroke="${css('--ink')}" stroke-width="4"/><image href="/avatars/popcorn.svg" x="-28" y="-28" width="56" height="56"/>`;
    document.querySelectorAll('#s-spin .side').forEach((side, i) => {
      const entry = candidates[i === 0 ? 0 : candidates.length - 1];
      side.innerHTML = ui.poster(entry.movie) + `<b>${ui.esc(entry.movie.title)}</b><span>Голосов: ${entry.votes}</span>`;
    });
    document.querySelector('.tie').textContent = candidates.map((c) => c.movie.title).join(' · ');
    show('spin', 'Ничья!', 'Крутим рулетку');
    svg.style.transitionDuration = reduced ? '0ms' : Math.max(0, until - Date.now() - 150) + 'ms';
    requestAnimationFrame(() => { svg.style.transform = `rotate(${1800 - (winnerIndex + .5) * 360 / total}deg)`; });
  }
  function burst() {
    if (reduced) return;
    const box = document.querySelector('.win .pp').getBoundingClientRect(), wall = document.querySelector('.wall');
    for (let i = 0; i < 36; i++) {
      const kernel = document.createElement('i'), angle = Math.random() * Math.PI * 2, speed = 180 + Math.random() * 420;
      kernel.className = 'kernel';
      kernel.style.left = (box.left + box.width / 2) + 'px';
      kernel.style.top = (box.top + box.height * .7) + 'px';
      kernel.style.setProperty('--x', Math.cos(angle) * speed + 'px');
      kernel.style.setProperty('--y', Math.sin(angle) * speed - 200 + 'px');
      kernel.style.setProperty('--r', Math.random() * 720 - 360 + 'deg');
      wall.append(kernel);
      setTimeout(() => kernel.remove(), 1500);
    }
  }
  function win(data) {
    const movie = data.winner;
    if (!movie) {
      show('win', 'Ничего не зашло', 'В этот раз общий фильм не нашёлся');
      $('s-win').innerHTML = '<div class="info"><button class="btn-main" type="button" data-results>Показать итоги</button></div>';
      bindResults();
      return;
    }
    const people = new Map(data.participants.map((p) => [p.id, p]));
    const text = data.outcome === 'full' ? 'Полный мэтч' : data.outcome === 'majority' ? 'Больше всех лайков' : data.outcome === 'roulette' ? 'Рулетка' : 'Голосование';
    show('win', data.outcome === 'full' ? 'Мэтч!' : 'Решено', 'Попкорн в микроволновку');
    const facts = [[movie.year, 'год'], [movie.durationMin, 'минут'], [movie.imdb, 'IMDb'], [movie.kp, 'Кинопоиск']].filter(([value]) => value != null);
    $('s-win').innerHTML = ui.poster(movie).replace('</div>', '<span class="stamp">МЭТЧ!</span></div>') +
      `<div class="info"><div><div class="kick">Сегодня смотрим</div><h2>${ui.esc(movie.title)}</h2>
      <div class="facts">${facts.map(([value, name]) => `<div><b>${value === movie.year ? value : ui.format(value)}</b><span>${name}</span></div>`).join('')}</div></div>
      <div><div class="lbl">Как решили</div><div class="road"><span>Раунд ${ui.clock(data.seconds)}</span><i></i><span class="hot">${text}</span></div></div>
      ${data.winnerSupporters.length ? `<div><div class="lbl">${data.outcome === 'full' || data.outcome === 'majority' ? 'Лайкнули фильм' : 'Голосовали за фильм'}</div><div class="yes" id="yes">${data.winnerSupporters.map((id) => ui.avatar(people.get(id))).join('')}</div></div>` : ''}
      <div class="next">Итоги вечера уже на ваших телефонах: близнецы, роли и карта вкусов</div>
      <button class="btn-main" type="button" data-results>Показать итоги</button></div>`;
    bindResults();
    if (!renderedFinish) { renderedFinish = true; setTimeout(burst, 520); }
  }
  function bindResults() {
    document.querySelectorAll('[data-results]').forEach((button) => { button.onclick = () => round.showResults(); });
  }
  function tick() {
    if (!state) return;
    if (view === 'vote') $('clock').textContent = ui.clock(Math.max(0, Math.ceil((Date.parse(state.endsAt) - Date.now()) / 1000)));
    if (view === 'spin' && Date.now() >= spinUntil) win(state);
  }
  window.KMScreen = {
    update(data) {
      if (!data) return;
      state = data;
      if (data.phase !== 'Finished') ballot(data);
      else {
        const until = Date.parse(data.finishedAt) + 5800;
        if (data.outcome === 'roulette' && until > Date.now()) {
          if (view !== 'spin') wheel(data, until);
        } else if (view !== 'win') win(data);
      }
      tick();
    }
  };
  setInterval(tick, 160);
})();
