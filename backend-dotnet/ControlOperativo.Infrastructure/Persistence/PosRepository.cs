using System.Collections.Concurrent;
using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class PosRepository(ControlOperativoDbContext db, OpcionesTicketPdf? opcionesTicket = null, IDescuentosPosRepository? descuentos = null):IPosRepository
{
    private sealed record Insumo(string Id,string Nombre,string Unidad,decimal Cantidad,decimal Costo,bool EsComplemento=false,string? OrigenSubreceta=null);
    private sealed record PosRecipe(string ProductoId,string Nombre,bool Activa,string Modo,decimal Rendimiento,string Preparacion,List<(string ProductoId,string Nombre,string Unidad,decimal Cantidad,decimal Costo,bool EsOpcional,string ModalidadConsumo, string Destino)> Lines);
    private sealed record Necesidad(string Id,string Nombre,string Unidad,decimal Cantidad,decimal Costo,bool EsReceta,bool EsComplemento=false,string? OrigenSubreceta=null);
    private sealed record LineaPlan(Producto Producto,decimal Cantidad,decimal Precio,decimal Subtotal,List<Insumo> Consumos,List<PosFaltante> Faltantes,bool PrecioExcepcional,bool GuardarPrecio,IReadOnlyList<string> Excluidos,Producto? Complemento);
    private static readonly ConcurrentDictionary<string,(DateTimeOffset Desde,int Intentos)> AuthFailures=new();
    private const int PosAuthMaxAttempts=5;
    private static readonly string DummyHash=BCrypt.Net.BCrypt.HashPassword("pos-approval-dummy",10);
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);

    public async Task<PosContexto?> ContextoAsync(string uid,CancellationToken ct)
    {
        var opening=await db.AperturasCaja.AsNoTracking().Where(a=>a.UsuarioUid==uid&&a.Estado=="Abierto").OrderByDescending(a=>a.InicioAt).FirstOrDefaultAsync(ct);
        if(opening is null)return null;
        var branch=await db.Sucursales.AsNoTracking().Where(s=>s.Id==opening.SucursalId).Select(s=>new{s.Nombre,s.LogoUrl,s.PermitirVentaSinExistenciasPos}).FirstOrDefaultAsync(ct);
        var turn=await db.TurnosCaja.AsNoTracking().Where(t=>t.Id==opening.TurnoId).Select(t=>t.Nombre).FirstOrDefaultAsync(ct)??opening.TurnoId;
        var products=await db.Productos.AsNoTracking().Where(p=>p.Activo&&p.Tipo!="Insumo").OrderBy(p=>p.Nombre).ToListAsync(ct);
        var menu=await db.ProductosMenuSucursal.AsNoTracking().Where(x=>x.SucursalId==opening.SucursalId)
            .ToDictionaryAsync(x=>x.ProductoId,ct);
        var hidden = await db.NombresCategoriasOcultasPosAsync(opening.SucursalId, ct);
        var hiddenNames = hidden.ToHashSet(StringComparer.OrdinalIgnoreCase);
        products = products.Where(p =>
        {
            var hasMenu = menu.TryGetValue(p.Id, out var item);
            return VisibilidadSucursalReglas.EsProductoVentaHabilitadoEnSucursal(
                p.Activo, p.Tipo, p.Vendible, hasMenu, hasMenu && item!.Vendible, !hasMenu || item!.Disponible,
                p.Categoria, hasMenu ? item!.Categoria : "", hiddenNames);
        }).ToList();
        foreach(var product in products)if(menu.TryGetValue(product.Id,out var item)){product.Categoria=item.Categoria;product.PrecioVenta=CatalogPrice(product,item);}
        var stocks=await db.ExistenciasInventario.AsNoTracking().Where(e=>e.SucursalId==opening.SucursalId).ToDictionaryAsync(e=>e.ProductoId,e=>e.Cantidad,ct);
        await LotesProduccion.AjustarExistenciasVigentesAsync(db, opening.SucursalId, stocks, ct);
        var productIds=products.Select(p=>p.Id).ToArray();
        var recipes=await RecipeLines(productIds,ct);
        var expansionNodes=ToExpansionNodes(recipes);
        var (groupMeta, posGroups)=await LoadGroupHierarchyAsync(products,ct);
        var complements=await OpcionesComplementos(productIds,stocks,ct);
        var posProducts=products.Select(p=>MapProduct(p,stocks.GetValueOrDefault(p.Id),recipes.GetValueOrDefault(p.Id),stocks,expansionNodes,groupMeta)
            with { Complementos=complements.GetValueOrDefault(p.Id), OrdenMenu=menu.GetValueOrDefault(p.Id)?.Orden ?? 0 }).ToArray();
        var categories=await db.CategoriasMenuSucursal.AsNoTracking().Where(c=>c.SucursalId==opening.SucursalId).OrderBy(c=>c.Orden).ThenBy(c=>c.Nombre)
            .Select(c=>new PosCategoriaItem(c.Id,c.Nombre)).ToListAsync(ct);
        categories.RemoveAll(c => hiddenNames.Contains(c.Nombre.Trim()));
        var invVersion = await CalcularInventarioVersionAsync(db, opening.SucursalId, ct);
        return new PosContexto(opening.Id,branch?.Nombre??"",branch?.LogoUrl,opening.SucursalId,opening.Username,opening.Fecha,turn,opening.InicioAt,opening.EfectivoInicial,0m,0,0m,0m,0m,posProducts,categories,[]) { CategoriasOcultas = hidden, InventarioVersion = invVersion, PermitirVentaSinExistencias = branch?.PermitirVentaSinExistenciasPos == true, Grupos = posGroups };
    }

    public async Task<PosContexto?> CatalogoCerradoAsync(string uid,CancellationToken ct)
    {
        var user=await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u=>u.Uid==uid&&!u.Disabled,ct);
        if(user?.SucursalId is null)return null;
        var branch=await db.Sucursales.AsNoTracking().FirstOrDefaultAsync(s=>s.Id==user.SucursalId&&s.Activa,ct);
        if(branch is null)return null;
        var products=await db.Productos.AsNoTracking().Where(p=>p.Activo&&p.Tipo!="Insumo").OrderBy(p=>p.Nombre).ToListAsync(ct);
        var menu=await db.ProductosMenuSucursal.AsNoTracking().Where(x=>x.SucursalId==branch.Id).ToDictionaryAsync(x=>x.ProductoId,ct);
        var hidden = await db.NombresCategoriasOcultasPosAsync(branch.Id, ct);
        var hiddenNames = hidden.ToHashSet(StringComparer.OrdinalIgnoreCase);
        products = products.Where(p =>
        {
            var hasMenu = menu.TryGetValue(p.Id, out var item);
            return VisibilidadSucursalReglas.EsProductoVentaHabilitadoEnSucursal(
                p.Activo, p.Tipo, p.Vendible, hasMenu, hasMenu && item!.Vendible, !hasMenu || item!.Disponible,
                p.Categoria, hasMenu ? item!.Categoria : "", hiddenNames);
        }).ToList();
        foreach(var product in products)if(menu.TryGetValue(product.Id,out var item)){product.Categoria=item.Categoria;product.PrecioVenta=CatalogPrice(product,item);}
        var stocks=await db.ExistenciasInventario.AsNoTracking().Where(e=>e.SucursalId==branch.Id).ToDictionaryAsync(e=>e.ProductoId,e=>e.Cantidad,ct);
        await LotesProduccion.AjustarExistenciasVigentesAsync(db, branch.Id, stocks, ct);
        var ids=products.Select(p=>p.Id).ToArray();
        var recipes=await RecipeLines(ids,ct);
        var expansionNodes=ToExpansionNodes(recipes);
        var (groupMeta, posGroups)=await LoadGroupHierarchyAsync(products,ct);
        var complements=await OpcionesComplementos(ids,stocks,ct);
        var categories=await db.CategoriasMenuSucursal.AsNoTracking().Where(c=>c.SucursalId==branch.Id).OrderBy(c=>c.Orden).ThenBy(c=>c.Nombre).Select(c=>new PosCategoriaItem(c.Id,c.Nombre)).ToListAsync(ct);
        categories.RemoveAll(c => hiddenNames.Contains(c.Nombre.Trim()));
        var invVersion = await CalcularInventarioVersionAsync(db, branch.Id, ct);
        return new PosContexto("",branch.Nombre,branch.LogoUrl,branch.Id,user.Username,DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6)),"Sin turno",DateTime.UtcNow,0,0,0,0,0,0,
            products.Select(p=>MapProduct(p,stocks.GetValueOrDefault(p.Id),recipes.GetValueOrDefault(p.Id),stocks,expansionNodes,groupMeta)
                with { Complementos=complements.GetValueOrDefault(p.Id), OrdenMenu=menu.GetValueOrDefault(p.Id)?.Orden ?? 0 }).ToArray(),categories,[]) { CategoriasOcultas = hidden, InventarioVersion = invVersion, PermitirVentaSinExistencias = branch.PermitirVentaSinExistenciasPos, Grupos = posGroups };
    }

    private async Task<Dictionary<string,PosComplementoOpcion[]>> OpcionesComplementos(
        string[] ids,IReadOnlyDictionary<string,decimal> stocks,CancellationToken ct)
    {
        var rows=await (from link in db.ProductoComplementos.AsNoTracking()
                        join product in db.Productos.AsNoTracking() on link.ComplementoId equals product.Id
                        where ids.Contains(link.ProductoId)
                        orderby product.Nombre,product.Id
                        select new { link.ProductoId,product.Id,product.Nombre,product.Unidad,product.Activo,product.Tipo })
            .ToListAsync(ct);
        return rows.GroupBy(x=>x.ProductoId).ToDictionary(g=>g.Key,g=>g.Select(x=>
            new PosComplementoOpcion(x.Id,x.Nombre,x.Unidad,stocks.GetValueOrDefault(x.Id),x.Activo&&x.Tipo=="NoTransformado")).ToArray());
    }

    public async Task<PosVentaResultado> RegistrarVentaAsync(NuevaPosVenta data,string uid,string username,string role,string? branch,string? ip,CancellationToken ct)
    {
        if(data is null||data.Items is null)throw new InvalidOperationException("Completa los datos de la venta.");
        if((data.Nota??"").Length>500)throw new InvalidOperationException("La nota admite hasta 500 caracteres.");
        if(data.Items.Count is <1 or >100)throw new InvalidOperationException("El carrito debe tener entre 1 y 100 productos.");
        var hasDiscountToken=!string.IsNullOrWhiteSpace(data.DescuentoToken);
        if(data.FormaPago is not("Efectivo" or "Tarjeta" or "PedidosYa" or ReglasDescuentosPos.FormaPagoCortesia))throw new InvalidOperationException("Selecciona una forma de pago válida.");
        if(data.FormaPago==ReglasDescuentosPos.FormaPagoCortesia&&!hasDiscountToken)throw new InvalidOperationException("Una cortesía requiere seleccionar y autorizar un descuento del 100%.");
        if(data.FormaPago=="Tarjeta" && data.TipoTarjeta is not("" or "Credito" or "Debito"))throw new InvalidOperationException("Selecciona el tipo de tarjeta.");
        ReglasMesas.ValidarModalidadVentaDirecta(data.ModalidadConsumo);
        var origenPedido = PedidoModalidad.ValidarOrigen(data.OrigenPedido ??
            (data.FormaPago == "PedidosYa" ? PedidoModalidad.PedidosYa : null), false);
        if(!Guid.TryParse(data.OperacionId,out _))throw new InvalidOperationException("Identificador de operación inválido.");
        if(data.Items.Any(i=>string.IsNullOrWhiteSpace(i.ProductoId)||i.Cantidad<=0||decimal.Round(i.Cantidad,3)!=i.Cantidad))throw new InvalidOperationException("Revisa productos y cantidades del carrito.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var opening=await db.AperturasCaja.FirstOrDefaultAsync(a=>a.UsuarioUid==uid&&a.Estado=="Abierto",ct);
        if(opening is null||(role!="superadmin"&&(string.IsNullOrWhiteSpace(branch)||opening.SucursalId!=branch)))throw new InvalidOperationException("Abre tu caja antes de registrar ventas.");
        if(await db.CierresCaja.AnyAsync(c=>c.AperturaId==opening.Id,ct))throw new InvalidOperationException("El turno está cerrando y ya no acepta ventas.");
        var existing=await db.PosVentas.FirstOrDefaultAsync(v=>v.AperturaId==opening.Id&&v.OperacionId==data.OperacionId,ct);
        if(existing is not null){var previous=await ResultFor(existing,ct);await tx.CommitAsync(ct);return previous with{Repetida=true};}
        if(!hasDiscountToken)PedidoModalidad.ValidarFormaPago(origenPedido,data.FormaPago);
        var allowNoStock=await db.Sucursales.AsNoTracking().Where(s=>s.Id==opening.SucursalId).Select(s=>s.PermitirVentaSinExistenciasPos).FirstOrDefaultAsync(ct);

        var ids=data.Items.Select(i=>i.ProductoId).Distinct().ToArray();
        var products=await db.Productos.Where(p=>ids.Contains(p.Id)&&p.Activo&&p.Tipo!="Insumo").ToDictionaryAsync(p=>p.Id,ct);
        if(products.Count!=ids.Length)throw new InvalidOperationException("Uno o más productos ya no están disponibles.");
        var branchMenu=await db.ProductosMenuSucursal.Where(x=>x.SucursalId==opening.SucursalId&&ids.Contains(x.ProductoId))
            .ToDictionaryAsync(x=>x.ProductoId,ct);
        if(ids.Any(id=>branchMenu.TryGetValue(id,out var item)? !item.Vendible || !item.Disponible : !products[id].Vendible))
            throw new InvalidOperationException("Uno o más productos no están habilitados para la venta en esta sucursal.");
        foreach(var (productId,item) in branchMenu)products[productId].Categoria=item.Categoria;
        var recipes=await RecipeLines(ids,ct);
        var expansionNodes=ToExpansionNodes(recipes);
        var links=(await db.ProductoComplementos.AsNoTracking().Where(x=>ids.Contains(x.ProductoId)).ToListAsync(ct))
            .ToLookup(x=>x.ProductoId,x=>x.ComplementoId);
        var complementIds=data.Items.Where(x=>!string.IsNullOrWhiteSpace(x.ComplementoId)).Select(x=>x.ComplementoId!).Distinct().ToArray();
        var complementProducts=await db.Productos.AsNoTracking().Where(x=>complementIds.Contains(x.Id)&&x.Activo&&x.Tipo=="NoTransformado")
            .ToDictionaryAsync(x=>x.Id,ct);
        var linePlans=new List<LineaPlan>();
        var shortages=new List<PosFaltante>();
        foreach(var line in data.Items)
        {
            var product=products[line.ProductoId];
            Producto? complement=null;
            var options=links[product.Id];
            if(options.Any())
            {
                if(string.IsNullOrWhiteSpace(line.ComplementoId)||!options.Contains(line.ComplementoId)
                    ||!complementProducts.TryGetValue(line.ComplementoId,out complement))
                    throw new InvalidOperationException($"Selecciona un complemento válido para {product.Nombre}.");
            }
            else if(!string.IsNullOrWhiteSpace(line.ComplementoId))
                throw new InvalidOperationException($"{product.Nombre} ya no tiene ese complemento. Actualiza el pedido.");
            var excluded=line.InsumosExcluidos ?? [];
            var lineRecipe=recipes.GetValueOrDefault(product.Id);
            if(complement is not null && product.Tipo=="Transformado")
            {
                if(!allowNoStock && (lineRecipe is not {Activa:true} || lineRecipe.Lines.Count==0))
                    throw new InvalidOperationException($"Activa la receta de {product.Nombre} antes de venderlo con complemento.");
                if(lineRecipe is {Activa:true,Modo:"venta"} && (excluded.Count>0 || lineRecipe.Lines.Any(x=>x.ProductoId==complement.Id)))
                    throw new InvalidOperationException($"La receta base de {product.Nombre} debe consumirse completa y sin incluir el complemento elegido.");
            }
            if(excluded.Count>0)
            {
                if(lineRecipe is not {Activa:true,Modo:"venta"})
                    throw new InvalidOperationException("Los insumos excluidos no corresponden a una receta activa de preparación por venta.");
                RecetaReglas.ValidarExclusiones(
                    product.Nombre,
                    lineRecipe.Lines.Select(i=>(i.ProductoId,i.Nombre,i.EsOpcional)),
                    excluded);
            }
            if(line.PrecioUnitario<0||decimal.Round(line.PrecioUnitario,2)!=line.PrecioUnitario)throw new InvalidOperationException("El precio unitario debe tener hasta dos decimales.");
            var catalogPrice=CatalogPrice(product,branchMenu.GetValueOrDefault(product.Id));
            var priceException=catalogPrice<=0||(line.PrecioUnitario>0&&line.PrecioUnitario!=catalogPrice);
            var unitPrice=line.GuardarPrecioEnCatalogo&&line.PrecioUnitario>0?line.PrecioUnitario:catalogPrice>0?catalogPrice:line.PrecioUnitario;
            if(unitPrice<=0)throw new InvalidOperationException($"Indica un precio de venta válido para {product.Nombre}.");
            var lineMissing=new List<PosFaltante>();
            var plan=new LineaPlan(product,line.Cantidad,unitPrice,Round(unitPrice*line.Cantidad),[],lineMissing,priceException,line.GuardarPrecioEnCatalogo,excluded,complement);
            linePlans.Add(plan);
        }

        var requiresAuthorization=linePlans.Any(p=>p.PrecioExcepcional);
        var authorizedUser=(UsuarioCuenta?)null;var reason="";
        // Stock and recipe plans are calculated inside this serializable transaction before any row is changed.
        var demandNeeds=new Dictionary<string,decimal>();
        var requiredByLine=new Dictionary<LineaPlan,List<Necesidad>>();
        foreach(var plan in linePlans)
        {
            var recipe=recipes.GetValueOrDefault(plan.Producto.Id);
            var requirements=new List<Necesidad>();
            var incomplete=plan.Producto.Tipo=="Transformado"&&(recipe is null||!recipe.Activa||recipe.Lines.Count==0);
            if(recipe is {Activa:true,Modo:"venta"}&&recipe.Lines.Count>0)
            {
                var excludedSet=plan.Excluidos.ToHashSet(StringComparer.Ordinal);
                foreach(var ingredient in recipe.Lines)
                {
                    if(excludedSet.Contains(ingredient.ProductoId))
                    {
                        var skipped=RoundQty(plan.Cantidad*ingredient.Cantidad/recipe.Rendimiento);
                        var excludedItem=new PosFaltante(plan.Producto.Nombre,ingredient.Nombre,ingredient.Unidad,skipped,0,0,false,false,true);
                        plan.Faltantes.Add(excludedItem);shortages.Add(excludedItem);requiresAuthorization=true;
                    }
                }
                var expanded=RecetaReglas.ExpandirConsumos(expansionNodes[plan.Producto.Id],plan.Cantidad,expansionNodes,excludedSet,redondear:true);
                foreach(var need in expanded)
                    requirements.Add(new Necesidad(need.ProductoId,need.Nombre,need.Unidad,need.Cantidad,need.CostoUnitario,true,false,need.OrigenSubreceta));
            }
            else if(plan.Producto.Tipo!="Transformado"||recipe is {Activa:true,Modo:"produccion"})
            {
                var unitCost=plan.Producto.CostoUnitario>0
                    ? plan.Producto.CostoUnitario
                    : (expansionNodes.TryGetValue(plan.Producto.Id,out var prodNode) ? RecetaReglas.CalcularCostoReceta(prodNode,expansionNodes).CostoUnitario : 0m);
                requirements.Add(new Necesidad(plan.Producto.Id,plan.Producto.Nombre,plan.Producto.Unidad,plan.Cantidad,unitCost,false));
            }
            if(plan.Complemento is { } complement)
                requirements.Add(new Necesidad(complement.Id,complement.Nombre,complement.Unidad,plan.Cantidad,complement.CostoUnitario,false,true));
            requiredByLine[plan]=requirements;
            foreach(var need in requirements)demandNeeds[need.Id]=RoundQty(demandNeeds.GetValueOrDefault(need.Id)+need.Cantidad);
            if(incomplete && !allowNoStock)
            {
                var item=new PosFaltante(plan.Producto.Nombre,!recipes.ContainsKey(plan.Producto.Id)?"Receta no configurada":"Receta pendiente de configurar",plan.Producto.Unidad,plan.Cantidad,0,0,false,true);
                plan.Faltantes.Add(item);shortages.Add(item with{Producto=plan.Producto.Nombre});requiresAuthorization=true;
            }
        }
        var stockIds=allowNoStock ? Array.Empty<string>() : demandNeeds.Keys.ToArray();
        var stockEntities=new Dictionary<string,InventarioExistencia>();
        if(stockIds.Length>0)
        {
            // Lock the catalog rows in a stable order so concurrent sales of the same
            // product cannot both plan against the same stock, including missing stock rows.
            foreach(var id in stockIds.OrderBy(x=>x,StringComparer.Ordinal))
                await db.Productos.FromSqlInterpolated($"SELECT * FROM productos WHERE id={id} FOR UPDATE").FirstOrDefaultAsync(ct);
            var existingStocks=new Dictionary<string,InventarioExistencia>(StringComparer.Ordinal);
            foreach(var id in stockIds.OrderBy(x=>x,StringComparer.Ordinal))
            {
                var stock=await db.ExistenciasInventario.FromSqlInterpolated($"SELECT * FROM inventario_existencias WHERE sucursal_id={opening.SucursalId} AND producto_id={id} FOR UPDATE").FirstOrDefaultAsync(ct);
                if(stock is null)
                {
                    stock=new InventarioExistencia{SucursalId=opening.SucursalId,ProductoId=id,Cantidad=0,UpdatedAt=DateTime.UtcNow};
                    db.ExistenciasInventario.Add(stock);
                }
                existingStocks[id]=stock;
            }
            stockEntities=existingStocks;
            var remaining=existingStocks.ToDictionary(x=>x.Key,x=>RoundQty(x.Value.Cantidad));
            // El combo exige su receta base y el complemento completos, aun si
            // esos mismos productos se usan en otras líneas del pedido.
            var obligatorios=requiredByLine.Where(x=>x.Key.Complemento is not null)
                .SelectMany(x=>x.Value).DistinctBy(x=>x.Id);
            foreach(var need in obligatorios)
                if(remaining[need.Id]<demandNeeds[need.Id])
                    throw new InvalidOperationException($"Existencias insuficientes de {need.Nombre} para completar el pedido.");
            foreach(var plan in linePlans)
            {
                foreach(var need in requiredByLine[plan])
                {
                    var available=remaining.GetValueOrDefault(need.Id);var consumed=RoundQty(Math.Min(available,need.Cantidad));var missing=RoundQty(need.Cantidad-consumed);
                    remaining[need.Id]=RoundQty(available-consumed);
                    if(consumed>0)plan.Consumos.Add(new Insumo(need.Id,need.Nombre,need.Unidad,consumed,need.Costo,need.EsComplemento,need.OrigenSubreceta));
                    if(missing>0)
                    {
                        var label = string.IsNullOrWhiteSpace(need.OrigenSubreceta)
                            ? need.Nombre
                            : $"{need.Nombre} (subreceta {need.OrigenSubreceta})";
                        var miss=new PosFaltante(plan.Producto.Nombre,label,need.Unidad,need.Cantidad,available,missing,false,false);
                        plan.Faltantes.Add(miss);shortages.Add(miss);requiresAuthorization=true;
                    }
                }
            }
        }
        foreach(var plan in linePlans.Where(p=>p.PrecioExcepcional))
        {
            var priceMiss=new PosFaltante(plan.Producto.Nombre,$"Precio asignado en caja (Q {plan.Precio:0.00})",plan.Producto.Unidad,plan.Cantidad,plan.Cantidad,0,true,false);
            plan.Faltantes.Add(priceMiss);shortages.Add(priceMiss);
        }
        if(requiresAuthorization)
        {
            reason=(data.MotivoIncidencia??"").Trim();
            if(reason.Length==0||reason.Length>300)throw new PosConfirmacionRequeridaException(shortages,"Indica un motivo de hasta 300 caracteres para registrar esta excepción.");
            // El precio autorizado queda en el menú de esta sucursal y no altera el catálogo global.
            foreach(var plan in linePlans.Where(p=>p.PrecioExcepcional&&p.GuardarPrecio))
            {
                if(!branchMenu.TryGetValue(plan.Producto.Id,out var menuItem))
                {
                    menuItem=new ProductoMenuSucursal{SucursalId=opening.SucursalId,ProductoId=plan.Producto.Id,Categoria=plan.Producto.Categoria,Vendible=plan.Producto.Vendible,ActualizadoPor=uid,ActualizadoAt=DateTime.UtcNow};
                    db.ProductosMenuSucursal.Add(menuItem);
                    branchMenu[plan.Producto.Id]=menuItem;
                }
                menuItem.PrecioVenta=plan.Precio;menuItem.ActualizadoPor=uid;menuItem.ActualizadoAt=DateTime.UtcNow;
            }
        }
        var subtotal=Round(linePlans.Sum(p=>p.Subtotal));if(subtotal<=0)throw new InvalidOperationException("El total de la venta debe ser mayor que cero.");
        PosDescuentoVerificado? verifiedDiscount=null;
        var discountPct=0m;var discountAmount=0m;var total=subtotal;var isCourtesy=false;
        if(hasDiscountToken)
        {
            if(descuentos is null)throw new InvalidOperationException("El servicio de descuentos no está disponible.");
            verifiedDiscount=await descuentos.ValidarTokenEnCobroAsync(data.DescuentoToken!,opening.SucursalId,opening.Id,ct);
            var calc=ReglasDescuentosPos.Calcular(subtotal,verifiedDiscount.Porcentaje);
            discountPct=calc.Porcentaje;discountAmount=calc.MontoDescuento;total=calc.TotalNeto;isCourtesy=calc.EsCortesia;
        }
        if(!isCourtesy&&data.FormaPago==ReglasDescuentosPos.FormaPagoCortesia)throw new InvalidOperationException("La forma de pago Cortesía solo aplica cuando el descuento es del 100%.");
        var effectivePayment=isCourtesy?ReglasDescuentosPos.FormaPagoCortesia:data.FormaPago;
        PedidoModalidad.ValidarFormaPago(origenPedido, effectivePayment);
        var effectiveCardType=effectivePayment=="Tarjeta"?data.TipoTarjeta:"";
        var effectiveReceived=isCourtesy?0m:data.Recibido;
        if(effectivePayment=="Efectivo"&&(data.Recibido<total||data.Recibido<0||decimal.Round(data.Recibido,2)!=data.Recibido))throw new InvalidOperationException("El monto recibido no cubre la venta.");
        if(!isCourtesy&&effectivePayment!="Efectivo"&&data.Recibido<0)throw new InvalidOperationException("El monto recibido no puede ser negativo.");
        var change=effectivePayment=="Efectivo"?Round(data.Recibido-total):0;var now=DateTime.UtcNow;
        var customer=(data.Cliente??"").Trim();
        var sale=new PosVenta{Id=Guid.NewGuid().ToString(),SucursalId=opening.SucursalId,AperturaId=opening.Id,Estado="Completada",Subtotal=subtotal,Total=total,OrigenPedido=origenPedido,
            Nota=(data.Nota??"").Trim(),FormaPago=effectivePayment,TipoTarjeta=effectiveCardType,Recibido=effectiveReceived,Cambio=change,Cliente=customer.Length>160?customer[..160]:customer,Nit=string.IsNullOrWhiteSpace(data.Nit)?"CF":data.Nit.Trim().ToUpperInvariant(),
            OperacionId=data.OperacionId,CreatedBy=uid,CreatedAt=now,AutorizadoPor=authorizedUser?.Uid,AutorizacionMotivo=reason,
            DescuentoId=verifiedDiscount?.DescuentoId,DescuentoCodigo=verifiedDiscount?.Codigo??"",DescuentoNombre=verifiedDiscount?.Nombre??"",
            DescuentoPorcentaje=discountPct,DescuentoMonto=discountAmount,EsCortesia=isCourtesy,
            DescuentoAutorizadoPor=verifiedDiscount?.AutorizadoPorUid,DescuentoAutorizadoNombre=verifiedDiscount?.AutorizadoPorNombre??"",DescuentoMotivo=verifiedDiscount?.Motivo??""};
        db.PosVentas.Add(sale);
        // Persist the parent row first: the EF model intentionally has no navigation
        // between sales and their lines, while PostgreSQL enforces the FK.
        await db.SaveChangesAsync(ct);
        if(sale.Nit!="CF" && customer.Length>0)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO clientes_nit (nit,nombre) VALUES ({sale.Nit},{customer})
                ON CONFLICT (nit) DO UPDATE SET nombre=EXCLUDED.nombre, actualizado_at=now()
                """,ct);
        // Se fija el comprobante en la misma transacción de la venta. El bloqueo
        // de la regla serializa su contador y la clave de venta evita duplicados.
        var receiptMethod=effectivePayment;
        string selected,selectedBy;
        bool autoPrint;
        if(isCourtesy)
        {
            selected="Ticket";selectedBy="Cortesía";autoPrint=false;
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO comprobante_ventas (venta_id,sucursal_id,metodo,tipo,regla,estado,impresion_automatica) VALUES ({sale.Id},{opening.SucursalId},{receiptMethod},{selected},{selectedBy},{"Interno"},{autoPrint}) ON CONFLICT (venta_id) DO NOTHING",ct);
        }
        else
        {
            const string general="General";
            var rules=await db.ComprobanteReglas.FromSqlInterpolated($"SELECT * FROM comprobante_reglas WHERE sucursal_id={opening.SucursalId} AND (metodo={receiptMethod} OR metodo={general}) ORDER BY metodo FOR UPDATE").ToListAsync(ct);
            var localNow=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("America/Guatemala"));
            var rule=ComprobanteResolver.Elegir(rules,receiptMethod,effectivePayment,localNow);
            selected=ComprobanteResolver.Tipo(rule,data.ComprobanteSolicitado);
            selectedBy=rule?.Metodo??"Predeterminado";
            if(rule is not null)
            {
                rule.Contador++;
                await db.SaveChangesAsync(ct);
            }
            autoPrint=true;
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO comprobante_ventas (venta_id,sucursal_id,metodo,tipo,regla,estado,impresion_automatica) VALUES ({sale.Id},{opening.SucursalId},{receiptMethod},{selected},{selectedBy},{(selected=="FEL"?"PendienteFEL":"Interno")},{autoPrint}) ON CONFLICT (venta_id) DO NOTHING",ct);
        }
        var persistedItems=new List<PosVentaItem>();
        var lotesPorProducto = stockIds.Length == 0 ? null
            : (await LotesProduccion.CargarAsync(db, opening.SucursalId, stockIds, ct))
                .GroupBy(x => x.ProductoId).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        foreach(var plan in linePlans)
        {
            var consumptions = new List<object>();
            decimal lineCost = 0;
            foreach (var consumed in plan.Consumos)
            {
                var stock = stockEntities[consumed.Id];
                var lotes = LotesProduccion.Consumir(lotesPorProducto?.GetValueOrDefault(consumed.Id) ?? [],
                    stock, consumed.Cantidad, consumed.Nombre, false);
                var totalConsumo = lotes.Count == 0 ? consumed.Cantidad * consumed.Costo : lotes.Sum(x => x.Cantidad * x.CostoUnitario);
                var costo = decimal.Round(totalConsumo / consumed.Cantidad, 4, MidpointRounding.AwayFromZero);
                lineCost += totalConsumo;
                consumptions.Add(new { productoId = consumed.Id, cantidad = consumed.Cantidad, costo, origenSubreceta = consumed.OrigenSubreceta, lotes });
                stock.Cantidad = Math.Max(0, RoundQty(stock.Cantidad - consumed.Cantidad));
                stock.UpdatedAt = now;
                db.MovimientosInventario.Add(new InventarioMovimiento
                {
                    Id = Guid.NewGuid().ToString(), SucursalId = opening.SucursalId, ProductoId = consumed.Id,
                    Tipo = "Venta", Cantidad = -consumed.Cantidad, CostoUnitario = costo, Referencia = sale.Id,
                    Observacion = LotesProduccion.AgregarDetalleKardex(consumed.EsComplemento ? $"Complemento de {plan.Producto.Nombre}" :
                        plan.Faltantes.Count > 0 ? $"Venta con incidencia ({reason}): {plan.Producto.Nombre}" :
                        !string.IsNullOrWhiteSpace(consumed.OrigenSubreceta)
                            ? $"Consumo receta: {plan.Producto.Nombre} (subreceta {consumed.OrigenSubreceta})" :
                        requiredByLine[plan].Any(x => x.EsReceta) ? $"Consumo receta: {plan.Producto.Nombre}" : "", lotes),
                    ActorUid = uid, CreatedAt = now
                });
            }
            var cost = plan.Cantidad > 0 ? lineCost / plan.Cantidad : 0;
            if(plan.Faltantes.Count>0&&consumptions.Count==0)consumptions.Add(new{productoId="",cantidad=0m,costo=0m});
            var missing=plan.Faltantes.Select(x=>new{insumoId=x.Insumo,insumo=x.Insumo,unidad=x.Unidad,requerido=x.Requerido,disponible=x.Disponible,
                faltante=x.Faltante,productoFaltante=x.PrecioExcepcional||x.RecetaIncompleta,recetaIncompleta=x.RecetaIncompleta,precioExcepcional=x.PrecioExcepcional}).ToArray();
            var recipe=recipes.GetValueOrDefault(plan.Producto.Id);
            var recipeSnapshot=recipe is {Activa:true} ? recipe.Lines.Select(i=>new { id=i.ProductoId, nombre=i.Nombre, unidad=i.Unidad, cantidad=i.Cantidad/recipe.Rendimiento, excluido=plan.Excluidos.Contains(i.ProductoId), esOpcional=i.EsOpcional, modalidad=i.ModalidadConsumo }).ToArray() : [];
            var item=new PosVentaItem{VentaId=sale.Id,ProductoId=plan.Producto.Id,ProductoNombre=plan.Producto.Nombre,Cantidad=plan.Cantidad,RecetaSnapshot=JsonSerializer.Serialize(recipeSnapshot,JsonOptions),PreparacionSnapshot=recipe is {Activa:true}?recipe.Preparacion:"",
                ComplementoId=plan.Complemento?.Id,ComplementoNombre=plan.Complemento?.Nombre,
                PrecioUnitario=plan.Precio,CostoUnitario=cost,Subtotal=plan.Subtotal,ConsumoSnapshot=JsonSerializer.Serialize(consumptions,JsonOptions),
                FaltantesSnapshot=JsonSerializer.Serialize(missing,JsonOptions),AutorizadoPor=plan.Faltantes.Count>0?authorizedUser?.Uid:null,
                AutorizacionMotivo=plan.Faltantes.Count>0?reason:""};
            persistedItems.Add(item);
            db.PosVentaItems.Add(item);
        }
        if(shortages.Count>0)
        {
            var types=shortages.Select(x=>x.PrecioExcepcional?"Precio excepcional":x.RecetaIncompleta?"Receta pendiente":x.Excluido?"Insumo excluido":"Inventario insuficiente").Distinct().ToArray();
            db.PosIncidencias.Add(new PosIncidencia{Id=Guid.NewGuid().ToString(),VentaId=sale.Id,SucursalId=opening.SucursalId,CajeroUid=uid,
                Tipo=string.Join(", ",types),Detalle=JsonSerializer.Serialize(shortages,JsonOptions),Estado="Pendiente",CreatedAt=now,UpdatedAt=now});
        }
        opening.UpdatedAt=now;
        var discountRef=verifiedDiscount is null?"":!string.IsNullOrWhiteSpace(verifiedDiscount.Codigo)?$"código {verifiedDiscount.Codigo}":$"autorizó {verifiedDiscount.AutorizadoPorNombre}";
        var discountNote=verifiedDiscount is null?"":isCourtesy?$" · Cortesía 100% ({discountRef})":$" · Desc. {discountPct:0.##}% ({discountRef})";
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=opening.SucursalId,Modulo="POS",Accion=isCourtesy?"Registrar cortesía":"Registrar venta",
            Entidad="Venta",EntidadId=sale.Id,Descripcion=$"{(isCourtesy?"Cortesía de caja":"Venta de caja")} · Q {total:0.00} · {sale.FormaPago}{discountNote}",Resultado="Exitoso",
            DatosNuevos=JsonSerializer.Serialize(new{sale.Id,sale.Subtotal,sale.Total,sale.FormaPago,sale.Recibido,sale.Cambio,items=linePlans.Count,incidencias=shortages.Count,ventaSinExistencias=allowNoStock,autorizadoPor=authorizedUser?.Uid,descuentoCodigo=sale.DescuentoCodigo,descuentoPorcentaje=sale.DescuentoPorcentaje,descuentoMonto=sale.DescuentoMonto,esCortesia=sale.EsCortesia,descuentoAutorizadoPor=sale.DescuentoAutorizadoPor,descuentoAutorizadoNombre=sale.DescuentoAutorizadoNombre,descuentoMotivo=sale.DescuentoMotivo},JsonOptions),Ruta="/pos",Ip=ip});
        await db.SaveChangesAsync(ct);
        // Las comandas se crean en la misma transacción que la venta, segmentadas por área de preparación
        // (Cocina predeterminada, Barra de preparación, etc.) y solo para productos configurados para comanda.
        var componentes = await PreparacionCombo.CargarAsync(db, expansionNodes, ct);
        var areas = (await db.AreasPreparacion.AsNoTracking().Where(a => a.Activa).Select(a => a.Id).ToListAsync(ct)).ToHashSet();
        var preparaciones = persistedItems.Zip(linePlans).Where(pair => pair.Second.Producto.RequiereCocina)
            .SelectMany(pair => PreparacionCombo.Distribuir(pair.Second.Producto, pair.First.ProductoNombre,
                pair.First.Cantidad, pair.First.RecetaSnapshot, pair.First.PreparacionSnapshot, componentes,
                expansionNodes, id => recipes.GetValueOrDefault(id)?.Preparacion ?? "", areas, pair.Second.Excluidos.Contains));
        foreach (var grupo in preparaciones.GroupBy(linea => linea.Area))
        {
            var comandaId = Guid.NewGuid().ToString();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO comandas (id, venta_id, sucursal_id, area_preparacion_id, salida_orden)
                SELECT {comandaId}, {sale.Id}, {opening.SucursalId}, {grupo.Key},
                       COALESCE(NULLIF(area.metodo_entrega, ''), cfg.metodo_entrega, 'Pantalla')
                FROM (SELECT 1) base
                LEFT JOIN cocina_configuracion cfg ON cfg.sucursal_id={opening.SucursalId}
                LEFT JOIN area_preparacion_sucursal area ON area.sucursal_id={opening.SucursalId} AND area.area_id={grupo.Key}
                """, ct);
            foreach (var linea in grupo)
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO comanda_items (comanda_id, producto_id, nombre, cantidad, receta_snapshot, preparacion_snapshot, tiempo_estimado_minutos, combo_ref)
                    VALUES ({comandaId}, {linea.Producto.Id}, {linea.Nombre}, {linea.Cantidad}, CAST({linea.Receta} AS jsonb),
                        {linea.Preparacion}, {linea.Producto.TiempoEstimadoMinutos}, {linea.ComboRef})
                    """, ct);
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO comanda_eventos (comanda_id, actor_uid, estado_anterior, estado_nuevo, detalle, created_at)
            SELECT id, {uid}, NULL, 'Pendiente', jsonb_build_object('horaEnvioServidor',true), clock_timestamp()
            FROM comandas WHERE venta_id={sale.Id}
            """, ct);
        if (opcionesTicket?.Habilitado == true)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO pos_tickets_pdf (venta_id) VALUES ({sale.Id})", ct);
        await tx.CommitAsync(ct);
        var lines=persistedItems.Select(ResumenLinea).ToArray();
        return new PosVentaResultado(sale.Id,sale.Numero,total,sale.FormaPago,sale.Recibido,change,sale.Cliente,now,lines,shortages,shortages.Count>0,reason,false,sale.Nota,selected,selected=="FEL"?"PendienteFEL":"Interno",selectedBy,autoPrint,sale.Nit,
            sale.Subtotal,sale.DescuentoPorcentaje,sale.DescuentoMonto,sale.EsCortesia,sale.DescuentoCodigo,sale.DescuentoNombre,sale.DescuentoAutorizadoNombre,sale.DescuentoMotivo,PedidoModalidad.Etiqueta(sale.MesaCodigo,sale.OrigenPedido));
    }

    private async Task<PosVentaResultado> ResultFor(PosVenta sale,CancellationToken ct)
    {
        var items=await db.PosVentaItems.AsNoTracking().Where(i=>i.VentaId==sale.Id).OrderBy(i=>i.Id).ToListAsync(ct);
        var receipt=await db.Database.SqlQuery<ComprobanteMeta>($"SELECT tipo AS \"Tipo\", estado AS \"Estado\", regla AS \"Regla\", impresion_automatica AS \"ImpresionAutomatica\" FROM comprobante_ventas WHERE venta_id={sale.Id}").FirstOrDefaultAsync(ct);
        var faltantes=items.SelectMany(i=>JsonSerializer.Deserialize<List<PosFaltante>>(i.FaltantesSnapshot,JsonOptions)??[]).ToArray();
        return new PosVentaResultado(sale.Id,sale.Numero,sale.Total,sale.FormaPago,sale.Recibido,sale.Cambio,sale.Cliente,sale.CreatedAt,
            items.Select(ResumenLinea).ToArray(),faltantes,faltantes.Length>0,sale.AutorizacionMotivo,true,sale.Nota,receipt?.Tipo??"Ticket",receipt?.Estado??"Interno",receipt?.Regla??"Predeterminado",receipt?.ImpresionAutomatica??false,sale.Nit,
            sale.Subtotal,sale.DescuentoPorcentaje,sale.DescuentoMonto,sale.EsCortesia,sale.DescuentoCodigo,sale.DescuentoNombre,sale.DescuentoAutorizadoNombre,sale.DescuentoMotivo,PedidoModalidad.Etiqueta(sale.MesaCodigo,sale.OrigenPedido));
    }

    private static PosVentaLineaResumen ResumenLinea(PosVentaItem item)
        => new(item.ProductoNombre,item.Cantidad,item.PrecioUnitario,item.Subtotal,item.ComplementoId,item.ComplementoNombre);

    private sealed class ComprobanteMeta
    {
        public string Tipo { get; set; } = "Ticket";
        public string Estado { get; set; } = "Interno";
        public string Regla { get; set; } = "Predeterminado";
        public bool ImpresionAutomatica { get; set; }
    }


    private async Task<Dictionary<string,PosRecipe>> RecipeLines(string[] productIds,CancellationToken ct)
    {
        var result=new Dictionary<string,PosRecipe>(StringComparer.Ordinal);
        if(productIds.Length==0)return result;
        var pending=new HashSet<string>(productIds.Where(x=>!string.IsNullOrWhiteSpace(x)),StringComparer.Ordinal);
        var queried=new HashSet<string>(StringComparer.Ordinal);
        while(pending.Count>0)
        {
            var batch=pending.Where(id=>queried.Add(id)).ToArray();
            pending.Clear();
            if(batch.Length==0)break;
            var rows=await (from recipe in db.Recetas.AsNoTracking()
                            join ingredient in db.RecetaIngredientes.AsNoTracking() on recipe.Id equals ingredient.RecetaId into ingredients
                            from ingredient in ingredients.DefaultIfEmpty()
                            join product in db.Productos.AsNoTracking() on ingredient.ProductoId equals product.Id into products
                            from product in products.DefaultIfEmpty()
                            where recipe.ProductoId != null && batch.Contains(recipe.ProductoId)
                            select new
                            {
                                ProductoId=recipe.ProductoId!,
                                recipe.Nombre,
                                recipe.Activa,
                                recipe.ModoConsumo,
                                recipe.Rendimiento,
                                recipe.Preparacion,
                                IngredientId=ingredient==null?null:ingredient.ProductoId,
                                IngNombre=product==null?"":product.Nombre,
                                Unidad=product==null?"":product.Unidad,
                                Cantidad=ingredient==null?0:ingredient.Cantidad,
                                Costo=product==null?0:product.CostoUnitario,
                                EsOpcional=ingredient!=null&&ingredient.EsOpcional,
                                Modalidad=ingredient==null?RecetaReglas.ModalidadInsumo:ingredient.ModalidadConsumo,
                                Destino = ingredient == null ? "" : ingredient.DestinoCombo
                            })
                .ToListAsync(ct);
            foreach(var row in rows)
            {
                if(!result.TryGetValue(row.ProductoId,out var current))
                {
                    current=new PosRecipe(row.ProductoId,row.Nombre,row.Activa,row.ModoConsumo,row.Rendimiento<=0?1m:row.Rendimiento,row.Preparacion,[]);
                    result[row.ProductoId]=current;
                }
                if(row.IngredientId is not null)
                {
                    current.Lines.Add((row.IngredientId,row.IngNombre,row.Unidad,row.Cantidad,row.Costo,row.EsOpcional,row.Modalidad, row.Destino));
                    if(!queried.Contains(row.IngredientId))
                    {
                        pending.Add(row.IngredientId);
                    }
                }
            }
        }
        return result;
    }

    private static Dictionary<string,RecetaReglas.RecetaExpansionNodo> ToExpansionNodes(IReadOnlyDictionary<string,PosRecipe> recipes) =>
        recipes.ToDictionary(
            kv => kv.Key,
            kv => new RecetaReglas.RecetaExpansionNodo(
                kv.Key,
                kv.Value.Nombre,
                kv.Value.Rendimiento,
                kv.Value.Activa,
                kv.Value.Lines.Select(l => new RecetaReglas.RecetaExpansionLinea(
                    l.ProductoId, l.Nombre, l.Unidad, l.Cantidad, l.Costo, l.Destino.Length > 0 && recipes.TryGetValue(l.ProductoId, out var child) && child.Modo == "venta"
                        ? RecetaReglas.ModalidadSubrecetaMomento : l.ModalidadConsumo, l.EsOpcional, l.Destino)).ToArray()),
            StringComparer.Ordinal);
    public async Task<string> NombrePorNitAsync(string branch,string nit,CancellationToken ct)
    {
        var normalized=(nit??"").Trim().ToUpperInvariant();
        if(string.IsNullOrWhiteSpace(branch)||normalized.Length is <2 or >32||normalized=="CF")return "";
        return await db.PosVentas.AsNoTracking().Where(v=>v.SucursalId==branch&&v.Nit.Trim().ToUpper()==normalized&&v.Cliente.Trim()!="")
            .OrderByDescending(v=>v.CreatedAt).Select(v=>v.Cliente).FirstOrDefaultAsync(ct)??"";
    }
    private sealed record GrupoVisualMeta(string Nombre,string? FotoProductoId,DateTime? FotoActualizadaAt);

    private async Task<(Dictionary<string,GrupoVisualMeta> Meta, IReadOnlyList<PosProductoGrupoItem> PosGroups)> LoadGroupHierarchyAsync(IReadOnlyList<Producto> products,CancellationToken ct)
    {
        ApplyAutomaticPresentationGroups(products);
        var directGroupIds=products.Where(p=>p.GrupoId!=null&&!p.GrupoId.StartsWith("auto:",StringComparison.Ordinal)).Select(p=>p.GrupoId!).Distinct(StringComparer.Ordinal).ToArray();
        var metaResult=new Dictionary<string,GrupoVisualMeta>(StringComparer.Ordinal);
        var posGroups=new List<PosProductoGrupoItem>();

        if(directGroupIds.Length>0)
        {
            var allDbGroups=await db.ProductoGrupos.AsNoTracking()
                .Select(g=>new{g.Id,g.Nombre,g.Categoria,g.GrupoPadreId,g.Orden,g.Activo,g.FotoProductoId})
                .ToListAsync(ct);
            var dbGroupById=allDbGroups.ToDictionary(g=>g.Id,StringComparer.Ordinal);

            // Incluir todos los grupos referenciados por productos visibles y toda su cadena de ancestros activos.
            var neededIds=new HashSet<string>(StringComparer.Ordinal);
            foreach(var gid in directGroupIds)
            {
                var visited=new HashSet<string>(StringComparer.Ordinal);
                var cursor=gid;
                while(!string.IsNullOrWhiteSpace(cursor)&&dbGroupById.TryGetValue(cursor,out var grp)&&visited.Add(cursor))
                {
                    if(!grp.Activo)break;
                    neededIds.Add(cursor);
                    cursor=grp.GrupoPadreId;
                }
            }

            var includedGroups=allDbGroups.Where(g=>neededIds.Contains(g.Id)).ToList();
            var repPhotoIds=includedGroups.Where(g=>!string.IsNullOrWhiteSpace(g.FotoProductoId)).Select(g=>g.FotoProductoId!).Distinct(StringComparer.Ordinal).ToArray();
            var repPhotos=repPhotoIds.Length>0
                ? await db.Productos.AsNoTracking()
                    .Where(p=>repPhotoIds.Contains(p.Id)&&p.FotoActualizadaAt!=null)
                    .ToDictionaryAsync(p=>p.Id,p=>p.FotoActualizadaAt,ct)
                : new Dictionary<string,DateTime?>();

            var byGroup=products.Where(p=>p.GrupoId!=null).GroupBy(p=>p.GrupoId!,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.OrderBy(x=>x.PresentacionOrden).ToList(),StringComparer.Ordinal);
            var childrenByParent=includedGroups
                .Where(g=>!string.IsNullOrWhiteSpace(g.GrupoPadreId)&&neededIds.Contains(g.GrupoPadreId!))
                .GroupBy(g=>g.GrupoPadreId!,StringComparer.Ordinal)
                .ToDictionary(g=>g.Key,g=>g.OrderBy(x=>x.Orden).ThenBy(x=>x.Nombre,StringComparer.OrdinalIgnoreCase).ToList(),StringComparer.Ordinal);

            (string? PhotoId, DateTime? PhotoAt) ResolveGroupPhoto(string gid, HashSet<string> visited)
            {
                if(!visited.Add(gid)||!dbGroupById.TryGetValue(gid,out var g))return (null,null);
                if(!string.IsNullOrWhiteSpace(g.FotoProductoId)&&repPhotos.TryGetValue(g.FotoProductoId!,out var repAt)&&repAt is not null)
                    return (g.FotoProductoId,repAt);
                var direct=byGroup.GetValueOrDefault(gid)?.FirstOrDefault(m=>m.FotoActualizadaAt!=null);
                if(direct is not null)return (direct.Id,direct.FotoActualizadaAt);
                if(childrenByParent.TryGetValue(gid,out var kids))
                {
                    foreach(var kid in kids)
                    {
                        var kidPhoto=ResolveGroupPhoto(kid.Id,visited);
                        if(kidPhoto.PhotoAt is not null)return kidPhoto;
                    }
                }
                return (null,null);
            }

            foreach(var g in includedGroups.OrderBy(x=>x.Orden).ThenBy(x=>x.Nombre,StringComparer.OrdinalIgnoreCase))
            {
                var (photoId,photoAt)=ResolveGroupPhoto(g.Id,new HashSet<string>(StringComparer.Ordinal));
                var effectiveParent=!string.IsNullOrWhiteSpace(g.GrupoPadreId)&&neededIds.Contains(g.GrupoPadreId!) ? g.GrupoPadreId : null;
                metaResult[g.Id]=new GrupoVisualMeta(g.Nombre,photoId,photoAt);
                posGroups.Add(new PosProductoGrupoItem(g.Id,g.Nombre,g.Categoria,effectiveParent,g.Orden,photoId,photoAt));
            }
        }

        foreach(var autoGroup in products.Where(p=>p.GrupoId!=null&&p.GrupoId.StartsWith("auto:",StringComparison.Ordinal)).GroupBy(p=>p.GrupoId!,StringComparer.Ordinal))
        {
            var ordered=autoGroup.OrderBy(x=>x.PresentacionOrden).ToList();
            var chosen=ordered.FirstOrDefault(m=>m.FotoActualizadaAt!=null);
            var baseName=autoGroup.Key.Split(':',4)[^1];
            var cat=ordered[0].Categoria;
            metaResult[autoGroup.Key]=new GrupoVisualMeta(baseName,chosen?.Id,chosen?.FotoActualizadaAt);
            posGroups.Add(new PosProductoGrupoItem(autoGroup.Key,baseName,cat,null,0,chosen?.Id,chosen?.FotoActualizadaAt));
        }

        return (metaResult, posGroups);
    }

    private static void ApplyAutomaticPresentationGroups(IReadOnlyList<Producto> products)
    {
        var candidates=new List<(Producto Product,string Key,string BaseName,string PresName,decimal SortOrder)>();
        foreach(var p in products)
        {
            if(p.GrupoId is not null||p.PresentacionOrden<0||p.Tipo=="Insumo")continue;
            if(!ReglasPresentaciones.IntentarExtraerPresentacion(p.Nombre,out var baseName,out var presName,out var sortOrder))continue;
            var catNorm=ReglasPresentaciones.NormalizarMayusculas(p.Categoria);
            candidates.Add((p,$"auto:{p.Tipo}:{catNorm}:{baseName}",baseName,presName,sortOrder));
        }
        foreach(var cluster in candidates.GroupBy(c=>c.Key,StringComparer.Ordinal))
        {
            var items=cluster.ToList();
            if(items.Count<2)continue;
            if(items.Select(x=>x.PresName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=items.Count)continue;
            var ordered=items.OrderBy(x=>x.SortOrder).ThenBy(x=>x.Product.PrecioVenta).ThenBy(x=>x.Product.Nombre).ToList();
            for(var i=0;i<ordered.Count;i++)
            {
                ordered[i].Product.GrupoId=cluster.Key;
                ordered[i].Product.PresentacionNombre=ordered[i].PresName;
                ordered[i].Product.PresentacionOrden=i+1;
            }
        }
    }

    public static async Task<string> CalcularInventarioVersionAsync(ControlOperativoDbContext db, string sucursalId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sucursalId)) return "";
        var stamp = await db.Database.SqlQuery<string>($"""
            SELECT CONCAT_WS('|',
                COALESCE(EXTRACT(EPOCH FROM (SELECT MAX(updated_at) FROM inventario_existencias WHERE sucursal_id = {sucursalId}))::text, '0'),
                COALESCE(EXTRACT(EPOCH FROM (SELECT MAX(created_at) FROM inventario_movimientos WHERE sucursal_id = {sucursalId}))::text, '0'),
                COALESCE(EXTRACT(EPOCH FROM (SELECT MAX(updated_at) FROM recetas))::text, '0'),
                COALESCE(EXTRACT(EPOCH FROM (SELECT MAX(updated_at) FROM productos))::text, '0'),
                COALESCE(EXTRACT(EPOCH FROM (SELECT MAX(updated_at) FROM producto_grupos))::text, '0'),
                COALESCE(EXTRACT(EPOCH FROM (SELECT MAX(actualizado_at) FROM productos_menu_sucursal WHERE sucursal_id = {sucursalId}))::text, '0'),
                (SELECT md5(COALESCE(jsonb_agg(jsonb_build_array(id,nombre,orden) ORDER BY id)::text, '[]'))
                 FROM categorias_menu_sucursal WHERE sucursal_id = {sucursalId}),
                COALESCE((SELECT CASE WHEN permitir_venta_sin_existencias_pos THEN '1' ELSE '0' END FROM sucursales WHERE id = {sucursalId}), '0')
            ) AS "Value"
            """).FirstOrDefaultAsync(ct);
        return stamp ?? "";
    }

    private static decimal CatalogPrice(Producto product,ProductoMenuSucursal? menu)=>menu?.PrecioVenta??product.PrecioVenta;
    private static PosProductoItem MapProduct(Producto p,decimal stock,PosRecipe? recipe,IReadOnlyDictionary<string,decimal> stocks,IReadOnlyDictionary<string,RecetaReglas.RecetaExpansionNodo> expansionNodes,IReadOnlyDictionary<string,GrupoVisualMeta> groupMeta)
    {
        var pending=p.Tipo=="Transformado"&&(recipe is null||!recipe.Activa||recipe.Lines.Count==0);
        var available=Math.Max(0m,stock);
        IReadOnlyList<PosDisponibilidadFaltante> faltantes=[];
        if(p.Tipo=="Transformado")
        {
            if(pending)
            {
                if(recipe?.Modo!="produccion") available=0m;
                if(available<1m)
                {
                    var motivo = recipe is null
                        ? "Receta no configurada."
                        : !recipe.Activa
                            ? "Receta inactiva (borrador)."
                            : "Receta sin ingredientes configurados.";
                    faltantes = [new PosDisponibilidadFaltante(p.Id, p.Nombre.ToUpperInvariant(), p.Unidad, 1m, RoundQty(available), false, null, null, motivo)];
                }
            }
            else if(recipe!.Modo=="venta")
            {
                if(expansionNodes.TryGetValue(p.Id,out var node))
                {
                    var eval = RecetaReglas.EvaluarDisponibilidad(node, stocks, expansionNodes);
                    available = eval.Disponible;
                    faltantes = eval.Faltantes.Select(f => new PosDisponibilidadFaltante(
                        f.ProductoId, f.Nombre, f.Unidad, f.Requerido, f.Disponible, f.RequiereProduccion, f.OrigenSubreceta, f.DisponibleParaProducir, f.Motivo)).ToArray();
                }
                else
                {
                    available = 0m;
                    faltantes = [new PosDisponibilidadFaltante(p.Id, p.Nombre.ToUpperInvariant(), p.Unidad, 1m, 0m, false, null, null, "Receta no disponible.")];
                }
            }
            else if(recipe.Modo=="produccion" && available<1m)
            {
                decimal? dispProducir = expansionNodes.TryGetValue(p.Id, out var prodNode)
                    ? RecetaReglas.CalcularDisponibilidad(prodNode, stocks, expansionNodes)
                    : null;
                var dispRed = RoundQty(available);
                var motivo = dispProducir is > 0m
                    ? $"Sin existencias producidas de {p.Nombre.ToUpperInvariant()} (disp. {dispRed:0.###} / req. 1 {p.Unidad}; preparar lote: insumos para {dispProducir.Value:0.###})"
                    : $"Sin existencias producidas de {p.Nombre.ToUpperInvariant()} (disp. {dispRed:0.###} / req. 1 {p.Unidad}; requiere producción)";
                faltantes = [new PosDisponibilidadFaltante(p.Id, p.Nombre.ToUpperInvariant(), p.Unidad, 1m, dispRed, true, null, dispProducir, motivo)];
            }
        }
        else if(available<=0m)
        {
            faltantes = [new PosDisponibilidadFaltante(p.Id, p.Nombre.ToUpperInvariant(), p.Unidad, 1m, 0m, false, null, null, $"Sin existencias de {p.Nombre.ToUpperInvariant()} (0 {p.Unidad})")];
        }

        var sample=false;
        if(!string.IsNullOrWhiteSpace(p.CreatedByJson))try{using var doc=JsonDocument.Parse(p.CreatedByJson);sample=doc.RootElement.TryGetProperty("datosPrueba",out var test)&&test.ValueKind==JsonValueKind.True;}catch(JsonException){}
        GrupoVisualMeta? meta=null;
        if(p.GrupoId is not null)groupMeta.TryGetValue(p.GrupoId,out meta);
        var mappedIngredients = recipe is {Activa:true}
            ? recipe.Lines.Select(i =>
            {
                var ingStock = RoundQty(Math.Max(0m, stocks.GetValueOrDefault(i.ProductoId)));
                var hasOwn = expansionNodes.TryGetValue(i.ProductoId, out var ingNode) && ingNode.Activa && ingNode.Lineas.Count > 0;
                decimal? canProduce = hasOwn ? RecetaReglas.CalcularDisponibilidad(ingNode!, stocks, expansionNodes) : null;
                return new PosIngrediente(
                    i.ProductoId,
                    i.Nombre,
                    i.Unidad,
                    i.Cantidad / recipe.Rendimiento,
                    i.EsOpcional,
                    ingStock,
                    i.ModalidadConsumo,
                    hasOwn,
                    canProduce);
            }).ToArray()
            : Array.Empty<PosIngrediente>();

        return new PosProductoItem(p.Id,p.Nombre.ToUpperInvariant(),p.Codigo??"",p.CodigoBarras??"",p.Categoria,p.Unidad,p.Tipo,recipe?.Modo,pending,sample,p.PrecioVenta,p.CostoUnitario,p.StockMinimo,stock,
            Math.Floor(Math.Max(0,available)*1000)/1000,mappedIngredients,recipe is {Activa:true}?recipe.Preparacion:"",p.FotoActualizadaAt,
            p.GrupoId,meta?.Nombre,p.PresentacionNombre,p.PresentacionOrden,meta?.FotoProductoId,meta?.FotoActualizadaAt, RequiereCocina: p.RequiereCocina, FaltantesDisponibilidad: faltantes);
    }
    public async Task<PosAutorizacionResultado> AutorizarExcepcionAsync(PosAutorizacionSolicitud? auth,string branch,string cashierUid,CancellationToken ct,string permisoRequerido)
    {
        if(auth is null)throw new InvalidOperationException("La entrada requiere autorización de un administrador de la sucursal.");
        var motivo=(auth.Motivo??"").Trim();
        if(motivo.Length==0||motivo.Length>300)throw new InvalidOperationException("Indica el motivo de la autorización (hasta 300 caracteres).");
        var user=await ValidateAuthorization(auth with{Usuario=auth.Usuario??"",Motivo=motivo},branch,cashierUid,ct,permisoRequerido);
        return new(user.Uid,motivo);
    }
    private async Task<UsuarioCuenta> ValidateAuthorization(PosAutorizacionSolicitud auth,string branch,string cashierUid,CancellationToken ct,string? permisoRequerido)
    {
        var now=DateTimeOffset.UtcNow;
        if(AuthFailures.TryGetValue(cashierUid,out var failed)&&failed.Intentos>=5&&now-failed.Desde<TimeSpan.FromMinutes(15))throw new UnauthorizedAccessException("Se alcanzó el límite de intentos de autorización. Contacta a administración.");
        // La venta ya abrió su transacción. Guardar la cuenta ahí se revertiría al
        // rechazar la autorización, y SaveChanges también escribiría la venta.
        // Otra conexión confirma solo el bloqueo y deja la venta sin confirmar.
        if(db.Database.CurrentTransaction is not null&&db.Database.GetConnectionString() is {Length:>0} connectionString)
        {
            var options=new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connectionString).Options;
            await using var cuentas=new ControlOperativoDbContext(options);
            return await ApplyAuthorizationAsync(cuentas,auth,branch,cashierUid,now,ct,permisoRequerido);
        }
        return await ApplyAuthorizationAsync(db,auth,branch,cashierUid,now,ct,permisoRequerido);
    }

    private async Task<UsuarioCuenta> ApplyAuthorizationAsync(ControlOperativoDbContext cuentas,PosAutorizacionSolicitud auth,string branch,string cashierUid,DateTimeOffset now,CancellationToken ct,string? permisoRequerido)
    {
        if(!string.IsNullOrWhiteSpace(auth.Pin))return await ApplyPinAuthorizationAsync(cuentas,auth.Pin,branch,cashierUid,now,ct,permisoRequerido);
        var username=auth.Usuario.Trim().ToLowerInvariant();
        var user=await cuentas.Usuarios.FirstOrDefaultAsync(u=>u.Username.ToLower()==username,ct);
        var verification=PasswordHashService.Verify(user??new UsuarioCuenta(),auth.Password,user?.PasswordHash??DummyHash);
        if(user is null)
        {
            RememberCashierFailure(cashierUid,now);
            throw new UnauthorizedAccessException("Credenciales administrativas inválidas o sin acceso a esta sucursal.");
        }
        // El bloqueo de las autorizaciones del POS es independiente del inicio de sesión normal: un cajero que
        // falla aquí frena los intentos contra esa cuenta, pero no la deja fuera de su sesión.
        var utcNow=DateTime.UtcNow;
        if((user.LockedUntil is not null&&user.LockedUntil>utcNow)||(user.PosAuthLockedUntil is not null&&user.PosAuthLockedUntil>utcNow))
        {
            RememberCashierFailure(cashierUid,now);
            throw new UnauthorizedAccessException("Se alcanzó el límite de intentos de autorización. Contacta a administración.");
        }
        if(!verification.Valid)
        {
            user.PosAuthFailedAttempts++;
            if(user.PosAuthFailedAttempts>=PosAuthMaxAttempts)
            {
                user.PosAuthFailedAttempts=0;
                user.PosAuthLockedUntil=utcNow.AddMinutes(15);
            }
            await cuentas.SaveChangesAsync(ct);
            RememberCashierFailure(cashierUid,now);
            throw new UnauthorizedAccessException(user.PosAuthLockedUntil is not null&&user.PosAuthLockedUntil>utcNow
                ?"Se alcanzó el límite de intentos de autorización. Contacta a administración."
                :"Credenciales administrativas inválidas.");
        }
        if(user.Disabled)throw new UnauthorizedAccessException("La cuenta del usuario administrador está inactiva. Solicita a administración que la habilite.");
        if(user.Role is not ("admin" or "superadmin"))
            throw new UnauthorizedAccessException("Esta cuenta no tiene un rol habilitado para autorizar operaciones del POS.");
        if(user.MustChangePassword)throw new UnauthorizedAccessException("El administrador debe actualizar su contraseña antes de autorizar operaciones.");
        var inBranch=PuedeAutorizarEnSucursal(user,branch);
        if(!inBranch)throw new UnauthorizedAccessException("El usuario administrador no tiene acceso a esta sucursal.");
        if(!PuedeAutorizarOperacion(user,permisoRequerido))throw new UnauthorizedAccessException(MensajePermisoInsuficiente(permisoRequerido));
        if(verification.NeedsRehash)user.PasswordHash=PasswordHashService.Hash(auth.Password);
        if(verification.NeedsRehash||user.PosAuthFailedAttempts!=0||user.PosAuthLockedUntil is not null)
        {
            user.PosAuthFailedAttempts=0;
            user.PosAuthLockedUntil=null;
            await cuentas.SaveChangesAsync(ct);
        }
        AuthFailures.TryRemove(cashierUid,out _);
        return user;
    }

    // Autorización con el PIN numérico único de un administrador/encargado de la sucursal (o superadmin).
    // Los intentos fallidos se cuentan por cajero con el mismo límite que usuario y contraseña (5 intentos, 15 min).
    private async Task<UsuarioCuenta> ApplyPinAuthorizationAsync(ControlOperativoDbContext cuentas,string pin,string branch,string cashierUid,DateTimeOffset now,CancellationToken ct,string? permisoRequerido)
    {
        pin=pin.Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(pin,@"^\d{4,6}$"))throw new InvalidOperationException("El PIN de administrador tiene de 4 a 6 dígitos.");
        var utcNow=DateTime.UtcNow;
        var candidates=await cuentas.Usuarios.Where(u=>u.PinHash!=null
            &&(u.Role=="superadmin"||u.Role=="admin"||u.Role=="encargado")).ToListAsync(ct);
        if(candidates.Count==0)throw new InvalidOperationException("Ningún administrador o encargado tiene PIN configurado. Asigna un PIN único en Usuarios o en el menú de perfil.");
        UsuarioCuenta? match=null;
        foreach(var candidate in candidates)
        {
            if(PasswordHashService.Verify(candidate,pin,candidate.PinHash).Valid){match=candidate;break;}
        }
        if(match is not null)
        {
            if(match.Disabled)throw new UnauthorizedAccessException("El usuario asociado al PIN está inactivo. Solicita a administración que habilite su cuenta.");
            if((match.LockedUntil is not null&&match.LockedUntil>utcNow)||(match.PosAuthLockedUntil is not null&&match.PosAuthLockedUntil>utcNow))
                throw new UnauthorizedAccessException("El PIN del administrador está temporalmente bloqueado. Contacta a administración.");
            if(!PuedeAutorizarEnSucursal(match,branch))
                throw new UnauthorizedAccessException("El usuario asociado al PIN no tiene acceso a esta sucursal.");
            if(!PuedeAutorizarOperacion(match,permisoRequerido))
                throw new UnauthorizedAccessException(MensajePermisoInsuficiente(permisoRequerido));
            AuthFailures.TryRemove(cashierUid,out _);
            return match;
        }
        RememberCashierFailure(cashierUid,now);
        throw new UnauthorizedAccessException("El PIN es incorrecto o no corresponde a una cuenta autorizada.");
    }

    public static bool PuedeAutorizarOperacion(UsuarioCuenta usuario,string? permisoRequerido)
    {
        if(usuario.Role=="superadmin")return true;
        if(string.IsNullOrWhiteSpace(permisoRequerido))return false;
        if(!usuario.PermisosPersonalizados)return true;
        try
        {
            var permisos=JsonSerializer.Deserialize<string[]>(usuario.PermisosJson,JsonOptions)??[];
            return permisos.Contains(permisoRequerido,StringComparer.Ordinal);
        }
        catch(JsonException){return false;}
    }

    public static bool PuedeAutorizarEnSucursal(UsuarioCuenta usuario,string sucursalId) =>
        usuario.Role=="superadmin"||usuario.SucursalId==sucursalId||TieneAccesoSucursal(usuario.SucursalesAccesoJson,sucursalId);

    private static string MensajePermisoInsuficiente(string? permisoRequerido) => permisoRequerido switch
    {
        "mesas:eliminar"=>"El usuario del PIN no tiene permiso para cancelar artículos o cuentas de mesa.",
        "mesas:editar"=>"El usuario del PIN no tiene permiso para transferir cuentas o editar precios de mesa.",
        "caja:crear"=>"El usuario del PIN no tiene permiso para registrar entradas de caja.",
        _=>"El usuario asociado al PIN no tiene permiso para esta operación."
    };

    private static bool TieneAccesoSucursal(string? sucursalesJson,string branch)
    {
        if(string.IsNullOrWhiteSpace(sucursalesJson)||string.IsNullOrWhiteSpace(branch))return false;
        try
        {
            var list=JsonSerializer.Deserialize<string[]>(sucursalesJson);
            return list is not null&&list.Contains(branch,StringComparer.Ordinal);
        }
        catch(JsonException){return false;}
    }

    private static void RememberCashierFailure(string cashierUid,DateTimeOffset now)=>
        AuthFailures.AddOrUpdate(cashierUid,(now,1),(_,prev)=>now-prev.Desde>=TimeSpan.FromMinutes(15)?(now,1):(prev.Desde,prev.Intentos+1));
    private static decimal Round(decimal value)=>decimal.Round(value,2,MidpointRounding.AwayFromZero);
    private static decimal RoundQty(decimal value)=>decimal.Round(value,3,MidpointRounding.AwayFromZero);
}
