import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import Swal from 'sweetalert2';
import { crearVentaPOS, getContextoPOS, listProductos, crearProductoRapidoPOS } from '../../services/data';
import { useSucursales } from '../../hooks/useSucursales';
import './POS.css';

const money = (v) => `Q ${Number(v || 0).toFixed(2)}`;
const fechaCorta = (value) => value ? String(value).slice(0, 10).split('-').reverse().join('/') : '—';
const opId = () => typeof crypto !== 'undefined' && crypto.randomUUID
  ? crypto.randomUUID() : `pos-${Date.now()}-${Math.random().toString(36).slice(2, 12)}`;
const escapeHtml = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const tipoNombre = { Transformado: 'Preparado · transformado', NoTransformado: 'Directo · no transformado', Insumo: 'Insumo' };
const METODOS_PAGO = [
  { id: 'Efectivo', icono: '▣', ayuda: 'Pago en caja' },
  { id: 'Tarjeta', icono: '▤', ayuda: 'Débito o crédito' },
  { id: 'Transferencia', icono: '⇄', ayuda: 'Pago bancario' },
  { id: 'PedidosYa', icono: '◉', ayuda: 'Pedido de app' },
];
const MOTIVOS_SUGERIDOS = [
  'Existencia física disponible pendiente de ingreso',
  'Compra del turno pendiente de registrar',
  'Receta pendiente de configurar',
  'Producto sin precio en el catálogo',
  'Diferencia física de inventario',
];

function ProductImage({ product, compact = false }) {
  const [fallo, setFallo] = useState(false);
  const src = product?.imagenUrl || product?.fotoUrl || product?.imageUrl || product?.imagen || '';
  return <span className={`pos-product-image${compact ? ' pos-product-image--compact' : ''}`}>
    {src && !fallo
      ? <img src={src} alt={product.nombre || 'Producto'} loading="lazy" onError={() => setFallo(true)} />
      : <span className="pos-product-image-placeholder" aria-label="Fotografía no disponible">
        <i className="bx bx-image" aria-hidden="true" /><small>Fotografía no disponible</small>
      </span>}
  </span>;
}

