using System.Data;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class MesasRepository(
    ControlOperativoDbContext db,
    IPosRepository posRepo,
    OpcionesTicketPdf? opcionesTicket = null,
    IDescuentosPosRepository? descuentos = null) : IMesasRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // ── Administración: Panel, Configuración, Zonas, Catálogo, Lotes y Plano ──────

    public async Task<AdminMesasPanelDto> ObtenerPanelAdminAsync(string sucursalId, CancellationToken ct)
    {
        var branch = await db.Sucursales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sucursalId, ct)
            ?? throw new InvalidOperationException("Sucursal no encontrada.");

        var config = await ObtenerConfigInternoAsync(sucursalId, ct);
        var (zones, tables) = await CargarZonasYMesasConEstadoAsync(sucursalId, incluirInactivas: true, ct);
        var layouts = await db.DistribucionesMesas.AsNoTracking()
            .Where(x => x.SucursalId == sucursalId)
            .OrderBy(x => x.ZonaId)
            .ToListAsync(ct);

        var published = layouts.Where(x => x.Estado == "Publicado").Select(MapDistribucion).ToList();
        var drafts = layouts.Where(x => x.Estado == "Borrador").Select(MapDistribucion).ToList();

        var activeTables = tables.Count(x => x.Activa);
        var occupiedTables = tables.Count(x => x.Ocupada);
        var freeTables = tables.Count(x => x.Activa && !x.Ocupada);

        return new AdminMesasPanelDto(
            branch.Id, branch.Nombre, config, zones, tables, published, drafts,
            tables.Count, activeTables, freeTables, occupiedTables);
    }

    public async Task<MesaConfiguracionDto> GuardarConfiguracionAsync(
        string sucursalId, GuardarMesaConfiguracionSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var vista = ReglasMesas.NormalizarVistaDefault(solicitud.VistaPosDefault);
        var zonaInicialId = string.IsNullOrWhiteSpace(solicitud.ZonaInicialId) ? null : solicitud.ZonaInicialId.Trim();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        if (!await db.Sucursales.AsNoTracking().AnyAsync(x => x.Id == sucursalId, ct))
            throw new InvalidOperationException("Sucursal no encontrada.");

        if (zonaInicialId is not null)
        {
            var validZone = await db.ZonasMesas.AsNoTracking()
                .AnyAsync(x => x.Id == zonaInicialId && x.SucursalId == sucursalId && x.Activa, ct);
            if (!validZone)
                throw new InvalidOperationException("La zona inicial seleccionada no existe o está inactiva en esta sucursal.");
        }

        if (!solicitud.Habilitado)
        {
            var openCount = await db.CuentasMesa.AsNoTracking()
                .CountAsync(x => x.SucursalId == sucursalId && x.MesaOcupada, ct);
            if (openCount > 0)
                throw new InvalidOperationException($"No puedes desactivar el módulo mientras haya {openCount} mesa(s) con atención activa o pendiente de finalizar.");
        }

        var now = DateTime.UtcNow;
        var entity = await db.MesasConfiguraciones.FirstOrDefaultAsync(x => x.SucursalId == sucursalId, ct);
        if (entity is null)
        {
            entity = new MesaConfiguracionSucursal
            {
                SucursalId = sucursalId,
                Habilitado = solicitud.Habilitado,
                VistaPosDefault = vista,
                ZonaInicialId = zonaInicialId,
                PoliticaPrepararAntesPago = true,
                PoliticaConsumo = "AlEnviar",
                PoliticaLiberacion = "PagoYEntrega",
                PoliticaCierreTurno = "BloquearConPendientes",
                PoliticaPrecioEnviado = "AutorizacionAdmin",
                VersionPolitica = 1,
                UpdatedBy = actorUid,
                UpdatedAt = now
            };
            db.MesasConfiguraciones.Add(entity);
        }
        else
        {
            entity.Habilitado = solicitud.Habilitado;
            entity.VistaPosDefault = vista;
            entity.ZonaInicialId = zonaInicialId;
            entity.UpdatedBy = actorUid;
            entity.UpdatedAt = now;
        }

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Configurar módulo de mesas", Entidad = "MesaConfiguracion", EntidadId = sucursalId,
            Descripcion = $"Mesas {(entity.Habilitado ? "habilitadas" : "deshabilitadas")} · Vista {entity.VistaPosDefault}",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { entity.Habilitado, entity.VistaPosDefault, entity.ZonaInicialId }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return MapConfig(entity);
    }

    public async Task<ZonaMesaResumen> CrearZonaAsync(
        string sucursalId, GuardarZonaMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var nombre = ReglasMesas.NormalizarNombre(solicitud.Nombre, "nombre de la zona", 50);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var dup = await db.ZonasMesas.AsNoTracking()
            .AnyAsync(x => x.SucursalId == sucursalId && x.Nombre.ToUpper() == nombre.ToUpper(), ct);
        if (dup)
            throw new InvalidOperationException($"Ya existe una zona llamada '{nombre}' en esta sucursal.");

        var now = DateTime.UtcNow;
        var entity = new ZonaMesa
        {
            Id = Guid.NewGuid().ToString(),
            SucursalId = sucursalId,
            Nombre = nombre,
            Orden = solicitud.Orden,
            Activa = solicitud.Activa,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.ZonasMesas.Add(entity);
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Crear zona de mesas", Entidad = "ZonaMesa", EntidadId = entity.Id,
            Descripcion = $"Zona creada: {entity.Nombre}", Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { entity.Id, entity.Nombre, entity.Orden, entity.Activa }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new ZonaMesaResumen(entity.Id, entity.SucursalId, entity.Nombre, entity.Orden, entity.Activa, 0, 0, 0);
    }

    public async Task<ZonaMesaResumen> ActualizarZonaAsync(
        string sucursalId, string zonaId, GuardarZonaMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var nombre = ReglasMesas.NormalizarNombre(solicitud.Nombre, "nombre de la zona", 50);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var entity = await db.ZonasMesas.FirstOrDefaultAsync(x => x.Id == zonaId && x.SucursalId == sucursalId, ct)
            ?? throw new InvalidOperationException("Zona no encontrada en esta sucursal.");

        var dup = await db.ZonasMesas.AsNoTracking()
            .AnyAsync(x => x.SucursalId == sucursalId && x.Id != zonaId && x.Nombre.ToUpper() == nombre.ToUpper(), ct);
        if (dup)
            throw new InvalidOperationException($"Ya existe otra zona llamada '{nombre}' en esta sucursal.");

        if (!solicitud.Activa && entity.Activa)
        {
            var hasActiveTables = await db.Mesas.AsNoTracking()
                .AnyAsync(x => x.SucursalId == sucursalId && x.ZonaId == zonaId && x.Activa, ct);
            if (hasActiveTables)
                throw new InvalidOperationException("No puedes desactivar una zona que todavía tiene mesas activas. Mueve o desactiva sus mesas libres primero.");
        }

        entity.Nombre = nombre;
        entity.Orden = solicitud.Orden;
        entity.Activa = solicitud.Activa;
        entity.UpdatedAt = DateTime.UtcNow;

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Actualizar zona de mesas", Entidad = "ZonaMesa", EntidadId = entity.Id,
            Descripcion = $"Zona actualizada: {entity.Nombre} ({(entity.Activa ? "Activa" : "Inactiva")})", Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { entity.Id, entity.Nombre, entity.Orden, entity.Activa }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var (zones, _) = await CargarZonasYMesasConEstadoAsync(sucursalId, incluirInactivas: true, ct);
        return zones.First(z => z.Id == entity.Id);
    }

    public async Task<MesaResumen> CrearMesaAsync(
        string sucursalId, CrearMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var codigo = ReglasMesas.NormalizarCodigo(solicitud.Codigo);
        var nombre = ReglasMesas.NormalizarNombre(solicitud.Nombre, "nombre de la mesa", 60);
        var forma = ReglasMesas.NormalizarForma(solicitud.Forma);
        var capacidad = ReglasMesas.ValidarCapacidad(solicitud.Capacidad);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var zone = await db.ZonasMesas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == solicitud.ZonaId && x.SucursalId == sucursalId && x.Activa, ct)
            ?? throw new InvalidOperationException("Selecciona una zona activa de esta sucursal.");

        var exists = await db.Mesas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.SucursalId == sucursalId && x.Codigo.ToUpper() == codigo, ct);
        if (exists is not null)
        {
            throw new InvalidOperationException(exists.Activa
                ? $"Ya existe una mesa con el código '{codigo}' en esta sucursal."
                : $"El código '{codigo}' pertenece a una mesa inactiva. Reactiva esa mesa en lugar de crear una duplicada.");
        }

        var now = DateTime.UtcNow;
        var entity = new Mesa
        {
            Id = Guid.NewGuid().ToString(),
            SucursalId = sucursalId,
            ZonaId = zone.Id,
            Codigo = codigo,
            Nombre = nombre,
            Capacidad = capacidad,
            Forma = forma,
            Orden = solicitud.Orden,
            Activa = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Mesas.Add(entity);
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Crear mesa", Entidad = "Mesa", EntidadId = entity.Id,
            Descripcion = $"Mesa {entity.Codigo} · {entity.Nombre} ({zone.Nombre})", Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { entity.Id, entity.Codigo, entity.Nombre, entity.ZonaId, entity.Capacidad, entity.Forma }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new MesaResumen(entity.Id, entity.SucursalId, entity.ZonaId, zone.Nombre, entity.Codigo, entity.Nombre,
            entity.Capacidad, entity.Forma, entity.Orden, entity.Activa, false, null, null, null, null, null, 0m, 0);
    }

    public async Task<CrearMesasLoteResultado> CrearMesasLoteAsync(
        string sucursalId, CrearMesasLoteSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var forma = ReglasMesas.NormalizarForma(solicitud.Forma);
        var capacidad = ReglasMesas.ValidarCapacidad(solicitud.Capacidad);
        var generated = ReglasMesas.GenerarCodigosLote(
            solicitud.Prefijo, solicitud.NumeroInicial, solicitud.Cantidad, solicitud.CerosIzquierda, solicitud.NombreBase);

        var hash = ReglasMesas.CalcularHashSolicitud(new
        {
            sucursalId,
            solicitud.ZonaId,
            prefijo = (solicitud.Prefijo ?? "").Trim().ToUpperInvariant(),
            solicitud.NumeroInicial,
            solicitud.Cantidad,
            solicitud.CerosIzquierda,
            capacidad,
            forma,
            nombreBase = (solicitud.NombreBase ?? "").Trim()
        });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var prior = await db.MesasLotesOperaciones.AsNoTracking()
            .FirstOrDefaultAsync(x => x.OperacionId == opId, ct);
        if (prior is not null)
        {
            if (prior.SucursalId != sucursalId || prior.SolicitudHash != hash)
                throw new MesasIdempotenciaException("El identificador de lote ya fue utilizado con otros parámetros.");

            var priorIds = JsonSerializer.Deserialize<List<string>>(prior.ResultadoJson, JsonOptions) ?? [];
            var (_, allTables) = await CargarZonasYMesasConEstadoAsync(sucursalId, incluirInactivas: true, ct);
            var idSet = priorIds.ToHashSet(StringComparer.Ordinal);
            return new CrearMesasLoteResultado(allTables.Where(x => idSet.Contains(x.Id)).ToList(), true);
        }

        var zone = await db.ZonasMesas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == solicitud.ZonaId && x.SucursalId == sucursalId && x.Activa, ct)
            ?? throw new InvalidOperationException("Selecciona una zona activa de esta sucursal.");

        // Validar TODOS los códigos del lote contra activos e inactivos antes de insertar (atomicidad total).
        var candidateCodes = generated.Select(x => x.Codigo).ToList();
        var conflicts = await db.Mesas.AsNoTracking()
            .Where(x => x.SucursalId == sucursalId && candidateCodes.Contains(x.Codigo.ToUpper()))
            .Select(x => new { x.Codigo, x.Activa })
            .OrderBy(x => x.Codigo)
            .ToListAsync(ct);

        if (conflicts.Count > 0)
        {
            var sample = string.Join(", ", conflicts.Take(6).Select(c => c.Activa ? c.Codigo : $"{c.Codigo} (inactiva)"));
            var more = conflicts.Count > 6 ? $" y {conflicts.Count - 6} más" : "";
            throw new InvalidOperationException($"No se creó el lote porque ya existen los códigos: {sample}{more}. Ajusta el prefijo o el número inicial.");
        }

        var now = DateTime.UtcNow;
        var createdEntities = new List<Mesa>(generated.Count);
        foreach (var item in generated)
        {
            var entity = new Mesa
            {
                Id = Guid.NewGuid().ToString(),
                SucursalId = sucursalId,
                ZonaId = zone.Id,
                Codigo = item.Codigo,
                Nombre = item.Nombre,
                Capacidad = capacidad,
                Forma = forma,
                Orden = item.Orden,
                Activa = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Mesas.Add(entity);
            createdEntities.Add(entity);
        }

        db.MesasLotesOperaciones.Add(new MesaLoteOperacion
        {
            OperacionId = opId,
            SucursalId = sucursalId,
            SolicitudHash = hash,
            ResultadoJson = JsonSerializer.Serialize(createdEntities.Select(x => x.Id).ToArray(), JsonOptions),
            ActorUid = actorUid,
            CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Crear mesas en lote", Entidad = "Mesa", EntidadId = opId,
            Descripcion = $"Lote de {createdEntities.Count} mesa(s) en {zone.Nombre} ({generated[0].Codigo}..{generated[^1].Codigo})",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { cantidad = createdEntities.Count, zonaId = zone.Id, primerCodigo = generated[0].Codigo, ultimoCodigo = generated[^1].Codigo }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var createdDtos = createdEntities.Select(e => new MesaResumen(
            e.Id, e.SucursalId, e.ZonaId, zone.Nombre, e.Codigo, e.Nombre,
            e.Capacidad, e.Forma, e.Orden, e.Activa, false, null, null, null, null, null, 0m, 0)).ToList();
        return new CrearMesasLoteResultado(createdDtos, false);
    }

    public async Task<MesaResumen> ActualizarMesaAsync(
        string sucursalId, string mesaId, ActualizarMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var codigo = ReglasMesas.NormalizarCodigo(solicitud.Codigo);
        var nombre = ReglasMesas.NormalizarNombre(solicitud.Nombre, "nombre de la mesa", 60);
        var forma = ReglasMesas.NormalizarForma(solicitud.Forma);
        var capacidad = ReglasMesas.ValidarCapacidad(solicitud.Capacidad);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var entity = await db.Mesas
            .FromSqlInterpolated($"SELECT * FROM mesas WHERE id = {mesaId} AND sucursal_id = {sucursalId} FOR UPDATE")
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Mesa no encontrada en esta sucursal.");

        var zone = await db.ZonasMesas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == solicitud.ZonaId && x.SucursalId == sucursalId && x.Activa, ct)
            ?? throw new InvalidOperationException("Selecciona una zona activa de esta sucursal.");

        var occupied = await db.CuentasMesa.AsNoTracking()
            .AnyAsync(x => x.MesaId == entity.Id && x.MesaOcupada, ct);
        if (occupied && (!string.Equals(entity.Codigo, codigo, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(entity.Nombre, nombre, StringComparison.Ordinal)
            || entity.ZonaId != zone.Id))
        {
            throw new InvalidOperationException("No puedes cambiar el código, nombre ni zona de una mesa mientras está ocupada. Libera o traslada su cuenta primero.");
        }

        var dup = await db.Mesas.AsNoTracking()
            .AnyAsync(x => x.SucursalId == sucursalId && x.Id != entity.Id && x.Codigo.ToUpper() == codigo, ct);
        if (dup)
            throw new InvalidOperationException($"Ya existe otra mesa con el código '{codigo}' en esta sucursal.");

        var prevZonaId = entity.ZonaId;
        var prevSnapshot = new { entity.Codigo, entity.Nombre, entity.ZonaId, entity.Capacidad, entity.Forma, entity.Orden };

        entity.ZonaId = zone.Id;
        entity.Codigo = codigo;
        entity.Nombre = nombre;
        entity.Capacidad = capacidad;
        entity.Forma = forma;
        entity.Orden = solicitud.Orden;
        entity.UpdatedAt = DateTime.UtcNow;

        // Si la mesa cambió de zona, retirarla de los planos de la zona anterior para mantener consistencia geométrica.
        if (prevZonaId != zone.Id)
            await RemoverMesasDePlanosZonaAsync(sucursalId, prevZonaId, new HashSet<string>(StringComparer.Ordinal) { entity.Id }, ct);

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Actualizar mesa", Entidad = "Mesa", EntidadId = entity.Id,
            Descripcion = $"Mesa actualizada: {entity.Codigo} · {entity.Nombre}", Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(prevSnapshot, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new { entity.Codigo, entity.Nombre, entity.ZonaId, entity.Capacidad, entity.Forma, entity.Orden }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var (_, tables) = await CargarZonasYMesasConEstadoAsync(sucursalId, incluirInactivas: true, ct);
        return tables.First(t => t.Id == entity.Id);
    }

    public async Task<int> CambiarEstadoMesasAsync(
        string sucursalId, DesactivarMesasSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var ids = (solicitud.MesaIds ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
            throw new InvalidOperationException("Selecciona al menos una mesa.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        // Bloquear en orden determinístico por ID para evitar bloqueos mutuos con aperturas simultáneas.
        var tables = await db.Mesas
            .FromSqlInterpolated($"SELECT * FROM mesas WHERE sucursal_id = {sucursalId} AND id = ANY({ids}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct);

        if (tables.Count != ids.Length)
            throw new InvalidOperationException("Una o más mesas seleccionadas no pertenecen a esta sucursal.");

        if (!solicitud.Activa)
        {
            var occupiedIds = await db.CuentasMesa.AsNoTracking()
                .Where(x => x.SucursalId == sucursalId && ids.Contains(x.MesaId) && x.MesaOcupada)
                .Select(x => x.MesaId)
                .Distinct()
                .ToListAsync(ct);

            if (occupiedIds.Count > 0)
            {
                var occupiedSet = occupiedIds.ToHashSet(StringComparer.Ordinal);
                var names = string.Join(", ", tables.Where(t => occupiedSet.Contains(t.Id)).Select(t => t.Codigo));
                throw new InvalidOperationException($"No se pueden desactivar mesas ocupadas: {names}. Cobra, finaliza o traslada sus cuentas primero.");
            }
        }
        else
        {
            var zoneIds = tables.Select(t => t.ZonaId).Distinct().ToArray();
            var inactiveZones = await db.ZonasMesas.AsNoTracking()
                .Where(z => z.SucursalId == sucursalId && zoneIds.Contains(z.Id) && !z.Activa)
                .Select(z => z.Nombre)
                .ToListAsync(ct);
            if (inactiveZones.Count > 0)
                throw new InvalidOperationException($"Activa primero la zona ({string.Join(", ", inactiveZones)}) antes de reactivar sus mesas.");
        }

        var now = DateTime.UtcNow;
        var changed = 0;
        foreach (var table in tables)
        {
            if (table.Activa == solicitud.Activa) continue;
            table.Activa = solicitud.Activa;
            table.UpdatedAt = now;
            changed++;
        }

        if (!solicitud.Activa && changed > 0)
        {
            foreach (var group in tables.GroupBy(t => t.ZonaId))
                await RemoverMesasDePlanosZonaAsync(sucursalId, group.Key, group.Select(x => x.Id).ToHashSet(StringComparer.Ordinal), ct);
        }

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = solicitud.Activa ? "Reactivar mesas" : "Desactivar mesas",
            Entidad = "Mesa", EntidadId = string.Join(",", ids.Take(5)),
            Descripcion = $"{(solicitud.Activa ? "Reactivadas" : "Desactivadas")} {changed} mesa(s): {string.Join(", ", tables.Select(t => t.Codigo).Take(10))}",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { solicitud.Activa, cantidad = changed, codigos = tables.Select(t => t.Codigo).ToArray() }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return changed;
    }

    public Task<DistribucionMesasDto> GuardarBorradorDistribucionAsync(
        string sucursalId, GuardarDistribucionSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
        => GuardarDistribucionInternoAsync(sucursalId, solicitud, publicar: false, actorUid, username, role, ip, ct);

    public Task<DistribucionMesasDto> PublicarDistribucionAsync(
        string sucursalId, GuardarDistribucionSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
        => GuardarDistribucionInternoAsync(sucursalId, solicitud, publicar: true, actorUid, username, role, ip, ct);

    private async Task<DistribucionMesasDto> GuardarDistribucionInternoAsync(
        string sucursalId, GuardarDistribucionSolicitud solicitud, bool publicar,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var zone = await db.ZonasMesas.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == solicitud.ZonaId && x.SucursalId == sucursalId, ct)
            ?? throw new InvalidOperationException("Zona no encontrada en esta sucursal.");

        var activeTables = await db.Mesas
            .Where(x => x.SucursalId == sucursalId && x.ZonaId == zone.Id && x.Activa)
            .ToListAsync(ct);
        var codeMap = activeTables.ToDictionary(x => x.Id, x => x.Codigo, StringComparer.Ordinal);
        var validated = ReglasMesas.ValidarDistribucion(solicitud.AnchoRef, solicitud.AltoRef, solicitud.Posiciones, codeMap);

        var existingLayouts = await db.DistribucionesMesas
            .FromSqlInterpolated($"SELECT * FROM distribuciones_mesas WHERE sucursal_id = {sucursalId} AND zona_id = {zone.Id} ORDER BY estado FOR UPDATE")
            .ToListAsync(ct);

        var published = existingLayouts.FirstOrDefault(x => x.Estado == "Publicado");
        var draft = existingLayouts.FirstOrDefault(x => x.Estado == "Borrador");

        // Control optimista de concurrencia: al publicar comparamos contra la versión publicada;
        // al guardar borrador contra la mayor versión conocida entre borrador y publicado.
        var currentBaseVersion = publicar
            ? (published?.Version ?? 0)
            : Math.Max(draft?.Version ?? 0, published?.Version ?? 0);

        if (solicitud.VersionEsperada != currentBaseVersion)
        {
            throw new MesasConflictoVersionException(
                $"El plano de '{zone.Nombre}' fue modificado por otra sesión (versión actual {currentBaseVersion}). Recarga el plano para evitar sobrescribir cambios.",
                currentBaseVersion);
        }

        var now = DateTime.UtcNow;
        var posJson = JsonSerializer.Serialize(validated, JsonOptions);
        var nextVersion = currentBaseVersion + 1;

        DistribucionMesas resultEntity;
        if (publicar)
        {
            if (published is null)
            {
                published = new DistribucionMesas
                {
                    Id = Guid.NewGuid().ToString(),
                    SucursalId = sucursalId,
                    ZonaId = zone.Id,
                    Estado = "Publicado",
                    AnchoRef = solicitud.AnchoRef,
                    AltoRef = solicitud.AltoRef,
                    Version = nextVersion,
                    PosicionesJson = posJson,
                    AutorUid = actorUid,
                    UpdatedAt = now
                };
                db.DistribucionesMesas.Add(published);
            }
            else
            {
                published.AnchoRef = solicitud.AnchoRef;
                published.AltoRef = solicitud.AltoRef;
                published.Version = nextVersion;
                published.PosicionesJson = posJson;
                published.AutorUid = actorUid;
                published.UpdatedAt = now;
            }

            // Eliminar borrador antiguo al publicar: la versión publicada pasa a ser la vigente.
            if (draft is not null)
                db.DistribucionesMesas.Remove(draft);

            // Actualizar forma visual de las mesas (NO traslada ni modifica cuentas activas).
            var posById = validated.ToDictionary(p => p.MesaId, StringComparer.Ordinal);
            foreach (var m in activeTables)
            {
                if (posById.TryGetValue(m.Id, out var pos) && m.Forma != pos.Forma)
                {
                    m.Forma = pos.Forma;
                    m.UpdatedAt = now;
                }
            }

            resultEntity = published;
        }
        else
        {
            if (draft is null)
            {
                draft = new DistribucionMesas
                {
                    Id = Guid.NewGuid().ToString(),
                    SucursalId = sucursalId,
                    ZonaId = zone.Id,
                    Estado = "Borrador",
                    AnchoRef = solicitud.AnchoRef,
                    AltoRef = solicitud.AltoRef,
                    Version = nextVersion,
                    PosicionesJson = posJson,
                    AutorUid = actorUid,
                    UpdatedAt = now
                };
                db.DistribucionesMesas.Add(draft);
            }
            else
            {
                draft.AnchoRef = solicitud.AnchoRef;
                draft.AltoRef = solicitud.AltoRef;
                draft.Version = nextVersion;
                draft.PosicionesJson = posJson;
                draft.AutorUid = actorUid;
                draft.UpdatedAt = now;
            }
            resultEntity = draft;
        }

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = publicar ? "Publicar plano de mesas" : "Guardar borrador de plano",
            Entidad = "DistribucionMesas", EntidadId = resultEntity.Id,
            Descripcion = $"Plano '{zone.Nombre}' {(publicar ? "publicado" : "guardado en borrador")} v{resultEntity.Version} ({validated.Count} mesas)",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { zone.Id, zone.Nombre, resultEntity.Estado, resultEntity.Version, mesas = validated.Count }, JsonOptions),
            Ruta = "/mesas", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return MapDistribucion(resultEntity);
    }

    public async Task DescartarBorradorDistribucionAsync(string sucursalId, string zonaId, string actorUid, CancellationToken ct)
    {
        var draft = await db.DistribucionesMesas
            .FirstOrDefaultAsync(x => x.SucursalId == sucursalId && x.ZonaId == zonaId && x.Estado == "Borrador", ct);
        if (draft is null) return;
        db.DistribucionesMesas.Remove(draft);
        await db.SaveChangesAsync(ct);
    }

    // ── Operación POS: Panel, Cuentas Persistentes, Envíos, Traslados y Cobro ─────

    public async Task<PosMesasPanelDto> ObtenerPanelPosAsync(string sucursalId, CancellationToken ct)
    {
        var branch = await db.Sucursales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sucursalId, ct)
            ?? throw new InvalidOperationException("Sucursal no encontrada.");

        var config = await ObtenerConfigInternoAsync(sucursalId, ct);
        var (zones, tables) = await CargarZonasYMesasConEstadoAsync(sucursalId, incluirInactivas: false, ct);
        var published = await db.DistribucionesMesas.AsNoTracking()
            .Where(x => x.SucursalId == sucursalId && x.Estado == "Publicado")
            .OrderBy(x => x.ZonaId)
            .ToListAsync(ct);

        var publishedDtos = published.Select(MapDistribucion).ToList();
        var versionMapa = string.Join("|", published.Select(p => $"{p.ZonaId}:{p.Version}"));
        var active = tables.Count;
        var occupied = tables.Count(x => x.Ocupada);
        var free = tables.Count(x => !x.Ocupada);

        return new PosMesasPanelDto(branch.Id, branch.Nombre, config, zones, tables, publishedDtos, active, free, occupied, versionMapa);
    }

    public async Task<CuentaMesaDetalleDto> AbrirCuentaAsync(
        string sucursalId, AbrirCuentaMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var paraLlevar = ReglasMesas.ValidarAperturaCuenta(solicitud.ModalidadConsumo, solicitud.MesaId);
        var origen = PedidoModalidad.ValidarOrigen(solicitud.OrigenPedido, !paraLlevar);
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var nota = (solicitud.Nota ?? "").Trim();
        var cliente = (solicitud.Cliente ?? "").Trim();
        var nit = string.IsNullOrWhiteSpace(solicitud.Nit) ? "CF" : solicitud.Nit.Trim().ToUpperInvariant();
        if (nota.Length > 240) throw new InvalidOperationException("La nota admite hasta 240 caracteres.");
        if (cliente.Length > 160) throw new InvalidOperationException("El nombre del cliente admite hasta 160 caracteres.");
        if (nit.Length > 32) throw new InvalidOperationException("El NIT admite hasta 32 caracteres.");

        var hash = origen == PedidoModalidad.PedidosYa
            ? ReglasMesas.CalcularHashSolicitud(new { sucursalId, modalidadConsumo = "ParaLlevar", origen, nota, cliente, nit, solicitud.Items })
            : paraLlevar
            ? ReglasMesas.CalcularHashSolicitud(new { sucursalId, modalidadConsumo = "ParaLlevar", nota, cliente, nit, solicitud.Items })
            : ReglasMesas.CalcularHashSolicitud(new { sucursalId, solicitud.MesaId, nota, cliente, nit });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "Abrir", hash, ct);
        if (replay is not null && !string.IsNullOrEmpty(replay.CuentaId))
        {
            await tx.CommitAsync(ct);
            return await ObtenerCuentaDetalleInternoAsync(sucursalId, replay.CuentaId, ct)
                ?? throw new InvalidOperationException("No se encontró la cuenta creada previamente.");
        }

        var config = await ObtenerConfigInternoAsync(sucursalId, ct);
        Mesa? table = null;
        ZonaMesa? zone = null;
        if (!paraLlevar)
        {
            if (!config.Habilitado)
                throw new InvalidOperationException("El módulo de mesas está deshabilitado para esta sucursal.");

            // Orden de bloqueo consistente: mesas -> cuentas_mesa -> aperturas.
            table = await db.Mesas
                .FromSqlInterpolated($"SELECT * FROM mesas WHERE id = {solicitud.MesaId} AND sucursal_id = {sucursalId} FOR UPDATE")
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("Mesa no encontrada en esta sucursal.");

            if (!table.Activa)
                throw new InvalidOperationException($"La mesa {table.Codigo} está inactiva y no puede abrir una cuenta.");

            zone = await db.ZonasMesas.AsNoTracking().FirstAsync(x => x.Id == table.ZonaId, ct);

            var existingOpen = await db.CuentasMesa.AsNoTracking()
                .FirstOrDefaultAsync(x => x.MesaId == table.Id && x.MesaOcupada, ct);
            if (existingOpen is not null)
                throw new InvalidOperationException($"La mesa {table.Codigo} ya está ocupada (Cuenta #{existingOpen.Numero}).");

        }

        var opening = await db.AperturasCaja
            .FromSqlInterpolated($"SELECT * FROM aperturas WHERE usuario_uid = {actorUid} AND sucursal_id = {sucursalId} AND estado = 'Abierto' ORDER BY inicio_at DESC LIMIT 1 FOR UPDATE")
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Abre tu turno de caja en esta sucursal antes de abrir una mesa.");

        var now = DateTime.UtcNow;
        var cuenta = new CuentaMesa
        {
            Id = Guid.NewGuid().ToString(),
            SucursalId = sucursalId,
            MesaId = table?.Id,
            OrigenPedido = origen,
            MesaCodigoHistorico = table?.Codigo ?? "",
            MesaNombreHistorico = table?.Nombre ?? "Para llevar",
            ZonaNombreHistorico = zone?.Nombre ?? "",
            ResponsableUid = actorUid,
            CreadoPorUid = actorUid,
            AperturaOrigenId = opening.Id,
            Estado = "Abierta",
            MesaOcupada = !paraLlevar,
            Version = 1,
            Nota = nota,
            Cliente = cliente,
            Nit = nit,
            PoliticaSnapshotJson = JsonSerializer.Serialize(new
            {
                config.PoliticaPrepararAntesPago,
                config.PoliticaConsumo,
                config.PoliticaLiberacion,
                config.PoliticaCierreTurno,
                config.PoliticaPrecioEnviado,
                config.VersionPolitica
            }, JsonOptions),
            OperacionAperturaId = opId,
            AbiertaAt = now,
            UpdatedAt = now
        };

        db.CuentasMesa.Add(cuenta);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "cuentas_mesa_unica_ocupada_uq" })
        {
            throw new InvalidOperationException($"La mesa {table?.Codigo} acaba de ser abierta por otra sesión.");
        }

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "Apertura",
            MesaNuevaId = table?.Id, MesaNuevaLabel = paraLlevar ? "Para llevar" : $"{table!.Codigo} · {table.Nombre}",
            ResponsableNuevoUid = actorUid, ActorUid = actorUid,
            OperacionId = opId, DetalleJson = JsonSerializer.Serialize(new { aperturaId = opening.Id }, JsonOptions),
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "Abrir", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { cuentaId = cuenta.Id }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = paraLlevar ? "Abrir pedido para llevar" : "Abrir cuenta de mesa", Entidad = "CuentaMesa", EntidadId = cuenta.Id,
            Descripcion = paraLlevar ? $"Para llevar · Cuenta #{cuenta.Numero}" : $"Mesa {table!.Codigo} ({table.Nombre}) · Cuenta #{cuenta.Numero}", Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { cuenta.Id, cuenta.Numero, codigo = table?.Codigo, nombre = table?.Nombre, modalidadConsumo = solicitud.ModalidadConsumo }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        if (paraLlevar && solicitud.Items is not null)
        {
            await GuardarPendientesAsync(sucursalId, cuenta.Id,
                new GuardarPendientesCuentaSolicitud(cuenta.Version, nota, cliente, nit, solicitud.Items),
                actorUid, username, role, ip, ct);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public Task<CuentaMesaDetalleDto?> ObtenerCuentaDetalleAsync(string sucursalId, string cuentaId, CancellationToken ct)
        => ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct);

    public async Task<CuentaMesaDetalleDto> GuardarPendientesAsync(
        string sucursalId, string cuentaId, GuardarPendientesCuentaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var nota = (solicitud.Nota ?? "").Trim();
        var cliente = (solicitud.Cliente ?? "").Trim();
        var nit = string.IsNullOrWhiteSpace(solicitud.Nit) ? "CF" : solicitud.Nit.Trim().ToUpperInvariant();
        if (nota.Length > 240) throw new InvalidOperationException("La nota admite hasta 240 caracteres.");
        if (cliente.Length > 160) throw new InvalidOperationException("El nombre del cliente admite hasta 160 caracteres.");
        if (nit.Length > 32) throw new InvalidOperationException("El NIT admite hasta 32 caracteres.");

        await using var tx = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.Estado != "Abierta")
            throw new InvalidOperationException("Solo puedes editar artículos pendientes mientras la cuenta está abierta.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);
        ValidarPermisoOperacionCuenta(cuenta, actorUid, role);

        var draftItems = solicitud.Items ?? [];
        var productIds = draftItems.Select(x => x.ProductoId).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
        var compIds = draftItems.Select(x => x.ComplementoId).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct(StringComparer.Ordinal).ToArray();
        var allIds = productIds.Concat(compIds).Distinct(StringComparer.Ordinal).ToArray();

        var products = allIds.Length == 0
            ? new Dictionary<string, Producto>()
            : await db.Productos.AsNoTracking().Where(p => allIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        var branchMenu = productIds.Length == 0
            ? new Dictionary<string, ProductoMenuSucursal>()
            : await db.ProductosMenuSucursal.AsNoTracking()
                .Where(m => m.SucursalId == sucursalId && productIds.Contains(m.ProductoId))
                .ToDictionaryAsync(m => m.ProductoId, ct);

        var allowedCompLinks = productIds.Length == 0
            ? new HashSet<(string, string)>()
            : (await db.ProductoComplementos.AsNoTracking()
                .Where(pc => productIds.Contains(pc.ProductoId))
                .Select(pc => new { pc.ProductoId, pc.ComplementoId })
                .ToListAsync(ct))
              .Select(x => (x.ProductoId, x.ComplementoId)).ToHashSet();

        var recipes = await CargarRecetasAsync(productIds, ct);

        // Conservar los identificadores de los pendientes para mantener el alcance del descuento.
        var existingPending = await db.CuentaMesaItems
            .Where(x => x.CuentaId == cuenta.Id && x.Estado == "Pendiente")
            .ToListAsync(ct);
        var retained = new HashSet<long>();
        var keys = new HashSet<string>(StringComparer.Ordinal);

        var now = DateTime.UtcNow;
        foreach (var line in draftItems)
        {
            if (line.Cantidad <= 0 || decimal.Round(line.Cantidad, 3) != line.Cantidad)
                throw new InvalidOperationException("La cantidad de cada producto debe ser mayor que cero (hasta 3 decimales).");

            if (!products.TryGetValue(line.ProductoId, out var product) || !product.Activo)
                throw new InvalidOperationException("Uno de los productos ya no está disponible en el catálogo.");

            branchMenu.TryGetValue(product.Id, out var menu);
            if (!(menu?.Vendible ?? product.Vendible) || menu?.Disponible == false)
                throw new InvalidOperationException($"El producto '{product.Nombre}' no está habilitado para venta en esta sucursal.");

            var catalogPrice = menu?.PrecioVenta ?? product.PrecioVenta;
            // El precio del navegador nunca sustituye un precio de catálogo vigente;
            // solo se acepta precio asignado en caja cuando el catálogo tiene precio 0.
            var unitPrice = catalogPrice > 0 ? catalogPrice : (line.PrecioUnitario ?? 0m);
            if (unitPrice < 0 || decimal.Round(unitPrice, 2) != unitPrice)
                throw new InvalidOperationException($"Precio inválido para '{product.Nombre}'.");

            Producto? complement = null;
            var productHasComplements = allowedCompLinks.Any(x => x.Item1 == product.Id);
            if (productHasComplements)
            {
                if (string.IsNullOrWhiteSpace(line.ComplementoId)
                    || !allowedCompLinks.Contains((product.Id, line.ComplementoId))
                    || !products.TryGetValue(line.ComplementoId, out complement)
                    || !complement.Activo)
                    throw new InvalidOperationException($"Selecciona un complemento válido para '{product.Nombre}'.");
            }
            else if (!string.IsNullOrWhiteSpace(line.ComplementoId))
            {
                throw new InvalidOperationException($"'{product.Nombre}' no tiene complementos configurados.");
            }

            var excluded = (line.Excluidos ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
            if (excluded.Length > 0)
            {
                if (!recipes.TryGetValue(product.Id, out var recipe) || !recipe.Activa || recipe.Modo != "venta")
                    throw new InvalidOperationException($"'{product.Nombre}' no tiene una receta activa de preparación por venta para excluir ingredientes.");
                RecetaReglas.ValidarExclusiones(
                    product.Nombre,
                    recipe.Lines.Select(l => (l.ProductoId, l.Nombre, l.EsOpcional)),
                    excluded);
            }

            var itemNote = (line.Nota ?? "").Trim();
            if (itemNote.Length > 200) itemNote = itemNote[..200];

            var key = string.IsNullOrWhiteSpace(line.ClaveBorrador) ? null : line.ClaveBorrador;
            if (key is not null && (!Guid.TryParse(key, out _) || !keys.Add(key)))
                throw new InvalidOperationException("La identificación del artículo pendiente no es válida o está repetida.");
            var item = line.CuentaItemId.HasValue
                ? existingPending.FirstOrDefault(x => x.Id == line.CuentaItemId.Value)
                : key is null ? null : existingPending.FirstOrDefault(x => x.ClaveBorrador == key);
            if (line.CuentaItemId.HasValue && item is null)
                throw new InvalidOperationException("El artículo pendiente ya cambió. Recarga la cuenta.");
            if (item is not null && (!retained.Add(item.Id) || item.ProductoId != product.Id || item.ComplementoId != complement?.Id))
                throw new InvalidOperationException("El artículo pendiente cambió de producto o complemento. Agrégalo de nuevo.");
            if (item is null)
            {
                item = new CuentaMesaItem { CuentaId = cuenta.Id, Estado = "Pendiente", CreatedByUid = actorUid, CreatedAt = now };
                db.CuentaMesaItems.Add(item);
            }
            item.ClaveBorrador = key ?? item.ClaveBorrador;
            item.ProductoId = product.Id;
            item.ProductoNombre = product.Nombre;
            item.Cantidad = RoundQty(line.Cantidad);
            item.PrecioUnitario = Round(unitPrice);
            item.PrecioCatalogo = Round(catalogPrice);
            item.CostoUnitario = product.CostoUnitario;
            item.Subtotal = Round(line.Cantidad * unitPrice);
            item.Nota = itemNote;
            item.ComplementoId = complement?.Id;
            item.ComplementoNombre = complement?.Nombre;
            item.ExcluidosJson = JsonSerializer.Serialize(excluded, JsonOptions);
            item.RequiereCocina = product.RequiereCocina;
            item.UpdatedAt = now;
        }

        db.CuentaMesaItems.RemoveRange(existingPending.Where(x => !retained.Contains(x.Id)));

        cuenta.Nota = nota;
        cuenta.Cliente = cliente;
        cuenta.Nit = nit;
        cuenta.Version++;
        cuenta.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);

        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public Task<EnviarPedidoMesaResultado> EnviarPedidoAsync(
        string sucursalId, string cuentaId, EnviarPedidoMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct) =>
        ConfirmarPedidoAsync(sucursalId, cuentaId, solicitud, actorUid, username, role, ip, ct);

    private async Task<EnviarPedidoMesaResultado> ConfirmarPedidoAsync(
        string sucursalId, string cuentaId, EnviarPedidoMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct,
        bool soloDirectos = false, bool dentroDeTransaccion = false)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var notaEnvio = (solicitud.NotaEnvio ?? "").Trim();
        // Conserva la huella de reintentos de clientes anteriores. El destino se decide en el servidor.
        var salida = ReglasCocinaAreasImpresion.NormalizarMetodoEntrega(solicitud.SalidaComanda, permitirVacio: true);
        string HashEnvio(object itemIds) => salida.Length == 0
            ? ReglasMesas.CalcularHashSolicitud(new { cuentaId, notaEnvio, solicitud.EntregarDirectosAlEnviar, itemIds })
            : ReglasMesas.CalcularHashSolicitud(new { cuentaId, notaEnvio, solicitud.EntregarDirectosAlEnviar, salida, itemIds });
        var motivo = (solicitud.MotivoIncidencia ?? "").Trim();
        if (notaEnvio.Length > 240) throw new InvalidOperationException("La nota de envío admite hasta 240 caracteres.");

        await using var tx = (soloDirectos || dentroDeTransaccion) ? null : await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        // Verificar idempotencia antes de mutar (reintento idéntico devuelve el envío ya creado; payload distinto falla).
        var existingOp = await db.CuentasMesaOperaciones.AsNoTracking()
            .FirstOrDefaultAsync(x => x.OperacionId == opId, ct);
        if (existingOp is not null)
        {
            if (existingOp.SucursalId != sucursalId || existingOp.Tipo != "Enviar" || existingOp.CuentaId != cuentaId)
                throw new MesasIdempotenciaException("El identificador de envío ya fue usado en otra cuenta u operación.");

            var savedMeta = JsonSerializer.Deserialize<EnvioReplayMeta>(existingOp.ResultadoJson, JsonOptions);
            if (savedMeta is null || string.IsNullOrEmpty(savedMeta.EnvioId))
                throw new MesasIdempotenciaException("El identificador de envío ya fue usado con contenido distinto.");

            // Si existen artículos pendientes nuevos, reutilizar el mismo OperacionId significa un contenido distinto.
            var takeoutReplay = await db.CuentasMesa.AsNoTracking().AnyAsync(c => c.Id == cuentaId && c.MesaId == null, ct);
            var hasNewPending = await db.CuentaMesaItems.AsNoTracking()
                .AnyAsync(x => x.CuentaId == cuentaId && x.Estado == "Pendiente" &&
                    (!takeoutReplay || db.Productos.Any(p => p.Id == x.ProductoId && p.RequiereCocina)), ct);
            if (hasNewPending)
                throw new MesasIdempotenciaException("Este ID de operación ya fue utilizado con un envío anterior y no puede reutilizarse para nuevos artículos.");

            var reqHashCheck = HashEnvio(savedMeta.ItemIds);
            if (existingOp.SolicitudHash != reqHashCheck)
                throw new MesasIdempotenciaException("Este ID de operación ya fue utilizado con parámetros de envío distintos.");

            var detailReplay = (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
            var envioReplay = detailReplay.Envios.First(e => e.Id == savedMeta.EnvioId);
            if (tx is not null) await tx.CommitAsync(ct);
            var replayIds = envioReplay.Comandas?.Select(c => c.ComandaId).ToArray()
                ?? (envioReplay.ComandaId is null ? [] : new[] { envioReplay.ComandaId });
            return new EnviarPedidoMesaResultado(detailReplay, envioReplay, envioReplay.ComandaId, true, replayIds);
        }

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.Estado != "Abierta")
            throw new InvalidOperationException("Solo puedes enviar pedidos en una cuenta abierta.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);
        if (!dentroDeTransaccion)
            ValidarPermisoOperacionCuenta(cuenta, actorUid, role);

        // Verificar que el operador tenga turno abierto en esta sucursal (excepto admin supervisando).
        if (role is not ("admin" or "encargado" or "superadmin"))
        {
            var hasShift = await db.AperturasCaja.AsNoTracking()
                .AnyAsync(a => a.UsuarioUid == actorUid && a.SucursalId == sucursalId && a.Estado == "Abierto", ct);
            if (!hasShift)
                throw new InvalidOperationException("Debes tener tu caja abierta en esta sucursal para enviar pedidos.");
        }

        var pendingItems = await db.CuentaMesaItems
            .Where(x => x.CuentaId == cuenta.Id && x.Estado == "Pendiente")
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

        if (pendingItems.Count == 0)
            throw new InvalidOperationException("No hay artículos nuevos pendientes de enviar.");

        if (cuenta.MesaId is null && !soloDirectos && !dentroDeTransaccion)
        {
            var pendingProductIds = pendingItems.Select(item => item.ProductoId).ToArray();
            var kitchenIds = await db.Productos.AsNoTracking().Where(p => pendingProductIds.Contains(p.Id) && p.RequiereCocina)
                .Select(p => p.Id).ToListAsync(ct);
            pendingItems = pendingItems.Where(item => kitchenIds.Contains(item.ProductoId)).ToList();
            if (pendingItems.Count == 0)
                throw new InvalidOperationException("No hay productos pendientes que requieran preparación.");
        }

        var itemIds = pendingItems.Select(x => x.Id).ToArray();
        var hash = HashEnvio(itemIds);

        // Cargar y bloquear productos y existencias en el MISMO orden determinístico que PosRepository (ORDER BY id ASC).
        var productIds = pendingItems.Select(x => x.ProductoId)
            .Concat(pendingItems.Where(x => !string.IsNullOrEmpty(x.ComplementoId)).Select(x => x.ComplementoId!))
            .Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        var recipes = await CargarRecetasAsync(productIds, ct);
        var expansionNodes = ToExpansionNodes(recipes);
        var recipeIngredientIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rec in recipes.Values)
        {
            foreach (var line in rec.Lines)
                recipeIngredientIds.Add(line.ProductoId);
        }
        var allLockedProductIds = productIds.Concat(recipeIngredientIds).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        var lockedProducts = (await db.Productos
            .FromSqlInterpolated($"SELECT * FROM productos WHERE id = ANY({allLockedProductIds}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct)).ToDictionary(p => p.Id, StringComparer.Ordinal);

        var branchMenu = await db.ProductosMenuSucursal.AsNoTracking()
            .Where(m => m.SucursalId == sucursalId && productIds.Contains(m.ProductoId))
            .ToDictionaryAsync(m => m.ProductoId, StringComparer.Ordinal);

        var allowNoStock = await db.Sucursales.AsNoTracking()
            .Where(s => s.Id == sucursalId)
            .Select(s => s.PermitirVentaSinExistenciasPos)
            .FirstOrDefaultAsync(ct);

        var stockEntities = allowNoStock
            ? new Dictionary<string, InventarioExistencia>(StringComparer.Ordinal)
            : (await db.ExistenciasInventario
                .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id = {sucursalId} AND producto_id = ANY({allLockedProductIds}) ORDER BY producto_id FOR UPDATE")
                .ToListAsync(ct)).ToDictionary(e => e.ProductoId, StringComparer.Ordinal);

        var remaining = stockEntities.ToDictionary(k => k.Key, v => v.Value.Cantidad, StringComparer.Ordinal);
        var shortages = new List<PosFaltante>();
        var requiresReason = false;
        var plans = new List<EnvioItemPlan>(pendingItems.Count);

        foreach (var item in pendingItems)
        {
            if (!lockedProducts.TryGetValue(item.ProductoId, out var product) || !product.Activo)
                throw new InvalidOperationException($"El producto '{item.ProductoNombre}' ya no está activo.");

            branchMenu.TryGetValue(product.Id, out var menu);
            if (!(menu?.Vendible ?? product.Vendible) || menu?.Disponible == false)
                throw new InvalidOperationException($"El producto '{product.Nombre}' no está habilitado para venta.");

            var excluded = JsonSerializer.Deserialize<List<string>>(item.ExcluidosJson, JsonOptions)?.ToHashSet(StringComparer.Ordinal) ?? [];
            recipes.TryGetValue(product.Id, out var recipe);
            if (excluded.Count > 0)
            {
                if (recipe is not { Activa: true, Modo: "venta" })
                    throw new InvalidOperationException($"'{product.Nombre}' ya no tiene una receta activa de preparación por venta para excluir ingredientes.");
                RecetaReglas.ValidarExclusiones(
                    product.Nombre,
                    recipe.Lines.Select(l => (l.ProductoId, l.Nombre, l.EsOpcional)),
                    excluded.ToArray());
            }

            var plan = new EnvioItemPlan(item, product, recipe, excluded);
            var catalogPrice = menu?.PrecioVenta ?? product.PrecioVenta;
            if (catalogPrice <= 0 && item.PrecioUnitario > 0)
            {
                var priceMiss = new PosFaltante(product.Nombre, $"Precio asignado en caja (Q {item.PrecioUnitario:0.00})", product.Unidad, item.Cantidad, item.Cantidad, 0, true, false);
                plan.Faltantes.Add(priceMiss);
                shortages.Add(priceMiss);
                requiresReason = true;
            }

            if (product.Tipo == "Transformado" && (recipe is null || !recipe.Activa || recipe.Lines.Count == 0))
            {
                if (!allowNoStock)
                {
                    var recMiss = new PosFaltante(product.Nombre, "Receta pendiente", product.Unidad, item.Cantidad, 0, item.Cantidad, false, true);
                    plan.Faltantes.Add(recMiss);
                    shortages.Add(recMiss);
                    requiresReason = true;
                }
            }
            else if (product.Tipo == "Transformado" && recipe is { Modo: "venta" })
            {
                foreach (var ing in recipe.Lines)
                {
                    if (excluded.Contains(ing.ProductoId))
                    {
                        var exQty = RoundQty(item.Cantidad * (ing.Cantidad / recipe.Rendimiento));
                        var exMiss = new PosFaltante(product.Nombre, $"Sin {ing.Nombre}", ing.Unidad, exQty, remaining.GetValueOrDefault(ing.ProductoId), 0, false, false, true);
                        plan.Faltantes.Add(exMiss);
                        shortages.Add(exMiss);
                    }
                }
                if (!allowNoStock)
                {
                    var expanded = RecetaReglas.ExpandirConsumos(expansionNodes[product.Id], item.Cantidad, expansionNodes, excluded, redondear: true);
                    foreach (var ing in expanded)
                    {
                        if (ing.Cantidad <= 0) continue;
                        var avail = remaining.GetValueOrDefault(ing.ProductoId);
                        var consumed = RoundQty(Math.Min(avail, ing.Cantidad));
                        var missing = RoundQty(ing.Cantidad - consumed);
                        remaining[ing.ProductoId] = RoundQty(avail - consumed);
                        if (consumed > 0)
                            plan.Consumos.Add(new EnvioConsumo(ing.ProductoId, ing.Nombre, ing.Unidad, consumed, ing.CostoUnitario, false, true, ing.OrigenSubreceta));
                        if (missing > 0)
                        {
                            var label = string.IsNullOrWhiteSpace(ing.OrigenSubreceta)
                                ? ing.Nombre
                                : $"{ing.Nombre} (subreceta {ing.OrigenSubreceta})";
                            var miss = new PosFaltante(product.Nombre, label, ing.Unidad, ing.Cantidad, avail, missing, false, false);
                            plan.Faltantes.Add(miss);
                            shortages.Add(miss);
                            requiresReason = true;
                        }
                    }
                }
            }
            else if (!allowNoStock)
            {
                var reqQty = RoundQty(item.Cantidad);
                var avail = remaining.GetValueOrDefault(product.Id);
                var consumed = RoundQty(Math.Min(avail, reqQty));
                var missing = RoundQty(reqQty - consumed);
                remaining[product.Id] = RoundQty(avail - consumed);
                var unitCost = product.CostoUnitario > 0
                    ? product.CostoUnitario
                    : (expansionNodes.TryGetValue(product.Id, out var prodNode) ? RecetaReglas.CalcularCostoReceta(prodNode, expansionNodes).CostoUnitario : 0m);
                if (consumed > 0)
                    plan.Consumos.Add(new EnvioConsumo(product.Id, product.Nombre, product.Unidad, consumed, unitCost, false, false));
                if (missing > 0)
                {
                    var miss = new PosFaltante(product.Nombre, product.Nombre, product.Unidad, reqQty, avail, missing, false, false);
                    plan.Faltantes.Add(miss);
                    shortages.Add(miss);
                    requiresReason = true;
                }
            }

            // Complemento asociado (descuento de inventario al enviar igual que POS)
            if (!allowNoStock && !string.IsNullOrEmpty(item.ComplementoId) && lockedProducts.TryGetValue(item.ComplementoId, out var comp))
            {
                var reqQty = RoundQty(item.Cantidad);
                var avail = remaining.GetValueOrDefault(comp.Id);
                var consumed = RoundQty(Math.Min(avail, reqQty));
                var missing = RoundQty(reqQty - consumed);
                remaining[comp.Id] = RoundQty(avail - consumed);
                if (consumed > 0)
                    plan.Consumos.Add(new EnvioConsumo(comp.Id, comp.Nombre, comp.Unidad, consumed, comp.CostoUnitario, true, false));
                if (missing > 0)
                {
                    var miss = new PosFaltante(product.Nombre, comp.Nombre, comp.Unidad, reqQty, avail, missing, false, false);
                    plan.Faltantes.Add(miss);
                    shortages.Add(miss);
                    requiresReason = true;
                }
            }

            plans.Add(plan);
        }

        if (requiresReason && (motivo.Length == 0 || motivo.Length > 300))
            throw new MesasConfirmacionRequeridaException(shortages, "Indica un motivo de hasta 300 caracteres para enviar este pedido con inventario insuficiente o excepción.");

        var now = DateTime.UtcNow;
        var nextSendNumber = (await db.EnviosMesa.AsNoTracking()
            .Where(e => e.CuentaId == cuenta.Id)
            .MaxAsync(e => (int?)e.NumeroEnvio, ct) ?? 0) + 1;

        var kitchenPlans = plans.Where(p => p.Product.RequiereCocina).ToList();
        if (soloDirectos && kitchenPlans.Count > 0)
            throw new InvalidOperationException("Envía los productos que requieren preparación antes de cobrar.");
        var directPlans = plans.Where(p => !p.Product.RequiereCocina).ToList();

        var envio = new EnvioMesa
        {
            Id = Guid.NewGuid().ToString(),
            CuentaId = cuenta.Id,
            SucursalId = sucursalId,
            NumeroEnvio = nextSendNumber,
            OperacionId = opId,
            SolicitudHash = hash,
            ActorUid = actorUid,
            Nota = notaEnvio,
            RequiereCocina = kitchenPlans.Count > 0,
            TieneDirectos = directPlans.Count > 0,
            EntregadoDirecto = directPlans.Count > 0 && solicitud.EntregarDirectosAlEnviar,
            EntregadoAt = directPlans.Count > 0 && solicitud.EntregarDirectosAlEnviar ? now : null,
            EntregadoPorUid = directPlans.Count > 0 && solicitud.EntregarDirectosAlEnviar ? actorUid : null,
            CreatedAt = now
        };
        db.EnviosMesa.Add(envio);
        await db.SaveChangesAsync(ct);

        var productosConsumidos = plans.SelectMany(x => x.Consumos).Select(x => x.Id).Distinct().ToArray();
        var lotesPorProducto = productosConsumidos.Length > 0
            ? (await LotesProduccion.CargarAsync(db, sucursalId, productosConsumidos, ct))
                .GroupBy(x => x.ProductoId).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal)
            : new Dictionary<string, InventarioSucursalLote[]>(StringComparer.Ordinal);

        // Descontar existencias y vincular cada movimiento al ítem y al envío (Decisión #2: consumo al enviar).
        foreach (var plan in plans)
        {
            var item = plan.Item;
            var consumosRegistrados = new List<ConsumoGuardado>(plan.Consumos.Count);
            decimal costoLinea = 0;
            var missingJson = plan.Faltantes.Select(x => new
            {
                insumoId = x.Insumo, insumo = x.Insumo, unidad = x.Unidad, requerido = x.Requerido, disponible = x.Disponible,
                faltante = x.Faltante, productoFaltante = x.PrecioExcepcional || x.RecetaIncompleta,
                recetaIncompleta = x.RecetaIncompleta, precioExcepcional = x.PrecioExcepcional, excluido = x.Excluido
            }).ToArray();
            var recipeSnap = plan.Recipe is { Activa: true }
                ? plan.Recipe.Lines.Select(i => new { id = i.ProductoId, nombre = i.Nombre, unidad = i.Unidad, cantidad = i.Cantidad / plan.Recipe.Rendimiento, excluido = plan.Excluded.Contains(i.ProductoId), esOpcional = i.EsOpcional, modalidad = i.ModalidadConsumo }).ToArray()
                : [];

            item.EnvioId = envio.Id;
            item.Estado = "Enviado";
            item.RequiereCocina = plan.Product.RequiereCocina;
            item.RecetaSnapshot = JsonSerializer.Serialize(recipeSnap, JsonOptions);
            item.PreparacionSnapshot = plan.Recipe is { Activa: true } ? plan.Recipe.Preparacion : "";
            item.FaltantesSnapshot = JsonSerializer.Serialize(missingJson, JsonOptions);
            item.InventarioConsumido = true;
            if (plan.Faltantes.Count > 0 && motivo.Length > 0)
                item.AutorizacionMotivo = motivo;
            item.UpdatedAt = now;

            foreach (var consumed in plan.Consumos)
            {
                var stock = stockEntities[consumed.Id];
                var lotesDisponibles = lotesPorProducto.GetValueOrDefault(consumed.Id) ?? [];
                var lotes = LotesProduccion.Consumir(lotesDisponibles, stock, consumed.Cantidad, consumed.Nombre, exigirConciliacion: false);
                var costoTotal = lotes.Count > 0 ? lotes.Sum(x => x.Cantidad * x.CostoUnitario) : consumed.Cantidad * consumed.Costo;
                var costo = decimal.Round(costoTotal / consumed.Cantidad, 4, MidpointRounding.AwayFromZero);
                var motivoSinLote = lotes.Count > 0 ? null : lotesDisponibles.Length == 0
                    ? "Saldo sin lote asignado" : "Sin lote asignado por falta de conciliación";
                costoLinea += costoTotal;
                consumosRegistrados.Add(new(consumed.Id, consumed.Cantidad, costo, consumed.Nombre, consumed.Unidad,
                    consumed.OrigenSubreceta, lotes, motivoSinLote));

                var before = stock.Cantidad;
                stock.Cantidad = Math.Max(0, RoundQty(stock.Cantidad - consumed.Cantidad));
                stock.UpdatedAt = now;

                var observacion = consumed.EsComplemento
                    ? $"Mesa {cuenta.MesaCodigoHistorico} · Envío #{envio.NumeroEnvio} · Complemento de {plan.Product.Nombre}"
                    : plan.Faltantes.Count > 0 && motivo.Length > 0
                        ? $"Mesa {cuenta.MesaCodigoHistorico} · Envío #{envio.NumeroEnvio} ({motivo}): {plan.Product.Nombre}"
                        : !string.IsNullOrWhiteSpace(consumed.OrigenSubreceta)
                            ? $"Mesa {cuenta.MesaCodigoHistorico} · Envío #{envio.NumeroEnvio} · Receta {plan.Product.Nombre} (subreceta {consumed.OrigenSubreceta})"
                            : consumed.EsReceta
                                ? $"Mesa {cuenta.MesaCodigoHistorico} · Envío #{envio.NumeroEnvio} · Receta {plan.Product.Nombre}"
                                : $"Mesa {cuenta.MesaCodigoHistorico} · Envío #{envio.NumeroEnvio} · {plan.Product.Nombre}";

                db.MovimientosInventario.Add(new InventarioMovimiento
                {
                    Id = Guid.NewGuid().ToString(),
                    SucursalId = sucursalId,
                    ProductoId = consumed.Id,
                    Tipo = "Venta",
                    Cantidad = -consumed.Cantidad,
                    CostoUnitario = costo,
                    Referencia = cuenta.Id,
                    Observacion = motivoSinLote is null ? LotesProduccion.AgregarDetalleKardex(observacion, lotes) : $"{observacion} · {motivoSinLote}",
                    ActorUid = actorUid,
                    ExistenciaAnterior = before,
                    ExistenciaPosterior = stock.Cantidad,
                    CuentaMesaItemId = item.Id,
                    EnvioMesaId = envio.Id,
                    CreatedAt = now
                });
            }
            item.CostoUnitario = item.Cantidad > 0 ? costoLinea / item.Cantidad : 0m;
            item.ConsumoSnapshot = JsonSerializer.Serialize(consumosRegistrados, JsonOptions);
        }

        cuenta.Version++;
        cuenta.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        // Generar comandas segmentadas por área de preparación SOLO para los artículos de ESTE envío que requieren comanda.
        string? comandaId = null;
        var createdComandaIds = new List<string>();
        if (kitchenPlans.Count > 0)
        {
            var activeAreas = await db.AreasPreparacion.AsNoTracking()
                .Where(a => a.Activa)
                .OrderBy(a => a.Orden).ThenBy(a => a.Nombre)
                .Select(a => new { a.Id, a.Orden, a.Nombre })
                .ToListAsync(ct);
            var activeAreaSet = activeAreas.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            var areaOrder = activeAreas.Select((a, idx) => (a.Id, idx)).ToDictionary(x => x.Id, x => x.idx, StringComparer.Ordinal);

            var componentes = await PreparacionCombo.CargarAsync(db, expansionNodes, ct);
            var groupedByArea = kitchenPlans.SelectMany(plan => PreparacionCombo.Distribuir(
                plan.Product, plan.Item.ProductoNombre, plan.Item.Cantidad, plan.Item.RecetaSnapshot,
                plan.Item.PreparacionSnapshot, componentes, expansionNodes,
                id => recipes.GetValueOrDefault(id)?.Preparacion ?? "", activeAreaSet, plan.Excluded.Contains)
                .Select(linea => (plan.Item, Linea: linea)))
                .GroupBy(kp => kp.Linea.Area, StringComparer.Ordinal)
                .OrderBy(g => areaOrder.GetValueOrDefault(g.Key, int.MaxValue))
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .ToList();

            var cocinaConfig = new CocinaConfiguracionRepository(db);
            foreach (var group in groupedByArea)
            {
                var areaComandaId = Guid.NewGuid().ToString();
                var areaId = group.Key;
                var configArea = await cocinaConfig.ObtenerConfigEfectivaAreaAsync(sucursalId, areaId, ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO comandas (id, venta_id, cuenta_mesa_id, envio_mesa_id, sucursal_id, area_preparacion_id, estado, mesa_codigo, mesa_nombre, numero_envio, aviso_mesa, created_at, updated_at, salida_orden)
                    VALUES ({areaComandaId}, NULL, {cuenta.Id}, {envio.Id}, {sucursalId}, {areaId}, 'Pendiente', {cuenta.MesaCodigoHistorico}, {cuenta.MesaNombreHistorico}, {envio.NumeroEnvio}, {notaEnvio}, {now}, {now}, {configArea.MetodoEntrega})
                    """, ct);

                foreach (var kp in group)
                {
                    var obsParts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(kp.Item.ComplementoNombre))
                        obsParts.Add($"Complemento: {kp.Item.ComplementoNombre}");
                    if (!string.IsNullOrWhiteSpace(kp.Item.Nota))
                        obsParts.Add(kp.Item.Nota);
                    var obs = string.Join(" · ", obsParts);

                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO comanda_items (comanda_id, producto_id, nombre, cantidad, observaciones, receta_snapshot, preparacion_snapshot, tiempo_estimado_minutos, cuenta_mesa_item_id, cancelado, combo_ref)
                        VALUES ({areaComandaId}, {kp.Linea.Producto.Id}, {kp.Linea.Nombre}, {kp.Linea.Cantidad}, {obs}, CAST({kp.Linea.Receta} AS jsonb), {kp.Linea.Preparacion}, {kp.Linea.Producto.TiempoEstimadoMinutos}, {kp.Item.Id}, false, {kp.Linea.ComboRef})
                        """, ct);
                }

                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle, created_at)
                    VALUES ({areaComandaId}, {actorUid}, NULL, 'Pendiente', CAST({JsonSerializer.Serialize(new { cuentaId = cuenta.Id, cuentaNumero = cuenta.Numero, envioNumero = envio.NumeroEnvio, mesa = cuenta.MesaCodigoHistorico, areaId, horaEnvioServidor = true }, JsonOptions)} AS jsonb), clock_timestamp())
                    """, ct);

                createdComandaIds.Add(areaComandaId);
            }

            comandaId = createdComandaIds.FirstOrDefault();
            envio.RequiereCocina = comandaId != null;
            envio.ComandaId = comandaId;
        }

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "Envio",
            MesaNuevaId = cuenta.MesaId, MesaNuevaLabel = $"{cuenta.MesaCodigoHistorico} · {cuenta.MesaNombreHistorico}",
            ActorUid = actorUid, Motivo = notaEnvio, OperacionId = opId,
            DetalleJson = JsonSerializer.Serialize(new { envioId = envio.Id, envio.NumeroEnvio, comandaId, comandaIds = createdComandaIds, salidaComanda = "Configuración por área", items = plans.Count, cocina = kitchenPlans.Count, directos = directPlans.Count, incidencias = shortages.Count }, JsonOptions),
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "Enviar", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash,
            ResultadoJson = JsonSerializer.Serialize(new EnvioReplayMeta(envio.Id, comandaId, itemIds), JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Enviar pedido de mesa", Entidad = "EnvioMesa", EntidadId = envio.Id,
            Descripcion = $"Mesa {cuenta.MesaCodigoHistorico} · Cuenta #{cuenta.Numero} · Envío #{envio.NumeroEnvio} ({plans.Count} artículo(s))",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { cuenta.Id, envio.NumeroEnvio, comandaId, comandaIds = createdComandaIds, salidaComanda = "Configuración por área", items = plans.Count }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);

        var detail = (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
        var envioDto = detail.Envios.First(e => e.Id == envio.Id);
        return new EnviarPedidoMesaResultado(detail, envioDto, comandaId, false, createdComandaIds);
    }

    public async Task<CuentaMesaDetalleDto> CambiarMesaAsync(
        string sucursalId, string cuentaId, CambiarMesaCuentaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var motivo = (solicitud.Motivo ?? "").Trim();
        if (motivo.Length > 240) throw new InvalidOperationException("El motivo admite hasta 240 caracteres.");

        var hash = ReglasMesas.CalcularHashSolicitud(new { cuentaId, solicitud.MesaDestinoId, motivo });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "Trasladar", hash, ct);
        if (replay is not null)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
        }

        // Pre-lectura del mesa_id actual para bloquear ambas mesas en orden determinístico ASC (evita deadlocks).
        var preCuenta = await db.CuentasMesa.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == cuentaId && x.SucursalId == sucursalId, ct)
            ?? throw new InvalidOperationException("Cuenta de mesa no encontrada en esta sucursal.");

        if (preCuenta.MesaId == solicitud.MesaDestinoId)
            throw new InvalidOperationException("La cuenta ya se encuentra en esa mesa.");

        var twoMesaIds = new[] { preCuenta.MesaId, solicitud.MesaDestinoId }.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var lockedTables = await db.Mesas
            .FromSqlInterpolated($"SELECT * FROM mesas WHERE sucursal_id = {sucursalId} AND id = ANY({twoMesaIds}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct);

        var originTable = lockedTables.FirstOrDefault(m => m.Id == preCuenta.MesaId)
            ?? throw new InvalidOperationException("Mesa de origen no encontrada.");
        var destTable = lockedTables.FirstOrDefault(m => m.Id == solicitud.MesaDestinoId)
            ?? throw new InvalidOperationException("La mesa de destino no existe en esta sucursal.");

        if (!destTable.Activa)
            throw new InvalidOperationException($"La mesa destino {destTable.Codigo} está inactiva.");

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (!cuenta.MesaOcupada)
            throw new InvalidOperationException("No puedes trasladar una cuenta que ya liberó su mesa.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);
        ValidarPermisoOperacionCuenta(cuenta, actorUid, role);

        var destBusy = await db.CuentasMesa.AsNoTracking()
            .AnyAsync(x => x.MesaId == destTable.Id && x.MesaOcupada && x.Id != cuenta.Id, ct);
        if (destBusy)
            throw new InvalidOperationException($"La mesa destino {destTable.Codigo} ya está ocupada.");

        var destZone = await db.ZonasMesas.AsNoTracking().FirstAsync(z => z.Id == destTable.ZonaId, ct);
        var oldLabel = $"{cuenta.MesaCodigoHistorico} · {cuenta.MesaNombreHistorico}";
        var newLabel = $"{destTable.Codigo} · {destTable.Nombre}";
        var now = DateTime.UtcNow;

        cuenta.MesaId = destTable.Id;
        cuenta.OrigenPedido = PedidoModalidad.Restaurante;
        cuenta.MesaCodigoHistorico = destTable.Codigo;
        cuenta.MesaNombreHistorico = destTable.Nombre;
        cuenta.ZonaNombreHistorico = destZone.Nombre;
        cuenta.Version++;
        cuenta.UpdatedAt = now;

        // Notificar a comandas activas en cocina el traslado de mesa.
        var aviso = $"TRASLADO: {originTable.Codigo} → {destTable.Codigo}";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH updated_cmd AS (
                UPDATE comandas
                SET mesa_codigo = {destTable.Codigo},
                    mesa_nombre = {destTable.Nombre},
                    aviso_mesa = {aviso},
                    cambios_pendientes = true,
                    updated_at = {now}
                WHERE cuenta_mesa_id = {cuenta.Id}
                  AND estado NOT IN ('Entregada', 'Completado', 'Cancelado')
                RETURNING id, estado
            )
            INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle, created_at)
            SELECT id, {actorUid}, estado, estado,
                   CAST({JsonSerializer.Serialize(new { tipo = "CambioMesa", mesaAnterior = originTable.Codigo, mesaNueva = destTable.Codigo, motivo }, JsonOptions)} AS jsonb),
                   {now}
            FROM updated_cmd
            """, ct);

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "CambioMesa",
            MesaAnteriorId = originTable.Id, MesaAnteriorLabel = oldLabel,
            MesaNuevaId = destTable.Id, MesaNuevaLabel = newLabel,
            ActorUid = actorUid, Motivo = motivo, OperacionId = opId,
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "Trasladar", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { mesaDestinoId = destTable.Id }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Cambiar mesa de cuenta", Entidad = "CuentaMesa", EntidadId = cuenta.Id,
            Descripcion = $"Cuenta #{cuenta.Numero} trasladada de {oldLabel} a {newLabel}", Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(new { mesaId = originTable.Id, mesa = oldLabel }, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new { mesaId = destTable.Id, mesa = newLabel, motivo }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public async Task<CuentaMesaDetalleDto> TransferirResponsableAsync(
        string sucursalId, string cuentaId, TransferirResponsableCuentaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var motivo = (solicitud.Motivo ?? "").Trim();
        if (motivo.Length == 0 || motivo.Length > 300)
            throw new InvalidOperationException("Indica un motivo (hasta 300 caracteres) para transferir la responsabilidad de la cuenta.");

        var hash = ReglasMesas.CalcularHashSolicitud(new { cuentaId, solicitud.NuevoResponsableUid, motivo });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "TransferirResponsable", hash, ct);
        if (replay is not null)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
        }

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (!cuenta.MesaOcupada)
            throw new InvalidOperationException("Solo se puede transferir una cuenta que aún ocupa mesa.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);

        if (cuenta.ResponsableUid == solicitud.NuevoResponsableUid)
            throw new InvalidOperationException("El usuario seleccionado ya es el responsable de esta cuenta.");

        // Validar que el destinatario exista, esté activo y tenga turno abierto en la misma sucursal.
        var targetUser = await db.Usuarios.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Uid == solicitud.NuevoResponsableUid && !u.Disabled, ct)
            ?? throw new InvalidOperationException("El usuario receptor no existe o está deshabilitado.");

        var targetOpening = await db.AperturasCaja.AsNoTracking()
            .FirstOrDefaultAsync(a => a.UsuarioUid == targetUser.Uid && a.SucursalId == sucursalId && a.Estado == "Abierto", ct)
            ?? throw new InvalidOperationException($"El usuario '{targetUser.Username}' debe tener un turno de caja abierto en esta sucursal para recibir la cuenta.");

        var authorizedBy = await ResolverAutorizacionAdminAsync(solicitud.Autorizacion, motivo, sucursalId, actorUid, role, ct, "mesas:editar");
        var prevUid = cuenta.ResponsableUid;
        var now = DateTime.UtcNow;

        cuenta.ResponsableUid = targetUser.Uid;
        cuenta.Version++;
        cuenta.UpdatedAt = now;

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "TransferenciaResponsable",
            ResponsableAnteriorUid = prevUid, ResponsableNuevoUid = targetUser.Uid,
            ActorUid = actorUid, AutorizadoPorUid = authorizedBy, Motivo = motivo, OperacionId = opId,
            DetalleJson = JsonSerializer.Serialize(new { aperturaDestinoId = targetOpening.Id }, JsonOptions),
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "TransferirResponsable", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { nuevoResponsableUid = targetUser.Uid }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Transferir responsabilidad de cuenta", Entidad = "CuentaMesa", EntidadId = cuenta.Id,
            Descripcion = $"Cuenta #{cuenta.Numero} (Mesa {cuenta.MesaCodigoHistorico}) transferida a {targetUser.Username}",
            Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(new { responsableUid = prevUid }, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new { responsableUid = targetUser.Uid, autorizadoPor = authorizedBy, motivo }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public async Task<CuentaMesaDetalleDto> CancelarItemEnviadoAsync(
        string sucursalId, string cuentaId, CancelarItemMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var motivo = (solicitud.Motivo ?? "").Trim();
        if (motivo.Length == 0 || motivo.Length > 300)
            throw new InvalidOperationException("Indica el motivo de la cancelación (hasta 300 caracteres).");

        var hash = ReglasMesas.CalcularHashSolicitud(new { cuentaId, solicitud.ItemId, solicitud.SolicitarReversionFisica, motivo });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "CancelarItem", hash, ct);
        if (replay is not null)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
        }

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.Estado != "Abierta")
            throw new InvalidOperationException("Solo puedes cancelar artículos mientras la cuenta está abierta.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);

        var item = await db.CuentaMesaItems
            .FirstOrDefaultAsync(x => x.Id == solicitud.ItemId && x.CuentaId == cuenta.Id, ct)
            ?? throw new InvalidOperationException("Artículo no encontrado en esta cuenta.");

        if (item.Estado != "Enviado")
            throw new InvalidOperationException("Solo los artículos ya enviados requieren cancelación auditada.");
        if ((await PagosItemsAsync(cuenta.Id, ct)).Any(p => p.ItemId == item.Id))
            throw new InvalidOperationException("Este artículo tiene cantidades cobradas y no puede cancelarse desde la mesa.");

        var authorizedBy = await ResolverAutorizacionAdminAsync(solicitud.Autorizacion, motivo, sucursalId, actorUid, role, ct, "mesas:eliminar");
        var now = DateTime.UtcNow;

        EnvioMesa? envio = string.IsNullOrEmpty(item.EnvioId)
            ? null
            : await db.EnviosMesa.FirstOrDefaultAsync(e => e.Id == item.EnvioId, ct);

        var destinos = await db.Database.SqlQuery<string>($"""
            SELECT c.id AS "Value" FROM comandas c
            WHERE c.sucursal_id = {sucursalId} AND c.envio_mesa_id = {item.EnvioId}
              AND EXISTS (SELECT 1 FROM comanda_items ci WHERE ci.comanda_id=c.id AND ci.cuenta_mesa_item_id={item.Id})
            ORDER BY c.id FOR UPDATE
            """).ToListAsync(ct);
        if (destinos.Count == 0 && envio?.ComandaId is string legacy && item.RequiereCocina) destinos.Add(legacy);
        var estados = await ObtenerEstadosComandasAsync(destinos.ToArray(), ct);
        var comandaEstado = EstadoParaCancelacion(estados.Values);

        // Decisión #2: Si ya inició preparación o se entregó, NO devolver ingredientes (Merma).
        // Si sigue Pendiente / no entregado, permitir ReversionFisica autorizada o Merma.
        var accion = ReglasMesas.EvaluarAccionConsumoCancelacion(
            item.RequiereCocina, comandaEstado, envio?.EntregadoDirecto ?? false, solicitud.SolicitarReversionFisica);

        if (accion == "ReversionFisica" && item.InventarioConsumido)
            await RevertirConsumosAsync(sucursalId, cuenta, [item], actorUid, motivo, now, ct);

        item.Estado = "Cancelado";
        item.AccionConsumoCancelacion = accion;
        item.CanceladoPorUid = actorUid;
        item.CanceladoMotivo = motivo;
        item.CanceladoAt = now;
        item.AutorizadoPorUid = authorizedBy;
        item.AutorizacionMotivo = motivo;
        item.UpdatedAt = now;

        cuenta.Version++;
        cuenta.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        foreach (var targetComandaId in destinos)
            await SincronizarCancelacionEnComandaAsync(targetComandaId, item, actorUid, motivo, now, ct);

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "CancelacionItem",
            ActorUid = actorUid, AutorizadoPorUid = authorizedBy, Motivo = motivo, OperacionId = opId,
            DetalleJson = JsonSerializer.Serialize(new { itemId = item.Id, item.ProductoNombre, item.Cantidad, item.Subtotal, accionConsumo = accion, estadoComanda = comandaEstado }, JsonOptions),
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "CancelarItem", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { itemId = item.Id, accion }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Cancelar artículo enviado de mesa", Entidad = "CuentaMesaItem", EntidadId = item.Id.ToString(),
            Descripcion = $"Mesa {cuenta.MesaCodigoHistorico} · Cancelado {item.Cantidad:0.###}x {item.ProductoNombre} ({accion})",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { cuentaId = cuenta.Id, itemId = item.Id, item.ProductoNombre, accion, autorizadoPor = authorizedBy, motivo }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public async Task<CuentaMesaDetalleDto> EditarPrecioItemEnviadoAsync(
        string sucursalId, string cuentaId, EditarPrecioItemEnviadoSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var motivo = (solicitud.Motivo ?? "").Trim();
        if (motivo.Length == 0 || motivo.Length > 300)
            throw new InvalidOperationException("Indica el motivo del cambio de precio (hasta 300 caracteres).");
        if (solicitud.NuevoPrecio < 0 || decimal.Round(solicitud.NuevoPrecio, 2) != solicitud.NuevoPrecio)
            throw new InvalidOperationException("El nuevo precio debe ser mayor o igual a cero con máximo 2 decimales.");

        var hash = ReglasMesas.CalcularHashSolicitud(new { cuentaId, solicitud.ItemId, solicitud.NuevoPrecio, motivo });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "CambiarPrecio", hash, ct);
        if (replay is not null)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
        }

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.Estado != "Abierta")
            throw new InvalidOperationException("Solo puedes editar precios en una cuenta abierta.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);

        var item = await db.CuentaMesaItems
            .FirstOrDefaultAsync(x => x.Id == solicitud.ItemId && x.CuentaId == cuenta.Id && x.Estado == "Enviado", ct)
            ?? throw new InvalidOperationException("Artículo enviado no encontrado en esta cuenta.");
        if ((await PagosItemsAsync(cuenta.Id, ct)).Any(p => p.ItemId == item.Id))
            throw new InvalidOperationException("No se puede cambiar el precio de un artículo con cantidades cobradas.");

        // Decisión #5: Modificar el precio de un artículo ya enviado requiere autorización de administrador y motivo auditado.
        var authorizedBy = await ResolverAutorizacionAdminAsync(solicitud.Autorizacion, motivo, sucursalId, actorUid, role, ct, "mesas:editar");

        var oldPrice = item.PrecioUnitario;
        var oldSubtotal = item.Subtotal;
        var now = DateTime.UtcNow;

        item.PrecioUnitario = Round(solicitud.NuevoPrecio);
        item.Subtotal = Round(item.Cantidad * item.PrecioUnitario);
        item.AutorizadoPorUid = authorizedBy;
        item.AutorizacionMotivo = motivo;
        item.UpdatedAt = now;

        cuenta.Version++;
        cuenta.UpdatedAt = now;

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "CambioPrecioItem",
            ActorUid = actorUid, AutorizadoPorUid = authorizedBy, Motivo = motivo, OperacionId = opId,
            DetalleJson = JsonSerializer.Serialize(new { itemId = item.Id, item.ProductoNombre, precioAnterior = oldPrice, precioNuevo = item.PrecioUnitario, subtotalAnterior = oldSubtotal, subtotalNuevo = item.Subtotal }, JsonOptions),
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "CambiarPrecio", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { itemId = item.Id, precioNuevo = item.PrecioUnitario }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Editar precio de artículo enviado", Entidad = "CuentaMesaItem", EntidadId = item.Id.ToString(),
            Descripcion = $"Mesa {cuenta.MesaCodigoHistorico} · {item.ProductoNombre}: Q {oldPrice:0.00} → Q {item.PrecioUnitario:0.00}",
            Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(new { oldPrice, oldSubtotal }, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new { precioNuevo = item.PrecioUnitario, subtotalNuevo = item.Subtotal, autorizadoPor = authorizedBy, motivo }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public async Task<CuentaMesaDetalleDto> CancelarCuentaAsync(
        string sucursalId, string cuentaId, CancelarCuentaMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var motivo = (solicitud.Motivo ?? "").Trim();
        if (motivo.Length > 300) throw new InvalidOperationException("El motivo admite hasta 300 caracteres.");

        var hash = ReglasMesas.CalcularHashSolicitud(new { cuentaId, solicitud.SolicitarReversionFisicaNoPreparados, motivo });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "CancelarCuenta", hash, ct);
        if (replay is not null)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
        }

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.Estado != "Abierta")
            throw new InvalidOperationException("Solo se puede cancelar una cuenta abierta sin cobrar.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);
        if ((await PagosItemsAsync(cuenta.Id, ct)).Count > 0)
            throw new InvalidOperationException("La cuenta tiene cobros registrados y no puede cancelarse completa.");

        var items = await db.CuentaMesaItems.Where(x => x.CuentaId == cuenta.Id).OrderBy(x => x.Id).ToListAsync(ct);
        var sentItems = items.Where(x => x.Estado == "Enviado").ToList();
        var pendingItems = items.Where(x => x.Estado == "Pendiente").ToList();
        var now = DateTime.UtcNow;
        string? authorizedBy = null;

        if (sentItems.Count > 0)
        {
            if (motivo.Length == 0)
                throw new InvalidOperationException("Indica un motivo para cancelar una cuenta que ya tiene pedidos enviados.");
            authorizedBy = await ResolverAutorizacionAdminAsync(solicitud.Autorizacion, motivo, sucursalId, actorUid, role, ct, "mesas:eliminar");

            var envios = await db.EnviosMesa.Where(e => e.CuentaId == cuenta.Id).ToDictionaryAsync(e => e.Id, StringComparer.Ordinal, ct);
            var itemComandaEstados = await ObtenerEstadosComandasPorItemAsync(sentItems.Select(x => x.Id).ToArray(), ct);
            var comandaEstados = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var env in envios.Values.Where(e => !string.IsNullOrEmpty(e.ComandaId)))
                comandaEstados[env.ComandaId!] = await ObtenerEstadoComandaAsync(env.ComandaId!, ct);

            var itemsParaDevolver = new List<CuentaMesaItem>();
            foreach (var item in sentItems)
            {
                EnvioMesa? env = item.EnvioId is not null ? envios.GetValueOrDefault(item.EnvioId) : null;
                string? cmdState = itemComandaEstados.TryGetValue(item.Id, out var specificState)
                    ? specificState
                    : (env?.ComandaId is not null ? comandaEstados.GetValueOrDefault(env.ComandaId) : null);
                var accion = ReglasMesas.EvaluarAccionConsumoCancelacion(
                    item.RequiereCocina, cmdState, env?.EntregadoDirecto ?? false, solicitud.SolicitarReversionFisicaNoPreparados);

                if (accion == "ReversionFisica" && item.InventarioConsumido)
                    itemsParaDevolver.Add(item);

                item.Estado = "Cancelado";
                item.AccionConsumoCancelacion = accion;
                item.CanceladoPorUid = actorUid;
                item.CanceladoMotivo = motivo;
                item.CanceladoAt = now;
                item.AutorizadoPorUid = authorizedBy;
                item.AutorizacionMotivo = motivo;
                item.UpdatedAt = now;
            }
            await RevertirConsumosAsync(sucursalId, cuenta, itemsParaDevolver, actorUid, motivo, now, ct);

            // Cancelar toda comanda no terminal de la cuenta, incluidas las listas para entregar.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE comanda_items ci
                SET cancelado = true
                FROM comandas c
                WHERE ci.comanda_id = c.id AND c.cuenta_mesa_id = {cuenta.Id}
                """, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                WITH previo AS (
                    SELECT id, estado FROM comandas
                    WHERE cuenta_mesa_id = {cuenta.Id} AND estado NOT IN ('Entregada', 'Completado', 'Cancelado')
                    FOR UPDATE
                ), upd AS (
                    UPDATE comandas c
                    SET estado = 'Cancelado',
                        cancelado_motivo = {motivo},
                        aviso_mesa = {"CUENTA CANCELADA: " + motivo},
                        cambios_pendientes = true,
                        updated_at = {now}
                    FROM previo WHERE c.id = previo.id
                    RETURNING c.id, previo.estado AS anterior, c.estado
                )
                INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle, created_at)
                SELECT id, {actorUid}, anterior, estado, CAST({JsonSerializer.Serialize(new { tipo = "CancelacionCuenta", motivo }, JsonOptions)} AS jsonb), {now}
                FROM upd
                """, ct);
        }
        else
        {
            ValidarPermisoOperacionCuenta(cuenta, actorUid, role);
            if (solicitud.ExigirAutorizacion && pendingItems.Count > 0)
            {
                if (motivo.Length == 0)
                    throw new InvalidOperationException("Indica un motivo para cancelar la cuenta.");
                authorizedBy = await ResolverAutorizacionAdminAsync(solicitud.Autorizacion, motivo, sucursalId, actorUid, role, ct, "mesas:eliminar");
            }
            if (motivo.Length == 0) motivo = "Cuenta vacía cancelada";
        }

        foreach (var p in pendingItems)
        {
            p.Estado = "Cancelado";
            p.CanceladoPorUid = actorUid;
            p.CanceladoMotivo = motivo;
            p.CanceladoAt = now;
            p.UpdatedAt = now;
        }

        cuenta.Estado = "Cancelada";
        cuenta.MesaOcupada = false;
        cuenta.CanceladaAt = now;
        cuenta.CanceladaPorUid = actorUid;
        cuenta.CancelacionMotivo = motivo;
        cuenta.Version++;
        cuenta.UpdatedAt = now;

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "CancelacionCuenta",
            MesaAnteriorId = cuenta.MesaId, MesaAnteriorLabel = $"{cuenta.MesaCodigoHistorico} · {cuenta.MesaNombreHistorico}",
            ActorUid = actorUid, AutorizadoPorUid = authorizedBy, Motivo = motivo, OperacionId = opId,
            DetalleJson = JsonSerializer.Serialize(new { enviadosCancelados = sentItems.Count, pendientesCancelados = pendingItems.Count }, JsonOptions),
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "CancelarCuenta", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { cancelada = true }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Cancelar cuenta de mesa", Entidad = "CuentaMesa", EntidadId = cuenta.Id,
            Descripcion = $"Cuenta #{cuenta.Numero} (Mesa {cuenta.MesaCodigoHistorico}) cancelada ({sentItems.Count} enviado(s))",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { cuenta.Id, cuenta.Numero, enviadosCancelados = sentItems.Count, autorizadoPor = authorizedBy, motivo }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public async Task<CuentaMesaDetalleDto> ConfirmarEntregaDirectoAsync(
        string sucursalId, string cuentaId, ConfirmarEntregaDirectoSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var hash = ReglasMesas.CalcularHashSolicitud(new { cuentaId, solicitud.EnvioId });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "ConfirmarDirecto", hash, ct);
        if (replay is not null)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
        }

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        var envio = await db.EnviosMesa.FirstOrDefaultAsync(e => e.Id == solicitud.EnvioId && e.CuentaId == cuenta.Id, ct)
            ?? throw new InvalidOperationException("Envío no encontrado en esta cuenta.");

        var now = DateTime.UtcNow;
        if (!envio.EntregadoDirecto)
        {
            envio.EntregadoDirecto = true;
            envio.EntregadoAt = now;
            envio.EntregadoPorUid = actorUid;
            cuenta.Version++;
            cuenta.UpdatedAt = now;
        }

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "ConfirmarDirecto", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { envioId = envio.Id }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    private static DescuentoMesaSnapshot? LeerDescuentoMesa(CuentaMesa cuenta) =>
        string.IsNullOrWhiteSpace(cuenta.DescuentoSnapshot) ? null
            : JsonSerializer.Deserialize<DescuentoMesaSnapshot>(cuenta.DescuentoSnapshot, JsonOptions);

    private async Task<List<CuentaMesaPagoItem>> PagosItemsAsync(string cuentaId, CancellationToken ct) =>
        await (from p in db.CuentaMesaPagoItems.AsNoTracking()
               join v in db.PosVentas.AsNoTracking() on p.VentaId equals v.Id
               where v.CuentaMesaId == cuentaId && v.Estado == "Completada"
               select p).ToListAsync(ct);

    public async Task<CuentaMesaDetalleDto> AplicarDescuentoMesaAsync(
        string sucursalId, string cuentaId, DescuentoMesaSolicitud solicitud, string actorUid, string role, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.MesaId is null || cuenta.Estado != "Abierta")
            throw new InvalidOperationException("El descuento requiere una mesa abierta.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);
        ValidarPermisoOperacionCuenta(cuenta, actorUid, role);
        DescuentoMesaSnapshot? snapshot = null;
        if (!string.IsNullOrWhiteSpace(solicitud.Token))
        {
            var opening = await db.AperturasCaja.AsNoTracking().Where(a => a.UsuarioUid == actorUid && a.SucursalId == sucursalId && a.Estado == "Abierto")
                .OrderByDescending(a => a.InicioAt).FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("Abre tu caja para aplicar el descuento.");
            if (descuentos is null) throw new InvalidOperationException("El servicio de descuentos no está disponible.");
            var verified = await descuentos.ValidarTokenEnCobroAsync(solicitud.Token, sucursalId, opening.Id, ct);
            var payments = await PagosItemsAsync(cuenta.Id, ct);
            var paid = payments.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.Sum(p => p.Cantidad));
            var items = await db.CuentaMesaItems.AsNoTracking().Where(i => i.CuentaId == cuenta.Id && i.Estado != "Cancelado").ToListAsync(ct);
            var scope = items.Where(i => i.Cantidad > paid.GetValueOrDefault(i.Id))
                .ToDictionary(i => i.Id, i => i.Cantidad - paid.GetValueOrDefault(i.Id));
            if (scope.Count == 0) throw new InvalidOperationException("Agrega productos pendientes antes de aplicar un descuento.");
            snapshot = new DescuentoMesaSnapshot(Guid.NewGuid().ToString(), verified, scope,
                scope.Keys.ToDictionary(id => id, id => paid.GetValueOrDefault(id)));
        }
        cuenta.DescuentoSnapshot = snapshot is null ? null : JsonSerializer.Serialize(snapshot, JsonOptions);
        cuenta.Version++;
        cuenta.UpdatedAt = DateTime.UtcNow;
        db.CuentasMesaEventos.Add(new CuentaMesaEvento { CuentaId = cuenta.Id, SucursalId = sucursalId,
            Tipo = snapshot is null ? "QuitarDescuento" : "AplicarDescuento", ActorUid = actorUid,
            AutorizadoPorUid = snapshot?.Descuento.AutorizadoPorUid, Motivo = snapshot?.Descuento.Motivo ?? "",
            OperacionId = Guid.NewGuid().ToString(), CreatedAt = cuenta.UpdatedAt,
            DetalleJson = JsonSerializer.Serialize(new { codigo = snapshot?.Descuento.Codigo, snapshotId = snapshot?.Id }, JsonOptions) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public async Task<CobrarCuentaMesaResultado> CobrarCuentaAsync(
        string sucursalId, string cuentaId, CobrarCuentaMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var hasDiscountToken = !string.IsNullOrWhiteSpace(solicitud.DescuentoToken);
        if (solicitud.FormaPago is not ("Efectivo" or "Tarjeta" or "PedidosYa" or ReglasDescuentosPos.FormaPagoCortesia))
            throw new InvalidOperationException("Selecciona una forma de pago válida.");
        if (solicitud.FormaPago == "Tarjeta" && solicitud.TipoTarjeta is not ("" or null or "Debito" or "Credito"))
            throw new InvalidOperationException("Tipo de tarjeta inválido.");

        var customer = (solicitud.Cliente ?? "").Trim();
        var nit = string.IsNullOrWhiteSpace(solicitud.Nit) ? "CF" : solicitud.Nit.Trim().ToUpperInvariant();
        var nota = (solicitud.Nota ?? "").Trim();
        if (customer.Length > 160) customer = customer[..160];
        if (nit.Length > 32) throw new InvalidOperationException("El NIT admite hasta 32 caracteres.");

        var hashBase = new
        {
            cuentaId, solicitud.FormaPago, tipoTarjeta = solicitud.TipoTarjeta ?? "",
            solicitud.Recibido, customer, nit, nota, comprobante = solicitud.ComprobanteSolicitado ?? "",
            descuentoToken = solicitud.DescuentoToken ?? ""
        };
        var hash = solicitud.Items is null ? ReglasMesas.CalcularHashSolicitud(hashBase)
            : ReglasMesas.CalcularHashSolicitud(new { solicitud = hashBase, items = solicitud.Items.OrderBy(i => i.ItemId).ToArray() });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "Cobrar", hash, ct);
        if (replay is not null)
        {
            if (replay.ActorUid is not null && replay.ActorUid != actorUid)
                throw new UnauthorizedAccessException("Solo el usuario que realizó el cobro puede recuperar su confirmación.");
            var savedCuenta = (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
            using var replayJson = JsonDocument.Parse(replay.ResultadoJson);
            var savedSaleId = replayJson.RootElement.GetProperty("ventaId").GetString()!;
            var savedSale = await db.PosVentas.AsNoTracking().FirstAsync(v => v.Id == savedSaleId, ct);
            var saleResult = await ConstruirResultadoVentaAsync(savedSale, repetida: true, ct);
            await tx.CommitAsync(ct);
            var wasReleased = replayJson.RootElement.GetProperty("mesaLiberada").GetBoolean();
            return new CobrarCuentaMesaResultado(saleResult, savedCuenta, wasReleased, true);
        }

        // Orden de bloqueo compatible con PosRepository: cuentas_mesa -> aperturas -> comprobante_reglas.
        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.Estado == "Pagada" || !string.IsNullOrEmpty(cuenta.VentaId))
            throw new InvalidOperationException("Esta cuenta ya fue cobrada.");
        if (cuenta.Estado != "Abierta")
            throw new InvalidOperationException("Esta cuenta no está abierta para cobro.");
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);
        var storedDiscount = LeerDescuentoMesa(cuenta);
        if (solicitud.FormaPago == ReglasDescuentosPos.FormaPagoCortesia && !hasDiscountToken && storedDiscount?.Descuento.EsCortesia != true)
            throw new InvalidOperationException("Una cortesía requiere seleccionar y autorizar un descuento del 100%.");
        if (!hasDiscountToken && storedDiscount is null) PedidoModalidad.ValidarFormaPago(cuenta.OrigenPedido, solicitud.FormaPago);
        if (solicitud.Items is not null && cuenta.MesaId is null)
            throw new InvalidOperationException("El cobro por productos está disponible para mesas.");

        // El cobro se registra siempre en la caja abierta del cobrador en la misma sucursal.
        var opening = await db.AperturasCaja
            .FromSqlInterpolated($"SELECT * FROM aperturas WHERE usuario_uid = {actorUid} AND sucursal_id = {sucursalId} AND estado = 'Abierto' ORDER BY inicio_at DESC LIMIT 1 FOR UPDATE")
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Abre tu caja en esta sucursal antes de cobrar esta cuenta.");

        var isClosing = await db.CierresCaja.AsNoTracking()
            .AnyAsync(c => c.AperturaId == opening.Id && c.Estado == "Borrador", ct);
        if (isClosing)
            throw new InvalidOperationException("No puedes cobrar mientras tu cierre de caja está en borrador.");

        var allItems = await db.CuentaMesaItems.Where(x => x.CuentaId == cuenta.Id).OrderBy(x => x.Id).ToListAsync(ct);
        string? envioGeneradoId = null;
        if (allItems.Any(x => x.Estado == "Pendiente"))
        {
            var confirmacionId = "cobro-envio-" + ReglasMesas.CalcularHashSolicitud(new { cuentaId, opId });
            var envioRes = await ConfirmarPedidoAsync(sucursalId, cuentaId,
                new EnviarPedidoMesaSolicitud(cuenta.Version, nota.Length > 0 ? nota : null, solicitud.MotivoIncidencia, true, confirmacionId),
                actorUid, username, role, ip, ct, soloDirectos: false, dentroDeTransaccion: true);
            envioGeneradoId = envioRes.Envio.Id;
        }

        var activeSent = allItems.Where(x => x.Estado == "Enviado").ToList();
        if (activeSent.Count == 0)
            throw new InvalidOperationException("No hay artículos vigentes para cobrar en esta cuenta.");

        if (activeSent.Any(x => !x.InventarioConsumido))
            throw new InvalidOperationException("Inconsistencia detectada: existe un artículo enviado sin marca de consumo de inventario.");

        var previousPayments = await PagosItemsAsync(cuenta.Id, ct);
        var paid = previousPayments.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.Sum(p => p.Cantidad));
        var available = activeSent.Where(i => i.Cantidad > paid.GetValueOrDefault(i.Id)).ToDictionary(i => i.Id);
        var requestedItems = solicitud.Items ?? available.Values.Select(i => new CobrarMesaItemSolicitud(i.Id, i.Cantidad - paid.GetValueOrDefault(i.Id))).ToArray();
        if (requestedItems.Count == 0 || requestedItems.Select(i => i.ItemId).Distinct().Count() != requestedItems.Count)
            throw new InvalidOperationException("Selecciona artículos pendientes sin repetirlos.");
        var allocations = new List<(CuentaMesaItem Item, decimal Cantidad, decimal Subtotal, decimal Descontable)>();
        foreach (var selection in requestedItems.OrderBy(i => i.ItemId))
        {
            if (!available.TryGetValue(selection.ItemId, out var item) || selection.Cantidad <= 0
                || decimal.Round(selection.Cantidad, 3) != selection.Cantidad
                || selection.Cantidad > item.Cantidad - paid.GetValueOrDefault(item.Id))
                throw new InvalidOperationException("La cantidad seleccionada ya fue pagada o supera el saldo del artículo.");
            var already = paid.GetValueOrDefault(item.Id);
            var gross = PagosMesa.Importe(item.PrecioUnitario, already, selection.Cantidad);
            var eligibleQty = Math.Min(selection.Cantidad, PagosMesa.CantidadDescontable(storedDiscount, item.Id, already, item.Cantidad - already));
            var eligible = PagosMesa.Importe(item.PrecioUnitario, already, eligibleQty);
            allocations.Add((item, selection.Cantidad, gross, eligible));
        }
        var subtotal = Round(allocations.Sum(i => i.Subtotal));
        if (subtotal <= 0) throw new InvalidOperationException("El total a cobrar debe ser mayor que cero.");
        var allPaid = available.Values.All(i => paid.GetValueOrDefault(i.Id) + allocations.Where(a => a.Item.Id == i.Id).Sum(a => a.Cantidad) == i.Cantidad);
        var divided = cuenta.MesaId is not null && (previousPayments.Count > 0 || !allPaid);

        PosDescuentoVerificado? verifiedDiscount = storedDiscount?.Descuento;
        if (verifiedDiscount is null && hasDiscountToken)
        {
            if (descuentos is null) throw new InvalidOperationException("El servicio de descuentos no está disponible.");
            verifiedDiscount = await descuentos.ValidarTokenEnCobroAsync(solicitud.DescuentoToken!, sucursalId, opening.Id, ct);
            if (cuenta.MesaId is not null)
            {
                var scope = available.Values.ToDictionary(i => i.Id, i => i.Cantidad - paid.GetValueOrDefault(i.Id));
                storedDiscount = new DescuentoMesaSnapshot(Guid.NewGuid().ToString(), verifiedDiscount, scope,
                    scope.Keys.ToDictionary(id => id, id => paid.GetValueOrDefault(id)));
                cuenta.DescuentoSnapshot = JsonSerializer.Serialize(storedDiscount, JsonOptions);
                allocations = allocations.Select(a => (a.Item, a.Cantidad, a.Subtotal, a.Subtotal)).ToList();
            }
        }
        var eligibleSubtotal = verifiedDiscount is null ? 0m : storedDiscount is null ? subtotal : allocations.Sum(a => a.Descontable);
        var priorEligible = storedDiscount is null ? 0m : previousPayments.Where(p => p.DescuentoSnapshotId == storedDiscount.Id).Sum(p => p.SubtotalDescontable);
        var discountAmount = verifiedDiscount is null ? 0m : PagosMesa.Descuento(priorEligible, eligibleSubtotal, verifiedDiscount.Porcentaje);
        var total = subtotal - discountAmount;
        var isCourtesy = verifiedDiscount?.EsCortesia == true && total == 0;
        var discountPct = discountAmount == 0 ? 0m : eligibleSubtotal == subtotal && verifiedDiscount is not null
            ? verifiedDiscount.Porcentaje : Round(discountAmount * 100m / subtotal);

        if (!isCourtesy && solicitud.FormaPago == ReglasDescuentosPos.FormaPagoCortesia)
            throw new InvalidOperationException("La forma de pago Cortesía solo aplica cuando el descuento es del 100%.");

        var effectivePayment = isCourtesy ? ReglasDescuentosPos.FormaPagoCortesia : solicitud.FormaPago;
        PedidoModalidad.ValidarFormaPago(cuenta.OrigenPedido, effectivePayment);
        var effectiveCardType = effectivePayment == "Tarjeta" ? (solicitud.TipoTarjeta ?? "") : "";
        if (effectivePayment == "Efectivo" && (solicitud.Recibido < total || solicitud.Recibido < 0 || decimal.Round(solicitud.Recibido, 2) != solicitud.Recibido))
            throw new InvalidOperationException("El monto recibido no cubre el total de la cuenta.");
        if (!isCourtesy && effectivePayment != "Efectivo" && solicitud.Recibido < 0)
            throw new InvalidOperationException("El monto recibido no puede ser negativo.");

        var change = effectivePayment == "Efectivo" ? Round(solicitud.Recibido - total) : 0m;
        var effectiveReceived = isCourtesy ? 0m : (effectivePayment == "Efectivo" ? solicitud.Recibido : total);
        var now = DateTime.UtcNow;

        var finalCustomer = customer.Length > 0 ? customer : cuenta.Cliente;
        var finalNit = nit != "CF" ? nit : (string.IsNullOrWhiteSpace(cuenta.Nit) ? "CF" : cuenta.Nit);
        var finalNota = nota.Length > 0 ? nota : $"Mesa {cuenta.MesaCodigoHistorico} · Cuenta #{cuenta.Numero}" + (string.IsNullOrWhiteSpace(cuenta.Nota) ? "" : $" · {cuenta.Nota}");

        // Crear venta en la caja del cobrador conservando al responsable original de atención.
        // NO vuelve a descontar inventario ni crea comandas duplicadas.
        var sale = new PosVenta
        {
            Id = Guid.NewGuid().ToString(),
            SucursalId = sucursalId,
            AperturaId = opening.Id,
            Estado = "Completada",
            PagoDividido = divided,
            Subtotal = subtotal,
            Total = total,
            Nota = finalNota.Length > 240 ? finalNota[..240] : finalNota,
            FormaPago = effectivePayment,
            TipoTarjeta = effectiveCardType,
            Recibido = effectiveReceived,
            Cambio = change,
            Cliente = finalCustomer,
            Nit = finalNit,
            OperacionId = opId,
            CreatedBy = actorUid,
            CreatedAt = now,
            CuentaMesaId = cuenta.Id,
            OrigenPedido = cuenta.OrigenPedido,
            MesaId = cuenta.MesaId,
            MesaCodigo = cuenta.MesaCodigoHistorico,
            MesaNombre = cuenta.MesaNombreHistorico,
            ResponsableAtencionUid = cuenta.ResponsableUid,
            DescuentoId = verifiedDiscount?.DescuentoId,
            DescuentoCodigo = verifiedDiscount?.Codigo ?? "",
            DescuentoNombre = verifiedDiscount?.Nombre ?? "",
            DescuentoPorcentaje = discountPct,
            DescuentoMonto = discountAmount,
            EsCortesia = isCourtesy,
            DescuentoAutorizadoPor = verifiedDiscount?.AutorizadoPorUid,
            DescuentoAutorizadoNombre = verifiedDiscount?.AutorizadoPorNombre ?? "",
            DescuentoMotivo = verifiedDiscount?.Motivo ?? ""
        };
        db.PosVentas.Add(sale);
        await db.SaveChangesAsync(ct);

        if (sale.Nit != "CF" && finalCustomer.Length > 0)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO clientes_nit (nit, nombre) VALUES ({sale.Nit}, {finalCustomer})
                ON CONFLICT (nit) DO UPDATE SET nombre = EXCLUDED.nombre, actualizado_at = now()
                """, ct);
        }

        // Reutilizar exactamente el mismo motor de comprobantes del POS (cortesías 100% quedan como Ticket interno).
        if (isCourtesy)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO comprobante_ventas (venta_id, sucursal_id, metodo, tipo, regla, estado, impresion_automatica)
                VALUES ({sale.Id}, {sucursalId}, {effectivePayment}, 'Ticket', 'Cortesía', 'Interno', false)
                ON CONFLICT (venta_id) DO NOTHING
                """, ct);
        }
        else
        {
            const string general = "General";
            var rules = await db.ComprobanteReglas
                .FromSqlInterpolated($"SELECT * FROM comprobante_reglas WHERE sucursal_id = {sucursalId} AND (metodo = {effectivePayment} OR metodo = {general}) ORDER BY metodo FOR UPDATE")
                .ToListAsync(ct);
            var localNow = TimeZoneInfo.ConvertTimeFromUtc(now, ResolveGuatemalaZone());
            var rule = ComprobanteResolver.Elegir(rules, effectivePayment, effectivePayment, localNow);
            var selected = ComprobanteResolver.Tipo(rule, solicitud.ComprobanteSolicitado ?? "");
            var selectedBy = rule?.Metodo ?? "Predeterminado";
            if (rule is not null)
            {
                rule.Contador++;
                await db.SaveChangesAsync(ct);
            }
            const bool autoPrint = true;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO comprobante_ventas (venta_id, sucursal_id, metodo, tipo, regla, estado, impresion_automatica)
                VALUES ({sale.Id}, {sucursalId}, {effectivePayment}, {selected}, {selectedBy}, {(selected == "FEL" ? "PendienteFEL" : "Interno")}, {autoPrint})
                ON CONFLICT (venta_id) DO NOTHING
                """, ct);
        }

        var persistedItems = new List<PosVentaItem>(allocations.Count);
        foreach (var allocation in allocations)
        {
            var item = allocation.Item;
            var saleItem = new PosVentaItem
            {
                VentaId = sale.Id,
                ProductoId = item.ProductoId,
                ProductoNombre = item.ProductoNombre,
                Cantidad = allocation.Cantidad,
                PrecioUnitario = item.PrecioUnitario,
                CostoUnitario = item.CostoUnitario,
                Subtotal = allocation.Subtotal,
                ComplementoId = item.ComplementoId,
                ComplementoNombre = item.ComplementoNombre,
                RecetaSnapshot = item.RecetaSnapshot,
                PreparacionSnapshot = item.PreparacionSnapshot,
                ConsumoSnapshot = divided ? "[]" : item.ConsumoSnapshot,
                FaltantesSnapshot = item.FaltantesSnapshot,
                AutorizadoPor = item.AutorizadoPorUid,
                AutorizacionMotivo = item.AutorizacionMotivo,
                CuentaMesaItemId = item.Id
            };
            persistedItems.Add(saleItem);
            db.PosVentaItems.Add(saleItem);
            db.CuentaMesaPagoItems.Add(new CuentaMesaPagoItem { VentaId = sale.Id, ItemId = item.Id,
                Cantidad = allocation.Cantidad, Subtotal = allocation.Subtotal,
                DescuentoSnapshotId = storedDiscount?.Id, SubtotalDescontable = eligibleSubtotal == 0 ? 0 : allocation.Descontable });
        }

        if (opcionesTicket?.Habilitado == true)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO pos_tickets_pdf (venta_id) VALUES ({sale.Id}) ON CONFLICT (venta_id) DO NOTHING", ct);

        // La mesa permanece ocupada hasta la confirmación explícita de finalización.
        var mantenerOcupada = ReglasMesas.DebeMantenerMesaOcupadaAlCobrar(false, cuenta.MesaId is not null);
        if (allPaid)
        {
            cuenta.Estado = "Pagada";
            cuenta.VentaId = sale.Id;
            cuenta.CobradoPorUid = actorUid;
            cuenta.AperturaCobroId = opening.Id;
            cuenta.OperacionCobroId = opId;
            cuenta.Cliente = finalCustomer;
            cuenta.Nit = finalNit;
            cuenta.PagadaAt = now;
            cuenta.MesaOcupada = mantenerOcupada;
            if (!mantenerOcupada) cuenta.FinalizadaAt = now;
        }
        cuenta.Version++;
        cuenta.UpdatedAt = now;

        opening.UpdatedAt = now;

        var discountRef = verifiedDiscount is null
            ? ""
            : !string.IsNullOrWhiteSpace(verifiedDiscount.Codigo)
                ? $"código {verifiedDiscount.Codigo}"
                : $"autorizó {verifiedDiscount.AutorizadoPorNombre}";
        var discountAudit = verifiedDiscount is null
            ? ""
            : isCourtesy
                ? $" · Cortesía 100% ({discountRef})"
                : $" · Desc. {discountPct:0.##}% ({discountRef})";

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "Cobro",
            MesaNuevaId = cuenta.MesaId, MesaNuevaLabel = $"{cuenta.MesaCodigoHistorico} · {cuenta.MesaNombreHistorico}",
            ActorUid = actorUid, AutorizadoPorUid = verifiedDiscount?.AutorizadoPorUid, Motivo = verifiedDiscount?.Motivo ?? "", OperacionId = opId,
            DetalleJson = JsonSerializer.Serialize(new { ventaId = sale.Id, sale.Numero, subtotal, total, sale.FormaPago, descuentoCodigo = sale.DescuentoCodigo, descuentoPorcentaje = sale.DescuentoPorcentaje, descuentoMonto = sale.DescuentoMonto, esCortesia = sale.EsCortesia, descuentoAutorizadoNombre = sale.DescuentoAutorizadoNombre, mesaLiberada = !mantenerOcupada }, JsonOptions),
            CreatedAt = now
        });

        if (allPaid && !mantenerOcupada)
        {
            db.CuentasMesaEventos.Add(new CuentaMesaEvento
            {
                CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "Finalizacion",
                MesaAnteriorId = cuenta.MesaId, MesaAnteriorLabel = $"{cuenta.MesaCodigoHistorico} · {cuenta.MesaNombreHistorico}",
                ActorUid = actorUid, Motivo = "Liberación automática al cobrar con todos los envíos entregados", OperacionId = opId,
                CreatedAt = now
            });
        }

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "Cobrar", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { ventaId = sale.Id, mesaLiberada = !mantenerOcupada }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "POS", Accion = isCourtesy ? "Registrar cortesía de mesa" : "Cobrar cuenta de mesa", Entidad = "Venta", EntidadId = sale.Id,
            Descripcion = $"Mesa {cuenta.MesaCodigoHistorico} · Cuenta #{cuenta.Numero} · Venta #{sale.Numero} · Q {total:0.00} · {sale.FormaPago}{discountAudit}",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new { sale.Id, sale.Numero, cuentaId = cuenta.Id, subtotal, total, sale.FormaPago, descuentoCodigo = sale.DescuentoCodigo, descuentoPorcentaje = sale.DescuentoPorcentaje, descuentoMonto = sale.DescuentoMonto, esCortesia = sale.EsCortesia, descuentoAutorizadoPor = sale.DescuentoAutorizadoPor, descuentoAutorizadoNombre = sale.DescuentoAutorizadoNombre, descuentoMotivo = sale.DescuentoMotivo, mesaLiberada = !mantenerOcupada, responsableAtencion = cuenta.ResponsableUid }, JsonOptions),
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var detail = (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
        var ventaRes = await ConstruirResultadoVentaAsync(sale, repetida: false, ct);
        return new CobrarCuentaMesaResultado(ventaRes, detail, allPaid && !mantenerOcupada, false, envioGeneradoId);
    }

    public async Task<CuentaMesaDetalleDto> FinalizarAtencionAsync(
        string sucursalId, string cuentaId, FinalizarAtencionMesaSolicitud solicitud,
        string actorUid, string username, string role, string? ip, CancellationToken ct)
    {
        var opId = ReglasMesas.ValidarOperacionId(solicitud.OperacionId);
        var hash = ReglasMesas.CalcularHashSolicitud(new { cuentaId, solicitud.ConfirmarEntregaPendiente });

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var replay = await BuscarOperacionIdempotenteAsync(opId, sucursalId, "Finalizar", hash, ct);
        if (replay is not null)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuentaId, ct))!;
        }

        var cuenta = await BloquearCuentaAsync(sucursalId, cuentaId, ct);
        if (cuenta.Estado != "Pagada" || string.IsNullOrWhiteSpace(cuenta.VentaId))
            throw new InvalidOperationException("Solo puedes finalizar la atención de una cuenta ya pagada.");
        if (!cuenta.MesaOcupada)
        {
            await tx.CommitAsync(ct);
            return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
        }
        ValidarVersionCuenta(cuenta, solicitud.VersionEsperada);

        var hayPendientes = await CuentaTieneEnviosPendientesEntregaAsync(cuenta.Id, ct);
        if (hayPendientes && !solicitud.ConfirmarEntregaPendiente)
            throw new InvalidOperationException("Aún hay envíos pendientes de entrega en esta mesa. Confirma explícitamente que se completó la atención para liberarla.");

        var now = DateTime.UtcNow;
        if (solicitud.ConfirmarEntregaPendiente)
        {
            var directPending = await db.EnviosMesa
                .Where(e => e.CuentaId == cuenta.Id && e.TieneDirectos && !e.EntregadoDirecto)
                .ToListAsync(ct);
            foreach (var env in directPending)
            {
                env.EntregadoDirecto = true;
                env.EntregadoAt = now;
                env.EntregadoPorUid = actorUid;
            }
        }

        cuenta.MesaOcupada = false;
        cuenta.FinalizadaAt = now;
        cuenta.Version++;
        cuenta.UpdatedAt = now;

        db.CuentasMesaEventos.Add(new CuentaMesaEvento
        {
            CuentaId = cuenta.Id, SucursalId = sucursalId, Tipo = "Finalizacion",
            MesaAnteriorId = cuenta.MesaId, MesaAnteriorLabel = $"{cuenta.MesaCodigoHistorico} · {cuenta.MesaNombreHistorico}",
            ActorUid = actorUid,
            Motivo = hayPendientes ? "Finalización confirmada con entregas pendientes" : "Atención finalizada y mesa liberada",
            OperacionId = opId,
            CreatedAt = now
        });

        db.CuentasMesaOperaciones.Add(new CuentaMesaOperacion
        {
            OperacionId = opId, Tipo = "Finalizar", SucursalId = sucursalId, CuentaId = cuenta.Id,
            SolicitudHash = hash, ResultadoJson = JsonSerializer.Serialize(new { liberada = true }, JsonOptions),
            ActorUid = actorUid, CreatedAt = now
        });

        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid, UsuarioNombre = username, Rol = role, SucursalId = sucursalId,
            Modulo = "Mesas", Accion = "Finalizar atención de mesa", Entidad = "CuentaMesa", EntidadId = cuenta.Id,
            Descripcion = $"Mesa {cuenta.MesaCodigoHistorico} liberada · Cuenta #{cuenta.Numero}", Resultado = "Exitoso",
            Ruta = "/pos", Ip = ip
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ObtenerCuentaDetalleInternoAsync(sucursalId, cuenta.Id, ct))!;
    }

    public async Task<IReadOnlyList<HistorialCuentaMesaItem>> ConsultarHistorialAsync(FiltroHistorialMesas filtro, CancellationToken ct)
    {
        var query = db.CuentasMesa.AsNoTracking().Where(c => c.SucursalId == filtro.SucursalId);

        if (filtro.Desde.HasValue)
        {
            var startUtc = DateTime.SpecifyKind(filtro.Desde.Value.ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(c => c.AbiertaAt >= startUtc);
        }
        if (filtro.Hasta.HasValue)
        {
            var endUtc = DateTime.SpecifyKind(filtro.Hasta.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(6), DateTimeKind.Utc);
            query = query.Where(c => c.AbiertaAt < endUtc);
        }
        if (!string.IsNullOrWhiteSpace(filtro.MesaId))
            query = query.Where(c => c.MesaId == filtro.MesaId);
        if (!string.IsNullOrWhiteSpace(filtro.Estado) && filtro.Estado is "Abierta" or "Pagada" or "Cancelada")
            query = query.Where(c => c.Estado == filtro.Estado);
        if (!string.IsNullOrWhiteSpace(filtro.Buscar))
        {
            var term = filtro.Buscar.Trim().ToLowerInvariant();
            query = query.Where(c =>
                c.MesaCodigoHistorico.ToLower().Contains(term)
                || c.MesaNombreHistorico.ToLower().Contains(term)
                || c.Cliente.ToLower().Contains(term)
                || c.Numero.ToString().Contains(term));
        }

        var limit = Math.Clamp(filtro.Limite, 1, 300);
        var accounts = await query.OrderByDescending(c => c.AbiertaAt).ThenByDescending(c => c.Numero).Take(limit).ToListAsync(ct);
        if (accounts.Count == 0) return [];

        var accountIds = accounts.Select(a => a.Id).ToArray();
        var userIds = accounts.SelectMany(a => new[] { a.ResponsableUid, a.CobradoPorUid }).Where(u => !string.IsNullOrEmpty(u)).Select(u => u!).Distinct().ToArray();
        var saleIds = accounts.Where(a => !string.IsNullOrEmpty(a.VentaId)).Select(a => a.VentaId!).Distinct().ToArray();

        var users = await db.Usuarios.AsNoTracking().Where(u => userIds.Contains(u.Uid)).ToDictionaryAsync(u => u.Uid, u => u.Username, ct);
        var sales = saleIds.Length == 0
            ? new Dictionary<string, (long Numero, decimal Total)>()
            : (await db.PosVentas.AsNoTracking().Where(v => saleIds.Contains(v.Id)).Select(v => new { v.Id, v.Numero, v.Total }).ToListAsync(ct))
              .ToDictionary(v => v.Id, v => (v.Numero, v.Total));

        var itemsSummary = await db.CuentaMesaItems.AsNoTracking()
            .Where(i => accountIds.Contains(i.CuentaId))
            .GroupBy(i => i.CuentaId)
            .Select(g => new
            {
                CuentaId = g.Key,
                TotalActivo = g.Where(x => x.Estado != "Cancelado").Sum(x => x.Subtotal),
                Cancelados = g.Count(x => x.Estado == "Cancelado" && x.EnvioId != null)
            })
            .ToDictionaryAsync(x => x.CuentaId, ct);

        var sendsSummary = await db.EnviosMesa.AsNoTracking()
            .Where(e => accountIds.Contains(e.CuentaId))
            .GroupBy(e => e.CuentaId)
            .Select(g => new { CuentaId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CuentaId, x => x.Count, ct);

        return accounts.Select(a =>
        {
            (long Numero, decimal Total) saleMeta = default;
            var hasSale = a.VentaId is not null && sales.TryGetValue(a.VentaId, out saleMeta);
            var sum = itemsSummary.GetValueOrDefault(a.Id);
            return new HistorialCuentaMesaItem(
                a.Id, a.Numero, a.SucursalId, a.MesaId, a.MesaCodigoHistorico, a.MesaNombreHistorico, a.ZonaNombreHistorico,
                a.Estado, a.MesaOcupada,
                users.GetValueOrDefault(a.ResponsableUid, a.ResponsableUid),
                a.CobradoPorUid is null ? null : users.GetValueOrDefault(a.CobradoPorUid, a.CobradoPorUid),
                a.VentaId, hasSale ? saleMeta.Numero : null,
                hasSale ? saleMeta.Total : (sum?.TotalActivo ?? 0m),
                sendsSummary.GetValueOrDefault(a.Id),
                sum?.Cancelados ?? 0,
                a.AbiertaAt, a.PagadaAt, a.FinalizadaAt, a.CanceladaAt, a.CancelacionMotivo);
        }).ToList();
    }

    // ── Helpers internos ──────────────────────────────────────────────────────────

    private async Task<MesaConfiguracionDto> ObtenerConfigInternoAsync(string sucursalId, CancellationToken ct)
    {
        var cfg = await db.MesasConfiguraciones.AsNoTracking().FirstOrDefaultAsync(x => x.SucursalId == sucursalId, ct);
        return cfg is null
            ? new MesaConfiguracionDto(sucursalId, false, "Plano", null, true, "AlEnviar", "PagoYEntrega", "BloquearConPendientes", "AutorizacionAdmin", 1, null)
            : MapConfig(cfg);
    }

    private static MesaConfiguracionDto MapConfig(MesaConfiguracionSucursal x) => new(
        x.SucursalId, x.Habilitado, x.VistaPosDefault, x.ZonaInicialId,
        x.PoliticaPrepararAntesPago, x.PoliticaConsumo, x.PoliticaLiberacion,
        x.PoliticaCierreTurno, x.PoliticaPrecioEnviado, x.VersionPolitica, x.UpdatedAt);

    private static DistribucionMesasDto MapDistribucion(DistribucionMesas d)
    {
        var pos = JsonSerializer.Deserialize<List<MesaPosicionDto>>(d.PosicionesJson, JsonOptions) ?? [];
        return new DistribucionMesasDto(d.Id, d.SucursalId, d.ZonaId, d.Estado, d.AnchoRef, d.AltoRef, d.Version, pos, d.UpdatedAt);
    }

    private async Task<(IReadOnlyList<ZonaMesaResumen> Zones, IReadOnlyList<MesaResumen> Tables)> CargarZonasYMesasConEstadoAsync(
        string sucursalId, bool incluirInactivas, CancellationToken ct)
    {
        var zonesQuery = db.ZonasMesas.AsNoTracking().Where(z => z.SucursalId == sucursalId);
        if (!incluirInactivas) zonesQuery = zonesQuery.Where(z => z.Activa);
        var zones = await zonesQuery.OrderBy(z => z.Orden).ThenBy(z => z.Nombre).ToListAsync(ct);

        var tablesQuery = db.Mesas.AsNoTracking().Where(m => m.SucursalId == sucursalId);
        if (!incluirInactivas) tablesQuery = tablesQuery.Where(m => m.Activa);
        var tables = await tablesQuery.OrderBy(m => m.Orden).ThenBy(m => m.Codigo).ToListAsync(ct);

        var activeAccounts = await db.CuentasMesa.AsNoTracking()
            .Where(c => c.SucursalId == sucursalId && c.MesaOcupada && c.MesaId != null)
            .ToListAsync(ct);

        var accountByMesa = activeAccounts.ToDictionary(a => a.MesaId!, StringComparer.Ordinal);
        var accountIds = activeAccounts.Select(a => a.Id).ToArray();
        var userIds = activeAccounts.Select(a => a.ResponsableUid).Distinct().ToArray();
        var users = userIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.Usuarios.AsNoTracking().Where(u => userIds.Contains(u.Uid)).ToDictionaryAsync(u => u.Uid, u => u.Username, ct);

        var totalsByAccount = accountIds.Length == 0
            ? new Dictionary<string, decimal>()
            : await db.CuentaMesaItems.AsNoTracking()
                .Where(i => accountIds.Contains(i.CuentaId) && i.Estado != "Cancelado")
                .GroupBy(i => i.CuentaId)
                .Select(g => new { CuentaId = g.Key, Total = g.Sum(x => x.Subtotal) })
                .ToDictionaryAsync(x => x.CuentaId, x => x.Total, ct);

        var pendingDeliveryByAccount = accountIds.Length == 0
            ? new Dictionary<string, int>()
            : await ContarEnviosPendientesPorCuentaAsync(accountIds, ct);

        var zoneNameMap = await db.ZonasMesas.AsNoTracking()
            .Where(z => z.SucursalId == sucursalId)
            .ToDictionaryAsync(z => z.Id, z => z.Nombre, ct);

        var tableDtos = tables.Select(m =>
        {
            accountByMesa.TryGetValue(m.Id, out var acc);
            return new MesaResumen(
                m.Id, m.SucursalId, m.ZonaId, zoneNameMap.GetValueOrDefault(m.ZonaId, ""),
                m.Codigo, m.Nombre, m.Capacidad, m.Forma, m.Orden, m.Activa,
                acc is not null, acc?.Id, acc?.Numero, acc?.Estado,
                acc is null ? null : users.GetValueOrDefault(acc.ResponsableUid, acc.ResponsableUid),
                acc?.AbiertaAt,
                acc is null ? 0m : totalsByAccount.GetValueOrDefault(acc.Id),
                acc is null ? 0 : pendingDeliveryByAccount.GetValueOrDefault(acc.Id));
        }).ToList();

        var allBranchTables = incluirInactivas
            ? tableDtos
            : await db.Mesas.AsNoTracking().Where(m => m.SucursalId == sucursalId)
                .Select(m => new MesaResumen(m.Id, m.SucursalId, m.ZonaId, "", m.Codigo, m.Nombre, m.Capacidad, m.Forma, m.Orden, m.Activa, accountByMesa.ContainsKey(m.Id), null, null, null, null, null, 0m, 0))
                .ToListAsync(ct);

        var zoneDtos = zones.Select(z =>
        {
            var inZone = allBranchTables.Where(t => t.ZonaId == z.Id).ToList();
            return new ZonaMesaResumen(
                z.Id, z.SucursalId, z.Nombre, z.Orden, z.Activa,
                inZone.Count, inZone.Count(t => t.Activa), inZone.Count(t => t.Ocupada));
        }).ToList();

        return (zoneDtos, tableDtos);
    }

    private async Task<CuentaMesaDetalleDto?> ObtenerCuentaDetalleInternoAsync(string sucursalId, string cuentaId, CancellationToken ct)
    {
        var cuenta = await db.CuentasMesa.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == cuentaId && x.SucursalId == sucursalId, ct);
        if (cuenta is null) return null;

        var items = await db.CuentaMesaItems.AsNoTracking()
            .Where(x => x.CuentaId == cuenta.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(ct);
        var paymentItems = await PagosItemsAsync(cuenta.Id, ct);
        var paidByItem = paymentItems.GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.Sum(p => p.Cantidad));
        var discountSnapshot = LeerDescuentoMesa(cuenta);
        var paymentRows = await db.PosVentas.AsNoTracking().Where(v => v.CuentaMesaId == cuenta.Id && v.Estado == "Completada")
            .OrderBy(v => v.Numero).Select(v => new PagoMesaDto(v.Id, v.Numero, v.FormaPago, v.Subtotal, v.DescuentoMonto, v.Total, v.CreatedAt)).ToListAsync(ct);

        var envios = await db.EnviosMesa.AsNoTracking()
            .Where(x => x.CuentaId == cuenta.Id)
            .OrderBy(x => x.NumeroEnvio)
            .ToListAsync(ct);

        var eventos = await db.CuentasMesaEventos.AsNoTracking()
            .Where(x => x.CuentaId == cuenta.Id)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        var envioIds = envios.Select(e => e.Id).ToArray();
        var comandasPorEnvio = await ObtenerComandasPorEnvioAsync(envioIds, ct);
        var legacyComandaIds = envios.Where(e => !string.IsNullOrEmpty(e.ComandaId) && !comandasPorEnvio.ContainsKey(e.Id)).Select(e => e.ComandaId!).Distinct().ToArray();
        var comandaEstados = await ObtenerEstadosComandasAsync(legacyComandaIds, ct);

        long? ventaNumero = null;
        string? formaPagoCobro = null;
        decimal? montoRecibidoCobro = null;
        decimal? cambioCobro = null;
        string? tipoComprobanteCobro = null;
        if (!string.IsNullOrEmpty(cuenta.VentaId))
        {
            var saleMeta = await db.PosVentas.AsNoTracking()
                .Where(v => v.Id == cuenta.VentaId)
                .Select(v => new { v.Numero, v.FormaPago, v.Recibido, v.Cambio })
                .FirstOrDefaultAsync(ct);
            if (saleMeta is not null)
            {
                ventaNumero = saleMeta.Numero;
                formaPagoCobro = saleMeta.FormaPago;
                montoRecibidoCobro = saleMeta.Recibido;
                cambioCobro = saleMeta.Cambio;
                tipoComprobanteCobro = await db.Database.SqlQuery<string>($"""
                    SELECT tipo AS "Value" FROM comprobante_ventas WHERE venta_id = {cuenta.VentaId} LIMIT 1
                    """).FirstOrDefaultAsync(ct);
            }
        }

        // Cajeros con turno abierto en la misma sucursal (disponibles para transferencia de responsabilidad).
        var openShifts = await (from a in db.AperturasCaja.AsNoTracking()
                                join u in db.Usuarios.AsNoTracking() on a.UsuarioUid equals u.Uid
                                where a.SucursalId == sucursalId && a.Estado == "Abierto" && !u.Disabled
                                orderby u.Username
                                select new CajeroTurnoActivoDto(u.Uid, u.Username, u.Role, a.Id, a.InicioAt))
            .ToListAsync(ct);

        var userIds = new HashSet<string>(StringComparer.Ordinal) { cuenta.ResponsableUid, cuenta.CreadoPorUid };
        if (!string.IsNullOrEmpty(cuenta.CobradoPorUid)) userIds.Add(cuenta.CobradoPorUid);
        foreach (var e in envios) userIds.Add(e.ActorUid);
        foreach (var ev in eventos)
        {
            userIds.Add(ev.ActorUid);
            if (!string.IsNullOrEmpty(ev.AutorizadoPorUid)) userIds.Add(ev.AutorizadoPorUid);
            if (!string.IsNullOrEmpty(ev.ResponsableAnteriorUid)) userIds.Add(ev.ResponsableAnteriorUid);
            if (!string.IsNullOrEmpty(ev.ResponsableNuevoUid)) userIds.Add(ev.ResponsableNuevoUid);
        }
        foreach (var i in items.Where(x => !string.IsNullOrEmpty(x.AutorizadoPorUid))) userIds.Add(i.AutorizadoPorUid!);

        var users = await db.Usuarios.AsNoTracking()
            .Where(u => userIds.Contains(u.Uid))
            .ToDictionaryAsync(u => u.Uid, u => u.Username, ct);

        var parsedExclusions = items.ToDictionary(
            i => i.Id,
            i => (IReadOnlyList<string>)(JsonSerializer.Deserialize<List<string>>(i.ExcluidosJson, JsonOptions) ?? []));
        var distinctExcludedIds = parsedExclusions.Values.SelectMany(x => x).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.Ordinal).ToArray();
        var excludedNamesById = distinctExcludedIds.Length == 0
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : await db.Productos.AsNoTracking().Where(p => distinctExcludedIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Nombre, StringComparer.Ordinal, ct);

        var envioNumById = envios.ToDictionary(e => e.Id, e => e.NumeroEnvio, StringComparer.Ordinal);

        var itemDtos = items.Select(i =>
        {
            var exclIds = parsedExclusions[i.Id];
            var exclNames = exclIds.Count == 0
                ? null
                : exclIds.Select(id => excludedNamesById.GetValueOrDefault(id, id)).ToArray();
            return new CuentaMesaItemDto(
                i.Id, i.EnvioId, i.EnvioId is not null && envioNumById.TryGetValue(i.EnvioId, out var num) ? num : null,
                i.ProductoId, i.ProductoNombre, i.Cantidad, i.PrecioUnitario, i.PrecioCatalogo, i.Subtotal,
                i.Nota, i.ComplementoId, i.ComplementoNombre,
                exclIds,
                i.InventarioConsumido, i.RequiereCocina, i.Estado, i.AccionConsumoCancelacion,
                i.CanceladoMotivo,
                i.AutorizadoPorUid is null ? null : users.GetValueOrDefault(i.AutorizadoPorUid, i.AutorizadoPorUid),
                i.AutorizacionMotivo,
                exclNames, paidByItem.GetValueOrDefault(i.Id), i.ClaveBorrador,
                PagosMesa.CantidadDescontable(discountSnapshot, i.Id, paidByItem.GetValueOrDefault(i.Id),
                    Math.Max(0m, i.Cantidad - paidByItem.GetValueOrDefault(i.Id))));
        }).ToList();

        var envioDtos = envios.Select(e =>
        {
            var activeCount = items.Count(i => i.EnvioId == e.Id && i.Estado != "Cancelado");
            var envComandas = comandasPorEnvio.GetValueOrDefault(e.Id);
            string? summaryEstado = envComandas is { Count: > 0 }
                ? ReglasCocinaAreasImpresion.ResumirEstadoComandasEnvio(envComandas.Select(c => c.Estado).ToArray())
                : (e.ComandaId is null ? null : comandaEstados.GetValueOrDefault(e.ComandaId));
            return new EnvioMesaDto(
                e.Id, e.NumeroEnvio, users.GetValueOrDefault(e.ActorUid, e.ActorUid), e.Nota,
                e.ComandaId, summaryEstado,
                e.RequiereCocina, e.TieneDirectos, e.EntregadoDirecto,
                e.CreatedAt, e.EntregadoAt, activeCount,
                envComandas);
        }).ToList();

        var eventoDtos = eventos.Select(ev => new CuentaMesaEventoDto(
            ev.Id, ev.Tipo, ev.MesaAnteriorLabel, ev.MesaNuevaLabel,
            ev.ResponsableAnteriorUid is null ? "" : users.GetValueOrDefault(ev.ResponsableAnteriorUid, ev.ResponsableAnteriorUid),
            ev.ResponsableNuevoUid is null ? "" : users.GetValueOrDefault(ev.ResponsableNuevoUid, ev.ResponsableNuevoUid),
            users.GetValueOrDefault(ev.ActorUid, ev.ActorUid),
            ev.AutorizadoPorUid is null ? "" : users.GetValueOrDefault(ev.AutorizadoPorUid, ev.AutorizadoPorUid),
            ev.Motivo, ev.CreatedAt)).ToList();

        var totalPendiente = Round(items.Where(i => i.Estado == "Pendiente").Sum(i => i.Subtotal));
        var totalEnviado = Round(items.Where(i => i.Estado == "Enviado").Sum(i => i.Subtotal));
        var outstanding = items.Where(i => i.Estado is "Pendiente" or "Enviado").ToList();
        var grossRemaining = outstanding.Sum(i => PagosMesa.Importe(i.PrecioUnitario, paidByItem.GetValueOrDefault(i.Id), Math.Max(0m, i.Cantidad - paidByItem.GetValueOrDefault(i.Id))));
        var eligibleRemaining = outstanding.Sum(i => PagosMesa.Importe(i.PrecioUnitario, paidByItem.GetValueOrDefault(i.Id),
            PagosMesa.CantidadDescontable(discountSnapshot, i.Id, paidByItem.GetValueOrDefault(i.Id), Math.Max(0m, i.Cantidad - paidByItem.GetValueOrDefault(i.Id)))));
        var eligiblePaid = discountSnapshot is null ? 0m : paymentItems.Where(p => p.DescuentoSnapshotId == discountSnapshot.Id).Sum(p => p.SubtotalDescontable);
        var remainingDiscount = discountSnapshot is null ? 0m : PagosMesa.Descuento(eligiblePaid, eligibleRemaining, discountSnapshot.Descuento.Porcentaje);
        var totalPaid = paymentRows.Sum(p => p.Total);
        var balance = Round(grossRemaining - remainingDiscount);
        var discountDto = discountSnapshot is null ? null : new DescuentoMesaDto(discountSnapshot.Descuento.Codigo,
            discountSnapshot.Descuento.Nombre, discountSnapshot.Descuento.Porcentaje, discountSnapshot.Descuento.EsCortesia, eligiblePaid);
        var tienePendEntrega = envioDtos.Any(e =>
            (e.RequiereCocina && e.CantidadItemsActivos > 0 && (e.Comandas is { Count: > 0 }
                ? e.Comandas.Any(c => c.Estado is not ("Entregada" or "Completado" or "Cancelado"))
                : e.ComandaEstado is not ("Entregada" or "Completado" or "Cancelado")))
            || (e.TieneDirectos && !e.EntregadoDirecto && items.Any(i => i.EnvioId == e.Id && !i.RequiereCocina && i.Estado == "Enviado")));

        return new CuentaMesaDetalleDto(
            cuenta.Id, cuenta.Numero, cuenta.SucursalId, cuenta.MesaId,
            cuenta.MesaCodigoHistorico, cuenta.MesaNombreHistorico, cuenta.ZonaNombreHistorico,
            cuenta.ResponsableUid, users.GetValueOrDefault(cuenta.ResponsableUid, cuenta.ResponsableUid),
            users.GetValueOrDefault(cuenta.CreadoPorUid, cuenta.CreadoPorUid),
            cuenta.Estado, cuenta.MesaOcupada, cuenta.Version,
            cuenta.Nota, cuenta.Cliente, cuenta.Nit,
            cuenta.VentaId, ventaNumero,
            cuenta.CobradoPorUid is null ? null : users.GetValueOrDefault(cuenta.CobradoPorUid, cuenta.CobradoPorUid),
            cuenta.AbiertaAt, cuenta.PagadaAt, cuenta.FinalizadaAt, cuenta.CanceladaAt, cuenta.CancelacionMotivo,
            totalPendiente, totalEnviado, Round(totalPendiente + totalEnviado), tienePendEntrega,
            itemDtos, envioDtos, eventoDtos, openShifts,
            formaPagoCobro, montoRecibidoCobro, cambioCobro, tipoComprobanteCobro, cuenta.OrigenPedido,
            totalPaid, balance, Round(totalPaid + balance), paymentRows, discountDto);
    }

    private async Task<CuentaMesa> BloquearCuentaAsync(string sucursalId, string cuentaId, CancellationToken ct)
        => await db.CuentasMesa
            .FromSqlInterpolated($"SELECT * FROM cuentas_mesa WHERE id = {cuentaId} AND sucursal_id = {sucursalId} FOR UPDATE")
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Cuenta de mesa no encontrada en esta sucursal.");

    private static void ValidarVersionCuenta(CuentaMesa cuenta, int versionEsperada)
    {
        if (cuenta.Version != versionEsperada)
            throw new MesasConflictoVersionException(
                $"La cuenta #{cuenta.Numero} fue modificada en otra sesión (versión actual {cuenta.Version}). Recarga la cuenta antes de continuar.",
                cuenta.Version);
    }

    private static void ValidarPermisoOperacionCuenta(CuentaMesa cuenta, string actorUid, string role)
    {
        if (role is "admin" or "encargado" or "superadmin") return;
        if (cuenta.ResponsableUid != actorUid)
            throw new UnauthorizedAccessException("Esta cuenta pertenece a otro cajero. Solicita una transferencia autorizada de responsabilidad para operarla.");
    }

    private async Task<string> ResolverAutorizacionAdminAsync(
        PosAutorizacionSolicitud? auth, string motivo, string sucursalId, string actorUid, string role, CancellationToken ct, string permisoRequerido)
    {
        if (role is "admin" or "encargado" or "superadmin")
            return actorUid;

        if (auth is null)
            throw new UnauthorizedAccessException("Esta acción requiere autorización de un administrador de la sucursal.");

        var res = await posRepo.AutorizarExcepcionAsync(auth with { Motivo = motivo }, sucursalId, actorUid, ct, permisoRequerido);
        return res.Uid;
    }

    private async Task<CuentaMesaOperacion?> BuscarOperacionIdempotenteAsync(
        string opId, string sucursalId, string tipo, string requestHash, CancellationToken ct)
    {
        var existing = await db.CuentasMesaOperaciones.AsNoTracking()
            .FirstOrDefaultAsync(x => x.OperacionId == opId, ct);
        if (existing is null) return null;

        if (existing.SucursalId != sucursalId || existing.Tipo != tipo || existing.SolicitudHash != requestHash)
            throw new MesasIdempotenciaException("Este ID de operación ya fue utilizado con un contenido o acción diferente.");

        return existing;
    }

    private async Task RemoverMesasDePlanosZonaAsync(string sucursalId, string zonaId, IReadOnlySet<string> removeIds, CancellationToken ct)
    {
        var layouts = await db.DistribucionesMesas
            .Where(d => d.SucursalId == sucursalId && d.ZonaId == zonaId)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        foreach (var layout in layouts)
        {
            var positions = JsonSerializer.Deserialize<List<MesaPosicionDto>>(layout.PosicionesJson, JsonOptions) ?? [];
            var filtered = positions.Where(p => !removeIds.Contains(p.MesaId)).ToList();
            if (filtered.Count != positions.Count)
            {
                layout.PosicionesJson = JsonSerializer.Serialize(filtered, JsonOptions);
                layout.Version++;
                layout.UpdatedAt = now;
            }
        }
    }

    private async Task RevertirConsumosAsync(
        string sucursalId, CuentaMesa cuenta, IReadOnlyList<CuentaMesaItem> items,
        string actorUid, string motivo, DateTime now, CancellationToken ct)
    {
        var consumos = items.SelectMany(item =>
            (JsonSerializer.Deserialize<List<ConsumoGuardado>>(item.ConsumoSnapshot, JsonOptions) ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c.ProductoId) && c.Cantidad > 0)
            .Select(c => (Item: item, Consumo: c))).ToArray();
        if (consumos.Length == 0) return;

        var prodIds = consumos.Select(x => x.Consumo.ProductoId).Distinct(StringComparer.Ordinal).ToArray();
        // Mantener el mismo orden de bloqueo que el envío: productos, existencias y lotes.
        await db.Database.SqlQuery<string>($"SELECT id AS \"Value\" FROM productos WHERE id = ANY({prodIds}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct);
        var stockEntities = (await db.ExistenciasInventario
            .FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id = {sucursalId} AND producto_id = ANY({prodIds}) ORDER BY producto_id FOR UPDATE")
            .ToListAsync(ct)).ToDictionary(e => e.ProductoId, StringComparer.Ordinal);
        var loteIds = consumos.SelectMany(x => x.Consumo.Lotes ?? []).Select(l => l.Id).Distinct().ToArray();
        var lotesOriginales = loteIds.Length > 0
            ? (await LotesProduccion.CargarParaDevolucionAsync(db, sucursalId, loteIds, ct)).ToDictionary(l => l.Id, StringComparer.Ordinal)
            : new Dictionary<string, InventarioSucursalLote>(StringComparer.Ordinal);

        foreach (var (item, c) in consumos)
        {
            var lotes = c.Lotes ?? [];
            if (lotes.Count > 0 && lotes.Sum(x => x.Cantidad) != c.Cantidad)
                throw new InvalidOperationException("El consumo guardado no coincide con sus lotes. Solicita una revisión de inventario.");

            foreach (var asignacion in lotes)
            {
                if (!lotesOriginales.TryGetValue(asignacion.Id, out var lote) || lote.ProductoId != c.ProductoId
                    || asignacion.Cantidad <= 0 || lote.Disponible + asignacion.Cantidad > lote.CantidadInicial)
                    throw new InvalidOperationException($"No se puede devolver al lote {asignacion.Codigo}. Solicita una revisión de inventario.");
                lote.Disponible += asignacion.Cantidad;
            }

            if (!stockEntities.TryGetValue(c.ProductoId, out var stock))
            {
                stock = new InventarioExistencia { SucursalId = sucursalId, ProductoId = c.ProductoId, Cantidad = 0, UpdatedAt = now };
                db.ExistenciasInventario.Add(stock);
                stockEntities[c.ProductoId] = stock;
            }
            var before = stock.Cantidad;
            stock.Cantidad = RoundQty(stock.Cantidad + c.Cantidad);
            stock.UpdatedAt = now;

            db.MovimientosInventario.Add(new InventarioMovimiento
            {
                Id = Guid.NewGuid().ToString(),
                SucursalId = sucursalId,
                ProductoId = c.ProductoId,
                Tipo = "Devolucion",
                Cantidad = c.Cantidad,
                CostoUnitario = c.Costo,
                Referencia = cuenta.Id,
                Observacion = LotesProduccion.AgregarDetalleKardex(
                    $"Reversión física autorizada · Mesa {cuenta.MesaCodigoHistorico} · {item.ProductoNombre} ({motivo})", lotes),
                ActorUid = actorUid,
                ExistenciaAnterior = before,
                ExistenciaPosterior = stock.Cantidad,
                CuentaMesaItemId = item.Id,
                EnvioMesaId = item.EnvioId,
                CreatedAt = now
            });
        }
    }

    private async Task SincronizarCancelacionEnComandaAsync(string comandaId, CuentaMesaItem item, string actorUid, string motivo, DateTime now, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE comanda_items SET cancelado = true
            WHERE comanda_id = {comandaId} AND cuenta_mesa_item_id = {item.Id}
            """, ct);

        var remaining = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*)::int AS "Value" FROM comanda_items
            WHERE comanda_id = {comandaId} AND cancelado = false
            """).FirstAsync(ct);

        var aviso = $"CANCELADO: {item.Cantidad:0.###}x {item.ProductoNombre}";
        if (remaining == 0)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                WITH previo AS (
                    SELECT id, estado FROM comandas WHERE id = {comandaId} FOR UPDATE
                ), upd AS (
                    UPDATE comandas c
                    SET estado = CASE WHEN c.estado NOT IN ('Entregada', 'Completado', 'Cancelado') THEN 'Cancelado' ELSE c.estado END,
                        cancelado_motivo = {motivo},
                        aviso_mesa = {aviso},
                        cambios_pendientes = true,
                        updated_at = {now}
                    FROM previo WHERE c.id = previo.id
                    RETURNING c.id, previo.estado AS anterior, c.estado
                )
                INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle, created_at)
                SELECT id, {actorUid}, anterior, estado, CAST({JsonSerializer.Serialize(new { tipo = "CancelacionItem", itemId = item.Id, item.ProductoNombre, motivo }, JsonOptions)} AS jsonb), {now}
                FROM upd
                """, ct);
        }
        else
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE comandas
                SET aviso_mesa = {aviso}, cambios_pendientes = true, updated_at = {now}
                WHERE id = {comandaId}
                """, ct);
        }
    }

    private static string EstadoParaCancelacion(IEnumerable<string> estados) =>
        estados.FirstOrDefault(e => e is "En proceso" or "Listo para entregar" or "Entregada" or "Completado")
        ?? estados.FirstOrDefault() ?? "Pendiente";

    private async Task<Dictionary<long, string>> ObtenerEstadosComandasPorItemAsync(long[] cuentaMesaItemIds, CancellationToken ct)
    {
        if (cuentaMesaItemIds.Length == 0) return [];
        var rows = await db.Database.SqlQuery<ItemComandaEstadoRow>($"""
            SELECT ci.cuenta_mesa_item_id AS "ItemId", c.estado AS "Estado"
            FROM comanda_items ci
            JOIN comandas c ON c.id = ci.comanda_id
            WHERE ci.cuenta_mesa_item_id = ANY({cuentaMesaItemIds})
            """).ToListAsync(ct);
        return rows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => EstadoParaCancelacion(g.Select(x => x.Estado)));
    }

    private async Task<Dictionary<string, IReadOnlyList<EnvioComandaResumenDto>>> ObtenerComandasPorEnvioAsync(string[] envioIds, CancellationToken ct)
    {
        if (envioIds.Length == 0) return [];
        var rows = await db.Database.SqlQuery<EnvioComandaRow>($"""
            SELECT c.envio_mesa_id AS "EnvioId",
                   c.id AS "ComandaId",
                   COALESCE(c.area_preparacion_id, {AreaPreparacionConstantes.CocinaGeneralId}) AS "AreaId",
                   COALESCE(a.nombre, {AreaPreparacionConstantes.CocinaGeneralNombre}) AS "AreaNombre",
                   c.estado AS "Estado"
            FROM comandas c
            LEFT JOIN areas_preparacion a ON a.id = COALESCE(c.area_preparacion_id, {AreaPreparacionConstantes.CocinaGeneralId})
            WHERE c.envio_mesa_id = ANY({envioIds})
            ORDER BY COALESCE(a.orden, 999), COALESCE(a.nombre, ''), c.created_at, c.id
            """).ToListAsync(ct);
        return rows.GroupBy(r => r.EnvioId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<EnvioComandaResumenDto>)g.Select(x => new EnvioComandaResumenDto(x.ComandaId, x.AreaId, x.AreaNombre, x.Estado)).ToArray(),
                StringComparer.Ordinal);
    }

    private async Task<string?> ObtenerEstadoComandaAsync(string comandaId, CancellationToken ct)
        => await db.Database.SqlQuery<string>($"SELECT estado AS \"Value\" FROM comandas WHERE id = {comandaId} LIMIT 1")
            .FirstOrDefaultAsync(ct);

    private async Task<Dictionary<string, string>> ObtenerEstadosComandasAsync(string[] comandaIds, CancellationToken ct)
    {
        if (comandaIds.Length == 0) return [];
        var rows = await db.Database.SqlQuery<ComandaEstadoRow>($"""
            SELECT id AS "Id", estado AS "Estado" FROM comandas WHERE id = ANY({comandaIds})
            """).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => r.Estado, StringComparer.Ordinal);
    }

    private async Task<bool> CuentaTieneEnviosPendientesEntregaAsync(string cuentaId, CancellationToken ct)
    {
        var pendingKitchen = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*)::int AS "Value"
            FROM comandas c
            WHERE c.cuenta_mesa_id = {cuentaId}
              AND c.estado NOT IN ('Entregada', 'Completado', 'Cancelado')
            """).FirstAsync(ct);
        if (pendingKitchen > 0) return true;

        var pendingDirect = await db.EnviosMesa.AsNoTracking()
            .Where(e => e.CuentaId == cuentaId && e.TieneDirectos && !e.EntregadoDirecto)
            .AnyAsync(e => db.CuentaMesaItems.Any(i => i.EnvioId == e.Id && !i.RequiereCocina && i.Estado == "Enviado"), ct);
        return pendingDirect;
    }

    private async Task<Dictionary<string, int>> ContarEnviosPendientesPorCuentaAsync(string[] cuentaIds, CancellationToken ct)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (cuentaIds.Length == 0) return result;

        var kitchenCounts = await db.Database.SqlQuery<CuentaCountRow>($"""
            SELECT cuenta_mesa_id AS "CuentaId", COUNT(*)::int AS "Cantidad"
            FROM comandas
            WHERE cuenta_mesa_id = ANY({cuentaIds}) AND estado NOT IN ('Entregada', 'Completado', 'Cancelado')
            GROUP BY cuenta_mesa_id
            """).ToListAsync(ct);
        foreach (var row in kitchenCounts)
            result[row.CuentaId] = result.GetValueOrDefault(row.CuentaId) + row.Cantidad;

        var directCounts = await db.EnviosMesa.AsNoTracking()
            .Where(e => cuentaIds.Contains(e.CuentaId) && e.TieneDirectos && !e.EntregadoDirecto
                && db.CuentaMesaItems.Any(i => i.EnvioId == e.Id && !i.RequiereCocina && i.Estado == "Enviado"))
            .GroupBy(e => e.CuentaId)
            .Select(g => new { CuentaId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        foreach (var row in directCounts)
            result[row.CuentaId] = result.GetValueOrDefault(row.CuentaId) + row.Count;

        return result;
    }

    private async Task<PosVentaResultado> ConstruirResultadoVentaAsync(PosVenta sale, bool repetida, CancellationToken ct)
    {
        var items = await db.PosVentaItems.AsNoTracking().Where(i => i.VentaId == sale.Id).OrderBy(i => i.Id).ToListAsync(ct);
        var receipt = await db.Database.SqlQuery<ComprobanteMetaRow>($"""
            SELECT tipo AS "Tipo", estado AS "Estado", regla AS "Regla", impresion_automatica AS "ImpresionAutomatica"
            FROM comprobante_ventas WHERE venta_id = {sale.Id}
            """).FirstOrDefaultAsync(ct);
        var faltantes = items.SelectMany(i => JsonSerializer.Deserialize<List<PosFaltante>>(i.FaltantesSnapshot, JsonOptions) ?? []).ToArray();
        var lines = items.Select(i => new PosVentaLineaResumen(i.ProductoNombre, i.Cantidad, i.PrecioUnitario, i.Subtotal, i.ComplementoId, i.ComplementoNombre)).ToArray();
        return new PosVentaResultado(sale.Id, sale.Numero, sale.Total, sale.FormaPago, sale.Recibido, sale.Cambio,
            sale.Cliente, sale.CreatedAt, lines, faltantes, faltantes.Length > 0, sale.AutorizacionMotivo, repetida,
            sale.Nota, receipt?.Tipo ?? "Ticket", receipt?.Estado ?? "Interno", receipt?.Regla ?? "Predeterminado",
            receipt?.ImpresionAutomatica ?? false, sale.Nit,
            sale.Subtotal, sale.DescuentoPorcentaje, sale.DescuentoMonto, sale.EsCortesia,
            sale.DescuentoCodigo, sale.DescuentoNombre, sale.DescuentoAutorizadoNombre, sale.DescuentoMotivo,
            PedidoModalidad.Etiqueta(sale.MesaCodigo, sale.OrigenPedido));
    }

    private async Task<Dictionary<string, RecetaInfo>> CargarRecetasAsync(string[] productIds, CancellationToken ct)
    {
        var result = new Dictionary<string, RecetaInfo>(StringComparer.Ordinal);
        if (productIds.Length == 0) return result;
        var pending = new HashSet<string>(productIds.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.Ordinal);
        var queried = new HashSet<string>(StringComparer.Ordinal);
        while (pending.Count > 0)
        {
            var batch = pending.Where(id => queried.Add(id)).ToArray();
            pending.Clear();
            if (batch.Length == 0) break;
            var rows = await (from recipe in db.Recetas.AsNoTracking()
                              join ingredient in db.RecetaIngredientes.AsNoTracking() on recipe.Id equals ingredient.RecetaId into ingredients
                              from ingredient in ingredients.DefaultIfEmpty()
                              join product in db.Productos.AsNoTracking() on ingredient.ProductoId equals product.Id into products
                              from product in products.DefaultIfEmpty()
                              where recipe.ProductoId != null && batch.Contains(recipe.ProductoId)
                              select new
                              {
                                  ProductoId = recipe.ProductoId!,
                                  recipe.Nombre,
                                  recipe.Activa,
                                  recipe.ModoConsumo,
                                  recipe.Rendimiento,
                                  recipe.Preparacion,
                                  IngredientId = ingredient == null ? null : ingredient.ProductoId,
                                  IngNombre = product == null ? "" : product.Nombre,
                                  Unidad = product == null ? "" : product.Unidad,
                                  Cantidad = ingredient == null ? 0m : ingredient.Cantidad,
                                  Costo = product == null ? 0m : product.CostoUnitario,
                                  EsOpcional = ingredient != null && ingredient.EsOpcional,
                                  Modalidad = ingredient == null ? RecetaReglas.ModalidadInsumo : ingredient.ModalidadConsumo,
                                Destino = ingredient == null ? "" : ingredient.DestinoCombo
                              }).ToListAsync(ct);

            foreach (var row in rows)
            {
                if (!result.TryGetValue(row.ProductoId, out var current))
                {
                    current = new RecetaInfo(row.ProductoId, row.Nombre, row.Activa, row.ModoConsumo, row.Rendimiento <= 0 ? 1m : row.Rendimiento, row.Preparacion, []);
                    result[row.ProductoId] = current;
                }
                if (row.IngredientId is not null)
                {
                    current.Lines.Add((row.IngredientId, row.IngNombre, row.Unidad, row.Cantidad, row.Costo, row.EsOpcional, row.Modalidad, row.Destino));
                    if (!queried.Contains(row.IngredientId)
                        && (row.Destino.Length > 0 || row.Modalidad == RecetaReglas.ModalidadSubrecetaMomento || row.Costo <= 0m))
                    {
                        pending.Add(row.IngredientId);
                    }
                }
            }
        }
        return result;
    }

    private static Dictionary<string, RecetaReglas.RecetaExpansionNodo> ToExpansionNodes(IReadOnlyDictionary<string, RecetaInfo> recipes) =>
        recipes.ToDictionary(
            kv => kv.Key,
            kv => new RecetaReglas.RecetaExpansionNodo(
                kv.Key,
                kv.Value.Nombre,
                kv.Value.Rendimiento,
                kv.Value.Activa,
                kv.Value.Lines.Select(l => new RecetaReglas.RecetaExpansionLinea(
                    l.ProductoId, l.Nombre, l.Unidad, l.Cantidad, l.Costo, l.Destino.Length > 0 && recipes.TryGetValue(l.ProductoId, out var child) && child.Modo == "venta"
                        ? RecetaReglas.ModalidadSubrecetaMomento : l.ModalidadConsumo, l.EsOpcional, l.Destino)).ToArray()),
            StringComparer.Ordinal);

    private static TimeZoneInfo ResolveGuatemalaZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Guatemala"); }
        catch { return TimeZoneInfo.FindSystemTimeZoneById("Central America Standard Time"); }
    }

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    private static decimal RoundQty(decimal value) => decimal.Round(value, 3, MidpointRounding.AwayFromZero);

    private sealed record RecetaInfo(string ProductoId, string Nombre, bool Activa, string Modo, decimal Rendimiento, string Preparacion, List<(string ProductoId, string Nombre, string Unidad, decimal Cantidad, decimal Costo, bool EsOpcional, string ModalidadConsumo, string Destino)> Lines);
    private sealed record EnvioConsumo(string Id, string Nombre, string Unidad, decimal Cantidad, decimal Costo, bool EsComplemento, bool EsReceta, string? OrigenSubreceta = null);
    private sealed record EnvioReplayMeta(string EnvioId, string? ComandaId, long[] ItemIds);

    private sealed class EnvioItemPlan(CuentaMesaItem item, Producto product, RecetaInfo? recipe, HashSet<string> excluded)
    {
        public CuentaMesaItem Item { get; } = item;
        public Producto Product { get; } = product;
        public RecetaInfo? Recipe { get; } = recipe;
        public HashSet<string> Excluded { get; } = excluded;
        public List<EnvioConsumo> Consumos { get; } = [];
        public List<PosFaltante> Faltantes { get; } = [];
    }

    private sealed record ConsumoGuardado(string ProductoId, decimal Cantidad, decimal Costo,
        string? Nombre = null, string? Unidad = null, string? OrigenSubreceta = null,
        IReadOnlyList<LoteProduccionConsumido>? Lotes = null, string? MotivoSinLote = null);

    private sealed class ComandaEstadoRow
    {
        public string Id { get; set; } = "";
        public string Estado { get; set; } = "";
    }

    private sealed class ItemComandaEstadoRow
    {
        public long ItemId { get; set; }
        public string Estado { get; set; } = "";
    }

    private sealed class EnvioComandaRow
    {
        public string EnvioId { get; set; } = "";
        public string ComandaId { get; set; } = "";
        public string AreaId { get; set; } = "";
        public string AreaNombre { get; set; } = "";
        public string Estado { get; set; } = "";
    }

    private sealed class CuentaCountRow
    {
        public string CuentaId { get; set; } = "";
        public int Cantidad { get; set; }
    }

    private sealed class ComprobanteMetaRow
    {
        public string Tipo { get; set; } = "Ticket";
        public string Estado { get; set; } = "Interno";
        public string Regla { get; set; } = "Predeterminado";
        public bool ImpresionAutomatica { get; set; }
    }
}
