(() => {
  const dialog = document.getElementById('kitchen-history-dialog');
  if (!dialog) return;
  const byId = id => document.getElementById('kitchen-history-' + id);
  const area = byId('area'), results = byId('results'), period = byId('period');
  const prev = byId('prev'), next = byId('next');
  const format = new Intl.DateTimeFormat('es-GT', { timeZone: 'America/Guatemala', dateStyle: 'short', timeStyle: 'short' });
  const date = value => value ? format.format(new Date(value)) : '—';
  const element = (tag, value) => { const node = document.createElement(tag); node.textContent = value; return node; };
  let page = 1, sequence = 0, signature = '', interval;
  const selectedArea = () => area?.value || '';
  async function load() {
    const request = ++sequence;
    const params = new URLSearchParams({ pagina: String(page), areaId: selectedArea() });
    try {
      const response = await fetch('/cocina/historial?' + params, { cache: 'no-store' });
      if (!response.ok || response.redirected) throw Error();
      const data = await response.json();
      if (request !== sequence || !dialog.open) return;
      period.textContent = data.periodo === 'Dia' ? 'Periodo: día actual · Guatemala' : 'Periodo: últimas ' + data.horas + ' horas';
      if (area) byId('title').textContent = 'Historial de ' + area.selectedOptions[0].textContent;
      const current = JSON.stringify(data.comandas);
      if (current !== signature) {
        signature = current;
        results.replaceChildren();
        for (const c of data.comandas) {
          const card = document.createElement('article');
          card.append(element('h3', 'Orden #' + c.numero));
          card.append(element('p', (c.modalidad === 'Mesa' ? 'Mesa ' + c.mesa : c.modalidad) + ' · ' + c.estacion));
          card.append(element('p', c.productos || 'Sin productos registrados'));
          card.append(element('p', 'Estado: ' + c.estado + (c.responsable ? ' · ' + c.responsable : '')));
          card.append(element('p', 'Envío: ' + date(c.enviada) + ' · Recepción: ' + (c.recibida ? date(c.recibida) : 'Sin confirmar')));
          card.append(element('p', 'Lista: ' + date(c.lista) + ' · Entregada: ' + date(c.entregada)));
          const detail = document.createElement('details');
          detail.append(element('summary', 'Ver cambios de estado'));
          const content = document.createElement('div');
          detail.append(content);
          let loaded = false;
          detail.addEventListener('toggle', async () => {
            if (!detail.open || loaded) return;
            content.textContent = 'Cargando…';
            try {
              const q = new URLSearchParams({ areaId: selectedArea() });
              const r = await fetch('/cocina/historial/' + encodeURIComponent(c.id) + '/eventos?' + q, { cache: 'no-store' });
              if (!r.ok || r.redirected) throw Error();
              const events = await r.json();
              content.replaceChildren(...events.map(e => element('p', e.tipo + ' · ' + date(e.fecha) + ' · ' + e.usuario)));
              loaded = true;
            } catch { content.textContent = 'No se pudo cargar. Cierra y abre para reintentar.'; }
          });
          card.append(detail);
          results.append(card);
        }
        if (!data.comandas.length) results.append(element('p', 'No hay comandas en este periodo.'));
      }
      prev.disabled = page <= 1;
      next.disabled = !data.hayMas;
      byId('page').textContent = 'Página ' + page;
    } catch {
      if (request === sequence && dialog.open) period.textContent = 'No se pudo consultar el historial. Se reintentará automáticamente.';
    }
  }
  document.querySelectorAll('[data-kitchen-history]').forEach(button => button.addEventListener('click', () => {
    page = 1; signature = ''; results.replaceChildren(); period.textContent = 'Cargando…';
    dialog.showModal(); void load();
    interval = setInterval(() => void load(), 60000);
  }));
  byId('close').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => { clearInterval(interval); sequence++; });
  area?.addEventListener('change', () => { page = 1; signature = ''; results.replaceChildren(); void load(); });
  prev.addEventListener('click', () => { if (page > 1) { page--; signature = ''; void load(); } });
  next.addEventListener('click', () => { page++; signature = ''; void load(); });
})();
