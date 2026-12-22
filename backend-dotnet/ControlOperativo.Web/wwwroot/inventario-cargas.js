(() => {
  const page = document.querySelector('[data-carga-page]');
  if (!page) return;

  const MAX_ROWS = 500;
  const MAX_NUM = 999999999;
  const MAX_FILE_BYTES = 2 * 1024 * 1024;

  const parseJsonEl = (id) => {
    const el = document.getElementById(id);
    if (!el) return [];
    try { return JSON.parse(el.textContent || '[]'); } catch { return []; }
  };

  const catalog = parseJsonEl('carga-catalogo-data');
  const initialRows = parseJsonEl('carga-filas-iniciales');

  const branchSelect = document.getElementById('ci-sucursal-select');
  const tabButtons = [...page.querySelectorAll('[data-ci-tab]')];
  const tabPanels = [...page.querySelectorAll('[data-ci-panel]')];
  const modeRadios = [...page.querySelectorAll('[data-mode-radio]')];
  const modeHints = [...page.querySelectorAll('[data-mode-hint]')];

  const catalogSearch = document.getElementById('ci-catalog-search');
  const catalogClear = document.getElementById('ci-catalog-clear');
  const typeButtons = [...page.querySelectorAll('[data-type-filter]')];
  const catalogList = document.getElementById('ci-catalog-list');
  const catalogEmpty = document.getElementById('ci-catalog-empty');
  const catalogCount = document.getElementById('ci-catalog-count');

  const tbody = document.getElementById('ci-rows-body');
  const tableWrap = document.getElementById('ci-table-wrap');
  const emptyRows = document.getElementById('ci-empty-rows');
  const clearRowsBtn = document.getElementById('ci-clear-rows');
  const selectedBadge = document.getElementById('ci-selected-badge');
  const manualTabBadge = document.getElementById('ci-tab-manual-count');
  const rowCounter = document.getElementById('ci-row-counter');
  const validationSummary = document.getElementById('ci-validation-summary');
  const qtyColHead = document.getElementById('ci-qty-col-head');
  const clientErrorsBox = document.getElementById('ci-client-errors');
  const toastEl = document.getElementById('ci-toast');

  const manualForm = document.getElementById('ci-manual-form');
  const importForm = document.getElementById('ci-import-form');
  const fileInput = document.getElementById('ci-file-input');
  const fileMeta = document.getElementById('ci-file-meta');
  const importErrorBox = document.getElementById('ci-import-client-error');
  const confirmForm = document.getElementById('ci-confirm-form');
  const confirmBtn = document.getElementById('ci-confirm-btn');

  const historySearch = document.getElementById('ci-history-search');
  const historyMode = document.getElementById('ci-history-mode');
  const historyRows = [...page.querySelectorAll('[data-history-row]')];
  const historyCount = document.getElementById('ci-history-count');
  const historyEmptyFilter = document.getElementById('ci-history-empty-filter');

  let activeTab = page.dataset.activeTab || 'manual';
  let activeType = 'all';
  let activeMode = modeRadios.find(r => r.checked)?.value || 'Reposicion';
  let toastTimer = null;
  let rowsState = []; // { key, productId, rawProduct, cantidad, costo, touchedQty, touchedCost }
  let nextRowKey = 1;

  const normalize = (v) => (v || '')
    .toString()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .trim();

  const fmtQty = (n) => Number(n || 0).toLocaleString('es-GT', { maximumFractionDigits: 3 });

  const tipoLabel = (t) => t === 'NoTransformado' ? 'Directo' : t === 'Transformado' ? 'Preparado' : 'Insumo';

  const catalogById = new Map(catalog.map(p => [p.id, p]));
  const searchableCatalog = catalog.map(p => ({
    ...p,
    searchText: normalize(`${p.nombre} ${p.codigo || ''} ${p.codigoBarras || ''} ${p.unidad || ''} ${tipoLabel(p.tipo)}`)
  }));

  const findProductByKey = (raw) => {
    const key = (raw || '').trim();
    if (!key) return null;
    if (catalogById.has(key)) return catalogById.get(key);
    const lower = key.toLowerCase();
    const byCode = catalog.filter(p =>
      (p.codigo && p.codigo.trim().toLowerCase() === lower) ||
      (p.codigoBarras && p.codigoBarras.trim().toLowerCase() === lower));
    if (byCode.length === 1) return byCode[0];
    const byName = catalog.filter(p => p.nombre && p.nombre.trim().toLowerCase() === lower);
    if (byName.length === 1) return byName[0];
    return null;
  };

  const showToast = (msg) => {
    if (!toastEl) return;
    toastEl.textContent = msg;
    toastEl.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { toastEl.hidden = true; }, 3500);
  };

  /* -------------------- SUB-PESTAÑAS -------------------- */
  const setActiveTab = (tabName, updateUrl = true) => {
    activeTab = (tabName === 'importar' || tabName === 'historial') ? tabName : 'manual';
    page.dataset.activeTab = activeTab;
    tabButtons.forEach(btn => {
      const selected = btn.dataset.ciTab === activeTab;
      btn.classList.toggle('is-active', selected);
      btn.setAttribute('aria-selected', selected ? 'true' : 'false');
    });
    tabPanels.forEach(panel => {
      panel.hidden = panel.dataset.ciPanel !== activeTab;
    });
    if (updateUrl && window.history?.replaceState) {
      const url = new URL(window.location.href);
      url.searchParams.set('sucursalId', page.dataset.sucursalId || '');
      url.searchParams.set('tab', activeTab);
      window.history.replaceState({}, '', `${url.pathname}?${url.searchParams.toString()}`);
    }
  };

  tabButtons.forEach(btn => {
    btn.addEventListener('click', () => setActiveTab(btn.dataset.ciTab));
  });

  /* -------------------- MODALIDAD SINCRONIZADA -------------------- */
  const syncMode = (nextMode) => {
    activeMode = nextMode === 'Inicial' ? 'Inicial' : 'Reposicion';
    modeRadios.forEach(r => { r.checked = r.value === activeMode; });
    page.querySelectorAll('[data-sync-modalidad]').forEach(el => { el.value = activeMode; });
    const hintText = activeMode === 'Inicial'
      ? 'Carga inicial: fija la existencia exacta del conteo autorizado (admite 0). Las diferencias respecto al saldo actual se registran en Kardex.'
      : 'Reposición de inventario: suma cantidades mayores a 0 sobre las existencias actuales sin reemplazarlas.';
    modeHints.forEach(h => { h.textContent = hintText; });
    if (qtyColHead) {
      qtyColHead.textContent = activeMode === 'Inicial' ? 'Conteo inicial *' : 'Cantidad a sumar *';
    }
    refreshAllRowValidations();
  };

  modeRadios.forEach(r => r.addEventListener('change', () => {
    if (r.checked) syncMode(r.value);
  }));

  /* -------------------- VALIDACIÓN POR FILA -------------------- */
  const parseStrictDecimal = (raw, maxDecimals) => {
    const clean = (raw || '').toString().trim().replace(',', '.');
    if (!clean) return { empty: true, ok: false, value: NaN, reason: 'empty' };
    if (!/^[+-]?\d+(\.\d+)?$/.test(clean)) return { empty: false, ok: false, value: NaN, reason: 'format' };
    const dot = clean.indexOf('.');
    if (dot >= 0 && clean.length - dot - 1 > maxDecimals) {
      return { empty: false, ok: false, value: NaN, reason: 'decimals' };
    }
    const val = Number(clean);
    if (!Number.isFinite(val)) return { empty: false, ok: false, value: NaN, reason: 'format' };
    if (val < 0) return { empty: false, ok: false, value: val, reason: 'negative' };
    if (val > MAX_NUM) return { empty: false, ok: false, value: val, reason: 'max' };
    return { empty: false, ok: true, value: val, reason: 'ok' };
  };

  const getProductCounts = () => {
    const counts = new Map();
    rowsState.forEach(r => {
      if (r.productId) counts.set(r.productId, (counts.get(r.productId) || 0) + 1);
    });
    return counts;
  };

  const validateRow = (row, productCounts) => {
    const prod = row.productId ? catalogById.get(row.productId) : null;
    let prodError = '';
    let qtyError = '';
    let costError = '';
    let result = null;
    let delta = null;

    if (!prod) {
      prodError = row.rawProduct
        ? `No encontrado («${row.rawProduct}»): elige un producto válido o quita la fila.`
        : 'Selecciona un producto válido o quita esta fila.';
    } else if ((productCounts.get(prod.id) || 0) > 1) {
      prodError = 'Producto duplicado en la carga.';
    }

    const q = parseStrictDecimal(row.cantidad, 3);
    if (q.empty) {
      qtyError = activeMode === 'Inicial' ? 'Ingresa el conteo inicial (0 o mayor).' : 'Ingresa una cantidad mayor a 0.';
    } else if (q.reason === 'decimals') {
      qtyError = 'Máximo 3 decimales permitidos.';
    } else if (q.reason === 'negative') {
      qtyError = 'No se permiten cantidades negativas.';
    } else if (q.reason === 'max') {
      qtyError = 'La cantidad excede el límite permitido.';
    } else if (!q.ok) {
      qtyError = 'Ingresa un número válido.';
    } else if (activeMode === 'Reposicion' && q.value <= 0) {
      qtyError = 'En Reposición debe ser mayor a 0.';
    } else if (prod) {
      result = activeMode === 'Inicial' ? q.value : prod.existencia + q.value;
      result = Math.round(result * 1000) / 1000;
      if (result > MAX_NUM) {
        qtyError = 'La existencia resultante excede el límite.';
      } else {
        delta = Math.round((result - prod.existencia) * 1000) / 1000;
      }
    }

    const c = parseStrictDecimal(row.costo, 2);
    if (!c.empty) {
      if (c.reason === 'decimals') costError = 'Máximo 2 decimales en costo.';
      else if (c.reason === 'negative') costError = 'El costo no puede ser negativo.';
      else if (c.reason === 'max') costError = 'El costo excede el límite.';
      else if (!c.ok) costError = 'Costo inválido.';
    }

    return { prod, prodError, qtyError, costError, result, delta, valid: !prodError && !qtyError && !costError };
  };

  /* -------------------- LISTA BUSCABLE DE PRODUCTOS -------------------- */
  const renderCatalogList = () => {
    if (!catalogList) return;
    const terms = normalize(catalogSearch?.value || '').split(/\s+/).filter(Boolean);
    if (catalogClear) catalogClear.hidden = terms.length === 0;

    const addedIds = new Set(rowsState.map(r => r.productId).filter(Boolean));
    const filtered = searchableCatalog.filter(p => {
      if (activeType !== 'all' && p.tipo !== activeType) return false;
      if (terms.length > 0 && !terms.every(t => p.searchText.includes(t))) return false;
      return true;
    });

    if (catalogCount) {
      catalogCount.textContent = filtered.length === catalog.length
        ? `${catalog.length} disponibles`
        : `${filtered.length} de ${catalog.length}`;
    }

    catalogList.replaceChildren();
    if (filtered.length === 0) {
      catalogList.hidden = true;
      if (catalogEmpty) catalogEmpty.hidden = false;
      return;
    }

    catalogList.hidden = false;
    if (catalogEmpty) catalogEmpty.hidden = true;

    const frag = document.createDocumentFragment();
    const limit = Math.min(filtered.length, 150);
    for (let i = 0; i < limit; i++) {
      const p = filtered[i];
      const isAdded = addedIds.has(p.id);
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = isAdded ? 'ci-catalog-item is-added' : 'ci-catalog-item';
      btn.setAttribute('role', 'option');
      btn.setAttribute('aria-selected', isAdded ? 'true' : 'false');

      const main = document.createElement('div');
      main.className = 'ci-catalog-item-main';
      const title = document.createElement('strong');
      title.textContent = p.nombre;
      const meta = document.createElement('small');
      const parts = [];
      if (p.codigo) parts.push(`Código: ${p.codigo}`);
      if (p.codigoBarras) parts.push(`SKU: ${p.codigoBarras}`);
      parts.push(tipoLabel(p.tipo));
      parts.push(p.unidad);
      meta.textContent = parts.join(' · ');
      main.append(title, meta);

      const right = document.createElement('div');
      right.className = 'ci-catalog-item-right';
      const stock = document.createElement('span');
      stock.className = 'ci-stock-tag';
      stock.textContent = `Stock: ${fmtQty(p.existencia)} ${p.unidad}`;
      const badge = document.createElement('span');
      badge.className = 'ci-add-tag';
      badge.textContent = isAdded ? '✓ En tabla' : '+ Agregar';
      right.append(stock, badge);

      btn.append(main, right);
      btn.addEventListener('click', () => addProductFromCatalog(p.id));
      frag.append(btn);
    }

    if (filtered.length > limit) {
      const more = document.createElement('div');
      more.className = 'ci-catalog-empty';
      more.textContent = `Mostrando ${limit} de ${filtered.length} resultados. Escribe más letras en el buscador para acotar.`;
      frag.append(more);
    }
    catalogList.append(frag);
  };

  const addProductFromCatalog = (productId, initialQty = '', initialCost = '') => {
    const prod = catalogById.get(productId);
    if (!prod) return;

    const existing = rowsState.find(r => r.productId === productId);
    if (existing) {
      const tr = tbody?.querySelector(`tr[data-row-key="${existing.key}"]`);
      if (tr) {
        tr.classList.remove('is-row-highlight');
        void tr.offsetWidth;
        tr.classList.add('is-row-highlight');
        tr.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        const qtyInput = tr.querySelector('[data-qty-input]');
        qtyInput?.focus();
        qtyInput?.select();
      }
      showToast(`«${prod.nombre}» ya está en la tabla; ajusta su cantidad directamente.`);
      return;
    }

    if (rowsState.length >= MAX_ROWS) {
      showToast(`Se alcanzó el límite máximo de ${MAX_ROWS} productos por carga.`);
      return;
    }

    const row = {
      key: nextRowKey++,
      productId: prod.id,
      rawProduct: prod.id,
      cantidad: initialQty,
      costo: initialCost,
      touchedQty: initialQty.length > 0,
      touchedCost: initialCost.length > 0
    };
    rowsState.push(row);
    hideClientErrors();
    renderRowsTable();
    renderCatalogList();

    const addedTr = tbody?.querySelector(`tr[data-row-key="${row.key}"]`);
    const qtyInput = addedTr?.querySelector('[data-qty-input]');
    qtyInput?.focus();
  };

  /* -------------------- PRODUCTO RÁPIDO EN CARGA MANUAL -------------------- */
  const quickDialog = document.getElementById('ci-quick-product-dialog');
  const quickForm = document.getElementById('ci-quick-form');
  const quickErr = document.getElementById('ci-quick-error');
  const quickName = document.getElementById('ci-qp-nombre');
  const quickType = document.getElementById('ci-qp-tipo');
  const quickUnit = document.getElementById('ci-qp-unidad');
  const quickCat = document.getElementById('ci-qp-categoria');
  const quickCode = document.getElementById('ci-qp-codigo');
  const quickBarcode = document.getElementById('ci-qp-barras');
  const quickPrice = document.getElementById('ci-qp-precio');
  const quickPriceWrap = document.getElementById('ci-qp-price-wrap');
  const quickCost = document.getElementById('ci-qp-costo');
  const quickQty = document.getElementById('ci-qp-cantidad');
  const quickVendible = document.getElementById('ci-qp-vendible');
  const quickVendibleWrap = document.getElementById('ci-qp-vendible-wrap');
  const quickSubmit = document.getElementById('ci-quick-submit');
  const pickerBody = document.getElementById('ci-picker-body');
  const catalogZero = document.getElementById('ci-catalog-zero');
  const emptySearchLabel = document.getElementById('ci-empty-search-label');

  const syncQuickTypeUI = () => {
    const isInsumo = quickType?.value === 'Insumo';
    if (quickPriceWrap) quickPriceWrap.hidden = isInsumo;
    if (quickVendibleWrap) quickVendibleWrap.hidden = isInsumo;
  };

  const openQuickDialog = () => {
    if (!quickDialog || !quickForm) return;
    if (quickErr) {
      quickErr.textContent = '';
      quickErr.hidden = true;
    }
    const typedSearch = (catalogSearch?.value || '').trim();
    if (quickName && !quickName.value.trim() && typedSearch) {
      quickName.value = typedSearch.toUpperCase();
    }
    syncQuickTypeUI();
    if (typeof quickDialog.showModal === 'function') quickDialog.showModal();
    requestAnimationFrame(() => quickName?.focus());
  };

  document.getElementById('ci-open-quick-product')?.addEventListener('click', openQuickDialog);
  page.querySelectorAll('[data-open-quick-product]').forEach(btn => btn.addEventListener('click', openQuickDialog));
  quickDialog?.querySelectorAll('[data-quick-close]').forEach(btn => btn.addEventListener('click', () => quickDialog.close()));
  quickDialog?.addEventListener('click', (e) => {
    if (e.target === quickDialog) quickDialog.close();
  });
  quickType?.addEventListener('change', syncQuickTypeUI);

  catalogSearch?.addEventListener('input', () => {
    if (emptySearchLabel) {
      const q = catalogSearch.value.trim();
      emptySearchLabel.textContent = q ? q : 'producto rápido';
    }
  });

  quickForm?.addEventListener('submit', async (e) => {
    e.preventDefault();
    if (quickErr) { quickErr.hidden = true; quickErr.textContent = ''; }

    const showQuickErr = (msg) => {
      if (quickErr) {
        quickErr.textContent = msg;
        quickErr.hidden = false;
      }
    };

    const nombre = (quickName?.value || '').trim();
    if (!nombre || nombre.length > 200) {
      showQuickErr('Ingresa el nombre del producto (entre 1 y 200 caracteres).');
      quickName?.focus();
      return;
    }

    const isInsumo = quickType?.value === 'Insumo';
    const vendible = !isInsumo && Boolean(quickVendible?.checked);
    const priceRaw = (quickPrice?.value || '').trim();
    const costRaw = (quickCost?.value || '').trim();
    const qtyRaw = (quickQty?.value || '').trim();

    if (!isInsumo) {
      const pCheck = parseStrictDecimal(priceRaw || '0', 2);
      if (!pCheck.ok || (vendible && pCheck.value <= 0)) {
        showQuickErr(vendible
          ? 'Asigna un precio de venta mayor a 0 (máximo 2 decimales) para mostrarlo en caja.'
          : 'El precio de venta debe ser 0 o mayor con máximo 2 decimales.');
        quickPrice?.focus();
        return;
      }
    }

    if (costRaw) {
      const cCheck = parseStrictDecimal(costRaw, 2);
      if (!cCheck.ok) {
        showQuickErr('El costo unitario debe ser mayor o igual a 0 con máximo 2 decimales.');
        quickCost?.focus();
        return;
      }
    }

    if (qtyRaw) {
      const qCheck = parseStrictDecimal(qtyRaw, 3);
      if (!qCheck.ok || (activeMode === 'Reposicion' && qCheck.value <= 0)) {
        showQuickErr(activeMode === 'Reposicion'
          ? 'La cantidad inicial en Reposición debe ser mayor a 0 (máximo 3 decimales).'
          : 'La cantidad debe ser 0 o mayor con máximo 3 decimales.');
        quickQty?.focus();
        return;
      }
    }

    const body = new FormData(quickForm);
    body.set('SucursalId', page.dataset.sucursalId || '');
    body.set('Vendible', vendible ? 'true' : 'false');
    if (isInsumo) body.set('PrecioVenta', '0');

    if (quickSubmit) {
      quickSubmit.disabled = true;
      quickSubmit.textContent = 'Guardando…';
    }

    try {
      const resp = await fetch('/inventario/cargas/producto-rapido', {
        method: 'POST',
        body
      });
      const data = await resp.json().catch(() => ({ ok: false, error: 'Respuesta inválida del servidor.' }));
      if (!resp.ok || !data.ok || !data.producto) {
        showQuickErr(data.error || 'No se pudo crear el producto.');
        return;
      }

      const created = data.producto;
      catalog.unshift(created);
      catalogById.set(created.id, created);
      searchableCatalog.unshift({
        ...created,
        searchText: normalize(`${created.nombre} ${created.codigo || ''} ${created.codigoBarras || ''} ${created.unidad || ''} ${tipoLabel(created.tipo)}`)
      });

      if (catalogZero) catalogZero.hidden = true;
      if (pickerBody) pickerBody.hidden = false;

      if (catalogSearch) catalogSearch.value = '';
      activeType = 'all';
      typeButtons.forEach(b => b.classList.toggle('is-active', b.dataset.typeFilter === 'all'));

      quickForm.reset();
      syncQuickTypeUI();
      quickDialog?.close();

      addProductFromCatalog(created.id, qtyRaw, costRaw);
      showToast(`Producto «${created.nombre}» creado y agregado a la tabla.`);
    } catch {
      showQuickErr('Error de conexión al crear el producto. Verifica tu red e intenta de nuevo.');
    } finally {
      if (quickSubmit) {
        quickSubmit.disabled = false;
        quickSubmit.textContent = 'Crear y agregar a la tabla';
      }
    }
  });

  /* -------------------- TABLA DE PRODUCTOS SELECCIONADOS -------------------- */
  const hideClientErrors = () => {
    if (clientErrorsBox) {
      clientErrorsBox.hidden = true;
      clientErrorsBox.replaceChildren();
    }
  };

  const renderDeltaBadge = (cell, v) => {
    cell.replaceChildren();
    if (v.result === null || v.delta === null) {
      cell.textContent = '—';
      return;
    }
    const strong = document.createElement('strong');
    strong.textContent = fmtQty(v.result);
    const space = document.createTextNode(' ');
    const span = document.createElement('span');
    const cls = v.delta > 0 ? 'is-pos' : v.delta < 0 ? 'is-neg' : 'is-zero';
    span.className = `ci-delta ${cls}`;
    span.textContent = v.delta > 0 ? `+${fmtQty(v.delta)}` : v.delta < 0 ? fmtQty(v.delta) : '0';
    cell.append(strong, space, span);
  };

  const updateRowDom = (tr, row, productCounts, forceShowErrors = false) => {
    const v = validateRow(row, productCounts);
    const qtyInput = tr.querySelector('[data-qty-input]');
    const costInput = tr.querySelector('[data-cost-input]');
    const prodErrEl = tr.querySelector('[data-prod-error]');
    const qtyErrEl = tr.querySelector('[data-qty-error]');
    const costErrEl = tr.querySelector('[data-cost-error]');
    const resultCell = tr.querySelector('[data-result-cell]');

    const showQtyErr = (row.touchedQty || forceShowErrors) && Boolean(v.qtyError);
    const showCostErr = (row.touchedCost || forceShowErrors) && Boolean(v.costError);
    const showProdErr = Boolean(v.prodError);

    if (prodErrEl) {
      prodErrEl.textContent = v.prodError;
      prodErrEl.hidden = !showProdErr;
    }
    if (qtyErrEl) {
      qtyErrEl.textContent = showQtyErr ? v.qtyError : '';
      qtyErrEl.hidden = !showQtyErr;
    }
    if (costErrEl) {
      costErrEl.textContent = showCostErr ? v.costError : '';
      costErrEl.hidden = !showCostErr;
    }
    if (qtyInput) qtyInput.setAttribute('aria-invalid', showQtyErr ? 'true' : 'false');
    if (costInput) costInput.setAttribute('aria-invalid', showCostErr ? 'true' : 'false');

    tr.classList.toggle('is-row-invalid', showProdErr || showQtyErr || showCostErr);
    if (resultCell) renderDeltaBadge(resultCell, v);
    return v;
  };

  const refreshSummaryBadges = (productCounts, forceShowErrors = false) => {
    const total = rowsState.length;
    if (selectedBadge) selectedBadge.textContent = `${total} ${total === 1 ? 'seleccionado' : 'seleccionados'}`;
    if (manualTabBadge) manualTabBadge.textContent = String(total);
    if (rowCounter) rowCounter.textContent = `${total} producto(s) seleccionado(s) (máx. ${MAX_ROWS})`;
    if (clearRowsBtn) clearRowsBtn.disabled = total === 0;
    if (emptyRows) emptyRows.hidden = total > 0;
    if (tableWrap) tableWrap.hidden = total === 0;

    if (!validationSummary) return;
    if (total === 0) {
      validationSummary.hidden = true;
      return;
    }
    let validCount = 0;
    let errorCount = 0;
    rowsState.forEach(r => {
      const v = validateRow(r, productCounts);
      if (v.valid) validCount++;
      else errorCount++;
    });
    validationSummary.hidden = false;
    if (errorCount === 0) {
      validationSummary.className = 'ci-validation-pill is-ok';
      validationSummary.textContent = `${validCount} listo(s) para validar`;
    } else {
      validationSummary.className = 'ci-validation-pill is-error';
      validationSummary.textContent = forceShowErrors
        ? `${errorCount} fila(s) con error por corregir`
        : `${validCount} listo(s) · ${errorCount} pendiente(s) o con error`;
    }
  };

  const refreshAllRowValidations = (forceShowErrors = false) => {
    const productCounts = getProductCounts();
    const results = [];
    rowsState.forEach(row => {
      const tr = tbody?.querySelector(`tr[data-row-key="${row.key}"]`);
      if (tr) results.push({ row, tr, v: updateRowDom(tr, row, productCounts, forceShowErrors) });
    });
    refreshSummaryBadges(productCounts, forceShowErrors);
    return results;
  };

  const renderRowsTable = () => {
    if (!tbody) return;
    tbody.replaceChildren();
    const productCounts = getProductCounts();

    rowsState.forEach((row, index) => {
      const prod = row.productId ? catalogById.get(row.productId) : null;
      const tr = document.createElement('tr');
      tr.dataset.rowKey = String(row.key);

      // #
      const tdIdx = document.createElement('td');
      tdIdx.className = 'ci-col-idx';
      tdIdx.textContent = String(index + 1);

      // Producto
      const tdProd = document.createElement('td');
      const prodWrap = document.createElement('div');
      prodWrap.className = 'ci-prod-cell';

      const hiddenProd = document.createElement('input');
      hiddenProd.type = 'hidden';
      hiddenProd.name = `Filas[${index}].Producto`;
      hiddenProd.value = prod ? prod.id : (row.rawProduct || '');
      prodWrap.append(hiddenProd);

      if (prod) {
        const nameEl = document.createElement('strong');
        nameEl.textContent = prod.nombre;
        const metaEl = document.createElement('small');
        const bits = [];
        if (prod.codigo) bits.push(prod.codigo);
        if (prod.codigoBarras) bits.push(`SKU ${prod.codigoBarras}`);
        bits.push(tipoLabel(prod.tipo));
        metaEl.textContent = bits.join(' · ');
        prodWrap.append(nameEl, metaEl);
      } else {
        // Fila importada con producto no reconocido: permite reasignar rápido desde el catálogo o quitar
        const fixSelect = document.createElement('select');
        fixSelect.className = 'ci-fix-select';
        fixSelect.setAttribute('aria-label', 'Corregir producto no encontrado');
        const emptyOpt = document.createElement('option');
        emptyOpt.value = '';
        emptyOpt.textContent = row.rawProduct
          ? `Corregir «${row.rawProduct}»…`
          : 'Seleccionar producto…';
        fixSelect.append(emptyOpt);
        catalog.forEach(c => {
          const opt = document.createElement('option');
          opt.value = c.id;
          opt.textContent = c.codigo ? `${c.nombre} (${c.codigo})` : c.nombre;
          fixSelect.append(opt);
        });
        fixSelect.addEventListener('change', () => {
          if (!fixSelect.value) return;
          row.productId = fixSelect.value;
          row.rawProduct = fixSelect.value;
          renderRowsTable();
          renderCatalogList();
        });
        prodWrap.append(fixSelect);
      }

      const prodErr = document.createElement('small');
      prodErr.className = 'ci-field-error';
      prodErr.dataset.prodError = '';
      prodErr.hidden = true;
      prodWrap.append(prodErr);
      tdProd.append(prodWrap);

      // Existencia actual
      const tdStock = document.createElement('td');
      tdStock.className = 'ci-num';
      tdStock.textContent = prod ? fmtQty(prod.existencia) : '—';

      // Unidad
      const tdUnit = document.createElement('td');
      tdUnit.textContent = prod ? prod.unidad : '—';

      // Cantidad
      const tdQty = document.createElement('td');
      const qtyInput = document.createElement('input');
      qtyInput.type = 'number';
      qtyInput.name = `Filas[${index}].Cantidad`;
      qtyInput.step = '0.001';
      qtyInput.min = '0';
      qtyInput.max = String(MAX_NUM);
      qtyInput.inputMode = 'decimal';
      qtyInput.placeholder = activeMode === 'Inicial' ? '0' : 'Ej. 10';
      qtyInput.value = row.cantidad;
      qtyInput.dataset.qtyInput = '';
      qtyInput.setAttribute('aria-label', prod ? `Cantidad para ${prod.nombre}` : 'Cantidad');
      qtyInput.addEventListener('input', () => {
        row.cantidad = qtyInput.value;
        row.touchedQty = true;
        hideClientErrors();
        updateRowDom(tr, row, getProductCounts(), false);
        refreshSummaryBadges(getProductCounts(), false);
      });
      qtyInput.addEventListener('blur', () => {
        row.touchedQty = true;
        updateRowDom(tr, row, getProductCounts(), false);
        refreshSummaryBadges(getProductCounts(), false);
      });
      const qtyErr = document.createElement('small');
      qtyErr.className = 'ci-field-error';
      qtyErr.dataset.qtyError = '';
      qtyErr.hidden = true;
      tdQty.append(qtyInput, qtyErr);

      // Costo unitario
      const tdCost = document.createElement('td');
      const costInput = document.createElement('input');
      costInput.type = 'number';
      costInput.name = `Filas[${index}].Costo`;
      costInput.step = '0.01';
      costInput.min = '0';
      costInput.max = String(MAX_NUM);
      costInput.inputMode = 'decimal';
      costInput.placeholder = prod ? `Actual: ${Number(prod.costo || 0).toFixed(2)}` : 'Opcional';
      costInput.value = row.costo;
      costInput.dataset.costInput = '';
      costInput.setAttribute('aria-label', prod ? `Costo unitario para ${prod.nombre}` : 'Costo unitario');
      costInput.addEventListener('input', () => {
        row.costo = costInput.value;
        row.touchedCost = true;
        hideClientErrors();
        updateRowDom(tr, row, getProductCounts(), false);
        refreshSummaryBadges(getProductCounts(), false);
      });
      costInput.addEventListener('blur', () => {
        row.touchedCost = true;
        updateRowDom(tr, row, getProductCounts(), false);
        refreshSummaryBadges(getProductCounts(), false);
      });
      const costErr = document.createElement('small');
      costErr.className = 'ci-field-error';
      costErr.dataset.costError = '';
      costErr.hidden = true;
      tdCost.append(costInput, costErr);

      // Resultante
      const tdRes = document.createElement('td');
      tdRes.className = 'ci-num';
      tdRes.dataset.resultCell = '';

      // Acción
      const tdAct = document.createElement('td');
      tdAct.className = 'user-actions';
      const rmBtn = document.createElement('button');
      rmBtn.type = 'button';
      rmBtn.className = 'catalog-row-action ci-remove-btn';
      rmBtn.textContent = 'Quitar';
      rmBtn.addEventListener('click', () => {
        rowsState = rowsState.filter(x => x.key !== row.key);
        hideClientErrors();
        renderRowsTable();
        renderCatalogList();
      });
      tdAct.append(rmBtn);

      tr.append(tdIdx, tdProd, tdStock, tdUnit, tdQty, tdCost, tdRes, tdAct);
      tbody.append(tr);
      updateRowDom(tr, row, productCounts, false);
    });

    refreshSummaryBadges(productCounts, false);
  };

  /* -------------------- EVENTOS DEL BUSCADOR Y FORMULARIOS -------------------- */
  catalogSearch?.addEventListener('input', renderCatalogList);
  catalogSearch?.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && catalogSearch.value) {
      e.preventDefault();
      catalogSearch.value = '';
      renderCatalogList();
    } else if (e.key === 'Enter') {
      e.preventDefault();
      const firstBtn = catalogList?.querySelector('.ci-catalog-item');
      firstBtn?.click();
    }
  });
  catalogClear?.addEventListener('click', () => {
    if (catalogSearch) {
      catalogSearch.value = '';
      catalogSearch.focus();
    }
    renderCatalogList();
  });

  typeButtons.forEach(btn => {
    btn.addEventListener('click', () => {
      activeType = btn.dataset.typeFilter || 'all';
      typeButtons.forEach(b => b.classList.toggle('is-active', b === btn));
      renderCatalogList();
    });
  });

  clearRowsBtn?.addEventListener('click', () => {
    if (rowsState.length === 0) return;
    if (!window.confirm('¿Deseas quitar todos los productos seleccionados de la tabla?')) return;
    rowsState = [];
    hideClientErrors();
    renderRowsTable();
    renderCatalogList();
  });

  manualForm?.addEventListener('submit', (e) => {
    hideClientErrors();
    if (rowsState.length === 0) {
      e.preventDefault();
      showClientErrorList(['Agrega al menos un producto desde la lista superior antes de validar.']);
      catalogSearch?.focus();
      return;
    }

    rowsState.forEach(r => { r.touchedQty = true; r.touchedCost = true; });
    const evaluated = refreshAllRowValidations(true);
    const errors = [];
    let firstInvalidInput = null;

    evaluated.forEach(({ tr, v }, idx) => {
      const label = v.prod ? v.prod.nombre : `Fila ${idx + 1}`;
      if (v.prodError) {
        errors.push(`Fila ${idx + 1}: ${v.prodError}`);
        firstInvalidInput ||= tr.querySelector('.ci-fix-select');
      }
      if (v.qtyError) {
        errors.push(`Fila ${idx + 1} (${label}): ${v.qtyError}`);
        firstInvalidInput ||= tr.querySelector('[data-qty-input]');
      }
      if (v.costError) {
        errors.push(`Fila ${idx + 1} (${label}): ${v.costError}`);
        firstInvalidInput ||= tr.querySelector('[data-cost-input]');
      }
    });

    if (errors.length > 0) {
      e.preventDefault();
      showClientErrorList(errors);
      firstInvalidInput?.focus();
      firstInvalidInput?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }
  });

  const showClientErrorList = (errors) => {
    if (!clientErrorsBox) return;
    clientErrorsBox.replaceChildren();
    const strong = document.createElement('strong');
    strong.textContent = `Revisa los datos antes de continuar (${errors.length}):`;
    const ul = document.createElement('ul');
    errors.slice(0, 12).forEach(msg => {
      const li = document.createElement('li');
      li.textContent = msg;
      ul.append(li);
    });
    if (errors.length > 12) {
      const li = document.createElement('li');
      li.textContent = `… y ${errors.length - 12} error(es) adicional(es).`;
      ul.append(li);
    }
    clientErrorsBox.append(strong, ul);
    clientErrorsBox.hidden = false;
    clientErrorsBox.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  };

  /* -------------------- VALIDACIÓN DE IMPORTACIÓN Y DRAG & DROP -------------------- */
  const dropzone = document.getElementById('ci-dropzone');
  const dropzoneTitle = document.getElementById('ci-dropzone-title');
  const importConfirmForm = document.getElementById('ci-import-confirm-form');
  const importConfirmDialog = document.getElementById('ci-import-confirm-dialog');
  const openImportConfirmBtn = document.getElementById('ci-open-import-confirm');
  const submitImportConfirmBtn = document.getElementById('ci-import-confirm-submit');

  const validateSelectedFile = () => {
    if (!fileInput) return '';
    const file = fileInput.files?.[0];
    if (!file) return 'Selecciona o arrastra un archivo Excel (.xlsx) o CSV (.csv) antes de validar.';
    const name = file.name.toLowerCase();
    if (!name.endsWith('.csv') && !name.endsWith('.xlsx')) {
      return 'Formato no permitido. Usa un archivo .xlsx o .csv.';
    }
    if (file.size === 0) return 'El archivo seleccionado está vacío.';
    if (file.size > MAX_FILE_BYTES) return 'El archivo excede el tamaño máximo permitido de 2 MB.';
    return '';
  };

  const updateFileMetaUI = () => {
    if (importErrorBox) importErrorBox.hidden = true;
    const file = fileInput?.files?.[0];
    if (!fileMeta) return;
    if (!file) {
      if (dropzoneTitle) dropzoneTitle.textContent = 'Arrastra tu archivo Excel aquí o haz clic para seleccionarlo';
      fileMeta.className = 'ci-file-meta';
      fileMeta.textContent = 'Formatos aceptados: Excel (.xlsx) o CSV (.csv) · Máx. 500 registros y 2 MB.';
      return;
    }
    const err = validateSelectedFile();
    if (dropzoneTitle) dropzoneTitle.textContent = file.name;
    if (err) {
      fileMeta.className = 'ci-file-meta is-error';
      fileMeta.textContent = err;
    } else {
      const kb = Math.max(1, Math.round(file.size / 1024));
      fileMeta.className = 'ci-file-meta is-ok';
      fileMeta.textContent = `Archivo listo para validar (${kb} KB).`;
    }
  };

  fileInput?.addEventListener('change', updateFileMetaUI);

  if (dropzone && fileInput) {
    ['dragenter', 'dragover'].forEach(evt => {
      dropzone.addEventListener(evt, (e) => {
        e.preventDefault();
        dropzone.classList.add('is-dragover');
      });
    });
    ['dragleave', 'drop'].forEach(evt => {
      dropzone.addEventListener(evt, (e) => {
        e.preventDefault();
        dropzone.classList.remove('is-dragover');
      });
    });
    dropzone.addEventListener('drop', (e) => {
      const files = e.dataTransfer?.files;
      if (files && files.length > 0) {
        try {
          const dt = new DataTransfer();
          dt.items.add(files[0]);
          fileInput.files = dt.files;
        } catch {
          // Respaldo si el navegador bloquea asignación de FileList
        }
        updateFileMetaUI();
      }
    });
    dropzone.addEventListener('keydown', (e) => {
      if (e.key === 'Enter' || e.key === ' ') {
        e.preventDefault();
        fileInput.click();
      }
    });
  }

  importForm?.addEventListener('submit', (e) => {
    const err = validateSelectedFile();
    if (err) {
      e.preventDefault();
      if (importErrorBox) {
        importErrorBox.textContent = err;
        importErrorBox.hidden = false;
      }
      fileInput?.focus();
    }
  });

  openImportConfirmBtn?.addEventListener('click', () => {
    if (importConfirmDialog && typeof importConfirmDialog.showModal === 'function') {
      importConfirmDialog.showModal();
    } else if (window.confirm('¿Confirmar la importación de todos los registros validados?')) {
      importConfirmForm?.requestSubmit();
    }
  });

  importConfirmDialog?.querySelectorAll('[data-ci-dialog-close]').forEach(btn => {
    btn.addEventListener('click', () => importConfirmDialog.close());
  });

  importConfirmDialog?.addEventListener('click', (e) => {
    if (e.target === importConfirmDialog) importConfirmDialog.close();
  });

  submitImportConfirmBtn?.addEventListener('click', () => {
    submitImportConfirmBtn.disabled = true;
    submitImportConfirmBtn.textContent = 'Importando…';
    if (openImportConfirmBtn) openImportConfirmBtn.disabled = true;
    importConfirmForm?.submit();
  });

  /* -------------------- FILTRO DE HISTORIAL -------------------- */
  const filterHistory = () => {
    if (historyRows.length === 0) return;
    const terms = normalize(historySearch?.value || '').split(/\s+/).filter(Boolean);
    const mode = historyMode?.value || '';
    let visible = 0;
    historyRows.forEach(tr => {
      const haystack = normalize(tr.dataset.search || '');
      const rowMode = tr.dataset.mode || '';
      const okMode = !mode || rowMode === mode;
      const okQuery = terms.length === 0 || terms.every(t => haystack.includes(t));
      const show = okMode && okQuery;
      tr.hidden = !show;
      if (show) visible++;
    });
    if (historyCount) historyCount.textContent = `${visible} ${visible === 1 ? 'carga' : 'cargas'}`;
    if (historyEmptyFilter) historyEmptyFilter.hidden = visible > 0;
  };

  historySearch?.addEventListener('input', filterHistory);
  historyMode?.addEventListener('change', filterHistory);

  /* -------------------- CAMBIO DE SUCURSAL Y CONFIRMACIÓN -------------------- */
  branchSelect?.addEventListener('change', () => {
    const next = branchSelect.value;
    if (!next) return;
    if (rowsState.length > 0 && !window.confirm('Al cambiar de sucursal se recargarán las existencias actuales y se limpiarán las filas sin confirmar. ¿Continuar?')) {
      branchSelect.value = page.dataset.sucursalId || next;
      return;
    }
    window.location.assign(`/inventario/cargas?sucursalId=${encodeURIComponent(next)}&tab=${encodeURIComponent(activeTab)}`);
  });

  confirmForm?.addEventListener('submit', () => {
    if (confirmBtn) {
      confirmBtn.disabled = true;
      confirmBtn.textContent = 'Registrando carga…';
    }
  });

  /* -------------------- INICIALIZACIÓN -------------------- */
  initialRows.forEach(item => {
    const raw = (item.producto || '').toString().trim();
    const qty = (item.cantidad || '').toString().trim();
    const cost = (item.costo || '').toString().trim();
    if (!raw && !qty && !cost) return;
    const matched = findProductByKey(raw);
    rowsState.push({
      key: nextRowKey++,
      productId: matched ? matched.id : '',
      rawProduct: raw,
      cantidad: qty,
      costo: cost,
      touchedQty: true,
      touchedCost: cost.length > 0
    });
  });

  syncMode(activeMode);
  setActiveTab(activeTab, false);
  renderCatalogList();
  renderRowsTable();

  if (page.dataset.hasPreview === 'true') {
    const target = document.getElementById('ci-import-results') || document.getElementById('ci-preview-section');
    target?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }
})();
