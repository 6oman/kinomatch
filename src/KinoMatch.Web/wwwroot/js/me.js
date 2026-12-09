(() => {
  const api = window.KMCatalog, links = [...document.querySelectorAll('.menu a[href^="#"]')];
  const observer = new IntersectionObserver((entries) => entries.forEach((entry) => {
    if (entry.isIntersecting) links.forEach((link) => link.classList.toggle('on', link.hash === '#' + entry.target.id));
  }), { rootMargin: '-28% 0px -58% 0px' });
  document.querySelectorAll('main section').forEach((section) => observer.observe(section));
  document.querySelectorAll('.rm').forEach((button) => {
    button.onclick = async () => {
      const card = button.closest('[data-movie]');
      button.disabled = true;
      try {
        if (!await api.save(card.dataset.movie, { want: false })) return;
        card.remove();
        const count = document.querySelectorAll('#want [data-movie]').length;
        document.querySelectorAll('[data-want-count]').forEach((countEl) => { countEl.textContent = count; });
        document.getElementById('want-empty').hidden = count > 0;
        api.toast('Убрано из списка');
      } catch (error) { api.toast(error.message); }
      finally { button.disabled = false; }
    };
  });

  const svg = document.getElementById('taste-radar'), entries = window.KMTaste;
  if (!svg) return;
  if (entries.length < 3) {
    svg.style.display = 'none';
    document.getElementById('taste-bars').innerHTML = entries.map(({ genre, liked, rated }) =>
      `<label>${api.escape(genre)} <meter min="0" max="${rated}" value="${liked}">${liked} из ${rated}</meter></label>`).join('') || '<p>Жанры появятся после оценок.</p>';
    return;
  }
  const point = (r, i) => {
    const angle = -Math.PI / 2 + i * 2 * Math.PI / entries.length;
    return [130 + 88 * r * Math.cos(angle), 122 + 88 * r * Math.sin(angle)];
  };
  const path = (values) => values.map((value, i) => point(value, i).join(',')).join(' ');
  svg.innerHTML = [1, .66, .33].map((r) =>
    `<polygon points="${path(entries.map(() => r))}" fill="none" stroke="#26221D" stroke-opacity=".25" stroke-width="1.5"/>`).join('') +
    `<polygon points="${path(entries.map(({ liked, rated }) => liked / rated))}" fill="#E8412C" fill-opacity=".8" stroke="#26221D" stroke-width="2.5" stroke-linejoin="round"/>` +
    entries.map(({ genre }, i) => {
      const [x, y] = point(1.22, i);
      return `<text x="${x}" y="${y}" text-anchor="middle" font-family="Onest" font-weight="600" font-size="12">${api.escape(genre)}</text>`;
    }).join('');
})();
