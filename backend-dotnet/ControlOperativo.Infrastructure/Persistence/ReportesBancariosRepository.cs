using ControlOperativo.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class ReportesRepository
{
    public async Task<IReadOnlyList<CuentaReporteOpcion>> CuentasBancariasAsync(string sucursalId, CancellationToken ct)
        => await db.CuentasBancarias.AsNoTracking()
            .Where(c => sucursalId == "all" || db.CuentasBancariasSucursales.Any(s => s.CuentaId == c.Id && s.SucursalId == sucursalId))
            .OrderBy(c => c.Banco).ThenBy(c => c.Numero)
            .Select(c => new CuentaReporteOpcion(c.Id, c.Banco, c.Nombre == "" ? c.Titular : c.Nombre, c.Numero, c.Activa))
            .ToListAsync(ct);

    public async Task<ReporteBancos> BancosAsync(FiltroReporteBancos filtro, CancellationToken ct)
    {
        var global = filtro.SucursalId == "all";
        // La ventana se calcula ANTES de filtrar periodo, naturaleza o sucursal.
        // SqlQuery parametriza los valores; no se concatenan entradas del usuario.
        var rows = await db.Database.SqlQuery<MovimientoBancoReporte>($"""
            WITH libro AS (
                SELECT mv.*, b.banco, b.numero,
                    COALESCE(NULLIF(b.nombre, ''), b.titular) AS cuenta_nombre,
                    s.nombre AS sucursal_nombre,
                    CASE
                        WHEN mv.origen = 'transferencia' THEN 'Transferencias entre cuentas'
                        WHEN mv.origen IN ('deposito', 'liquidacion') OR mv.tipo = 'deposito_cierre' THEN 'Efectivo liquidado o depositado'
                        WHEN mv.origen = 'cierre_bancario' THEN 'Ajustes de conciliación'
                        ELSE 'Otros créditos por conciliar'
                    END AS categoria_credito,
                    CASE WHEN mv.estado = 'Registrado' THEN b.saldo_inicial +
                        SUM(CASE WHEN mv.estado <> 'Registrado' THEN 0
                            WHEN mv.naturaleza = 'entrada' THEN mv.monto ELSE -mv.monto END)
                        OVER (PARTITION BY mv.cuenta_id ORDER BY mv.fecha, mv.created_at, mv.id)
                    END AS saldo
                FROM movimientos_bancarios mv
                JOIN cuentas_bancarias b ON b.id = mv.cuenta_id
                LEFT JOIN sucursales s ON s.id = mv.sucursal_id
            )
            SELECT m.id AS "Id", m.fecha AS "Fecha", m.cuenta_id AS "CuentaId",
                m.banco || ' · ' || m.numero || CASE WHEN m.cuenta_nombre = '' THEN '' ELSE ' · ' || m.cuenta_nombre END AS "Cuenta",
                m.sucursal_nombre AS "Sucursal", m.naturaleza AS "Naturaleza", m.tipo AS "Tipo",
                m.descripcion AS "Descripcion", m.referencia AS "Referencia", m.origen AS "Origen",
                m.estado AS "Estado", m.monto AS "Monto", m.saldo AS "Saldo",
                m.categoria_credito AS "CategoriaCredito",
                SUM(CASE WHEN m.estado = 'Registrado' AND m.naturaleza = 'entrada' THEN 1 ELSE 0 END)
                    OVER (PARTITION BY m.categoria_credito)::integer AS "CantidadCategoriaCredito",
                SUM(CASE WHEN m.estado = 'Registrado' AND m.naturaleza = 'entrada' THEN m.monto ELSE 0 END)
                    OVER (PARTITION BY m.categoria_credito) AS "TotalCategoriaCredito"
            FROM libro m
            WHERE m.fecha BETWEEN {filtro.Desde} AND {filtro.Hasta}
                AND ({global} OR (m.sucursal_id = {filtro.SucursalId} AND EXISTS (
                    SELECT 1 FROM cuenta_bancaria_sucursales cs
                    WHERE cs.cuenta_id = m.cuenta_id AND cs.sucursal_id = {filtro.SucursalId})))
                AND ({filtro.Banco == null} OR lower(m.banco) = lower({filtro.Banco}))
                AND ({filtro.CuentaId == null} OR m.cuenta_id = {filtro.CuentaId})
                AND ({filtro.Naturaleza == null} OR m.naturaleza = {filtro.Naturaleza})
                AND ({filtro.IncluirAnulados} OR m.estado = 'Registrado')
            ORDER BY m.fecha DESC, m.created_at DESC, m.id DESC
            """).ToListAsync(ct);
        return new(rows);
    }
}
