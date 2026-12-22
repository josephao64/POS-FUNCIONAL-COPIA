(() => {
  const dialog = document.getElementById('product-editor-dialog');
  if (!dialog) return;
  const content = document.getElementById('product-modal-content');
  const status = dialog.querySelector('.product-dialog-status');
  const discard = document.getElementById('product-discard-dialog');
  const headers = { 'X-Product-Modal': 'true' };
  let opener, pending, dispose, dirty = false, saving = false;

  const notice = (message, error = false) => {
    status.hidden = !message;
    status.textContent = message;
    status.classList.toggle('is-error', error);
    status.setAttribute('role', error ? 'alert' : 'status');
  };
  const close = () => {
    if (saving) return;
    if (dirty) { discard.showModal(); return; }
    dialog.close();
  };
  dialog.addEventListener('close', () => {
    pending?.abort();
    dispose?.();
    content.replaceChildren();
    document.documentElement.classList.remove('product-modal-open');
    opener?.focus();
  });
  dialog.addEventListener('cancel', event => { event.preventDefault(); close(); });
  dialog.querySelector('[data-product-close]').addEventListener('click', close);
  discard.querySelector('[data-product-keep]').addEventListener('click', () => discard.close());
  discard.querySelector('[data-product-discard]').addEventListener('click', () => {
    dirty = false; discard.close(); dialog.close();
  });
  window.addEventListener('beforeunload', event => {
    if (dialog.open && dirty) { event.preventDefault(); event.returnValue = ''; }
  });

  document.addEventListener('click', async event => {
    const trigger = event.target.closest('[data-product-open]');
    if (!trigger) return;
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    opener = trigger;
    dirty = false;
    content.replaceChildren();
    notice('Cargando formulario…');
    document.getElementById('product-dialog-title').textContent = trigger.closest('tbody') ? 'Editar producto' : 'Crear producto';
    document.documentElement.classList.add('product-modal-open');
    dialog.showModal();
    pending = new AbortController();
    try {
      const response = await fetch(trigger.href, { headers, signal: pending.signal });
      if (response.redirected) throw new Error('Tu sesión cambió. Vuelve a iniciar sesión para continuar.');
      if (!response.ok) throw new Error('No se pudo cargar el formulario. Cierra e inténtalo de nuevo.');
      const html = await response.text();
      if (!dialog.open) return;
      content.innerHTML = html;
      const form = content.querySelector('#product-editor-form');
      if (!form) throw new Error('No se pudo cargar el formulario. Cierra e inténtalo de nuevo.');
      form.noValidate = true;
      dispose = window.initProductEditor(content);
      form.addEventListener('input', () => { dirty = true; });
      form.addEventListener('change', () => { dirty = true; });
      content.querySelector('[data-product-cancel]').addEventListener('click', event => { event.preventDefault(); close(); });
      form.addEventListener('submit', submit);
      notice('');
      form.querySelector('[name="Nombre"]').focus();
    } catch (error) {
      if (error.name !== 'AbortError') notice(error.message, true);
    }
  });

  async function submit(event) {
    event.preventDefault();
    if (saving) return;
    const form = event.currentTarget;
    const button = form.querySelector('[type="submit"]');
    const summary = form.querySelector('.product-form-errors');
    const original = button.textContent;
    const originalMinWidth = button.style.minWidth;
    button.style.minWidth = `${button.getBoundingClientRect().width}px`;
    const data = new FormData(form);
    form.querySelectorAll('[aria-invalid]').forEach(el => el.removeAttribute('aria-invalid'));
    form.querySelectorAll('[data-valmsg-for]').forEach(el => { el.textContent = ''; });
    summary.replaceChildren();
    summary.classList.remove('validation-summary-errors');
    summary.classList.add('validation-summary-valid');
    saving = true;
    button.disabled = true;
    button.setAttribute('aria-busy', 'true');
    form.setAttribute('aria-busy', 'true');
    dialog.querySelector('[data-product-close]').disabled = true;
    button.textContent = 'Guardando…';
    notice('Guardando producto…');
    try {
      const response = await fetch(form.action, { method: 'POST', body: data, headers: { ...headers, Accept: 'application/json' } });
      if (response.redirected) throw new Error('La sesión terminó. Conservamos los datos en este formulario; inicia sesión en otra pestaña y vuelve a guardar.');
      if (response.status === 422) {
        const body = await response.json();
        const list = document.createElement('ul');
        for (const [key, messages] of Object.entries(body.errors || {})) {
          for (const message of messages) {
            const item = document.createElement('li'); item.textContent = message; list.append(item);
          }
          const field = form.elements.namedItem(key);
          if (field instanceof HTMLElement) field.setAttribute('aria-invalid', 'true');
          const hint = Array.from(form.querySelectorAll('[data-valmsg-for]')).find(el => el.dataset.valmsgFor === key);
          if (hint) { hint.textContent = messages.join(' '); if (field instanceof HTMLElement) { hint.id = `product-error-${key.replace(/\W/g, '-')}`; field.setAttribute('aria-describedby', hint.id); } }
        }
        summary.append(list);
        summary.classList.remove('validation-summary-valid');
        summary.classList.add('validation-summary-errors');
        notice('Revisa los campos indicados. Tus datos se conservaron.', true);
        summary.focus();
        return;
      }
      if (!response.ok || !(await response.json()).ok) throw new Error('No se pudo confirmar el guardado. Tus datos siguen en el formulario; revisa tu conexión antes de intentarlo de nuevo.');
      dirty = false;
      window.location.reload();
    } catch (error) {
      notice(error.message || 'No se pudo conectar con el servidor. Tus datos se conservaron.', true);
    } finally {
      saving = false;
      button.disabled = false;
      button.removeAttribute('aria-busy');
      form.removeAttribute('aria-busy');
      button.textContent = original;
      button.style.minWidth = originalMinWidth;
      dialog.querySelector('[data-product-close]').disabled = false;
    }
  }
})();
