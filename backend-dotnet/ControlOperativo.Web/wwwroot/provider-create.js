(() => {
  const dialog = document.querySelector('[data-provider-create-dialog]');
  if (!dialog) return;

  const content = dialog.querySelector('[data-provider-create-content]');
  let opener = null;

  function syncValidationSummary(root) {
    root.querySelectorAll('[data-valmsg-summary]').forEach((summary) => {
      const messages = [...summary.querySelectorAll('li')]
        .filter((item) => item.style.display !== 'none')
        .map((item) => item.textContent.trim())
        .filter(Boolean);
      const hasMessage = messages.length > 0 || summary.textContent.trim().length > 0;
      summary.hidden = !hasMessage;
      summary.classList.toggle('validation-summary-valid', !hasMessage);
      summary.classList.toggle('validation-summary-errors', hasMessage);
    });
  }

  function showError(message) {
    const summary = content.querySelector('[data-valmsg-summary]');
    if (!summary) return;
    const text = message?.trim() ?? '';
    summary.textContent = text;
    summary.hidden = !text;
    summary.classList.toggle('validation-summary-valid', !text);
    summary.classList.toggle('validation-summary-errors', Boolean(text));
  }

  const close = () => {
    if (dialog.open) dialog.close();
    opener?.focus();
  };

  document.querySelectorAll('[data-provider-create-open]').forEach((button) => {
    button.addEventListener('click', async () => {
      opener = button;
      button.setAttribute('aria-busy', 'true');
      try {
        const response = await fetch(button.dataset.modalUrl, {
          headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'text/html' }
        });
        if (!response.ok) throw new Error('No se pudo abrir el formulario.');
        content.innerHTML = await response.text();
        syncValidationSummary(content);
        dialog.showModal();
        content.querySelector('[name="vendor_entry_a7"]')?.focus();
      } catch {
        window.location.assign(button.dataset.fallbackUrl);
      } finally {
        button.removeAttribute('aria-busy');
      }
    });
  });

  dialog.addEventListener('click', (event) => {
    if (event.target === dialog || event.target.closest('[data-provider-create-close]')) close();
  });
  dialog.addEventListener('close', () => opener?.focus());

  dialog.addEventListener('submit', async (event) => {
    const form = event.target.closest('[data-provider-create-form]');
    if (!form) return;
    event.preventDefault();
    const autofilled = [...form.querySelectorAll(':is(input, textarea):is(:autofill, :-webkit-autofill)')];
    if (autofilled.length) {
      autofilled.forEach((field) => { field.value = ''; });
      showError('Ingresa manualmente los campos que el navegador completó.');
      autofilled[0].focus();
      return;
    }
    const submit = form.querySelector('[type="submit"]');
    submit.disabled = true;
    submit.setAttribute('aria-busy', 'true');
    try {
      const response = await fetch(form.action, {
        method: 'POST',
        body: new FormData(form),
        headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'application/json, text/html' }
      });
      if (response.ok && response.headers.get('content-type')?.includes('application/json')) {
        close();
        window.location.reload();
        return;
      }
      if (response.status === 422) {
        content.innerHTML = await response.text();
        syncValidationSummary(content);
        content.querySelector('[name="vendor_entry_a7"]')?.focus();
        content.querySelector('[aria-invalid="true"]')?.focus();
        return;
      }
      throw new Error('No se pudo guardar el proveedor.');
    } catch {
      showError('No se pudo guardar. Revisa la conexión e inténtalo de nuevo.');
    } finally {
      const currentSubmit = content.querySelector('[data-provider-create-form] [type="submit"]');
      if (currentSubmit) {
        currentSubmit.disabled = false;
        currentSubmit.removeAttribute('aria-busy');
      }
    }
  });
})();
