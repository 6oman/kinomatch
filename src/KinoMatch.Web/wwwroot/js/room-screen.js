(() => {
  const iframe = document.createElement('iframe');
  iframe.className = 'room-screen';
  iframe.style.cssText = 'position:fixed;inset:0;width:100%;height:100%;border:0;z-index:10;background:#fff9ed';
  iframe.hidden = true;
  document.body.append(iframe);
  const screens = { swipe: 'Свайпы', projector: 'Проектор' };
  let current, data, ready = false;
  window.KMRound = {
    connect(conn) { this.connection = conn; },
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
      document.querySelector(current === 'projector' ? '#wall' : 'body > main')?.setAttribute('inert', '');
    },
    refresh() { if (ready) iframe.contentWindow.KMScreen?.reconnect?.(); },
    event(name, value) { if (ready) iframe.contentWindow.KMScreen?.event?.(name, value); }
  };
  iframe.addEventListener('load', () => {
    if (!iframe.contentWindow.KMScreen) return;
    ready = true;
    iframe.contentWindow.KMScreen.update(data);
  });
})();
