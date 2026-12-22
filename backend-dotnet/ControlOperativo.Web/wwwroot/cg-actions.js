(() => {
  const dialog = document.querySelector('[data-cg-action-dialog]');
  if (!dialog) return;

  const frame = dialog.querySelector('[data-cg-action-frame]');
  const loading = dialog.querySelector('[data-cg-action-loading]');
  const title = dialog.querySelector('#cg-action-title');
  let opener = null;

  const savedMessage = sessionStorage.getItem('cg-modal-success');
  if (savedMessage) {
    const notice = document.querySelector('[data-quick-vendor-success]');
    if (notice) {
      notice.textContent = savedMessage;
      notice.hidden = false;
    }
    sessionStorage.removeItem('cg-modal-success');
  }

  const close = () => {
    if (dialog.open) dialog.close();
    opener?.focus();
  };
  const completeModal = (message) => {
    sessionStorage.setItem('cg-modal-success', message || 'Registro guardado.');
    close();
    window.location.reload();
  };

  document.querySelectorAll('[data-cg-modal-open]').forEach((link) => {
    link.addEventListener('click', (event) => {
      if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      event.preventDefault();
      opener = link;
      title.textContent = link.dataset.modalTitle || 'Formulario';
      frame.title = title.textContent;
      loading.lastElementChild.textContent = 'Cargando formulario…';
      loading.hidden = false;
      dialog.showModal();
      frame.src = link.href;
    });
  });

  frame.addEventListener('load', () => {
    try {
      const doc = frame.contentDocument;
      if (!doc || frame.contentWindow.location.href === 'about:blank') return;
      if (!doc.getElementById('cg-modal-frame-style')) {
        const style = doc.createElement('style');
        style.id = 'cg-modal-frame-style';
        style.textContent = `
          html,body{min-width:0!important;width:100%!important;min-height:100%!important;margin:0!important;background:#fff!important}
          body{overflow:auto!important}
          .sidebar,.userbar,.mobile-trigger,.backdrop,#sidebar-backdrop,#open-sidebar{display:none!important}
          .admin-container{display:block!important;min-height:0!important;width:100%!important}
          .admin-content{display:block!important;width:100%!important;max-width:none!important;margin:0!important;padding:14px!important;overflow:visible!important}
          .branch-page,.report-page,.admin-module-form{max-width:none!important;margin:0!important;padding:4px!important}
          .back-link{display:none!important}
        `;
        doc.head.append(style);
      }
      const success = [...doc.querySelectorAll('.success-banner')]
        .find((banner) => !banner.hidden && banner.textContent.trim());
      if (success) {
        completeModal(success.textContent.trim());
        return;
      }
      loading.hidden = true;
    } catch {
      loading.lastElementChild.textContent = 'No se pudo cargar esta sección.';
    }
  });

  dialog.addEventListener('click', (event) => {
    if (event.target === dialog || event.target.closest('[data-cg-action-close]')) close();
  });
  dialog.addEventListener('cancel', close);

  dialog.querySelector('[data-cg-action-close]').addEventListener('click', close);
})();