export default function POS({ embedded = false, onCambioVentas }) {
  const [data, setData] = useState(null);
  const [q, setQ] = useState('');
  const [categoria, setCategoria] = useState('');
  const [cart, setCart] = useState([]);
  const [metodo, setMetodo] = useState('Efectivo');
  const [recibido, setRecibido] = useState('');
  const [cliente, setCliente] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [inventarioAbierto, setInventarioAbierto] = useState(false);
  const [inventario, setInventario] = useState([]);
  const [inventarioBusy, setInventarioBusy] = useState(false);
  const [inventarioQ, setInventarioQ] = useState('');
  const [inventarioTipo, setInventarioTipo] = useState('');
  const [motivoIncidencia, setMotivoIncidencia] = useState(MOTIVOS_SUGERIDOS[0]);
  const [confirmarDisponibilidad, setConfirmarDisponibilidad] = useState(false);
  const [ticketVenta, setTicketVenta] = useState(null);
  const [pedidoAbierto, setPedidoAbierto] = useState(false);
  const sucursales = useSucursales();
  const sucursalTicket = sucursales.find((s) => s.id === data?.apertura?.sucursalId);
  const searchRef = useRef(null);

  const load = useCallback(() => getContextoPOS()
    .then((d) => { setData(d); setError(''); onCambioVentas?.(d.ventas || {}); })
    .catch((e) => setError(e.message || 'No se pudo cargar el punto de venta.')), [onCambioVentas]);
  useEffect(() => { load(); }, [load]);
  useEffect(() => {
    const atajoBusqueda = (event) => {
      const tag = event.target?.tagName?.toLowerCase();
      if (event.key === '/' && !event.ctrlKey && !event.metaKey && !['input', 'textarea', 'select'].includes(tag)) {
        event.preventDefault(); searchRef.current?.focus();
      }
    };
    window.addEventListener('keydown', atajoBusqueda);
    return () => window.removeEventListener('keydown', atajoBusqueda);
  }, []);
  useEffect(() => {
    if (!pedidoAbierto) return undefined;
    const bodyOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    const cerrarConEscape = (event) => { if (event.key === 'Escape') setPedidoAbierto(false); };
    window.addEventListener('keydown', cerrarConEscape);
    return () => {
      document.body.style.overflow = bodyOverflow;
      window.removeEventListener('keydown', cerrarConEscape);
    };
  }, [pedidoAbierto]);

  const productos = useMemo(() => {
    const term = q.trim().toLowerCase();
    return (data?.productos || []).filter((p) => (!categoria || p.categoria === categoria)
      && (!term || `${p.nombre} ${p.codigo} ${p.codigoBarras} ${p.categoria}`.toLowerCase().includes(term)));
  }, [data, q, categoria]);

  const stockVenta = (p) => Number(p.existenciaVenta ?? p.existencia ?? 0);
  const permiteFaltante = (p) => p.permiteFaltante !== false;
  const precioItem = (item) => Number(item.precioUnitario ?? item.producto.precioVenta ?? 0);
  const requiereConfirmacionFisica = cart.some((i) => i.cantidad > stockVenta(i.producto) || i.producto.recetaPendiente);
  const total = Math.round(cart.reduce((s, i) => s + precioItem(i) * i.cantidad, 0) * 100) / 100;
  const montoRecibido = Number(recibido || 0);
  const vuelto = Math.round(Math.max(0, montoRecibido - total) * 100) / 100;

  const requiereAutorizacionItem = (item) => {
    const stock = stockVenta(item.producto);
    const sinPrecioCatalogo = Number(item.producto.precioVenta) <= 0;
    const recetaPendiente = Boolean(item.producto.recetaPendiente);
    return item.cantidad > stock || sinPrecioCatalogo || recetaPendiente || item.precioExcepcional;
  };

  const insertarAlPedido = (producto, cantidadAgregar = 1, precioOverride = null) => {
    setConfirmarDisponibilidad(false);
    const precioFinal = precioOverride != null ? Number(precioOverride) : Number(producto.precioVenta || 0);
    setCart((actual) => {
      const existente = actual.find((i) => i.producto.id === producto.id);
      if (existente) {
        return actual.map((i) => i.producto.id === producto.id ? {
          ...i,
          cantidad: Math.round((i.cantidad + cantidadAgregar) * 1000) / 1000,
          precioUnitario: precioFinal > 0 ? precioFinal : i.precioUnitario,
          guardarPrecioEnCatalogo: false,
          precioExcepcional: i.precioExcepcional || Number(producto.precioVenta) <= 0 || (Number(producto.precioVenta) > 0 && precioFinal !== Number(producto.precioVenta)),
        } : i);
      }
      return [...actual, {
        producto: precioFinal > 0 ? { ...producto, precioVenta: precioFinal } : producto,
        cantidad: cantidadAgregar,
        precioUnitario: precioFinal,
        guardarPrecioEnCatalogo: false,
        precioExcepcional: Number(producto.precioVenta) <= 0 || (Number(producto.precioVenta) > 0 && precioFinal !== Number(producto.precioVenta)),
      }];
    });
  };

  const abrirModalAutorizacionProducto = async (producto) => {
    const { isConfirmed, value } = await Swal.fire({
      title: 'Producto sin precio',
      icon: 'info',
      width: 440,
      html: `<div class="pos-auth-modal"><div class="pos-auth-product-banner"><strong>${escapeHtml(producto.nombre)}</strong><span>El catálogo todavía no tiene precio configurado</span></div><label class="pos-request-label" for="pos-auth-price">Precio unitario para esta venta (Q)</label><input id="pos-auth-price" class="swal2-input" type="number" min="0.01" step="0.01" placeholder="Ej. 15.00"><p class="pos-auth-subtitle">Se registrará una incidencia para administración. El precio no se cambiará en el catálogo.</p></div>`,
      showCancelButton: true,
      confirmButtonText: 'Agregar al pedido',
      cancelButtonText: 'Cancelar',
      focusConfirm: false,
      didOpen: () => document.getElementById('pos-auth-price')?.focus(),
      preConfirm: () => {
        const precio = Number(document.getElementById('pos-auth-price')?.value || 0);
        if (!Number.isFinite(precio) || precio <= 0) {
          Swal.showValidationMessage('Ingresa un precio mayor a Q 0.00 para poder cobrar.');
          return false;
        }
        return precio;
      },
    });
    if (isConfirmed && Number(value) > 0) insertarAlPedido(producto, 1, Number(value), false);
  };

  const agregar = async (producto) => {
    if (Number(producto.precioVenta) <= 0) {
      await abrirModalAutorizacionProducto(producto);
      return;
    }
    insertarAlPedido(producto);
  };

  const setCantidad = (id, value) => {
    setConfirmarDisponibilidad(false);
    const n = Number(value);
    setCart((actual) => actual.map((i) => i.producto.id !== id ? i : {
      ...i, cantidad: Math.max(0, Math.min(Number.isFinite(n) ? n : 0, permiteFaltante(i.producto) ? 999999 : stockVenta(i.producto))),
    }).filter((i) => i.cantidad > 0));
  };
  const imprimirTicket = async (venta = ticketVenta) => {
    if (!venta) return;
    const logoUrl = sucursalTicket?.logoUrl || null;
    const filas = (venta.items || []).map((item) => `<tr><td class="item-name">${escapeHtml(item.producto)}</td><td>${Number(item.cantidad)}</td><td>${money(item.precioUnitario)}</td><td>${money(item.subtotal)}</td></tr>`).join('');
    const anchoMm = 80;
    const ventana = window.open('', '_blank', 'width=420,height=760');
    if (!ventana) { Swal.fire('Permite las ventanas emergentes', 'El navegador bloqueó la impresión del ticket.', 'info'); return; }
    ventana.document.write(`<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Ticket #${Number(venta.numero)}</title><style>
      :root{--paper:${anchoMm}mm;--ink:#111827;--muted:#536273;--line:#9ca3af}*{box-sizing:border-box}html,body{width:var(--paper);margin:0;padding:0;background:#fff;color:var(--ink);font-family:Arial,Helvetica,sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}body{font-size:11px;line-height:1.3}.ticket{width:var(--paper);padding:3mm 3mm 5mm;margin:0 auto}.brand{text-align:center;padding:1mm 0 3mm;border-bottom:1px dashed var(--line)}.logo{display:block;width:auto;max-width:38mm;height:auto;max-height:20mm;object-fit:contain;margin:0 auto 2mm}.brand h1{margin:0;font-size:16px;line-height:1.15;overflow-wrap:anywhere}.brand .subtitle{margin:1mm 0 0;color:var(--muted);font-size:10px;font-weight:700;letter-spacing:.08em;text-transform:uppercase}.meta{display:grid;gap:1.2mm;padding:2.5mm 0;border-bottom:1px dashed var(--line)}.meta div{display:flex;justify-content:space-between;gap:3mm}.meta span{color:var(--muted)}.meta b{text-align:right;overflow-wrap:anywhere}table{width:100%;border-collapse:collapse;table-layout:fixed;font-size:${anchoMm === 58 ? '8.5px' : '10px'}}thead{border-bottom:1px solid #374151}th{padding:2mm .5mm 1.5mm;font-size:${anchoMm === 58 ? '7.5px' : '9px'};color:var(--muted);text-transform:uppercase;letter-spacing:.02em}td{padding:1.6mm .5mm;border-bottom:1px dotted #d1d5db;text-align:right;vertical-align:top}th:first-child,td:first-child{text-align:left;width:${anchoMm === 58 ? '39%' : '43%'}}th:nth-child(2),td:nth-child(2){width:13%}th:nth-child(3),td:nth-child(3){width:22%}th:nth-child(4),td:nth-child(4){width:25%}.item-name{overflow-wrap:anywhere;font-weight:600}.totals{display:grid;gap:1.5mm;padding:2.5mm 0;border-bottom:1px dashed var(--line)}.totals div{display:flex;justify-content:space-between;gap:3mm}.totals span{color:var(--muted)}.totals b{text-align:right}.totals .grand{align-items:baseline;padding-bottom:1.5mm;border-bottom:1px solid #374151}.totals .grand span{font-size:12px;font-weight:800;color:var(--ink);text-transform:uppercase;letter-spacing:.04em}.totals .grand b{font-size:20px;line-height:1}.note{text-align:center;padding-top:3mm;color:var(--muted);font-size:9px}.note strong{display:block;margin-bottom:1mm;color:var(--ink);font-size:10px}.foot{margin-top:2.5mm;text-align:center;font-size:8px;color:#6b7280}@page{size:${anchoMm}mm auto;margin:0}@media print{html,body{width:${anchoMm}mm}.ticket{width:${anchoMm}mm;padding:2mm 2.5mm 4mm}}
      </style></head><body><main class="ticket"><header class="brand">${logoUrl ? `<img class="logo" src="${escapeHtml(logoUrl)}" alt="Logo de ${escapeHtml(venta.sucursal || data.apertura.sucursal)}">` : ''}<h1>${escapeHtml(venta.sucursal || data.apertura.sucursal)}</h1><p class="subtitle">Ticket de venta</p></header><section class="meta"><div><span>No. de ticket</span><b>#${Number(venta.numero)}</b></div><div><span>Fecha</span><b>${new Date(venta.createdAt || venta.fecha).toLocaleString('es-GT',{dateStyle:'short',timeStyle:'short'})}</b></div><div><span>Atendió</span><b>${escapeHtml(venta.cajero || data.apertura.username)}</b></div>${venta.cliente ? `<div><span>Cliente</span><b>${escapeHtml(venta.cliente)}</b></div>` : ''}</section><table><thead><tr><th>Producto</th><th>Cant.</th><th>Precio</th><th>Importe</th></tr></thead><tbody>${filas}</tbody></table><section class="totals"><div class="grand"><span>Total</span><b>${money(venta.total)}</b></div><div><span>Forma de pago</span><b>${escapeHtml(venta.formaPago || metodo)}</b></div>${venta.formaPago === 'Efectivo' ? `<div><span>Efectivo recibido</span><b>${money(venta.recibido)}</b></div><div><span>Vuelto entregado</span><b>${money(venta.cambio)}</b></div>` : ''}</section><footer class="note"><strong>¡Gracias por tu compra!</strong>Vuelve pronto</footer><div class="foot">${escapeHtml(venta.sucursal || data.apertura.sucursal)} · ${new Date(venta.createdAt || venta.fecha).toLocaleDateString('es-GT')}</div></main><script>const img=document.querySelector('.logo');let done=false;const finish=()=>{if(done)return;done=true;setTimeout(()=>window.close(),300)};window.onafterprint=finish;const printNow=()=>setTimeout(()=>window.print(),250);if(img&&!img.complete){img.onload=printNow;img.onerror=printNow;setTimeout(printNow,1500)}else printNow();</script></body></html>`);
    ventana.document.close();
  };

  const verInventario = async () => {
    if (!data?.apertura?.sucursalId) return;
    setInventarioAbierto(true);
    setInventarioBusy(true);
    try { setInventario(await listProductos(data.apertura.sucursalId)); }
    catch (e) { setInventarioAbierto(false); Swal.fire('No se pudo consultar el inventario', e.message, 'error'); }
    finally { setInventarioBusy(false); }
  };

  const inventarioVisible = useMemo(() => {
    const term = inventarioQ.trim().toLowerCase();
    return inventario.filter((p) => (!inventarioTipo || p.tipo === inventarioTipo)
      && (!term || `${p.nombre} ${p.codigo} ${p.categoria}`.toLowerCase().includes(term)));
  }, [inventario, inventarioQ, inventarioTipo]);

  const solicitarProducto = async () => {
    if (busy || !data?.apertura) return;
    const { value } = await Swal.fire({
      title: 'Producto rápido',
      html: `<div class="pos-quick-form"><label for="pos-quick-name">Nombre del producto<input id="pos-quick-name" maxlength="200" value="${escapeHtml(q.trim())}" placeholder="Ej. Lucas Muecas" autocomplete="off"></label><div class="pos-quick-row"><label for="pos-quick-price">Precio de venta (Q)<input id="pos-quick-price" type="number" min="0.01" step="0.01" placeholder="0.00" inputmode="decimal"></label><label for="pos-quick-stock">Unidades disponibles<input id="pos-quick-stock" type="number" min="1" max="1000000" step="1" placeholder="Cantidad física" inputmode="numeric"></label></div><p>Disponible para vender de inmediato, sin aprobación administrativa. Registra las unidades que tienes físicamente en esta sucursal.</p></div>`,
      showCancelButton: true, confirmButtonText: 'Crear y agregar al pedido', cancelButtonText: 'Cancelar',
      focusConfirm: false, didOpen: () => document.getElementById('pos-quick-name')?.focus(),
      preConfirm: () => {
        const nombre = document.getElementById('pos-quick-name').value.trim();
        const precioVenta = Number(document.getElementById('pos-quick-price').value);
        const cantidad = Number(document.getElementById('pos-quick-stock').value);
        if (!nombre) return Swal.showValidationMessage('Escribe el nombre del producto.');
        if (!Number.isFinite(precioVenta) || precioVenta <= 0 || Math.abs(precioVenta*100-Math.round(precioVenta*100))>0.0001) return Swal.showValidationMessage('Ingresa un precio válido con máximo dos decimales.');
        if (!Number.isInteger(cantidad) || cantidad < 1 || cantidad > 1000000) return Swal.showValidationMessage('Ingresa las unidades disponibles, entre 1 y 1,000,000.');
        return { nombre, precioVenta, cantidad };
      },
    });
    if (!value) return;
    setBusy(true);
    try {
      const producto = await crearProductoRapidoPOS(value);
      await load();
      setQ(''); setCategoria('');
      insertarAlPedido(producto);
      Swal.fire({ icon: 'success', title: 'Producto agregado al pedido', toast: true, position: 'top-end', timer: 1800, showConfirmButton: false });
    } catch (e) { Swal.fire('No se pudo agregar', e.message || 'Intenta de nuevo.', 'error'); }
    finally { setBusy(false); }
  };

  const cobrar = async () => {
    if (!cart.length || busy) return;
    const itemSinPrecio = cart.find((i) => precioItem(i) <= 0);
    if (itemSinPrecio) {
      await abrirModalAutorizacionProducto(itemSinPrecio.producto);
      return;
    }
    setBusy(true);
    try {
      const payload = {
        operacionId: opId(),
        formaPago: metodo,
        recibido: metodo === 'Efectivo' ? Number(recibido || total) : total,
        cliente,
        items: cart.map((i) => ({
          productoId: i.producto.id,
          cantidad: i.cantidad,
          precioUnitario: precioItem(i),
        })),
        motivoIncidencia,
        confirmacionFisica: confirmarDisponibilidad,
      };
      const venta = await crearVentaPOS(payload);
      const ticket = { ...venta, sucursal: data.apertura.sucursal, cajero: data.apertura.username, fecha: new Date().toISOString(), formaPago: metodo, items: venta.items?.length ? venta.items : cart.map(i => ({ producto: i.producto.nombre, cantidad: i.cantidad, precioUnitario: precioItem(i), subtotal: precioItem(i) * i.cantidad })) };
      setCart([]);
      setRecibido('');
      setCliente('');
      setConfirmarDisponibilidad(false);
      setPedidoAbierto(false);
      await load();
      setTicketVenta(ticket);
      const detalleFaltantes = (venta.faltantes || []).map((f) => f.precioExcepcional
        ? `<li>${escapeHtml(f.producto)}: ${escapeHtml(f.insumo)}</li>`
        : f.recetaIncompleta
          ? `<li>${escapeHtml(f.producto)}: vendido con receta pendiente de confirmar</li>`
          : f.productoFaltante
            ? `<li>${escapeHtml(f.producto)}: se vendió con faltante de ${Number(f.faltante).toFixed(3)} ${escapeHtml(f.unidad || '')}</li>`
            : `<li>${escapeHtml(f.producto)} · ${escapeHtml(f.insumo)}: faltó ${Number(f.faltante).toFixed(3)} ${escapeHtml(f.unidad || '')}</li>`).join('');
      const resultadoCobro = await Swal.fire({
        icon: 'success',
        title: `Venta #${venta.numero} facturada`,
        html: `<strong>${money(venta.total)}</strong>${venta.cambio ? `<br/>Vuelto: ${money(venta.cambio)}` : ''}${venta.incidenciaGenerada ? `<p class="pos-success-note">La venta quedó registrada y administración recibió la incidencia.<br/><small>${escapeHtml(venta.autorizacionMotivo || motivoIncidencia)}</small></p><ul class="pos-shortage-list">${detalleFaltantes}</ul>` : ''}`,
        showDenyButton: true,
        confirmButtonText: 'Nueva venta',
        denyButtonText: 'Imprimir ticket',
      });
      if (resultadoCobro.isDenied) imprimirTicket(ticket);
    } catch (e) {
      Swal.fire('No se pudo completar la venta', e.message || 'Verifica la caja, el precio y las existencias.', 'error');
      await load();
    } finally { setBusy(false); }
  };

  if (error) return <main className="pos-page"><div className="pos-alert" role="alert">{error}<button onClick={load}>Reintentar</button></div></main>;
  if (!data) return <main className="pos-page"><p className="pos-loading">Cargando punto de venta…</p></main>;
  if (!data.apertura) return <main className="pos-page"><section className="pos-no-cash">
    <div className="pos-mark">S</div><p className="pos-kicker">PUNTO DE VENTA</p><h1>Abre tu caja para comenzar</h1>
    <p>Las ventas se guardan en el turno y descuentan las existencias de tu sucursal.</p><Link to="/Finanzas/Caja">Ir a caja</Link>
  </section></main>;

  return <main className="pos-page">
    <header className="pos-top">
      <div className="pos-heading"><p className="pos-kicker">{data.apertura.sucursal}</p><h1>{embedded ? 'Venta' : 'Punto de venta'}</h1></div>
      <div className="pos-top-actions">
        <div className="pos-shift"><small>Ventas del turno</small><strong>{money(data.ventas?.total)}</strong><span>{data.ventas?.cantidad || 0} ventas</span></div>
        <button type="button" className="pos-utility" onClick={verInventario}>Ver inventario</button>
        <button type="button" className="pos-utility" onClick={solicitarProducto} disabled={busy}>+ Producto rápido</button>
        {!embedded && <Link className="pos-utility" to="/Finanzas/Caja?tab=compras">Compras y gastos</Link>}
        {!embedded && <Link className="pos-utility pos-utility--primary" to="/Finanzas/Caja?tab=compras">Cerrar turno</Link>}
      </div>
    </header>

    {!embedded && <section className="pos-register-bar" aria-label="Datos del turno" aria-live="polite">
      <div><span>Fecha</span><strong>{fechaCorta(data.apertura.fecha)}</strong></div>
      <div><span>Turno</span><strong>{data.apertura.turnoId}</strong></div>
      <div><span>Hora de apertura</span><strong>{new Date(data.apertura.inicioAt).toLocaleTimeString('es-GT',{hour:'2-digit',minute:'2-digit'})}</strong></div>
      <div><span>Efectivo inicial</span><strong>{money(data.apertura.efectivoInicial)}</strong></div>
    </section>}

    <div className="pos-workspace">
      <div className="pos-search-row">
        <label className="pos-search"><span aria-hidden="true">⌕</span><input ref={searchRef} autoFocus value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => { if (e.key === 'Enter' && productos.length === 1) agregar(productos[0]); }} placeholder="Buscar producto o escanear código…"/><kbd>/</kbd></label>
      </div>

      <nav className="pos-categories" aria-label="Categorías del menú">
        <button type="button" aria-pressed={!categoria} className={!categoria ? 'selected' : ''} onClick={() => setCategoria('')}><i className="bx bx-grid-alt" aria-hidden="true"/><span>Todos</span></button>
        {(data.categorias || []).map((c) => <button type="button" key={c.id} aria-pressed={categoria === c.nombre} className={categoria === c.nombre ? 'selected' : ''} onClick={() => setCategoria(c.nombre)}><i className="bx bx-category" aria-hidden="true"/><span>{c.nombre}</span></button>)}
      </nav>

      <section className="pos-product-grid" aria-label="Productos disponibles">
        {productos.map((p) => {
          const stock = stockVenta(p);
          const sinPrecio = Number(p.precioVenta) <= 0;
          const sinStock = stock <= 0 && permiteFaltante(p);
          const requiereAuth = sinStock || sinPrecio || p.recetaPendiente;
          return <button type="button" key={p.id} className={`pos-product ${requiereAuth ? 'pos-product--auth' : ''}`} disabled={stock <= 0 && !permiteFaltante(p)} onClick={() => agregar(p)}>
            <ProductImage product={p}/>
            <span className="pos-product-content">
              <span className="pos-product-cat">{p.categoria || 'Sin categoría'} · {tipoNombre[p.tipo] || 'Producto'}</span>
              <strong>{p.nombre}</strong>
              {p.datosPrueba && <span className="pos-product-demo-tag">DATOS DE PRUEBA</span>}
              <span className={`pos-product-price ${sinPrecio ? 'pos-product-price--pending' : ''}`}>
                {sinPrecio ? 'Precio pendiente · asignar al agregar' : money(p.precioVenta)}
              </span>
              <small className={requiereAuth ? 'pos-stock-auth' : stock <= 0 ? 'pos-stock-empty' : ''}>
                {p.recetaPendiente
                  ? 'Receta pendiente · se avisará a administración'
                  : sinStock
                    ? (p.tipo === 'Transformado' ? 'Sin insumos · se avisará a administración' : 'Sin existencias · se avisará a administración')
                    : stock <= 0
                      ? 'Agotado · sin existencias'
                      : `Disponible ${stock} ${p.unidad}`}
              </small>
            </span>
          </button>;
        })}
        {!productos.length && <div className="pos-empty"><strong>No encontramos productos</strong><span>Prueba otra búsqueda o agrega un producto rápido para venderlo ahora.</span><button type="button" onClick={solicitarProducto}>Agregar producto rápido</button></div>}
      </section>

      <div className={`pos-order-host${pedidoAbierto ? ' is-open' : ''}`} role={pedidoAbierto ? 'dialog' : undefined} aria-modal={pedidoAbierto ? 'true' : undefined} aria-label={pedidoAbierto ? 'Orden de venta' : undefined} onMouseDown={(e) => { if (e.target === e.currentTarget) setPedidoAbierto(false); }}>
      <aside className="pos-checkout" id="pos-checkout">
        <div className="pos-cart-title"><div><p className="pos-kicker">VENTA ACTUAL</p><h2 id="pos-order-title">Orden</h2></div>
          <div className="pos-cart-title-actions"><button type="button" className="pos-clear" disabled={!cart.length} onClick={() => { setCart([]); setConfirmarDisponibilidad(false); }}>Limpiar</button><button type="button" className="pos-drawer-close" onClick={() => setPedidoAbierto(false)} aria-label="Cerrar orden">×</button></div></div>

        <div className="pos-cart-items">
          {cart.map((i) => {
            const unitPrice = precioItem(i);
            const necesitaAuth = requiereAutorizacionItem(i);
            return <div className="pos-cart-item" key={i.producto.id}>
              <ProductImage product={i.producto} compact/>
              <div className="pos-cart-description">
                <strong>{i.producto.nombre}</strong>
                <small className={necesitaAuth ? 'pos-stock-auth' : ''}>
                  {money(unitPrice)} c/u · {necesitaAuth
                    ? 'se reportará a administración'
                    : `disponible ${stockVenta(i.producto)} ${i.producto.unidad}`}
                </small>
                {i.producto.datosPrueba && <small className="pos-cart-demo-note">Precio y stock de prueba</small>}
              </div>
              <div className="pos-quantity-control" aria-label={`Cantidad de ${i.producto.nombre}`}>
                <button type="button" aria-label={`Disminuir ${i.producto.nombre}`} onClick={() => setCantidad(i.producto.id, i.cantidad - 1)}>−</button>
                <input type="number" min="0" max={permiteFaltante(i.producto) ? undefined : stockVenta(i.producto)} step="0.001" value={i.cantidad} onChange={(e) => setCantidad(i.producto.id, e.target.value)} aria-label={`Unidades de ${i.producto.nombre}`}/>
                <button type="button" aria-label={`Aumentar ${i.producto.nombre}`} onClick={() => setCantidad(i.producto.id, i.cantidad + 1)}>+</button>
              </div>
              <b className="pos-cart-line-total">{money(unitPrice * i.cantidad)}</b>
              <button type="button" className="pos-remove-item" aria-label={`Quitar ${i.producto.nombre}`} onClick={() => setCantidad(i.producto.id, 0)}><i className="bx bx-trash" aria-hidden="true"/></button>
            </div>;
          })}
          {!cart.length && <div className="pos-cart-empty">Selecciona productos para agregarlos al pedido. Si falta stock o receta, puedes continuar y administración recibirá el aviso.</div>}
        </div>

        {requiereConfirmacionFisica && <label className={`pos-availability-confirm ${confirmarDisponibilidad ? 'is-confirmed' : ''}`}><input type="checkbox" checked={confirmarDisponibilidad} onChange={(e) => setConfirmarDisponibilidad(e.target.checked)}/><span className="pos-confirm-icon" aria-hidden="true">✓</span><span className="pos-confirm-copy"><b>Verifiqué la disponibilidad física</b><small>Confirma con cocina o bodega. El faltante o receta pendiente se reportará a administración.</small></span></label>}

        <div className="pos-payment">
          {cart.some(requiereAutorizacionItem) && <label>Motivo para administración<select value={motivoIncidencia} onChange={(e) => setMotivoIncidencia(e.target.value)}>{MOTIVOS_SUGERIDOS.map((m) => <option key={m}>{m}</option>)}</select></label>}
          <label>Cliente (opcional)<input value={cliente} maxLength={160} onChange={(e) => setCliente(e.target.value)} placeholder="Nombre del cliente"/></label>
          <fieldset className="pos-method-field"><legend>Forma de pago</legend><div className="pos-method-grid" role="group" aria-label="Selecciona la forma de pago">{METODOS_PAGO.map((opcion) => <button key={opcion.id} type="button" className={`pos-method-button ${metodo === opcion.id ? 'is-selected' : ''}`} aria-pressed={metodo === opcion.id} onClick={() => { setMetodo(opcion.id); if (opcion.id !== 'Efectivo') setRecibido(''); }}><span className="pos-method-icon" aria-hidden="true">{opcion.icono}</span><span className="pos-method-copy"><b>{opcion.id}</b><small>{opcion.ayuda}</small></span>{metodo === opcion.id && <span className="pos-method-check" aria-hidden="true">✓</span>}</button>)}</div></fieldset>
          {metodo === 'Efectivo' && <label>Recibido<input inputMode="decimal" type="number" min="0" step="0.01" value={recibido} onChange={(e) => setRecibido(e.target.value)} placeholder={total.toFixed(2)}/></label>}
        </div>
        <div className="pos-order-summary"><div><span>Subtotal</span><strong>{money(total)}</strong></div></div>
        <div className="pos-total"><span>Total a pagar</span><strong>{money(total)}</strong></div>
        {metodo === 'Efectivo' && <div className={`pos-change ${montoRecibido >= total && montoRecibido > 0 ? 'pos-change--ready' : ''}`} aria-live="polite"><span>{montoRecibido >= total && montoRecibido > 0 ? 'Vuelto' : 'Vuelto por entregar'}</span><strong>{money(vuelto)}</strong></div>}
        <button className="pos-charge" disabled={!cart.length || busy || total <= 0 || (requiereConfirmacionFisica && !confirmarDisponibilidad)} onClick={cobrar}>
          {busy ? 'Procesando…' : `Cobrar ${money(total)}`}
        </button>
        {ticketVenta && <button type="button" className="pos-ticket-reprint" onClick={() => imprimirTicket(ticketVenta)}>▤ Imprimir último ticket #{ticketVenta.numero}</button>}
        <p className="pos-footnote">Las existencias disponibles se descuentan. Si hay faltantes, receta pendiente o precio excepcional, se registra una incidencia para administración.</p>
      </aside>
      </div>
    </div>

    <button type="button" className="pos-mobile-cart" aria-expanded={pedidoAbierto} onClick={() => setPedidoAbierto(true)}>
      <span>{cart.reduce((n, i) => n + i.cantidad, 0)} productos</span><strong>{money(total)}</strong><b>Ver orden</b>
    </button>

    {inventarioAbierto && <div className="pos-modal-backdrop" role="presentation" onMouseDown={(e) => e.target === e.currentTarget && setInventarioAbierto(false)}>
      <section className="pos-inventory-modal" role="dialog" aria-modal="true" aria-labelledby="pos-inventory-title">
        <header><div><p className="pos-kicker">SUCURSAL · {data.apertura.sucursal}</p><h2 id="pos-inventory-title">Inventario disponible</h2><span>Consulta de solo lectura para caja.</span></div><button type="button" aria-label="Cerrar inventario" onClick={() => setInventarioAbierto(false)}>×</button></header>
        <div className="pos-inventory-tools"><input type="search" value={inventarioQ} onChange={(e) => setInventarioQ(e.target.value)} placeholder="Buscar producto o insumo"/>
          <select value={inventarioTipo} onChange={(e) => setInventarioTipo(e.target.value)}><option value="">Todos los tipos</option><option value="NoTransformado">Productos directos · no transformados</option><option value="Transformado">Productos preparados · transformados</option><option value="Insumo">Insumos</option></select></div>
        {inventarioBusy ? <p className="pos-inventory-empty">Cargando existencias…</p> : <div className="pos-inventory-list">
          {inventarioVisible.map((p) => <article key={p.id}>
            <div><strong>{p.nombre}</strong><small>{p.categoria || 'Sin categoría'} · {tipoNombre[p.tipo] || p.tipo}</small></div>
            <span><b>{Number(p.existencia || 0)}</b> {p.unidad}</span>
            <small>Mínimo configurado: {p.stockMinimo}</small>
          </article>)}
          {!inventarioVisible.length && <p className="pos-inventory-empty">No hay productos para mostrar.</p>}
        </div>}
        <footer><span>{inventario.length} productos e insumos activos</span><Link to="/Finanzas/RegistrarCierre?tab=compras" onClick={() => setInventarioAbierto(false)}>Registrar compra</Link><button type="button" onClick={() => setInventarioAbierto(false)}>Listo</button></footer>
      </section>
    </div>}
  </main>;
}
