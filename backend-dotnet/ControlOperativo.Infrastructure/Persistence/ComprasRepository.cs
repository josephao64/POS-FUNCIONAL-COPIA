using System.Text.Json;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed partial class ComprasRepository(ControlOperativoDbContext db) : IComprasRepository
{
    public async Task<ComprasGastosResumen> ResumenComprasGastosAsync(string branch,DateOnly desde,DateOnly hasta,string? buscar,string tipoMovimiento,CancellationToken ct)
    {
        if(desde>hasta)throw new ArgumentException("El período de consulta no es válido.");
        var term=(buscar??"").Trim();
        var purchasesQuery=db.Compras.AsNoTracking().Where(c=>c.Estado!="Anulada"&&c.Fecha>=desde&&c.Fecha<=hasta&&(branch=="all"||c.SucursalId==branch));
        var purchaseTotal=await purchasesQuery.SumAsync(c=>(decimal?)c.Total,ct)??0m;
        var purchaseCount=await purchasesQuery.CountAsync(ct);
        var adminQuery=db.PagosAdministrativos.AsNoTracking().Where(p=>p.Fecha>=desde&&p.Fecha<=hasta&&p.Monto>0&&(branch=="all"||p.SucursalId==branch));
        var adminTotal=await adminQuery.SumAsync(p=>(decimal?)p.Monto,ct)??0m;
        var adminCount=await adminQuery.CountAsync(ct);
        var closeExpensesQuery=db.GastosCierre.AsNoTracking().Where(g=>g.Fecha>=desde&&g.Fecha<=hasta&&g.Monto>0
            &&!EF.Functions.ILike(g.Tipo,"Pago a proveedor")&&(branch=="all"||g.SucursalId==branch));
        var closeExpenseTotal=await closeExpensesQuery.SumAsync(g=>(decimal?)g.Monto,ct)??0m;
        var closeExpenseCount=await closeExpensesQuery.CountAsync(ct);
        var incompleteCount=await db.GastosCierre.AsNoTracking().CountAsync(g=>g.Fecha>=desde&&g.Fecha<=hasta
            &&g.Calidad=="Incompleto"&&(branch=="all"||g.SucursalId==branch),ct);

        var recentPurchases=tipoMovimiento=="gasto"?[]:await ListarPeriodoAsync(branch,desde,hasta,term,ct);
        var adminRecent=tipoMovimiento=="compra"?[]:await adminQuery
            .Where(p=>term==""||EF.Functions.ILike(p.Tipo,$"%{term}%")||EF.Functions.ILike(p.Beneficiario,$"%{term}%")||EF.Functions.ILike(p.Descripcion,$"%{term}%"))
            .OrderByDescending(p=>p.Fecha).ThenByDescending(p=>p.CreatedAt).Take(100)
            .Select(p=>new GastoMovimientoResumen(p.Fecha,p.SucursalId,p.Tipo,p.Beneficiario,p.Descripcion,p.Monto,"Administrativo",p.CreatedAt)).ToListAsync(ct);
        var closeRecent=tipoMovimiento=="compra"?[]:await closeExpensesQuery
            .Where(g=>term==""||EF.Functions.ILike(g.Tipo,$"%{term}%")||EF.Functions.ILike(g.Beneficiario,$"%{term}%")||EF.Functions.ILike(g.Descripcion,$"%{term}%"))
            .OrderByDescending(g=>g.Fecha).ThenByDescending(g=>g.CreatedAt).Take(100)
            .Select(g=>new GastoMovimientoResumen(g.Fecha,g.SucursalId,g.Tipo,g.Beneficiario,g.Descripcion,g.Monto,"Turno de caja",g.CreatedAt)).ToListAsync(ct);
        var recentExpenses=adminRecent.Concat(closeRecent).OrderByDescending(x=>x.Fecha).ThenByDescending(x=>x.Creado).Take(100).ToArray();
        return new ComprasGastosResumen(purchaseTotal,adminTotal+closeExpenseTotal,purchaseCount,adminCount+closeExpenseCount,
            incompleteCount,recentPurchases,recentExpenses);
    }

    private async Task<IReadOnlyList<CompraResumen>> ListarPeriodoAsync(string branch,DateOnly desde,DateOnly hasta,string term,CancellationToken ct)
    {
        var query=db.Compras.AsNoTracking().Where(c=>c.Fecha>=desde&&c.Fecha<=hasta&&(branch=="all"||c.SucursalId==branch));
        if(term.Length>0)query=query.Where(c=>EF.Functions.ILike(c.ProveedorNombre,$"%{term}%")||EF.Functions.ILike(c.Documento,$"%{term}%"));
        var purchases=await query.OrderByDescending(c=>c.Fecha).ThenByDescending(c=>c.CreatedAt).Take(100)
            .Select(c=>new{c.Id,c.SucursalId,c.ProveedorNombre,c.Documento,c.Fecha,c.Tipo,c.FormaPago,c.Total,c.ArchivoUrl,
                c.Estado,c.AnuladaAt,c.AnuladaPorNombre,c.AnuladaMotivo,c.CuentaPorPagarId,c.AperturaId,c.CierreId,c.PagoId})
            .ToListAsync(ct);
        if(purchases.Count==0)return [];
        var ids=purchases.Select(x=>x.Id).ToArray();
        var accountIds=purchases.Where(x=>x.CuentaPorPagarId!=null).Select(x=>x.CuentaPorPagarId!).Distinct().ToArray();
        var paidAccounts=accountIds.Length==0
            ? new Dictionary<string,decimal>(StringComparer.Ordinal)
            : await db.CuentasPorPagar.AsNoTracking().Where(a=>accountIds.Contains(a.Id)).ToDictionaryAsync(a=>a.Id,a=>a.Pagado,ct);
        var openingIds=purchases.Where(x=>x.AperturaId!=null).Select(x=>x.AperturaId!).Distinct().ToArray();
        var openShiftIds=openingIds.Length==0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await db.AperturasCaja.AsNoTracking().Where(a=>openingIds.Contains(a.Id)&&a.Estado=="Abierto").Select(a=>a.Id).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var lines=await (from item in db.ItemsCompra.AsNoTracking()
                         join product in db.Productos.AsNoTracking() on item.ProductoId equals product.Id into pg
                         from product in pg.DefaultIfEmpty()
                         where ids.Contains(item.CompraId)
                         select new{item.CompraId,Nombre=product==null?"Producto eliminado":product.Nombre,Unidad=product==null?"":product.Unidad,item.Cantidad,item.PrecioUnitario,item.Subtotal})
            .ToListAsync(ct);
        var grouped=lines.GroupBy(x=>x.CompraId).ToDictionary(x=>x.Key,x=>(IReadOnlyList<CompraLineaResumen>)x
            .Select(i=>new CompraLineaResumen(i.Nombre,i.Unidad,i.Cantidad,i.PrecioUnitario,i.Subtotal)).ToArray());
        return purchases.Select(x=>{
            var active=x.Estado!="Anulada";
            var editable=active&&x.Tipo=="Crédito"&&x.CuentaPorPagarId!=null&&x.AperturaId==null&&x.CierreId==null&&x.PagoId==null
                &&x.SucursalId!=UbicacionInventario.BodegaCentralId;
            var hasPayments=x.CuentaPorPagarId!=null&&paidAccounts.GetValueOrDefault(x.CuentaPorPagarId)>0m;
            var shiftClosed=x.CierreId!=null||(x.AperturaId!=null&&!openShiftIds.Contains(x.AperturaId));
            var anulable=active&&!hasPayments&&!shiftClosed;
            return new CompraResumen(x.Id,x.SucursalId,x.ProveedorNombre,x.Documento,x.Fecha,x.Tipo,x.FormaPago,x.Total,
                grouped.GetValueOrDefault(x.Id,Array.Empty<CompraLineaResumen>()).Count,grouped.GetValueOrDefault(x.Id,Array.Empty<CompraLineaResumen>()),x.ArchivoUrl,
                x.Estado,x.AnuladaAt,x.AnuladaPorNombre,x.AnuladaMotivo,editable,anulable);
        }).ToArray();
    }

    private static decimal ReadDecimal(JsonElement item,string property)
    {
        if(!item.TryGetProperty(property,out var value))return 0m;
        if(value.ValueKind==JsonValueKind.Number&&value.TryGetDecimal(out var number))return number;
        return value.ValueKind==JsonValueKind.String&&decimal.TryParse(value.GetString(),System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture,out number)?number:0m;
    }

    private static string ReadString(JsonElement item,string property)=>item.TryGetProperty(property,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";

    public async Task<IReadOnlyList<CompraResumen>> ListarAsync(string branch,CancellationToken ct)
    {
        var purchases=await db.Compras.AsNoTracking().Where(c=>c.Estado!="Anulada"&&(branch=="all"||c.SucursalId==branch))
            .OrderByDescending(c=>c.Fecha).ThenByDescending(c=>c.CreatedAt).Take(100)
            .Select(c=>new{c.Id,c.SucursalId,c.ProveedorNombre,c.Documento,c.Fecha,c.Tipo,c.FormaPago,c.Total,c.ArchivoUrl})
            .ToListAsync(ct);
        if(purchases.Count==0)return [];
        var ids=purchases.Select(x=>x.Id).ToArray();
        var lines=await (from item in db.ItemsCompra.AsNoTracking()
                         join product in db.Productos.AsNoTracking() on item.ProductoId equals product.Id into pg
                         from product in pg.DefaultIfEmpty()
                         where ids.Contains(item.CompraId)
                         select new{item.CompraId,item.Producto,item.Cantidad,item.PrecioUnitario,item.Subtotal,Unidad=product==null?"":product.Unidad})
            .ToListAsync(ct);
        var byPurchase=lines.GroupBy(x=>x.CompraId).ToDictionary(g=>g.Key,g=>(IReadOnlyList<CompraLineaResumen>)g.Select(x=>new CompraLineaResumen(x.Producto,x.Unidad,x.Cantidad,x.PrecioUnitario,x.Subtotal)).ToArray());
        return purchases.Select(c=>new CompraResumen(c.Id,c.SucursalId,c.ProveedorNombre,c.Documento,c.Fecha,c.Tipo,c.FormaPago,c.Total,
            byPurchase.GetValueOrDefault(c.Id)?.Count??0,byPurchase.GetValueOrDefault(c.Id)??[],c.ArchivoUrl)).ToArray();
    }

    public async Task<string> CrearAsync(NuevaCompraDatos data,string uid,string name,string role,string? actorBranch,string? ip,CancellationToken ct)
    {
        var esBodega = UbicacionInventario.EsBodega(data.SucursalId);
        if ((esBodega && role is not ("superadmin" or "inventario")) || (!esBodega && role == "inventario"))
            throw new UnauthorizedAccessException("No tienes permiso para registrar compras en esta ubicación.");
        if (esBodega && data.AperturaId is not null)
            throw new InvalidOperationException("Las compras de bodega no se registran desde una caja de sucursal.");
        var document=(data.Documento??"").Trim();
        var observations=(data.Observaciones??"").Trim();
        if(data.Fecha>FechaOperativa.Hoy)throw new InvalidOperationException("La fecha de compra no puede ser futura.");
        if(data.VencimientoCreditoManual.HasValue&&data.VencimientoCreditoManual.Value<data.Fecha)
            throw new InvalidOperationException("La fecha de vencimiento del crédito no puede ser anterior a la fecha de la compra.");
        if(!string.IsNullOrWhiteSpace(data.ArchivoUrl)&&!System.Text.RegularExpressions.Regex.IsMatch(data.ArchivoUrl,"^/api/data/archivos/[\\w-]+$"))
            throw new InvalidOperationException("El comprobante de compra no es válido.");
        if(data.RecepcionPendiente&&!esBodega)
            throw new InvalidOperationException("La recepción desacoplada aplica únicamente para compras de bodega central.");
        var ubicacionValida = esBodega
            ? await db.Sucursales.AnyAsync(s => s.Id == UbicacionInventario.BodegaCentralId && !s.Activa, ct)
            : await db.Sucursales.AnyAsync(s=>s.Id==data.SucursalId&&s.Activa,ct);
        if(!ubicacionValida)throw new InvalidOperationException("La ubicación de inventario no está disponible.");
        var vendor=string.IsNullOrWhiteSpace(data.ProveedorId)?null:await db.Proveedores.FirstOrDefaultAsync(p=>p.Id==data.ProveedorId&&p.Activo,ct);
        if(!string.IsNullOrWhiteSpace(data.ProveedorId)&&vendor is null)throw new InvalidOperationException("Proveedor no encontrado o deshabilitado.");
        if(data.AperturaId is null&&vendor is null)throw new InvalidOperationException("Selecciona un proveedor.");
        var vendorName=vendor?.Nombre??data.ProveedorNombre?.Trim()??"";
        if(string.IsNullOrWhiteSpace(vendorName))throw new InvalidOperationException("Indica el nombre del proveedor.");
        if(data.Items.Count==0)throw new InvalidOperationException("Agrega por lo menos un producto.");
        if(data.Tipo is not ("Contado" or "Crédito"))throw new InvalidOperationException("Tipo de compra inválido.");
        if(data.Tipo=="Contado"&&!MedioPagoTurno.Contado.Contains(data.FormaPago??""))throw new InvalidOperationException("Selecciona una forma de pago válida.");
        var paymentDetail=data.Tipo=="Contado"?MedioPagoTurno.Detalle(data.FormaPago,data.FormaPagoDetalle):"";
        var productIds=data.Items.Select(x=>x.ProductoId).Distinct().ToArray();
        var catalog=await db.ProductosAdquiribles().Where(p=>productIds.Contains(p.Id)).ToDictionaryAsync(p=>p.Id,ct);
        if(catalog.Count!=productIds.Length)throw new InvalidOperationException("Selecciona únicamente insumos o productos de venta directa activos que se compran a proveedores.");
        if (esBodega && await db.ProductosBodega.CountAsync(x => x.Habilitado && productIds.Contains(x.ProductoId), ct) != productIds.Length)
            throw new InvalidOperationException("Selecciona productos habilitados en Bodega Central.");
        var presIds = esBodega
            ? data.Items.Where(x => x.PresentacionId.HasValue).Select(x => x.PresentacionId!.Value).Distinct().ToArray()
            : [];
        var presCatalog = presIds.Length == 0
            ? new Dictionary<long, InventarioProductoPresentacion>()
            : await db.PresentacionesEmpaque.AsNoTracking()
                .Where(x => presIds.Contains(x.Id) && x.Activa && x.EsCompra)
                .ToDictionaryAsync(x => x.Id, ct);
        decimal total=0;
        var prepared=data.Items.Select(line=>
        {
            if(line.Cantidad<=0||decimal.Round(line.Cantidad,3)!=line.Cantidad||line.PrecioUnitario<0||decimal.Round(line.PrecioUnitario,2)!=line.PrecioUnitario)
                throw new InvalidOperationException("Revisa cantidades (hasta 3 decimales) y precios (hasta 2 decimales).");
            if (esBodega && line.PresentacionId.HasValue
                && presCatalog.TryGetValue(line.PresentacionId.Value, out var presVar) && presVar.ProductoId == line.ProductoId && presVar.ContenidoVariable)
            {
                // Decisión 03: empaque variable. Cantidad = número de empaques; inventario y costo usan el contenido real.
                // El costo unitario se captura por unidad de control y el costo total = contenido real × costo unitario.
                var contenido = (line.ContenidoReal ?? "").Trim();
                if (contenido.Length == 0)
                    throw new InvalidOperationException($"Indica el contenido real total o el contenido de cada empaque de «{presVar.Nombre}».");
                var realTotal = decimal.Round(ReglasBodegaCentral.ContenidoReal(contenido, line.Cantidad), 3, MidpointRounding.AwayFromZero);
                var pesos = contenido.Split(';', StringSplitOptions.TrimEntries);
                var detalle = pesos.Length == line.Cantidad ? string.Join(";", pesos) : "";
                var subtotalVar = decimal.Round(realTotal * line.PrecioUnitario, 2, MidpointRounding.AwayFromZero);
                total += subtotalVar;
                return (line: line with
                {
                    Cantidad = realTotal,
                    PresentacionNombre = presVar.Nombre,
                    CantidadPresentacion = line.Cantidad,
                    FactorConversion = presVar.FactorConversion,
                    ContenidoReal = detalle,
                    ContenidoVariable = true
                }, subtotal: subtotalVar);
            }
            var subtotal=decimal.Round(line.Cantidad*line.PrecioUnitario,2,MidpointRounding.AwayFromZero);
            total+=subtotal;
            if (esBodega && line.PresentacionId.HasValue)
            {
                if (!presCatalog.TryGetValue(line.PresentacionId.Value, out var pres) || pres.ProductoId != line.ProductoId)
                    throw new InvalidOperationException("La presentación de compra seleccionada no corresponde al producto o está inactiva.");
                var qtyBase = ReglasBodegaCentral.ConvertirAUnidadBase(line.Cantidad, pres.FactorConversion);
                var costBase = ReglasBodegaCentral.CalcularCostoUnitarioBase(line.PrecioUnitario, pres.FactorConversion);
                var convertedLine = line with
                {
                    Cantidad = qtyBase,
                    PrecioUnitario = costBase,
                    PresentacionNombre = pres.Nombre,
                    CantidadPresentacion = line.Cantidad,
                    FactorConversion = pres.FactorConversion
                };
                return (line: convertedLine, subtotal);
            }
            return(line,subtotal);
        }).ToArray();
        if (esBodega)
        {
            var enteros = await db.ProductosBodega.Where(x => !x.Fraccionable && productIds.Contains(x.ProductoId)).Select(x => x.ProductoId).ToListAsync(ct);
            if (prepared.Any(x => enteros.Contains(x.line.ProductoId) && x.line.Cantidad % 1m != 0m))
                throw new InvalidOperationException("La compra contiene fracciones de un producto indivisible.");
        }
        if(total<=0)throw new InvalidOperationException("El total de la compra debe ser mayor a cero.");
        var operationId=string.IsNullOrWhiteSpace(data.OperacionId)?null:data.OperacionId.Trim();
        if(operationId is { Length: > 100 })operationId=operationId[..100];

        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        if(operationId is not null&&string.IsNullOrWhiteSpace(data.EditId))
        {
            var existingId=await db.Compras.AsNoTracking()
                .Where(x=>x.OperacionId==operationId&&x.SucursalId==data.SucursalId)
                .Select(x=>x.Id).FirstOrDefaultAsync(ct);
            if(existingId is not null)
            {
                await tx.RollbackAsync(ct);
                return existingId;
            }
        }
        AperturaCaja? opening=null;
        if(data.AperturaId is not null)
        {
            opening=await db.AperturasCaja.FirstOrDefaultAsync(a=>a.Id==data.AperturaId,ct);
            if(opening is null)throw new InvalidOperationException("Apertura no encontrada.");
            if(opening.UsuarioUid!=uid||opening.SucursalId!=data.SucursalId||opening.SucursalId!=actorBranch)throw new UnauthorizedAccessException("No puedes registrar compras en esta caja.");
            if(opening.Estado!="Abierto")throw new InvalidOperationException("El turno ya está cerrado.");
        }
        Compra? oldPurchase=null;string? previousJson=null;
        var adjustedProducts=new HashSet<string>();
        if(!string.IsNullOrWhiteSpace(data.EditId))
        {
            oldPurchase=await db.Compras.SingleOrDefaultAsync(x=>x.Id==data.EditId&&x.AperturaId==data.AperturaId,ct);
            if(opening is null||oldPurchase is null||oldPurchase.CierreId is not null)throw new InvalidOperationException("Solo puedes editar compras de tu turno abierto.");
            if(oldPurchase.Estado=="Anulada")throw new InvalidOperationException("No puedes editar una compra anulada.");
            previousJson=JsonSerializer.Serialize(oldPurchase);
            if(oldPurchase.CuentaPorPagarId is not null)
            {
                // La cuenta sin abonos se reemplaza: total debe ser positivo, así que se elimina en lugar de dejarla en cero.
                var account=await db.CuentasPorPagar.SingleAsync(x=>x.Id==oldPurchase.CuentaPorPagarId,ct);
                if(account.Pagado>0)throw new InvalidOperationException("La factura ya tiene abonos. Requiere revisión administrativa.");
                oldPurchase.CuentaPorPagarId=null;await db.SaveChangesAsync(ct);db.CuentasPorPagar.Remove(account);
            }
            if(oldPurchase.PagoId is not null){var payment=await db.PagosProveedor.SingleAsync(x=>x.Id==oldPurchase.PagoId,ct);payment.TotalUtilizado=0;payment.ItemsJson="[]";}
            var oldItems=await db.ItemsCompra.Where(x=>x.CompraId==oldPurchase.Id).ToListAsync(ct);
            if (esBodega) throw new InvalidOperationException("Las compras facturadas a bodega no se editan desde el registro de sucursales.");
            var lots = await db.LotesSucursal.Where(x => x.CompraId == oldPurchase.Id && !x.Anulado).ToListAsync(ct);
            if (lots.Any(x => x.Disponible < x.CantidadInicial))
                throw new InvalidOperationException("La compra tiene lotes consumidos. Requiere revisión administrativa.");
            foreach (var lote in lots)
            {
                lote.Anulado = true;
                lote.Disponible = 0;
            }
            foreach(var group in oldItems.Where(x=>x.ProductoId!=null&&x.InventarioAplicado).GroupBy(x=>x.ProductoId!))
            {
                var stock=await db.ExistenciasInventario.SingleAsync(x=>x.SucursalId==data.SucursalId&&x.ProductoId==group.Key,ct);
                var restored=stock.Cantidad-group.Sum(x=>x.Cantidad);
                var incoming=data.Items.Where(x=>x.ProductoId==group.Key).Sum(x=>x.Cantidad);
                if(restored+incoming<Math.Min(0,stock.Cantidad))throw new InvalidOperationException("No puedes reducir cantidades que ya se utilizaron o vendieron.");
                stock.Cantidad=restored+incoming;stock.UpdatedAt=DateTime.UtcNow;adjustedProducts.Add(group.Key);
                db.MovimientosInventario.Add(new InventarioMovimiento{Id=Guid.NewGuid().ToString(),SucursalId=data.SucursalId,ProductoId=group.Key,Tipo="Ajuste",Cantidad=-group.Sum(x=>x.Cantidad),CostoUnitario=group.First().PrecioUnitario,Referencia=oldPurchase.Id,Observacion="Reversión por edición de factura",ActorUid=uid,CreatedAt=DateTime.UtcNow});
            }
            db.ItemsCompra.RemoveRange(oldItems);
            await db.SaveChangesAsync(ct);
        }
        var purchaseId=oldPurchase?.Id??Guid.NewGuid().ToString();string? payableId=null;string? paymentId=null;
        DateOnly? creditDueDate=null;
        if(data.Tipo=="Crédito")
        {
            payableId=Guid.NewGuid().ToString();
            creditDueDate=data.VencimientoCreditoManual??(vendor is null?null:data.Fecha.AddDays(vendor.DiasCredito));
            db.CuentasPorPagar.Add(new CuentaPorPagar{Id=payableId,SucursalId=data.SucursalId,Proveedor=vendorName,ProveedorId=vendor?.Id,
                Tipo="compra_credito",Referencia=document,Fecha=data.Fecha,Vencimiento=creditDueDate,
                VencimientoManual=data.VencimientoCreditoManual.HasValue,Total=total,Pagado=0,CreatedBy=uid,UpdatedAt=DateTime.UtcNow});
        }
        else
        {
            paymentId=Guid.NewGuid().ToString();
            var description=$"{vendorName}{(string.IsNullOrWhiteSpace(document)?"":$" · Fact. {document}")}{(paymentDetail.Length>0?$" · Pagado con: {paymentDetail}":"")}";
            db.PagosProveedor.Add(new PagoProveedor{Id=paymentId,Fecha=data.Fecha,SucursalId=data.SucursalId,
                ItemsJson=JsonSerializer.Serialize(new[]{new Dictionary<string,object?>{{"categoria","Compras"},{"descripcion",description},{"monto",total},{"ref",document},{"fileUrl",""}}}),
                TotalUtilizado=total,CreatedByJson=JsonSerializer.Serialize(new{uid,username=name}),UsuarioUid=uid,AperturaId=opening?.Id,TurnoId=opening?.TurnoId,
                CuentaPorPagarId=null,FormaPago=data.FormaPago!});
        }
        await db.SaveChangesAsync(ct);
        var purchase=new Compra{Id=purchaseId,SucursalId=data.SucursalId,AperturaId=opening?.Id,ProveedorId=vendor?.Id,ProveedorNombre=vendorName,
            Documento=document,Fecha=data.Fecha,Tipo=data.Tipo,FormaPago=data.Tipo=="Contado"?data.FormaPago:null,FormaPagoDetalle=paymentDetail,
            Observaciones=observations,Total=total,PagoId=paymentId,CuentaPorPagarId=payableId,CreatedBy=uid,ArchivoUrl=data.ArchivoUrl,
            Estado="Activa",OperacionId=oldPurchase is null?operationId:oldPurchase.OperacionId};
        if(oldPurchase is null)db.Compras.Add(purchase);
        else {purchase.CreatedAt=oldPurchase.CreatedAt;if(string.IsNullOrWhiteSpace(purchase.ArchivoUrl))purchase.ArchivoUrl=oldPurchase.ArchivoUrl;db.Entry(oldPurchase).CurrentValues.SetValues(purchase);}
        // Keep the purchase header in the same transaction, but persist it before
        // its item rows because EF has no configured navigation for this FK.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch(DbUpdateException ex) when(operationId is not null&&ex.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "compras_operacion_id_unico" })
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var racedId=await db.Compras.AsNoTracking().Where(x=>x.OperacionId==operationId&&x.SucursalId==data.SucursalId).Select(x=>x.Id).FirstOrDefaultAsync(ct);
            if(racedId is not null)return racedId;
            throw;
        }

        var nowUtc=DateTime.UtcNow;
        var bodegaMeta=esBodega?new InventarioBodegaCompraMeta
        {
            CompraId=purchaseId,
            EmpresaCompradora=(data.EmpresaCompradora??"").Trim(),
            Moneda="GTQ",
            VencimientoCredito=creditDueDate,
            EstadoRecepcion=data.RecepcionPendiente?"Pendiente":"Completa",
            UpdatedAt=nowUtc
        }:null;
        if(bodegaMeta is not null)db.ComprasBodegaMeta.Add(bodegaMeta);

        var immediateItems=new List<(CompraItem Entity,CompraLineaDatos Line,Producto Product)>(prepared.Length);
        foreach(var(line,subtotal) in prepared)
        {
            var product=catalog[line.ProductoId];
            var applyNow=!esBodega||!data.RecepcionPendiente;
            var itemEntity=new CompraItem{CompraId=purchaseId,Producto=product.Nombre,Cantidad=line.Cantidad,PrecioUnitario=decimal.Round(line.PrecioUnitario,2,MidpointRounding.AwayFromZero),
                Subtotal=subtotal,ProductoId=product.Id,InventarioAplicado=applyNow,
                CostoBaseBodega=esBodega ? line.PrecioUnitario : null,
                PresentacionNombre=(line.PresentacionNombre??"").Trim(),CantidadPresentacion=line.CantidadPresentacion,FactorConversion=line.FactorConversion,
                ContenidoVariable=line.ContenidoVariable,ContenidoRealDetalle=line.ContenidoVariable?(line.ContenidoReal??""):""};
            db.ItemsCompra.Add(itemEntity);
            immediateItems.Add((itemEntity,line,product));

            if (esBodega)
            {
                var bpRow = db.ProductosBodega.Local.FirstOrDefault(x => x.ProductoId == product.Id)
                    ?? await db.ProductosBodega.FirstOrDefaultAsync(x => x.ProductoId == product.Id, ct);
                if (bpRow is not null)
                {
                    if (applyNow && line.PrecioUnitario > 0m) bpRow.CostoUnitarioBodega = decimal.Round(line.PrecioUnitario, 4, MidpointRounding.AwayFromZero);
                    bpRow.UpdatedAt = nowUtc;
                }
                if(applyNow)
                {
                    var stock = db.ExistenciasBodega.Local.FirstOrDefault(x => x.ProductoId == product.Id)
                        ?? await db.ExistenciasBodega.FirstOrDefaultAsync(x => x.ProductoId == product.Id, ct);
                    var before = stock?.Cantidad ?? 0m;
                    if (stock is null) { stock = new InventarioBodegaExistencia { ProductoId = product.Id, UpdatedAt = nowUtc }; db.ExistenciasBodega.Add(stock); }
                    // Costo por ubicación: la compra actualiza el promedio de la parte valorizada de Bodega Central.
                    // Una compra sin precio queda pendiente incluso si ya existe saldo con costo.
                    // Decisión 12: la parte por encargo entra a capas con el costo de esta compra, fuera del promedio ordinario.
                    var cantidadOrdinaria = await BodegaEncargos.IngresarCompraAsync(db, stock, purchaseId, product.Id, line.Cantidad, line.PrecioUnitario,
                        uid, purchaseId, nowUtc, ct);
                    var entrada = cantidadOrdinaria > 0m
                        ? ReglasBodegaCentral.AplicarEntradaCentral(stock, before + (line.Cantidad - cantidadOrdinaria), cantidadOrdinaria, line.PrecioUnitario, pendiente: line.PrecioUnitario <= 0m)
                        : (CostoMovimiento: line.PrecioUnitario, SinCosto: 0m);
                    stock.Cantidad = decimal.Round(before + line.Cantidad, 3, MidpointRounding.AwayFromZero); stock.UpdatedAt = nowUtc;
                    db.MovimientosBodega.Add(new InventarioBodegaMovimiento { ProductoId = product.Id, Tipo = "Compra", Cantidad = line.Cantidad,
                        ExistenciaAnterior = before, ExistenciaPosterior = stock.Cantidad, CostoUnitario = entrada.CostoMovimiento, CantidadSinCosto = entrada.SinCosto,
                        Referencia = purchaseId, Observacion = string.IsNullOrWhiteSpace(document) ? "Compra a proveedor" : $"Factura {document}",
                        PresentacionNombre = (line.PresentacionNombre ?? "").Trim(), CantidadPresentacion = line.CantidadPresentacion, FactorConversion = line.FactorConversion,
                        ActorUid = uid, CreatedAt = nowUtc });
                    if(!string.IsNullOrWhiteSpace(line.CodigoLote)||line.FechaVencimiento.HasValue)
                    {
                        var lotCode=string.IsNullOrWhiteSpace(line.CodigoLote)
                            ?$"L-{data.Fecha:yyyyMMdd}-{purchaseId[..4].ToUpperInvariant()}"
                            :line.CodigoLote.Trim();
                        db.LotesBodega.Add(new InventarioBodegaLote
                        {
                            ProductoId=product.Id,CodigoLote=lotCode,FechaVencimiento=line.FechaVencimiento,
                            CantidadInicial=line.Cantidad,CantidadDisponible=line.Cantidad,CostoUnitario=entrada.CostoMovimiento,
                            CostoPendiente=entrada.SinCosto>0m,
                            CompraId=purchaseId,ActorUid=uid,CreatedAt=nowUtc,UpdatedAt=nowUtc
                        });
                    }
                }
            }
            else
            {
                var stock = db.ExistenciasInventario.Local.FirstOrDefault(x => x.SucursalId == data.SucursalId && x.ProductoId == product.Id)
                    ?? await db.ExistenciasInventario.FirstOrDefaultAsync(x => x.SucursalId == data.SucursalId && x.ProductoId == product.Id, ct);
                if(stock is null){stock=new InventarioExistencia{SucursalId=data.SucursalId,ProductoId=product.Id,Cantidad=0,UpdatedAt=nowUtc};db.ExistenciasInventario.Add(stock);}
                if(!adjustedProducts.Contains(product.Id))stock.Cantidad=decimal.Round(stock.Cantidad+line.Cantidad,3,MidpointRounding.AwayFromZero);stock.UpdatedAt=nowUtc;
                product.CostoUnitario=line.PrecioUnitario;product.UpdatedAt=nowUtc;
                var loteId = Guid.NewGuid().ToString("N");
                db.LotesSucursal.Add(new InventarioSucursalLote
                {
                    Id = loteId, SucursalId = data.SucursalId, ProductoId = product.Id,
                    Codigo = string.IsNullOrWhiteSpace(line.CodigoLote) ? $"C-{data.Fecha:yyyyMMdd}-{loteId[..8]}" : line.CodigoLote.Trim(),
                    FechaIngreso = nowUtc, FechaVencimiento = line.FechaVencimiento, CantidadInicial = line.Cantidad,
                    Disponible = line.Cantidad, CostoUnitario = line.PrecioUnitario, CompraId = purchaseId
                });
            }
        }
        await db.SaveChangesAsync(ct);

        if(esBodega&&!data.RecepcionPendiente)
        {
            var recId=Guid.NewGuid().ToString("N");
            var opId=Guid.NewGuid().ToString("D");
            db.RecepcionesCompraBodega.Add(new InventarioCompraRecepcion
            {
                Id=recId,CompraId=purchaseId,OperacionId=opId,SolicitudHash=$"compra:{purchaseId}:inmediata",
                ActorUid=uid,Observacion=string.IsNullOrWhiteSpace(document)?"Recepción completa al registrar compra":$"Recepción completa Fact. {document}",
                RecibidoAt=nowUtc
            });
            await db.SaveChangesAsync(ct);
            foreach(var(itemEntity,line,_) in immediateItems)
            {
                db.RecepcionesCompraBodegaItems.Add(new InventarioCompraRecepcionItem
                {
                    RecepcionId=recId,CompraItemId=itemEntity.Id,ProductoId=itemEntity.ProductoId!,
                    CantidadRecibida=itemEntity.Cantidad,
                    LoteCodigo=(line.CodigoLote??"").Trim(),FechaVencimiento=line.FechaVencimiento,
                    EmpaquesRecibidos=itemEntity.ContenidoVariable?itemEntity.CantidadPresentacion:null,
                    ContenidoRealDetalle=itemEntity.ContenidoRealDetalle
                });
            }
        }
        else if (!esBodega)
        {
            var savedItems=await db.ItemsCompra.Where(i=>i.CompraId==purchaseId).ToListAsync(ct);
            foreach(var item in savedItems)
                db.MovimientosInventario.Add(new InventarioMovimiento{Id=Guid.NewGuid().ToString(),SucursalId=data.SucursalId,ProductoId=item.ProductoId!,Tipo="Compra",
                    Cantidad=item.Cantidad,CostoUnitario=item.PrecioUnitario,Referencia=purchaseId,Observacion=document,
                    ActorUid=uid,CreatedAt=nowUtc,OrigenItemId=item.Id});
        }
        if(opening is not null)opening.UpdatedAt=nowUtc;
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=name,Rol=role,SucursalId=data.SucursalId,Modulo=opening is null?"Compras":"Caja",Accion=oldPurchase is null?"Crear":"Editar",DatosAnteriores=previousJson,Entidad="Compra",EntidadId=purchaseId,
            Descripcion=$"Compra {data.Tipo.ToLowerInvariant()} a {vendorName}: Q {total:0.00}{(esBodega&&data.RecepcionPendiente?" (pendiente de recepción física)":"")}",Resultado="Exitoso",
            DatosNuevos=JsonSerializer.Serialize(new{proveedorId=vendor?.Id,sucursalId=data.SucursalId,empresaCompradora=(data.EmpresaCompradora??"").Trim(),documento=document,fecha=data.Fecha,tipo=data.Tipo,formaPago=data.Tipo=="Contado"?data.FormaPago:null,formaPagoDetalle=paymentDetail,archivoUrl=data.ArchivoUrl,total,lineas=prepared.Length,payableId,paymentId,recepcionPendiente=data.RecepcionPendiente,vencimientoCredito=creditDueDate}),
            Ruta=esBodega?"/inventario/bodega/compras/nueva":opening is null?"/compras/nueva":"/caja/compras/nueva",Ip=ip});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return purchaseId;
    }
}
