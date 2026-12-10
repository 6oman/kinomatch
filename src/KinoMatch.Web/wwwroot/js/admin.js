(() => {
  const $ = (id) => document.getElementById(id), api = window.KMCatalog;
  const { movies, supers } = window.KMAdmin, byId = new Map(movies.map((movie) => [movie.id, movie]));
  const drawer = $('drawer'), confirm = $('confirm'), form = $('edit');
  const limit = 12;
  let page = 0, selected = 0, busy = false, focus;
  const escape = api.escape;
  function render() {
    const query = $('query').value.trim().toLocaleLowerCase('ru'), genre = $('genre').value, status = $('status').value;
    const filtered = movies.filter((movie) =>
      (!query || [movie.title, movie.originalTitle].some((value) => value?.toLocaleLowerCase('ru').includes(query))) &&
      (!genre || movie.genres.includes(genre)) &&
      (!status || (status === 'missing' ? !movie.poster : movie.hidden)));
    const slice = filtered.slice(page * limit, (page + 1) * limit);
    $('paging').textContent = filtered.length ? `Показаны ${page * limit + 1}–${page * limit + slice.length} из ${filtered.length}` : 'Фильмы не найдены';
    $('previous').disabled = page === 0;
    $('following').disabled = (page + 1) * limit >= filtered.length;
    $('tb').innerHTML = slice.map((movie) => {
      const title = escape(movie.title), status = movie.hidden ? 'скрыт' : movie.poster ? 'готов' : 'нет постера';
      return `<tr data-id="${movie.id}"><td>${movie.poster ? `<img src="${escape(movie.poster)}" alt="" loading="lazy" decoding="async" width="36" height="54">` : `<div class="ph" style="--bg:var(--${movie.color})"></div>`}</td>
        <td><b>${title}</b><small>id ${movie.id}</small></td><td>${movie.year}</td><td>${movie.genres.map(escape).join(', ') || '—'}</td>
        <td>${movie.ageRating}+</td><td class="ra">${[movie.imdb, movie.kp, movie.rt != null ? movie.rt + '%' : null].filter((v) => v != null).join(' · ') || '—'}</td>
        <td>${supers[movie.id] || 0} ★</td><td><span class="st ${movie.hidden || !movie.poster ? 'no' : ''}">${status}</span></td>
        <td><div class="act"><button type="button" class="ed" aria-label="Изменить ${title}">✎</button><button type="button" class="del" aria-label="Удалить ${title}">🗑</button></div></td></tr>`;
    }).join('');
  }
  function show(element, active) {
    element.classList.toggle('on', active);
    element.inert = !active;
    if (!active) focus?.focus();
  }
  function edit(movie, button) {
    focus = button;
    selected = movie?.id || 0;
    $('dt').textContent = movie?.title || 'Новый фильм';
    for (const field of ['title', 'originalTitle', 'year', 'durationMin', 'ageRating', 'logline', 'synopsis', 'imdb', 'kp', 'rt', 'hidden']) {
      form.elements[field].value = movie?.[field] ?? (field === 'hidden' ? false : field === 'ageRating' ? 0 : '');
    }
    [...form.elements.genres.options].forEach((option) => { option.selected = movie?.genres.includes(option.value) || false; });
    $('form-error').textContent = '';
    show(drawer, true);
    $('ft').focus();
  }
  const done = (message) => { sessionStorage.setItem('km-admin-message', message); location.reload(); };

  async function post(url, body, json) {
    const csrf = form.elements.__RequestVerificationToken.value;
    const headers = { RequestVerificationToken: csrf };
    if (json) headers['Content-Type'] = 'application/json';
    const response = await fetch(url, { method: 'POST', headers, body });
    const data = await response.json().catch(() => null);
    if (!response.ok || !data?.ok) throw new Error(data?.error || 'Изменение не сохранено');
    return data;
  }
  form.onsubmit = async (event) => {
    event.preventDefault();
    if (busy) return;
    busy = true;
    $('save').disabled = true;
    $('form-error').textContent = '';
    const movie = {};
    for (const field of ['title', 'originalTitle', 'logline', 'synopsis']) movie[field] = form.elements[field].value.trim() || null;
    for (const field of ['year', 'durationMin', 'ageRating', 'imdb', 'kp', 'rt']) {
      const value = form.elements[field].value;
      movie[field] = value === '' ? null : Number(value);
    }
    movie.hidden = form.elements.hidden.value === 'true';
    movie.genres = [...form.elements.genres.selectedOptions].map((option) => option.value);
    try {
      await post('/admin?handler=Save', JSON.stringify({ id: selected, movie }), true);
      done('Фильм сохранён');
    } catch (error) {
      $('form-error').textContent = error.message;
      busy = false;
      $('save').disabled = false;
    }
  };
  $('yes').onclick = async () => {
    if (busy) return;
    busy = true;
    $('yes').disabled = true;
    try {
      await post('/admin?handler=Delete', new URLSearchParams({ id: selected }));
      done('Фильм удалён из каталога');
    } catch (error) {
      api.toast(error.message);
      busy = false;
      $('yes').disabled = false;
    }
  };
  $('tb').onclick = (event) => {
    const button = event.target.closest('button');
    if (!button) return;
    const movie = byId.get(Number(button.closest('tr').dataset.id));
    if (button.classList.contains('ed')) edit(movie, button);
    if (button.classList.contains('del')) {
      selected = movie.id; focus = button;
      $('cp').textContent = `«${movie.title}» пропадёт из каталога и будущих колод. Прошлые игры и статистика сохранятся.`;
      show(confirm, true);
      $('no').focus();
    }
  };
  $('add').onclick = () => edit(null, $('add'));
  $('dx').onclick = $('cancel').onclick = () => { if (!busy) show(drawer, false); };
  $('no').onclick = () => { if (!busy) show(confirm, false); };
  document.addEventListener('keydown', (event) => {
    if (event.key !== 'Escape' || busy) return;
    if (!drawer.inert) show(drawer, false);
    if (!confirm.inert) show(confirm, false);
  });
  const reset = () => { page = 0; render(); };
  $('query').oninput = $('genre').onchange = $('status').onchange = reset;
  $('previous').onclick = () => { page--; render(); };
  $('following').onclick = () => { page++; render(); };
  const message = sessionStorage.getItem('km-admin-message');
  if (message) { sessionStorage.removeItem('km-admin-message'); api.toast(message); }
  render();
})();
