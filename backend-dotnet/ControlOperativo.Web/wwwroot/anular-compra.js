(() => {
  const dialog = document.querySelector('[data-void-purchase-dialog]');
  if (!dialog) return;

  const form = dialog.querySelector('[data-void-purchase-form]');
  const returnUrlInput = dialog.querySelector('[data-void-return-url]');
  const providerEl = dialog.querySelector('[data-void-provider]');
  const docEl = dialog.querySelector('[data-void-doc]');
  const dateEl = dialog.querySelector('[data-void-date]');
  const totalEl = dialog.querySelector('[data-void-total]');
  const reasonEl = dialog.querySelector('[data-void-reason]');
  const countEl = dialog.querySelector('[data-void-count]');
  const confirmEl = dialog.querySelector('[data-void-confirm]');
  const errorEl = dialog.querySelector('[data-void-error]');
  const submitBtn = dialog.querySelector('[data-void-submit]');
  let opener = null;
  let submitting = false;

  const updateCount = () => {
    if (countEl && reasonEl) countEl.textContent = `${reasonEl.value.length} / 300`;
  };

  const showError = (msg) => {
    if (!errorEl) return;
    errorEl.textContent = msg;
    errorEl.hidden = !msg;
  };

  const close = () => {
    if (submitting) return;
    if (dialog.open) dialog.close();
    opener?.focus();
  };

  document.addEventListener('click', (event) => {
    const trigger = event.target.closest('[data-void-purchase-open]');
    if (!trigger) return;
    event.preventDefault();
    opener = trigger;
    submitting = false;
    const id = trigger.dataset.purchaseId || '';
    if (!id) return;
    form.action = `/compras/${encodeURIComponent(id)}/anular`;
    if (returnUrlInput) returnUrlInput.value = trigger.dataset.returnUrl || (window.location.pathname + window.location.search);
    if (providerEl) providerEl.textContent = trigger.dataset.purchaseProvider || '—';
    if (docEl) docEl.textContent = trigger.dataset.purchaseDoc || 'Sin referencia';
    if (dateEl) dateEl.textContent = trigger.dataset.purchaseDate || '—';
    if (totalEl) totalEl.textContent = trigger.dataset.purchaseTotal || 'Q 0.00';
    if (reasonEl) reasonEl.value = '';
    if (confirmEl) confirmEl.checked = false;
    if (submitBtn) {
      submitBtn.disabled = false;
      submitBtn.removeAttribute('aria-busy');
      submitBtn.textContent = 'Confirmar anulación';
    }
    showError('');
    updateCount();
    dialog.showModal();
    reasonEl?.focus();
  });

  reasonEl?.addEventListener('input', () => {
    updateCount();
    if (errorEl && !errorEl.hidden) showError('');
  });

  confirmEl?.addEventListener('change', () => {
    if (errorEl && !errorEl.hidden) showError('');
  });

  form?.addEventListener('submit', (event) => {
    if (submitting) {
      event.preventDefault();
      return;
    }
    const reason = (reasonEl?.value || '').trim();
    if (reason.length < 3) {
      event.preventDefault();
      showError('Escribe un motivo de anulación obligatorio (mínimo 3 caracteres).');
      reasonEl?.focus();
      return;
    }
    if (confirmEl && !confirmEl.checked) {
      event.preventDefault();
      showError('Marca la casilla de confirmación antes de anular la compra.');
      confirmEl.focus();
      return;
    }
    submitting = true;
    if (submitBtn) {
      submitBtn.disabled = true;
      submitBtn.setAttribute('aria-busy', 'true');
      submitBtn.textContent = 'Anulando…';
    }
  });

  dialog.addEventListener('click', (event) => {
    if (event.target === dialog || event.target.closest('[data-void-purchase-close]')) close();
  });
  dialog.addEventListener('cancel', (event) => {
    if (submitting) event.preventDefault();
  });
})();
