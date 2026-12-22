// src/services/data.js
// Operaciones de datos sobre la API (PostgreSQL). Los totales y el KPI
// se calculan en el servidor; el frontend solo envía los datos del formulario.
import { apiGet, apiPost, apiPut, apiPatch, apiDelete } from './api';

const enc = encodeURIComponent;
const qs = (obj) => {
  const p = new URLSearchParams();
  Object.entries(obj || {}).forEach(([k, v]) => { if (v != null && v !== '') p.append(k, v); });
  const s = p.toString();
  return s ? `?${s}` : '';
};

// Sucursales
export const listSucursales = () => apiGet('/data/sucursales');
export const getSucursal = (id) => apiGet(`/data/sucursales/${enc(id)}`);
export const createSucursal = (payload) => apiPost('/data/sucursales', payload);
export const updateSucursal = (id, payload) => apiPut(`/data/sucursales/${enc(id)}`, payload);
export const deleteSucursal = (id) => apiDelete(`/data/sucursales/${enc(id)}`);

// Resumen financiero y cuentas por pagar
export const getResumenFinanciero = (sucursalId, periodo='hoy') => apiGet(`/finanzas/resumen${qs({sucursalId,periodo})}`);
export const guardarReservaApertura = (sucursalId,monto) => apiPut('/finanzas/reserva',{sucursalId,monto});
export const crearCuentaPorPagar = payload => apiPost('/finanzas/cuentas-por-pagar',payload);
export const pagarCuentaPorPagar = (id,monto,archivoUrl='',cuentaBancariaId=null) => apiPost(`/finanzas/cuentas-por-pagar/${enc(id)}/pagar`,{monto,archivoUrl,cuentaBancariaId});
export const registrarDeposito = (sucursalId,payload) => apiPost('/finanzas/depositos',{sucursalId,...payload});
export const anularDeposito = (id) => apiPost(`/finanzas/depositos/${enc(id)}/anular`,{});

// Pagos administrativos
export const listPagosAdministrativos = (filtros) => apiGet(`/pagos-administrativos${qs(filtros)}`);
export const crearPagoAdministrativo = (payload) => apiPost('/pagos-administrativos', payload);

// Turnos y aperturas
export const listTurnos = () => apiGet('/data/turnos');
export const listAperturasActivas = () => apiGet('/data/aperturas/activas');
export const abrirTurno = (payload) => apiPost('/data/aperturas', payload);

export const getCajaEstado = (sucursalId) => apiGet(`/data/caja/estado${qs({ sucursalId })}`);

// Cierres (cuadres)
export const listCierres = (filtros) => apiGet(`/data/cierres${qs(filtros)}`);
export const getCierre = (id) => apiGet(`/data/cierres/${enc(id)}`);
export const createCierre = (payload) => apiPost('/data/cierres', payload);
export const updateCierre = (id, payload) => apiPut(`/data/cierres/${enc(id)}`, payload);
export const patchCierreFaltante = (id, faltantePagado) =>
  apiPatch(`/data/cierres/${enc(id)}/faltante`, { faltantePagado });
export const deleteCierre = (id) => apiDelete(`/data/cierres/${enc(id)}`);

// Pagos
export const listPagos = (filtros) => apiGet(`/data/pagos${qs(filtros)}`);
export const getPago = (id) => apiGet(`/data/pagos/${enc(id)}`);
export const createPago = (payload) => apiPost('/data/pagos', payload);
export const updatePago = (id, payload) => apiPut(`/data/pagos/${enc(id)}`, payload);
export const deletePago = (id) => apiDelete(`/data/pagos/${enc(id)}`);

// Categorías (listas configurables por ámbito)
export const getCategorias = (scope) => apiGet(`/data/categorias${qs({ scope })}`);
export const saveCategorias = (scope, categorias) => apiPut('/data/categorias', { scope, categorias });

