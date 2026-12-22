using System.ComponentModel.DataAnnotations.Schema;

namespace ControlOperativo.Domain.Entities;

[Table("inventario_tomas")]
public sealed class TomaInventario
{
    [Column("id")] public string Id { get; set; } = Guid.NewGuid().ToString();
    [Column("sucursal_id")] public string SucursalId { get; set; } = "";
    [Column("nombre")] public string Nombre { get; set; } = "";
    [Column("estado")] public string Estado { get; set; } = "En proceso";
    [Column("creado_por")] public string CreadoPorUid { get; set; } = "";
    [Column("creado_at")] public DateTime CreadoAt { get; set; } = DateTime.UtcNow;
    [Column("finalizado_por")] public string? FinalizadoPorUid { get; set; }
    [Column("finalizado_at")] public DateTime? FinalizadoAt { get; set; }
}

[Table("inventario_toma_items")]
public sealed class TomaInventarioItem
{
    [Column("id")] public string Id { get; set; } = Guid.NewGuid().ToString();
    [Column("toma_id")] public string TomaId { get; set; } = "";
    [Column("sucursal_id")] public string SucursalId { get; set; } = "";
    [Column("producto_id")] public string ProductoId { get; set; } = "";
    [Column("nombre")] public string Nombre { get; set; } = "";
    [Column("unidad")] public string Unidad { get; set; } = "";
    [Column("categoria")] public string Categoria { get; set; } = "";
    [Column("activo")] public bool Activo { get; set; } = true;
    [Column("estado")] public string Estado { get; set; } = "Pendiente";
    [Column("referencia", TypeName = "numeric(14,3)")] public decimal? Referencia { get; set; }
    [Column("version_stock")] public string? VersionStock { get; set; }
    [Column("revision")] public int Revision { get; set; }
    [Column("contado", TypeName = "numeric(14,3)")] public decimal? Contado { get; set; }
    [Column("diferencia", TypeName = "numeric(14,3)")] public decimal? Diferencia { get; set; }
    [Column("comentario")] public string Comentario { get; set; } = "";
    [Column("contado_por")] public string? ContadoPorUid { get; set; }
    [Column("contado_at")] public DateTime? ContadoAt { get; set; }
    [Column("antes", TypeName = "numeric(14,3)")] public decimal? Antes { get; set; }
    [Column("despues", TypeName = "numeric(14,3)")] public decimal? Despues { get; set; }
}
