(() => {
  const posMain = document.getElementById('pos-main');
  if (!posMain) return;

  const $ = id => document.getElementById(id);
  const esc = v => String(v ?? '').replace(/[&<>"']/g, x => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[x]));
  const STORAGE_KEY = 'sistemi-pos-ui-prefs-v1';

  const isTouchDevice = () =>
    window.matchMedia('(pointer: coarse)').matches ||
    window.matchMedia('(any-pointer: coarse)').matches ||
    (navigator.maxTouchPoints || 0) > 0;

  const DEFAULT_COL_ORDER = ['cat', 'catalog', 'order'];
  const MIN_CAT_W = 115;
  const MAX_CAT_W = 320;
  const MIN_ORDER_W = 245;
  const MAX_ORDER_W = 560;
  const MIN_CATALOG_W = 260;

  function normalizeColumnOrder(raw) {
    if (!Array.isArray(raw) || raw.length !== 3) return [...DEFAULT_COL_ORDER];
    const clean = raw.filter(c => DEFAULT_COL_ORDER.includes(c));
    return clean.length === 3 && new Set(clean).size === 3 ? clean : [...DEFAULT_COL_ORDER];
  }

  function clampNum(val, min, max) {
    const n = Number(val);
    if (!Number.isFinite(n)) return null;
    return Math.round(Math.min(max, Math.max(min, n)));
  }

  const PRESETS = {
    tablet: {
      orderWidth: 'normal',
      menuCols: 'auto',
      catLayout: 'normal',
      cardDensity: 'compacta',
      hideNoPhoto: true,
      keypadMode: 'auto',
      keypadSize: 'md',
      keypadPosNum: null,
      keypadPosQwerty: null,
      beginnerGuides: true,
      catWidthPx: null,
      orderWidthPx: null,
      columnOrder: [...DEFAULT_COL_ORDER]
    },
    'orden-amplia': {
      orderWidth: 'amplia',
      menuCols: '3',
      catLayout: 'compacta',
      cardDensity: 'compacta',
      hideNoPhoto: true,
      keypadMode: 'auto',
      keypadSize: 'md',
      keypadPosNum: null,
      keypadPosQwerty: null,
      beginnerGuides: true,
      catWidthPx: null,
      orderWidthPx: null,
      columnOrder: [...DEFAULT_COL_ORDER]
    },
    'catalogo-max': {
      orderWidth: 'compacta',
      menuCols: '4',
      catLayout: 'superior',
      cardDensity: 'ultra',
      hideNoPhoto: true,
      keypadMode: 'auto',
      keypadSize: 'sm',
      keypadPosNum: null,
      keypadPosQwerty: null,
      beginnerGuides: true,
      catWidthPx: null,
      orderWidthPx: null,
      columnOrder: [...DEFAULT_COL_ORDER]
    },
    clasico: {
      orderWidth: 'normal',
      menuCols: 'auto',
      catLayout: 'normal',
      cardDensity: 'estandar',
      hideNoPhoto: false,
      keypadMode: 'off',
      keypadSize: 'md',
      keypadPosNum: null,
      keypadPosQwerty: null,
      beginnerGuides: true,
      catWidthPx: null,
      orderWidthPx: null,
      columnOrder: [...DEFAULT_COL_ORDER]
    }
  };

  function clonePos(p) {
    return p && Number.isFinite(p.left) && Number.isFinite(p.top) ? { left: Math.round(p.left), top: Math.round(p.top) } : null;
  }

  function clonePrefs(src) {
    return {
      ...src,
      keypadPosNum: clonePos(src.keypadPosNum),
      keypadPosQwerty: clonePos(src.keypadPosQwerty),
      columnOrder: normalizeColumnOrder(src.columnOrder)
    };
  }

  const DEFAULT_PREFS = clonePrefs(PRESETS.tablet);

  function normalizeKeypadMode(raw) {
    if (['auto', 'always', 'numeric', 'off'].includes(raw)) return raw;
    if (raw === 'left' || raw === 'right') return 'auto';
    return DEFAULT_PREFS.keypadMode;
  }

  function loadPrefs() {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) return clonePrefs(DEFAULT_PREFS);
      const parsed = JSON.parse(raw);
      return {
        orderWidth: ['compacta', 'normal', 'amplia', 'extra'].includes(parsed.orderWidth) ? parsed.orderWidth : DEFAULT_PREFS.orderWidth,
        menuCols: ['auto', '2', '3', '4', '5'].includes(String(parsed.menuCols)) ? String(parsed.menuCols) : DEFAULT_PREFS.menuCols,
        catLayout: ['normal', 'compacta', 'superior'].includes(parsed.catLayout) ? parsed.catLayout : DEFAULT_PREFS.catLayout,
        cardDensity: ['ultra', 'compacta', 'estandar'].includes(parsed.cardDensity) ? parsed.cardDensity : DEFAULT_PREFS.cardDensity,
        hideNoPhoto: typeof parsed.hideNoPhoto === 'boolean' ? parsed.hideNoPhoto : DEFAULT_PREFS.hideNoPhoto,
        keypadMode: normalizeKeypadMode(parsed.keypadMode),
        keypadSize: ['sm', 'md', 'lg'].includes(parsed.keypadSize) ? parsed.keypadSize : DEFAULT_PREFS.keypadSize,
        keypadPosNum: clonePos(parsed.keypadPosNum),
        keypadPosQwerty: clonePos(parsed.keypadPosQwerty),
        beginnerGuides: typeof parsed.beginnerGuides === 'boolean' ? parsed.beginnerGuides : DEFAULT_PREFS.beginnerGuides,
        catWidthPx: parsed.catWidthPx == null ? null : clampNum(parsed.catWidthPx, MIN_CAT_W, MAX_CAT_W),
        orderWidthPx: parsed.orderWidthPx == null ? null : clampNum(parsed.orderWidthPx, MIN_ORDER_W, MAX_ORDER_W),
        columnOrder: normalizeColumnOrder(parsed.columnOrder)
      };
    } catch {
      return clonePrefs(DEFAULT_PREFS);
    }
  }

  let prefs = loadPrefs();
  const branchGuideSettings = JSON.parse($('pos-settings-data')?.textContent || '{}');
  let showBranchGuides = branchGuideSettings.mostrarGuias !== false;
  let allowBranchNoStock = Boolean(branchGuideSettings.permitirVentaSinExistencias);
  let isEditingLayout = false;
  let editSnapshot = null;

  function savePrefs() {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(prefs));
    } catch { /* ignore storage quota/private mode */ }
  }

  function detectMatchingPreset() {
    if (prefs.catWidthPx != null || prefs.orderWidthPx != null) return '';
    if (normalizeColumnOrder(prefs.columnOrder).join(',') !== DEFAULT_COL_ORDER.join(',')) return '';
    for (const [key, preset] of Object.entries(PRESETS)) {
      const same = ['orderWidth', 'menuCols', 'catLayout', 'cardDensity', 'hideNoPhoto', 'keypadMode', 'beginnerGuides']
        .every(k => prefs[k] === preset[k]);
      if (same) return key;
    }
    return '';
  }

  function applyGridVars() {
    const order = normalizeColumnOrder(prefs.columnOrder);
    if (prefs.catWidthPx != null) {
      posMain.style.setProperty('--pos-cat-w-custom', `${prefs.catWidthPx}px`);
    } else {
      posMain.style.removeProperty('--pos-cat-w-custom');
    }
    if (prefs.orderWidthPx != null) {
      posMain.style.setProperty('--pos-order-w-custom', `${prefs.orderWidthPx}px`);
    } else {
      posMain.style.removeProperty('--pos-order-w-custom');
    }

    if (prefs.catLayout === 'superior') {
      const twoCols = order.filter(c => c !== 'cat');
      const tracks = twoCols.map(c => c === 'order' ? 'var(--pos-order-w-eff)' : 'minmax(0, 1fr)').join(' ');
      const catalogCol = twoCols.indexOf('catalog') + 1;
      const orderCol = twoCols.indexOf('order') + 1;
      posMain.style.setProperty('--pos-grid-cols', tracks);
      posMain.style.setProperty('--pos-grid-rows', 'auto minmax(0, 1fr)');
      posMain.style.setProperty('--pos-cat-col', `${catalogCol} / ${catalogCol + 1}`);
      posMain.style.setProperty('--pos-cat-row', '1 / 2');
      posMain.style.setProperty('--pos-catalog-col', `${catalogCol} / ${catalogCol + 1}`);
      posMain.style.setProperty('--pos-catalog-row', '2 / 3');
      posMain.style.setProperty('--pos-order-col', `${orderCol} / ${orderCol + 1}`);
      posMain.style.setProperty('--pos-order-row', '1 / 3');
    } else {
      const tracks = order.map(c =>
        c === 'cat' ? 'var(--pos-cat-w-eff)' : c === 'order' ? 'var(--pos-order-w-eff)' : 'minmax(0, 1fr)'
      ).join(' ');
      const catCol = order.indexOf('cat') + 1;
      const catalogCol = order.indexOf('catalog') + 1;
      const orderCol = order.indexOf('order') + 1;
      posMain.style.setProperty('--pos-grid-cols', tracks);
      posMain.style.setProperty('--pos-grid-rows', 'minmax(0, 1fr)');
      posMain.style.setProperty('--pos-cat-col', `${catCol} / ${catCol + 1}`);
      posMain.style.setProperty('--pos-cat-row', '1 / 2');
      posMain.style.setProperty('--pos-catalog-col', `${catalogCol} / ${catalogCol + 1}`);
      posMain.style.setProperty('--pos-catalog-row', '1 / 2');
      posMain.style.setProperty('--pos-order-col', `${orderCol} / ${orderCol + 1}`);
      posMain.style.setProperty('--pos-order-row', '1 / 2');
    }
  }

  let lastAutoCols = '';
  function computeAutoColsForWidth(widthPx) {
    if (prefs.cardDensity === 'estandar') {
      if (widthPx >= 1020) return 5;
      if (widthPx >= 740) return 4;
      if (widthPx >= 460) return 3;
      return 2;
    }
    if (widthPx >= 960) return 5;
    if (widthPx >= 660) return 4;
    if (widthPx >= 380) return 3;
    return 2;
  }

  function syncAutoMenuCols() {
    const catalogPanel = $('pos-catalog-panel');
    if (!catalogPanel || window.innerWidth <= 900) return;
    const w = catalogPanel.clientWidth;
    if (w <= 0) return;
    const cols = String(computeAutoColsForWidth(w));
    if (lastAutoCols !== cols) {
      lastAutoCols = cols;
      posMain.dataset.posAutoCols = cols;
    }
    if (isEditingLayout) {
      syncEditorToolbarUi();
      syncColumnEditHeaders();
    }
  }

  function effectiveMenuCols() {
    return prefs.menuCols === 'auto' ? (posMain.dataset.posAutoCols || '3') : prefs.menuCols;
  }

  function applyPrefs() {
    posMain.dataset.posOrderWidth = prefs.orderWidth;
    posMain.dataset.posMenuCols = prefs.menuCols;
    posMain.dataset.posCatLayout = prefs.catLayout;
    posMain.dataset.posCardDensity = prefs.cardDensity;
    posMain.dataset.posHideNophoto = String(Boolean(prefs.hideNoPhoto));
    document.body.dataset.posGuides = String(showBranchGuides);
    applyGridVars();
    syncNumericInputModes();
    syncCustomizeUi();
    syncOrderGuide();
    window.requestAnimationFrame(() => {
      syncAutoMenuCols();
      if (isEditingLayout) {
        syncEditorToolbarUi();
        syncColumnEditHeaders();
        positionResizeHandles();
      }
    });
  }

  // ── 1. Customization Modal ──────────────────────────────────────────────────
  const customizeModal = $('pos-customize-modal');

  function syncCustomizeUi() {
    if (!customizeModal) return;
    customizeModal.querySelectorAll('[data-pref-group]').forEach(group => {
      const key = group.dataset.prefGroup;
      group.querySelectorAll('[data-pref-val]').forEach(btn => {
        const active = String(prefs[key]) === btn.dataset.prefVal;
        btn.classList.toggle('is-active', active);
        btn.setAttribute('aria-pressed', String(active));
      });
    });
    const activePreset = detectMatchingPreset();
    customizeModal.querySelectorAll('[data-preset]').forEach(btn => {
      const active = btn.dataset.preset === activePreset;
      btn.classList.toggle('is-active', active);
      btn.setAttribute('aria-pressed', String(active));
    });
    const hideNoPhoto = $('pref-hide-no-photo');
    if (hideNoPhoto) hideNoPhoto.checked = Boolean(prefs.hideNoPhoto);
    const guidesChk = $('pref-beginner-guides');
    if (guidesChk) {
      guidesChk.checked = showBranchGuides;
      guidesChk.disabled = !branchGuideSettings.puedeConfigurarGuias;
    }
    const noStockRow = $('pref-allow-no-stock-row');
    const noStockChk = $('pref-allow-no-stock');
    if (noStockRow && noStockChk) {
      const canConfigure = Boolean(branchGuideSettings.puedeConfigurarGuias);
      noStockRow.hidden = !canConfigure;
      noStockChk.checked = allowBranchNoStock;
      noStockChk.disabled = !canConfigure;
    }
  }

  function openCustomizeModal() {
    if (!customizeModal) return;
    hideKeypad();
    syncCustomizeUi();
    customizeModal.hidden = false;
    customizeModal.querySelector('[data-preset]')?.focus();
  }

  function closeCustomizeModal() {
    if (customizeModal) customizeModal.hidden = true;
  }

  if (customizeModal) {
    customizeModal.querySelectorAll('[data-close-customize]').forEach(btn =>
      btn.addEventListener('click', closeCustomizeModal));
    customizeModal.addEventListener('click', e => {
      if (e.target === customizeModal) closeCustomizeModal();
    });

    customizeModal.querySelectorAll('[data-preset]').forEach(btn => {
      btn.addEventListener('click', () => {
        const preset = PRESETS[btn.dataset.preset];
        if (!preset) return;
        prefs = clonePrefs(preset);
        if (!isEditingLayout) savePrefs();
        applyPrefs();
        window.__posBridge?.toast?.(`Diseño aplicado: ${btn.querySelector('strong')?.textContent || ''}.`);
      });
    });

    customizeModal.querySelectorAll('[data-pref-group]').forEach(group => {
      const key = group.dataset.prefGroup;
      group.querySelectorAll('[data-pref-val]').forEach(btn => {
        btn.addEventListener('click', () => {
          prefs[key] = btn.dataset.prefVal;
          if (key === 'orderWidth') prefs.orderWidthPx = null;
          if (key === 'catLayout' && btn.dataset.prefVal !== 'superior') prefs.catWidthPx = null;
          if (!isEditingLayout) savePrefs();
          applyPrefs();
          if (key === 'orderWidth' && (prefs.orderWidth === 'amplia' || prefs.orderWidth === 'extra') && prefs.menuCols === 'auto') {
            window.__posBridge?.toast?.('Columna de Orden ampliada · el menú se adaptó automáticamente.');
          }
        });
      });
    });

    $('pref-hide-no-photo')?.addEventListener('change', e => {
      prefs.hideNoPhoto = Boolean(e.target.checked);
      if (!isEditingLayout) savePrefs();
      applyPrefs();
    });

    $('pref-beginner-guides')?.addEventListener('change', async e => {
      const input = e.target;
      input.disabled = true;
      try {
        const response = await fetch('/pos/configuracion/guias', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', RequestVerificationToken: document.querySelector('#pos-antiforgery input')?.value || '' },
          body: JSON.stringify({ sucursalId: branchGuideSettings.sucursalId, mostrar: input.checked })
        });
        if (!response.ok || response.redirected) throw new Error('No se pudo guardar la configuración de la sucursal.');
        const result = await response.json();
        showBranchGuides = result.mostrar;
        applyPrefs();
        syncOrderGuide();
        window.__posBridge?.toast?.('Mensajes de guía guardados para esta sucursal.');
      } catch (error) {
        input.checked = showBranchGuides;
        window.__posBridge?.toast?.(error.message);
      } finally { input.disabled = !branchGuideSettings.puedeConfigurarGuias; }
    });

    $('pref-allow-no-stock')?.addEventListener('change', async e => {
      const input = e.target;
      input.disabled = true;
      try {
        const response = await fetch('/pos/configuracion/ventas-sin-existencias', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', RequestVerificationToken: document.querySelector('#pos-antiforgery input')?.value || '' },
          body: JSON.stringify({ sucursalId: branchGuideSettings.sucursalId, permitir: input.checked })
        });
        if (!response.ok || response.redirected) throw new Error('No se pudo guardar la configuración de existencias.');
        const result = await response.json();
        allowBranchNoStock = Boolean(result.permitir);
        window.__posBridge?.setAllowNoStock?.(allowBranchNoStock);
        window.__posBridge?.toast?.(allowBranchNoStock
          ? 'Modo pruebas activado: ventas sin existencias permitidas y alertas de stock ocultas.'
          : 'Control habitual de existencias restablecido en el POS.');
      } catch (error) {
        input.checked = allowBranchNoStock;
        window.__posBridge?.toast?.(error.message);
      } finally { input.disabled = !branchGuideSettings.puedeConfigurarGuias; }
    });

    window.addEventListener('pos:branch-settings-changed', e => {
      if (typeof e.detail?.permitirVentaSinExistencias === 'boolean') {
        allowBranchNoStock = e.detail.permitirVentaSinExistencias;
        const chk = $('pref-allow-no-stock');
        if (chk) chk.checked = allowBranchNoStock;
      }
    });

    $('pos-custom-reset')?.addEventListener('click', () => {
      prefs = clonePrefs(DEFAULT_PREFS);
      if (!isEditingLayout) savePrefs();
      applyPrefs();
      window.__posBridge?.toast?.('Se restablecieron los ajustes recomendados para tablet.');
    });

    $('pos-launch-live-editor')?.addEventListener('click', () => {
      closeCustomizeModal();
      enterLayoutEditMode();
    });
  }

  // ── 1b. Live Visual Layout Editor (Drag-to-Resize & Drag-to-Reorder Columns) ─
  const posLayout = posMain.querySelector('.pos-layout');
  const editorBar = $('pos-layout-editor-bar');
  const COL_META = {
    cat: { id: 'pos-category-panel', label: 'Categorías' },
    catalog: { id: 'pos-catalog-panel', label: 'Menú' },
    order: { id: 'order-panel', label: 'Orden nueva' }
  };

  let handlesLayer = null;
  let resizeTooltip = null;
  let topDropBanner = null;
  const colHeaders = {};

  function getColEl(colKey) {
    return $(COL_META[colKey]?.id);
  }

  function ensureEditOverlays() {
    if (!posLayout) return;

    // 1. Inject per-column drag/reorder header strip (hidden when not editing)
    for (const key of DEFAULT_COL_ORDER) {
      if (colHeaders[key]) continue;
      const panel = getColEl(key);
      if (!panel) continue;
      const bar = document.createElement('div');
      bar.className = 'pos-edit-col-bar';
      bar.dataset.editCol = key;
      bar.hidden = true;
      bar.innerHTML = `
        <div class="pos-edit-col-drag" data-drag-col="${key}" title="Arrastra para mover ${COL_META[key].label} de lugar">
          <span class="pos-edit-grip" aria-hidden="true">⋮⋮</span>
          <strong>${COL_META[key].label}</strong>
          <span class="pos-edit-col-size" data-col-size="${key}"></span>
        </div>
        <div class="pos-edit-col-btns">
          ${key === 'cat' ? `<button type="button" class="pos-edit-mini-btn" data-toggle-cat-top title="Cambiar entre barra superior y columna">⬆ Arriba</button>` : ''}
          <button type="button" class="pos-edit-mini-btn" data-move-col="${key}" data-move-dir="-1" title="Mover a la izquierda" aria-label="Mover ${COL_META[key].label} a la izquierda">◀</button>
          <button type="button" class="pos-edit-mini-btn" data-move-col="${key}" data-move-dir="1" title="Mover a la derecha" aria-label="Mover ${COL_META[key].label} a la derecha">▶</button>
        </div>
      `;
      panel.prepend(bar);
      colHeaders[key] = bar;
      wireColumnHeaderEvents(bar, key);
    }

    // 2. Inject vertical resize handles overlay inside .pos-layout
    if (!handlesLayer) {
      handlesLayer = document.createElement('div');
      handlesLayer.className = 'pos-layout-handles';
      handlesLayer.id = 'pos-layout-handles';
      handlesLayer.hidden = true;
      handlesLayer.innerHTML = `
        <div class="pos-top-drop-zone" id="pos-top-drop-zone" hidden>⬇ Suelta aquí para colocar Categorías en barra superior</div>
        <div class="pos-layout-handle" data-handle-idx="0" role="separator" aria-orientation="vertical" aria-label="Arrastrar para cambiar ancho de columna" title="Arrastra para cambiar el ancho (doble toque para restablecer)" hidden>
          <span class="pos-layout-handle-line"></span>
          <span class="pos-layout-handle-pill" aria-hidden="true">↔</span>
        </div>
        <div class="pos-layout-handle" data-handle-idx="1" role="separator" aria-orientation="vertical" aria-label="Arrastrar para cambiar ancho de columna" title="Arrastra para cambiar el ancho (doble toque para restablecer)" hidden>
          <span class="pos-layout-handle-line"></span>
          <span class="pos-layout-handle-pill" aria-hidden="true">↔</span>
        </div>
        <div class="pos-resize-tooltip" id="pos-resize-tooltip" hidden></div>
      `;
      posLayout.appendChild(handlesLayer);
      resizeTooltip = $('pos-resize-tooltip');
      topDropBanner = $('pos-top-drop-zone');
      handlesLayer.querySelectorAll('.pos-layout-handle').forEach(wireResizeHandle);
    }
  }

  function activeSideBySideCols() {
    const order = normalizeColumnOrder(prefs.columnOrder);
    return prefs.catLayout === 'superior' ? order.filter(c => c !== 'cat') : order;
  }

  function moveColumnByDelta(colKey, delta) {
    if (prefs.catLayout === 'superior' && colKey === 'cat') return;
    const order = normalizeColumnOrder(prefs.columnOrder);
    const visible = activeSideBySideCols();
    const curVisIdx = visible.indexOf(colKey);
    const nextVisIdx = curVisIdx + delta;
    if (curVisIdx < 0 || nextVisIdx < 0 || nextVisIdx >= visible.length) return;
    const targetKey = visible[nextVisIdx];
    const idxA = order.indexOf(colKey);
    const idxB = order.indexOf(targetKey);
    order[idxA] = targetKey;
    order[idxB] = colKey;
    prefs.columnOrder = order;
    applyPrefs();
  }

  function reorderColumnToTarget(sourceKey, targetKey) {
    if (sourceKey === targetKey) return;
    const order = normalizeColumnOrder(prefs.columnOrder);
    const fromIdx = order.indexOf(sourceKey);
    const toIdx = order.indexOf(targetKey);
    if (fromIdx < 0 || toIdx < 0) return;
    order.splice(fromIdx, 1);
    order.splice(toIdx, 0, sourceKey);
    prefs.columnOrder = order;
    applyPrefs();
  }

  function syncColumnEditHeaders() {
    if (!isEditingLayout) return;
    const visible = activeSideBySideCols();
    const catSuperior = prefs.catLayout === 'superior';

    for (const key of DEFAULT_COL_ORDER) {
      const bar = colHeaders[key];
      if (!bar) continue;
      bar.hidden = !isEditingLayout;

      const sizeEl = bar.querySelector(`[data-col-size="${key}"]`);
      const panel = getColEl(key);
      if (sizeEl && panel) {
        if (key === 'catalog') {
          sizeEl.textContent = `${effectiveMenuCols()} cols`;
        } else if (key === 'cat' && catSuperior) {
          sizeEl.textContent = 'Barra superior';
        } else {
          sizeEl.textContent = `${Math.round(panel.getBoundingClientRect().width)} px`;
        }
      }

      const toggleTopBtn = bar.querySelector('[data-toggle-cat-top]');
      if (toggleTopBtn) {
        toggleTopBtn.textContent = catSuperior ? '⬅ Columna' : '⬆ Arriba';
        toggleTopBtn.title = catSuperior ? 'Volver Categorías a columna vertical' : 'Mover Categorías a barra superior';
      }

      const leftBtn = bar.querySelector('[data-move-dir="-1"]');
      const rightBtn = bar.querySelector('[data-move-dir="1"]');
      const visIdx = visible.indexOf(key);
      const hideArrows = (key === 'cat' && catSuperior) || window.innerWidth <= 900;
      if (leftBtn) {
        leftBtn.hidden = hideArrows;
        leftBtn.disabled = visIdx <= 0;
      }
      if (rightBtn) {
        rightBtn.hidden = hideArrows;
        rightBtn.disabled = visIdx < 0 || visIdx >= visible.length - 1;
      }
    }
  }

  function syncEditorToolbarUi() {
    if (!editorBar) return;
    const catMode = prefs.catLayout === 'superior' ? 'superior' : 'normal';
    editorBar.querySelectorAll('[data-ed-cat]').forEach(btn => {
      const active = btn.dataset.edCat === catMode;
      btn.classList.toggle('is-active', active);
      btn.setAttribute('aria-pressed', String(active));
    });
    editorBar.querySelectorAll('[data-ed-cols]').forEach(btn => {
      const active = String(prefs.menuCols) === btn.dataset.edCols;
      btn.classList.toggle('is-active', active);
      btn.setAttribute('aria-pressed', String(active));
    });
    const autoBtn = $('pos-ed-cols-auto');
    if (autoBtn) {
      autoBtn.textContent = prefs.menuCols === 'auto' ? `Auto (${effectiveMenuCols()})` : 'Auto';
    }
    editorBar.querySelectorAll('[data-ed-density]').forEach(btn => {
      const active = prefs.cardDensity === btn.dataset.edDensity;
      btn.classList.toggle('is-active', active);
      btn.setAttribute('aria-pressed', String(active));
    });
    const noPhotoBtn = $('pos-ed-hide-nophoto');
    if (noPhotoBtn) {
      const active = Boolean(prefs.hideNoPhoto);
      noPhotoBtn.classList.toggle('is-active', active);
      noPhotoBtn.setAttribute('aria-pressed', String(active));
      noPhotoBtn.textContent = active ? 'Sin foto ✓' : 'Sin foto';
    }
  }

  function positionResizeHandles() {
    if (!handlesLayer || !posLayout) return;
    const showHandles = isEditingLayout && window.innerWidth >= 901;
    handlesLayer.hidden = !showHandles;
    if (!showHandles) return;

    const layoutRect = posLayout.getBoundingClientRect();
    const visible = activeSideBySideCols();
    const handleNodes = handlesLayer.querySelectorAll('.pos-layout-handle');

    handleNodes.forEach((h, idx) => {
      const leftKey = visible[idx];
      const rightKey = visible[idx + 1];
      if (!leftKey || !rightKey) {
        h.hidden = true;
        return;
      }
      const leftPanel = getColEl(leftKey);
      const rightPanel = getColEl(rightKey);
      if (!leftPanel || !rightPanel) {
        h.hidden = true;
        return;
      }
      const lr = leftPanel.getBoundingClientRect();
      const rr = rightPanel.getBoundingClientRect();
      const centerX = ((lr.right + rr.left) / 2) - layoutRect.left;
      h.dataset.leftCol = leftKey;
      h.dataset.rightCol = rightKey;
      h.style.left = `${Math.round(centerX)}px`;
      h.hidden = false;
    });
  }

  function showResizeTooltip(handle, text, clientY) {
    if (!resizeTooltip || !posLayout) return;
    const layoutRect = posLayout.getBoundingClientRect();
    const leftPx = parseFloat(handle.style.left || '0');
    const clampedLeft = Math.min(Math.max(84, leftPx), Math.max(84, layoutRect.width - 84));
    const topPx = Math.min(Math.max(48, clientY - layoutRect.top - 42), Math.max(48, layoutRect.height - 52));
    resizeTooltip.textContent = text;
    resizeTooltip.style.left = `${Math.round(clampedLeft)}px`;
    resizeTooltip.style.top = `${Math.round(topPx)}px`;
    resizeTooltip.hidden = false;
  }

  function wireResizeHandle(handle) {
    let dragging = false;
    let startX = 0;
    let startCatW = 180;
    let startOrderW = 320;
    let layoutW = 1000;
    let leftCol = '';
    let rightCol = '';
    let rafId = 0;

    handle.addEventListener('dblclick', e => {
      e.preventDefault();
      const l = handle.dataset.leftCol;
      const r = handle.dataset.rightCol;
      if (l === 'cat' || r === 'cat') prefs.catWidthPx = null;
      if (l === 'order' || r === 'order') prefs.orderWidthPx = null;
      applyPrefs();
      window.__posBridge?.toast?.('Ancho de columna restablecido al valor recomendado.');
    });

    handle.addEventListener('pointerdown', e => {
      if (!isEditingLayout || e.button > 0) return;
      leftCol = handle.dataset.leftCol || '';
      rightCol = handle.dataset.rightCol || '';
      if (!leftCol || !rightCol) return;

      const catPanel = getColEl('cat');
      const orderPanel = getColEl('order');
      startX = e.clientX;
      startCatW = catPanel ? catPanel.getBoundingClientRect().width : 180;
      startOrderW = orderPanel ? orderPanel.getBoundingClientRect().width : 320;
      layoutW = posLayout ? posLayout.getBoundingClientRect().width : window.innerWidth;

      dragging = true;
      handle.classList.add('is-resizing');
      posMain.classList.add('is-resizing-cols');
      handle.setPointerCapture(e.pointerId);
      e.preventDefault();
    });

    handle.addEventListener('pointermove', e => {
      if (!dragging) return;
      const dx = e.clientX - startX;
      const catSuperior = prefs.catLayout === 'superior';
      const gaps = catSuperior ? 12 : 24;

      if (leftCol === 'cat' && rightCol === 'catalog') {
        const maxCat = Math.min(MAX_CAT_W, Math.max(MIN_CAT_W, layoutW - startOrderW - MIN_CATALOG_W - gaps));
        prefs.catWidthPx = Math.round(Math.min(maxCat, Math.max(MIN_CAT_W, startCatW + dx)));
      } else if (leftCol === 'catalog' && rightCol === 'cat') {
        const maxCat = Math.min(MAX_CAT_W, Math.max(MIN_CAT_W, layoutW - startOrderW - MIN_CATALOG_W - gaps));
        prefs.catWidthPx = Math.round(Math.min(maxCat, Math.max(MIN_CAT_W, startCatW - dx)));
      } else if (leftCol === 'catalog' && rightCol === 'order') {
        const catSpace = catSuperior ? 0 : startCatW;
        const maxOrder = Math.min(MAX_ORDER_W, Math.max(MIN_ORDER_W, layoutW - catSpace - MIN_CATALOG_W - gaps));
        prefs.orderWidthPx = Math.round(Math.min(maxOrder, Math.max(MIN_ORDER_W, startOrderW - dx)));
      } else if (leftCol === 'order' && rightCol === 'catalog') {
        const catSpace = catSuperior ? 0 : startCatW;
        const maxOrder = Math.min(MAX_ORDER_W, Math.max(MIN_ORDER_W, layoutW - catSpace - MIN_CATALOG_W - gaps));
        prefs.orderWidthPx = Math.round(Math.min(maxOrder, Math.max(MIN_ORDER_W, startOrderW + dx)));
      } else if (leftCol === 'cat' && rightCol === 'order') {
        const total = startCatW + startOrderW;
        const minC = Math.max(MIN_CAT_W, total - MAX_ORDER_W);
        const maxC = Math.min(MAX_CAT_W, total - MIN_ORDER_W);
        const nextCat = Math.round(Math.min(maxC, Math.max(minC, startCatW + dx)));
        prefs.catWidthPx = nextCat;
        prefs.orderWidthPx = Math.round(total - nextCat);
      } else if (leftCol === 'order' && rightCol === 'cat') {
        const total = startCatW + startOrderW;
        const minO = Math.max(MIN_ORDER_W, total - MAX_CAT_W);
        const maxO = Math.min(MAX_ORDER_W, total - MIN_CAT_W);
        const nextOrder = Math.round(Math.min(maxO, Math.max(minO, startOrderW + dx)));
        prefs.orderWidthPx = nextOrder;
        prefs.catWidthPx = Math.round(total - nextOrder);
      }

      if (!rafId) {
        const pointerY = e.clientY;
        rafId = window.requestAnimationFrame(() => {
          rafId = 0;
          applyGridVars();
          syncAutoMenuCols();
          positionResizeHandles();
          syncColumnEditHeaders();
          const parts = [];
          if (leftCol === 'order' || rightCol === 'order') {
            const ow = Math.round(getColEl('order')?.getBoundingClientRect().width || 0);
            parts.push(`Orden: ${ow} px`);
          }
          if (leftCol === 'cat' || rightCol === 'cat') {
            const cw = Math.round(getColEl('cat')?.getBoundingClientRect().width || 0);
            parts.push(`Categorías: ${cw} px`);
          }
          parts.push(`Menú: ${effectiveMenuCols()} cols`);
          showResizeTooltip(handle, parts.join(' · '), pointerY);
        });
      }
    });

    const stopResize = e => {
      if (!dragging) return;
      dragging = false;
      handle.classList.remove('is-resizing');
      posMain.classList.remove('is-resizing-cols');
      if (resizeTooltip) resizeTooltip.hidden = true;
      try { handle.releasePointerCapture(e.pointerId); } catch { }
      positionResizeHandles();
      syncColumnEditHeaders();
    };
    handle.addEventListener('pointerup', stopResize);
    handle.addEventListener('pointercancel', stopResize);
  }

  function wireColumnHeaderEvents(bar, colKey) {
    bar.addEventListener('click', e => {
      const moveBtn = e.target.closest('[data-move-col]');
      if (moveBtn) {
        moveColumnByDelta(moveBtn.dataset.moveCol, Number(moveBtn.dataset.moveDir));
        return;
      }
      if (e.target.closest('[data-toggle-cat-top]')) {
        prefs.catLayout = prefs.catLayout === 'superior' ? 'normal' : 'superior';
        applyPrefs();
      }
    });

    const dragZone = bar.querySelector('[data-drag-col]');
    if (!dragZone) return;

    let active = false;
    let moved = false;
    let startX = 0;
    let startY = 0;
    let ghost = null;
    let dropTarget = null;
    let dropToTop = false;

    function clearDropHighlights() {
      for (const k of DEFAULT_COL_ORDER) {
        getColEl(k)?.classList.remove('is-drop-target', 'is-dragging-col');
      }
      if (topDropBanner) topDropBanner.hidden = true;
    }

    dragZone.addEventListener('pointerdown', e => {
      if (!isEditingLayout || window.innerWidth <= 900 || e.button > 0) return;
      if (e.target.closest('button')) return;
      active = true;
      moved = false;
      startX = e.clientX;
      startY = e.clientY;
      dropTarget = null;
      dropToTop = false;
      dragZone.setPointerCapture(e.pointerId);
      e.preventDefault();
    });

    dragZone.addEventListener('pointermove', e => {
      if (!active) return;
      if (!moved) {
        if (Math.hypot(e.clientX - startX, e.clientY - startY) < 8) return;
        moved = true;
        getColEl(colKey)?.classList.add('is-dragging-col');
        ghost = document.createElement('div');
        ghost.className = 'pos-drag-ghost';
        ghost.textContent = `⋮⋮ Moviendo: ${COL_META[colKey].label}`;
        document.body.appendChild(ghost);
      }
      if (ghost) {
        ghost.style.left = `${e.clientX}px`;
        ghost.style.top = `${e.clientY}px`;
      }

      const layoutRect = posLayout.getBoundingClientRect();
      dropToTop = false;
      dropTarget = null;

      for (const k of DEFAULT_COL_ORDER) {
        getColEl(k)?.classList.remove('is-drop-target');
      }

      if (colKey === 'cat' && prefs.catLayout !== 'superior' && e.clientY < layoutRect.top + 68) {
        dropToTop = true;
        if (topDropBanner) topDropBanner.hidden = false;
        return;
      }
      if (topDropBanner) topDropBanner.hidden = true;

      const candidates = prefs.catLayout === 'superior' && colKey === 'cat'
        ? activeSideBySideCols()
        : activeSideBySideCols().filter(k => k !== colKey);

      for (const cand of candidates) {
        const el = getColEl(cand);
        if (!el) continue;
        const r = el.getBoundingClientRect();
        if (e.clientX >= r.left && e.clientX <= r.right) {
          dropTarget = cand;
          el.classList.add('is-drop-target');
          break;
        }
      }
    });

    const stopColDrag = e => {
      if (!active) return;
      active = false;
      if (ghost) { ghost.remove(); ghost = null; }
      clearDropHighlights();
      try { dragZone.releasePointerCapture(e.pointerId); } catch { }
      if (!moved) return;

      if (dropToTop && colKey === 'cat') {
        prefs.catLayout = 'superior';
        applyPrefs();
        window.__posBridge?.toast?.('Categorías movidas a barra superior.');
      } else if (colKey === 'cat' && prefs.catLayout === 'superior' && dropTarget) {
        prefs.catLayout = 'normal';
        reorderColumnToTarget('cat', dropTarget);
        window.__posBridge?.toast?.('Categorías movidas como columna lateral.');
      } else if (dropTarget) {
        reorderColumnToTarget(colKey, dropTarget);
        window.__posBridge?.toast?.(`Columna «${COL_META[colKey].label}» reubicada.`);
      }
    };

    dragZone.addEventListener('pointerup', stopColDrag);
    dragZone.addEventListener('pointercancel', stopColDrag);
  }

  function enterLayoutEditMode() {
    if (isEditingLayout) return;
    hideKeypad();
    closeCustomizeModal();
    editSnapshot = clonePrefs(prefs);
    isEditingLayout = true;
    ensureEditOverlays();
    posMain.classList.add('is-layout-editing');
    if (editorBar) editorBar.hidden = false;
    syncEditorToolbarUi();
    syncColumnEditHeaders();
    window.requestAnimationFrame(() => {
      syncAutoMenuCols();
      syncColumnEditHeaders();
      positionResizeHandles();
    });
  }

  function exitLayoutEditMode(save) {
    if (!isEditingLayout) return;
    if (save) {
      savePrefs();
      window.__posBridge?.toast?.('Diseño de pantalla guardado en este dispositivo.');
    } else if (editSnapshot) {
      prefs = clonePrefs(editSnapshot);
      applyPrefs();
      window.__posBridge?.toast?.('Edición cancelada · se conservó tu diseño anterior.');
    }
    editSnapshot = null;
    isEditingLayout = false;
    keypadPreviewMode = null;
    hideKeypad();
    posMain.classList.remove('is-layout-editing', 'is-resizing-cols');
    syncPreviewBtnUi();
    if (editorBar) editorBar.hidden = true;
    if (handlesLayer) handlesLayer.hidden = true;
    if (resizeTooltip) resizeTooltip.hidden = true;
    if (topDropBanner) topDropBanner.hidden = true;
    for (const key of DEFAULT_COL_ORDER) {
      if (colHeaders[key]) colHeaders[key].hidden = true;
    }
  }

  if (editorBar) {
    editorBar.querySelectorAll('[data-ed-cat]').forEach(btn => {
      btn.addEventListener('click', () => {
        prefs.catLayout = btn.dataset.edCat;
        applyPrefs();
      });
    });
    editorBar.querySelectorAll('[data-ed-cols]').forEach(btn => {
      btn.addEventListener('click', () => {
        prefs.menuCols = btn.dataset.edCols;
        applyPrefs();
      });
    });
    editorBar.querySelectorAll('[data-ed-density]').forEach(btn => {
      btn.addEventListener('click', () => {
        prefs.cardDensity = btn.dataset.edDensity;
        applyPrefs();
      });
    });
    $('pos-ed-hide-nophoto')?.addEventListener('click', () => {
      prefs.hideNoPhoto = !prefs.hideNoPhoto;
      applyPrefs();
    });
    $('pos-ed-preview-kbd')?.addEventListener('click', () => {
      cycleKeypadPreviewInEditor();
    });
    $('pos-ed-open-modal')?.addEventListener('click', openCustomizeModal);
    $('pos-ed-reset')?.addEventListener('click', () => {
      prefs = clonePrefs(DEFAULT_PREFS);
      applyPrefs();
      window.__posBridge?.toast?.('Columnas y tamaños restablecidos (pulsa Guardar para confirmar).');
    });
    $('pos-ed-cancel')?.addEventListener('click', () => exitLayoutEditMode(false));
    $('pos-ed-save')?.addEventListener('click', () => exitLayoutEditMode(true));
  }

  // Keep auto menu columns & resize handles synced on resize/orientation change
  const catalogNode = $('pos-catalog-panel');
  if (catalogNode && typeof ResizeObserver === 'function') {
    let roRaf = 0;
    const catalogRo = new ResizeObserver(() => {
      if (roRaf) return;
      roRaf = window.requestAnimationFrame(() => {
        roRaf = 0;
        syncAutoMenuCols();
        if (isEditingLayout) positionResizeHandles();
      });
    });
    catalogRo.observe(catalogNode);
  }
  window.addEventListener('resize', () => {
    syncAutoMenuCols();
    if (isEditingLayout) {
      syncColumnEditHeaders();
      positionResizeHandles();
    }
  });

  // ── 2. VisualViewport OS-Keyboard Protection ────────────────────────────────
  function syncVisualViewport() {
    const vv = window.visualViewport;
    if (!vv) return;
    const height = Math.max(240, Math.round(vv.height));
    document.documentElement.style.setProperty('--pos-vvh', `${height}px`);
    const vkbOpen = (window.innerHeight - vv.height) > 120;
    document.body.classList.toggle('pos-vkb-open', vkbOpen);
    if (vkbOpen) {
      const active = document.activeElement;
      if (active && ['INPUT', 'TEXTAREA', 'SELECT'].includes(active.tagName)) {
        window.setTimeout(() => {
          try {
            const isMesaAuthField = active.closest?.('#pos-mesa-action-modal');
            active.scrollIntoView({ block: isMesaAuthField ? 'nearest' : 'center', behavior: 'smooth' });
          } catch { }
        }, 60);
      }
    }
  }

  if (window.visualViewport) {
    window.visualViewport.addEventListener('resize', syncVisualViewport);
    window.visualViewport.addEventListener('scroll', syncVisualViewport);
    syncVisualViewport();
  }

  // ── 3. Floating Draggable & Resizable POS Keyboard (Numeric + QWERTY, OS-Blocked) ─
  const keypad = $('pos-floating-keypad');
  const keypadDrag = $('pos-fkp-drag');
  const keypadLabel = $('pos-fkp-label');
  const keypadPrefix = $('pos-fkp-prefix');
  const keypadValue = $('pos-fkp-value');
  const keypadBills = $('pos-fkp-bills');
  const keypadDot = $('pos-fkp-dot');
  const keypadNumpadPane = $('pos-fkp-numpad-pane');
  const keypadQwertyPane = $('pos-fkp-qwerty-pane');
  const keypadQuickChips = $('pos-fkp-quick-chips');
  const keypadShiftBtn = $('pos-fkp-shift');
  const keypadSymBtn = $('pos-fkp-sym');

  let activeField = null;
  let activeKbdMode = 'numpad'; // 'numpad' | 'qwerty'
  let keypadPreviewMode = null; // null | 'qwerty' | 'numpad' (when editing layout)
  let nativeOnceInput = null;
  let qwertyUpper = true;
  let qwertySymbols = false;

  const NUMERIC_SELECTOR = '#received-amount, #opening-cash, #closing-fund, #closing-fel, #entry-amount, #closing-denominations input[type="number"], #pos-mesa-action-modal input[type="number"], #pos-mesa-action-modal input[inputmode="numeric"], #pos-mesa-action-modal input[inputmode="decimal"], #pos-mesa-action-modal input[data-orig-inputmode="numeric"], #pos-mesa-action-modal input[data-orig-inputmode="decimal"], #pos-mesa-action-modal input[name="authPin"], input[data-fkp="numpad"]';
  const TEXT_SELECTOR = '#product-search, #customer-nit, #customer-name, #modal-order-note, #disc-code-input, #auth-reason, #pos-incidence-reason, #pos-mesas-search, #entry-description, #entry-reference, #entry-auth-user, #entry-auth-password, #entry-auth-reason, #pos-mesa-action-modal input[type="text"], #pos-mesa-action-modal input:not([type]):not([inputmode="numeric"]):not([inputmode="decimal"]):not([data-orig-inputmode="numeric"]):not([data-orig-inputmode="decimal"]), #pos-mesa-action-modal input[type="password"]:not([inputmode="numeric"]):not([data-orig-inputmode="numeric"]):not([name="authPin"]), #pos-mesa-action-modal textarea';
  const ALL_MANAGED_SELECTOR = `${NUMERIC_SELECTOR}, ${TEXT_SELECTOR}`;

  function isPinField(el) {
    return Boolean(el && (el.name === 'authPin' || (el.type === 'password' && (el.dataset.origInputmode === 'numeric' || el.getAttribute('inputmode') === 'numeric'))));
  }

  function isEditableField(el) {
    return (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement) && !el.disabled;
  }

  function recordOriginalAttrs(el) {
    if (!el.dataset.origReadonly) {
      el.dataset.origReadonly = el.hasAttribute('readonly') ? '1' : '0';
    }
    if (!el.dataset.origInputmode) {
      const defMode = el.matches(NUMERIC_SELECTOR)
        ? (el.step === '1' ? 'numeric' : 'decimal')
        : 'text';
      el.dataset.origInputmode = el.getAttribute('inputmode') || defMode;
    }
  }

  function fieldKindFor(el) {
    if (!isEditableField(el)) return null;
    recordOriginalAttrs(el);
    if (el.dataset.origReadonly === '1') return null;
    if (el.matches(NUMERIC_SELECTOR)) return 'numpad';
    if (el.matches(TEXT_SELECTOR)) return 'qwerty';
    return null;
  }

  function shouldUseFloatingFor(el) {
    const kind = fieldKindFor(el);
    if (!kind) return false;
    if (el === nativeOnceInput) return false;
    if (prefs.keypadMode === 'off') return false;
    if (prefs.keypadMode === 'numeric' && kind !== 'numpad') return false;
    if (prefs.keypadMode === 'always') return true;
    return isTouchDevice();
  }

  function hideOsVirtualKeyboard() {
    try { navigator.virtualKeyboard?.hide?.(); } catch { }
  }

  function syncNumericInputModes() {
    if (keypad) {
      keypad.dataset.fkpSize = prefs.keypadSize || 'md';
    }
    document.querySelectorAll(ALL_MANAGED_SELECTOR).forEach(el => {
      if (!isEditableField(el)) return;
      recordOriginalAttrs(el);
      if (el.dataset.origReadonly === '1') return;

      if (shouldUseFloatingFor(el)) {
        el.readOnly = true;
        el.dataset.vkbLocked = '1';
        el.setAttribute('inputmode', 'none');
        el.setAttribute('virtualkeyboardpolicy', 'manual');
      } else if (el.dataset.vkbLocked === '1') {
        el.readOnly = false;
        delete el.dataset.vkbLocked;
        el.setAttribute('inputmode', el.dataset.origInputmode || 'text');
        el.removeAttribute('virtualkeyboardpolicy');
      }
    });
    if (prefs.keypadMode === 'off' && !keypadPreviewMode) hideKeypad();
  }

  function inputAllowsDecimals(input) {
    if (!input) return true;
    if (isPinField(input)) return false;
    const step = (input.getAttribute('step') || '').trim();
    return step !== '1' && input.dataset.origInputmode !== 'numeric';
  }

  function inputLabelFor(input) {
    if (!input) return 'Teclado táctil';
    const labels = {
      'received-amount': 'Efectivo recibido',
      'opening-cash': 'Efectivo inicial',
      'closing-fund': 'Fondo siguiente turno',
      'closing-fel': 'Total FEL',
      'entry-amount': 'Monto de entrada',
      'product-search': 'Buscar producto',
      'customer-nit': 'NIT del cliente',
      'customer-name': 'Nombre del cliente',
      'modal-order-note': 'Nota de la orden',
      'disc-code-input': 'Código de descuento',
      'auth-reason': 'Motivo de incidencia',
      'pos-incidence-reason': 'Motivo de incidencia',
      'pos-mesas-search': 'Buscar mesa',
      'entry-description': 'Descripción',
      'entry-reference': 'Referencia',
      'entry-auth-user': 'Usuario admin',
      'entry-auth-password': 'Contraseña',
      'entry-auth-reason': 'Motivo de entrada'
    };
    if (labels[input.id]) return labels[input.id];
    const nameLabels = {
      authPin: 'PIN de administrador',
      motivo: 'Motivo',
      precio: 'Nuevo precio (Q)',
      authUser: 'Usuario admin',
      authPass: 'Contraseña admin'
    };
    const closestSpan = input.closest('label')?.querySelector('span')?.textContent?.trim();
    if (closestSpan) return closestSpan;
    if (nameLabels[input.name]) return nameLabels[input.name];
    return input.getAttribute('aria-label') || input.getAttribute('placeholder') || 'Ingresar dato';
  }

  function refreshKeypadDisplay() {
    if (!keypadValue) return;
    if (keypadPreviewMode) {
      keypadValue.textContent = keypadPreviewMode === 'numpad' ? '125.00' : 'Arrastra o ajusta A- / A+';
      return;
    }
    if (!activeField) return;
    const val = String(activeField.value || '');
    if (activeField.type === 'password') {
      keypadValue.textContent = val ? '•'.repeat(Math.min(val.length, 24)) : '';
      return;
    }
    if (activeKbdMode === 'numpad') {
      keypadValue.textContent = val === '' ? '0' : val;
    } else {
      keypadValue.textContent = val || (activeField.placeholder ? '' : '');
    }
  }

  function syncQwertyKeyFaces() {
    if (!keypadQwertyPane) return;
    keypadQwertyPane.querySelectorAll('[data-fkp-char]').forEach(btn => {
      const base = btn.dataset.fkpChar;
      if (!base || base === ' ' || base === '-' || /^\d$/.test(base)) return;
      const sym = btn.dataset.fkpSym;
      if (qwertySymbols && sym) {
        btn.textContent = sym;
      } else {
        btn.textContent = qwertyUpper ? base.toUpperCase() : base.toLowerCase();
      }
    });
    if (keypadShiftBtn) {
      keypadShiftBtn.classList.toggle('is-active', qwertyUpper && !qwertySymbols);
      keypadShiftBtn.setAttribute('aria-pressed', String(qwertyUpper && !qwertySymbols));
    }
    if (keypadSymBtn) {
      keypadSymBtn.classList.toggle('is-active', qwertySymbols);
      keypadSymBtn.setAttribute('aria-pressed', String(qwertySymbols));
      keypadSymBtn.textContent = qwertySymbols ? 'ABC' : 'á/#';
    }
  }

  function getSavedPosFor(mode) {
    return mode === 'qwerty' ? prefs.keypadPosQwerty : prefs.keypadPosNum;
  }

  function setSavedPosFor(mode, pos) {
    if (mode === 'qwerty') prefs.keypadPosQwerty = clonePos(pos);
    else prefs.keypadPosNum = clonePos(pos);
    if (!isEditingLayout) savePrefs();
  }

  function clampKeypadPosition(left, top) {
    if (!keypad) return { left: 12, top: 12 };
    const rect = keypad.getBoundingClientRect();
    const w = rect.width || (activeKbdMode === 'qwerty' ? 490 : 256);
    const h = rect.height || 310;
    const maxL = Math.max(6, window.innerWidth - w - 6);
    const maxT = Math.max(6, window.innerHeight - h - 6);
    return {
      left: Math.min(maxL, Math.max(6, left)),
      top: Math.min(maxT, Math.max(6, top))
    };
  }

  function applyKeypadCoords(left, top) {
    if (!keypad) return;
    const clamped = clampKeypadPosition(left, top);
    keypad.style.left = `${Math.round(clamped.left)}px`;
    keypad.style.top = `${Math.round(clamped.top)}px`;
    keypad.style.right = 'auto';
    keypad.style.bottom = 'auto';
    return clamped;
  }

  let shiftedModal = null;

  function clearModalShift() {
    if (!shiftedModal) return;
    shiftedModal.style.transform = '';
    shiftedModal = null;
  }

  function applyModalShift(modalCard, dx, dy) {
    clearModalShift();
    if (!modalCard || (dx === 0 && dy === 0)) return;
    modalCard.style.transition = 'transform 160ms ease';
    modalCard.style.transform = `translate3d(${Math.round(dx)}px, ${Math.round(dy)}px, 0)`;
    shiftedModal = modalCard;
  }

  function rectsOverlap(a, b, pad = 8) {
    return !(a.right + pad <= b.left || a.left - pad >= b.right || a.bottom + pad <= b.top || a.top - pad >= b.bottom);
  }

  function positionKeypad(dockOverride) {
    if (!keypad) return;
    clearModalShift();
    const w = keypad.offsetWidth || (activeKbdMode === 'qwerty' ? 490 : 256);
    const h = keypad.offsetHeight || 300;
    const vw = window.innerWidth;
    const vh = window.innerHeight;
    let left;
    let top = Math.max(12, vh - h - 14);

    if (dockOverride === 'left') {
      left = 12;
    } else if (dockOverride === 'right') {
      left = vw - w - 12;
    } else if (dockOverride === 'center') {
      left = (vw - w) / 2;
    } else if (activeField) {
      const modalCard = activeField.closest('.mesas-modal-card, .pos-auth-modal, .pos-payment-modal-card, .pos-custom-modal, .ticket-modal');
      if (modalCard) {
        const mr = modalCard.getBoundingClientRect();
        const fr = activeField.getBoundingClientRect();
        const gap = 16;
        // Si caben lado a lado (ej. tablet horizontal SUNMI y modales de mesa), acomodamos el modal a la izquierda y el teclado a la derecha sin tapar ninguna casilla.
        if (mr.width + w + gap + 24 <= vw) {
          const groupLeft = Math.max(12, Math.floor((vw - (mr.width + gap + w)) / 2));
          applyModalShift(modalCard, groupLeft - mr.left, 0);
          left = groupLeft + mr.width + gap;
          top = Math.max(12, Math.min(vh - h - 12, mr.top + (mr.height - h) / 2));
        } else {
          // Si no caben lado a lado, fijamos el teclado abajo y subimos suavemente el modal para que las casillas queden visibles arriba.
          left = activeKbdMode === 'qwerty'
            ? (vw - w) / 2
            : ((fr.left + fr.width / 2) >= vw * 0.45 ? 12 : vw - w - 12);
          top = Math.max(12, vh - h - 10);
          const overlapBottom = (fr.bottom + 14) - top;
          if (overlapBottom > 0) {
            const maxShiftUp = Math.max(0, mr.top - 8);
            if (maxShiftUp >= overlapBottom) {
              applyModalShift(modalCard, 0, -overlapBottom);
            } else if (fr.top > h + 24) {
              top = 12;
            } else if (maxShiftUp > 0) {
              applyModalShift(modalCard, 0, -maxShiftUp);
            }
          }
        }
      } else if (activeKbdMode === 'qwerty') {
        left = (vw - w) / 2;
        const r = activeField.getBoundingClientRect();
        if (r.bottom > vh - h - 24 && r.top > h + 24) {
          top = 12;
        }
      } else {
        const r = activeField.getBoundingClientRect();
        const center = r.left + r.width / 2;
        const side = center >= vw * 0.45 ? 'left' : 'right';
        left = side === 'right' ? vw - w - 12 : 12;
      }
    } else if (activeKbdMode === 'qwerty') {
      left = (vw - w) / 2;
    } else {
      left = 12;
    }

    applyKeypadCoords(left, top);
  }

  function configureKeypadMode(mode, field) {
    activeKbdMode = mode;
    if (!keypad) return;
    keypad.dataset.fkpMode = mode;
    keypad.dataset.fkpSize = prefs.keypadSize || 'md';

    const isNum = mode === 'numpad';
    if (keypadNumpadPane) keypadNumpadPane.hidden = !isNum;
    if (keypadQwertyPane) keypadQwertyPane.hidden = isNum;

    if (isNum) {
      const pin = isPinField(field);
      const decimals = !pin && (field ? inputAllowsDecimals(field) : true);
      const isMoney = !pin && (!field || (decimals && !field.closest('#closing-denominations')));
      if (keypadPrefix) keypadPrefix.textContent = pin ? 'PIN' : (isMoney ? 'Q' : '#');
      if (keypadDot) keypadDot.disabled = !decimals;
      if (keypadBills) keypadBills.hidden = !field ? false : field.id !== 'received-amount';
    } else {
      if (keypadPrefix) keypadPrefix.textContent = field?.id === 'product-search' ? '🔍' : 'Aa';
      if (keypadQuickChips) keypadQuickChips.hidden = !field || field.id !== 'customer-nit';
      qwertySymbols = false;
      qwertyUpper = !field || field.id === 'customer-nit' || field.id === 'disc-code-input' || field.id === 'product-search';
      syncQwertyKeyFaces();
    }
  }

  function showKeypadFor(field) {
    if (!keypad || !shouldUseFloatingFor(field)) return;
    keypadPreviewMode = null;
    syncPreviewBtnUi();

    if (activeField && activeField !== field) {
      activeField.classList.remove('pos-fkp-active-field');
    }
    activeField = field;
    activeField.classList.add('pos-fkp-active-field');

    const mode = fieldKindFor(field) || 'qwerty';
    configureKeypadMode(mode, field);
    if (keypadLabel) keypadLabel.textContent = inputLabelFor(field);

    refreshKeypadDisplay();
    keypad.hidden = false;

    const modalCard = field.closest('.mesas-modal-card, .pos-auth-modal, .pos-payment-modal-card, .pos-custom-modal, .ticket-modal');
    const saved = getSavedPosFor(mode);
    if (saved && !modalCard) {
      const w = keypad.offsetWidth || (mode === 'qwerty' ? 490 : 256);
      const h = keypad.offsetHeight || 300;
      const clamped = clampKeypadPosition(saved.left, saved.top);
      const kbdRect = { left: clamped.left, top: clamped.top, right: clamped.left + w, bottom: clamped.top + h };
      const fieldRect = field.getBoundingClientRect();
      if (!rectsOverlap(kbdRect, fieldRect, 12)) {
        clearModalShift();
        applyKeypadCoords(clamped.left, clamped.top);
        return;
      }
    }
    positionKeypad();
  }

  function syncPreviewBtnUi() {
    const btn = $('pos-ed-preview-kbd');
    if (!btn) return;
    btn.classList.toggle('is-active', Boolean(keypadPreviewMode));
    btn.setAttribute('aria-pressed', String(Boolean(keypadPreviewMode)));
    btn.textContent = keypadPreviewMode === 'qwerty'
      ? '⌨ QWERTY ✓'
      : keypadPreviewMode === 'numpad'
        ? '⌨ Numérico ✓'
        : '⌨ Teclado';
  }

  function cycleKeypadPreviewInEditor() {
    if (!keypad) return;
    if (!keypadPreviewMode) keypadPreviewMode = 'qwerty';
    else if (keypadPreviewMode === 'qwerty') keypadPreviewMode = 'numpad';
    else {
      keypadPreviewMode = null;
      hideKeypad();
      syncPreviewBtnUi();
      return;
    }

    if (activeField) {
      activeField.classList.remove('pos-fkp-active-field');
      activeField = null;
    }
    configureKeypadMode(keypadPreviewMode, null);
    if (keypadLabel) {
      keypadLabel.textContent = keypadPreviewMode === 'qwerty'
        ? 'Vista previa · QWERTY'
        : 'Vista previa · Numérico';
    }
    refreshKeypadDisplay();
    keypad.hidden = false;
    const saved = getSavedPosFor(keypadPreviewMode);
    if (saved) applyKeypadCoords(saved.left, saved.top);
    else positionKeypad(keypadPreviewMode === 'qwerty' ? 'center' : 'left');
    syncPreviewBtnUi();
  }

  function hideKeypad() {
    if (activeField) {
      activeField.classList.remove('pos-fkp-active-field');
      activeField = null;
    }
    clearModalShift();
    keypadPreviewMode = null;
    syncPreviewBtnUi();
    if (keypad) keypad.hidden = true;
  }

  function emitInputChange(input) {
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
    refreshKeypadDisplay();
  }

  function handleCharInput(ch) {
    if (!activeField) return;
    const input = activeField;
    if (activeKbdMode === 'numpad') {
      if (/^\d$/.test(ch) || ch === '.') handleKeypadKey(ch);
      return;
    }
    const maxLen = Number(input.getAttribute('maxlength') || 0);
    const current = String(input.value || '');
    if (maxLen > 0 && current.length >= maxLen) return;
    input.value = current + ch;
    emitInputChange(input);
  }

  function handleKeypadKey(key) {
    if (key === 'done') {
      const target = activeField;
      hideKeypad();
      if (target && target.id === 'disc-code-input') {
        target.closest('form')?.requestSubmit?.();
      }
      return;
    }
    if (key === 'shift') {
      qwertySymbols = false;
      qwertyUpper = !qwertyUpper;
      syncQwertyKeyFaces();
      return;
    }
    if (key === 'sym') {
      qwertySymbols = !qwertySymbols;
      syncQwertyKeyFaces();
      return;
    }
    if (!activeField) return;

    const input = activeField;
    let current = String(input.value || '');

    if (activeKbdMode === 'qwerty') {
      if (key === 'clear') {
        input.value = '';
        emitInputChange(input);
        return;
      }
      if (key === 'backspace') {
        input.value = current.slice(0, -1);
        emitInputChange(input);
        return;
      }
      return;
    }

    // Numeric keypad rules
    const pin = isPinField(input);
    const decimals = !pin && inputAllowsDecimals(input);
    if (key === 'clear') {
      input.value = (decimals || pin) ? '' : '0';
      emitInputChange(input);
      return;
    }
    if (key === 'backspace') {
      current = current.slice(0, -1);
      input.value = current === '' && !decimals && !pin ? '0' : current;
      emitInputChange(input);
      return;
    }
    if (key === '.') {
      if (!decimals || current.includes('.')) return;
      input.value = current === '' ? '0.' : `${current}.`;
      emitInputChange(input);
      return;
    }
    if (/^\d$/.test(key)) {
      if (!decimals && !pin && current === '0') current = '';
      if (decimals && current.includes('.')) {
        const [, frac] = current.split('.');
        if ((frac || '').length >= 2) return;
      }
      const maxLen = Number(input.getAttribute('maxlength') || 0);
      const cap = maxLen > 0 ? maxLen : 10;
      if (current.length >= cap) return;
      input.value = current + key;
      emitInputChange(input);
    }
  }

  function handleKeypadBill(bill) {
    if (!activeField || activeField.id !== 'received-amount') return;
    if (bill === 'exact') {
      const exactBtn = document.querySelector('#quick-bills [data-bill="exact"]');
      if (exactBtn) {
        exactBtn.click();
        refreshKeypadDisplay();
      }
      return;
    }
    const add = Number(bill);
    if (!Number.isFinite(add)) return;
    const cur = Number(activeField.value || 0);
    const next = Math.round((cur + add) * 100) / 100;
    activeField.value = next.toFixed(2);
    emitInputChange(activeField);
  }

  function stepKeypadSize(dir) {
    const order = ['sm', 'md', 'lg'];
    const idx = Math.max(0, order.indexOf(prefs.keypadSize || 'md'));
    const next = order[Math.min(order.length - 1, Math.max(0, idx + dir))];
    if (next === prefs.keypadSize) return;
    prefs.keypadSize = next;
    if (keypad) keypad.dataset.fkpSize = next;
    if (!isEditingLayout) savePrefs();
    syncCustomizeUi();
    window.requestAnimationFrame(() => {
      if (!keypad || keypad.hidden) return;
      const r = keypad.getBoundingClientRect();
      applyKeypadCoords(r.left, r.top);
    });
  }

  if (keypad) {
    // Prevent OS focus/blur flicker when tapping keypad buttons
    keypad.addEventListener('pointerdown', e => {
      if (e.target.closest('button')) e.preventDefault();
    });

    keypad.addEventListener('click', e => {
      const keyBtn = e.target.closest('[data-fkp-key]');
      if (keyBtn) {
        handleKeypadKey(keyBtn.dataset.fkpKey);
        return;
      }
      const charBtn = e.target.closest('[data-fkp-char]');
      if (charBtn) {
        const base = charBtn.dataset.fkpChar;
        const sym = charBtn.dataset.fkpSym;
        let out = base;
        if (base !== ' ' && base !== '-' && !/^\d$/.test(base)) {
          out = (qwertySymbols && sym) ? sym : (qwertyUpper ? base.toUpperCase() : base.toLowerCase());
        }
        handleCharInput(out);
        return;
      }
      const textBtn = e.target.closest('[data-fkp-text]');
      if (textBtn && activeField) {
        const txt = textBtn.dataset.fkpText || '';
        activeField.value = txt === 'CF' ? 'CF' : `${activeField.value || ''}${txt}`;
        emitInputChange(activeField);
        return;
      }
      const billBtn = e.target.closest('[data-fkp-bill]');
      if (billBtn) {
        handleKeypadBill(billBtn.dataset.fkpBill);
      }
    });

    $('pos-fkp-close')?.addEventListener('click', hideKeypad);
    $('pos-fkp-size-down')?.addEventListener('click', () => stepKeypadSize(-1));
    $('pos-fkp-size-up')?.addEventListener('click', () => stepKeypadSize(1));
    $('pos-fkp-dock-left')?.addEventListener('click', () => {
      positionKeypad('left');
      const r = keypad.getBoundingClientRect();
      setSavedPosFor(activeKbdMode, { left: r.left, top: r.top });
    });
    $('pos-fkp-dock-center')?.addEventListener('click', () => {
      positionKeypad('center');
      const r = keypad.getBoundingClientRect();
      setSavedPosFor(activeKbdMode, { left: r.left, top: r.top });
    });
    $('pos-fkp-dock-right')?.addEventListener('click', () => {
      positionKeypad('right');
      const r = keypad.getBoundingClientRect();
      setSavedPosFor(activeKbdMode, { left: r.left, top: r.top });
    });
    $('pos-fkp-native')?.addEventListener('click', () => {
      if (!activeField) {
        window.__posBridge?.toast?.('Toca primero un campo de texto o monto para usar el teclado del dispositivo.');
        return;
      }
      const target = activeField;
      nativeOnceInput = target;
      target.readOnly = false;
      delete target.dataset.vkbLocked;
      target.setAttribute('inputmode', target.dataset.origInputmode || 'text');
      target.removeAttribute('virtualkeyboardpolicy');
      hideKeypad();
      target.focus();
      target.addEventListener('blur', () => {
        if (nativeOnceInput === target) {
          nativeOnceInput = null;
          syncNumericInputModes();
        }
      }, { once: true });
      window.__posBridge?.toast?.('Usando el teclado del dispositivo solo para este campo.');
    });

    // Touch & mouse drag handle (saves position per keyboard mode!)
    if (keypadDrag) {
      let dragging = false;
      let startX = 0, startY = 0, origL = 0, origT = 0;

      keypadDrag.addEventListener('pointerdown', e => {
        if (e.target.closest('button')) return;
        dragging = true;
        keypad.classList.add('is-dragging');
        const rect = keypad.getBoundingClientRect();
        startX = e.clientX;
        startY = e.clientY;
        origL = rect.left;
        origT = rect.top;
        keypadDrag.setPointerCapture(e.pointerId);
        e.preventDefault();
      });

      keypadDrag.addEventListener('pointermove', e => {
        if (!dragging) return;
        applyKeypadCoords(origL + (e.clientX - startX), origT + (e.clientY - startY));
      });

      const stopDrag = e => {
        if (!dragging) return;
        dragging = false;
        keypad.classList.remove('is-dragging');
        try { keypadDrag.releasePointerCapture(e.pointerId); } catch { }
        const r = keypad.getBoundingClientRect();
        setSavedPosFor(activeKbdMode, { left: r.left, top: r.top });
      };
      keypadDrag.addEventListener('pointerup', stopDrag);
      keypadDrag.addEventListener('pointercancel', stopDrag);
    }
  }

  // Capture-phase interceptors: 100% block Android/iOS OS keyboard on locked inputs!
  function interceptLockedTap(e) {
    const target = e.target;
    if (target instanceof HTMLElement && isEditableField(target) && shouldUseFloatingFor(target)) {
      if (isEditingLayout) return true;
      syncNumericInputModes();
      e.preventDefault();
      try { target.blur(); } catch { }
      hideOsVirtualKeyboard();
      showKeypadFor(target);
      return true;
    }
    return false;
  }

  document.addEventListener('touchstart', e => {
    interceptLockedTap(e);
  }, { capture: true, passive: false });

  document.addEventListener('pointerdown', e => {
    if (interceptLockedTap(e)) return;
    const target = e.target;
    if (keypad && !keypad.hidden && !keypadPreviewMode && target instanceof HTMLElement) {
      if (!keypad.contains(target) && !target.closest('#quick-bills') && !target.closest('#pos-ed-preview-kbd')) {
        hideKeypad();
      }
    }
  }, true);

  document.addEventListener('focusin', e => {
    const target = e.target;
    if (target instanceof HTMLElement && target.dataset.vkbLocked === '1') {
      // Programmatic .focus() from pos.js/pos-mesas.js — blur immediately so OS keyboard NEVER pops up!
      try { target.blur(); } catch { }
      hideOsVirtualKeyboard();
    }
  }, true);

  // Allow hardware keyboard / USB barcode scanner typing even while locked input is active in floating mode
  document.addEventListener('keydown', e => {
    if (!activeField || activeField.dataset.vkbLocked !== '1' || keypad?.hidden) return;
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.key === 'Escape') return;
    if (e.key === 'Backspace') {
      e.preventDefault();
      handleKeypadKey('backspace');
      return;
    }
    if (e.key === 'Enter') {
      e.preventDefault();
      const target = activeField;
      if (target && target.id === 'product-search') {
        target.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
      }
      handleKeypadKey('done');
      return;
    }
    if (e.key.length === 1) {
      e.preventDefault();
      handleCharInput(e.key);
    }
  });

  // Preserve required validation for locked (readonly) form fields
  document.addEventListener('submit', e => {
    const form = e.target;
    if (!(form instanceof HTMLFormElement)) return;
    const lockedRequired = form.querySelectorAll('[data-vkb-locked="1"][required]');
    for (const field of lockedRequired) {
      if (isEditableField(field) && String(field.value || '').trim() === '') {
        e.preventDefault();
        e.stopImmediatePropagation();
        showKeypadFor(field);
        window.__posBridge?.toast?.(`Completa el campo «${inputLabelFor(field)}» para continuar.`);
        return;
      }
    }
  }, true);

  document.addEventListener('click', e => {
    const target = e.target;
    if (target instanceof HTMLElement && target.closest('#quick-bills')) {
      window.setTimeout(refreshKeypadDisplay, 0);
    }
  });

  document.addEventListener('input', e => {
    if (e.target === activeField) refreshKeypadDisplay();
  });

  // Hide keypad if the modal containing activeField is closed
  const modalObserver = new MutationObserver(() => {
    if (activeField) {
      const parentModal = activeField.closest('.pos-modal-backdrop, .mesas-modal-backdrop');
      if (parentModal && parentModal.hidden) hideKeypad();
    }
    syncNumericInputModes();
  });
  document.querySelectorAll('.pos-modal-backdrop, .mesas-modal-backdrop').forEach(m => {
    modalObserver.observe(m, { attributes: true, attributeFilter: ['hidden'] });
  });
  if ($('closing-denominations')) {
    modalObserver.observe($('closing-denominations'), { childList: true, subtree: true });
  }
  if ($('pos-mesa-action-form')) {
    modalObserver.observe($('pos-mesa-action-form'), { childList: true });
  }
  if ($('pos-mesas-overlay')) {
    modalObserver.observe($('pos-mesas-overlay'), { attributes: true, attributeFilter: ['hidden'] });
  }

  // ── 4. Quick Reason Chips (shared by #auth-modal and #pos-incidence-modal) ──
  document.addEventListener('click', e => {
    const chip = e.target.closest('.pos-reason-chip');
    if (!chip) return;
    const container = chip.closest('[data-quick-reasons-for]');
    if (!container) return;
    const field = $(container.dataset.quickReasonsFor);
    if (!field) return;
    field.value = chip.dataset.reasonText || chip.textContent.trim();
    container.querySelectorAll('.pos-reason-chip').forEach(c => c.classList.toggle('is-picked', c === chip));
    field.dispatchEvent(new Event('input', { bubbles: true }));
    const errBox = $('pos-incidence-error');
    if (errBox && field.id === 'pos-incidence-reason') errBox.hidden = true;
  });

  // ── 5. Friendly Incidence Modal (replaces ugly native prompt()) ─────────────
  const incModal = $('pos-incidence-modal');
  const incReason = $('pos-incidence-reason');
  const incCount = $('pos-incidence-count');
  const incErr = $('pos-incidence-error');
  let incResolver = null;

  function updateIncidenceCounter() {
    if (incCount && incReason) incCount.textContent = `${incReason.value.length} / 300`;
  }
  incReason?.addEventListener('input', () => {
    updateIncidenceCounter();
    if (incErr) incErr.hidden = true;
  });

  function closeIncidenceModal(result) {
    if (incModal) incModal.hidden = true;
    const resolve = incResolver;
    incResolver = null;
    if (resolve) resolve(result);
  }

  $('pos-incidence-close')?.addEventListener('click', () => closeIncidenceModal(null));
  $('pos-incidence-cancel')?.addEventListener('click', () => closeIncidenceModal(null));
  incModal?.addEventListener('click', e => { if (e.target === incModal) closeIncidenceModal(null); });
  $('pos-incidence-confirm')?.addEventListener('click', () => {
    const val = (incReason?.value || '').trim();
    if (!val) {
      if (incErr) {
        incErr.textContent = 'Toca uno de los motivos rápidos de arriba o escribe una breve explicación para continuar.';
        incErr.hidden = false;
      }
      incReason?.focus();
      return;
    }
    closeIncidenceModal(val);
  });

  function promptIncidence({ title, message, faltantes, confirmLabel } = {}) {
    if (!incModal) return Promise.resolve(null);
    hideKeypad();
    if ($('pos-incidence-title')) $('pos-incidence-title').textContent = title || 'Confirmar envío con incidencia';
    if ($('pos-incidence-desc')) $('pos-incidence-desc').textContent = message || 'Algunos productos tienen existencias insuficientes o receta pendiente en el sistema.';
    if ($('pos-incidence-confirm')) $('pos-incidence-confirm').textContent = confirmLabel || 'Enviar con incidencia';
    const listEl = $('pos-incidence-list');
    if (listEl) {
      const items = Array.isArray(faltantes) ? faltantes : [];
      listEl.innerHTML = items.length
        ? items.map(f => `<div><strong>${esc(f.producto || 'Producto')}</strong><span>${esc(f.insumo || 'Sin detalle')} · requerido ${Number(f.requerido ?? 0).toLocaleString('es-GT')} · disponible ${Number(f.disponible ?? 0).toLocaleString('es-GT')}</span></div>`).join('')
        : '<div><strong>Revisión de existencias</strong><span>Confirma con cocina que el pedido puede prepararse antes de enviarlo.</span></div>';
    }
    if (incReason) incReason.value = '';
    if (incErr) incErr.hidden = true;
    incModal.querySelectorAll('.pos-reason-chip').forEach(c => c.classList.remove('is-picked'));
    updateIncidenceCounter();
    incModal.hidden = false;
    return new Promise(resolve => { incResolver = resolve; });
  }

  // ── 6. Friendly Confirm Modal (replaces native confirm()) ───────────────────
  const confirmModal = $('pos-confirm-modal');
  let confirmResolver = null;

  function closeConfirmModal(accepted) {
    if (confirmModal) confirmModal.hidden = true;
    const resolve = confirmResolver;
    confirmResolver = null;
    if (resolve) resolve(Boolean(accepted));
  }

  $('pos-confirm-close')?.addEventListener('click', () => closeConfirmModal(false));
  $('pos-confirm-cancel')?.addEventListener('click', () => closeConfirmModal(false));
  $('pos-confirm-ok')?.addEventListener('click', () => closeConfirmModal(true));
  confirmModal?.addEventListener('click', e => { if (e.target === confirmModal) closeConfirmModal(false); });

  function confirmAction({ title, eyebrow, message, tip, confirmLabel, cancelLabel, tone = 'warn' } = {}) {
    if (!confirmModal) return Promise.resolve(false);
    hideKeypad();
    if ($('pos-confirm-title')) $('pos-confirm-title').textContent = title || 'Confirmar acción';
    if ($('pos-confirm-eyebrow')) $('pos-confirm-eyebrow').textContent = eyebrow || 'CONFIRMACIÓN';
    if ($('pos-confirm-message')) $('pos-confirm-message').textContent = message || '¿Deseas continuar?';
    if ($('pos-confirm-ok')) $('pos-confirm-ok').textContent = confirmLabel || 'Confirmar';
    if ($('pos-confirm-cancel')) $('pos-confirm-cancel').textContent = cancelLabel || 'Cancelar';
    const icon = $('pos-confirm-icon');
    if (icon) {
      icon.classList.remove('is-info', 'is-danger');
      if (tone === 'info') icon.classList.add('is-info');
      else if (tone === 'danger') icon.classList.add('is-danger');
    }
    const tipEl = $('pos-confirm-tip');
    if (tipEl) {
      tipEl.hidden = !tip;
      tipEl.innerHTML = tip ? `<strong>Consejo:</strong> ${esc(tip)}` : '';
    }
    confirmModal.hidden = false;
    $('pos-confirm-cancel')?.focus();
    return new Promise(resolve => { confirmResolver = resolve; });
  }

  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    if (incModal && !incModal.hidden) { e.preventDefault(); closeIncidenceModal(null); return; }
    if (confirmModal && !confirmModal.hidden) { e.preventDefault(); closeConfirmModal(false); return; }
    if (customizeModal && !customizeModal.hidden) { e.preventDefault(); closeCustomizeModal(); return; }
    if (isEditingLayout) { e.preventDefault(); exitLayoutEditMode(false); return; }
    if (keypad && !keypad.hidden) { hideKeypad(); }
  });

  // ── 7. Contextual Beginner Order Guide & Locked-Button Helper (Photo 3) ─────
  let lastGuideKey = null;

  function syncOrderGuide() {
    const guide = $('pos-order-guide');
    if (!guide) return;
    if (!showBranchGuides) {
      if (lastGuideKey !== 'HIDDEN') {
        lastGuideKey = 'HIDDEN';
        guide.hidden = true;
      }
      return;
    }
    const sendBtn = $('pos-table-send-btn');
    const payBtn = $('open-pay-modal');
    const finishBtn = $('pos-table-finish-btn');
    const holdBtn = $('pos-table-hold-btn');
    const tableMode = sendBtn && !sendBtn.hidden;
    const isPaidTable = finishBtn && !finishBtn.hidden;
    const hasPendingToSend = tableMode && !sendBtn.disabled;
    const canPay = payBtn && !payBtn.disabled;
    const cartEmpty = $('cart-empty') && !$('cart-empty').hidden;

    let tone = 'is-info';
    let icon = 'i';
    let html = '';

    if (isPaidTable) {
      tone = 'is-ok';
      icon = '✓';
      html = '<span><strong>Cuenta pagada.</strong> Al entregar el último pedido, toca <b>Finalizar atención</b> arriba para liberar la mesa.</span>';
    } else if (canPay) {
      tone = 'is-ok';
      icon = '✓';
      html = holdBtn && !holdBtn.hidden
        ? '<span><strong>Orden lista.</strong> Toca <b>Pagar Venta</b> para cobrar (la comanda saldrá en cocina al pagar) o <b>Dejar cuenta abierta</b>.</span>'
        : '<span><strong>Orden lista.</strong> Toca <b>Pagar Venta</b> para cobrar; la comanda se enviará a cocina al confirmar el pago.</span>';
    } else if (cartEmpty) {
      tone = 'is-info';
      icon = '1';
      html = '<span><strong>Paso 1:</strong> Toca los productos del menú para agregarlos a esta orden.</span>';
    }

    if (!html) {
      if (lastGuideKey !== 'HIDDEN') {
        lastGuideKey = 'HIDDEN';
        guide.hidden = true;
      }
      return;
    }

    const nextKey = `${tone}|${icon}|${html}`;
    if (lastGuideKey === nextKey && !guide.hidden) return;
    lastGuideKey = nextKey;
    guide.className = `pos-order-guide ${tone}`;
    guide.innerHTML = `<span class="pos-order-guide-badge" aria-hidden="true">${icon}</span>${html}`;
    guide.hidden = false;
  }

  // Help beginners who tap the disabled "Pagar Venta" button wondering why it won't open!
  $('pos-pay-wrap')?.addEventListener('click', e => {
    if (!showBranchGuides) return;
    const payBtn = $('open-pay-modal');
    if (!payBtn || !payBtn.disabled) return;
    e.preventDefault();
    const sendBtn = $('pos-table-send-btn');
    const finishBtn = $('pos-table-finish-btn');
    if (finishBtn && !finishBtn.hidden) {
      window.__posBridge?.toast?.('Esta cuenta ya fue pagada. Toca «Finalizar atención» arriba para liberar la mesa.');
      return;
    }
    if (sendBtn && !sendBtn.hidden && !sendBtn.disabled) {
      window.__posBridge?.toast?.('Primero toca «Enviar a cocina / confirmar». Después se habilitará «Pagar Venta».');
      sendBtn.classList.remove('pos-btn-highlight');
      void sendBtn.offsetWidth;
      sendBtn.classList.add('pos-btn-highlight');
      return;
    }
    window.__posBridge?.toast?.('Agrega al menos un producto del menú para poder cobrar.');
  });

  // Observe ONLY the specific state elements (NEVER #pos-order-guide itself!) to prevent observer loops
  const guideObserver = new MutationObserver(() => syncOrderGuide());
  for (const targetId of ['pos-table-send-btn', 'open-pay-modal', 'cart-empty', 'pos-table-finish-btn', 'pos-table-hold-btn']) {
    const node = $(targetId);
    if (node) guideObserver.observe(node, { attributes: true, attributeFilter: ['disabled', 'hidden'] });
  }

  // Observe dynamic modal forms (e.g., Cancelar artículo / Cancelar cuenta / Editar precio) so new inputs lock OS keyboard before first tap
  const mesaActionForm = $('pos-mesa-action-form');
  if (mesaActionForm) {
    new MutationObserver(() => syncNumericInputModes()).observe(mesaActionForm, { childList: true, subtree: true });
  }

  // Expose public bridge for pos.js and pos-mesas.js
  window.__posTouchUi = {
    openCustomize: openCustomizeModal,
    closeCustomize: closeCustomizeModal,
    enterLayoutEditor: enterLayoutEditMode,
    exitLayoutEditor: exitLayoutEditMode,
    promptIncidence,
    confirmAction,
    syncOrderGuide,
    syncInputs: syncNumericInputModes,
    hideKeypad,
    getPrefs: () => clonePrefs(prefs)
  };

  applyPrefs();
})();
