import React, { useEffect, useMemo, useState } from 'react';
import Swal from 'sweetalert2';
import { crearCompraAdministrativa, listProductos, listProveedores, subirComprobante } from '../../services/data';
import { ComprobanteLink } from '../finanzas/Comprobante';
import './RegistrarCompraModal.css';

const uid = () => `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
const today = () => new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Guatemala', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
const money = (n) => `Q ${Number(n || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;

export default function RegistrarCompraModal({ sucursalId, sucursalNombre, onClose, onSuccess }) {
  const [fecha, setFecha] = useState(today);
  const [proveedor, setProveedor] = useState({ id: null, nombre: '', diasCredito: null });
  const [proveedorManual, setProveedorManual] = useState(false);
  const [documento, setDocumento] = useState('');
  const [tipo, setTipo] = useState('Contado');
  const [formaPago, setFormaPago] = useState('Efectivo');
  const [diasCredito, setDiasCredito] = useState(30);
  const [observaciones, setObservaciones] = useState('');
  const [archivoUrl, setArchivoUrl] = useState('');
  const [subiendo, setSubiendo] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [error, setError] = useState('');

  // Catálogos
  const [catalogo, setCatalogo] = useState([]);
  const [proveedores, setProveedores] = useState([]);
  const [cargandoCatalogos, setCargandoCatalogos] = useState(true);
  const [errorCatalogos, setErrorCatalogos] = useState('');

  // Items de compra
  const [items, setItems] = useState([
    { key: uid(), producto: '', productoId: null, unidad: '', manual: false, cantidad: '1', precioUnitario: '', subtotal: 0 },
  ]);

  useEffect(() => {
    let activo = true;
    setCargandoCatalogos(true);
    setErrorCatalogos('');
    Promise.allSettled([listProductos(sucursalId), listProveedores(sucursalId)])
      .then(([productosResult, proveedoresResult]) => {
        if (!activo) return;
        const errores = [];
        if (productosResult.status === 'fulfilled') {
          setCatalogo(Array.isArray(productosResult.value) ? productosResult.value : []);
        } else {
          setCatalogo([]);
          errores.push('productos');
        }
        if (proveedoresResult.status === 'fulfilled') {
          setProveedores(Array.isArray(proveedoresResult.value) ? proveedoresResult.value.filter((p) => p.activo !== false) : []);
        } else {
          setProveedores([]);
          errores.push('proveedores');
        }
        if (errores.length) setErrorCatalogos(`No se pudo cargar el catálogo de ${errores.join(' y ')}. Cierra y vuelve a abrir el formulario para intentar de nuevo.`);
      })
      .finally(() => {
        if (activo) setCargandoCatalogos(false);
      });
    return () => {
      activo = false;
    };
  }, [sucursalId]);

  // Productos vinculados directamente al proveedor seleccionado
  const productosProveedor = useMemo(() => {
    if (!proveedor.id) return [];
    return catalogo.filter(
      (p) => p.activo !== false && (p.tipo === 'Insumo' || p.tipo === 'NoTransformado') && p.proveedorId === proveedor.id
    );
  }, [catalogo, proveedor.id]);

  // Catálogo completo de compras (Insumos y NoTransformados)
  const todosInsumos = useMemo(() => {
    return catalogo
      .filter((p) => p.activo !== false && p.tipo === 'Insumo')
      .sort((a, b) => a.nombre.localeCompare(b.nombre));
  }, [catalogo]);

  const todosNoTransformados = useMemo(() => {
    return catalogo
      .filter((p) => p.activo !== false && p.tipo === 'NoTransformado')
      .sort((a, b) => a.nombre.localeCompare(b.nombre));
  }, [catalogo]);

  const tieneProductosVinculados = productosProveedor.length > 0;
  // Prioriza el catálogo del proveedor; si no tiene productos, administración puede elegir del catálogo general.
  const filtrarPorProveedor = Boolean(proveedor.id && tieneProductosVinculados);
  const insumosVisibles = filtrarPorProveedor
    ? productosProveedor.filter((p) => p.tipo === 'Insumo').sort((a, b) => a.nombre.localeCompare(b.nombre))
    : todosInsumos;
  const noTransformadosVisibles = filtrarPorProveedor
    ? productosProveedor.filter((p) => p.tipo === 'NoTransformado').sort((a, b) => a.nombre.localeCompare(b.nombre))
    : todosNoTransformados;

  const handleProveedorSelect = (e) => {
    const val = e.target.value;
    if (val === 'manual') {
      setProveedorManual(true);
      setProveedor({ id: null, nombre: '', diasCredito: null });
    } else {
      setProveedorManual(false);
      const prov = proveedores.find((p) => p.id === val);
      if (prov) {
        setProveedor({ id: prov.id, nombre: prov.nombre, diasCredito: prov.diasCredito });
        if (prov.diasCredito) setDiasCredito(prov.diasCredito);
      } else {
        setProveedor({ id: null, nombre: '', diasCredito: null });
      }
    }
  };

  const modificarItem = (key, campo, valor) => {
    setItems((prev) =>
      prev.map((it) => {
        if (it.key !== key) return it;
        const updated = { ...it, [campo]: valor };
        const cant = Number(campo === 'cantidad' ? valor : it.cantidad) || 0;
        const precio = Number(campo === 'precioUnitario' ? valor : it.precioUnitario) || 0;
        updated.subtotal = Math.round(cant * precio * 100) / 100;
        return updated;
      })
    );
  };

  const handleProductoSelect = (key, val) => {
    if (val === 'manual') {
      setItems((prev) =>
        prev.map((it) =>
          it.key === key
            ? { ...it, manual: true, productoId: null, producto: '', unidad: 'unidad' }
            : it
        )
      );
      return;
    }

    const prod = catalogo.find((p) => p.id === val);
    if (prod) {
      setItems((prev) =>
        prev.map((it) => {
          if (it.key !== key) return it;
          const costo = Number(prod.costoUnitario || 0);
          const precioFinal = it.precioUnitario !== '' ? it.precioUnitario : (costo > 0 ? String(costo) : '');
          const cant = Number(it.cantidad) || 1;
          const precioNum = Number(precioFinal) || 0;
          return {
            ...it,
            manual: false,
            producto: prod.nombre,
            productoId: prod.id,
            unidad: prod.unidad || 'unidad',
            precioUnitario: precioFinal,
            subtotal: Math.round(cant * precioNum * 100) / 100,
          };
        })
      );
    } else {
      setItems((prev) =>
        prev.map((it) =>
          it.key === key
            ? { ...it, manual: false, producto: '', productoId: null, unidad: '' }
            : it
        )
      );
    }
  };

  const agregarItem = () => {
    setItems((prev) => [
      ...prev,
      { key: uid(), producto: '', productoId: null, unidad: '', manual: false, cantidad: '1', precioUnitario: '', subtotal: 0 },
    ]);
  };

  const eliminarItem = (key) => {
    if (items.length <= 1) return;
    setItems((prev) => prev.filter((it) => it.key !== key));
  };

  const totalCalculado = items.reduce((acc, it) => acc + (it.subtotal || 0), 0);

  const subirArchivo = async (e) => {
    const file = e.target.files?.[0];
    if (!file) return;
    setSubiendo(true);
    setError('');
    try {
      const url = await subirComprobante(file);
      setArchivoUrl(url);
    } catch (err) {
      setError(err.message || 'No se pudo subir el comprobante');
    } finally {
      setSubiendo(false);
    }
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError('');

    const provNombre = proveedor.nombre?.trim();
    if (!provNombre) {
      setError('Indica o selecciona el nombre del proveedor.');
      return;
    }

    if (!items.length) {
      setError('Debes agregar al menos un producto a la compra.');
      return;
    }

    if (!proveedorManual && !proveedor.id) {
      setError('Selecciona un proveedor del catálogo o indica que es un proveedor nuevo.');
      return;
    }

    for (const [idx, it] of items.entries()) {
      if (!it.producto?.trim()) {
        setError(`Línea ${idx + 1}: Selecciona o escribe un producto.`);
        return;
      }

      const cant = Number(it.cantidad);
      if (!Number.isFinite(cant) || cant <= 0) {
        setError(`Línea ${idx + 1} (${it.producto}): La cantidad debe ser mayor a 0.`);
        return;
      }
      const precio = Number(it.precioUnitario);
      if (!Number.isFinite(precio) || precio < 0) {
        setError(`Línea ${idx + 1} (${it.producto}): Ingresa un costo unitario válido.`);
        return;
      }
    }

    if (totalCalculado <= 0) {
      setError('El total de la compra debe ser mayor a 0.');
      return;
    }

    setGuardando(true);
    try {
      await crearCompraAdministrativa({
        sucursalId,
        fecha,
        proveedorId: proveedor.id || null,
        proveedorNombre: provNombre,
        documento: documento.trim(),
        tipo,
        formaPago: tipo === 'Contado' ? formaPago : null,
        diasCredito: tipo === 'Crédito' ? Number(diasCredito || 30) : null,
        observaciones: observaciones.trim(),
        archivoUrl,
        items: items.map((it) => ({
          producto: it.producto.trim(),
          productoId: it.productoId || null,
          cantidad: Number(it.cantidad),
          precioUnitario: Number(it.precioUnitario),
          subtotal: it.subtotal,
        })),
      });

      await Swal.fire({
        icon: 'success',
        title: 'Compra registrada',
        text: `Se registró la compra por ${money(totalCalculado)} para ${sucursalNombre}.`,
        timer: 1800,
        showConfirmButton: false,
      });

      onSuccess();
      onClose();
    } catch (err) {
      setError(err.message || 'Error al guardar la compra.');
    } finally {
      setGuardando(false);
    }
  };

  return (
    <div className="rc-backdrop" role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="rc-modal" role="dialog" aria-modal="true" aria-labelledby="rc-title">
        <header className="rc-modal-head">
          <div>
            <p className="rc-modal-kicker">COMPRAS Y GASTOS · {sucursalNombre}</p>
            <h2 id="rc-title">Registrar compra</h2>
            <span>Compra de insumos y no preparados para {sucursalNombre} (registro administrativo sin requerir caja).</span>
          </div>
          <button type="button" className="rc-close-btn" onClick={onClose} aria-label="Cerrar modal">
            ✕
          </button>
        </header>

        <form onSubmit={handleSubmit} className="rc-form">
          <div className="rc-grid-fields">
            <label className="rc-field">
              <span>Fecha</span>
              <input
                type="date"
                required
                value={fecha}
                onChange={(e) => setFecha(e.target.value)}
              />
            </label>

            {/* Selector de Proveedor */}
            <div className="rc-field">
              <span>Proveedor</span>
              {!proveedorManual ? (
                <div className="rc-prov-select-wrap">
                  <select
                    className="rc-select"
                    value={proveedor.id || ''}
                    onChange={handleProveedorSelect}
                    required
                  >
                    <option value="">-- Seleccionar proveedor --</option>
                  {cargandoCatalogos ? <option value="" disabled>Cargando proveedores…</option> : null}
                    {proveedores.map((p) => (
                      <option key={p.id} value={p.id}>
                        {p.nombre}{p.diasCredito ? ` (${p.diasCredito} días crédito)` : ''}
                      </option>
                    ))}
                    <option value="manual">✍️ Escribir otro proveedor nuevo...</option>
                  </select>
                </div>
              ) : (
                <div className="rc-prov-manual-wrap">
                  <input
                    type="text"
                    placeholder="Nombre del nuevo proveedor..."
                    value={proveedor.nombre}
                    onChange={(e) => setProveedor({ id: null, nombre: e.target.value, diasCredito: null })}
                    required
                  />
                  {proveedores.length > 0 && (
                    <button
                      type="button"
                      className="rc-btn-inline-link"
                      onClick={() => {
                        setProveedorManual(false);
                        setProveedor({ id: null, nombre: '', diasCredito: null });
                      }}
                    >
                      ↺ Elegir del catálogo
                    </button>
                  )}
                </div>
              )}
            </div>

            <label className="rc-field">
              <span>No. Factura / Documento (opcional)</span>
              <input
                type="text"
                placeholder="Ej. FAC-00124"
                value={documento}
                onChange={(e) => setDocumento(e.target.value)}
                maxLength={100}
              />
            </label>

            <label className="rc-field">
              <span>Tipo de compra</span>
              <select value={tipo} onChange={(e) => setTipo(e.target.value)}>
                <option value="Contado">Contado</option>
                <option value="Crédito">Crédito (Cuenta por pagar)</option>
              </select>
            </label>

            {tipo === 'Contado' ? (
              <label className="rc-field">
                <span>Forma de pago</span>
                <select value={formaPago} onChange={(e) => setFormaPago(e.target.value)}>
                  <option value="Efectivo">Efectivo</option>
                  <option value="Transferencia">Transferencia bancaria</option>
                  <option value="Tarjeta">Tarjeta de débito/crédito</option>
                  <option value="Depósito">Depósito bancario</option>
                  <option value="Cheque">Cheque</option>
                </select>
              </label>
            ) : (
              <label className="rc-field">
                <span>Días de crédito</span>
                <input
                  type="number"
                  min="1"
                  max="180"
                  value={diasCredito}
                  onChange={(e) => setDiasCredito(e.target.value)}
                  placeholder="30"
                />
              </label>
            )}
          </div>

          {errorCatalogos && <div className="rc-error-alert" role="alert">{errorCatalogos}</div>}

          {/* Menú de selección de productos: Insumos y No preparados */}
          <div className="rc-items-section">
            <div className="rc-items-head">
              <div>
                <h3>Productos comprados</h3>
                <p>
                  {proveedor.id
                    ? (tieneProductosVinculados
                        ? `Productos asociados a ${proveedor.nombre}.`
                        : `${proveedor.nombre} aún no tiene productos asociados; mostramos el catálogo comprable completo para realizar pruebas.`)
                    : 'Selecciona o registra un proveedor arriba para habilitar la lista de productos.'}
                </p>
              </div>
              <div className="rc-catalog-summary">
                {cargandoCatalogos ? (
                  <span className="rc-catalog-stats">Cargando catálogo…</span>
                ) : (
                  <span className="rc-catalog-stats">
                    {todosInsumos.length} insumos · {todosNoTransformados.length} productos de venta directa
                  </span>
                )}
                {proveedor.id && tieneProductosVinculados && (
                  <span className="rc-catalog-stats rc-catalog-stats--success">
                    {productosProveedor.length} ya vinculados a {proveedor.nombre}
                  </span>
                )}
                {proveedor.id && !tieneProductosVinculados && (
                  <span className="rc-catalog-stats rc-catalog-stats--warn">Sin productos asociados</span>
                )}
              </div>
            </div>

            {proveedor.id && !tieneProductosVinculados && !cargandoCatalogos && (
              <div className="rc-prov-unlinked-alert">
                <span>💡 <strong>{proveedor.nombre}</strong> aún no tiene productos vinculados. Puedes registrar uno del catálogo general y quedará asociado a este proveedor si todavía no tiene otro asignado.</span>
              </div>
            )}

            <div className="rc-table-wrap">
              <table className="rc-table">
                <thead>
                  <tr>
                    <th>Producto / Insumo</th>
                    <th style={{ width: 130 }}>Cantidad</th>
                    <th style={{ width: 130 }}>Costo Unit. (Q)</th>
                    <th style={{ width: 130, textAlign: 'right' }}>Subtotal</th>
                    <th style={{ width: 44 }}></th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((it, idx) => (
                    <tr key={it.key}>
                      <td>
                        {!it.manual ? (
                          <div className="rc-prod-select-box">
                            <select
                              className="rc-select rc-select-prod"
                              value={it.productoId || ''}
                              onChange={(e) => handleProductoSelect(it.key, e.target.value)}
                              disabled={cargandoCatalogos || (!proveedor.id && !proveedorManual)}
                              required
                            >
                              <option value="" disabled={Boolean(!proveedor.id && !proveedorManual)}>
                                {!proveedor.id && !proveedorManual ? '-- Primero selecciona un proveedor arriba --' : '-- Seleccionar del catálogo --'}
                              </option>

                              {insumosVisibles.length > 0 && (
                                <optgroup
                                  label={filtrarPorProveedor ? `📦 INSUMOS DE ${proveedor.nombre.toUpperCase()} (${insumosVisibles.length})` : `📦 INSUMOS (${insumosVisibles.length})`}
                                >
                                  {insumosVisibles.map((p) => (
                                    <option key={p.id} value={p.id}>
                                      {p.nombre} ({p.unidad || 'unidad'})
                                      {Number(p.costoUnitario) > 0 ? ` · Costo: Q ${Number(p.costoUnitario).toFixed(2)}` : ''}
                                      {p.proveedorNombre ? ` · Prov: ${p.proveedorNombre}` : ''}
                                    </option>
                                  ))}
                                </optgroup>
                              )}

                              {noTransformadosVisibles.length > 0 && (
                                <optgroup
                                  label={filtrarPorProveedor ? `🏷️ PRODUCTOS DE ${proveedor.nombre.toUpperCase()} (${noTransformadosVisibles.length})` : `🏷️ PRODUCTOS DE VENTA DIRECTA (${noTransformadosVisibles.length})`}
                                >
                                  {noTransformadosVisibles.map((p) => (
                                    <option key={p.id} value={p.id}>
                                      {p.nombre} ({p.unidad || 'unidad'})
                                      {Number(p.costoUnitario) > 0 ? ` · Costo: Q ${Number(p.costoUnitario).toFixed(2)}` : ''}
                                      {p.proveedorNombre ? ` · Prov: ${p.proveedorNombre}` : ''}
                                    </option>
                                  ))}
                                </optgroup>
                              )}

                              <option value="manual">✍️ Escribir otro producto manual...</option>
                            </select>
                          </div>
                        ) : (
                          <div className="rc-manual-row">
                            <input
                              type="text"
                              className="rc-input-manual"
                              placeholder="Escribe el nombre del producto..."
                              value={it.producto}
                              onChange={(e) => modificarItem(it.key, 'producto', e.target.value)}
                              required
                            />
                            <button
                              type="button"
                              className="rc-btn-inline-link"
                              onClick={() => {
                                modificarItem(it.key, 'manual', false);
                                modificarItem(it.key, 'producto', '');
                                modificarItem(it.key, 'productoId', null);
                                modificarItem(it.key, 'unidad', '');
                              }}
                              title="Volver al menú de selección"
                            >
                              ↺ Ver lista
                            </button>
                          </div>
                        )}
                      </td>
                      <td>
                        <div className="rc-qty-wrap">
                          <input
                            type="number"
                            step="0.001"
                            min="0.001"
                            className="rc-input-num"
                            value={it.cantidad}
                            onChange={(e) => modificarItem(it.key, 'cantidad', e.target.value)}
                            placeholder="1"
                            required
                          />
                          {it.unidad && <span className="rc-unit-tag">{it.unidad}</span>}
                        </div>
                      </td>
                      <td>
                        <input
                          type="number"
                          step="0.01"
                          min="0"
                          className="rc-input-num"
                          value={it.precioUnitario}
                          onChange={(e) => modificarItem(it.key, 'precioUnitario', e.target.value)}
                          placeholder="0.00"
                          required
                        />
                      </td>
                      <td style={{ textAlign: 'right', fontWeight: 650 }}>
                        {money(it.subtotal)}
                      </td>
                      <td style={{ textAlign: 'center' }}>
                        {items.length > 1 && (
                          <button
                            type="button"
                            className="rc-btn-remove"
                            onClick={() => eliminarItem(it.key)}
                            title="Eliminar fila"
                            aria-label={`Eliminar fila ${idx + 1}`}
                          >
                            ✕
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <div className="rc-items-footer">
              <button type="button" className="rc-btn-add" onClick={agregarItem}>
                + Agregar otro producto o insumo
              </button>
              <div className="rc-total-box">
                <span>Total a pagar:</span>
                <strong>{money(totalCalculado)}</strong>
              </div>
            </div>
          </div>

          {/* Adjuntos y observaciones */}
          <div className="rc-grid-bottom">
            <label className="rc-field">
              <span>Comprobante o Factura (PDF / Imagen)</span>
              <input type="file" accept="image/*,.pdf" onChange={subirArchivo} />
              {subiendo && <small className="rc-hint">Subiendo comprobante…</small>}
              {archivoUrl && <ComprobanteLink url={archivoUrl} texto="Ver comprobante adjunto" />}
            </label>

            <label className="rc-field rc-field--full">
              <span>Observaciones / Notas</span>
              <textarea
                rows={2}
                maxLength={1000}
                value={observaciones}
                onChange={(e) => setObservaciones(e.target.value)}
                placeholder="Notas adicionales sobre esta compra o entrega de proveedor…"
              />
            </label>
          </div>

          {error && <div className="rc-error-alert" role="alert">{error}</div>}

          <footer className="rc-modal-foot">
            <button type="button" className="rc-btn-cancel" onClick={onClose} disabled={guardando || subiendo}>
              Cancelar
            </button>
            <button
              type="submit"
              className="rc-btn-submit"
              disabled={guardando || subiendo}
            >
              {guardando ? 'Guardando compra…' : subiendo ? 'Subiendo archivo…' : `Guardar compra (${money(totalCalculado)})`}
            </button>
          </footer>
        </form>
      </div>
    </div>
  );
}
