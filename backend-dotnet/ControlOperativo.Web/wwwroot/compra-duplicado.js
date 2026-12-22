(() => {
  const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  function computeFormTotal(form) {
    let total = 0;
    form.querySelectorAll('#purchase-lines .purchase-line').forEach((row) => {
      let q = Number(row.querySelector('.line-quantity, [name$=".Cantidad"]')?.value || 0);
      const real = row.querySelector('.line-real-content');
      if (real && row.querySelector('.line-presentation')?.selectedOptions[0]?.dataset.variable === '1') {
        const partes = real.value.split(';').map(s => Number(s.trim()));
        q = partes.every(n => n > 0) && (partes.length === 1 || partes.length === q)
          ? Math.round(partes.reduce((a, b) => a + b, 0) * 1000) / 1000 : 0;
      }
      const p = Number(row.querySelector('.line-price, [name$=".PrecioUnitario"]')?.value || 0);
      if (Number.isFinite(q) && Number.isFinite(p) && q > 0 && p >= 0) {
        total += Math.round(q * p * 100) / 100;
      }
    });
    return Math.round(total * 100) / 100;
  }

  function wireForm(form) {
    if (!form || form.dataset.dupGuardWired === 'true') return;
    if (form.dataset.bodegaPurchaseForm === 'true') return;
    form.dataset.dupGuardWired = 'true';

    const checkUrl = form.dataset.dupCheckUrl || '';
    const confirmInput = form.querySelector('[name="ConfirmarDuplicado"]');
    const submitBtn = form.querySelector('button[type="submit"]');
    const defaultSubmitLabel = submitBtn?.textContent?.trim() || 'Guardar compra';
    const dialog = document.querySelector('[data-dup-purchase-dialog]');
    const listEl = dialog?.querySelector('[data-dup-purchase-list]');
    const summaryEl = dialog?.querySelector('[data-dup-purchase-summary]');
    const proceedBtn = dialog?.querySelector('[data-dup-purchase-proceed]');

    let inFlight = false;
    let checking = false;

    const lockButton = (label) => {
      if (!submitBtn) return;
      submitBtn.disabled = true;
      submitBtn.setAttribute('aria-busy', 'true');
      submitBtn.textContent = label;
    };

    const unlockButton = () => {
      if (!submitBtn) return;
      submitBtn.disabled = false;
      submitBtn.removeAttribute('aria-busy');
      submitBtn.textContent = defaultSubmitLabel;
    };

    // Reset duplicate confirmation whenever key identifying fields change
    form.addEventListener('input', (event) => {
      if (!confirmInput || confirmInput.value !== 'true') return;
      if (event.target.matches('[name="SucursalId"],[name="ProveedorId"],[name="ProveedorNombre"],[name="Fecha"],.line-quantity,.line-price,.line-presentation,.line-real-content,[name$=".Cantidad"],[name$=".PrecioUnitario"]')) {
        confirmInput.value = 'false';
      }
    });
    form.addEventListener('change', (event) => {
      if (!confirmInput || confirmInput.value !== 'true') return;
      if (event.target.matches('[name="SucursalId"],[name="ProveedorId"],[name="Fecha"],.product-choice')) {
        confirmInput.value = 'false';
      }
    });

    // Server-rendered inline duplicate confirmation button
    document.addEventListener('click', (event) => {
      const btn = event.target.closest('[data-confirm-dup-submit]');
      if (!btn || !form.contains(btn)) return;
      event.preventDefault();
      if (inFlight) return;
      if (confirmInput) confirmInput.value = 'true';
      inFlight = true;
      lockButton('Guardando…');
      form.submit();
    });

    if (proceedBtn && dialog) {
      proceedBtn.addEventListener('click', () => {
        if (inFlight) return;
        if (confirmInput) confirmInput.value = 'true';
        if (dialog.open) dialog.close();
        inFlight = true;
        lockButton('Guardando…');
        form.submit();
      });
      dialog.addEventListener('click', (event) => {
        if (event.target === dialog || event.target.closest('[data-dup-purchase-cancel]')) {
          if (dialog.open) dialog.close();
          unlockButton();
        }
      });
      dialog.addEventListener('cancel', () => unlockButton());
    }

    form.addEventListener('submit', async (event) => {
      if (inFlight || checking) {
        event.preventDefault();
        return;
      }
      if (form.checkValidity && !form.checkValidity()) return;

      const editId = (form.querySelector('[name="EditId"]')?.value || '').trim();
      const alreadyConfirmed = confirmInput && confirmInput.value === 'true';
      const total = computeFormTotal(form);

      if (!checkUrl || alreadyConfirmed || editId || total <= 0 || !dialog) {
        inFlight = true;
        lockButton('Guardando…');
        return;
      }

      event.preventDefault();
      checking = true;
      lockButton('Verificando…');

      try {
        const params = new URLSearchParams();
        const branch = form.querySelector('[name="SucursalId"]')?.value || '';
        const providerId = form.querySelector('[name="ProveedorId"]')?.value || '';
        const providerName = form.querySelector('[name="ProveedorNombre"]')?.value || '';
        const fecha = form.querySelector('[name="Fecha"]')?.value || '';
        if (branch) params.set('sucursalId', branch);
        if (providerId) params.set('proveedorId', providerId);
        if (providerName) params.set('proveedorNombre', providerName);
        if (fecha) params.set('fecha', fecha);
        params.set('total', total.toFixed(2));

        const res = await fetch(`${checkUrl}?${params.toString()}`, {
          credentials: 'same-origin',
          headers: { Accept: 'application/json' },
          cache: 'no-store'
        });

        if (res.ok) {
          const payload = await res.json();
          const dups = Array.isArray(payload?.duplicados) ? payload.duplicados : [];
          if (dups.length > 0) {
            checking = false;
            unlockButton();
            if (summaryEl) {
              summaryEl.textContent = `Se encontró ${dups.length === 1 ? 'una compra activa' : `${dups.length} compras activas`} con el mismo proveedor, sucursal, fecha e importe (Q ${total.toFixed(2)}). Revisa antes de registrar para evitar duplicados.`;
            }
            if (listEl) {
              listEl.innerHTML = dups.map((d) => `
                <div class="dup-purchase-item">
                  <div>
                    <strong>${esc(d.proveedor)} · Q ${Number(d.total).toFixed(2)}</strong>
                    <small>${esc(d.fecha)} · ${esc(d.documento)} · ${esc(d.tipo)} · ${Number(d.lineas || 0)} prod. · Registrada ${esc(d.hora)}</small>
                  </div>
                  ${d.url ? `<a class="secondary-link" href="${esc(d.url)}" target="_blank" rel="noopener">Ver compra existente ↗</a>` : ''}
                </div>
              `).join('');
            }
            dialog.showModal();
            return;
          }
        }
      } catch {
        // If duplicate check fails due to network hiccup, allow server-side duplicate check & idempotency to protect.
      }

      checking = false;
      inFlight = true;
      lockButton('Guardando…');
      form.submit();
    });
  }

  wireForm(document.getElementById('purchase-form'));
  wireForm(document.getElementById('cash-purchase-form'));
})();
