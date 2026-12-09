(() => {
  const { id, signedIn } = window.KM, api = window.KMCatalog;
  const want = document.getElementById('want'), seen = document.getElementById('seen'), note = document.getElementById('sp');
  const buttons = [...document.querySelectorAll('#ten button')];
  let status = window.KM.status, busy = false;
  function paint() {
    want.setAttribute('aria-pressed', status.saved);
    want.textContent = (status.saved ? '♥' : '♡') + ' Хочу посмотреть';
    seen.checked = status.watched;
    buttons.forEach((button) => {
      button.classList.toggle('on', Number(button.dataset.value) <= status.score);
      button.classList.toggle('top', Number(button.dataset.value) === status.score);
      button.setAttribute('aria-pressed', Number(button.dataset.value) === status.score);
    });
    note.textContent = status.score ? `Твоя оценка ${status.score} из 10 — сохранено` : 'Оценка сохранится в разделе «Смотрел»';
  }
  async function save(values, success) {
    if (!signedIn) { api.signIn(); return; }
    if (busy) { paint(); return; }
    busy = true;
    try {
      const updated = await api.save(id, values);
      if (!updated) return;
      status = updated;
      api.toast(success);
    } catch (error) { api.toast(error.message); }
    finally { busy = false; paint(); }
  }
  want.onclick = () => save({ want: !status.saved }, status.saved ? 'Убрано из списка' : 'Добавлено в «Хочу посмотреть»');
  seen.onchange = () => {
    const watched = seen.checked;
    save({ watched }, watched ? 'Отмечено в «Смотрел»' : 'Отметка снята');
  };
  buttons.forEach((button) => { button.onclick = () => save({ score: Number(button.dataset.value) }, 'Оценка сохранена'); });
  paint();
})();
