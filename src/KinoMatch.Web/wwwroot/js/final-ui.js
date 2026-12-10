(() => {
  const esc = parent.kmEsc || ((str) => String(str));
  const color = (value) => value?.startsWith('#') ? value : `var(--${value || 'paper'})`;
  window.KMFinalUi = {
    esc, color,
    poster(movie, className = 'pp') {
      return `<div class="${className}" style="background:${color(movie.color)}">${movie.poster ?
        `<img src="${esc(movie.poster)}" alt="">` : `<span class="poster-fallback">${esc(movie.title)}</span>`}</div>`;
    },
    avatar(player) {
      return player ? `<div class="av" title="${esc(player.nick)}" style="background:${color(player.color)}"><img src="/avatars/${esc(player.avatar)}.svg" alt="${esc(player.nick)}"></div>` : '';
    },
    // Тап/клик по краю зоны (share — доля ширины) листает как в сторис; стрелки ←/→ тоже.
    // Не срабатывает на кнопках/ссылках и после свайпа или прокрутки (сдвиг больше 10 px).
    edgeNav(zone, share, step) {
      const interactive = 'a,button,input,select,textarea,label,summary,[role=button],[role=tab],.no-edge';
      let down;
      const side = (event) => {
        const box = zone.getBoundingClientRect(), x = (event.clientX - box.left) / box.width;
        return x < share ? -1 : x > 1 - share ? 1 : 0;
      };
      zone.addEventListener('pointerdown', (event) => { down = [event.clientX, event.clientY, event.target.closest(interactive)]; });
      zone.addEventListener('click', (event) => {
        if (!down || down[2] || event.target.closest(interactive) || Math.hypot(event.clientX - down[0], event.clientY - down[1]) > 10) return;
        const delta = side(event);
        if (delta) step(delta);
      });
      zone.addEventListener('mousemove', (event) => {
        zone.dataset.hint = event.target.closest(interactive) ? '' : ({ '-1': 'l', 1: 'r' })[side(event)] || '';
      });
      zone.addEventListener('mouseleave', () => { zone.dataset.hint = ''; });
      document.addEventListener('keydown', (event) => {
        if (event.key === 'ArrowLeft') step(-1);
        if (event.key === 'ArrowRight') step(1);
      });
      focus();
    },
    clock(seconds) { return Math.floor(seconds / 60) + ':' + String(seconds % 60).padStart(2, '0'); },
    format(value) { return value.toLocaleString('ru-RU', { maximumFractionDigits: 1 }); },
    fanfare() {
      navigator.vibrate?.([30, 45, 50, 45, 70]);
      if (localStorage.getItem('km-muted') === '1') return;
      if (!window.AudioContext) return;
      parent.KMRound.audio ||= new AudioContext();
      const audio = parent.KMRound.audio;
      audio.resume().catch(() => {});
      if (audio.state !== 'running') return;
      [440, 554, 660].forEach((frequency, index) => {
        const osc = audio.createOscillator(), gain = audio.createGain(), start = audio.currentTime + index * .12;
        osc.frequency.value = frequency;
        gain.gain.setValueAtTime(.055, start);
        gain.gain.exponentialRampToValueAtTime(.001, start + .20);
        osc.connect(gain); gain.connect(audio.destination); osc.start(start); osc.stop(start + .22);
      });
    }
  };
})();
