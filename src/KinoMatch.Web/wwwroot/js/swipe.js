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
  let state, endsAt, total, since, frameIndex, frames = [], drag, skipClick = -Infinity, pending, busy, lastToast = -Infinity, interrupted = false, paceSecond, paceHold = 0;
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
    shot.querySelectorAll('img').forEach((img, i) => {
      if (i === frameIndex && img.dataset.src) { img.src = img.dataset.src; delete img.dataset.src; }
      img.classList.toggle('on', i === frameIndex);
    });
    shot.querySelectorAll('#frames span').forEach((seg, i) => seg.classList.toggle('on', i <= frameIndex));
  }
  // fromHistory: закрытие пришло из popstate (кнопка «Назад» Android), запись истории уже снята.
  function toggle(open, fromHistory) {
    const was = sheet.classList.contains('on');
    card.classList.toggle('open', open);
    sheet.classList.toggle('on', open);
    $('#scrim').classList.toggle('on', open);
    sheet.style.transform = '';
    sheet.inert = !open;
    $('#open').setAttribute('aria-expanded', open);
    // кадры грузятся только при открытии «Подробнее» или перелистывании (медленный мобильный интернет)
    if (open) shot.querySelectorAll('img[data-src]').forEach((img) => { img.src = img.dataset.src; delete img.dataset.src; });
    if (open && !was) { history.pushState({ kmSheet: 1 }, ''); $('#close').focus({ preventScroll: true, focusVisible: false }); }
    if (!open && was && !fromHistory && history.state?.kmSheet) history.back();
  }
  addEventListener('popstate', () => toggle(false, true));
  const formatScore = (score) => score.toLocaleString('ru-RU');
  function draw(data) {
    state = data;
    if (!data) return;
    toggle(false);
    endsAt = Date.parse(data.endsAt);
    const movie = data.movie;
    screen.classList.toggle('waiting', !movie);
    $('#waitT').textContent = 'Колода оценена!';
    $('#waitS').textContent = 'Ждём остальных — на большом экране уже видно, кто с кем совпал';
    $('#supN').textContent = data.supersLeft + '/3';
    $('#supS').textContent = data.supersLeft + ' из 3';
    sheet.querySelector('.super').classList.toggle('out', !data.supersLeft);
    const superButton = $('.btn.super');
    superButton.classList.toggle('out', !data.supersLeft);
    superButton.setAttribute('aria-label', data.supersLeft ? `Суперлайк, осталось ${data.supersLeft} из 3` : 'Суперлайки закончились');
    if (!movie) return;
    since = performance.now();
    frames = [movie.poster, ...movie.stills.slice(0, 3)].filter(Boolean);
    shot.querySelectorAll('img').forEach((img) => img.remove());
    frames.forEach((url, i) => {
      const img = document.createElement('img');
      img.alt = `Кадр ${i + 1} · ${movie.title}`;
      if (i) { img.dataset.src = url; img.decoding = 'async'; } else img.src = url;
      shot.prepend(img);
    });
    (data.next || []).forEach((url) => { new Image().src = url; });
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
  // Темп: сколько фильмов игрок «должен» был оценить к этой секунде при равномерном темпе.
  function paceOf(elapsed, roundTotal, deck, rated) {
    if (!(elapsed >= 10) || !roundTotal || !deck) return ['', ''];
    const ratio = rated / (elapsed / roundTotal * deck);
    return ratio < .8 ? ['slow', 'Отстаём — лучше ускориться'] : ratio > 1.2 ? ['fast', 'Опережаем события'] : ['ok', 'Отличный темп!'];
  }
  function tick() {
    $('.pace').hidden = !endsAt;
    if (!endsAt) return;
    const remaining = Math.max(0, Math.ceil((endsAt - Date.now()) / 1000));
    const progress = Math.max(0, Math.min(100, 100 * (1 - remaining / total)));
    $('.timer').textContent = clock(remaining);
    $('.timer').classList.toggle('urgent', remaining <= 10);
    $('.bar i').style.width = progress + '%';
    $('.bar').setAttribute('aria-valuenow', Math.round(progress));
    $('#wLeft').textContent = clock(remaining);
    const left = state ? Math.max(0, state.deckSize - state.rated) : 0;
    $('.count').innerHTML = state ? `${state.rated} <span>из ${state.deckSize}</span>` : '';
    // «Пропустить» выезжает, если на карточке дольше, чем отведено на один фильм (время раунда / размер колоды)
    // и на карточке (слева от ✕), и в развёрнутой шторке «Подробнее» (над кнопками)
    const late = Boolean(state?.movie && since && total && state.deckSize &&
      performance.now() - since > total / state.deckSize * 1000);
    document.querySelectorAll('.skip[data-act]').forEach((skip) => {
      if (skip.classList.contains('out') !== late) { skip.classList.toggle('out', late); skip.tabIndex = late ? 0 : -1; }
    });
    const second = Math.floor(Date.now() / 1000);
    if (second !== paceSecond && Date.now() > paceHold) {
      paceSecond = second;
      const [tone, text] = !remaining ? ['', 'Раунд завершён'] : interrupted ? ['', 'Переподключаемся…'] :
        !left && state ? ['', 'Все фильмы оценены'] : paceOf(total - remaining, total, state?.deckSize, state?.rated);
      $('.pace').dataset.tone = tone;
      $('.pace span').textContent = text;
    }
    if (!remaining) {
      toggle(false);
      screen.classList.add('waiting');
      $('#waitT').textContent = 'Время вышло';
      $('#waitS').textContent = 'Подводим итоги…';
    }
  }
  // Мини-статистика (в sessionStorage по коду комнаты, чтобы перезагрузка не обнуляла) и «Хрумки» на экране ожидания
  const roomKey = 'km-stats-' + ($('.code')?.textContent.trim() || 'room');
  let counts = { yes: 0, super: 0, no: 0 };
  try { counts = { ...counts, ...JSON.parse(sessionStorage.getItem(roomKey)) }; } catch { /* нет хранилища */ }
  const showCounts = () => { $('#stY').textContent = counts.yes; $('#stS').textContent = counts.super; $('#stN').textContent = counts.no; };
  function bump(kind) {
    counts[kind]++;
    try { sessionStorage.setItem(roomKey, JSON.stringify(counts)); } catch { /* ок */ }
    showCounts();
  }
  showCounts();
  let hrumN = 0;
  $('#hrum').onclick = () => {
    const button = $('#hrum');
    $('#hrN').textContent = ++hrumN;
    button.classList.add('up');
    setTimeout(() => button.classList.remove('up'), 140);
    const pop = document.createElement('i');
    pop.textContent = '🍿';
    pop.style.setProperty('--dx', (Math.random() * 80 - 40) + 'px');
    pop.style.setProperty('--rot', (Math.random() * 60 - 30) + 'deg');
    $('#pops').append(pop);
    setTimeout(() => pop.remove(), 1000);
    navigator.vibrate?.(8);
  };
  const facts = [
    'В «Матрице» зелёный оттенок добавили на цветокоррекции',
    'Хичкок появляется камео почти в каждом своём фильме',
    'Попкорн стал главной едой кино в годы Великой депрессии — он был дешёвым',
    'Фильм «Артист» (2011) — немой и чёрно-белый, но выиграл «Оскар» как лучший фильм',
    '«Бен-Гур», «Титаник» и «Властелин колец: Возвращение короля» взяли по 11 «Оскаров»',
    'Первый показ платных киносеансов братья Люмьер устроили в Париже в 1895 году',
    'Дарт Вейдера в оригинальной трилогии озвучил Джеймс Эрл Джонс, а играл Дэвид Проуз',
    '«Унесённые ветром» до сих пор остаётся одним из самых кассовых фильмов с учётом инфляции',
    'Сцену с битой в «Сиянии» Кубрик снимал 127 дублей',
    'Первый полнометражный мультфильм Диснея — «Белоснежка» (1937)',
    'Лев MGM на заставке за годы сменился несколько раз — в логотипе снимались разные львы'
  ];
  let factI = Math.floor(Math.random() * facts.length);
  const showFact = () => { $('#fact').textContent = facts[factI++ % facts.length]; $('#fact').classList.remove('out'); };
  showFact();
  setInterval(() => {
    if (!screen.classList.contains('waiting')) return;
    $('#fact').classList.add('out');
    setTimeout(showFact, 400);
  }, 6000);
  function paint(dx, dy) {
    const limit = card.offsetWidth * .3 || 100;
    card.style.transform = `translate(${dx}px,${Math.min(0, dy)}px) rotate(${Math.max(-12, Math.min(12, dx / 18))}deg)`;
    stamps.yes.style.opacity = Math.max(0, Math.min(1, dx / limit));
    stamps.no.style.opacity = Math.max(0, Math.min(1, -dx / limit));
    stamps.super.style.opacity = Math.max(0, Math.min(1, -dy / limit)) * (Math.abs(dx) < Math.abs(dy));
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
      if (!result.ok && result.error) { $('.pace').dataset.tone = ''; $('.pace span').textContent = result.error; paceHold = Date.now() + 2500; }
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
    if (kind !== 'skip') bump(kind);
    toggle(false);
    const vector = { yes: [700, 0], no: [-700, 0], super: [0, -900], skip: [0, 0] }[kind];
    paint(...vector);
    navigator.vibrate?.(kind === 'super' ? [25, 30, 35] : 15);
    playTone(kind);
    pending = [state.movie.id, { yes: 'Like', no: 'Dislike', super: 'Super', skip: 'Skip' }[kind],
      Math.round(performance.now() - since)];
    setTimeout(sendPending, kind === 'skip' ? 0 : 280);
  }
  // Pointer Events: захват после 8px, чтобы тап по кнопкам кадров оставался обычным кликом.
  card.onpointerdown = (event) => {
    if (pending || card.classList.contains('open') || event.target.closest('.more,.sheet') || event.button > 0) return;
    drag = { id: event.pointerId, x: event.clientX, y: event.clientY, dx: 0, dy: 0, moved: false, samples: [[event.clientX, event.clientY, event.timeStamp]] };
  };
  card.onpointermove = (event) => {
    if (!drag || event.pointerId !== drag.id) return;
    drag.dx = event.clientX - drag.x; drag.dy = event.clientY - drag.y;
    if (!drag.moved && Math.hypot(drag.dx, drag.dy) >= 8) {
      drag.moved = true;
      card.classList.add('drag');
      try { card.setPointerCapture(event.pointerId); } catch { /* указатель уже отпущен */ }
    }
    drag.samples.push([event.clientX, event.clientY, event.timeStamp]);
    while (drag.samples.length > 2 && event.timeStamp - drag.samples[0][2] > 100) drag.samples.shift();
    if (drag.moved) { event.preventDefault(); paint(drag.dx, drag.dy); }
  };
  card.onpointerup = (event) => {
    if (!drag || event.pointerId !== drag.id) return;
    const { dx, dy, moved, samples } = drag;
    drag = null;
    card.classList.remove('drag');
    if (!moved) return; // тап: «Подробнее» откроет обработчик click ниже
    skipClick = performance.now();
    const [x0, y0, t0] = samples[0], dt = Math.max(1, event.timeStamp - t0);
    const vx = (event.clientX - x0) / dt, vy = (event.clientY - y0) / dt, limit = card.offsetWidth * .3;
    const horizontal = Math.abs(dx) >= Math.abs(dy);
    if (horizontal && (dx > limit || (vx > .5 && dx > 0))) fly('yes');
    else if (horizontal && (dx < -limit || (vx < -.5 && dx < 0))) fly('no');
    else if (!horizontal && (dy < -limit || (vy < -.5 && dy < 0))) fly('super');
    else paint(0, 0);
  };
  card.onpointercancel = () => { drag = null; card.classList.remove('drag'); paint(0, 0); };
  card.addEventListener('click', (event) => {
    if (performance.now() - skipClick < 400) { event.preventDefault(); event.stopPropagation(); }
  }, true);
  card.addEventListener('click', (event) => {
    if (!pending && !card.classList.contains('open') && !event.target.closest('button,a')) toggle(true);
  });
  document.querySelectorAll('[data-f]').forEach((button) => { button.onclick = () => setFrame(+button.dataset.f, true); });
  document.querySelectorAll('[data-act]').forEach((button) => { button.onclick = () => {
    button.classList.remove('pop'); void button.offsetWidth; button.classList.add('pop');
    fly(button.dataset.act);
  }; });
  $('#open').onclick = () => toggle(true);
  $('#close').onclick = () => toggle(false);
  $('#scrim').onclick = () => toggle(false);
  // Свайп шторки вниз за верхнюю полосу: дальше 25% высоты или резкий рывок — закрыть.
  let pull;
  const grip = $('#grip');
  grip.onpointerdown = (event) => { pull = { id: event.pointerId, y: event.clientY, t: event.timeStamp }; grip.setPointerCapture(event.pointerId); sheet.classList.add('drag'); };
  grip.onpointermove = (event) => {
    if (pull?.id === event.pointerId) sheet.style.transform = `translateY(${Math.max(0, event.clientY - pull.y)}px)`;
  };
  grip.onpointerup = grip.onpointercancel = (event) => {
    if (pull?.id !== event.pointerId) return;
    const dy = event.clientY - pull.y, speed = dy / Math.max(1, event.timeStamp - pull.t);
    pull = null;
    sheet.classList.remove('drag');
    sheet.style.transform = '';
    if (event.type === 'pointerup' && (dy > sheet.offsetHeight * .25 || (dy > 30 && speed > .5))) toggle(false);
  };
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
