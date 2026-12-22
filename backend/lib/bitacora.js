// backend/lib/bitacora.js
// Bitácora general del sistema (transversal a todos los módulos). Retención: 30 días.
//
// Cómo funciona:
//  - Un middleware (montado antes de las rutas /api) observa toda petición que cambia datos
//    (POST/PUT/PATCH/DELETE). El CATALOGO de abajo le da módulo, acción, entidad y una descripción
//    legible; lo que no esté catalogado igual se registra con una etiqueta genérica.
//  - Para ediciones toma una "foto" de columnas elegidas antes y después: así guarda solo los
//    campos que cambiaron (p. ej. comisión 2.50 → 3.00), nunca el cuerpo completo de la petición.
//  - Las rutas pueden agregar eventos explícitos con req.bitacora({...}) (login, cierre de sesión…).
//  - Se escribe al terminar la respuesta (res 'finish'), fuera de la transacción: si la bitácora
//    falla, la operación principal ya quedó confirmada y no se revierte ni se retrasa.
//    Si la operación falla, se registra el intento como Rechazado (4xx) o Error (5xx).
//  - Nunca se guardan contraseñas, hashes, tokens, cookies ni cabeceras (ver sanitizar()).
// usuario_auditoria y cierre_eventos siguen siendo los historiales permanentes de su pantalla.
const { pool } = require('../db/pool');
const { nombreTurno } = require('./turnos');

const DIAS_RETENCION = 30;
const CADA_MS = 6 * 60 * 60 * 1000; // limpieza cada 6 horas
const LOTE_LIMPIEZA = 5000;
const MUTANTES = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

/* ---------------- Datos seguros ---------------- */
const CLAVE_SENSIBLE = /pass|contrase|hash|token|secret|authorization|autorizaci[oó]n|cookie|base64|^data$|credencial|clave/i;

/** Copia recortada y sin claves sensibles (contraseñas, hashes, tokens, archivos en base64…). */
function sanitizar(v, prof = 0) {
  if (v == null || typeof v === 'number' || typeof v === 'boolean') return v ?? null;
  if (v instanceof Date) return v.toISOString();
  if (typeof v === 'string') return v.length > 300 ? v.slice(0, 300) + '…' : v;
  if (prof >= 3) return '…';
  if (Array.isArray(v)) return v.slice(0, 20).map((x) => sanitizar(x, prof + 1));
  if (typeof v === 'object') {
    const out = {};
    for (const [k, x] of Object.entries(v)) {
      if (CLAVE_SENSIBLE.test(k) || k.startsWith('__')) continue;
      out[k] = sanitizar(x, prof + 1);
    }
    return out;
  }
  return null;
}

const txt = (v, max = 120) => String(v ?? '').trim().slice(0, max);
function q(v) {
  const x = Number(v);
  if (v === '' || v == null || !Number.isFinite(x)) return '';
  return 'Q' + x.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}
const unir = (...partes) => partes.filter((p) => p !== '' && p != null && p !== false).join(' · ');
const sumar = (arr, f) => (Array.isArray(arr) ? arr : []).reduce((s, x) => s + (Number(f(x)) || 0), 0);
const rolTxt = (r) => (r === 'superadmin' ? 'Superadministrador' : r === 'admin' ? 'Administrador' : r === 'viewer' ? 'Cajero' : r || '');

/** Solo los campos que cambiaron entre dos fotos. */
function cambios(antes, despues) {
  if (!antes && !despues) return { anteriores: null, nuevos: null };
  if (!antes) return { anteriores: null, nuevos: limpiarFoto(despues) };
  if (!despues) return { anteriores: limpiarFoto(antes), nuevos: null };
  const a = {}, d = {};
  for (const k of Object.keys(despues)) {
    if (k.startsWith('__')) continue;
    if (JSON.stringify(antes[k]) !== JSON.stringify(despues[k])) { a[k] = antes[k]; d[k] = despues[k]; }
  }
  return Object.keys(d).length ? { anteriores: sanitizar(a), nuevos: sanitizar(d) } : { anteriores: null, nuevos: null };
}
function limpiarFoto(f) {
  const out = {};
  for (const [k, v] of Object.entries(f || {})) if (!k.startsWith('__')) out[k] = v;
  return sanitizar(out);
}
/** Texto "campo: antes → después" para la descripción. */
function textoCambios(ctx, etiquetas = {}, montos = []) {
  const { anteriores, nuevos } = cambios(ctx.antes, ctx.despues);
  if (!nuevos || !anteriores) return '';
  return Object.keys(nuevos).map((k) => {
    const f = (v) => (montos.includes(k) ? q(v) : v === true ? 'Sí' : v === false ? 'No' : v ?? '—');
    return `${etiquetas[k] || k}: ${f(anteriores[k])} → ${f(nuevos[k])}`;
  }).join(', ');
}

/* ---------------- Fotos de registros (antes/después y sucursal) ---------------- */
// suc: expresión SQL que da la sucursal del registro (t = la tabla).
const TABLAS = {
  aperturas: { suc: 't.sucursal_id' },
  cierres: { suc: 't.sucursal_id' },
  pagos: { suc: 't.sucursal_id' },
  depositos: { suc: 't.sucursal_id' },
  cuentas_por_pagar: { suc: 't.sucursal_id' },
  tareas: { suc: 't.sucursal_id' },
  solicitudes_correccion: { suc: 't.sucursal_id' },
  liquidaciones: { suc: 't.sucursal_id' },
  movimientos_bancarios: { suc: 't.sucursal_id' },
  compras: { suc: 't.sucursal_id' },
  pagos_administrativos: { suc: 't.sucursal_id' },
  sucursales: { suc: 't.id' },
  usuarios: { suc: 't.sucursal_id', pk: 'uid' },
  instrucciones_liquidacion: { suc: '(SELECT sucursal_id FROM cierres WHERE id = t.cierre_id)' },
  compra_items: { suc: '(SELECT sucursal_id FROM compras WHERE id = t.compra_id)' },
  proveedores: { suc: 'NULL' },
  cuentas_bancarias: { suc: 'NULL' },
  productos: { suc: 'NULL' },
};

