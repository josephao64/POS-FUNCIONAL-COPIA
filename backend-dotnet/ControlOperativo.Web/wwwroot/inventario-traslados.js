(() => {
    const page = document.querySelector('[data-transfer-page]');
    if (!page) return;

    const packs = JSON.parse(document.querySelector('#bc-dispatch-packs, #bc-inv-presentations-json')?.textContent || '{}');
    function packOptions(select, id, dispatch) {
        select.replaceChildren(new Option('Unidad base', ''));
        for (const p of packs[id] || []) {
            if (dispatch && (!p.EsDespacho || p.ContenidoVariable)) continue;
            const option = new Option(p.Nombre + ' × ' + p.FactorConversion, p.Id);
            option.dataset.factor = p.FactorConversion;
            if (p.ContenidoVariable) {
                option.dataset.variable = '1';
                option.textContent = p.Nombre + ' · variable';
            }
            select.add(option);
        }
        select.hidden = select.options.length === 1;
    }
    const factor = select => Number(select?.selectedOptions[0]?.dataset.factor || 1);
    const searchUrl = page.dataset.searchUrl || '/inventario/traslados/productos';
    const lotesUrl = page.dataset.lotesUrl || '/inventario/traslados/lotes';
    const branchStockUrl = page.dataset.branchStockUrl || '/inventario/traslados/existencias-sucursal';
    const quickProductUrl = page.dataset.quickProductUrl || '/inventario/traslados/producto-rapido';
    const branchTransferSearchUrl = page.dataset.branchTransferSearchUrl || '';

    function formatGtDate(utcStr) {
        if (!utcStr) return 'Sin movimientos';
        const d = new Date(utcStr);
        if (Number.isNaN(d.getTime())) return '—';
        const gt = new Date(d.getTime() - 6 * 3600 * 1000);
        const p = n => String(n).padStart(2, '0');
        return `${p(gt.getUTCDate())}/${p(gt.getUTCMonth() + 1)}/${gt.getUTCFullYear()} ${p(gt.getUTCHours())}:${p(gt.getUTCMinutes())}`;
    }

    function updateLocations(form) {
        const selectors = [...form.querySelectorAll('[data-location-type]')];
        const branches = [...form.querySelectorAll('[data-branch-wrap]')];
        selectors.forEach((selector, index) => {
            const wrapper = branches[index];
            const branch = wrapper?.querySelector('[data-branch-select]');
            const needsBranch = selector.value === 'Sucursal';
            if (wrapper) wrapper.hidden = !needsBranch;
            if (branch) {
                branch.disabled = !needsBranch;
                branch.required = needsBranch;
                if (!needsBranch) branch.value = '';
            }
        });

        const [originType, destinationType] = selectors;
        const originBranch = branches[0]?.querySelector('[data-branch-select]');
        const destinationBranch = branches[1]?.querySelector('[data-branch-select]');
        const originHelp = form.querySelector('[data-origin-branch-help]');
        if (originHelp) originHelp.hidden = originType?.value !== 'Sucursal';
        if (!originBranch || !destinationBranch) return;

        const sameBranchRoute = originType?.value === 'Sucursal' && destinationType?.value === 'Sucursal';
        [...destinationBranch.options].forEach(option => {
            option.disabled = sameBranchRoute && option.value !== '' && option.value === originBranch.value;
        });
        if (sameBranchRoute && originBranch.value && destinationBranch.value === originBranch.value) {
            destinationBranch.value = '';
        }
    }

    function renderResults(container, products, addProduct) {
        container.replaceChildren();
        if (!products.length) {
            const empty = document.createElement('p');
            empty.className = 'ti-no-results';
            empty.textContent = 'No hay productos que coincidan en esta ubicación.';
            container.append(empty);
        }
        products.forEach(product => {
            const button = document.createElement('button');
            button.type = 'button';
            button.className = 'ti-product-option';
            const info = document.createElement('div');
            info.className = 'ti-product-option-info';
            const name = document.createElement('strong');
            name.textContent = product.nombre;
            const meta = document.createElement('span');
            meta.textContent = `${product.codigo || 'Sin código'} · ${Number(product.existencia ?? 0).toLocaleString('es-GT')} ${product.unidad} disponibles · Costo Q ${Number(product.costoUnitario ?? 0).toFixed(2)}`;
            info.append(name, meta);
            const pill = document.createElement('span');
            pill.className = 'ti-product-option-add';
            pill.textContent = '+ Agregar';
            button.append(info, pill);
            button.addEventListener('click', () => {
                addProduct(product);
                container.hidden = true;
            });
            container.append(button);
        });
        container.hidden = false;
    }

    // =========================================================================
    // Formulario principal de traslados (valor unitario interno + FEFO + borrador)
    // =========================================================================
    let activeTransferAdder = null;
    let activePedidoAdder = null;

    function setupExtendedTransferForm(form) {
        const tbody = form.querySelector('[data-transfer-items]');
        const search = form.querySelector('[data-product-search]');
        const results = form.querySelector('[data-product-results]');
        const totalDisplay = form.querySelector('[data-transfer-total]');
        const countDisplay = form.querySelector('[data-transfer-count]');
        const draftFlag = form.querySelector('[data-draft-flag]');
        const clientError = form.querySelector('[data-transfer-client-error]');
        if (!tbody) return;

        let timer;
        const selected = new Map();
        const lotesCache = new Map();

        function showClientError(msg) {
            if (!clientError) return;
            clientError.textContent = msg || '';
            clientError.hidden = !msg;
        }

        async function fetchLotes(productId) {
            if (lotesCache.has(productId)) return lotesCache.get(productId);
            try {
                const url = new URL(lotesUrl, window.location.origin);
                url.searchParams.set('productoId', productId);
                const r = await fetch(url, { headers: { Accept: 'application/json' } });
                if (!r.ok) return [];
                const data = await r.json();
                lotesCache.set(productId, data);
                return data;
            } catch {
                return [];
            }
        }

        function recalcTotal() {
            let sum = 0;
            let count = 0;
            tbody.querySelectorAll('tr[data-prod-id]').forEach(tr => {
                count++;
                const q = Number(tr.querySelector('.ti-qty-input')?.value) || 0;
                const valInput = tr.querySelector('.ti-val-input');
                const v = Number(valInput ? valInput.value : tr.querySelector('[data-cost]')?.dataset.cost) || 0;
                const sub = Math.round(q * factor(tr.querySelector('[data-pack]')) * v * 100) / 100;
                sum += sub;
                const cell = tr.querySelector('[data-line-subtotal]');
                if (cell) cell.textContent = `Q ${sub.toFixed(2)}`;
            });
            if (totalDisplay) totalDisplay.textContent = `Q ${sum.toFixed(2)}`;
            if (countDisplay) countDisplay.textContent = String(count);
        }

        async function renderRows() {
            tbody.replaceChildren();
            if (!selected.size) {
                const row = document.createElement('tr');
                row.className = 'ti-empty';
                const cell = document.createElement('td');
                cell.colSpan = 7;
                cell.textContent = 'Haz clic en el buscador superior para listar o filtrar productos y agregarlos al traslado.';
                row.append(cell);
                tbody.append(row);
                recalcTotal();
                return;
            }

            const sourceType = form.querySelector('[data-location-type]')?.value || 'Bodega';
            const entries = [...selected.values()];

            for (let index = 0; index < entries.length; index++) {
                const item = entries[index];
                const row = document.createElement('tr');
                row.dataset.prodId = item.id;

                const title = document.createElement('td');
                const strong = document.createElement('strong');
                strong.textContent = item.nombre;
                const code = document.createElement('small');
                code.textContent = `${item.codigo || 'Sin código'} · ${item.unidad}`;
                title.append(strong, code);

                const stock = document.createElement('td');
                stock.textContent = Number(item.existencia ?? 0).toLocaleString('es-GT');
                if (Number(item.existencia ?? 0) <= 0) stock.className = 'ti-shortage';

                const qtyCell = document.createElement('td');
                const hidden = document.createElement('input');
                hidden.type = 'hidden';
                hidden.name = `Items[${index}].ProductoId`;
                hidden.value = item.id;
                const qty = document.createElement('input');
                qty.type = 'number';
                qty.className = 'ti-qty-input';
                qty.name = `Items[${index}].Cantidad`;
                qty.min = '0.001';
                qty.step = '0.001';
                qty.required = true;
                qty.value = item.cantidadInicial ? String(item.cantidadInicial) : '1';
                item.cantidadInicial = qty.value;
                qty.placeholder = '0.000';
                qty.addEventListener('input', () => {
                    item.cantidadInicial = qty.value;
                    showClientError('');
                    recalcTotal();
                });
                qtyCell.append(hidden, qty);
                if (sourceType === 'Bodega' && packs[item.id]?.length) {
                    const select = document.createElement('select');
                    select.name = 'Items[' + index + '].PresentacionId';
                    select.dataset.pack = '';
                    packOptions(select, item.id, true);
                    select.value = item.pack || '';
                    const preview = document.createElement('small');
                    const update = () => {
                        item.pack = select.value;
                        item.factor = factor(select);
                        preview.textContent = select.value ? roundQty(Number(qty.value) * item.factor) + ' ' + item.unidad : '';
                        recalcTotal();
                    };
                    select.onchange = update;
                    qty.addEventListener('input', update);
                    qtyCell.append(select, preview);
                    update();
                }

                const valCell = document.createElement('td');
                const cost = Number(item.costoUnitario) || 0;
                valCell.dataset.cost = String(cost);
                // Entre sucursales se conserva el valor interno editable de producción; con Bodega Central rige el costo.
                if (sourceType === 'Sucursal' && form.querySelectorAll('[data-location-type]')[1]?.value === 'Sucursal') {
                    const val = document.createElement('input');
                    val.type = 'number';
                    val.className = 'ti-val-input';
                    val.name = `Items[${index}].ValorUnitarioInterno`;
                    val.min = '0';
                    val.step = '0.01';
                    val.required = true;
                    val.value = Number(item.valorUnitarioInterno ?? item.costoUnitario ?? 0).toFixed(2);
                    val.addEventListener('input', () => {
                        item.valorUnitarioInterno = val.value;
                        recalcTotal();
                    });
                    valCell.append(val);
                } else {
                    valCell.textContent = cost > 0 ? cost.toFixed(4) : 'Pendiente de costeo';
                }

                const lotCell = document.createElement('td');
                if (sourceType === 'Bodega') {
                    const sel = document.createElement('select');
                    sel.name = `Items[${index}].LoteId`;
                    const autoOpt = document.createElement('option');
                    autoOpt.value = '';
                    autoOpt.textContent = 'Automático (FEFO)';
                    sel.append(autoOpt);
                    const lotes = await fetchLotes(item.id);
                    lotes.forEach(l => {
                        const opt = document.createElement('option');
                        opt.value = String(l.id);
                        const exp = l.fechaVencimiento ? ` · Vence ${l.fechaVencimiento}` : ' · Sin venc.';
                        const tag = l.estadoVencimiento === 'Vencido' ? ' [VENCIDO - BLOQUEADO]' : l.estadoVencimiento === 'PorVencer' ? ` [Por vencer: ${l.diasParaVencer}d]` : '';
                        opt.textContent = `${l.codigoLote} (${Number(l.cantidadDisponible).toLocaleString('es-GT')})${exp}${tag}`;
                        if (l.estadoVencimiento === 'Vencido') opt.disabled = true;
                        if (item.loteId && String(item.loteId) === String(l.id)) opt.selected = true;
                        sel.append(opt);
                    });
                    sel.addEventListener('change', () => { item.loteId = sel.value || null; });
                    lotCell.append(sel);
                } else {
                    lotCell.textContent = '—';
                }

                const subCell = document.createElement('td');
                subCell.dataset.lineSubtotal = '1';
                subCell.textContent = 'Q 0.00';

                const removeCell = document.createElement('td');
                const remove = document.createElement('button');
                remove.type = 'button';
                remove.className = 'ti-remove';
                remove.textContent = 'Quitar';
                remove.addEventListener('click', () => { selected.delete(item.id); renderRows(); });
                removeCell.append(remove);

                row.append(title, stock, qtyCell, valCell, lotCell, subCell, removeCell);
                tbody.append(row);
            }
            recalcTotal();
        }

        function addProduct(product) {
            showClientError('');
            if (!selected.has(product.id)) {
                const pack = (packs[product.id] || []).find(x => x.EsDespacho && x.Nombre === product.packName &&
                    Number(x.FactorConversion) === Number(product.packFactor));
                const units = pack ? roundQty(Number(product.cantidadInicial) / Number(pack.FactorConversion)) : 0;
                const exact = pack && units > 0 && roundQty(units * pack.FactorConversion) === Number(product.cantidadInicial);
                selected.set(product.id, {
                    id: product.id,
                    nombre: product.nombre,
                    codigo: product.codigo || '',
                    unidad: product.unidad || 'Unidad',
                    existencia: product.existencia ?? 0,
                    costoUnitario: product.costoUnitario ?? 0,
                    pack: exact ? pack.Id : '',
                    cantidadInicial: exact ? units : (product.cantidadInicial ?? '1'),
                    loteId: product.loteId ?? null
                });
                renderRows();
            }
        }

        activeTransferAdder = addProduct;

        const preloadJson = form.dataset.preloadItems;
        if (preloadJson) {
            try {
                const preloaded = JSON.parse(preloadJson);
                if (Array.isArray(preloaded) && preloaded.length) {
                    preloaded.forEach(p => addProduct(p));
                }
            } catch { /* ignore */ }
        }

        const originTypeSel = form.querySelectorAll('[data-location-type]')[0];
        const destTypeSel = form.querySelectorAll('[data-location-type]')[1];
        const originBranchSel = form.querySelectorAll('[data-branch-select]')[0];
        const destBranchSel = form.querySelectorAll('[data-branch-select]')[1];

        form.querySelectorAll('[data-location-type]').forEach(x => x.addEventListener('change', () => {
            updateLocations(form);
            showClientError('');
            searchController?.abort();
            searchVersion++;
            if (results) results.hidden = true;
            if (x === originTypeSel) {
                selected.clear();
                if (search) search.value = '';
                renderRows();
            } else if (x === destTypeSel) {
                renderRows();
            }
        }));
        originBranchSel?.addEventListener('change', () => {
            updateLocations(form);
            showClientError('');
            searchController?.abort();
            searchVersion++;
            if (results) results.hidden = true;
            if (search) search.value = '';
            selected.clear();
            renderRows();
        });
        destBranchSel?.addEventListener('change', () => showClientError(''));
        updateLocations(form);

        form.querySelectorAll('[data-submit-mode]').forEach(btn => {
            btn.addEventListener('click', () => {
                if (draftFlag) draftFlag.value = btn.dataset.submitMode === 'draft' ? 'true' : 'false';
            });
        });

        let isSubmitting = false;
        form.addEventListener('submit', async e => {
            e.preventDefault();
            if (isSubmitting) return;
            showClientError('');
            if (!selected.size) {
                showClientError('Agrega al menos un producto antes de guardar o despachar el traslado.');
                search?.focus();
                return;
            }
            const oType = originTypeSel?.value || 'Bodega';
            const dType = destTypeSel?.value || 'Sucursal';
            const oBranch = originBranchSel?.value || '';
            const dBranch = destBranchSel?.value || '';
            if (oType === 'Sucursal' && !oBranch) {
                showClientError('Selecciona la sucursal desde la que saldrán los productos.');
                originBranchSel?.focus();
                return;
            }
            if (dType === 'Sucursal' && !dBranch) {
                showClientError('Selecciona la sucursal que recibirá los productos.');
                destBranchSel?.focus();
                return;
            }
            if (oType === dType && (oType === 'Bodega' || oBranch === dBranch)) {
                showClientError('El origen y el destino deben ser ubicaciones diferentes.');
                destBranchSel?.focus();
                return;
            }
            const isDraft = draftFlag?.value === 'true';
            for (const item of selected.values()) {
                const qtyNum = Number(item.cantidadInicial) * (item.factor || 1);
                if (!Number.isFinite(qtyNum) || qtyNum <= 0) {
                    showClientError(`Ingresa una cantidad mayor que cero para «${item.nombre}».`);
                    tbody.querySelector(`[data-prod-id="${CSS.escape(item.id)}"] .ti-qty-input`)?.focus();
                    return;
                }
                if (!isDraft && qtyNum > Number(item.existencia ?? 0)) {
                    showClientError(`La cantidad de «${item.nombre}» (${qtyNum}) supera las existencias disponibles en origen (${item.existencia}). Puedes guardarlo como borrador o ajustar la cantidad.`);
                    tbody.querySelector(`[data-prod-id="${CSS.escape(item.id)}"] .ti-qty-input`)?.focus();
                    return;
                }
            }

            isSubmitting = true;
            const buttons = form.querySelectorAll('[data-submit-mode]');
            buttons.forEach(button => {
                button.disabled = true;
                button.setAttribute('aria-busy', 'true');
            });
            try {
                const response = await fetch(form.action, {
                    method: 'POST',
                    headers: { Accept: 'application/json' },
                    body: new FormData(form)
                });
                const payload = response.headers.get('content-type')?.includes('application/json')
                    ? await response.json() : null;
                if (response.ok && payload?.redirectUrl) {
                    window.location.assign(payload.redirectUrl);
                    return;
                }
                showClientError(payload?.error || 'No se pudo guardar. Revisa tu sesión e inténtalo de nuevo.');
            } catch {
                showClientError('Se perdió la conexión. Puedes reintentar con los datos que ya ingresaste.');
            }
            isSubmitting = false;
            buttons.forEach(button => {
                button.disabled = false;
                button.removeAttribute('aria-busy');
            });
        });

        let searchController = null;
        let searchVersion = 0;
        async function searchProducts() {
            const version = ++searchVersion;
            const term = search.value.trim();
            const source = originTypeSel?.value || 'Bodega';
            const branch = source === 'Sucursal' ? originBranchSel?.value || '' : '';
            if (source === 'Sucursal' && !branch) {
                searchController?.abort();
                results.replaceChildren();
                const m = document.createElement('p'); m.className = 'ti-no-results'; m.textContent = 'Selecciona la sucursal de origen para consultar sus productos.';
                results.append(m); results.hidden = false;
                return;
            }
            searchController?.abort();
            searchController = new AbortController();
            const url = new URL(searchUrl, window.location.origin);
            url.searchParams.set('origenTipo', source);
            if (branch) url.searchParams.set('origenSucursalId', branch);
            url.searchParams.set('q', term);
            url.searchParams.set('soloDisponibles', 'false');
            try {
                const response = await fetch(url, { headers: { Accept: 'application/json' }, signal: searchController.signal });
                if (!response.ok) throw new Error('No se pudo buscar el catálogo.');
                const products = await response.json();
                if (version !== searchVersion) return;
                renderResults(results, products.filter(x => !selected.has(x.id)), p => { addProduct(p); search.value = ''; });
            } catch (error) {
                if (error.name === 'AbortError' || version !== searchVersion) return;
                results.replaceChildren();
                const m = document.createElement('p'); m.className = 'ti-no-results'; m.textContent = error.message;
                results.append(m); results.hidden = false;
            }
        }

        if (search && results) {
            search.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(searchProducts, 300); });
            search.addEventListener('focus', () => { searchProducts(); });
        }
    }

    // =========================================================================
    // Formulario simple de entradas directas a bodega
    // =========================================================================
    function setupEntryForm(form) {
        const tbody = form.querySelector('[data-entry-items]');
        const search = form.querySelector('[data-entry-search]');
        const results = form.querySelector('[data-entry-results]');
        if (!tbody || !search || !results) return;
        let timer;
        const selected = new Map();

        function renderRows() {
            tbody.replaceChildren();
            if (!selected.size) {
                const row = document.createElement('tr'); row.className = 'ti-empty';
                const cell = document.createElement('td'); cell.colSpan = 5;
                cell.textContent = 'Haz clic en el buscador para agregar productos a la entrada directa.';
                row.append(cell); tbody.append(row); return;
            }
            [...selected.values()].forEach((product, index) => {
                const row = document.createElement('tr');
                const title = document.createElement('td');
                title.innerHTML = '<strong></strong><small></small>';
                title.querySelector('strong').textContent = product.nombre;
                title.querySelector('small').textContent = product.codigo || 'Sin código';
                const stock = document.createElement('td'); stock.textContent = Number(product.existencia).toLocaleString('es-GT');
                const unit = document.createElement('td'); unit.textContent = product.unidad;
                const qtyCell = document.createElement('td');
                const hidden = document.createElement('input'); hidden.type = 'hidden'; hidden.name = `Items[${index}].ProductoId`; hidden.value = product.id;
                const qty = document.createElement('input'); qty.type = 'number'; qty.name = `Items[${index}].Cantidad`; qty.min = '0.001'; qty.step = '0.001'; qty.required = true; qty.value = '1';
                qtyCell.append(hidden, qty);
                const removeCell = document.createElement('td');
                const remove = document.createElement('button'); remove.type = 'button'; remove.className = 'ti-remove'; remove.textContent = 'Quitar';
                remove.addEventListener('click', () => { selected.delete(product.id); renderRows(); });
                removeCell.append(remove);
                row.append(title, stock, unit, qtyCell, removeCell);
                tbody.append(row);
            });
        }

        async function searchProducts() {
            const term = search.value.trim();
            const url = new URL(searchUrl, window.location.origin);
            url.searchParams.set('origenTipo', 'Bodega');
            url.searchParams.set('q', term);
            url.searchParams.set('soloDisponibles', 'false');
            try {
                const response = await fetch(url, { headers: { Accept: 'application/json' } });
                if (!response.ok) throw new Error('Error al consultar catálogo.');
                const products = await response.json();
                renderResults(results, products.filter(x => !selected.has(x.id)), p => { selected.set(p.id, p); search.value = ''; renderRows(); });
            } catch (e) {
                results.replaceChildren();
                const m = document.createElement('p'); m.className = 'ti-no-results'; m.textContent = e.message;
                results.append(m); results.hidden = false;
            }
        }
        search.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(searchProducts, 180); });
        search.addEventListener('focus', () => { searchProducts(); });
    }

    // =========================================================================
    // Modal "+ Producto rápido" (con diseño completo y alta instantánea)
    // =========================================================================
    const quickDialog = document.getElementById('ti-quick-product-dialog');
    const quickForm = document.getElementById('ti-quick-product-form');
    const quickError = document.getElementById('ti-quick-product-error');
    const quickSuccess = document.getElementById('ti-quick-product-success');

    if (quickForm) {
        const tipoSel = quickForm.querySelector('[name="Tipo"]');
        const vendibleChk = quickForm.querySelector('[name="Vendible"]');
        const precioInp = quickForm.querySelector('[name="PrecioVenta"]');
        function syncTipoFields() {
            const isInsumo = tipoSel?.value === 'Insumo';
            if (vendibleChk) {
                if (isInsumo) vendibleChk.checked = false;
                vendibleChk.disabled = isInsumo;
            }
            if (precioInp) {
                if (isInsumo || !vendibleChk?.checked) precioInp.value = '0.00';
                precioInp.disabled = isInsumo || !vendibleChk?.checked;
            }
        }
        tipoSel?.addEventListener('change', syncTipoFields);
        vendibleChk?.addEventListener('change', syncTipoFields);
        syncTipoFields();
    }

    document.querySelectorAll('[data-open-quick-product]').forEach(btn => {
        btn.addEventListener('click', () => {
            if (!quickDialog) return;
            if (quickError) { quickError.hidden = true; quickError.textContent = ''; }
            quickDialog.showModal();
            quickForm?.querySelector('[name="Nombre"]')?.focus();
        });
    });
    document.querySelectorAll('[data-close-quick-product]').forEach(btn => {
        btn.addEventListener('click', () => quickDialog?.close());
    });
    quickDialog?.addEventListener('click', e => {
        if (e.target === quickDialog) quickDialog.close();
    });

    if (quickForm && quickDialog) {
        quickForm.addEventListener('submit', async e => {
            e.preventDefault();
            if (quickError) { quickError.hidden = true; quickError.textContent = ''; }
            const token = quickForm.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
            const payload = {
                nombre: quickForm.querySelector('[name="Nombre"]')?.value || '',
                tipo: quickForm.querySelector('[name="Tipo"]')?.value || 'Insumo',
                unidad: quickForm.querySelector('[name="Unidad"]')?.value || 'Unidad',
                categoria: quickForm.querySelector('[name="Categoria"]')?.value || '',
                codigo: quickForm.querySelector('[name="Codigo"]')?.value || '',
                codigoBarras: quickForm.querySelector('[name="CodigoBarras"]')?.value || '',
                costoUnitario: Number(quickForm.querySelector('[name="CostoUnitario"]')?.value) || 0,
                precioVenta: Number(quickForm.querySelector('[name="PrecioVenta"]')?.value) || 0,
                vendible: Boolean(quickForm.querySelector('[name="Vendible"]')?.checked)
            };
            const submitBtn = quickForm.querySelector('button[type="submit"]');
            if (submitBtn) { submitBtn.disabled = true; submitBtn.textContent = 'Guardando…'; }
            try {
                const resp = await fetch(quickProductUrl, {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token, Accept: 'application/json' },
                    body: JSON.stringify(payload)
                });
                const body = await resp.json();
                if (!resp.ok || !body.ok) throw new Error(body.error || 'No se pudo crear el producto.');
                if (activeTransferAdder && body.producto) {
                    activeTransferAdder(body.producto);
                } else if (activePedidoAdder && body.producto) {
                    activePedidoAdder(body.producto);
                } else if (body.producto) {
                    // Agregar a selects de productos existentes en Existencias y lotes
                    document.querySelectorAll('select[name="ProductoId"]').forEach(sel => {
                        const opt = document.createElement('option');
                        opt.value = body.producto.id;
                        opt.textContent = `${body.producto.nombre} · Stock 0 ${body.producto.unidad}`;
                        sel.append(opt);
                    });
                }
                if (quickSuccess && body.producto) {
                    quickSuccess.textContent = activePedidoAdder
                        ? `Producto «${body.producto.nombre}» agregado al pedido actual. Los demás productos y cantidades se conservaron.`
                        : `Producto «${body.producto.nombre}» creado y listo para usar en bodega y traslados.`;
                    quickSuccess.hidden = false;
                }
                quickForm.reset();
                quickForm.querySelector('[name="Tipo"]')?.dispatchEvent(new Event('change'));
                quickDialog.close();
            } catch (err) {
                if (quickError) { quickError.textContent = err.message; quickError.hidden = false; }
            } finally {
                if (submitBtn) { submitBtn.disabled = false; submitBtn.textContent = activePedidoAdder ? 'Crear y agregar al pedido' : 'Crear producto'; }
            }
        });
    }

    // =========================================================================
    // Modales de acción reutilizables (Detalle de traslado: cancelar, revertir, resolver)
    // =========================================================================
    document.querySelectorAll('[data-open-dialog]').forEach(btn => {
        btn.addEventListener('click', () => {
            const dlg = document.getElementById(btn.dataset.openDialog);
            if (!dlg) return;
            const form = dlg.querySelector('form');
            if (form && btn.dataset.actionUrl) form.action = btn.dataset.actionUrl;
            const titleEl = dlg.querySelector('[data-dialog-title]');
            if (titleEl && btn.dataset.dialogTitle) titleEl.textContent = btn.dataset.dialogTitle;
            const descEl = dlg.querySelector('[data-dialog-desc]');
            if (descEl && btn.dataset.dialogDesc) descEl.textContent = btn.dataset.dialogDesc;
            const hiddenKey = btn.dataset.hiddenName;
            const hiddenVal = btn.dataset.hiddenValue;
            if (form && hiddenKey) {
                let hid = form.querySelector(`input[name="${hiddenKey}"]`);
                if (!hid) {
                    hid = document.createElement('input');
                    hid.type = 'hidden';
                    hid.name = hiddenKey;
                    form.append(hid);
                }
                hid.value = hiddenVal || '';
            }
            dlg.showModal();
            dlg.querySelector('input[type="text"], textarea')?.focus();
        });
    });
    document.querySelectorAll('[data-close-dialog]').forEach(btn => {
        btn.addEventListener('click', () => btn.closest('dialog')?.close());
    });
    document.querySelectorAll('dialog.ti-dialog').forEach(dlg => {
        dlg.addEventListener('click', e => { if (e.target === dlg) dlg.close(); });
    });

    // =========================================================================
    // Recepción física en Detalle.cshtml: Solicitado vs Recibido (de más y de menos)
    // =========================================================================
    const receiveForm = document.querySelector('[data-partial-receive-form]');
    if (receiveForm) {
        const liveTotal = document.querySelector('[data-receive-live-total]');
        const submitBtn = receiveForm.querySelector('[data-receive-submit]');
        const receiveError = receiveForm.querySelector('[data-receive-error]');
        const round3 = val => {
            const n = Math.round(Math.max(0, Number(val) || 0) * 1000) / 1000;
            return Number.isFinite(n) ? n : 0;
        };
        const fmtQty = val => round3(val).toLocaleString('es-GT', { maximumFractionDigits: 3 });
        const showReceiveError = msg => {
            if (!receiveError) return;
            receiveError.textContent = msg || '';
            receiveError.hidden = !msg;
        };

        function recalcReceive() {
            let sum = 0;
            receiveForm.querySelectorAll('[data-receive-row]').forEach(row => {
                const unitPrice = Number(row.dataset.unitPrice) || 0;
                const pending = round3(row.dataset.pending);
                const recInp = row.querySelector('[data-qty-received]');
                const accInp = row.querySelector('[data-qty-accepted]');
                const shortInp = row.querySelector('[data-qty-short]');
                const dmgInp = row.querySelector('[data-qty-damaged]');
                const surInp = row.querySelector('[data-qty-surplus]');
                const manualDmgInp = row.querySelector('[data-manual-damaged]');
                const shortMode = row.querySelector('[data-short-mode]');
                const shortModeWrap = row.querySelector('[data-short-mode-wrap]');
                const diffBox = row.querySelector('[data-diff-box]');
                const toggleBtn = row.querySelector('[data-toggle-diff]');
                const reasonInp = row.querySelector('[data-diff-reason]');
                const badge = row.querySelector('[data-verify-badge]');

                const rawVal = recInp ? recInp.value.trim() : '';
                const isBlank = rawVal === '';
                let dmgQty = Math.min(round3(manualDmgInp?.value), pending);
                if (manualDmgInp && round3(manualDmgInp.value) > pending) manualDmgInp.value = String(dmgQty);

                const manualOpen = row.dataset.reportOpen === 'true';

                if (isBlank) {
                    if (accInp) accInp.value = '0';
                    if (shortInp) shortInp.value = '0';
                    if (dmgInp) dmgInp.value = String(dmgQty);
                    if (surInp) surInp.value = '0';
                    if (shortModeWrap) shortModeWrap.hidden = true;
                    const showBox = dmgQty > 0 || manualOpen;
                    if (diffBox) diffBox.hidden = !showBox;
                    if (toggleBtn) {
                        toggleBtn.classList.toggle('is-open', showBox);
                        toggleBtn.setAttribute('aria-expanded', showBox ? 'true' : 'false');
                    }
                    if (reasonInp) {
                        reasonInp.required = dmgQty > 0;
                        reasonInp.placeholder = dmgQty > 0
                            ? `Motivo de mal estado / daño (${fmtQty(dmgQty)}) *`
                            : 'Motivo (ej. llegó quebrado, dañado, faltó o sobró)';
                    }
                    row.classList.remove('is-ok', 'is-diff', 'is-surplus', 'is-partial');
                    row.classList.add('is-pending-count');
                    if (badge) {
                        badge.className = 'ab-verify-badge is-waiting';
                        badge.textContent = dmgQty > 0 ? `⚠ ${fmtQty(dmgQty)} dañado · falta contar` : 'Pendiente de contar';
                    }
                    return;
                }

                row.classList.remove('is-pending-count', 'is-missing-input');
                const received = round3(rawVal);

                let accepted = 0;
                let shortQty = 0;
                let surplusQty = 0;

                if (received > pending) {
                    surplusQty = round3(received - pending);
                    accepted = round3(Math.max(0, pending - dmgQty));
                } else {
                    accepted = received + dmgQty > pending
                        ? round3(Math.max(0, pending - dmgQty))
                        : received;
                    const missing = round3(Math.max(0, pending - accepted - dmgQty));
                    const mode = shortMode?.value || 'faltante';
                    if (missing > 0 && mode === 'faltante') shortQty = missing;
                }

                if (accInp) accInp.value = String(accepted);
                if (shortInp) shortInp.value = String(shortQty);
                if (dmgInp) dmgInp.value = String(dmgQty);
                if (surInp) surInp.value = String(surplusQty);

                sum += Math.round(accepted * unitPrice * 100) / 100;

                const isMore = surplusQty > 0;
                const remainingMissing = round3(Math.max(0, pending - accepted - dmgQty));
                const isLess = remainingMissing > 0;
                const hasIssue = shortQty > 0 || dmgQty > 0 || surplusQty > 0;
                const showBox = isMore || isLess || dmgQty > 0 || manualOpen;

                if (shortModeWrap) shortModeWrap.hidden = !isLess;
                if (diffBox) diffBox.hidden = !showBox;
                if (toggleBtn) {
                    toggleBtn.classList.toggle('is-open', showBox);
                    toggleBtn.setAttribute('aria-expanded', showBox ? 'true' : 'false');
                }
                if (reasonInp) {
                    reasonInp.required = hasIssue;
                    if (dmgQty > 0 && isMore) reasonInp.placeholder = `Motivo (${fmtQty(dmgQty)} dañado, +${fmtQty(surplusQty)} sobrante) *`;
                    else if (dmgQty > 0) reasonInp.placeholder = `Motivo de mal estado / daño (${fmtQty(dmgQty)}) *`;
                    else if (isMore) reasonInp.placeholder = `Motivo del excedente (+${fmtQty(surplusQty)}) *`;
                    else if (shortQty > 0) reasonInp.placeholder = `Motivo del faltante (−${fmtQty(shortQty)}) *`;
                    else reasonInp.placeholder = 'Detalle del reporte (opcional si no hay diferencia)';
                }

                row.classList.remove('is-ok', 'is-diff', 'is-surplus', 'is-partial');
                if (dmgQty > 0 || shortQty > 0) {
                    row.classList.add('is-diff');
                    const parts = [];
                    if (dmgQty > 0) parts.push(`${fmtQty(dmgQty)} dañado`);
                    if (shortQty > 0) parts.push(`−${fmtQty(shortQty)} faltante`);
                    if (surplusQty > 0) parts.push(`+${fmtQty(surplusQty)} sobrante`);
                    if (badge) { badge.className = 'ab-verify-badge is-diff'; badge.textContent = `⚠ ${parts.join(' · ')}`; }
                } else if (isMore) {
                    row.classList.add('is-surplus');
                    if (badge) { badge.className = 'ab-verify-badge is-surplus'; badge.textContent = `+${fmtQty(surplusQty)} de más (Sobrante)`; }
                } else if (isLess) {
                    row.classList.add('is-partial');
                    if (badge) { badge.className = 'ab-verify-badge is-partial'; badge.textContent = `◐ Parcial (quedan ${fmtQty(remainingMissing)})`; }
                } else {
                    row.classList.add('is-ok');
                    if (badge) { badge.className = 'ab-verify-badge is-ok'; badge.textContent = '✓ Completo'; }
                }
            });
            if (liveTotal) liveTotal.textContent = `Q ${sum.toFixed(2)}`;
        }

        receiveForm.querySelectorAll('[data-receive-row]').forEach(row => {
            const pending = round3(row.dataset.pending);
            const recInp = row.querySelector('[data-qty-received]');
            const manualDmgInp = row.querySelector('[data-manual-damaged]');
            const shortMode = row.querySelector('[data-short-mode]');
            const reasonInp = row.querySelector('[data-diff-reason]');
            const toggleBtn = row.querySelector('[data-toggle-diff]');

            const packs = row.querySelector('[data-pack-count]');
            if (packs && recInp) {
                packs.addEventListener('input', () => {
                    recInp.value = packs.value === '' ? '' : String(round3(Number(packs.value) * Number(packs.dataset.packCount)));
                    recalcReceive();
                });
                recInp.addEventListener('input', () => { packs.value = ''; });
            }
            row.querySelectorAll('[data-step-delta]').forEach(btn => {
                btn.addEventListener('click', () => {
                    if (!recInp) return;
                    const delta = Number(btn.dataset.stepDelta) || 0;
                    const base = recInp.value.trim() === '' ? 0 : (Number(recInp.value) || 0);
                    if (packs) packs.value = '';
                    recInp.value = String(round3(base + delta));
                    showReceiveError('');
                    recalcReceive();
                });
            });
            toggleBtn?.addEventListener('click', () => {
                const currentlyOpen = !row.querySelector('[data-diff-box]')?.hidden;
                row.dataset.reportOpen = currentlyOpen ? 'false' : 'true';
                if (currentlyOpen && manualDmgInp && round3(manualDmgInp.value) === 0 && (recInp?.value.trim() === '' || round3(recInp?.value) === pending)) {
                    if (reasonInp) reasonInp.value = '';
                }
                recalcReceive();
                if (!currentlyOpen) manualDmgInp?.focus();
            });
            shortMode?.addEventListener('change', recalcReceive);
        });

        receiveForm.addEventListener('input', () => {
            showReceiveError('');
            recalcReceive();
        });
        receiveForm.addEventListener('submit', event => {
            showReceiveError('');
            let firstEmpty = null;
            receiveForm.querySelectorAll('[data-receive-row]').forEach(row => {
                const recInp = row.querySelector('[data-qty-received]');
                if (recInp && recInp.value.trim() === '') {
                    row.classList.add('is-missing-input');
                    if (!firstEmpty) firstEmpty = recInp;
                } else {
                    row.classList.remove('is-missing-input');
                }
            });
            if (firstEmpty) {
                event.preventDefault();
                showReceiveError('Ingresa la cantidad recibida (0 en adelante) en todos los productos antes de confirmar.');
                firstEmpty.focus();
                return;
            }
            recalcReceive();
            if (submitBtn) {
                submitBtn.disabled = true;
                const sp = submitBtn.querySelector('span');
                if (sp) sp.textContent = 'Confirmando recepción…';
            }
        });
        recalcReceive();
    }

    // =========================================================================
    // Consulta de existencias por ubicación (con mínimo y último movimiento)
    // =========================================================================
    const branchInventory = page.querySelector('[data-branch-inventory]');
    if (branchInventory) {
        const branch = branchInventory.querySelector('[data-stock-branch]');
        const search = branchInventory.querySelector('[data-stock-query]');
        const submit = branchInventory.querySelector('[data-stock-submit]');
        const results = branchInventory.querySelector('[data-stock-results]');
        const rows = branchInventory.querySelector('[data-stock-rows]');
        const empty = branchInventory.querySelector('[data-stock-empty]');

        async function loadBranchInventory() {
            if (!branch.value) {
                rows.replaceChildren(); results.hidden = true; empty.hidden = false;
                empty.textContent = 'Elige una ubicación para consultar su inventario.';
                return;
            }
            submit.disabled = true; submit.textContent = 'Consultando…';
            try {
                const url = new URL(branchStockUrl, window.location.origin);
                url.searchParams.set('sucursalId', branch.value);
                url.searchParams.set('q', search.value.trim());
                const response = await fetch(url, { headers: { Accept: 'application/json' } });
                const body = await response.json();
                if (!response.ok) throw new Error(body.error || 'No se pudo consultar el inventario.');
                rows.replaceChildren();
                body.forEach(p => {
                    const row = document.createElement('tr');
                    const cols = [
                        p.producto,
                        p.codigo || '—',
                        Number(p.existencia).toLocaleString('es-GT'),
                        Number(p.stockMinimo ?? 0).toLocaleString('es-GT'),
                        p.unidad,
                        formatGtDate(p.ultimoMovimientoUtc)
                    ];
                    cols.forEach((value, idx) => {
                        const cell = document.createElement('td');
                        cell.textContent = value;
                        if (idx === 2 && Number(p.stockMinimo ?? 0) > 0 && Number(p.existencia) <= Number(p.stockMinimo))
                            cell.className = 'ti-shortage';
                        row.append(cell);
                    });
                    rows.append(row);
                });
                results.hidden = body.length === 0;
                empty.hidden = body.length > 0;
                empty.textContent = body.length ? '' : 'No hay productos que coincidan con la búsqueda.';
            } catch (error) {
                rows.replaceChildren(); results.hidden = true; empty.hidden = false; empty.textContent = error.message;
            } finally {
                submit.disabled = false; submit.textContent = 'Consultar';
            }
        }
        submit.addEventListener('click', loadBranchInventory);
        search.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); loadBranchInventory(); } });
        branch.addEventListener('change', loadBranchInventory);
        if (branch.value) loadBranchInventory();
    }

    // =========================================================================
    // Chips rápidos para rellenar notas/motivos con un clic
    // =========================================================================
    page.querySelectorAll('[data-fill-input]').forEach(btn => {
        btn.addEventListener('click', () => {
            const form = btn.closest('form');
            const inp = form?.querySelector(`[name="${btn.dataset.fillInput}"]`);
            if (inp) {
                inp.value = btn.dataset.fillValue || '';
                inp.dispatchEvent(new Event('input', { bubbles: true }));
                inp.focus();
            }
        });
    });

    // =========================================================================
    // Filtros instantáneos + buscador del seguimiento de pedidos
    // =========================================================================
    page.querySelectorAll('[data-order-tracker]').forEach(section => {
        const pills = section.querySelectorAll('[data-order-filter]');
        const searchInp = section.querySelector('[data-order-search]');
        const cards = section.querySelectorAll('[data-order-group]');
        let activeFilter = 'todos';

        function applyOrderFilter() {
            const term = (searchInp?.value || '').trim().toLowerCase();
            cards.forEach(card => {
                const matchGroup = activeFilter === 'todos' || card.dataset.orderGroup === activeFilter;
                const matchText = !term || (card.textContent || '').toLowerCase().includes(term);
                card.hidden = !(matchGroup && matchText);
            });
        }

        pills.forEach(pill => {
            pill.addEventListener('click', () => {
                activeFilter = pill.dataset.orderFilter || 'todos';
                pills.forEach(p => p.classList.toggle('is-active', p === pill));
                applyOrderFilter();
            });
        });
        searchInp?.addEventListener('input', applyOrderFilter);
    });

    function roundQty(value) {
        const n = Math.round(Number(value) * 1000) / 1000;
        return Number.isFinite(n) ? n : 0;
    }

    function setCheckState(li, ok, text) {
        if (!li) return;
        li.classList.toggle('is-ok', ok);
        const dot = li.querySelector('.ab-checklist-dot');
        if (dot) dot.textContent = ok ? '✓' : '○';
        const span = li.querySelector('span:last-child');
        if (span && text) span.textContent = text;
    }

    function createEmptyLineNotice(title, description) {
        const box = document.createElement('div');
        box.className = 'ab-line-empty';
        box.innerHTML = '<span class="ab-line-empty-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/></svg></span><div><strong></strong><p></p></div>';
        box.querySelector('strong').textContent = title;
        box.querySelector('p').textContent = description;
        return box;
    }

    // =========================================================================
    // Impresión / PDF y descarga PNG de Constancia de Recepción
    // =========================================================================
    page.querySelectorAll('[data-print-receipt]').forEach(btn => {
        btn.addEventListener('click', () => {
            const wrap = btn.closest('[data-receipt-container]');
            const card = wrap?.querySelector('[data-receipt-voucher]');
            if (!card) { window.print(); return; }
            page.querySelectorAll('[data-receipt-voucher].is-print-target').forEach(el => el.classList.remove('is-print-target'));
            card.classList.add('is-print-target');
            document.body.classList.add('is-printing-receipt');
            const cleanup = () => {
                document.body.classList.remove('is-printing-receipt');
                card.classList.remove('is-print-target');
                window.removeEventListener('afterprint', cleanup);
            };
            window.addEventListener('afterprint', cleanup);
            window.print();
            setTimeout(cleanup, 1500);
        });
    });

    page.querySelectorAll('[data-download-receipt-image]').forEach(btn => {
        btn.addEventListener('click', async () => {
            const wrap = btn.closest('[data-receipt-container]');
            const card = wrap?.querySelector('[data-receipt-voucher]');
            if (!card?.dataset.receiptVoucher) return;
            const data = JSON.parse(card.dataset.receiptVoucher);
            const originalText = btn.textContent;
            btn.disabled = true;
            btn.textContent = 'Generando imagen…';
            try {
                const width = 940;
                const padX = 36;
                const innerW = width - padX * 2;
                const scale = 2;

                const drawRounded = (ctx, x, y, w, h, r) => {
                    ctx.beginPath();
                    if (typeof ctx.roundRect === 'function') ctx.roundRect(x, y, w, h, r);
                    else ctx.rect(x, y, w, h);
                };

                const wrapLines = (ctx, text, maxW) => {
                    const words = String(text || '').split(/\s+/).filter(Boolean);
                    if (!words.length) return [''];
                    const lines = [];
                    let cur = words[0];
                    for (let i = 1; i < words.length; i++) {
                        const test = cur + ' ' + words[i];
                        if (ctx.measureText(test).width <= maxW) cur = test;
                        else { lines.push(cur); cur = words[i]; }
                    }
                    lines.push(cur);
                    return lines;
                };

                const loadLogo = url => new Promise(resolve => {
                    const img = new Image();
                    img.crossOrigin = 'anonymous';
                    img.onload = () => resolve(img);
                    img.onerror = () => resolve(null);
                    img.src = url;
                });

                const logo = await loadLogo(data.logoUrl || '/img/sistemi-restaurante-icon.png');
                const mctx = document.createElement('canvas').getContext('2d');

                const bannerH = 114;
                const routeH = 68;
                const tileGap = 12;
                const tileW = (innerW - tileGap) / 2;
                const tiles = [
                    { label: 'RECIBIDO POR', value: data.recibidoPor || 'Usuario' },
                    { label: 'FECHA Y HORA', value: data.diaYHora || '' },
                    { label: 'PEDIDO VINCULADO', value: data.pedidoFolio || 'Traslado directo' },
                    { label: 'ESTADO', value: data.estado || 'Recibido' }
                ];
                mctx.font = '600 17px "Segoe UI", Arial, sans-serif';
                const tileWrapped = tiles.map(t => ({ ...t, lines: wrapLines(mctx, t.value, tileW - 30) }));
                const row1TileH = Math.max(62, Math.max(tileWrapped[0].lines.length, tileWrapped[1].lines.length) * 23 + 38);
                const row2TileH = Math.max(62, Math.max(tileWrapped[2].lines.length, tileWrapped[3].lines.length) * 23 + 38);

                let noteLines = [];
                let noteH = 0;
                if (data.observacion) {
                    mctx.font = '500 15px "Segoe UI", Arial, sans-serif';
                    noteLines = wrapLines(mctx, `OBSERVACIÓN: ${data.observacion}`, innerW - 36);
                    noteH = noteLines.length * 22 + 22;
                }

                const colW1 = Math.round(innerW * 0.38);
                const colW2 = Math.round(innerW * 0.14);
                const colW3 = Math.round(innerW * 0.14);
                const colW4 = innerW - colW1 - colW2 - colW3;
                const cellPadX = 14;
                const cellPadY = 12;
                const rowLineH = 21;
                const tableHeaderH = 42;
                const tableFootH = 44;

                const rowMetrics = (data.items || []).map(item => {
                    mctx.font = '600 15px "Segoe UI", Arial, sans-serif';
                    const l1 = wrapLines(mctx, `${item.producto} (${item.presentacion})`, colW1 - cellPadX * 2);
                    mctx.font = '500 14px "Segoe UI", Arial, sans-serif';
                    const l4 = wrapLines(mctx, item.diferencia || 'Completo', colW4 - cellPadX * 2);
                    const maxLines = Math.max(l1.length, l4.length, 1);
                    const h = Math.max(44, maxLines * rowLineH + cellPadY * 2);
                    return { ...item, l1, l4, h };
                });

                const rowsTotalH = rowMetrics.reduce((s, r) => s + r.h, 0);
                const totalH = 12 + bannerH + 22 + routeH + 14 + row1TileH + tileGap + row2TileH
                    + (noteH ? 12 + noteH : 0)
                    + 24 + 30 + tableHeaderH + rowsTotalH + tableFootH + 66;

                const canvas = document.createElement('canvas');
                canvas.width = width * scale;
                canvas.height = totalH * scale;
                const ctx = canvas.getContext('2d');
                ctx.scale(scale, scale);

                ctx.fillStyle = '#ffffff';
                ctx.fillRect(0, 0, width, totalH);

                ctx.save();
                drawRounded(ctx, 6, 6, width - 12, totalH - 12, 16);
                ctx.fillStyle = '#ffffff';
                ctx.fill();
                ctx.clip();

                // Línea de acento superior minimalista
                ctx.fillStyle = '#0d7a5a';
                ctx.fillRect(6, 6, width - 12, 4);

                // Encabezado blanco limpio con divisor fino
                const headTop = 10;
                const logoBoxX = padX;
                const logoBoxY = headTop + (bannerH - 56) / 2;
                drawRounded(ctx, logoBoxX, logoBoxY, 56, 56, 12);
                ctx.fillStyle = '#f7faf9';
                ctx.fill();
                ctx.strokeStyle = '#e4ece9';
                ctx.lineWidth = 1;
                ctx.stroke();
                if (logo) ctx.drawImage(logo, logoBoxX + 9, logoBoxY + 9, 38, 38);

                const titleX = logoBoxX + 72;
                ctx.textBaseline = 'top';
                ctx.textAlign = 'left';
                ctx.fillStyle = '#778e99';
                ctx.font = '700 11px "Segoe UI", Arial, sans-serif';
                ctx.fillText('SISTEMI POS', titleX, headTop + 16);

                ctx.fillStyle = '#112630';
                ctx.font = '700 25px "Segoe UI", Arial, sans-serif';
                ctx.fillText('Constancia de Recepción', titleX, headTop + 32);

                const pillText = `ENTREGA #${data.entregaNum || 1} · RECEPCIÓN EN SUCURSAL`;
                ctx.font = '700 11px "Segoe UI", Arial, sans-serif';
                const pillW = ctx.measureText(pillText).width + 20;
                drawRounded(ctx, titleX, headTop + 67, pillW, 22, 11);
                ctx.fillStyle = '#eef7f4';
                ctx.fill();
                ctx.strokeStyle = '#d4ebe2';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.fillStyle = '#0d7a5a';
                ctx.textBaseline = 'middle';
                ctx.fillText(pillText, titleX + 10, headTop + 78);

                ctx.font = '800 20px "Segoe UI", Arial, sans-serif';
                const folioW = Math.max(185, ctx.measureText(data.folio || '').width + 36);
                const folioX = width - padX - folioW;
                const folioY = headTop + (bannerH - 60) / 2;
                drawRounded(ctx, folioX, folioY, folioW, 60, 11);
                ctx.fillStyle = '#f8fbfa';
                ctx.fill();
                ctx.strokeStyle = '#e4ece9';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.textAlign = 'right';
                ctx.textBaseline = 'top';
                ctx.fillStyle = '#738a95';
                ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                ctx.fillText(data.pedidoFolio ? `PEDIDO ${data.pedidoFolio}` : 'TRASLADO', folioX + folioW - 15, folioY + 11);
                ctx.fillStyle = '#0d7a5a';
                ctx.font = '800 20px "Segoe UI", Arial, sans-serif';
                ctx.fillText(data.folio || '', folioX + folioW - 15, folioY + 28);

                ctx.strokeStyle = '#edf2f0';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(6, headTop + bannerH);
                ctx.lineTo(width - 6, headTop + bannerH);
                ctx.stroke();

                // Ruta minimalista
                let curY = headTop + bannerH + 20;
                drawRounded(ctx, padX, curY, innerW, routeH, 11);
                ctx.fillStyle = '#fafcfb';
                ctx.fill();
                ctx.strokeStyle = '#e8f0ed';
                ctx.lineWidth = 1;
                ctx.stroke();

                ctx.textAlign = 'left';
                ctx.textBaseline = 'top';
                ctx.fillStyle = '#748b96';
                ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                ctx.fillText('ORIGEN / DESPACHÓ', padX + 18, curY + 13);
                ctx.fillStyle = '#142b37';
                ctx.font = '700 18px "Segoe UI", Arial, sans-serif';
                ctx.fillText(data.origen || '', padX + 18, curY + 31);

                const arrowCx = width / 2;
                const arrowCy = curY + routeH / 2;
                ctx.beginPath();
                ctx.arc(arrowCx, arrowCy, 16, 0, Math.PI * 2);
                ctx.fillStyle = '#eaf6f1';
                ctx.fill();
                ctx.strokeStyle = '#cfe7de';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.fillStyle = '#0d7a5a';
                ctx.font = '700 17px "Segoe UI", Arial, sans-serif';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText('→', arrowCx, arrowCy);

                ctx.textAlign = 'left';
                ctx.textBaseline = 'top';
                ctx.fillStyle = '#748b96';
                ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                ctx.fillText('RECIBIDO EN SUCURSAL', arrowCx + 36, curY + 13);
                ctx.fillStyle = '#142b37';
                ctx.font = '700 18px "Segoe UI", Arial, sans-serif';
                ctx.fillText(data.destino || '', arrowCx + 36, curY + 31);

                // Metadatos 2x2 minimalistas
                curY += routeH + 14;
                const drawMetaTile = (x, y, w, h, tile) => {
                    drawRounded(ctx, x, y, w, h, 10);
                    ctx.fillStyle = '#ffffff';
                    ctx.fill();
                    ctx.strokeStyle = '#edf2f0';
                    ctx.lineWidth = 1;
                    ctx.stroke();
                    ctx.textAlign = 'left';
                    ctx.textBaseline = 'top';
                    ctx.fillStyle = '#768d98';
                    ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                    ctx.fillText(tile.label, x + 15, y + 11);
                    ctx.fillStyle = '#162e3d';
                    ctx.font = '600 16px "Segoe UI", Arial, sans-serif';
                    tile.lines.forEach((ln, idx) => ctx.fillText(ln, x + 15, y + 29 + idx * 23));
                };
                drawMetaTile(padX, curY, tileW, row1TileH, tileWrapped[0]);
                drawMetaTile(padX + tileW + tileGap, curY, tileW, row1TileH, tileWrapped[1]);
                curY += row1TileH + tileGap;
                drawMetaTile(padX, curY, tileW, row2TileH, tileWrapped[2]);
                drawMetaTile(padX + tileW + tileGap, curY, tileW, row2TileH, tileWrapped[3]);
                curY += row2TileH;

                if (noteH > 0) {
                    curY += 12;
                    drawRounded(ctx, padX, curY, innerW, noteH, 10);
                    ctx.fillStyle = '#fafcfb';
                    ctx.fill();
                    ctx.strokeStyle = '#e6eeeb';
                    ctx.lineWidth = 1;
                    ctx.stroke();
                    ctx.fillStyle = '#0d7a5a';
                    ctx.fillRect(padX, curY + 1, 3.5, noteH - 2);
                    ctx.fillStyle = '#2d4350';
                    ctx.font = '500 15px "Segoe UI", Arial, sans-serif';
                    ctx.textAlign = 'left';
                    ctx.textBaseline = 'top';
                    noteLines.forEach((ln, idx) => ctx.fillText(ln, padX + 16, curY + 11 + idx * 22));
                    curY += noteH;
                }

                curY += 22;
                ctx.fillStyle = '#162e3c';
                ctx.font = '700 16px "Segoe UI", Arial, sans-serif';
                ctx.textAlign = 'left';
                ctx.textBaseline = 'middle';
                ctx.fillText('Detalle de mercadería recibida', padX, curY + 10);

                curY += 30;
                const x1 = padX;
                const x2 = x1 + colW1;
                const x3 = x2 + colW2;
                const x4 = x3 + colW3;
                const tableFullH = tableHeaderH + rowsTotalH + tableFootH;

                ctx.save();
                drawRounded(ctx, x1, curY, innerW, tableFullH, 10);
                ctx.clip();

                // Header claro minimalista
                ctx.fillStyle = '#f6f9f8';
                ctx.fillRect(x1, curY, innerW, tableHeaderH);
                ctx.strokeStyle = '#e3ece9';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(x1, curY + tableHeaderH);
                ctx.lineTo(x1 + innerW, curY + tableHeaderH);
                ctx.stroke();

                ctx.fillStyle = '#5d7480';
                ctx.font = '700 12px "Segoe UI", Arial, sans-serif';
                ctx.textBaseline = 'middle';
                ctx.textAlign = 'left';
                ctx.fillText('PRODUCTO', x1 + cellPadX, curY + tableHeaderH / 2);
                ctx.textAlign = 'center';
                ctx.fillText('SOLICITADO', x2 + colW2 / 2, curY + tableHeaderH / 2);
                ctx.fillText('RECIBIDO', x3 + colW3 / 2, curY + tableHeaderH / 2);
                ctx.textAlign = 'left';
                ctx.fillText('ESTADO / DIFERENCIA', x4 + cellPadX, curY + tableHeaderH / 2);

                let rowY = curY + tableHeaderH;
                rowMetrics.forEach((rm, idx) => {
                    ctx.fillStyle = '#ffffff';
                    ctx.fillRect(x1, rowY, innerW, rm.h);
                    if (idx > 0) {
                        ctx.strokeStyle = '#eff4f2';
                        ctx.lineWidth = 1;
                        ctx.beginPath();
                        ctx.moveTo(x1, rowY);
                        ctx.lineTo(x1 + innerW, rowY);
                        ctx.stroke();
                    }

                    ctx.textBaseline = 'top';
                    ctx.textAlign = 'left';
                    ctx.fillStyle = '#162c3a';
                    ctx.font = '600 15px "Segoe UI", Arial, sans-serif';
                    rm.l1.forEach((ln, i) => ctx.fillText(ln, x1 + cellPadX, rowY + cellPadY + i * rowLineH));

                    ctx.textAlign = 'center';
                    ctx.fillStyle = '#526a77';
                    ctx.font = '600 16px "Segoe UI", Arial, sans-serif';
                    ctx.fillText(String(rm.solicitado || '0'), x2 + colW2 / 2, rowY + cellPadY);

                    ctx.fillStyle = '#0d7a5a';
                    ctx.font = '700 17px "Segoe UI", Arial, sans-serif';
                    ctx.fillText(String(rm.recibido || '0'), x3 + colW3 / 2, rowY + cellPadY);

                    ctx.textAlign = 'left';
                    ctx.fillStyle = rm.tieneDiferencia ? '#8c5300' : '#13733c';
                    ctx.font = '600 14px "Segoe UI", Arial, sans-serif';
                    rm.l4.forEach((ln, i) => ctx.fillText(ln, x4 + cellPadX, rowY + cellPadY + i * rowLineH));
                    rowY += rm.h;
                });

                ctx.fillStyle = '#f7faf9';
                ctx.fillRect(x1, rowY, innerW, tableFootH);
                ctx.strokeStyle = '#dce8e4';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(x1, rowY);
                ctx.lineTo(x1 + innerW, rowY);
                ctx.stroke();
                ctx.textBaseline = 'middle';
                ctx.textAlign = 'left';
                ctx.fillStyle = '#1c3440';
                ctx.font = '700 15px "Segoe UI", Arial, sans-serif';
                ctx.fillText('Total recibido en buen estado', x1 + cellPadX, rowY + tableFootH / 2);
                ctx.textAlign = 'center';
                ctx.fillStyle = '#0d7a5a';
                ctx.font = '700 17px "Segoe UI", Arial, sans-serif';
                ctx.fillText(String(data.totalRecibido || '0'), x3 + colW3 / 2, rowY + tableFootH / 2);
                ctx.restore();

                drawRounded(ctx, x1, curY, innerW, tableFullH, 10);
                ctx.strokeStyle = '#e6eeeb';
                ctx.lineWidth = 1;
                ctx.stroke();

                // Pie minimalista sin firmas
                const footLineY = curY + tableFullH + 20;
                ctx.strokeStyle = '#edf2f0';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(padX, footLineY);
                ctx.lineTo(width - padX, footLineY);
                ctx.stroke();

                ctx.fillStyle = '#8297a3';
                ctx.font = '500 14px "Segoe UI", Arial, sans-serif';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText('Constancia de recibido · SISTEMI POS', width / 2, footLineY + 22);

                ctx.restore();

                drawRounded(ctx, 6, 6, width - 12, totalH - 12, 16);
                ctx.strokeStyle = '#e3ece9';
                ctx.lineWidth = 1.2;
                ctx.stroke();

                const link = document.createElement('a');
                link.download = `Constancia-Recibido-${data.folio || 'traslado'}-E${data.entregaNum || 1}.png`;
                link.href = canvas.toDataURL('image/png');
                link.click();
            } finally {
                btn.disabled = false;
                btn.textContent = originalText;
            }
        });
    });

    // =========================================================================
    // Impresión y descarga en imagen PNG del comprobante de Pedido (minimalista)
    // =========================================================================
    page.querySelectorAll('[data-print-order]').forEach(btn => {
        btn.addEventListener('click', () => window.print());
    });

    page.querySelectorAll('[data-download-order-image]').forEach(btn => {
        btn.addEventListener('click', async () => {
            const card = page.querySelector('[data-order-voucher]');
            if (!card?.dataset.orderVoucher) return;
            const data = JSON.parse(card.dataset.orderVoucher);
            const originalText = btn.textContent;
            btn.disabled = true;
            btn.textContent = 'Generando imagen…';
            try {
                const width = 940;
                const padX = 36;
                const innerW = width - padX * 2;
                const scale = 2;

                const drawRounded = (ctx, x, y, w, h, r) => {
                    ctx.beginPath();
                    if (typeof ctx.roundRect === 'function') ctx.roundRect(x, y, w, h, r);
                    else ctx.rect(x, y, w, h);
                };

                const wrapLines = (ctx, text, maxW) => {
                    const words = String(text || '').split(/\s+/).filter(Boolean);
                    if (!words.length) return [''];
                    const lines = [];
                    let cur = words[0];
                    for (let i = 1; i < words.length; i++) {
                        const test = cur + ' ' + words[i];
                        if (ctx.measureText(test).width <= maxW) cur = test;
                        else { lines.push(cur); cur = words[i]; }
                    }
                    lines.push(cur);
                    return lines;
                };

                const loadLogo = url => new Promise(resolve => {
                    const img = new Image();
                    img.crossOrigin = 'anonymous';
                    img.onload = () => resolve(img);
                    img.onerror = () => resolve(null);
                    img.src = url;
                });

                const logo = await loadLogo(data.logoUrl || '/img/sistemi-restaurante-icon.png');
                const mctx = document.createElement('canvas').getContext('2d');

                const bannerH = 114;
                const routeH = 68;
                const tileGap = 12;
                const tileW = (innerW - tileGap) / 2;
                const tiles = [
                    { label: 'TIPO DE PEDIDO', value: data.tipoPedido || 'Pedido de sucursal a bodega' },
                    { label: 'REALIZADO POR (USUARIO)', value: data.solicitadoPor || 'Usuario' },
                    { label: 'DÍA Y HORA', value: data.diaYHora || '' },
                    { label: 'ENTREGA EN', value: data.entregaEn || 'Tienda' }
                ];
                mctx.font = '600 17px "Segoe UI", Arial, sans-serif';
                const tileWrapped = tiles.map(t => ({ ...t, lines: wrapLines(mctx, t.value, tileW - 30) }));
                const row1TileH = Math.max(62, Math.max(tileWrapped[0].lines.length, tileWrapped[1].lines.length) * 23 + 38);
                const row2TileH = Math.max(62, Math.max(tileWrapped[2].lines.length, tileWrapped[3].lines.length) * 23 + 38);

                let editedLines = [];
                let editedH = 0;
                if (data.editadoDiaYHora) {
                    mctx.font = '600 15px "Segoe UI", Arial, sans-serif';
                    editedLines = wrapLines(mctx, `PEDIDO EDITADO · Editado por ${data.editadoPor || 'Usuario'} el ${data.editadoDiaYHora}`, innerW - 36);
                    editedH = editedLines.length * 22 + 22;
                }

                let noteLines = [];
                let noteH = 0;
                if (data.observacion) {
                    mctx.font = '500 15px "Segoe UI", Arial, sans-serif';
                    noteLines = wrapLines(mctx, `OBSERVACIÓN: ${data.observacion}`, innerW - 36);
                    noteH = noteLines.length * 22 + 22;
                }

                const colW1 = Math.round(innerW * 0.52);
                const colW2 = Math.round(innerW * 0.28);
                const colW3 = innerW - colW1 - colW2;
                const cellPadX = 16;
                const cellPadY = 12;
                const rowLineH = 22;
                const tableHeaderH = 42;
                const tableFootH = 44;

                const rowMetrics = (data.items || []).map(item => {
                    mctx.font = '600 16px "Segoe UI", Arial, sans-serif';
                    const l1 = wrapLines(mctx, item.producto, colW1 - cellPadX * 2);
                    mctx.font = '500 16px "Segoe UI", Arial, sans-serif';
                    const l2 = wrapLines(mctx, item.presentacion, colW2 - cellPadX * 2);
                    const l3 = wrapLines(mctx, item.cantidad, colW3 - cellPadX * 2);
                    const maxLines = Math.max(l1.length, l2.length, l3.length);
                    const h = Math.max(44, maxLines * rowLineH + cellPadY * 2);
                    return { l1, l2, l3, h };
                });

                const rowsTotalH = rowMetrics.reduce((s, r) => s + r.h, 0);
                const totalH = 12 + bannerH + 22 + routeH + 14 + row1TileH + tileGap + row2TileH
                    + (editedH ? 12 + editedH : 0)
                    + (noteH ? 12 + noteH : 0)
                    + 24 + 30 + tableHeaderH + rowsTotalH + tableFootH + 66;

                const canvas = document.createElement('canvas');
                canvas.width = width * scale;
                canvas.height = totalH * scale;
                const ctx = canvas.getContext('2d');
                ctx.scale(scale, scale);

                ctx.fillStyle = '#ffffff';
                ctx.fillRect(0, 0, width, totalH);

                ctx.save();
                drawRounded(ctx, 6, 6, width - 12, totalH - 12, 16);
                ctx.fillStyle = '#ffffff';
                ctx.fill();
                ctx.clip();

                // Línea superior minimalista
                ctx.fillStyle = '#0d7a5a';
                ctx.fillRect(6, 6, width - 12, 4);

                const headTop = 10;
                const logoBoxX = padX;
                const logoBoxY = headTop + (bannerH - 56) / 2;
                drawRounded(ctx, logoBoxX, logoBoxY, 56, 56, 12);
                ctx.fillStyle = '#f7faf9';
                ctx.fill();
                ctx.strokeStyle = '#e4ece9';
                ctx.lineWidth = 1;
                ctx.stroke();
                if (logo) ctx.drawImage(logo, logoBoxX + 9, logoBoxY + 9, 38, 38);

                const titleX = logoBoxX + 72;
                ctx.textBaseline = 'top';
                ctx.textAlign = 'left';
                ctx.fillStyle = '#778e99';
                ctx.font = '700 11px "Segoe UI", Arial, sans-serif';
                ctx.fillText('SISTEMI POS', titleX, headTop + 16);

                ctx.fillStyle = '#112630';
                ctx.font = '700 26px "Segoe UI", Arial, sans-serif';
                ctx.fillText('Orden de Pedido', titleX, headTop + 32);

                const pillText = 'PEDIDO DE SUCURSAL A BODEGA';
                ctx.font = '700 11px "Segoe UI", Arial, sans-serif';
                const pillW = ctx.measureText(pillText).width + 20;
                drawRounded(ctx, titleX, headTop + 67, pillW, 22, 11);
                ctx.fillStyle = '#eef7f4';
                ctx.fill();
                ctx.strokeStyle = '#d4ebe2';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.fillStyle = '#0d7a5a';
                ctx.textBaseline = 'middle';
                ctx.fillText(pillText, titleX + 10, headTop + 78);

                ctx.font = '800 22px "Segoe UI", Arial, sans-serif';
                const folioW = Math.max(170, ctx.measureText(data.folio || '').width + 38);
                const folioX = width - padX - folioW;
                const folioY = headTop + (bannerH - 60) / 2;
                drawRounded(ctx, folioX, folioY, folioW, 60, 11);
                ctx.fillStyle = '#f8fbfa';
                ctx.fill();
                ctx.strokeStyle = '#e4ece9';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.textAlign = 'right';
                ctx.textBaseline = 'top';
                ctx.fillStyle = '#738a95';
                ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                ctx.fillText('ID PEDIDO', folioX + folioW - 15, folioY + 11);
                ctx.fillStyle = '#0d7a5a';
                ctx.font = '800 22px "Segoe UI", Arial, sans-serif';
                ctx.fillText(data.folio || '', folioX + folioW - 15, folioY + 26);

                ctx.strokeStyle = '#edf2f0';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(6, headTop + bannerH);
                ctx.lineTo(width - 6, headTop + bannerH);
                ctx.stroke();

                // Ruta Sucursal -> Bodega Central
                let curY = headTop + bannerH + 20;
                drawRounded(ctx, padX, curY, innerW, routeH, 11);
                ctx.fillStyle = '#fafcfb';
                ctx.fill();
                ctx.strokeStyle = '#e8f0ed';
                ctx.lineWidth = 1;
                ctx.stroke();

                ctx.textAlign = 'left';
                ctx.textBaseline = 'top';
                ctx.fillStyle = '#748b96';
                ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                ctx.fillText('SUCURSAL SOLICITANTE', padX + 18, curY + 13);
                ctx.fillStyle = '#142b37';
                ctx.font = '700 18px "Segoe UI", Arial, sans-serif';
                ctx.fillText(data.sucursal || '', padX + 18, curY + 31);

                const arrowCx = width / 2;
                const arrowCy = curY + routeH / 2;
                ctx.beginPath();
                ctx.arc(arrowCx, arrowCy, 16, 0, Math.PI * 2);
                ctx.fillStyle = '#eaf6f1';
                ctx.fill();
                ctx.strokeStyle = '#cfe7de';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.fillStyle = '#0d7a5a';
                ctx.font = '700 17px "Segoe UI", Arial, sans-serif';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText('→', arrowCx, arrowCy);

                ctx.textAlign = 'left';
                ctx.textBaseline = 'top';
                ctx.fillStyle = '#748b96';
                ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                ctx.fillText('DESTINO / BODEGA', arrowCx + 36, curY + 13);
                ctx.fillStyle = '#142b37';
                ctx.font = '700 18px "Segoe UI", Arial, sans-serif';
                ctx.fillText(data.proveedor || 'BODEGA CENTRAL', arrowCx + 36, curY + 31);

                // Grid 2x2 de metadatos minimalistas
                curY += routeH + 14;
                const drawMetaTile = (x, y, w, h, tile) => {
                    drawRounded(ctx, x, y, w, h, 10);
                    ctx.fillStyle = '#ffffff';
                    ctx.fill();
                    ctx.strokeStyle = '#edf2f0';
                    ctx.lineWidth = 1;
                    ctx.stroke();
                    ctx.textAlign = 'left';
                    ctx.textBaseline = 'top';
                    ctx.fillStyle = '#768d98';
                    ctx.font = '700 10px "Segoe UI", Arial, sans-serif';
                    ctx.fillText(tile.label, x + 15, y + 11);
                    ctx.fillStyle = '#162e3d';
                    ctx.font = '600 16px "Segoe UI", Arial, sans-serif';
                    tile.lines.forEach((ln, idx) => ctx.fillText(ln, x + 15, y + 29 + idx * 23));
                };
                drawMetaTile(padX, curY, tileW, row1TileH, tileWrapped[0]);
                drawMetaTile(padX + tileW + tileGap, curY, tileW, row1TileH, tileWrapped[1]);
                curY += row1TileH + tileGap;
                drawMetaTile(padX, curY, tileW, row2TileH, tileWrapped[2]);
                drawMetaTile(padX + tileW + tileGap, curY, tileW, row2TileH, tileWrapped[3]);
                curY += row2TileH;

                if (editedH > 0) {
                    curY += 12;
                    drawRounded(ctx, padX, curY, innerW, editedH, 10);
                    ctx.fillStyle = '#fffbf2';
                    ctx.fill();
                    ctx.strokeStyle = '#efe0bd';
                    ctx.lineWidth = 1;
                    ctx.stroke();
                    ctx.fillStyle = '#63440a';
                    ctx.font = '600 15px "Segoe UI", Arial, sans-serif';
                    ctx.textAlign = 'left';
                    ctx.textBaseline = 'top';
                    editedLines.forEach((ln, idx) => ctx.fillText(ln, padX + 16, curY + 11 + idx * 22));
                    curY += editedH;
                }

                if (noteH > 0) {
                    curY += 12;
                    drawRounded(ctx, padX, curY, innerW, noteH, 10);
                    ctx.fillStyle = '#fafcfb';
                    ctx.fill();
                    ctx.strokeStyle = '#e6eeeb';
                    ctx.lineWidth = 1;
                    ctx.stroke();
                    ctx.fillStyle = '#0d7a5a';
                    ctx.fillRect(padX, curY + 1, 3.5, noteH - 2);
                    ctx.fillStyle = '#2d4350';
                    ctx.font = '500 15px "Segoe UI", Arial, sans-serif';
                    ctx.textAlign = 'left';
                    ctx.textBaseline = 'top';
                    noteLines.forEach((ln, idx) => ctx.fillText(ln, padX + 16, curY + 11 + idx * 22));
                    curY += noteH;
                }

                // Encabezado sección productos
                curY += 22;
                ctx.fillStyle = '#162e3c';
                ctx.font = '700 16px "Segoe UI", Arial, sans-serif';
                ctx.textAlign = 'left';
                ctx.textBaseline = 'middle';
                ctx.fillText('Productos solicitados', padX, curY + 10);

                const badgeTxt = `${(data.items || []).length} producto(s)`;
                ctx.font = '600 12px "Segoe UI", Arial, sans-serif';
                const badgeW = ctx.measureText(badgeTxt).width + 20;
                drawRounded(ctx, width - padX - badgeW, curY - 1, badgeW, 23, 12);
                ctx.fillStyle = '#f4f8f7';
                ctx.fill();
                ctx.strokeStyle = '#e3ece9';
                ctx.lineWidth = 1;
                ctx.stroke();
                ctx.fillStyle = '#4f6a77';
                ctx.textAlign = 'center';
                ctx.fillText(badgeTxt, width - padX - badgeW / 2, curY + 10.5);

                // Tabla minimalista
                curY += 30;
                const x1 = padX;
                const x2 = x1 + colW1;
                const x3 = x2 + colW2;
                const tableFullH = tableHeaderH + rowsTotalH + tableFootH;

                ctx.save();
                drawRounded(ctx, x1, curY, innerW, tableFullH, 10);
                ctx.clip();

                ctx.fillStyle = '#f6f9f8';
                ctx.fillRect(x1, curY, innerW, tableHeaderH);
                ctx.strokeStyle = '#e3ece9';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(x1, curY + tableHeaderH);
                ctx.lineTo(x1 + innerW, curY + tableHeaderH);
                ctx.stroke();

                ctx.fillStyle = '#5d7480';
                ctx.font = '700 12px "Segoe UI", Arial, sans-serif';
                ctx.textBaseline = 'middle';
                ctx.textAlign = 'left';
                ctx.fillText('PRODUCTO', x1 + cellPadX, curY + tableHeaderH / 2);
                ctx.fillText('PRESENTACIÓN', x2 + cellPadX, curY + tableHeaderH / 2);
                ctx.textAlign = 'center';
                ctx.fillText('CANTIDAD', x3 + colW3 / 2, curY + tableHeaderH / 2);

                let rowY = curY + tableHeaderH;
                rowMetrics.forEach((rm, idx) => {
                    ctx.fillStyle = '#ffffff';
                    ctx.fillRect(x1, rowY, innerW, rm.h);
                    if (idx > 0) {
                        ctx.strokeStyle = '#eff4f2';
                        ctx.lineWidth = 1;
                        ctx.beginPath();
                        ctx.moveTo(x1, rowY);
                        ctx.lineTo(x1 + innerW, rowY);
                        ctx.stroke();
                    }

                    ctx.textBaseline = 'top';
                    ctx.textAlign = 'left';
                    ctx.fillStyle = '#162c3a';
                    ctx.font = '600 16px "Segoe UI", Arial, sans-serif';
                    rm.l1.forEach((ln, i) => ctx.fillText(ln, x1 + cellPadX, rowY + cellPadY + i * rowLineH));
                    ctx.fillStyle = '#536b78';
                    ctx.font = '500 16px "Segoe UI", Arial, sans-serif';
                    rm.l2.forEach((ln, i) => ctx.fillText(ln, x2 + cellPadX, rowY + cellPadY + i * rowLineH));
                    ctx.fillStyle = '#0d7a5a';
                    ctx.font = '700 17px "Segoe UI", Arial, sans-serif';
                    ctx.textAlign = 'center';
                    rm.l3.forEach((ln, i) => ctx.fillText(ln, x3 + colW3 / 2, rowY + cellPadY + i * rowLineH));
                    rowY += rm.h;
                });

                ctx.fillStyle = '#f7faf9';
                ctx.fillRect(x1, rowY, innerW, tableFootH);
                ctx.strokeStyle = '#dce8e4';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(x1, rowY);
                ctx.lineTo(x1 + innerW, rowY);
                ctx.stroke();
                ctx.textBaseline = 'middle';
                ctx.textAlign = 'left';
                ctx.fillStyle = '#1c3440';
                ctx.font = '700 15px "Segoe UI", Arial, sans-serif';
                ctx.fillText('Total de unidades solicitadas', x1 + cellPadX, rowY + tableFootH / 2);
                ctx.textAlign = 'center';
                ctx.fillStyle = '#0d7a5a';
                ctx.font = '700 17px "Segoe UI", Arial, sans-serif';
                ctx.fillText(String(data.totalUnidades || ''), x3 + colW3 / 2, rowY + tableFootH / 2);
                ctx.restore();

                drawRounded(ctx, x1, curY, innerW, tableFullH, 10);
                ctx.strokeStyle = '#e6eeeb';
                ctx.lineWidth = 1;
                ctx.stroke();

                const footLineY = curY + tableFullH + 20;
                ctx.strokeStyle = '#edf2f0';
                ctx.lineWidth = 1;
                ctx.beginPath();
                ctx.moveTo(padX, footLineY);
                ctx.lineTo(width - padX, footLineY);
                ctx.stroke();

                ctx.fillStyle = '#8297a3';
                ctx.font = '500 14px "Segoe UI", Arial, sans-serif';
                ctx.textAlign = 'center';
                ctx.textBaseline = 'middle';
                ctx.fillText('Gracias por su pedido · SISTEMI POS', width / 2, footLineY + 22);

                ctx.restore();

                drawRounded(ctx, 6, 6, width - 12, totalH - 12, 16);
                ctx.strokeStyle = '#e3ece9';
                ctx.lineWidth = 1.2;
                ctx.stroke();

                const link = document.createElement('a');
                link.download = `Pedido-${data.folio || 'orden'}.png`;
                link.href = canvas.toDataURL('image/png');
                link.click();
            } finally {
                btn.disabled = false;
                btn.textContent = originalText;
            }
        });
    });

    // =========================================================================
    // Orden de pedido a Bodega Central (tabla limpia + modal Catálogo de Productos)
    // =========================================================================
    page.querySelectorAll('[data-pedido-form]').forEach(form => {
        const catalogJson = form.dataset.catalog;
        const catalog = catalogJson ? JSON.parse(catalogJson) : [];
        const preloadJson = form.dataset.preloadItems;
        const preloadItems = preloadJson ? JSON.parse(preloadJson) : [];
        const catalogModal = page.querySelector('[data-catalog-modal]');
        const openModalBtn = form.querySelector('[data-open-catalog-modal]');
        const closeModalBtn = catalogModal?.querySelector('[data-close-catalog-modal]');
        const search = catalogModal?.querySelector('[data-pedido-search]') || form.querySelector('[data-pedido-search]');
        const results = catalogModal?.querySelector('[data-pedido-results]') || form.querySelector('[data-pedido-results]');
        const listEl = form.querySelector('[data-pedido-items]');
        const countEl = form.querySelector('[data-pedido-count]');
        const unitsEl = form.querySelector('[data-pedido-units]');
        const clearBtn = form.querySelector('[data-pedido-clear]');
        const branchSelect = form.querySelector('[data-pedido-branch-select]');
        const suggestLowBtn = form.querySelector('[data-pedido-suggest-low]');
        const suggestFeedback = form.querySelector('[data-pedido-suggest-feedback]');
        const submitBtn = form.querySelector('[data-pedido-submit]');
        const errorBox = form.querySelector('[data-pedido-error]');
        if (!listEl) return;

        const catalogById = new Map(catalog.map(c => [c.id, c]));
        const selected = new Map();
        let flashId = null;
        let focusProductId = null;
        let submitting = false;

        const getPresentation = p => (p.presentacion || p.unidad || 'UNIDAD').toString().trim().toUpperCase();

        const showError = msg => {
            if (!errorBox) return;
            errorBox.textContent = msg || '';
            errorBox.hidden = !msg;
        };

        const showSuggestFeedback = msg => {
            if (!suggestFeedback) return;
            suggestFeedback.textContent = msg || '';
            suggestFeedback.hidden = !msg;
        };

        const posDraft = form.dataset.posKey ? window.pedidoBodegaPos(form, selected, catalogById, showError) : null;

        function updateSummary() {
            posDraft?.save();
            const totalItems = selected.size;
            let totalUnits = 0;
            selected.forEach(p => {
                const qty = Number(p.qty);
                if (Number.isFinite(qty) && qty > 0) totalUnits += qty * (p.packFactor || 1);
            });
            totalUnits = roundQty(totalUnits);
            if (countEl) countEl.textContent = String(totalItems);
            if (unitsEl) unitsEl.textContent = totalUnits.toLocaleString('es-GT');
            if (clearBtn) clearBtn.hidden = totalItems === 0;
        }

        function removeItem(productId) {
            selected.delete(productId);
            showError('');
            renderRows();
        }

        function addFromCatalog(product, presetQty = '') {
            if (!product?.id) return;
            if (!selected.has(product.id)) {
                selected.set(product.id, {
                    ...product,
                    presentacion: getPresentation(product),
                    qty: presetQty !== '' ? String(roundQty(presetQty)) : ''
                });
            }
            flashId = product.id;
            focusProductId = product.id;
            showError('');
            if (catalogModal?.open) catalogModal.close();
            renderRows();
            setTimeout(() => { flashId = null; }, 1200);
        }

        function renderCatalogRows() {
            if (!results) return;
            const term = (search?.value || '').trim().toLowerCase();
            const matches = catalog
                .filter(p => !term
                    || (p.nombre || '').toLowerCase().includes(term)
                    || getPresentation(p).toLowerCase().includes(term)
                    || (p.codigo || '').toLowerCase().includes(term)
                    || (p.codigoBarras || '').toLowerCase().includes(term))
                .slice(0, 120);

            results.replaceChildren();
            if (!matches.length) {
                const tr = document.createElement('tr');
                tr.className = 'po-catalog-empty-row';
                const td = document.createElement('td');
                td.colSpan = 2;
                td.textContent = 'No se encontraron productos que coincidan con la búsqueda.';
                tr.append(td);
                results.append(tr);
                return;
            }

            matches.forEach(product => {
                const isAdded = selected.has(product.id);
                const tr = document.createElement('tr');
                tr.className = 'po-catalog-row' + (isAdded ? ' is-selected' : '');
                tr.tabIndex = 0;
                tr.setAttribute('role', 'button');
                tr.setAttribute('aria-label', `Agregar ${product.nombre} (${getPresentation(product)})`);

                const tdName = document.createElement('td');
                const nameWrap = document.createElement('div');
                nameWrap.className = 'po-catalog-name-cell';
                const nameSpan = document.createElement('span');
                nameSpan.textContent = (product.nombre || '').toUpperCase();
                nameWrap.append(nameSpan);
                if (isAdded) {
                    const tag = document.createElement('span');
                    tag.className = 'po-added-badge';
                    tag.textContent = '✓ En pedido';
                    nameWrap.append(tag);
                }
                tdName.append(nameWrap);

                const tdPres = document.createElement('td');
                tdPres.className = 'po-catalog-pres-cell';
                tdPres.textContent = getPresentation(product);

                const pick = () => addFromCatalog(product);
                tr.addEventListener('click', pick);
                tr.addEventListener('keydown', e => {
                    if (e.key === 'Enter' || e.key === ' ') {
                        e.preventDefault();
                        pick();
                    }
                });

                tr.append(tdName, tdPres);
                results.append(tr);
            });
        }

        function renderRows() {
            listEl.replaceChildren();
            updateSummary();

            if (!selected.size) {
                const tr = document.createElement('tr');
                tr.className = 'po-empty-row';
                const td = document.createElement('td');
                td.colSpan = 4;
                td.textContent = 'Aún no has agregado productos. Usa el botón «Buscar y Agregar Producto» para comenzar.';
                tr.append(td);
                listEl.append(tr);
                return;
            }

            let inputToFocus = null;
            [...selected.entries()].forEach(([lineKey, p], idx) => {
                const tr = document.createElement('tr');
                tr.className = 'po-order-row' + (flashId === p.id ? ' is-new' : '');
                tr.dataset.productId = p.id;

                const tdName = document.createElement('td');
                tdName.className = 'po-cell-product';
                tdName.textContent = (p.nombre || '').toUpperCase();

                const tdPres = document.createElement('td');
                tdPres.className = 'po-cell-pres';
                tdPres.textContent = getPresentation(p);

                const tdQty = document.createElement('td');
                tdQty.className = 'po-cell-qty';
                const hid = document.createElement('input');
                hid.type = 'hidden';
                hid.name = `Items[${idx}].ProductoId`;
                hid.value = p.id;

                const inp = document.createElement('input');
                inp.type = 'number';
                inp.className = 'po-qty-input';
                inp.name = `Items[${idx}].Cantidad`;
                inp.min = '0.001';
                inp.step = '0.001';
                inp.required = true;
                inp.placeholder = 'Cantidad';
                inp.value = p.qty ?? '';
                inp.setAttribute('aria-label', `Cantidad a pedir de ${p.nombre}`);
                inp.addEventListener('input', () => {
                    p.qty = inp.value;
                    showError('');
                    updateSummary();
                });
                tdQty.append(hid, inp);
                if (p.pack && !packs[p.id]?.length) {
                    p.qty = inp.value = '';
                    p.pack = '';
                    showError('La presentación ya no está disponible. Revisa la cantidad.');
                }
                if (packs[p.id]?.length) {
                    const unit = document.createElement('select');
                    unit.name = `Items[${idx}].PresentacionId`;
                    unit.setAttribute('aria-label', 'Presentación de ' + p.nombre);
                    packOptions(unit, p.id, true);
                    unit.value = p.pack || '';
                    if (p.pack && !unit.value) {
                        p.qty = inp.value = '';
                        p.pack = '';
                        showError('Cambió una presentación. Revisa la cantidad.');
                    }
                    p.packFactor = factor(unit);
                    unit.addEventListener('change', () => {
                        p.pack = unit.value;
                        p.packFactor = factor(unit);
                        updateSummary();
                    });
                    tdQty.append(unit);
                }
                if (focusProductId === p.id) inputToFocus = inp;

                const tdAct = document.createElement('td');
                tdAct.className = 'po-cell-actions';
                const actWrap = document.createElement('div');
                actWrap.className = 'po-action-group';

                const editBtn = document.createElement('button');
                editBtn.type = 'button';
                editBtn.className = 'po-icon-btn';
                editBtn.title = 'Editar cantidad';
                editBtn.setAttribute('aria-label', `Editar cantidad de ${p.nombre}`);
                editBtn.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 20h9"/><path d="M16.5 3.5a2.12 2.12 0 1 1 3 3L7 19l-4 1 1-4Z"/></svg>';
                editBtn.addEventListener('click', () => {
                    inp.focus();
                    inp.select();
                });

                const delBtn = document.createElement('button');
                delBtn.type = 'button';
                delBtn.className = 'po-icon-btn is-danger';
                delBtn.title = 'Quitar producto';
                delBtn.setAttribute('aria-label', `Quitar ${p.nombre} del pedido`);
                delBtn.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 6h18"/><path d="M8 6V4h8v2"/><path d="M19 6l-1 14H6L5 6"/><path d="M10 11v6M14 11v6"/></svg>';
                delBtn.addEventListener('click', () => removeItem(lineKey));

                actWrap.append(editBtn);
                // El mismo producto puede pedirse en otra presentación como línea aparte.
                if (packs[p.id]?.length) {
                    const morePack = document.createElement('button');
                    morePack.type = 'button';
                    morePack.className = 'po-icon-btn';
                    morePack.title = 'Agregar otra presentación';
                    morePack.setAttribute('aria-label', `Agregar otra presentación de ${p.nombre}`);
                    morePack.textContent = '＋';
                    morePack.addEventListener('click', () => {
                        const base = catalogById.get(p.id) || p;
                        selected.set(`${p.id}#${Date.now()}`, { ...base, presentacion: getPresentation(base), qty: '', pack: '' });
                        focusProductId = p.id;
                        renderRows();
                    });
                    actWrap.append(morePack);
                }
                actWrap.append(delBtn);
                tdAct.append(actWrap);

                tr.append(tdName, tdPres, tdQty, tdAct);
                listEl.append(tr);
            });

            if (inputToFocus) {
                focusProductId = null;
                requestAnimationFrame(() => {
                    inputToFocus.focus();
                    inputToFocus.select();
                });
            }
        }

        function openCatalog() {
            if (!catalogModal) return;
            if (search) search.value = '';
            renderCatalogRows();
            if (!catalogModal.open) catalogModal.showModal();
            requestAnimationFrame(() => search?.focus());
        }

        openModalBtn?.addEventListener('click', openCatalog);
        closeModalBtn?.addEventListener('click', () => catalogModal?.close());
        catalogModal?.addEventListener('click', event => {
            if (event.target === catalogModal) catalogModal.close();
        });

        search?.addEventListener('input', renderCatalogRows);
        search?.addEventListener('keydown', event => {
            if (event.key === 'Enter') {
                event.preventDefault();
                const firstRow = results?.querySelector('.po-catalog-row');
                firstRow?.click();
            }
        });

        suggestLowBtn?.addEventListener('click', () => {
            const lowItems = catalog.filter(p => p.bajoStock && !selected.has(p.id));
            if (!lowItems.length) {
                showSuggestFeedback('Todos los productos con stock bajo ya están en el pedido.');
                return;
            }
            let added = 0;
            lowItems.forEach(p => {
                if (selected.size >= 200) return;
                const qty = Number(p.sugerido) > 0 ? roundQty(p.sugerido) : 1;
                selected.set(p.id, { ...p, presentacion: getPresentation(p), qty: String(qty) });
                added++;
            });
            showError('');
            showSuggestFeedback(`Se agregaron ${added} producto(s) con stock bajo. Revisa las cantidades antes de guardar.`);
            renderRows();
        });

        clearBtn?.addEventListener('click', () => {
            selected.clear();
            showError('');
            showSuggestFeedback('');
            renderRows();
        });

        branchSelect?.addEventListener('change', () => showError(''));

        form.addEventListener('submit', event => {
            showError('');
            if (submitting) {
                event.preventDefault();
                return;
            }
            if (branchSelect && !branchSelect.value) {
                event.preventDefault();
                showError('Selecciona una sucursal antes de confirmar el pedido.');
                branchSelect.focus();
                return;
            }
            if (!selected.size) {
                event.preventDefault();
                showError('Agrega al menos un producto usando «Buscar y Agregar Producto».');
                openModalBtn?.focus();
                return;
            }
            const invalidRow = [...selected.values()].find(p => !(Number(p.qty) > 0));
            if (invalidRow) {
                event.preventDefault();
                showError(`Ingresa una cantidad a pedir mayor a cero para «${invalidRow.nombre}».`);
                const targetInput = listEl.querySelector(`tr[data-product-id="${CSS.escape(invalidRow.id)}"] .po-qty-input`);
                targetInput?.focus();
                return;
            }
            if (posDraft) {
                event.preventDefault();
                void posDraft.send();
                return;
            }
            submitting = true;
            if (submitBtn) {
                submitBtn.disabled = true;
                const span = submitBtn.querySelector('span');
                if (span) span.textContent = 'Guardando pedido…';
            }
        });

        activePedidoAdder = product => {
            if (!product?.id) return;
            const normalized = {
                ...product,
                id: product.id,
                nombre: product.nombre,
                codigo: product.codigo || product.codigoBarras || '',
                codigoBarras: product.codigoBarras || '',
                categoria: product.categoria || '',
                unidad: product.unidad || 'Unidad',
                presentacion: getPresentation(product),
                existencia: Number(product.existencia) || 0,
                stockMinimo: 0,
                bajoStock: false,
                sugerido: 1,
                costoUnitario: Number(product.costoUnitario) || 0
            };
            if (!catalogById.has(normalized.id)) {
                catalog.push(normalized);
                catalogById.set(normalized.id, normalized);
            }
            addFromCatalog(normalized);
        };

        if (Array.isArray(preloadItems) && preloadItems.length > 0) {
            preloadItems.forEach(item => {
                if (!item?.id) return;
                const catItem = catalogById.get(item.id);
                if (!catItem) return;
                const qty = roundQty(item.qty);
                const pack = (packs[item.id] || []).find(x => x.Nombre === item.packName && Number(x.FactorConversion) === Number(item.packFactor));
                if (qty > 0) selected.set(selected.has(catItem.id) ? `${catItem.id}#${selected.size}` : catItem.id, { ...catItem, presentacion: getPresentation(catItem),
                    pack: pack?.Id || '', qty: String(pack && item.packQty ? item.packQty : qty) });
            });
        }

        posDraft?.restore();
        renderRows();
    });

    // =========================================================================
    // Envío por lote entre sucursales: buscador de stock + renglones + resumen vivo
    // =========================================================================
    page.querySelectorAll('[data-branch-transfer-form]').forEach(form => {
        const search = form.querySelector('[data-branch-transfer-search]');
        const results = form.querySelector('[data-branch-transfer-results]');
        const listEl = form.querySelector('[data-branch-transfer-items]');
        const errorBox = form.querySelector('[data-branch-transfer-error]');
        const countEl = form.querySelector('[data-branch-transfer-count]');
        const unitsEl = form.querySelector('[data-branch-transfer-units]');
        const clearBtn = form.querySelector('[data-branch-transfer-clear]');
        const summaryDest = form.querySelector('[data-summary-dest]');
        const checkDest = form.querySelector('[data-check-dest]');
        const checkItems = form.querySelector('[data-check-items]');
        const checkReason = form.querySelector('[data-check-reason]');
        const destination = form.querySelector('[name="DestinoSucursalId"]');
        const reasonInp = form.querySelector('[name="Motivo"]');
        const origin = form.querySelector('[name="OrigenSucursalId"]')?.value || '';
        if (!search || !results || !listEl) return;

        const selected = new Map();
        let requestSequence = 0;
        let flashId = null;

        const showError = msg => {
            if (!errorBox) return;
            errorBox.textContent = msg || '';
            errorBox.hidden = !msg;
        };

        function updateSummary() {
            const totalItems = selected.size;
            let totalUnits = 0;
            selected.forEach(p => { totalUnits += Number(p.qty) || 0; });
            totalUnits = roundQty(totalUnits);
            if (countEl) countEl.textContent = String(totalItems);
            if (unitsEl) unitsEl.textContent = totalUnits.toLocaleString('es-GT');
            if (clearBtn) clearBtn.hidden = totalItems === 0;

            const destId = destination?.value || '';
            const destLabel = destId ? (destination.options[destination.selectedIndex]?.text || destId) : '';
            if (summaryDest) summaryDest.textContent = destLabel || 'Sin seleccionar';
            setCheckState(checkDest, Boolean(destId && destId !== origin),
                destId ? `Destino: ${destLabel}` : 'Selecciona sucursal destino');
            setCheckState(checkItems, totalItems > 0,
                totalItems > 0 ? `${totalItems} producto(s) (${totalUnits.toLocaleString('es-GT')} uds)` : 'Agrega productos disponibles');
            const hasReason = Boolean((reasonInp?.value || '').trim());
            setCheckState(checkReason, hasReason, hasReason ? 'Motivo capturado' : 'Indica el motivo del envío');
        }

        function setBatchQty(product, newQty) {
            const max = Number(product.existencia) || 0;
            const q = roundQty(newQty);
            if (q <= 0) selected.delete(product.id);
            else selected.set(product.id, { ...product, qty: String(Math.min(q, max)) });
            showError('');
            renderRows();
        }

        function renderRows() {
            listEl.replaceChildren();
            updateSummary();

            if (!selected.size) {
                listEl.append(createEmptyLineNotice(
                    'Aún no has agregado productos al lote',
                    'Usa el buscador superior para ver los productos con existencia disponible en tu sucursal y agrégalos al envío.'));
                return;
            }

            [...selected.values()].forEach((product, index) => {
                const avail = Number(product.existencia) || 0;
                const row = document.createElement('div');
                row.className = 'ab-line-row' + (flashId === product.id ? ' is-new' : '');

                const left = document.createElement('div');
                left.className = 'ab-line-left';
                const num = document.createElement('span');
                num.className = 'ab-line-index';
                num.textContent = `#${index + 1}`;
                const info = document.createElement('div');
                info.className = 'ab-line-info';
                const strong = document.createElement('strong');
                strong.textContent = product.nombre;
                const meta = document.createElement('div');
                meta.className = 'ab-line-meta';
                const stockTag = document.createElement('span');
                stockTag.className = 'ab-meta-tag is-stock';
                stockTag.textContent = `Disponible: ${avail.toLocaleString('es-GT')} ${product.unidad}`;
                const remTag = document.createElement('span');
                const updateRem = q => {
                    const leftQty = Math.max(0, roundQty(avail - (Number(q) || 0)));
                    remTag.className = 'ab-meta-tag' + (leftQty === 0 ? ' is-warn' : '');
                    remTag.textContent = `Quedarán: ${leftQty.toLocaleString('es-GT')} ${product.unidad}`;
                };
                meta.append(stockTag, remTag);
                if (product.codigo) {
                    const codeTag = document.createElement('span');
                    codeTag.className = 'ab-meta-tag';
                    codeTag.textContent = product.codigo;
                    meta.append(codeTag);
                }
                info.append(strong, meta);
                left.append(num, info);

                const right = document.createElement('div');
                right.className = 'ab-line-right';
                const hidden = document.createElement('input');
                hidden.type = 'hidden'; hidden.name = `Items[${index}].ProductoId`; hidden.value = product.id;

                const stepper = document.createElement('div');
                stepper.className = 'ab-stepper';
                const minus = document.createElement('button');
                minus.type = 'button'; minus.className = 'ab-stepper-btn'; minus.textContent = '−';
                minus.addEventListener('click', () => setBatchQty(product, (Number(product.qty) || 1) - 1));
                const input = document.createElement('input');
                input.type = 'number'; input.name = `Items[${index}].Cantidad`; input.min = '0.001'; input.max = String(avail); input.step = '0.001'; input.required = true;
                input.value = product.qty || '1';
                input.setAttribute('aria-label', `Cantidad de ${product.nombre}`);
                input.addEventListener('input', () => {
                    product.qty = input.value;
                    updateRem(input.value);
                    showError('');
                    updateSummary();
                });
                const plus = document.createElement('button');
                plus.type = 'button'; plus.className = 'ab-stepper-btn'; plus.textContent = '+';
                plus.addEventListener('click', () => setBatchQty(product, (Number(product.qty) || 0) + 1));
                stepper.append(minus, input, plus);

                updateRem(input.value);

                const remove = document.createElement('button');
                remove.type = 'button'; remove.className = 'ti-remove'; remove.textContent = 'Quitar';
                remove.addEventListener('click', () => setBatchQty(product, 0));

                right.append(hidden, stepper, remove);
                row.append(left, right);
                listEl.append(row);
            });
        }

        async function searchProducts() {
            const request = ++requestSequence;
            const url = new URL(branchTransferSearchUrl, window.location.origin);
            url.searchParams.set('q', search.value.trim());
            try {
                const response = await fetch(url, { headers: { Accept: 'application/json' } });
                const data = await response.json();
                if (request !== requestSequence) return;
                if (!response.ok) throw new Error(data.error || 'No se pudo consultar el inventario de origen.');
                renderResults(results, data.filter(p => !selected.has(p.id)), product => {
                    selected.set(product.id, { ...product, qty: String(Math.min(1, Number(product.existencia) || 1)) });
                    flashId = product.id;
                    search.value = '';
                    showError('');
                    renderRows();
                    setTimeout(() => { flashId = null; }, 1200);
                });
            } catch (e) {
                if (request === requestSequence) {
                    results.replaceChildren();
                    const msg = document.createElement('p'); msg.className = 'ti-no-results'; msg.textContent = e.message;
                    results.append(msg); results.hidden = false;
                }
            }
        }

        clearBtn?.addEventListener('click', () => {
            selected.clear();
            showError('');
            renderRows();
        });

        destination?.addEventListener('change', () => { showError(''); updateSummary(); });
        reasonInp?.addEventListener('input', updateSummary);

        let timer;
        search.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(searchProducts, 200); });
        search.addEventListener('focus', searchProducts);

        form.addEventListener('submit', event => {
            showError('');
            if (!destination?.value || destination.value === origin) {
                event.preventDefault();
                showError('Selecciona una sucursal destino diferente a la de origen.');
                destination?.focus();
                return;
            }
            if (!selected.size) {
                event.preventDefault();
                showError('Agrega al menos un producto disponible al lote antes de enviar.');
                search.focus();
                return;
            }
            for (const product of selected.values()) {
                const qty = Number(product.qty);
                if (!Number.isFinite(qty) || qty <= 0 || qty > Number(product.existencia)) {
                    event.preventDefault();
                    showError(`La cantidad de «${product.nombre}» debe ser positiva y no superar el stock disponible (${product.existencia}).`);
                    return;
                }
            }
        });

        renderRows();
    });

    page.querySelectorAll('[data-transfer-form]').forEach(setupExtendedTransferForm);

    const transferDialog = page.querySelector('#ti-transfer-dialog');
    if (transferDialog) {
        const openTransfer = page.querySelector('[data-open-transfer]');
        openTransfer.addEventListener('click', () => transferDialog.showModal());
        transferDialog.querySelectorAll('[data-close-transfer]').forEach(button =>
            button.addEventListener('click', () => transferDialog.close()));
        transferDialog.addEventListener('close', () => {
            const error = transferDialog.querySelector('[data-page-error]');
            if (error) transferDialog.before(error);
            openTransfer.focus();
        });
        if (transferDialog.dataset.autoOpen === 'true') {
            const error = page.querySelector('[data-page-error]');
            if (error) transferDialog.querySelector('[data-transfer-server-error]').append(error);
            transferDialog.showModal();
        }
    }

    page.querySelectorAll('[data-transfer-period]').forEach(button => {
        button.addEventListener('click', () => {
            const form = button.form;
            form.elements.desde.value = button.dataset.from;
            form.elements.hasta.value = button.dataset.through;
            form.requestSubmit();
        });
    });
    page.querySelectorAll('[data-entry-form]').forEach(setupEntryForm);

    function createOperationUuid() {
        if (window.crypto && typeof window.crypto.randomUUID === 'function') {
            return window.crypto.randomUUID();
        }
        return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, ch => {
            const r = Math.floor(Math.random() * 16);
            const v = ch === 'x' ? r : ((r & 0x3) | 0x8);
            return v.toString(16);
        });
    }

    // =========================================================================
    // Modal "Ajustar producto" en Inventario -> Existencias
    // =========================================================================
    const adjustDialog = page.querySelector('#bc-adjust-product-dialog');
    if (adjustDialog) {
        const adjustForm = adjustDialog.querySelector('#bc-adjust-product-form');
        const nameEl = adjustDialog.querySelector('[data-adj-name]');
        const metaEl = adjustDialog.querySelector('[data-adj-meta]');
        const stockEl = adjustDialog.querySelector('[data-adj-stock]');
        const minEl = adjustDialog.querySelector('[data-adj-min]');
        const opInp = adjustDialog.querySelector('[data-adj-op-id]');
        const prodInp = adjustDialog.querySelector('[data-adj-product-id]');
        const minProdInp = adjustDialog.querySelector('[data-adj-min-product-id]');
        const minInp = adjustDialog.querySelector('[data-adj-min-input]');
        const minDetails = adjustDialog.querySelector('[data-adj-min-details]');
        const dirSel = adjustDialog.querySelector('[data-adj-direction]');
        const qtyInp = adjustDialog.querySelector('[data-adj-qty]');
        const exitLot = adjustDialog.querySelector('[data-adj-exit-lot]');
        const lotWrap = adjustDialog.querySelector('[data-adj-lot-fields]');
        const previewEl = adjustDialog.querySelector('[data-adj-preview]');
        const errorEl = adjustDialog.querySelector('[data-adj-error]');
        const submitBtn = adjustDialog.querySelector('[data-adj-submit]');

        let currentStock = 0;
        let currentUnit = 'Unidad';
        let adjustOpener = null;

        function showAdjustError(msg) {
            if (!errorEl) return;
            errorEl.textContent = msg || '';
            errorEl.hidden = !msg;
        }

        const adjPack = adjustDialog.querySelector('[data-adj-pres]');
        const contenido = adjustDialog.querySelector('[name="ContenidoReal"]');
        contenido?.addEventListener('input', syncAdjustPreview);
        adjPack?.addEventListener('change', () => {
            if (contenido) contenido.value = '';
            syncAdjustPreview();
        });
        function cantidadAjuste() {
            const variable = adjPack?.selectedOptions[0]?.dataset.variable === '1';
            if (contenido) {
                contenido.disabled = !variable;
                contenido.required = variable;
                contenido.closest('label').hidden = !variable;
            }
            if (!variable) return roundQty(Number(qtyInp?.value) * factor(adjPack));
            const valores = contenido.value.split(';').map(Number);
            if (valores.some(v => !Number.isFinite(v) || v <= 0) || (valores.length > 1 && valores.length !== Number(qtyInp.value))) return 0;
            return roundQty(valores.reduce((a,b) => a + b, 0));
        }
        function syncAdjustPreview() {
            const [direction, reason] = dirSel.value.split(':');
            const isSalida = direction !== 'Entrada';
            if (exitLot) {
                const options = Array.from(exitLot.querySelectorAll('[data-product]'));
                for (const option of options) option.disabled = option.hidden = option.dataset.product !== prodInp.value;
                const visible = isSalida && options.some(option => !option.disabled);
                exitLot.closest('[data-adj-exit-lot-wrap]').hidden = !visible;
                exitLot.disabled = !visible;
                if (!visible) exitLot.value = '';
            }
            adjustDialog.querySelector('[data-adj-sentido-hidden]').value = isSalida ? 'Salida' : 'Entrada';
            adjustDialog.querySelector('[data-adj-subtipo-hidden]').value = reason || '';
            if (lotWrap) {
                lotWrap.hidden = isSalida;
                lotWrap.querySelectorAll('input').forEach(inp => {
                    inp.disabled = isSalida;
                    if (isSalida) inp.value = '';
                });
            }
            showAdjustError('');
            const qty = cantidadAjuste();
            if (!previewEl) return;
            if (qty <= 0) {
                previewEl.hidden = true;
                previewEl.classList.remove('is-error');
                return;
            }
            const next = isSalida ? roundQty(currentStock - qty) : roundQty(currentStock + qty);
            previewEl.hidden = false;
            if (next < 0) {
                previewEl.classList.add('is-error');
                previewEl.textContent = `La salida (${qty.toLocaleString('es-GT')}) supera la existencia disponible (${currentStock.toLocaleString('es-GT')} ${currentUnit}).`;
            } else {
                previewEl.classList.remove('is-error');
                const sign = isSalida ? '−' : '+';
                previewEl.textContent = `Existencia proyectada: ${currentStock.toLocaleString('es-GT')} ${sign} ${qty.toLocaleString('es-GT')} = ${next.toLocaleString('es-GT')} ${currentUnit}`;
            }
        }

        page.querySelectorAll('[data-open-adjust-product]').forEach(btn => {
            btn.addEventListener('click', () => {
                adjustOpener = btn;
                const prodId = btn.dataset.productId || '';
                const prodName = btn.dataset.productName || 'Producto';
                const prodCode = btn.dataset.productCode || 'Sin código';
                currentUnit = btn.dataset.productUnit || 'Unidad';
                currentStock = roundQty(btn.dataset.productStock || 0);
                const prodMin = roundQty(btn.dataset.productMin || 0);

                if (nameEl) nameEl.textContent = prodName;
                if (metaEl) metaEl.textContent = `${prodCode} · Unidad: ${currentUnit}`;
                if (stockEl) stockEl.textContent = `${currentStock.toLocaleString('es-GT')} ${currentUnit}`;
                if (minEl) minEl.textContent = `${prodMin.toLocaleString('es-GT')} ${currentUnit}`;
                if (adjustForm) adjustForm.reset();
                if (opInp) opInp.value = createOperationUuid();
                if (prodInp) prodInp.value = prodId;
                if (adjPack) packOptions(adjPack, prodId, false);
                if (minProdInp) minProdInp.value = prodId;
                if (minInp) minInp.value = String(prodMin);
                if (minDetails) minDetails.open = false;
                if (submitBtn) {
                    submitBtn.disabled = false;
                    submitBtn.textContent = 'Guardar ajuste';
                }
                syncAdjustPreview();
                adjustDialog.showModal();
                qtyInp?.focus();
            });
        });

        dirSel?.addEventListener('change', syncAdjustPreview);
        qtyInp?.addEventListener('input', syncAdjustPreview);

        adjustForm?.addEventListener('submit', e => {
            showAdjustError('');
            const qty = cantidadAjuste();
            if (qty <= 0) {
                e.preventDefault();
                showAdjustError('Ingresa una cantidad mayor que cero.');
                qtyInp?.focus();
                return;
            }
            if (dirSel?.value !== 'Entrada' && qty > currentStock) {
                e.preventDefault();
                showAdjustError(`La salida (${qty.toLocaleString('es-GT')}) excede las existencias actuales (${currentStock.toLocaleString('es-GT')} ${currentUnit}).`);
                qtyInp?.focus();
                return;
            }
            if (submitBtn) {
                submitBtn.disabled = true;
                submitBtn.textContent = 'Guardando…';
            }
        });

        adjustDialog.addEventListener('close', () => {
            adjustOpener?.focus();
        });
    }

    // =========================================================================
    // Modal independiente "Ingresar factura / recibo de compra" (Bodega Central)
    // =========================================================================
    const purchaseDialog = page.querySelector('#bc-purchase-dialog');
    if (purchaseDialog) {
        const modalStatus = purchaseDialog.querySelector('[data-purchase-modal-status]');
        const modalBody = purchaseDialog.querySelector('[data-purchase-modal-body]');
        let purchaseOpener = null;

        function setPurchaseStatus(message, isError = false) {
            if (!modalStatus) return;
            modalStatus.textContent = message || '';
            modalStatus.classList.toggle('is-error', isError);
            modalStatus.hidden = !message;
        }

        function closePurchaseModal() {
            if (purchaseDialog.open) purchaseDialog.close();
        }

        function wirePurchaseForm(root) {
            const form = root.querySelector('form[data-bodega-purchase-form], form#purchase-form');
            const list = root.querySelector('#purchase-lines');
            const template = root.querySelector('#line-template');
            const type = root.querySelector('#purchase-type');
            const method = root.querySelector('#payment-method');
            const wrap = root.querySelector('#payment-method-wrap');
            const creditWrap = root.querySelector('#credit-due-wrap');
            const totalEl = root.querySelector('#purchase-total');
            const addBtn = root.querySelector('#add-line');

            root.querySelectorAll('[data-close-bodega-purchase]').forEach(btn =>
                btn.addEventListener('click', closePurchaseModal));

            if (!form || !list || !template || !type) return;

            window.initializePurchaseProductSearch?.(root);

            const reindex = () => {
                [...list.children].forEach((row, idx) => {
                    row.querySelectorAll('[name]').forEach(input => {
                        input.name = input.name.replace(/Items\[\d+\]/, `Items[${idx}]`);
                    });
                });
            };

            // Presentaciones de compra y empaques de contenido variable (Decisión 03).
            const presMap = (() => {
                try { return JSON.parse(root.querySelector('#bodega-presentations-data')?.textContent || '{}'); } catch { return {}; }
            })();
            const isVariable = row => row.querySelector('.line-presentation')?.selectedOptions[0]?.dataset.variable === '1';
            const realTotal = row => {
                const parts = (row.querySelector('.line-real-content')?.value || '').split(';').map(x => x.trim()).filter(Boolean);
                if (!parts.length) return 0;
                const nums = parts.map(Number);
                if (nums.some(n => !(n > 0))) return 0;
                const q = Number(row.querySelector('.line-quantity')?.value) || 0;
                if (nums.length !== 1 && nums.length !== q) return 0;
                return Math.round(nums.reduce((a, b) => a + b, 0) * 1000) / 1000;
            };
            const syncVariable = row => {
                const inp = row.querySelector('.line-real-content');
                const qty = row.querySelector('.line-quantity');
                if (!inp) return;
                const v = isVariable(row);
                inp.hidden = !v;
                inp.required = v;
                if (!v) inp.value = '';
                if (qty) qty.step = v ? '1' : '0.001';
            };
            const linePrice = row => {
                const opt = row.querySelector('.line-presentation')?.selectedOptions[0];
                const baseCost = Number(row.querySelector('.product-choice')?.selectedOptions[0]?.dataset.cost || 0);
                if (!opt || !opt.value || opt.dataset.variable === '1') return baseCost;
                return Number(opt.dataset.costRef ?? (baseCost * Number(opt.dataset.factor || 1)));
            };
            const populatePack = (row, autoDefault) => {
                const prodSel = row.querySelector('.product-choice');
                const packSel = row.querySelector('.line-presentation');
                if (!prodSel || !packSel) return;
                const unit = prodSel.selectedOptions[0]?.dataset.unit || 'Unidad';
                const prev = packSel.dataset.selected || packSel.value || '';
                packSel.replaceChildren();
                const baseOpt = document.createElement('option');
                baseOpt.value = ''; baseOpt.textContent = `${unit} (base ×1)`; baseOpt.dataset.factor = '1';
                packSel.append(baseOpt);
                let defId = '';
                for (const pr of presMap[prodSel.value] || []) {
                    const opt = document.createElement('option');
                    const factor = Number(pr.FactorConversion ?? pr.factorConversion ?? 1);
                    const variable = !!(pr.ContenidoVariable ?? pr.contenidoVariable);
                    const costoRef = pr.CostoReferencia ?? pr.costoReferencia;
                    opt.value = String(pr.Id ?? pr.id);
                    opt.textContent = variable
                        ? `${pr.Nombre ?? pr.nombre} (contenido variable · nominal ${factor} ${unit})`
                        : `${pr.Nombre ?? pr.nombre} (×${factor} ${unit})`;
                    opt.dataset.factor = String(factor);
                    opt.dataset.variable = variable ? '1' : '0';
                    if (costoRef !== null && costoRef !== undefined) opt.dataset.costRef = String(costoRef);
                    if (pr.EsPredeterminadaCompra ?? pr.esPredeterminadaCompra) defId = opt.value;
                    packSel.append(opt);
                }
                if (prev && [...packSel.options].some(o => o.value === prev)) packSel.value = prev;
                else if (autoDefault && defId) packSel.value = defId;
                packSel.dataset.selected = '';
                syncVariable(row);
                if (autoDefault && packSel.value) {
                    const priceInp = row.querySelector('.line-price');
                    if (priceInp) priceInp.value = linePrice(row).toFixed(2);
                }
            };

            const calc = () => {
                let total = 0;
                for (const row of list.children) {
                    const q = Number(row.querySelector('.line-quantity')?.value) || 0;
                    const p = Number(row.querySelector('.line-price')?.value) || 0;
                    const variable = isVariable(row);
                    const real = variable ? realTotal(row) : 0;
                    const s = Math.round((variable ? real : q) * p * 100) / 100;
                    total += s;
                    const sub = row.querySelector('.line-subtotal');
                    if (sub) sub.textContent = `Q ${s.toFixed(2)}`;
                    const packSel = row.querySelector('.line-presentation');
                    const conv = row.querySelector('[data-line-conv]');
                    if (packSel && conv) {
                        const factor = Number(packSel.selectedOptions[0]?.dataset.factor || 1);
                        const unit = row.querySelector('.product-choice')?.selectedOptions[0]?.dataset.unit || 'ud';
                        if (variable) {
                            const nominal = Math.round(q * factor * 1000) / 1000;
                            conv.textContent = real > 0
                                ? `Real ${real} ${unit} (nominal ${nominal}) · ${q > 0 ? Math.round(real / q * 1000) / 1000 : 0} ${unit}/empaque · Q ${p.toFixed(2)}/${unit}`
                                : `Indica el contenido real total o uno por empaque (${q}). Costo por ${unit}.`;
                        } else if (packSel.value && q > 0 && factor > 0) {
                            conv.textContent = `→ ${Math.round(q * factor * 1000) / 1000} ${unit} · Q ${(Math.round((p / factor) * 100) / 100).toFixed(2)}/${unit}`;
                        } else {
                            conv.textContent = '';
                        }
                    }
                }
                if (totalEl) totalEl.textContent = `Q ${total.toFixed(2)}`;
            };

            const toggle = () => {
                const cash = type.value === 'Contado';
                if (wrap) wrap.hidden = !cash;
                if (method) {
                    method.required = cash;
                    method.value = cash ? (method.value || 'Efectivo') : '';
                }
                if (creditWrap) creditWrap.hidden = cash;
            };

            addBtn?.addEventListener('click', () => {
                list.insertAdjacentHTML('beforeend', template.innerHTML.replaceAll('__i__', String(list.children.length)));
                window.initializePurchaseProductSearch?.(list.lastElementChild);
                populatePack(list.lastElementChild, true);
                calc();
            });
            list.addEventListener('input', e => {
                if (e.target.matches('.line-quantity,.line-price,.line-real-content')) calc();
            });
            list.addEventListener('change', e => {
                const row = e.target.closest('.purchase-line');
                if (e.target.matches('.product-choice')) {
                    const price = e.target.selectedOptions[0]?.dataset.cost;
                    const priceInp = row?.querySelector('.line-price');
                    if (price && priceInp) priceInp.value = Number(price).toFixed(2);
                    if (row) populatePack(row, true);
                    calc();
                } else if (e.target.matches('.line-presentation') && row) {
                    syncVariable(row);
                    const priceInp = row.querySelector('.line-price');
                    if (priceInp) priceInp.value = linePrice(row).toFixed(2);
                    calc();
                }
            });
            [...list.children].forEach(row => populatePack(row, false));
            list.addEventListener('click', e => {
                if (e.target.matches('.remove-line') && list.children.length > 1) {
                    e.target.closest('.purchase-line')?.remove();
                    reindex();
                    calc();
                }
            });
            type.addEventListener('change', toggle);
            toggle();
            calc();

            let submitting = false;
            root.querySelector('[data-confirm-dup-submit]')?.addEventListener('click', () => {
                const confirmInp = form.querySelector('[name="ConfirmarDuplicado"]');
                if (confirmInp) confirmInp.value = 'true';
                form.requestSubmit();
            });
            form.addEventListener('submit', async event => {
                event.preventDefault();
                if (submitting) return;
                submitting = true;
                setPurchaseStatus('');
                const submitBtn = form.querySelector('button[type="submit"]');
                const prevText = submitBtn?.textContent || 'Registrar compra en bodega';
                if (submitBtn) {
                    submitBtn.disabled = true;
                    submitBtn.textContent = 'Registrando…';
                }
                try {
                    const response = await fetch(form.action, {
                        method: 'POST',
                        body: new FormData(form),
                        headers: { 'X-Purchase-Modal': 'true', Accept: 'application/json, text/html' },
                        credentials: 'same-origin'
                    });
                    const contentType = response.headers.get('content-type') || '';
                    if (response.ok && contentType.includes('application/json')) {
                        const data = await response.json();
                        if (data?.ok) {
                            closePurchaseModal();
                            window.location.assign(data.redirectUrl || window.location.href);
                            return;
                        }
                    }
                    if (response.status === 422 && modalBody) {
                        modalBody.innerHTML = await response.text();
                        wirePurchaseForm(modalBody);
                        modalBody.scrollTop = 0;
                        return;
                    }
                    throw new Error('No se pudo registrar la factura o recibo de compra. Intenta nuevamente.');
                } catch (err) {
                    setPurchaseStatus(err.message || 'Ocurrió un error al registrar la compra.', true);
                } finally {
                    submitting = false;
                    if (submitBtn && submitBtn.isConnected) {
                        submitBtn.disabled = false;
                        submitBtn.textContent = prevText;
                    }
                }
            });
        }

        page.querySelectorAll('[data-open-bodega-purchase]').forEach(btn => {
            btn.addEventListener('click', async () => {
                purchaseOpener = btn;
                if (modalBody) modalBody.replaceChildren();
                setPurchaseStatus('Cargando formulario de factura o recibo de compra…');
                purchaseDialog.showModal();
                try {
                    const url = btn.dataset.purchaseUrl || '/inventario/bodega/compras/nueva?modal=true';
                    const response = await fetch(url, {
                        headers: { 'X-Purchase-Modal': 'true', Accept: 'text/html' },
                        credentials: 'same-origin'
                    });
                    if (!response.ok) throw new Error('No se pudo cargar el formulario de compra.');
                    if (modalBody) {
                        modalBody.innerHTML = await response.text();
                        setPurchaseStatus('');
                        wirePurchaseForm(modalBody);
                        modalBody.querySelector('select, input')?.focus();
                    }
                } catch (err) {
                    setPurchaseStatus(err.message || 'No se pudo abrir el formulario de compra.', true);
                }
            });
        });

        purchaseDialog.querySelectorAll('[data-close-bodega-purchase]').forEach(btn =>
            btn.addEventListener('click', closePurchaseModal));
        purchaseDialog.addEventListener('close', () => {
            if (modalBody) modalBody.replaceChildren();
            setPurchaseStatus('');
            purchaseOpener?.focus();
        });
    }

    // =========================================================================
    // Modal solo lectura "Detalle de movimiento" (Auditoría de Movimientos)
    // =========================================================================
    const movDialog = page.querySelector('#bc-movement-detail-dialog');
    if (movDialog) {
        const idEl = movDialog.querySelector('[data-mov-id-label]');
        const typeEl = movDialog.querySelector('[data-mov-type-badge]');
        const dtEl = movDialog.querySelector('[data-mov-datetime-label]');
        const beforeEl = movDialog.querySelector('[data-mov-before-label]');
        const qtyEl = movDialog.querySelector('[data-mov-qty-label]');
        const afterEl = movDialog.querySelector('[data-mov-after-label]');
        const prodEl = movDialog.querySelector('[data-mov-product-label]');
        const codeEl = movDialog.querySelector('[data-mov-code-label]');
        const userEl = movDialog.querySelector('[data-mov-user-label]');
        const flowEl = movDialog.querySelector('[data-mov-flow-label]');
        const costEl = movDialog.querySelector('[data-mov-cost-label]');
        const refEl = movDialog.querySelector('[data-mov-ref-label]');
        const noteEl = movDialog.querySelector('[data-mov-note-label]');
        const docLink = movDialog.querySelector('[data-mov-doc-link]');
        let movOpener = null;

        page.querySelectorAll('[data-open-movement-detail]').forEach(btn => {
            btn.addEventListener('click', () => {
                movOpener = btn;
                const d = btn.dataset;
                const unit = d.movUnit || 'Unidad';
                if (idEl) idEl.textContent = d.movId ? `#${d.movId}` : '';
                if (typeEl) {
                    typeEl.className = `ti-status ${d.movTypeClass || 'is-draft'}`;
                    typeEl.textContent = d.movType || 'Movimiento';
                }
                if (dtEl) dtEl.textContent = `${d.movDatetime || '—'} (Hora GT)`;
                if (beforeEl) beforeEl.textContent = `${d.movBefore || '0'} ${unit}`;
                if (qtyEl) {
                    qtyEl.textContent = `${d.movQty || '0'} ${unit}`;
                    qtyEl.className = d.movIsOut === 'true' ? 'ti-shortage' : 'ti-ok-text';
                }
                if (afterEl) afterEl.textContent = `${d.movAfter || '0'} ${unit}`;
                if (prodEl) prodEl.textContent = d.movProduct || '—';
                if (codeEl) codeEl.textContent = `${d.movCode || 'Sin código'} · ${unit}`;
                if (userEl) userEl.textContent = d.movUser || '—';
                if (flowEl) flowEl.textContent = `${d.movOrigin || '—'} → ${d.movDest || '—'}`;
                if (costEl) costEl.textContent = `Q ${d.movCost || '0.00'}`;
                if (refEl) refEl.textContent = d.movRef || '—';
                if (noteEl) noteEl.textContent = d.movNote || 'Sin observaciones adicionales.';
                if (docLink) {
                    if (d.movDocUrl && d.movDocLabel) {
                        docLink.href = d.movDocUrl;
                        docLink.textContent = d.movDocLabel;
                        docLink.hidden = false;
                    } else {
                        docLink.hidden = true;
                        docLink.removeAttribute('href');
                    }
                }
                movDialog.showModal();
            });
        });

        movDialog.addEventListener('close', () => {
            movOpener?.focus();
        });
    }

    document.addEventListener('click', event => {
        if (!event.target.closest('.ti-product-picker') && !event.target.closest('[data-entry-form]') && !event.target.closest('[data-pedido-form]'))
            page.querySelectorAll('.ti-product-results').forEach(x => x.hidden = true);
    });
})();
