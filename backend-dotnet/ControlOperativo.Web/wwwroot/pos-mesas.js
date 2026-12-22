(() => {
  const bridge = window.__posBridge;
  if (!bridge) return;
  const $ = id => document.getElementById(id);
  const esc = s => String(s ?? '').replace(/[&<>"']/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[m]));
  const money = n => `Q ${Number(n || 0).toFixed(2)}`;
  const newOpId = () => (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function' ? crypto.randomUUID() : `op-${Date.now()}-${Math.random().toString(36).slice(2)}`);

  const ctx = () => bridge.getContext();
  const storageKey = () => `pos-active-mesa:${ctx().username}:${ctx().aperturaId || ''}`;
  const modeStorageKey = () => `pos-order-mode:${ctx().username}:${ctx().aperturaId || ''}`;
  const originStorageKey = () => modeStorageKey() + ':origen';
  const pendingChargeStorageKey = () => `pos-pending-mesa-charge:${ctx().username}:${ctx().aperturaId || ''}`;

  const ICON_MESA = '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 10h18M5 10v9M19 10v9M8 10V6a1 1 0 0 1 1-1h6a1 1 0 0 1 1 1v4"/></svg>';
  const ICON_LLEVAR = '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M6 8h12l1 12H5L6 8Z"/><path d="M9 8V6a3 3 0 0 1 6 0v2"/></svg>';
  const ICON_WARN = '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="9"/><path d="M12 8v5M12 16h.01"/></svg>';

  const initialTablesEnabled = Boolean(bridge.isMesasEnabled?.());
  const canViewHistory = () => false;

  const state = {
    panel: null,
    panelLoaded: false,
    panelError: '',
    tablesEnabled: initialTablesEnabled,
    orderMode: initialTablesEnabled ? null : 'llevar', // null | 'mesa' | 'llevar'
    orderOrigin: 'Restaurante',
    overlayIntent: 'new', // 'new' | 'change' | 'browse' | 'assign'
    resetAfterTicket: false,
    resumeAfterTicket: false,
    activeAccount: null,
    accountSeq: 0,
    viewMode: 'Lista',
    selectedZoneId: null,
    syncTimer: null,
    syncing: false,
    syncPromise: null,
    pendingDirty: false,
    sendInFlight: false,
    printingUnpaid: false,
    switching: false,
    pendingChargeOpId: null,
    pendingChargeData: null,
    chargeSelection: undefined
  };

  try {
    const pending = JSON.parse(localStorage.getItem(pendingChargeStorageKey()) || 'null');
    if (pending?.operacionId && pending?.data?.cuentaId) {
      state.pendingChargeOpId = pending.operacionId;
      state.pendingChargeData = pending.data;
    }
  } catch { }

  function persistPendingCharge() {
    try {
      if (state.pendingChargeOpId && state.pendingChargeData)
        localStorage.setItem(pendingChargeStorageKey(), JSON.stringify({ operacionId: state.pendingChargeOpId, data: state.pendingChargeData }));
      else localStorage.removeItem(pendingChargeStorageKey());
    } catch { }
  }

  function clearPendingCharge() {
    state.pendingChargeOpId = null;
    state.pendingChargeData = null;
    persistPendingCharge();
  }

  async function api(url, options = {}) {
    const headers = { ...(options.headers || {}) };
    if (options.method && options.method !== 'GET') {
      headers['RequestVerificationToken'] = bridge.getToken();
      if (options.body && !headers['Content-Type']) headers['Content-Type'] = 'application/json';
    }
    const res = await fetch(url, {
      ...options,
      headers,
      cache: 'no-store',
      signal: options.signal || AbortSignal.timeout(45_000)
    });
    if (res.redirected) throw new Error('La sesión expiró. Vuelve a ingresar.');
    const json = await res.json().catch(() => ({}));
    if (!res.ok) {
      const err = new Error(json.message || 'No se pudo completar la operación.');
      err.code = json.code;
      err.status = res.status;
      err.faltantes = json.faltantes;
      err.versionActual = json.versionActual;
      throw err;
    }
    return json;
  }

  function persistOrderMode(mode) {
    try {
      if (mode) sessionStorage.setItem(modeStorageKey(), mode);
      else sessionStorage.removeItem(modeStorageKey());
      if (mode === 'llevar') sessionStorage.setItem(originStorageKey(), state.orderOrigin);
      else sessionStorage.removeItem(originStorageKey());
    } catch { }
  }

  function setOrderOrigin(origin) {
    state.orderOrigin = origin === 'PedidosYa' ? 'PedidosYa' : 'Restaurante';
    if (state.orderMode === 'llevar') persistOrderMode('llevar');
  }

  const takeoutLabel = () => state.orderOrigin === 'PedidosYa' ? 'PedidosYa' : 'Pedido para llevar';

  function snapshotCurrentOrder() {
    const meta = bridge.getCustomerMeta?.() || { cliente: '', nit: '' };
    return {
      cart: bridge.getCart().map(l => ({
        ...l,
        insumosExcluidos: [...(l.insumosExcluidos || [])],
        guardarPrecioEnCatalogo: Boolean(l.guardarPrecioEnCatalogo ?? l.guardarPrecio)
      })),
      note: bridge.getOrderNote() || '',
      discount: bridge.getDiscount?.() || null,
      cliente: meta.cliente || state.activeAccount?.cliente || '',
      nit: (meta.nit || state.activeAccount?.nit || 'CF').trim().toUpperCase() || 'CF'
    };
  }

  function toPendingPayloadItems(cartItems) {
    return (cartItems || []).map(l => ({
      productoId: l.productoId,
      cuentaItemId: l.cuentaItemId || null,
      claveBorrador: l.claveBorrador || null,
      cantidad: Number(l.cantidad),
      precioUnitario: Number(l.precioUnitario),
      guardarPrecio: Boolean(l.guardarPrecioEnCatalogo ?? l.guardarPrecio),
      nota: l.nota || '',
      complementoId: l.complementoId || null,
      excluidos: [...(l.insumosExcluidos || [])]
    }));
  }

  function totalCartUnits(items) {
    return (items || []).reduce((sum, line) => sum + Number(line.cantidad || 0), 0);
  }

  function syncOrderModeUi() {
    const sendBtn = $('pos-table-send-btn');
    if (sendBtn) {
      // Flujo unificado: primero se cobra la orden y la comanda se genera automáticamente al pagar.
      sendBtn.hidden = true;
      sendBtn.disabled = true;
    }
    const holdBtn = $('pos-table-hold-btn');
    if (holdBtn) holdBtn.hidden = !(state.activeAccount?.mesaId && state.activeAccount.estado === 'Abierta');
    const printBtn = $('pos-table-print-btn');
    if (printBtn) {
      printBtn.hidden = !(state.tablesEnabled && ctx().aperturaId);
      printBtn.disabled = state.printingUnpaid || !canPrintUnpaid();
    }
    const enabled = state.tablesEnabled && Boolean(ctx().aperturaId);
    const directOrigin = $('pos-direct-origin');
    const directWrap = $('pos-direct-origin-wrap');
    if (directWrap) directWrap.hidden = state.tablesEnabled || !ctx().aperturaId;
    if (directOrigin) {
      directOrigin.value = state.orderOrigin;
      directOrigin.disabled = Boolean(state.activeAccount || bridge.hasFrozenPayload?.());
    }
    const bar = $('pos-order-mode-bar');
    const newOrderActionBtn = $('pos-new-order-btn');
    if (newOrderActionBtn) newOrderActionBtn.hidden = !enabled;
    if (!bar) return;
    bar.hidden = !enabled;
    if (!enabled) return;

    const icon = $('pos-order-mode-icon');
    const eyebrow = $('pos-order-mode-eyebrow');
    const label = $('pos-order-mode-label');
    const btn = $('pos-change-mode-btn');

    if (state.orderMode === 'mesa' && state.activeAccount) {
      const acc = state.activeAccount;
      bar.className = 'pos-order-mode-bar is-mesa';
      if (icon) icon.innerHTML = ICON_MESA;
      if (eyebrow) eyebrow.textContent = `Consumo en mesa · Cuenta #${acc.numero}`;
      const mesaText = acc.mesaNombre && acc.mesaNombre.toUpperCase() !== acc.mesaCodigo.toUpperCase()
        ? `Mesa ${acc.mesaCodigo} · ${acc.mesaNombre}`
        : `Mesa ${acc.mesaCodigo}`;
      if (label) label.textContent = mesaText;
      if (btn) {
        btn.textContent = 'Cambiar';
        btn.className = 'pos-table-btn';
      }
      return;
    }

    if (state.orderMode === 'llevar') {
      bar.className = 'pos-order-mode-bar is-llevar ' + (state.orderOrigin === 'PedidosYa' ? 'pedido-origen-pedidosya' : '');
      if (icon) icon.innerHTML = ICON_LLEVAR;
      if (eyebrow) eyebrow.textContent = 'Modalidad del pedido';
      if (label) label.textContent = takeoutLabel();
      if (btn) {
        btn.textContent = 'Cambiar';
        btn.className = 'pos-table-btn';
      }
      return;
    }

    bar.className = 'pos-order-mode-bar is-unset';
    if (icon) icon.innerHTML = ICON_WARN;
    if (eyebrow) eyebrow.textContent = 'Modalidad del pedido';
    if (label) label.textContent = 'Sin seleccionar';
    if (btn) {
      btn.textContent = 'Elegir';
      btn.className = 'pos-table-btn primary';
    }
  }

  async function refreshPanel(silent = true) {
    if (!ctx().aperturaId) return;
    try {
      const res = await api('/pos/mesas/panel');
      const data = res.data;
      state.panel = data;
      state.panelLoaded = true;
      state.panelError = '';
      $('pos-mesas-availability').hidden = true;

      const enabled = Boolean(data.configuracion?.habilitado);
      state.tablesEnabled = enabled;
      if (!enabled) {
        state.orderMode = 'llevar';
      }

      const topBtn = $('open-pos-mesas');
      const menuLink = $('pos-menu-mesas');
      if (topBtn) topBtn.hidden = !enabled;
      if (menuLink) menuLink.hidden = !enabled;

      const badge = $('pos-mesas-occupied-count');
      if (badge) {
        badge.hidden = !enabled;
        badge.textContent = String(data.mesasOcupadas || 0);
        topBtn?.classList.toggle('has-ready', (data.mesasOcupadas || 0) > 0);
      }

      if (!state.selectedZoneId || (state.selectedZoneId !== 'all' && !data.zonas.some(zone => zone.id === state.selectedZoneId))) {
        state.selectedZoneId = 'all';
      }

      syncOrderModeUi();

      if (!$('pos-mesas-overlay').hidden) {
        renderOverlay();
      }
    } catch (err) {
      state.panelError = err.message;
      if (!$('pos-mesas-overlay').hidden) renderOverlay();
      if (!silent) {
        $('pos-mesas-alert').hidden = false;
        $('pos-mesas-alert').textContent = err.message;
      }
    }
  }

  const tableNumber = mesa => {
    const digits = String(mesa.codigo || '').match(/\d+/)?.[0] || String(mesa.nombre || '').match(/\d+/)?.[0];
    return digits ? digits.replace(/^0+(?=\d)/, '') : mesa.codigo;
  };
  const tableOrder = new Intl.Collator('es-GT', { numeric: true, sensitivity: 'base' });

  function renderOverlay() {
    const p = state.panel;
    const availability = $('pos-mesas-availability');
    const list = $('pos-mesas-lista-wrap');
    if (!p || state.panelError) {
      availability.hidden = false;
      $('pos-mesas-availability-text').textContent = state.panelError
        ? 'No se pudieron cargar las mesas. ' + state.panelError : 'Cargando mesas del turno actual…';
      $('pos-mesas-retry').hidden = !state.panelError;
      list.innerHTML = '';
      return;
    }
    availability.hidden = true;
    $('pos-mesas-alert').hidden = true;
    const unsentCart = bridge.getCart();
    const unsentUnits = totalCartUnits(unsentCart);
    const acc = state.activeAccount;
    $('pos-mesas-title').textContent = state.overlayIntent === 'assign'
      ? 'Selecciona una mesa libre' : state.overlayIntent === 'change' ? 'Selecciona otra mesa' : 'Selecciona una mesa';
    $('pos-mesas-back').hidden = state.overlayIntent === 'assign';
    $('pos-mesas-summary').textContent = p.sucursalNombre + ' · ' + p.mesasLibres + ' libres · ' + p.mesasOcupadas + ' ocupadas';
    const preserveNote = $('pos-mesas-preserve-note');
    if (preserveNote) {
      if (state.overlayIntent === 'browse' && acc) {
        preserveNote.hidden = false;
        preserveNote.textContent = `Mesa ${acc.mesaCodigo} (Cuenta #${acc.numero}) permanece abierta y guardada. Puedes cambiar a otra mesa o iniciar un pedido Para llevar independiente sin perderla.`;
      } else if (!acc && unsentUnits > 0) {
        preserveNote.hidden = false;
        preserveNote.textContent = `Tienes ${unsentUnits.toLocaleString('es-GT')} producto(s) registrados en este pedido. Al elegir una mesa libre se conservarán todos los productos, presentaciones, complementos, exclusiones y observaciones.`;
      } else if (acc && state.overlayIntent === 'change' && unsentUnits > 0) {
        preserveNote.hidden = false;
        preserveNote.textContent = `Tienes ${unsentUnits.toLocaleString('es-GT')} producto(s) pendientes en Mesa ${acc.mesaCodigo}. Selecciona otra mesa abajo o presiona «Nueva orden» para atender otro cliente sin mezclar órdenes.`;
      } else {
        preserveNote.hidden = true;
      }
    }


    if (!canViewHistory()) state.viewMode = 'Lista';
    const isHistory = state.viewMode === 'Historial';
    $('pos-mesas-filters').hidden = isHistory;
    $('pos-mesas-lista-wrap').hidden = isHistory;
    $('pos-mesas-overlay').querySelector('.pos-table-legend').hidden = isHistory;
    const history = $('pos-mesas-historial-wrap');
    if (history) history.hidden = !isHistory;
    $('pos-mesas-view-historial')?.classList.toggle('primary', isHistory);
    if (isHistory) return;

    const zones = $('pos-mesas-zones');
    zones.hidden = p.zonas.length <= 1;
    zones.innerHTML = '<button type="button" class="mesas-zone-pill ' + (state.selectedZoneId === 'all' ? 'active' : '') + '" data-pos-zone="all">Todas</button>' +
      p.zonas.map(zone => '<button type="button" class="mesas-zone-pill ' + (state.selectedZoneId === zone.id ? 'active' : '') + '" data-pos-zone="' + esc(zone.id) + '">' + esc(zone.nombre) + '</button>').join('');
    const occupation = $('pos-mesas-occ-filter').value;
    const search = $('pos-mesas-search').value.trim().toLowerCase();
    const numbers = new Map();
    for (const mesa of p.mesas) numbers.set(tableNumber(mesa), (numbers.get(tableNumber(mesa)) || 0) + 1);
    const label = mesa => 'Mesa ' + (numbers.get(tableNumber(mesa)) > 1 ? mesa.codigo : tableNumber(mesa));
    const filtered = p.mesas.filter(mesa =>
      (state.selectedZoneId === 'all' || mesa.zonaId === state.selectedZoneId) &&
      (occupation !== 'libres' || !mesa.ocupada) && (occupation !== 'ocupadas' || mesa.ocupada) &&
      (!search || [label(mesa), mesa.codigo, mesa.nombre].some(value => String(value || '').toLowerCase().includes(search))))
      .sort((a, b) => tableOrder.compare(tableNumber(a), tableNumber(b)) || tableOrder.compare(a.codigo, b.codigo));
    const focusedMesa = document.activeElement?.dataset?.pickMesa;
    $('pos-mesas-lista-wrap').innerHTML = filtered.length ? filtered.map(mesa => {
      const current = acc?.mesaId === mesa.id;
      const paid = mesa.ocupada && mesa.cuentaActivaEstado === 'Pagada';
      const classes = [mesa.ocupada ? 'is-occupied' : '', paid ? 'is-paid-pending' : '', current ? 'is-current-mesa' : ''].filter(Boolean).join(' ');
      const status = mesa.ocupada ? (paid ? 'Ocupada, pagada' : 'Ocupada') : 'Libre';
      return '<button type="button" class="pos-mesa-card ' + classes + '" data-pick-mesa="' + esc(mesa.id) +
        '" aria-label="' + esc(label(mesa) + ', ' + status + (current ? ', mesa actual' : '')) + '"><span aria-hidden="true" class="pos-table-status"></span><strong>' + esc(label(mesa)) + '</strong></button>';
    }).join('') : '<p class="pos-tables-empty">' + (p.mesas.length === 0
      ? 'No hay mesas activas en ' + esc(p.sucursalNombre || 'la sucursal del turno') + '. Revisa la configuración de Mesas de esa sucursal.'
      : 'No hay mesas con estos filtros.') + '</p>';
    if (focusedMesa) [...$('pos-mesas-lista-wrap').querySelectorAll('[data-pick-mesa]')]
      .find(button => button.dataset.pickMesa === focusedMesa)?.focus({ preventScroll: true });
  }

  async function loadPosHistory() {
    if (!canViewHistory()) return;
    try {
      const res = await api('/pos/mesas/historial');
      const rows = res.data || [];
      $('pos-mesas-hist-tbody').innerHTML = rows.length === 0
        ? '<tr><td colspan="8" style="text-align:center;color:#64748b;padding:1.25rem;">Sin cuentas recientes.</td></tr>'
        : rows.map(r => `<tr>
          <td><strong>#${r.numero}</strong></td>
          <td>${esc(r.mesaCodigo)} · ${esc(r.mesaNombre)}</td>
          <td>${esc(r.estado)}${r.mesaOcupada ? ' (Activa)' : ''}</td>
          <td>${esc(r.responsableNombre)}</td>
          <td>${r.cantidadEnvios}</td>
          <td><strong>${money(r.totalCobradoOActivo)}</strong></td>
          <td>${new Date(r.abiertaAt).toLocaleString('es-GT')}</td>
          <td>${r.mesaOcupada ? `<button type="button" class="pos-mini-btn" data-open-account-id="${esc(r.id)}">Continuar</button>` : ''}</td>
        </tr>`).join('');
    } catch (err) {
      $('pos-mesas-alert').hidden = false;
      $('pos-mesas-alert').textContent = err.message;
    }
  }

  // ── Gestión de modalidad y cuentas persistentes sin pérdida de datos ─────────

  async function ensurePendingSynced() {
    while (state.syncPromise) {
      await state.syncPromise.catch(() => { });
    }
    while (state.activeAccount && state.activeAccount.estado === 'Abierta' && state.pendingDirty) {
      await flushPendingSync();
    }
  }

  async function startNewOrder(opts = {}) {
    if (state.pendingChargeData) {
      bridge.toast('Confirma primero el cobro pendiente para evitar duplicarlo.');
      return false;
    }
    if (state.sendInFlight || (state.activeAccount && !state.activeAccount.mesaId && state.activeAccount.estado === 'Abierta')
        || sessionStorage.getItem(storageKey() + ':takeout-opening')) {
      bridge.toast('Cobra, cancela o reintenta el envío del pedido para llevar antes de iniciar otra orden.');
      return false;
    }
    const { targetMode = null, skipOverlay = false, silentToast = false } = opts;
    if (state.switching || state.sendInFlight || bridge.hasFrozenPayload?.()) {
      bridge.toast('Espera a que finalice o resuelve la operación en curso antes de iniciar una nueva orden.');
      return false;
    }

    if (state.activeAccount) {
      const prevMesa = state.activeAccount.mesaCodigo;
      const prevNum = state.activeAccount.numero;
      if (state.activeAccount.estado === 'Abierta') {
        try {
          await ensurePendingSynced();
        } catch {
          bridge.toast(`No se pudieron guardar los cambios pendientes de Mesa ${prevMesa}. Reintenta antes de cambiar.`);
          return false;
        }
      }

      if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }
      state.accountSeq++;
      state.activeAccount = null;
      state.pendingDirty = false;
      clearPendingCharge();

      try {
        sessionStorage.removeItem(storageKey());
        sessionStorage.removeItem(modeStorageKey());
      } catch { }
      bridge.clearDirectDraftStorage?.();

      const nextMode = targetMode || (state.tablesEnabled ? null : 'llevar');
      state.orderMode = nextMode;
      state.orderOrigin = 'Restaurante';
      if (nextMode) persistOrderMode(nextMode);

      bridge.resetOrderState?.();
      renderActiveAccountUi();
      syncOrderModeUi();
      bridge.renderCart();

      await refreshPanel(true);

      if (!silentToast) {
        bridge.toast(targetMode === 'llevar'
          ? `Cuenta #${prevNum} de Mesa ${prevMesa} guardada. Nueva venta Para llevar lista.`
          : `Orden de Mesa ${prevMesa} (#${prevNum}) guardada. Elige mesa o Para llevar para la nueva orden.`);
      }
      return true;
    }

    if (bridge.getCart().length && !bridge.pauseOrder()) return false;

    if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }
    state.accountSeq++;
    state.activeAccount = null;
    state.pendingDirty = false;
    clearPendingCharge();

    try {
      sessionStorage.removeItem(storageKey());
      sessionStorage.removeItem(modeStorageKey());
    } catch { }
    bridge.clearDirectDraftStorage?.();

    const nextMode = targetMode || (state.tablesEnabled ? null : 'llevar');
    state.orderMode = nextMode;
    state.orderOrigin = 'Restaurante';
    if (nextMode) persistOrderMode(nextMode);

    bridge.resetOrderState?.();
    renderActiveAccountUi();
    syncOrderModeUi();
    bridge.renderCart();

    if (!silentToast && !skipOverlay) {
      bridge.toast('Nueva orden iniciada.');
    }
    return true;
  }

  function buildHoldKitchenPreview(acc, products) {
    if (!acc) return null;
    const activeItems = (acc.items || []).filter(i => i.estado !== 'Cancelado');
    if (!activeItems.length) return null;
    const kitchenItems = activeItems.filter(i => i.requiereCocina !== false);
    const itemsToShow = kitchenItems.length > 0 ? kitchenItems : activeItems;
    const onlyDirect = kitchenItems.length === 0;
    const directSkippedCount = onlyDirect ? 0 : (activeItems.length - kitchenItems.length);
    const mappedItems = itemsToShow.map(item => {
      const prod = (products || []).find(p => p.id === item.productoId);
      const obsParts = [];
      if (item.complementoNombre) obsParts.push(`Complemento: ${item.complementoNombre}`);
      if (item.nota && String(item.nota).trim()) obsParts.push(String(item.nota).trim());
      const exclNames = Array.isArray(item.excluidosNombres) && item.excluidosNombres.length
        ? item.excluidosNombres
        : (Array.isArray(item.excluidos)
            ? item.excluidos.map(id => (prod?.ingredientes || []).find(ing => ing.productoId === id)?.nombre || id)
            : []);
      return {
        cantidad: Number(item.cantidad || 0),
        nombre: item.productoNombre || prod?.nombre || 'Producto',
        observaciones: obsParts.join(' · '),
        ingredientes: exclNames.map(nombre => ({ nombre, excluido: true }))
      };
    });
    const orderNoteVal = (bridge.getOrderNote?.() || acc.nota || '').trim();
    const clientVal = ($('customer-name')?.value.trim() || acc.cliente || '').trim();
    return {
      onlyDirect,
      directSkippedCount,
      comanda: {
        numero: acc.numero,
        sucursal: ctx().sucursal,
        mesaCodigo: acc.mesaCodigo,
        mesaNombre: acc.mesaNombre,
        modalidadPedido: acc.mesaId ? `Mesa ${acc.mesaCodigo}` : acc.origenPedido === 'PedidosYa' ? 'PedidosYa' : 'Pedido para llevar',
        creadoAt: new Date().toISOString(),
        cajero: ctx().username || '',
        cliente: clientVal,
        nota: orderNoteVal,
        areaNombre: 'Cocina',
        items: mappedItems
      }
    };
  }

  async function holdTableAccount() {
    const acc = state.activeAccount;
    if (!acc?.mesaId || acc.estado !== 'Abierta') return;
    if (state.switching || state.sendInFlight || bridge.hasFrozenPayload?.()) {
      bridge.toast('Espera a que finalice o resuelve la operación en curso antes de dejar la cuenta abierta.');
      return;
    }
    try {
      await ensurePendingSynced();
    } catch {
      bridge.toast(`No se pudieron guardar los cambios pendientes de Mesa ${acc.mesaCodigo}. Reintenta antes de continuar.`);
      return;
    }
    const syncedAcc = state.activeAccount || acc;
    const unsent = totalCartUnits(bridge.getCart());
    const preview = buildHoldKitchenPreview(syncedAcc, bridge.getProducts?.() || []);
    const showPreview = Boolean(preview && bridge.showHoldKitchenPreview);
    if (!await startNewOrder({ silentToast: true, skipOverlay: showPreview })) return;
    const warning = unsent > 0 ? ` Ojo: ${unsent.toLocaleString('es-GT')} producto(s) quedaron guardados sin cobrar.` : '';
    bridge.toast(`Cuenta #${syncedAcc.numero} de Mesa ${syncedAcc.mesaCodigo} quedó abierta.${warning}`);
    if (showPreview) {
      state.resetAfterTicket = true;
      bridge.showHoldKitchenPreview([preview.comanda], {
        onlyDirect: preview.onlyDirect,
        directSkippedCount: preview.directSkippedCount
      });
    }
  }

  async function selectTakeoutMode(origin = 'Restaurante') {
    if (state.switching || bridge.hasFrozenPayload?.()) return;
    $('pos-mesas-alert').hidden = true;

    if (state.overlayIntent === 'assign') {
      bridge.toast('Elige una mesa libre abajo para guardar tu pedido actual.');
      return;
    }

    // Caso 1: ya estamos en Pedido para llevar
    if (state.orderMode === 'llevar' && (!state.activeAccount || !state.activeAccount.mesaId)) {
      if (state.activeAccount && state.orderOrigin !== origin) {
        bridge.toast('Finaliza o cancela el pedido actual antes de cambiar su origen.');
        return;
      }
      setOrderOrigin(origin);
      closeSelectors();
      syncOrderModeUi();
      bridge.renderCart();
      return;
    }

    // Caso 2: orden nueva sin modalidad aún -> iniciar Pedido para llevar en blanco
    if (!state.activeAccount) {
      state.orderMode = 'llevar';
      setOrderOrigin(origin);
      persistOrderMode('llevar');
      bridge.saveDirectDraftNow?.();
      closeSelectors();
      syncOrderModeUi();
      bridge.renderCart();
      bridge.toast('Modalidad seleccionada: ' + takeoutLabel() + '.');
      return;
    }

    // Caso 3: desde selector / Nueva orden mientras hay mesa activa -> conservar la mesa intacta e iniciar venta Para llevar en blanco
    const started = await startNewOrder({ targetMode: 'llevar', skipOverlay: true });
    if (started) {
      setOrderOrigin(origin);
      syncOrderModeUi();
      closeSelectors();
    }
  }

  async function convertActiveTableToTakeout() {
    if (state.switching || !state.activeAccount) return;
    $('pos-mesas-alert').hidden = true;

    const acc = state.activeAccount;
    const hasSent = (acc.items || []).some(i => i.estado === 'Enviado') || (acc.envios || []).length > 0;
    const isPaid = acc.estado === 'Pagada';

    await ensurePendingSynced().catch(() => { });
    const draft = snapshotCurrentOrder();

    // Subcaso A: mesa sin artículos enviados aún -> cancelar la cuenta vacía/pendiente para liberar la mesa y conservar el carrito en Para llevar
    if (!hasSent && !isPaid) {
      if (acc.descuentoAplicado) {
        bridge.toast('Quita el descuento de la mesa antes de pasar productos a Para llevar. Podrás autorizarlo de nuevo en ese pedido.');
        return;
      }
      state.switching = true;
      try {
        if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }
        await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/cancelar`, {
          method: 'POST',
          body: JSON.stringify({
            versionEsperada: state.activeAccount.version,
            solicitarReversionFisicaNoPreparados: false,
            motivo: 'Cambio de modalidad a pedido para llevar',
            autorizacion: null,
            operacionId: newOpId()
          })
        });
        state.accountSeq++;
        state.activeAccount = null;
        state.pendingDirty = false;
        clearPendingCharge();
        state.orderMode = 'llevar';
        try { sessionStorage.removeItem(storageKey()); } catch { }
        persistOrderMode('llevar');

        renderActiveAccountUi();
        bridge.resetOrderState?.({ preserveCartAndNote: true });
        bridge.setDiscount?.(draft.discount);
        bridge.setCustomerMeta?.({ cliente: draft.cliente, nit: draft.nit });
        bridge.setCartSilent(draft.cart, draft.note);
        bridge.saveDirectDraftNow?.();
        syncOrderModeUi();
        bridge.renderCart();
        closeSelectors();
        await refreshPanel(true);

        const units = totalCartUnits(draft.cart);
        bridge.toast(units > 0
          ? `Pedido pasado a Para llevar conservando ${units.toLocaleString('es-GT')} producto(s). Mesa ${acc.mesaCodigo} liberada.`
          : `Modalidad cambiada a Pedido para llevar. Mesa ${acc.mesaCodigo} liberada.`);
      } catch (err) {
        bridge.toast(err.message);
      } finally {
        state.switching = false;
      }
      return;
    }

    // Subcaso B: la mesa ya tiene enviados y pendientes sin enviar -> preguntar si mover pendientes o iniciar en blanco
    if (draft.cart.length > 0 && acc.estado === 'Abierta') {
      const units = totalCartUnits(draft.cart);
      openActionModal(`Pasar pendientes a Pedido para llevar`, `
        <div class="mesas-alert info">
          <strong>Mesa ${esc(acc.mesaCodigo)} (Cuenta #${acc.numero})</strong> ya tiene artículos enviados a cocina que seguirán guardados en esa mesa.
        </div>
        <p style="margin:0;font-size:.86rem;color:#334155;">Tienes <strong>${units.toLocaleString('es-GT')} producto(s)</strong> sin enviar. ¿Deseas moverlos a un Pedido para llevar independiente, o iniciar una venta Para llevar en blanco conservándolos en la mesa?</p>
        <div class="mesas-modal-actions" style="flex-wrap:wrap;">
          <button type="button" class="secondary-button" data-close-action-modal>Cancelar</button>
          <button type="button" class="secondary-button" id="pos-takeout-keep-mesa-btn">Nueva venta en blanco (dejar en mesa)</button>
          <button type="submit" class="primary-button">Mover pendientes a Para llevar</button>
        </div>
      `, async () => {
        if (acc.descuentoAplicado)
          throw new Error('Quita el descuento de la mesa antes de mover los productos a Para llevar.');
        if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }
        await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/pendientes`, {
          method: 'PUT',
          body: JSON.stringify({
            versionEsperada: state.activeAccount.version,
            nota: acc.nota || '',
            cliente: acc.cliente || '',
            nit: acc.nit || 'CF',
            items: []
          })
        });
        state.accountSeq++;
        state.activeAccount = null;
        state.pendingDirty = false;
        clearPendingCharge();
        state.orderMode = 'llevar';
        try { sessionStorage.removeItem(storageKey()); } catch { }
        persistOrderMode('llevar');

        renderActiveAccountUi();
        bridge.resetOrderState?.({ preserveCartAndNote: true });
        bridge.setDiscount?.(draft.discount);
        bridge.setCustomerMeta?.({ cliente: draft.cliente, nit: draft.nit });
        bridge.setCartSilent(draft.cart, draft.note);
        bridge.saveDirectDraftNow?.();
        syncOrderModeUi();
        bridge.renderCart();
        closeSelectors();
        await refreshPanel(true);
        bridge.toast(`Artículos pendientes movidos a Pedido para llevar. Mesa ${acc.mesaCodigo} conserva sus envíos.`);
      });
      $('pos-takeout-keep-mesa-btn')?.addEventListener('click', async () => {
        $('pos-mesa-action-modal').hidden = true;
        await startNewOrder({ targetMode: 'llevar', skipOverlay: true });
      });
      return;
    }

    // Subcaso C: mesa con enviados y 0 pendientes -> dejar la cuenta guardada e iniciar Pedido para llevar en blanco
    await startNewOrder({ targetMode: 'llevar', skipOverlay: true });
  }

  async function openFreeMesaAccount(mesa, preserveCurrentDraft = false) {
    state.switching = true;
    const draft = preserveCurrentDraft ? snapshotCurrentOrder() : { cart: [], note: '', discount: null, cliente: '', nit: 'CF' };
    try {
      const openedRes = await api('/pos/mesas/cuentas/abrir', {
        method: 'POST',
        body: JSON.stringify({
          mesaId: mesa.id,
          nota: draft.note,
          cliente: draft.cliente,
          nit: draft.nit,
          operacionId: newOpId()
        })
      });
      let accountData = openedRes.data;

      if (draft.cart.length > 0) {
        try {
          const savedRes = await api(`/pos/mesas/cuentas/${encodeURIComponent(accountData.id)}/pendientes`, {
            method: 'PUT',
            body: JSON.stringify({
              versionEsperada: accountData.version,
              nota: draft.note,
              cliente: draft.cliente,
              nit: draft.nit,
              items: toPendingPayloadItems(draft.cart)
            })
          });
          accountData = savedRes.data;
        } catch (saveErr) {
          await api(`/pos/mesas/cuentas/${encodeURIComponent(accountData.id)}/cancelar`, {
            method: 'POST',
            body: JSON.stringify({
              versionEsperada: accountData.version,
              solicitarReversionFisicaNoPreparados: false,
              motivo: 'Reversión automática al fallar asignación de productos previos',
              autorizacion: null,
              operacionId: newOpId()
            })
          }).catch(() => { });
          throw saveErr;
        }
      }

      bridge.clearDirectDraftStorage?.();
      if (draft.discount?.token && draft.cart.length) {
        try {
          const applied = await api(`/pos/mesas/cuentas/${encodeURIComponent(accountData.id)}/descuento`, {
            method: 'PUT', body: JSON.stringify({ versionEsperada: accountData.version, token: draft.discount.token })
          });
          accountData = applied.data;
        } catch {
          bridge.toast('La mesa se abrió, pero el descuento debe autorizarse de nuevo.');
        }
      }
      activateAccount(accountData, { preserveCustomer: { cliente: draft.cliente, nit: draft.nit } });
      closeSelectors();
      await refreshPanel(true);

      const units = totalCartUnits(draft.cart);
      bridge.toast(units > 0
        ? `Pedido asignado a Mesa ${accountData.mesaCodigo} conservando ${units.toLocaleString('es-GT')} producto(s).`
        : `Cuenta #${accountData.numero} abierta en Mesa ${accountData.mesaCodigo}.`);
    } catch (err) {
      $('pos-mesas-alert').hidden = false;
      $('pos-mesas-alert').textContent = err.message;
      await refreshPanel(true);
    } finally {
      state.switching = false;
    }
  }

  async function selectMesaFromOverlay(mesaId) {
    if (state.sendInFlight || (state.activeAccount && !state.activeAccount.mesaId && state.activeAccount.estado === 'Abierta')
        || sessionStorage.getItem(storageKey() + ':takeout-opening')) {
      bridge.toast('Resuelve el pedido para llevar antes de cambiar a una mesa.');
      return;
    }
    if (state.switching) return;
    const mesa = state.panel?.mesas.find(m => m.id === mesaId);
    if (!mesa) return;
    if (state.overlayIntent === 'browse' && !state.activeAccount && bridge.getCart().length > 0 && !mesa.ocupada) {
      if (!bridge.pauseOrder()) return;
      await openFreeMesaAccount(mesa, false);
      return;
    }
    $('pos-mesas-alert').hidden = true;

    // Caso 1: ya estamos en esta misma mesa
    if (state.activeAccount && state.activeAccount.mesaId === mesa.id) {
      closeSelectors();
      bridge.toast(`Ya estás atendiendo Mesa ${mesa.codigo}.`, { duration: 2000 });
      return;
    }

    // Caso 2: mesa OCUPADA -> recuperar EXCLUSIVAMENTE su cuenta activa sin mezclar ni duplicar
    if (mesa.ocupada && mesa.cuentaActivaId) {
      if (state.overlayIntent === 'assign') {
        bridge.toast(`Mesa ${mesa.codigo} ya está ocupada. Elige una mesa libre para asignar este pedido.`);
        return;
      }

      const currentDraft = snapshotCurrentOrder();
      const unsentUnits = totalCartUnits(currentDraft.cart);

      if (!state.activeAccount && unsentUnits > 0) {
        const statusText = mesa.cuentaActivaEstado === 'Pagada' ? 'Pagada · Por finalizar' : 'Abierta';
        openActionModal(`Abrir Mesa ${mesa.codigo} (${statusText})`, `
          <div class="mesas-alert info">
            <strong>${esc(mesa.codigo)} · ${esc(mesa.nombre)}</strong> (${esc(mesa.zonaNombre)})<br/>
            Cuenta <strong>#${mesa.cuentaActivaNumero}</strong> · Estado: <strong>${esc(statusText)}</strong> · Total actual: <strong>${money(mesa.totalActivo)}</strong>
          </div>
          <p style="margin:0;font-size:.86rem;color:#334155;">Tienes <strong>${unsentUnits.toLocaleString('es-GT')} producto(s)</strong> en el pedido actual. Si abres esta mesa ocupada, el pedido quedará en pausa. Podrás retomarlo desde En pausa.</p>
          <div class="mesas-modal-actions">
            <button type="button" class="secondary-button" data-close-action-modal>Elegir otra mesa</button>
            <button type="submit" class="primary-button">Pausar pedido y abrir Mesa ${esc(mesa.codigo)}</button>
          </div>
        `, async () => {
          if (!bridge.pauseOrder()) return;
          await loadActiveAccount(mesa.cuentaActivaId);
          closeSelectors();
          await refreshPanel(true);
          bridge.toast(`Cuenta #${state.activeAccount.numero} recuperada en Mesa ${mesa.codigo}.`, { duration: 2000 });
        });
        return;
      }

      state.switching = true;
      try {
        if (state.activeAccount && state.activeAccount.estado === 'Abierta') {
          await ensurePendingSynced();
        }
        const prevCode = state.activeAccount?.mesaCodigo;
        await loadActiveAccount(mesa.cuentaActivaId);
        closeSelectors();
        await refreshPanel(true);
        bridge.toast(prevCode
          ? `Cuenta #${state.activeAccount.numero} de Mesa ${mesa.codigo} cargada (Mesa ${prevCode} guardada).`
          : `Cuenta #${state.activeAccount.numero} recuperada en Mesa ${mesa.codigo}.`, { duration: 2000 });
      } catch (err) {
        $('pos-mesas-alert').hidden = false;
        $('pos-mesas-alert').textContent = err.message;
      } finally {
        state.switching = false;
      }
      return;
    }

    // Caso 3: mesa LIBRE estando actualmente dentro de otra mesa
    if (state.activeAccount && state.activeAccount.mesaOcupada) {
      const acc = state.activeAccount;
      if (state.overlayIntent === 'change') {
        openActionModal(`Mesa ${mesa.codigo} está libre`, `
          <p style="margin:0;font-size:.86rem;color:#334155;">Actualmente tienes abierta <strong>Mesa ${esc(acc.mesaCodigo)} (Cuenta #${acc.numero})</strong>. ¿Qué deseas hacer?</p>
          <div class="mesas-modal-actions" style="flex-wrap:wrap;">
            <button type="button" class="secondary-button" data-close-action-modal>Cancelar</button>
            ${acc.estado === 'Abierta' ? `<button type="button" class="secondary-button" id="pos-overlay-move-table-btn">Trasladar Mesa ${esc(acc.mesaCodigo)} aquí</button>` : ''}
            <button type="submit" class="primary-button">Nueva orden en Mesa ${esc(mesa.codigo)}</button>
          </div>
        `, async () => {
          const detached = await startNewOrder({ skipOverlay: true, silentToast: true });
          if (detached) await openFreeMesaAccount(mesa, false);
        });
        $('pos-overlay-move-table-btn')?.addEventListener('click', async () => {
          const moveBtn = $('pos-overlay-move-table-btn');
          if (moveBtn) moveBtn.disabled = true;
          try {
            const discountKeep = bridge.getDiscount?.() || null;
            await ensurePendingSynced();
            const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/cambiar-mesa`, {
              method: 'POST',
              body: JSON.stringify({
                mesaDestinoId: mesa.id,
                versionEsperada: state.activeAccount.version,
                motivo: 'Cambio desde selector de mesas del POS',
                operacionId: newOpId()
              })
            });
            $('pos-mesa-action-modal').hidden = true;
            activateAccount(res.data, { preserveDiscount: discountKeep });
            closeSelectors();
            await refreshPanel(true);
            bridge.toast(`Pedido trasladado a Mesa ${res.data.mesaCodigo} conservando todos los productos.`);
          } catch (err) {
            $('pos-mesa-action-error').hidden = false;
            $('pos-mesa-action-error').textContent = err.message;
          } finally {
            if (moveBtn) moveBtn.disabled = false;
          }
        });
        return;
      }

      const detached = await startNewOrder({ skipOverlay: true, silentToast: true });
      if (!detached) return;
      await openFreeMesaAccount(mesa, false);
      return;
    }

    // Caso 4: mesa LIBRE desde orden nueva (null) o desde Pedido para llevar
    const keepTakeoutDraft = !state.activeAccount && bridge.getCart().length > 0;
    await openFreeMesaAccount(mesa, keepTakeoutDraft);
  }

  async function loadActiveAccount(cuentaId) {
    const seqAtCall = state.accountSeq;
    const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(cuentaId)}`);
    if (state.accountSeq !== seqAtCall) return state.activeAccount;
    activateAccount(res.data);
    return res.data;
  }

  function activateAccount(account, opts = {}) {
    if (state.pendingChargeData && state.pendingChargeData.cuentaId !== account.id)
      throw new Error('Confirma primero el cobro pendiente de la otra cuenta.');
    if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }
    state.accountSeq++;
    const pendingChargeBelongsToAccount = state.pendingChargeData?.cuentaId === account.id;
    if (!pendingChargeBelongsToAccount && state.activeAccount?.id !== account.id)
      clearPendingCharge();
    state.activeAccount = account;
    state.orderMode = account.mesaId ? 'mesa' : 'llevar';
    state.orderOrigin = account.origenPedido === 'PedidosYa' ? 'PedidosYa' : 'Restaurante';
    state.pendingDirty = false;
    try { sessionStorage.setItem(storageKey(), account.id); } catch { }
    persistOrderMode(state.orderMode);
    bridge.clearDirectDraftStorage?.();

    const pendingItems = (account.items || []).filter(i => i.estado === 'Pendiente').map(i => ({
      cuentaItemId: i.id,
      claveBorrador: i.claveBorrador || null,
      productoId: i.productoId,
      cantidad: Number(i.cantidad),
      precioUnitario: Number(i.precioUnitario),
      guardarPrecioEnCatalogo: false,
      complementoId: i.complementoId || null,
      insumosExcluidos: i.excluidos || [],
      nota: i.nota || ''
    }));

    bridge.resetOrderState?.({ preserveCartAndNote: true });
    state.chargeSelection = undefined;
    bridge.setDiscount?.(opts.preserveDiscount !== undefined ? opts.preserveDiscount : storedDiscount(account));
    const customerMeta = opts.preserveCustomer || { cliente: account.cliente || '', nit: account.nit || '' };
    bridge.setCustomerMeta?.(customerMeta);

    bridge.setCartSilent(pendingItems, account.nota || '');
    renderActiveAccountUi();
    syncOrderModeUi();
    bridge.renderCart();
  }

  function leaveTableMode(clearStorage = true) {
    if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }
    state.accountSeq++;
    state.activeAccount = null;
    state.pendingDirty = false;
    clearPendingCharge();
    if (clearStorage) { try { sessionStorage.removeItem(storageKey()); } catch { } }

    $('pos-table-banner').hidden = true;
    $('pos-table-sent-section').hidden = true;
    $('pos-table-sent-section').innerHTML = '';
    $('pos-table-send-btn').hidden = true;

    bridge.resetOrderState?.();
    syncOrderModeUi();
    bridge.renderCart();
  }

  function resetOrderModeForNextOrder() {
    if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }
    state.accountSeq++;
    state.activeAccount = null;
    state.pendingDirty = false;
    clearPendingCharge();

    try {
      sessionStorage.removeItem(storageKey());
      sessionStorage.removeItem(modeStorageKey());
    } catch { }
    bridge.clearDirectDraftStorage?.();

    state.orderMode = state.tablesEnabled ? null : 'llevar';
    state.orderOrigin = 'Restaurante';
    if (state.orderMode) persistOrderMode(state.orderMode);
    bridge.resetOrderState?.();
    renderActiveAccountUi();
    syncOrderModeUi();
    bridge.renderCart();
  }

  function hayPendientesCocina() {
    const products = ctx().productos || [];
    return bridge.getCart().some(line => products.find(p => p.id === line.productoId)?.requiereCocina !== false);
  }

  function subtotalPorCobrar() {
    const acc = state.activeAccount;
    if (!acc) return 0;
    const quote = paymentQuote();
    if (quote) return quote.subtotal;
    if (acc.ventaId) return 0;
    if (acc.mesaId) return paymentQuote(null, true).subtotal;
    const sent = Number(acc.totalEnviadoActivo || 0);
    return Math.round((sent +
      bridge.getCart().reduce((total, line) => total + line.cantidad * line.precioUnitario, 0)) * 100) / 100;
  }

  function totalPorCobrar() {
    const quote = paymentQuote();
    if (quote) return quote.total;
    const acc = state.activeAccount;
    if (acc?.mesaId) return paymentQuote(null, true).total;
    const sub = subtotalPorCobrar();
    if (sub <= 0) return 0;
    return bridge.computeDiscountFor ? bridge.computeDiscountFor(sub).total : sub;
  }

  function storedDiscount(account = state.activeAccount) {
    const d = account?.descuentoAplicado;
    return d ? { ...d, persistidoMesa: true } : null;
  }
  function payableItems(includeDraft = false) {
    const items = (state.activeAccount?.items || []).filter(i => ['Pendiente', 'Enviado'].includes(i.estado));
    if (includeDraft) {
      const pending = items.filter(i => i.estado === 'Pendiente');
      return items.filter(i => i.estado === 'Enviado').map(i => ({ ...i, disponible: Math.max(0, Number(i.cantidad) - Number(i.cantidadPagada || 0)) })).concat(bridge.getCart().map(l => {
        const saved = pending.find(i => i.id === l.cuentaItemId || (l.claveBorrador && i.claveBorrador === l.claveBorrador));
        return { ...saved, id: saved?.id, productoNombre: saved?.productoNombre || l.productoId,
          cantidad: l.cantidad, disponible: l.cantidad, precioUnitario: l.precioUnitario, cantidadPagada: 0,
          cantidadDescontable: Math.min(Number(l.cantidad), Number(saved?.cantidadDescontable || 0)) };
      }));
    }
    return items
      .map(i => ({ ...i, disponible: Math.max(0, Number(i.cantidad) - Number(i.cantidadPagada || 0)) }))
      .filter(i => i.disponible > 0);
  }
  function paymentQuote(selection = state.chargeSelection, includeDraft = false) {
    const acc = state.activeAccount;
    if (!acc) return null;
    if (!includeDraft && state.pendingChargeData?.cuentaId === acc.id && state.pendingChargeData.cotizacion)
      return state.pendingChargeData.cotizacion;
    if (!acc.mesaId || selection === undefined) return null;
    return window.sistemiMesaQuote.calculate(payableItems(includeDraft), selection, acc.descuentoAplicado);
  }

  function canPrintUnpaid() {
    const acc = state.activeAccount;
    return Boolean(acc?.estado === 'Abierta' && !acc.ventaId && ctx().aperturaId && !state.sendInFlight && subtotalPorCobrar() > 0);
  }

  // Imprime todos los artículos pedidos (enviados y pendientes) como cuenta NO PAGADA, sin cobrar ni cambiar la cuenta.
  async function printUnpaidAccount() {
    if (state.printingUnpaid || !canPrintUnpaid()) return;
    if (state.switching) return bridge.toast('Espera a que termine la operación en curso.');
    state.printingUnpaid = true;
    const printBtn = $('pos-table-print-btn');
    const label = printBtn.querySelector('span');
    printBtn.disabled = true;
    if (label) label.textContent = 'Imprimiendo…';
    try {
      await ensurePendingSynced();
      const acc = state.activeAccount;
      if (!acc || acc.estado !== 'Abierta') return;
      const quote = acc.mesaId ? paymentQuote(null, true) : null;
      const items = quote ? quote.lines : (acc.items || []).filter(i => i.estado !== 'Cancelado');
      const subtotal = quote?.subtotal ?? Math.round(items.reduce((sum, i) => sum + Number(i.subtotal || 0), 0) * 100) / 100;
      if (!items.length || subtotal <= 0) return bridge.toast('La cuenta no tiene artículos para imprimir.');
      const calc = quote || (bridge.computeDiscountFor ? bridge.computeDiscountFor(subtotal) : { subtotal, descuento: 0, total: subtotal, esCortesia: false, porcentaje: 0 });
      const discount = bridge.getDiscount?.() || null;
      await bridge.printUnpaidTicket({
        noPagado: true,
        cuentaId: acc.id,
        numero: acc.numero,
        fechaComprobante: new Date().toLocaleString('es-GT', { timeZone: 'America/Guatemala' }),
        mesaLabel: acc.mesaId ? `${acc.mesaCodigo} · ${acc.mesaNombre}` : null,
        modalidadLabel: acc.mesaId ? null : acc.origenPedido === 'PedidosYa' ? 'PedidosYa' : 'Pedido para llevar',
        cliente: acc.cliente || '',
        nit: acc.nit || 'CF',
        items: items.map(i => ({ producto: i.productoNombre, complementoNombre: i.complementoNombre || '', cantidad: Number(i.cantidad), precioUnitario: Number(i.precioUnitario), subtotal: Number(i.subtotal) })),
        subtotal,
        descuentoPorcentaje: calc.porcentaje || 0,
        descuentoMonto: calc.descuento || 0,
        descuentoCodigo: discount?.codigo || '',
        esCortesia: Boolean(calc.esCortesia),
        total: calc.total
      });
    } catch (err) {
      bridge.toast(err?.message || 'No se pudo imprimir la cuenta.');
    } finally {
      state.printingUnpaid = false;
      if (label) label.textContent = 'Imprimir';
      syncOrderModeUi();
    }
  }

  function canChargeAccount() {
    const account = state.activeAccount;
    if (account && state.pendingChargeData?.cuentaId === account.id && state.pendingChargeData.cotizacion)
      return Boolean(ctx().aperturaId && !state.sendInFlight);
    return Boolean(account?.estado === 'Abierta' && !account.ventaId && ctx().aperturaId &&
      !state.sendInFlight && subtotalPorCobrar() > 0);
  }

  function renderActiveAccountUi() {
    const acc = state.activeAccount;
    const banner = $('pos-table-banner');
    if (!acc) {
      banner.hidden = true;
      $('pos-table-sent-section').hidden = true;
      $('pos-table-send-btn').hidden = true;
      return;
    }

    const isPaid = acc.estado === 'Pagada' && Boolean(acc.ventaId);
    const isOpen = acc.estado === 'Abierta';
    banner.hidden = false;
    banner.classList.toggle('is-paid', isPaid);
    banner.classList.toggle('is-pedidosya', !acc.mesaId && acc.origenPedido === 'PedidosYa');
    banner.classList.toggle('is-mesa', Boolean(acc.mesaId));
    banner.classList.toggle('is-llevar', !acc.mesaId && acc.origenPedido !== 'PedidosYa');
    $('pos-table-banner-title').textContent = acc.mesaId
      ? `Mesa ${acc.mesaCodigo} · ${acc.mesaNombre} · Cuenta #${acc.numero}`
      : `${takeoutLabel()} · #${acc.numero}`;

    const badge = $('pos-table-banner-status');
    badge.textContent = isPaid ? (acc.mesaOcupada ? 'Pagada · Por finalizar' : 'Pagada · Liberada')
      : acc.estado === 'Pagada' ? 'Cobro sin confirmar' : Number(acc.totalPagado) > 0 || acc.pagos?.length ? 'Con cobros parciales' : acc.estado;
    badge.className = `mesas-badge ${isPaid ? 'paid-pending' : isOpen ? 'occupied' : 'cancelled'}`;
    $('pos-table-banner-resp').textContent = `Responsable: ${acc.responsableNombre}${acc.cobradoPorNombre ? ` · Cobró: ${acc.cobradoPorNombre}` : ''}`;

    $('pos-table-new-order-btn').hidden = false;
    $('pos-table-change-btn').hidden = !acc.mesaOcupada;
    $('pos-table-transfer-btn').hidden = !acc.mesaOcupada;
    $('pos-table-direct-btn').hidden = !isOpen || !acc.mesaId;
    $('pos-table-cancel-btn').hidden = !isOpen || Boolean(acc.pagos?.length);
    $('pos-table-finish-btn').hidden = !(isPaid && acc.mesaOcupada) || Boolean(state.pendingChargeData);

    // Render sent items grouped by send number
    const sentSec = $('pos-table-sent-section');
    const envios = acc.envios || [];
    if (envios.length === 0 && !isPaid) {
      sentSec.hidden = true;
      sentSec.innerHTML = '';
    } else {
      sentSec.hidden = false;
      const paymentBannerHtml = isPaid ? `
        <div class="pos-payment-recorded-card">
          <strong>Pago registrado${acc.ventaNumero ? ` · ${esc(acc.tipoComprobanteCobro || 'Ticket')} #${acc.ventaNumero}` : ''}</strong>
          <span>${esc(acc.formaPagoCobro || 'Cobrada')} · Total: <strong>${money(acc.totalPagado ?? acc.totalEnviadoActivo)}</strong>${acc.formaPagoCobro === 'Efectivo' && acc.montoRecibidoCobro != null ? ` · Recibido: ${money(acc.montoRecibidoCobro)} · Cambio: ${money(acc.cambioCobro || 0)}` : ''}${acc.cobradoPorNombre ? ` · Cobró: ${esc(acc.cobradoPorNombre)}` : ''}</span>
        </div>` : '';

      const continueHintHtml = `
        <p class="pos-sent-continue-hint">${isOpen
          ? `Orden guardada. Agrega más productos para un nuevo envío o presiona <strong>${acc.mesaId ? 'Dejar cuenta abierta' : 'Nueva orden'}</strong> para atender otro cliente.`
          : 'Cuenta cobrada. Confirma entregas pendientes y presiona <strong>Finalizar atención</strong>, o usa <strong>Nueva orden</strong> para atender otro cliente.'}</p>`;

      const paymentsHtml = acc.mesaId ? `<div class="pos-payment-recorded-card">
        <strong>Consumo ${money(acc.totalConsumido)} · Pagado ${money(acc.totalPagado)}</strong>
        <span>Saldo pendiente: ${money(acc.saldoPendiente)}</span>
        ${(acc.pagos || []).map(p => `<small>Ticket #${p.numero} · ${esc(p.formaPago)} · ${money(p.total)}</small>`).join('')}
      </div>` : '';
      sentSec.innerHTML = `${paymentsHtml}${paymentBannerHtml}
        <div style="display:flex;justify-content:space-between;align-items:center;font-size:.8rem;font-weight:700;color:#334155;">
          <span>Enviados a cocina / confirmados</span>
          <span>${money(acc.totalEnviadoActivo)}</span>
        </div>` + envios.map(env => {
        const envItems = (acc.items || []).filter(i => i.envioId === env.id);
        const envComandas = Array.isArray(env.comandas) && env.comandas.length ? env.comandas : null;
        const kitchenStatus = envComandas
          ? envComandas.map(c => `<span class="mesas-badge ${['Entregada', 'Completado'].includes(c.estado) ? 'free' : c.estado === 'Cancelado' ? 'cancelled' : 'occupied'}">${esc(c.areaNombre || 'Cocina')}: ${esc(c.estado || 'Pendiente')}</span>`).join('')
          : (env.requiereCocina
            ? `<span class="mesas-badge ${['Entregada', 'Completado'].includes(env.comandaEstado) ? 'free' : env.comandaEstado === 'Cancelado' ? 'cancelled' : 'occupied'}">Cocina: ${esc(env.comandaEstado || 'Pendiente')}</span>`
            : '');
        const directStatus = env.tieneDirectos
          ? (env.entregadoDirecto
            ? '<span class="mesas-badge free">Directos entregados</span>'
            : `<button type="button" class="pos-mini-btn" data-confirm-direct="${esc(env.id)}">Confirmar entrega directos</button>`)
          : '';
        const reprintBtn = envComandas
          ? envComandas.map(c => `<button type="button" class="pos-mini-btn" data-reprint-comanda="${esc(c.comandaId)}">Reimprimir${envComandas.length > 1 ? ` ${esc(c.areaNombre)}` : ''}</button>`).join('')
          : (env.comandaId
            ? `<button type="button" class="pos-mini-btn" data-reprint-comanda="${esc(env.comandaId)}">Reimprimir</button>`
            : '');
        const rowsHtml = envItems.map(i => {
          const cancelled = i.estado === 'Cancelado';
          const exclNames = Array.isArray(i.excluidosNombres) && i.excluidosNombres.length
            ? i.excluidosNombres
            : (Array.isArray(i.excluidos) ? i.excluidos : []);
          return `<div class="pos-sent-item-row ${cancelled ? 'is-cancelled' : ''}">
            <div style="min-width:0;">
              <strong>${i.cantidad}× ${esc(i.productoNombre)}</strong> · ${money(i.subtotal)}
              ${Number(i.cantidadPagada) > 0 ? `<br/><small>Pagado: ${i.cantidadPagada} · Pendiente: ${Math.max(0, i.cantidad - i.cantidadPagada)}</small>` : ''}
              ${i.complementoNombre ? `<br/><small>Comp: ${esc(i.complementoNombre)}</small>` : ''}
              ${exclNames.length ? `<br/><small>Sin: ${exclNames.map(esc).join(', ')}</small>` : ''}
              ${i.nota ? `<br/><small>Nota: ${esc(i.nota)}</small>` : ''}
              ${i.autorizadoPor && !cancelled ? `<br/><small style="color:#0f766e;">Precio ajustado (${esc(i.autorizadoPor)})</small>` : ''}
              ${cancelled ? `<br/><small style="color:#b91c1c;">Cancelado (${esc(i.accionConsumoCancelacion || 'Merma')}): ${esc(i.canceladoMotivo)}</small>` : ''}
            </div>
            ${!cancelled && isOpen && !Number(i.cantidadPagada) ? `<div class="pos-sent-item-actions">
              <button type="button" class="pos-mini-btn" data-edit-sent-price="${i.id}" title="Cambiar precio (requiere admin)">Q</button>
              <button type="button" class="pos-mini-btn danger" data-cancel-sent-item="${i.id}" title="Cancelar artículo (requiere admin)">✕</button>
            </div>` : ''}
          </div>`;
        }).join('');

        return `<div class="pos-sent-send-group">
          <div class="pos-sent-send-head">
            <strong>Envío #${env.numeroEnvio} · ${new Date(env.createdAt).toLocaleTimeString('es-GT', { hour: '2-digit', minute: '2-digit' })}</strong>
            <div style="display:flex;gap:.25rem;align-items:center;flex-wrap:wrap;">${kitchenStatus}${directStatus}${reprintBtn}</div>
          </div>
          ${rowsHtml}
        </div>`;
      }).join('') + continueHintHtml;
    }
  }

  async function flushPendingSync(opts = {}) {
    if (state.syncPromise) {
      await state.syncPromise.catch(() => { });
    }
    if (!state.activeAccount || state.activeAccount.estado !== 'Abierta' || !state.pendingDirty) return;
    if (state.syncTimer) { clearTimeout(state.syncTimer); state.syncTimer = null; }

    const targetAccount = state.activeAccount;
    const targetAccountId = targetAccount.id;
    const seqAtStart = state.accountSeq;
    const currentCart = bridge.getCart();
    const noteToSave = bridge.getOrderNote() || targetAccount.nota || '';
    const clientToSave = $('customer-name')?.value.trim() || targetAccount.cliente || '';
    const nitToSave = $('customer-nit')?.value.trim().toUpperCase() || targetAccount.nit || 'CF';

    state.syncing = true;
    state.pendingDirty = false;
    $('pos-table-sync-status').textContent = 'Guardando pendientes…';

    const runSync = (async () => {
      try {
        const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(targetAccountId)}/pendientes`, {
          method: 'PUT',
          keepalive: Boolean(opts.keepalive),
          body: JSON.stringify({
            versionEsperada: targetAccount.version,
            nota: noteToSave,
            cliente: clientToSave,
            nit: nitToSave,
            items: toPendingPayloadItems(currentCart)
          })
        });
        if (state.accountSeq !== seqAtStart || state.activeAccount?.id !== targetAccountId) return;
        state.activeAccount = res.data;
        if (!state.pendingDirty) {
          $('pos-table-sync-status').textContent = 'Guardado';
        }
        renderActiveAccountUi();
      } catch (err) {
        if (state.accountSeq !== seqAtStart || state.activeAccount?.id !== targetAccountId) return;
        state.pendingDirty = true;
        $('pos-table-sync-status').textContent = 'Sin sincronizar';
        bridge.toast(err.message);
        if (err.code === 'CONFLICTO_VERSION') await loadActiveAccount(targetAccountId);
        throw err;
      } finally {
        state.syncing = false;
        state.syncPromise = null;
      }
    })();

    state.syncPromise = runSync;
    await runSync;
  }

  function validateBeforeConfirm(action = 'venta') {
    if (!state.tablesEnabled) return true;
    if (!state.orderMode) {
      bridge.toast(action === 'comanda'
        ? 'Selecciona la modalidad y mesa antes de enviar la comanda a cocina.'
        : 'Selecciona Consumo en mesa o Pedido para llevar antes de confirmar la venta.');
      openOverlay('new');
      return false;
    }
    if (state.orderMode === 'mesa' && (!state.activeAccount || !state.activeAccount.mesaId)) {
      bridge.toast('Asigna una mesa válida antes de continuar con el pedido.');
      openOverlay('new');
      return false;
    }
    return true;
  }

  async function ensureTakeoutAccount() {
    if (state.activeAccount) return;
    const draft = snapshotCurrentOrder();
    const key = storageKey() + ':takeout-opening';
    let opening;
    try { opening = JSON.parse(sessionStorage.getItem(key) || 'null'); } catch { }
    if (!opening) {
      opening = { mesaId: null, modalidadConsumo: 'ParaLlevar', nota: draft.note,
        cliente: draft.cliente, nit: draft.nit, operacionId: newOpId(), items: toPendingPayloadItems(draft.cart),
        origenPedido: state.orderOrigin };
      sessionStorage.setItem(key, JSON.stringify(opening));
    }
    const res = await api('/pos/mesas/cuentas/abrir', { method: 'POST', body: JSON.stringify(opening) });
    const saved = await api('/pos/mesas/cuentas/' + encodeURIComponent(res.data.id) + '/pendientes', {
      method: 'PUT', body: JSON.stringify({ versionEsperada: res.data.version, nota: draft.note,
        cliente: draft.cliente, nit: draft.nit, items: toPendingPayloadItems(draft.cart) })
    });
    activateAccount(saved.data, { preserveDiscount: draft.discount, preserveCustomer: draft });
    sessionStorage.removeItem(key);
    bridge.renderCart();
  }

  async function sendPendingToKitchen(motivoIncidencia = '') {
    if (!validateBeforeConfirm('comanda')) return;
    if (state.sendInFlight) return;
    if (state.activeAccount && state.activeAccount.estado !== 'Abierta') return bridge.toast('Esta cuenta ya no está abierta.');

    state.sendInFlight = true;
    const btn = $('pos-table-send-btn');
    btn.disabled = true;
    btn.textContent = 'Enviando a cocina…';
    $('order-panel').inert = true;
    $('pos-catalog-panel').inert = true;

    try {
      await ensureTakeoutAccount();
      await ensurePendingSynced();
      const pending = bridge.getCart();
      if (pending.length === 0) throw new Error('Agrega artículos antes de enviar a cocina.');

      const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(state.activeAccount.id)}/enviar`, {
        method: 'POST',
        body: JSON.stringify({
          versionEsperada: state.activeAccount.version,
          notaEnvio: bridge.getOrderNote() || '',
          motivoIncidencia,
          entregarDirectosAlEnviar: false,
          operacionId: newOpId()
        })
      });

      activateAccount(res.data.cuenta, { preserveDiscount: bridge.getDiscount?.() || null });
      await bridge.refreshContext().catch(() => { });
      await refreshPanel(true);

      const env = res.data.envio;
      bridge.toast(`Envío #${env.numeroEnvio} confirmado (${env.requiereCocina ? 'enviado a preparación' : 'artículos directos'}).`);
      if (res.comandaImpresion?.comandasNavegador?.length || res.comandaImpresion?.usarNavegador) {
        bridge.printKitchenTickets(res.comandaImpresion.comandasNavegador || [res.comandaImpresion.comanda].filter(Boolean));
      } else if (res.comandaImpresion?.impresa) {
        bridge.toast(res.comandaImpresion.mensaje || `Comanda enviada a ${res.comandaImpresion.impresora}.`);
      } else if (res.comandaImpresion?.mensaje && !res.comandaImpresion.usarNavegador) {
        bridge.toast(res.comandaImpresion.mensaje);
      }
    } catch (err) {
      if (err.code === 'CONFIRMACION_FISICA_REQUERIDA') {
        let reason = null;
        if (window.__posTouchUi?.promptIncidence) {
          reason = await window.__posTouchUi.promptIncidence({
            title: 'Confirmar envío a cocina con incidencia',
            message: err.message,
            faltantes: err.faltantes || [],
            confirmLabel: 'Enviar a cocina con incidencia'
          });
        } else {
          const list = (err.faltantes || []).map(f => `• ${f.producto}: ${f.insumo} (req ${f.requerido}, disp ${f.disponible})`).join('\n');
          reason = prompt(`${err.message}\n\n${list}\n\nEscribe el motivo para enviar con incidencia:`);
        }
        if (reason && reason.trim()) {
          state.sendInFlight = false;
          await sendPendingToKitchen(reason.trim());
          return;
        }
      } else {
        bridge.toast(err.message);
        if (err.code === 'CONFLICTO_VERSION') await loadActiveAccount(state.activeAccount.id);
      }
    } finally {
      state.sendInFlight = false;
      $('order-panel').inert = false;
      $('pos-catalog-panel').inert = false;
      btn.textContent = 'Enviar nuevos a cocina / confirmar';
      bridge.renderCart();
    }
  }

  // ── Modales de acción de cuenta (Cambiar mesa, Transferir, Cancelar, Precio, Advertencias) ─

  let actionSelectorReturn = null;

  function closeActionModal() {
    window.__posTouchUi?.hideKeypad?.();
    $('pos-mesa-action-modal').hidden = true;
    if (actionSelectorReturn) {
      const selector = actionSelectorReturn;
      actionSelectorReturn = null;
      showSelector(selector);
      renderOverlay();
    }
  }

  function openActionModal(title, formHtml, onSubmit) {
    actionSelectorReturn = !$('pos-mode-overlay').hidden ? 'pos-mode-overlay'
      : !$('pos-mesas-overlay').hidden ? 'pos-mesas-overlay' : null;
    closeSelectors(false);
    $('pos-mesa-action-title').textContent = title;
    $('pos-mesa-action-error').hidden = true;
    const form = $('pos-mesa-action-form');
    form.innerHTML = formHtml;
    form.querySelectorAll('[data-close-action-modal]').forEach(btn => {
      btn.addEventListener('click', closeActionModal);
    });
    form.onsubmit = async e => {
      e.preventDefault();
      $('pos-mesa-action-error').hidden = true;
      const submitBtn = form.querySelector('[type="submit"]');
      if (submitBtn) submitBtn.disabled = true;
      try {
        await onSubmit(form);
        actionSelectorReturn = null;
        window.__posTouchUi?.hideKeypad?.();
        $('pos-mesa-action-modal').hidden = true;
      } catch (err) {
        $('pos-mesa-action-error').hidden = false;
        $('pos-mesa-action-error').textContent = err.message;
      } finally {
        if (submitBtn) submitBtn.disabled = false;
      }
    };
    $('pos-mesa-action-modal').hidden = false;
    window.__posTouchUi?.syncInputs?.();
  }

  $('pos-mesa-action-close').addEventListener('click', closeActionModal);

  const adminAuthFields = () => `
    <div style="border-top:1px solid #e2e8f0;padding-top:.55rem;display:flex;flex-direction:column;gap:.5rem;">
      <strong style="font-size:.82rem;color:#334155;">Autorización de administrador</strong>
      <div class="mesas-inspector-grid">
        <label class="mesas-field"><span>Usuario admin</span><input name="authUser" required autocomplete="off" /></label>
        <label class="mesas-field"><span>Contraseña admin</span><input name="authPass" type="password" required autocomplete="off" /></label>
      </div>
    </div>`;

  const needsAdminCreds = () => !ctx().esAdministrador;
  // Cancelar una cuenta con productos exige el PIN de un administrador a quien no lo es (el servidor lo valida).
  const pinField = () => `
    <div style="border-top:1px solid #e2e8f0;padding-top:.55rem;display:flex;flex-direction:column;gap:.5rem;">
      <strong style="font-size:.82rem;color:#334155;">Autorización de administrador</strong>
      <label class="mesas-field"><span>PIN de administrador</span>
        <input name="authPin" type="password" inputmode="numeric" pattern="[0-9]{4,6}" minlength="4" maxlength="6" required autocomplete="off" placeholder="4 a 6 dígitos" /></label>
    </div>`;

  $('pos-table-change-btn').addEventListener('click', async () => {
    await refreshPanel(true);
    const acc = state.activeAccount;
    if (!acc) return;
    const freeTables = (state.panel?.mesas || []).filter(m => m.activa && !m.ocupada && m.id !== acc.mesaId);
    if (freeTables.length === 0) return bridge.toast('No hay otras mesas libres en esta sucursal.');
    openActionModal(`Cambiar de Mesa ${acc.mesaCodigo}`, `
      <label class="mesas-field"><span>Mesa libre de destino</span>
        <select name="mesaDestinoId" required>${freeTables.map(m => `<option value="${esc(m.id)}">${esc(m.codigo)} · ${esc(m.nombre)} (${esc(m.zonaNombre)})</option>`).join('')}</select>
      </label>
      <label class="mesas-field"><span>Motivo (opcional)</span><input name="motivo" autocomplete="off" maxlength="240" placeholder="Ej. Cliente pidió terraza" /></label>
      <div class="mesas-modal-actions"><button type="submit" class="primary-button">Confirmar traslado</button></div>
    `, async form => {
      const discountKeep = bridge.getDiscount?.() || null;
      await ensurePendingSynced();
      const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/cambiar-mesa`, {
        method: 'POST',
        body: JSON.stringify({
          mesaDestinoId: form.mesaDestinoId.value,
          versionEsperada: state.activeAccount.version,
          motivo: form.motivo.value.trim(),
          operacionId: newOpId()
        })
      });
      activateAccount(res.data, { preserveDiscount: discountKeep });
      await refreshPanel(true);
      bridge.toast(`Cuenta trasladada a Mesa ${res.data.mesaCodigo}.`);
    });
  });

  $('pos-table-transfer-btn').addEventListener('click', async () => {
    const acc = state.activeAccount;
    if (!acc) return;
    await loadActiveAccount(acc.id);
    const candidates = (state.activeAccount.cajerosConTurnoAbierto || []).filter(c => c.uid !== state.activeAccount.responsableUid);
    if (candidates.length === 0) return bridge.toast('No hay otro cajero con turno abierto en esta sucursal.');
    openActionModal(`Transferir responsabilidad · Cuenta #${acc.numero}`, `
      <label class="mesas-field"><span>Nuevo responsable (con turno abierto)</span>
        <select name="nuevoUid" required>${candidates.map(c => `<option value="${esc(c.uid)}">${esc(c.username)} (${esc(c.rol)})</option>`).join('')}</select>
      </label>
      <label class="mesas-field"><span>Motivo</span><input name="motivo" required maxlength="300" placeholder="Ej. Cambio de turno" /></label>
      ${needsAdminCreds() ? pinField() : ''}
      <div class="mesas-modal-actions"><button type="submit" class="primary-button">Transferir cuenta</button></div>
    `, async form => {
      const motivo = form.motivo.value.trim();
      const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(state.activeAccount.id)}/transferir-responsable`, {
        method: 'POST',
        body: JSON.stringify({
          nuevoResponsableUid: form.nuevoUid.value,
          versionEsperada: state.activeAccount.version,
          motivo,
          autorizacion: needsAdminCreds() ? { usuario: '', password: '', pin: form.authPin.value.trim(), motivo } : null,
          operacionId: newOpId()
        })
      });
      activateAccount(res.data);
      await refreshPanel(true);
      bridge.toast(`Responsabilidad transferida a ${res.data.responsableNombre}.`);
    });
  });

  $('pos-table-cancel-btn').addEventListener('click', async () => {
    const acc = state.activeAccount;
    if (!acc) return;
    const hasSent = (acc.items || []).some(i => i.estado === 'Enviado');
    const hasItems = (acc.items || []).some(i => i.estado !== 'Cancelado') || bridge.getCart().length > 0;
    const needsPin = !ctx().esAdministrador && hasItems;
    openActionModal(`Cancelar Cuenta #${acc.numero}`, `
      <p style="margin:0;font-size:.84rem;color:#475569;">${hasSent
        ? 'Esta cuenta ya tiene pedidos enviados. Los artículos ya preparados se registrarán como merma sin devolución automática de inventario.'
        : hasItems ? 'La cuenta tiene productos sin enviar; se descartarán y se liberará la mesa.'
        : 'La cuenta no tiene pedidos; puedes cancelarla y liberar la mesa.'}</p>
      <label class="mesas-field"><span>Motivo</span><input name="motivo" ${hasSent || needsPin ? 'required' : ''} maxlength="300" placeholder="Motivo de la cancelación..." /></label>
      ${hasSent ? '<label style="display:flex;align-items:center;gap:.45rem;font-size:.82rem;"><input type="checkbox" name="revertir" /> Revertir inventario solo de artículos no preparados</label>' : ''}
      ${needsPin ? pinField() : ''}
      <div class="mesas-modal-actions"><button type="submit" class="pos-table-btn danger">Confirmar cancelación</button></div>
    `, async form => {
      const motivo = form.motivo.value.trim();
      await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/cancelar`, {
        method: 'POST',
        body: JSON.stringify({
          versionEsperada: state.activeAccount.version,
          solicitarReversionFisicaNoPreparados: Boolean(form.revertir?.checked),
          motivo,
          autorizacion: needsPin ? { usuario: '', password: '', pin: form.authPin.value.trim(), motivo } : null,
          exigirAutorizacion: needsPin,
          operacionId: newOpId()
        })
      });
      leaveTableMode(true);
      await bridge.refreshContext().catch(() => { });
      await refreshPanel(true);
      bridge.toast('Cuenta cancelada y mesa liberada.');
      resetOrderModeForNextOrder();
    });
  });

  $('pos-table-finish-btn').addEventListener('click', async () => {
    const acc = state.activeAccount;
    if (!acc) return;
    {
      const ok = window.__posTouchUi?.confirmAction
        ? await window.__posTouchUi.confirmAction({
            eyebrow: acc.tieneEnviosPendientesEntrega ? 'ADVERTENCIA · ENVÍOS PENDIENTES' : 'FINALIZAR ATENCIÓN',
            title: '¿Liberar la mesa?',
            message: acc.tieneEnviosPendientesEntrega ? 'Aún hay envíos pendientes de entrega. Confirma que la atención terminó para liberar la mesa.' : 'Confirma que la atención terminó y la mesa está disponible.',
            tip: acc.tieneEnviosPendientesEntrega ? 'Asegúrate con cocina o meseros de que el cliente ya recibió todos sus platillos.' : '',
            confirmLabel: 'Liberar mesa',
            cancelLabel: 'Seguir atendiendo',
            tone: 'warn'
          })
        : confirm('¿Confirmas que la atención terminó y la mesa está disponible?');
      if (!ok) return;
    }
    try {
      await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/finalizar`, {
        method: 'POST',
        body: JSON.stringify({
          versionEsperada: acc.version,
          confirmarEntregaPendiente: Boolean(acc.tieneEnviosPendientesEntrega),
          operacionId: newOpId()
        })
      });
      leaveTableMode(true);
      await refreshPanel(true);
      bridge.toast(`Mesa ${acc.mesaCodigo} liberada.`);
      resetOrderModeForNextOrder();
    } catch (err) { bridge.toast(err.message); }
  });

  $('pos-table-new-order-btn')?.addEventListener('click', () => startNewOrder());
  $('pos-new-order-btn')?.addEventListener('click', () => {
    bridge.closeDialog?.();
    startNewOrder();
  });

  $('pos-table-hold-btn')?.addEventListener('click', () => holdTableAccount());
  $('pos-table-print-btn')?.addEventListener('click', () => printUnpaidAccount());

  $('pos-table-back-btn').addEventListener('click', async () => {
    if (state.activeAccount?.estado === 'Abierta') {
      try { await ensurePendingSynced(); } catch { return; }
    }
    openOverlay('browse');
  });

  $('pos-table-direct-btn').addEventListener('click', () => convertActiveTableToTakeout());
  $('pos-table-send-btn').addEventListener('click', () => sendPendingToKitchen());

  // Botones permanentes del encabezado del pedido y aviso del catálogo
  $('pos-change-mode-btn')?.addEventListener('click', async () => {
    if (state.activeAccount?.estado === 'Abierta') {
      try { await ensurePendingSynced(); } catch { return; }
    }
    openOverlay(state.orderMode ? 'change' : 'new');
  });

  // Eventos dentro de la lista de enviados (cancelar ítem, editar precio, confirmar directos, reimprimir)
  $('pos-table-sent-section').addEventListener('click', async e => {
    const acc = state.activeAccount;
    if (!acc) return;

    const directBtn = e.target.closest('[data-confirm-direct]');
    if (directBtn) {
      try {
        const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/confirmar-directo`, {
          method: 'POST',
          body: JSON.stringify({ envioId: directBtn.dataset.confirmDirect, operacionId: newOpId() })
        });
        activateAccount(res.data);
        bridge.toast('Entrega directa confirmada.');
      } catch (err) { bridge.toast(err.message); }
      return;
    }

    const reprintBtn = e.target.closest('[data-reprint-comanda]');
    if (reprintBtn) {
      if (reprintBtn.disabled) return;
      reprintBtn.disabled = true;
      try {
        const res = await api(`/pos/mesas/comandas/${encodeURIComponent(reprintBtn.dataset.reprintComanda)}/imprimir`, { method: 'POST' });
        if (res.usarNavegador) {
          const list = Array.isArray(res.comandasNavegador) && res.comandasNavegador.length
            ? res.comandasNavegador
            : (res.comanda ? [res.comanda] : []);
          if (list.length) bridge.printKitchenTickets?.(list);
        }
        bridge.toast(res.message || 'Comanda reimpresa sin duplicar pedido.');
      } catch (err) { bridge.toast(err.message); }
      finally { reprintBtn.disabled = false; }
      return;
    }

    const cancelBtn = e.target.closest('[data-cancel-sent-item]');
    if (cancelBtn) {
      const itemId = Number(cancelBtn.dataset.cancelSentItem);
      const item = (acc.items || []).find(i => i.id === itemId);
      if (!item) return;
      const envio = (acc.envios || []).find(v => v.id === item.envioId);
      const alreadyPrepared = item.requiereCocina
        ? ['En proceso', 'Listo para entregar', 'Entregada', 'Completado'].includes(envio?.comandaEstado)
        : Boolean(envio?.entregadoDirecto);

      const needsPinForItem = !ctx().esAdministrador;
      openActionModal(`Cancelar artículo · ${item.productoNombre}`, `
        <p style="margin:0;font-size:.84rem;color:#475569;">${alreadyPrepared
          ? 'Este artículo ya inició preparación o fue entregado: se registrará como merma sin devolver ingredientes al inventario.'
          : 'Este artículo aún no inicia preparación: el administrador puede autorizar reversión física de inventario o registrarlo como merma.'}</p>
        <label class="mesas-field"><span>Motivo de cancelación</span><input name="motivo" required maxlength="300" /></label>
        ${!alreadyPrepared ? '<label style="display:flex;align-items:center;gap:.45rem;font-size:.82rem;"><input type="checkbox" name="revertir" checked /> Devolver ingredientes físicamente al inventario</label>' : ''}
        ${needsPinForItem ? pinField() : ''}
        <div class="mesas-modal-actions"><button type="submit" class="pos-table-btn danger">Confirmar cancelación</button></div>
      `, async form => {
        const motivo = form.motivo.value.trim();
        const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/cancelar-item`, {
          method: 'POST',
          body: JSON.stringify({
            itemId,
            versionEsperada: state.activeAccount.version,
            solicitarReversionFisica: !alreadyPrepared && Boolean(form.revertir?.checked),
            motivo,
            autorizacion: needsPinForItem ? { usuario: '', password: '', pin: form.authPin.value.trim(), motivo } : null,
            operacionId: newOpId()
          })
        });
        activateAccount(res.data);
        await bridge.refreshContext().catch(() => { });
        bridge.toast('Artículo cancelado.');
      });
      return;
    }

    const priceBtn = e.target.closest('[data-edit-sent-price]');
    if (priceBtn) {
      const itemId = Number(priceBtn.dataset.editSentPrice);
      const item = (acc.items || []).find(i => i.id === itemId);
      if (!item) return;
      openActionModal(`Editar precio · ${item.productoNombre}`, `
        <p style="margin:0;font-size:.84rem;color:#475569;">Precio actual: <strong>${money(item.precioUnitario)}</strong> · Cantidad: ${item.cantidad}</p>
        <label class="mesas-field"><span>Nuevo precio unitario (Q)</span><input name="precio" type="number" min="0" step="0.01" value="${Number(item.precioUnitario).toFixed(2)}" required /></label>
        <label class="mesas-field"><span>Motivo del ajuste</span><input name="motivo" required maxlength="300" /></label>
        ${needsAdminCreds() ? pinField() : ''}
        <div class="mesas-modal-actions"><button type="submit" class="primary-button">Guardar nuevo precio</button></div>
      `, async form => {
        const motivo = form.motivo.value.trim();
        const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/editar-precio`, {
          method: 'POST',
          body: JSON.stringify({
            itemId,
            nuevoPrecio: Number(form.precio.value),
            versionEsperada: state.activeAccount.version,
            motivo,
            autorizacion: needsAdminCreds() ? { usuario: '', password: '', pin: form.authPin.value.trim(), motivo } : null,
            operacionId: newOpId()
          })
        });
        activateAccount(res.data);
        bridge.toast('Precio actualizado con autorización.');
      });
    }
  });

  // ── Eventos del overlay de modalidad y mesas ─────────────────────────────────

  let selectorReturnFocus = null;

  function showSelector(id) {
    if ($('pos-mode-overlay').hidden && $('pos-mesas-overlay').hidden) selectorReturnFocus = document.activeElement;
    $('pos-mode-overlay').hidden = id !== 'pos-mode-overlay';
    $('pos-mesas-overlay').hidden = id !== 'pos-mesas-overlay';
    $('pos-main').inert = true;
    requestAnimationFrame(() => $(id).querySelector('button:not([hidden])')?.focus());
  }

  function closeSelectors(restoreFocus = true) {
    $('pos-mode-overlay').hidden = true;
    $('pos-mesas-overlay').hidden = true;
    $('pos-main').inert = false;
    if (restoreFocus) {
      const target = selectorReturnFocus?.getClientRects().length ? selectorReturnFocus : $('product-search');
      target?.focus({ preventScroll: true });
    }
  }

  async function openOverlay(intent = null) {
    if (state.pendingChargeData) {
      bridge.toast('Confirma primero el cobro pendiente para evitar duplicarlo.');
      return;
    }
    bridge.closeDialog?.();
    actionSelectorReturn = null;
    $('pos-mesa-action-modal').hidden = true;
    if (!intent && state.activeAccount?.estado === 'Abierta') await ensurePendingSynced().catch(() => { });
    state.overlayIntent = intent || (state.activeAccount ? 'browse' : state.orderMode ? 'change' : 'new');
    state.viewMode = 'Lista';
    showSelector(state.overlayIntent === 'new' || state.overlayIntent === 'change' ? 'pos-mode-overlay' : 'pos-mesas-overlay');
    await refreshPanel(false);
    renderOverlay();
  }

  $('pos-mode-card-mesa').addEventListener('click', () => {
    state.viewMode = 'Lista';
    showSelector('pos-mesas-overlay');
    renderOverlay();
  });
  $('pos-mode-card-llevar').addEventListener('click', async () => {
    await selectTakeoutMode();
  });
  $('pos-mode-card-pedidosya').addEventListener('click', () => selectTakeoutMode('PedidosYa'));
  $('pos-direct-origin').addEventListener('change', event => {
    if (state.activeAccount || bridge.hasFrozenPayload?.()) {
      syncOrderModeUi();
      return;
    }
    setOrderOrigin(event.target.value);
    bridge.saveDirectDraftNow?.();
    syncOrderModeUi();
  });
  $('pos-mesas-retry').addEventListener('click', () => refreshPanel(false));
  $('pos-mode-close').addEventListener('click', () => closeSelectors());
  $('pos-mesas-close').addEventListener('click', () => closeSelectors());
  $('pos-mesas-back').addEventListener('click', () => showSelector('pos-mode-overlay'));
  document.addEventListener('keydown', event => {
    const selector = !$('pos-mode-overlay').hidden ? $('pos-mode-overlay') : !$('pos-mesas-overlay').hidden ? $('pos-mesas-overlay') : null;
    if (!selector) return;
    if (event.key === 'Escape') { event.preventDefault(); event.stopPropagation(); closeSelectors(); }
    if (event.key !== 'Tab') return;
    const controls = [...selector.querySelectorAll('button:not(:disabled), input, select, [href]')].filter(control => control.getClientRects().length);
    const first = controls[0], last = controls[controls.length - 1];
    if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last?.focus(); }
    else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first?.focus(); }
  }, true);
  $('pos-mesas-view-historial')?.addEventListener('click', async () => {
    if (!canViewHistory()) return;
    state.viewMode = 'Historial';
    renderOverlay();
    await loadPosHistory();
  });
  $('pos-mesas-occ-filter').addEventListener('change', renderOverlay);
  $('pos-mesas-search').addEventListener('input', renderOverlay);

  $('pos-mesas-zones').addEventListener('click', e => {
    const btn = e.target.closest('[data-pos-zone]');
    if (!btn) return;
    state.selectedZoneId = btn.dataset.posZone;
    renderOverlay();
  });

  const handlePickClick = e => {
    const pick = e.target.closest('[data-pick-mesa]');
    if (pick) selectMesaFromOverlay(pick.dataset.pickMesa);
  };
  $('pos-mesas-lista-wrap').addEventListener('click', handlePickClick);
  $('pos-mesas-hist-tbody')?.addEventListener('click', async e => {
    const btn = e.target.closest('[data-open-account-id]');
    if (!btn) return;
    const openId = btn.dataset.openAccountId;
    const openTarget = async () => {
      try {
        if (state.activeAccount?.estado === 'Abierta') await ensurePendingSynced();
        else if (!state.activeAccount) {
          bridge.clearDirectDraftStorage?.();
          bridge.resetOrderState?.();
        }
        await loadActiveAccount(openId);
        closeSelectors();
      } catch (err) { bridge.toast(err.message); }
    };
    if (!state.activeAccount && bridge.getCart().length > 0) {
      const units = totalCartUnits(bridge.getCart());
      openActionModal('Abrir cuenta desde historial', `
        <p style="margin:0;font-size:.86rem;color:#334155;">Tienes <strong>${units.toLocaleString('es-GT')} producto(s)</strong> en el Pedido para llevar sin cobrar. ¿Limpiar ese borrador para recuperar la cuenta de la mesa?</p>
        <div class="mesas-modal-actions">
          <button type="button" class="secondary-button" data-close-action-modal>Cancelar</button>
          <button type="submit" class="primary-button">Limpiar y recuperar cuenta</button>
        </div>
      `, openTarget);
      return;
    }
    await openTarget();
  });

  window.addEventListener('pagehide', () => {
    if (state.activeAccount?.estado === 'Abierta' && state.pendingDirty) {
      flushPendingSync({ keepalive: true }).catch(() => { });
    }
  });

  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    if (!$('pos-mesa-action-modal').hidden) {
      e.preventDefault();
      $('pos-mesa-action-modal').hidden = true;
    } else if (!$('pos-mesas-overlay').hidden) {
      e.preventDefault();
      closeSelectors();
    }
  });

  // ── Hook expuesto para pos.js ────────────────────────────────────────────────

  window.__posTableHook = {
    isActive: () => Boolean(state.activeAccount),
    isTablesEnabled: () => state.tablesEnabled,
    isTakeoutMode: () => state.orderMode === 'llevar',
    getOrderOrigin: () => state.orderMode === 'llevar' ? state.orderOrigin : null,
    isTableOrder: () => Boolean(state.activeAccount?.mesaId),
    getStoredDiscount: () => storedDiscount(),
    ensureChargeReady: async () => { await ensurePendingSynced(); },
    getPayableItems: () => payableItems(),
    setChargeSelection: selection => { state.chargeSelection = selection; },
    clearChargeSelection: () => { state.chargeSelection = undefined; },
    getPaymentQuote: () => paymentQuote(),
    getOutstandingQuote: () => paymentQuote(null, true),
    applyMesaDiscount: async token => {
      const acc = state.activeAccount;
      if (!acc?.mesaId) return;
      if (state.pendingChargeData) throw new Error('Confirma primero el cobro pendiente.');
      await ensurePendingSynced();
      const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/descuento`, {
        method: 'PUT', body: JSON.stringify({ versionEsperada: state.activeAccount.version, token: token || null })
      });
      state.activeAccount = res.data;
      bridge.setDiscount?.(storedDiscount(res.data));
      renderActiveAccountUi();
      bridge.renderCart();
    },
    getDraftOrigin: () => state.orderOrigin,
    restoreDraftOrigin: origin => {
      state.orderMode = 'llevar';
      setOrderOrigin(origin);
      syncOrderModeUi();
    },
    hasPendingTakeoutOpening: () => Boolean(sessionStorage.getItem(storageKey() + ':takeout-opening')),
    hasUnsentTakeoutPreparation: () => false,
    getDirectSaleMode: () => {
      if (!state.tablesEnabled) return 'ParaLlevar';
      if (state.orderMode === 'llevar') return 'ParaLlevar';
      if (state.orderMode === 'mesa') return 'Mesa';
      return 'SinDefinir';
    },
    ensureOrderMode: () => {
      if (!state.tablesEnabled || !ctx().aperturaId) return true;
      if (!state.orderMode) return true;
      if (state.orderMode === 'llevar') return true;
      if (state.orderMode === 'mesa' && state.activeAccount?.mesaId) {
        if (state.activeAccount.estado !== 'Abierta') {
          bridge.toast('Esta cuenta ya fue pagada. Presiona «Nueva orden» para iniciar otro pedido.');
          return false;
        }
        return true;
      }
      bridge.toast('Selecciona una mesa válida antes de continuar.');
      openOverlay('new');
      return false;
    },
    validateBeforeConfirm,
    syncOrderModeUi,
    openOverlay,
    startNewOrder,
    onDirectSaleCompleted: () => {
      if (bridge.pausedCount()) {
        state.resumeAfterTicket = true;
        return;
      }
      if (!state.tablesEnabled) {
        setOrderOrigin('Restaurante');
        syncOrderModeUi();
        return;
      }
      state.resetAfterTicket = true;
      resetOrderModeForNextOrder();
    },
    onOrderCleared: () => {
      if (!state.activeAccount && bridge.resumeLast()) return;
      if (!state.tablesEnabled) return;
      if (!state.activeAccount) {
        resetOrderModeForNextOrder();
      }
    },
    onTicketNewOrderClick: () => {
      if (state.resumeAfterTicket) return;
      if (!state.tablesEnabled) return;
      state.resetAfterTicket = true;
    },
    resumePending: () => state.resumeAfterTicket,
    onTicketClosed: () => {
      if (state.resumeAfterTicket) {
        state.resumeAfterTicket = false;
        bridge.resumeLast();
        return;
      }
      if (state.resetAfterTicket) {
        state.resetAfterTicket = false;
        if (state.activeAccount) {
          startNewOrder();
        }
      }
    },
    onPendingChanged: () => {
      if (!state.activeAccount || state.activeAccount.estado !== 'Abierta') return;
      state.pendingDirty = true;
      $('pos-table-sync-status').textContent = 'Cambios pendientes…';
      if (state.syncTimer) clearTimeout(state.syncTimer);
      state.syncTimer = setTimeout(() => { flushPendingSync().catch(() => { }); }, 450);
    },
    afterRenderCart: (pendingSub, pendingCount) => {
      const acc = state.activeAccount;
      if (!acc) {
        $('pos-table-sent-section')?.classList.remove('has-no-pending');
        return;
      }
      const sentTotal = Number(acc.totalEnviadoActivo || 0);
      const tableQuote = acc.mesaId ? paymentQuote(null, true) : null;
      const grandSubtotal = tableQuote ? tableQuote.subtotal : Math.round((sentTotal + pendingSub) * 100) / 100;
      const calc = tableQuote || (!acc.ventaId && bridge.computeDiscountFor
        ? bridge.computeDiscountFor(grandSubtotal)
        : { subtotal: grandSubtotal, descuento: 0, total: grandSubtotal, esCortesia: false });
      $('order-subtotal').textContent = money(grandSubtotal);
      $('order-discount').textContent = calc.descuento > 0 ? '-' + money(calc.descuento) : money(0);
      $('order-total-label').textContent = acc.ventaId ? 'Total pagado:' : (calc.esCortesia ? 'Cortesía (Total):' : 'Total a pagar:');
      $('cart-empty').hidden = pendingCount > 0 || (acc.envios || []).length > 0;
      $('order-total').textContent = money(acc.ventaId ? acc.totalPagado : calc.total);
      $('mobile-order-total').textContent = money(acc.ventaId ? acc.totalPagado : calc.total);
      bridge.renderDiscountBanner?.(grandSubtotal);
      const sentCount = (acc.items || []).filter(i => i.estado === 'Enviado').reduce((s, i) => s + Number(i.cantidad || 0), 0);
      $('mobile-order-count').textContent = (sentCount + pendingCount).toLocaleString('es-GT');
      const seq = $('order-seq-num');
      if (seq) seq.textContent = acc.mesaId ? `Mesa ${acc.mesaCodigo} · #${acc.numero}` : `${takeoutLabel()} · #${acc.numero}`;

      const hasSentOrPaid = (acc.envios || []).length > 0 || acc.estado === 'Pagada';
      const emptyBox = $('cart-empty');
      if (emptyBox && hasSentOrPaid && pendingCount === 0) {
        emptyBox.hidden = true;
      }
      $('pos-table-sent-section')?.classList.toggle('has-no-pending', pendingCount === 0);

      const isOpen = acc.estado === 'Abierta';
      const sendBtn = $('pos-table-send-btn');
      sendBtn.hidden = true;
      sendBtn.disabled = true;

      const payBtn = $('open-pay-modal');
      const paySpan = payBtn?.querySelector('span');
      if (paySpan) paySpan.textContent = calc.esCortesia && isOpen ? 'Registrar Cortesía' : 'Pagar Venta';
      payBtn.disabled = !canChargeAccount();
      if (paySpan && state.pendingChargeData?.cuentaId === acc.id) paySpan.textContent = 'Confirmar cobro pendiente';
      payBtn.title = isOpen
        ? (calc.esCortesia ? 'Registrar cortesía (100% descuento)' : 'Cobrar la cuenta y enviar comanda a cocina')
        : 'Esta cuenta ya fue cobrada.';
      syncOrderModeUi();
    },
    getSubtotal: subtotalPorCobrar,
    getPayableTotal: totalPorCobrar,
    canCharge: canChargeAccount,
    hasPendingCharge: () => Boolean(state.pendingChargeOpId),
    getPendingCharge: () => state.pendingChargeData,
    preparePayModal: () => {
      if (!validateBeforeConfirm('venta')) return null;
      const acc = state.activeAccount;
      const recovered = acc && state.pendingChargeData?.cuentaId === acc.id && state.pendingChargeData.cotizacion;
      if (recovered) return { ...recovered, cliente: acc.cliente || '', nit: acc.nit || 'CF' };
      if (!acc || acc.estado !== 'Abierta') return null;
      if (!canChargeAccount()) return null;
      const quote = paymentQuote();
      if (quote) return { subtotal: quote.subtotal, total: quote.total, lines: quote.lines, cliente: acc.cliente || '', nit: acc.nit || 'CF' };
      const lines = (acc.items || []).filter(i => i.estado === 'Enviado').concat(bridge.getCart().map(line => ({
        productoNombre: (ctx().productos || []).find(p => p.id === line.productoId)?.nombre || line.productoId,
        cantidad: line.cantidad,
        subtotal: line.cantidad * line.precioUnitario
      })));
      if (lines.length === 0) return null;
      return { subtotal: subtotalPorCobrar(), total: totalPorCobrar(), lines, cliente: acc.cliente || '', nit: acc.nit || 'CF' };
    },
    submitCharge: async payData => {
      if (!validateBeforeConfirm('venta')) return false;
      if (bridge.getCart().length > 0) await ensurePendingSynced();
      const acc = state.activeAccount;
      if (!acc || !canChargeAccount()) return false;
      const opId = state.pendingChargeOpId || (state.pendingChargeOpId = newOpId());
      if (state.pendingChargeData && state.pendingChargeData.cuentaId !== acc.id)
        throw new Error('Hay un cobro pendiente de otra cuenta. Recupera esa cuenta antes de iniciar otro cobro.');
      const charge = state.pendingChargeData || (state.pendingChargeData = { ...payData, cuentaId: acc.id,
        items: acc.mesaId ? (state.chargeSelection ?? null) : null,
        versionEsperada: acc.version, cotizacion: acc.mesaId ? paymentQuote() : {
          ...(bridge.computeDiscountFor?.(subtotalPorCobrar()) || { subtotal: subtotalPorCobrar(), total: totalPorCobrar() }),
          lines: (acc.items || []).filter(i => ['Pendiente', 'Enviado'].includes(i.estado))
        } });
      if (payData.motivoIncidencia) charge.motivoIncidencia = payData.motivoIncidencia;
      persistPendingCharge();
      const res = await api(`/pos/mesas/cuentas/${encodeURIComponent(acc.id)}/cobrar`, {
        method: 'POST',
        signal: AbortSignal.timeout(45_000),
        body: JSON.stringify({
          versionEsperada: charge.versionEsperada ?? acc.version,
          formaPago: charge.formaPago,
          tipoTarjeta: charge.tipoTarjeta,
          recibido: charge.recibido,
          cliente: charge.cliente,
          nit: charge.nit,
          nota: charge.nota,
          comprobanteSolicitado: charge.comprobanteSolicitado,
          operacionId: opId,
          descuentoToken: charge.descuentoToken || null,
          items: charge.items ?? null,
          motivoIncidencia: charge.motivoIncidencia || null
        })
      }).catch(error => {
        if (error.name === 'TimeoutError') {
          error.message = 'El servidor tardó demasiado en confirmar. Conservé el mismo identificador de operación; vuelve a intentar este cobro para comprobar el resultado sin duplicarlo.';
        }
        if (error.code === 'CONFIRMACION_FISICA_REQUERIDA' || (error.status >= 400 && error.status < 500 && error.status !== 408 && error.status !== 429)) {
          clearPendingCharge();
        }
        throw error;
      });
      if (!res.data?.venta || !Array.isArray(res.data.venta.items)) {
        throw new Error('El servidor no devolvió la confirmación del cobro. Conservé la operación para verificarla de forma segura.');
      }
      clearPendingCharge();
      const chargeResult = res.data;
      const saleTicket = {
        ...chargeResult.venta,
        repetida: Boolean(chargeResult.repetida || chargeResult.venta.repetida),
        datosFel: res.datosFel,
        mesaLabel: acc.mesaId ? `${acc.mesaCodigo} · ${acc.mesaNombre}` : null,
        modalidadLabel: acc.mesaId ? null : acc.origenPedido === 'PedidosYa' ? 'PedidosYa' : 'Pedido para llevar'
      };

      if (chargeResult.mesaLiberada) {
        leaveTableMode(true);
        state.resetAfterTicket = true;
        resetOrderModeForNextOrder();
        bridge.toast(acc.mesaId
          ? `Cuenta #${acc.numero} cobrada y Mesa ${acc.mesaCodigo} liberada.`
          : `Pedido para llevar #${acc.numero} cobrado.`);
      } else {
        activateAccount(chargeResult.cuenta);
        bridge.toast(chargeResult.cuenta.estado === 'Abierta' ? 'Cobro registrado. Queda saldo pendiente en la mesa.' : chargeResult.venta.esCortesia
          ? `Cortesía registrada en Cuenta #${acc.numero}. La mesa permanece ocupada hasta Finalizar atención.`
          : `Cuenta #${acc.numero} pagada. Comanda enviada a cocina.`);
      }

      bridge.showTableTicket(saleTicket, res.comandaImpresion || null, res.comandasSimulacion || []);
      // A successful charge and ticket must not wait for secondary refreshes.
      void bridge.refreshContext().catch(() => { });
      void refreshPanel(true).catch(() => bridge.toast('Cuenta cobrada; no se pudo actualizar el panel de mesas.'));
      return true;
    }
  };

  // Recuperar la cuenta o el borrador sin interrumpir la selección de productos.
  syncOrderModeUi();
  bridge.renderCart();

  if (ctx().aperturaId) {
    refreshPanel(true).then(async () => {
      const urlAccountId = new URLSearchParams(location.search).get('cuentaId');
      let savedAccountId = state.pendingChargeData?.cuentaId || urlAccountId;
      if (!savedAccountId) { try { savedAccountId = sessionStorage.getItem(storageKey()); } catch { } }

      if (savedAccountId) {
        try {
          let res;
          if (state.pendingChargeData?.cuentaId === savedAccountId && state.pendingChargeOpId) {
            try {
              res = await api(`/pos/mesas/cuentas/${encodeURIComponent(savedAccountId)}/cobro-pendiente/${encodeURIComponent(state.pendingChargeOpId)}`);
            } catch (err) { if (err.status !== 404) throw err; }
          }
          res ||= await api(`/pos/mesas/cuentas/${encodeURIComponent(savedAccountId)}`);
          if (state.pendingChargeData?.cuentaId === savedAccountId || res.data?.mesaOcupada || (res.data && !res.data.mesaId && res.data.estado === 'Abierta')) {
            activateAccount(res.data);
            return;
          }
          try { sessionStorage.removeItem(storageKey()); } catch { }
        } catch {
          if (state.pendingChargeData) bridge.toast('Hay un cobro pendiente. Recarga la página cuando se restablezca la conexión para confirmarlo.');
          try { sessionStorage.removeItem(storageKey()); } catch { }
        }
      }

      try {
        state.orderOrigin = sessionStorage.getItem(originStorageKey()) === 'PedidosYa' ? 'PedidosYa' : 'Restaurante';
      } catch { }
      if (!state.tablesEnabled) {
        state.orderMode = 'llevar';
        syncOrderModeUi();
        bridge.renderCart();
        return;
      }

      let savedMode = null;
      try { savedMode = sessionStorage.getItem(modeStorageKey()); } catch { }
      if (savedMode === 'llevar') {
        state.orderMode = 'llevar';
        persistOrderMode('llevar');
        syncOrderModeUi();
        bridge.renderCart();
        return;
      }

      // Una orden sin modalidad conserva sus productos hasta que se confirme.
      state.orderMode = null;
      syncOrderModeUi();
      bridge.renderCart();
    });
    setInterval(() => refreshPanel(true), 5000);
  }
})();