async function foto(def, ctx) {
  const t = TABLAS[def.tabla];
  const id = def.id?.(ctx);
  if (!t || id == null || id === '') return null;
  const cols = (def.campos || []).map((c) => (/^\w+$/.test(c) ? `t.${c}` : c));
  const { rows } = await pool.query(
    `SELECT ${[...cols, `${t.suc} AS __suc`].join(', ')} FROM ${def.tabla} t WHERE t.${t.pk || 'id'} = $1 LIMIT 1`,
    [String(id)]
  );
  return rows[0] || null;
}

/* ---------------- Catálogo de acciones ---------------- */
// m: método, p: ruta (con :parametros), modulo/accion/entidad, desc(ctx) → texto.
// tabla + id(ctx) + campos: foto antes/después (diff) y sucursal del registro.
// ctx = { params, body, query, data (respuesta), antes, despues, perfil }
const P = (ctx) => ctx.params.id;
const CATALOGO = [
  /* ----- Seguridad ----- */
  { m: 'POST', p: '/api/auth/login', omitir: true }, // eventos explícitos en routes/session.js
  { m: 'POST', p: '/api/auth/change-password', modulo: 'Seguridad', accion: 'Cambio de contraseña', entidad: 'Usuario',
    desc: () => 'Intento de cambio de contraseña', soloFallos: true },
  { m: 'POST', p: '/api/auth/logout', modulo: 'Seguridad', accion: 'Cierre de sesión', entidad: 'Usuario',
    entidadId: (c) => c.perfil?.uid, desc: () => 'Cerró sesión' },

  /* ----- Usuarios ----- */
  { m: 'POST', p: '/api/admin/createUser', modulo: 'Usuarios', accion: 'Crear', entidad: 'Usuario',
    tabla: 'usuarios', id: (c) => c.data?.uid, campos: ['username', 'role', 'sucursal_id', 'disabled', 'must_change_password'],
    desc: (c) => unir(txt(c.body.username), rolTxt(c.body.role), c.body.disabled ? 'inactivo' : 'activo',
      c.body.mustChangePassword !== false && 'debe cambiar contraseña') },
  { m: 'POST', p: '/api/admin/updateUser', modulo: 'Usuarios', accion: 'Editar', entidad: 'Usuario',
    tabla: 'usuarios', id: (c) => c.body.uid, campos: ['username', 'role', 'sucursal_id', 'disabled', 'must_change_password'],
    acciones: ['Editar', 'Restablecer contraseña', 'Activar', 'Desactivar', 'Cambio de rol', 'Cambio de sucursal'], accionDe: (c) => {
      if (c.body.password) return 'Restablecer contraseña';
      const { nuevos } = cambios(c.antes, c.despues);
      const a = [];
      if (nuevos && 'disabled' in nuevos) a.push(nuevos.disabled ? 'Desactivar' : 'Activar');
      if (nuevos && 'role' in nuevos) a.push('Cambio de rol');
      if (nuevos && 'sucursal_id' in nuevos) a.push('Cambio de sucursal');
      if (nuevos && 'username' in nuevos) a.push('Editar');
      return a.join(' / ') || 'Editar';
    },
    desc: (c) => unir(c.antes?.username || txt(c.body.username),
      c.body.password ? 'contraseña restablecida, sesiones activas cerradas' : textoCambios(c, {
        username: 'Usuario', role: 'Rol', sucursal_id: 'Sucursal', disabled: 'Deshabilitado', must_change_password: 'Debe cambiar contraseña' })),
    extra: (c) => (c.body.password ? [{ modulo: 'Seguridad', accion: 'Sesiones invalidadas', entidad: 'Usuario', entidadId: c.body.uid,
      descripcion: `Sesiones de ${c.antes?.username || ''} cerradas por restablecimiento de contraseña` }] : []) },
  { m: 'POST', p: '/api/admin/unlockUser', modulo: 'Usuarios', accion: 'Desbloquear', entidad: 'Usuario',
    tabla: 'usuarios', id: (c) => c.body.uid, campos: ['username'], desc: (c) => unir(c.antes?.username, 'bloqueo por intentos retirado') },
  { m: 'POST', p: '/api/admin/deleteUser', modulo: 'Usuarios', accion: 'Eliminar', entidad: 'Usuario', entidadIdDe: (c) => c.body.uid,
    desc: () => 'Intento de eliminar usuario' },

  /* ----- Caja ----- */
  { m: 'POST', p: '/api/data/turnos', modulo: 'Caja', accion: 'Crear turno', entidad: 'Turno', desc: (c) => txt(c.body.nombre) },
  { m: 'POST', p: '/api/data/aperturas', modulo: 'Caja', accion: 'Apertura', entidad: 'Turno',
    tabla: 'aperturas', id: (c) => c.data?.id, campos: ['turno_id', 'efectivo_inicial', 'estado'],
    desc: (c) => unir(`Apertura ${nombreTurno(c.despues?.turno_id || c.body.turnoId)}`, `con ${q(c.body.efectivoInicial)}`) },
  { m: 'POST', p: '/api/data/aperturas/:id/anular', modulo: 'Caja', accion: 'Anular apertura', entidad: 'Turno',
    tabla: 'aperturas', id: P, campos: ['estado'], desc: (c) => `Motivo: ${txt(c.body.motivo, 200)}` },
  { m: 'POST', p: '/api/data/aperturas/:id/compras', modulo: 'Compras', accion: 'Crear', entidad: 'Compra',
    tabla: 'aperturas', id: P, entidadId: (c) => c.data?.id,
    desc: (c) => {
      const items = Array.isArray(c.body.items) ? c.body.items : [];
      const sinCatalogo = items.filter((i) => !i.productoId).length;
      return unir(`Compra a ${txt(c.body.proveedorNombre) || 'proveedor catalogado'}`, q(sumar(items, (i) => Number(i.cantidad) * Number(i.precioUnitario))),
        txt(c.body.tipo), txt(c.body.formaPago), txt(c.body.documento) && `doc. ${txt(c.body.documento)}`,
        sinCatalogo && `${sinCatalogo} producto(s) no catalogado(s)`, c.body.archivoUrl && 'con comprobante');
    } },
  { m: 'POST', p: '/api/data/aperturas/:id/gastos', modulo: 'Gastos', accion: 'Crear', entidad: 'Gasto',
    tabla: 'aperturas', id: P, entidadId: (c) => c.data?.id,
    acciones: ['Crear', 'Pago a proveedor'], accionDe: (c) => (c.body.tipo === 'Pago a proveedor' ? 'Pago a proveedor' : 'Crear'),
    desc: (c) => unir(txt(c.body.tipo) || 'Gasto', txt(c.body.beneficiario),
      q(c.body.monto ?? sumar(c.body.aplicaciones, (a) => a.monto)), txt(c.body.formaPago), c.body.fileUrl && 'con comprobante') },
  { m: 'POST', p: '/api/data/cierres', modulo: 'Caja', accion: 'Cierre', entidad: 'Cierre',
    tabla: 'cierres', id: (c) => c.data?.id, campos: ['estado', 'turno_id', "t.totales->>'diferencia' AS diferencia"],
    sucursalDe: { tabla: 'aperturas', id: (c) => c.body.aperturaId },
    desc: (c) => {
      const v = c.body.ventas || {};
      return unir(`Cierre ${nombreTurno(c.despues?.turno_id)}`, `ventas efectivo ${q(v.efectivo)}`, `tarjeta ${q(v.tarjeta)}`,
        `PedidosYa ${q(v.pedidosYa)}`, v.totalFel != null && `FEL ${q(v.totalFel)}`, v.dejaEnCaja != null && `deja en caja ${q(v.dejaEnCaja)}`,
        Array.isArray(c.body.compras) && c.body.compras.length && `${c.body.compras.length} compra(s)`,
        Array.isArray(c.body.gastos) && c.body.gastos.length && `${c.body.gastos.length} gasto(s)`);
    },
    extra: (c) => (Number(c.despues?.diferencia) ? [{ modulo: 'Caja', accion: 'Diferencia', entidad: 'Cierre', entidadId: c.data?.id,
      descripcion: `Diferencia de ${q(c.despues.diferencia)} en el arqueo` }] : []) },
  { m: 'POST', p: '/api/data/cierres/:id/habilitar-correccion', modulo: 'Cierres', accion: 'Habilitar corrección', entidad: 'Cierre',
    tabla: 'cierres', id: P, campos: ['estado'], desc: (c) => `Motivo: ${txt(c.body.motivo, 200)}` },
  { m: 'POST', p: '/api/data/cierres/:id/solicitar-correccion', modulo: 'Cierres', accion: 'Solicitar corrección', entidad: 'Cierre',
    tabla: 'cierres', id: P, campos: ['estado'], desc: (c) => `Motivo: ${txt(c.body.motivo, 200)}` },
  { m: 'POST', p: '/api/data/solicitudes-correccion/:id/:accion(aprobar|rechazar)', modulo: 'Cierres', entidad: 'Solicitud de corrección',
    acciones: ['Aprobar corrección', 'Rechazar corrección'], accionDe: (c) => (c.params.accion === 'aprobar' ? 'Aprobar corrección' : 'Rechazar corrección'),
    tabla: 'solicitudes_correccion', id: P, campos: ['estado'], desc: (c) => txt(c.body.comentario, 200) },
  { m: 'PUT', p: '/api/data/cierres/:id/correccion', modulo: 'Cierres', accion: 'Corregir cierre', entidad: 'Cierre',
    tabla: 'cierres', id: P, campos: ['estado', "t.totales->>'diferencia' AS diferencia"],
    desc: (c) => unir('Cuadre corregido por el cajero', textoCambios(c, { estado: 'Estado', diferencia: 'Diferencia' }, ['diferencia'])) },
  { m: 'PATCH', p: '/api/data/cierres/:id/sistema', modulo: 'Cierres', accion: 'Registrar montos del sistema', entidad: 'Cierre',
    tabla: 'cierres', id: P, campos: ['estado', "t.totales->>'diferencia' AS diferencia"],
    desc: (c) => unir(`Efectivo ${q(c.body.efectivo)}`, `tarjeta ${q(c.body.tarjeta)}`, `PedidosYa ${q(c.body.pedidosYa)}`,
      c.despues?.diferencia != null && `diferencia ${q(c.despues.diferencia)}`) },
  { m: 'PATCH', p: '/api/data/cierres/:id/faltante', modulo: 'Cierres', accion: 'Ajuste de faltante', entidad: 'Cierre',
    tabla: 'cierres', id: P, campos: ['faltante_pagado'], desc: (c) => textoCambios(c, { faltante_pagado: 'Faltante pagado' }, ['faltante_pagado']) || `Faltante pagado ${q(c.body.faltantePagado)}` },
  { m: 'DELETE', p: '/api/data/cierres/:id', modulo: 'Cierres', accion: 'Eliminar', entidad: 'Cierre',
    tabla: 'cierres', id: P, campos: ['fecha', 'turno_id', 'username', 'estado'], desc: (c) => unir('Cierre eliminado', c.antes?.username, nombreTurno(c.antes?.turno_id)) },
  { m: 'POST', p: '/api/data/pagos', modulo: 'Pagos', accion: 'Crear', entidad: 'Pago', entidadId: (c) => c.data?.id,
    sucursalDe: { tabla: 'aperturas', id: (c) => c.body.aperturaId },
    desc: (c) => unir(`${(c.body.items || []).length} pago(s)`, q(sumar(c.body.items, (i) => i.monto)),
      [...new Set((c.body.items || []).map((i) => txt(i.categoria, 40)).filter(Boolean))].join(', ')) },
  { m: 'PUT', p: '/api/data/pagos/:id', modulo: 'Pagos', accion: 'Editar', entidad: 'Pago',
    tabla: 'pagos', id: P, campos: ['total_utilizado'], desc: (c) => textoCambios(c, { total_utilizado: 'Total' }, ['total_utilizado']) || 'Pago editado' },
  { m: 'DELETE', p: '/api/data/pagos/:id', modulo: 'Pagos', accion: 'Eliminar', entidad: 'Pago',
    tabla: 'pagos', id: P, campos: ['total_utilizado'], desc: (c) => `Pago eliminado ${q(c.antes?.total_utilizado)}` },
  { m: 'PUT', p: '/api/data/categorias', modulo: 'Configuración', accion: 'Modificar categorías', entidad: 'Categorías',
    entidadIdDe: (c) => txt(c.body.scope), desc: (c) => `${txt(c.body.scope)}: ${(c.body.categorias || []).length} categoría(s)` },
  { m: 'POST', p: '/api/data/archivos', modulo: 'Comprobantes', accion: 'Adjuntar', entidad: 'Archivo', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.nombre, 120), txt(c.body.mime, 60)) },

  /* ----- Sucursales / configuración ----- */
  { m: 'POST', p: '/api/data/sucursales/logo', modulo: 'Sucursales', accion: 'Subir logo', entidad: 'Sucursal', desc: () => 'Logo subido' },
  { m: 'POST', p: '/api/data/sucursales', modulo: 'Sucursales', accion: 'Crear', entidad: 'Sucursal',
    tabla: 'sucursales', id: (c) => c.data?.id, campos: ['nombre', 'activo', 'modalidad_caja'], desc: (c) => txt(c.body.nombre) },
  { m: 'PUT', p: '/api/data/sucursales/:id', modulo: 'Sucursales', accion: 'Modificar', entidad: 'Sucursal',
    tabla: 'sucursales', id: P, campos: ['nombre', 'empresa', 'ubicacion', 'activo', 'comision_tarjeta', 'comision_pedidosya', 'modalidad_caja', 'logo_url'],
    acciones: ['Modificar', 'Activar', 'Desactivar'], accionDe: (c) => { const { nuevos } = cambios(c.antes, c.despues); return nuevos && 'activo' in nuevos ? (nuevos.activo ? 'Activar' : 'Desactivar') : 'Modificar'; },
    desc: (c) => unir(c.despues?.nombre || c.antes?.nombre, textoCambios(c, { nombre: 'Nombre', empresa: 'Empresa', ubicacion: 'Ubicación', activo: 'Activa',
      comision_tarjeta: 'Comisión tarjeta %', comision_pedidosya: 'Comisión PedidosYa %', modalidad_caja: 'Modalidad de caja', logo_url: 'Logo' })) },
  { m: 'DELETE', p: '/api/data/sucursales/:id', modulo: 'Sucursales', accion: 'Eliminar', entidad: 'Sucursal',
    tabla: 'sucursales', id: P, campos: ['nombre'], desc: (c) => c.antes?.nombre || '' },
  { m: 'PUT', p: '/api/finanzas/reserva', modulo: 'Caja', accion: 'Dinero dejado en caja (reserva)', entidad: 'Sucursal',
    tabla: 'sucursales', id: (c) => c.query.sucursalId || c.body.sucursalId, campos: ['reserva_apertura'],
    desc: (c) => textoCambios(c, { reserva_apertura: 'Reserva de apertura' }, ['reserva_apertura']) || `Reserva ${q(c.body.monto)}` },

  /* ----- Depósitos y cuentas por pagar ----- */
  { m: 'POST', p: '/api/finanzas/depositos', modulo: 'Depósitos', accion: 'Crear', entidad: 'Depósito', entidadId: (c) => c.data?.id,
    desc: (c) => unir(q(c.body.monto), txt(c.body.referencia) && `ref. ${txt(c.body.referencia)}`, txt(c.body.observacion, 160)) },
  { m: 'POST', p: '/api/finanzas/depositos/:id/anular', modulo: 'Depósitos', accion: 'Anular', entidad: 'Depósito',
    tabla: 'depositos', id: P, campos: ['estado', 'monto'], desc: (c) => `Depósito ${q(c.antes?.monto)} anulado` },
  { m: 'POST', p: '/api/finanzas/cuentas-por-pagar', modulo: 'Compras', accion: 'Crear cuenta por pagar', entidad: 'Cuenta por pagar', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.tipo).replace(/_/g, ' '), q(c.body.total), txt(c.body.referencia) && `ref. ${txt(c.body.referencia)}`) },
  { m: 'PUT', p: '/api/finanzas/cuentas-por-pagar/:id/vencimiento', modulo: 'Compras', accion: 'Cambiar vencimiento', entidad: 'Cuenta por pagar',
    tabla: 'cuentas_por_pagar', id: P, campos: ['vencimiento'], desc: (c) => textoCambios(c, { vencimiento: 'Vencimiento' }) },
  { m: 'POST', p: '/api/finanzas/cuentas-por-pagar/:id/pagar', modulo: 'Pagos', accion: 'Pagar cuenta por pagar', entidad: 'Cuenta por pagar',
    tabla: 'cuentas_por_pagar', id: P, campos: ['proveedor', 'pagado'], desc: (c) => unir(c.antes?.proveedor, `abono ${q(c.body.monto)}`, c.body.cuentaBancariaId ? 'desde banco' : 'en efectivo') },

  /* ----- Agenda ----- */
  { m: 'POST', p: '/api/finanzas/tareas', modulo: 'Agenda', accion: 'Crear', entidad: 'Tarea', entidadId: (c) => c.data?.id, desc: (c) => txt(c.body.titulo) },
  { m: 'PUT', p: '/api/finanzas/tareas/:id', modulo: 'Agenda', accion: 'Modificar', entidad: 'Tarea',
    tabla: 'tareas', id: P, campos: ['titulo', 'estado', 'prioridad', 'inicio_at'], desc: (c) => unir(c.despues?.titulo, textoCambios(c, { titulo: 'Título', estado: 'Estado', prioridad: 'Prioridad', inicio_at: 'Inicio' })) },
  { m: 'POST', p: '/api/finanzas/tareas/:id/:accion(completar|reabrir)', modulo: 'Agenda', entidad: 'Tarea',
    acciones: ['Completar', 'Reabrir'], accionDe: (c) => (c.params.accion === 'completar' ? 'Completar' : 'Reabrir'), tabla: 'tareas', id: P, campos: ['titulo', 'estado'], desc: (c) => c.antes?.titulo || '' },
  { m: 'POST', p: '/api/finanzas/tareas/importar', modulo: 'Agenda', accion: 'Importar', entidad: 'Tarea',
    desc: (c) => `${(c.body.tareas || []).length} tarea(s) enviadas, ${c.data?.importadas ?? '?'} importadas` },

  /* ----- Bancos ----- */
  { m: 'POST', p: '/api/bancos/cuentas', modulo: 'Bancos', accion: 'Crear cuenta', entidad: 'Cuenta bancaria', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.banco), txt(c.body.nombre), c.body.numero && `****${String(c.body.numero).slice(-4)}`) },
  { m: 'PUT', p: '/api/bancos/cuentas/:id', modulo: 'Bancos', accion: 'Modificar cuenta', entidad: 'Cuenta bancaria',
    tabla: 'cuentas_bancarias', id: P, campos: ['nombre', 'banco', 'tipo_cuenta', 'activo', 'saldo_inicial'],
    desc: (c) => unir(c.despues?.nombre || c.despues?.banco, textoCambios(c, { nombre: 'Nombre', banco: 'Banco', tipo_cuenta: 'Tipo', activo: 'Activa', saldo_inicial: 'Saldo inicial' }, ['saldo_inicial'])) },
  { m: 'POST', p: '/api/bancos/movimientos', modulo: 'Bancos', accion: 'Registrar movimiento', entidad: 'Movimiento bancario', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.tipo).replace(/_/g, ' '), q(c.body.monto), txt(c.body.descripcion, 160)) },
  { m: 'POST', p: '/api/bancos/movimientos/:id/anular', modulo: 'Bancos', accion: 'Anular movimiento', entidad: 'Movimiento bancario',
    tabla: 'movimientos_bancarios', id: P, campos: ['estado', 'monto', 'tipo'], desc: (c) => unir(c.antes?.tipo, q(c.antes?.monto), `Motivo: ${txt(c.body.motivo, 160)}`) },
  { m: 'POST', p: '/api/bancos/cierres', modulo: 'Bancos', accion: 'Cierre bancario', entidad: 'Cierre bancario', entidadId: (c) => c.data?.id,
    desc: (c) => unir(`Mes ${txt(c.body.mes, 7)}`, c.body.saldoBanco != null && `saldo banco ${q(c.body.saldoBanco)}`) },

  /* ----- Liquidaciones ----- */
  { m: 'POST', p: '/api/liquidaciones/cierre/:id', modulo: 'Liquidaciones', accion: 'Liquidar cierre', entidad: 'Cierre',
    tabla: 'cierres', id: P, entidadId: (c) => c.data?.id || P(c), desc: (c) => unir(txt(c.body.tipo), q(c.body.monto), txt(c.body.formaPago)) },
  { m: 'POST', p: '/api/liquidaciones/:id/anular', modulo: 'Liquidaciones', accion: 'Anular', entidad: 'Liquidación',
    tabla: 'liquidaciones', id: P, campos: ['estado', 'monto', 'tipo'], desc: (c) => unir(c.antes?.tipo, q(c.antes?.monto), `Motivo: ${txt(c.body.motivo, 160)}`) },
  { m: 'POST', p: '/api/liquidaciones/instrucciones/:id/realizar', modulo: 'Liquidaciones', accion: 'Confirmar instrucción', entidad: 'Instrucción',
    tabla: 'instrucciones_liquidacion', id: P, campos: ['estado', 'tipo', 'monto'], desc: (c) => unir(c.antes?.tipo, q(c.antes?.monto), c.body.archivoUrl && 'con comprobante') },
  { m: 'POST', p: '/api/liquidaciones/instrucciones/:id/no-realizado', modulo: 'Liquidaciones', accion: 'Instrucción no realizada', entidad: 'Instrucción',
    tabla: 'instrucciones_liquidacion', id: P, campos: ['estado'], desc: (c) => `Motivo: ${txt(c.body.motivo, 160)}` },
  { m: 'POST', p: '/api/liquidaciones/cuentas-bancarias', modulo: 'Bancos', accion: 'Crear cuenta', entidad: 'Cuenta bancaria',
    desc: (c) => unir(txt(c.body.banco), c.body.numero && `****${String(c.body.numero).slice(-4)}`) },
  { m: 'POST', p: '/api/liquidaciones/proveedores/:id/cuentas', modulo: 'Proveedores', accion: 'Agregar cuenta bancaria', entidad: 'Proveedor',
    tabla: 'proveedores', id: P, campos: ['nombre'], desc: (c) => unir(c.antes?.nombre, txt(c.body.banco), c.body.numero && `****${String(c.body.numero).slice(-4)}`) },
  { m: 'PUT', p: '/api/liquidaciones/cierre/:id/instrucciones', modulo: 'Liquidaciones', accion: 'Modificar instrucciones', entidad: 'Cierre',
    tabla: 'cierres', id: P, desc: (c) => `${(c.body.instrucciones || []).length} instrucción(es)` },

  /* ----- Pagos administrativos ----- */
  { m: 'POST', p: '/api/pagos-administrativos', modulo: 'Pagos', accion: 'Pago administrativo', entidad: 'Pago administrativo', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.tipo), txt(c.body.beneficiario), q(c.body.monto), txt(c.body.formaPago), c.body.archivoUrl && 'con comprobante') },

  /* ----- Inventario / productos ----- */
  { m: 'POST', p: '/api/productos/solicitudes', modulo: 'Inventario', accion: 'Solicitar alta de producto', entidad: 'Producto', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.nombre), 'pendiente de configuración administrativa') },
  { m: 'POST', p: '/api/productos', modulo: 'Inventario', accion: 'Crear producto', entidad: 'Producto', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.nombre), txt(c.body.unidad), txt(c.body.categoria)) },
  { m: 'POST', p: '/api/pos/autorizar', modulo: 'Caja', accion: 'Autorizar venta en caja', entidad: 'Producto', entidadId: (c) => c.body?.productoId || null,
    desc: (c) => unir(c.data?.autorizadoPor && `Autorizado por ${txt(c.data.autorizadoPor)}`, c.data?.motivo && `Motivo: ${txt(c.data.motivo, 200)}`, c.data?.productoActualizado && `${txt(c.data.productoActualizado.nombre)} (${q(c.data.productoActualizado.precioVenta)})`) },
  { m: 'POST', p: '/api/pos/ventas', modulo: 'Caja', accion: 'Registrar venta POS', entidad: 'Venta POS', entidadId: (c) => c.data?.id,
    desc: (c) => unir(`Venta #${c.data?.numero || ''}`, q(c.data?.total), c.data?.faltantes?.length && `${c.data.faltantes.length} excepción(es) autorizadas por ${txt(c.data.autorizadoPor)}`, c.data?.autorizacionMotivo && `Motivo: ${txt(c.data.autorizacionMotivo, 200)}`) },
  { m: 'POST', p: '/api/productos/vincular', modulo: 'Inventario', accion: 'Asociar producto no catalogado', entidad: 'Detalle de compra',
    tabla: 'compra_items', id: (c) => c.body.compraItemId, campos: ['producto', 'producto_id'],
    desc: (c) => unir(`"${c.antes?.producto || ''}"`, `→ producto ${txt(c.body.productoId, 40)}`) },

  /* ----- Proveedores ----- */
  { m: 'POST', p: '/api/proveedores/resolver', modulo: 'Compras', accion: 'Asociar proveedor', entidad: 'Compra',
    tabla: 'compras', id: (c) => c.body.compraId, campos: ['proveedor_id', 'proveedor_nombre'],
    desc: (c) => unir(`Compra a "${c.antes?.proveedor_nombre || ''}"`, txt(c.body.nuevoNombre) ? `nuevo proveedor ${txt(c.body.nuevoNombre)}` : 'proveedor catalogado') },
  { m: 'POST', p: '/api/proveedores', modulo: 'Proveedores', accion: 'Crear', entidad: 'Proveedor', entidadId: (c) => c.data?.id,
    desc: (c) => unir(txt(c.body.nombre), txt(c.body.nit) && `NIT ${txt(c.body.nit, 20)}`) },
  { m: 'PUT', p: '/api/proveedores/:id', modulo: 'Proveedores', accion: 'Modificar', entidad: 'Proveedor',
    tabla: 'proveedores', id: P, campos: ['nombre', 'nombre_comercial', 'nit', 'telefono', 'contacto', 'direccion', 'dias_credito', 'activo'],
    acciones: ['Modificar', 'Activar', 'Desactivar'], accionDe: (c) => { const { nuevos } = cambios(c.antes, c.despues); return nuevos && 'activo' in nuevos ? (nuevos.activo ? 'Activar' : 'Desactivar') : 'Modificar'; },
    desc: (c) => unir(c.despues?.nombre, textoCambios(c, { nombre: 'Nombre', nombre_comercial: 'Nombre comercial', nit: 'NIT', telefono: 'Teléfono',
      contacto: 'Contacto', direccion: 'Dirección', dias_credito: 'Días de crédito', activo: 'Activo' })) },

  /* ----- Catálogos de gasto ----- */
  { m: 'POST', p: '/api/tipos-gasto/resolver', modulo: 'Gastos', accion: 'Catalogar tipo de gasto', entidad: 'Cierre',
    tabla: 'cierres', id: (c) => c.body.cierreId, desc: (c) => unir(`Movimiento #${Number(c.body.indice) + 1}`, txt(c.body.nuevoNombre) && `nuevo tipo ${txt(c.body.nuevoNombre)}`) },
  { m: 'POST', p: '/api/beneficiarios-gasto/resolver', modulo: 'Gastos', accion: 'Catalogar beneficiario', entidad: 'Cierre',
    tabla: 'cierres', id: (c) => c.body.cierreId, desc: (c) => unir(`Movimiento #${Number(c.body.indice) + 1}`, txt(c.body.nuevoNombre) && `nuevo beneficiario ${txt(c.body.nuevoNombre)}`) },
].map((d) => ({ ...d, re: compilar(d.p) }));

