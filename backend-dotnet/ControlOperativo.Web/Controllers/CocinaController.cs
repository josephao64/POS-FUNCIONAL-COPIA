using System.Security.Claims;
using System.Globalization;
using System.Text;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "cocina,superadmin")]
[Route("cocina")]
public sealed class CocinaController(
    ControlOperativoDbContext db,
    ICocinaConfiguracionRepository cocinaConfig,
    DespacharImpresionComandas despacharImpresion) : Controller
{
    private string? Sucursal => User.FindFirstValue("sucursal_id");
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private static string NormalizarBusquedaProducto(string? value)
    {
        var normalized = (value ?? "").Trim().Normalize(NormalizationForm.FormD);
        var withoutMarks = new string(normalized.Where(character =>
            CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark).ToArray());
        return withoutMarks.Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    private sealed record KitchenOrderData(
        string Id, string Estado, DateTime Creado, long Numero, string Cliente, string Nota,
        string Cajero, string Responsable, System.Text.Json.JsonElement Items,
        DateTime? ImpresaAt, string ImpresoraDestino, DateTime? EnProcesoAt,
        int? TiempoEstimadoMinutos, string MesaCodigo, string MesaNombre, int? NumeroEnvio,
        long? CuentaNumero, string AvisoMesa, string AreaId, string AreaNombre,
        DateTime? EntregadaAt, string EntregadaPor, DateTime Actualizada, string OrigenPedido, long Total,
        DateTime? EnviadaAt, DateTime? ListaAt)
    {
        public string ModalidadPedido => PedidoModalidad.Etiqueta(MesaCodigo, OrigenPedido);
        public string ClaseModalidad => PedidoModalidad.Clase(MesaCodigo, OrigenPedido);
        public long? DuracionSegundos => TiempoHistorialComanda.DuracionSegundos(EnviadaAt, ListaAt);
    }

    private async Task<(string? AreaId, string AreaNombre)> ResolverAreaUsuarioAsync(CancellationToken ct)
    {
        var areaId = await db.Usuarios.AsNoTracking()
            .Where(u => u.Uid == Actor)
            .Select(u => u.AreaPreparacionId)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(areaId))
            return (null, "Todas las áreas");

        var area = await db.AreasPreparacion.AsNoTracking()
            .Where(a => a.Id == areaId)
            .Select(a => new { a.Id, a.Nombre })
            .FirstOrDefaultAsync(ct);

        if (area is null)
            return (AreaPreparacionConstantes.CocinaGeneralId, AreaPreparacionConstantes.CocinaGeneralNombre);

        return (area.Id, area.Nombre);
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Sucursal)) return Forbid();
        ViewData["KitchenBranchName"] = await db.Sucursales.AsNoTracking()
            .Where(x => x.Id == Sucursal).Select(x => x.Nombre).FirstOrDefaultAsync(ct) ?? "Sucursal asignada";
        var (areaId, areaNombre) = await ResolverAreaUsuarioAsync(ct);
        ViewData["KitchenAreaId"] = areaId ?? "";
        ViewData["KitchenAreaName"] = areaNombre;
        var config = await cocinaConfig.ObtenerConfigEfectivaAreaAsync(Sucursal, areaId, ct);
        ViewData["KitchenPrintOnly"] = areaId is not null && config.MetodoEntrega == "Impresion";
        return View();
    }

    [HttpGet("historial")]
    public async Task<IActionResult> Historial(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Sucursal)) return Forbid();
        ViewData["KitchenBranchName"] = await db.Sucursales.AsNoTracking()
            .Where(x => x.Id == Sucursal).Select(x => x.Nombre).FirstOrDefaultAsync(ct) ?? "Sucursal asignada";
        var (_, areaNombre) = await ResolverAreaUsuarioAsync(ct);
        ViewData["KitchenAreaName"] = areaNombre;
        return View();
    }

    [HttpGet("datos")]
    public async Task<IActionResult> Datos(CancellationToken ct, [FromQuery] bool historial = false,
        [FromQuery] DateOnly? fecha = null, [FromQuery] int horas = 24, [FromQuery] string? estado = null,
        [FromQuery] int pagina = 1, [FromQuery] string? producto = null)
    {
        if (string.IsNullOrEmpty(Sucursal)) return Forbid();
        if (!ModelState.IsValid || pagina < 1 || horas is < 1 or > 720) return BadRequest();
        var productoNormalizado = historial ? NormalizarBusquedaProducto(producto) : "";
        if (productoNormalizado.Length > 120) return BadRequest("La búsqueda de producto es demasiado larga.");
        const int porPagina = 20;
        var (userAreaId, userAreaName) = await ResolverAreaUsuarioAsync(ct);
        var config = await cocinaConfig.ObtenerConfigEfectivaAreaAsync(Sucursal, userAreaId, ct);
        var conn = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT c.id, c.estado, c.created_at,
                       COALESCE(v.numero, cm.numero, 0),
                       COALESCE(NULLIF(v.cliente, ''), cm.cliente, ''),
                       COALESCE(NULLIF(v.nota, ''), NULLIF(em.nota, ''), cm.nota, ''),
                       COALESCE(u.username, ''), COALESCE(r.username, ''),
                       COALESCE((SELECT json_agg(json_build_object(
                           'id', i.id,
                           'estadoCombo', CASE WHEN i.combo_ref IS NOT NULL THEN
                           (SELECT ec.estado FROM estado_preparacion_combo ec WHERE ec.combo_ref=i.combo_ref) END,
                           'nombre', i.nombre,
                           'presentacion', COALESCE(p.presentacion_nombre, ''),
                           'cantidad', i.cantidad,
                           'observaciones', i.observaciones,
                           'receta', i.receta_snapshot,
                           'preparacion', i.preparacion_snapshot,
                           'tiempoEstimadoMinutos', COALESCE(i.tiempo_estimado_minutos, p.tiempo_estimado_minutos),
                           'cancelado', i.cancelado
                       ) ORDER BY i.id)::text FROM comanda_items i LEFT JOIN productos p ON p.id=i.producto_id WHERE i.comanda_id=c.id), '[]'),
                       c.impresa_at, COALESCE(c.impresora_destino, ''),
                       c.en_proceso_at,
                       (SELECT MAX(COALESCE(i.tiempo_estimado_minutos, p.tiempo_estimado_minutos))
                        FROM comanda_items i LEFT JOIN productos p ON p.id=i.producto_id WHERE i.comanda_id=c.id AND NOT i.cancelado),
                       COALESCE(c.mesa_codigo, ''),
                       COALESCE(c.mesa_nombre, ''),
                       c.numero_envio,
                       cm.numero,
                       COALESCE(c.aviso_mesa, ''),
                       COALESCE(c.area_preparacion_id, '{AreaPreparacionConstantes.CocinaGeneralId}'),
                       COALESCE(a.nombre, '{AreaPreparacionConstantes.CocinaGeneralNombre}'),
                       (SELECT e.created_at FROM comanda_eventos e WHERE e.comanda_id=c.id AND e.estado_nuevo IN ('Entregada','Completado') ORDER BY e.created_at DESC LIMIT 1),
                       COALESCE((SELECT u.username FROM comanda_eventos e LEFT JOIN usuarios u ON u.uid=e.actor_uid WHERE e.comanda_id=c.id AND e.estado_nuevo IN ('Entregada','Completado') ORDER BY e.created_at DESC LIMIT 1), ''),
                       c.updated_at, COALESCE(cm.origen_pedido,v.origen_pedido,'Restaurante'),
                       {(historial ? "COUNT(*) OVER()" : "0::bigint")}, tr.enviada, tr.lista
                FROM comandas c
                LEFT JOIN pos_ventas v ON v.id=c.venta_id
                LEFT JOIN cuentas_mesa cm ON cm.id=c.cuenta_mesa_id
                LEFT JOIN envios_mesa em ON em.id=c.envio_mesa_id
                LEFT JOIN areas_preparacion a ON a.id=COALESCE(c.area_preparacion_id, '{AreaPreparacionConstantes.CocinaGeneralId}')
                LEFT JOIN usuarios u ON u.uid=COALESCE(v.created_by, em.actor_uid, cm.responsable_uid)
                LEFT JOIN usuarios r ON r.uid=c.responsable_uid
                LEFT JOIN LATERAL (
                    SELECT min(t.ocurrido_at) FILTER (WHERE t.tipo='Enviada'
                               AND (e.detalle->>'horaEnvioServidor'='true' OR e.detalle->>'envioNumero' IS NOT NULL)) AS enviada,
                           min(ocurrido_at) FILTER (WHERE tipo='Lista') AS lista
                    FROM comanda_traza t LEFT JOIN comanda_eventos e ON e.id=t.evento_origen_id WHERE @history AND t.comanda_id=c.id
                ) tr ON true
                WHERE c.sucursal_id=@branch
                  AND c.salida_orden IS DISTINCT FROM 'Impresion'
                  AND (@areaId = '' OR COALESCE(c.area_preparacion_id, '{AreaPreparacionConstantes.CocinaGeneralId}') = @areaId)
                  AND (@product = '' OR EXISTS (
                      SELECT 1 FROM comanda_items si
                      LEFT JOIN productos sp ON sp.id=si.producto_id
                      WHERE si.comanda_id=c.id
                        AND (strpos(translate(lower(COALESCE(si.nombre, '')), 'áéíóúüñ', 'aeiouun'), @product) > 0
                          OR strpos(translate(lower(COALESCE(sp.nombre, '')), 'áéíóúüñ', 'aeiouun'), @product) > 0
                          OR strpos(translate(lower(COALESCE(sp.presentacion_nombre, '')), 'áéíóúüñ', 'aeiouun'), @product) > 0)
                  ))
                  AND ((@history = false AND c.estado NOT IN ('Listo para entregar','Entregada','Completado','Cancelado'))
                    OR (@history = true AND c.estado IN ('Listo para entregar','Entregada','Completado','Cancelado')
                        AND (@state = '' OR c.estado = @state)
                        AND ((@fecha IS NOT NULL AND c.updated_at >= (@fecha::date::timestamp AT TIME ZONE 'America/Guatemala')
                              AND c.updated_at < ((@fecha::date + 1)::timestamp AT TIME ZONE 'America/Guatemala'))
                          OR (@fecha IS NULL AND c.updated_at >= now() - (@hours * interval '1 hour')))))
                {(historial ? "ORDER BY c.updated_at DESC, c.id LIMIT @limite OFFSET @inicio" : "ORDER BY c.created_at, c.id")}
                """;
            var pBranch = cmd.CreateParameter(); pBranch.ParameterName = "branch"; pBranch.Value = Sucursal; cmd.Parameters.Add(pBranch);
            var pArea = cmd.CreateParameter(); pArea.ParameterName = "areaId"; pArea.Value = userAreaId ?? ""; cmd.Parameters.Add(pArea);
            var pHistory = cmd.CreateParameter(); pHistory.ParameterName = "history"; pHistory.Value = historial; cmd.Parameters.Add(pHistory);
            var pFecha = cmd.CreateParameter(); pFecha.ParameterName = "fecha"; pFecha.DbType = System.Data.DbType.Date; pFecha.Value = historial && fecha.HasValue ? fecha.Value : DBNull.Value; cmd.Parameters.Add(pFecha);
            var pHours = cmd.CreateParameter(); pHours.ParameterName = "hours"; pHours.Value = Math.Clamp(horas, 1, 720); cmd.Parameters.Add(pHours);
            var pState = cmd.CreateParameter(); pState.ParameterName = "state"; pState.Value = historial && estado is "Listo para entregar" or "Entregada" or "Completado" or "Cancelado" ? estado! : ""; cmd.Parameters.Add(pState);
            var pProduct = cmd.CreateParameter(); pProduct.ParameterName = "product"; pProduct.Value = productoNormalizado; cmd.Parameters.Add(pProduct);
            if (historial)
            {
                var limit = cmd.CreateParameter();
                limit.ParameterName = "limite";
                limit.Value = porPagina + 1;
                cmd.Parameters.Add(limit);
                var offset = cmd.CreateParameter();
                offset.ParameterName = "inicio";
                offset.Value = (pagina - 1L) * porPagina;
                cmd.Parameters.Add(offset);
            }
            var rows = new List<KitchenOrderData>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) rows.Add(
                new KitchenOrderData(
                    reader.GetString(0), reader.GetString(1), reader.GetDateTime(2), reader.GetInt64(3),
                    reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7),
                    System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(reader.GetString(8)),
                    reader.IsDBNull(9) ? null : reader.GetDateTime(9), reader.GetString(10),
                    reader.IsDBNull(11) ? null : reader.GetDateTime(11),
                    reader.IsDBNull(12) ? null : reader.GetInt32(12), reader.GetString(13), reader.GetString(14),
                    reader.IsDBNull(15) ? null : reader.GetInt32(15),
                    reader.IsDBNull(16) ? null : reader.GetInt64(16), reader.GetString(17),
                    reader.GetString(18), reader.GetString(19),
                    reader.IsDBNull(20) ? null : reader.GetDateTime(20), reader.GetString(21), reader.GetDateTime(22), reader.GetString(23), reader.GetInt64(24),
                    reader.IsDBNull(25) ? null : reader.GetDateTime(25), reader.IsDBNull(26) ? null : reader.GetDateTime(26)));
            await reader.DisposeAsync();

            if (historial)
                return Json(new { orders = rows.Take(porPagina), hayMas = rows.Count > porPagina, total = rows.FirstOrDefault()?.Total ?? 0 });

            var configsByArea = new Dictionary<string, CocinaImpresionConfig>(StringComparer.Ordinal);
            foreach (var areaId in rows.Select(row => row.AreaId).Distinct(StringComparer.Ordinal))
                configsByArea[areaId] = await cocinaConfig.ObtenerConfigEfectivaAreaAsync(Sucursal, areaId, ct);

            var orders = rows.Select(row =>
            {
                var areaConfig = configsByArea[row.AreaId];
                return new
                {
                    id = row.Id, estado = row.Estado, creado = row.Creado, numero = row.Numero,
                    cliente = row.Cliente, nota = row.Nota, cajero = row.Cajero, responsable = row.Responsable,
                    items = row.Items, impresaAt = row.ImpresaAt, impresoraDestino = row.ImpresoraDestino,
                    enProcesoAt = row.EnProcesoAt, tiempoEstimadoMinutos = row.TiempoEstimadoMinutos,
                    mesaCodigo = row.MesaCodigo, mesaNombre = row.MesaNombre, numeroEnvio = row.NumeroEnvio,
                    cuentaNumero = row.CuentaNumero, avisoMesa = row.AvisoMesa, areaId = row.AreaId,
                    areaNombre = row.AreaNombre, entregadaAt = row.EntregadaAt, entregadaPor = row.EntregadaPor,
                    modalidadPedido = row.ModalidadPedido, claseModalidad = row.ClaseModalidad,
                    areaConfig.SonidoNuevaOrden, areaConfig.TonoAlerta, areaConfig.VolumenAlerta, areaConfig.IntervaloMs,
                    metodoEntrega = areaConfig.MetodoEntrega, origenImpresion = areaConfig.OrigenImpresion
                };
            }).ToArray();
            return Json(new { config, areaId = userAreaId ?? "", areaNombre = userAreaName, orders });
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    [HttpPost("{id}/imprimir")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Imprimir(string id, [FromBody] ImprimirComandaRequest? input, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Sucursal)) return Forbid();
        var (userAreaId, _) = await ResolverAreaUsuarioAsync(ct);
        var comanda = await cocinaConfig.ObtenerComandaParaImpresionAsync(id, porVentaId: false, Sucursal, ct);
        if (comanda is null) return NotFound(new { ok = false, message = "No se encontró la comanda." });
        if (!string.IsNullOrEmpty(userAreaId)
            && !string.Equals(ReglasCocinaAreasImpresion.AreaEfectivaId(comanda.AreaId), userAreaId, StringComparison.Ordinal))
            return Forbid();

        var despacho = await despacharImpresion.ImprimirComandaAsync(
            id, Sucursal, input?.Impresora, input?.Modo, input?.SoloMarcar == true, ct);
        if (despacho is null)
            return NotFound(new { ok = false, message = "No se encontró la comanda." });

        var anyOk = despacho.Impresa || despacho.ComandasNavegador.Count > 0 || (input?.SoloMarcar == true);
        if (!anyOk)
            return Conflict(new { ok = false, usarNavegador = false, message = despacho.Mensaje });

        return Ok(new
        {
            ok = true,
            usarNavegador = despacho.ComandasNavegador.Count > 0,
            impresora = despacho.Impresora,
            message = despacho.Mensaje,
            comanda = despacho.Comanda,
            comandasNavegador = despacho.ComandasNavegador
        });
    }

    [HttpPost("{id}/estado")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cambiar(string id, [FromBody] CambioEstado input, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Sucursal)) return Forbid();
        var anterior = input.Estado switch { "En proceso" => "Pendiente", "Listo para entregar" => "En proceso", _ => null };
        if (anterior is null) return BadRequest(new { message = "Transición no permitida." });
        var (userAreaId, _) = await ResolverAreaUsuarioAsync(ct);
        var areaFilter = userAreaId ?? "";

        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH cambio AS (
              UPDATE comandas
              SET estado={input.Estado},
                  responsable_uid=COALESCE(responsable_uid,{Actor}),
                  en_proceso_at=CASE WHEN {input.Estado}='En proceso' THEN COALESCE(en_proceso_at, now()) ELSE en_proceso_at END,
                  updated_at=now()
              WHERE id={id}
                AND sucursal_id={Sucursal}
                AND ({areaFilter} = '' OR COALESCE(area_preparacion_id, {AreaPreparacionConstantes.CocinaGeneralId}) = {areaFilter})
                AND estado={anterior}
              RETURNING id
            )
            INSERT INTO comanda_eventos (comanda_id,actor_uid,estado_anterior,estado_nuevo,created_at)
            SELECT id,{Actor},{anterior},{input.Estado},clock_timestamp() FROM cambio
            """, ct);
        return changed == 1 ? Ok(new { ok = true }) : Conflict(new { message = "El pedido ya cambió o no corresponde a tu área. La lista se actualizará." });
    }

    public sealed record CambioEstado(string Estado);
    public sealed record ImprimirComandaRequest(bool SoloMarcar = false, string? Impresora = null, string? Modo = null);
}
