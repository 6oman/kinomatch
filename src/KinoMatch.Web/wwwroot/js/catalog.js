(() => {
  const $ = (id) => document.getElementById(id);
  const api = window.KMCatalog, escape = api.escape, { movies, genres, signedIn } = window.KM;
  const byId = new Map(movies.map((movie) => [movie.id, movie]));
  const params = new URLSearchParams(location.search);
  const edit = params.get('edit') === '1', back = params.get('back') === '1';
  const values = (param) => (params.get(param) || '').split(',').filter(Boolean).map(Number);
  const one = (param, fallback, max) => {
    const current = values(param)[0];
    return Number.isInteger(current) && current >= 0 && current <= max ? current : fallback;
  };
  const pageSize = 24;
  let only = false, limit = pageSize;
  const saved = new Set(KM.saved);
  const deck = new Set(values('picks').filter((id) => byId.has(id)).slice(0, 40));
  const pending = new Set();
  const word = (n) => n % 10 === 1 && n % 100 !== 11 ? 'фильм' :
    n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20) ? 'фильма' : 'фильмов';
  const heart = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 20s-7-4.4-7-10a4 4 0 017-2.6A4 4 0 0119 10c0 5.6-7 10-7 10z" fill="none" stroke="#26221D" stroke-width="2.2" stroke-linejoin="round"/></svg>';
  const lower = (value) => (value || '').toLocaleLowerCase('ru').replaceAll('ё', 'е');
  const searchable = new Map(movies.map((movie) => [movie.id, lower([movie.title, movie.originalTitle, ...movie.directors, ...movie.cast].join(' '))]));
  const chips = (id, labels, selected, type = 'checkbox') => {
    $(id).innerHTML = labels.map((label, i) => `<label><input class="sr" type="${type}" name="${id}" value="${i}"${selected.includes(i) ? ' checked' : ''}><span class="chip">${escape(label)}</span></label>`).join('');
  };
  chips('g', genres.map((g) => g.name), values('g'));
  chips('y', ['до 1990', '90-е', '2000-е', '2010-е', '2020-е'], values('y'));
  chips('l', ['до 1,5 ч', 'до 2 ч', 'любая'], [one('l', 2, 2)], 'radio');
  chips('r', ['любая', '★ 6', '★ 7', '★ 8'], [one('r', 0, 3)], 'radio');
  chips('a', ['0+', '6+', '12+', '16+', '18+'], [one('a', 4, 4)], 'radio');
  const selected = (name) => [...document.querySelectorAll(`input[name="${name}"]:checked`)].map((input) => Number(input.value));
  const order = { pop: () => 0, score: (a, b) => b.rating - a.rating, new: (a, b) => b.year - a.year };
  // Умный поиск на сервере (PostgreSQL: полнотекстовый + опечатки). found — id фильмов в порядке релевантности.
  let found = null, searchTimer, searchSeq = 0;
  function search() {
    clearTimeout(searchTimer);
    const q = $('q').value.trim();
    found = null;
    if (!q) return;
    searchTimer = setTimeout(async () => {
      const seq = ++searchSeq;
      try {
        const response = await fetch('/catalog?handler=Search&q=' + encodeURIComponent(q));
        if (!response.ok || seq !== searchSeq) return;
        found = new Map((await response.json()).map((id, i) => [id, i]));
        limit = pageSize; render();
      } catch { /* нет сети — остаётся поиск в браузере */ }
    }, 220);
  }
  // Фильтры считает сервер (MovieRepo.AddFilters) — те же правила, что при создании комнаты
  let filtered = null, filterSeq = 0;
  async function refilter() {
    const seq = ++filterSeq, [l] = selected('l'), [r] = selected('r'), [a] = selected('a');
    const query = new URLSearchParams({ handler: 'Filter', g: selected('g').map((i) => genres[i].id).join(','), y: selected('y').join(','), l, r, a });
    try {
      const response = await fetch('/catalog?' + query);
      if (!response.ok || seq !== filterSeq) return;
      filtered = new Set((await response.json()).ids);
      render();
    } catch { /* нет сети — показываем прошлый результат */ }
  }
  function render() {
    const q = lower($('q').value.trim()), g = selected('g'), y = selected('y');
    const [l] = selected('l'), [r] = selected('r'), [a] = selected('a');
    const matching = movies.filter((movie) =>
      (!q || (found ? found.has(movie.id) : q.split(/\s+/).every((part) => searchable.get(movie.id).includes(part)))) &&
      (!filtered || filtered.has(movie.id))
    ).sort(q && found && $('sort').value === 'pop' ? (a, b) => found.get(a.id) - found.get(b.id) : order[$('sort').value]);
    const shown = only ? matching.filter((movie) => deck.has(movie.id)) : matching;
    const filters = g.length + y.length + Number(l !== 2) + Number(r !== 0) + Number(a !== 4);
    $('sw').classList.toggle('has', Boolean(q));
    $('fcount').hidden = !filters;
    $('fcount').textContent = filters;
    $('root').classList.toggle('none', !shown.length);
    $('found').innerHTML = shown.length ? `Найдено <b>${shown.length} ${word(shown.length)}</b>` : '';
    $('more').hidden = shown.length <= limit;
    $('grid').innerHTML = shown.slice(0, limit).map((movie) => {
      const id = movie.id, added = deck.has(id), wanted = saved.has(id);
      const time = movie.durationMin ? `${Math.floor(movie.durationMin / 60) || ''}${movie.durationMin >= 60 ? ' ч ' : ''}${movie.durationMin % 60} мин` : '';
      const image = movie.poster ? `<img src="${escape(movie.poster)}" alt="" loading="lazy" decoding="async" width="342" height="513">` :
        `<div class="ph" style="--bg:var(--${movie.color})">${escape(movie.title)}<small>${movie.year}</small></div>`;
      return `<article class="card ${added ? 'picked' : ''}"><div class="poster"><a href="/movie/${id}" aria-label="${escape(movie.title)}">${image}</a>
         ${movie.rating ? `<span class="rate">★ ${movie.rating.toFixed(1)}</span>` : ''}<span class="age">${movie.ageRating}+</span>
         <button class="save" type="button" data-save="${id}" aria-pressed="${wanted}" aria-label="${wanted ? 'Убрать из' : 'Добавить в'} «Хочу посмотреть»: ${escape(movie.title)}"${pending.has(id) ? ' disabled' : ''}>${heart}</button>
         <button class="add" type="button" data-add="${id}" aria-pressed="${added}">${added ? '✓ в колоде' : '＋ в колоду'}</button></div>
         <a class="movie-title" href="/movie/${id}"><b>${escape(movie.title)}</b></a><small>${[movie.year, time, movie.genres[0]].filter(Boolean).map(escape).join(' · ')}</small></article>`;
    }).join('');

    const n = deck.size;
    $('tray').hidden = !edit && !back && !n && !(matching.length && (filters || q));
    $('only').textContent = `Только в колоде (${n})`;
    const mini = n ? [...deck].map((id) => byId.get(id)) : matching;
    $('minis').innerHTML = mini.slice(0, 5).map((movie) => `<span style="--bg:var(--${movie.color})">${movie.poster ? `<img alt="" src="${escape(movie.poster)}" loading="lazy" decoding="async" width="154" height="231">` : ''}</span>`).join('');
    $('trayT').innerHTML = n ? `<b>В колоде ${n} ${word(n)}</b>Параметры добора можно задать при создании комнаты` :
      filters || q ? `<b>Сыграть с этими фильмами</b>Подходит ${matching.length} ${word(matching.length)}` : '<b>Отмечай фильмы для своей колоды</b>Они попадут в игру';
    $('go').textContent = edit || back ? 'Готово — к комнате' : 'Собрать комнату';
    $('clr').hidden = !n;
    $('savedeck').hidden = n < 5;
    const next = new URLSearchParams({ from: 'catalog' });
    const picks = n ? [...deck] : q ? matching.slice(0, 40).map((movie) => movie.id) : [];
    if (picks.length) next.set('picks', picks.join(','));
    if (g.length) next.set('g', g.join(','));
    if (y.length) next.set('y', y.join(','));
    if (l !== 2) next.set('l', l);
    if (r !== 0) next.set('r', r);
    if (a !== 4) next.set('a', a);
    if (params.has('s')) next.set('s', params.get('s'));
    if (picks.length) next.set('fill', params.get('fill') || (filters ? 'filters' : q && !n ? 'none' : 'rand'));
    if (back && !picks.length && params.get('tab') === 'p') next.set('tab', 'p');
    const href = '/create?' + next;
    $('go').href = href;
    document.querySelector('.editbar a').href = href;
  }
  $('grid').onclick = async (event) => {
    const add = event.target.closest('[data-add]'), save = event.target.closest('[data-save]');
    if (add) {
      const id = Number(add.dataset.add);
      if (deck.has(id)) deck.delete(id);
      else if (deck.size < 40) deck.add(id);
      else { api.toast('В колоде максимум 40 фильмов'); return; }
      render();
      $('grid').querySelector(`[data-add="${id}"]`)?.focus({ preventScroll: true });
    }
    if (save) {
      if (!signedIn) { api.signIn(); return; }
      const id = Number(save.dataset.save);
      pending.add(id);
      save.disabled = true;
      try {
        const status = await api.save(id, { want: !saved.has(id) });
        if (!status) return;
        if (status.saved) saved.add(id); else saved.delete(id);
        api.toast(status.saved ? 'Добавлено в «Хочу посмотреть»' : 'Убрано из списка');
      } catch (error) { api.toast(error.message); }
      finally { pending.delete(id); render(); $('grid').querySelector(`[data-save="${id}"]`)?.focus({ preventScroll: true }); }
    }
  };
  function changed() { limit = pageSize; refilter(); render(); }
  $('q').oninput = () => { search(); changed(); };
  $('sort').onchange = $('filters').onchange = changed;
  $('clear').onclick = () => { $('q').value = ''; found = null; changed(); $('q').focus(); };
  function reset() {
    document.querySelectorAll('#filters input').forEach((input) => {
      input.checked = (input.name === 'l' && input.value === '2') || (input.name === 'r' && input.value === '0') ||
        (input.name === 'a' && input.value === '4');
    });
    $('q').value = ''; found = null; only = false; $('only').setAttribute('aria-pressed', false); changed();
  }
  $('reset').onclick = $('reset2').onclick = reset;
  $('only').onclick = () => { only = !only; $('only').setAttribute('aria-pressed', only); changed(); };
  $('clr').onclick = () => { deck.clear(); render(); };
  $('fbtn').onclick = () => { document.body.classList.add('sheet'); $('done').focus(); };
  const close = () => document.body.classList.remove('sheet');
  $('done').onclick = close;
  document.addEventListener('click', (event) => {
    if (!event.target.closest('.filters,#fbtn')) close();
  });
  document.addEventListener('keydown', (event) => { if (event.key === 'Escape') close(); });
  $('more').onclick = () => { limit += pageSize; render(); };
  $('savedeck').onclick = () => {
    if (!signedIn) { api.signIn(); return; }
    $('sdN').textContent = `${deck.size} ${word(deck.size)} — колода появится в разделе «Колоды»`;
    $('sdErr').textContent = '';
    $('savedlg').showModal();
    $('sdName').focus();
  };
  $('sdCancel').onclick = () => $('savedlg').close();
  $('sdForm').onsubmit = async (event) => {
    event.preventDefault();
    const token = document.querySelector('#action-token input[name="__RequestVerificationToken"]').value;
    const body = new URLSearchParams({ __RequestVerificationToken: token, name: $('sdName').value.trim(),
      isPublic: $('sdPub').checked, ids: [...deck].join(',') });
    try {
      const response = await fetch('/decks?handler=Save', { method: 'POST', body });
      if (response.status === 401) { api.signIn(); return; }
      const result = await response.json();
      if (!result.ok) { $('sdErr').textContent = result.error || 'Не удалось сохранить'; return; }
      $('savedlg').close();
      api.toast('Колода сохранена — она в разделе «Колоды»');
    } catch { $('sdErr').textContent = 'Нет связи с сервером, попробуй ещё раз'; }
  };
  $('q').value = params.get('q') || '';
  search();
  refilter();
  render();
})();
