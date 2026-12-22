using System.Security.Claims;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Infrastructure.Security;
using ControlOperativo.Web.Controllers;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class EmpresaPertenenciaChecks
{
    public static async Task RunAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Host is not ("localhost" or "127.0.0.1")
            || cs.Database?.EndsWith("_empresa_test", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Solo una base local aislada terminada en _empresa_test.");

        await using var db = new ControlOperativoDbContext(
            new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options);
        await using var tx = await db.Database.BeginTransactionAsync();
        Check(await db.Empresas.CountAsync() == 1, "una empresa formal para todas las marcas actuales");
        Check(await db.Sucursales.AllAsync(x => x.EmpresaId == EmpresaOrganizacion.PrincipalId),
            "sucursales migradas sin dividir por la etiqueta histórica empresa");

        var branch = "qa-empresa-" + Guid.NewGuid().ToString("N");
        var uid = "qa-empresa-" + Guid.NewGuid().ToString("N");
        db.Sucursales.Add(Sucursal.Crear(branch, "PRUEBA EMPRESA", "MARCA DIFERENTE", "", null, true, 0, 0, "turnos", "{}"));
        db.Usuarios.Add(new UsuarioCuenta
        {
            Uid = uid, Username = uid, Role = "admin", SucursalId = branch,
            PasswordHash = PasswordHashService.Hash("Qa-Empresa-Only-9!")
        });
        db.Productos.Add(new Producto
        {
            Id = uid, Codigo = uid, CodigoBarras = uid, Nombre = "PRUEBA EMPRESA",
            Unidad = "UNIDAD", UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Check(await db.Productos.Where(x => x.Id == uid).Select(x => EF.Property<string>(x, "EmpresaId")).SingleAsync()
            == EmpresaOrganizacion.PrincipalId, "nuevos productos conservan propiedad empresarial");
        var account = await new AccesoLegacyPostgres(db).AutenticarAsync(uid, "Qa-Empresa-Only-9!", default);
        Check(account?.EmpresaId == EmpresaOrganizacion.PrincipalId, "autenticación resuelve empresa desde PostgreSQL");
        var principal = CuentaController.CrearPrincipal(account!);
        Check(principal.FindFirstValue("empresa_id") == EmpresaOrganizacion.PrincipalId
            && principal.FindFirstValue("sucursal_id") == branch, "sesión incluye empresa y conserva permisos por sucursal");

        await RechazarAsync("INSERT INTO empresas(id,nombre) VALUES ('otra-empresa','OTRA')", PostgresErrorCodes.CheckViolation,
            "se bloquea habilitar otra empresa antes de completar aislamiento operativo");
        await RechazarAsync("UPDATE usuarios SET empresa_id = 'otra-empresa' WHERE uid = '" + uid + "'",
            PostgresErrorCodes.ForeignKeyViolation, "backend rechaza mover un usuario a una empresa inexistente");
        foreach (var table in new[] { "sucursales", "usuarios", "productos", "producto_grupos", "categorias_productos", "recetas", "proveedores", "dashboard_preferencias" })
        {
            var query = table switch
            {
                "sucursales" => "SELECT count(*)::int AS \"Value\" FROM sucursales WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                "usuarios" => "SELECT count(*)::int AS \"Value\" FROM usuarios WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                "productos" => "SELECT count(*)::int AS \"Value\" FROM productos WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                "producto_grupos" => "SELECT count(*)::int AS \"Value\" FROM producto_grupos WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                "categorias_productos" => "SELECT count(*)::int AS \"Value\" FROM categorias_productos WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                "recetas" => "SELECT count(*)::int AS \"Value\" FROM recetas WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                "proveedores" => "SELECT count(*)::int AS \"Value\" FROM proveedores WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                "dashboard_preferencias" => "SELECT count(*)::int AS \"Value\" FROM dashboard_preferencias WHERE empresa_id <> 'empresa-principal' OR empresa_id IS NULL",
                _ => throw new InvalidOperationException("Tabla fuera de la lista permitida.")
            };
            var count = await db.Database.SqlQueryRaw<int>(query).SingleAsync();
            Check(count == 0, "sin registros sin dueño en " + table);
        }
        await tx.RollbackAsync();

        async Task RechazarAsync(string sql, string code, string message)
        {
            await tx.CreateSavepointAsync("empresa_rechazo");
            var rejected = false;
            try { await db.Database.ExecuteSqlRawAsync(sql); }
            catch (PostgresException exception) when (exception.SqlState == code) { rejected = true; }
            await tx.RollbackToSavepointAsync("empresa_rechazo");
            Check(rejected, message);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("OK EMPRESA: " + message);
    }
}
