(() => {
  const ui = window.KMFinalUi, round = parent.KMRound;
  if (!round) return;
  const $ = (selector) => document.querySelector(selector);
  const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
  const slides = [...document.querySelectorAll('.slide')];
  let index = 0, shown = slides, lastResult;
  function show() {
    slides.forEach((slide) => slide.classList.toggle('on', slide === shown[index]));
    [...$('#segs').children].forEach((seg, i) => seg.classList.toggle('on', i <= index));
    $('#next').hidden = index === shown.length - 1;
    $('#prev').hidden = index === 0;
    $('.nav').classList.toggle('last', index === shown.length - 1);
    shown[index].scrollTop = 0;
  }
  function step(delta) {
    index = Math.max(0, Math.min(shown.length - 1, index + delta));
    show();
  }
  $('#next').onclick = () => step(1);
  $('#prev').onclick = () => step(-1);
  document.onkeydown = (event) => {
    if (event.key === 'ArrowLeft') step(-1);
    if (event.key === 'ArrowRight') step(1);
  };
  $('.nav').addEventListener('wheel', (event) => {
    shown[index].scrollTop += event.deltaY;
  }, { passive: true });
  let touchStart;
  document.addEventListener('touchstart', (event) => { touchStart = event.changedTouches[0]; }, { passive: true });
  document.addEventListener('touchend', (event) => {
    if (!touchStart) return;
    const touch = event.changedTouches[0], dx = touch.clientX - touchStart.clientX, dy = touch.clientY - touchStart.clientY;
    if (Math.abs(dx) > 65 && Math.abs(dx) > Math.abs(dy)) step(dx > 0 ? -1 : 1);
    touchStart = null;
  }, { passive: true });
  const fact = (value, label) => `<div><b>${ui.esc(value)}</b><span>${ui.esc(label)}</span></div>`;

  function winner(data) {
    const movie = data.winner, result = data.results, link = $('.movie-link');
    $('.s1 .h').textContent = movie?.title || 'Ничего не зашло';
    $('.s1 .poster').hidden = !movie;
    $('.s1 .kick').textContent = movie ? 'Сегодня смотрим' : 'Итоги вечера';
    if (movie) {
      $('.s1 .poster').outerHTML = ui.poster(movie, 'poster').replace('</div>', '<span class="stamp">МЭТЧ!</span></div>');
      link.href = '/movie/' + movie.id;
      link.target = '_top';
    } else link.hidden = true;
    $('.s1 .facts').innerHTML = (movie ? fact(`${result.liked} из ${data.participants.length}`, data.outcome === 'full' ? 'лайкнули все' : 'лайкнули в раунде') : '') +
      fact(ui.clock(data.seconds), 'длился раунд') + (movie?.imdb != null ? fact(ui.format(movie.imdb), 'IMDb') : '');
  }

  function compatibility(data, people) {
    const result = data.results, matches = [[result.twin, 'Близнец', 'Вас объединяют эти жанры'], [result.opposite, 'Антипод', 'Вас разделяют эти жанры']];
    if (!result.opposite) $('.s2 .h').textContent = 'Твой близнец';
    $('#pairs').innerHTML = matches.filter(([entry]) => entry).map(([entry, label, caption]) => {
      const player = people.get(entry.player);
      return `<div class="card"><div class="row">${ui.avatar(player)}<div><div class="muted">${label}</div><div style="font:800 22px var(--display)">${ui.esc(player.nick)}</div></div>
        <div class="big" style="margin-left:auto">${entry.percent}%</div></div>
        ${entry.genres.map((name) => `<span class="chip">${ui.esc(name)}</span>`).join('')}
        ${entry.genres.length ? `<p class="muted" style="margin-top:8px">${caption}</p>` : ''}</div>`;
    }).join('') || '<p class="muted">Для сравнения нужно хотя бы три общие оценки.</p>';
    const positions = new Map(data.participants.map((player, index) => {
      const angle = -Math.PI / 2 + index * 2 * Math.PI / people.size;
      return [player.id, [180 + 130 * Math.cos(angle), 150 + 112 * Math.sin(angle)]];
    }));
    const pairs = result.hasLikes ? result.pairs : [];
    const radius = people.size > 10 ? 16 : 24;
    let graphics = pairs.slice(0, people.size <= 5 ? pairs.length : Math.ceil(.45 * pairs.length)).map(({ a, b, percent }, i) => {
      const [x1, y1] = positions.get(a), [x2, y2] = positions.get(b);
      return `<line x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}" stroke="${css(i === 0 ? '--ketchup' : '--ink')}" stroke-width="${2 + percent / 35}" stroke-linecap="round" opacity="${i === 0 ? 1 : .55}"/>`;
    }).join('');
    for (const [id, [x, y]] of positions) {
      const player = people.get(id);
      graphics += `<g><title>${ui.esc(player.nick)}</title><circle cx="${x}" cy="${y}" r="${radius}" fill="${css('--' + player.color)}" stroke="${css('--ink')}" stroke-width="2.5"/><image href="/avatars/${ui.esc(player.avatar)}.svg" x="${x - radius + 2}" y="${y - radius + 2}" width="${(radius - 2) * 2}" height="${(radius - 2) * 2}"/></g>`;
    }
    $('#g').innerHTML = graphics;
    const best = pairs[0];
    $('.s4 .facts').innerHTML = best ? fact(Math.round(pairs.reduce((sum, pair) => sum + pair.percent, 0) / pairs.length) + ' из 100', 'сплочённость компании') +
      fact(people.get(best.a).nick + ' и ' + people.get(best.b).nick, 'самая сыгранная пара') : '<p class="muted">Пока мало общих оценок.</p>';
  }

  function roleScreen(result, people) {
    const role = result.role, me = people.get(result.me);
    $('.s3 .st').style.setProperty('--c', ui.color(role.color));
    $('.s3 .blob').innerHTML = `<span class="emo">${role.emoji}</span><b>${ui.esc(role.name)}</b><q>${ui.esc(role.quote)}</q><small>${ui.esc(role.reason)}</small>${ui.avatar(me)}`;
    $('.earned').innerHTML = result.achievements.map((a) => `<span title="${ui.esc(a.title)}">${a.emoji}</span>`).join('') +
      (result.achievements.some((a) => a.emoji === '🎯') ? '<em>Ставка сыграла</em>' : '');
    $('.roles').innerHTML = result.roles.filter((entry) => entry.id !== result.me).map((entry) => {
      const player = people.get(entry.id);
      return `<div class="row">${ui.avatar(player)}${ui.esc(player.nick)}<em>${ui.esc(entry.role)}</em></div>`;
    }).join('');
    $('.save').onclick = () => sticker(role, me);
  }

  async function sticker(role, player) {
    const canvas = document.createElement('canvas');
    canvas.width = 700; canvas.height = 630;
    const ctx = canvas.getContext('2d');
    ctx.fillStyle = ui.color(role.color).startsWith('#') ? role.color : css('--' + role.color);
    ctx.strokeStyle = css('--ink');
    ctx.lineWidth = 12;
    ctx.beginPath(); ctx.roundRect(30, 30, 640, 570, 60); ctx.fill(); ctx.stroke();
    ctx.fillStyle = css('--ink');
    ctx.textAlign = 'center';
    ctx.font = '96px sans-serif'; ctx.fillText(role.emoji, 350, 190);
    ctx.font = '800 48px Unbounded, sans-serif'; ctx.fillText(role.name, 350, 282, 560);
    ctx.font = '700 30px Onest, sans-serif'; ctx.fillText(role.quote, 350, 350, 560);
    ctx.font = '24px Onest, sans-serif'; ctx.fillText(role.reason, 350, 398, 560);
    const img = new Image();
    img.src = '/avatars/' + player.avatar + '.svg';
    try { await img.decode(); ctx.drawImage(img, 279, 416, 142, 142); } catch { /* Стикер остаётся читаемым без аватара. */ }
    const link = document.createElement('a');
    link.download = 'kinomatch-' + role.code + '.png';
    link.href = canvas.toDataURL('image/png'); link.click();
  }

  function otherFilms(result) {
    const films = [
      [result.lone, 'Одинокий фаворит', 'Лайкнул только ты'],
      [result.almost, 'Почти победитель', 'До полного мэтча не хватило одного «да»'],
      [result.debate?.movie, 'Самый спорный', result.debate ? `${result.debate.yes} «да» на ${result.debate.no} «нет» · ${ui.format(result.debate.seconds)} с на решение` : '']
    ].filter(([movie]) => movie);
    $('#extra').innerHTML = films.map(([movie, tag, description]) =>
      `<div class="card film">${ui.poster(movie)}<div><small>${tag}</small><b>${ui.esc(movie.title)}</b><p class="muted">${description}</p></div></div>`).join('');
    return films.length > 0;
  }

  function tempo(result) {
    $('#tempo').innerHTML = `<div><div class="muted">Твой темп</div><div class="big">${result.rated ? ui.format(result.secondsPerCard) + ' с' : '—'}</div><div class="muted">${result.rated ? 'на карточку' : 'оценок пока нет'}</div></div>
      ${result.rated ? `<span class="chip" style="margin-left:auto;background:var(--corn)">${result.secondsPerCard < 3 ? 'Молния' : 'Вдумчивый'}</span>` : ''}`;
    const list = result.radar;
    if (!result.hasLikes || list.length < 3) {
      $('#genre-note').textContent = 'Для жанрового радара пока мало данных.';
      $('#radar').style.display = $('#radar-key').style.display = 'none';
      return;
    }
    const point = (r, index) => {
      const angle = -Math.PI / 2 + index * 2 * Math.PI / list.length;
      return [150 + 80 * r * Math.cos(angle), 128 + 80 * r * Math.sin(angle)];
    };
    const polygon = (values) => values.map((value, i) => point(value, i).join(',')).join(' ');
    const rings = [.33, .66, 1].map((r) => `<polygon points="${polygon(list.map(() => r))}" fill="none" stroke="#D9CBA8" stroke-width="1.5"/>`).join('');
    $('#radar').innerHTML = rings + `<polygon points="${polygon(list.map((g) => g.company))}" fill="none" stroke="${css('--ink')}" stroke-width="2.5" stroke-dasharray="5 4"/>
      <polygon points="${polygon(list.map((g) => g.own))}" fill="${css('--ketchup')}" fill-opacity=".25" stroke="${css('--ketchup')}" stroke-width="3"/>` +
      list.map((genre, i) => {
        const [x, y] = point(1.23, i);
        return `<text x="${x}" y="${y}" font-family="Onest" font-size="12" font-weight="600" text-anchor="middle">${ui.esc(genre.name)}</text>`;
      }).join('');
  }

  function render(data) {
    const result = data?.results;
    if (!result || lastResult === result.nightId) return;
    lastResult = result.nightId;
    const people = new Map(data.participants.map((player) => [player.id, player]));
    winner(data);
    compatibility(data, people);
    roleScreen(result, people);
    shown = otherFilms(result) ? slides : slides.filter((slide) => !slide.classList.contains('s5'));
    tempo(result);
    $('.s7 .muted').textContent = result.registered ? 'Твои оценки и итоги уже в кабинете.' : 'После регистрации этот вечер и все твои оценки останутся в кабинете.';
    $('.s7 .btn-main').href = result.registered ? '/me' : '/auth?m=after&night=' + result.nightId;
    $('.s7 .btn-main').textContent = result.registered ? 'Мой кабинет' : 'Сохранить результаты';
    $('#profile-avatar').innerHTML = ui.avatar(people.get(result.me));
    $('#segs').innerHTML = shown.map(() => '<i></i>').join('');
    show();
    if (data.winner && Date.now() - Date.parse(data.finishedAt) < 10000) ui.fanfare();
  }
  window.KMScreen = { update: render };
})();
