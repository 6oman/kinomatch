(() => {
  const room = parent.KMRound;
  if (!room) return;
  const $ = (selector) => document.querySelector(selector);
  const card = $('#card'), shot = $('#shot'), sheet = $('#sheet'), screen = $('.screen');
  screen.classList.add('waiting');
  const stamps = { yes: $('#sYes'), no: $('#sNo'), super: $('#sSup') };
  const labels = {
    first_star: ['🌟', 'Первая звезда', 'Первый суперлайк'],
    streak5: ['🔥', 'Серия ×5', 'Пять быстрых решений подряд'],
    kindred: ['🤝', 'Единомышленник', 'Этот фильм уже понравился кому-то ещё'],
    halfway: ['🌓', 'Полпути', 'Половина колоды позади'],
    finisher: ['🏁', 'Финишёр', 'Вся колода оценена'],
    all_supers: ['💫', 'Без остатка', 'Все три суперлайка в деле']
  };
  const escape = parent.kmEsc;
  const safeLink = (url) => /^https?:\/\//i.test(url || '') ? escape(url) : '';
  const clock = (s) => Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0');
  let state, endsAt, total, since, frameIndex, frames = [], drag, pending, busy, lastToast = -Infinity, interrupted = false;
  let muted = localStorage.getItem('km-muted') === '1', audio;
  const sound = $('#sound');
  function soundLabel() {
    sound.textContent = muted ? '🔇' : '🔊';
    sound.setAttribute('aria-label', muted ? 'Включить звук' : 'Выключить звук');
  }
  soundLabel();
  sound.onclick = () => {
    muted = !muted;
    localStorage.setItem('km-muted', muted ? '1' : '0');
    soundLabel();
    if (!muted) playTone('yes');
  };
  function playTone(kind) {
    if (muted || !window.AudioContext) return;
    audio ||= room.audio ||= new AudioContext();
    audio.resume().catch(() => {});
    const oscillator = audio.createOscillator(), gain = audio.createGain(), now = audio.currentTime;
    oscillator.frequency.setValueAtTime(kind === 'super' ? 660 : 340, now);
    oscillator.frequency.exponentialRampToValueAtTime(kind === 'super' ? 990 : 180, now + .09);
    gain.gain.setValueAtTime(.035, now);
    gain.gain.exponentialRampToValueAtTime(.001, now + .13);
    oscillator.connect(gain); gain.connect(audio.destination);
    oscillator.start(); oscillator.stop(now + .14);
  }
  function toast(parts) {
    if (!parts || performance.now() - lastToast < 20000) return;
    lastToast = performance.now();
    const [icon, title, sub] = parts;
    $('#ach').innerHTML = `<i>${escape(icon)}</i><div>${escape(title)}<small>${escape(sub)}</small></div>`;
    $('#ach').classList.add('on');
    setTimeout(() => $('#ach').classList.remove('on'), 2000);
  }
  function setFrame(delta, count = false) {
    const next = Math.max(0, Math.min(frames.length - 1, frameIndex + delta));
    if (count && next !== frameIndex && state?.movie)
      room.invoke('FrameSeen', state.movie.id).catch(() => {});
    frameIndex = next;
    shot.querySelectorAll('img').forEach((img, i) => img.classList.toggle('on', i === frameIndex));
    shot.querySelectorAll('#frames span').forEach((seg, i) => seg.classList.toggle('on', i <= frameIndex));
  }
  function toggle(open) {
    card.classList.toggle('open', open);
    sheet.inert = !open;
    $('#open').setAttribute('aria-expanded', open);
    if (open) $('#close').focus();
  }
  const formatScore = (score) => score.toLocaleString('ru-RU');
  function draw(data) {
    state = data;
    if (!data) return;
    toggle(false);
    endsAt = Date.parse(data.endsAt);
    const movie = data.movie;
    screen.classList.toggle('waiting', !movie);
    $('#wait').textContent = 'Колода оценена. Ждём остальных!';
    $('#supN').textContent = data.supersLeft + '/3';
    const superButton = $('.btn.super');
    superButton.classList.toggle('out', !data.supersLeft);
    superButton.setAttribute('aria-label', data.supersLeft ? `Суперлайк, осталось ${data.supersLeft} из 3` : 'Суперлайки закончились');
    if (!movie) return;
    since = performance.now();
    frames = movie.stills.length ? [...movie.stills, ...[movie.poster].filter(Boolean)] : [movie.poster].filter(Boolean);
    shot.querySelectorAll('img').forEach((img) => img.remove());
    frames.forEach((url, i) => {
      const img = document.createElement('img');
      img.alt = `Кадр ${i + 1} · ${movie.title}`;
      img.src = url;
      shot.prepend(img);
    });
    [...shot.querySelectorAll('img')].reverse().forEach((img) => shot.insertBefore(img, $('#frames')));
    $('#frames').innerHTML = frames.map(() => '<span></span>').join('');
    shot.querySelectorAll('[data-f]').forEach((button) => { button.disabled = frames.length < 2; });
    frameIndex = 0;
    setFrame(0);
    shot.style.background = `var(--${movie.color})`;
    $('.fallback').textContent = frames.length ? '' : movie.title;
    $('.stickers').innerHTML = movie.genres.slice(0, 3).map((genre) => `<span class="sticker">${escape(genre)}</span>`).join('');
    $('.info h1').textContent = movie.title;
    const duration = movie.durationMin ? `${movie.durationMin} мин` : '';
    const scores = [['IMDb', movie.imdb], ['КП', movie.kp], ['Rotten T.', movie.rt], ['Metacritic', movie.metacritic], ['TMDB', movie.tmdb]]
      .filter(([, value]) => value != null);
    $('.facts').innerHTML = [movie.year, duration, movie.ageRating + '+'].filter(Boolean).map((fact) => `<span>${fact}</span>`).join('') +
      scores.filter(([name]) => name === 'IMDb' || name === 'КП' || (name === 'TMDB' && movie.imdb == null && movie.kp == null)).map(([name, value]) => `<span class="score">${name} ${formatScore(value)}</span>`).join('');
    $('.logline').textContent = (movie.logline || movie.synopsis?.split(/[.!?]/)[0] || '').trim().split(/\s+/).slice(0, 10).join(' ');
    const people = [...movie.directors.map((name) => `<span class="dir">${escape(name)}</span>`), ...movie.cast.map((name) => `<span>${escape(name)}</span>`)];
    const review = movie.reviews[0], url = safeLink(review?.url);
    sheet.querySelector('.body').innerHTML =
      `<div class="sh-title"><b>${escape(movie.title)}</b><span>${escape(movie.originalTitle || '')} · ${movie.year}</span></div>` +
      (movie.synopsis ? `<div><div class="lbl">О чём</div><p class="syn">${escape(movie.synopsis)}</p></div>` : '') +
      (people.length ? `<div><div class="lbl">Режиссёр и в ролях</div><div class="people">${people.join('')}</div></div>` : '') +
      (scores.length ? `<div><div class="lbl">Рейтинги</div><div class="ratings">${scores.map(([name, value]) =>
        `<div><b>${formatScore(value)}${name === 'Rotten T.' ? '%' : ''}</b><small>${name}</small></div>`).join('')}</div></div>` : '') +
      (review ? `<div><div class="lbl">Из рецензий</div><p class="review">${escape(review.excerpt)}${url ?
        `<br><a href="${url}" target="_blank" rel="noopener">${escape(review.source)}</a>` : ''}</p></div>` : '');
    paint(0, 0);
    card.classList.remove('enter');
    void card.offsetWidth;
    card.classList.add('enter');
  }
  function tick() {
    if (!endsAt) return;
    const remaining = Math.max(0, Math.ceil((endsAt - Date.now()) / 1000));
    const progress = Math.max(0, Math.min(100, 100 * (1 - remaining / total)));
    $('.timer').textContent = clock(remaining);
    $('.timer').classList.toggle('urgent', remaining <= 10);
    $('.bar i').style.width = progress + '%';
    $('.bar').setAttribute('aria-valuenow', Math.round(progress));
    const left = state ? Math.max(0, state.deckSize - state.rated) : 0;
    $('.count').innerHTML = state ? `${state.rated} <span>из ${state.deckSize}</span>` : '';
    const pace = !remaining ? 'Раунд завершён' : interrupted ? 'Переподключаемся…' :
      !left ? 'Все фильмы оценены' : `${left} ${parent.kmWord(left, 'фильм', 'фильма', 'фильмов')} за ${remaining} с`;
    $('.pace span').textContent = pace;
    if (!remaining) {
      toggle(false);
      screen.classList.add('waiting');
      $('#wait').textContent = 'Время вышло. Подводим итоги…';
    }
  }
  function paint(dx, dy) {
    card.style.transform = `translate(${dx}px,${Math.min(0, dy)}px) rotate(${dx / 18}deg)`;
    stamps.yes.style.opacity = Math.max(0, Math.min(1, dx / 90));
    stamps.no.style.opacity = Math.max(0, Math.min(1, -dx / 90));
    stamps.super.style.opacity = Math.max(0, Math.min(1, -dy / 110)) * (Math.abs(dx) < 60);
  }
  async function sendPending() {
    if (!pending || busy) return;
    busy = true;
    try {
      const result = await room.invoke('Swipe', ...pending);
      pending = null;
      interrupted = false;
      if (result.state) draw(result.state);
      else paint(0, 0);
      if (!result.ok && result.error) $('.pace span').textContent = result.error;
    } catch {
      interrupted = true;
      paint(0, 0);
    } finally { busy = false; tick(); }
  }
  function fly(kind) {
    if (!state?.movie || pending || busy || endsAt <= Date.now()) return;
    if (kind === 'super' && !state.supersLeft) {
      const button = $('.btn.super');
      button.classList.remove('shake');
      void button.offsetWidth;
      button.classList.add('shake');
      paint(0, 0);
      return;
    }
    toggle(false);
    const vector = { yes: [700, 0], no: [-700, 0], super: [0, -900], skip: [0, 0] }[kind];
    paint(...vector);
    navigator.vibrate?.(kind === 'super' ? [25, 30, 35] : 15);
    playTone(kind);
    pending = [state.movie.id, { yes: 'Like', no: 'Dislike', super: 'Super', skip: 'Skip' }[kind],
      Math.round(performance.now() - since)];
    setTimeout(sendPending, kind === 'skip' ? 0 : 280);
  }
  card.onpointerdown = (event) => {
    if (pending || card.classList.contains('open') || event.target.closest('.more,.sheet')) return;
    drag = { x: event.clientX, y: event.clientY, dx: 0, dy: 0 };
    card.classList.add('drag');
  };
  card.onpointermove = (event) => {
    if (!drag) return;
    drag.dx = event.clientX - drag.x; drag.dy = event.clientY - drag.y;
    if (Math.hypot(drag.dx, drag.dy) > 10) card.setPointerCapture(event.pointerId);
    paint(drag.dx, drag.dy);
  };
  card.onpointerup = () => {
    if (!drag) return;
    const { dx, dy } = drag;
    drag = null;
    card.classList.remove('drag');
    if (dx > 90) fly('yes');
    else if (dx < -90) fly('no');
    else if (dy < -100) fly('super');
    else paint(0, 0);
  };
  card.onpointercancel = () => { drag = null; card.classList.remove('drag'); paint(0, 0); };
  document.querySelectorAll('[data-f]').forEach((button) => { button.onclick = () => setFrame(+button.dataset.f, true); });
  document.querySelectorAll('[data-act]').forEach((button) => { button.onclick = () => {
    button.classList.remove('pop'); void button.offsetWidth; button.classList.add('pop');
    fly(button.dataset.act);
  }; });
  $('#open').onclick = () => toggle(true);
  $('#close').onclick = () => toggle(false);
  document.onkeydown = (event) => { if (event.key === 'Escape') toggle(false); };

  async function refresh() {
    if (pending) return sendPending();
    if (busy) return;
    busy = true;
    try {
      const result = await room.invoke('NextCard');
      interrupted = false;
      if (result.ok) draw(result.state);
    } catch { interrupted = true; }
    finally { busy = false; tick(); }
  }
  window.KMScreen = {
    update(data) {
      endsAt = Date.parse(data.endsAt);
      total = data.seconds || total || Math.max(1, (endsAt - Date.now()) / 1000);
      tick();
      if (!state) refresh();
    },
    reconnect: refresh,
    event(name, value) {
      if (name === 'Achievement') toast(labels[value]);
      if (name === 'KindredSpirit') toast(['✨', '+1 единомышленник', 'У вас уже есть общий фильм']);
    }
  };
  setInterval(tick, 250);
  setInterval(() => { if (interrupted && endsAt > Date.now()) refresh(); }, 1200);
})();
