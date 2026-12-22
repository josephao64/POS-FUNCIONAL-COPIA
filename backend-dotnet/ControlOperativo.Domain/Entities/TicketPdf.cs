namespace ControlOperativo.Domain.Entities;

public sealed class TicketPdf
{
    public string VentaId { get; set; } = "";
    public DateTime SiguienteIntento { get; set; }
    public byte[]? Pdf { get; set; }
}