// Comprobantes: se convierte el archivo a base64 y devuelve la URL pública (UUID aleatorio)
function fileToBase64(file) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result).replace(/^data:[^;]+;base64,/, ''));
    reader.onerror = () => reject(reader.error || new Error('No se pudo leer el archivo'));
    reader.readAsDataURL(file);
  });
}
export async function subirComprobante(blob, nombre, mime) {
  const dataBase64 = await fileToBase64(blob);
  const r = await apiPost('/data/archivos', {
    nombre: nombre || blob.name || 'comprobante',
    mime: mime || blob.type || 'application/octet-stream',
    dataBase64,
  });
  return r.url;
}

// Usuarios (solo admin)
export const listUsuarios = () => apiGet('/admin/usuarios');
export const getUsuarioAuditoria = (uid) => apiGet(`/admin/usuarios/${enc(uid)}/auditoria`);
export const createUsuario = (payload) => apiPost('/admin/createUser', payload);
export const updateUsuario = (payload) => apiPost('/admin/updateUser', payload);
export const desbloquearUsuario = (uid) => apiPost('/admin/unlockUser', { uid });
export const deleteUsuario = (uid) => apiPost('/admin/deleteUser', { uid });

// Dashboard, agenda y tareas (solo admin)
export const getDashboard = (sucursalId) => apiGet(`/finanzas/dashboard${qs({ sucursalId })}`);
export const getAgenda = (sucursalId, desde, hasta) => apiGet(`/finanzas/agenda${qs({ sucursalId, desde, hasta })}`);
// La sucursal activa va en la URL: en el cuerpo, `sucursalId` es la sucursal de la tarea (null si es para todos).
export const crearTarea = (sucursalId, tarea) => apiPost(`/finanzas/tareas${qs({ sucursalId })}`, { sucursalId, ...tarea });
export const actualizarTarea = (sucursalId, id, tarea) => apiPut(`/finanzas/tareas/${enc(id)}${qs({ sucursalId })}`, { sucursalId, ...tarea });
export const importarTareas = (sucursalId, tareas) => apiPost('/finanzas/tareas/importar', { sucursalId, tareas });
export const completarTarea = (sucursalId, id) => apiPost(`/finanzas/tareas/${enc(id)}/completar`, { sucursalId });
export const reabrirTarea = (sucursalId, id) => apiPost(`/finanzas/tareas/${enc(id)}/reabrir`, { sucursalId });
export const getTareasSeguimiento = (sucursalId) => apiGet(`/finanzas/tareas/seguimiento${qs({ sucursalId })}`);
export const actualizarVencimiento = (id, vencimiento) => apiPut(`/finanzas/cuentas-por-pagar/${enc(id)}/vencimiento`, { vencimiento });

// Proveedores (solo admin). Los saldos son de la sucursal activa.
export const listProveedores = (sucursalId) => apiGet(`/proveedores${qs({ sucursalId })}`);
export const getProveedor = (id, sucursalId) => apiGet(`/proveedores/${enc(id)}${qs({ sucursalId })}`);
export const crearProveedor = (payload) => apiPost('/proveedores', payload);
export const actualizarProveedor = (id, payload) => apiPut(`/proveedores/${enc(id)}`, payload);

