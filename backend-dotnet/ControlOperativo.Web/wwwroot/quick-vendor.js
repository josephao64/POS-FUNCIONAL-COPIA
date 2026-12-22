(() => {
  const dialogs = document.querySelectorAll('[data-quick-vendor-dialog]');
  for (const dialog of dialogs) {
    const content = dialog.querySelector('[data-vendor-form-content]');
    const form = dialog.querySelector('[data-quick-vendor-form]');
    let opener = null;

    const close = () => {
      if (dialog.open) dialog.close();
      opener?.focus();
    };

    document.querySelectorAll('[data-quick-vendor-open]').forEach((button) => {
      button.addEventListener('click', async (event) => {
        event.preventDefault();
        opener = button;
        const url = button.dataset.modalUrl;
        if (!url) return;
        const requestUrl = new URL(url, window.location.href);
        const currentBranch = button.closest('form')?.querySelector('[name="SucursalId"]')?.value;
        if (currentBranch) requestUrl.searchParams.set('sucursalId', currentBranch);

        button.setAttribute('aria-busy', 'true');
        try {
          const response = await fetch(requestUrl, { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
          if (!response.ok) throw new Error('No se pudo abrir el formulario. Intenta de nuevo.');
          content.innerHTML = await response.text();
          dialog.showModal();
          content.querySelector('[name="Nombre"]')?.focus();
        } catch {
          window.location.assign(button.href);
        } finally {
          button.removeAttribute('aria-busy');
        }
      });
    });

    dialog.addEventListener('click', (event) => {
      if (event.target === dialog || event.target.closest('[data-vendor-close]')) close();
      else if (event.target.closest('[data-vendor-cancel]')) {
        event.preventDefault();
        close();
      }
    });

    form.addEventListener('submit', async (event) => {
      event.preventDefault();
      const submit = form.querySelector('[type="submit"]');
      const errors = form.querySelector('[data-vendor-errors]');
      submit.disabled = true;
      submit.setAttribute('aria-busy', 'true');
      errors.hidden = true;
      errors.replaceChildren();

      try {
        const response = await fetch(form.action, {
          method: 'POST',
          body: new FormData(form),
          headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'application/json' }
        });
        const data = await response.json();
        if (!response.ok) {
          const details = Object.values(data.errors || {}).flat().join(' ');
          errors.textContent = details || data.title || 'No se pudo guardar el proveedor.';
          errors.hidden = false;
          return;
        }

        const supplierSelect = document.getElementById('ProveedorId');
        if (supplierSelect) {
          const option = document.createElement('option');
          option.value = data.id;
          option.textContent = `${data.nombre} · ${data.diasCredito} días crédito · Datos pendientes`;
          option.selected = true;
          supplierSelect.add(option);
          supplierSelect.dispatchEvent(new Event('change', { bubbles: true }));
        }

        const notice = document.querySelector('[data-quick-vendor-success]');
        if (notice) {
          notice.textContent = `Proveedor ${data.nombre} guardado. Sus datos comerciales quedan pendientes.`;
          notice.hidden = false;
        }
        dialog.close();
        opener?.focus();
      } catch {
        errors.textContent = 'No se pudo conectar. Revisa tu conexión e inténtalo de nuevo.';
        errors.hidden = false;
      } finally {
        submit.disabled = false;
        submit.removeAttribute('aria-busy');
      }
    });
  }
})();
