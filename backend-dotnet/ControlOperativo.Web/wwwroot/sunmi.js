(() => {
  const panel = document.getElementById('sunmi-settings');
  if (!/Sistemi(?:Android\/2|Sunmi\/1)/.test(navigator.userAgent)) return;
  const key = branch => 'sistemi.sunmi.v1.' + branch;
  function settings(branch) {
    try { return JSON.parse(localStorage.getItem(key(branch))) || {}; }
    catch { return {}; }
  }
  function send(target, text, kind = 'kitchen') {
    if (window.prompt('sistemi-print', JSON.stringify({ target, text, kind })) !== 'queued')
      throw Error('No se pudo enviar la impresión a la terminal.');
  }
  const money = value => 'Q ' + Number(value || 0).toFixed(2);
  function ticket(sale, context, target) {
    const unpaid = Boolean(sale.noPagado);
    const lines = [context.sucursal, unpaid ? 'CUENTA NO PAGADA' : sale.tipoComprobante === 'FEL' ? 'CONSTANCIA FEL PENDIENTE' : 'TICKET DE VENTA',
      unpaid ? '*** NO PAGADO ***' : '', (unpaid ? 'Cuenta #' : '#') + sale.numero, sale.fechaComprobante, sale.mesaLabel || sale.modalidadLabel,
      'Cajero: ' + context.username, sale.cliente, 'NIT: ' + (sale.nit || 'CF'), '--------------------------------'];
    for (const i of sale.items) {
      lines.push(i.producto, i.complementoNombre, i.cantidad + ' x ' + money(i.precioUnitario) + ' = ' + money(i.subtotal));
    }
    if (unpaid && sale.descuentoMonto) lines.push('Subtotal: ' + money(sale.subtotal));
    if (sale.descuentoMonto) lines.push('Descuento: ' + money(sale.descuentoMonto));
    lines.push('TOTAL: ' + money(sale.total));
    if (unpaid) {
      lines.push('--------------------------------', '*** NO PAGADO ***', 'No es comprobante de pago');
      send(target, lines.filter(Boolean).join('\n'), 'sales');
      return;
    }
    lines.push(sale.formaPago);
    if (sale.formaPago === 'Efectivo') lines.push('Recibido: ' + money(sale.recibido), 'Vuelto: ' + money(sale.cambio));
    lines.push('Gracias por tu compra');
    send(target, lines.filter(Boolean).join('\n'), 'sales');
  }
  function kitchen(target, list) {
    for (const c of list) {
      const lines = ['COMANDA #' + c.numero, c.areaNombre, c.sucursal, c.mesaCodigo, c.cliente,
        new Date(c.creadoAt).toLocaleString('es-GT'), c.nota, '--------------------------------'];
      for (const i of c.items) {
        lines.push(i.cantidad + ' x ' + i.nombre, i.observaciones);
        for (const item of i.ingredientes || []) if (item.excluido) lines.push('  SIN ' + item.nombre);
      }
      send(target, lines.filter(Boolean).join('\n'));
    }
  }
  window.sistemiSunmi = { settings, ticket, kitchen };
  if (!panel) return;
  panel.hidden = false;
  const get = id => document.getElementById('sunmi-' + id);
  const saved = settings(panel.dataset.branch);
  const sales = get('sales'), prep = get('prep'), ip = get('ip'), status = get('status');
  const salesIp = get('sales-ip');
  const destinations = [[sales, salesIp, saved.sales], [prep, ip, saved.kitchen]];
  function scan(initial = false) {
    const devices = JSON.parse(window.prompt('sistemi-print', '{"devices":true}') || '{}');
    for (const [select, field, stored] of destinations) {
      let selected = initial ? stored || '' : select.value;
      if (selected.includes('.')) {
        field.value = selected;
        selected = 'ip';
      }
      select.options.length = 2;
      for (const [address, name] of Object.entries(devices)) select.add(new Option(name, address));
      if (selected && selected !== 'ip' && !devices[selected])
        select.add(new Option(selected + ' (sin detectar)', selected));
      select.value = selected;
      select.onchange = () => { field.parentElement.hidden = select.value !== 'ip'; };
      select.onchange();
    }
    status.textContent = 'Conecta la impresora USB o vincula la Bluetooth en Android y vuelve a buscar. Para red, ingresa la IP.';
  }
  get('scan').onclick = () => scan();
  function targetFor(select, field) {
    if (select.value !== 'ip') return select.value;
    const address = field.value.trim();
    if (!/^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)/.test(address) ||
        !/^\d{1,3}(\.\d{1,3}){3}$/.test(address) || address.split('.').some(n => Number(n) > 255))
      throw Error('Indica una IP de red local válida, sin puerto.');
    return address;
  }
  panel.addEventListener('click', event => {
    const action = event.target.dataset.sunmiAction;
    if (!action) return;
    try {
      if (action === 'save') {
        localStorage.setItem(key(panel.dataset.branch), JSON.stringify({sales:targetFor(sales, salesIp), kitchen:targetFor(prep, ip)}));
        status.textContent = 'Selección guardada en esta terminal. Abre de nuevo el POS.';
      } else {
        const target = action === 'sales' ? targetFor(sales, salesIp) : targetFor(prep, ip);
        if (!target) throw Error('Elige una impresora en esta terminal para probarla.');
        send(target, 'SISTEMI · PRUEBA ' + (action === 'sales' ? 'DE VENTA' : 'DE COCINA') + '\n' + new Date().toLocaleString('es-GT'), action);
        status.textContent = 'Prueba enviada. Comprueba que salió el papel.';
      }
    } catch (error) { status.textContent = error.message; }
  });
  scan(true);
})();
