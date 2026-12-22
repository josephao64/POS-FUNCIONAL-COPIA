using System.Data;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class RecetasRepository(ControlOperativoDbContext db) : IRecetasRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private sealed record PendingIngredient(string ProductoId, string Nombre, decimal Cantidad, decimal CostoUnitario = 0m, string Unidad = "");
    private sealed record RecipeSnapshot(int Version, decimal Rendimiento, IReadOnlyList<PendingIngredient> Ingredientes);

    public async Task<IReadOnlyList<RecetaItem>> ListarAsync(CancellationToken ct)
    {
        var recipes = await (from r in db.Recetas.AsNoTracking()
                             join p in db.Productos.AsNoTracking() on r.ProductoId equals p.Id into prodJoin
                             from p in prodJoin.DefaultIfEmpty()
                             select new { Recipe = r, Product = p })
            .ToListAsync(ct);

        var recipeIds = recipes.Select(x => x.Recipe.Id).ToArray();
        var ingredients = recipeIds.Length == 0
            ? []
            : await db.RecetaIngredientes.AsNoTracking()
                .Where(x => recipeIds.Contains(x.RecetaId))
                .Join(db.Productos.AsNoTracking(), i => i.ProductoId, p => p.Id, (i, p) => new { Ingredient = i, Product = p })
                .ToListAsync(ct);

        return recipes
            .Select(x =>
            {
                var productName = x.Product?.Nombre ?? "";
                var recipeName = string.IsNullOrWhiteSpace(x.Recipe.Nombre) ? productName : x.Recipe.Nombre;
                var unit = x.Product?.Unidad ?? "UNIDAD";
                return new RecetaItem(
                    x.Recipe.Id,
                    x.Recipe.ProductoId ?? "",
                    productName,
                    unit,
                    x.Recipe.Rendimiento,
                    x.Recipe.ModoConsumo,
                    x.Recipe.Activa,
                    x.Recipe.Version,
                    ParsePending(x.Recipe.PendientesJson),
                    ingredients
                        .Where(i => i.Ingredient.RecetaId == x.Recipe.Id)
                        .OrderBy(i => i.Product.Nombre)
                        .Select(i => new IngredienteRecetaItem(i.Product.Id, i.Product.Nombre, i.Product.Unidad, i.Ingredient.Cantidad, i.Ingredient.EsOpcional, i.Ingredient.ModalidadConsumo, i.Ingredient.DestinoCombo))
                        .ToArray(),
                    x.Recipe.Preparacion,
                    x.Recipe.EsSubreceta,
                    x.Recipe.Codigo,
                    recipeName);
            })
            .OrderBy(x => string.IsNullOrWhiteSpace(x.Nombre) ? x.Producto : x.Nombre)
            .ThenBy(x => x.Codigo)
            .ToArray();
    }

    public async Task<RecetaItem?> ObtenerAsync(string id, CancellationToken ct) =>
        (await ListarAsync(ct)).FirstOrDefault(x => x.Id == id);

    public async Task GuardarAsync(GuardarReceta input, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct)
    {
        var pending = input.Pendientes.Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
        var createSubrecipe = input.EsSubreceta && string.IsNullOrWhiteSpace(input.ProductoId);
        var allowUnassignedProduct = !input.EsSubreceta && input.DesdeCatalogoRecetas && string.IsNullOrWhiteSpace(input.ProductoId);

        var rawName = input.EsSubreceta
            ? (input.NombreSubreceta ?? input.NombreReceta ?? "").Trim()
            : (input.NombreReceta ?? "").Trim();
        var rawCode = (input.CodigoReceta ?? "").Trim().ToUpperInvariant();
        if (rawCode.Length > 40)
            throw new InvalidOperationException("El código de la receta admite hasta 40 caracteres.");

        if (createSubrecipe && (string.IsNullOrWhiteSpace(rawName) || rawName.Length > 160
            || string.IsNullOrWhiteSpace(input.UnidadSubreceta) || input.UnidadSubreceta.Trim().Length > 40))
            throw new InvalidOperationException("Indica el nombre y la unidad de la subreceta.");
        if (allowUnassignedProduct && ((string.IsNullOrWhiteSpace(rawName) && string.IsNullOrWhiteSpace(rawCode)) || rawName.Length > 160))
            throw new InvalidOperationException("Escribe un nombre o un código para la receta (máximo 160 caracteres).");
        if ((!createSubrecipe && !allowUnassignedProduct && string.IsNullOrWhiteSpace(input.ProductoId))
            || input.Rendimiento <= 0 || decimal.Round(input.Rendimiento, 3) != input.Rendimiento)
            throw new InvalidOperationException("Indica un rendimiento válido mayor a cero.");
        if (input.Activa && input.Ingredientes.Count == 0)
            throw new InvalidOperationException("Agrega al menos un ingrediente antes de activar la receta.");
        if (input.Activa && pending.Length > 0)
            throw new InvalidOperationException("Confirma o retira los datos pendientes antes de activar la receta.");

        var modo = RecetaReglas.Modo(input.EsSubreceta, input.ModoConsumo);
        if (input.Preparacion is { Length: > 4000 })
            throw new InvalidOperationException("La preparación admite hasta 4000 caracteres.");
        if (input.Ingredientes.Any(x => x.Cantidad <= 0 || decimal.Round(x.Cantidad, 3) != x.Cantidad))
            throw new InvalidOperationException("Cada ingrediente requiere una cantidad positiva de hasta tres decimales.");

        var ids = input.Ingredientes.Select(x => x.ProductoId).ToArray();
        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw new InvalidOperationException("Ingredientes repetidos no permitidos.");

        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var tx = ownsTransaction ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;

        if (createSubrecipe)
        {
            var name = rawName.ToUpperInvariant();
            if (await db.Productos.AnyAsync(p => p.Nombre.ToUpper() == name, ct))
                throw new InvalidOperationException("Ya existe un producto o insumo con ese nombre.");
            var created = new Producto
            {
                Id = Guid.NewGuid().ToString(),
                Nombre = name,
                Unidad = input.UnidadSubreceta!.Trim().ToUpperInvariant(),
                Codigo = "",
                CodigoBarras = "",
                Tipo = "Insumo",
                Activo = true,
                Vendible = false,
                UpdatedAt = DateTime.UtcNow
            };
            db.Productos.Add(created);
            await db.SaveChangesAsync(ct);
            input = input with { ProductoId = created.Id };
        }

        var targetProductId = string.IsNullOrWhiteSpace(input.ProductoId) ? null : input.ProductoId.Trim();
        if (targetProductId is not null && ids.Contains(targetProductId))
            throw new InvalidOperationException("Una receta no puede incluir su propio resultado.");

        Producto? product = null;
        string? previousProductType = null;
        if (targetProductId is not null)
        {
            product = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={targetProductId} FOR UPDATE").FirstOrDefaultAsync(ct)
                ?? db.Productos.Local.FirstOrDefault(x => x.Id == targetProductId)
                ?? throw new InvalidOperationException("Producto de receta no encontrado.");
            previousProductType = product.Tipo;
        }

        var ingredients = ids.Length == 0
            ? []
            : await db.Productos.Where(x => ids.Contains(x.Id) && x.Activo).ToListAsync(ct);
        if (ids.Any(id => ingredients.All(x => x.Id != id)))
            throw new InvalidOperationException("Revisa los ingredientes activos.");

        var modalidadPorIngrediente = input.Ingredientes.ToDictionary(
            x => x.ProductoId,
            x => RecetaReglas.NormalizarModalidadIngrediente(x.ModalidadConsumo),
            StringComparer.Ordinal);

        var recetaPorProducto = ids.Length == 0
            ? new Dictionary<string, (bool EsSubreceta, bool Activa)>()
            : await db.Recetas.Where(r => r.ProductoId != null && ids.Contains(r.ProductoId))
                .Select(r => new { ProductoId = r.ProductoId!, r.EsSubreceta, r.Activa })
                .ToDictionaryAsync(x => x.ProductoId, x => (x.EsSubreceta, x.Activa), ct);

        RecetaReglas.ValidarIngredientes(input.EsSubreceta, ingredients.Select(x =>
        {
            var tiene = recetaPorProducto.TryGetValue(x.Id, out var recetaIngrediente);
            return new RecetaReglas.Ingrediente(
                x.Tipo,
                tiene,
                tiene && recetaIngrediente.EsSubreceta,
                tiene && recetaIngrediente.Activa,
                modalidadPorIngrediente.GetValueOrDefault(x.Id, RecetaReglas.ModalidadInsumo));
        }));

        Receta? recipe = null;
        if (!string.IsNullOrWhiteSpace(input.RecetaId))
        {
            recipe = await db.Recetas.FromSqlInterpolated($"SELECT * FROM recetas WHERE id={input.RecetaId} FOR UPDATE").FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("La receta ya no existe.");
        }
        else if (targetProductId is not null)
        {
            recipe = await db.Recetas.FromSqlInterpolated($"SELECT * FROM recetas WHERE producto_id={targetProductId} FOR UPDATE").FirstOrDefaultAsync(ct);
        }

        if (input.DesdeCatalogoRecetas)
        {
            if (recipe != null && recipe.EsSubreceta != input.EsSubreceta)
                throw new InvalidOperationException("El tipo de ficha cambió. Vuelve a abrir la receta.");
            if (targetProductId is not null)
            {
                var otherRecipe = await db.Recetas.AsNoTracking()
                    .Where(r => r.ProductoId == targetProductId && (recipe == null || r.Id != recipe.Id))
                    .FirstOrDefaultAsync(ct);
                if (otherRecipe is not null)
                    throw new InvalidOperationException("El producto seleccionado ya tiene otra receta asignada.");
                if (product != null && !product.Activo && recipe == null)
                    throw new InvalidOperationException("Selecciona un producto activo.");
                if (recipe == null && (input.EsSubreceta ? !createSubrecipe : product?.Tipo == "Insumo"))
                    throw new InvalidOperationException("Selecciona un producto de venta o guarda la receta sin producto asignado.");
            }
            if (recipe != null && string.IsNullOrWhiteSpace(input.ModoConsumo))
                input = input with { ModoConsumo = recipe.ModoConsumo };
            if (input.EsSubreceta && !createSubrecipe && product != null)
            {
                var name = rawName.ToUpperInvariant();
                if (string.IsNullOrEmpty(name) || name.Length > 160)
                    throw new InvalidOperationException("Indica un nombre válido para la subreceta.");
                product.Nombre = name;
            }
        }

        if (targetProductId is not null)
        {
            var usada = await db.RecetaIngredientes.AnyAsync(i => i.ProductoId == targetProductId && (recipe == null || i.RecetaId != recipe.Id), ct);
            var usadaEnSubreceta = usada && await (
                from i in db.RecetaIngredientes
                join r in db.Recetas on i.RecetaId equals r.Id
                where i.ProductoId == targetProductId && r.EsSubreceta && (recipe == null || i.RecetaId != recipe.Id)
                select i.Id).AnyAsync(ct);
            RecetaReglas.ValidarCambio(recipe?.EsSubreceta == true, input.EsSubreceta, input.Activa, usada, usadaEnSubreceta);
            var grafo = await CargarGrafoRecetasAsync(recipe?.Id, ct);
            RecetaReglas.ValidarSinCiclos(targetProductId, ids, grafo);
        }

        var resolvedName = !string.IsNullOrWhiteSpace(rawName)
            ? rawName.ToUpperInvariant()
            : (!string.IsNullOrWhiteSpace(recipe?.Nombre) ? recipe.Nombre
                : (!string.IsNullOrWhiteSpace(product?.Nombre) ? product.Nombre : rawCode));

        var resolvedCode = !string.IsNullOrWhiteSpace(rawCode)
            ? rawCode
            : (!string.IsNullOrWhiteSpace(recipe?.Codigo) ? recipe.Codigo : await NextCodeAsync(input.EsSubreceta, ct));

        if (!string.IsNullOrWhiteSpace(resolvedCode))
        {
            var duplicateCode = await db.Recetas.AsNoTracking()
                .AnyAsync(r => r.Codigo.ToUpper() == resolvedCode && (recipe == null || r.Id != recipe.Id), ct);
            if (duplicateCode)
                throw new InvalidOperationException($"Ya existe otra receta con el código {resolvedCode}.");
        }

        var previousSnapshot = recipe is null
            ? null
            : new
            {
                recipe.Codigo,
                recipe.Nombre,
                recipe.ProductoId,
                recipe.Rendimiento,
                recipe.ModoConsumo,
                recipe.Activa,
                recipe.EsSubreceta,
                recipe.Version,
                recipe.PendientesJson,
                recipe.Preparacion,
                Ingredientes = db.RecetaIngredientes.AsNoTracking().Where(x => x.RecetaId == recipe.Id).Select(x => new { x.ProductoId, x.Cantidad, x.EsOpcional, x.ModalidadConsumo }).ToArray()
            };

        if (recipe is null)
        {
            recipe = new Receta { Id = Guid.NewGuid().ToString(), ProductoId = targetProductId, UpdatedAt = DateTime.UtcNow };
            db.Recetas.Add(recipe);
        }
        else
        {
            recipe.Version++;
            if (!input.EsSubreceta && input.DesdeCatalogoRecetas)
                recipe.ProductoId = targetProductId;
        }

        recipe.Codigo = resolvedCode;
        recipe.Nombre = resolvedName;
        recipe.Rendimiento = input.Rendimiento;
        recipe.ModoConsumo = modo;
        recipe.Activa = input.Activa;
        recipe.EsSubreceta = input.EsSubreceta;
        recipe.PendientesJson = JsonSerializer.Serialize(pending, JsonOptions);
        recipe.UpdatedAt = DateTime.UtcNow;
        if (input.Preparacion is not null)
            recipe.Preparacion = input.Preparacion.Trim().ToUpperInvariant();

        if (product is not null)
        {
            product.Tipo = input.EsSubreceta ? "Insumo" : "Transformado";
            if (input.EsSubreceta) product.Vendible = false;
            product.UpdatedAt = DateTime.UtcNow;
        }

        var previousIngredients = await db.RecetaIngredientes.Where(x => x.RecetaId == recipe.Id).ToListAsync(ct);
        var destinos = input.Ingredientes.ToDictionary(i => i.ProductoId,
            i => i.DestinoCombo ?? previousIngredients.FirstOrDefault(x => x.ProductoId == i.ProductoId)?.DestinoCombo ?? "");
        var componentes = destinos.Where(x => x.Value.Length > 0).ToArray();
        if (componentes.Length > 0)
        {
            if (input.EsSubreceta || modo != "venta" || product is null)
                throw new InvalidOperationException("Vincula la receta al producto combo y selecciona Preparación al momento.");
            product.RequiereCocina = true;
            var areas = await db.AreasPreparacion.Where(a => a.Activa).Select(a => a.Id).ToListAsync(ct);
            foreach (var (id, destino) in componentes)
            {
                if (destino is not ("auto" or "directo") && !areas.Contains(destino))
                    throw new InvalidOperationException("Selecciona un área activa para cada componente.");
                if (!ingredients.Any(x => x.Id == id && x.Tipo != "Insumo"))
                    throw new InvalidOperationException("Selecciona un producto del catálogo para el combo.");
            }
        }
        db.RecetaIngredientes.RemoveRange(previousIngredients);
        await db.SaveChangesAsync(ct);

        foreach (var item in input.Ingredientes)
            db.RecetaIngredientes.Add(new RecetaIngrediente
            {
                RecetaId = recipe.Id,
                ProductoId = item.ProductoId,
                Cantidad = item.Cantidad,
                EsOpcional = !input.EsSubreceta && item.EsOpcional,
                DestinoCombo = destinos[item.ProductoId],
                ModalidadConsumo = input.EsSubreceta ? RecetaReglas.ModalidadInsumo : RecetaReglas.NormalizarModalidadIngrediente(item.ModalidadConsumo)
            });

        var label = !string.IsNullOrWhiteSpace(resolvedName) ? resolvedName : (product?.Nombre ?? resolvedCode);
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = actorNombre,
            Rol = rol,
            Modulo = "Recetas",
            Accion = previousSnapshot is null ? "Crear receta" : "Actualizar receta",
            Entidad = "Receta",
            EntidadId = recipe.Id,
            Descripcion = $"Receta {(input.Activa ? "activada" : "guardada como borrador")} ({resolvedCode}) {label} · versión {recipe.Version}.",
            Resultado = "Exitoso",
            DatosAnteriores = previousSnapshot is null ? null : JsonSerializer.Serialize(previousSnapshot, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new
            {
                codigo = resolvedCode,
                nombre = resolvedName,
                productoId = recipe.ProductoId,
                input.Rendimiento,
                modoConsumo = modo,
                input.Activa,
                esSubreceta = input.EsSubreceta,
                pendientes = pending,
                ingredientes = input.Ingredientes,
                preparacion = recipe.Preparacion,
                productoTipoAnterior = previousProductType,
                productoTipoNuevo = product?.Tipo
            }, JsonOptions),
            Ruta = "/productos/recetas/guardar",
            Ip = ip
        });
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
    }

    public async Task<string> AsignarProductoAsync(string recetaId, string? productoId, bool duplicarSiAsignada,
        string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct, string? recetaAnteriorId = null)
    {
        if (string.IsNullOrWhiteSpace(recetaId))
            throw new InvalidOperationException("Selecciona una receta válida.");

        var targetProductId = string.IsNullOrWhiteSpace(productoId) ? null : productoId.Trim();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var recipe = await db.Recetas.FromSqlInterpolated($"SELECT * FROM recetas WHERE id={recetaId} FOR UPDATE").FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Receta no encontrada.");
        if (recipe.EsSubreceta)
            throw new InvalidOperationException("Las recetas de insumos (subrecetas) se agregan como componentes dentro de una receta de producto.");

        if (targetProductId is null)
        {
            if (!string.IsNullOrWhiteSpace(recipe.ProductoId))
            {
                var usedByOther = await db.RecetaIngredientes.AnyAsync(i => i.ProductoId == recipe.ProductoId && i.RecetaId != recipe.Id, ct);
                if (usedByOther)
                    throw new InvalidOperationException("Este producto se utiliza como insumo elaborado en otra receta. Retíralo de ahí antes de desasignar su receta.");
            }
            var prevProd = recipe.ProductoId;
            recipe.ProductoId = null;
            recipe.UpdatedAt = DateTime.UtcNow;
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actorUid,
                UsuarioNombre = actorNombre,
                Rol = rol,
                Modulo = "Recetas",
                Accion = "Desasignar receta",
                Entidad = "Receta",
                EntidadId = recipe.Id,
                Descripcion = $"Receta {recipe.Codigo} ({recipe.Nombre}) desasignada del producto.",
                Resultado = "Exitoso",
                DatosAnteriores = JsonSerializer.Serialize(new { productoId = prevProd }, JsonOptions),
                DatosNuevos = JsonSerializer.Serialize(new { productoId = (string?)null }, JsonOptions),
                Ruta = "/productos/recetas/asignar",
                Ip = ip
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return recipe.Id;
        }

        var product = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={targetProductId} FOR UPDATE").FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Producto de venta no encontrado.");
        if (!product.Activo)
            throw new InvalidOperationException("Selecciona un producto activo.");
        if (product.Tipo == "Insumo")
            throw new InvalidOperationException("No puedes asignar una receta de producto a un insumo base.");

        var existingForProduct = await db.Recetas.FromSqlInterpolated($"SELECT * FROM recetas WHERE producto_id={targetProductId} FOR UPDATE").FirstOrDefaultAsync(ct);
        var reemplaza = existingForProduct is not null && existingForProduct.Id != recipe.Id;
        if (reemplaza && existingForProduct!.Id != recetaAnteriorId)
            throw new InvalidOperationException("La receta actual cambió o falta confirmar el reemplazo. Actualiza el listado y confirma la receta que deseas reemplazar.");
        if (!reemplaza && !string.IsNullOrEmpty(recetaAnteriorId) && existingForProduct?.Id != recetaAnteriorId)
            throw new InvalidOperationException("La asignación del producto cambió. Actualiza el listado antes de continuar.");
        if (existingForProduct?.Id == recipe.Id)
            return recipe.Id;

        if (!duplicarSiAsignada && !string.IsNullOrWhiteSpace(recipe.ProductoId) && recipe.ProductoId != targetProductId)
        {
            var prevUsed = await db.RecetaIngredientes.AnyAsync(i => i.ProductoId == recipe.ProductoId && i.RecetaId != recipe.Id, ct);
            if (prevUsed)
                throw new InvalidOperationException("El producto actualmente asignado se utiliza como insumo elaborado en otra receta. Duplica la receta o retíralo primero.");
        }

        var targetUsedInSub = await (
            from i in db.RecetaIngredientes
            join r in db.Recetas on i.RecetaId equals r.Id
            where i.ProductoId == targetProductId && r.EsSubreceta && i.RecetaId != recipe.Id
            select i.Id).AnyAsync(ct);
        if (targetUsedInSub)
            throw new InvalidOperationException("Este producto ya se usa como ingrediente base en una subreceta y no puede recibir una receta propia.");

        if (!recipe.Activa)
        {
            var targetUsed = await db.RecetaIngredientes.AnyAsync(i => i.ProductoId == targetProductId && i.RecetaId != recipe.Id, ct);
            if (targetUsed)
                throw new InvalidOperationException("No puedes asignar una receta inactiva a un producto que ya se utiliza como ingrediente en otra receta.");
        }

        var recipeIngredients = await db.RecetaIngredientes.AsNoTracking().Where(i => i.RecetaId == recipe.Id).ToListAsync(ct);
        var grafoAsignacion = await CargarGrafoRecetasAsync(duplicarSiAsignada ? null : recipe.Id, ct);
        grafoAsignacion.Remove(targetProductId);
        RecetaReglas.ValidarSinCiclos(targetProductId, recipeIngredients.Select(i => i.ProductoId), grafoAsignacion);

        if (reemplaza)
        {
            existingForProduct!.ProductoId = null;
            existingForProduct.Version++;
            existingForProduct.UpdatedAt = DateTime.UtcNow;
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actorUid, UsuarioNombre = actorNombre, Rol = rol,
                Modulo = "Recetas", Accion = "Reemplazar receta", Entidad = "Producto", EntidadId = product.Id,
                Descripcion = $"Receta {existingForProduct.Codigo} reemplazada por {recipe.Codigo} en {product.Nombre}.",
                Resultado = "Exitoso",
                DatosAnteriores = JsonSerializer.Serialize(new { recetaId = existingForProduct.Id }, JsonOptions),
                DatosNuevos = JsonSerializer.Serialize(new { origenRecetaId = recipe.Id, productoId = product.Id }, JsonOptions),
                Ruta = "/productos/recetas/asignar", Ip = ip
            });
            // Release the unique product association inside the same transaction before assigning its replacement.
            await db.SaveChangesAsync(ct);
        }

        string resultRecipeId;
        if (duplicarSiAsignada && !string.IsNullOrWhiteSpace(recipe.ProductoId) && recipe.ProductoId != targetProductId)
        {
            var newCode = await NextCodeAsync(false, ct);
            var clone = new Receta
            {
                Id = Guid.NewGuid().ToString(),
                ProductoId = targetProductId,
                Codigo = newCode,
                Nombre = product.Nombre,
                Rendimiento = recipe.Rendimiento,
                ModoConsumo = recipe.ModoConsumo,
                Activa = recipe.Activa,
                EsSubreceta = false,
                Version = 1,
                PendientesJson = recipe.PendientesJson,
                Preparacion = recipe.Preparacion,
                UpdatedAt = DateTime.UtcNow
            };
            db.Recetas.Add(clone);
            await db.SaveChangesAsync(ct);
            foreach (var ing in recipeIngredients)
                db.RecetaIngredientes.Add(new RecetaIngrediente { RecetaId = clone.Id, ProductoId = ing.ProductoId, Cantidad = ing.Cantidad, EsOpcional = ing.EsOpcional, ModalidadConsumo = ing.ModalidadConsumo, DestinoCombo = ing.DestinoCombo });

            product.Tipo = "Transformado";
            product.UpdatedAt = DateTime.UtcNow;
            resultRecipeId = clone.Id;
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actorUid,
                UsuarioNombre = actorNombre,
                Rol = rol,
                Modulo = "Recetas",
                Accion = "Duplicar y asignar receta",
                Entidad = "Receta",
                EntidadId = clone.Id,
                Descripcion = $"Receta {recipe.Codigo} duplicada como {newCode} y asignada a {product.Nombre}.",
                Resultado = "Exitoso",
                DatosNuevos = JsonSerializer.Serialize(new { origenRecetaId = recipe.Id, nuevaRecetaId = clone.Id, codigo = newCode, productoId = targetProductId }, JsonOptions),
                Ruta = "/productos/recetas/asignar",
                Ip = ip
            });
        }
        else
        {
            var prevProd = recipe.ProductoId;
            recipe.ProductoId = targetProductId;
            if (string.IsNullOrWhiteSpace(recipe.Nombre)) recipe.Nombre = product.Nombre;
            recipe.Version++;
            recipe.UpdatedAt = DateTime.UtcNow;
            product.Tipo = "Transformado";
            product.UpdatedAt = DateTime.UtcNow;
            resultRecipeId = recipe.Id;
            db.Bitacora.Add(new BitacoraEvento
            {
                UsuarioUid = actorUid,
                UsuarioNombre = actorNombre,
                Rol = rol,
                Modulo = "Recetas",
                Accion = "Asignar receta a producto",
                Entidad = "Receta",
                EntidadId = recipe.Id,
                Descripcion = $"Receta {recipe.Codigo} ({recipe.Nombre}) asignada a {product.Nombre}.",
                Resultado = "Exitoso",
                DatosAnteriores = JsonSerializer.Serialize(new { productoId = prevProd }, JsonOptions),
                DatosNuevos = JsonSerializer.Serialize(new { productoId = targetProductId }, JsonOptions),
                Ruta = "/productos/recetas/asignar",
                Ip = ip
            });
        }

        await db.SaveChangesAsync(ct);
        if (recipe.ModoConsumo == "venta" && recipe.Activa)
        {
            var nodos = await CargarNodosExpansionAsync(ct);
            product.CostoUnitario = RecetaReglas.CalcularCostoReceta(nodos[targetProductId], nodos).CostoUnitario;
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return resultRecipeId;
    }

    public async Task<IReadOnlyList<OrdenProduccionItem>> ListarOrdenesAsync(string sucursalId, CancellationToken ct)
    {
        var rows = await db.OrdenesProduccion.AsNoTracking()
            .Where(x => sucursalId == "all" || x.SucursalId == sucursalId)
            .Join(db.Productos.AsNoTracking(), o => o.ProductoId, p => p.Id,
                (o, p) => new { Orden = o, p.Nombre, p.Unidad })
            .OrderByDescending(x => x.Orden.CreatedAt).Take(150).ToListAsync(ct);
        return rows.Select(row =>
        {
            var order = row.Orden;
            var snapshot = JsonSerializer.Deserialize<RecipeSnapshot>(order.RecetaSnapshot, JsonOptions);
            var detail = order.CierreSnapshot is { } json
                ? JsonSerializer.Deserialize<DetalleProduccion>(json, JsonOptions)
                : snapshot is { Rendimiento: > 0, Ingredientes: not null }
                    ? new DetalleProduccion(snapshot.Version, row.Unidad, snapshot.Ingredientes.Select(i =>
                        new IngredienteProduccion(i.ProductoId, i.Nombre, i.Unidad,
                            decimal.Round(order.CantidadPlaneada * i.Cantidad / snapshot.Rendimiento, 3, MidpointRounding.AwayFromZero)))
                        .ToArray(), [], null, null, 0, "", "")
                    : null;
            return new OrdenProduccionItem(order.Id, order.SucursalId, order.ProductoId, row.Nombre, order.CantidadPlaneada,
                order.CantidadProducida, order.Estado, order.Observacion, order.CreatedAt, detail);
        }).ToArray();
    }

    public async Task CrearOrdenAsync(NuevaOrdenProduccion input, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct)
    {
        if (input.Cantidad <= 0 || decimal.Round(input.Cantidad, 3) != input.Cantidad)
            throw new InvalidOperationException("La cantidad debe ser mayor a cero y admite hasta tres decimales.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var id = (input.OperacionId ?? Guid.NewGuid()).ToString();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({id}, 0))", ct);
        var previous = await db.OrdenesProduccion.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (previous is not null)
        {
            if (previous.SucursalId != input.SucursalId || previous.RecetaId != input.RecetaId ||
                previous.CantidadPlaneada != input.Cantidad || previous.CreatedBy != actorUid)
                throw new InvalidOperationException("La operación corresponde a otra orden de producción.");
            return;
        }
        var recipe = await db.Recetas.FromSqlInterpolated($"SELECT * FROM recetas WHERE id={input.RecetaId} FOR UPDATE").FirstOrDefaultAsync(ct);
        if (recipe is null || !recipe.Activa)
            throw new InvalidOperationException("Receta activa no encontrada.");
        if (string.IsNullOrWhiteSpace(recipe.ProductoId))
            throw new InvalidOperationException("Asigna esta receta a un producto antes de planificar producción.");
        RecetaReglas.ValidarOrden(recipe.ModoConsumo, recipe.EsSubreceta);
        var exists = await db.Sucursales.AnyAsync(x => x.Id == input.SucursalId && x.Activa, ct);
        if (!exists) throw new InvalidOperationException("Sucursal no encontrada.");
        var product = await db.Productos.FindAsync([recipe.ProductoId], ct) ?? throw new InvalidOperationException("Producto de receta no encontrado.");
        if (!product.Activo) throw new InvalidOperationException("El producto de la receta está inactivo.");
        var nodosRecetas = await CargarNodosExpansionAsync(ct);
        if (!nodosRecetas.TryGetValue(recipe.ProductoId, out var nodoReceta) || nodoReceta.Lineas.Count == 0)
            throw new InvalidOperationException("La receta no tiene ingredientes.");
        var expandidosPorLote = RecetaReglas.ExpandirConsumos(nodoReceta, recipe.Rendimiento, nodosRecetas, excluidos: null, redondear: false);
        var ingredients = expandidosPorLote
            .Select(x => new PendingIngredient(x.ProductoId, x.Nombre, decimal.Round(x.Cantidad, 3, MidpointRounding.AwayFromZero), x.CostoUnitario, x.Unidad))
            .ToList();
        if (ingredients.Count == 0) throw new InvalidOperationException("La receta no tiene ingredientes.");
        var order = new OrdenProduccion
        {
            Id = id,
            SucursalId = input.SucursalId,
            RecetaId = recipe.Id,
            ProductoId = recipe.ProductoId,
            CantidadPlaneada = input.Cantidad,
            RecetaSnapshot = JsonSerializer.Serialize(new RecipeSnapshot(recipe.Version, recipe.Rendimiento, ingredients), JsonOptions),
            Observacion = input.Observacion.Trim(),
            CreatedBy = actorUid,
            CreatedAt = DateTime.UtcNow
        };
        db.OrdenesProduccion.Add(order);
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = actorNombre,
            Rol = rol,
            SucursalId = input.SucursalId,
            Modulo = "Producción",
            Accion = "Crear orden",
            Entidad = "Orden de producción",
            EntidadId = order.Id,
            Descripcion = $"Planificados {input.Cantidad:0.###} de {product.Nombre}.",
            Resultado = "Exitoso",
            DatosNuevos = JsonSerializer.Serialize(new
            {
                input.SucursalId,
                recetaId = recipe.Id,
                productoId = product.Id,
                producto = product.Nombre,
                cantidadPlaneada = input.Cantidad,
                recetaVersion = recipe.Version,
                observacion = order.Observacion
            }, JsonOptions),
            Ruta = "/productos/recetas/produccion/nueva",
            Ip = ip
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<OrdenProduccionItem> PrepararLoteAsync(NuevaOrdenProduccion input, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct)
    {
        if (input.Cantidad <= 0 || decimal.Round(input.Cantidad, 3) != input.Cantidad)
            throw new InvalidOperationException("La cantidad a preparar debe ser mayor a cero y admite hasta tres decimales.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var recipe = await db.Recetas.FromSqlInterpolated($"SELECT * FROM recetas WHERE id={input.RecetaId} FOR UPDATE").FirstOrDefaultAsync(ct);
        if (recipe is null || !recipe.Activa)
            throw new InvalidOperationException("Receta activa no encontrada.");
        if (string.IsNullOrWhiteSpace(recipe.ProductoId))
            throw new InvalidOperationException("Asigna esta receta a un producto antes de preparar un lote.");
        RecetaReglas.ValidarOrden(recipe.ModoConsumo, recipe.EsSubreceta);
        var exists = await db.Sucursales.AnyAsync(x => x.Id == input.SucursalId && x.Activa, ct);
        if (!exists) throw new InvalidOperationException("Sucursal no encontrada.");
        var product = await db.Productos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == recipe.ProductoId && p.Activo, ct)
            ?? throw new InvalidOperationException("Producto de receta no encontrado.");
        var nodosRecetas = await CargarNodosExpansionAsync(ct);
        if (!nodosRecetas.TryGetValue(recipe.ProductoId, out var nodoReceta) || nodoReceta.Lineas.Count == 0)
            throw new InvalidOperationException("La receta no tiene ingredientes.");
        var expandidosPorLote = RecetaReglas.ExpandirConsumos(nodoReceta, recipe.Rendimiento, nodosRecetas, excluidos: null, redondear: false);
        var ingredients = expandidosPorLote
            .Select(x => new PendingIngredient(x.ProductoId, x.Nombre, decimal.Round(x.Cantidad, 3, MidpointRounding.AwayFromZero), x.CostoUnitario, x.Unidad))
            .ToList();
        if (ingredients.Count == 0) throw new InvalidOperationException("La receta no tiene ingredientes.");

        var now = DateTime.UtcNow;
        var order = new OrdenProduccion
        {
            Id = Guid.NewGuid().ToString(),
            SucursalId = input.SucursalId,
            RecetaId = recipe.Id,
            ProductoId = recipe.ProductoId,
            CantidadPlaneada = input.Cantidad,
            RecetaSnapshot = JsonSerializer.Serialize(new RecipeSnapshot(recipe.Version, recipe.Rendimiento, ingredients), JsonOptions),
            Observacion = (input.Observacion ?? "").Trim(),
            CreatedBy = actorUid,
            CreatedAt = now
        };
        db.OrdenesProduccion.Add(order);
        await db.SaveChangesAsync(ct);

        await AplicarProduccionDentroTxAsync(order, input.Cantidad, order.Observacion, actorUid, actorNombre, rol, ip, "/productos/recetas/produccion/preparar", ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new OrdenProduccionItem(order.Id, order.SucursalId, order.ProductoId, product.Nombre,
            order.CantidadPlaneada, order.CantidadProducida, order.Estado, order.Observacion, order.CreatedAt);
    }

    public Task CompletarOrdenAsync(string id, string sucursalId, decimal cantidad, string observacion,
        string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct) =>
        CompletarOrdenInternaAsync(id, sucursalId, cantidad, observacion, null, actorUid, actorNombre, rol, ip, ct);

    public Task CompletarOrdenAsync(string id, string sucursalId, CierreProduccion cierre,
        string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct) =>
        CompletarOrdenInternaAsync(id, sucursalId, cierre.Cantidad, cierre.Observacion, cierre, actorUid, actorNombre, rol, ip, ct);

    private async Task CompletarOrdenInternaAsync(string id, string sucursalId, decimal cantidad, string observacion,
        CierreProduccion? cierre, string actorUid, string actorNombre, string rol, string? ip, CancellationToken ct)
    {
        if (cantidad <= 0 || decimal.Round(cantidad, 3) != cantidad)
            throw new InvalidOperationException("Indica la cantidad producida real, con hasta tres decimales.");
        if (cierre?.FechaVencimiento is { } vencimiento && vencimiento < FechaOperativa.Hoy)
            throw new InvalidOperationException("La fecha de vencimiento no puede ser anterior a la elaboración.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await db.OrdenesProduccion.FromSqlInterpolated($"SELECT * FROM ordenes_produccion WHERE id={id} AND sucursal_id={sucursalId} FOR UPDATE").FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Orden no encontrada.");
        if (order.Estado != "Pendiente") throw new InvalidOperationException("La orden ya fue procesada.");
        await AplicarProduccionDentroTxAsync(order, cantidad, observacion, actorUid, actorNombre, rol, ip, "/productos/recetas/produccion/completar", ct, cierre);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task AplicarProduccionDentroTxAsync(
        OrdenProduccion order,
        decimal cantidad,
        string observacion,
        string actorUid,
        string actorNombre,
        string rol,
        string? ip,
        string ruta,
        CancellationToken ct,
        CierreProduccion? cierre = null)
    {
        var previous = new { order.Estado, order.CantidadPlaneada, order.CantidadProducida };
        var snap = JsonSerializer.Deserialize<RecipeSnapshot>(order.RecetaSnapshot, JsonOptions) ?? throw new InvalidOperationException("No se pudo leer el detalle de la receta guardada.");
        if (snap.Ingredientes.Any(x => x.ProductoId == order.ProductoId)) throw new InvalidOperationException("Una receta no puede consumirse a sí misma.");
        var reales = cierre is null ? null : RecetaReglas.ValidarCierre(
            snap.Ingredientes.Select(i => i.ProductoId), cierre.Consumos.Select(i => (i.ProductoId, i.Cantidad)),
            cierre.Merma, cierre.UnidadMerma, cierre.MotivoMerma);
        var consumos = snap.Ingredientes.Select(x => new { Item = x,
            Cantidad = reales is null ? RecetaReglas.Consumo(cantidad, snap.Rendimiento, x.Cantidad) : reales[x.ProductoId] })
            .OrderBy(x => x.Item.ProductoId, StringComparer.Ordinal).ToArray();
        var productIds = consumos.Select(x => x.Item.ProductoId).Append(order.ProductoId).Distinct().Order(StringComparer.Ordinal);
        var productos = new Dictionary<string, Producto>(StringComparer.Ordinal);
        foreach (var productId in productIds)
        {
            var producto = await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={productId} FOR UPDATE").FirstOrDefaultAsync(ct);
            if (producto is null || !producto.Activo) throw new InvalidOperationException("La orden contiene un producto inactivo o inexistente.");
            productos.Add(productId, producto);
        }
        var producedProduct = productos[order.ProductoId];
        var stocks = new Dictionary<string, InventarioExistencia>(StringComparer.Ordinal);
        foreach (var item in consumos)
        {
            var stock = await db.ExistenciasInventario.FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={order.SucursalId} AND producto_id={item.Item.ProductoId} FOR UPDATE").FirstOrDefaultAsync(ct);
            var dispActual = stock?.Cantidad ?? 0m;
            if (stock is null || dispActual < item.Cantidad)
            {
                var unidad = productos[item.Item.ProductoId].Unidad;
                var unidadTxt = string.IsNullOrWhiteSpace(unidad) ? "" : $" {unidad}";
                throw new InvalidOperationException($"Existencia insuficiente de {item.Item.Nombre}. Disponible: {dispActual:0.###}{unidadTxt}, requiere {item.Cantidad:0.###}{unidadTxt}.");
            }
            stocks[item.Item.ProductoId] = stock;
        }
        var now = DateTime.UtcNow;
        var valorizados = new List<ConsumoProduccionValorizado>();
        var lotesPorProducto = (await LotesProduccion.CargarAsync(db, order.SucursalId, stocks.Keys.ToArray(), ct))
            .ToLookup(x => x.ProductoId, StringComparer.Ordinal);
        decimal costoTotal = 0;
        foreach (var item in consumos)
        {
            var stock = stocks[item.Item.ProductoId];
            var lotes = LotesProduccion.Consumir(lotesPorProducto[item.Item.ProductoId].ToArray(), stock, item.Cantidad, item.Item.Nombre, true);
            var costo = lotes.Count > 0 ? lotes.Sum(x => x.Cantidad * x.CostoUnitario)
                : item.Cantidad * (productos[item.Item.ProductoId].CostoUnitario > 0
                    ? productos[item.Item.ProductoId].CostoUnitario : item.Item.CostoUnitario);
            var costoInsumo = decimal.Round(costo / item.Cantidad, 4, MidpointRounding.AwayFromZero);
            costoTotal += costo;
            valorizados.Add(new ConsumoProduccionValorizado(item.Item.ProductoId, item.Item.Nombre, item.Cantidad, costoInsumo, lotes));
            var before = stock.Cantidad;
            stock.Cantidad -= item.Cantidad;
            stock.UpdatedAt = now;
            db.MovimientosInventario.Add(new InventarioMovimiento
            {
                Id = Guid.NewGuid().ToString(),
                SucursalId = order.SucursalId,
                ProductoId = item.Item.ProductoId,
                Tipo = "ProduccionSalida",
                Cantidad = -item.Cantidad,
                CostoUnitario = costoInsumo,
                ExistenciaAnterior = before,
                ExistenciaPosterior = stock.Cantidad,
                Referencia = order.Id,
                Observacion = LotesProduccion.AgregarDetalleKardex($"Consumo para producir {producedProduct.Nombre}", lotes),
                ActorUid = actorUid,
                CreatedAt = now
            });
        }
        costoTotal = decimal.Round(costoTotal, 4, MidpointRounding.AwayFromZero);
        var costoUnitario = decimal.Round(costoTotal / cantidad, 4, MidpointRounding.AwayFromZero);
        var loteCodigo = $"PROD-{order.Id}";
        db.LotesSucursal.Add(new InventarioSucursalLote
        {
            Id = order.Id, SucursalId = order.SucursalId, ProductoId = order.ProductoId, Codigo = loteCodigo,
            FechaIngreso = now, FechaVencimiento = cierre?.FechaVencimiento,
            CantidadInicial = cantidad, Disponible = cantidad, CostoUnitario = costoUnitario, OrdenId = order.Id
        });
        var output = await db.ExistenciasInventario.FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={order.SucursalId} AND producto_id={order.ProductoId} FOR UPDATE").FirstOrDefaultAsync(ct);
        var outBefore = output?.Cantidad ?? 0m;
        var outAfter = decimal.Round(outBefore + cantidad, 3, MidpointRounding.AwayFromZero);
        if (output is null) db.ExistenciasInventario.Add(new InventarioExistencia { SucursalId = order.SucursalId, ProductoId = order.ProductoId, Cantidad = outAfter, UpdatedAt = now });
        else { output.Cantidad = outAfter; output.UpdatedAt = now; }
        if (costoUnitario > 0)
        {
            producedProduct.CostoUnitario = costoUnitario;
            producedProduct.UpdatedAt = now;
        }
        var obsFinal = string.IsNullOrWhiteSpace(observacion) ? order.Observacion : observacion.Trim();
        db.MovimientosInventario.Add(new InventarioMovimiento
        {
            Id = Guid.NewGuid().ToString(),
            SucursalId = order.SucursalId,
            ProductoId = order.ProductoId,
            Tipo = "ProduccionEntrada",
            Cantidad = cantidad,
            CostoUnitario = costoUnitario,
            ExistenciaAnterior = outBefore,
            ExistenciaPosterior = outAfter,
            Referencia = order.Id,
            Observacion = LotesProduccion.AgregarDetalleKardex(
                string.IsNullOrWhiteSpace(obsFinal) ? $"Producción de {producedProduct.Nombre}" : obsFinal,
                [new LoteProduccionConsumido(order.Id, loteCodigo, cantidad, costoUnitario)]),
            ActorUid = actorUid,
            CreatedAt = now
        });
        order.CantidadProducida = cantidad;
        order.CierreSnapshot = JsonSerializer.Serialize(new DetalleProduccion(snap.Version, productos[order.ProductoId].Unidad,
            snap.Ingredientes.Select(i => new IngredienteProduccion(i.ProductoId, i.Nombre, i.Unidad,
                decimal.Round(order.CantidadPlaneada * i.Cantidad / snap.Rendimiento, 3, MidpointRounding.AwayFromZero))).ToArray(),
            valorizados, costoTotal, costoUnitario, cierre?.Merma ?? 0, cierre?.UnidadMerma.Trim() ?? "",
            cierre?.MotivoMerma.Trim() ?? "", loteCodigo, cierre?.FechaVencimiento), JsonOptions);
        order.Estado = "Completada";
        order.CompletadaAt = now;
        db.Bitacora.Add(new BitacoraEvento
        {
            UsuarioUid = actorUid,
            UsuarioNombre = actorNombre,
            Rol = rol,
            SucursalId = order.SucursalId,
            Modulo = "Producción",
            Accion = "Completar orden",
            Entidad = "Orden de producción",
            EntidadId = order.Id,
            Descripcion = $"Producción completada: {cantidad:0.###} {producedProduct.Unidad} de {producedProduct.Nombre}; inventario actualizado.",
            Resultado = "Exitoso",
            DatosAnteriores = JsonSerializer.Serialize(previous, JsonOptions),
            DatosNuevos = JsonSerializer.Serialize(new
            {
                order.Estado,
                producto = producedProduct.Nombre,
                cantidadProducida = cantidad,
                observacion = obsFinal,
                ingredientesConsumidos = valorizados,
                loteElaborado = loteCodigo,
                costoTotal,
                costoUnitario,
                merma = cierre?.Merma,
                unidadMerma = cierre?.UnidadMerma,
                motivoMerma = cierre?.MotivoMerma,
                recetaVersion = snap.Version
            }, JsonOptions),
            Ruta = ruta,
            Ip = ip
        });
    }

    private async Task<string> NextCodeAsync(bool esSubreceta, CancellationToken ct)
    {
        var prefix = esSubreceta ? "SUB-" : "REC-";
        var existingCodes = await db.Recetas.AsNoTracking()
            .Where(r => r.Codigo.StartsWith(prefix))
            .Select(r => r.Codigo)
            .ToListAsync(ct);
        var max = 0;
        foreach (var code in existingCodes)
        {
            if (code.Length > prefix.Length && int.TryParse(code[prefix.Length..], out var n) && n > max)
                max = n;
        }
        return $"{prefix}{(max + 1):000}";
    }

    private async Task<Dictionary<string, IReadOnlyList<string>>> CargarGrafoRecetasAsync(string? excluirRecetaId, CancellationToken ct)
    {
        var rows = await (from r in db.Recetas.AsNoTracking()
                          join ri in db.RecetaIngredientes.AsNoTracking() on r.Id equals ri.RecetaId
                          where r.ProductoId != null && (excluirRecetaId == null || r.Id != excluirRecetaId)
                          select new { ProductoId = r.ProductoId!, IngProductoId = ri.ProductoId })
            .ToListAsync(ct);
        return rows
            .GroupBy(x => x.ProductoId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.IngProductoId).ToArray(), StringComparer.Ordinal);
    }

    private async Task<Dictionary<string, RecetaReglas.RecetaExpansionNodo>> CargarNodosExpansionAsync(CancellationToken ct)
    {
        var rows = await (from r in db.Recetas.AsNoTracking()
                          join ri in db.RecetaIngredientes.AsNoTracking() on r.Id equals ri.RecetaId into ings
                          from ri in ings.DefaultIfEmpty()
                          join p in db.Productos.AsNoTracking() on ri.ProductoId equals p.Id into prods
                          from p in prods.DefaultIfEmpty()
                          where r.ProductoId != null
                          select new
                          {
                              ProductoId = r.ProductoId!,
                              r.Nombre,
                              r.Rendimiento,
                              r.Activa,
                              IngId = ri == null ? null : ri.ProductoId,
                              IngNombre = p == null ? "" : p.Nombre,
                              IngUnidad = p == null ? "" : p.Unidad,
                              Cantidad = ri == null ? 0m : ri.Cantidad,
                              Costo = p == null ? 0m : p.CostoUnitario,
                              Modalidad = ri == null ? RecetaReglas.ModalidadInsumo : ri.ModalidadConsumo,
                              EsOpcional = ri != null && ri.EsOpcional
                          }).ToListAsync(ct);

        var grouped = new Dictionary<string, (string Nombre, decimal Rendimiento, bool Activa, List<RecetaReglas.RecetaExpansionLinea> Lineas)>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!grouped.TryGetValue(row.ProductoId, out var acc))
            {
                acc = (row.Nombre, row.Rendimiento <= 0 ? 1m : row.Rendimiento, row.Activa, []);
                grouped[row.ProductoId] = acc;
            }
            if (row.IngId is not null)
                acc.Lineas.Add(new RecetaReglas.RecetaExpansionLinea(row.IngId, row.IngNombre, row.IngUnidad, row.Cantidad, row.Costo, row.Modalidad, row.EsOpcional));
        }

        return grouped.ToDictionary(
            kv => kv.Key,
            kv => new RecetaReglas.RecetaExpansionNodo(kv.Key, kv.Value.Nombre, kv.Value.Rendimiento, kv.Value.Activa, kv.Value.Lineas),
            StringComparer.Ordinal);
    }

    private static IReadOnlyList<string> ParsePending(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? []; }
        catch (JsonException) { return []; }
    }
}
