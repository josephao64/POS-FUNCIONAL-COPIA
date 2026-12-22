import React, { useEffect, useMemo, useState } from 'react';
import SeleccionSucursal from './SeleccionSucursal';
import SucursalSelector from '../nav-bar/SucursalSelector';
import Swal from 'sweetalert2';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import {
  ajustarInventario,
  crearProducto,
  getMovimientosInventario,
  listProductos,
  actualizarProducto,
  listCategoriasProductos,
  listRecetas,
  saveReceta,
  listProveedores,
} from '../../services/data';
import './CatalogoProductos.css';

const money = (v) => `Q ${Number(v || 0).toFixed(2)}`;
const esc = (v) =>
  String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const tipoTxt = {
  Transformado: 'Productos preparados',
  NoTransformado: 'Productos directos',
  Insumo: 'Insumos',
};

export default function CatalogoProductos({ inventario = false, tipoProducto = null }) {
  const { sucursalId, sucursalActiva, sucursales, isAdmin, todas } = useSucursalActiva();
  const [scope, setScope] = useState(isAdmin && todas ? '' : sucursalId);
  const [rows, setRows] = useState([]);
  const [movs, setMovs] = useState([]);
  const [categorias, setCategorias] = useState([]);
  const [recetas, setRecetas] = useState([]);
  const [proveedores, setProveedores] = useState([]);
  const [q, setQ] = useState('');
  const [estado, setEstado] = useState('');

  useEffect(() => setScope(isAdmin && todas ? '' : sucursalId), [sucursalId, isAdmin, todas]);

  const refresh = async () => {
    if (!scope) return;
    const [p, m] = await Promise.all([
      listProductos(scope, q),
      inventario ? getMovimientosInventario(scope) : Promise.resolve([]),
    ]);
    setRows(p);
    setMovs(m);
  };

  useEffect(() => {
    if (!scope) return;
    Promise.all([listProductos(scope, q), inventario ? getMovimientosInventario(scope) : Promise.resolve([])])
      .then(([p, m]) => {
        setRows(p);
        setMovs(m);
      })
      .catch((e) => Swal.fire('No se pudo cargar', e.message, 'error'));
  }, [scope, q, inventario]);

  useEffect(() => {
    listCategoriasProductos().then(setCategorias).catch(() => setCategorias([]));
    listRecetas().then(setRecetas).catch(() => setRecetas([]));
  }, []);

  useEffect(() => {
    listProveedores(scope || sucursalId || 'all')
      .then((provs) => setProveedores(Array.isArray(provs) ? provs : []))
      .catch(() => setProveedores([]));
  }, [scope, sucursalId]);

  const editar = async (p) => {
    const tipoInicial = p?.tipo || tipoProducto || 'NoTransformado';
    const receta = recetas.find((r) => r.productoId === p?.id);
    const catalogoCompleto = tipoInicial === 'Transformado' ? await listProductos(scope, '').catch(() => rows) : rows;
    const posiblesIngredientes = catalogoCompleto.filter((x) => x.activo && x.tipo !== 'Transformado' && x.id !== p?.id);
    const cats = [...categorias];
    if (p?.categoria && !cats.some((c) => c.nombre === p.categoria)) {
      cats.push({ id: `legacy-${p.id}`, nombre: p.categoria });
    }
    const provs = proveedores.filter((pr) => pr.activo !== false);

    const { value } = await Swal.fire({
      title: p ? 'Configurar producto' : 'Agregar al catálogo',
      html: `<div class="cp-form">
   <div class="cp-intro">Define lo necesario para este tipo. Asigna un proveedor habitual para que aparezca automáticamente en el menú de Compras.</div>
   <label class="cp-field cp-wide"><span>Nombre del producto</span><input id="cp-nombre" placeholder="Ej. Coca-Cola 600 ml"></label>
   <label class="cp-field"><span>Tipo de producto</span><select id="cp-tipo"><option value="NoTransformado">Producto directo · no transformado</option><option value="Transformado">Producto preparado · transformado con receta</option><option value="Insumo">Insumo</option></select></label>
   <label class="cp-field"><span>Categoría</span><select id="cp-categoria"><option value="">Sin categoría</option>${cats
     .map((c) => `<option value="${esc(c.nombre)}">${esc(c.nombre)}</option>`)
     .join('')}</select></label>
   <label class="cp-field"><span>Unidad de medida</span><select id="cp-unidad">${[
     'Unidad',
     'Libra',
     'Kilogramo',
     'Litro',
     'Galón',
     'Caja',
     'Paquete',
     'Docena',
     'Otro',
     'Por confirmar',
     'unidad',
     'oz',
     'ml',
     'g',
     'cucharada',
     'bolsa',
     'bolsa 15 g',
     'bolsas 15 g',
     'porción',
     'pizca',
   ]
     .map((u) => `<option>${esc(u)}</option>`)
     .join('')}</select></label>
   <label class="cp-field"><span>Código interno <small>Opcional</small></span><input id="cp-codigo" placeholder="Ej. BEB-001"></label>
   <label class="cp-field"><span>Código de barras <small>Opcional</small></span><input id="cp-barcode" placeholder="Escanea o escribe"></label>
   <div id="cp-sale" class="cp-group cp-wide"><div class="cp-group-title">Datos de venta</div><div class="cp-grid"><label class="cp-field"><span>Precio de venta (Q)</span><input id="cp-precio" type="number" min="0" step="0.01" placeholder="0.00"></label><label class="cp-check"><input id="cp-vendible" type="checkbox"><span>Mostrar en caja</span></label></div></div>
   <div id="cp-recipe" class="cp-group cp-wide"><div class="cp-group-title">Receta del preparado</div><div class="cp-grid"><label class="cp-field"><span>Rendimiento por receta</span><input id="cp-yield" type="number" min="0.001" step="0.001" value="1"></label><label class="cp-field"><span>Descontar ingredientes</span><select id="cp-mode"><option value="venta">Al vender</option><option value="produccion">Al producir</option></select></label></div><div id="cp-ingredients"></div><button type="button" id="cp-add-ing" class="cp-secondary">+ Agregar ingrediente</button><p class="cp-hint">La receta activa descuenta sus ingredientes según la sucursal. Si falta información, guarda como borrador.</p></div>
   <div id="cp-stock" class="cp-group cp-wide"><div class="cp-group-title">Compras, proveedor e inventario</div><div class="cp-grid"><label class="cp-field cp-wide"><span>Proveedor vinculado / habitual</span><select id="cp-proveedor"><option value="">-- Sin proveedor vinculado --</option>${provs
     .map(
       (pr) =>
         `<option value="${esc(pr.id)}" ${pr.id === p?.proveedorId ? 'selected' : ''}>${esc(pr.nombre)}${
           pr.nombreComercial ? ` (${esc(pr.nombreComercial)})` : ''
         }</option>`
     )
     .join(
       ''
     )}</select></label><label class="cp-field"><span>Costo unitario de compra (Q)</span><input id="cp-costo" type="number" min="0" step="0.0001" placeholder="0.00"></label><label class="cp-field"><span>Aviso de stock bajo</span><input id="cp-min" type="number" min="0" step="0.001" placeholder="0"></label></div></div>
   <div class="cp-footer cp-wide"><label class="cp-check"><input id="cp-activo" type="checkbox"><span>Producto activo</span></label><span id="cp-status" class="cp-hint"></span></div></div>`,
      focusConfirm: false,
      showCancelButton: true,
      confirmButtonText: 'Guardar configuración',
      cancelButtonText: 'Cancelar',
      width: 680,
      didOpen: () => {
        const $ = (id) => document.getElementById(id);
        $('cp-nombre').value = p?.nombre || '';
        $('cp-codigo').value = p?.codigo || '';
        $('cp-barcode').value = p?.codigoBarras || '';
        $('cp-categoria').value = p?.categoria || '';
        $('cp-unidad').value = p?.unidad || 'Unidad';
        $('cp-tipo').value = tipoInicial;
        $('cp-precio').value = p?.precioVenta ?? '';
        $('cp-costo').value = p?.costoUnitario ?? '';
        $('cp-min').value = p?.stockMinimo ?? '';
        $('cp-proveedor').value = p?.proveedorId || '';
        $('cp-vendible').checked = p ? p.vendible !== false : tipoInicial !== 'Insumo';
        $('cp-activo').checked = p?.activo !== false;
        if (receta) {
          $('cp-yield').value = receta.rendimiento || 1;
          $('cp-mode').value = receta.modoConsumo || 'venta';
        }
        const drawIngredients = (items) => {
          $('cp-ingredients').innerHTML = items
            .map(
              (i) =>
                `<div class="cp-ingredient"><select class="cp-ing-product"><option value="">Selecciona un ingrediente</option>${posiblesIngredientes
                  .map(
                    (x) =>
                      `<option value="${esc(x.id)}" ${x.id === i.productoId ? 'selected' : ''}>${esc(x.nombre)} · ${esc(
                        x.unidad
                      )}</option>`
                  )
                  .join(
                    ''
                  )}</select><input class="cp-ing-qty" type="number" min="0.001" step="0.001" value="${esc(
                  i.cantidad || ''
                )}" placeholder="Cantidad"><button type="button" class="cp-remove-ing" aria-label="Quitar ingrediente">×</button></div>`
            )
            .join('');
          $('cp-ingredients')
            .querySelectorAll('.cp-remove-ing')
            .forEach((b) => (b.onclick = () => b.closest('.cp-ingredient').remove()));
        };
        drawIngredients(receta?.ingredientes?.length ? receta.ingredientes : [{ productoId: '', cantidad: '' }]);
        $('cp-add-ing').onclick = () => {
          const list = [...$('cp-ingredients').querySelectorAll('.cp-ingredient')].map((row) => ({
            productoId: row.querySelector('.cp-ing-product').value,
            cantidad: row.querySelector('.cp-ing-qty').value,
          }));
          list.push({ productoId: '', cantidad: '' });
          drawIngredients(list);
        };
        const update = () => {
          const t = $('cp-tipo').value;
          const prepared = t === 'Transformado';
          const supply = t === 'Insumo';
          const comprable = t === 'Insumo' || t === 'NoTransformado';
          $('cp-sale').hidden = supply;
          $('cp-recipe').hidden = !prepared;
          $('cp-stock').hidden = !comprable;
          $('cp-vendible').checked = supply ? false : $('cp-vendible').checked;
          $('cp-status').textContent = supply
            ? 'El insumo se compra a proveedores y no aparece como producto de venta directa.'
            : prepared
            ? 'Activa la receta y asigna precio para vender el preparado.'
            : 'Asigna proveedor habitual y precio para venderlo en caja.';
        };
        $('cp-tipo').onchange = update;
        update();
      },
      preConfirm: () => {
        const $ = (id) => document.getElementById(id);
        const tipo = $('cp-tipo').value;
        const ingredientes = [...document.querySelectorAll('#cp-ingredients .cp-ingredient')]
          .map((x) => ({
            productoId: x.querySelector('.cp-ing-product').value,
            cantidad: x.querySelector('.cp-ing-qty').value,
          }))
          .filter((x) => x.productoId);
        const preparada = tipo === 'Transformado';
        const precio = Number($('cp-precio').value || 0);
        const activa = $('cp-activo').checked;
        const vendible = tipo !== 'Insumo' && $('cp-vendible').checked;
        const pendientes = [];
        if (preparada && !ingredientes.length) pendientes.push('Agregar los ingredientes de la receta');
        if (preparada && ingredientes.some((i) => !Number(i.cantidad) || Number(i.cantidad) <= 0))
          return Swal.showValidationMessage('Completa la cantidad de cada ingrediente');
        if (tipo !== 'Insumo' && vendible && precio <= 0)
          return Swal.showValidationMessage('Agrega un precio mayor a cero para mostrarlo en caja');
        if (preparada && vendible && !ingredientes.length)
          return Swal.showValidationMessage('Agrega los ingredientes para activar la receta o guarda como borrador.');
        if (tipo === 'Insumo' && vendible)
          return Swal.showValidationMessage('Un insumo no se vende desde el menú de productos');
        return {
          producto: {
            nombre: $('cp-nombre').value,
            codigo: $('cp-codigo').value,
            codigoBarras: $('cp-barcode').value,
            categoria: $('cp-categoria').value,
            unidad: $('cp-unidad').value,
            tipo,
            proveedorId: $('cp-proveedor').value || null,
            precioVenta: precio,
            costoUnitario: $('cp-costo').value || 0,
            stockMinimo: $('cp-min').value || 0,
            vendible,
            activo: activa,
          },
          receta: preparada
            ? {
                productoId: p?.id,
                rendimiento: $('cp-yield').value || 1,
                modoConsumo: $('cp-mode').value,
                esSubreceta: false,
                activa: ingredientes.length > 0,
                pendientes,
                ingredientes,
              }
            : null,
        };
      },
    });

    if (!value) return;
    try {
      let saved = p ? await actualizarProducto(p.id, value.producto) : await crearProducto(value.producto);
      if (value.receta) {
        await saveReceta({ ...value.receta, productoId: saved.id });
        setRecetas(await listRecetas());
      }
      await refresh();
      Swal.fire({ icon: 'success', title: 'Configuración guardada', timer: 1200, showConfirmButton: false });
    } catch (e) {
      Swal.fire(
        'No se pudo completar',
        `${e.message}${p ? '' : ' Si el producto se alcanzó a crear, quedó como borrador para que continúes.'}`,
        'error'
      );
      await refresh();
    }
  };

  const ajustar = async (p) => {
    const { value } = await Swal.fire({
      title: `Ajustar ${p.nombre}`,
      html: `<p>Existencia actual: <strong>${p.existencia} ${p.unidad}</strong></p><input id="aj-cantidad" class="swal2-input" type="number" step="0.001" placeholder="Cantidad (negativa para salida)"><input id="aj-motivo" class="swal2-input" placeholder="Motivo del ajuste">`,
      showCancelButton: true,
      confirmButtonText: 'Registrar ajuste',
      preConfirm: () => ({
        cantidad: document.getElementById('aj-cantidad').value,
        observacion: document.getElementById('aj-motivo').value,
      }),
    });
    if (!value) return;
    try {
      await ajustarInventario({ sucursalId: scope, productoId: p.id, ...value, costoUnitario: p.costoUnitario });
      await refresh();
    } catch (e) {
      Swal.fire('No se pudo ajustar', e.message, 'error');
    }
  };

  const title = inventario ? 'Control de inventario' : tipoTxt[tipoProducto] || 'Productos';
  const visible = tipoProducto ? rows.filter((p) => p.tipo === tipoProducto) : rows;
  const pendientesAdmin = visible.filter((p) => p.pendienteConfiguracion);
  const estados = useMemo(
    () =>
      visible.map((p) => {
        const receta = recetas.find((r) => r.productoId === p.id);
        const problemas = [];
        if (p.tipo !== 'Insumo' && p.precioVenta <= 0) problemas.push('Sin precio');
        if (p.tipo === 'Transformado' && (!receta || !receta.activa || !receta.ingredientes?.length))
          problemas.push('Sin receta activa');
        if (p.tipo === 'NoTransformado' && Number(p.existencia) <= 0)
          problemas.push('Sin existencias · se avisará a administración');
        if (p.tipo === 'Transformado' && receta?.modoConsumo === 'produccion' && Number(p.existencia) <= 0)
          problemas.push('Sin existencia preparada · se avisará a administración');
        if (p.tipo !== 'Insumo' && !p.vendible) problemas.push('Oculto en caja');
        if (!p.activo) problemas.push('Inactivo');
        return { id: p.id, problemas, receta };
      }),
    [visible, recetas]
  );
  const visibleEstado = visible.filter(
    (p) => !estado || (estados.find((x) => x.id === p.id)?.problemas.length ? 'pendiente' : 'listo') === estado
  );

  if (!scope) return <SeleccionSucursal titulo={title} sucursales={sucursales} onSelect={setScope} />;

  return (
    <main className="catalog-page">
      <header className="catalog-head">
        <div>
          <p>CATÁLOGO · {sucursalActiva?.nombre || sucursales.find((s) => s.id === scope)?.nombre}</p>
          <h1>{title}</h1>
          <span>
            {inventario
              ? 'Existencias por sucursal y movimientos de Kardex'
              : tipoProducto === 'Transformado'
              ? 'Productos elaborados con receta de insumos'
              : tipoProducto === 'Insumo'
              ? 'Materias primas y componentes para recetas'
              : 'Productos que se venden directamente, sin receta de transformación'}
          </span>
        </div>
        <div className="catalog-actions">
          {isAdmin && todas && (
            <div className="catalog-branch-switch">
              <label id="catalog-sucursal-label" htmlFor="catalog-sucursal">
                Sucursal
              </label>
              <SucursalSelector
                id="catalog-sucursal"
                labelId="catalog-sucursal-label"
                allowAll={false}
                sucursales={sucursales}
                value={scope}
                onChange={setScope}
              />
            </div>
          )}
          {!inventario && <button onClick={() => editar(null)}>Nuevo producto</button>}
        </div>
      </header>

      {isAdmin && pendientesAdmin.length > 0 && (
        <div className="catalog-pending" role="status">
          <strong>
            {pendientesAdmin.length} solicitud{pendientesAdmin.length === 1 ? '' : 'es'} de cajero por configurar
          </strong>
          <span>Completa sus datos y actívala cuando ya tenga configuración para venderse.</span>
        </div>
      )}

      <section className="catalog-card">
        <div className="catalog-toolbar">
          <input
            type="search"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="Buscar por nombre, código o categoría…"
          />
          <select value={estado} onChange={(e) => setEstado(e.target.value)} aria-label="Filtrar por estado">
            <option value="">Todos los estados</option>
            <option value="pendiente">Por configurar</option>
            <option value="listo">Configurados</option>
          </select>
          <strong>{visibleEstado.length} productos</strong>
        </div>

        <div className="catalog-table-wrap">
          <table>
            <thead>
              <tr>
                <th>Producto</th>
                <th>Tipo</th>
                <th>Precio / Costo</th>
                <th>Proveedor habitual</th>
                <th>Estado de venta</th>
                <th>Existencia</th>
                <th>Acciones</th>
              </tr>
            </thead>
            <tbody>
              {visibleEstado.map((p) => {
                const st = estados.find((x) => x.id === p.id);
                const issues = st?.problemas || [];
                return (
                  <tr key={p.id}>
                    <td>
                      <strong>{p.nombre}</strong>
                      <small>{p.categoria || 'Sin categoría'}{p.codigo ? ` · ${p.codigo}` : ''}</small>
                      {p.pendienteConfiguracion && <small className="catalog-pending-label">Solicitud de cajero</small>}
                    </td>
                    <td>
                      <span className="cp-type">
                        {p.tipo === 'NoTransformado' ? 'Directo · no transformado' : p.tipo === 'Transformado' ? 'Preparado · transformado' : 'Insumo'}
                      </span>
                    </td>
                    <td>{p.tipo === 'Insumo' ? <span className="cp-muted">Costo {money(p.costoUnitario)}</span> : money(p.precioVenta)}</td>
                    <td>
                      {p.tipo !== 'Transformado' ? (
                        p.proveedorNombre ? (
                          <span className="cp-supplier-badge" title="Proveedor vinculado">
                            🚚 {p.proveedorNombre}
                          </span>
                        ) : (
                          <span className="cp-supplier-empty" title="Sin proveedor vinculado">
                            Sin proveedor
                          </span>
                        )
                      ) : (
                        <span className="cp-supplier-na" title="No aplica: preparado con receta">
                          —
                        </span>
                      )}
                    </td>
                    <td>
                      <span className={`cp-state ${issues.length ? 'is-pending' : 'is-ready'}`}>
                        {issues.length ? 'Revisar configuración' : 'Listo para vender'}
                      </span>
                      {issues.length > 0 && <small className="cp-issues">{issues.join(' · ')}</small>}
                    </td>
                    <td>
                      {p.existencia} <small>{p.unidad}</small>
                      {p.tipo === 'Insumo' && Number(p.existencia) <= Number(p.stockMinimo) && (
                        <small className="stock-low">Stock bajo</small>
                      )}
                    </td>
                    <td className="catalog-row-actions">
                      <button onClick={() => editar(p)}>Configurar</button>
                      {p.tipo === 'Insumo' && <button onClick={() => ajustar(p)}>Ajustar</button>}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          {!visibleEstado.length && <p className="catalog-empty">No hay productos que coincidan con este filtro.</p>}
        </div>
      </section>

      {inventario && (
        <section className="catalog-card">
          <div className="catalog-section-head">
            <div>
              <h2>Movimientos recientes</h2>
              <p>Kardex de la sucursal</p>
            </div>
          </div>
          <div className="catalog-table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Fecha</th>
                  <th>Producto</th>
                  <th>Tipo</th>
                  <th>Cantidad</th>
                  <th>Referencia / motivo</th>
                </tr>
              </thead>
              <tbody>
                {movs.map((m) => (
                  <tr key={m.id}>
                    <td>{new Date(m.createdAt).toLocaleString('es-GT')}</td>
                    <td>{m.producto}</td>
                    <td>{m.tipo}</td>
                    <td className={m.cantidad < 0 ? 'movement-out' : 'movement-in'}>
                      {m.cantidad > 0 ? '+' : ''}
                      {m.cantidad}
                    </td>
                    <td>{m.observacion || m.referencia || '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!movs.length && <p className="catalog-empty">Aún no hay movimientos de inventario.</p>}
          </div>
        </section>
      )}
    </main>
  );
}
