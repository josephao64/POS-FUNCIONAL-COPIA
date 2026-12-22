(() => {
    const page = document.querySelector('[data-mermas-page]');
    const form = document.getElementById('merma-form');
    if (!page || !form) return;
    const product = document.getElementById('merma-product');
    const search = document.getElementById('merma-search');
    const status = document.getElementById('merma-search-status');
    const unit = document.getElementById('merma-unit');
    const quantity = document.getElementById('merma-quantity');
    const lot = document.getElementById('merma-lot');
    const stock = document.getElementById('merma-stock');
    const submit = document.getElementById('merma-submit');
    const error = document.getElementById('merma-error');
    const location = form.querySelector('[name="Formulario.UbicacionId"]').value;
    let details = null;
    let decimal = false;
    let searchRequest, detailRequest, timer;
    const fmt = n => new Intl.NumberFormat('es-GT', { maximumFractionDigits: 3 }).format(n);
    const showError = message => { error.textContent = message; error.hidden = !message; };
    const option = (text, value) => new Option(text, value);
    async function get(path, params, signal) {
        const response = await fetch(`/inventario/mermas/${path}?${new URLSearchParams({ ubicacionId: location, ...params })}`, { signal, headers: { Accept: 'application/json' } });
        if (!response.ok) {
            const data = await response.json().catch(() => ({}));
            throw new Error(data.error || 'No se pudo consultar el inventario. Reintenta la búsqueda.');
        }
        return response.json();
    }
    function updateStock() {
        if (!details) return;
        const available = lot.value ? details.lotes.find(l => l.id === lot.value)?.disponible ?? 0 : details.sinLote;
        quantity.max = available;
        stock.textContent = `Existencia: ${fmt(details.producto.existencia)} ${unit.value}. Disponible ${lot.value ? 'en este lote' : 'sin lote'}: ${fmt(available)}.`;
        submit.disabled = false;
    }
    async function selectProduct() {
        detailRequest?.abort();
        details = null; unit.value = ''; submit.disabled = true;
        document.getElementById('merma-lot-field').hidden = true;
        stock.textContent = 'Selecciona un producto para consultar la existencia.';
        if (!product.value) return;
        detailRequest = new AbortController();
        const savedLot = lot.value;
        showError('');
        try {
            const response = await get('producto', { productoId: product.value }, detailRequest.signal);
            details = response.detalle; decimal = response.admiteDecimales;
            unit.value = details.producto.unidad;
            quantity.step = decimal ? '0.001' : '1'; quantity.min = decimal ? '0.001' : '1';
            lot.replaceChildren(option(`Sin lote · ${fmt(details.sinLote)} disponibles`, ''));
            details.lotes.forEach(l => lot.add(option(`${l.codigo}${l.vencimiento ? ` · vence ${l.vencimiento}` : ''} · ${fmt(l.disponible)} disponibles`, l.id)));
            document.getElementById('merma-lot-field').hidden = details.lotes.length === 0;
            if (savedLot && details.lotes.some(l => l.id === savedLot)) lot.value = savedLot;
            else if (details.sinLote === 0 && details.lotes.length === 1) lot.value = details.lotes[0].id;
            updateStock();
        } catch (e) { if (e.name !== 'AbortError') showError(e.message); }
    }
    async function findProducts() {
        clearTimeout(timer); searchRequest?.abort(); detailRequest?.abort();
        searchRequest = new AbortController();
        submit.disabled = true; details = null; unit.value = '';
        status.textContent = 'Buscando productos…'; showError('');
        product.replaceChildren(option('Selecciona un producto', ''));
        document.getElementById('merma-lot-field').hidden = true;
        stock.textContent = 'Selecciona un producto para consultar la existencia.';
        try {
            const items = await get('productos', { q: search.value }, searchRequest.signal);
            items.forEach(p => product.add(option(`${p.nombre} · ${fmt(p.existencia)} ${p.unidad} disponibles`, p.id)));
            status.textContent = items.length ? `${items.length} producto(s). Selecciona el que vas a dar de baja.${items.length === 40 ? ' Afina la búsqueda para ver otros resultados.' : ''}` : 'No hay productos para esta búsqueda. Prueba con otro nombre o código.';
        } catch (e) { if (e.name !== 'AbortError') { status.textContent = ''; showError(e.message); } }
    }
    search.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(findProducts, 300); });
    search.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); findProducts(); } });
    document.getElementById('merma-search-button').addEventListener('click', findProducts);
    product.addEventListener('change', () => { lot.value = ''; selectProduct(); });
    lot.addEventListener('change', updateStock);
    form.addEventListener('submit', e => {
        if (!details || submit.disabled) { e.preventDefault(); return; }
        submit.disabled = true; submit.textContent = 'Registrando…';
    });
    window.addEventListener('pageshow', () => { submit.textContent = 'Registrar merma'; submit.disabled = !details; });
    if (product.value) selectProduct(); else findProducts();
})();
