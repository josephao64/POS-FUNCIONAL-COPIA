(() => {
  const $ = id => document.getElementById(id);
  const initial = JSON.parse($('mesas-initial-data').textContent);
  const token = document.querySelector('#mesas-antiforgery input')?.value || '';

  const CREATE_ZONE_VALUE = '__new_zone__';

  const state = {
    sucursalId: initial.sucursalId,
    esSuperadmin: Boolean(initial.esSuperadmin),
    sucursales: initial.sucursales || [],
    panel: initial.panel,
    activeTab: 'distribucion',
    selectedZoneFilter: 'all',
    selectedTableIds: new Set(),
    // Editor state
    editorZoneId: null,
    editorPositions: [],
    editorBaseVersion: 0,
    editorPublishedVersion: 0,
    editorRefW: 1200,
    editorRefH: 760,
    editorSelectedId: null,
    editorTraySelected: new Set(),
    editorDirty: false,
    editorPreview: false,
    snapToGrid: true,
    historyLoaded: false,
    toastTimer: null
  };

  const newOpId = () => (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function' ? crypto.randomUUID() : `op-${Date.now()}-${Math.random().toString(36).slice(2)}`);
  const esc = s => String(s ?? '').replace(/[&<>"']/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[m]));
  const money = n => `Q ${Number(n || 0).toFixed(2)}`;
  const qs = () => `?sucursalId=${encodeURIComponent(state.sucursalId)}`;

  function showToast(message, type = 'ok') {
    const el = $('mesas-toast');
    if (!el || !message) return;
    el.hidden = false;
    el.className = `mesas-toast is-${type}`;
    el.textContent = message;
    if (state.toastTimer) clearTimeout(state.toastTimer);
    state.toastTimer = setTimeout(() => { el.hidden = true; }, 3800);
  }

  function showFeedback(message, type = 'ok') {
    const el = $('mesas-feedback');
    if (!message) { if (el) el.hidden = true; return; }
    if (el) {
      el.hidden = false;
      el.className = `mesas-alert ${type}`;
      el.textContent = message;
    }
    showToast(message, type);
  }

  function showModalError(id, message) {
    const el = $(id);
    if (!el) return;
    if (!message) { el.hidden = true; el.textContent = ''; return; }
    el.hidden = false;
    el.textContent = message;
  }

  async function api(url, options = {}) {
    const headers = { ...(options.headers || {}) };
    if (options.method && options.method !== 'GET') {
      headers['RequestVerificationToken'] = token;
      if (options.body && !headers['Content-Type']) headers['Content-Type'] = 'application/json';
    }
    const res = await fetch(url, { ...options, headers, cache: 'no-store' });
    if (res.redirected) throw new Error('La sesión expiró. Recarga la página para volver a ingresar.');
    const json = await res.json().catch(() => ({}));
    if (!res.ok) {
      const err = new Error(json.message || 'No se pudo completar la operación.');
      err.code = json.code;
      err.versionActual = json.versionActual;
      throw err;
    }
    return json;
  }

  function openModal(id) {
    const dlg = $(id);
    if (!dlg) return;
    dlg.hidden = false;
    requestAnimationFrame(() => dlg.querySelector('input:not([type=hidden]):not([hidden]), select:not([hidden])')?.focus());
  }

  function closeModal(id) {
    const dlg = $(id);
    if (dlg) dlg.hidden = true;
  }

  document.querySelectorAll('[data-close-modal]').forEach(btn =>
    btn.addEventListener('click', () => closeModal(btn.dataset.closeModal)));

  document.querySelectorAll('.mesas-modal-backdrop').forEach(backdrop => {
    backdrop.addEventListener('click', e => {
      if (e.target === backdrop) backdrop.hidden = true;
    });
  });

  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    const openBackdrop = [...document.querySelectorAll('.mesas-modal-backdrop')].reverse().find(b => !b.hidden);
    if (openBackdrop) {
      e.preventDefault();
      openBackdrop.hidden = true;
    }
  });

  window.addEventListener('beforeunload', e => {
    if (!state.editorDirty) return;
    e.preventDefault();
    e.returnValue = '';
  });

  async function reloadPanel() {
    const res = await api(`/mesas/api/panel${qs()}`);
    state.panel = res.data;
    state.selectedTableIds.clear();
    renderAll();
  }

  // ── Generador gráfico de sillas alrededor de cada mesa ───────────────────────

  function renderChairsHtml(forma, capacidad) {
    const count = Math.max(0, Math.min(12, Number(capacidad || 4)));
    if (count <= 0) return '';
    const chairs = [];
    if (forma === 'Redonda') {
      for (let i = 0; i < count; i++) {
        const angle = (i / count) * Math.PI * 2 - Math.PI / 2;
        const left = 50 + Math.cos(angle) * 48;
        const top = 50 + Math.sin(angle) * 48;
        chairs.push(`<span class="mesas-chair" style="left:${left.toFixed(1)}%;top:${top.toFixed(1)}%;"></span>`);
      }
      return chairs.join('');
    }
    // Cuadrada o Rectangular: distribuir sillas arriba, abajo, izquierda y derecha
    const topCount = forma === 'Rectangular' ? Math.ceil(count / 2) : Math.ceil(count / 4);
    const bottomCount = forma === 'Rectangular' ? Math.floor(count / 2) : Math.ceil((count - topCount) / 3);
    const remaining = Math.max(0, count - topCount - bottomCount);
    const leftCount = Math.ceil(remaining / 2);
    const rightCount = Math.max(0, remaining - leftCount);

    for (let i = 0; i < topCount; i++) {
      const pct = ((i + 1) / (topCount + 1)) * 100;
      chairs.push(`<span class="mesas-chair" style="left:${pct.toFixed(1)}%;top:4px;"></span>`);
    }
    for (let i = 0; i < bottomCount; i++) {
      const pct = ((i + 1) / (bottomCount + 1)) * 100;
      chairs.push(`<span class="mesas-chair" style="left:${pct.toFixed(1)}%;top:calc(100% - 4px);"></span>`);
    }
    for (let i = 0; i < leftCount; i++) {
      const pct = ((i + 1) / (leftCount + 1)) * 100;
      chairs.push(`<span class="mesas-chair" style="left:4px;top:${pct.toFixed(1)}%;"></span>`);
    }
    for (let i = 0; i < rightCount; i++) {
      const pct = ((i + 1) / (rightCount + 1)) * 100;
      chairs.push(`<span class="mesas-chair" style="left:calc(100% - 4px);top:${pct.toFixed(1)}%;"></span>`);
    }
    return chairs.join('');
  }

  function suggestNextTable() {
    const existing = new Set(state.panel.mesas.map(m => m.codigo.toUpperCase()));
    for (let n = 1; n <= 999; n++) {
      const code = `M${String(n).padStart(2, '0')}`;
      if (!existing.has(code)) return { code, name: `Mesa ${n}`, num: n };
    }
    return { code: `M${state.panel.mesas.length + 1}`, name: `Mesa ${state.panel.mesas.length + 1}`, num: state.panel.mesas.length + 1 };
  }

  // ── Encabezado, KPIs, zonas y tabla ──────────────────────────────────────────

  function renderBranchSelector() {
    const wrap = $('mesas-branch-wrap');
    const sel = $('mesas-branch-select');
    if (state.esSuperadmin && state.sucursales.length > 1) {
      wrap.hidden = false;
      sel.innerHTML = state.sucursales.map(b =>
        `<option value="${esc(b.id)}" ${b.id === state.sucursalId ? 'selected' : ''}>${esc(b.nombre)}</option>`
      ).join('');
    } else {
      wrap.hidden = true;
    }
  }

  function renderHeaderAndKpis() {
    const p = state.panel;
    $('kpi-total').textContent = String(p.totalMesas);
    $('kpi-activas').textContent = String(p.mesasActivas);
    $('kpi-libres').textContent = String(p.mesasLibres);
    $('kpi-ocupadas').textContent = String(p.mesasOcupadas);
    const pill = $('mesas-module-status-pill');
    pill.textContent = p.configuracion.habilitado ? '● Mesas activas en POS' : '○ Módulo deshabilitado (clic para activar)';
    pill.className = `mesas-badge ${p.configuracion.habilitado ? 'free' : 'inactive'} mesas-status-toggle`;
  }

  $('mesas-module-status-pill').addEventListener('click', async () => {
    const current = Boolean(state.panel.configuracion.habilitado);
    try {
      await api(`/mesas/api/configuracion${qs()}`, {
        method: 'POST',
        body: JSON.stringify({
          habilitado: !current,
          vistaPosDefault: state.panel.configuracion.vistaPosDefault || 'Plano',
          zonaInicialId: state.panel.configuracion.zonaInicialId || null
        })
      });
      await reloadPanel();
      showFeedback(!current ? 'Módulo de mesas habilitado en el POS para esta sucursal.' : 'Módulo de mesas deshabilitado en el POS.', 'ok');
    } catch (err) {
      showFeedback(err.message, 'error');
    }
  });

  function renderZonesStrip() {
    const p = state.panel;
    const strip = $('zones-strip');
    const chips = [
      `<button type="button" class="mesas-zone-pill ${state.selectedZoneFilter === 'all' ? 'active' : ''}" data-zone-filter="all">Todas (${p.totalMesas})</button>`
    ];
    for (const z of p.zonas) {
      const cls = `mesas-zone-pill ${state.selectedZoneFilter === z.id ? 'active' : ''} ${z.activa ? '' : 'inactive'}`;
      chips.push(`<div class="${cls}" data-zone-filter="${esc(z.id)}">
        <span>${esc(z.nombre)} (${z.mesasActivas}${z.mesasOcupadas ? ` · ${z.mesasOcupadas} oc.` : ''})</span>
        <button type="button" class="pill-edit" data-edit-zone="${esc(z.id)}" title="Editar zona">✎</button>
      </div>`);
    }
    strip.innerHTML = chips.join('');
  }

  function renderCatalogTable() {
    const statusFilter = $('filter-status').value;
    const search = ($('filter-search').value || '').trim().toLowerCase();
    const list = state.panel.mesas.filter(m => {
      if (state.selectedZoneFilter !== 'all' && m.zonaId !== state.selectedZoneFilter) return false;
      if (statusFilter === 'activas' && !m.activa) return false;
      if (statusFilter === 'inactivas' && m.activa) return false;
      if (search && !m.codigo.toLowerCase().includes(search) && !m.nombre.toLowerCase().includes(search)) return false;
      return true;
    });

    const tbody = $('tables-tbody');
    if (list.length === 0) {
      tbody.innerHTML = `<tr><td colspan="9" style="text-align:center;color:#64748b;padding:1.5rem;">No hay mesas con estos filtros. Usa <strong>+ Nueva mesa</strong> o <strong>+ Crear varias</strong> para comenzar.</td></tr>`;
    } else {
      tbody.innerHTML = list.map(m => {
        const badge = !m.activa
          ? '<span class="mesas-badge inactive">Inactiva</span>'
          : m.ocupada
            ? (m.cuentaActivaEstado === 'Pagada'
              ? '<span class="mesas-badge paid-pending">Pagada · Por finalizar</span>'
              : '<span class="mesas-badge occupied">Ocupada</span>')
            : '<span class="mesas-badge free">Libre</span>';
        const accCell = m.ocupada && m.cuentaActivaId
          ? `<button type="button" class="pos-mini-btn" data-inspect-account="${esc(m.cuentaActivaId)}">Cuenta #${m.cuentaActivaNumero} · ${money(m.totalActivo)}</button>`
          : '<span style="color:#94a3b8;">—</span>';
        const toggleLabel = m.activa ? 'Desactivar' : 'Reactivar';
        const toggleDisabled = m.activa && m.ocupada ? 'disabled title="Mesa ocupada"' : '';
        return `<tr>
          <td><input type="checkbox" class="table-row-check" value="${esc(m.id)}" ${state.selectedTableIds.has(m.id) ? 'checked' : ''} /></td>
          <td><strong>${esc(m.codigo)}</strong></td>
          <td>${esc(m.nombre)}</td>
          <td>${esc(m.zonaNombre)}</td>
          <td>${m.capacidad ?? '—'}</td>
          <td>${esc(m.forma)}</td>
          <td>${badge}</td>
          <td>${accCell}</td>
          <td style="white-space:nowrap;">
            <button type="button" class="pos-mini-btn" data-edit-table="${esc(m.id)}">Editar</button>
            <button type="button" class="pos-mini-btn ${m.activa ? 'danger' : ''}" data-toggle-table="${esc(m.id)}" data-target-active="${!m.activa}" ${toggleDisabled}>${toggleLabel}</button>
          </td>
        </tr>`;
      }).join('');
    }
    updateBulkUi();
  }

  function updateBulkUi() {
    const count = state.selectedTableIds.size;
    $('bulk-actions-wrap').hidden = count === 0;
    $('bulk-selected-count').textContent = `${count} seleccionada(s)`;
  }

  function populateZoneSelects() {
    const activeZones = state.panel.zonas.filter(z => z.activa);
    const options = activeZones.map(z => `<option value="${esc(z.id)}">${esc(z.nombre)}</option>`).join('');
    const withNewOption = `${options}<option value="${CREATE_ZONE_VALUE}">＋ Crear nueva zona…</option>`;
    $('table-zona').innerHTML = withNewOption;
    $('batch-zona').innerHTML = withNewOption;
    $('editor-zone-select').innerHTML = options || '<option value="">Sin zonas activas</option>';

    const cfgZona = $('cfg-zona-inicial');
    cfgZona.innerHTML = `<option value="">Primera zona activa</option>${options}`;
    cfgZona.value = state.panel.configuracion.zonaInicialId || '';
    $('cfg-habilitado').checked = Boolean(state.panel.configuracion.habilitado);
    $('cfg-vista-default').value = state.panel.configuracion.vistaPosDefault || 'Plano';

    if (!state.editorZoneId || !activeZones.some(z => z.id === state.editorZoneId)) {
      state.editorZoneId = activeZones[0]?.id || null;
      loadEditorZone(state.editorZoneId);
    } else {
      $('editor-zone-select').value = state.editorZoneId;
      if (!state.editorDirty) loadEditorZone(state.editorZoneId);
      else renderEditor();
    }
  }

  function syncInlineZoneInput(selectId, wrapId, inputId) {
    const isNew = $(selectId).value === CREATE_ZONE_VALUE;
    $(wrapId).hidden = !isNew;
    $(inputId).required = isNew;
    if (isNew && !$(inputId).value.trim()) {
      $(inputId).value = state.panel.zonas.length === 0 ? 'Salón' : '';
    }
  }

  $('table-zona').addEventListener('change', () => syncInlineZoneInput('table-zona', 'table-new-zone-wrap', 'table-new-zone-name'));
  $('batch-zona').addEventListener('change', () => syncInlineZoneInput('batch-zona', 'batch-new-zone-wrap', 'batch-new-zone-name'));

  // ── Editor visual interactivo de plano ───────────────────────────────────────

  function loadEditorZone(zoneId) {
    state.editorZoneId = zoneId;
    state.editorSelectedId = null;
    state.editorTraySelected.clear();
    state.editorDirty = false;
    state.editorPreview = false;
    $('btn-toggle-preview').textContent = 'Vista previa POS';

    if (!zoneId) {
      state.editorPositions = [];
      state.editorBaseVersion = 0;
      state.editorPublishedVersion = 0;
      renderEditor();
      return;
    }

    const published = state.panel.distribucionesPublicadas.find(d => d.zonaId === zoneId);
    const draft = state.panel.distribucionesBorrador.find(d => d.zonaId === zoneId);
    const source = draft || published;

    state.editorPublishedVersion = published?.version || 0;
    state.editorBaseVersion = Math.max(draft?.version || 0, published?.version || 0);
    state.editorRefW = source?.anchoRef || 1200;
    state.editorRefH = source?.altoRef || 760;

    const activeIds = new Set(state.panel.mesas.filter(m => m.zonaId === zoneId && m.activa).map(m => m.id));
    state.editorPositions = (source?.posiciones || [])
      .filter(p => activeIds.has(p.mesaId))
      .map(p => ({ ...p }));

    $('canvas-ref-w').value = String(state.editorRefW);
    $('canvas-ref-h').value = String(state.editorRefH);
    renderEditor();
  }

  function effDims(p) {
    return (p.rotacion === 90 || p.rotacion === 270) ? { w: p.alto, h: p.ancho } : { w: p.ancho, h: p.alto };
  }

  function snapVal(v) {
    return state.snapToGrid ? Math.round(v / 10) * 10 : Math.round(v);
  }

  function detectOverlaps() {
    const overlapping = new Set();
    const pairs = [];
    const byId = new Map(state.panel.mesas.map(m => [m.id, m]));
    for (let i = 0; i < state.editorPositions.length; i++) {
      const a = state.editorPositions[i];
      const da = effDims(a);
      for (let j = i + 1; j < state.editorPositions.length; j++) {
        const b = state.editorPositions[j];
        const db = effDims(b);
        if (a.x < b.x + db.w && a.x + da.w > b.x && a.y < b.y + db.h && a.y + da.h > b.y) {
          overlapping.add(a.mesaId);
          overlapping.add(b.mesaId);
          pairs.push(`${byId.get(a.mesaId)?.codigo || '?'} y ${byId.get(b.mesaId)?.codigo || '?'}`);
        }
      }
    }
    return { overlapping, pairs };
  }

  function updateOverlapVisuals() {
    const { overlapping, pairs } = detectOverlaps();
    const overlapEl = $('editor-overlap-alert');
    if (pairs.length > 0) {
      overlapEl.hidden = false;
      overlapEl.textContent = `Superposición detectada entre: ${pairs.slice(0, 4).join(', ')}. Separa las mesas antes de guardar.`;
    } else {
      overlapEl.hidden = true;
    }
    $('editor-canvas').querySelectorAll('[data-node-id]').forEach(el => {
      el.classList.toggle('is-overlap', overlapping.has(el.dataset.nodeId));
    });
  }

  function renderEditor() {
    const zoneId = state.editorZoneId;
    const zoneTables = zoneId ? state.panel.mesas.filter(m => m.zonaId === zoneId && m.activa) : [];
    const tableMap = new Map(zoneTables.map(m => [m.id, m]));
    const placedIds = new Set(state.editorPositions.map(p => p.mesaId));
    const hasServerDraft = Boolean(zoneId && state.panel.distribucionesBorrador.some(d => d.zonaId === zoneId));

    $('editor-version-badge').textContent = state.editorPublishedVersion > 0
      ? `Publicado v${state.editorPublishedVersion}${hasServerDraft ? ' · Borrador' : ''}`
      : 'Sin publicar';
    $('editor-dirty-badge').hidden = !state.editorDirty && !hasServerDraft;
    $('editor-canvas-dims').textContent = `${state.editorRefW} × ${state.editorRefH}`;
    $('editor-tray-count').textContent = String(zoneTables.length);

    // Tray list (con soporte drag-and-drop directo al plano)
    const tray = $('editor-tray-list');
    if (zoneTables.length === 0) {
      tray.innerHTML = `<div class="mesas-panel-hint">Aún no hay mesas en esta zona. Usa <strong>+ Nueva mesa</strong> o <strong>+ Crear varias</strong>.</div>`;
    } else {
      tray.innerHTML = zoneTables.map(m => {
        const placed = placedIds.has(m.id);
        const sel = state.editorTraySelected.has(m.id);
        return `<div class="mesas-tray-item ${sel ? 'is-selected' : ''}" draggable="${!placed}" data-tray-mesa="${esc(m.id)}">
          <label class="mesas-tray-label">
            <input type="checkbox" class="tray-check" value="${esc(m.id)}" ${sel ? 'checked' : ''} />
            <span class="mesas-tray-name"><strong class="mesas-tray-code">${esc(m.codigo)}</strong><span class="mesas-tray-sep" aria-hidden="true">&nbsp;· </span><span class="mesas-tray-title">${esc(m.nombre)}</span></span>
          </label>
          ${placed
            ? `<button type="button" class="pos-mini-btn mesas-tray-btn" data-focus-node="${esc(m.id)}">Ver</button>`
            : `<button type="button" class="pos-mini-btn mesas-tray-btn" data-place-node="${esc(m.id)}">+ Ubicar</button>`}
        </div>`;
      }).join('');
    }

    // Canvas stage
    const stage = $('editor-canvas');
    stage.style.aspectRatio = `${state.editorRefW} / ${state.editorRefH}`;
    stage.classList.toggle('is-preview', state.editorPreview);

    const { overlapping, pairs } = detectOverlaps();
    const overlapEl = $('editor-overlap-alert');
    if (pairs.length > 0) {
      overlapEl.hidden = false;
      overlapEl.textContent = `Superposición detectada entre: ${pairs.slice(0, 4).join(', ')}. Separa las mesas antes de guardar.`;
    } else {
      overlapEl.hidden = true;
    }

    if (state.editorPositions.length === 0) {
      const hasZoneTables = zoneTables.length > 0;
      stage.innerHTML = `<div class="mesas-canvas-empty">
        <div class="mesas-canvas-empty-icon" aria-hidden="true">🪑</div>
        <strong>${hasZoneTables ? 'Tu plano está listo para acomodar mesas' : 'Crea tus primeras mesas para diseñar el plano'}</strong>
        <p>${hasZoneTables
          ? 'Arrastra mesas desde la izquierda, pulsa "+ Ubicar pendientes" o distribúyelas automáticamente en cuadrícula.'
          : 'Puedes crear una mesa individual o varias a la vez (ej. M01 a M08) y arrastrarlas libremente sobre este lienzo.'}</p>
        <div class="mesas-toolbar-group">
          ${hasZoneTables
            ? `<button type="button" class="primary-button" data-empty-place-all>Ubicar ${zoneTables.length} mesa(s) en cuadrícula</button>`
            : `<button type="button" class="primary-button" data-open-new-table>＋ Crear primera mesa</button>
               <button type="button" class="secondary-button" data-open-batch>＋ Crear varias mesas</button>`}
        </div>
      </div>`;
    } else {
      stage.innerHTML = state.editorPositions.map(p => {
        const m = tableMap.get(p.mesaId);
        if (!m) return '';
        const d = effDims(p);
        const leftPct = (p.x / state.editorRefW) * 100;
        const topPct = (p.y / state.editorRefH) * 100;
        const widthPct = (d.w / state.editorRefW) * 100;
        const heightPct = (d.h / state.editorRefH) * 100;
        const shapeCls = p.forma === 'Redonda' ? 'shape-redonda' : p.forma === 'Rectangular' ? 'shape-rectangular' : '';
        const occCls = m.ocupada ? (m.cuentaActivaEstado === 'Pagada' ? 'is-paid-pending' : 'is-occupied') : '';
        const selCls = !state.editorPreview && state.editorSelectedId === p.mesaId ? 'is-selected' : '';
        const ovCls = overlapping.has(p.mesaId) ? 'is-overlap' : '';
        const statusText = state.editorPreview
          ? (m.ocupada ? (m.cuentaActivaEstado === 'Pagada' ? 'Pagada' : money(m.totalActivo)) : 'Libre')
          : (m.capacidad ? `${m.capacidad} pers.` : '4 pers.');
        return `<div class="mesas-node ${shapeCls} ${occCls} ${selCls} ${ovCls}"
          data-node-id="${esc(p.mesaId)}"
          style="left:${leftPct}%;top:${topPct}%;width:${widthPct}%;height:${heightPct}%;">
          ${renderChairsHtml(p.forma, m.capacidad ?? 4)}
          <div class="mesas-node-surface">
            <span class="mesas-node-code">${esc(m.codigo)}</span>
            <span class="mesas-node-name">${esc(m.nombre)}</span>
            <span class="mesas-node-meta">${esc(statusText)}</span>
          </div>
          ${selCls ? '<span class="mesas-resize-handle" data-resize-handle="true" title="Arrastra para redimensionar">↘</span>' : ''}
        </div>`;
      }).join('');
    }

    renderInspector(tableMap);
  }

  function renderInspector(tableMap) {
    const pos = state.editorPositions.find(p => p.mesaId === state.editorSelectedId);
    if (!pos || state.editorPreview) {
      $('inspector-empty').hidden = false;
      $('inspector-controls').hidden = true;
      return;
    }
    const m = tableMap.get(pos.mesaId);
    $('inspector-empty').hidden = true;
    $('inspector-controls').hidden = false;
    $('insp-title').textContent = m ? `${m.codigo} · ${m.nombre}` : 'Mesa';
    $('insp-x').value = String(pos.x);
    $('insp-y').value = String(pos.y);
    $('insp-w').value = String(pos.ancho);
    $('insp-h').value = String(pos.alto);
    $('insp-forma').value = pos.forma;
    $('insp-rot').value = String(pos.rotacion);
    document.querySelectorAll('[data-quick-forma]').forEach(btn =>
      btn.classList.toggle('active', btn.dataset.quickForma === pos.forma));
  }

  function clampPosition(pos) {
    pos.ancho = Math.max(40, Math.min(600, Math.round(Number(pos.ancho) || 124)));
    pos.alto = Math.max(40, Math.min(600, Math.round(Number(pos.alto) || 104)));
    const d = effDims(pos);
    pos.x = Math.max(0, Math.min(state.editorRefW - d.w, Math.round(Number(pos.x) || 0)));
    pos.y = Math.max(0, Math.min(state.editorRefH - d.h, Math.round(Number(pos.y) || 0)));
  }

  function findFreeSlot(w, h) {
    const gap = 30;
    for (let y = 30; y + h <= state.editorRefH; y += h + gap) {
      for (let x = 30; x + w <= state.editorRefW; x += w + gap) {
        const collides = state.editorPositions.some(p => {
          const d = effDims(p);
          return x < p.x + d.w && x + w > p.x && y < p.y + d.h && y + h > p.y;
        });
        if (!collides) return { x: snapVal(x), y: snapVal(y) };
      }
    }
    return { x: 30, y: 30 };
  }

  function placeTableOnCanvas(mesa, dropX = null, dropY = null) {
    if (!mesa || state.editorPositions.some(p => p.mesaId === mesa.id)) return;
    const w = mesa.forma === 'Rectangular' ? 160 : 120;
    const h = mesa.forma === 'Redonda' ? 120 : 104;
    const slot = (dropX !== null && dropY !== null)
      ? { x: snapVal(dropX - w / 2), y: snapVal(dropY - h / 2) }
      : findFreeSlot(w, h);
    const pos = { mesaId: mesa.id, x: slot.x, y: slot.y, ancho: w, alto: h, rotacion: 0, forma: mesa.forma };
    clampPosition(pos);
    state.editorPositions.push(pos);
    state.editorSelectedId = mesa.id;
    state.editorDirty = true;
  }

  // ── Arrastre fluido 60fps + Redimensionado interactivo en el lienzo ──────────

  let interaction = null; // { mode: 'move' | 'resize', id, nodeEl, badgeEl, ... }

  $('editor-canvas').addEventListener('pointerdown', e => {
    // Botones dentro del estado vacío del lienzo
    if (e.target.closest('[data-open-new-table]')) { openNewTableModal(); return; }
    if (e.target.closest('[data-open-batch]')) { openBatchModal(); return; }
    if (e.target.closest('[data-empty-place-all]')) { placeAllUnplaced(); return; }

    if (state.editorPreview) {
      const nodePrev = e.target.closest('[data-node-id]');
      if (nodePrev) {
        const m = state.panel.mesas.find(x => x.id === nodePrev.dataset.nodeId);
        if (m?.ocupada && m.cuentaActivaId) openAccountDetail(m.cuentaActivaId);
      }
      return;
    }

    const node = e.target.closest('[data-node-id]');
    if (!node) {
      state.editorSelectedId = null;
      renderEditor();
      return;
    }

    const id = node.dataset.nodeId;
    const wasSelected = state.editorSelectedId === id;
    state.editorSelectedId = id;
    const pos = state.editorPositions.find(p => p.mesaId === id);
    if (!pos) return;

    if (!wasSelected) {
      renderEditor();
    }
    const liveNode = $('editor-canvas').querySelector(`[data-node-id="${CSS.escape(id)}"]`);
    if (!liveNode) return;

    const isResize = Boolean(e.target.closest('[data-resize-handle]'));
    const rect = $('editor-canvas').getBoundingClientRect();
    const badge = document.createElement('span');
    badge.className = 'mesas-drag-badge';
    badge.textContent = isResize ? `${pos.ancho} × ${pos.alto}` : `X: ${pos.x} · Y: ${pos.y}`;
    liveNode.appendChild(badge);
    liveNode.classList.add('is-dragging');

    interaction = {
      mode: isResize ? 'resize' : 'move',
      id,
      nodeEl: liveNode,
      badgeEl: badge,
      startClientX: e.clientX,
      startClientY: e.clientY,
      origX: pos.x,
      origY: pos.y,
      origW: pos.ancho,
      origH: pos.alto,
      scaleX: state.editorRefW / rect.width,
      scaleY: state.editorRefH / rect.height,
      moved: false
    };
    liveNode.setPointerCapture(e.pointerId);
  });

  $('editor-canvas').addEventListener('pointermove', e => {
    if (!interaction) return;
    const pos = state.editorPositions.find(p => p.mesaId === interaction.id);
    if (!pos) return;
    const dx = (e.clientX - interaction.startClientX) * interaction.scaleX;
    const dy = (e.clientY - interaction.startClientY) * interaction.scaleY;
    if (Math.abs(dx) > 2 || Math.abs(dy) > 2) interaction.moved = true;

    if (interaction.mode === 'move') {
      pos.x = snapVal(interaction.origX + dx);
      pos.y = snapVal(interaction.origY + dy);
      clampPosition(pos);
      interaction.nodeEl.style.left = `${(pos.x / state.editorRefW) * 100}%`;
      interaction.nodeEl.style.top = `${(pos.y / state.editorRefH) * 100}%`;
      interaction.badgeEl.textContent = `X: ${pos.x} · Y: ${pos.y}`;
      $('insp-x').value = String(pos.x);
      $('insp-y').value = String(pos.y);
    } else {
      const rotated = pos.rotacion === 90 || pos.rotacion === 270;
      pos.ancho = snapVal(interaction.origW + (rotated ? dy : dx));
      pos.alto = snapVal(interaction.origH + (rotated ? dx : dy));
      clampPosition(pos);
      const d = effDims(pos);
      interaction.nodeEl.style.width = `${(d.w / state.editorRefW) * 100}%`;
      interaction.nodeEl.style.height = `${(d.h / state.editorRefH) * 100}%`;
      interaction.badgeEl.textContent = `${pos.ancho} × ${pos.alto}`;
      $('insp-w').value = String(pos.ancho);
      $('insp-h').value = String(pos.alto);
    }
    state.editorDirty = true;
    $('editor-dirty-badge').hidden = false;
    updateOverlapVisuals();
  });

  const endInteraction = () => {
    if (!interaction) return;
    interaction.nodeEl.classList.remove('is-dragging');
    interaction.badgeEl?.remove();
    const didMove = interaction.moved;
    interaction = null;
    if (didMove) renderEditor();
  };
  $('editor-canvas').addEventListener('pointerup', endInteraction);
  $('editor-canvas').addEventListener('pointercancel', endInteraction);

  // Doble clic en una mesa del plano -> abrir modal de edición rápida
  $('editor-canvas').addEventListener('dblclick', e => {
    if (state.editorPreview) return;
    const node = e.target.closest('[data-node-id]');
    if (!node) return;
    openEditTableModal(node.dataset.nodeId);
  });

  // Arrastrar desde la bandeja lateral directamente sobre el lienzo
  let draggedTrayMesaId = null;
  $('editor-tray-list').addEventListener('dragstart', e => {
    const item = e.target.closest('[data-tray-mesa]');
    if (!item) return;
    draggedTrayMesaId = item.dataset.trayMesa;
    e.dataTransfer.setData('text/plain', draggedTrayMesaId);
    e.dataTransfer.effectAllowed = 'copyMove';
  });
  $('editor-tray-list').addEventListener('dragend', () => {
    draggedTrayMesaId = null;
    $('editor-canvas').classList.remove('is-drop-target');
  });

  $('editor-canvas').addEventListener('dragover', e => {
    if (!draggedTrayMesaId) return;
    e.preventDefault();
    $('editor-canvas').classList.add('is-drop-target');
  });
  $('editor-canvas').addEventListener('dragleave', () => {
    $('editor-canvas').classList.remove('is-drop-target');
  });
  $('editor-canvas').addEventListener('drop', e => {
    e.preventDefault();
    $('editor-canvas').classList.remove('is-drop-target');
    const mesaId = draggedTrayMesaId || e.dataTransfer.getData('text/plain');
    draggedTrayMesaId = null;
    if (!mesaId) return;
    const mesa = state.panel.mesas.find(m => m.id === mesaId);
    if (!mesa) return;
    const rect = $('editor-canvas').getBoundingClientRect();
    const dropX = ((e.clientX - rect.left) / rect.width) * state.editorRefW;
    const dropY = ((e.clientY - rect.top) / rect.height) * state.editorRefH;
    placeTableOnCanvas(mesa, dropX, dropY);
    renderEditor();
    showToast(`Mesa ${mesa.codigo} ubicada en el plano. Pulsa "Guardar y publicar plano" para confirmar.`, 'info');
  });

  // Teclado: flechas + rotar + borrar
  $('editor-canvas').addEventListener('keydown', e => {
    if (state.editorPreview || !state.editorSelectedId) return;
    const pos = state.editorPositions.find(p => p.mesaId === state.editorSelectedId);
    if (!pos) return;
    const step = e.shiftKey ? 10 : 1;
    let handled = true;
    if (e.key === 'ArrowLeft') pos.x -= step;
    else if (e.key === 'ArrowRight') pos.x += step;
    else if (e.key === 'ArrowUp') pos.y -= step;
    else if (e.key === 'ArrowDown') pos.y += step;
    else if (e.key === 'r' || e.key === 'R') pos.rotacion = (pos.rotacion + 90) % 360;
    else if (e.key === 'Delete' || e.key === 'Backspace') {
      state.editorPositions = state.editorPositions.filter(p => p.mesaId !== pos.mesaId);
      state.editorSelectedId = null;
    } else handled = false;

    if (!handled) return;
    e.preventDefault();
    if (state.editorSelectedId) clampPosition(pos);
    state.editorDirty = true;
    renderEditor();
  });

  $('editor-snap-grid').addEventListener('change', e => { state.snapToGrid = e.target.checked; });

  // Inspector bindings
  ['insp-x', 'insp-y', 'insp-w', 'insp-h', 'insp-forma', 'insp-rot'].forEach(id => {
    $(id).addEventListener('input', () => {
      const pos = state.editorPositions.find(p => p.mesaId === state.editorSelectedId);
      if (!pos) return;
      pos.x = Number($('insp-x').value);
      pos.y = Number($('insp-y').value);
      pos.ancho = Number($('insp-w').value);
      pos.alto = Number($('insp-h').value);
      pos.forma = $('insp-forma').value;
      pos.rotacion = Number($('insp-rot').value);
      clampPosition(pos);
      state.editorDirty = true;
      renderEditor();
    });
  });

  document.querySelectorAll('[data-quick-forma]').forEach(btn => {
    btn.addEventListener('click', () => {
      const pos = state.editorPositions.find(p => p.mesaId === state.editorSelectedId);
      if (!pos) return;
      pos.forma = btn.dataset.quickForma;
      if (pos.forma === 'Rectangular' && pos.ancho < 140) pos.ancho = 160;
      if (pos.forma === 'Redonda') pos.alto = pos.ancho;
      clampPosition(pos);
      state.editorDirty = true;
      renderEditor();
    });
  });

  $('insp-edit-meta-btn').addEventListener('click', () => {
    if (state.editorSelectedId) openEditTableModal(state.editorSelectedId);
  });

  $('insp-rotate-btn').addEventListener('click', () => {
    const pos = state.editorPositions.find(p => p.mesaId === state.editorSelectedId);
    if (!pos) return;
    pos.rotacion = (pos.rotacion + 90) % 360;
    clampPosition(pos);
    state.editorDirty = true;
    renderEditor();
  });

  $('insp-remove-btn').addEventListener('click', () => {
    if (!state.editorSelectedId) return;
    state.editorPositions = state.editorPositions.filter(p => p.mesaId !== state.editorSelectedId);
    state.editorSelectedId = null;
    state.editorDirty = true;
    renderEditor();
  });

  ['canvas-ref-w', 'canvas-ref-h'].forEach(id => {
    $(id).addEventListener('change', () => {
      state.editorRefW = Math.max(400, Math.min(4000, Number($('canvas-ref-w').value) || 1200));
      state.editorRefH = Math.max(300, Math.min(3000, Number($('canvas-ref-h').value) || 760));
      state.editorPositions.forEach(clampPosition);
      state.editorDirty = true;
      renderEditor();
    });
  });

  function placeAllUnplaced() {
    if (!state.editorZoneId) return;
    const placedIds = new Set(state.editorPositions.map(p => p.mesaId));
    const unplaced = state.panel.mesas.filter(m => m.zonaId === state.editorZoneId && m.activa && !placedIds.has(m.id));
    if (unplaced.length === 0) return showToast('Todas las mesas de esta zona ya están ubicadas en el plano.', 'info');
    unplaced.forEach(m => placeTableOnCanvas(m));
    renderEditor();
    showToast(`${unplaced.length} mesa(s) ubicada(s) en el plano.`, 'ok');
  }

  $('btn-place-all-unplaced').addEventListener('click', placeAllUnplaced);

  $('editor-tray-list').addEventListener('click', e => {
    const placeBtn = e.target.closest('[data-place-node]');
    if (placeBtn) {
      const mesa = state.panel.mesas.find(m => m.id === placeBtn.dataset.placeNode);
      if (!mesa) return;
      placeTableOnCanvas(mesa);
      renderEditor();
      return;
    }
    const focusBtn = e.target.closest('[data-focus-node]');
    if (focusBtn) {
      state.editorSelectedId = focusBtn.dataset.focusNode;
      renderEditor();
    }
  });

  $('editor-tray-list').addEventListener('change', e => {
    const cb = e.target.closest('.tray-check');
    if (!cb) return;
    if (cb.checked) state.editorTraySelected.add(cb.value);
    else state.editorTraySelected.delete(cb.value);
    renderEditor();
  });

  $('btn-tray-select-all').addEventListener('click', () => {
    const zoneTables = state.panel.mesas.filter(m => m.zonaId === state.editorZoneId && m.activa);
    zoneTables.forEach(m => state.editorTraySelected.add(m.id));
    renderEditor();
  });
  $('btn-tray-clear-sel').addEventListener('click', () => { state.editorTraySelected.clear(); renderEditor(); });

  $('btn-auto-grid').addEventListener('click', () => {
    if (!state.editorZoneId) return showFeedback('Crea al menos una mesa o zona antes de distribuir.', 'error');
    const zoneTables = state.panel.mesas.filter(m => m.zonaId === state.editorZoneId && m.activa);
    const targetIds = state.editorTraySelected.size > 0
      ? zoneTables.filter(m => state.editorTraySelected.has(m.id))
      : zoneTables;
    if (targetIds.length === 0) return showFeedback('No hay mesas activas en esta zona para distribuir.', 'error');
    $('grid-target-info').textContent = `Se acomodarán ${targetIds.length} mesa(s) en cuadrícula dentro del lienzo (${state.editorRefW}×${state.editorRefH}).`;
    openModal('modal-grid');
  });

  $('form-grid').addEventListener('submit', e => {
    e.preventDefault();
    const cols = Math.max(1, Number($('grid-cols').value) || 4);
    const gap = Math.max(8, Number($('grid-gap').value) || 36);
    const w = Math.max(40, Number($('grid-w').value) || 124);
    const h = Math.max(40, Number($('grid-h').value) || 104);
    const zoneTables = state.panel.mesas.filter(m => m.zonaId === state.editorZoneId && m.activa);
    const targets = state.editorTraySelected.size > 0
      ? zoneTables.filter(m => state.editorTraySelected.has(m.id))
      : zoneTables;
    const targetSet = new Set(targets.map(t => t.id));
    const untouched = state.editorPositions.filter(p => !targetSet.has(p.mesaId));
    const placed = [];
    for (let i = 0; i < targets.length; i++) {
      const m = targets[i];
      const col = i % cols;
      const row = Math.floor(i / cols);
      const mw = m.forma === 'Rectangular' ? Math.min(600, Math.round(w * 1.3)) : w;
      const pos = {
        mesaId: m.id,
        x: snapVal(36 + col * (Math.max(w, mw) + gap)),
        y: snapVal(36 + row * (h + gap)),
        ancho: mw,
        alto: h,
        rotacion: 0,
        forma: m.forma
      };
      clampPosition(pos);
      placed.push(pos);
    }
    state.editorPositions = [...untouched, ...placed];
    state.editorDirty = true;
    closeModal('modal-grid');
    renderEditor();
    showToast('Cuadrícula aplicada al borrador. Pulsa "Guardar y publicar plano" cuando estés listo.', 'info');
  });

  $('btn-toggle-preview').addEventListener('click', () => {
    state.editorPreview = !state.editorPreview;
    $('btn-toggle-preview').textContent = state.editorPreview ? 'Volver al editor' : 'Vista previa POS';
    renderEditor();
  });

  async function persistLayout(publish) {
    if (!state.editorZoneId) return showFeedback('No hay una zona seleccionada para guardar.', 'error');
    const { pairs } = detectOverlaps();
    if (pairs.length > 0) return showFeedback('Resuelve las superposiciones en el plano antes de guardar.', 'error');
    const url = publish ? `/mesas/api/distribucion/publicar${qs()}` : `/mesas/api/distribucion/borrador${qs()}`;
    const expectedVersion = publish ? state.editorPublishedVersion : state.editorBaseVersion;
    try {
      const res = await api(url, {
        method: 'POST',
        body: JSON.stringify({
          zonaId: state.editorZoneId,
          anchoRef: state.editorRefW,
          altoRef: state.editorRefH,
          versionEsperada: expectedVersion,
          posiciones: state.editorPositions
        })
      });
      state.editorDirty = false;
      await reloadPanel();
      loadEditorZone(state.editorZoneId);
      showFeedback(publish ? `Plano publicado correctamente (v${res.data.version}).` : `Borrador guardado (v${res.data.version}).`, 'ok');
    } catch (err) {
      showFeedback(err.message, 'error');
      if (err.code === 'CONFLICTO_VERSION') await reloadPanel();
    }
  }

  $('btn-save-draft').addEventListener('click', () => persistLayout(false));
  $('btn-publish-layout').addEventListener('click', () => persistLayout(true));
  $('btn-discard-draft').addEventListener('click', async () => {
    if (!state.editorZoneId) return;
    if (!confirm('¿Descartar los cambios no publicados y restaurar la versión publicada?')) return;
    try {
      await api(`/mesas/api/distribucion/descartar${qs()}&zonaId=${encodeURIComponent(state.editorZoneId)}`, { method: 'POST' });
      state.editorDirty = false;
      await reloadPanel();
      loadEditorZone(state.editorZoneId);
      showFeedback('Borrador descartado.', 'info');
    } catch (err) { showFeedback(err.message, 'error'); }
  });

  $('editor-zone-select').addEventListener('change', e => {
    if (state.editorDirty && !confirm('Tienes cambios sin guardar en esta zona. ¿Cambiar de zona sin guardar?')) {
      e.target.value = state.editorZoneId;
      return;
    }
    loadEditorZone(e.target.value);
  });

  // ── Modales de Zonas, Nueva Mesa (con vista previa gráfica) y Lote ───────────

  function openNewZoneModal() {
    showModalError('modal-zone-error', '');
    $('modal-zone-title').textContent = 'Nueva zona';
    $('zone-id').value = '';
    $('zone-nombre').value = state.panel.zonas.length === 0 ? 'Salón' : '';
    $('zone-orden').value = String(state.panel.zonas.length);
    $('zone-activa').checked = true;
    $('zone-activa-wrap').hidden = true;
    openModal('modal-zone');
  }

  function updateTableLivePreview() {
    const code = ($('table-codigo').value || '').trim().toUpperCase() || 'M01';
    const name = ($('table-nombre').value || '').trim() || 'Mesa 1';
    const cap = Number($('table-capacidad').value) || 4;
    const forma = $('table-forma').value || 'Cuadrada';
    const w = forma === 'Rectangular' ? 156 : 112;
    const h = forma === 'Redonda' ? 112 : 98;
    const shapeCls = forma === 'Redonda' ? 'shape-redonda' : forma === 'Rectangular' ? 'shape-rectangular' : '';
    $('table-live-preview').innerHTML = `<div class="mesas-node ${shapeCls}" style="width:${w}px;height:${h}px;">
      ${renderChairsHtml(forma, cap)}
      <div class="mesas-node-surface">
        <span class="mesas-node-code">${esc(code)}</span>
        <span class="mesas-node-name">${esc(name)}</span>
        <span class="mesas-node-meta">${cap} pers.</span>
      </div>
    </div>`;
  }

  function selectTableShape(forma) {
    $('table-forma').value = forma;
    $('table-shape-picker').querySelectorAll('[data-pick-forma]').forEach(btn =>
      btn.classList.toggle('is-selected', btn.dataset.pickForma === forma));
    updateTableLivePreview();
  }

  $('table-shape-picker').addEventListener('click', e => {
    const btn = e.target.closest('[data-pick-forma]');
    if (btn) selectTableShape(btn.dataset.pickForma);
  });
  ['table-codigo', 'table-nombre', 'table-capacidad'].forEach(id =>
    $(id).addEventListener('input', updateTableLivePreview));

  function openNewTableModal() {
    showModalError('modal-table-error', '');
    const suggested = suggestNextTable();
    $('modal-table-title').textContent = 'Nueva mesa';
    $('table-id').value = '';
    $('table-codigo').value = suggested.code;
    $('table-nombre').value = suggested.name;
    $('table-capacidad').value = '4';
    $('table-orden').value = String(state.panel.mesas.length + 1);
    $('table-auto-place-wrap').hidden = false;
    $('table-auto-place').checked = true;
    selectTableShape('Cuadrada');

    const activeZones = state.panel.zonas.filter(z => z.activa);
    if (activeZones.length === 0) {
      $('table-zona').value = CREATE_ZONE_VALUE;
      $('table-new-zone-name').value = 'Salón';
    } else {
      const preferred = state.editorZoneId && activeZones.some(z => z.id === state.editorZoneId)
        ? state.editorZoneId
        : (state.selectedZoneFilter !== 'all' && activeZones.some(z => z.id === state.selectedZoneFilter) ? state.selectedZoneFilter : activeZones[0].id);
      $('table-zona').value = preferred;
      $('table-new-zone-name').value = '';
    }
    syncInlineZoneInput('table-zona', 'table-new-zone-wrap', 'table-new-zone-name');
    updateTableLivePreview();
    openModal('modal-table');
  }

  function openEditTableModal(tableId) {
    const m = state.panel.mesas.find(x => x.id === tableId);
    if (!m) return;
    showModalError('modal-table-error', '');
    $('modal-table-title').textContent = `Editar mesa ${m.codigo}`;
    $('table-id').value = m.id;
    $('table-codigo').value = m.codigo;
    $('table-nombre').value = m.nombre;
    $('table-zona').value = m.zonaId;
    $('table-capacidad').value = m.capacidad ?? '';
    $('table-orden').value = String(m.orden);
    $('table-auto-place-wrap').hidden = true;
    syncInlineZoneInput('table-zona', 'table-new-zone-wrap', 'table-new-zone-name');
    selectTableShape(m.forma || 'Cuadrada');
    openModal('modal-table');
  }

  function selectBatchShape(forma) {
    $('batch-forma').value = forma;
    $('batch-shape-picker').querySelectorAll('[data-batch-forma]').forEach(btn =>
      btn.classList.toggle('is-selected', btn.dataset.batchForma === forma));
  }

  $('batch-shape-picker').addEventListener('click', e => {
    const btn = e.target.closest('[data-batch-forma]');
    if (btn) selectBatchShape(btn.dataset.batchForma);
  });

  function openBatchModal() {
    showModalError('modal-batch-error', '');
    const suggested = suggestNextTable();
    $('batch-inicio').value = String(suggested.num);
    const activeZones = state.panel.zonas.filter(z => z.activa);
    if (activeZones.length === 0) {
      $('batch-zona').value = CREATE_ZONE_VALUE;
      $('batch-new-zone-name').value = 'Salón';
    } else {
      const preferred = state.editorZoneId && activeZones.some(z => z.id === state.editorZoneId)
        ? state.editorZoneId
        : (state.selectedZoneFilter !== 'all' && activeZones.some(z => z.id === state.selectedZoneFilter) ? state.selectedZoneFilter : activeZones[0].id);
      $('batch-zona').value = preferred;
      $('batch-new-zone-name').value = '';
    }
    syncInlineZoneInput('batch-zona', 'batch-new-zone-wrap', 'batch-new-zone-name');
    selectBatchShape('Cuadrada');
    updateBatchPreview();
    openModal('modal-batch');
  }

  document.querySelectorAll('[data-open-new-zone]').forEach(b => b.addEventListener('click', openNewZoneModal));
  document.querySelectorAll('[data-open-new-table]').forEach(b => b.addEventListener('click', openNewTableModal));
  document.querySelectorAll('[data-open-batch]').forEach(b => b.addEventListener('click', openBatchModal));

  async function resolveOrCreateZone(selectId, newNameInputId) {
    const val = $(selectId).value;
    if (val && val !== CREATE_ZONE_VALUE) return val;
    const name = ($(newNameInputId).value || '').trim();
    if (!name) throw new Error('Ingresa el nombre de la zona (ej. Salón o Terraza).');
    const zRes = await api(`/mesas/api/zonas${qs()}`, {
      method: 'POST',
      body: JSON.stringify({ nombre: name, orden: state.panel.zonas.length, activa: true })
    });
    return zRes.data.id;
  }

  $('zones-strip').addEventListener('click', e => {
    const editBtn = e.target.closest('[data-edit-zone]');
    if (editBtn) {
      const z = state.panel.zonas.find(x => x.id === editBtn.dataset.editZone);
      if (!z) return;
      showModalError('modal-zone-error', '');
      $('modal-zone-title').textContent = `Editar zona · ${z.nombre}`;
      $('zone-id').value = z.id;
      $('zone-nombre').value = z.nombre;
      $('zone-orden').value = String(z.orden);
      $('zone-activa').checked = z.activa;
      $('zone-activa-wrap').hidden = false;
      openModal('modal-zone');
      return;
    }
    const filterEl = e.target.closest('[data-zone-filter]');
    if (filterEl) {
      state.selectedZoneFilter = filterEl.dataset.zoneFilter;
      renderZonesStrip();
      renderCatalogTable();
    }
  });

  $('form-zone').addEventListener('submit', async e => {
    e.preventDefault();
    showModalError('modal-zone-error', '');
    const id = $('zone-id').value;
    const payload = {
      nombre: $('zone-nombre').value.trim(),
      orden: Number($('zone-orden').value) || 0,
      activa: $('zone-activa').checked
    };
    const btn = $('zone-submit-btn');
    btn.disabled = true;
    try {
      let createdId = id;
      if (id) await api(`/mesas/api/zonas/${encodeURIComponent(id)}${qs()}`, { method: 'PUT', body: JSON.stringify(payload) });
      else {
        const created = await api(`/mesas/api/zonas${qs()}`, { method: 'POST', body: JSON.stringify(payload) });
        createdId = created.data?.id || '';
      }
      closeModal('modal-zone');
      if (createdId && !state.editorDirty) state.editorZoneId = createdId;
      await reloadPanel();
      showFeedback(id ? 'Zona actualizada.' : 'Zona creada correctamente.', 'ok');
    } catch (err) {
      showModalError('modal-zone-error', err.message);
    } finally {
      btn.disabled = false;
    }
  });

  $('tables-tbody').addEventListener('click', async e => {
    const editBtn = e.target.closest('[data-edit-table]');
    if (editBtn) { openEditTableModal(editBtn.dataset.editTable); return; }
    const toggleBtn = e.target.closest('[data-toggle-table]');
    if (toggleBtn) {
      const targetActive = toggleBtn.dataset.targetActive === 'true';
      try {
        await api(`/mesas/api/mesas/estado${qs()}`, {
          method: 'POST',
          body: JSON.stringify({ mesaIds: [toggleBtn.dataset.toggleTable], activa: targetActive })
        });
        await reloadPanel();
        showFeedback(targetActive ? 'Mesa reactivada.' : 'Mesa desactivada sin borrar historial.', 'ok');
      } catch (err) { showFeedback(err.message, 'error'); }
      return;
    }
    const inspectBtn = e.target.closest('[data-inspect-account]');
    if (inspectBtn) await openAccountDetail(inspectBtn.dataset.inspectAccount);
  });

  $('tables-tbody').addEventListener('change', e => {
    const cb = e.target.closest('.table-row-check');
    if (!cb) return;
    if (cb.checked) state.selectedTableIds.add(cb.value);
    else state.selectedTableIds.delete(cb.value);
    updateBulkUi();
  });

  $('select-all-tables').addEventListener('change', e => {
    document.querySelectorAll('.table-row-check').forEach(cb => {
      cb.checked = e.target.checked;
      if (cb.checked) state.selectedTableIds.add(cb.value);
      else state.selectedTableIds.delete(cb.value);
    });
    updateBulkUi();
  });

  async function runBulkState(activa) {
    const ids = [...state.selectedTableIds];
    if (ids.length === 0) return;
    try {
      const res = await api(`/mesas/api/mesas/estado${qs()}`, {
        method: 'POST',
        body: JSON.stringify({ mesaIds: ids, activa })
      });
      await reloadPanel();
      showFeedback(`${res.actualizadas} mesa(s) ${activa ? 'reactivada(s)' : 'desactivada(s)'}.`, 'ok');
    } catch (err) { showFeedback(err.message, 'error'); }
  }
  $('btn-bulk-deactivate').addEventListener('click', () => runBulkState(false));
  $('btn-bulk-reactivate').addEventListener('click', () => runBulkState(true));

  $('form-table').addEventListener('submit', async e => {
    e.preventDefault();
    showModalError('modal-table-error', '');
    const btn = $('table-submit-btn');
    btn.disabled = true;
    const id = $('table-id').value;
    const capVal = $('table-capacidad').value.trim();
    const autoPlace = !id && $('table-auto-place').checked;
    try {
      const zonaId = await resolveOrCreateZone('table-zona', 'table-new-zone-name');
      const payload = {
        zonaId,
        codigo: $('table-codigo').value.trim(),
        nombre: $('table-nombre').value.trim(),
        capacidad: capVal ? Number(capVal) : null,
        forma: $('table-forma').value,
        orden: Number($('table-orden').value) || 0
      };
      let savedMesa = null;
      if (id) {
        const res = await api(`/mesas/api/mesas/${encodeURIComponent(id)}${qs()}`, { method: 'PUT', body: JSON.stringify(payload) });
        savedMesa = res.data;
        // Sincronizar forma en el borrador del plano si está ubicada
        const existingPos = state.editorPositions.find(p => p.mesaId === id);
        if (existingPos) existingPos.forma = payload.forma;
      } else {
        const res = await api(`/mesas/api/mesas${qs()}`, { method: 'POST', body: JSON.stringify(payload) });
        savedMesa = res.data;
      }
      closeModal('modal-table');
      if (!state.editorDirty && zonaId) state.editorZoneId = zonaId;
      await reloadPanel();
      if (autoPlace && savedMesa && state.editorZoneId === zonaId) {
        placeTableOnCanvas(savedMesa);
        renderEditor();
        showFeedback(`Mesa ${savedMesa.codigo} creada y ubicada en el plano. Arrástrala y pulsa "Guardar y publicar plano".`, 'ok');
      } else {
        showFeedback(id ? 'Mesa actualizada correctamente.' : 'Mesa creada correctamente.', 'ok');
      }
    } catch (err) {
      showModalError('modal-table-error', err.message);
    } finally {
      btn.disabled = false;
    }
  });

  // Lote con vista previa de códigos
  function updateBatchPreview() {
    const qty = Math.max(0, Math.min(200, Number($('batch-cantidad').value) || 0));
    const start = Math.max(1, Number($('batch-inicio').value) || 1);
    const prefix = ($('batch-prefijo').value || '').trim().toUpperCase();
    const pad = Math.max(0, Math.min(6, Number($('batch-ceros').value) || 0));
    const existing = new Set(state.panel.mesas.map(m => m.codigo.toUpperCase()));
    const codes = [];
    const conflicts = [];
    for (let i = 0; i < qty; i++) {
      const n = start + i;
      const numStr = pad > 0 ? String(n).padStart(pad, '0') : String(n);
      const code = `${prefix}${numStr}`;
      codes.push(code);
      if (existing.has(code)) conflicts.push(code);
    }
    const sample = codes.slice(0, 12);
    const more = codes.length > 12 ? `<span>+${codes.length - 12} más (hasta ${esc(codes[codes.length - 1])})</span>` : '';
    $('batch-preview-summary').textContent = conflicts.length
      ? `⚠ Conflicto detectado con códigos ya existentes (${conflicts.slice(0, 5).join(', ')}):`
      : `Se crearán ${codes.length} mesa(s):`;
    $('batch-preview-chips').innerHTML = sample.map(c =>
      `<span style="${existing.has(c) ? 'border-color:#dc2626;color:#b91c1c;background:#fef2f2;' : ''}">${esc(c)}</span>`
    ).join('') + more;
  }

  ['batch-cantidad', 'batch-inicio', 'batch-prefijo', 'batch-ceros'].forEach(id =>
    $(id).addEventListener('input', updateBatchPreview));

  $('form-batch').addEventListener('submit', async e => {
    e.preventDefault();
    showModalError('modal-batch-error', '');
    const btn = $('batch-submit-btn');
    btn.disabled = true;
    const capVal = $('batch-capacidad').value.trim();
    const autoPlace = $('batch-auto-place').checked;
    try {
      const zonaId = await resolveOrCreateZone('batch-zona', 'batch-new-zone-name');
      const res = await api(`/mesas/api/mesas/lote${qs()}`, {
        method: 'POST',
        body: JSON.stringify({
          zonaId,
          prefijo: $('batch-prefijo').value.trim(),
          numeroInicial: Number($('batch-inicio').value) || 1,
          cantidad: Number($('batch-cantidad').value) || 1,
          cerosIzquierda: Number($('batch-ceros').value) || 0,
          capacidad: capVal ? Number(capVal) : null,
          forma: $('batch-forma').value,
          nombreBase: $('batch-nombre-base').value.trim() || 'Mesa',
          operacionId: newOpId()
        })
      });
      closeModal('modal-batch');
      if (!state.editorDirty) state.editorZoneId = zonaId;
      await reloadPanel();
      const createdList = res.data?.creadas || [];
      if (autoPlace && createdList.length > 0 && state.editorZoneId === zonaId) {
        createdList.forEach(m => placeTableOnCanvas(m));
        renderEditor();
        showFeedback(`Se crearon y ubicaron ${createdList.length} mesa(s) en el plano. Arrástralas y pulsa "Guardar y publicar plano".`, 'ok');
      } else {
        showFeedback(`Se crearon ${createdList.length} mesa(s) de manera atómica.`, 'ok');
      }
    } catch (err) {
      showModalError('modal-batch-error', err.message);
    } finally {
      btn.disabled = false;
    }
  });

  // ── Configuración e Historial ────────────────────────────────────────────────

  $('config-form').addEventListener('submit', async e => {
    e.preventDefault();
    try {
      await api(`/mesas/api/configuracion${qs()}`, {
        method: 'POST',
        body: JSON.stringify({
          habilitado: $('cfg-habilitado').checked,
          vistaPosDefault: $('cfg-vista-default').value,
          zonaInicialId: $('cfg-zona-inicial').value || null
        })
      });
      await reloadPanel();
      showFeedback('Configuración del módulo de mesas guardada.', 'ok');
    } catch (err) { showFeedback(err.message, 'error'); }
  });

  async function loadHistory() {
    const params = new URLSearchParams({ sucursalId: state.sucursalId });
    if ($('hist-desde').value) params.set('desde', $('hist-desde').value);
    if ($('hist-hasta').value) params.set('hasta', $('hist-hasta').value);
    if ($('hist-estado').value) params.set('estado', $('hist-estado').value);
    if ($('hist-buscar').value.trim()) params.set('buscar', $('hist-buscar').value.trim());

    try {
      const res = await api(`/mesas/api/historial?${params.toString()}`);
      const rows = res.data || [];
      state.historyLoaded = true;
      const tbody = $('hist-tbody');
      if (rows.length === 0) {
        tbody.innerHTML = '<tr><td colspan="9" style="text-align:center;color:#64748b;padding:1.25rem;">Sin cuentas registradas con esos filtros.</td></tr>';
        return;
      }
      tbody.innerHTML = rows.map(r => {
        const cls = r.estado === 'Cancelada' ? 'cancelled' : r.estado === 'Pagada' ? (r.mesaOcupada ? 'paid-pending' : 'free') : 'occupied';
        const label = r.estado === 'Pagada' && r.mesaOcupada ? 'Pagada · Por finalizar' : r.estado;
        return `<tr>
          <td><strong>#${r.numero}</strong></td>
          <td>${esc(r.mesaCodigo)} · ${esc(r.mesaNombre)}<br/><small style="color:#64748b;">${esc(r.zonaNombre)}</small></td>
          <td><span class="mesas-badge ${cls}">${esc(label)}</span></td>
          <td>${esc(r.responsableNombre)}${r.cobradoPorNombre ? `<br/><small style="color:#64748b;">Cobró: ${esc(r.cobradoPorNombre)}</small>` : ''}</td>
          <td>${r.ventaNumero ? `#${r.ventaNumero}` : '—'}</td>
          <td>${r.cantidadEnvios}${r.cantidadCancelaciones ? ` <small style="color:#b91c1c;">(${r.cantidadCancelaciones} canc.)</small>` : ''}</td>
          <td><strong>${money(r.totalCobradoOActivo)}</strong></td>
          <td>${new Date(r.abiertaAt).toLocaleString('es-GT')}</td>
          <td><button type="button" class="pos-mini-btn" data-hist-detail="${esc(r.id)}">Ver detalle</button></td>
        </tr>`;
      }).join('');
    } catch (err) { showFeedback(err.message, 'error'); }
  }

  $('hist-filter-btn').addEventListener('click', loadHistory);
  $('hist-tbody').addEventListener('click', async e => {
    const btn = e.target.closest('[data-hist-detail]');
    if (btn) await openAccountDetail(btn.dataset.histDetail);
  });

  async function openAccountDetail(cuentaId) {
    try {
      const res = await api(`/mesas/api/cuentas/${encodeURIComponent(cuentaId)}${qs()}`);
      const c = res.data;
      $('modal-account-title').textContent = `Cuenta #${c.numero} · Mesa ${c.mesaCodigo} (${c.mesaNombre})`;
      const shiftOpts = (c.cajerosConTurnoAbierto || [])
        .filter(u => u.uid !== c.responsableUid)
        .map(u => `<option value="${esc(u.uid)}">${esc(u.username)} (${esc(u.rol)})</option>`).join('');

      const itemsHtml = c.items.length === 0
        ? '<p style="color:#64748b;font-size:.84rem;">Sin artículos registrados.</p>'
        : `<table class="mesas-table"><thead><tr><th>Artículo</th><th>Envío</th><th>Cant.</th><th>Precio</th><th>Estado</th></tr></thead><tbody>${c.items.map(i => `<tr>
            <td><strong>${esc(i.productoNombre)}</strong>${i.complementoNombre ? `<br/><small>Comp: ${esc(i.complementoNombre)}</small>` : ''}${i.nota ? `<br/><small>Nota: ${esc(i.nota)}</small>` : ''}</td>
            <td>${i.numeroEnvio ? `#${i.numeroEnvio}` : 'Pendiente'}</td>
            <td>${i.cantidad}</td>
            <td>${money(i.precioUnitario)} (${money(i.subtotal)})</td>
            <td>${esc(i.estado)}${i.accionConsumoCancelacion ? ` · ${esc(i.accionConsumoCancelacion)}` : ''}${i.canceladoMotivo ? `<br/><small>${esc(i.canceladoMotivo)}</small>` : ''}</td>
          </tr>`).join('')}</tbody></table>`;

      const auditLabels = { CambioMesa: 'Cambio de mesa', TransferenciaResponsable: 'Responsable transferido', CancelacionCuenta: 'Cuenta cancelada', CancelacionItem: 'Producto cancelado', CambioPrecioItem: 'Precio de producto actualizado', ConfirmarDirecto: 'Entrega confirmada', Venta: 'Venta registrada', Envio: 'Comanda enviada', Finalizacion: 'Atención finalizada' };
      const eventsHtml = c.eventos.map(ev => {
        const action = auditLabels[ev.tipo] || String(ev.tipo || '').replace(/([a-z])([A-Z])/g, '$1 $2').replaceAll('_', ' ');
        const timestamp = new Date(ev.createdAt).toLocaleString('es-GT', { timeZone: 'America/Guatemala', dateStyle: 'short', timeStyle: 'short' });
        return `<li style="font-size:.8rem;margin-bottom:.45rem;"><strong>${esc(action)}</strong> · ${timestamp} · ${esc(ev.actor)}${ev.autorizadoPor ? ` (Autorizó: ${esc(ev.autorizadoPor)})` : ''}${ev.mesaAnterior && ev.mesaNueva ? ` · Mesa: ${esc(ev.mesaAnterior)} → ${esc(ev.mesaNueva)}` : ''}${ev.responsableNuevo ? ` · Responsable: ${esc(ev.responsableNuevo)}` : ''}${ev.motivo ? ` · <em>Motivo: ${esc(ev.motivo)}</em>` : ''}</li>`;
      }).join('');

      let adminControls = '';
      if (c.mesaOcupada) {
        adminControls = `<div class="mesas-card" style="background:#f8fafc;">
          <strong style="font-size:.88rem;">Acciones administrativas sobre esta cuenta</strong>
          ${shiftOpts ? `<div class="mesas-toolbar-group">
            <select id="adm-transfer-uid">${shiftOpts}</select>
            <input id="adm-transfer-reason" autocomplete="off" placeholder="Motivo de transferencia..." style="flex:1;min-width:180px;padding:.4rem .55rem;border:1px solid #cbd5e1;border-radius:8px;" />
            <button type="button" class="secondary-button" id="adm-transfer-btn">Transferir responsable</button>
          </div>` : '<small style="color:#64748b;">No hay otro cajero con turno abierto en esta sucursal para transferir.</small>'}
          <div class="mesas-toolbar-group">
            ${c.estado === 'Pagada' ? `<button type="button" class="primary-button" id="adm-finish-btn">Finalizar atención y liberar mesa</button>` : ''}
            ${c.estado === 'Abierta' ? `<input id="adm-cancel-reason" placeholder="Motivo de cancelación..." style="flex:1;min-width:180px;padding:.4rem .55rem;border:1px solid #cbd5e1;border-radius:8px;" />
              <label style="font-size:.78rem;display:flex;align-items:center;gap:.3rem;"><input type="checkbox" id="adm-cancel-revert" /> Revertir stock no preparado</label>
              <button type="button" class="pos-table-btn danger" id="adm-cancel-btn">Cancelar cuenta</button>` : ''}
          </div>
        </div>`;
      }

      $('account-detail-body').innerHTML = `
        <div class="mesas-toolbar" style="font-size:.86rem;">
          <span>Estado: <strong>${esc(c.estado)}${c.mesaOcupada ? ' (Ocupando mesa)' : ' (Liberada)'}</strong></span>
          <span>Responsable: <strong>${esc(c.responsableNombre)}</strong></span>
          <span>Total activo: <strong>${money(c.totalGeneralActivo)}</strong></span>
          ${c.ventaNumero ? `<span>Venta: <strong>#${c.ventaNumero}</strong></span>` : ''}
        </div>
        ${adminControls}
        <div><h3 style="margin:0 0 .4rem;font-size:.9rem;">Artículos</h3>${itemsHtml}</div>
        <div><h3 style="margin:0 0 .4rem;font-size:.9rem;">Auditoría de eventos</h3><ul style="margin:0;padding-left:1.1rem;">${eventsHtml}</ul></div>`;

      $('adm-transfer-btn')?.addEventListener('click', async () => {
        const motivo = ($('adm-transfer-reason').value || '').trim();
        if (!motivo) return showFeedback('Escribe el motivo para transferir la cuenta.', 'error');
        try {
          await api(`/mesas/api/cuentas/${encodeURIComponent(c.id)}/transferir-responsable${qs()}`, {
            method: 'POST',
            body: JSON.stringify({ nuevoResponsableUid: $('adm-transfer-uid').value, versionEsperada: c.version, motivo, autorizacion: null, operacionId: newOpId() })
          });
          await reloadPanel();
          if (state.historyLoaded) await loadHistory();
          await openAccountDetail(c.id);
          showFeedback('Responsabilidad transferida correctamente.', 'ok');
        } catch (err) { showFeedback(err.message, 'error'); }
      });

      $('adm-finish-btn')?.addEventListener('click', async () => {
        try {
          await api(`/mesas/api/cuentas/${encodeURIComponent(c.id)}/finalizar${qs()}`, {
            method: 'POST',
            body: JSON.stringify({ versionEsperada: c.version, confirmarEntregaPendiente: true, operacionId: newOpId() })
          });
          closeModal('modal-account-detail');
          await reloadPanel();
          if (state.historyLoaded) await loadHistory();
          showFeedback('Atención finalizada y mesa liberada.', 'ok');
        } catch (err) { showFeedback(err.message, 'error'); }
      });

      $('adm-cancel-btn')?.addEventListener('click', async () => {
        const motivo = ($('adm-cancel-reason').value || '').trim();
        if (!motivo) return showFeedback('Escribe el motivo de cancelación.', 'error');
        if (!confirm('¿Confirmas cancelar esta cuenta? Los artículos preparados se registrarán como merma sin devolución automática de stock.')) return;
        try {
          await api(`/mesas/api/cuentas/${encodeURIComponent(c.id)}/cancelar${qs()}`, {
            method: 'POST',
            body: JSON.stringify({ versionEsperada: c.version, solicitarReversionFisicaNoPreparados: $('adm-cancel-revert').checked, motivo, autorizacion: null, operacionId: newOpId() })
          });
          closeModal('modal-account-detail');
          await reloadPanel();
          if (state.historyLoaded) await loadHistory();
          showFeedback('Cuenta cancelada y mesa liberada.', 'ok');
        } catch (err) { showFeedback(err.message, 'error'); }
      });

      openModal('modal-account-detail');
    } catch (err) { showFeedback(err.message, 'error'); }
  }

  // ── Navegación por pestañas y filtros ────────────────────────────────────────

  function switchTab(tabName) {
    state.activeTab = tabName;
    document.querySelectorAll('.mesas-tab').forEach(t => {
      const active = t.dataset.tab === tabName;
      t.classList.toggle('active', active);
      t.setAttribute('aria-selected', String(active));
    });
    $('tab-distribucion').hidden = tabName !== 'distribucion';
    $('tab-catalogo').hidden = tabName !== 'catalogo';
    $('tab-configuracion').hidden = tabName !== 'configuracion';
    if (tabName === 'distribucion') renderEditor();
    if (tabName === 'configuracion' && !state.historyLoaded) loadHistory();
  }

  document.querySelectorAll('.mesas-tab').forEach(tab =>
    tab.addEventListener('click', () => switchTab(tab.dataset.tab)));

  $('filter-status').addEventListener('change', renderCatalogTable);
  $('filter-search').addEventListener('input', renderCatalogTable);
  $('mesas-refresh-btn').addEventListener('click', async () => {
    try { await reloadPanel(); if (state.activeTab === 'configuracion') await loadHistory(); showFeedback('Datos actualizados.', 'info'); }
    catch (err) { showFeedback(err.message, 'error'); }
  });

  $('mesas-branch-select').addEventListener('change', async e => {
    if (state.editorDirty && !confirm('Tienes cambios sin guardar en el plano. ¿Cambiar de sucursal?')) {
      e.target.value = state.sucursalId;
      return;
    }
    state.sucursalId = e.target.value;
    state.selectedZoneFilter = 'all';
    state.editorZoneId = null;
    state.editorDirty = false;
    state.historyLoaded = false;
    try {
      await reloadPanel();
      if (state.activeTab === 'configuracion') await loadHistory();
    } catch (err) { showFeedback(err.message, 'error'); }
  });

  function renderAll() {
    renderBranchSelector();
    renderHeaderAndKpis();
    renderZonesStrip();
    populateZoneSelects();
    renderCatalogTable();
    renderEditor();
  }

  switchTab('distribucion');
  renderAll();
})();
