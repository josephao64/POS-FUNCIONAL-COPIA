(() => {
    const page = document.querySelector('[data-ajustes-page]');
    if (!page) return;

    const searchUrl = page.dataset.searchUrl || '/inventario/movimientos/productos';
    const form = document.getElementById('aj-form');
    const branchEl = document.getElementById('aj-sucursal-id');
    const productIdInput = document.getElementById('aj-producto-id');
    const searchInput = document.getElementById('aj-producto-search');
    const optionsBox = document.getElementById('aj-producto-options');
    const selectedCard = document.getElementById('aj-selected-card');
    const selName = document.getElementById('aj-sel-name');
    const selMeta = document.getElementById('aj-sel-meta');
    const selStock = document.getElementById('aj-sel-stock');
    const selUnit = document.getElementById('aj-sel-unit');
    const selWarnToma = document.getElementById('aj-sel-warn-toma');
    const selWarnReceta = document.getElementById('aj-sel-warn-receta');
    const qtyInput = document.getElementById('aj-cantidad');
    const qtyUnit = document.getElementById('aj-qty-unit');
    const noteInput = document.getElementById('aj-observacion');
    const typeInputs = Array.from(form.querySelectorAll('input[name="Formulario.TipoMovimiento"]'));
    const clientError = document.getElementById('aj-client-error');

    const prevActual = document.getElementById('aj-prev-actual');
    const prevMoveLabel = document.getElementById('aj-prev-move-label');
    const prevDelta = document.getElementById('aj-prev-delta');
    const prevResult = document.getElementById('aj-prev-result');
    const prevAlert = document.getElementById('aj-prev-alert');
    const openConfirmBtn = document.getElementById('aj-open-confirm');

    const dialog = document.getElementById('aj-confirm-dialog');
    const confirmSubmitBtn = document.getElementById('aj-confirm-submit');

    let selectedProduct = null;
    let matches = [];
    let activeIdx = -1;
    let debounceTimer = null;
    let pendingController = null;
    let submitting = false;

    const fmt = n => {
        if (n === null || n === undefined || Number.isNaN(Number(n))) return '—';
        return (Math.round(Number(n) * 1000) / 1000).toString();
    };

    const getTipo = () => typeInputs.find(r => r.checked)?.value || 'Entrada';

    const getBranchName = () => {
        if (branchEl?.tagName === 'SELECT') {
            return branchEl.selectedOptions[0]?.textContent?.trim() || branchEl.value;
        }
        return page.querySelector('.aj-branch-readonly')?.textContent?.trim() || branchEl?.value || '';
    };

    const parseQty = raw => {
        const clean = (raw || '').trim().replace(',', '.');
        if (!clean) return { empty: true };
        if (!/^\d+(\.\d{1,3})?$/.test(clean)) return { error: 'Ingresa un número mayor a cero con hasta 3 decimales.' };
        const val = Number(clean);
        if (!Number.isFinite(val) || val <= 0 || val > 99999999999.999) return { error: 'La cantidad debe ser mayor a cero.' };
        return { value: Math.round(val * 1000) / 1000 };
    };

    const showClientError = msg => {
        if (!clientError) return;
        clientError.hidden = !msg;
        clientError.textContent = msg || '';
    };

    const tipoLabel = tipo => tipo === 'Transformado' ? 'Preparado' : tipo === 'NoTransformado' ? 'Directo' : tipo;

    const updatePreview = () => {
        const tipo = getTipo();
        const isSalida = tipo === 'Salida';
        prevMoveLabel.textContent = isSalida ? 'Salida (−)' : 'Entrada (+)';

        if (!selectedProduct) {
            prevActual.textContent = '—';
            prevDelta.textContent = '—';
            prevDelta.className = 'is-neutral';
            prevResult.textContent = '—';
            prevResult.className = '';
            prevAlert.hidden = true;
            openConfirmBtn.disabled = false;
            return;
        }

        const unit = selectedProduct.unidad || 'Unidad';
        const actual = Number(selectedProduct.existencia) || 0;
        prevActual.textContent = `${fmt(actual)} ${unit}`;

        const parsed = parseQty(qtyInput.value);
        if (parsed.empty) {
            prevDelta.textContent = '—';
            prevDelta.className = 'is-neutral';
            prevResult.textContent = `${fmt(actual)} ${unit}`;
            prevResult.className = '';
            prevAlert.hidden = true;
            openConfirmBtn.disabled = false;
            return;
        }
        if (parsed.error) {
            prevDelta.textContent = 'Inválido';
            prevDelta.className = 'is-out';
            prevResult.textContent = '—';
            prevAlert.textContent = parsed.error;
            prevAlert.hidden = false;
            openConfirmBtn.disabled = true;
            return;
        }

        const delta = isSalida ? -parsed.value : parsed.value;
        const result = Math.round((actual + delta) * 1000) / 1000;
        prevDelta.textContent = `${delta > 0 ? '+' : ''}${fmt(delta)} ${unit}`;
        prevDelta.className = isSalida ? 'is-out' : 'is-in';
        prevResult.textContent = `${fmt(result)} ${unit}`;
        prevResult.className = result < 0 ? 'is-out' : (isSalida ? '' : 'is-in');

        if (result < 0) {
            prevAlert.textContent = `Existencia insuficiente: solo hay ${fmt(actual)} ${unit} disponibles y la salida solicita ${fmt(parsed.value)} ${unit}.`;
            prevAlert.hidden = false;
            openConfirmBtn.disabled = true;
        } else {
            prevAlert.hidden = true;
            openConfirmBtn.disabled = false;
        }
    };

    const selectProduct = item => {
        selectedProduct = item;
        productIdInput.value = item ? item.id : '';
        if (!item) {
            selectedCard.hidden = true;
            qtyUnit.textContent = 'Unidad';
            updatePreview();
            return;
        }
        searchInput.value = item.codigo ? `${item.nombre} (${item.codigo})` : item.nombre;
        selName.textContent = item.nombre;
        const metaParts = [tipoLabel(item.tipo)];
        if (item.categoria) metaParts.push(item.categoria);
        if (item.codigo) metaParts.push(`Código: ${item.codigo}`);
        if (item.codigoBarras && item.codigoBarras !== item.codigo) metaParts.push(`Barras: ${item.codigoBarras}`);
        selMeta.textContent = metaParts.join(' · ');
        selStock.textContent = fmt(item.existencia);
        selUnit.textContent = item.unidad || 'Unidad';
        qtyUnit.textContent = item.unidad || 'Unidad';
        selWarnToma.hidden = !item.tieneTomaAbierta;
        selWarnReceta.hidden = !item.recetaConsumoVenta;
        selectedCard.hidden = false;
        showClientError('');
        updatePreview();
    };

    const closeOptions = () => {
        optionsBox.hidden = true;
        searchInput.setAttribute('aria-expanded', 'false');
        searchInput.removeAttribute('aria-activedescendant');
        activeIdx = -1;
    };

    const renderOptions = items => {
        matches = items;
        activeIdx = -1;
        optionsBox.replaceChildren();
        if (!items.length) {
            const empty = document.createElement('div');
            empty.className = 'ingredient-no-results';
            empty.textContent = 'No se encontraron productos activos con ese criterio.';
            optionsBox.append(empty);
        } else {
            items.forEach((item, idx) => {
                const opt = document.createElement('div');
                opt.className = 'ingredient-option aj-option-row';
                opt.id = `aj-opt-${idx}`;
                opt.setAttribute('role', 'option');
                opt.setAttribute('aria-selected', String(selectedProduct?.id === item.id));
                opt.dataset.idx = String(idx);

                const main = document.createElement('div');
                main.className = 'aj-option-main';
                const strong = document.createElement('strong');
                strong.textContent = item.nombre;
                const small = document.createElement('small');
                const details = [tipoLabel(item.tipo)];
                if (item.codigo) details.push(`SKU: ${item.codigo}`);
                if (item.categoria) details.push(item.categoria);
                small.textContent = details.join(' · ');
                main.append(strong, small);

                const badge = document.createElement('span');
                badge.className = 'aj-option-stock';
                badge.textContent = `${fmt(item.existencia)} ${item.unidad}`;

                opt.append(main, badge);
                optionsBox.append(opt);
            });
        }
        optionsBox.hidden = false;
        searchInput.setAttribute('aria-expanded', 'true');
    };

    const fetchProducts = async query => {
        const branchId = branchEl?.value || '';
        if (!branchId) return [];
        pendingController?.abort();
        pendingController = new AbortController();
        const url = `${searchUrl}?sucursalId=${encodeURIComponent(branchId)}&q=${encodeURIComponent(query)}`;
        const res = await fetch(url, { headers: { 'Accept': 'application/json' }, signal: pendingController.signal });
        if (!res.ok) throw new Error('No se pudieron consultar los productos de la sucursal.');
        const data = await res.json();
        return data.items || [];
    };

    const triggerSearch = (query, openList = true) => {
        if (debounceTimer) clearTimeout(debounceTimer);
        debounceTimer = setTimeout(async () => {
            try {
                const items = await fetchProducts(query);
                if (openList) renderOptions(items);
                if (productIdInput.value && (!selectedProduct || selectedProduct.id === productIdInput.value)) {
                    const exact = items.find(x => x.id === productIdInput.value);
                    if (exact) selectProduct(exact);
                }
            } catch (err) {
                if (err.name !== 'AbortError') showClientError(err.message);
            }
        }, 160);
    };

    searchInput.addEventListener('focus', () => {
        const q = selectedProduct ? '' : searchInput.value.trim();
        triggerSearch(q, true);
    });

    searchInput.addEventListener('input', () => {
        if (selectedProduct) {
            selectedProduct = null;
            productIdInput.value = '';
            selectedCard.hidden = true;
            updatePreview();
        }
        triggerSearch(searchInput.value.trim(), true);
    });

    searchInput.addEventListener('keydown', event => {
        if (event.isComposing) return;
        if (event.key === 'Escape' && !optionsBox.hidden) {
            event.preventDefault();
            closeOptions();
            return;
        }
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault();
            if (optionsBox.hidden) {
                triggerSearch(searchInput.value.trim(), true);
                return;
            }
            if (!matches.length) return;
            activeIdx = (activeIdx + (event.key === 'ArrowDown' ? 1 : -1) + matches.length) % matches.length;
            optionsBox.querySelectorAll('.ingredient-option').forEach((el, i) => el.classList.toggle('is-active', i === activeIdx));
            const activeEl = optionsBox.querySelector(`#aj-opt-${activeIdx}`);
            activeEl?.scrollIntoView({ block: 'nearest' });
            searchInput.setAttribute('aria-activedescendant', `aj-opt-${activeIdx}`);
            return;
        }
        if (event.key === 'Enter' && !optionsBox.hidden) {
            event.preventDefault();
            if (activeIdx >= 0 && matches[activeIdx]) {
                selectProduct(matches[activeIdx]);
                closeOptions();
                qtyInput.focus();
            } else if (matches.length === 1) {
                selectProduct(matches[0]);
                closeOptions();
                qtyInput.focus();
            }
        }
    });

    optionsBox.addEventListener('mousedown', event => event.preventDefault());
    optionsBox.addEventListener('click', event => {
        const opt = event.target.closest('.ingredient-option');
        if (!opt) return;
        const item = matches[Number(opt.dataset.idx)];
        if (item) {
            selectProduct(item);
            closeOptions();
            qtyInput.focus();
        }
    });

    searchInput.addEventListener('blur', () => setTimeout(closeOptions, 140));

    branchEl?.addEventListener('change', async () => {
        closeOptions();
        if (!selectedProduct) return;
        try {
            const items = await fetchProducts(selectedProduct.codigo || selectedProduct.nombre);
            const updated = items.find(x => x.id === selectedProduct.id) || null;
            if (updated) selectProduct(updated);
            else selectProduct(null);
        } catch (err) {
            if (err.name !== 'AbortError') showClientError(err.message);
        }
    });

    typeInputs.forEach(r => r.addEventListener('change', updatePreview));
    qtyInput.addEventListener('input', updatePreview);
    qtyInput.addEventListener('wheel', event => {
        if (document.activeElement === qtyInput) event.preventDefault();
    }, { passive: false });

    const validateFormClient = () => {
        if (!branchEl?.value) return 'Selecciona una sucursal válida.';
        if (!selectedProduct || !productIdInput.value) return 'Busca y selecciona un producto del catálogo.';
        const parsed = parseQty(qtyInput.value);
        if (parsed.empty) return 'Ingresa la cantidad a ajustar.';
        if (parsed.error) return parsed.error;
        const actual = Number(selectedProduct.existencia) || 0;
        const isSalida = getTipo() === 'Salida';
        if (isSalida && actual - parsed.value < 0) {
            return `La salida (${fmt(parsed.value)}) excede la existencia actual (${fmt(actual)} ${selectedProduct.unidad}).`;
        }
        const note = noteInput.value.trim();
        if (!note) return 'Ingresa el motivo u observación del ajuste.';
        if (note.length > 300) return 'El motivo admite hasta 300 caracteres.';
        return null;
    };

    openConfirmBtn.addEventListener('click', () => {
        const err = validateFormClient();
        if (err) {
            showClientError(err);
            return;
        }
        showClientError('');
        const tipo = getTipo();
        const qty = parseQty(qtyInput.value).value;
        const actual = Number(selectedProduct.existencia) || 0;
        const result = Math.round((actual + (tipo === 'Salida' ? -qty : qty)) * 1000) / 1000;
        const unit = selectedProduct.unidad || 'Unidad';

        document.getElementById('aj-c-branch').textContent = getBranchName();
        document.getElementById('aj-c-product').textContent = selectedProduct.codigo
            ? `${selectedProduct.nombre} (${selectedProduct.codigo})`
            : selectedProduct.nombre;
        document.getElementById('aj-c-type').textContent = tipo === 'Salida' ? 'Salida (−)' : 'Entrada (+)';
        document.getElementById('aj-c-qty').textContent = `${fmt(qty)} ${unit}`;
        document.getElementById('aj-c-stock').textContent = `${fmt(actual)} → ${fmt(result)} ${unit}`;
        document.getElementById('aj-c-note').textContent = noteInput.value.trim();
        dialog.showModal();
    });

    dialog.querySelectorAll('[data-aj-close]').forEach(btn => btn.addEventListener('click', () => {
        if (!submitting) dialog.close();
    }));

    confirmSubmitBtn.addEventListener('click', () => {
        if (submitting) return;
        submitting = true;
        confirmSubmitBtn.disabled = true;
        confirmSubmitBtn.setAttribute('aria-busy', 'true');
        confirmSubmitBtn.textContent = 'Guardando…';
        form.submit();
    });

    if (productIdInput.value) {
        triggerSearch(searchInput.value.trim(), false);
    } else {
        updatePreview();
    }

    // Tabla dinámica de historial de ajustes (paginación servidor, tamaño configurable y orden)
    const historyUrl = page.dataset.historyUrl;
    const historyForm = document.getElementById('aj-history-form');
    const historyTable = document.getElementById('aj-history-table');
    const historyTbody = document.getElementById('aj-history-tbody');
    const historyTableWrap = document.getElementById('aj-history-table-wrap');
    const historyEmpty = document.getElementById('aj-history-empty');
    const historyError = document.getElementById('aj-history-error');
    const historyPills = document.getElementById('aj-history-pills');
    const histTotal = document.getElementById('aj-hist-total');
    const histIn = document.getElementById('aj-hist-in');
    const histOut = document.getElementById('aj-hist-out');
    const histLoading = document.getElementById('aj-hist-loading');
    const histRange = document.getElementById('aj-hist-range');
    const pageSizeSelect = document.getElementById('aj-page-size');
    const paginationNav = document.getElementById('aj-pagination');
    const pageInfo = document.getElementById('aj-page-info');
    const pageControls = document.getElementById('aj-page-controls');

    if (!historyUrl || !historyForm || !historyTable || !historyTbody) return;

    const filterDesde = document.getElementById('aj-filter-desde');
    const filterHasta = document.getElementById('aj-filter-hasta');
    const filterSucursal = document.getElementById('aj-filter-sucursal');
    const filterTipo = document.getElementById('aj-filter-tipo');
    const filterQ = document.getElementById('aj-filter-q');
    const filterTamanoHidden = document.getElementById('aj-filter-tamano');
    const filterOrdenHidden = document.getElementById('aj-filter-orden');
    const filterDirHidden = document.getElementById('aj-filter-dir');
    const filterResetBtn = document.getElementById('aj-filter-reset');

    const regFiltroSucursal = document.getElementById('aj-reg-filtro-sucursal');
    const regFiltroDesde = document.getElementById('aj-reg-filtro-desde');
    const regFiltroHasta = document.getElementById('aj-reg-filtro-hasta');
    const regFiltroTipo = document.getElementById('aj-reg-filtro-tipo');
    const regFiltroQ = document.getElementById('aj-reg-filtro-q');
    const regFiltroTamano = document.getElementById('aj-reg-filtro-tamano');
    const regFiltroOrden = document.getElementById('aj-reg-filtro-orden');
    const regFiltroDir = document.getElementById('aj-reg-filtro-dir');

    const textSortCols = new Set(['producto', 'sucursal', 'responsable']);
    let historyController = null;
    let historyDebounceTimer = null;

    const historyState = {
        desde: filterDesde?.value || page.dataset.defaultDesde || '',
        hasta: filterHasta?.value || page.dataset.defaultHasta || '',
        sucursalId: filterSucursal ? filterSucursal.value : (page.dataset.defaultFilterBranch || ''),
        tipo: filterTipo?.value || '',
        q: filterQ?.value || '',
        pagina: Number(historyTable.dataset.page) || 1,
        tamano: Number(pageSizeSelect?.value || historyTable.dataset.pageSize) || Number(page.dataset.defaultPageSize) || 10,
        orden: historyTable.dataset.sortCol || 'fecha',
        dir: historyTable.dataset.sortDir || 'desc'
    };

    const plural = (n, singular, pluralWord) => `${n} ${n === 1 ? singular : pluralWord}`;

    const syncFilterHiddenInputs = () => {
        if (filterTamanoHidden) filterTamanoHidden.value = String(historyState.tamano);
        if (filterOrdenHidden) filterOrdenHidden.value = historyState.orden;
        if (filterDirHidden) filterDirHidden.value = historyState.dir;
        if (regFiltroSucursal) regFiltroSucursal.value = historyState.sucursalId;
        if (regFiltroDesde) regFiltroDesde.value = historyState.desde;
        if (regFiltroHasta) regFiltroHasta.value = historyState.hasta;
        if (regFiltroTipo) regFiltroTipo.value = historyState.tipo;
        if (regFiltroQ) regFiltroQ.value = historyState.q;
        if (regFiltroTamano) regFiltroTamano.value = String(historyState.tamano);
        if (regFiltroOrden) regFiltroOrden.value = historyState.orden;
        if (regFiltroDir) regFiltroDir.value = historyState.dir;
    };

    const buildQueryParams = () => {
        const params = new URLSearchParams();
        if (historyState.desde) params.set('desde', historyState.desde);
        if (historyState.hasta) params.set('hasta', historyState.hasta);
        if (historyState.sucursalId) params.set('sucursalId', historyState.sucursalId);
        if (historyState.tipo) params.set('tipo', historyState.tipo);
        if (historyState.q) params.set('q', historyState.q);
        params.set('pagina', String(historyState.pagina));
        params.set('tamano', String(historyState.tamano));
        params.set('orden', historyState.orden);
        params.set('dir', historyState.dir);
        return params;
    };

    const updateSortHeaders = () => {
        historyTable.dataset.sortCol = historyState.orden;
        historyTable.dataset.sortDir = historyState.dir;
        historyTable.querySelectorAll('thead th[aria-sort]').forEach(th => {
            const btn = th.querySelector('[data-sort-col]');
            const col = btn?.dataset.sortCol;
            if (col === historyState.orden) {
                th.setAttribute('aria-sort', historyState.dir === 'asc' ? 'ascending' : 'descending');
            } else {
                th.setAttribute('aria-sort', 'none');
            }
        });
    };

    const buildHistoryRow = row => {
        const tr = document.createElement('tr');

        const tdDate = document.createElement('td');
        tdDate.className = 'aj-date';
        tdDate.textContent = row.fechaHoraTexto || '';

        const tdProd = document.createElement('td');
        const prodWrap = document.createElement('div');
        prodWrap.className = 'aj-prod-cell';
        const prodStrong = document.createElement('strong');
        prodStrong.textContent = row.productoNombre || '';
        const prodSmall = document.createElement('small');
        prodSmall.textContent = row.codigo ? `${row.codigo} · ${row.unidad}` : (row.unidad || '');
        prodWrap.append(prodStrong, prodSmall);
        tdProd.append(prodWrap);

        const tdBranch = document.createElement('td');
        tdBranch.textContent = row.sucursalNombre || '';

        const tdType = document.createElement('td');
        const typePill = document.createElement('span');
        typePill.className = `aj-pill ${row.esEntrada ? 'is-in' : 'is-out'}`;
        typePill.textContent = row.esEntrada ? 'Entrada' : 'Salida';
        const originSmall = document.createElement('small');
        originSmall.className = 'aj-origin';
        originSmall.textContent = row.origen || 'Ajuste manual';
        tdType.append(typePill, originSmall);

        const tdQty = document.createElement('td');
        tdQty.className = `aj-num ${row.esEntrada ? 'aj-delta-in' : 'aj-delta-out'}`;
        const qtyStrong = document.createElement('strong');
        qtyStrong.textContent = row.cantidadTexto || '0';
        const qtySmall = document.createElement('small');
        qtySmall.textContent = row.unidad || '';
        tdQty.append(qtyStrong, qtySmall);

        const tdBefore = document.createElement('td');
        tdBefore.className = 'aj-num';
        tdBefore.textContent = row.existenciaAnteriorTexto || '—';

        const tdAfter = document.createElement('td');
        tdAfter.className = 'aj-num aj-after';
        tdAfter.textContent = row.existenciaPosteriorTexto || '—';

        const tdNote = document.createElement('td');
        tdNote.className = 'aj-note-cell';
        tdNote.textContent = row.observacion || '—';

        const tdUser = document.createElement('td');
        tdUser.className = 'aj-user-cell';
        tdUser.textContent = row.usuarioResponsable || 'Sistema';

        tr.append(tdDate, tdProd, tdBranch, tdType, tdQty, tdBefore, tdAfter, tdNote, tdUser);
        return tr;
    };

    const renderPagination = h => {
        if (!pageControls || !pageInfo || !paginationNav) return;
        if (!h || h.totalRegistros === 0) {
            paginationNav.hidden = true;
            pageControls.replaceChildren();
            return;
        }

        const totalPages = Math.max(1, h.totalPaginas || 1);
        const current = Math.min(Math.max(1, h.pagina || 1), totalPages);
        pageInfo.textContent = `Página ${current} de ${totalPages} · ${plural(h.totalRegistros, 'registro', 'registros')}`;

        const items = [];
        const addBtn = (label, targetPage, { disabled = false, active = false } = {}) => {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = `aj-page-btn${active ? ' is-current' : ''}`;
            btn.textContent = label;
            btn.disabled = disabled || active;
            if (!disabled && !active) btn.dataset.page = String(targetPage);
            if (active) btn.setAttribute('aria-current', 'page');
            items.push(btn);
        };

        addBtn('← Anterior', current - 1, { disabled: current <= 1 });

        const pagesToShow = new Set([1, totalPages, current - 1, current, current + 1].filter(p => p >= 1 && p <= totalPages));
        const sortedPages = Array.from(pagesToShow).sort((a, b) => a - b);
        let prevPage = 0;
        sortedPages.forEach(p => {
            if (p - prevPage > 1) {
                const dots = document.createElement('span');
                dots.className = 'aj-page-ellipsis';
                dots.textContent = '…';
                items.push(dots);
            }
            addBtn(String(p), p, { active: p === current });
            prevPage = p;
        });

        addBtn('Siguiente →', current + 1, { disabled: current >= totalPages });
        pageControls.replaceChildren(...items);
        paginationNav.hidden = false;
    };

    const renderHistory = h => {
        historyState.pagina = h.pagina;
        historyState.tamano = h.tamanoPagina;
        historyState.orden = h.ordenarPor || historyState.orden;
        historyState.dir = h.direccion || historyState.dir;

        if (pageSizeSelect && Number(pageSizeSelect.value) !== h.tamanoPagina) {
            pageSizeSelect.value = String(h.tamanoPagina);
        }
        historyTable.dataset.page = String(h.pagina);
        historyTable.dataset.pageSize = String(h.tamanoPagina);
        updateSortHeaders();
        syncFilterHiddenInputs();

        if (historyError) {
            historyError.hidden = true;
            historyError.textContent = '';
        }

        if (historyPills) historyPills.hidden = false;
        if (histTotal) histTotal.textContent = plural(h.totalRegistros, 'ajuste', 'ajustes');
        if (histIn) histIn.textContent = plural(h.totalEntradas, 'entrada', 'entradas');
        if (histOut) histOut.textContent = plural(h.totalSalidas, 'salida', 'salidas');

        const filas = Array.isArray(h.filas) ? h.filas : [];
        if (filas.length === 0) {
            historyTbody.replaceChildren();
            if (historyTableWrap) historyTableWrap.hidden = true;
            if (histRange) histRange.hidden = true;
            if (historyEmpty) historyEmpty.hidden = false;
            renderPagination(null);
            return;
        }

        historyTbody.replaceChildren(...filas.map(buildHistoryRow));
        if (historyEmpty) historyEmpty.hidden = true;
        if (historyTableWrap) historyTableWrap.hidden = false;
        if (histRange) {
            histRange.textContent = `Mostrando ${h.desdeRegistro}–${h.hastaRegistro} de ${plural(h.totalRegistros, 'registro', 'registros')}`;
            histRange.hidden = false;
        }
        renderPagination(h);
    };

    const fetchHistory = async ({ scrollIntoView = false } = {}) => {
        historyState.desde = filterDesde?.value || '';
        historyState.hasta = filterHasta?.value || '';
        historyState.sucursalId = filterSucursal ? filterSucursal.value : historyState.sucursalId;
        historyState.tipo = filterTipo?.value || '';
        historyState.q = filterQ?.value.trim() || '';

        const params = buildQueryParams();
        historyController?.abort();
        historyController = new AbortController();

        if (histLoading) histLoading.hidden = false;
        historyTableWrap?.classList.add('is-loading');

        try {
            const res = await fetch(`${historyUrl}?${params.toString()}`, {
                headers: { 'Accept': 'application/json' },
                signal: historyController.signal
            });
            if (res.redirected) {
                window.location.href = res.url;
                return;
            }
            const data = await res.json().catch(() => null);
            if (!res.ok || !data?.ok || !data.historial) {
                throw new Error(data?.error || 'No se pudo consultar el historial de ajustes.');
            }
            renderHistory(data.historial);
            const indexBase = page.dataset.indexUrl || window.location.pathname;
            window.history.replaceState(null, '', `${indexBase}?${params.toString()}`);
            if (scrollIntoView) {
                historyTableWrap?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
            }
        } catch (err) {
            if (err.name === 'AbortError') return;
            if (historyError) {
                historyError.textContent = err.message || 'No se pudo consultar el historial de ajustes.';
                historyError.hidden = false;
            }
            if (historyTableWrap) historyTableWrap.hidden = true;
            if (historyEmpty) historyEmpty.hidden = true;
            if (histRange) histRange.hidden = true;
            if (paginationNav) paginationNav.hidden = true;
        } finally {
            if (histLoading) histLoading.hidden = true;
            historyTableWrap?.classList.remove('is-loading');
        }
    };

    pageSizeSelect?.addEventListener('change', () => {
        historyState.tamano = Number(pageSizeSelect.value) || 10;
        historyState.pagina = 1;
        fetchHistory();
    });

    historyForm.addEventListener('submit', event => {
        event.preventDefault();
        historyState.pagina = 1;
        fetchHistory();
    });

    [filterDesde, filterHasta, filterSucursal, filterTipo].forEach(el => {
        el?.addEventListener('change', () => {
            historyState.pagina = 1;
            fetchHistory();
        });
    });

    filterQ?.addEventListener('input', () => {
        if (historyDebounceTimer) clearTimeout(historyDebounceTimer);
        historyDebounceTimer = setTimeout(() => {
            historyState.pagina = 1;
            fetchHistory();
        }, 280);
    });

    historyTable.querySelectorAll('.aj-sort-btn').forEach(btn => {
        btn.addEventListener('click', () => {
            const col = btn.dataset.sortCol;
            if (!col) return;
            if (historyState.orden === col) {
                historyState.dir = historyState.dir === 'asc' ? 'desc' : 'asc';
            } else {
                historyState.orden = col;
                historyState.dir = textSortCols.has(col) ? 'asc' : 'desc';
            }
            historyState.pagina = 1;
            fetchHistory();
        });
    });

    pageControls?.addEventListener('click', event => {
        const target = event.target.closest('[data-page]');
        if (!target || target.disabled) return;
        event.preventDefault();
        const nextPage = Number(target.dataset.page);
        if (!Number.isFinite(nextPage) || nextPage < 1) return;
        historyState.pagina = nextPage;
        fetchHistory({ scrollIntoView: true });
    });

    filterResetBtn?.addEventListener('click', event => {
        event.preventDefault();
        if (filterDesde && page.dataset.defaultDesde) filterDesde.value = page.dataset.defaultDesde;
        if (filterHasta && page.dataset.defaultHasta) filterHasta.value = page.dataset.defaultHasta;
        if (filterSucursal && page.dataset.defaultFilterBranch) filterSucursal.value = page.dataset.defaultFilterBranch;
        if (filterTipo) filterTipo.value = '';
        if (filterQ) filterQ.value = '';
        const defSize = Number(page.dataset.defaultPageSize) || 10;
        if (pageSizeSelect) pageSizeSelect.value = String(defSize);
        historyState.tamano = defSize;
        historyState.orden = 'fecha';
        historyState.dir = 'desc';
        historyState.pagina = 1;
        fetchHistory();
    });

    // Normaliza controles iniciales de paginación numerada al cargar el módulo
    if (!historyTableWrap?.hidden) {
        const totalInit = Number((histTotal?.textContent || '').split(/\s+/)[0]) || 0;
        const totalPagesInit = Math.max(1, Math.ceil(totalInit / historyState.tamano));
        renderPagination({
            totalRegistros: totalInit,
            pagina: historyState.pagina,
            totalPaginas: totalPagesInit
        });
    }
})();
