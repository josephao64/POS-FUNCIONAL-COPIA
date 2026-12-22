using System.Security.Claims;
using System.Text.Json;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles="viewer,superadmin")]
[Route("pos/comandas")]
public sealed class PosComandasController(ControlOperativoDbContext db) : Controller
{
    private string Actor => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    private async Task<string?> SucursalActiva(CancellationToken ct)
    {
        var branch=await db.AperturasCaja.AsNoTracking().Where(a=>a.UsuarioUid==Actor && a.Estado=="Abierto")
            .OrderByDescending(a=>a.InicioAt).Select(a=>a.SucursalId).FirstOrDefaultAsync(ct);
        if (branch is null || (!User.IsInRole("superadmin") && branch!=User.FindFirstValue("sucursal_id"))) return null;
        return branch;
    }

    [HttpGet("listas")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Listas(CancellationToken ct)
    {
        var branch=await SucursalActiva(ct);
        if(branch is null) return Conflict(new { message="Abre tu turno para consultar las comandas." });
        var categoriasOcultas = await db.NombresCategoriasOcultasPosAsync(branch, ct);
        var inventarioVersion = await PosRepository.CalcularInventarioVersionAsync(db, branch, ct);
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd=db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText="""
                SELECT c.id,
                       COALESCE(v.numero, cm.numero, 0),
                       c.created_at,
                       COALESCE(NULLIF(v.cliente, ''), cm.cliente, ''),
                       COALESCE(NULLIF(v.nota, ''), cm.nota, ''),
                       COALESCE((SELECT json_agg(json_build_object('estadoCombo', CASE WHEN i.combo_ref IS NOT NULL THEN
                           (SELECT ec.estado FROM estado_preparacion_combo ec WHERE ec.combo_ref=i.combo_ref) END,
                           'nombre',i.nombre,'cantidad',i.cantidad,'receta',i.receta_snapshot,'cancelado',i.cancelado) ORDER BY i.id)::text FROM comanda_items i WHERE i.comanda_id=c.id AND NOT i.cancelado),'[]'),
                       COALESCE(c.mesa_codigo, ''),
                       COALESCE(c.mesa_nombre, ''),
                       c.numero_envio,
                       cm.numero,
                       COALESCE(c.area_preparacion_id, 'cocina-general'),
                       COALESCE(a.nombre, 'Cocina'),
                       COALESCE(cm.origen_pedido, v.origen_pedido, 'Restaurante')
                FROM comandas c
                LEFT JOIN pos_ventas v ON v.id=c.venta_id
                LEFT JOIN cuentas_mesa cm ON cm.id=c.cuenta_mesa_id
                LEFT JOIN areas_preparacion a ON a.id=COALESCE(c.area_preparacion_id, 'cocina-general')
                WHERE c.sucursal_id=@branch
                  AND c.estado='Listo para entregar'
                  AND ((v.id IS NOT NULL AND v.estado='Completada') OR (cm.id IS NOT NULL AND cm.estado IN ('Abierta', 'Pagada')))
                ORDER BY c.created_at,c.id
                """;
            var param=cmd.CreateParameter();param.ParameterName="branch";param.Value=branch;cmd.Parameters.Add(param);
            var rows=new List<object>();
            await using var reader=await cmd.ExecuteReaderAsync(ct);
            while(await reader.ReadAsync(ct)) rows.Add(new { id=reader.GetString(0),numero=reader.GetInt64(1),creado=reader.GetDateTime(2),
                cliente=reader.GetString(3),nota=reader.GetString(4),items=JsonSerializer.Deserialize<JsonElement>(reader.GetString(5)),
                mesaCodigo=reader.GetString(6),mesaNombre=reader.GetString(7),
                numeroEnvio=reader.IsDBNull(8)?(int?)null:reader.GetInt32(8),
                cuentaNumero=reader.IsDBNull(9)?(long?)null:reader.GetInt64(9),
                areaId=reader.GetString(10),
                areaNombre=reader.GetString(11),
                modalidadPedido=PedidoModalidad.Etiqueta(reader.GetString(6), reader.GetString(12)),
                claseModalidad=PedidoModalidad.Clase(reader.GetString(6), reader.GetString(12)) });
            return Json(new { ok=true,data=rows,categoriasOcultas,inventarioVersion });
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    [HttpPost("{id}/entregar"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Entregar(string id,CancellationToken ct)
    {
        var branch=await SucursalActiva(ct);
        if(branch is null) return Conflict(new { message="Abre tu turno para entregar comandas." });
        var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH cambio AS (
              UPDATE comandas c SET estado='Completado',completado_por={Actor},completado_at=now(),updated_at=now()
              WHERE c.id={id} AND c.sucursal_id={branch} AND c.estado='Listo para entregar'
                AND (
                    (c.venta_id IS NOT NULL AND EXISTS (SELECT 1 FROM pos_ventas v WHERE v.id=c.venta_id AND v.estado='Completada'))
                    OR (c.cuenta_mesa_id IS NOT NULL AND EXISTS (SELECT 1 FROM cuentas_mesa cm WHERE cm.id=c.cuenta_mesa_id AND cm.estado IN ('Abierta', 'Pagada')))
                )
                AND EXISTS (SELECT 1 FROM aperturas a WHERE a.usuario_uid={Actor} AND a.estado='Abierto' AND a.sucursal_id=c.sucursal_id)
              RETURNING c.id
            )
            INSERT INTO comanda_eventos (comanda_id,actor_uid,estado_anterior,estado_nuevo)
            SELECT id,{Actor},'Listo para entregar','Completado' FROM cambio
            """,ct);
        return changed==1 ? Ok(new { ok=true }) : Conflict(new { message="La comanda ya cambió o no está lista para entregar." });
    }
}
