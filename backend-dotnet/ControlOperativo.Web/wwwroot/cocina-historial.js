(() => {
  const form = document.getElementById('kh-filters');
  const mode = document.getElementById('kh-mode');
  const date = document.getElementById('kh-date');
  const hours = document.getElementById('kh-hours');
  const state = document.getElementById('kh-state');
  const product = document.getElementById('kh-product');
  const results = document.getElementById('kh-results');
  const message = document.getElementById('kh-status');
  const dateField = document.getElementById('kh-date-field');
  const hoursField = document.getElementById('kh-hours-field');
  const pages = document.querySelector('.kh-pages');
  const previous = document.getElementById('kh-prev');
  const next = document.getElementById('kh-next');
  const zone = 'America/Guatemala';
  const pageSize = 20;
  const today = () => new Intl.DateTimeFormat('sv-SE', { timeZone: zone }).format(new Date());
  const dateFormat = new Intl.DateTimeFormat('es-GT', { timeZone: zone, dateStyle: 'medium' });
  const timeFormat = new Intl.DateTimeFormat('es-GT', { timeZone: zone, timeStyle: 'medium' });
  const timestampFormat = new Intl.DateTimeFormat('es-GT', { timeZone: zone, dateStyle: 'medium', timeStyle: 'medium' });
  let page = 1;
  let request;
  let filters;
  let searchTimer;
  let searchSequence = 0;

  const node = (tag, value, className) => {
    const element = document.createElement(tag);
    element.textContent = value ?? '';
    if (className) element.className = className;
    return element;
  };

  const normalize = value => (value || '').normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '').trim().toLocaleLowerCase('es-GT');

  const timestamp = (value, formatter = timestampFormat) => {
    if (!value) return 'No registrado';
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? 'No registrado' : formatter.format(date);
  };
  const duration = seconds => Number.isInteger(seconds) && seconds >= 0
    ? `${Math.floor(seconds / 60)} min ${seconds % 60} s` : 'No registrado';
  const quantity = value => {
    const number = Number(value);
    return Number.isFinite(number) ? new Intl.NumberFormat('es-GT', { maximumFractionDigits: 3 }).format(number) : String(value ?? '0');
  };

  function syncMode() {
    dateField.hidden = mode.value !== 'dia';
    hoursField.hidden = mode.value !== 'horas';
    date.disabled = dateField.hidden;
    hours.disabled = hoursField.hidden;
  }

  function itemName(item) {
    return [item.nombre, item.presentacion].filter(Boolean).join(' · ');
  }

  function itemMatches(item, term) {
    return term.length > 0 && normalize(itemName(item)).includes(term);
  }

  function compactProducts(order, term) {
    const items = order.items || [];
    const matching = term ? items.filter(item => itemMatches(item, term)) : items;
    const shown = term ? matching : matching.slice(0, 2);
    const summary = shown.map(item => `${quantity(item.cantidad)}× ${itemName(item)}`).join(' · ');
    const remaining = term ? matching.length - shown.length : items.length - shown.length;
    return `${summary || 'Sin productos registrados'}${remaining > 0 ? ` · +${remaining} más` : ''}`;
  }

  function renderItems(order, term) {
    const list = node('ul', '', 'kh-detail-items');
    for (const item of order.items || []) {
      const row = node('li', '', itemMatches(item, term) ? 'kh-detail-item is-match' : 'kh-detail-item');
      const content = node('div', '', 'kh-detail-item-main');
      content.append(node('strong', `${quantity(item.cantidad)}× ${itemName(item) || 'Producto'}`));
      if (itemMatches(item, term)) content.append(node('span', 'Coincide con la búsqueda', 'kh-match-tag'));
      if (item.cancelado) content.append(node('span', 'Artículo cancelado', 'kh-item-cancelled'));
      row.append(content);
      if (item.observaciones) row.append(node('p', `Observación: ${item.observaciones}`, 'kh-item-observation'));
      list.append(row);
    }
    return list;
  }

  function render(order, term) {
    const details = document.createElement('details');
    details.className = 'kh-row';
    details.dataset.state = order.estado || '';
    const summary = document.createElement('summary');
    summary.className = 'kh-row-summary';

    const orderNumber = node('strong', `#${order.numero}`, 'kh-order-number');
    const orderDate = node('span', timestamp(order.enviadaAt, dateFormat), 'kh-row-date');
    const orderTime = node('span', order.enviadaAt ? `Envío · ${timestamp(order.enviadaAt, timeFormat)}` : 'Envío', 'kh-row-time');
    const area = node('span', order.areaNombre || 'Área no registrada', 'kh-row-area');
    const modality = order.modalidadPedido || (order.mesaNombre || order.mesaCodigo
      ? `Mesa ${order.mesaNombre || order.mesaCodigo}` : 'Pedido para llevar');
    const stateLabel = { Cancelado: 'Cancelada', Completado: 'Completada', Entregada: 'Entregada', 'Listo para entregar': 'Lista' }[order.estado] || order.estado || 'Sin estado';
    const stateBadge = node('span', stateLabel, 'kh-badge');
    const products = node('span', compactProducts(order, term), 'kh-row-products');
    const identity = node('span', '', 'kh-row-identity');
    identity.append(orderNumber, orderDate, orderTime);
    const modalityClass = ['mesa', 'llevar', 'pedidosya'].includes(order.claseModalidad) ? order.claseModalidad : 'llevar';
    details.classList.add(`pedido-tipo--${modalityClass}`);
    summary.append(identity, node('span', modality, `kh-row-modality pedido-modalidad pedido-modalidad--${modalityClass}`), area, stateBadge, products,
      node('span', 'Ver detalle', 'kh-expand-label'));
    details.append(summary);

    const content = node('div', '', 'kh-row-detail');
    const meta = node('div', '', 'kh-detail-meta');
    meta.append(
      node('span', `Pedido #${order.numero}`),
      node('span', `Enviada a ${order.areaNombre || 'estación'}: ${timestamp(order.enviadaAt)}`),
      node('span', `Marcada como lista: ${timestamp(order.listaAt)}`),
      node('span', `Tiempo transcurrido: ${duration(order.duracionSegundos)}`),
      node('span', `Área ${order.areaNombre || '—'}`),
      node('span', modality),
      node('span', `Estado ${stateLabel}`)
    );
    if (order.entregadaAt) meta.append(node('span', `Entregada ${timestamp(order.entregadaAt)}`));
    if (order.entregadaPor) meta.append(node('span', `Entregó ${order.entregadaPor}`));
    content.append(meta, node('h3', 'Productos de la comanda'), renderItems(order, term));
    if (order.nota) content.append(node('p', `Nota del pedido: ${order.nota}`, 'kh-note'));
    details.append(content);
    return details;
  }

  function setLoading(isLoading) {
    results.setAttribute('aria-busy', String(isLoading));
    if (isLoading) {
      message.className = 'kh-status kh-loading';
      message.textContent = 'Buscando comandas…';
    }
  }

  async function load(number = 1) {
    request?.abort();
    const current = request = new AbortController();
    const currentSearch = ++searchSequence;
    setLoading(true);
    filters.set('pagina', String(number));
    try {
      const response = await fetch('/cocina/datos?' + filters, { cache: 'no-store', signal: current.signal });
      if (response.redirected) { location.reload(); return; }
      if (!response.ok) throw Error();
      const data = await response.json();
      if (current.signal.aborted || currentSearch !== searchSequence) return;

      const term = normalize(product.value);
      results.replaceChildren(...data.orders.map(order => render(order, term)));
      page = number;
      previous.disabled = page === 1;
      next.disabled = !data.hayMas;
      pages.hidden = data.total <= pageSize;
      document.getElementById('kh-page').textContent = `Página ${page} de ${Math.max(1, Math.ceil(data.total / pageSize))}`;
      const from = data.total === 0 ? 0 : (page - 1) * pageSize + 1;
      const to = Math.min(page * pageSize, data.total);
      message.className = 'kh-status';
      message.textContent = data.total
        ? `${data.total} ${data.total === 1 ? 'comanda encontrada' : 'comandas encontradas'} · Mostrando ${from}–${to} · Más recientes primero`
        : 'No hay comandas que coincidan con los filtros y el producto buscado.';
    } catch {
      if (current.signal.aborted || currentSearch !== searchSequence) return;
      message.className = 'kh-status kh-alert';
      message.textContent = 'No se pudo consultar el historial. Vuelve a pulsar Buscar.';
    } finally {
      if (currentSearch === searchSequence) setLoading(false);
    }
  }

  function search() {
    filters = new URLSearchParams({ historial: 'true', estado: state.value, producto: product.value.trim() });
    if (date.disabled) filters.set('horas', hours.value);
    else filters.set('fecha', date.value);
    load(1);
  }

  mode.addEventListener('change', syncMode);
  previous.addEventListener('click', () => { if (page > 1) load(page - 1); });
  next.addEventListener('click', () => load(page + 1));
  form.addEventListener('submit', event => { event.preventDefault(); clearTimeout(searchTimer); search(); });
  product.addEventListener('input', () => {
    clearTimeout(searchTimer);
    request?.abort();
    searchSequence++;
    setLoading(true);
    searchTimer = setTimeout(search, 250);
  });
  form.addEventListener('reset', () => setTimeout(() => {
    date.value = today();
    hours.value = '24';
    syncMode();
    search();
  }, 0));

  date.value = today();
  syncMode();
  search();
})();
