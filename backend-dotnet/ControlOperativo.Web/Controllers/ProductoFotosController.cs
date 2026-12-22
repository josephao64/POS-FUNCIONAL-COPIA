using ControlOperativo.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "superadmin,admin,viewer,inventario")]
[Route("producto-fotos")]
public sealed class ProductoFotosController(ControlOperativoDbContext db) : Controller
{
    [HttpGet("{id}")]
    public async Task<IActionResult> Ver(string id, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT contenido FROM producto_fotos WHERE producto_id = @id";
        command.Parameters.Add(new NpgsqlParameter("id", id));
        var data = await command.ExecuteScalarAsync(ct) as byte[];
        if (data is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(data, "image/webp");
    }
}
