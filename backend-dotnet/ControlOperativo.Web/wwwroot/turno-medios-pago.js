// Formularios de compras, facturas y gastos del turno:
// - [data-medio-pago]: selector de medio de pago. Muestra los campos [data-medio-when="Medio"] que le
//   corresponden (los vuelve obligatorios si tienen data-medio-required) y explica el efecto en la caja.
// - input[type=file][data-comprobante-target]: sube la foto al seleccionarla (cámara del teléfono) a
//   /api/data/archivos y guarda la URL en el campo oculto indicado. Sin foto el registro sigue siendo válido.
(() => {
    const ayuda = {
        'Efectivo': 'Se descuenta del efectivo esperado de la caja.',
        'Transferencia': 'Se registra el pago; no toca el efectivo de la caja.',
        'Crédito': 'Queda como cuenta por pagar al proveedor; no toca la caja.',
        'Otro': 'Se registra con el detalle que escribas; no toca el efectivo de la caja.'
    };

    function sync(select) {
        const form = select.form;
        const value = select.value;
        form.querySelectorAll('[data-medio-when]').forEach(block => {
            const show = block.dataset.medioWhen.split(',').includes(value);
            block.hidden = !show;
            block.querySelectorAll('input, select, textarea').forEach(field => {
                if (field.hasAttribute('data-medio-required')) field.required = show;
                field.disabled = !show;
            });
        });
        form.querySelectorAll('[data-medio-hide-when]').forEach(block => {
            const hide = block.dataset.medioHideWhen.split(',').includes(value);
            block.hidden = hide;
            block.querySelectorAll('input, select, textarea').forEach(field => { field.disabled = hide; });
        });
        const help = form.querySelector('[data-medio-ayuda]');
        if (help) help.textContent = ayuda[value] || '';
    }

    document.querySelectorAll('select[data-medio-pago]').forEach(select => {
        select.addEventListener('change', () => sync(select));
        select.addEventListener('input', () => sync(select));
        sync(select);
    });

    document.querySelectorAll('input[type="file"][data-comprobante-target]').forEach(input => {
        const form = input.form || input.closest('form');
        const target = form?.querySelector(`[name="${input.dataset.comprobanteTarget}"]`);
        const status = input.closest('.comprobante-field')?.querySelector('[data-comprobante-status]');
        const preview = input.closest('.comprobante-field')?.querySelector('[data-comprobante-preview]');
        const submit = form?.querySelector('button[type="submit"]');
        if (!form || !target) return;
        const say = text => { if (status) status.textContent = text; };
        const show = url => {
            if (!preview) return;
            preview.hidden = !url;
            preview.querySelector('a')?.setAttribute('href', url || '#');
        };
        show(target.value);
        // Al editar un documento, turn-documents.js rellena el campo oculto después de cargar.
        target.addEventListener('input', () => show(target.value));

        input.addEventListener('change', async () => {
            const file = input.files?.[0];
            if (!file) return;
            if (file.size > 10 * 1024 * 1024) { say('La foto supera 10 MB. Toma otra con menor resolución.'); input.value = ''; return; }
            const token = form.querySelector('[name="__RequestVerificationToken"]')?.value || '';
            const body = new FormData();
            body.append('archivo', file, file.name || 'comprobante.jpg');
            say('Subiendo foto…');
            if (submit) submit.disabled = true;
            try {
                const response = await fetch('/api/data/archivos', { method: 'POST', body, headers: { RequestVerificationToken: token }, credentials: 'same-origin' });
                const result = await response.json().catch(() => ({}));
                if (!response.ok || !result?.data?.url) throw new Error(result?.message || 'No se pudo subir la foto.');
                target.value = result.data.url;
                show(target.value);
                say('Foto adjunta. Se conserva 30 días.');
            } catch (error) {
                target.value = '';
                show('');
                say(`${error.message} Puedes guardar sin foto.`);
            } finally {
                input.value = '';
                if (submit) submit.disabled = false;
            }
        });

        form.querySelector('[data-comprobante-clear]')?.addEventListener('click', () => { target.value = ''; show(''); say('Foto quitada.'); });
    });
})();