/* ---------------- Catálogo para los filtros ----------------
   Módulos y acciones que la bitácora puede registrar, aunque todavía no haya movimientos.
   Incluye los eventos explícitos (login, sesiones…) y las acciones dinámicas (accionDe). */
const EVENTOS_EXPLICITOS = [
  ...['Login exitoso', 'Login fallido', 'Login rechazado', 'Bloqueo por intentos', 'Cambio de contraseña', 'Sesiones invalidadas']
    .map((accion) => ({ modulo: 'Seguridad', accion })), // routes/session.js y extra de updateUser
  { modulo: 'Caja', accion: 'Diferencia' }, // extra del cierre
];
const ORDEN_MODULOS = ['Seguridad', 'Usuarios', 'Caja', 'Cierres', 'Compras', 'Gastos', 'Pagos', 'Depósitos', 'Liquidaciones', 'Bancos',
  'Inventario', 'Proveedores', 'Sucursales', 'Configuración', 'Agenda', 'Comprobantes'];

/** [{ modulo, accion }] sin repetir, en orden de módulo. */
function catalogoAcciones() {
  const vistos = new Set(), lista = [];
  const agregar = (modulo, accion) => { const k = modulo + '|' + accion; if (modulo && accion && !vistos.has(k)) { vistos.add(k); lista.push({ modulo, accion }); } };
  for (const d of CATALOGO) {
    if (d.omitir) continue;
    if (d.accion) agregar(d.modulo, d.accion);
    for (const a of d.acciones || []) agregar(d.modulo, a);
  }
  for (const e of EVENTOS_EXPLICITOS) agregar(e.modulo, e.accion);
  return lista.sort((a, b) => ordenModulo(a.modulo) - ordenModulo(b.modulo) || a.modulo.localeCompare(b.modulo));
}
function ordenModulo(m) { const i = ORDEN_MODULOS.indexOf(m); return i < 0 ? ORDEN_MODULOS.length : i; }