// Cuadre del cajero (Ventas | Compras | Gastos) y su corrección cuando el admin la habilita.
export const corregirCierre = (id, payload) => apiPut(`/data/cierres/${enc(id)}/correccion`, payload);
export const getTurnoRegistros = (id) => apiGet(`/data/aperturas/${enc(id)}/registros`);
export const guardarCompraTurno = (id, compra) => apiPost(`/data/aperturas/${enc(id)}/compras`, compra);
export const guardarGastoTurno = (id, gasto) => apiPost(`/data/aperturas/${enc(id)}/gastos`, gasto);
export const buscarProveedores = (q) => apiGet(`/proveedores/buscar${qs({ q })}`);
export const resolverProveedor = (datos) => apiPost('/proveedores/resolver', datos);
// Catálogo de productos de compra
export const buscarProductos = (q) => apiGet(`/productos/buscar${qs({ q })}`);
export const listProductos = (sucursalId,q='') => apiGet(`/productos${qs({sucursalId,q})}`);
export const listCategoriasProductos = () => apiGet('/productos/categorias');
export const crearCategoriaProducto = nombre => apiPost('/productos/categorias',{nombre});
export const actualizarCategoriaProducto = (id,nombre) => apiPut(`/productos/categorias/${enc(id)}`,{nombre});
export const desactivarCategoriaProducto = id => apiDelete(`/productos/categorias/${enc(id)}`);
export const actualizarMenuProducto = (id,payload) => apiPatch(`/productos/${enc(id)}/menu`,payload);
export const crearProducto = (producto) => apiPost('/productos', producto);
export const solicitarProductoPOS = (nombre) => apiPost('/productos/solicitudes', { nombre });
export const actualizarProducto = (id,producto) => apiPut(`/productos/${enc(id)}`,producto);
export const getMovimientosInventario = (sucursalId) => apiGet(`/productos/inventario/movimientos${qs({sucursalId})}`);
export const ajustarInventario = (payload) => apiPost('/productos/inventario/ajuste',payload);
export const getContextoPOS = () => apiGet('/pos/contexto');
export const listVentasPOS = (sucursalId,aperturaId) => apiGet(`/pos/ventas${qs({sucursalId,aperturaId})}`);
export const crearVentaPOS = (payload) => apiPost('/pos/ventas',payload);
export const autorizarPOS = (payload) => apiPost('/pos/autorizar',payload);
export const listIncidenciasPOS = (sucursalId,estado='Pendiente') => apiGet(`/pos/incidencias${qs({sucursalId,estado})}`);
export const actualizarIncidenciaPOS = (id,estado) => apiPatch(`/pos/incidencias/${enc(id)}`,{estado});
export const contextoPOS = () => apiGet('/pos/contexto');
export const historialVentasPOS = (sucursalId,aperturaId) => apiGet(`/pos/ventas${qs({sucursalId,aperturaId})}`);
export const anularVentaPOS = (id,motivo) => apiPost(`/pos/ventas/${enc(id)}/anular`,{motivo});
export const listRecetas = () => apiGet('/recetas');
export const saveReceta = payload => apiPost('/recetas',payload);
export const listOrdenesProduccion = sucursalId => apiGet(`/recetas/produccion${qs({sucursalId})}`);
export const crearOrdenProduccion = payload => apiPost('/recetas/produccion',payload);
export const completarOrdenProduccion = (id,payload) => apiPost(`/recetas/produccion/${enc(id)}/completar`,payload);
export const listComprasGastos = (sucursalId) => apiGet(`/productos/compras-gastos/resumen${qs({sucursalId})}`);
export const crearCompraAdministrativa = (payload) => apiPost('/productos/compras', payload);
export const buscarTiposGasto = (q) => apiGet(`/tipos-gasto/buscar${qs({ q })}`);
export const resolverTipoGasto = (datos) => apiPost('/tipos-gasto/resolver', datos);
export const buscarBeneficiariosGasto = (q) => apiGet(`/beneficiarios-gasto/buscar${qs({ q })}`);
export const resolverBeneficiarioGasto = (datos) => apiPost('/beneficiarios-gasto/resolver', datos);
export const vincularProducto = (compraItemId, productoId) => apiPost('/productos/vincular', { compraItemId, productoId });
export const getPendientesProveedor = (id, sucursalId) => apiGet(`/proveedores/${enc(id)}/pendientes${qs({ sucursalId })}`);

// Revisión administrativa de cierres (solo admin)
export const getCierreDetalle = (id) => apiGet(`/data/cierres/${enc(id)}/detalle`);
export const registrarDatosSistema = (id, datos) => apiPatch(`/data/cierres/${enc(id)}/sistema`, datos);
export const habilitarCorreccion = (id, motivo) => apiPost(`/data/cierres/${enc(id)}/habilitar-correccion`, { motivo });
// Solicitudes de corrección: el cajero la pide; el administrador aprueba o rechaza.
export const solicitarCorreccion = (id, motivo) => apiPost(`/data/cierres/${enc(id)}/solicitar-correccion`, { motivo });
export const listSolicitudesCorreccion = (sucursalId, estado) => apiGet(`/data/solicitudes-correccion${qs({ sucursalId, estado })}`);
export const responderSolicitudCorreccion = (id, accion, comentario) => apiPost(`/data/solicitudes-correccion/${enc(id)}/${accion}`, { comentario });
export const listAperturasAbiertas = (sucursalId) => apiGet(`/data/aperturas/abiertas${qs({ sucursalId })}`);
export const anularApertura = (id, motivo) => apiPost(`/data/aperturas/${enc(id)}/anular`, { motivo });

