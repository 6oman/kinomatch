(() => {
  const round = parent.KMRound, ui = window.KMFinalUi;
  if (!round) return;
  const $ = (selector) => document.querySelector(selector);
  const bet = location.pathname.endsWith('/bet.html'), scr = $('#scr');
  const list = $(bet ? '#opts' : '#list'), go = $('#go');
  const mark = bet ? 'aria-pressed' : 'aria-checked';
  const tickSvg = '<span class="tick"><svg viewBox="0 0 24 24" fill="none" stroke="#fff" stroke-width="3.5" stroke-linecap="round" stroke-linejoin="round"><path d="M6 12.5l4 4 8-9"/></svg></span>';
  let state, selected, sent, busy = false, tapped = 0, taps = 0;

  function select(id) {
    selected = id;
    list.querySelectorAll('button').forEach((option) => option.setAttribute(mark, Number(option.dataset.id) === id));
    const movie = state?.candidates.find((entry) => entry.movie.id === id)?.movie;
    go.disabled = busy || !movie || Date.parse(state.endsAt) <= Date.now();
    go.textContent = movie ? (bet ? `Ставлю на «${movie.title}»` : 'Отдать голос') : 'Выбери фильм';
  }
  function accepted() {
    scr.classList.toggle(bet ? 'placed' : 'voted', sent != null);
    if (!bet || sent == null) return;
    const choice = state?.candidates.find((entry) => entry.movie.id === sent)?.movie;
    $('#dt').textContent = choice ? `Ставка на «${choice.title}» принята` : 'Ставка принята';
  }
  function render(data) {
    if (!data) return;
    const first = !state;
    state = data;
    sent = data.pick ?? sent;
    $('.code').textContent = data.code;
    const filmCount = data.candidates.length;
    if (bet) $('.ask .sub').textContent = 'Поставь на фильм, который победит. Угадаешь — значок 🎯 в итогах.';
    else $('.screen > .sub').textContent = filmCount === 1 ? 'Остался один фильм. Подтверди, что смотрим' : `Выбери один из ${filmCount} фильмов финала`;
    if (first) {
      list.innerHTML = data.candidates.map(({ movie, likes }) => {
        const img = movie.poster ? `<img src="${ui.esc(movie.poster)}" alt="" loading="lazy" decoding="async">` : `<i class="opt-poster" style="background:${ui.color(movie.color)}"></i>`;
        const details = bet ? [movie.year, movie.genres[0]].filter(Boolean).join(' · ') : `${likes} «да» в раунде · ${movie.year}`;
        return bet ? `<button class="opt" data-id="${movie.id}" aria-pressed="false" type="button">${img}<span><b>${ui.esc(movie.title)}</b><small>${ui.esc(details)}</small></span></button>` :
          `<button class="opt" data-id="${movie.id}" role="radio" aria-checked="false" type="button">${img}<div><b>${ui.esc(movie.title)}</b><span>${details}</span></div>${tickSvg}</button>`;
      }).join('');
    }
    const ready = new Set(data.ready);
    $('#who').innerHTML = data.participants.filter((p) => !bet || ready.has(p.id)).map((p) =>
      ui.avatar(p).replace('class="av"', ready.has(p.id) ? 'class="av"' : 'class="av wait"')).join('');
    $('#ready').textContent = `${ready.size} из ${data.participants.length} ${bet ? 'уже поставили' : 'проголосовали'}`;
    taps = Math.max(taps, data.tapsTotal);
    if (!bet) $('#taps').textContent = 'тапов: ' + ui.format(taps);
    select(selected);
    accepted();
    clock();
  }

  list.onclick = (event) => {
    const option = event.target.closest('button');
    if (!option || busy || sent != null) return;
    select(Number(option.dataset.id));
    navigator.vibrate?.(15);
  };
  go.onclick = async () => {
    if (!selected || busy || sent != null) return;
    busy = true;
    select(selected);
    $('#choice-error').textContent = '';
    try {
      const result = await round.invoke(bet ? 'PlaceBet' : 'Vote', selected);
      if (result.ok) { sent = result.pick; accepted(); }
      else $('#choice-error').textContent = result.error;
    } catch { $('#choice-error').textContent = 'Нет связи. Повтори, когда соединение восстановится.'; }
    finally { busy = false; select(selected); }
  };
  function clock() {
    if (!state) return;
    const sec = Math.max(0, Math.ceil((Date.parse(state.endsAt) - Date.now()) / 1000));
    $(bet ? '#t' : '.timer').textContent = ui.clock(sec);
    if (bet) $('#bar').style.setProperty('--w', Math.min(100, sec * 10) + '%');
    if (!sec) go.disabled = true;
  }
  function tap() {
    const arena = $('#arena');
    arena.classList.add('up');
    setTimeout(() => arena.classList.remove('up'), 150);
    tapped++;
  }
  if (!bet) {
    $('#arena').onpointerdown = tap;
    $('#arena').onkeydown = (event) => { if ([' ', 'Enter'].includes(event.key)) { event.preventDefault(); tap(); } };
    setInterval(() => {
      if (!tapped || round.connection?.state !== 'Connected') return;
      const count = tapped;
      tapped = 0;
      round.invoke('TapHamster', count).catch(() => { tapped += count; });
    }, 250);
  }
  setInterval(clock, 200);
  window.KMScreen = {
    update: render,
    event(name, data) {
      if (!bet && name === 'HamsterTapped') { taps = data.total; $('#taps').textContent = 'тапов: ' + ui.format(taps); }
    }
  };
})();