function compilar(p) {
  const src = p.split('/').map((seg) => {
    const m = /^:(\w+)(?:\(([^)]+)\))?$/.exec(seg);
    if (!m) return seg.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    return `(?<${m[1]}>${m[2] || '[^/]+'})`;
  }).join('/');
  return new RegExp(`^${src}/?$`);
}

function buscar(method, path) {
  for (const d of CATALOGO) {
    if (d.m !== method) continue;
    const m = d.re.exec(path);
    if (m) return { def: d, params: { ...(m.groups || {}) } };
  }
  return null;
}

/* ---------------- Registro ---------------- */
const MODULO_POR_RUTA = { auth: 'Seguridad', admin: 'Usuarios', data: 'Caja', finanzas: 'Finanzas', bancos: 'Bancos', liquidaciones: 'Liquidaciones',
  'pagos-administrativos': 'Pagos', productos: 'Inventario', proveedores: 'Proveedores', 'tipos-gasto': 'Gastos', 'beneficiarios-gasto': 'Gastos' };
const ACCION_POR_METODO = { POST: 'Crear', PUT: 'Modificar', PATCH: 'Modificar', DELETE: 'Eliminar' };

async function insertar(r) {
  await pool.query(
    `INSERT INTO bitacora (usuario_uid, usuario_nombre, rol, sucursal_id, sucursal_nombre, modulo, accion, entidad, entidad_id,
                           descripcion, resultado, datos_anteriores, datos_nuevos, ruta, ip)
     VALUES ($1, $2, $3, $4::text, (SELECT nombre FROM sucursales WHERE id = $4::text), $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)`,
    [r.usuarioUid || null, txt(r.usuarioNombre, 120), r.rol || null, r.sucursalId || null, txt(r.modulo, 60) || 'Sistema', txt(r.accion, 80) || 'Acción',
      r.entidad ? txt(r.entidad, 80) : null, r.entidadId != null && r.entidadId !== '' ? txt(r.entidadId, 80) : null,
      txt(r.descripcion, 600), r.resultado || 'Exitoso',
      r.anteriores ? JSON.stringify(sanitizar(r.anteriores)) : null, r.nuevos ? JSON.stringify(sanitizar(r.nuevos)) : null,
      txt(r.ruta, 200), txt(r.ip, 64) || null]
  );
}

