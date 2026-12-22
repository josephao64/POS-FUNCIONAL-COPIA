using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace ControlOperativo.Domain.Entities;
[Table("entradas_caja")]
public sealed class EntradaCaja
{
    [Key,Column("id")] public string Id { get; set; }="";
    [Column("apertura_id")] public string AperturaId { get; set; }="";
    [Column("usuario_uid")] public string UsuarioUid { get; set; }="";
    [Column("monto")] public decimal Monto { get; set; }
    [Column("descripcion")] public string Descripcion { get; set; }="";
    [Column("referencia")] public string Referencia { get; set; }="";
    [Column("created_at")] public DateTime CreatedAt { get; set; }
}
