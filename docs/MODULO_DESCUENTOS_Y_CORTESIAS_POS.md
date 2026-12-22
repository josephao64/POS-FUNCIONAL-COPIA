# Módulo de Descuentos y Cortesías POS

## Alcance
Permite configurar descuentos porcentuales (`0.01%` a `100%`) y cortesías (`100%`) desde el panel administrativo (`/descuentos`) y aplicarlos de forma controlada en el Punto de Venta (`/pos`), tanto en ventas directas (`Para llevar`) como en cobros de cuentas de mesa.

## Reglas de negocio
- **Configuración administrativa (`/descuentos`)**:
  - Solo accesible para `admin` (alcance de su sucursal) y `superadmin` (alcance por sucursal o global para todas las sucursales).
  - Cada regla define `codigo` único por alcance (mayúsculas, sin espacios, 2–32 caracteres), `nombre`, `porcentaje` (`0.01` a `100.00` con precisión decimal de 2 decimales), estado `activo`, opción `aplica_todos_admins` y lista de usuarios autorizados (`pos_descuento_usuarios`).
  - Debe existir al menos un usuario autorizado o estar habilitada la opción `aplica_todos_admins`.
- **Aplicación en POS**:
  - Desde el botón **Descuento** del POS se aplica ingresando únicamente el **código de descuento** asignado al empleado (sin solicitar credenciales adicionales en el cobro), con validación en backend (`POST /pos/descuentos/autorizar`) y límite de intentos.
  - La validación emite un token firmado de corta duración (30 minutos) vinculado a la sucursal y apertura de caja activa.
- **Cortesía automática al 100%**:
  - Todo descuento del `100%` se clasifica automáticamente como **Cortesía** (`es_cortesia = true`, `total = Q 0.00`, `forma_pago = 'Cortesia'`).
  - Se emite como **Ticket interno** (`tipo = 'Ticket'`, `regla = 'Cortesía'`, `estado = 'Interno'`), sin consumir contador ni generar factura FEL por `Q 0.00`.
  - Se mantiene íntegro el consumo de inventario/recetas y el envío de comandas a cocina.
  - En arqueo y cierre de caja, el efectivo esperado y los demás medios de pago suman `total` neto, evitando descuadres por montos descontados o cortesías.
- **Trazabilidad y comprobantes**:
  - `pos_ventas` guarda el detalle histórico (`subtotal`, `descuento_id`, `descuento_codigo`, `descuento_nombre`, `descuento_porcentaje`, `descuento_monto`, `es_cortesia`, `descuento_autorizado_por`, `descuento_autorizado_nombre`, `descuento_motivo`).
  - El ticket en pantalla, la impresión térmica (80 mm), el PDF y `/ventas` muestran el subtotal, el descuento o etiqueta **CORTESÍA (100% DESCUENTO)** y el usuario que autorizó.
  - Todas las altas, ediciones, cambios de estado y cobros con descuento/cortesía se registran en `bitacora`.

- **Gestión directa desde Usuarios (`/usuarios`)**:
  - La tabla de cuentas incluye la columna **Descuento / Código POS** (con filtro dedicado) mostrando el estado de cada usuario (`Código activo` + código y porcentaje, `Solo usuario` sin código directo, `Sin código`, o `No aplica` para roles fuera del POS como cocina/bodega).
  - Permite habilitar, configurar o deshabilitar el descuento/cortesía de cada usuario y elegir si cuenta con **Código POS habilitado** (`permite_codigo = true`) o **Solo usuario y contraseña** (`permite_codigo = false`), sincronizado directamente con `pos_descuentos` y `/descuentos`.
  - Si `permite_codigo = false`, el backend rechaza el uso de ese código en la pestaña **Por código** del POS y solo permite aplicarlo autenticando usuario + contraseña.

## Migraciones
- `backend/db/migrations/074_descuentos_cortesias_pos.sql` (aditiva e idempotente).
- `backend/db/migrations/075_descuentos_permite_codigo.sql` (aditiva e idempotente).
