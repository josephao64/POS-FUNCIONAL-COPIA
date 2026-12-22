using System.Text.Json;
using System.Text.Json.Nodes;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class CajaRepository(ControlOperativoDbContext db):ICajaRepository
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<TurnoCajaOpcion>> TurnosAsync(CancellationToken ct)=>
        await db.TurnosCaja.AsNoTracking().Where(t=>t.Activo&&new[]{"dia","noche","dia_completo"}.Contains(t.Id))
            .OrderBy(t=>t.Orden).ThenBy(t=>t.Nombre).Select(t=>new TurnoCajaOpcion(t.Id,t.Nombre,t.Orden)).ToListAsync(ct);

    public async Task<IReadOnlyList<CajaFisicaOpcion>> CajasAsync(string branch,CancellationToken ct)=>
        await (from c in db.CajasFisicas.AsNoTracking() join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
               where c.Activa&&(branch=="all"||c.SucursalId==branch)
               orderby s.Nombre,c.Nombre select new CajaFisicaOpcion(c.Id,c.Nombre,c.Terminal,c.SucursalId,s.Nombre,
                   !db.AperturasCaja.Any(a=>a.CajaId==c.Id&&a.Estado=="Abierto"),
                   db.AperturasCaja.Where(a=>a.CajaId==c.Id&&a.Estado=="Cerrado").OrderByDescending(a=>a.CierreAt).Select(a=>a.Username).FirstOrDefault(),
                   db.AperturasCaja.Where(a=>a.CajaId==c.Id&&a.Estado=="Cerrado").OrderByDescending(a=>a.CierreAt).Select(a=>a.CierreAt).FirstOrDefault())).ToListAsync(ct);

    public async Task<IReadOnlyList<DenominacionEfectivo>> DenominacionesAsync(CancellationToken ct)
    {
        var config=await db.ConfiguracionesArqueoCaja.AsNoTracking().SingleOrDefaultAsync(x=>x.Id=="global",ct);
        if(config is null)return ArqueoEfectivo.DenominacionesBase;
        try
        {
            var configured=JsonSerializer.Deserialize<List<DenominacionEfectivo>>(config.DenominacionesJson,JsonOptions)??[];
            ValidarConfiguracionDenominaciones(configured);
            return configured.OrderBy(x=>x.Tipo=="Billete"?0:1).ThenByDescending(x=>x.Valor).Select(x=>x with{Cantidad=0}).ToArray();
        }
        catch(JsonException){throw new InvalidOperationException("La configuración global de denominaciones no es válida. Contacta al superadministrador.");}
    }

    public async Task GuardarDenominacionesAsync(IReadOnlyList<DenominacionEfectivo> denominations,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        ValidarConfiguracionDenominaciones(denominations);
        var active=denominations.Select(x=>x with{Cantidad=0}).OrderBy(x=>x.Tipo=="Billete"?0:1).ThenByDescending(x=>x.Valor).ToArray();
        var config=await db.ConfiguracionesArqueoCaja.SingleOrDefaultAsync(x=>x.Id=="global",ct);
        if(config is null){config=new ConfiguracionArqueoCaja{Id="global"};db.ConfiguracionesArqueoCaja.Add(config);}
        var old=config.DenominacionesJson;config.DenominacionesJson=JsonSerializer.Serialize(active,JsonOptions);config.UpdatedAt=DateTime.UtcNow;config.UpdatedByUid=uid;
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,Modulo="Caja",Accion="Configurar denominaciones de arqueo",Entidad="Configuración global de caja",EntidadId="global",
            Descripcion="Se actualizaron las denominaciones de efectivo activas para todas las sucursales.",Resultado="Exitoso",DatosAnteriores=old,DatosNuevos=config.DenominacionesJson,Ruta="/caja/configuracion-arqueo/denominaciones",Ip=ip});
        await db.SaveChangesAsync(ct);
    }

    public async Task<string> CrearCajaAsync(string sucursalId,string nombre,string? terminal,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        nombre=nombre.Trim();terminal=string.IsNullOrWhiteSpace(terminal)?null:terminal.Trim();
        if(nombre.Length is <1 or >80)throw new InvalidOperationException("El nombre de la caja debe tener entre 1 y 80 caracteres.");
        if(terminal?.Length>80)throw new InvalidOperationException("El identificador de terminal admite hasta 80 caracteres.");
        if(!await db.Sucursales.AnyAsync(s=>s.Id==sucursalId&&s.Activa,ct))throw new InvalidOperationException("Selecciona una sucursal activa.");
        if(await db.CajasFisicas.AnyAsync(c=>c.SucursalId==sucursalId&&c.Nombre.ToLower()==nombre.ToLower(),ct))throw new InvalidOperationException("Ya existe una caja con ese nombre en la sucursal.");
        var now=DateTime.UtcNow;var box=new CajaFisica{Id=Guid.NewGuid().ToString(),SucursalId=sucursalId,Nombre=nombre,Terminal=terminal,Activa=true,CreatedAt=now,UpdatedAt=now};
        db.CajasFisicas.Add(box);db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=sucursalId,Modulo="Caja",Accion="Registrar caja física",Entidad="Caja física",EntidadId=box.Id,
            Descripcion=$"Se registró la caja {nombre}{(terminal is null?"":$" · terminal {terminal}")}.",Resultado="Exitoso",DatosNuevos=JsonSerializer.Serialize(new{box.Id,box.Nombre,box.Terminal,box.SucursalId}),Ruta="/caja/configuracion-arqueo/cajas",Ip=ip});
        await db.SaveChangesAsync(ct);return box.Id;
    }

    private static void ValidarConfiguracionDenominaciones(IReadOnlyList<DenominacionEfectivo>? configured)
    {
        if(configured is null||configured.Count is <1 or >11)throw new InvalidOperationException("Activa entre 1 y 11 denominaciones.");
        var valid=ArqueoEfectivo.DenominacionesBase.Select(x=>(x.Tipo,x.Valor)).ToHashSet();
        var seen=new HashSet<(string,decimal)>();
        foreach(var item in configured)
            if(item is null||!valid.Contains((item.Tipo,item.Valor))||!seen.Add((item.Tipo,item.Valor)))
                throw new InvalidOperationException("La configuración contiene una denominación no admitida o repetida.");
    }

    public async Task<AperturaCajaItem?> AperturaActivaAsync(string uid,CancellationToken ct)=>
        await (from a in db.AperturasCaja.AsNoTracking()
               join s in db.Sucursales.AsNoTracking() on a.SucursalId equals s.Id
               join t in db.TurnosCaja.AsNoTracking() on a.TurnoId equals t.Id
               where a.UsuarioUid==uid&&a.Estado=="Abierto"
               orderby a.InicioAt descending
               select new AperturaCajaItem(a.Id,a.Fecha,a.SucursalId,s.Nombre,a.TurnoId,t.Nombre,a.UsuarioUid,a.Username,a.InicioAt,a.EfectivoInicial,
                   db.PagosProveedor.Count(p=>p.AperturaId==a.Id&&p.TotalUtilizado>0)+db.GastosTurno.Count(g=>g.AperturaId==a.Id)+db.Compras.Count(c=>c.AperturaId==a.Id&&c.Estado!="Anulada")+db.PosVentas.Count(v=>v.AperturaId==a.Id&&v.Estado=="Completada"),
                   db.CajasFisicas.Where(c=>c.Id==a.CajaId).Select(c=>c.Nombre).FirstOrDefault(),a.ArqueoAperturaJson)).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<AperturaCajaItem>> AbiertasAsync(string branch,CancellationToken ct)=>
        await (from a in db.AperturasCaja.AsNoTracking()
               join s in db.Sucursales.AsNoTracking() on a.SucursalId equals s.Id
               join t in db.TurnosCaja.AsNoTracking() on a.TurnoId equals t.Id
               where a.Estado=="Abierto"&&(branch=="all"||a.SucursalId==branch)
               orderby a.InicioAt
               select new AperturaCajaItem(a.Id,a.Fecha,a.SucursalId,s.Nombre,a.TurnoId,t.Nombre,a.UsuarioUid,a.Username,a.InicioAt,a.EfectivoInicial,
                   db.PagosProveedor.Count(p=>p.AperturaId==a.Id&&p.TotalUtilizado>0)+db.GastosTurno.Count(g=>g.AperturaId==a.Id)+db.Compras.Count(c=>c.AperturaId==a.Id&&c.Estado!="Anulada")+db.PosVentas.Count(v=>v.AperturaId==a.Id&&v.Estado=="Completada"),
                   db.CajasFisicas.Where(c=>c.Id==a.CajaId).Select(c=>c.Nombre).FirstOrDefault(),a.ArqueoAperturaJson)).ToListAsync(ct);

    public async Task<EstadoCaja> EstadoAsync(string branch,bool administrative,CancellationToken ct,string? usuarioUid=null)
    {
        var a=await db.AperturasCaja.AsNoTracking().Where(x=>x.SucursalId==branch&&x.Estado=="Abierto"&&(usuarioUid==null||x.UsuarioUid==usuarioUid)).OrderByDescending(x=>x.InicioAt).FirstOrDefaultAsync(ct);
        if(a is null)return new EstadoCaja(null,null,null,null,0,0,0);
        var payments=db.PagosProveedor.AsNoTracking().Where(p=>p.AperturaId==a.Id&&p.TotalUtilizado>0);
        var movements=await payments.CountAsync(ct)+await db.GastosTurno.CountAsync(g=>g.AperturaId==a.Id,ct)+await db.Compras.CountAsync(k=>k.AperturaId==a.Id&&k.Estado!="Anulada",ct)+await db.PosVentas.CountAsync(v=>v.AperturaId==a.Id&&v.Estado=="Completada",ct);
        var outs=administrative?await payments.Where(p=>p.FormaPago=="Efectivo").Select(p=>(decimal?)p.TotalUtilizado).SumAsync(ct)??0:0;
        var shift=await db.TurnosCaja.AsNoTracking().Where(t=>t.Id==a.TurnoId).Select(t=>t.Nombre).FirstOrDefaultAsync(ct);
        return new EstadoCaja(a.Id,a.Fecha,shift,a.InicioAt,a.EfectivoInicial,outs,movements);
    }

    public async Task<decimal?> FondoAnteriorAsync(string branch,string usuarioUid,CancellationToken ct)
    {
        var totals=await db.CierresCaja.AsNoTracking().Where(c=>c.SucursalId==branch&&c.UsuarioUid==usuarioUid&&c.Estado=="Cerrado")
            .OrderByDescending(c=>c.CierreAt).Select(c=>c.TotalesJson).FirstOrDefaultAsync(ct);
        if(string.IsNullOrWhiteSpace(totals))return null;
        try
        {
            using var doc=JsonDocument.Parse(totals);
            return doc.RootElement.TryGetProperty("dejaEnCaja",out var fund)&&fund.TryGetDecimal(out var amount)?amount:null;
        }
        catch(JsonException){return null;}
    }

    public async Task<string> AbrirAsync(AbrirCajaSolicitud data,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        if(!data.ConfirmoArqueo)throw new InvalidOperationException("Confirma que contaste físicamente el efectivo de apertura.");
        if(data.EfectivoInicial<0||decimal.Round(data.EfectivoInicial,2)!=data.EfectivoInicial)throw new InvalidOperationException("El efectivo inicial debe ser positivo o cero y tener hasta dos decimales.");
        var denominations=await DenominacionesAsync(ct);
        var counted=ValidateCount(data.Denominaciones,denominations);
        if(counted!=data.EfectivoInicial)throw new InvalidOperationException("El monto de apertura debe coincidir con el efectivo contado por denominaciones.");
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-6));
        if(data.Fecha>today)throw new InvalidOperationException("La fecha de apertura no puede ser futura.");
        var branch=await db.Sucursales.AsNoTracking().Where(s=>s.Id==data.SucursalId&&s.Activa).Select(s=>new{s.Id,s.ModalidadCaja}).FirstOrDefaultAsync(ct);
        if(branch is null)throw new InvalidOperationException("La sucursal no está activa.");
        var turnId=branch.ModalidadCaja=="jornada_unica"?"dia_completo":data.TurnoId;
        var turn=await db.TurnosCaja.AsNoTracking().FirstOrDefaultAsync(t=>t.Id==turnId&&t.Activo&&new[]{"dia","noche","dia_completo"}.Contains(t.Id),ct);
        if(turn is null)throw new InvalidOperationException("Selecciona un turno activo.");
        var box=await db.CajasFisicas.AsNoTracking().FirstOrDefaultAsync(c=>c.Id==data.CajaId&&c.SucursalId==data.SucursalId&&c.Activa,ct);
        if(box is null)throw new InvalidOperationException("Selecciona una caja física activa asignada a esta sucursal.");

        // La unicidad por usuario se garantiza en PostgreSQL. ReadCommitted evita
        // conflictos serializables entre aperturas de cajeros distintos.
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted,ct);
        if(await db.AperturasCaja.AnyAsync(a=>a.UsuarioUid==uid&&a.Estado=="Abierto",ct))throw new InvalidOperationException("Ya tienes una caja abierta. Ciérrala antes de abrir otra.");
        var occupied=await db.CierresCaja.AnyAsync(c=>c.UsuarioUid==uid&&c.SucursalId==data.SucursalId&&c.Fecha==data.Fecha&&c.TurnoId==turnId,ct)
            ||await db.AperturasCaja.AnyAsync(a=>a.UsuarioUid==uid&&a.SucursalId==data.SucursalId&&a.Fecha==data.Fecha&&a.TurnoId==turnId&&a.Estado!="Anulada",ct);
        if(occupied)throw new InvalidOperationException("Ya tienes una apertura o cuadre para esa fecha y turno.");
        var now=DateTime.UtcNow;
        var previous=await db.AperturasCaja.AsNoTracking().Where(a=>a.CajaId==box.Id&&a.Estado=="Cerrado")
            .OrderByDescending(a=>a.CierreAt).Select(a=>new{a.Id,a.Username,a.CierreAt}).FirstOrDefaultAsync(ct);
        var opening=new AperturaCaja{Id=Guid.NewGuid().ToString(),Fecha=data.Fecha,SucursalId=data.SucursalId,TurnoId=turnId,CajaId=box.Id,
            RelevoDesdeAperturaId=previous?.Id,UsuarioUid=uid,Username=username,
            InicioAt=now,EfectivoInicial=data.EfectivoInicial,ArqueoAperturaJson=JsonSerializer.Serialize(data.Denominaciones,JsonOptions),Estado="Abierto",CreatedAt=now,UpdatedAt=now};
        db.AperturasCaja.Add(opening);
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=data.SucursalId,Modulo="Caja",Accion="Abrir turno",
            Entidad="Apertura de caja",EntidadId=opening.Id,Descripcion=$"Apertura {turn.Nombre} · efectivo inicial Q {data.EfectivoInicial:0.00}",Resultado="Exitoso",
            DatosNuevos=JsonSerializer.Serialize(new{data.Fecha,data.SucursalId,turnoId=turnId,caja=box.Nombre,entregaDe=previous?.Username,aperturaAnteriorId=previous?.Id,data.EfectivoInicial,denominaciones=data.Denominaciones}),Ruta="/caja/abrir",Ip=ip});
        try{await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return opening.Id;}
        catch(DbUpdateException ex) when(ex.InnerException is PostgresException {SqlState:"23505"})
        {throw new InvalidOperationException("Ya tienes una caja activa. Actualiza la pantalla para ver su estado.");}
    }

    public async Task AnularAsync(string id,string motivo,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        motivo=motivo.Trim();if(motivo.Length is <1 or >300)throw new InvalidOperationException("Indica un motivo de anulación de hasta 300 caracteres.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var opening=await db.AperturasCaja.FirstOrDefaultAsync(a=>a.Id==id,ct);
        if(opening is null)throw new InvalidOperationException("Turno no encontrado.");
        if(opening.Estado!="Abierto")throw new InvalidOperationException("Solo se anulan turnos abiertos.");
        if(await db.PagosProveedor.AnyAsync(p=>p.AperturaId==id,ct)||await db.GastosTurno.AnyAsync(g=>g.AperturaId==id,ct)
            ||await db.EntradasCaja.AnyAsync(e=>e.AperturaId==id,ct)||await db.Compras.AnyAsync(k=>k.AperturaId==id,ct)||await db.PosVentas.AnyAsync(v=>v.AperturaId==id,ct))
            throw new InvalidOperationException("El turno tiene movimientos registrados; debe cerrarse con su cuadre.");
        var previousState=opening.Estado;var now=DateTime.UtcNow;opening.Estado="Anulada";opening.AnuladaAt=now;opening.AnuladaPorJson=JsonSerializer.Serialize(new{uid,username});opening.AnuladaMotivo=motivo;opening.UpdatedAt=now;
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=opening.SucursalId,Modulo="Caja",Accion="Anular turno",
            Entidad="Apertura de caja",EntidadId=opening.Id,Descripcion=motivo,Resultado="Exitoso",DatosAnteriores=JsonSerializer.Serialize(new{estado=previousState}),
            DatosNuevos=JsonSerializer.Serialize(new{estado="Anulada",motivo}),Ruta=$"/caja/turnos/{id}/anular",Ip=ip});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    public async Task<CierreCajaItem> CerrarAsync(CerrarCajaSolicitud request,string uid,string username,string email,string role,string? ip,CancellationToken ct)
    {
        if(request.DejaEnCaja<0||decimal.Round(request.DejaEnCaja,2)!=request.DejaEnCaja)throw new InvalidOperationException("El fondo que dejas en caja debe ser positivo o cero y tener hasta dos decimales.");
        if (request.EfectivoContado is null)
            throw new InvalidOperationException("Registra el efectivo contado antes de cerrar el turno.");
        if(request.EfectivoContado is decimal counted&&(counted<0||decimal.Round(counted,2)!=counted))throw new InvalidOperationException("Revisa el efectivo contado.");
        ValidarFondoContado(request.DejaEnCaja, request.EfectivoContado);
        if(request.TotalFel<0||decimal.Round(request.TotalFel,2)!=request.TotalFel)throw new InvalidOperationException("El total FEL debe ser positivo o cero y tener hasta dos decimales.");
        if(!request.ConfirmoCompras||!request.ConfirmoGastos)throw new InvalidOperationException("Confirma que revisaste las compras y los gastos del turno.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var opening=await db.AperturasCaja.FirstOrDefaultAsync(a=>a.Id==request.AperturaId,ct);
        if(opening is null)throw new InvalidOperationException("No se encontró la apertura de caja.");
        if(opening.Estado!="Abierto")throw new InvalidOperationException("El turno ya está cerrado.");
        if(opening.UsuarioUid!=uid)throw new UnauthorizedAccessException("No puedes cerrar un turno que pertenece a otro usuario.");
        var openingDenominations=JsonSerializer.Deserialize<List<DenominacionEfectivo>>(opening.ArqueoAperturaJson,JsonOptions)??[];
        if(openingDenominations.Count==0)openingDenominations=(await DenominacionesAsync(ct)).ToList();
        if(ValidateCount(request.Denominaciones,openingDenominations)!=request.EfectivoContado)
            throw new InvalidOperationException("El arqueo no coincide con el efectivo contado o con las denominaciones de la apertura.");
        if(await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM borradores_turno WHERE apertura_id={opening.Id}").SingleAsync(ct)>0)
            throw new InvalidOperationException("Confirma o elimina los borradores de compras y gastos antes de cerrar el turno.");
        var pendingTables=await db.CuentasMesa.AsNoTracking()
            .Where(c=>c.SucursalId==opening.SucursalId && c.ResponsableUid==uid && (c.MesaOcupada || (c.MesaId==null && c.Estado=="Abierta")))
            .OrderBy(c=>c.MesaCodigoHistorico)
            .Select(c=>new{c.MesaCodigoHistorico,c.Numero,c.Estado})
            .ToListAsync(ct);
        if(pendingTables.Count>0)
        {
            var sample=string.Join(", ",pendingTables.Take(5).Select(t=>$"Mesa {t.MesaCodigoHistorico} (#{t.Numero}{(t.Estado=="Pagada"?" · por finalizar":"")})"));
            var extra=pendingTables.Count>5?$" y {pendingTables.Count-5} más":"";
            throw new InvalidOperationException($"No puedes cerrar el turno porque tienes {pendingTables.Count} cuenta(s) de mesa activa(s): {sample}{extra}. Cóbralas, finalízalas o transfiérelas a otro cajero con turno abierto.");
        }
        if(await db.CierresCaja.AnyAsync(c=>c.AperturaId==opening.Id,ct))
            throw new InvalidOperationException("Ya existe un cuadre para esta apertura.");

        var sales=db.PosVentas.Where(v=>v.AperturaId==opening.Id&&v.Estado=="Completada");
        var cash=await sales.Where(v=>v.FormaPago=="Efectivo").Select(v=>(decimal?)v.Total).SumAsync(ct)??0;
        var card=await sales.Where(v=>v.FormaPago=="Tarjeta"||v.FormaPago=="Transferencia").Select(v=>(decimal?)v.Total).SumAsync(ct)??0;
        var delivery=await sales.Where(v=>v.FormaPago=="PedidosYa").Select(v=>(decimal?)v.Total).SumAsync(ct)??0;
        var payments=db.PagosProveedor.Where(p=>p.AperturaId==opening.Id);
        var cashOut=await payments.Where(p=>p.FormaPago=="Efectivo").Select(p=>(decimal?)p.TotalUtilizado).SumAsync(ct)??0;
        var purchases=db.Compras.Where(c=>c.AperturaId==opening.Id&&c.Estado!="Anulada");
        var cashPurchases=await purchases.Where(c=>c.Tipo=="Contado"&&c.FormaPago=="Efectivo").Select(c=>(decimal?)c.Total).SumAsync(ct)??0;
        var creditPurchases=await purchases.Where(c=>c.Tipo=="Crédito").Select(c=>(decimal?)c.Total).SumAsync(ct)??0;
        var records=await db.GastosTurno.Where(g=>g.AperturaId==opening.Id).OrderBy(g=>g.CreatedAt).ToListAsync(ct);
        var expenses=records.Select(g=>ParseClone(g.GastoJson)).ToArray();
        var expenseTotal=expenses.Sum(e=>GetDecimal(e,"cantidad"));
        var expenseCash=expenses.Where(e=>GetString(e,"formaPago")=="Efectivo"&&GetString(e,"tipo")!="Pago a proveedor").Sum(e=>GetDecimal(e,"cantidad"));
        var preview=await PosCajaTotales.CalcularAsync(db,opening.Id,uid,ct);
        var expected=preview.EfectivoEsperado;
        decimal? difference=request.EfectivoContado is decimal countedCash?Round(countedCash-expected):null;
        var payable=Round(request.EfectivoContado.Value-request.DejaEnCaja);
        var branch=await db.Sucursales.FirstAsync(s=>s.Id==opening.SucursalId,ct);
        var commissionCard=Round(card*branch.ComisionTarjeta/100m);var commissionDelivery=Round(delivery*branch.ComisionPedidosYa/100m);
        var now=DateTime.UtcNow;var id=Guid.NewGuid().ToString();
        var totals=new{efectivoInicial=opening.EfectivoInicial,arqueoApertura=opening.ArqueoAperturaJson,efectivoContado=request.EfectivoContado,denominacionesCierre=request.Denominaciones,cajaId=opening.CajaId,ventasEfectivoReportadas=cash,tarjetaReportada=card,pedidosYaReportado=delivery,
            ventasEfectivoBase=cash,esperadoSobreSistema=true,diferenciaVentasEfectivo=0m,modoFondo=true,baseLiquidacion="contado",dejaEnCaja=request.DejaEnCaja,efectivoLiquidar=payable,
            ventasReportadas=Round(cash+card+delivery),ventasEfectivo=cash,ventasTarjeta=card,ventasPedidosYa=delivery,ventasTotales=Round(cash+card+delivery),
            totalGastos=Round(expenseTotal),gastosEfectivo=Round(expenseCash),pagosEfectivo=Round(cashOut),comprasContado=Round(cashPurchases),comprasCredito=Round(creditPurchases),
            entradasEfectivo=preview.Entradas,salidasEfectivo=Round(cashOut+preview.GastosEfectivo),efectivoEsperado=expected,diferenciaCaja=difference,faltanteEfectivo=difference is decimal d1?Math.Max(0,-d1):(decimal?)null,sobranteEfectivo=difference is decimal d2?Math.Max(0,d2):(decimal?)null,
            diferenciaTarjeta=(decimal?)null,diferenciaPedidosYa=(decimal?)null,comisionTarjetaPct=branch.ComisionTarjeta,comisionTarjeta=commissionCard,netoTarjeta=Round(card-commissionCard),
            comisionPedidosYaPct=branch.ComisionPedidosYa,comisionPedidosYa=commissionDelivery,netoPedidosYa=Round(delivery-commissionDelivery),netoSobreSistema=true,
            totalFel=request.TotalFel,diferenciaFel=Round(cash+card+delivery-request.TotalFel),felSobreSistema=true,totalGeneral=payable};
        var closure=new CierreCaja{Id=id,Fecha=opening.Fecha,SucursalId=opening.SucursalId,Username=opening.Username,
            CreatedByJson=JsonSerializer.Serialize(new{uid,username,email},JsonOptions),ArqueoJson=JsonSerializer.Serialize(new[]{new{denominaciones=request.Denominaciones,efectivoContado=request.EfectivoContado,efectivoManual=cash,dejaEnCaja=request.DejaEnCaja,tarjeta=card,pedidosYa=delivery,totalFel=request.TotalFel,sinCompras=true,sinGastos=true}},JsonOptions),
            CierreJson=JsonSerializer.Serialize(new[]{new{efectivo=cash,tarjeta=card,pedidosYa=delivery}},JsonOptions),GastosJson=JsonSerializer.Serialize(expenses,JsonOptions),Comentario="",CategoriasJson="[]",FaltantePagado=0,
            KpiDepositosAtSave=payable,ExtrasJson="{}",TotalesJson=JsonSerializer.Serialize(totals,JsonOptions),TotalGeneral=payable,CreatedAt=now,UpdatedAt=now,
            TurnoId=opening.TurnoId,UsuarioUid=opening.UsuarioUid,InicioAt=opening.InicioAt,CierreAt=now,Estado="Cerrado",AperturaId=opening.Id};
        closure.VentasEfectivo=cash;closure.VentasTarjeta=card;closure.VentasPedidosYa=delivery;closure.TotalFel=request.TotalFel;
        closure.ComisionTarjetaMonto=commissionCard;closure.ComisionPedidosYaMonto=commissionDelivery;closure.VentasConfirmadas=true;closure.FelReportado=true;
        db.CierresCaja.Add(closure);
        for(var index=0;index<expenses.Length;index++)
        {
            var item=expenses[index];
            var type=GetString(item,"tipo");
            var amount=0m;
            var hasAmount=item.ValueKind==JsonValueKind.Object&&item.TryGetProperty("cantidad",out var amountElement)
                &&amountElement.ValueKind==JsonValueKind.Number&&amountElement.TryGetDecimal(out amount);
            db.GastosCierre.Add(new GastoCierre
            {
                Id=$"{id}-{index+1}",CierreId=id,SucursalId=opening.SucursalId,Fecha=opening.Fecha,
                Tipo=type,Beneficiario=GetString(item,"beneficiario"),Descripcion=GetString(item,"descripcion"),
                Monto=hasAmount?amount:0m,FormaPago=GetString(item,"formaPago"),
                Calidad=hasAmount&&amount>0&&!string.IsNullOrWhiteSpace(type)?"Completo":"Incompleto",CreatedAt=now
            });
        }
        // The opening and sales reference this closure through foreign keys.
        // Persist the closure first while keeping the entire close in one transaction.
        await db.SaveChangesAsync(ct);
        foreach(var sale in await sales.ToListAsync(ct))sale.CierreId=id;
        foreach(var purchase in await purchases.Where(p=>p.CierreId==null).ToListAsync(ct))purchase.CierreId=id;
        foreach(var payment in await payments.Where(p=>p.OrigenCierreId==null).ToListAsync(ct))payment.OrigenCierreId=id;
        opening.Estado="Cerrado";opening.CierreAt=now;opening.CierreId=id;opening.UpdatedAt=now;
        var prior=await db.CierresCaja.Where(c=>c.SucursalId==opening.SucursalId).Select(c=>(decimal?)c.TotalGeneral).SumAsync(ct)??0;
        branch.ActualizarKpiDepositos(Round(prior+payable));
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=opening.SucursalId,Modulo="Caja",Accion="Cerrar turno",Entidad="Cuadre",EntidadId=id,
            Descripcion=$"Cierre {opening.TurnoId} · ventas Q {Round(cash+card+delivery):0.00} · a liquidar Q {payable:0.00}",Resultado="Exitoso",
            DatosNuevos=JsonSerializer.Serialize(new{id,aperturaId=opening.Id,ventasEfectivo=cash,ventasTarjeta=card,ventasPedidosYa=delivery,efectivoEsperado=expected,request.DejaEnCaja,totalGeneral=payable},JsonOptions),Ruta="/caja/cerrar",Ip=ip});
        AddClosureEvent(id,"cerrado",uid,username,new{ventasEfectivo=cash,ventasTarjeta=card,ventasPedidosYa=delivery,totalFel=request.TotalFel,dejaEnCaja=request.DejaEnCaja,totalGeneral=payable});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        var shift=await db.TurnosCaja.AsNoTracking().Where(t=>t.Id==opening.TurnoId).Select(t=>t.Nombre).FirstOrDefaultAsync(ct)??opening.TurnoId;
        return new CierreCajaItem(id,opening.Fecha,branch.Nombre,shift,opening.Username,"Cerrado",payable,cash,card,delivery,expected,payable,now,difference,opening.SucursalId);
    }

    private static decimal ValidateCount(IReadOnlyList<DenominacionEfectivo>? entered,IReadOnlyList<DenominacionEfectivo> configured)
    {
        if(configured.Count==0)throw new InvalidOperationException("No hay denominaciones configuradas para el arqueo.");
        var permitted=configured.Select(x=>(x.Tipo,x.Valor)).ToHashSet();
        var total=ArqueoEfectivo.Total(entered,permitted);
        if(entered!.Count!=permitted.Count||permitted.Any(key=>entered.Count(x=>x.Tipo==key.Tipo&&x.Valor==key.Valor)!=1))
            throw new InvalidOperationException("Incluye una cantidad para cada denominación activa de la caja.");
        return total;
    }

    public async Task<IReadOnlyList<CierreCajaItem>> CierresAsync(string branch,DateOnly? desde,DateOnly? hasta,CancellationToken ct)
    {
        var query=from c in db.CierresCaja.AsNoTracking() join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
            join t in db.TurnosCaja.AsNoTracking() on c.TurnoId equals t.Id into turns from t in turns.DefaultIfEmpty()
            where branch=="all"||c.SucursalId==branch select new{Cierre=c,Sucursal=s.Nombre,Turno=t==null?c.TurnoId!:t.Nombre};
        if(desde.HasValue)query=query.Where(x=>x.Cierre.Fecha>=desde.Value);if(hasta.HasValue)query=query.Where(x=>x.Cierre.Fecha<=hasta.Value);
        var rows=await query.OrderByDescending(x=>x.Cierre.Fecha).ThenByDescending(x=>x.Cierre.CierreAt).Take(300).ToListAsync(ct);
        return rows.Select(x=>{
            using var doc=JsonDocument.Parse(x.Cierre.TotalesJson);var root=doc.RootElement;
            return new CierreCajaItem(x.Cierre.Id,x.Cierre.Fecha,x.Sucursal,x.Turno??"",x.Cierre.Username,x.Cierre.Estado??"",x.Cierre.TotalGeneral,
                GetDecimal(root,"ventasEfectivo"),GetDecimal(root,"ventasTarjeta"),GetDecimal(root,"ventasPedidosYa"),GetDecimal(root,"efectivoEsperado"),
                root.TryGetProperty("efectivoLiquidar",out var liquidar)&&liquidar.TryGetDecimal(out var value)?value:null,x.Cierre.CierreAt,
                root.TryGetProperty("diferenciaCaja",out var diff)&&diff.TryGetDecimal(out var difference)?difference:null,x.Cierre.SucursalId);
        }).ToArray();
    }

    public async Task<IReadOnlyList<CierreCajaItem>> MisCierresAsync(string uid,CancellationToken ct)
    {
        var rows=await(from c in db.CierresCaja.AsNoTracking() join s in db.Sucursales.AsNoTracking() on c.SucursalId equals s.Id
            join t in db.TurnosCaja.AsNoTracking() on c.TurnoId equals t.Id into turns from t in turns.DefaultIfEmpty()
            where c.UsuarioUid==uid orderby c.Fecha descending,c.CierreAt descending
            select new{Cierre=c,Sucursal=s.Nombre,Turno=t==null?c.TurnoId!:t.Nombre}).Take(100).ToListAsync(ct);
        return rows.Select(x=>{
            using var doc=JsonDocument.Parse(x.Cierre.TotalesJson);var root=doc.RootElement;
            return new CierreCajaItem(x.Cierre.Id,x.Cierre.Fecha,x.Sucursal,x.Turno??"",x.Cierre.Username,x.Cierre.Estado??"",x.Cierre.TotalGeneral,
                GetDecimal(root,"ventasEfectivo"),GetDecimal(root,"ventasTarjeta"),GetDecimal(root,"ventasPedidosYa"),GetDecimal(root,"efectivoEsperado"),
                root.TryGetProperty("efectivoLiquidar",out var cash)&&cash.TryGetDecimal(out var amount)?amount:null,x.Cierre.CierreAt,
                root.TryGetProperty("diferenciaCaja",out var diff)&&diff.TryGetDecimal(out var difference)?difference:null,x.Cierre.SucursalId);
        }).ToArray();
    }

    public async Task<CierreDetalle?> CierreDetalleAsync(string id,CancellationToken ct)
    {
        var closure=await db.CierresCaja.AsNoTracking().FirstOrDefaultAsync(c=>c.Id==id,ct);if(closure is null)return null;
        var branch=await db.Sucursales.AsNoTracking().Where(s=>s.Id==closure.SucursalId).Select(s=>s.Nombre).FirstOrDefaultAsync(ct)??closure.SucursalId;
        var shift=await db.TurnosCaja.AsNoTracking().Where(t=>t.Id==closure.TurnoId).Select(t=>t.Nombre).FirstOrDefaultAsync(ct)??closure.TurnoId??"";
        using var totals=JsonDocument.Parse(closure.TotalesJson);var t=totals.RootElement;
        var summary=new CierreCajaItem(closure.Id,closure.Fecha,branch,shift,closure.Username,closure.Estado??"",closure.TotalGeneral,
            GetDecimal(t,"ventasEfectivo"),GetDecimal(t,"ventasTarjeta"),GetDecimal(t,"ventasPedidosYa"),GetDecimal(t,"efectivoEsperado"),
            t.TryGetProperty("efectivoLiquidar",out var payable)&&payable.TryGetDecimal(out var amount)?amount:null,closure.CierreAt,
            t.TryGetProperty("diferenciaCaja",out var diff)&&diff.TryGetDecimal(out var difference)?difference:null,closure.SucursalId);
        var compras=await db.Compras.AsNoTracking().Where(p=>p.CierreId==id&&p.Estado!="Anulada").OrderBy(p=>p.CreatedAt).ToListAsync(ct);
        var purchaseIds=compras.Select(p=>p.Id).ToArray();var lines=await db.ItemsCompra.AsNoTracking().Where(i=>purchaseIds.Contains(i.CompraId)).OrderBy(i=>i.Id).ToListAsync(ct);
        var purchaseItems=compras.Select(p=>new CompraCierreItem(p.Id,p.ProveedorNombre,p.Documento,p.Tipo,p.Total,
            lines.Where(i=>i.CompraId==p.Id).Select(i=>new CompraLineaCierreItem(i.Producto,i.Cantidad,i.PrecioUnitario,i.Subtotal)).ToArray())).ToArray();
        var paymentRows=await db.PagosProveedor.AsNoTracking().Where(p=>p.AperturaId==closure.AperturaId).OrderBy(p=>p.CreatedAt).ToListAsync(ct);
        var payments=paymentRows.Select(p=>new PagoCierreItem(p.Id,p.TotalUtilizado,p.FormaPago,PaymentConcept(p.ItemsJson),p.CreatedAt,p.OrigenCierreId==closure.Id)).ToArray();
        var events=await db.EventosCierre.AsNoTracking().Where(e=>e.CierreId==id).OrderByDescending(e=>e.CreatedAt).ThenByDescending(e=>e.Id)
            .Select(e=>new CierreEventoItem(e.Accion,e.ActorNombre,e.DetalleJson,e.CreatedAt)).ToListAsync(ct);
        var corrections=await db.SolicitudesCorreccionCierre.AsNoTracking().Where(s=>s.CierreId==id).OrderByDescending(s=>s.SolicitadoAt).ToListAsync(ct);
        var requests=corrections.Select(s=>new SolicitudCierreItem(s.Id,s.CierreId,s.Motivo,s.Estado,JsonString(s.SolicitadoPorJson,"username"),s.SolicitadoAt,s.ComentarioRespuesta)).ToArray();
        var opening=closure.AperturaId is null?null:await db.AperturasCaja.AsNoTracking().FirstOrDefaultAsync(a=>a.Id==closure.AperturaId,ct);
        var boxName=opening?.CajaId is null?null:await db.CajasFisicas.AsNoTracking().Where(x=>x.Id==opening.CajaId).Select(x=>x.Nombre).FirstOrDefaultAsync(ct);
        AperturaCaja? next=null;
        if(closure.CierreAt is not null)next=await db.AperturasCaja.AsNoTracking().Where(a=>a.SucursalId==closure.SucursalId&&a.UsuarioUid==closure.UsuarioUid&&a.CreatedAt>closure.CierreAt&&a.Id!=closure.AperturaId).OrderBy(a=>a.CreatedAt).FirstOrDefaultAsync(ct);
        return new CierreDetalle(summary,closure.SucursalId,closure.UsuarioUid??"",closure.ArqueoJson,closure.CierreJson,closure.GastosJson,closure.TotalesJson,closure.Comentario,
            opening?.EfectivoInicial??0,closure.InicioAt,closure.SistemaRegistradoPorJson,closure.SistemaRegistradoAt,purchaseItems,payments,events,requests,next?.Fecha,next?.EfectivoInicial,opening?.ArqueoAperturaJson??"[]",boxName);
    }

    public async Task<ConciliacionVentasCierre?> ConciliarVentasCierreAsync(string id, string sucursalId, int pagina, CancellationToken ct)
    {
        const int tamanoPagina = 25;
        var cierre = await db.CierresCaja.AsNoTracking()
            .Where(c => c.Id == id && c.SucursalId == sucursalId)
            .Select(c => new { c.AperturaId, c.Fecha, c.SistemaRegistradoAt, c.VentasEfectivo, c.VentasTarjeta, c.VentasPedidosYa })
            .SingleOrDefaultAsync(ct);
        if (cierre is null) return null;

        var ventas = db.PosVentas.AsNoTracking()
            .Where(v => v.CierreId == id && v.SucursalId == sucursalId && v.Estado == "Completada");
        if (cierre.AperturaId is { } aperturaId)
            ventas = ventas.Where(v => v.AperturaId == aperturaId);

        var resumen = await ventas.GroupBy(v => v.FormaPago)
            .Select(g => new { FormaPago = g.Key, Total = g.Sum(v => v.Total), Cantidad = g.Count() })
            .ToListAsync(ct);
        decimal TotalPorForma(string formaPago) => resumen.SingleOrDefault(v => v.FormaPago == formaPago)?.Total ?? 0m;
        ComparacionVentasCierre[] comparaciones =
        [
            new("Efectivo", TotalPorForma("Efectivo"), cierre.VentasEfectivo),
            new("Tarjeta / transferencia", TotalPorForma("Tarjeta") + TotalPorForma("Transferencia"), cierre.VentasTarjeta),
            new("PedidosYa", TotalPorForma("PedidosYa"), cierre.VentasPedidosYa)
        ];

        var totalTickets = resumen.Sum(v => v.Cantidad);
        var totalPaginas = Math.Max(1, (int)Math.Ceiling((double)totalTickets / tamanoPagina));
        pagina = Math.Clamp(pagina, 1, totalPaginas);
        List<TicketCierreItem> tickets = totalTickets == 0 ? [] : await ventas
            .OrderBy(v => v.CreatedAt).ThenBy(v => v.Numero)
            .Skip((pagina - 1) * tamanoPagina).Take(tamanoPagina)
            .Select(v => new TicketCierreItem(v.Numero, v.CreatedAt, v.FormaPago, v.Total))
            .ToListAsync(ct);

        return new ConciliacionVentasCierre(id, cierre.Fecha, cierre.SistemaRegistradoAt,
            comparaciones, tickets, totalTickets, pagina, totalPaginas);
    }

    public async Task RegistrarSistemaAsync(RegistrarSistemaCierreSolicitud request,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        ValidateAmount(request.Efectivo,"efectivo");ValidateAmount(request.Tarjeta,"tarjeta");ValidateAmount(request.PedidosYa,"PedidosYa");
        if(request.Comentario.Length>1000)throw new InvalidOperationException("La observación admite hasta 1000 caracteres.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var closure=await db.CierresCaja.FirstOrDefaultAsync(c=>c.Id==request.CierreId,ct);if(closure is null)throw new InvalidOperationException("Cuadre no encontrado.");
        if(closure.Estado!="Cerrado")throw new InvalidOperationException("Solo se puede revisar un cuadre cerrado.");
        var oldSystem=JsonNode.Parse(closure.CierreJson) as JsonArray??new JsonArray();var old=oldSystem.FirstOrDefault() as JsonObject??new JsonObject();
        var noChange=NodeDecimal(old,"efectivo")==request.Efectivo&&NodeDecimal(old,"tarjeta")==request.Tarjeta&&NodeDecimal(old,"pedidosYa")==request.PedidosYa;
        var newSystem=new JsonArray(new JsonObject{{"efectivo",JsonValue.Create(request.Efectivo)},{"tarjeta",JsonValue.Create(request.Tarjeta)},{"pedidosYa",JsonValue.Create(request.PedidosYa)}});
        var totals=JsonNode.Parse(closure.TotalesJson) as JsonObject??new JsonObject();
        var expected=Round(NodeDecimal(totals,"efectivoInicial")+request.Efectivo
            +NodeDecimal(totals,"entradasEfectivo")-NodeDecimal(totals,"salidasEfectivo"));
        var counted = NodeDecimalOrNull(totals, "efectivoContado");
        decimal? cashDifference = counted is decimal amount ? Round(amount - expected) : null;
        var floatLeft=NodeDecimal(totals,"dejaEnCaja");
        var payable = Math.Max(0, Round((counted ?? expected) - floatLeft));
        ValidarFondoContado(floatLeft, counted);
        await ValidarLiquidacionAplicadaAsync(closure.Id, payable, ct);
        var branch=await db.Sucursales.FirstAsync(s=>s.Id==closure.SucursalId,ct);var cardFee=Round(request.Tarjeta*branch.ComisionTarjeta/100m);var deliveryFee=Round(request.PedidosYa*branch.ComisionPedidosYa/100m);
        var salesReported=Round(NodeDecimal(totals,"ventasEfectivoReportadas")+NodeDecimal(totals,"tarjetaReportada")+NodeDecimal(totals,"pedidosYaReportado"));
        totals["baseLiquidacion"]=counted is null ? "esperado_historico" : "contado";
        totals["ventasEfectivo"]=request.Efectivo;totals["ventasTarjeta"]=request.Tarjeta;totals["ventasPedidosYa"]=request.PedidosYa;totals["ventasTotales"]=Round(request.Efectivo+request.Tarjeta+request.PedidosYa);
        totals["ventasEfectivoBase"]=request.Efectivo;totals["esperadoSobreSistema"]=true;totals["efectivoEsperado"]=expected;totals["efectivoLiquidar"]=payable;
        totals["diferenciaVentasEfectivo"]=Round(NodeDecimal(totals,"ventasEfectivoReportadas")-request.Efectivo);
        totals["diferenciaCaja"]=cashDifference;
        totals["faltanteEfectivo"]=cashDifference is decimal diff ? Math.Max(0,-diff) : (decimal?)null;
        totals["sobranteEfectivo"]=cashDifference is decimal surplus ? Math.Max(0,surplus) : (decimal?)null;
        totals["diferenciaTarjeta"]=Round(NodeDecimal(totals,"tarjetaReportada")-request.Tarjeta);
        totals["diferenciaPedidosYa"]=Round(NodeDecimal(totals,"pedidosYaReportado")-request.PedidosYa);totals["ventasReportadas"]=salesReported;
        totals["comisionTarjetaPct"]=branch.ComisionTarjeta;totals["comisionTarjeta"]=cardFee;totals["netoTarjeta"]=Round(request.Tarjeta-cardFee);
        totals["comisionPedidosYaPct"]=branch.ComisionPedidosYa;totals["comisionPedidosYa"]=deliveryFee;totals["netoPedidosYa"]=Round(request.PedidosYa-deliveryFee);totals["netoSobreSistema"]=true;
        totals["diferenciaFel"]=Round(request.Efectivo+request.Tarjeta+request.PedidosYa-NodeDecimal(totals,"totalFel"));totals["felSobreSistema"]=true;
        totals["modoFondo"]=true;totals["totalGeneral"]=payable;
        var prior=await db.CierresCaja.Where(c=>c.SucursalId==closure.SucursalId&&c.Id!=closure.Id).Select(c=>(decimal?)c.TotalGeneral).SumAsync(ct)??0;
        closure.CierreJson=newSystem.ToJsonString(JsonOptions);closure.TotalesJson=totals.ToJsonString(JsonOptions);closure.KpiDepositosAtSave=payable;closure.TotalGeneral=payable;
        closure.VentasEfectivo=request.Efectivo;closure.VentasTarjeta=request.Tarjeta;closure.VentasPedidosYa=request.PedidosYa;
        closure.TotalFel=NodeDecimal(totals,"totalFel");closure.ComisionTarjetaMonto=cardFee;closure.ComisionPedidosYaMonto=deliveryFee;closure.VentasConfirmadas=true;
        closure.Comentario=string.IsNullOrWhiteSpace(request.Comentario)?closure.Comentario:request.Comentario.Trim();closure.SistemaRegistradoPorJson=JsonSerializer.Serialize(new{uid,username},JsonOptions);closure.SistemaRegistradoAt=DateTime.UtcNow;closure.UpdatedAt=DateTime.UtcNow;
        branch.ActualizarKpiDepositos(Round(prior+closure.TotalGeneral));
        if(!noChange)AddClosureEvent(closure.Id,"sistema_registrado",uid,username,new{anterior=old,nuevo=new{request.Efectivo,request.Tarjeta,request.PedidosYa}});
        db.Bitacora.Add(new BitacoraEvento{UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=closure.SucursalId,Modulo="Caja",Accion="Revisar venta del sistema",Entidad="Cuadre",EntidadId=closure.Id,
            Descripcion=noChange?"Se actualizaron observaciones administrativas.":"Se registraron los montos verificados del sistema POS.",Resultado="Exitoso",DatosNuevos=JsonSerializer.Serialize(new{request.Efectivo,request.Tarjeta,request.PedidosYa,request.Comentario}),Ruta=$"/caja/cierres/{closure.Id}",Ip=ip});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    public async Task SolicitarCorreccionAsync(SolicitarCorreccionCierre request,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        var motive=request.Motivo.Trim();if(motive.Length is <1 or >500)throw new InvalidOperationException("Indica el motivo de la corrección (máximo 500 caracteres).");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var closure=await db.CierresCaja.FirstOrDefaultAsync(c=>c.Id==request.CierreId,ct);if(closure is null)throw new InvalidOperationException("Cuadre no encontrado.");
        if(closure.UsuarioUid!=uid)throw new UnauthorizedAccessException("Solo el cajero que registró el cierre puede solicitar una corrección.");
        if(closure.Estado!="Cerrado")throw new InvalidOperationException("El cuadre ya está habilitado o fue corregido.");
        if(await db.SolicitudesCorreccionCierre.AnyAsync(s=>s.CierreId==closure.Id&&(s.Estado=="Pendiente"||s.Estado=="Aprobada"),ct))throw new InvalidOperationException("Ya hay una solicitud activa para este cuadre.");
        var now=DateTime.UtcNow;var solicitation=new SolicitudCorreccionCierre{Id=Guid.NewGuid().ToString(),CierreId=closure.Id,SucursalId=closure.SucursalId,Motivo=motive,
            Estado="Pendiente",SolicitadoPorJson=JsonSerializer.Serialize(new{uid,username},JsonOptions),SolicitadoAt=now};db.SolicitudesCorreccionCierre.Add(solicitation);
        AddClosureEvent(closure.Id,"correccion_solicitada",uid,username,new{motivo=motive,solicitudId=solicitation.Id});
        AddClosureAudit(closure,uid,username,role,ip,"Solicitar corrección",motive,$"/caja/cierres/{closure.Id}");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    public async Task ResolverCorreccionAsync(ResolverCorreccionCierre request,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        var comment=request.Comentario.Trim();if(!request.Aprobar&&comment.Length==0)throw new InvalidOperationException("Indica el motivo del rechazo.");if(comment.Length>500)throw new InvalidOperationException("El comentario admite hasta 500 caracteres.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var solicitation=await db.SolicitudesCorreccionCierre.FirstOrDefaultAsync(s=>s.Id==request.SolicitudId,ct);if(solicitation is null)throw new InvalidOperationException("Solicitud no encontrada.");
        if(solicitation.CierreId!=request.CierreId)throw new UnauthorizedAccessException("La solicitud no pertenece al cuadre indicado.");
        if(solicitation.Estado!="Pendiente")throw new InvalidOperationException("La solicitud ya fue respondida.");
        var closure=await db.CierresCaja.FirstOrDefaultAsync(c=>c.Id==solicitation.CierreId,ct);if(closure is null)throw new InvalidOperationException("Cuadre no encontrado.");
        if(request.Aprobar&&closure.Estado!="Cerrado")throw new InvalidOperationException("El cuadre ya no está cerrado.");
        solicitation.Estado=request.Aprobar?"Aprobada":"Rechazada";solicitation.RespondidoPorJson=JsonSerializer.Serialize(new{uid,username},JsonOptions);solicitation.RespondidoAt=DateTime.UtcNow;solicitation.ComentarioRespuesta=comment;
        if(request.Aprobar)closure.Estado="Corrección";closure.UpdatedAt=DateTime.UtcNow;
        AddClosureEvent(closure.Id,request.Aprobar?"correccion_aprobada":"correccion_rechazada",uid,username,new{solicitudId=solicitation.Id,comentario=comment});
        AddClosureAudit(closure,uid,username,role,ip,request.Aprobar?"Aprobar corrección":"Rechazar corrección",comment,$"/caja/cierres/{closure.Id}");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    public async Task CorregirCierreAsync(CorregirDatosCierre request,string uid,string username,string role,string? ip,CancellationToken ct)
    {
        if(request.DejaEnCaja<0||decimal.Round(request.DejaEnCaja,2)!=request.DejaEnCaja||request.TotalFel<0||decimal.Round(request.TotalFel,2)!=request.TotalFel)throw new InvalidOperationException("Revisa los montos del cierre.");
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
        var closure=await db.CierresCaja.FirstOrDefaultAsync(c=>c.Id==request.CierreId,ct);if(closure is null)throw new InvalidOperationException("Cuadre no encontrado.");
        if(closure.UsuarioUid!=uid)throw new UnauthorizedAccessException("Solo el cajero que registró el cuadre puede corregirlo.");
        if(closure.Estado!="Corrección")throw new InvalidOperationException("El administrador debe habilitar la corrección antes de editar el cuadre.");
        var solicitation=await db.SolicitudesCorreccionCierre.Where(s=>s.CierreId==closure.Id&&s.Estado=="Aprobada").OrderByDescending(s=>s.SolicitadoAt).FirstOrDefaultAsync(ct);
        if(solicitation is null)throw new InvalidOperationException("No hay una solicitud aprobada para este cuadre.");
        var oldArqueo=JsonNode.Parse(closure.ArqueoJson) as JsonArray??new JsonArray();var before=oldArqueo.FirstOrDefault()?.DeepClone();
        if(oldArqueo.FirstOrDefault() is JsonObject report){report["dejaEnCaja"]=request.DejaEnCaja;report["totalFel"]=request.TotalFel;}
        else oldArqueo.Add(new JsonObject{{"dejaEnCaja",JsonValue.Create(request.DejaEnCaja)},{"totalFel",JsonValue.Create(request.TotalFel)}});
        var totals=JsonNode.Parse(closure.TotalesJson) as JsonObject??new JsonObject();var expected=NodeDecimal(totals,"efectivoEsperado");var payable=Math.Max(0,Round((NodeDecimalOrNull(totals,"efectivoContado") ?? expected)-request.DejaEnCaja));
        ValidarFondoContado(request.DejaEnCaja, NodeDecimalOrNull(totals, "efectivoContado"));
        await ValidarLiquidacionAplicadaAsync(closure.Id, payable, ct);
        totals["baseLiquidacion"]=NodeDecimalOrNull(totals,"efectivoContado") is null ? "esperado_historico" : "contado";
        totals["dejaEnCaja"]=request.DejaEnCaja;totals["efectivoLiquidar"]=payable;totals["diferenciaFel"]=Round(NodeDecimal(totals,"ventasTotales")-request.TotalFel);totals["totalFel"]=request.TotalFel;
        totals["modoFondo"]=true;totals["totalGeneral"]=payable;
        closure.ArqueoJson=oldArqueo.ToJsonString(JsonOptions);closure.TotalesJson=totals.ToJsonString(JsonOptions);closure.KpiDepositosAtSave=payable;closure.TotalGeneral=payable;closure.TotalFel=request.TotalFel;closure.FelReportado=true;
        closure.Estado="Cerrado";closure.UpdatedAt=DateTime.UtcNow;
        solicitation.Estado="Corregida";solicitation.CorregidoPorJson=JsonSerializer.Serialize(new{uid,username},JsonOptions);solicitation.CorregidoAt=DateTime.UtcNow;
        solicitation.CambiosJson=JsonSerializer.Serialize(new{anterior=before,nuevo=oldArqueo.FirstOrDefault()},JsonOptions);
        var prior=await db.CierresCaja.Where(c=>c.SucursalId==closure.SucursalId&&c.Id!=closure.Id).Select(c=>(decimal?)c.TotalGeneral).SumAsync(ct)??0;
        var branch=await db.Sucursales.FirstAsync(s=>s.Id==closure.SucursalId,ct);branch.ActualizarKpiDepositos(Round(prior+closure.TotalGeneral));
        AddClosureEvent(closure.Id,"correccion_guardada",uid,username,new{solicitudId=solicitation.Id,cambios=new{anterior=before,nuevo=oldArqueo.FirstOrDefault()}});
        AddClosureAudit(closure,uid,username,role,ip,"Guardar corrección",$"Fondo Q {request.DejaEnCaja:0.00} · FEL Q {request.TotalFel:0.00}",$"/caja/cierres/{closure.Id}");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    private static void ValidarFondoContado(decimal fondo, decimal? contado)
    {
        if (contado is decimal monto && fondo > monto)
            throw new InvalidOperationException("El fondo que se deja en caja no puede superar el efectivo contado.");
    }

    private async Task ValidarLiquidacionAplicadaAsync(string cierreId, decimal nuevoEfectivo, CancellationToken ct)
    {
        var aplicado = await db.Liquidaciones.Where(x => x.CierreId == cierreId && x.Estado == "Registrado")
            .SumAsync(x => (decimal?)x.Monto, ct) ?? 0m;
        if (nuevoEfectivo < aplicado)
            throw new InvalidOperationException($"El nuevo efectivo a liquidar (Q {nuevoEfectivo:N2}) es menor que el monto ya aplicado (Q {aplicado:N2}). Revisa los movimientos registrados antes de guardar.");
    }

    private void AddClosureEvent(string closureId,string action,string uid,string username,object details)=>db.EventosCierre.Add(new CierreEvento
    {CierreId=closureId,Accion=action,ActorUid=uid,ActorNombre=username,DetalleJson=JsonSerializer.Serialize(details,JsonOptions),CreatedAt=DateTime.UtcNow});
    private void AddClosureAudit(CierreCaja closure,string uid,string username,string role,string? ip,string action,string description,string path)=>db.Bitacora.Add(new BitacoraEvento
    {UsuarioUid=uid,UsuarioNombre=username,Rol=role,SucursalId=closure.SucursalId,Modulo="Caja",Accion=action,Entidad="Cuadre",EntidadId=closure.Id,Descripcion=description,Resultado="Exitoso",Ruta=path,Ip=ip});
    private static decimal NodeDecimal(JsonObject obj,string key)=>NodeDecimalOrNull(obj,key)??0;
    private static decimal? NodeDecimalOrNull(JsonObject obj,string key)=>decimal.TryParse(obj[key]?.ToString(),System.Globalization.NumberStyles.Number,System.Globalization.CultureInfo.InvariantCulture,out var value)?value:null;
    private static string JsonString(string json,string property){using var document=JsonDocument.Parse(json);return GetString(document.RootElement,property);}
    private static string PaymentConcept(string json)
    {
        using var document=JsonDocument.Parse(json);if(document.RootElement.ValueKind!=JsonValueKind.Array)return "";
        return string.Join(" · ",document.RootElement.EnumerateArray().Select(item=>new[]{GetString(item,"categoria"),GetString(item,"descripcion"),GetString(item,"ref")}.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct()).Where(parts=>parts.Any()).Select(parts=>string.Join(" — ",parts)));
    }
    private static void ValidateAmount(decimal value,string field){if(value<0||decimal.Round(value,2)!=value)throw new InvalidOperationException($"El monto de {field} debe ser positivo o cero y tener hasta dos decimales.");}

    private static decimal Round(decimal value)=>decimal.Round(value,2,MidpointRounding.AwayFromZero);
    private static JsonElement ParseClone(string json){using var document=JsonDocument.Parse(json);return document.RootElement.Clone();}
    private static string GetString(JsonElement element,string property)=>element.TryGetProperty(property,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
    private static decimal GetDecimal(JsonElement element,string property)=>element.TryGetProperty(property,out var value)&&value.TryGetDecimal(out var number)?number:0;
}
