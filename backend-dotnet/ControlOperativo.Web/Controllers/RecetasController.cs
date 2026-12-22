using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using ControlOperativo.Web.Models;
using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Web.Controllers;

[Authorize(Roles = "admin,superadmin,encargado,produccion")]
[Route("productos/recetas")]
public sealed class RecetasController(GestionarRecetas recetas, GestionarProductos productos,
    IComplementosRepository complementos, ControlOperativoDbContext db) : Controller
{
    [Authorize(Roles = "admin,superadmin")]
    [HttpGet("")]
    public async Task<IActionResult> Index(string? sucursalId, string? editar, string? seccion, string? productoId, bool crear, string? visibilidad = null, string? recetaId = null, CancellationToken ct = default)
    {
        var (ok, err, branch, branches) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;
        if (seccion == "produccion" && editar is null && !crear)
            return RedirectToAction(nameof(Produccion), new { sucursalId = branch, recetaId, nueva = !string.IsNullOrWhiteSpace(recetaId) });

        var activeSection = seccion is "subrecetas" or "asignar" ? seccion : "recetas";
        var form = new GuardarRecetaViewModel
        {
            EsSubreceta = activeSection == "subrecetas",
            ModoConsumo = activeSection == "subrecetas" ? "produccion" : "venta",
            Activa = true,
            ProductoId = string.IsNullOrWhiteSpace(productoId) ? null : productoId.Trim()
        };
        var allRecipes = await recetas.ListarAsync(ct);

        if (editar != null)
        {
            var existing = await recetas.ObtenerAsync(editar, ct);
            if (existing == null) return NotFound();
            activeSection = existing.EsSubreceta ? "subrecetas" : "recetas";
            form = new GuardarRecetaViewModel
            {
                Id = existing.Id,
                ProductoId = string.IsNullOrWhiteSpace(existing.ProductoId) ? null : existing.ProductoId,
                CodigoReceta = existing.Codigo,
                NombreReceta = string.IsNullOrWhiteSpace(existing.Nombre) ? existing.Producto : existing.Nombre,
                NombreSubreceta = string.IsNullOrWhiteSpace(existing.Nombre) ? existing.Producto : existing.Nombre,
                UnidadSubreceta = existing.Unidad,
                EsSubreceta = existing.EsSubreceta,
                ModoConsumo = existing.EsSubreceta ? "produccion" : existing.ModoConsumo,
                Activa = existing.Activa,
                Rendimiento = existing.Rendimiento,
                Preparacion = existing.Preparacion,
                Ingredientes = existing.Ingredientes.Where(x => x.ModalidadConsumo != RecetaReglas.ModalidadSubrecetaMomento)
                    .Select(x => new IngredienteRecetaFormModel { ProductoId = x.ProductoId, Cantidad = x.Cantidad, EsOpcional = x.EsOpcional, ModalidadConsumo = RecetaReglas.ModalidadInsumo, DestinoCombo = x.DestinoCombo }).ToList(),
                Subrecetas = existing.Ingredientes.Where(x => x.ModalidadConsumo == RecetaReglas.ModalidadSubrecetaMomento)
                    .Select(x => new IngredienteRecetaFormModel { ProductoId = x.ProductoId, Cantidad = x.Cantidad, EsOpcional = x.EsOpcional, ModalidadConsumo = RecetaReglas.ModalidadSubrecetaMomento }).ToList()
            };
        }
        else if (crear && !form.EsSubreceta && !string.IsNullOrWhiteSpace(form.ProductoId))
        {
            var prod = await productos.ObtenerAsync(form.ProductoId, "all", ct);
            if (prod is not null) form.NombreReceta = prod.Nombre;
        }

        return await Catalogo(branch, branches, activeSection, visibilidad, form, crear || editar != null, ct, cargarComplementos: true, allRecipesPrefetched: allRecipes);
    }

    [Authorize(Roles = "admin,superadmin")]
    [HttpPost("guardar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Guardar(GuardarRecetaViewModel form, string? sucursalId, string? visibilidad = null, CancellationToken ct = default)
    {
        var (ok, err, branch, branches) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;
        var kind = form.EsSubreceta ? "subrecetas" : "recetas";
        var visNorm = VisibilidadSucursalReglas.ResolverFiltro(visibilidad, branch);
        form.Ingredientes ??= [];
        form.Subrecetas ??= [];
        if (form.ProductoOpcionesId is not null || form.ComplementosIds.Length > 0)
        {
            if (!User.IsInRole("superadmin")) return Forbid();
            if (form.EsSubreceta || string.IsNullOrWhiteSpace(form.ProductoId) || form.ProductoOpcionesId != form.ProductoId)
                ModelState.AddModelError("", "Asigna y guarda el producto antes de configurar sus opciones en caja.");
            if (!form.Activa && form.ComplementosIds.Length > 0)
                ModelState.AddModelError("", "Activa la receta base antes de guardar sus opciones en caja.");
        }

        var nombre = form.EsSubreceta
            ? (form.NombreSubreceta ?? form.NombreReceta ?? "").Trim()
            : (form.NombreReceta ?? "").Trim();

        if (!form.EsSubreceta && string.IsNullOrWhiteSpace(nombre) && string.IsNullOrWhiteSpace(form.CodigoReceta) && string.IsNullOrWhiteSpace(form.ProductoId))
            ModelState.AddModelError(nameof(form.NombreReceta), "Escribe un nombre o un código para la receta (o selecciona un producto).");
        if (form.EsSubreceta && (string.IsNullOrWhiteSpace(nombre) || (form.Id == null && string.IsNullOrWhiteSpace(form.UnidadSubreceta))))
            ModelState.AddModelError("", "Escribe el nombre y la unidad de la receta de insumo.");
        if (form.EsSubreceta && form.Id == null && !string.IsNullOrWhiteSpace(form.ProductoId))
            ModelState.AddModelError("", "Crea la receta de insumo con un nombre nuevo.");
        if (form.Ingredientes.Any(i => string.IsNullOrWhiteSpace(i.ProductoId)) || form.Subrecetas.Any(i => string.IsNullOrWhiteSpace(i.ProductoId)))
            ModelState.AddModelError("", "Selecciona un componente en cada fila o quita las filas vacías.");
        if (form.EsSubreceta && form.Subrecetas.Count > 0)
            ModelState.AddModelError("", "Una receta de insumo (subreceta) solo puede componerse de ingredientes base.");

        if (ModelState.IsValid)
        {
            var modoConsumo = form.EsSubreceta
                ? "produccion"
                : (string.Equals(form.ModoConsumo, "produccion", StringComparison.OrdinalIgnoreCase) ? "produccion" : "venta");
            var input = new GuardarReceta(
                form.ProductoId ?? "",
                form.Rendimiento,
                modoConsumo,
                form.Activa,
                [],
                form.Ingredientes.Select(i => new IngredienteRecetaEntrada(i.ProductoId, i.Cantidad, !form.EsSubreceta && i.EsOpcional, RecetaReglas.ModalidadInsumo, i.DestinoCombo))
                    .Concat(form.Subrecetas.Select(i => new IngredienteRecetaEntrada(i.ProductoId, i.Cantidad, !form.EsSubreceta && i.EsOpcional, RecetaReglas.ModalidadSubrecetaMomento)))
                    .ToArray(),
                form.Preparacion ?? "",
                form.EsSubreceta,
                form.EsSubreceta ? nombre : null,
                form.UnidadSubreceta,
                DesdeCatalogoRecetas: true,
                RecetaId: form.Id,
                NombreReceta: nombre,
                CodigoReceta: form.CodigoReceta);
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var opciones = form.ProductoOpcionesId is not null && form.ProductoOpcionesId == form.ProductoId
                    ? form.ComplementosIds
                    : (await complementos.ObtenerAsync(input.ProductoId, ct))?.Opciones.Where(x => x.Vinculado).Select(x => x.Id).ToArray() ?? [];
                if (input.Ingredientes.Any(i => opciones.Contains(i.ProductoId)))
                    throw new InvalidOperationException("El snack que se elige en caja no puede estar también en los ingredientes fijos de la receta.");
                await recetas.GuardarAsync(input, Uid(), Username(), Role(), Ip(), ct);
                if (form.ProductoOpcionesId is not null &&
                    !await complementos.GuardarAsync(input.ProductoId, opciones, Uid(), Username(), Ip(), ct))
                    throw new InvalidOperationException("El producto asignado no está disponible para configurar opciones.");
                await tx.CommitAsync(ct);
                TempData["Success"] = form.EsSubreceta
                    ? "Receta de insumo (subreceta) guardada correctamente."
                    : (string.IsNullOrWhiteSpace(form.ProductoId)
                        ? "Receta guardada. Ya puedes asignarla a uno o varios productos."
                        : "Receta guardada y asignada al producto.");
                return RedirectToAction(nameof(Index), new { sucursalId = branch, seccion = kind, visibilidad = VisibilidadParaRuta(visNorm, branch) });
            }
            catch (InvalidOperationException ex) { ModelState.AddModelError("", ex.Message); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            { ModelState.AddModelError("", "El código, nombre o producto asignado ya pertenece a otra receta."); }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
            { ModelState.AddModelError("", "El catálogo cambió mientras guardabas. Revisa el formulario e inténtalo de nuevo."); }
        }
        return await Catalogo(branch, branches, kind, visNorm, form, true, ct);
    }

    [Authorize(Roles = "admin,superadmin")]
    [HttpPost("asignar")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Asignar(AsignarRecetaProductoFormModel form, string? sucursalId, string? visibilidad = null, CancellationToken ct = default)
    {
        var (ok, err, branch, _) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return err!;
        var seccion = form.Seccion is "subrecetas" or "asignar" ? form.Seccion : "recetas";
        var visNorm = VisibilidadSucursalReglas.ResolverFiltro(form.Visibilidad ?? visibilidad, branch);
        var wantsJson = Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
        try
        {
            var id = await recetas.AsignarProductoAsync(form.RecetaId, form.ProductoId, form.DuplicarSiAsignada, Uid(), Username(), Role(), Ip(), ct, form.RecetaAnteriorId);
            var msg = string.IsNullOrWhiteSpace(form.ProductoId)
                ? "Receta desasignada del producto."
                : (form.DuplicarSiAsignada ? "Receta duplicada y asignada al producto." : "Receta asignada al producto correctamente.");
            if (wantsJson) return Ok(new { ok = true, id, message = msg });
            TempData["Success"] = msg;
        }
        catch (InvalidOperationException ex)
        {
            if (wantsJson) return BadRequest(new { ok = false, message = ex.Message });
            TempData["Error"] = ex.Message;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            const string msg = "Ese producto ya tiene otra receta asignada.";
            if (wantsJson) return Conflict(new { ok = false, message = msg });
            TempData["Error"] = msg;
        }
        return RedirectToAction(nameof(Index), new { sucursalId = branch, seccion, visibilidad = VisibilidadParaRuta(visNorm, branch) });
    }

    private static string? VisibilidadParaRuta(string visibilidad, string branch) =>
        visibilidad == VisibilidadSucursalReglas.ResolverFiltro(null, branch) ? null : visibilidad;

    [Authorize(Roles = "admin,superadmin")]
    [HttpPost("producto-rapido")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearProductoRapido(ProductoRapidoRecetaFormModel form, CancellationToken ct)
    {
        var nombre = (form.Nombre ?? "").Trim();
        var unidad = (form.Unidad ?? "Unidad").Trim();
        var tipo = form.Tipo == "Insumo" ? "Insumo" : "NoTransformado";
        var unidadesPermitidas = new[] { "Unidad", "Libra", "Kilogramo", "Litro", "Galón", "Caja", "Paquete", "Docena", "Otro", "Por confirmar", "oz", "ml", "g", "cucharada", "bolsa", "bolsa 15 g", "bolsas 15 g", "porción", "pizca" };

        if (nombre.Length == 0 || nombre.Length > 160)
            return BadRequest(new { message = "Escribe un nombre de hasta 160 caracteres." });
        var unidadNormalizada = unidadesPermitidas.FirstOrDefault(x => string.Equals(x, unidad, StringComparison.OrdinalIgnoreCase));
        if (unidadNormalizada is null)
            return BadRequest(new { message = "Selecciona una unidad válida." });

        try
        {
            var producto = new ProductoDatos(nombre, unidadNormalizada, "", "", "", 0, 0, 0, false, true, tipo, null);
            var id = await productos.CrearAsync(producto, Uid(), Username(), Role(), User.FindFirst("sucursal_id")?.Value, Ip(), ct);
            return Ok(new { id, nombre = nombre.ToUpperInvariant(), unidad = unidadNormalizada.ToUpperInvariant(), tipo });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Conflict(new { message = "Ya existe un producto o insumo con ese nombre o código." }); }
    }

    [HttpPost("produccion/preparar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> PrepararLote(NuevaOrdenFormModel form, string sucursalId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sucursalId) || sucursalId == "all")
        {
            TempData["Error"] = "Selecciona una sucursal concreta antes de preparar un lote.";
            return RedirectToAction(nameof(Produccion), new { sucursalId, recetaId = form.RecetaId, nueva = true });
        }
        var (ok, error, _, _) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return error!;
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Selecciona una receta y una cantidad válida para preparar el lote.";
            return RedirectToAction(nameof(Produccion), new { sucursalId, recetaId = form.RecetaId, nueva = true });
        }
        try
        {
            var done = await recetas.PrepararLoteAsync(
                new NuevaOrdenProduccion(sucursalId, form.RecetaId, form.Cantidad, form.Observacion ?? ""),
                Uid(), Username(), Role(), Ip(), ct);
            TempData["Success"] = $"Preparación registrada: +{done.CantidadProducida:0.###} de {done.Producto}. Se descontaron sus insumos y se actualizó la disponibilidad en caja.";
            return RedirectToAction(nameof(Produccion), new { sucursalId, orden = done.Id });
        }
        catch (InvalidOperationException e) { TempData["Error"] = e.Message; }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected)
        { TempData["Error"] = "El inventario cambió mientras se registraba la preparación. Vuelve a intentarlo."; }
        return RedirectToAction(nameof(Produccion), new { sucursalId, recetaId = form.RecetaId, nueva = true });
    }

    [HttpGet("/inventario/produccion")]
    public async Task<IActionResult> Produccion(string? sucursalId, string? orden, bool nueva, CancellationToken ct, string? recetaId = null)
    {
        var (ok, error, branch, branches) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return error!;
        return await MostrarProduccion(branch, branches, orden, nueva, ct, recetaInicial: recetaId);
    }

    [HttpPost("produccion/nueva"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearOrden(NuevaOrdenFormModel form, string sucursalId, CancellationToken ct)
    {
        var (ok, error, branch, branches) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return error!;
        if (branch == "all") return BadRequest("Selecciona una sucursal para planificar.");
        if (form.OperacionId == Guid.Empty) ModelState.AddModelError("", "Vuelve a abrir Nueva orden e intenta nuevamente.");
        if (ModelState.IsValid)
        {
            try
            {
                await recetas.CrearOrdenAsync(new NuevaOrdenProduccion(branch, form.RecetaId, form.Cantidad,
                    form.Observacion ?? "", form.OperacionId), Uid(), Username(), Role(), Ip(), ct);
                TempData["Success"] = "Orden de producción creada.";
                return RedirectToAction(nameof(Produccion), new { sucursalId = branch, orden = form.OperacionId });
            }
            catch (InvalidOperationException e) { ModelState.AddModelError("", e.Message); }
        }
        return await MostrarProduccion(branch, branches, null, true, ct, nuevaForm: form);
    }

    [HttpPost("produccion/{id}/completar"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Completar(string id, CompletarOrdenFormModel form, string sucursalId, string? visibilidad = null, CancellationToken ct = default)
    {
        var (ok, error, branch, branches) = await ResolveBranchScopeAsync(sucursalId, ct);
        if (!ok) return error!;
        if (branch == "all") return BadRequest("Selecciona una sucursal para completar la orden.");
        if (ModelState.IsValid)
        {
            try
            {
                await recetas.CompletarOrdenAsync(id, branch, new CierreProduccion(form.CantidadProducida, form.Observacion ?? "",
                    form.Consumos.Select(x => new ConsumoProduccion(x.ProductoId, x.Cantidad)).ToArray(), form.Merma,
                    form.UnidadMerma ?? "", form.MotivoMerma ?? "", form.FechaVencimiento), Uid(), Username(), Role(), Ip(), ct);
                TempData["Success"] = "Producción completada. Se actualizaron las existencias y el kardex.";
                return RedirectToAction(nameof(Produccion), new { sucursalId = branch, orden = id });
            }
            catch (InvalidOperationException e) { ModelState.AddModelError("", e.Message); }
            catch (Exception e) when (e is Npgsql.PostgresException { SqlState: "40001" or "40P01" }
                or Microsoft.EntityFrameworkCore.DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: "40001" or "40P01" } })
            { ModelState.AddModelError("", "Otra operación cambió las existencias. Revisa los datos y vuelve a intentar."); }
        }
        return await MostrarProduccion(branch, branches, id, false, ct, cierreForm: form);
    }

    private async Task<IActionResult> MostrarProduccion(string branch, IReadOnlyList<SucursalOpcion> branches,
        string? orden, bool nueva, CancellationToken ct, NuevaOrdenFormModel? nuevaForm = null,
        CompletarOrdenFormModel? cierreForm = null, string? recetaInicial = null)
    {
        var ordenes = await recetas.ListarOrdenesAsync(branch, ct);
        var seleccionada = ordenes.FirstOrDefault(x => x.Id == orden);
        if (orden is not null && seleccionada is null) return NotFound();
        RecetaItem[] catalogo = [];
        if (nueva && branch != "all")
        {
            var preparables = (await recetas.ListarAsync(ct)).Where(x => x.Activa &&
                (x.EsSubreceta || x.ModoConsumo == "produccion") && x.ProductoId.Length > 0 && x.Ingredientes.Count > 0).ToArray();
            var productosIds = preparables.Select(x => x.ProductoId).Distinct().ToArray();
            var activos = await db.Productos.AsNoTracking().Where(x => x.Activo && productosIds.Contains(x.Id))
                .Select(x => x.Id).ToListAsync(ct);
            var activosIds = activos.ToHashSet(StringComparer.Ordinal);
            catalogo = preparables.Where(x => activosIds.Contains(x.ProductoId)).OrderBy(x => x.Producto).ToArray();
        }

        if (nuevaForm is null)
        {
            var receta = catalogo.FirstOrDefault(x => x.Id == recetaInicial);
            nuevaForm = new NuevaOrdenFormModel
            {
                OperacionId = Guid.NewGuid(),
                RecetaId = receta?.Id ?? (branch == "all" ? recetaInicial ?? "" : ""),
                Cantidad = receta?.Rendimiento ?? 0
            };
            if (nueva && branch != "all" && !string.IsNullOrWhiteSpace(recetaInicial) && receta is null)
                ModelState.AddModelError("", "La receta seleccionada no está disponible para producción. Elige otra receta activa.");
        }
        var cierre = cierreForm ?? new CompletarOrdenFormModel
        {
            CantidadProducida = seleccionada?.CantidadPlaneada ?? 0,
            Consumos = seleccionada?.Detalle?.Ingredientes.Select(x => new ConsumoProduccionFormModel
            { ProductoId = x.ProductoId, Cantidad = x.CantidadSugerida }).ToList() ?? []
        };
        var existencias = new Dictionary<string, decimal>();
        if (branch != "all" && seleccionada is { Estado: "Pendiente", Detalle: { } detalle })
        {
            var ingredientesIds = detalle.Ingredientes.Select(x => x.ProductoId).ToArray();
            existencias = await db.ExistenciasInventario.AsNoTracking()
                .Where(x => x.SucursalId == branch && ingredientesIds.Contains(x.ProductoId))
                .ToDictionaryAsync(x => x.ProductoId, x => x.Cantidad, ct);
        }

        return View(nameof(Produccion), new ProduccionViewModel(branch, branches, ordenes, catalogo,
            nuevaForm, cierre, orden, nueva, existencias));
    }


    private string Uid() => User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "";
    private string Username() => User.Identity?.Name ?? "";
    private string Role() => User.FindFirst(ClaimTypes.Role)?.Value ?? "";
    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();

    private async Task<(bool ok, IActionResult? error, string branch, IReadOnlyList<SucursalOpcion> branches)> ResolveBranchScopeAsync(
        string? sucursalId, CancellationToken ct)
    {
        var isSuper = User.IsInRole("superadmin");
        var branches = await productos.SucursalesAsync(ct);
        if (!isSuper)
        {
            var ownBranch = User.FindFirst("sucursal_id")?.Value;
            if (string.IsNullOrWhiteSpace(ownBranch)) return (false, Forbid(), "", branches);
            if (!string.IsNullOrWhiteSpace(sucursalId) && sucursalId.Trim() != ownBranch)
                return (false, Forbid(), "", branches);
            return (true, null, ownBranch, branches.Where(x => x.Id == ownBranch).ToArray());
        }

        var requested = (sucursalId ?? "").Trim();
        if (!string.IsNullOrEmpty(requested) && requested != "all" && branches.All(x => x.Id != requested))
            return (false, NotFound(), "", branches);

        var branch = string.IsNullOrEmpty(requested) || requested == "all" ? "all" : requested;
        return (true, null, branch, branches);
    }

    private async Task<IActionResult> Catalogo(
        string branch,
        IReadOnlyList<SucursalOpcion> branches,
        string seccion,
        string? visibilidad,
        GuardarRecetaViewModel form,
        bool mostrarEditor,
        CancellationToken ct,
        bool cargarComplementos = false,
        IReadOnlyList<RecetaItem>? allRecipesPrefetched = null)
    {
        var allRecetas = allRecipesPrefetched ?? await recetas.ListarAsync(ct);
        var rawProductos = await productos.ListarAsync(branch, "", true, ct);
        var visibilidadNorm = VisibilidadSucursalReglas.ResolverFiltro(visibilidad, branch);
        var esSucursalConcreta = VisibilidadSucursalReglas.EsSucursalConcreta(branch);

        VisibilidadSucursalContexto? visCtx = esSucursalConcreta
            ? await productos.ObtenerVisibilidadSucursalAsync(branch, ct)
            : null;

        IReadOnlyList<ProductoResumen> todosProductos;
        IReadOnlySet<string> recetasHabilitadasIds;
        IReadOnlySet<string> productosVentaHabilitadosIds;

        if (visCtx is not null)
        {
            todosProductos = rawProductos.Select(p =>
            {
                var hasMenu = visCtx.MenuPorProducto.TryGetValue(p.Id, out var m);
                var effectiveCat = hasMenu && !string.IsNullOrWhiteSpace(m!.Categoria) ? m.Categoria : p.Categoria;
                var effectivePrice = hasMenu && m!.PrecioVenta.HasValue ? m.PrecioVenta.Value : p.PrecioVenta;
                var effectiveVendible = p.Activo && p.Tipo != "Insumo" && (hasMenu ? m!.Vendible : p.Vendible);
                var effectiveDisp = !hasMenu || m!.Disponible;
                return p with
                {
                    Categoria = effectiveCat,
                    PrecioVenta = effectivePrice,
                    PrecioDeSucursal = hasMenu && m!.PrecioVenta.HasValue,
                    Vendible = effectiveVendible,
                    DisponibleMenu = effectiveDisp,
                    VisibleEnSucursal = visCtx.ProductosHabilitados.Contains(p.Id),
                    CategoriaOcultaPos = visCtx.ProductosCategoriaOculta.Contains(p.Id)
                };
            }).ToArray();
            recetasHabilitadasIds = visCtx.RecetasHabilitadas;
            productosVentaHabilitadosIds = visCtx.ProductosVentaHabilitados;
        }
        else
        {
            var calc = VisibilidadSucursalReglas.CalcularDisponibilidadSucursal(
                rawProductos.Select(p => new VisibilidadSucursalReglas.ProductoVisibilidadEntrada(
                    p.Id, p.Tipo, p.Activo, p.Vendible, p.Categoria, false, false, true, "", p.Existencia)),
                allRecetas.Select(r => new VisibilidadSucursalReglas.RecetaVisibilidadEntrada(
                    r.Id, r.ProductoId, r.EsSubreceta, r.Activa, r.Ingredientes.Select(i => i.ProductoId).ToArray())),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            todosProductos = rawProductos.Select(p => p with { VisibleEnSucursal = calc.ProductosHabilitados.Contains(p.Id) }).ToArray();
            recetasHabilitadasIds = calc.RecetasHabilitadas;
            productosVentaHabilitadosIds = calc.ProductosVentaHabilitados;
        }

        IReadOnlyList<RecetaItem> recetasFiltradas = visibilidadNorm switch
        {
            VisibilidadSucursalReglas.Habilitados => allRecetas.Where(r => recetasHabilitadasIds.Contains(r.Id)).ToArray(),
            VisibilidadSucursalReglas.Ocultos => allRecetas.Where(r => !recetasHabilitadasIds.Contains(r.Id)).ToArray(),
            _ => allRecetas
        };

        IReadOnlyList<ProductoResumen> productosFiltrados = visibilidadNorm switch
        {
            VisibilidadSucursalReglas.Habilitados => todosProductos.Where(p => p.Tipo == "Insumo" ? p.VisibleEnSucursal : productosVentaHabilitadosIds.Contains(p.Id)).ToArray(),
            VisibilidadSucursalReglas.Ocultos => todosProductos.Where(p => p.Tipo == "Insumo" ? !p.VisibleEnSucursal : !productosVentaHabilitadosIds.Contains(p.Id)).ToArray(),
            _ => todosProductos
        };

        var totalRecetasOcultas = allRecetas.Count(r => !recetasHabilitadasIds.Contains(r.Id));
        var totalProductosVentaOcultos = todosProductos.Count(p => p.Tipo != "Insumo" && !productosVentaHabilitadosIds.Contains(p.Id));

        IReadOnlyList<ComplementoCatalogo> opciones = [];
        if (mostrarEditor && !form.EsSubreceta && User.IsInRole("superadmin") && form.ProductoId is { } id)
        {
            opciones = (await complementos.ObtenerAsync(id, ct))?.Opciones ?? [];
            if (cargarComplementos) form.ComplementosIds = opciones.Where(x => x.Vinculado).Select(x => x.Id).ToArray();
        }

        var branchName = esSucursalConcreta
            ? (branches.FirstOrDefault(x => x.Id == branch)?.Nombre ?? branch)
            : "Todas las sucursales";

        return View("Index", new RecetasIndexViewModel
        {
            Recetas = recetasFiltradas,
            TodasRecetas = allRecetas,
            Productos = productosFiltrados,
            AreasCombo = mostrarEditor && !form.EsSubreceta
                ? await db.AreasPreparacion.AsNoTracking().Where(a => a.Activa).OrderBy(a => a.Nombre).ToDictionaryAsync(a => a.Id, a => a.Nombre, ct)
                : new(),
            TodosProductos = todosProductos,
            Sucursales = branches,
            SucursalId = branch,
            SucursalNombre = branchName,
            Visibilidad = visibilidadNorm,
            EsSuperadmin = User.IsInRole("superadmin"),
            RecetasHabilitadasIds = recetasHabilitadasIds,
            ProductosVentaHabilitadosIds = productosVentaHabilitadosIds,
            TotalRecetasOcultas = totalRecetasOcultas,
            TotalProductosVentaOcultos = totalProductosVentaOcultos,
            Complementos = opciones,
            Form = form,
            Seccion = seccion,
            MostrarEditor = mostrarEditor
        });
    }
}
