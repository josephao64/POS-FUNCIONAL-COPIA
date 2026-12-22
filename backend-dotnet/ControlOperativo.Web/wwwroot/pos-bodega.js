// El borrador solo contiene identificadores, cantidades y observación. El catálogo viene del servidor.
window.pedidoBodegaPos = function (form, selected, catalog, showError) {
    const status = document.getElementById('supply-state');
    const note = form.elements.Observacion;
    const edit = form.action.endsWith('/editar');
    const key = JSON.stringify([form.dataset.posKey, edit ? 'editar' : 'crear', form.dataset.posSource || '']);
    const button = form.querySelector('[data-pedido-submit]');
    let operation = form.dataset.operation;
    let previous;
    let sending = false;
    let unavailable = 0;
    let confirmed = false;

    function message(text, error = false) {
        status.textContent = text;
        status.toggleAttribute('data-error', error);
        status.toggleAttribute('data-saved', text.startsWith('Borrador guardado'));
    }

    function restore() {
        try {
            previous = localStorage.getItem(key);
            if (!previous) return;
            const draft = JSON.parse(previous);
            operation = draft.operation;
            note.value = draft.note;
            selected.clear();
            for (const item of draft.items) {
                const product = catalog.get(item.id);
                if (product) selected.set(selected.has(item.id) ? `${item.id}#${selected.size}` : item.id, { ...product, qty: item.qty, pack: item.pack || "" });
                else unavailable++;
            }
            if (unavailable) showError('Hay productos que ya no están disponibles. Revisa la lista antes de enviar.');
        } catch {
            message('No se pudo leer el borrador local. Mantén abierta esta pestaña.', true);
        }
    }

    function save() {
        if (sending || confirmed) return;
        try {
            if (localStorage.getItem(key) !== previous) {
                message('Otra pestaña cambió el pedido. Recarga antes de continuar.', true);
                return false;
            }
            const items = Array.from(selected.values(), p => ({ id: p.id, qty: p.qty, pack: p.pack || "" }));
            if (!items.length && !note.value && !edit && !form.dataset.posSource) {
                localStorage.removeItem(key);
                previous = null;
                message('Sin productos en el borrador');
            } else {
                const value = JSON.stringify({ operation, items, note: note.value });
                localStorage.setItem(key, value);
                previous = value;
                message('Borrador guardado en este dispositivo · ' + items.length + (items.length === 1 ? ' producto' : ' productos'));
            }
            return true;
        } catch {
            message('No se pudo guardar. Puedes volver a ventas, pero evita recargar o cerrar esta pestaña.', true);
            return false;
        }
    }

    async function send() {
        if (!button || sending || !save()) return;
        const data = new FormData(form);
        data.set('operacionPos', operation);
        sending = true;
        form.inert = true;
        button.disabled = true;
        message('Enviando pedido…');
        try {
            const response = await fetch(form.action, { method: 'POST', body: data, signal: AbortSignal.timeout(45000) });
            const result = await response.json().catch(() => null);
            if (!response.ok || !result?.id) {
                showError(result?.error || 'No se confirmó el pedido. Revisa tu sesión y consulta Pedidos enviados antes de reintentar.');
                message('Borrador conservado', true);
                return;
            }
            confirmed = true;
            try {
                if (localStorage.getItem(key) === previous) localStorage.removeItem(key);
            } catch {
                message('Enviado. No se pudo limpiar el borrador local.', true);
            }
            location.replace('/pos/bodega/pedidos/' + encodeURIComponent(result.id) + '?guardado=1');
        } catch {
            showError('No se recibió confirmación. Revisa Pedidos enviados antes de reintentar.');
            message('Borrador conservado', true);
        } finally {
            sending = false;
            button.disabled = confirmed;
            form.inert = confirmed;
        }
    }

    note.addEventListener('input', save);
    return { restore, save, send };
};