// Logo de sucursal: el servidor valida tipo real (JPG/PNG/WEBP) y tamaño (5 MB) y devuelve la URL.
export async function subirLogoSucursal(file) {
  const r = await apiPost('/data/sucursales/logo', { dataBase64: await fileToBase64(file) });
  return r.url;
}

// Liquidación del efectivo de cada cierre y reporte de cierres (solo admin)
export const getLiquidacion = (cierreId) => apiGet(`/liquidaciones/cierre/${enc(cierreId)}`);
export const registrarLiquidacion = (cierreId, mov) => apiPost(`/liquidaciones/cierre/${enc(cierreId)}`, mov);
export const anularLiquidacion = (id, motivo) => apiPost(`/liquidaciones/${enc(id)}/anular`, { motivo });
export const guardarInstrucciones = (cierreId, instrucciones) => apiPut(`/liquidaciones/cierre/${enc(cierreId)}/instrucciones`, { instrucciones });
export const realizarInstruccion = (id, datos) => apiPost(`/liquidaciones/instrucciones/${enc(id)}/realizar`, datos);
export const noRealizarInstruccion = (id, motivo) => apiPost(`/liquidaciones/instrucciones/${enc(id)}/no-realizado`, { motivo });
export const listCuentasBancarias = (sucursalId) => apiGet(`/liquidaciones/cuentas-bancarias${qs({ sucursalId })}`);
export const crearCuentaBancaria = (cuenta) => apiPost('/liquidaciones/cuentas-bancarias', cuenta);
export const listCuentasProveedor = (proveedorId) => apiGet(`/liquidaciones/proveedores/${enc(proveedorId)}/cuentas`);
export const crearCuentaProveedor = (proveedorId, cuenta) => apiPost(`/liquidaciones/proveedores/${enc(proveedorId)}/cuentas`, cuenta);
export const getEstadosLiquidacion = (sucursalId, desde, hasta) => apiGet(`/liquidaciones/estados${qs({ sucursalId, desde, hasta })}`);
export const getReporteLiquidacion = (filtros) => apiGet(`/liquidaciones/reporte${qs(filtros)}`);
export const getResultados = (filtros) => apiGet(`/resultados${qs(filtros)}`);
export const getReportePagos = (filtros) => apiGet(`/reportes/pagos${qs(filtros)}`);
export const getReporteComprasProductos = (filtros) => apiGet(`/reportes/compras-productos${qs(filtros)}`);
export const getReporteCuentasPorPagar = (filtros) => apiGet(`/reportes/cuentas-por-pagar${qs(filtros)}`);
export const getReporteProveedores = (filtros) => apiGet(`/reportes/proveedores${qs(filtros)}`);

// Bancos (solo admin): cuentas con saldo y movimientos
export const getCuentasBanco = (filtros) => apiGet(`/bancos/cuentas${qs(filtros)}`);
export const crearCuentaBanco = (cuenta) => apiPost('/bancos/cuentas', cuenta);
export const actualizarCuentaBanco = (id, cuenta) => apiPut(`/bancos/cuentas/${enc(id)}`, cuenta);
export const getMovimientosBanco = (filtros) => apiGet(`/bancos/movimientos${qs(filtros)}`);
export const crearMovimientoBanco = (mov) => apiPost('/bancos/movimientos', mov);
export const anularMovimientoBanco = (id, motivo) => apiPost(`/bancos/movimientos/${enc(id)}/anular`, { motivo });
export const getCierresBancarios = (filtros) => apiGet(`/bancos/cierres${qs(filtros)}`);
export const previewCierreBancario = (cuentaId, mes) => apiGet(`/bancos/cierres/preview${qs({ cuentaId, mes })}`);
export const cerrarMesBancario = (datos) => apiPost('/bancos/cierres', datos);

export const crearProductoRapidoPOS = (datos) => apiPost('/productos/rapidos', datos);
