using System.Data;
using System.Data.Common;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class CocinaConfiguracionRepository(ControlOperativoDbContext db) : ICocinaConfiguracionRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static volatile bool _schemaEnsured;
    private static readonly SemaphoreSlim SchemaLock = new(1, 1);

    public async Task<CocinaImpresionConfig> ObtenerAsync(string sucursalId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sucursalId))
            return new CocinaImpresionConfig(sucursalId);

        return await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT sonido_nueva_orden, metodo_entrega, impresora_cocina, impresora_cocina_modo,
                       origen_impresion, impresora_ventas, impresora_ventas_modo
                FROM cocina_configuracion
                WHERE sucursal_id = @sucursal
                """;
            AddParam(cmd, "sucursal", sucursalId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
                return new CocinaImpresionConfig(sucursalId);

            return new CocinaImpresionConfig(
                sucursalId,
                reader.GetBoolean(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6));
        }, ct);
    }

    public async Task GuardarCocinaAsync(string sucursalId, bool sonidoNuevaOrden, string metodoEntrega,
        string impresoraCocina, string impresoraCocinaModo, string origenImpresion, CancellationToken ct)
    {
        var method = ReglasCocinaAreasImpresion.NormalizarMetodoEntrega(metodoEntrega, permitirVacio: false);
        var mode = ReglasCocinaAreasImpresion.NormalizarModoImpresora(impresoraCocinaModo, permitirVacio: false);
        var origin = ReglasCocinaAreasImpresion.NormalizarOrigenImpresion(origenImpresion, permitirVacio: false);
        var printer = mode == "Navegador" ? "" : ReglasCocinaAreasImpresion.NormalizarImpresora(impresoraCocina);

        await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO cocina_configuracion
                    (sucursal_id, sonido_nueva_orden, metodo_entrega, impresora_cocina, impresora_cocina_modo, origen_impresion, updated_at)
                VALUES
                    (@sucursal, @sonido, @metodo, @impresora, @modo, @origen, now())
                ON CONFLICT (sucursal_id) DO UPDATE SET
                    sonido_nueva_orden = EXCLUDED.sonido_nueva_orden,
                    metodo_entrega = EXCLUDED.metodo_entrega,
                    impresora_cocina = EXCLUDED.impresora_cocina,
                    impresora_cocina_modo = EXCLUDED.impresora_cocina_modo,
                    origen_impresion = EXCLUDED.origen_impresion,
                    updated_at = now()
                """;
            AddParam(cmd, "sucursal", sucursalId);
            AddParam(cmd, "sonido", sonidoNuevaOrden);
            AddParam(cmd, "metodo", method);
            AddParam(cmd, "impresora", printer);
            AddParam(cmd, "modo", mode);
            AddParam(cmd, "origen", origin);
            await cmd.ExecuteNonQueryAsync(ct);
            return 0;
        }, ct);
    }

    public async Task GuardarImpresoraVentasAsync(string sucursalId, string impresoraVentas, string impresoraVentasModo, CancellationToken ct)
    {
        var mode = impresoraVentasModo is "Windows" or "EscPosRaw" or "Tcp9100" or "Navegador" ? impresoraVentasModo : "Navegador";
        var printer = (impresoraVentas ?? "").Trim();

        await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO cocina_configuracion
                    (sucursal_id, impresora_ventas, impresora_ventas_modo, updated_at)
                VALUES
                    (@sucursal, @impresora, @modo, now())
                ON CONFLICT (sucursal_id) DO UPDATE SET
                    impresora_ventas = EXCLUDED.impresora_ventas,
                    impresora_ventas_modo = EXCLUDED.impresora_ventas_modo,
                    updated_at = now()
                """;
            AddParam(cmd, "sucursal", sucursalId);
            AddParam(cmd, "impresora", printer);
            AddParam(cmd, "modo", mode);
            await cmd.ExecuteNonQueryAsync(ct);
            return 0;
        }, ct);
    }

    public async Task<ImpresionTicketComanda?> ObtenerComandaParaImpresionAsync(string id, bool porVentaId, string? sucursalId, CancellationToken ct)
    {
        var list = await ObtenerComandasParaImpresionAsync(id, porVentaId, porEnvioMesaId: false, sucursalId, ct);
        return list.FirstOrDefault();
    }

    public async Task<IReadOnlyList<ImpresionTicketComanda>> ObtenerComandasParaImpresionAsync(
        string id, bool porVentaId, bool porEnvioMesaId, string? sucursalId, CancellationToken ct)
    {
        return await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            var filter = porVentaId ? "c.venta_id = @id" : porEnvioMesaId ? "c.envio_mesa_id = @id" : "c.id = @id";
            var branchFilter = string.IsNullOrWhiteSpace(sucursalId) ? "" : " AND c.sucursal_id = @sucursal";
            cmd.CommandText = $"""
                SELECT c.id,
                       COALESCE(v.numero, cm.numero, 0),
                       s.nombre,
                       COALESCE(u.username, ''),
                       COALESCE(NULLIF(v.cliente, ''), cm.cliente, ''),
                       COALESCE(NULLIF(v.nota, ''), NULLIF(em.nota, ''), cm.nota, ''),
                       c.created_at,
                       COALESCE((
                           SELECT json_agg(json_build_object(
                               'productoId', i.producto_id,
                               'nombre', i.nombre,
                               'cantidad', i.cantidad,
                               'observaciones', i.observaciones,
                               'receta', i.receta_snapshot,
                               'preparacion', i.preparacion_snapshot,
                               'cancelado', i.cancelado
                           ) ORDER BY i.id)::text
                           FROM comanda_items i WHERE i.comanda_id = c.id
                       ), '[]'),
                       COALESCE(c.mesa_codigo, ''),
                       COALESCE(c.mesa_nombre, ''),
                       c.numero_envio,
                       cm.numero,
                       COALESCE(c.aviso_mesa, ''),
                       COALESCE(c.area_preparacion_id, '{AreaPreparacionConstantes.CocinaGeneralId}'),
                       COALESCE(a.nombre, '{AreaPreparacionConstantes.CocinaGeneralNombre}'),
                       COALESCE(cm.origen_pedido,v.origen_pedido,'Restaurante')
                FROM comandas c
                LEFT JOIN pos_ventas v ON v.id = c.venta_id
                LEFT JOIN cuentas_mesa cm ON cm.id = c.cuenta_mesa_id
                LEFT JOIN envios_mesa em ON em.id = c.envio_mesa_id
                LEFT JOIN areas_preparacion a ON a.id = COALESCE(c.area_preparacion_id, '{AreaPreparacionConstantes.CocinaGeneralId}')
                JOIN sucursales s ON s.id = c.sucursal_id
                LEFT JOIN usuarios u ON u.uid = COALESCE(v.created_by, em.actor_uid, cm.responsable_uid)
                WHERE {filter}{branchFilter}
                ORDER BY COALESCE(a.orden, 999), COALESCE(a.nombre, ''), c.created_at, c.id
                """;
            AddParam(cmd, "id", id);
            if (!string.IsNullOrWhiteSpace(sucursalId)) AddParam(cmd, "sucursal", sucursalId);

            var result = new List<ImpresionTicketComanda>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var items = ParseComandaItems(reader.GetString(7));
                result.Add(new ImpresionTicketComanda(
                    reader.GetString(0),
                    reader.GetInt64(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetDateTime(6),
                    items,
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetInt32(10),
                    reader.IsDBNull(11) ? null : reader.GetInt64(11),
                    reader.GetString(12),
                    reader.GetString(13),
                    reader.GetString(14),
                    PedidoModalidad.Etiqueta(reader.GetString(8), reader.GetString(15))));
            }
            return (IReadOnlyList<ImpresionTicketComanda>)result;
        }, ct);
    }

    public async Task MarcarComandaImpresaAsync(string comandaId, string impresoraDestino, CancellationToken ct)
    {
        await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE comandas SET impresa_at = now(), impresora_destino = @destino WHERE id = @id";
            AddParam(cmd, "id", comandaId);
            AddParam(cmd, "destino", (impresoraDestino ?? "").Trim());
            await cmd.ExecuteNonQueryAsync(ct);
            return 0;
        }, ct);
    }

    public async Task<ImpresionTicketVenta?> ObtenerVentaParaImpresionAsync(string ventaId, string? sucursalId, CancellationToken ct)
    {
        return await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            var branchFilter = string.IsNullOrWhiteSpace(sucursalId) ? "" : " AND v.sucursal_id = @sucursal";
            cmd.CommandText = $"""
                SELECT v.id, v.numero, s.nombre, COALESCE(u.username, ''), v.cliente, v.nit,
                       COALESCE(cv.tipo, 'Ticket'), v.forma_pago, v.total, v.recibido, v.cambio, v.created_at,
                       inf.nit, inf.razon_social, inf.nombre_comercial, inf.direccion, inf.establecimiento, inf.regimen,
                       COALESCE((
                           SELECT json_agg(json_build_object(
                               'producto', i.producto_nombre,
                               'complementoNombre', i.complemento_nombre,
                               'cantidad', i.cantidad,
                               'precioUnitario', i.precio_unitario,
                               'subtotal', i.subtotal
                           ) ORDER BY i.id)::text
                           FROM pos_venta_items i WHERE i.venta_id = v.id
                       ), '[]'),
                       COALESCE(v.mesa_codigo, ''),
                       COALESCE(v.mesa_nombre, ''),
                       v.subtotal,
                       COALESCE(v.descuento_porcentaje, 0),
                       COALESCE(v.descuento_monto, 0),
                       COALESCE(v.es_cortesia, false),
                       COALESCE(v.descuento_codigo, ''),
                       COALESCE(v.descuento_nombre, ''),
                       COALESCE(v.descuento_autorizado_nombre, ''), v.origen_pedido
                FROM pos_ventas v
                JOIN sucursales s ON s.id = v.sucursal_id
                LEFT JOIN usuarios u ON u.uid = v.created_by
                LEFT JOIN comprobante_ventas cv ON cv.venta_id = v.id
                LEFT JOIN infile_configuracion inf ON inf.sucursal_id = v.sucursal_id
                WHERE v.id = @id{branchFilter}
                LIMIT 1
                """;
            AddParam(cmd, "id", ventaId);
            if (!string.IsNullOrWhiteSpace(sucursalId)) AddParam(cmd, "sucursal", sucursalId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;

            var tipo = reader.GetString(6);
            ImpresionDatosFel? fel = null;
            if (tipo == "FEL" && !reader.IsDBNull(12))
            {
                fel = new ImpresionDatosFel(
                    reader.GetString(12),
                    reader.IsDBNull(13) ? "" : reader.GetString(13),
                    reader.IsDBNull(14) ? "" : reader.GetString(14),
                    reader.IsDBNull(15) ? "" : reader.GetString(15),
                    reader.IsDBNull(16) ? "" : reader.GetString(16),
                    reader.IsDBNull(17) ? "" : reader.GetString(17));
            }
            var items = JsonSerializer.Deserialize<List<ImpresionVentaItem>>(reader.GetString(18), JsonOptions) ?? [];
            return new ImpresionTicketVenta(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                tipo,
                reader.GetString(7),
                reader.GetDecimal(8),
                reader.GetDecimal(9),
                reader.GetDecimal(10),
                reader.GetDateTime(11),
                items,
                fel,
                reader.GetString(19),
                reader.GetString(20),
                reader.GetDecimal(21),
                reader.GetDecimal(22),
                reader.GetDecimal(23),
                reader.GetBoolean(24),
                reader.GetString(25),
                reader.GetString(26),
                reader.GetString(27),
                PedidoModalidad.Etiqueta(reader.GetString(19), reader.GetString(28)));
        }, ct);
    }

    // ── Áreas de preparación ─────────────────────────────────────────────────

    public async Task<IReadOnlyList<AreaPreparacionResumen>> ListarAreasAsync(string? sucursalId, bool soloActivas, CancellationToken ct)
    {
        return await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            var activeFilter = soloActivas ? "WHERE a.activa" : "";
            var branchParam = string.IsNullOrWhiteSpace(sucursalId) ? "" : sucursalId.Trim();
            cmd.CommandText = $"""
                SELECT a.id,
                       a.nombre,
                       a.descripcion,
                       a.es_predeterminada,
                       a.activa,
                       a.orden,
                       COALESCE(s.impresora, ''),
                       COALESCE(s.impresora_modo, ''),
                       COALESCE(s.metodo_entrega, ''),
                       COALESCE(s.origen_impresion, ''),
                       s.sonido_nueva_orden,
                       (SELECT COUNT(*)::int FROM productos p
                        WHERE p.activo AND p.tipo <> 'Insumo' AND p.requiere_cocina
                          AND COALESCE(p.area_preparacion_id, '{AreaPreparacionConstantes.CocinaGeneralId}') = a.id),
                       (SELECT COUNT(*)::int FROM usuarios u
                        WHERE u.role = 'cocina' AND NOT u.disabled
                          AND (@branch = '' OR u.sucursal_id = @branch)
                          AND u.area_preparacion_id = a.id),
                       (SELECT COUNT(*)::int FROM comandas c
                        WHERE COALESCE(c.area_preparacion_id, '{AreaPreparacionConstantes.CocinaGeneralId}') = a.id
                          AND (@branch = '' OR c.sucursal_id = @branch)
                          AND c.estado NOT IN ('Entregada', 'Completado', 'Cancelado'))
                , COALESCE(s.tono_alerta, 'Clasico'), COALESCE(s.volumen_alerta, 60), COALESCE(s.intervalo_ms, 2200)
                FROM areas_preparacion a
                LEFT JOIN area_preparacion_sucursal s ON s.area_id = a.id AND s.sucursal_id = @branch
                {activeFilter}
                ORDER BY a.orden, lower(a.nombre), a.id
                """;
            AddParam(cmd, "branch", branchParam);
            var list = new List<AreaPreparacionResumen>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                list.Add(new AreaPreparacionResumen(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetBoolean(3),
                    reader.GetBoolean(4),
                    reader.GetInt32(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetBoolean(10),
                    reader.GetInt32(11),
                    reader.GetInt32(12),
                    reader.GetInt32(13), reader.GetString(14), reader.GetInt32(15), reader.GetInt32(16)));
            }
            return (IReadOnlyList<AreaPreparacionResumen>)list;
        }, ct);
    }

    public async Task<AreaPreparacionResumen?> ObtenerAreaAsync(string areaId, string? sucursalId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(areaId)) return null;
        var all = await ListarAreasAsync(sucursalId, soloActivas: false, ct);
        return all.FirstOrDefault(a => string.Equals(a.Id, areaId.Trim(), StringComparison.Ordinal));
    }

    public async Task<AreaPreparacionResumen> GuardarAreaAsync(
        GuardarAreaPreparacionDatos datos, string? sucursalId,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var nombre = ReglasCocinaAreasImpresion.NormalizarNombreArea(datos.Nombre);
        var descripcion = ReglasCocinaAreasImpresion.NormalizarDescripcionArea(datos.Descripcion);
        var orden = Math.Clamp(datos.Orden, 0, 9999);
        var modoSuc = ReglasCocinaAreasImpresion.NormalizarModoImpresora(datos.ImpresoraModoSucursal, permitirVacio: true);
        var impresoraSuc = modoSuc == "Navegador" || modoSuc == "" ? "" : ReglasCocinaAreasImpresion.NormalizarImpresora(datos.ImpresoraSucursal);
        ReglasCocinaAreasImpresion.ValidarConfiguracionImpresora(modoSuc, impresoraSuc, esObligatoriaCuandoNoEsNavegador: true);
        var metodoSuc = ReglasCocinaAreasImpresion.NormalizarMetodoEntrega(datos.MetodoEntregaSucursal, permitirVacio: true);
        var origenSuc = ReglasCocinaAreasImpresion.NormalizarOrigenImpresion(datos.OrigenImpresionSucursal, permitirVacio: true);

        await EnsureSchemaOnDbAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var isNew = string.IsNullOrWhiteSpace(datos.Id);
        AreaPreparacion entity;
        object? before = null;

        var duplicate = await db.AreasPreparacion.AsNoTracking()
            .AnyAsync(a => (isNew || a.Id != datos.Id!.Trim()) && a.Nombre.Trim().ToLower() == nombre.ToLower(), ct);
        if (duplicate)
            throw new InvalidOperationException($"Ya existe un área de preparación llamada '{nombre}'.");

        var now = DateTime.UtcNow;
        if (isNew)
        {
            entity = new AreaPreparacion
            {
                Id = Guid.NewGuid().ToString(),
                Nombre = nombre,
                Descripcion = descripcion,
                EsPredeterminada = false,
                Activa = true,
                Orden = orden,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.AreasPreparacion.Add(entity);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            var id = datos.Id!.Trim();
            entity = await db.AreasPreparacion.FirstOrDefaultAsync(a => a.Id == id, ct)
                ?? throw new InvalidOperationException("Área de preparación no encontrada.");
            before = new { entity.Nombre, entity.Descripcion, entity.Orden, entity.Activa };
            if (entity.EsPredeterminada && !datos.Activa)
                throw new InvalidOperationException("El área predeterminada de Cocina no puede desactivarse.");
            if (entity.Activa && !datos.Activa)
                await ValidarSinComandasActivasParaDesactivarAsync(entity.Id, ct);

            entity.Nombre = nombre;
            entity.Descripcion = descripcion;
            entity.Orden = orden;
            entity.Activa = entity.EsPredeterminada || datos.Activa;
            entity.UpdatedAt = now;
        }

        if (!string.IsNullOrWhiteSpace(sucursalId))
        {
            var branch = sucursalId.Trim();
            await UpsertAreaSucursalInternoAsync(branch, entity.Id, new GuardarAreaSucursalDatos(
                impresoraSuc, modoSuc, metodoSuc, origenSuc, datos.SonidoSucursal, datos.TonoAlerta, datos.VolumenAlerta, datos.IntervaloMs), now, ct);
        }

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = username,
            Rol = role,
            SucursalId = string.IsNullOrWhiteSpace(sucursalId) ? null : sucursalId.Trim(),
            Modulo = "Cocina",
            Accion = isNew ? "Crear área de preparación" : "Actualizar área de preparación",
            Entidad = "AreaPreparacion",
            EntidadId = entity.Id,
            Descripcion = $"{(isNew ? "Área creada" : "Área actualizada")}: {entity.Nombre}",
            Resultado = "Exitoso",
            DatosAnteriores = before is null ? null : JsonSerializer.Serialize(before, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new
            {
                entity.Id, entity.Nombre, entity.Descripcion, entity.Orden, entity.Activa,
                impresoraSucursal = impresoraSuc, impresoraModoSucursal = modoSuc, metodoEntregaSucursal = metodoSuc,
                origenImpresionSucursal = origenSuc, sonidoSucursal = datos.SonidoSucursal, datos.TonoAlerta, datos.VolumenAlerta, datos.IntervaloMs
            }, JsonOptions),
            Ruta = "/cocina-configuracion",
            Ip = ip
        });

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new InvalidOperationException($"Ya existe un área de preparación llamada '{nombre}'.");
        }

        return (await ObtenerAreaAsync(entity.Id, sucursalId, ct))!;
    }

    public async Task<bool> CambiarEstadoAreaAsync(
        string areaId, bool activa, string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        await EnsureSchemaOnDbAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var entity = await db.AreasPreparacion.FirstOrDefaultAsync(a => a.Id == areaId.Trim(), ct);
        if (entity is null) return false;
        if (entity.EsPredeterminada && !activa)
            throw new InvalidOperationException("El área predeterminada de Cocina no puede desactivarse.");
        if (!activa)
            await ValidarSinComandasActivasParaDesactivarAsync(entity.Id, ct);

        var before = new { entity.Nombre, entity.Activa };
        entity.Activa = activa;
        entity.UpdatedAt = DateTime.UtcNow;

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = username,
            Rol = role,
            Modulo = "Cocina",
            Accion = activa ? "Activar área de preparación" : "Desactivar área de preparación",
            Entidad = "AreaPreparacion",
            EntidadId = entity.Id,
            Descripcion = $"{(activa ? "Área activada" : "Área desactivada")}: {entity.Nombre}",
            Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(before, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new { entity.Nombre, entity.Activa }, JsonOptions),
            Ruta = "/cocina-configuracion",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task GuardarConfigAreaSucursalAsync(
        string sucursalId, string areaId, GuardarAreaSucursalDatos datos,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var branch = sucursalId.Trim();
        var areaKey = areaId.Trim();
        var modo = ReglasCocinaAreasImpresion.NormalizarModoImpresora(datos.ImpresoraModo, permitirVacio: true);
        var impresora = modo == "Navegador" || modo == "" ? "" : ReglasCocinaAreasImpresion.NormalizarImpresora(datos.Impresora);
        ReglasCocinaAreasImpresion.ValidarConfiguracionImpresora(modo, impresora, esObligatoriaCuandoNoEsNavegador: true);
        var metodo = ReglasCocinaAreasImpresion.NormalizarMetodoEntrega(datos.MetodoEntrega, permitirVacio: true);
        var origen = ReglasCocinaAreasImpresion.NormalizarOrigenImpresion(datos.OrigenImpresion, permitirVacio: true);

        await EnsureSchemaOnDbAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var area = await db.AreasPreparacion.AsNoTracking().FirstOrDefaultAsync(a => a.Id == areaKey, ct)
            ?? throw new InvalidOperationException("Área de preparación no encontrada.");

        await UpsertAreaSucursalInternoAsync(branch, areaKey, new GuardarAreaSucursalDatos(
            impresora, modo, metodo, origen, datos.SonidoNuevaOrden, datos.TonoAlerta, datos.VolumenAlerta, datos.IntervaloMs), DateTime.UtcNow, ct);

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = username,
            Rol = role,
            SucursalId = branch,
            Modulo = "Cocina",
            Accion = "Configurar impresora de área",
            Entidad = "AreaPreparacionSucursal",
            EntidadId = $"{branch}:{areaKey}",
            Descripcion = $"Configuración de área '{area.Nombre}' actualizada",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { area = area.Nombre, impresora, modo, metodo, origen, sonido = datos.SonidoNuevaOrden }, JsonOptions),
            Ruta = "/cocina-configuracion",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // ── Enrutamiento e impresora individual por producto ─────────────────────

    public async Task<IReadOnlyList<ProductoEnrutamientoCocina>> ListarEnrutamientoProductosAsync(string sucursalId, CancellationToken ct)
    {
        var branch = sucursalId.Trim();
        var general = await ObtenerAsync(branch, ct);
        var areas = await ListarAreasAsync(branch, soloActivas: false, ct);
        var areaMap = areas.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var areaCfgMap = areas.ToDictionary(
            a => a.Id,
            a => new AreaPreparacionSucursalConfig(branch, a.Id, a.ImpresoraSucursal, a.ImpresoraModoSucursal, a.MetodoEntregaSucursal, a.OrigenImpresionSucursal, a.SonidoSucursal),
            StringComparer.Ordinal);

        return await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT p.id,
                       p.nombre,
                       COALESCE(p.categoria, ''),
                       p.tipo,
                       p.requiere_cocina,
                       p.tiempo_estimado_minutos,
                       COALESCE(p.area_preparacion_id, ''),
                       COALESCE(p.impresora_comanda, ''),
                       COALESCE(p.impresora_comanda_modo, ''),
                       COALESCE(pi.impresora, ''),
                       COALESCE(pi.impresora_modo, ''),
                       COALESCE(pi.usar_herencia, false),
                       (pi.producto_id IS NOT NULL)
                FROM productos p
                LEFT JOIN producto_impresora_comanda pi ON pi.producto_id = p.id AND pi.sucursal_id = @branch
                WHERE p.activo AND p.tipo <> 'Insumo'
                ORDER BY lower(p.nombre), p.id
                """;
            AddParam(cmd, "branch", branch);
            var list = new List<ProductoEnrutamientoCocina>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var rawAreaId = reader.GetString(6);
                var effectiveAreaId = !string.IsNullOrWhiteSpace(rawAreaId) && areaMap.TryGetValue(rawAreaId, out var aFound) && aFound.Activa
                    ? rawAreaId
                    : AreaPreparacionConstantes.CocinaGeneralId;
                var areaName = areaMap.TryGetValue(effectiveAreaId, out var areaMeta)
                    ? areaMeta.Nombre
                    : AreaPreparacionConstantes.CocinaGeneralNombre;

                var impGlobal = reader.GetString(7);
                var impGlobalModo = reader.GetString(8);
                var impSuc = reader.GetString(9);
                var impSucModo = reader.GetString(10);
                var usarHerencia = reader.GetBoolean(11);
                var hasSucRow = reader.GetBoolean(12);

                var dest = ReglasCocinaAreasImpresion.ResolverDestinoImpresoraItem(
                    general,
                    areaCfgMap.GetValueOrDefault(effectiveAreaId),
                    string.IsNullOrEmpty(impGlobal) && string.IsNullOrEmpty(impGlobalModo) ? null : new ProductoImpresoraConfig(impGlobal, impGlobalModo),
                    hasSucRow ? new ProductoImpresoraSucursalConfig(impSuc, impSucModo, usarHerencia) : null);

                list.Add(new ProductoEnrutamientoCocina(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetBoolean(4),
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    effectiveAreaId,
                    areaName,
                    impGlobal,
                    impGlobalModo,
                    impSuc,
                    impSucModo,
                    usarHerencia,
                    dest));
            }
            return (IReadOnlyList<ProductoEnrutamientoCocina>)list;
        }, ct);
    }

    public async Task GuardarEnrutamientoProductoAsync(
        string sucursalId, string productoId, GuardarEnrutamientoProductoDatos datos,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var branch = sucursalId.Trim();
        var prodId = productoId.Trim();
        var modo = datos.UsarHerencia ? "" : ReglasCocinaAreasImpresion.NormalizarModoImpresora(datos.ImpresoraModo, permitirVacio: true);
        var impresora = datos.UsarHerencia || modo == "Navegador" || modo == "" ? "" : ReglasCocinaAreasImpresion.NormalizarImpresora(datos.Impresora);
        if (!datos.UsarHerencia)
            ReglasCocinaAreasImpresion.ValidarConfiguracionImpresora(modo, impresora, esObligatoriaCuandoNoEsNavegador: true);

        await EnsureSchemaOnDbAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var product = await db.Productos.FirstOrDefaultAsync(p => p.Id == prodId && p.Tipo != "Insumo", ct)
            ?? throw new InvalidOperationException("Producto no encontrado o es un insumo interno.");

        string? normalizedAreaId = null;
        if (!string.IsNullOrWhiteSpace(datos.AreaPreparacionId))
        {
            var candidate = datos.AreaPreparacionId.Trim();
            var areaExists = await db.AreasPreparacion.AsNoTracking().AnyAsync(a => a.Id == candidate && a.Activa, ct);
            if (!areaExists)
                throw new InvalidOperationException("El área de preparación seleccionada no existe o está inactiva.");
            normalizedAreaId = candidate == AreaPreparacionConstantes.CocinaGeneralId ? null : candidate;
        }

        var before = new
        {
            product.RequiereCocina,
            product.AreaPreparacionId,
            product.ImpresoraComanda,
            product.ImpresoraComandaModo
        };

        product.RequiereCocina = datos.RequiereCocina;
        product.AreaPreparacionId = normalizedAreaId;
        product.UpdatedAt = DateTime.UtcNow;

        var localOverride = await db.ProductosImpresoraComanda.FindAsync([branch, prodId], ct);
        if (datos.UsarHerencia || (string.IsNullOrEmpty(modo) && string.IsNullOrEmpty(impresora)))
        {
            var hasGlobal = !string.IsNullOrWhiteSpace(product.ImpresoraComanda) || !string.IsNullOrWhiteSpace(product.ImpresoraComandaModo);
            if (hasGlobal)
            {
                if (localOverride is null)
                {
                    db.ProductosImpresoraComanda.Add(new ProductoImpresoraComanda
                    {
                        SucursalId = branch,
                        ProductoId = prodId,
                        Impresora = "",
                        ImpresoraModo = "",
                        UsarHerencia = true,
                        UpdatedAt = DateTime.UtcNow
                    });
                }
                else
                {
                    localOverride.Impresora = "";
                    localOverride.ImpresoraModo = "";
                    localOverride.UsarHerencia = true;
                    localOverride.UpdatedAt = DateTime.UtcNow;
                }
            }
            else if (localOverride is not null)
            {
                db.ProductosImpresoraComanda.Remove(localOverride);
            }
        }
        else
        {
            if (localOverride is null)
            {
                db.ProductosImpresoraComanda.Add(new ProductoImpresoraComanda
                {
                    SucursalId = branch,
                    ProductoId = prodId,
                    Impresora = impresora,
                    ImpresoraModo = modo,
                    UsarHerencia = false,
                    UpdatedAt = DateTime.UtcNow
                });
            }
            else
            {
                localOverride.Impresora = impresora;
                localOverride.ImpresoraModo = modo;
                localOverride.UsarHerencia = false;
                localOverride.UpdatedAt = DateTime.UtcNow;
            }
        }

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = username,
            Rol = role,
            SucursalId = branch,
            Modulo = "Cocina",
            Accion = "Configurar comanda de producto",
            Entidad = "Producto",
            EntidadId = product.Id,
            Descripcion = $"Enrutamiento de comanda actualizado para {product.Nombre}",
            Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(before, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new
            {
                product.RequiereCocina,
                areaPreparacionId = normalizedAreaId ?? AreaPreparacionConstantes.CocinaGeneralId,
                impresoraSucursal = impresora,
                impresoraModoSucursal = modo,
                usarHerencia = datos.UsarHerencia
            }, JsonOptions),
            Ruta = "/cocina-configuracion",
            Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyDictionary<string, DestinoImpresoraResuelto>> ResolverDestinosImpresionProductosAsync(
        string sucursalId, string areaId, IEnumerable<string> productoIds, CancellationToken ct)
    {
        var ids = productoIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
        var branch = sucursalId.Trim();
        var effectiveAreaId = ReglasCocinaAreasImpresion.AreaEfectivaId(areaId);
        var general = await ObtenerAsync(branch, ct);
        var areaCfg = await ObtenerAreaSucursalConfigAsync(branch, effectiveAreaId, ct);
        var result = new Dictionary<string, DestinoImpresoraResuelto>(StringComparer.Ordinal);
        if (ids.Length == 0) return result;

        await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT p.id,
                       COALESCE(p.impresora_comanda, ''),
                       COALESCE(p.impresora_comanda_modo, ''),
                       COALESCE(pi.impresora, ''),
                       COALESCE(pi.impresora_modo, ''),
                       COALESCE(pi.usar_herencia, false),
                       (pi.producto_id IS NOT NULL)
                FROM productos p
                LEFT JOIN producto_impresora_comanda pi ON pi.producto_id = p.id AND pi.sucursal_id = @branch
                WHERE p.id = ANY(@ids)
                """;
            AddParam(cmd, "branch", branch);
            AddParam(cmd, "ids", ids);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var prodId = reader.GetString(0);
                var impGlobal = reader.GetString(1);
                var impGlobalModo = reader.GetString(2);
                var impSuc = reader.GetString(3);
                var impSucModo = reader.GetString(4);
                var usarHerencia = reader.GetBoolean(5);
                var hasSucRow = reader.GetBoolean(6);

                result[prodId] = ReglasCocinaAreasImpresion.ResolverDestinoImpresoraItem(
                    general,
                    areaCfg,
                    string.IsNullOrEmpty(impGlobal) && string.IsNullOrEmpty(impGlobalModo) ? null : new ProductoImpresoraConfig(impGlobal, impGlobalModo),
                    hasSucRow ? new ProductoImpresoraSucursalConfig(impSuc, impSucModo, usarHerencia) : null);
            }
            return 0;
        }, ct);

        return result;
    }

    public async Task<CocinaImpresionConfig> ObtenerConfigEfectivaAreaAsync(string sucursalId, string? areaId, CancellationToken ct)
    {
        var general = await ObtenerAsync(sucursalId, ct);
        if (string.IsNullOrWhiteSpace(sucursalId) || string.IsNullOrWhiteSpace(areaId))
            return general;
        var areaCfg = await ObtenerAreaSucursalConfigAsync(sucursalId.Trim(), areaId.Trim(), ct);
        return ReglasCocinaAreasImpresion.ResolverConfigEfectivaArea(general, areaCfg);
    }

    private async Task<AreaPreparacionSucursalConfig?> ObtenerAreaSucursalConfigAsync(string sucursalId, string areaId, CancellationToken ct)
    {
        return await WithConnectionAsync(async conn =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT impresora, impresora_modo, metodo_entrega, origen_impresion, sonido_nueva_orden, tono_alerta, volumen_alerta, intervalo_ms
                FROM area_preparacion_sucursal
                WHERE sucursal_id = @branch AND area_id = @area
                LIMIT 1
                """;
            AddParam(cmd, "branch", sucursalId);
            AddParam(cmd, "area", areaId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            return new AreaPreparacionSucursalConfig(
                sucursalId,
                areaId,
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetBoolean(4), reader.GetString(5), reader.GetInt32(6), reader.GetInt32(7));
        }, ct);
    }

    private async Task UpsertAreaSucursalInternoAsync(string branch, string areaId, GuardarAreaSucursalDatos datos, DateTime now, CancellationToken ct)
    {
        var existing = await db.AreasPreparacionSucursal.FindAsync([branch, areaId], ct);
        var intervalo = datos.IntervaloMs ?? existing?.IntervaloMs ?? 2200;
        if (intervalo is < 1000 or > 60000)
            throw new InvalidOperationException("El intervalo debe estar entre 1 y 60 segundos.");
        var tono = datos.TonoAlerta ?? existing?.TonoAlerta ?? "Clasico";
        var volumen = datos.VolumenAlerta ?? existing?.VolumenAlerta ?? 60;
        if (tono is not ("Clasico" or "Campana" or "Ascendente") || volumen is < 0 or > 100)
            throw new InvalidOperationException("Selecciona un sonido válido y un volumen entre 0 y 100.");
        var isEmpty = intervalo == 2200 && tono == "Clasico" && volumen == 60 && string.IsNullOrEmpty(datos.Impresora)
            && string.IsNullOrEmpty(datos.ImpresoraModo)
            && string.IsNullOrEmpty(datos.MetodoEntrega)
            && string.IsNullOrEmpty(datos.OrigenImpresion)
            && datos.SonidoNuevaOrden is null;

        if (isEmpty)
        {
            if (existing is not null) db.AreasPreparacionSucursal.Remove(existing);
            return;
        }

        if (existing is null)
        {
            db.AreasPreparacionSucursal.Add(new AreaPreparacionSucursal
            {
                SucursalId = branch,
                AreaId = areaId,
                Impresora = datos.Impresora,
                ImpresoraModo = datos.ImpresoraModo,
                MetodoEntrega = datos.MetodoEntrega,
                OrigenImpresion = datos.OrigenImpresion,
                IntervaloMs = intervalo, TonoAlerta = tono, VolumenAlerta = volumen,
                SonidoNuevaOrden = datos.SonidoNuevaOrden,
                UpdatedAt = now
            });
        }
        else
        {
            existing.Impresora = datos.Impresora;
            existing.ImpresoraModo = datos.ImpresoraModo;
            existing.MetodoEntrega = datos.MetodoEntrega;
            existing.OrigenImpresion = datos.OrigenImpresion;
            existing.IntervaloMs = intervalo;
            existing.TonoAlerta = tono;
            existing.VolumenAlerta = volumen;
            existing.SonidoNuevaOrden = datos.SonidoNuevaOrden;
            existing.UpdatedAt = now;
        }
    }

    private async Task ValidarSinComandasActivasParaDesactivarAsync(string areaId, CancellationToken ct)
    {
        var activeOrders = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*)::int AS "Value"
            FROM comandas
            WHERE area_preparacion_id = {areaId}
              AND estado NOT IN ('Entregada', 'Completado', 'Cancelado')
            """).FirstAsync(ct);
        if (activeOrders > 0)
            throw new InvalidOperationException($"No puedes desactivar esta área mientras tiene {activeOrders} comanda(s) pendiente(s) o en proceso.");
    }

    private static IReadOnlyList<ImpresionComandaItem> ParseComandaItems(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new List<ImpresionComandaItem>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var ingredients = new List<ImpresionComandaIngrediente>();
            if (item.TryGetProperty("receta", out var receta) && receta.ValueKind == JsonValueKind.Array)
            {
                foreach (var ing in receta.EnumerateArray())
                {
                    ingredients.Add(new ImpresionComandaIngrediente(
                        ing.TryGetProperty("nombre", out var n) ? n.GetString() ?? "" : "",
                        ing.TryGetProperty("cantidad", out var q) && q.TryGetDecimal(out var qv) ? qv : 0m,
                        ing.TryGetProperty("unidad", out var u) ? u.GetString() ?? "" : "",
                        ing.TryGetProperty("excluido", out var ex) && ex.ValueKind == JsonValueKind.True));
                }
            }
            result.Add(new ImpresionComandaItem(
                item.TryGetProperty("nombre", out var nom) ? nom.GetString() ?? "" : "",
                item.TryGetProperty("cantidad", out var qty) && qty.TryGetDecimal(out var qtyVal) ? qtyVal : 0m,
                item.TryGetProperty("observaciones", out var obs) ? obs.GetString() ?? "" : "",
                ingredients,
                item.TryGetProperty("preparacion", out var prep) ? prep.GetString() ?? "" : "",
                item.TryGetProperty("cancelado", out var canc) && canc.ValueKind == JsonValueKind.True,
                item.TryGetProperty("productoId", out var pid) && pid.ValueKind == JsonValueKind.String ? pid.GetString() : null));
        }
        return result;
    }

    private async Task EnsureSchemaOnDbAsync(CancellationToken ct)
    {
        if (_schemaEnsured) return;
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose) await db.Database.OpenConnectionAsync(ct);
        try
        {
            await EnsureSchemaAsync(conn, ct);
        }
        finally
        {
            if (shouldClose) await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<T> WithConnectionAsync<T>(Func<DbConnection, Task<T>> work, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose) await db.Database.OpenConnectionAsync(ct);
        try
        {
            try
            {
                return await work(conn);
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
            {
                await EnsureSchemaAsync(conn, ct);
                return await work(conn);
            }
        }
        finally
        {
            if (shouldClose) await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task EnsureSchemaAsync(DbConnection conn, CancellationToken ct)
    {
        if (_schemaEnsured) return;
        await SchemaLock.WaitAsync(ct);
        try
        {
            if (_schemaEnsured) return;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS cocina_configuracion (
                  sucursal_id TEXT PRIMARY KEY REFERENCES sucursales(id),
                  sonido_nueva_orden BOOLEAN NOT NULL DEFAULT true,
                  metodo_entrega TEXT NOT NULL DEFAULT 'Pantalla'
                    CHECK (metodo_entrega IN ('Pantalla', 'Impresion', 'Ambos')),
                  impresora_cocina TEXT NOT NULL DEFAULT '',
                  impresora_cocina_modo TEXT NOT NULL DEFAULT 'Windows'
                    CHECK (impresora_cocina_modo IN ('Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
                  origen_impresion TEXT NOT NULL DEFAULT 'Pos'
                    CHECK (origen_impresion IN ('Pos', 'Cocina')),
                  impresora_ventas TEXT NOT NULL DEFAULT '',
                  impresora_ventas_modo TEXT NOT NULL DEFAULT 'Navegador'
                    CHECK (impresora_ventas_modo IN ('Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
                  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
                );
                ALTER TABLE comandas ADD COLUMN IF NOT EXISTS impresa_at TIMESTAMPTZ;
                ALTER TABLE comandas ADD COLUMN IF NOT EXISTS impresora_destino TEXT NOT NULL DEFAULT '';
                CREATE TABLE IF NOT EXISTS areas_preparacion (
                  id TEXT PRIMARY KEY DEFAULT gen_random_uuid()::text,
                  nombre TEXT NOT NULL,
                  descripcion TEXT NOT NULL DEFAULT '',
                  es_predeterminada BOOLEAN NOT NULL DEFAULT false,
                  activa BOOLEAN NOT NULL DEFAULT true,
                  orden INT NOT NULL DEFAULT 10,
                  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
                  updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
                );
                INSERT INTO areas_preparacion (id, nombre, descripcion, es_predeterminada, activa, orden)
                VALUES ('cocina-general', 'Cocina', 'Área predeterminada de preparación de alimentos.', true, true, 1)
                ON CONFLICT (id) DO NOTHING;
                CREATE TABLE IF NOT EXISTS area_preparacion_sucursal (
                  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
                  area_id TEXT NOT NULL REFERENCES areas_preparacion(id),
                  impresora TEXT NOT NULL DEFAULT '',
                  impresora_modo TEXT NOT NULL DEFAULT '' CHECK (impresora_modo IN ('', 'Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
                  metodo_entrega TEXT NOT NULL DEFAULT '' CHECK (metodo_entrega IN ('', 'Pantalla', 'Impresion', 'Ambos')),
                  origen_impresion TEXT NOT NULL DEFAULT '' CHECK (origen_impresion IN ('', 'Pos', 'Cocina')),
                  sonido_nueva_orden BOOLEAN,
                  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
                  PRIMARY KEY (sucursal_id, area_id)
                );
                ALTER TABLE area_preparacion_sucursal
                  ADD COLUMN IF NOT EXISTS tono_alerta TEXT NOT NULL DEFAULT 'Clasico' CHECK (tono_alerta IN ('Clasico','Campana','Ascendente')),
                  ADD COLUMN IF NOT EXISTS intervalo_ms INTEGER NOT NULL DEFAULT 2200 CHECK (intervalo_ms BETWEEN 1000 AND 60000),
                  ADD COLUMN IF NOT EXISTS volumen_alerta INTEGER NOT NULL DEFAULT 60 CHECK (volumen_alerta BETWEEN 0 AND 100);
                CREATE TABLE IF NOT EXISTS producto_impresora_comanda (
                  sucursal_id TEXT NOT NULL REFERENCES sucursales(id),
                  producto_id TEXT NOT NULL REFERENCES productos(id),
                  impresora TEXT NOT NULL DEFAULT '',
                  impresora_modo TEXT NOT NULL DEFAULT '' CHECK (impresora_modo IN ('', 'Windows', 'EscPosRaw', 'Tcp9100', 'Navegador')),
                  usar_herencia BOOLEAN NOT NULL DEFAULT false,
                  updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
                  PRIMARY KEY (sucursal_id, producto_id)
                );
                ALTER TABLE productos ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);
                ALTER TABLE productos ADD COLUMN IF NOT EXISTS impresora_comanda TEXT NOT NULL DEFAULT '';
                ALTER TABLE productos ADD COLUMN IF NOT EXISTS impresora_comanda_modo TEXT NOT NULL DEFAULT '';
                ALTER TABLE producto_grupos ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);
                ALTER TABLE usuarios ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id);
                ALTER TABLE comandas ADD COLUMN IF NOT EXISTS area_preparacion_id TEXT REFERENCES areas_preparacion(id) DEFAULT 'cocina-general';
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            _schemaEnsured = true;
        }
        finally
        {
            SchemaLock.Release();
        }
    }

    private static void AddParam(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
