# POS-FUNCIONAL-COPIA

Sistema de **Control Operativo** desarrollado por **SISTEMI**.

Plataforma integral para gestión operativa de sucursales, punto de venta (POS), inventario, compras, gastos, recetas, producción, turnos y arqueos de caja.

## Módulos principales
- **Caja / Punto de Venta (POS)**: Aperturas, ventas, autorizaciones administrativas de excepción con faltantes o precios pendientes, arqueo y cierres de turno.
- **Inventario y Recetas**: Productos de venta directa, productos preparados, insumos, órdenes de producción y control de mermas.
- **Compras y Gastos**: Compras de insumos, gastos operativos de turno, control de comprobantes y pagos administrativos.
- **Administración y Auditoría**: Gestión de sucursales, usuarios, roles y bitácora de auditoría detallada de 30 días.

## Alta inicial del superadmin

En una instalación que todavía no tiene una cuenta superadmin, configura el secreto aleatorio `SUPERADMIN_BOOTSTRAP_TOKEN` (al menos 32 caracteres; por ejemplo, genera uno con `openssl rand -hex 32`) como **GitHub Actions secret**. El workflow lo instala en el `.env` privado del servidor y reinicia la API; también puede configurarse directamente en ese `.env`. El login mostrará **Crear superadmin inicial** si todavía no existe esa cuenta. El formulario pedirá el secreto y una contraseña nueva; al crearse el usuario, el endpoint se deshabilita automáticamente. No guardes el secreto en el repositorio ni en el código fuente. Si el secret no está configurado, el botón explica cómo habilitarlo, pero no permite insertar la cuenta.