const seguro = (f, ctx, porDefecto = '') => { try { return f ? f(ctx) ?? porDefecto : porDefecto; } catch { return porDefecto; } };

async function finalizar(req, res, match, ctx, explicitos, respuesta) {
  const status = res.statusCode;
  const ok = status < 400;
  const def = match?.def;
  const perfil = req.perfil || null;
  ctx.perfil = perfil;
  ctx.data = respuesta?.data;

  if (ok && def?.tabla) ctx.despues = await foto(def, ctx).catch(() => null);
  if (def?.sucursalDe) ctx.sucursalRef = await foto({ ...def.sucursalDe, campos: [] }, ctx).catch(() => null);

  const sucursalPorDefecto = ctx.antes?.__suc ?? ctx.despues?.__suc ?? ctx.sucursalRef?.__suc
    ?? (ctx.body.sucursalId || ctx.query.sucursalId || null)
    ?? null;
  const sucursalDe = (e) => ('sucursalId' in e ? e.sucursalId : sucursalPorDefecto ?? (perfil?.role === 'viewer' ? perfil.sucursalId : null));
  const base = (e) => ({
    usuarioUid: e.usuario?.uid ?? perfil?.uid, usuarioNombre: e.usuario?.nombre ?? perfil?.username ?? '', rol: e.usuario?.rol ?? perfil?.role,
    sucursalId: sucursalDe(e), ruta: `${req.method} ${req.path}`, ip: req.ip,
  });

  const registros = [];
  if (ok) {
    if (explicitos.length) registros.push(...explicitos.map((e) => ({ ...base(e), ...e, resultado: e.resultado || 'Exitoso' })));
    else if (def && !def.omitir && !def.soloFallos) {
      const { anteriores, nuevos } = cambios(ctx.antes, ctx.despues);
      const principal = { modulo: def.modulo, accion: seguro(def.accionDe, ctx, def.accion) || def.accion, entidad: def.entidad,
        entidadId: seguro(def.entidadId, ctx, null) ?? seguro(def.entidadIdDe, ctx, null) ?? seguro(def.id, ctx, null),
        descripcion: seguro(def.desc, ctx), resultado: 'Exitoso', anteriores, nuevos };
      registros.push({ ...base(principal), ...principal });
      for (const e of seguro(def.extra, ctx, [])) registros.push({ ...base(e), ...e, resultado: 'Exitoso' });
    } else if (!def) {
      const seg = req.path.split('/')[2] || '';
      const e = { modulo: MODULO_POR_RUTA[seg] || 'Sistema', accion: ACCION_POR_METODO[req.method], entidad: req.path, descripcion: `${req.method} ${req.path}`, resultado: 'Exitoso' };
      registros.push({ ...base(e), ...e });
    }
  } else {
    // La operación no se aplicó: solo eventos explícitos con resultado propio (p. ej. login fallido) y el intento.
    registros.push(...explicitos.filter((e) => e.resultado).map((e) => ({ ...base(e), ...e })));
    if (!def?.omitir) {
      const seg = req.path.split('/')[2] || '';
      const motivo = txt(respuesta?.message, 200);
      const e = {
        modulo: def?.modulo || MODULO_POR_RUTA[seg] || 'Sistema',
        accion: (def && (seguro(def.accionDe, ctx, def.accion) || def.accion)) || ACCION_POR_METODO[req.method],
        entidad: def?.entidad || req.path,
        entidadId: def ? seguro(def.id, ctx, null) ?? seguro(def.entidadIdDe, ctx, null) : null,
        descripcion: unir(def ? seguro(def.desc, ctx) : `${req.method} ${req.path}`, motivo && `Motivo: ${motivo}`),
        resultado: status >= 500 ? 'Error' : 'Rechazado',
      };
      registros.push({ ...base(e), ...e });
    }
  }
  for (const r of registros) await insertar(r);
}

