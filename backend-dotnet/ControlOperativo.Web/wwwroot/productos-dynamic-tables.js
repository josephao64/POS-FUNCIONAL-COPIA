(() => {
    const plural = (n, singular, pluralWord) => `${n} ${n === 1 ? singular : pluralWord}`;
    const movementLabel = type => ({ TrasladoEntrada: 'Traslado recibido', TrasladoSalida: 'Traslado enviado', Devolucion: 'Devolución', Merma: 'Merma' }[type] || type || '');

    const renderPagination = ({ navEl, infoEl, controlsEl, total, page, totalPages, unitSingular, unitPlural }) => {
        if (!navEl || !infoEl || !controlsEl) return;
        if (!total) {
            navEl.hidden = true;
            controlsEl.replaceChildren();
            return;
        }
        const safePages = Math.max(1, totalPages || 1);
        const current = Math.min(Math.max(1, page || 1), safePages);
        infoEl.textContent = `Página ${current} de ${safePages} · ${plural(total, unitSingular, unitPlural)}`;

        const nodes = [];
        const addBtn = (label, targetPage, { disabled = false, active = false } = {}) => {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = `pc-page-btn${active ? ' is-current' : ''}`;
            btn.textContent = label;
            btn.disabled = disabled || active;
            if (!disabled && !active) btn.dataset.page = String(targetPage);
            if (active) btn.setAttribute('aria-current', 'page');
            nodes.push(btn);
        };

        addBtn('← Anterior', current - 1, { disabled: current <= 1 });
        const pages = new Set([1, safePages, current - 1, current, current + 1].filter(p => p >= 1 && p <= safePages));
        let prev = 0;
        Array.from(pages).sort((a, b) => a - b).forEach(p => {
            if (p - prev > 1) {
                const dots = document.createElement('span');
                dots.className = 'pc-page-ellipsis';
                dots.textContent = '…';
                nodes.push(dots);
            }
            addBtn(String(p), p, { active: p === current });
            prev = p;
        });
        addBtn('Siguiente →', current + 1, { disabled: current >= safePages });
        controlsEl.replaceChildren(...nodes);
        navEl.hidden = false;
    };

    const updateSortAria = (tableEl, activeCol, dir) => {
        if (!tableEl) return;
        tableEl.dataset.sortCol = activeCol;
        tableEl.dataset.sortDir = dir;
        tableEl.querySelectorAll('thead th[aria-sort]').forEach(th => {
            const col = th.querySelector('[data-sort-col]')?.dataset.sortCol;
            th.setAttribute('aria-sort', col === activeCol ? (dir === 'asc' ? 'ascending' : 'descending') : 'none');
        });
    };

    const catalogRoot = document.querySelector('[data-catalog-dynamic]');

    // 1. Catálogo de productos (/productos)
    const prodTableEl = document.getElementById('prod-catalog-table');
    if (catalogRoot && prodTableEl) {
        const catalogUrl = catalogRoot.dataset.catalogUrl;
        const indexUrl = catalogRoot.dataset.indexUrl || '/productos';

        const filterForm = document.getElementById('prod-filter-form');
        const qInput = document.getElementById('prod-filter-q');
        const tipoSelect = document.getElementById('prod-filter-tipo');
        const catSelect = document.getElementById('prod-filter-categoria');
        const estadoSelect = document.getElementById('prod-filter-estado');
        const visibilidadSelect = document.getElementById('prod-filter-visibilidad');
        const branchSelect = document.getElementById('prod-filter-sucursal');
        const branchHidden = document.getElementById('prod-filter-sucursal-hidden');
        const tamanoHidden = document.getElementById('prod-filter-tamano');
        const ordenHidden = document.getElementById('prod-filter-orden');
        const dirHidden = document.getElementById('prod-filter-dir');
        const resetBtn = document.getElementById('prod-filter-reset');

        const pageSizeEl = document.getElementById('prod-page-size');
        const totalBadge = document.getElementById('prod-total-badge');
        const pendingBanner = document.getElementById('prod-pending-banner');
        const pendingCountEl = document.getElementById('prod-pending-count');
        const loadingEl = document.getElementById('prod-loading');
        const rangeEl = document.getElementById('prod-range');
        const errorEl = document.getElementById('prod-error');
        const emptyEl = document.getElementById('prod-empty');
        const tableWrap = document.getElementById('prod-table-wrap');
        const tbodyEl = document.getElementById('prod-catalog-tbody');
        const navEl = document.getElementById('prod-pagination');
        const infoEl = document.getElementById('prod-page-info');
        const controlsEl = document.getElementById('prod-page-controls');

        const defaultVisibilidadFor = branch => (!branch || branch === 'all') ? 'todos' : 'habilitados';
        const syncVisibilidadLabel = branch => {
            const opt = visibilidadSelect?.querySelector('option[value="habilitados"]');
            if (opt) opt.textContent = (!branch || branch === 'all') ? 'Activos y habilitados' : 'Disponibles en sucursal';
        };

        const state = {
            sucursalId: branchSelect?.value || branchHidden?.value || catalogRoot.dataset.defaultBranch || '',
            q: qInput?.value || '',
            tipo: tipoSelect?.value || '',
            categoria: catSelect?.value || '',
            estado: estadoSelect?.value || '',
            visibilidad: visibilidadSelect?.value || catalogRoot.dataset.defaultVisibilidad || 'habilitados',
            pagina: Number(prodTableEl.dataset.page) || 1,
            tamano: Number(pageSizeEl?.value || prodTableEl.dataset.pageSize) || Number(catalogRoot.dataset.defaultPageSize) || 10,
            orden: prodTableEl.dataset.sortCol || 'nombre',
            dir: prodTableEl.dataset.sortDir || 'asc'
        };
        syncVisibilidadLabel(state.sucursalId);

        let controller = null;
        let debounceTimer = null;

        const buildProductRow = row => {
            const tr = document.createElement('tr');
            if (row.visibleEnSucursal === false) tr.className = 'is-inactive';

            const tdProd = document.createElement('td');
            const cell = document.createElement('div');
            cell.className = 'catalog-product-cell';
            const inner = document.createElement('div');
            const title = document.createElement('strong');
            title.textContent = row.nombre || '';
            const meta = document.createElement('small');
            const metaParts = [row.categoria || ''];
            if (row.codigo) metaParts.push(`· ${row.codigo}`);
            if (row.presentacionNombre) metaParts.push(`· Presentación: ${row.presentacionNombre}`);
            if (row.tiempoEstimadoMinutos) metaParts.push(`· ⏱ ${row.tiempoEstimadoMinutos} min cocina`);
            meta.textContent = metaParts.filter(Boolean).join(' ');
            inner.append(title, meta);
            if (row.esSolicitud) {
                const reqLabel = document.createElement('small');
                reqLabel.className = 'catalog-pending-label';
                reqLabel.textContent = 'Solicitud de cajero';
                inner.append(reqLabel);
            }
            cell.append(inner);
            tdProd.append(cell);

            const tdTipo = document.createElement('td');
            tdTipo.append(document.createTextNode(row.tipoTexto || ''));
            const unitSmall = document.createElement('small');
            unitSmall.textContent = row.unidad || '';
            tdTipo.append(unitSmall);

            const tdPrecio = document.createElement('td');
            tdPrecio.append(document.createTextNode(row.precioTexto || ''));
            if (row.precioDeSucursal && row.tipo !== 'Insumo') {
                const branchPriceSmall = document.createElement('small');
                branchPriceSmall.textContent = 'Precio sucursal';
                tdPrecio.append(branchPriceSmall);
            }

            const tdProv = document.createElement('td');
            tdProv.textContent = row.proveedorTexto || 'Sin proveedor';

            const tdEstado = document.createElement('td');
            const issues = Array.isArray(row.problemas) ? row.problemas : [];
            if (!issues.length) {
                const okBadge = document.createElement('span');
                okBadge.className = 'status-on';
                okBadge.textContent = row.tipo === 'Insumo' ? 'Insumo disponible' : 'Listo para vender';
                tdEstado.append(okBadge);
            } else {
                const statusWrap = document.createElement('span');
                statusWrap.className = 'product-sale-status';
                const pendBadge = document.createElement('span');
                pendBadge.className = 'status-pending';
                pendBadge.textContent = row.visibleEnSucursal === false ? 'Oculto / inactivo' : 'Revisar configuración';
                const issueList = document.createElement('small');
                issueList.className = 'product-issues';
                issueList.textContent = issues.join(' · ');
                statusWrap.append(pendBadge, issueList);
                tdEstado.append(statusWrap);
            }

            const tdStock = document.createElement('td');
            if (row.stockBajo) tdStock.className = 'money-overdue';
            tdStock.append(document.createTextNode(`${row.existenciaTexto || '0'} `));
            const stockUnit = document.createElement('small');
            stockUnit.textContent = row.unidad || '';
            tdStock.append(stockUnit);
            if (row.esInsumoStockBajo) {
                const lowLabel = document.createElement('small');
                lowLabel.className = 'product-stock-low';
                lowLabel.textContent = 'Stock bajo';
                tdStock.append(lowLabel);
            }

            const tdActions = document.createElement('td');
            tdActions.className = 'user-actions';
            const editLink = document.createElement('a');
            editLink.className = 'catalog-row-action';
            editLink.setAttribute('data-product-open', '');
            editLink.href = row.editUrl || '#';
            editLink.textContent = row.editLabel || 'Editar';
            const stockLink = document.createElement('a');
            stockLink.className = 'catalog-row-action';
            stockLink.href = row.stockUrl || '#';
            stockLink.textContent = row.stockLabel || 'Stock';
            tdActions.append(editLink, stockLink);

            tr.append(tdProd, tdTipo, tdPrecio, tdProv, tdEstado, tdStock, tdActions);
            return tr;
        };

        const syncUrlAndHidden = () => {
            if (tamanoHidden) tamanoHidden.value = String(state.tamano);
            if (ordenHidden) ordenHidden.value = state.orden;
            if (dirHidden) dirHidden.value = state.dir;
            const urlParams = new URLSearchParams();
            if (state.sucursalId) urlParams.set('sucursalId', state.sucursalId);
            if (state.q) urlParams.set('q', state.q);
            if (state.tipo) urlParams.set('tipo', state.tipo);
            if (state.categoria) urlParams.set('categoria', state.categoria);
            if (state.estado) urlParams.set('estado', state.estado);
            if (state.visibilidad && state.visibilidad !== defaultVisibilidadFor(state.sucursalId)) {
                urlParams.set('visibilidad', state.visibilidad);
            }
            urlParams.set('pagina', String(state.pagina));
            urlParams.set('tamano', String(state.tamano));
            urlParams.set('orden', state.orden);
            urlParams.set('dir', state.dir);
            window.history.replaceState(null, '', `${indexUrl}?${urlParams.toString()}`);
        };

        const fetchCatalog = async ({ scrollIntoView = false } = {}) => {
            if (!catalogUrl || !tbodyEl) return;
            state.sucursalId = branchSelect?.value || branchHidden?.value || state.sucursalId;
            state.q = qInput?.value.trim() || '';
            state.tipo = tipoSelect?.value || '';
            state.categoria = catSelect?.value || '';
            state.estado = estadoSelect?.value || '';
            state.visibilidad = visibilidadSelect?.value || defaultVisibilidadFor(state.sucursalId);
            syncVisibilidadLabel(state.sucursalId);

            const params = new URLSearchParams();
            if (state.sucursalId) params.set('sucursalId', state.sucursalId);
            if (state.q) params.set('q', state.q);
            if (state.tipo) params.set('tipo', state.tipo);
            if (state.categoria) params.set('categoria', state.categoria);
            if (state.estado) params.set('estado', state.estado);
            if (state.visibilidad) params.set('visibilidad', state.visibilidad);
            params.set('inventario', 'false');
            params.set('pagina', String(state.pagina));
            params.set('tamano', String(state.tamano));
            params.set('orden', state.orden);
            params.set('dir', state.dir);

            controller?.abort();
            controller = new AbortController();
            if (loadingEl) loadingEl.hidden = false;
            tableWrap?.classList.add('is-loading');

            try {
                const res = await fetch(`${catalogUrl}?${params.toString()}`, {
                    headers: { Accept: 'application/json' },
                    signal: controller.signal
                });
                if (res.redirected) {
                    window.location.href = res.url;
                    return;
                }
                const data = await res.json().catch(() => null);
                if (!res.ok || !data?.ok || !data.catalogo) {
                    throw new Error(data?.error || 'No se pudo consultar el catálogo de productos.');
                }

                const c = data.catalogo;
                state.pagina = c.pagina;
                state.tamano = c.tamanoPagina;
                state.orden = c.ordenarPor || state.orden;
                state.dir = c.direccion || state.dir;
                if (c.visibilidad) {
                    state.visibilidad = c.visibilidad;
                    if (visibilidadSelect && visibilidadSelect.value !== c.visibilidad) {
                        visibilidadSelect.value = c.visibilidad;
                    }
                }
                if (catSelect && Array.isArray(c.categoriasDisponibles)) {
                    const currentCat = state.categoria;
                    catSelect.replaceChildren(
                        new Option('Todas las categorías', ''),
                        ...c.categoriasDisponibles.map(name => new Option(name, name))
                    );
                    if (currentCat && c.categoriasDisponibles.some(n => n.toLocaleLowerCase('es') === currentCat.toLocaleLowerCase('es'))) {
                        catSelect.value = currentCat;
                    } else if (currentCat) {
                        catSelect.value = '';
                        state.categoria = '';
                    }
                }
                if (pageSizeEl && Number(pageSizeEl.value) !== c.tamanoPagina) {
                    pageSizeEl.value = String(c.tamanoPagina);
                }
                prodTableEl.dataset.page = String(c.pagina);
                prodTableEl.dataset.pageSize = String(c.tamanoPagina);
                updateSortAria(prodTableEl, state.orden, state.dir);
                syncUrlAndHidden();

                if (errorEl) {
                    errorEl.hidden = true;
                    errorEl.textContent = '';
                }
                if (totalBadge) {
                    totalBadge.textContent = plural(c.totalRegistros, 'producto', 'productos');
                }
                if (pendingBanner && pendingCountEl) {
                    const pend = Number(c.pendientesConfiguracion) || 0;
                    pendingBanner.hidden = pend <= 0;
                    pendingCountEl.textContent = pend === 1
                        ? '1 producto requiere atención'
                        : `${pend} productos requieren atención`;
                }

                const filas = Array.isArray(c.filas) ? c.filas : [];
                if (!filas.length) {
                    tbodyEl.replaceChildren();
                    if (tableWrap) tableWrap.hidden = true;
                    if (rangeEl) rangeEl.hidden = true;
                    if (emptyEl) emptyEl.hidden = false;
                    renderPagination({ navEl, infoEl, controlsEl, total: 0 });
                } else {
                    tbodyEl.replaceChildren(...filas.map(buildProductRow));
                    if (emptyEl) emptyEl.hidden = true;
                    if (tableWrap) tableWrap.hidden = false;
                    if (rangeEl) {
                        rangeEl.textContent = `Mostrando ${c.desdeRegistro}–${c.hastaRegistro} de ${plural(c.totalRegistros, 'producto', 'productos')}`;
                        rangeEl.hidden = false;
                    }
                    renderPagination({
                        navEl,
                        infoEl,
                        controlsEl,
                        total: c.totalRegistros,
                        page: c.pagina,
                        totalPages: c.totalPaginas,
                        unitSingular: 'producto',
                        unitPlural: 'productos'
                    });
                }

                if (scrollIntoView) {
                    tableWrap?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
                }
            } catch (err) {
                if (err.name === 'AbortError') return;
                if (errorEl) {
                    errorEl.textContent = err.message || 'No se pudo consultar el catálogo.';
                    errorEl.hidden = false;
                }
                if (tableWrap) tableWrap.hidden = true;
                if (emptyEl) emptyEl.hidden = true;
                if (rangeEl) rangeEl.hidden = true;
                if (navEl) navEl.hidden = true;
            } finally {
                if (loadingEl) loadingEl.hidden = true;
                tableWrap?.classList.remove('is-loading');
            }
        };

        filterForm?.addEventListener('submit', event => {
            event.preventDefault();
            state.pagina = 1;
            fetchCatalog();
        });

        [tipoSelect, catSelect, estadoSelect, visibilidadSelect].forEach(el => {
            el?.addEventListener('change', () => {
                state.pagina = 1;
                fetchCatalog();
            });
        });

        branchSelect?.addEventListener('change', () => {
            const prevBranch = state.sucursalId;
            const nextBranch = branchSelect.value || 'all';
            if (visibilidadSelect) {
                if (prevBranch === 'all' && nextBranch !== 'all') {
                    visibilidadSelect.value = 'habilitados';
                } else if (prevBranch !== 'all' && nextBranch === 'all' && visibilidadSelect.value === 'habilitados') {
                    visibilidadSelect.value = 'todos';
                }
            }
            syncVisibilidadLabel(nextBranch);
            state.pagina = 1;
            fetchCatalog();
        });

        qInput?.addEventListener('input', () => {
            if (debounceTimer) clearTimeout(debounceTimer);
            debounceTimer = setTimeout(() => {
                state.pagina = 1;
                fetchCatalog();
            }, 280);
        });

        pageSizeEl?.addEventListener('change', () => {
            state.tamano = Number(pageSizeEl.value) || 10;
            state.pagina = 1;
            fetchCatalog();
        });

        prodTableEl.querySelectorAll('.pc-sort-btn').forEach(btn => {
            btn.addEventListener('click', () => {
                const col = btn.dataset.sortCol;
                if (!col) return;
                if (state.orden === col) {
                    state.dir = state.dir === 'asc' ? 'desc' : 'asc';
                } else {
                    state.orden = col;
                    state.dir = col === 'existencia' || col === 'precio' ? 'desc' : 'asc';
                }
                state.pagina = 1;
                fetchCatalog();
            });
        });

        controlsEl?.addEventListener('click', event => {
            const target = event.target.closest('[data-page]');
            if (!target || target.disabled) return;
            event.preventDefault();
            const nextPage = Number(target.dataset.page);
            if (!Number.isFinite(nextPage) || nextPage < 1) return;
            state.pagina = nextPage;
            fetchCatalog({ scrollIntoView: true });
        });

        resetBtn?.addEventListener('click', event => {
            event.preventDefault();
            if (qInput) qInput.value = '';
            if (tipoSelect) tipoSelect.value = '';
            if (catSelect) catSelect.value = '';
            if (estadoSelect) estadoSelect.value = '';
            const currentBranch = branchSelect?.value || branchHidden?.value || state.sucursalId;
            if (visibilidadSelect) visibilidadSelect.value = defaultVisibilidadFor(currentBranch);
            syncVisibilidadLabel(currentBranch);
            const defSize = Number(catalogRoot.dataset.defaultPageSize) || 10;
            if (pageSizeEl) pageSizeEl.value = String(defSize);
            state.tamano = defSize;
            state.orden = 'nombre';
            state.dir = 'asc';
            state.pagina = 1;
            fetchCatalog();
        });

        if (!tableWrap?.hidden) {
            const initTotal = Number((totalBadge?.textContent || '').split(/\s+/)[0]) || 0;
            renderPagination({
                navEl,
                infoEl,
                controlsEl,
                total: initTotal,
                page: state.pagina,
                totalPages: Math.max(1, Math.ceil(initTotal / state.tamano)),
                unitSingular: 'producto',
                unitPlural: 'productos'
            });
        }
    }

    // 2. Kardex independiente (/productos?inventario=true)
    const kardexRoot = document.querySelector('[data-kardex-dynamic]');
    const kTableEl = document.getElementById('kardex-table');
    if (catalogRoot && kardexRoot && kTableEl) {
        const kardexUrl = catalogRoot.dataset.kardexUrl;
        const indexUrl = catalogRoot.dataset.indexUrl || '/productos';

        const kForm = document.getElementById('kardex-filter-form');
        const kQInput = document.getElementById('kardex-filter-q');
        const kTipoSelect = document.getElementById('kardex-filter-tipo');
        const kBranchSelect = document.getElementById('kardex-filter-sucursal');
        const kBranchHidden = document.getElementById('kardex-filter-sucursal-hidden');
        const kTamanoHidden = document.getElementById('kardex-filter-tamano');
        const kOrdenHidden = document.getElementById('kardex-filter-orden');
        const kDirHidden = document.getElementById('kardex-filter-dir');
        const kResetBtn = document.getElementById('kardex-filter-reset');

        const kPageSizeEl = document.getElementById('kardex-page-size');
        const kTotalBadge = document.getElementById('kardex-total-badge');
        const kLoadingEl = document.getElementById('kardex-loading');
        const kRangeEl = document.getElementById('kardex-range');
        const kErrorEl = document.getElementById('kardex-error');
        const kEmptyEl = document.getElementById('kardex-empty');
        const kWrapEl = document.getElementById('kardex-table-wrap');
        const kTbodyEl = document.getElementById('kardex-tbody');
        const kNavEl = document.getElementById('kardex-pagination');
        const kInfoEl = document.getElementById('kardex-page-info');
        const kControlsEl = document.getElementById('kardex-page-controls');

        const kState = {
            sucursalId: kBranchSelect?.value || kBranchHidden?.value || catalogRoot.dataset.defaultBranch || '',
            q: kQInput?.value || '',
            tipo: kTipoSelect?.value || '',
            pagina: Number(kTableEl.dataset.page) || 1,
            tamano: Number(kPageSizeEl?.value || kTableEl.dataset.pageSize) || Number(catalogRoot.dataset.defaultPageSize) || 10,
            orden: kTableEl.dataset.sortCol || 'fecha',
            dir: kTableEl.dataset.sortDir || 'desc'
        };

        let kController = null;
        let kDebounceTimer = null;

        const buildKardexRow = m => {
            const tr = document.createElement('tr');

            const tdDate = document.createElement('td');
            tdDate.textContent = m.fechaTexto || '';

            const tdProd = document.createElement('td');
            tdProd.textContent = m.producto || '';

            const tdType = document.createElement('td');
            tdType.textContent = movementLabel(m.tipo);

            const tdQty = document.createElement('td');
            tdQty.className = m.esNegativo ? 'money-overdue' : 'money-cell';
            tdQty.textContent = m.cantidadTexto || '0';

            const tdCost = document.createElement('td');
            tdCost.textContent = m.costoTexto || '';

            const tdNote = document.createElement('td');
            tdNote.textContent = m.motivoTexto || '';

            const tdOpen = document.createElement('td');
            tdOpen.className = 'user-actions';
            const openLink = document.createElement('a');
            openLink.className = 'catalog-row-action';
            openLink.href = m.abrirUrl || '#';
            openLink.textContent = 'Abrir producto';
            tdOpen.append(openLink);

            tr.append(tdDate, tdProd, tdType, tdQty, tdCost, tdNote, tdOpen);
            return tr;
        };

        const syncKardexUrl = () => {
            if (kTamanoHidden) kTamanoHidden.value = String(kState.tamano);
            if (kOrdenHidden) kOrdenHidden.value = kState.orden;
            if (kDirHidden) kDirHidden.value = kState.dir;
            const urlParams = new URLSearchParams();
            urlParams.set('inventario', 'true');
            if (kState.sucursalId) urlParams.set('sucursalId', kState.sucursalId);
            if (kState.q) urlParams.set('q', kState.q);
            if (kState.tipo) urlParams.set('kTipo', kState.tipo);
            urlParams.set('kPagina', String(kState.pagina));
            urlParams.set('kTamano', String(kState.tamano));
            urlParams.set('kOrden', kState.orden);
            urlParams.set('kDir', kState.dir);
            window.history.replaceState(null, '', `${indexUrl}?${urlParams.toString()}`);
        };

        const fetchKardex = async ({ scrollIntoView = false } = {}) => {
            if (!kardexUrl || !kTbodyEl) return;
            kState.sucursalId = kBranchSelect?.value || kBranchHidden?.value || kState.sucursalId;
            kState.q = kQInput?.value.trim() || '';
            kState.tipo = kTipoSelect?.value || '';

            const params = new URLSearchParams();
            if (kState.sucursalId) params.set('sucursalId', kState.sucursalId);
            if (kState.q) params.set('q', kState.q);
            if (kState.tipo) params.set('kTipo', kState.tipo);
            params.set('kPagina', String(kState.pagina));
            params.set('kTamano', String(kState.tamano));
            params.set('kOrden', kState.orden);
            params.set('kDir', kState.dir);

            kController?.abort();
            kController = new AbortController();
            if (kLoadingEl) kLoadingEl.hidden = false;
            kWrapEl?.classList.add('is-loading');

            try {
                const res = await fetch(`${kardexUrl}?${params.toString()}`, {
                    headers: { Accept: 'application/json' },
                    signal: kController.signal
                });
                if (res.redirected) {
                    window.location.href = res.url;
                    return;
                }
                const data = await res.json().catch(() => null);
                if (!res.ok || !data?.ok || !data.kardex) {
                    throw new Error(data?.error || 'No se pudieron consultar los movimientos del kardex.');
                }

                const k = data.kardex;
                kState.pagina = k.pagina;
                kState.tamano = k.tamanoPagina;
                kState.orden = k.ordenarPor || kState.orden;
                kState.dir = k.direccion || kState.dir;
                if (kPageSizeEl && Number(kPageSizeEl.value) !== k.tamanoPagina) {
                    kPageSizeEl.value = String(k.tamanoPagina);
                }
                kTableEl.dataset.page = String(k.pagina);
                kTableEl.dataset.pageSize = String(k.tamanoPagina);
                updateSortAria(kTableEl, kState.orden, kState.dir);
                syncKardexUrl();

                if (kErrorEl) {
                    kErrorEl.hidden = true;
                    kErrorEl.textContent = '';
                }
                if (kTotalBadge) {
                    kTotalBadge.textContent = plural(k.totalRegistros, 'movimiento', 'movimientos');
                }

                const filas = Array.isArray(k.filas) ? k.filas : [];
                if (!filas.length) {
                    kTbodyEl.replaceChildren();
                    if (kWrapEl) kWrapEl.hidden = true;
                    if (kRangeEl) kRangeEl.hidden = true;
                    if (kEmptyEl) kEmptyEl.hidden = false;
                    renderPagination({ navEl: kNavEl, infoEl: kInfoEl, controlsEl: kControlsEl, total: 0 });
                } else {
                    kTbodyEl.replaceChildren(...filas.map(buildKardexRow));
                    if (kEmptyEl) kEmptyEl.hidden = true;
                    if (kWrapEl) kWrapEl.hidden = false;
                    if (kRangeEl) {
                        kRangeEl.textContent = `Mostrando ${k.desdeRegistro}–${k.hastaRegistro} de ${plural(k.totalRegistros, 'movimiento', 'movimientos')}`;
                        kRangeEl.hidden = false;
                    }
                    renderPagination({
                        navEl: kNavEl,
                        infoEl: kInfoEl,
                        controlsEl: kControlsEl,
                        total: k.totalRegistros,
                        page: k.pagina,
                        totalPages: k.totalPaginas,
                        unitSingular: 'movimiento',
                        unitPlural: 'movimientos'
                    });
                }
                if (scrollIntoView) {
                    kWrapEl?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
                }
            } catch (err) {
                if (err.name === 'AbortError') return;
                if (kErrorEl) {
                    kErrorEl.textContent = err.message || 'No se pudieron consultar los movimientos del kardex.';
                    kErrorEl.hidden = false;
                }
                if (kWrapEl) kWrapEl.hidden = true;
                if (kEmptyEl) kEmptyEl.hidden = true;
                if (kRangeEl) kRangeEl.hidden = true;
                if (kNavEl) kNavEl.hidden = true;
            } finally {
                if (kLoadingEl) kLoadingEl.hidden = true;
                kWrapEl?.classList.remove('is-loading');
            }
        };

        kForm?.addEventListener('submit', event => {
            event.preventDefault();
            kState.pagina = 1;
            fetchKardex();
        });

        [kTipoSelect, kBranchSelect].forEach(el => {
            el?.addEventListener('change', () => {
                kState.pagina = 1;
                fetchKardex();
            });
        });

        kQInput?.addEventListener('input', () => {
            if (kDebounceTimer) clearTimeout(kDebounceTimer);
            kDebounceTimer = setTimeout(() => {
                kState.pagina = 1;
                fetchKardex();
            }, 280);
        });

        kPageSizeEl?.addEventListener('change', () => {
            kState.tamano = Number(kPageSizeEl.value) || 10;
            kState.pagina = 1;
            fetchKardex();
        });

        kTableEl.querySelectorAll('.pc-sort-btn').forEach(btn => {
            btn.addEventListener('click', () => {
                const col = btn.dataset.sortCol;
                if (!col) return;
                if (kState.orden === col) {
                    kState.dir = kState.dir === 'asc' ? 'desc' : 'asc';
                } else {
                    kState.orden = col;
                    kState.dir = col === 'producto' ? 'asc' : 'desc';
                }
                kState.pagina = 1;
                fetchKardex();
            });
        });

        kControlsEl?.addEventListener('click', event => {
            const target = event.target.closest('[data-page]');
            if (!target || target.disabled) return;
            event.preventDefault();
            const nextPage = Number(target.dataset.page);
            if (!Number.isFinite(nextPage) || nextPage < 1) return;
            kState.pagina = nextPage;
            fetchKardex({ scrollIntoView: true });
        });

        kResetBtn?.addEventListener('click', event => {
            event.preventDefault();
            if (kQInput) kQInput.value = '';
            if (kTipoSelect) kTipoSelect.value = '';
            const defSize = Number(catalogRoot.dataset.defaultPageSize) || 10;
            if (kPageSizeEl) kPageSizeEl.value = String(defSize);
            kState.tamano = defSize;
            kState.orden = 'fecha';
            kState.dir = 'desc';
            kState.pagina = 1;
            fetchKardex();
        });

        if (!kWrapEl?.hidden) {
            const initKTotal = Number((kTotalBadge?.textContent || '').split(/\s+/)[0]) || 0;
            renderPagination({
                navEl: kNavEl,
                infoEl: kInfoEl,
                controlsEl: kControlsEl,
                total: initKTotal,
                page: kState.pagina,
                totalPages: Math.max(1, Math.ceil(initKTotal / kState.tamano)),
                unitSingular: 'movimiento',
                unitPlural: 'movimientos'
            });
        }
    }

    // 3. Historial por producto individual (/productos/{id}/inventario)
    const prodHistRoot = document.querySelector('[data-product-history-dynamic]');
    if (prodHistRoot) {
        const histUrl = prodHistRoot.dataset.productHistoryUrl;
        const branchId = prodHistRoot.dataset.branchId || '';
        const formEl = document.getElementById('prod-hist-filter-form');
        const qEl = document.getElementById('prod-hist-filter-q');
        const tipoEl = document.getElementById('prod-hist-filter-tipo');
        const pageSizeEl = document.getElementById('prod-hist-page-size');
        const loadingEl = document.getElementById('prod-hist-loading');
        const rangeEl = document.getElementById('prod-hist-range');
        const errorEl = document.getElementById('prod-hist-error');
        const emptyEl = document.getElementById('prod-hist-empty');
        const wrapEl = document.getElementById('prod-hist-table-wrap');
        const tableEl = document.getElementById('prod-hist-table');
        const tbodyEl = document.getElementById('prod-hist-tbody');
        const navEl = document.getElementById('prod-hist-pagination');
        const infoEl = document.getElementById('prod-hist-page-info');
        const controlsEl = document.getElementById('prod-hist-page-controls');

        const hState = {
            pagina: Number(tableEl?.dataset.page) || 1,
            tamano: Number(pageSizeEl?.value || tableEl?.dataset.pageSize) || Number(prodHistRoot.dataset.defaultPageSize) || 10,
            tipo: tipoEl?.value || '',
            q: qEl?.value || '',
            orden: tableEl?.dataset.sortCol || 'fecha',
            dir: tableEl?.dataset.sortDir || 'desc'
        };

        let hController = null;
        let hTimer = null;

        const buildHistRow = m => {
            const tr = document.createElement('tr');
            const tdDate = document.createElement('td');
            tdDate.textContent = m.fechaTexto || '';
            const tdType = document.createElement('td');
            tdType.textContent = movementLabel(m.tipo);
            const tdQty = document.createElement('td');
            tdQty.className = m.esNegativo ? 'money-overdue' : 'money-cell';
            tdQty.textContent = m.cantidadTexto || '0';
            const tdNote = document.createElement('td');
            tdNote.textContent = m.observacion || '—';
            tr.append(tdDate, tdType, tdQty, tdNote);
            return tr;
        };

        const fetchProductHistory = async ({ scrollIntoView = false } = {}) => {
            if (!histUrl || !tbodyEl) return;
            hState.q = qEl?.value.trim() || '';
            hState.tipo = tipoEl?.value || '';

            const params = new URLSearchParams();
            if (branchId) params.set('sucursalId', branchId);
            if (hState.q) params.set('q', hState.q);
            if (hState.tipo) params.set('tipo', hState.tipo);
            params.set('pagina', String(hState.pagina));
            params.set('tamano', String(hState.tamano));
            params.set('orden', hState.orden);
            params.set('dir', hState.dir);

            hController?.abort();
            hController = new AbortController();
            if (loadingEl) loadingEl.hidden = false;
            wrapEl?.classList.add('is-loading');

            try {
                const res = await fetch(`${histUrl}?${params.toString()}`, {
                    headers: { Accept: 'application/json' },
                    signal: hController.signal
                });
                if (res.redirected) {
                    window.location.href = res.url;
                    return;
                }
                const data = await res.json().catch(() => null);
                if (!res.ok || !data?.ok || !data.movimientos) {
                    throw new Error(data?.error || 'No se pudieron consultar los movimientos del producto.');
                }

                const h = data.movimientos;
                hState.pagina = h.pagina;
                hState.tamano = h.tamanoPagina;
                hState.orden = h.ordenarPor || hState.orden;
                hState.dir = h.direccion || hState.dir;
                if (pageSizeEl && Number(pageSizeEl.value) !== h.tamanoPagina) {
                    pageSizeEl.value = String(h.tamanoPagina);
                }
                updateSortAria(tableEl, hState.orden, hState.dir);

                if (errorEl) {
                    errorEl.hidden = true;
                    errorEl.textContent = '';
                }

                const filas = Array.isArray(h.filas) ? h.filas : [];
                if (!filas.length) {
                    tbodyEl.replaceChildren();
                    if (wrapEl) wrapEl.hidden = true;
                    if (rangeEl) rangeEl.hidden = true;
                    if (emptyEl) emptyEl.hidden = false;
                    renderPagination({ navEl, infoEl, controlsEl, total: 0 });
                } else {
                    tbodyEl.replaceChildren(...filas.map(buildHistRow));
                    if (emptyEl) emptyEl.hidden = true;
                    if (wrapEl) wrapEl.hidden = false;
                    if (rangeEl) {
                        rangeEl.textContent = `Mostrando ${h.desdeRegistro}–${h.hastaRegistro} de ${plural(h.totalRegistros, 'movimiento', 'movimientos')}`;
                        rangeEl.hidden = false;
                    }
                    renderPagination({
                        navEl,
                        infoEl,
                        controlsEl,
                        total: h.totalRegistros,
                        page: h.pagina,
                        totalPages: h.totalPaginas,
                        unitSingular: 'movimiento',
                        unitPlural: 'movimientos'
                    });
                }

                window.history.replaceState(null, '', `${window.location.pathname}?${params.toString()}`);
                if (scrollIntoView) {
                    wrapEl?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
                }
            } catch (err) {
                if (err.name === 'AbortError') return;
                if (errorEl) {
                    errorEl.textContent = err.message || 'No se pudieron consultar los movimientos.';
                    errorEl.hidden = false;
                }
                if (wrapEl) wrapEl.hidden = true;
                if (emptyEl) emptyEl.hidden = true;
                if (rangeEl) rangeEl.hidden = true;
                if (navEl) navEl.hidden = true;
            } finally {
                if (loadingEl) loadingEl.hidden = true;
                wrapEl?.classList.remove('is-loading');
            }
        };

        formEl?.addEventListener('submit', event => {
            event.preventDefault();
            hState.pagina = 1;
            fetchProductHistory();
        });

        tipoEl?.addEventListener('change', () => {
            hState.pagina = 1;
            fetchProductHistory();
        });

        qEl?.addEventListener('input', () => {
            if (hTimer) clearTimeout(hTimer);
            hTimer = setTimeout(() => {
                hState.pagina = 1;
                fetchProductHistory();
            }, 280);
        });

        pageSizeEl?.addEventListener('change', () => {
            hState.tamano = Number(pageSizeEl.value) || 10;
            hState.pagina = 1;
            fetchProductHistory();
        });

        tableEl?.querySelectorAll('.pc-sort-btn').forEach(btn => {
            btn.addEventListener('click', () => {
                const col = btn.dataset.sortCol;
                if (!col) return;
                if (hState.orden === col) {
                    hState.dir = hState.dir === 'asc' ? 'desc' : 'asc';
                } else {
                    hState.orden = col;
                    hState.dir = col === 'tipo' ? 'asc' : 'desc';
                }
                hState.pagina = 1;
                fetchProductHistory();
            });
        });

        controlsEl?.addEventListener('click', event => {
            const target = event.target.closest('[data-page]');
            if (!target || target.disabled) return;
            event.preventDefault();
            const nextPage = Number(target.dataset.page);
            if (!Number.isFinite(nextPage) || nextPage < 1) return;
            hState.pagina = nextPage;
            fetchProductHistory({ scrollIntoView: true });
        });

        if (!wrapEl?.hidden) {
            const rangeMatch = (rangeEl?.textContent || '').match(/de\s+(\d+)/);
            const initTotal = rangeMatch ? Number(rangeMatch[1]) : 0;
            renderPagination({
                navEl,
                infoEl,
                controlsEl,
                total: initTotal,
                page: hState.pagina,
                totalPages: Math.max(1, Math.ceil(initTotal / hState.tamano)),
                unitSingular: 'movimiento',
                unitPlural: 'movimientos'
            });
        }
    }
})();
