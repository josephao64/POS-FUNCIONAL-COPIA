(() => {
  const $ = id => document.getElementById(id), token = document.querySelector('#kitchen-token input').value;
  const setConnection = (message, connected = false) => {
    const status = $('kitchen-connection');
    status.textContent = message;
    status.dataset.connected = String(connected);
  };
  let audio = null, pending = 0, inFlight = false, alertRows = [], station = null;
  let config = { sonidoNuevaOrden: true, metodoEntrega: 'Pantalla', impresoraCocina: '', impresoraCocinaModo: 'Windows', origenImpresion: 'Pos' };
  const syncAlerts = AlertasArea.monitor();
  let lastSignature = null;
  const autoPrintedIds = new Set();
  const expandedRecipes = new Set();
  const recipeKey = (order, item, index) => JSON.stringify([order.id, item.id ?? index]);
  function updateSoundUi() {
    const btn = $('kitchen-sound-toggle');
    if (!btn) return;
    btn.classList.remove('needs-unlock', 'is-muted');
    if (!config.sonidoNuevaOrden) {
      btn.textContent = '🔇 Sonido desactivado';
      btn.title = 'El sonido está desactivado desde Administración';
      btn.classList.add('is-muted');
      return;
    }
    if (!audio || audio.state !== 'running') {
      btn.textContent = pending ? '🔊 Toca para escuchar las comandas' : '🔊 Activar sonido';
      btn.title = 'Activa el sonido para nuevas comandas';
      btn.classList.add('needs-unlock');
      return;
    }
    btn.textContent = '🔊 Sonido activo';
    btn.title = 'El sonido para nuevas comandas está activo';
  }

  function updateSound() {
    syncAlerts(audio, station, alertRows);
    updateSoundUi();
    $('kitchen-alert').textContent = pending ? `${pending} comanda(s) pendiente(s) de tomar` : '';
  }

  // El navegador puede suspender el audio al bloquear la tablet o cambiar de pestaña.
  // Un intento automático bloqueado no debe consumir la siguiente interacción real.
  async function enableSound() {
    if (audio?.state === 'running') return;
    try {
      if (!audio || audio.state === 'closed') {
        audio = new (window.AudioContext || window.webkitAudioContext)();
        audio.onstatechange = updateSound;
      }
      updateSoundUi();
      if (audio.state !== 'running') await audio.resume();
      updateSound();
    } catch {
      updateSoundUi();
    }
  }

  for (const event of ['pointerdown', 'touchend', 'click', 'keydown']) {
    document.addEventListener(event, enableSound, { capture: true, passive: true });
  }
  window.addEventListener('pageshow', enableSound);
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden) enableSound();
  });
  enableSound();

  const text = (tag, value) => { const e=document.createElement(tag); e.textContent=value; return e; };

  function renderPrintArea(ordersOrOrder) {
    const root = $('kitchen-print-area');
    if (!root) return;
    root.replaceChildren();
    const list = Array.isArray(ordersOrOrder) ? ordersOrOrder : [ordersOrOrder];
    list.forEach((order, idx) => {
      if (idx > 0) {
        const sep = document.createElement('div');
        sep.style.cssText = 'border-top:2px dashed #000;margin:10px 0;';
        root.append(sep);
      }
      const areaLabel = order.areaNombre && order.areaNombre.toLowerCase() !== 'cocina'
        ? `COMANDA · ${order.areaNombre.toUpperCase()}`
        : 'COMANDA DE COCINA';
      root.append(text('h2', areaLabel));
      const heading = order.mesaCodigo
        ? `MESA ${order.mesaCodigo}${order.mesaNombre ? ` · ${order.mesaNombre}` : ''} · ENVÍO #${order.numeroEnvio || 1}`
        : `PEDIDO #${order.numero}`;
      root.append(text('h2', heading));
      if (order.modalidadPedido) root.append(text('div', order.modalidadPedido));
      const meta = document.createElement('div');
      meta.className = 'kp-meta';
      if (order.cuentaNumero) meta.append(text('div', `Cuenta #${order.cuentaNumero}`));
      meta.append(
        text('div', `Fecha: ${new Date(order.creado || order.creadoAt).toLocaleString('es-GT')}`),
        text('div', `Cajero: ${order.cajero || '—'}`)
      );
      if (order.cliente) meta.append(text('div', `Cliente: ${order.cliente}`));
      if (order.avisoMesa) meta.append(text('div', `AVISO: ${order.avisoMesa}`));
      if (order.nota) meta.append(text('div', `NOTA: ${order.nota}`));
      root.append(meta);
      for (const i of (order.items || [])) {
        const box = document.createElement('div');
        box.className = 'kp-item';
        box.append(text('strong', `${i.cancelado ? '[CANCELADO] ' : ''}${i.cantidad}x ${i.nombre}`));
        if (i.observaciones) box.append(text('div', `Obs: ${i.observaciones}`));
        const ings = i.receta || i.ingredientes || [];
        for (const ing of ings) {
          const line = text('div', ing.excluido ? `SIN ${ing.nombre}` : `- ${ing.cantidad} ${ing.unidad} ${ing.nombre}`);
          if (ing.excluido) line.className = 'kp-excluded';
          box.append(line);
        }
        if (i.preparacion?.trim()) box.append(text('div', `Prep: ${i.preparacion}`));
        root.append(box);
      }
    });
  }

  async function printComanda(order, isAuto = false) {
    if (isAuto && autoPrintedIds.has(order.id)) return;
    autoPrintedIds.add(order.id);
    try {
      const r = await fetch(`/cocina/${encodeURIComponent(order.id)}/imprimir`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
        body: JSON.stringify({ soloMarcar: false })
      });
      const j = await r.json().catch(() => ({}));
      if (!r.ok) {
        if (!isAuto) alert(j.message || 'No se pudo imprimir la comanda.');
        return;
      }
      if (j.usarNavegador) {
        const browserList = Array.isArray(j.comandasNavegador) && j.comandasNavegador.length ? j.comandasNavegador : [order];
        renderPrintArea(browserList);
        window.print();
      }
    } catch {
      if (!isAuto) setConnection('Error de impresión', true);
    }
  }

  function formatClock(totalSec) {
    const s = Math.max(0, Math.floor(totalSec));
    const days = Math.floor(s / 86400);
    const hrs = Math.floor((s % 86400) / 3600);
    const mins = Math.floor((s % 3600) / 60);
    const secs = s % 60;
    const pad = n => String(n).padStart(2, '0');
    return (days > 0 || hrs > 0)
      ? `${days > 0 ? `${days}d ` : ''}${pad(hrs)}:${pad(mins)}:${pad(secs)}`
      : `${pad(mins)}:${pad(secs)}`;
  }

  function refreshCardTimer(cardEl) {
    const timerEl = cardEl.querySelector('.kitchen-timer');
    const warnEl = cardEl.querySelector('.kitchen-overdue-banner');
    if (!timerEl) return;
    const state = cardEl.dataset.state;
    const startIso = timerEl.dataset.since;
    const estMin = Number(timerEl.dataset.estimated || 0);
    const elapsedSec = Math.max(0, Math.floor((Date.now() - new Date(startIso).getTime()) / 1000));
    const elapsedClock = formatClock(elapsedSec);

    if (state === 'En proceso' && estMin > 0) {
      const limitSec = estMin * 60;
      const limitClock = formatClock(limitSec);
      timerEl.textContent = `⏱ ${elapsedClock} / ${limitClock}`;
      const isOverdue = elapsedSec > limitSec;
      const isNearLimit = !isOverdue && elapsedSec >= Math.floor(limitSec * 0.8);
      timerEl.classList.toggle('is-warn', isNearLimit);
      timerEl.classList.toggle('is-late', isOverdue);
      cardEl.classList.toggle('is-overdue', isOverdue);
      if (warnEl) {
        if (isOverdue) {
          warnEl.hidden = false;
          warnEl.textContent = `⚠ Tiempo estimado excedido (+${formatClock(elapsedSec - limitSec)} sobre ${estMin} min)`;
        } else {
          warnEl.hidden = true;
        }
      }
      return;
    }

    timerEl.textContent = `⏱ ${elapsedClock}`;
    const totalMinutes = Math.floor(elapsedSec / 60);
    const terminal = state === 'Entregada' || state === 'Completado' || state === 'Cancelado';
    timerEl.classList.toggle('is-warn', !terminal && totalMinutes >= 10 && totalMinutes < 20);
    timerEl.classList.toggle('is-late', !terminal && totalMinutes >= 20);
    cardEl.classList.remove('is-overdue');
    if (warnEl) warnEl.hidden = true;
  }

  function updateTimers() {
    document.querySelectorAll('.kitchen-card').forEach(refreshCardTimer);
  }

  function card(order) {
    const e=document.createElement('article'); e.className='kitchen-card'; e.dataset.state=order.estado;
    const clase = ['mesa', 'llevar', 'pedidosya'].includes(order.claseModalidad) ? order.claseModalidad : 'llevar';
    e.classList.add(`pedido-tipo--${clase}`);
    const head=document.createElement('header'); head.className='kitchen-card-head';
    const cardHeading = order.mesaCodigo
      ? `Mesa ${order.mesaCodigo}${order.mesaNombre ? ` · ${order.mesaNombre}` : ''} (Envío #${order.numeroEnvio || 1})`
      : `Pedido #${order.numero}`;
    const titleEl = text('h3', cardHeading);
    const timerEl = document.createElement('span');
    timerEl.className = 'kitchen-timer';
    const sinceIso = (order.estado === 'En proceso' && order.enProcesoAt) ? order.enProcesoAt : order.creado;
    timerEl.dataset.since = sinceIso;
    if (order.tiempoEstimadoMinutos > 0) timerEl.dataset.estimated = String(order.tiempoEstimadoMinutos);
    head.append(titleEl, timerEl);
    e.append(head);
    if (order.modalidadPedido) {
      const badge = text('span', order.modalidadPedido);
      badge.className = `pedido-modalidad pedido-modalidad--${clase}`;
      e.append(badge);
    }

    if (order.avisoMesa) {
      const notice = text('p', `⚠ ${order.avisoMesa}`);
      notice.className = 'kitchen-overdue-banner';
      e.append(notice);
    }

    const overdueBanner = document.createElement('p');
    overdueBanner.className = 'kitchen-overdue-banner';
    overdueBanner.setAttribute('role', 'alert');
    overdueBanner.hidden = true;
    e.append(overdueBanner);

    const timeLabel = new Date(order.creado).toLocaleTimeString('es-GT', { hour: '2-digit', minute: '2-digit' });
    const metaParts = [timeLabel];
    if (order.cuentaNumero) metaParts.push(`Cuenta #${order.cuentaNumero}`);
    if (order.tiempoEstimadoMinutos > 0) metaParts.push(`Estimado: ${order.tiempoEstimadoMinutos} min`);
    if (order.cliente) metaParts.push(order.cliente);
    if (order.responsable) metaParts.push(`Atiende: ${order.responsable}`);
    if (order.estado === 'Entregada' && order.entregadaAt) {
      const deliveredAt = new Date(order.entregadaAt).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short', timeZone: 'America/Guatemala' });
      metaParts.push(`Entregada ${deliveredAt}${order.entregadaPor ? ` por ${order.entregadaPor}` : ''}`);
    }
    if (order.impresaAt) metaParts.push(order.impresoraDestino ? `Impresa (${order.impresoraDestino})` : 'Impresa');
    const meta = document.createElement('p');
    meta.className = 'kitchen-meta';
    if (order.areaNombre) {
      const areaPill = text('span', order.areaNombre);
      areaPill.className = 'kitchen-area-pill';
      meta.append(areaPill);
    }
    meta.append(document.createTextNode(metaParts.join(' · ')));
    e.append(meta);

    if (order.nota) { const note=text('p',`Nota: ${order.nota}`); note.className='kitchen-note'; e.append(note); }
    const list=document.createElement('div'); list.className='kitchen-items';
    for (const [index, i] of order.items.entries()) {
      const item=document.createElement('section'); item.className='kitchen-item';
      if (i.cancelado) item.style.cssText = 'opacity:.6;text-decoration:line-through;';
      const title=document.createElement('div'); title.className='kitchen-item-title'; const quantity=text('span',`${i.cantidad}×`); quantity.className='kitchen-quantity'; title.append(quantity,text('strong',i.cancelado ? `[CANCELADO] ${i.nombre}` : i.nombre));
      if (i.tiempoEstimadoMinutos > 0) { const est=text('span',`${i.tiempoEstimadoMinutos} min`); est.className='kitchen-item-est'; title.append(est); }
      item.append(title);
      if (i.estadoCombo && !i.cancelado) {
        const status = text('span', 'Combo · ' + i.estadoCombo);
        status.className = 'kitchen-area-pill';
        item.append(status);
      }
      if (i.presentacion && !i.estadoCombo) {
        const presentation = text('p', i.presentacion);
        presentation.className = 'kitchen-item-presentation';
        item.append(presentation);
      }
      if(i.observaciones){const note=text('p',`Nota: ${i.observaciones}`);note.className='kitchen-note';item.append(note);}
      const exclusions = (i.receta || []).filter(ingredient => ingredient.excluido);
      if (exclusions.length) {
        const changes = document.createElement('ul');
        changes.className = 'kitchen-ingredients kitchen-modifications';
        for (const ingredient of exclusions) {
          const change = text('li', `SIN ${ingredient.nombre}`);
          change.className = 'kitchen-excluded';
          changes.append(change);
        }
        item.append(changes);
      }
      const recipeContent = document.createElement('div');
      recipeContent.className = 'kitchen-recipe-content';
      if (i.receta?.length) {
        const label=text('h4','Ingredientes por unidad'); label.className='kitchen-section-label'; recipeContent.append(label);
        const recipe=document.createElement('ul'); recipe.className='kitchen-ingredients';
        for (const ingredient of i.receta) {
          const detail=text('li', ingredient.excluido ? `SIN ${ingredient.nombre}` : `${ingredient.cantidad} ${ingredient.unidad} · ${ingredient.nombre}`);
          if (ingredient.excluido) detail.className='kitchen-excluded';
          recipe.append(detail);
        }
        recipeContent.append(recipe);
      }
      if(i.preparacion?.trim()){const label=text('h4','Preparación');label.className='kitchen-section-label';const steps=text('p',i.preparacion);steps.className='kitchen-preparation';recipeContent.append(label,steps);}
      if (recipeContent.childElementCount) {
        const key = recipeKey(order, i, index);
        const toggle = document.createElement('button');
        toggle.type = 'button';
        toggle.className = 'kitchen-recipe-toggle';
        toggle.dataset.recipeToggle = key;
        recipeContent.id = `kitchen-recipe-${encodeURIComponent(key)}`;
        toggle.setAttribute('aria-controls', recipeContent.id);
        const updateRecipe = () => {
          const expanded = expandedRecipes.has(key);
          recipeContent.hidden = !expanded;
          toggle.setAttribute('aria-expanded', String(expanded));
          toggle.textContent = expanded ? 'Ocultar receta' : 'Ver receta';
        };
        toggle.addEventListener('click', () => {
          if (expandedRecipes.has(key)) expandedRecipes.delete(key);
          else expandedRecipes.add(key);
          updateRecipe();
        });
        updateRecipe();
        item.append(toggle, recipeContent);
      }
      list.append(item);
    }
    e.append(list);

    const actions = document.createElement('div');
    actions.className = 'kitchen-card-actions';
    const next=order.estado==='Pendiente'?'En proceso':order.estado==='En proceso'?'Listo para entregar':null;
    if (next) {
      const b=text('button', order.estado==='Pendiente'?'Tomar orden':'Marcar como lista');
      b.type='button'; b.className='kitchen-primary-btn';
      b.addEventListener('click',async()=>{ b.disabled=true; $('kitchen-alert').textContent=''; try { const r=await fetch(`/cocina/${encodeURIComponent(order.id)}/estado`,{method:'POST',headers:{'Content-Type':'application/json','RequestVerificationToken':token},body:JSON.stringify({estado:next})}); const result=await r.json().catch(()=>({})); if (!r.ok) { $('kitchen-alert').textContent=result.message || 'No se confirmó el cambio. La lista se actualizará.'; await refresh(); return; } await refresh(); } catch { setConnection('Sin conexión', false); $('kitchen-alert').textContent='No se registró el cambio. Comprueba la conexión e inténtalo de nuevo.'; } finally { b.disabled=false; } });
      actions.append(b);
    }

    e.append(actions);
    refreshCardTimer(e);
    return e;
  }

  function updateModePill(rows = []) {
    const pill = $('kitchen-mode-pill');
    if (!pill) return;
    const methods = new Set(rows.map(row => row.metodoEntrega).filter(Boolean));
    if (methods.size > 1) { pill.textContent = 'Método por área'; return; }
    const method = methods.values().next().value || config.metodoEntrega;
    pill.textContent = method === 'Pantalla' ? 'Pantalla digital'
      : method === 'Impresion' ? 'Impresora de comandas'
      : 'Pantalla e impresora';
  }

  async function refresh() {
    if (inFlight) return; inFlight=true;
    try {
      const r=await fetch('/cocina/datos',{cache:'no-store'}); if (r.redirected) { location.replace('/cuenta/ingresar?ReturnUrl=%2Fcocina'); return; }
      if (!r.ok) throw Error('HTTP ' + r.status);
      const payload=await r.json();
      const rows = Array.isArray(payload) ? payload : (payload.orders || []);
      if (!Array.isArray(payload) && payload.config) {
        config = {
          sonidoNuevaOrden: payload.config.sonidoNuevaOrden !== false,
          metodoEntrega: payload.config.metodoEntrega || 'Pantalla',
          impresoraCocina: payload.config.impresoraCocina || '',
          impresoraCocinaModo: payload.config.impresoraCocinaModo || 'Windows',
          origenImpresion: payload.config.origenImpresion || 'Pos'
        };
      }
      station = JSON.stringify([payload.config?.sucursalId, payload.areaId]);
      alertRows = rows.map(row => ({
        ...row,
        sonidoNuevaOrden: row.sonidoNuevaOrden ?? payload.config?.sonidoNuevaOrden ?? true,
        volumenAlerta: row.volumenAlerta ?? payload.config?.volumenAlerta ?? 60,
        tonoAlerta: row.tonoAlerta ?? payload.config?.tonoAlerta ?? 'Clasico',
        intervaloMs: row.intervaloMs ?? payload.config?.intervaloMs ?? 2200
      }));
      const waiting = alertRows.filter(row => row.estado === 'Pendiente' && row.metodoEntrega !== 'Impresion');
      pending = waiting.length;
      config.sonidoNuevaOrden = pending
        ? waiting.some(row => row.sonidoNuevaOrden && row.volumenAlerta > 0)
        : payload.config?.sonidoNuevaOrden !== false && payload.config?.volumenAlerta !== 0;
      // Sincronizar también cuando la lista visual no cambió.
      updateSound();
      updateModePill(rows);

      // Si nada cambió no se toca la pantalla: reconstruir todas las comandas cada 5 s interrumpe el dedo en una tablet.
      const signature = station + JSON.stringify(rows) + '|' + [...expandedRecipes].sort().join(',');
      if (signature === lastSignature) {
        setConnection('Conectado · actualiza cada 5 s', true);
        return;
      }


      const groups={'Pendiente':'pending','En proceso':'process'};
      const screenRows = rows.filter(row => row.metodoEntrega !== 'Impresion');
      const focusedRecipe = document.activeElement?.dataset.recipeToggle;
      const currentRecipeKeys = new Set(screenRows.flatMap(order => order.items.map((item, index) => recipeKey(order, item, index))));
      for (const key of expandedRecipes) {
        if (!currentRecipeKeys.has(key)) expandedRecipes.delete(key);
      }
      for (const id of ['pending','process']) $(id).replaceChildren();
      const counts={pending:0,process:0};

      for (const row of screenRows) {
        const id=groups[row.estado];
        if (!id) continue;
        $(id).append(card(row));
        if (id in counts) counts[id]++;
        if (row.estado === 'Pendiente') {
          if (!row.impresaAt && (row.metodoEntrega === 'Impresion' || row.metodoEntrega === 'Ambos') && row.origenImpresion === 'Cocina') {
            printComanda(row, true);
          }
        }
      }
      const printerOnly = rows.length > 0 && screenRows.length === 0;
      $('kitchen-grid').hidden = printerOnly;
      $('kitchen-print-only-status').hidden = !printerOnly;
      if (printerOnly) $('kitchen-print-only-status').textContent = 'Esta sucursal recibe las comandas de esta área por impresora. No es necesario tomar ni entregar órdenes desde una pantalla.';
      lastSignature = signature;
      if (focusedRecipe) {
        [...document.querySelectorAll('[data-recipe-toggle]')]
          .find(button => button.dataset.recipeToggle === focusedRecipe)?.focus({ preventScroll: true });
      }

      $('count-pending').textContent=counts.pending; $('count-process').textContent=counts.process;

      setConnection('Conectado · actualiza cada 5 s', true);
    } catch (error) { console.error(error); setConnection(navigator.onLine ? 'Error al actualizar · reintentando' : 'Sin conexión · reintentando', false); }
    finally { inFlight=false; }
  }
  refresh(); setInterval(refresh, 5000); setInterval(updateTimers, 1000);
})();
