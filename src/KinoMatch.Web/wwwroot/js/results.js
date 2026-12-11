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
    $('#story').classList.toggle('last', index === shown.length - 1);
    $('#story').classList.toggle('first', index === 0);
    shown[index].scrollTop = 0;
  }
  function step(delta) {
    const next = Math.max(0, Math.min(shown.length - 1, index + delta));
    if (next === index) return;
    index = next;
    show();
  }
  $('#next').onclick = () => step(1);
  $('#prev').onclick = () => step(-1);
  ui.edgeNav($('#story'), .35, step);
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
      // «Где посмотреть»: поиск фильма на Кинопоиске — там видно, в каком онлайн-кинотеатре он есть
      Object.assign($('.s1 .watch'), { hidden: false, href: 'https://www.kinopoisk.ru/index.php?kp_query=' + encodeURIComponent(`${movie.title} ${movie.year}`) });
    } else link.hidden = true;
    $('.s1 .facts').innerHTML = (movie ? fact(`${result.liked} из ${data.participants.length}`, data.outcome === 'full' ? 'лайкнули все' : 'лайкнули в раунде') : '') +
      fact(ui.clock(data.seconds), 'длился раунд') + (movie?.imdb != null ? fact(ui.format(movie.imdb), 'IMDb') : '');
  }

  function compatibility(data, people) {
    const result = data.results, matches = [[result.twin, 'Близнец', 'Вас объединяют эти жанры'], [result.opposite, 'Антипод', 'Вас разделяют эти жанры']];
    if (!result.opposite) $('.s2 .h').textContent = 'Твой близнец';
    $('#pairs').innerHTML = matches.filter(([entry]) => entry).map(([entry, label, caption]) => {
      const player = people.get(entry.player);
      if (!player) return '';
      return `<div class="card"><div class="row">${ui.avatar(player)}<div><div class="muted">${label}</div><div style="font:800 22px var(--display)">${ui.esc(player.nick)}</div></div>
        <div class="big" style="margin-left:auto">${entry.percent}%</div></div>
        ${entry.common < 3 ? `<p class="muted">по ${entry.common} ${entry.common === 1 ? 'фильму' : 'фильмам'} — мало данных</p>` : ''}
        ${entry.genres.map((name) => `<span class="chip">${ui.esc(name)}</span>`).join('')}
        ${entry.genres.length ? `<p class="muted" style="margin-top:8px">${caption}</p>` : ''}</div>`;
    }).join('') || '<div class="card"><b>Близнеца не нашлось</b><p class="muted">Вы оценили разные фильмы.</p></div>';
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
    if (!role) { // проектор: роли всей компании
      $('.s3 .kick').textContent = 'Роли вечера';
      $('.s3 .st').hidden = true;
      $('.roles').innerHTML = result.roles.map((entry) => {
        const player = people.get(entry.id);
        return player ? `<div class="row">${ui.avatar(player)}${ui.esc(player.nick)}<em>${ui.esc(entry.role)}</em></div>` : '';
      }).join('');
      return;
    }
    $('.s3 .st').style.setProperty('--c', ui.color(role.color));
    $('.s3 .blob').innerHTML = `<span class="emo">${role.emoji}</span><b>${ui.esc(role.name)}</b><q>${ui.esc(role.quote)}</q><small>${ui.esc(role.reason)}</small>${ui.avatar(me)}`;
    $('.earned').innerHTML = result.achievements.map((a) => `<span title="${ui.esc(a.title)}">${a.emoji}</span>`).join('') +
      (result.achievements.some((a) => a.emoji === '🎯') ? '<em>Ставка сыграла</em>' : '');
    $('.roles').innerHTML = result.roles.filter((entry) => entry.id !== result.me).map((entry) => {
      const player = people.get(entry.id);
      return `<div class="row">${ui.avatar(player)}${ui.esc(player.nick)}<em>${ui.esc(entry.role)}</em></div>`;
    }).join('');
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
    const own = result.secondsPerCard, crowd = result.companySecondsPerCard;
    const diff = crowd > 0 ? own / crowd - 1 : null;
    const times = diff == null ? 1 : Math.max(own, crowd) / Math.max(.1, Math.min(own, crowd));
    const versus = diff == null ? '' : Math.abs(diff) < .1 ? 'В ритме компании' : `${diff < 0 ? 'Быстрее' : 'Медленнее'} компании ` +
      (times >= 2 ? `в ${ui.format(Math.round(times * 10) / 10)} раза` : `на ${Math.round(Math.abs(diff) * 100)}%`);
    $('#tempo').innerHTML = result.rated
      ? `<div><div class="muted">Твой темп</div><div class="big">${ui.format(own)} с</div>
        <div class="muted">на решение · ${result.rated} ${parent.kmWord(result.rated, 'оценка', 'оценки', 'оценок')}</div>
        ${versus ? `<div class="versus">${versus}</div>` : ''}</div>
        <span class="chip" style="margin-left:auto;background:var(--corn)">${own < 3 ? 'Молния' : 'Вдумчивый'}</span>`
      : '<div><div class="muted">Твой темп</div><b class="none">Ты не успел ничего оценить</b></div>';
    const list = result.radar || [];
    const key = $('#radar-key'), chart = $('#radar');
    $('#genre-note').textContent = '';
    if (!list.length) {
      $('#genre-note').textContent = 'Для сравнения жанров пока мало оценок.';
      chart.style.display = key.style.display = 'none';
      return;
    }
    const pct = (value) => Math.round(value * 100) + '%';
    if (list.length < 3) {
      chart.style.display = 'none';
      $('#genre-note').innerHTML = list.map((genre) => `<div class="gbar"><b>${ui.esc(genre.name)}</b>
        <div class="gb you"><i style="width:${pct(genre.own)}"></i><span>ты · ${pct(genre.own)}</span></div>
        <div class="gb crowd"><i style="width:${pct(genre.company)}"></i><span>компания · ${pct(genre.company)}</span></div></div>`).join('');
    } else {
      const point = (r, index) => {
        const angle = -Math.PI / 2 + index * 2 * Math.PI / list.length;
        return [180 + 78 * r * Math.cos(angle), 122 + 78 * r * Math.sin(angle)];
      };
      const polygon = (values) => values.map((value, i) => point(value, i).join(',')).join(' ');
      const rings = [.5, 1].map((r) => `<polygon points="${polygon(list.map(() => r))}" fill="none" stroke="#D9CBA8" stroke-width="1.5"/>`).join('') +
        list.map((_, i) => `<line x1="180" y1="122" x2="${point(1, i)[0]}" y2="${point(1, i)[1]}" stroke="#E6DABB" stroke-width="1"/>`).join('');
      chart.style.display = '';
      chart.innerHTML = rings +
        `<polygon points="${polygon(list.map((g) => g.company))}" fill="none" stroke="${css('--corn')}" stroke-width="3" stroke-dasharray="7 5" stroke-linejoin="round"/>
        <polygon points="${polygon(list.map((g) => g.own))}" fill="${css('--ketchup')}" fill-opacity=".3" stroke="${css('--ketchup')}" stroke-width="3" stroke-linejoin="round"/>` +
        list.map((g, i) => !g.ownCount ? '' : `<circle cx="${point(g.own, i)[0]}" cy="${point(g.own, i)[1]}" r="4" fill="${css('--ketchup')}" stroke="${css('--paper')}" stroke-width="1.5"/>`).join('') +
        list.map((genre, i) => {
          const [x, y] = point(1.16, i), anchor = Math.abs(x - 180) < 8 ? 'middle' : x < 180 ? 'end' : 'start';
          return `<text x="${x}" y="${y + 4}" font-family="Onest" font-size="13" font-weight="600" fill="${css('--ink')}" text-anchor="${anchor}">${ui.esc(genre.name)}</text>`;
        }).join('');
    }
    key.style.display = '';
    // Вывод одной фразой: самая большая разница в пользу игрока, иначе в пользу компании.
    const both = list.filter((g) => g.ownCount && g.companyCount).map((g) => ({ name: g.name.toLowerCase(), d: g.own - g.company }));
    const top = [...both].sort((a, b) => b.d - a.d), up = top[0], down = top[top.length - 1];
    $('#genre-takeaway').textContent = !both.length ? 'Ты и компания оценивали разные жанры.' :
      up.d >= .15 ? `Тебе ${up.name} заходит сильнее, чем компании.` :
      down.d <= -.15 ? `Компании ${down.name} заходит сильнее, чем тебе.` : 'Ваши вкусы по жанрам почти совпадают.';
  }

  function render(data) {
    const result = data?.results;
    if (!result || lastResult === result.nightId) return;
    lastResult = result.nightId;
    const people = new Map(data.participants.map((player) => [player.id, player]));
    winner(data);
    compatibility(data, people);
    roleScreen(result, people);
    const host = result.me == null, hide = host ? ['s2', 's6'] : [];
    if (!otherFilms(result)) hide.push('s5');
    shown = slides.filter((slide) => !hide.some((name) => slide.classList.contains(name)));
    if (!host) tempo(result);
    const save = $('#save'), again = $('#again');
    // организатор, который играет с телефона: у него тоже «Сыграть ещё раз», новая комната создаётся сразу
    const replay = (event) => {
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
    if (host) {
      $('.s7 .h').textContent = 'Сыграем ещё раз?';
      $('.s7 .muted').textContent = 'Новая комната с той же колодой и без уже показанных фильмов. Гости зайдут по новому QR-коду.';
      save.hidden = true;
      again.onclick = replay;
    } else {
      $('.s7 .muted').textContent = result.registered ? 'Твои оценки и итоги уже в кабинете.' : 'После регистрации этот вечер и все твои оценки останутся в кабинете.';
      save.href = result.registered ? '/me' : '/auth?m=after&night=' + result.nightId;
      save.textContent = result.registered ? 'Мой кабинет' : 'Сохранить и зарегистрироваться';
      if (!result.registered) {
        // Незарегистрированному: «Сохранить и зарегистрироваться» или «Вернуться на главную» (там код комнаты и каталог)
        save.className = 'btn-main';
        $('#perks7').hidden = $('#done7').hidden = false;
        again.hidden = true;
        $('#home').className = 'btn-ghost';
      }
      $('#profile-avatar').innerHTML = ui.avatar(people.get(result.me));
      if (parent.KMRound?.organizer) { again.hidden = false; again.onclick = replay; again.removeAttribute('href'); }
      else nextRoom(round.nextRoom);
    }
    $('#segs').innerHTML = shown.map(() => '<i></i>').join('');
    show();
    if (data.winner && Date.now() - Date.parse(data.finishedAt) < 10000) ui.fanfare();
  }
  // Телефон: новую комнату создаёт организатор, код приходит событием NextRoom.
  function nextRoom(code) {
    const again = $('#again'), note = $('#again-note');
    if (code) {
      again.href = '/j/' + encodeURIComponent(code);
      again.onclick = null;
      note.hidden = true;
      return;
    }
    again.removeAttribute('href');
    again.onclick = () => {
      note.textContent = 'Новую комнату запускает организатор с ноутбука — как только он нажмёт «Сыграть ещё раз», кнопка поведёт в неё.';
      note.hidden = false;
    };
  }
  window.KMScreen = { update: render, event(name, value) { if (name === 'NextRoom') nextRoom(value); } };
})();
