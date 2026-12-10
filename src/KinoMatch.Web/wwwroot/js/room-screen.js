(() => {
  const iframe = document.createElement('iframe');
  iframe.className = 'room-screen';
  iframe.style.cssText = 'position:fixed;inset:0;width:100%;height:100%;border:0;z-index:10;background:#fff9ed';
  iframe.hidden = true;
  document.body.append(iframe);
  const screens = { swipe: 'Свайпы', projector: 'Проектор', bet: 'Ставка', vote: 'Голосование', final: 'Финал', results: 'Итоги вечера', 'results-host': 'Итоги вечера' };
  let current, data, ready = false, isHost, knownPhase, loadingFinal = false, queued = false, roulette, resultsNow = false;
  const phases = ['Lobby', 'Swiping', 'Betting', 'Voting', 'Finished'];
  window.KMRound = {
    connect(conn, host) {
      this.connection = conn;
      isHost = host;
      if (phases.indexOf(knownPhase) > 1) this.syncFinal();
      setInterval(() => {
        if (phases.indexOf(knownPhase) > 1 && knownPhase !== 'Finished') this.syncFinal();
        if (knownPhase === 'Swiping' && Date.parse(data?.endsAt) < Date.now()) this.syncFinal();
      }, 1800);
    },
    phase(status) {
      if (phases.indexOf(status) >= phases.indexOf(knownPhase)) knownPhase = status;
      if (phases.indexOf(knownPhase) > 1) this.syncFinal();
    },
    async syncFinal() {
      if (!this.connection) return;
      if (loadingFinal) { queued = true; return; }
      loadingFinal = true;
      try {
        const final = await this.invoke('FinalState');
        if (!final || phases.indexOf(final.phase) < phases.indexOf(knownPhase)) return;
        knownPhase = final.phase;
        if (isHost && final.phase !== 'Finished') this.show('final', final);
        else if (final.phase === 'Betting') this.show('bet', final);
        else if (final.phase === 'Voting') this.show('vote', final);
        else {
          // Телефоны ждут конца рулетки; проектор ещё 6 с держит «Решено», потом сам открывает итоги.
          const left = Date.parse(final.finishedAt) + (final.outcome === 'roulette' ? 6200 : 0) + (isHost ? 6000 : 0) - Date.now();
          if (left > 400 && !resultsNow) {
            this.show('final', final);
            clearTimeout(roulette);
            roulette = setTimeout(() => this.show(isHost ? 'results-host' : 'results', final), left);
          } else this.show(isHost ? 'results-host' : 'results', final);
        }
      } catch {
        // Следующее подключение или таймер восстановят состояние.
      } finally {
        loadingFinal = false;
        if (queued) { queued = false; this.syncFinal(); }
      }
    },
    invoke(method, ...args) {
      if (this.connection?.state !== 'Connected') return Promise.reject(new Error('Нет соединения'));
      return this.connection.invoke(method, ...args);
    },
    show(screen, next) {
      data = next;
      if (current === screen) {
        if (ready) iframe.contentWindow.KMScreen?.update(data);
        return;
      }
      current = screen;
      ready = false;
      iframe.title = screens[screen] || screen;
      iframe.src = '/screens/' + screen + '.html';
      iframe.hidden = false;
      document.querySelector(isHost || current === 'projector' ? '#wall' : 'body > main')?.setAttribute('inert', '');
    },
    showResults() {
      resultsNow = true;
      clearTimeout(roulette);
      if (data?.phase === 'Finished') this.show(isHost ? 'results-host' : 'results', data);
    },
    nextRoom: null,
    refresh() { if (ready) iframe.contentWindow.KMScreen?.reconnect?.(); },
    event(name, value) { if (ready) iframe.contentWindow.KMScreen?.event?.(name, value); }
  };
  iframe.addEventListener('load', () => {
    if (!iframe.contentWindow.KMScreen) return;
    ready = true;
    iframe.contentWindow.KMScreen.update(data);
  });
})();
