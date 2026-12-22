(() => {
  const page = document.getElementById('monthly-report');
  if (!page) return;
  const dialog = document.getElementById('monthly-dialog');
  const dialogScroll = document.getElementById('monthly-dialog-scroll');
  const detailForm = document.getElementById('monthly-detail-filters');
  const detailContent = document.getElementById('monthly-detail-content');
  const summaryContent = document.getElementById('monthly-summary-content');
  const detailStatus = document.getElementById('monthly-detail-status');
  const summaryStatus = document.getElementById('monthly-summary-status');
  const pagination = document.getElementById('monthly-pagination');
  const previous = document.getElementById('monthly-previous');
  const next = document.getElementById('monthly-next');
  const tabButtons = [...page.querySelectorAll('[data-monthly-section]')];
  const sectionNames = new Map(tabButtons.map(button => [button.dataset.monthlySection, button.textContent.trim()]));
  const filterNames = ['metodo', 'modalidad', 'cajero', 'estado', 'desde', 'hasta', 'proveedor', 'categoria', 'buscar'];
  const salesSections = new Set(['ventas', 'efectivo', 'tarjetas', 'pedidosya']);
  const currency = new Intl.NumberFormat('es-GT', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  const number = new Intl.NumberFormat('es-GT', { maximumFractionDigits: 3 });
  const dateFormatter = new Intl.DateTimeFormat('es-GT', { timeZone: 'America/Guatemala', day: '2-digit', month: '2-digit', year: 'numeric' });
  const dateTimeFormatter = new Intl.DateTimeFormat('es-GT', { timeZone: 'America/Guatemala', day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  let selectedSection = 'control';
  let selectedPage = 1;
  let totalPages = 1;
  let detailRequest;
  let summaryRequest;
  let detailSequence = 0;
  let summarySequence = 0;
  let returnFocus;
  let debounce;
  let sharedFilters = new URLSearchParams();

  function element(tag, text, className) {
    const item = document.createElement(tag);
    if (text !== undefined && text !== null) item.textContent = String(text);
    if (className) item.className = className;
    return item;
  }

  function format(value, type = 'texto') {
    if (value === null || value === undefined || value === '') return 'Sin datos';
    const kind = type.toLocaleLowerCase();
    if (['moneda', 'numero', 'porcentaje'].includes(kind)) {
      const numeric = Number(value);
      if (!Number.isFinite(numeric)) return 'Sin datos';
      return kind === 'moneda' ? 'Q ' + currency.format(numeric)
        : kind === 'porcentaje' ? currency.format(numeric) + ' %' : number.format(numeric);
    }
    if (kind === 'fecha' || kind === 'fechahora') {
      const parsed = new Date(kind === 'fecha' && /^\d{4}-\d{2}-\d{2}$/.test(String(value))
        ? String(value) + 'T12:00:00-06:00' : value);
      if (Number.isNaN(parsed.getTime())) return 'Sin datos';
      return kind === 'fecha' ? dateFormatter.format(parsed) : dateTimeFormatter.format(parsed);
    }
    return String(value);
  }

  function globalParams() {
    return new URLSearchParams({ mes: page.dataset.month, sucursalId: page.dataset.branch });
  }

  function paramsFor(section, pageNumber) {
    const params = globalParams();
    for (const [key, value] of sharedFilters) if (value) params.set(key, value);
    if (section) params.set('seccion', section);
    if (pageNumber) params.set('pagina', String(pageNumber));
    return params;
  }

  function updateExportLinks() {
    page.querySelectorAll('[data-monthly-export]').forEach(link => {
      const section = link.hasAttribute('data-section-export') ? selectedSection : null;
      link.href = '/finanzas/reporte-mensual/' + link.dataset.monthlyExport + '?' + paramsFor(section);
    });
  }

  function selectedFiltersText() {
    const labels = { metodo: 'Método', modalidad: 'Modalidad', cajero: 'Cajero', estado: 'Estado', desde: 'Desde', hasta: 'Hasta', proveedor: 'Proveedor', categoria: 'Categoría', buscar: 'Búsqueda' };
    const filters = [...sharedFilters].filter(([, value]) => value).map(([key, value]) => {
      const field = detailForm.elements.namedItem(key);
      const text = field?.tagName === 'SELECT' ? field.selectedOptions[0]?.textContent : value;
      return `${labels[key]} ${text || value}`;
    });
    return filters.length ? filters.join(' · ') : 'Se muestran todos los registros del mes y la sucursal seleccionados.';
  }

  function readFilters() {
    sharedFilters = new URLSearchParams();
    for (const name of filterNames) {
      const value = String(detailForm.elements.namedItem(name)?.value || '').trim();
      if (value) sharedFilters.set(name, value);
    }
    document.getElementById('monthly-active-filters').textContent = selectedFiltersText();
    updateExportLinks();
  }

  function updateSectionControls() {
    tabButtons.forEach(button => {
      const selected = button.dataset.monthlySection === selectedSection;
      button.classList.toggle('is-selected', selected);
      if (button.closest('#monthly-dialog-tabs')) button.setAttribute('aria-pressed', String(selected));
    });
    detailForm.querySelectorAll('[data-sales-filter]').forEach(label => { label.hidden = !salesSections.has(selectedSection); });
    detailForm.querySelectorAll('[data-purchase-filter]').forEach(label => { label.hidden = !selectedSection.startsWith('compras-'); });
    detailForm.querySelectorAll('[data-expense-filter]').forEach(label => { label.hidden = selectedSection !== 'gastos'; });
    document.getElementById('monthly-dialog-title').textContent = sectionNames.get(selectedSection) || 'Detalle del periodo';
    document.getElementById('monthly-active-filters').textContent = selectedFiltersText();
    updateExportLinks();
  }

  function renderIndicators(indicators) {
    const list = element('div', null, 'monthly-indicators');
    for (const indicator of indicators || []) {
      const canOpen = sectionNames.has(indicator.seccion);
      const card = element(canOpen ? 'button' : 'div', null, 'monthly-indicator');
      if (canOpen) {
        card.type = 'button';
        card.setAttribute('aria-haspopup', 'dialog');
        card.addEventListener('click', () => openSection(indicator.seccion, card));
      }
      const type = indicator.unidad === 'Q' || indicator.unidad === 'GTQ' ? 'moneda'
        : indicator.unidad === '%' ? 'porcentaje' : 'numero';
      card.append(element('span', indicator.titulo, 'monthly-indicator-title'),
        element('strong', format(indicator.valor, type), 'monthly-indicator-value'),
        element('span', indicator.descripcion, 'monthly-indicator-description'));
      if (indicator.valor !== null && Number(indicator.valor) < 0) card.classList.add('is-negative');
      if (canOpen) card.append(element('span', 'Consultar detalle →', 'monthly-indicator-action'));
      list.append(card);
    }
    return list;
  }

  function renderCharts(charts) {
    const grid = element('div', null, 'monthly-charts');
    for (const chart of charts || []) {
      const figure = element('figure', null, 'monthly-chart');
      figure.append(element('figcaption', chart.titulo));
      const rows = chart.datos || [];
      const magnitude = Math.max(...rows.map(row => Math.abs(Number(row.valor) || 0)), 0);
      if (!rows.length || magnitude === 0) {
        figure.append(element('p', 'No hay importes registrados para este gráfico.', 'monthly-chart-empty'));
      } else {
        const list = element('ul', null, 'monthly-bar-list');
        for (const row of rows) {
          const item = element('li', null, 'monthly-bar-row');
          const label = element('div', null, 'monthly-bar-label');
          label.append(element('span', row.nombre), element('strong', format(row.valor, 'moneda')));
          const track = element('div', null, 'monthly-bar-track');
          const bar = element('span', null, 'monthly-bar-fill');
          bar.style.width = (Math.abs(Number(row.valor) || 0) / magnitude * 100).toFixed(2) + '%';
          if (Number(row.valor) < 0) bar.classList.add('is-negative');
          track.setAttribute('aria-hidden', 'true');
          track.append(bar);
          item.append(label, track);
          list.append(item);
        }
        figure.append(list);
      }
      grid.append(figure);
    }
    return grid;
  }

  function renderNotes(notes) {
    const list = element('ul', null, 'monthly-notes');
    list.setAttribute('aria-label', 'Criterios e información del reporte');
    for (const note of notes || []) list.append(element('li', note));
    return list;
  }

  function renderTable(columns, rows) {
    const region = element('div', null, 'monthly-table-region');
    const table = element('table', null, 'monthly-table');
    const caption = element('caption', 'Registros del periodo');
    const header = document.createElement('thead');
    const headerRow = document.createElement('tr');
    for (const column of columns) {
      const cell = element('th', column.titulo);
      cell.scope = 'col';
      if (['moneda', 'numero', 'porcentaje'].includes(column.tipo.toLocaleLowerCase())) cell.className = 'is-numeric';
      headerRow.append(cell);
    }
    const detailHeader = element('th', 'Detalle');
    detailHeader.scope = 'col';
    headerRow.append(detailHeader);
    header.append(headerRow);
    const body = document.createElement('tbody');
    rows.forEach((row, index) => {
      const line = element('tr', null, 'monthly-data-row');
      for (const column of columns) {
        const value = row.valores?.[column.clave];
        const cell = element('td', format(value, column.tipo));
        cell.dataset.label = column.titulo;
        if (['moneda', 'numero', 'porcentaje'].includes(column.tipo.toLocaleLowerCase())) {
          cell.className = 'is-numeric';
          if (value !== null && Number(value) < 0) cell.classList.add('is-negative');
        }
        line.append(cell);
      }
      const actionCell = element('td', null, 'monthly-detail-action');
      actionCell.dataset.label = 'Detalle';
      const button = element('button', 'Ver detalle', 'monthly-table-button');
      button.type = 'button';
      button.setAttribute('aria-expanded', 'false');
      const detail = element('tr', null, 'monthly-expanded-row');
      detail.hidden = true;
      const detailCell = document.createElement('td');
      detailCell.colSpan = columns.length + 1;
      detailCell.id = `monthly-row-detail-${index}`;
      button.setAttribute('aria-controls', detailCell.id);
      const panel = element('div', null, 'monthly-expanded-content');
      panel.append(element('h3', 'Información del registro'));
      const values = document.createElement('dl');
      for (const column of columns) {
        const pair = document.createElement('div');
        pair.append(element('dt', column.titulo), element('dd', format(row.valores?.[column.clave], column.tipo)));
        values.append(pair);
      }
      panel.append(values);
      if (row.detalle) panel.append(element('p', row.detalle, 'monthly-origin-detail'));
      detailCell.append(panel);
      detail.append(detailCell);
      button.addEventListener('click', () => {
        detail.hidden = !detail.hidden;
        button.setAttribute('aria-expanded', String(!detail.hidden));
        button.textContent = detail.hidden ? 'Ver detalle' : 'Cerrar detalle';
      });
      actionCell.append(button);
      line.append(actionCell);
      body.append(line, detail);
    });
    table.append(caption, header, body);
    region.append(table);
    return region;
  }

  function renderContent(data, target) {
    const content = document.createDocumentFragment();
    if (data.indicadores?.length) content.append(renderIndicators(data.indicadores));
    if (data.graficos?.length) content.append(renderCharts(data.graficos));
    if (data.notas?.length) content.append(renderNotes(data.notas));
    if (data.columnas?.length && data.filas?.length) content.append(renderTable(data.columnas, data.filas));
    else if (data.columnas?.length) {
      const empty = element('div', null, 'monthly-empty');
      empty.append(element('strong', 'No hay registros para esta consulta.'), element('p', 'Prueba con otro mes, sucursal o filtro.'));
      content.append(empty);
    }
    target.replaceChildren(content);
  }

  async function requestData(section, pageNumber, signal) {
    const response = await fetch('/finanzas/reporte-mensual/datos?' + paramsFor(section, pageNumber), {
      cache: 'no-store', signal, headers: { Accept: 'application/json' }
    });
    if (response.redirected || response.status === 401) throw new Error('La sesión terminó. Vuelve a ingresar al sistema.');
    if (response.status === 403) throw new Error('Tu cuenta no tiene permiso para consultar este reporte o sucursal.');
    if (!response.ok) {
      const problem = await response.json().catch(() => null);
      throw new Error(problem?.message || (response.status === 400 ? 'Revisa los filtros de la consulta y vuelve a intentarlo.' : 'No se pudo consultar el reporte. Vuelve a intentarlo.'));
    }
    return response.json();
  }

  async function loadSummary() {
    summaryRequest?.abort();
    const controller = summaryRequest = new AbortController();
    const sequence = ++summarySequence;
    summaryContent.setAttribute('aria-busy', 'true');
    summaryStatus.className = 'monthly-status is-loading';
    summaryStatus.textContent = 'Consultando el resumen del mes…';
    try {
      const data = await requestData('control', 1, controller.signal);
      if (controller.signal.aborted || sequence !== summarySequence) return;
      renderContent(data, summaryContent);
      summaryStatus.className = 'monthly-status';
      summaryStatus.textContent = 'Consulta del mes completada · Horario de Guatemala';
    } catch (error) {
      if (controller.signal.aborted || sequence !== summarySequence) return;
      summaryStatus.className = 'monthly-status is-error';
      summaryStatus.textContent = error.message;
    } finally {
      if (sequence === summarySequence) summaryContent.setAttribute('aria-busy', 'false');
    }
  }

  async function loadDetail(pageNumber = 1) {
    detailRequest?.abort();
    const controller = detailRequest = new AbortController();
    const sequence = ++detailSequence;
    detailContent.setAttribute('aria-busy', 'true');
    detailStatus.className = 'monthly-status is-loading';
    detailStatus.textContent = 'Consultando la sección…';
    previous.disabled = true;
    next.disabled = true;
    try {
      const data = await requestData(selectedSection, pageNumber, controller.signal);
      if (controller.signal.aborted || sequence !== detailSequence || !dialog.open) return;
      renderContent(data, detailContent);
      document.getElementById('monthly-dialog-title').textContent = data.titulo || sectionNames.get(selectedSection);
      selectedPage = data.pagina || pageNumber;
      totalPages = Math.max(1, data.paginas || 1);
      previous.disabled = selectedPage <= 1;
      next.disabled = selectedPage >= totalPages;
      pagination.hidden = totalPages <= 1;
      document.getElementById('monthly-page-label').textContent = `Página ${selectedPage} de ${totalPages}`;
      detailStatus.className = 'monthly-status';
      detailStatus.textContent = data.columnas?.length
        ? `${number.format(data.total || 0)} registros encontrados · ${number.format(data.filas?.length || 0)} en esta página`
        : 'Indicadores calculados con los registros del periodo.';
    } catch (error) {
      if (controller.signal.aborted || sequence !== detailSequence || !dialog.open) return;
      detailStatus.className = 'monthly-status is-error';
      detailStatus.textContent = error.message;
    } finally {
      if (sequence === detailSequence) detailContent.setAttribute('aria-busy', 'false');
    }
  }

  function openSection(key, trigger) {
    if (!sectionNames.has(key)) return;
    const switching = selectedSection !== key;
    selectedSection = key;
    updateSectionControls();
    if (!dialog.open) {
      returnFocus = trigger || document.activeElement;
      dialog.showModal();
      page.classList.add('has-dialog');
    }
    if (switching) {
      detailContent.replaceChildren();
      pagination.hidden = true;
      dialogScroll.scrollTop = 0;
    }
    loadDetail(1);
  }

  tabButtons.forEach(button => button.addEventListener('click', () => openSection(button.dataset.monthlySection, button)));
  document.getElementById('monthly-dialog-close').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => {
    clearTimeout(debounce);
    detailRequest?.abort();
    detailSequence++;
    detailContent.setAttribute('aria-busy', 'false');
    page.classList.remove('has-dialog');
    if (returnFocus?.isConnected) returnFocus.focus({ preventScroll: true });
  });
  previous.addEventListener('click', () => { if (selectedPage > 1) loadDetail(selectedPage - 1); });
  next.addEventListener('click', () => { if (selectedPage < totalPages) loadDetail(selectedPage + 1); });

  detailForm.addEventListener('submit', event => {
    event.preventDefault();
    clearTimeout(debounce);
    if (!detailForm.reportValidity()) return;
    readFilters();
    loadDetail(1);
    loadSummary();
  });
  detailForm.addEventListener('reset', () => {
    clearTimeout(debounce);
    setTimeout(() => {
      for (const name of filterNames) detailForm.elements.namedItem(name).value = '';
      readFilters();
      loadDetail(1);
      loadSummary();
    }, 0);
  });
  detailForm.elements.namedItem('buscar').addEventListener('input', () => {
    clearTimeout(debounce);
    detailRequest?.abort();
    detailSequence++;
    detailStatus.className = 'monthly-status is-loading';
    detailStatus.textContent = 'Buscando registros…';
    debounce = setTimeout(() => {
      if (!detailForm.checkValidity()) return;
      readFilters();
      loadDetail(1);
      loadSummary();
    }, 300);
  });

  const existing = new URLSearchParams(location.search);
  for (const name of filterNames) {
    const field = detailForm.elements.namedItem(name);
    field.value = existing.get(name) || '';
  }
  if (/^\d{4}-\d{2}$/.test(page.dataset.month)) {
    const [year, month] = page.dataset.month.split('-').map(Number);
    const lastDay = new Date(Date.UTC(year, month, 0)).getUTCDate();
    for (const name of ['desde', 'hasta']) {
      const field = detailForm.elements.namedItem(name);
      field.min = page.dataset.month + '-01';
      field.max = page.dataset.month + '-' + String(lastDay).padStart(2, '0');
    }
    const label = new Intl.DateTimeFormat('es-GT', { month: 'long', year: 'numeric', timeZone: 'America/Guatemala' })
      .format(new Date(`${page.dataset.month}-01T12:00:00-06:00`));
    const branchSelect = document.getElementById('monthly-branch');
    const branchLabel = branchSelect.selectedOptions[0]?.textContent || '';
    document.getElementById('monthly-period-label').textContent = `${label} · ${branchLabel}`;
    document.getElementById('monthly-dialog-period').textContent = `${label} · ${branchLabel} · Quetzales (Q)`;
  }
  readFilters();
  updateSectionControls();
  if (page.querySelector('.monthly-error')) {
    summaryContent.setAttribute('aria-busy', 'false');
    summaryStatus.textContent = 'Corrige los filtros para consultar el reporte.';
  } else {
    loadSummary();
  }
})();
