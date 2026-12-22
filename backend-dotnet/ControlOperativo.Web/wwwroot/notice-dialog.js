// Abre como ventana emergente el aviso de éxito o error que la página trae al cargar.
(() => {
  const dialog = document.querySelector('[data-notice-dialog]');
  if (!dialog || typeof dialog.showModal !== 'function') return;
  dialog.addEventListener('close', () => {
    const target = dialog.dataset.noticeFocus;
    if (target) document.querySelector(target)?.focus();
  });
  dialog.showModal();
})();
