using System.Globalization;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Web.Services;

public sealed class HistorialComandasService(ControlOperativoDbContext db)
{
    public async Task<HistorialConfig> ConfigAsync(string sucursal, CancellationToken ct) =>
        await db.Database.SqlQuery<HistorialConfig>($"""
            SELECT periodo AS "Periodo", horas AS "Horas", conservacion_dias AS "ConservacionDias"
            FROM comanda_historial_config WHERE sucursal_id={sucursal}
            """).FirstOrDefaultAsync(ct) ?? new HistorialConfig();

    public static (string Desde, string Hasta) Ventana(HistorialConfig config, DateTime utcNow)
    {
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var start = config.Periodo == "Horas" ? now.AddHours(-config.Horas)
            : DateTime.SpecifyKind(now.AddHours(-6).Date.AddHours(6), DateTimeKind.Utc);
        // El límite del día es exclusivo, al igual que el límite superior de una ventana móvil.
        var end = config.Periodo == "Horas" ? now.AddTicks(1)
            : DateTime.SpecifyKind(now.AddHours(-6).Date.AddDays(1).AddHours(6), DateTimeKind.Utc);
        return (start.ToString("O", CultureInfo.InvariantCulture), end.ToString("O", CultureInfo.InvariantCulture));
    }

    // Los eventos antiguos de venta directa usaban la hora de inicio de la transacción.
    // Solo los envíos identificados conservan una hora de envío verificable.
    public async Task<List<HistorialComandaFila>> ConsultarAsync(HistorialConsulta q, CancellationToken ct) =>
        await db.Database.SqlQuery<HistorialComandaFila>($"""
            SELECT c.id AS "Id", COALESCE(cm.numero,v.numero,0)::bigint AS "Numero",
                s.nombre AS "Sucursal", COALESCE(c.mesa_codigo,'') AS "Mesa",
                CASE WHEN c.cuenta_mesa_id IS NULL THEN 'Para llevar' ELSE 'Mesa' END AS "Modalidad",
                COALESCE(a.nombre,'Cocina general') AS "Estacion", c.estado AS "Estado",
                c.created_at AS "Generada", t.enviada AS "Enviada", t.recibida AS "Recibida",
                t.lista AS "Lista", t.entregada AS "Entregada",
                COALESCE((SELECT string_agg(i.cantidad::text || ' × ' || i.nombre ||
                    CASE WHEN i.cancelado THEN ' (cancelado)' ELSE '' END, ' · ' ORDER BY i.id)
                    FROM comanda_items i WHERE i.comanda_id=c.id),'') AS "Productos",
                COALESCE((SELECT u.username FROM comanda_traza tr LEFT JOIN usuarios u ON u.uid=tr.actor_uid
                    WHERE tr.comanda_id=c.id AND tr.tipo IN ('En proceso','Lista','Entregada','Cancelada')
                    ORDER BY tr.ocurrido_at DESC,tr.id DESC LIMIT 1),'') AS "Responsable"
            FROM comandas c JOIN sucursales s ON s.id=c.sucursal_id
            LEFT JOIN pos_ventas v ON v.id=c.venta_id
            LEFT JOIN cuentas_mesa cm ON cm.id=c.cuenta_mesa_id
            LEFT JOIN areas_preparacion a ON a.id=c.area_preparacion_id
            LEFT JOIN LATERAL (
                SELECT min(t.ocurrido_at) FILTER (WHERE t.tipo='Enviada'
                    AND (e.detalle->>'horaEnvioServidor'='true' OR e.detalle->>'envioNumero' IS NOT NULL)) AS enviada,
                    min(ocurrido_at) FILTER (WHERE tipo='Recibida') AS recibida,
                    min(ocurrido_at) FILTER (WHERE tipo='Lista') AS lista,
                    min(ocurrido_at) FILTER (WHERE tipo='Entregada') AS entregada
                FROM comanda_traza t LEFT JOIN comanda_eventos e ON e.id=t.evento_origen_id WHERE t.comanda_id=c.id
            ) t ON true
            WHERE s.empresa_id={q.Empresa}
                AND ({q.Sucursal}='' OR s.id={q.Sucursal})
                AND ({q.Area}='' OR COALESCE(c.area_preparacion_id,'cocina-general')={q.Area})
                AND ({q.Numero}='' OR COALESCE(cm.numero,v.numero,0)::text={q.Numero})
                AND ({q.Mesa}='' OR COALESCE(c.mesa_codigo,'') ILIKE '%' || {q.Mesa} || '%')
                AND ({q.Estado}='' OR c.estado={q.Estado})
                AND (NULLIF({q.Desde},'')::timestamptz IS NULL OR c.created_at >= NULLIF({q.Desde},'')::timestamptz)
                AND (NULLIF({q.Hasta},'')::timestamptz IS NULL OR c.created_at < NULLIF({q.Hasta},'')::timestamptz)
                AND ({q.Usuario}='' OR EXISTS (
                    SELECT 1 FROM comanda_traza tr JOIN usuarios u ON u.uid=tr.actor_uid
                    WHERE tr.comanda_id=c.id AND u.username ILIKE '%' || {q.Usuario} || '%'))
            ORDER BY c.created_at DESC,c.id DESC LIMIT {q.Limite} OFFSET {q.Offset}
            """).ToListAsync(ct);

    public async Task<List<HistorialEventoFila>> EventosAsync(string id, CancellationToken ct) =>
        await db.Database.SqlQuery<HistorialEventoFila>($"""
            SELECT t.tipo AS "Tipo", COALESCE(u.username,'Sin usuario registrado') AS "Usuario",
                CASE WHEN t.tipo='Enviada' AND COALESCE(e.detalle->>'horaEnvioServidor'='true'
                    OR e.detalle->>'envioNumero' IS NOT NULL,false)=false THEN NULL ELSE t.ocurrido_at END AS "Fecha"
            FROM comanda_traza t LEFT JOIN usuarios u ON u.uid=t.actor_uid
            LEFT JOIN comanda_eventos e ON e.id=t.evento_origen_id
            WHERE t.comanda_id={id} ORDER BY t.ocurrido_at,t.id
            """).ToListAsync(ct);

    public async Task<List<HistorialArea>> AreasAsync(CancellationToken ct) =>
        await db.Database.SqlQuery<HistorialArea>($"""
            SELECT id AS "Id", nombre AS "Nombre" FROM areas_preparacion ORDER BY nombre
            """).ToListAsync(ct);
}