/** Middleware: se monta una vez, antes de las rutas /api. */
function middleware(req, res, next) {
  if (!MUTANTES.has(req.method) || !req.path.startsWith('/api/')) return next();
  const match = buscar(req.method, req.path);
  const ctx = { params: match?.params || {}, body: req.body && typeof req.body === 'object' ? req.body : {}, query: req.query || {} };
  const explicitos = [];
  req.bitacora = (evento) => { explicitos.push(evento); };

  let respuesta;
  const json = res.json.bind(res);
  res.json = (cuerpo) => { respuesta = cuerpo; return json(cuerpo); };
  res.on('finish', () => {
    setImmediate(() => {
      finalizar(req, res, match, ctx, explicitos, respuesta)
        .catch((e) => console.error(`❌ Bitácora (${req.method} ${req.path}):`, e.message));
    });
  });

  if (!match?.def.tabla) return next();
  foto(match.def, ctx).then((f) => { ctx.antes = f; }, () => {}).finally(() => next());
}

/* ---------------- Retención (30 días) ---------------- */
async function limpiarBitacora() {
  let total = 0;
  // Por lotes pequeños para no bloquear la tabla ni la operación normal.
  for (;;) {
    const { rowCount } = await pool.query(
      `DELETE FROM bitacora WHERE id IN (
         SELECT id FROM bitacora WHERE fecha_hora < now() - make_interval(days => $1) ORDER BY fecha_hora LIMIT $2)`,
      [DIAS_RETENCION, LOTE_LIMPIEZA]
    );
    total += rowCount;
    if (rowCount < LOTE_LIMPIEZA) break;
  }
  if (total) console.log(`🗑️  Bitácora: ${total} registro(s) de más de ${DIAS_RETENCION} días eliminados`);
  return total;
}

function programarLimpiezaBitacora() {
  const correr = () => limpiarBitacora().catch((e) => console.error('❌ Limpieza de bitácora:', e.message));
  setTimeout(correr, 45 * 1000).unref();
  setInterval(correr, CADA_MS).unref();
}

module.exports = { middleware, limpiarBitacora, programarLimpiezaBitacora, sanitizar, DIAS_RETENCION, CATALOGO, buscar,
  catalogoAcciones, ordenModulo, RESULTADOS: ['Exitoso', 'Fallido', 'Rechazado', 'Error'] };
