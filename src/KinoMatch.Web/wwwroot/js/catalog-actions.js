(() => {
  const escape = (value) => String(value).replace(/[&<>"']/g, (char) =>
    ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]);
  let timer;
  window.KMCatalog = {
    escape,
    signIn() {
      location.href = '/auth?m=login&returnUrl=' + encodeURIComponent(location.pathname + location.search + location.hash);
    },
    toast(message) {
      const toast = document.getElementById('toast');
      if (!toast) return;
      toast.textContent = message;
      toast.classList.add('on');
      clearTimeout(timer);
      timer = setTimeout(() => toast.classList.remove('on'), 1800);
    },
    async save(movieId, values) {
      const token = document.querySelector('#action-token input[name="__RequestVerificationToken"]').value;
      const body = new URLSearchParams({ __RequestVerificationToken: token, movieId, ...values });
      const response = await fetch('/catalog?handler=Save', { method: 'POST', body });
      if (response.status === 401) { this.signIn(); return null; }
      if (!response.ok) throw new Error('Изменение не сохранено');
      return (await response.json()).status;
    }
  };
})();
