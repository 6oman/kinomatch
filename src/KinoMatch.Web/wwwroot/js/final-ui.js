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
