using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

public sealed class ApplicationUser : IdentityUser { }

public sealed class ControlOperativoDbContext(DbContextOptions<ControlOperativoDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    private static readonly HashSet<string> PreserveStringCasing = new(StringComparer.OrdinalIgnoreCase)
    {
        "Role", "Rol", "Estado", "Status", "Resultado", "Tipo", "Prioridad", "Frecuencia", "Visibilidad", "Seguimiento", "ModoConsumo", "ModalidadConsumo", "DestinoCombo",
        "FormaPago", "MetodoPago", "TipoTarjeta", "CreatedBy", "AutorizadoPor", "ModalidadCaja", "Naturaleza", "PagadoPor", "Clase", "Origen", "OrigenPedido", "Fuente",
        "Modulo", "Accion", "Entidad", "Metodo", "Modalidad", "Patron", "Ambiente", "Referencia", "Dashboard", "UsuarioInfile", "LlaveFirmaCifrada", "LlaveCertificacionCifrada", "CredencialesAdicionalesCifradas", "Email", "EmailLower", "UserName",
        "NormalizedUserName", "NormalizedEmail", "PasswordHash", "SecurityStamp",
        "ConcurrencyStamp", "CodigoBarras", "Mime", "Ruta", "Url", "Ip",
        "OrigenTipo", "DestinoTipo", "Criterio", "EstadoRecepcion", "SobranteEstado", "FaltanteResolucion", "Moneda",
        "AnuladoPor", "CanceladoPor", "SolicitadoPor", "RevisadoPor", "EditadoPor", "SobranteResueltoPor", "FaltanteResueltoPor",
        "Forma", "VistaPosDefault", "PoliticaConsumo", "PoliticaLiberacion", "PoliticaCierreTurno", "PoliticaPrecioEnviado",
        "AccionConsumoCancelacion", "UpdatedBy", "MesaNombre", "MesaNombreHistorico", "ZonaNombreHistorico",
        "MesaAnteriorLabel", "MesaNuevaLabel",
        "ImpresoraComanda", "ImpresoraComandaModo", "Impresora", "ImpresoraModo", "MetodoEntrega", "OrigenImpresion", "AreaPreparacionId",
        "DescuentoNombre", "DescuentoAutorizadoPor", "DescuentoAutorizadoNombre", "DescuentoMotivo",
        "AnuladaPorUid", "AnuladaPor", "AnuladaPorNombre", "AnuladaMotivo", "DestinoAnulacion", "MotivoAnulacion", "OperacionId",
        "SubtipoSalida", "ActualizadoPor", "UnidadBase", "UnidadEmpaque", "Abreviatura", "PresentacionNombre"
    };

    public DbSet<EntradaCaja> EntradasCaja => Set<EntradaCaja>();
    public DbSet<EmpresaOrganizacion> Empresas => Set<EmpresaOrganizacion>();
    public DbSet<ComprobanteRegla> ComprobanteReglas => Set<ComprobanteRegla>();
    public DbSet<InfileConfiguracion> InfileConfiguraciones => Set<InfileConfiguracion>();
    public DbSet<Sucursal> Sucursales => Set<Sucursal>();
    public DbSet<UsuarioCuenta> Usuarios => Set<UsuarioCuenta>();
    public DbSet<UsuarioAuditoria> AuditoriaUsuarios => Set<UsuarioAuditoria>();
    public DbSet<BitacoraEvento> Bitacora => Set<BitacoraEvento>();
    public DbSet<Proveedor> Proveedores => Set<Proveedor>();
    public DbSet<ProveedorCuentaBancaria> ProveedoresCuentas => Set<ProveedorCuentaBancaria>();
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<ProductoGrupo> ProductoGrupos => Set<ProductoGrupo>();
    public DbSet<InventarioExistencia> ExistenciasInventario => Set<InventarioExistencia>();
    public DbSet<TomaInventario> TomasInventario => Set<TomaInventario>();
    public DbSet<TomaInventarioItem> TomasInventarioItems => Set<TomaInventarioItem>();
    public DbSet<CategoriaProducto> CategoriasProducto => Set<CategoriaProducto>();
    public Task<List<string>> NombresCategoriasOcultasPosAsync(string sucursalId, CancellationToken ct) =>
        (from o in CategoriasOcultasPos
         join c in CategoriasProducto on o.CategoriaId equals c.Id
         where o.SucursalId == sucursalId
         orderby c.Id
         select c.Nombre.Trim()).ToListAsync(ct);

    public DbSet<CategoriaOcultaPos> CategoriasOcultasPos => Set<CategoriaOcultaPos>();
    public DbSet<CategoriaMenuSucursal> CategoriasMenuSucursal => Set<CategoriaMenuSucursal>();
    public DbSet<ProductoMenuSucursal> ProductosMenuSucursal => Set<ProductoMenuSucursal>();
    public DbSet<InventarioMovimiento> MovimientosInventario => Set<InventarioMovimiento>();
    public DbSet<InventarioMerma> Mermas => Set<InventarioMerma>();
    public DbSet<InventarioCarga> CargasInventario => Set<InventarioCarga>();
    public DbSet<InventarioCargaItem> CargasInventarioItems => Set<InventarioCargaItem>();
    public DbSet<InventarioBodegaExistencia> ExistenciasBodega => Set<InventarioBodegaExistencia>();
    public DbSet<InventarioBodegaEncargoCapa> CapasEncargo => Set<InventarioBodegaEncargoCapa>();
    public DbSet<InventarioBodegaEncargoMovimiento> MovimientosEncargo => Set<InventarioBodegaEncargoMovimiento>();
    public DbSet<InventarioTrasladoItemOrigen> OrigenesTrasladoItem => Set<InventarioTrasladoItemOrigen>();
    public DbSet<InventarioTraslado> TrasladosInventario => Set<InventarioTraslado>();
    public DbSet<InventarioTrasladoItem> TrasladosInventarioItems => Set<InventarioTrasladoItem>();
    public DbSet<InventarioBodegaMovimiento> MovimientosBodega => Set<InventarioBodegaMovimiento>();
    public DbSet<InventarioBodegaCompraMeta> ComprasBodegaMeta => Set<InventarioBodegaCompraMeta>();
    public DbSet<InventarioCompraRecepcion> RecepcionesCompraBodega => Set<InventarioCompraRecepcion>();
    public DbSet<InventarioCompraRecepcionItem> RecepcionesCompraBodegaItems => Set<InventarioCompraRecepcionItem>();
    public DbSet<InventarioBodegaLote> LotesBodega => Set<InventarioBodegaLote>();
    public DbSet<InventarioMinimoUbicacion> MinimosUbicacion => Set<InventarioMinimoUbicacion>();
    public DbSet<InventarioBodegaProducto> ProductosBodega => Set<InventarioBodegaProducto>();
    public DbSet<InventarioBodegaUnidad> UnidadesBodega => Set<InventarioBodegaUnidad>();
    public DbSet<InventarioBodegaCategoria> CategoriasBodega => Set<InventarioBodegaCategoria>();
    public DbSet<InventarioProductoPresentacion> PresentacionesEmpaque => Set<InventarioProductoPresentacion>();
    public DbSet<InventarioPedido> PedidosInventario => Set<InventarioPedido>();
    public DbSet<InventarioPedidoItem> PedidosInventarioItems => Set<InventarioPedidoItem>();
    public DbSet<InventarioTrasladoRecepcion> RecepcionesTraslado => Set<InventarioTrasladoRecepcion>();
    public DbSet<InventarioTrasladoRecepcionItem> RecepcionesTrasladoItems => Set<InventarioTrasladoRecepcionItem>();
    public DbSet<InventarioCreditoConfigSucursal> CreditoInternoConfigs => Set<InventarioCreditoConfigSucursal>();
    public DbSet<InventarioCreditoCargo> CreditoInternoCargos => Set<InventarioCreditoCargo>();
    public DbSet<InventarioCreditoSaldoInicial> CreditoSaldosIniciales => Set<InventarioCreditoSaldoInicial>();
    public DbSet<InventarioCreditoAbono> CreditoInternoAbonos => Set<InventarioCreditoAbono>();
    public DbSet<InventarioCreditoAbonoAplicacion> CreditoInternoAplicaciones => Set<InventarioCreditoAbonoAplicacion>();
    public DbSet<InventarioCreditoAjuste> CreditoInternoAjustes => Set<InventarioCreditoAjuste>();
    public DbSet<CuentaPorPagarResumen> CuentasPorPagarResumen => Set<CuentaPorPagarResumen>();
    public DbSet<CuentaPorPagar> CuentasPorPagar => Set<CuentaPorPagar>();
    public DbSet<PagoProveedor> PagosProveedor => Set<PagoProveedor>();
    public DbSet<Compra> Compras => Set<Compra>();
    public DbSet<CompraItem> ItemsCompra => Set<CompraItem>();
    public DbSet<PagoAdministrativo> PagosAdministrativos => Set<PagoAdministrativo>();
    public DbSet<CuentaBancaria> CuentasBancarias => Set<CuentaBancaria>();
    public DbSet<CuentaBancariaSucursal> CuentasBancariasSucursales => Set<CuentaBancariaSucursal>();
    public DbSet<MovimientoBancario> MovimientosBancarios => Set<MovimientoBancario>();
    public DbSet<AperturaCaja> AperturasCaja => Set<AperturaCaja>();
    public DbSet<CajaFisica> CajasFisicas => Set<CajaFisica>();
    public DbSet<ConfiguracionArqueoCaja> ConfiguracionesArqueoCaja => Set<ConfiguracionArqueoCaja>();
    public DbSet<TurnoCaja> TurnosCaja => Set<TurnoCaja>();
    public DbSet<CierreCaja> CierresCaja => Set<CierreCaja>();
    public DbSet<GastoCierre> GastosCierre => Set<GastoCierre>();
    public DbSet<CierreEvento> EventosCierre => Set<CierreEvento>();
    public DbSet<SolicitudCorreccionCierre> SolicitudesCorreccionCierre => Set<SolicitudCorreccionCierre>();
    public DbSet<GastoTurnoRegistro> GastosTurno => Set<GastoTurnoRegistro>();
    public DbSet<Receta> Recetas => Set<Receta>();
    public DbSet<RecetaIngrediente> RecetaIngredientes => Set<RecetaIngrediente>();
    public DbSet<OrdenProduccion> OrdenesProduccion => Set<OrdenProduccion>();
    public DbSet<InventarioSucursalLote> LotesSucursal => Set<InventarioSucursalLote>();
    public DbSet<PosVenta> PosVentas => Set<PosVenta>();
    public DbSet<PosVentaItem> PosVentaItems => Set<PosVentaItem>();
    public DbSet<ProductoComplemento> ProductoComplementos => Set<ProductoComplemento>();
    public DbSet<PosIncidencia> PosIncidencias => Set<PosIncidencia>();
    public DbSet<CierreBancarioMes> CierresBancarios => Set<CierreBancarioMes>();
    public DbSet<TipoGasto> TiposGasto => Set<TipoGasto>();
    public DbSet<BeneficiarioGasto> BeneficiariosGasto => Set<BeneficiarioGasto>();
    public DbSet<Deposito> Depositos => Set<Deposito>();
    public DbSet<Liquidacion> Liquidaciones => Set<Liquidacion>();
    public DbSet<CierreLiquidacionEstado> EstadosLiquidacionCierre => Set<CierreLiquidacionEstado>();
    public DbSet<InstruccionLiquidacion> InstruccionesLiquidacion => Set<InstruccionLiquidacion>();
    public DbSet<Tarea> Tareas => Set<Tarea>();
    public DbSet<ArchivoComprobante> ArchivosComprobante => Set<ArchivoComprobante>();
    public DbSet<DashboardPreferencia> DashboardPreferencias => Set<DashboardPreferencia>();
    public DbSet<ZonaMesa> ZonasMesas => Set<ZonaMesa>();
    public DbSet<MesaConfiguracionSucursal> MesasConfiguraciones => Set<MesaConfiguracionSucursal>();
    public DbSet<Mesa> Mesas => Set<Mesa>();
    public DbSet<MesaLoteOperacion> MesasLotesOperaciones => Set<MesaLoteOperacion>();
    public DbSet<DistribucionMesas> DistribucionesMesas => Set<DistribucionMesas>();
    public DbSet<CuentaMesa> CuentasMesa => Set<CuentaMesa>();
    public DbSet<EnvioMesa> EnviosMesa => Set<EnvioMesa>();
    public DbSet<CuentaMesaItem> CuentaMesaItems => Set<CuentaMesaItem>();
    public DbSet<CuentaMesaPagoItem> CuentaMesaPagoItems => Set<CuentaMesaPagoItem>();
    public DbSet<CuentaMesaOperacion> CuentasMesaOperaciones => Set<CuentaMesaOperacion>();
    public DbSet<CuentaMesaEvento> CuentasMesaEventos => Set<CuentaMesaEvento>();
    public DbSet<AreaPreparacion> AreasPreparacion => Set<AreaPreparacion>();
    public DbSet<AreaPreparacionSucursal> AreasPreparacionSucursal => Set<AreaPreparacionSucursal>();
    public DbSet<ProductoImpresoraComanda> ProductosImpresoraComanda => Set<ProductoImpresoraComanda>();
    public DbSet<PosDescuento> PosDescuentos => Set<PosDescuento>();
    public DbSet<PosDescuentoUsuario> PosDescuentoUsuarios => Set<PosDescuentoUsuario>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeUserText();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        NormalizeUserText();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void NormalizeUserText()
    {
        ChangeTracker.DetectChanges();
        foreach (var entry in ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified))
        {
            // Authentication identifiers and secrets have their own casing rules.
            // Mesas preserves readable display labels (e.g. "Salón", "Mesa 1") and notes; codes are normalized explicitly in ReglasMesas.
            if (entry.Entity is ApplicationUser
                || entry.Entity is ZonaMesa or MesaConfiguracionSucursal or Mesa or MesaLoteOperacion
                    or DistribucionMesas or CuentaMesa or EnvioMesa or CuentaMesaItem or CuentaMesaPagoItem or CuentaMesaOperacion or CuentaMesaEvento
                || entry.Entity is AreaPreparacion or AreaPreparacionSucursal or ProductoImpresoraComanda
                || entry.Entity is PosDescuento or PosDescuentoUsuario
                || entry.Metadata.ClrType.Namespace?.StartsWith("Microsoft.AspNetCore.Identity", StringComparison.Ordinal) == true)
                continue;

            foreach (var property in entry.Properties)
            {
                if (property.Metadata.ClrType != typeof(string) || property.CurrentValue is not string value || value.Length == 0)
                    continue;

                var name = property.Metadata.Name;
                var columnType = property.Metadata.GetColumnType();
                if (PreserveStringCasing.Contains(name) || name.EndsWith("Id", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith("Uid", StringComparison.OrdinalIgnoreCase) || name.Contains("Json", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Token", StringComparison.OrdinalIgnoreCase) || name.Contains("Hash", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Stamp", StringComparison.OrdinalIgnoreCase) || name.Contains("Url", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Path", StringComparison.OrdinalIgnoreCase) ||
                    columnType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
                    continue;

                property.CurrentValue = value.ToUpperInvariant();
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        PertenenciaEmpresarial.Configurar(builder);
        builder.Entity<TicketPdf>(entity =>
        {
            entity.ToTable("pos_tickets_pdf");
            entity.HasKey(x => x.VentaId);
            entity.Property(x => x.VentaId).HasColumnName("venta_id");
            entity.Property(x => x.SiguienteIntento).HasColumnName("siguiente_intento").HasDefaultValueSql("now()");
            entity.Property(x => x.Pdf).HasColumnName("pdf");
        });
        builder.Entity<ComprobanteRegla>(entity =>
        {
            entity.ToTable("comprobante_reglas"); entity.HasKey(x => new { x.SucursalId, x.Metodo });
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id"); entity.Property(x => x.Metodo).HasColumnName("metodo");
            entity.Property(x => x.Activa).HasColumnName("activa"); entity.Property(x => x.Modalidad).HasColumnName("modalidad");
            entity.Property(x => x.Patron).HasColumnName("patron"); entity.Property(x => x.Contador).HasColumnName("contador");
            entity.Property(x => x.ImpresionAutomatica).HasColumnName("impresion_automatica"); entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.DiasSemana).HasColumnName("dias_semana"); entity.Property(x => x.HoraInicio).HasColumnName("hora_inicio"); entity.Property(x => x.HoraFin).HasColumnName("hora_fin"); entity.Property(x => x.Prioridad).HasColumnName("prioridad");
        });
        builder.Entity<InfileConfiguracion>(entity=>
        {
            entity.ToTable("infile_configuracion");entity.HasKey(x=>x.SucursalId);
            entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.Nit).HasColumnName("nit");
            entity.Property(x=>x.RazonSocial).HasColumnName("razon_social");entity.Property(x=>x.NombreComercial).HasColumnName("nombre_comercial");
            entity.Property(x=>x.Direccion).HasColumnName("direccion");entity.Property(x=>x.Establecimiento).HasColumnName("establecimiento");
            entity.Property(x=>x.Regimen).HasColumnName("regimen");entity.Property(x=>x.UsuarioInfile).HasColumnName("usuario");
            entity.Property(x=>x.LlaveFirmaCifrada).HasColumnName("llave_firma_cifrada");entity.Property(x=>x.LlaveCertificacionCifrada).HasColumnName("llave_certificacion_cifrada");
            entity.Property(x=>x.CredencialesAdicionalesCifradas).HasColumnName("credenciales_adicionales_cifradas");
            entity.Property(x=>x.UrlPruebas).HasColumnName("url_pruebas");entity.Property(x=>x.UrlProduccion).HasColumnName("url_produccion");
            entity.Property(x=>x.Ambiente).HasColumnName("ambiente");entity.Property(x=>x.Activa).HasColumnName("activa");entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<PosVenta>().Property(x=>x.Nota).HasColumnName("nota");
        builder.Entity<UsuarioCuenta>(entity =>
        {
            entity.ToTable("usuarios"); entity.HasKey(x => x.Uid);
            entity.Property(x => x.Uid).HasColumnName("uid"); entity.Property(x => x.Username).HasColumnName("username");
            entity.Property(x => x.Email).HasColumnName("email"); entity.Property(x => x.EmailLower).HasColumnName("email_lower");
            entity.Property(x => x.Role).HasColumnName("role"); entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.SucursalesAccesoJson).HasColumnName("sucursales_acceso_json").HasColumnType("jsonb");
            entity.Property(x => x.PermisosPersonalizados).HasColumnName("permisos_personalizados");
            entity.Property(x => x.PermisosJson).HasColumnName("permisos_json").HasColumnType("jsonb");
            entity.Property(x => x.AreaPreparacionId).HasColumnName("area_preparacion_id");
            entity.Property(x => x.Disabled).HasColumnName("disabled"); entity.Property(x => x.PasswordHash).HasColumnName("password_hash");
            entity.Property(x => x.MustChangePassword).HasColumnName("must_change_password"); entity.Property(x => x.LockedUntil).HasColumnName("locked_until");
            entity.Property(x => x.FailedAttempts).HasColumnName("failed_attempts"); entity.Property(x => x.PosAuthFailedAttempts).HasColumnName("pos_auth_failed_attempts"); entity.Property(x => x.PosAuthLockedUntil).HasColumnName("pos_auth_locked_until"); entity.Property(x => x.TokenVersion).HasColumnName("token_version");
            entity.Property(x => x.PinHash).HasColumnName("pin_hash"); entity.Property(x => x.PinActualizadoAt).HasColumnName("pin_actualizado_at");
            entity.Property(x => x.PasswordChangedAt).HasColumnName("password_changed_at"); entity.Property(x => x.LastLoginAt).HasColumnName("last_login_at");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<DashboardPreferencia>(entity =>
        {
            entity.ToTable("dashboard_preferencias"); entity.HasKey(x => new { x.UsuarioUid, x.Dashboard });
            entity.Property(x => x.UsuarioUid).HasColumnName("usuario_uid");
            entity.Property(x => x.Dashboard).HasColumnName("dashboard");
            entity.Property(x => x.ConfiguracionJson).HasColumnName("configuracion_json").HasColumnType("jsonb");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne<UsuarioCuenta>().WithMany().HasForeignKey(x => x.UsuarioUid).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<UsuarioAuditoria>(entity =>
        {
            entity.ToTable("usuario_auditoria"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); entity.Property(x => x.UsuarioUid).HasColumnName("usuario_uid");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid"); entity.Property(x => x.Accion).HasColumnName("accion");
            entity.Property(x => x.Detalle).HasColumnName("detalle").HasColumnType("jsonb"); entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<BitacoraEvento>(entity =>
        {
            entity.ToTable("bitacora"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); entity.Property(x => x.FechaHora).HasColumnName("fecha_hora").HasDefaultValueSql("now()");
            entity.Property(x => x.UsuarioUid).HasColumnName("usuario_uid"); entity.Property(x => x.UsuarioNombre).HasColumnName("usuario_nombre");
            entity.Property(x => x.Rol).HasColumnName("rol"); entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.Modulo).HasColumnName("modulo"); entity.Property(x => x.Accion).HasColumnName("accion");
            entity.Property(x => x.Entidad).HasColumnName("entidad"); entity.Property(x => x.EntidadId).HasColumnName("entidad_id");
            entity.Property(x => x.Descripcion).HasColumnName("descripcion"); entity.Property(x => x.Resultado).HasColumnName("resultado");
            entity.Property(x => x.DatosAnteriores).HasColumnName("datos_anteriores").HasColumnType("jsonb");
            entity.Property(x => x.DatosNuevos).HasColumnName("datos_nuevos").HasColumnType("jsonb");
            entity.Property(x => x.Ruta).HasColumnName("ruta"); entity.Property(x => x.Ip).HasColumnName("ip");
        });
        builder.Entity<Proveedor>(entity =>
        {
            entity.ToTable("proveedores"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Nombre).HasColumnName("nombre"); entity.Property(x => x.NombreComercial).HasColumnName("nombre_comercial");
            entity.Property(x => x.Nit).HasColumnName("nit"); entity.Property(x => x.Telefono).HasColumnName("telefono");
            entity.Property(x => x.Contacto).HasColumnName("contacto"); entity.Property(x => x.Direccion).HasColumnName("direccion");
            entity.Property(x => x.Observaciones).HasColumnName("observaciones"); entity.Property(x => x.DiasCredito).HasColumnName("dias_credito");
            entity.Property(x => x.Activo).HasColumnName("activo"); entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<ProveedorCuentaBancaria>(entity =>
        {
            entity.ToTable("proveedor_cuentas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id"); entity.Property(x => x.Banco).HasColumnName("banco");
            entity.Property(x => x.Numero).HasColumnName("numero"); entity.Property(x => x.Titular).HasColumnName("titular");
            entity.Property(x => x.Activa).HasColumnName("activo"); entity.Property(x => x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        });
        builder.Entity<Producto>(entity =>
        {
            entity.ToTable("productos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Nombre).HasColumnName("nombre"); entity.Property(x => x.Unidad).HasColumnName("unidad");
            entity.Property(x => x.Categoria).HasColumnName("categoria"); entity.Property(x => x.Activo).HasColumnName("activo");
            entity.Property(x => x.Codigo).HasColumnName("codigo"); entity.Property(x => x.CodigoBarras).HasColumnName("codigo_barras");
            entity.Property(x => x.PrecioVenta).HasColumnName("precio_venta").HasPrecision(14,2);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14,4);
            entity.Property(x => x.StockMinimo).HasColumnName("stock_minimo").HasPrecision(14,3);
            entity.Property(x => x.Vendible).HasColumnName("vendible"); entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id"); entity.Property(x => x.RequiereCocina).HasColumnName("requiere_cocina"); entity.Property(x => x.TiempoEstimadoMinutos).HasColumnName("tiempo_estimado_minutos");
            entity.Property(x => x.AreaPreparacionId).HasColumnName("area_preparacion_id"); entity.Property(x => x.ImpresoraComanda).HasColumnName("impresora_comanda"); entity.Property(x => x.ImpresoraComandaModo).HasColumnName("impresora_comanda_modo");
            entity.Property(x => x.FotoActualizadaAt).HasColumnName("foto_actualizada_at"); entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.GrupoId).HasColumnName("grupo_id"); entity.Property(x => x.PresentacionNombre).HasColumnName("presentacion_nombre"); entity.Property(x => x.PresentacionOrden).HasColumnName("presentacion_orden");
            entity.Property(x => x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb");
        });
        builder.Entity<ProductoGrupo>(entity =>
        {
            entity.ToTable("producto_grupos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Nombre).HasColumnName("nombre"); entity.Property(x => x.Categoria).HasColumnName("categoria");
            entity.Property(x => x.Tipo).HasColumnName("tipo"); entity.Property(x => x.RequiereCocina).HasColumnName("requiere_cocina");
            entity.Property(x => x.TiempoEstimadoMinutos).HasColumnName("tiempo_estimado_minutos"); entity.Property(x => x.AreaPreparacionId).HasColumnName("area_preparacion_id"); entity.Property(x => x.Activo).HasColumnName("activo");
            entity.Property(x => x.FotoProductoId).HasColumnName("foto_producto_id");
            entity.Property(x => x.GrupoPadreId).HasColumnName("grupo_padre_id");
            entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<InventarioExistencia>(entity =>
        {
            entity.ToTable("inventario_existencias"); entity.HasKey(x => new { x.SucursalId, x.ProductoId });
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id"); entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14,3); entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CostoPromedio).HasColumnName("costo_promedio").HasPrecision(18, 6); entity.Property(x => x.UltimoCosto).HasColumnName("ultimo_costo").HasPrecision(18, 6);
        });
        builder.Entity<InventarioMerma>(entity =>
        {
            entity.ToTable("inventario_mermas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.UbicacionId).HasColumnName("ubicacion_id");
            entity.Property(x => x.UbicacionNombre).HasColumnName("ubicacion_nombre");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.ProductoNombre).HasColumnName("producto_nombre");
            entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.Unidad).HasColumnName("unidad");
            entity.Property(x => x.Motivo).HasColumnName("motivo");
            entity.Property(x => x.LoteId).HasColumnName("lote_id");
            entity.Property(x => x.LoteCodigo).HasColumnName("lote_codigo");
            entity.Property(x => x.ExistenciaAnterior).HasColumnName("existencia_anterior").HasPrecision(14, 3);
            entity.Property(x => x.ExistenciaPosterior).HasColumnName("existencia_posterior").HasPrecision(14, 3);
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.ActorNombre).HasColumnName("actor_nombre");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        });
        builder.Entity<InventarioMovimiento>(entity =>
        {
            entity.ToTable("inventario_movimientos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id"); entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Tipo).HasColumnName("tipo"); entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14,3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14,4);
            entity.Property(x => x.Referencia).HasColumnName("referencia"); entity.Property(x => x.Observacion).HasColumnName("observacion");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid"); entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.OrigenItemId).HasColumnName("origen_item_id");
            entity.Property(x => x.ExistenciaAnterior).HasColumnName("existencia_anterior").HasPrecision(14,3);
            entity.Property(x => x.ExistenciaPosterior).HasColumnName("existencia_posterior").HasPrecision(14,3);
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.CargaId).HasColumnName("carga_id");
            entity.Property(x => x.TrasladoId).HasColumnName("traslado_id");
            entity.Property(x => x.RecepcionId).HasColumnName("recepcion_id");
            entity.Property(x => x.CuentaMesaItemId).HasColumnName("cuenta_mesa_item_id");
            entity.Property(x => x.EnvioMesaId).HasColumnName("envio_mesa_id");
        });
        builder.Entity<InventarioBodegaExistencia>(entity =>
        {
            entity.ToTable("inventario_bodega_existencias"); entity.HasKey(x => x.ProductoId);
            entity.Property(x => x.ProductoId).HasColumnName("producto_id"); entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.CostoPromedio).HasColumnName("costo_promedio").HasPrecision(18, 6); entity.Property(x => x.UltimoCosto).HasColumnName("ultimo_costo").HasPrecision(18, 6);
            entity.Property(x => x.CantidadPendiente).HasColumnName("cantidad_pendiente").HasPrecision(14, 3);
            entity.Property(x => x.CantidadEncargo).HasColumnName("cantidad_encargo").HasPrecision(14, 3);
        });
        // Decisión 12: capas de encargo con costo específico, sus movimientos y el desglose por origen de los despachos.
        builder.Entity<InventarioBodegaEncargoCapa>(entity =>
        {
            entity.ToTable("inventario_bodega_encargo_capas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.CompraId).HasColumnName("compra_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.PedidoItemId).HasColumnName("pedido_item_id");
            entity.Property(x => x.AsignacionId).HasColumnName("asignacion_id");
            entity.Property(x => x.CapaOrigenId).HasColumnName("capa_origen_id");
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(18, 6);
            entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.CantidadIngresada).HasColumnName("cantidad_ingresada").HasPrecision(14, 3);
            entity.Property(x => x.CreadoAt).HasColumnName("creado_at");
            entity.Property(x => x.ActualizadoAt).HasColumnName("actualizado_at");
        });
        builder.Entity<InventarioBodegaEncargoMovimiento>(entity =>
        {
            entity.ToTable("inventario_bodega_encargo_movimientos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.CapaId).HasColumnName("capa_id");
            entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(18, 6);
            entity.Property(x => x.Referencia).HasColumnName("referencia");
            entity.Property(x => x.TrasladoId).HasColumnName("traslado_id");
            entity.Property(x => x.PedidoItemDestinoId).HasColumnName("pedido_item_destino_id");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.Motivo).HasColumnName("motivo");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.CreadoAt).HasColumnName("creado_at");
        });
        builder.Entity<InventarioTrasladoItemOrigen>(entity =>
        {
            entity.ToTable("inventario_traslado_item_origenes"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.TrasladoId).HasColumnName("traslado_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Origen).HasColumnName("origen");
            entity.Property(x => x.CapaId).HasColumnName("capa_id");
            entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(18, 6);
            entity.Property(x => x.CantidadAceptada).HasColumnName("cantidad_aceptada").HasPrecision(14, 3);
            entity.Property(x => x.CantidadDiferencia).HasColumnName("cantidad_diferencia").HasPrecision(14, 3);
            entity.Property(x => x.CantidadDevuelta).HasColumnName("cantidad_devuelta").HasPrecision(14, 3);
            entity.Property(x => x.Criterio).HasColumnName("criterio");
            entity.Property(x => x.CreadoAt).HasColumnName("creado_at");
            entity.Property(x => x.ActualizadoAt).HasColumnName("actualizado_at");
        });
        builder.Entity<InventarioTraslado>(entity =>
        {
            entity.ToTable("inventario_traslados"); entity.HasKey(x => x.Id);
            entity.Property(x => x.EquipoDespachoId).HasColumnName("equipo_despacho_id");
            entity.Property(x => x.Id).HasColumnName("id"); entity.Property(x => x.Folio).HasColumnName("folio");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.OrigenTipo).HasColumnName("origen_tipo"); entity.Property(x => x.OrigenSucursalId).HasColumnName("origen_sucursal_id");
            entity.Property(x => x.DestinoTipo).HasColumnName("destino_tipo"); entity.Property(x => x.DestinoSucursalId).HasColumnName("destino_sucursal_id");
            entity.Property(x => x.Estado).HasColumnName("estado"); entity.Property(x => x.Motivo).HasColumnName("motivo");
            entity.Property(x => x.PedidoId).HasColumnName("pedido_id");
            entity.Property(x => x.ActorDespachoUid).HasColumnName("actor_despacho_uid"); entity.Property(x => x.ActorRecepcionUid).HasColumnName("actor_recepcion_uid");
            entity.Property(x => x.DespachadoAt).HasColumnName("despachado_at"); entity.Property(x => x.RecibidoAt).HasColumnName("recibido_at");
            entity.Property(x => x.CanceladoPor).HasColumnName("cancelado_por"); entity.Property(x => x.CanceladoAt).HasColumnName("cancelado_at");
            entity.Property(x => x.MotivoCancelacion).HasColumnName("motivo_cancelacion");
        });
        builder.Entity<InventarioTrasladoItem>(entity =>
        {
            entity.ToTable("inventario_traslado_items"); entity.HasKey(x => x.Id);
            entity.Property(x => x.LotesDespachados).HasColumnName("lotes_despachados");
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); entity.Property(x => x.TrasladoId).HasColumnName("traslado_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id"); entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.CantidadRecibida).HasColumnName("cantidad_recibida").HasPrecision(14, 3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14, 4);
            entity.Property(x => x.ValorUnitarioInterno).HasColumnName("valor_unitario_interno").HasPrecision(14, 4);
            entity.Property(x => x.LoteId).HasColumnName("lote_id");
            entity.Property(x => x.LoteCodigo).HasColumnName("lote_codigo");
            entity.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento");
            entity.Property(x => x.ExistenciaOrigenAnterior).HasColumnName("existencia_origen_anterior").HasPrecision(14, 3);
            entity.Property(x => x.ExistenciaOrigenPosterior).HasColumnName("existencia_origen_posterior").HasPrecision(14, 3);
            entity.Property(x => x.ExistenciaDestinoAnterior).HasColumnName("existencia_destino_anterior").HasPrecision(14, 3);
            entity.Property(x => x.ExistenciaDestinoPosterior).HasColumnName("existencia_destino_posterior").HasPrecision(14, 3);
            entity.Property(x => x.PresentacionNombre).HasColumnName("presentacion_nombre");
            entity.Property(x => x.CantidadPresentacion).HasColumnName("cantidad_presentacion").HasPrecision(14, 3);
            entity.Property(x => x.FactorConversion).HasColumnName("factor_conversion").HasPrecision(14, 4);
        });
        builder.Entity<InventarioBodegaMovimiento>(entity =>
        {
            entity.ToTable("inventario_bodega_movimientos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Tipo).HasColumnName("tipo"); entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.ExistenciaAnterior).HasColumnName("existencia_anterior").HasPrecision(14, 3);
            entity.Property(x => x.ExistenciaPosterior).HasColumnName("existencia_posterior").HasPrecision(14, 3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(18, 6);
            entity.Property(x => x.Referencia).HasColumnName("referencia"); entity.Property(x => x.Observacion).HasColumnName("observacion");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid"); entity.Property(x => x.TrasladoId).HasColumnName("traslado_id");
            entity.Property(x => x.RecepcionId).HasColumnName("recepcion_id");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.PresentacionNombre).HasColumnName("presentacion_nombre");
            entity.Property(x => x.CantidadPresentacion).HasColumnName("cantidad_presentacion").HasPrecision(14, 3);
            entity.Property(x => x.FactorConversion).HasColumnName("factor_conversion").HasPrecision(14, 4);
            entity.Property(x => x.SubtipoSalida).HasColumnName("subtipo_salida");
            entity.Property(x => x.CantidadSinCosto).HasColumnName("cantidad_sin_costo").HasPrecision(14, 3);
        });
        builder.Entity<InventarioBodegaCompraMeta>(entity =>
        {
            entity.ToTable("inventario_bodega_compras_meta"); entity.HasKey(x => x.CompraId);
            entity.Property(x => x.CompraId).HasColumnName("compra_id");
            entity.Property(x => x.EmpresaCompradora).HasColumnName("empresa_compradora");
            entity.Property(x => x.Moneda).HasColumnName("moneda");
            entity.Property(x => x.VencimientoCredito).HasColumnName("vencimiento_credito");
            entity.Property(x => x.EstadoRecepcion).HasColumnName("estado_recepcion");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioCompraRecepcion>(entity =>
        {
            entity.ToTable("inventario_compra_recepciones"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.CompraId).HasColumnName("compra_id");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.Observacion).HasColumnName("observacion");
            entity.Property(x => x.RecibidoAt).HasColumnName("recibido_at");
        });
        builder.Entity<InventarioCompraRecepcionItem>(entity =>
        {
            entity.ToTable("inventario_compra_recepcion_items"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.RecepcionId).HasColumnName("recepcion_id");
            entity.Property(x => x.CompraItemId).HasColumnName("compra_item_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.CantidadRecibida).HasColumnName("cantidad_recibida").HasPrecision(14, 3);
            entity.Property(x => x.LoteCodigo).HasColumnName("lote_codigo");
            entity.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento");
            entity.Property(x => x.EmpaquesRecibidos).HasColumnName("empaques_recibidos").HasPrecision(14, 3);
            entity.Property(x => x.ContenidoRealDetalle).HasColumnName("contenido_real_detalle");
        });
        builder.Entity<InventarioBodegaLote>(entity =>
        {
            entity.ToTable("inventario_bodega_lotes"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.CodigoLote).HasColumnName("codigo_lote");
            entity.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento");
            entity.Property(x => x.CantidadInicial).HasColumnName("cantidad_inicial").HasPrecision(14, 3);
            entity.Property(x => x.CantidadDisponible).HasColumnName("cantidad_disponible").HasPrecision(14, 3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(18, 6);
            entity.Property(x => x.CostoPendiente).HasColumnName("costo_pendiente");
            entity.Property(x => x.CompraId).HasColumnName("compra_id");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioMinimoUbicacion>(entity =>
        {
            entity.ToTable("inventario_minimos_ubicacion"); entity.HasKey(x => new { x.UbicacionId, x.ProductoId });
            entity.Property(x => x.UbicacionId).HasColumnName("ubicacion_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.StockMinimo).HasColumnName("stock_minimo").HasPrecision(14, 3);
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioBodegaProducto>(entity =>
        {
            entity.ToTable("inventario_bodega_productos"); entity.HasKey(x => x.ProductoId);
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Habilitado).HasColumnName("habilitado");
            entity.Property(x => x.CategoriaBodega).HasColumnName("categoria_bodega");
            entity.Property(x => x.UnidadBase).HasColumnName("unidad_base");
            entity.Property(x => x.CostoUnitarioBodega).HasColumnName("costo_unitario_bodega").HasPrecision(14, 4);
            entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id");
            entity.Property(x => x.Observaciones).HasColumnName("observaciones");
            entity.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioBodegaUnidad>(entity =>
        {
            entity.ToTable("inventario_bodega_unidades"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.Nombre).HasColumnName("nombre");
            entity.Property(x => x.Abreviatura).HasColumnName("abreviatura");
            entity.Property(x => x.PermiteDecimales).HasColumnName("permite_decimales");
            entity.Property(x => x.Activa).HasColumnName("activa");
            entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioBodegaCategoria>(entity =>
        {
            entity.ToTable("inventario_bodega_categorias"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.Nombre).HasColumnName("nombre");
            entity.Property(x => x.Activa).HasColumnName("activa");
            entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioProductoPresentacion>(entity =>
        {
            entity.ToTable("inventario_producto_presentaciones"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Nombre).HasColumnName("nombre");
            entity.Property(x => x.UnidadEmpaque).HasColumnName("unidad_empaque");
            entity.Property(x => x.FactorConversion).HasColumnName("factor_conversion").HasPrecision(14, 4);
            entity.Property(x => x.CodigoBarras).HasColumnName("codigo_barras");
            entity.Property(x => x.CostoReferencia).HasColumnName("costo_referencia").HasPrecision(14, 4);
            entity.Property(x => x.EsCompra).HasColumnName("es_compra");
            entity.Property(x => x.EsDespacho).HasColumnName("es_despacho");
            entity.Property(x => x.EsPredeterminadaCompra).HasColumnName("es_predeterminada_compra");
            entity.Property(x => x.EsPredeterminadaDespacho).HasColumnName("es_predeterminada_despacho");
            entity.Property(x => x.Activa).HasColumnName("activa");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioPedido>(entity =>
        {
            entity.ToTable("inventario_pedidos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.Folio).HasColumnName("folio");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.Observacion).HasColumnName("observacion");
            entity.Property(x => x.MotivoCierre).HasColumnName("motivo_cierre");
            entity.Property(x => x.SolicitadoPor).HasColumnName("solicitado_por");
            entity.Property(x => x.RevisadoPor).HasColumnName("revisado_por");
            entity.Property(x => x.EditadoPor).HasColumnName("editado_por");
            entity.Property(x => x.EditadoAt).HasColumnName("editado_at");
            entity.Property(x => x.CreadoAt).HasColumnName("creado_at");
            entity.Property(x => x.ActualizadoAt).HasColumnName("actualizado_at");
        });
        builder.Entity<InventarioPedidoItem>(entity =>
        {
            entity.ToTable("inventario_pedido_items"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.PedidoId).HasColumnName("pedido_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.CantidadSolicitada).HasColumnName("cantidad_solicitada").HasPrecision(14, 3);
            entity.Property(x => x.CantidadAprobada).HasColumnName("cantidad_aprobada").HasPrecision(14, 3);
            entity.Property(x => x.CantidadDespachada).HasColumnName("cantidad_despachada").HasPrecision(14, 3);
            entity.Property(x => x.PresentacionNombre).HasColumnName("presentacion_nombre");
            entity.Property(x => x.CantidadPresentacion).HasColumnName("cantidad_presentacion").HasPrecision(14, 3);
            entity.Property(x => x.FactorConversion).HasColumnName("factor_conversion").HasPrecision(14, 4);
        });
        builder.Entity<InventarioTrasladoRecepcion>(entity =>
        {
            entity.ToTable("inventario_traslado_recepciones"); entity.HasKey(x => x.Id);
            entity.Property(x => x.EquipoId).HasColumnName("equipo_id");
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.TrasladoId).HasColumnName("traslado_id");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.Observacion).HasColumnName("observacion");
            entity.Property(x => x.EvidenciaUrl).HasColumnName("evidencia_url");
            entity.Property(x => x.RecibidoAt).HasColumnName("recibido_at");
        });
        builder.Entity<InventarioTrasladoRecepcionItem>(entity =>
        {
            entity.ToTable("inventario_traslado_recepcion_items"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.RecepcionId).HasColumnName("recepcion_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.CantidadAceptada).HasColumnName("cantidad_aceptada").HasPrecision(14, 3);
            entity.Property(x => x.CantidadFaltante).HasColumnName("cantidad_faltante").HasPrecision(14, 3);
            entity.Property(x => x.CantidadDanada).HasColumnName("cantidad_danada").HasPrecision(14, 3);
            entity.Property(x => x.CantidadSobrante).HasColumnName("cantidad_sobrante").HasPrecision(14, 3);
            entity.Property(x => x.ValorUnitarioInterno).HasColumnName("valor_unitario_interno").HasPrecision(14, 4);
            entity.Property(x => x.MotivoDiferencia).HasColumnName("motivo_diferencia");
            entity.Property(x => x.SobranteEstado).HasColumnName("sobrante_estado");
            entity.Property(x => x.SobranteResueltoPor).HasColumnName("sobrante_resuelto_por");
            entity.Property(x => x.SobranteResueltoAt).HasColumnName("sobrante_resuelto_at");
            entity.Property(x => x.FaltanteResolucion).HasColumnName("faltante_resolucion");
            entity.Property(x => x.FaltanteResueltoPor).HasColumnName("faltante_resuelto_por");
            entity.Property(x => x.FaltanteResueltoAt).HasColumnName("faltante_resuelto_at");
        });
        builder.Entity<InventarioCreditoConfigSucursal>(entity =>
        {
            entity.ToTable("inventario_credito_config_sucursal"); entity.HasKey(x => x.SucursalId);
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.DiasVencimiento).HasColumnName("dias_vencimiento");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioCreditoCargo>(entity =>
        {
            entity.ToTable("inventario_credito_cargos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.TrasladoId).HasColumnName("traslado_id");
            entity.Property(x => x.RecepcionId).HasColumnName("recepcion_id");
            entity.Property(x => x.Folio).HasColumnName("folio");
            entity.Property(x => x.Fecha).HasColumnName("fecha");
            entity.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento");
            entity.Property(x => x.MontoOriginal).HasColumnName("monto_original").HasPrecision(14, 2);
            entity.Property(x => x.MontoAjustado).HasColumnName("monto_ajustado").HasPrecision(14, 2);
            entity.Property(x => x.MontoAbonado).HasColumnName("monto_abonado").HasPrecision(14, 2);
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioCreditoSaldoInicial>(entity =>
        {
            entity.ToTable("inventario_credito_saldos_iniciales"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2);
            entity.Property(x => x.FechaCorte).HasColumnName("fecha_corte");
            entity.Property(x => x.Observaciones).HasColumnName("observaciones");
            entity.Property(x => x.CargoId).HasColumnName("cargo_id");
            entity.Property(x => x.Disponible).HasColumnName("disponible").HasPrecision(14, 2);
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.Creado).HasColumnName("creado");
            entity.Property(x => x.CorregidoPorUid).HasColumnName("corregido_por");
            entity.Property(x => x.CorregidoAt).HasColumnName("corregido_at");
            entity.Property(x => x.AnuladoPor).HasColumnName("anulado_por");
            entity.Property(x => x.AnuladoAt).HasColumnName("anulado_at");
            entity.Property(x => x.MotivoAnulacion).HasColumnName("motivo_anulacion");
        });
        builder.Entity<InventarioCreditoAbono>(entity =>
        {
            entity.ToTable("inventario_credito_abonos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.Fecha).HasColumnName("fecha");
            entity.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2);
            entity.Property(x => x.MetodoPago).HasColumnName("metodo_pago");
            entity.Property(x => x.Referencia).HasColumnName("referencia");
            entity.Property(x => x.Observacion).HasColumnName("observacion");
            entity.Property(x => x.ComprobanteUrl).HasColumnName("comprobante_url");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        });
        builder.Entity<InventarioCreditoAbonoAplicacion>(entity =>
        {
            entity.ToTable("inventario_credito_abono_aplicaciones"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.AbonoId).HasColumnName("abono_id");
            entity.Property(x => x.CargoId).HasColumnName("cargo_id");
            entity.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2);
        });
        builder.Entity<InventarioCreditoAjuste>(entity =>
        {
            entity.ToTable("inventario_credito_ajustes"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.CargoId).HasColumnName("cargo_id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2);
            entity.Property(x => x.Motivo).HasColumnName("motivo");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        });
        builder.Entity<InventarioCarga>(entity =>
        {
            entity.ToTable("inventario_cargas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.Modalidad).HasColumnName("modalidad");
            entity.Property(x => x.CantidadProductos).HasColumnName("cantidad_productos");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<InventarioCargaItem>(entity =>
        {
            entity.ToTable("inventario_carga_items"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.CargaId).HasColumnName("carga_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.ExistenciaAnterior).HasColumnName("existencia_anterior").HasPrecision(14,3);
            entity.Property(x => x.CantidadIngresada).HasColumnName("cantidad_ingresada").HasPrecision(14,3);
            entity.Property(x => x.ExistenciaPosterior).HasColumnName("existencia_posterior").HasPrecision(14,3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14,4);
            entity.Property(x => x.MovimientoId).HasColumnName("movimiento_id");
            // Refleja la FK de 059: EF debe insertar el movimiento de kardex antes que el renglón que lo referencia.
            entity.HasOne<InventarioMovimiento>().WithMany().HasForeignKey(x => x.MovimientoId).OnDelete(DeleteBehavior.NoAction);
        });
        builder.Entity<CategoriaProducto>(entity =>
        {
            entity.ToTable("categorias_productos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Nombre).HasColumnName("nombre"); entity.Property(x => x.Activa).HasColumnName("activa"); entity.Property(x => x.Orden).HasColumnName("orden");
        });
        builder.Entity<CategoriaOcultaPos>(entity =>
        {
            entity.ToTable("categorias_ocultas_pos");
            entity.HasOne<Sucursal>().WithMany().HasForeignKey(x => x.SucursalId);
            entity.HasOne<CategoriaProducto>().WithMany().HasForeignKey(x => x.CategoriaId);
            entity.HasKey(x => new { x.SucursalId, x.CategoriaId });
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.CategoriaId).HasColumnName("categoria_id");
        });
        builder.Entity<CategoriaMenuSucursal>(entity =>
        {
            entity.ToTable("categorias_menu_sucursal");
            entity.HasKey(x => new { x.SucursalId, x.Id });
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.Nombre).HasColumnName("nombre");
            entity.Property(x => x.Orden).HasColumnName("orden");
        });
        builder.Entity<ProductoMenuSucursal>(entity =>
        {
            entity.ToTable("productos_menu_sucursal"); entity.HasKey(x => new { x.SucursalId, x.ProductoId });
            entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.Disponible).HasColumnName("disponible");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Categoria).HasColumnName("categoria");
            entity.Property(x => x.Vendible).HasColumnName("vendible");
            entity.Property(x => x.PrecioVenta).HasColumnName("precio_venta").HasPrecision(14,2);
            entity.Property(x => x.ActualizadoPor).HasColumnName("actualizado_por");
            entity.Property(x => x.ActualizadoAt).HasColumnName("actualizado_at");
        });
        builder.Entity<CuentaPorPagarResumen>(entity =>
        {
            entity.ToView("v_cuentas_por_pagar"); entity.HasKey(x => x.Id);
            entity.Property(x => x.DiasParaVencer).HasColumnName("dias_para_vencer");
            entity.Property(x => x.Id).HasColumnName("id"); entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id");
            entity.Property(x => x.Proveedor).HasColumnName("proveedor"); entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.Referencia).HasColumnName("referencia"); entity.Property(x => x.Fecha).HasColumnName("fecha");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id"); entity.Property(x => x.Saldo).HasColumnName("saldo");
            entity.Property(x => x.Vencimiento).HasColumnName("vencimiento"); entity.Property(x => x.VencimientoManual).HasColumnName("vencimiento_manual");
            entity.Property(x => x.Total).HasColumnName("total"); entity.Property(x => x.Pagado).HasColumnName("pagado");
            entity.Property(x => x.Estado).HasColumnName("estado");
        });
        builder.Entity<CuentaPorPagar>(entity =>
        {
            entity.ToTable("cuentas_por_pagar"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id"); entity.Property(x => x.Proveedor).HasColumnName("proveedor");
            entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id"); entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.Referencia).HasColumnName("referencia"); entity.Property(x => x.Fecha).HasColumnName("fecha");
            entity.Property(x => x.Vencimiento).HasColumnName("vencimiento"); entity.Property(x => x.VencimientoManual).HasColumnName("vencimiento_manual");
            entity.Property(x => x.Total).HasColumnName("total").HasPrecision(14,2); entity.Property(x => x.Pagado).HasColumnName("pagado").HasPrecision(14,2);
            entity.Property(x => x.CreatedBy).HasColumnName("created_by"); entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.AnuladaAt).HasColumnName("anulada_at");
            entity.Property(x => x.AnuladaPorUid).HasColumnName("anulada_por_uid");
            entity.Property(x => x.AnuladaMotivo).HasColumnName("anulada_motivo");
        });
        builder.Entity<PagoProveedor>(entity =>
        {
            entity.ToTable("pagos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Fecha).HasColumnName("fecha"); entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.ItemsJson).HasColumnName("items").HasColumnType("jsonb"); entity.Property(x => x.TotalUtilizado).HasColumnName("total_utilizado").HasPrecision(14,2);
            entity.Property(x => x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb"); entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.AperturaId).HasColumnName("apertura_id"); entity.Property(x => x.TurnoId).HasColumnName("turno_id");
            entity.Property(x => x.UsuarioUid).HasColumnName("usuario_uid"); entity.Property(x => x.CuentaPorPagarId).HasColumnName("cuenta_por_pagar_id");
            entity.Property(x => x.FormaPago).HasColumnName("forma_pago");
            entity.Property(x => x.PagoAdministrativoId).HasColumnName("pago_administrativo_id");
            entity.Property(x => x.OrigenCierreId).HasColumnName("origen_cierre_id");
            entity.Property(x => x.LiquidacionId).HasColumnName("liquidacion_id");
        });
        builder.Entity<PagoAdministrativo>(entity =>
        {
            entity.ToTable("pagos_administrativos");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.Fecha).HasColumnName("fecha");entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.Tipo).HasColumnName("tipo");
            entity.Property(x=>x.Beneficiario).HasColumnName("beneficiario");entity.Property(x=>x.Descripcion).HasColumnName("descripcion");entity.Property(x=>x.Monto).HasColumnName("monto").HasPrecision(14,2);
            entity.Property(x=>x.FormaPago).HasColumnName("forma_pago");entity.Property(x=>x.PagadoPor).HasColumnName("pagado_por");entity.Property(x=>x.Referencia).HasColumnName("referencia");
            entity.Property(x=>x.ArchivoUrl).HasColumnName("archivo_url");entity.Property(x=>x.Observacion).HasColumnName("observacion");entity.Property(x=>x.CuentaPorPagarId).HasColumnName("cuenta_por_pagar_id");
            entity.Property(x=>x.AperturaId).HasColumnName("apertura_id");entity.Property(x=>x.CuentaBancariaId).HasColumnName("cuenta_bancaria_id");entity.Property(x=>x.PagoId).HasColumnName("pago_id");
            entity.Property(x=>x.CreatedBy).HasColumnName("created_by");entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<CuentaBancaria>(entity=>
        {
            entity.ToTable("cuentas_bancarias");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");entity.Property(x=>x.Banco).HasColumnName("banco");
            entity.Property(x=>x.Numero).HasColumnName("numero");entity.Property(x=>x.Titular).HasColumnName("titular");entity.Property(x=>x.Nombre).HasColumnName("nombre");entity.Property(x=>x.Activa).HasColumnName("activo");
            entity.Property(x=>x.TipoCuenta).HasColumnName("tipo_cuenta");entity.Property(x=>x.SaldoInicial).HasColumnName("saldo_inicial").HasPrecision(14,2);
            entity.Property(x=>x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb");entity.Property(x=>x.CreatedAt).HasColumnName("created_at");entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<CuentaBancariaSucursal>(entity=>
        {
            entity.ToTable("cuenta_bancaria_sucursales");entity.HasKey(x=>new{x.CuentaId,x.SucursalId});entity.Property(x=>x.CuentaId).HasColumnName("cuenta_id");entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");
        });
        builder.Entity<MovimientoBancario>(entity=>
        {
            entity.ToTable("movimientos_bancarios");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.CuentaId).HasColumnName("cuenta_id");entity.Property(x=>x.Fecha).HasColumnName("fecha");entity.Property(x=>x.Naturaleza).HasColumnName("naturaleza");
            entity.Property(x=>x.Tipo).HasColumnName("tipo");entity.Property(x=>x.Descripcion).HasColumnName("descripcion");entity.Property(x=>x.Monto).HasColumnName("monto").HasPrecision(14,2);
            entity.Property(x=>x.Referencia).HasColumnName("referencia");entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.Origen).HasColumnName("origen");
            entity.Property(x=>x.OrigenId).HasColumnName("origen_id");entity.Property(x=>x.Estado).HasColumnName("estado");entity.Property(x=>x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");entity.Property(x=>x.AnuladoPorJson).HasColumnName("anulado_por").HasColumnType("jsonb");
            entity.Property(x=>x.AnuladoAt).HasColumnName("anulado_at");entity.Property(x=>x.AnuladoMotivo).HasColumnName("anulado_motivo");
        });
        builder.Entity<AperturaCaja>(entity=>
        {
            entity.ToTable("aperturas");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id");entity.Property(x=>x.Fecha).HasColumnName("fecha");
            entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.TurnoId).HasColumnName("turno_id");entity.Property(x=>x.Estado).HasColumnName("estado");
            entity.Property(x=>x.CajaId).HasColumnName("caja_id");
            entity.Property(x=>x.RelevoDesdeAperturaId).HasColumnName("relevo_desde_apertura_id");
            entity.Property(x=>x.UsuarioUid).HasColumnName("usuario_uid");entity.Property(x=>x.Username).HasColumnName("username");entity.Property(x=>x.InicioAt).HasColumnName("inicio_at");
            entity.Property(x=>x.EfectivoInicial).HasColumnName("efectivo_inicial").HasPrecision(14,2);entity.Property(x=>x.CierreAt).HasColumnName("cierre_at");entity.Property(x=>x.CierreId).HasColumnName("cierre_id");
            entity.Property(x=>x.ArqueoAperturaJson).HasColumnName("arqueo_apertura").HasColumnType("jsonb");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at");entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");entity.Property(x=>x.AnuladaAt).HasColumnName("anulada_at");
            entity.Property(x=>x.AnuladaPorJson).HasColumnName("anulada_por").HasColumnType("jsonb");entity.Property(x=>x.AnuladaMotivo).HasColumnName("anulada_motivo");
        });
        builder.Entity<CajaFisica>(entity=>
        {
            entity.ToTable("cajas_fisicas");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id");entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x=>x.Nombre).HasColumnName("nombre");entity.Property(x=>x.Terminal).HasColumnName("terminal");entity.Property(x=>x.Activa).HasColumnName("activa");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at");entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<ConfiguracionArqueoCaja>(entity=>
        {
            entity.ToTable("configuracion_arqueo_caja");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id");
            entity.Property(x=>x.DenominacionesJson).HasColumnName("denominaciones").HasColumnType("jsonb");entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x=>x.UpdatedByUid).HasColumnName("updated_by_uid");
        });
        builder.Entity<TurnoCaja>(entity=>
        {
            entity.ToTable("turnos");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id");entity.Property(x=>x.Nombre).HasColumnName("nombre");
            entity.Property(x=>x.Orden).HasColumnName("orden");entity.Property(x=>x.Activo).HasColumnName("activo");
        });
        builder.Entity<CierreCaja>(entity=>
        {
            entity.ToTable("cierres");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id");entity.Property(x=>x.Fecha).HasColumnName("fecha");
            entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.Username).HasColumnName("username");entity.Property(x=>x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb");
            entity.Property(x=>x.ArqueoJson).HasColumnName("arqueo").HasColumnType("jsonb");entity.Property(x=>x.CierreJson).HasColumnName("cierre").HasColumnType("jsonb");
            entity.Property(x=>x.GastosJson).HasColumnName("gastos").HasColumnType("jsonb");entity.Property(x=>x.Comentario).HasColumnName("comentario");entity.Property(x=>x.CategoriasJson).HasColumnName("categorias").HasColumnType("jsonb");
            entity.Property(x=>x.FaltantePagado).HasColumnName("faltante_pagado").HasPrecision(14,2);entity.Property(x=>x.KpiDepositosAtSave).HasColumnName("kpi_depositos_at_save").HasPrecision(14,2);
            entity.Property(x=>x.ExtrasJson).HasColumnName("extras").HasColumnType("jsonb");entity.Property(x=>x.TotalesJson).HasColumnName("totales").HasColumnType("jsonb");
            entity.Property(x=>x.TotalGeneral).HasColumnName("total_general").HasPrecision(14,2);entity.Property(x=>x.CreatedAt).HasColumnName("created_at");entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x=>x.TurnoId).HasColumnName("turno_id");entity.Property(x=>x.UsuarioUid).HasColumnName("usuario_uid");entity.Property(x=>x.InicioAt).HasColumnName("inicio_at");
            entity.Property(x=>x.CierreAt).HasColumnName("cierre_at");entity.Property(x=>x.Estado).HasColumnName("estado");entity.Property(x=>x.AperturaId).HasColumnName("apertura_id");
            entity.Property(x=>x.SistemaRegistradoPorJson).HasColumnName("sistema_registrado_por").HasColumnType("jsonb");entity.Property(x=>x.SistemaRegistradoAt).HasColumnName("sistema_registrado_at");
            entity.Property(x=>x.ComisionTarjetaPctAplicada).HasColumnName("comision_tarjeta_pct_aplicada").HasPrecision(5,2);
            entity.Property(x=>x.ComisionPedidosYaPctAplicada).HasColumnName("comision_pedidosya_pct_aplicada").HasPrecision(5,2);
            entity.Property(x=>x.ComisionAplicadaAt).HasColumnName("comision_aplicada_at");
            entity.Property(x=>x.VentasEfectivo).HasColumnName("ventas_efectivo").HasPrecision(14,2);
            entity.Property(x=>x.VentasTarjeta).HasColumnName("ventas_tarjeta").HasPrecision(14,2);
            entity.Property(x=>x.VentasPedidosYa).HasColumnName("ventas_pedidosya").HasPrecision(14,2);
            entity.Property(x=>x.TotalFel).HasColumnName("total_fel").HasPrecision(14,2);
            entity.Property(x=>x.ComisionTarjetaMonto).HasColumnName("comision_tarjeta_monto").HasPrecision(14,2);
            entity.Property(x=>x.ComisionPedidosYaMonto).HasColumnName("comision_pedidosya_monto").HasPrecision(14,2);
            entity.Property(x=>x.VentasConfirmadas).HasColumnName("ventas_confirmadas");
            entity.Property(x=>x.FelReportado).HasColumnName("fel_reportado");
            entity.HasIndex(x=>x.AperturaId).IsUnique().HasFilter("apertura_id IS NOT NULL");
        });
        builder.Entity<GastoCierre>(entity =>
        {
            entity.ToTable("cierre_gastos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id"); entity.Property(x => x.CierreId).HasColumnName("cierre_id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id"); entity.Property(x => x.Fecha).HasColumnName("fecha");
            entity.Property(x => x.Tipo).HasColumnName("tipo"); entity.Property(x => x.Beneficiario).HasColumnName("beneficiario");
            entity.Property(x => x.Descripcion).HasColumnName("descripcion"); entity.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2);
            entity.Property(x => x.FormaPago).HasColumnName("forma_pago"); entity.Property(x => x.Calidad).HasColumnName("calidad");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.HasOne<CierreCaja>().WithMany().HasForeignKey(x => x.CierreId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => new { x.SucursalId, x.Fecha }); entity.HasIndex(x => x.CierreId);
        });
        builder.Entity<CierreEvento>(entity=>
        {
            entity.ToTable("cierre_eventos");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x=>x.CierreId).HasColumnName("cierre_id");entity.Property(x=>x.Accion).HasColumnName("accion");entity.Property(x=>x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x=>x.ActorNombre).HasColumnName("actor_nombre");entity.Property(x=>x.DetalleJson).HasColumnName("detalle").HasColumnType("jsonb");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");entity.HasIndex(x=>new{x.CierreId,x.CreatedAt});
        });
        builder.Entity<SolicitudCorreccionCierre>(entity=>
        {
            entity.ToTable("solicitudes_correccion");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.CierreId).HasColumnName("cierre_id");entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.Motivo).HasColumnName("motivo");
            entity.Property(x=>x.Estado).HasColumnName("estado");entity.Property(x=>x.SolicitadoPorJson).HasColumnName("solicitado_por").HasColumnType("jsonb");entity.Property(x=>x.SolicitadoAt).HasColumnName("solicitado_at").HasDefaultValueSql("now()");
            entity.Property(x=>x.RespondidoPorJson).HasColumnName("respondido_por").HasColumnType("jsonb");entity.Property(x=>x.RespondidoAt).HasColumnName("respondido_at");entity.Property(x=>x.ComentarioRespuesta).HasColumnName("comentario_respuesta");
            entity.Property(x=>x.CorregidoPorJson).HasColumnName("corregido_por").HasColumnType("jsonb");entity.Property(x=>x.CorregidoAt).HasColumnName("corregido_at");entity.Property(x=>x.CambiosJson).HasColumnName("cambios").HasColumnType("jsonb");
            entity.HasIndex(x=>new{x.CierreId,x.SolicitadoAt});entity.HasIndex(x=>x.CierreId).IsUnique().HasFilter("estado IN ('Pendiente','Aprobada')");
        });
        builder.Entity<GastoTurnoRegistro>(entity=>
        {
            entity.ToTable("turno_gastos");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.AperturaId).HasColumnName("apertura_id");entity.Property(x=>x.GastoJson).HasColumnName("gasto").HasColumnType("jsonb");
            entity.Property(x=>x.PagoIds).HasColumnName("pago_ids").HasColumnType("text[]");entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<Receta>(entity=>
        {
            entity.Property(x=>x.Preparacion).HasColumnName("preparacion");
            entity.ToTable("recetas");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.ProductoId).HasColumnName("producto_id");entity.Property(x=>x.Codigo).HasColumnName("codigo");entity.Property(x=>x.Nombre).HasColumnName("nombre");
            entity.Property(x=>x.Rendimiento).HasColumnName("rendimiento").HasPrecision(14,3);
            entity.Property(x=>x.ModoConsumo).HasColumnName("modo_consumo");entity.Property(x=>x.Activa).HasColumnName("activa");
            entity.Property(x=>x.EsSubreceta).HasColumnName("es_subreceta");
            entity.Property(x=>x.Version).HasColumnName("version");entity.Property(x=>x.PendientesJson).HasColumnName("pendientes").HasColumnType("jsonb");entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");
        });
        builder.Entity<InventarioSucursalLote>(entity =>
        {
            entity.ToTable("inventario_sucursal_lotes");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Codigo).HasColumnName("codigo");
            entity.Property(x => x.FechaIngreso).HasColumnName("fecha_ingreso");
            entity.Property(x => x.FechaVencimiento).HasColumnName("fecha_vencimiento");
            entity.Property(x => x.CantidadInicial).HasColumnName("cantidad_inicial").HasPrecision(14,3);
            entity.Property(x => x.Disponible).HasColumnName("disponible").HasPrecision(14,3);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14,4);
            entity.Property(x => x.CompraId).HasColumnName("compra_id");
            entity.Property(x => x.OrdenId).HasColumnName("orden_id");
            entity.Property(x => x.Anulado).HasColumnName("anulado");
            entity.HasOne<Compra>().WithMany().HasForeignKey(x => x.CompraId);
            entity.HasOne<OrdenProduccion>().WithMany().HasForeignKey(x => x.OrdenId);
        });
        builder.Entity<OrdenProduccion>(entity=>
        {
            entity.ToTable("ordenes_produccion");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.RecetaId).HasColumnName("receta_id");entity.Property(x=>x.ProductoId).HasColumnName("producto_id");
            entity.Property(x=>x.CantidadPlaneada).HasColumnName("cantidad_planeada").HasPrecision(14,3);entity.Property(x=>x.CantidadProducida).HasColumnName("cantidad_producida").HasPrecision(14,3);
            entity.Property(x=>x.Estado).HasColumnName("estado");entity.Property(x=>x.RecetaSnapshot).HasColumnName("receta_snapshot").HasColumnType("jsonb");entity.Property(x=>x.Observacion).HasColumnName("observacion");
            entity.Property(x=>x.CreatedBy).HasColumnName("created_by");entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");entity.Property(x=>x.CompletadaAt).HasColumnName("completada_at");
            entity.Property(x=>x.CierreSnapshot).HasColumnName("cierre_snapshot").HasColumnType("jsonb");
            entity.Property(x=>x.OperacionId).HasColumnName("operacion_id");entity.Property(x=>x.CostoTotal).HasColumnName("costo_total").HasPrecision(14,4);
            entity.Property(x=>x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14,4);entity.Property(x=>x.ConsumoSnapshot).HasColumnName("consumo_snapshot").HasColumnType("jsonb");
        });
        builder.Entity<RecetaIngrediente>(entity=>
        {
            entity.ToTable("receta_ingredientes");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x=>x.RecetaId).HasColumnName("receta_id");entity.Property(x=>x.ProductoId).HasColumnName("producto_id");entity.Property(x=>x.Cantidad).HasColumnName("cantidad").HasPrecision(14,3);
            entity.Property(x=>x.EsOpcional).HasColumnName("es_opcional");
            entity.Property(x=>x.DestinoCombo).HasColumnName("destino_combo");
            entity.Property(x=>x.ModalidadConsumo).HasColumnName("modalidad_consumo");
        });
        builder.Entity<PosVenta>(entity=>
        {
            entity.Property(x=>x.PagoDividido).HasColumnName("pago_dividido");
            entity.ToTable("pos_ventas");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.AperturaId).HasColumnName("apertura_id");entity.Property(x=>x.CierreId).HasColumnName("cierre_id");
            entity.Property(x=>x.Numero).HasColumnName("numero").ValueGeneratedOnAdd();entity.Property(x=>x.Estado).HasColumnName("estado");
            entity.Property(x=>x.Subtotal).HasColumnName("subtotal").HasPrecision(14,2);entity.Property(x=>x.Total).HasColumnName("total").HasPrecision(14,2);
            entity.Property(x=>x.FormaPago).HasColumnName("forma_pago");entity.Property(x=>x.TipoTarjeta).HasColumnName("tipo_tarjeta");entity.Property(x=>x.Recibido).HasColumnName("recibido").HasPrecision(14,2);entity.Property(x=>x.Cambio).HasColumnName("cambio").HasPrecision(14,2);
            entity.Property(x=>x.Cliente).HasColumnName("cliente");entity.Property(x=>x.Nit).HasColumnName("nit");entity.Property(x=>x.OperacionId).HasColumnName("operacion_id");entity.Property(x=>x.CreatedBy).HasColumnName("created_by");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");entity.Property(x=>x.AutorizadoPor).HasColumnName("autorizado_por");entity.Property(x=>x.AutorizacionMotivo).HasColumnName("autorizacion_motivo");
            entity.Property(x=>x.CuentaMesaId).HasColumnName("cuenta_mesa_id");entity.Property(x=>x.MesaId).HasColumnName("mesa_id");
            entity.Property(x=>x.OrigenPedido).HasColumnName("origen_pedido");
            entity.Property(x=>x.MesaCodigo).HasColumnName("mesa_codigo");entity.Property(x=>x.MesaNombre).HasColumnName("mesa_nombre");
            entity.Property(x=>x.ResponsableAtencionUid).HasColumnName("responsable_atencion_uid");
            entity.Property(x=>x.DescuentoId).HasColumnName("descuento_id");
            entity.Property(x=>x.DescuentoCodigo).HasColumnName("descuento_codigo");
            entity.Property(x=>x.DescuentoNombre).HasColumnName("descuento_nombre");
            entity.Property(x=>x.DescuentoPorcentaje).HasColumnName("descuento_porcentaje").HasPrecision(5,2);
            entity.Property(x=>x.DescuentoMonto).HasColumnName("descuento_monto").HasPrecision(14,2);
            entity.Property(x=>x.EsCortesia).HasColumnName("es_cortesia");
            entity.Property(x=>x.DescuentoAutorizadoPor).HasColumnName("descuento_autorizado_por");
            entity.Property(x=>x.DescuentoAutorizadoNombre).HasColumnName("descuento_autorizado_nombre");
            entity.Property(x=>x.DescuentoMotivo).HasColumnName("descuento_motivo");
            entity.Property(x=>x.AnuladaAt).HasColumnName("anulada_at");
            entity.Property(x=>x.AnuladaPor).HasColumnName("anulada_por");
            entity.Property(x=>x.AnuladaPorNombre).HasColumnName("anulada_por_nombre");
            entity.Property(x=>x.AnuladaMotivo).HasColumnName("anulada_motivo");
            entity.HasIndex(x=>new{x.AperturaId,x.OperacionId}).IsUnique();
        });
        builder.Entity<PosDescuento>(entity=>
        {
            entity.ToTable("pos_descuentos");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x=>x.Codigo).HasColumnName("codigo");
            entity.Property(x=>x.Nombre).HasColumnName("nombre");
            entity.Property(x=>x.Porcentaje).HasColumnName("porcentaje").HasPrecision(5,2);
            entity.Property(x=>x.Activo).HasColumnName("activo");
            entity.Property(x=>x.AplicaTodosAdmins).HasColumnName("aplica_todos_admins");
            entity.Property(x=>x.PermiteCodigo).HasColumnName("permite_codigo");
            entity.Property(x=>x.CreatedBy).HasColumnName("created_by");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<PosDescuentoUsuario>(entity=>
        {
            entity.ToTable("pos_descuento_usuarios");entity.HasKey(x=>new{x.DescuentoId,x.UsuarioUid});
            entity.Property(x=>x.DescuentoId).HasColumnName("descuento_id");
            entity.Property(x=>x.UsuarioUid).HasColumnName("usuario_uid");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<ProductoComplemento>(entity =>
        {
            entity.ToTable("producto_complementos");
            entity.HasKey(x => new { x.ProductoId, x.ComplementoId });
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.ComplementoId).HasColumnName("complemento_id");
        });
        builder.Entity<PosVentaItem>(entity=>
        {
            entity.Property(x=>x.ComplementoId).HasColumnName("complemento_id");
            entity.Property(x=>x.ComplementoNombre).HasColumnName("complemento_nombre");
            entity.Property(x=>x.PreparacionSnapshot).HasColumnName("preparacion_snapshot");
            entity.Property(x=>x.RecetaSnapshot).HasColumnName("receta_snapshot").HasColumnType("jsonb");
            entity.ToTable("pos_venta_items");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").ValueGeneratedOnAdd();entity.Property(x=>x.VentaId).HasColumnName("venta_id");
            entity.Property(x=>x.ProductoId).HasColumnName("producto_id");entity.Property(x=>x.ProductoNombre).HasColumnName("producto_nombre");entity.Property(x=>x.Cantidad).HasColumnName("cantidad").HasPrecision(14,3);
            entity.Property(x=>x.PrecioUnitario).HasColumnName("precio_unitario").HasPrecision(14,2);entity.Property(x=>x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14,4);
            entity.Property(x=>x.Subtotal).HasColumnName("subtotal").HasPrecision(14,2);entity.Property(x=>x.ConsumoSnapshot).HasColumnName("consumo_snapshot").HasColumnType("jsonb");
            entity.Property(x=>x.FaltantesSnapshot).HasColumnName("faltantes_snapshot").HasColumnType("jsonb");entity.Property(x=>x.AutorizadoPor).HasColumnName("autorizado_por");entity.Property(x=>x.AutorizacionMotivo).HasColumnName("autorizacion_motivo");
            entity.Property(x=>x.CuentaMesaItemId).HasColumnName("cuenta_mesa_item_id");
            entity.Property(x=>x.DestinoAnulacion).HasColumnName("destino_anulacion");
            entity.Property(x=>x.MotivoAnulacion).HasColumnName("motivo_anulacion");
            entity.Property(x=>x.AnuladoAt).HasColumnName("anulado_at");
            entity.Property(x=>x.AnuladoPor).HasColumnName("anulado_por");
        });
        builder.Entity<PosIncidencia>(entity=>
        {
            entity.ToTable("pos_incidencias");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.VentaId).HasColumnName("venta_id");entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.CajeroUid).HasColumnName("cajero_uid");
            entity.Property(x=>x.Tipo).HasColumnName("tipo");entity.Property(x=>x.Detalle).HasColumnName("detalle").HasColumnType("jsonb");entity.Property(x=>x.Estado).HasColumnName("estado");
            entity.Property(x=>x.ResueltaPor).HasColumnName("resuelta_por");entity.Property(x=>x.ResueltaAt).HasColumnName("resuelta_at");entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<CierreBancarioMes>(entity=>
        {
            entity.ToTable("cierres_bancarios");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");entity.Property(x=>x.CuentaId).HasColumnName("cuenta_id");entity.Property(x=>x.Mes).HasColumnName("mes");
            entity.Property(x=>x.SaldoSistema).HasColumnName("saldo_sistema").HasPrecision(14,2);entity.Property(x=>x.SaldoBanco).HasColumnName("saldo_banco").HasPrecision(14,2);
            entity.Property(x=>x.Diferencia).HasColumnName("diferencia").HasPrecision(14,2);entity.Property(x=>x.Observacion).HasColumnName("observacion");
            entity.Property(x=>x.AjusteMovimientoId).HasColumnName("ajuste_movimiento_id");entity.Property(x=>x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb");
            entity.Property(x=>x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");entity.HasIndex(x=>new{x.CuentaId,x.Mes}).IsUnique();
        });
        builder.Entity<TipoGasto>(entity=>
        {
            entity.ToTable("tipos_gasto");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id");entity.Property(x=>x.Nombre).HasColumnName("nombre");entity.Property(x=>x.Activo).HasColumnName("activo");
        });
        builder.Entity<BeneficiarioGasto>(entity=>
        {
            entity.ToTable("beneficiarios_gasto");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id");entity.Property(x=>x.Nombre).HasColumnName("nombre");entity.Property(x=>x.Activo).HasColumnName("activo");
        });
        builder.Entity<Deposito>(entity=>
        {
            entity.ToTable("depositos");entity.HasKey(x=>x.Id);entity.Property(x=>x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x=>x.SucursalId).HasColumnName("sucursal_id");entity.Property(x=>x.AperturaId).HasColumnName("apertura_id");entity.Property(x=>x.FechaAt).HasColumnName("fecha_at");
            entity.Property(x=>x.Monto).HasColumnName("monto").HasPrecision(14,2);entity.Property(x=>x.UsuarioUid).HasColumnName("usuario_uid");entity.Property(x=>x.Username).HasColumnName("username");
            entity.Property(x=>x.Referencia).HasColumnName("referencia");entity.Property(x=>x.Observacion).HasColumnName("observacion");entity.Property(x=>x.Estado).HasColumnName("estado");
            entity.Property(x=>x.AnuladoPor).HasColumnName("anulado_por");entity.Property(x=>x.AnuladoAt).HasColumnName("anulado_at");entity.Property(x=>x.CreatedAt).HasColumnName("created_at");
            entity.Property(x=>x.UpdatedAt).HasColumnName("updated_at");entity.Property(x=>x.LiquidacionId).HasColumnName("liquidacion_id");entity.Property(x=>x.CuentaBancariaId).HasColumnName("cuenta_bancaria_id");
        });
        builder.Entity<Liquidacion>(entity =>
        {
            entity.ToTable("liquidaciones"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.CierreId).HasColumnName("cierre_id"); entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.TurnoId).HasColumnName("turno_id"); entity.Property(x => x.FechaCierre).HasColumnName("fecha_cierre");
            entity.Property(x => x.Tipo).HasColumnName("tipo"); entity.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2);
            entity.Property(x => x.FechaAt).HasColumnName("fecha_at"); entity.Property(x => x.Banco).HasColumnName("banco");
            entity.Property(x => x.Referencia).HasColumnName("referencia"); entity.Property(x => x.Recibio).HasColumnName("recibio");
            entity.Property(x => x.Beneficiario).HasColumnName("beneficiario"); entity.Property(x => x.TipoPago).HasColumnName("tipo_pago");
            entity.Property(x => x.Descripcion).HasColumnName("descripcion"); entity.Property(x => x.FormaPago).HasColumnName("forma_pago");
            entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id"); entity.Property(x => x.ArchivoUrl).HasColumnName("archivo_url");
            entity.Property(x => x.Observacion).HasColumnName("observacion"); entity.Property(x => x.DetalleJson).HasColumnName("detalle").HasColumnType("jsonb");
            entity.Property(x => x.Estado).HasColumnName("estado"); entity.Property(x => x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at"); entity.Property(x => x.AnuladoPorJson).HasColumnName("anulado_por").HasColumnType("jsonb");
            entity.Property(x => x.AnuladoAt).HasColumnName("anulado_at"); entity.Property(x => x.AnuladoMotivo).HasColumnName("anulado_motivo");
            entity.Property(x => x.CuentaBancariaId).HasColumnName("cuenta_bancaria_id");
        });
        builder.Entity<CierreLiquidacionEstado>(entity =>
        {
            entity.HasNoKey(); entity.ToView("v_cierres_liquidacion");
            entity.Property(x => x.CierreId).HasColumnName("cierre_id"); entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.Fecha).HasColumnName("fecha"); entity.Property(x => x.TurnoId).HasColumnName("turno_id");
            entity.Property(x => x.Username).HasColumnName("username"); entity.Property(x => x.CierreAt).HasColumnName("cierre_at");
            entity.Property(x => x.Estado).HasColumnName("estado"); entity.Property(x => x.Efectivo).HasColumnName("efectivo");
            entity.Property(x => x.Aplicado).HasColumnName("aplicado"); entity.Property(x => x.Pendiente).HasColumnName("pendiente");
            entity.Property(x => x.EstadoLiquidacion).HasColumnName("estado_liquidacion");
        });
        builder.Entity<InstruccionLiquidacion>(entity =>
        {
            entity.ToTable("instrucciones_liquidacion"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.CierreId).HasColumnName("cierre_id"); entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.Tipo).HasColumnName("tipo"); entity.Property(x => x.Destino).HasColumnName("destino");
            entity.Property(x => x.Monto).HasColumnName("monto").HasPrecision(14, 2); entity.Property(x => x.Banco).HasColumnName("banco");
            entity.Property(x => x.Cuenta).HasColumnName("cuenta"); entity.Property(x => x.Referencia).HasColumnName("referencia");
            entity.Property(x => x.CreatedByJson).HasColumnName("created_by").HasColumnType("jsonb"); entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.UpdatedByJson).HasColumnName("updated_by").HasColumnType("jsonb"); entity.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            entity.Property(x => x.Estado).HasColumnName("estado"); entity.Property(x => x.LiquidacionId).HasColumnName("liquidacion_id");
            entity.Property(x => x.ConfirmadoPorJson).HasColumnName("confirmado_por").HasColumnType("jsonb"); entity.Property(x => x.ConfirmadoAt).HasColumnName("confirmado_at");
            entity.Property(x => x.ArchivoUrl).HasColumnName("archivo_url"); entity.Property(x => x.NoRealizadoMotivo).HasColumnName("no_realizado_motivo");
            entity.Property(x => x.NoRealizadoPorJson).HasColumnName("no_realizado_por").HasColumnType("jsonb"); entity.Property(x => x.NoRealizadoAt).HasColumnName("no_realizado_at");
            entity.Property(x => x.CuentaBancariaId).HasColumnName("cuenta_bancaria_id"); entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id");
            entity.Property(x => x.ProveedorCuentaId).HasColumnName("proveedor_cuenta_id"); entity.Property(x => x.CuentaPorPagarId).HasColumnName("cuenta_por_pagar_id");
            entity.Property(x => x.Factura).HasColumnName("factura");
        });
        builder.Entity<Tarea>(entity =>
        {
            entity.ToTable("tareas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Titulo).HasColumnName("titulo"); entity.Property(x => x.Descripcion).HasColumnName("descripcion");
            entity.Property(x => x.InicioAt).HasColumnName("inicio_at"); entity.Property(x => x.FinAt).HasColumnName("fin_at");
            entity.Property(x => x.Prioridad).HasColumnName("prioridad"); entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.Categoria).HasColumnName("categoria"); entity.Property(x => x.Frecuencia).HasColumnName("frecuencia");
            entity.Property(x => x.AlertaJson).HasColumnName("alerta").HasColumnType("jsonb");
            entity.Property(x => x.Visibilidad).HasColumnName("visibilidad"); entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.OwnerUid).HasColumnName("owner_uid"); entity.Property(x => x.CompletadoAt).HasColumnName("completado_at");
            entity.Property(x => x.OrigenLocal).HasColumnName("origen_local");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
            entity.Property(x => x.Seguimiento).HasColumnName("seguimiento").HasDefaultValue("fecha");
            entity.Property(x => x.CompletadoPorJson).HasColumnName("completado_por").HasColumnType("jsonb");
            entity.HasIndex(x => new { x.OwnerUid, x.OrigenLocal }).IsUnique().HasFilter("origen_local IS NOT NULL");
            entity.HasIndex(x => x.InicioAt);
        });
        builder.Entity<ArchivoComprobante>(entity =>
        {
            entity.ToTable("archivos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Nombre).HasColumnName("nombre"); entity.Property(x => x.Mime).HasColumnName("mime");
            entity.Property(x => x.SizeBytes).HasColumnName("size_bytes"); entity.Property(x => x.Data).HasColumnName("data");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at"); entity.Property(x => x.Retener).HasColumnName("retener");
            entity.Property(x => x.EliminadoAt).HasColumnName("eliminado_at");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
        });
        builder.Entity<Compra>(entity =>
        {
            entity.ToTable("compras"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id"); entity.Property(x => x.AperturaId).HasColumnName("apertura_id");
            entity.Property(x => x.CierreId).HasColumnName("cierre_id"); entity.Property(x => x.ProveedorId).HasColumnName("proveedor_id");
            entity.Property(x => x.ProveedorNombre).HasColumnName("proveedor_nombre"); entity.Property(x => x.Documento).HasColumnName("documento");
            entity.Property(x => x.Fecha).HasColumnName("fecha"); entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.FormaPago).HasColumnName("forma_pago"); entity.Property(x => x.Observaciones).HasColumnName("observaciones");
            entity.Property(x => x.FormaPagoDetalle).HasColumnName("forma_pago_detalle");
            entity.Property(x => x.Total).HasColumnName("total").HasPrecision(14,2); entity.Property(x => x.PagoId).HasColumnName("pago_id");
            entity.Property(x => x.CuentaPorPagarId).HasColumnName("cuenta_por_pagar_id"); entity.Property(x => x.CreatedBy).HasColumnName("created_by");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()"); entity.Property(x => x.ArchivoUrl).HasColumnName("archivo_url");
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.AnuladaAt).HasColumnName("anulada_at");
            entity.Property(x => x.AnuladaPorUid).HasColumnName("anulada_por_uid");
            entity.Property(x => x.AnuladaPorNombre).HasColumnName("anulada_por_nombre");
            entity.Property(x => x.AnuladaMotivo).HasColumnName("anulada_motivo");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
        });
        builder.Entity<CompraItem>(entity =>
        {
            entity.Property(x => x.CostoBaseBodega).HasColumnName("costo_base_bodega").HasPrecision(18,6);
            entity.ToTable("compra_items"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd(); entity.Property(x => x.CompraId).HasColumnName("compra_id");
            entity.Property(x => x.Producto).HasColumnName("producto"); entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(12,3);
            entity.Property(x => x.PrecioUnitario).HasColumnName("precio_unitario").HasPrecision(14,2); entity.Property(x => x.Subtotal).HasColumnName("subtotal").HasPrecision(14,2);
            entity.Property(x => x.ProductoId).HasColumnName("producto_id"); entity.Property(x => x.InventarioAplicado).HasColumnName("inventario_aplicado");
            entity.Property(x => x.PresentacionNombre).HasColumnName("presentacion_nombre");
            entity.Property(x => x.CantidadPresentacion).HasColumnName("cantidad_presentacion").HasPrecision(14, 3);
            entity.Property(x => x.FactorConversion).HasColumnName("factor_conversion").HasPrecision(14, 4);
            entity.Property(x => x.ContenidoVariable).HasColumnName("contenido_variable");
            entity.Property(x => x.ContenidoRealDetalle).HasColumnName("contenido_real_detalle");
        });
        builder.Entity<Sucursal>(entity =>
        {
            entity.ToTable("sucursales");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasMaxLength(80);
            entity.Property(x => x.Nombre).HasColumnName("nombre").HasMaxLength(200).IsRequired();
            entity.Property(x => x.Empresa).HasColumnName("empresa").HasMaxLength(200).IsRequired();
            entity.Property(x => x.Ubicacion).HasColumnName("ubicacion").HasMaxLength(240).IsRequired();
            entity.Property(x => x.LogoUrl).HasColumnName("logo_url");
            entity.Property(x => x.Activa).HasColumnName("activo");
            entity.Property(x => x.MostrarGuiasPos).HasColumnName("mostrar_guias_pos").HasDefaultValue(true);
            entity.Property(x => x.PermitirVentaSinExistenciasPos).HasColumnName("permitir_venta_sin_existencias_pos").HasDefaultValue(false);
            entity.Property(x => x.KpiDepositos).HasColumnName("kpi_depositos").HasPrecision(14, 2);
            entity.Property(x => x.ReservaApertura).HasColumnName("reserva_apertura").HasPrecision(14, 2);
            entity.Property(x => x.ComisionTarjeta).HasColumnName("comision_tarjeta").HasPrecision(5, 2);
            entity.Property(x => x.ComisionPedidosYa).HasColumnName("comision_pedidosya").HasPrecision(5, 2);
            entity.Property(x => x.ModalidadCaja).HasColumnName("modalidad_caja").HasMaxLength(30);
            entity.Property(x => x.ExtrasJson).HasColumnName("extras").HasColumnType("jsonb");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.Nombre);
        });
        builder.Entity<ZonaMesa>(entity =>
        {
            entity.ToTable("zonas_mesas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.Nombre).HasColumnName("nombre");
            entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.Activa).HasColumnName("activa");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<MesaConfiguracionSucursal>(entity =>
        {
            entity.ToTable("mesas_configuracion"); entity.HasKey(x => x.SucursalId);
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.Habilitado).HasColumnName("habilitado");
            entity.Property(x => x.VistaPosDefault).HasColumnName("vista_pos_default");
            entity.Property(x => x.ZonaInicialId).HasColumnName("zona_inicial_id");
            entity.Property(x => x.PoliticaPrepararAntesPago).HasColumnName("politica_preparar_antes_pago");
            entity.Property(x => x.PoliticaConsumo).HasColumnName("politica_consumo");
            entity.Property(x => x.PoliticaLiberacion).HasColumnName("politica_liberacion");
            entity.Property(x => x.PoliticaCierreTurno).HasColumnName("politica_cierre_turno");
            entity.Property(x => x.PoliticaPrecioEnviado).HasColumnName("politica_precio_enviado");
            entity.Property(x => x.VersionPolitica).HasColumnName("version_politica");
            entity.Property(x => x.UpdatedBy).HasColumnName("updated_by");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<Mesa>(entity =>
        {
            entity.ToTable("mesas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.ZonaId).HasColumnName("zona_id");
            entity.Property(x => x.Codigo).HasColumnName("codigo");
            entity.Property(x => x.Nombre).HasColumnName("nombre");
            entity.Property(x => x.Capacidad).HasColumnName("capacidad");
            entity.Property(x => x.Forma).HasColumnName("forma");
            entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.Activa).HasColumnName("activa");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<MesaLoteOperacion>(entity =>
        {
            entity.ToTable("mesas_lotes_operaciones"); entity.HasKey(x => x.OperacionId);
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.ResultadoJson).HasColumnName("resultado_json").HasColumnType("jsonb");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<DistribucionMesas>(entity =>
        {
            entity.ToTable("distribuciones_mesas"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.ZonaId).HasColumnName("zona_id");
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.AnchoRef).HasColumnName("ancho_ref");
            entity.Property(x => x.AltoRef).HasColumnName("alto_ref");
            entity.Property(x => x.Version).HasColumnName("version");
            entity.Property(x => x.PosicionesJson).HasColumnName("posiciones_json").HasColumnType("jsonb");
            entity.Property(x => x.AutorUid).HasColumnName("autor_uid");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<CuentaMesa>(entity =>
        {
            entity.Property(x => x.DescuentoSnapshot).HasColumnName("descuento_snapshot").HasColumnType("jsonb");
            entity.ToTable("cuentas_mesa"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Numero).HasColumnName("numero").ValueGeneratedOnAdd();
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.MesaId).HasColumnName("mesa_id");
            entity.Property(x => x.OrigenPedido).HasColumnName("origen_pedido");
            entity.Property(x => x.MesaCodigoHistorico).HasColumnName("mesa_codigo_historico");
            entity.Property(x => x.MesaNombreHistorico).HasColumnName("mesa_nombre_historico");
            entity.Property(x => x.ZonaNombreHistorico).HasColumnName("zona_nombre_historico");
            entity.Property(x => x.ResponsableUid).HasColumnName("responsable_uid");
            entity.Property(x => x.CreadoPorUid).HasColumnName("creado_por_uid");
            entity.Property(x => x.AperturaOrigenId).HasColumnName("apertura_origen_id");
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.MesaOcupada).HasColumnName("mesa_ocupada");
            entity.Property(x => x.Version).HasColumnName("version");
            entity.Property(x => x.Nota).HasColumnName("nota");
            entity.Property(x => x.Cliente).HasColumnName("cliente");
            entity.Property(x => x.Nit).HasColumnName("nit");
            entity.Property(x => x.PoliticaSnapshotJson).HasColumnName("politica_snapshot_json").HasColumnType("jsonb");
            entity.Property(x => x.VentaId).HasColumnName("venta_id");
            entity.Property(x => x.CobradoPorUid).HasColumnName("cobrado_por_uid");
            entity.Property(x => x.AperturaCobroId).HasColumnName("apertura_cobro_id");
            entity.Property(x => x.OperacionAperturaId).HasColumnName("operacion_apertura_id");
            entity.Property(x => x.OperacionCobroId).HasColumnName("operacion_cobro_id");
            entity.Property(x => x.AbiertaAt).HasColumnName("abierta_at").HasDefaultValueSql("now()");
            entity.Property(x => x.PagadaAt).HasColumnName("pagada_at");
            entity.Property(x => x.FinalizadaAt).HasColumnName("finalizada_at");
            entity.Property(x => x.CanceladaAt).HasColumnName("cancelada_at");
            entity.Property(x => x.CanceladaPorUid).HasColumnName("cancelada_por_uid");
            entity.Property(x => x.CancelacionMotivo).HasColumnName("cancelacion_motivo");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<EnvioMesa>(entity =>
        {
            entity.ToTable("envios_mesa"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.CuentaId).HasColumnName("cuenta_id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.NumeroEnvio).HasColumnName("numero_envio");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.Nota).HasColumnName("nota");
            entity.Property(x => x.ComandaId).HasColumnName("comanda_id");
            entity.Property(x => x.RequiereCocina).HasColumnName("requiere_cocina");
            entity.Property(x => x.TieneDirectos).HasColumnName("tiene_directos");
            entity.Property(x => x.EntregadoDirecto).HasColumnName("entregado_directo");
            entity.Property(x => x.EntregadoAt).HasColumnName("entregado_at");
            entity.Property(x => x.EntregadoPorUid).HasColumnName("entregado_por_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<CuentaMesaItem>(entity =>
        {
            entity.Property(x => x.ClaveBorrador).HasColumnName("clave_borrador");
            entity.ToTable("cuenta_mesa_items"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.CuentaId).HasColumnName("cuenta_id");
            entity.Property(x => x.EnvioId).HasColumnName("envio_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.ProductoNombre).HasColumnName("producto_nombre");
            entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.PrecioUnitario).HasColumnName("precio_unitario").HasPrecision(14, 2);
            entity.Property(x => x.PrecioCatalogo).HasColumnName("precio_catalogo").HasPrecision(14, 2);
            entity.Property(x => x.CostoUnitario).HasColumnName("costo_unitario").HasPrecision(14, 4);
            entity.Property(x => x.Subtotal).HasColumnName("subtotal").HasPrecision(14, 2);
            entity.Property(x => x.Nota).HasColumnName("nota");
            entity.Property(x => x.ComplementoId).HasColumnName("complemento_id");
            entity.Property(x => x.ComplementoNombre).HasColumnName("complemento_nombre");
            entity.Property(x => x.ExcluidosJson).HasColumnName("excluidos_json").HasColumnType("jsonb");
            entity.Property(x => x.RecetaSnapshot).HasColumnName("receta_snapshot").HasColumnType("jsonb");
            entity.Property(x => x.PreparacionSnapshot).HasColumnName("preparacion_snapshot");
            entity.Property(x => x.ConsumoSnapshot).HasColumnName("consumo_snapshot").HasColumnType("jsonb");
            entity.Property(x => x.FaltantesSnapshot).HasColumnName("faltantes_snapshot").HasColumnType("jsonb");
            entity.Property(x => x.InventarioConsumido).HasColumnName("inventario_consumido");
            entity.Property(x => x.RequiereCocina).HasColumnName("requiere_cocina");
            entity.Property(x => x.Estado).HasColumnName("estado");
            entity.Property(x => x.AccionConsumoCancelacion).HasColumnName("accion_consumo_cancelacion");
            entity.Property(x => x.CanceladoPorUid).HasColumnName("cancelado_por_uid");
            entity.Property(x => x.CanceladoMotivo).HasColumnName("cancelado_motivo");
            entity.Property(x => x.CanceladoAt).HasColumnName("cancelado_at");
            entity.Property(x => x.AutorizadoPorUid).HasColumnName("autorizado_por_uid");
            entity.Property(x => x.AutorizacionMotivo).HasColumnName("autorizacion_motivo");
            entity.Property(x => x.CreatedByUid).HasColumnName("created_by_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<CuentaMesaPagoItem>(entity =>
        {
            entity.ToTable("cuenta_mesa_pago_items");
            entity.HasKey(x => new { x.VentaId, x.ItemId });
            entity.Property(x => x.VentaId).HasColumnName("venta_id");
            entity.Property(x => x.ItemId).HasColumnName("item_id");
            entity.Property(x => x.Cantidad).HasColumnName("cantidad").HasPrecision(14, 3);
            entity.Property(x => x.Subtotal).HasColumnName("subtotal").HasPrecision(14, 2);
            entity.Property(x => x.DescuentoSnapshotId).HasColumnName("descuento_snapshot_id");
            entity.Property(x => x.SubtotalDescontable).HasColumnName("subtotal_descontable").HasPrecision(14, 2);
        });
        builder.Entity<CuentaMesaOperacion>(entity =>
        {
            entity.ToTable("cuentas_mesa_operaciones"); entity.HasKey(x => x.OperacionId);
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.CuentaId).HasColumnName("cuenta_id");
            entity.Property(x => x.SolicitudHash).HasColumnName("solicitud_hash");
            entity.Property(x => x.ResultadoJson).HasColumnName("resultado_json").HasColumnType("jsonb");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<CuentaMesaEvento>(entity =>
        {
            entity.ToTable("cuentas_mesa_eventos"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            entity.Property(x => x.CuentaId).HasColumnName("cuenta_id");
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.Tipo).HasColumnName("tipo");
            entity.Property(x => x.MesaAnteriorId).HasColumnName("mesa_anterior_id");
            entity.Property(x => x.MesaAnteriorLabel).HasColumnName("mesa_anterior_label");
            entity.Property(x => x.MesaNuevaId).HasColumnName("mesa_nueva_id");
            entity.Property(x => x.MesaNuevaLabel).HasColumnName("mesa_nueva_label");
            entity.Property(x => x.ResponsableAnteriorUid).HasColumnName("responsable_anterior_uid");
            entity.Property(x => x.ResponsableNuevoUid).HasColumnName("responsable_nuevo_uid");
            entity.Property(x => x.ActorUid).HasColumnName("actor_uid");
            entity.Property(x => x.AutorizadoPorUid).HasColumnName("autorizado_por_uid");
            entity.Property(x => x.Motivo).HasColumnName("motivo");
            entity.Property(x => x.OperacionId).HasColumnName("operacion_id");
            entity.Property(x => x.DetalleJson).HasColumnName("detalle_json").HasColumnType("jsonb");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        });
        builder.Entity<AreaPreparacion>(entity =>
        {
            entity.ToTable("areas_preparacion"); entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()::text");
            entity.Property(x => x.Nombre).HasColumnName("nombre");
            entity.Property(x => x.Descripcion).HasColumnName("descripcion");
            entity.Property(x => x.EsPredeterminada).HasColumnName("es_predeterminada");
            entity.Property(x => x.Activa).HasColumnName("activa");
            entity.Property(x => x.Orden).HasColumnName("orden");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<AreaPreparacionSucursal>(entity =>
        {
            entity.ToTable("area_preparacion_sucursal"); entity.HasKey(x => new { x.SucursalId, x.AreaId });
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.AreaId).HasColumnName("area_id");
            entity.Property(x => x.Impresora).HasColumnName("impresora");
            entity.Property(x => x.ImpresoraModo).HasColumnName("impresora_modo");
            entity.Property(x => x.MetodoEntrega).HasColumnName("metodo_entrega");
            entity.Property(x => x.OrigenImpresion).HasColumnName("origen_impresion");
            entity.Property(x => x.TonoAlerta).HasColumnName("tono_alerta");
            entity.Property(x => x.IntervaloMs).HasColumnName("intervalo_ms");
            entity.Property(x => x.VolumenAlerta).HasColumnName("volumen_alerta");
            entity.Property(x => x.SonidoNuevaOrden).HasColumnName("sonido_nueva_orden");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
        builder.Entity<ProductoImpresoraComanda>(entity =>
        {
            entity.ToTable("producto_impresora_comanda"); entity.HasKey(x => new { x.SucursalId, x.ProductoId });
            entity.Property(x => x.SucursalId).HasColumnName("sucursal_id");
            entity.Property(x => x.ProductoId).HasColumnName("producto_id");
            entity.Property(x => x.Impresora).HasColumnName("impresora");
            entity.Property(x => x.ImpresoraModo).HasColumnName("impresora_modo");
            entity.Property(x => x.UsarHerencia).HasColumnName("usar_herencia");
            entity.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");
        });
    }
}

public sealed class SucursalRepository(ControlOperativoDbContext db) : ISucursalRepository
{
    public async Task<IReadOnlyList<SucursalResumen>> ListarAsync(CancellationToken cancellationToken) =>
        await db.Sucursales.AsNoTracking()
            .OrderBy(x => x.Ubicacion)
            .Select(x => new SucursalResumen(x.Id, x.Nombre, x.Empresa, x.Ubicacion, x.LogoUrl, x.Activa,
                x.KpiDepositos, x.ReservaApertura, x.ComisionTarjeta, x.ComisionPedidosYa, x.ModalidadCaja, x.ExtrasJson))
            .ToListAsync(cancellationToken);

    public async Task<string> CrearAsync(SucursalDatos data, CancellationToken ct)
    {
        var entity = Sucursal.Crear(Guid.NewGuid().ToString(), data.Nombre, data.Empresa, data.Ubicacion, data.LogoUrl,
            data.Activa, data.ComisionTarjeta, data.ComisionPedidosYa, data.ModalidadCaja, data.ExtrasJson);
        db.Sucursales.Add(entity); await db.SaveChangesAsync(ct); return entity.Id;
    }
    public async Task<bool> ActualizarAsync(string id, SucursalDatos data, CancellationToken ct)
    {
        var entity = await db.Sucursales.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null) return false;
        entity.Actualizar(data.Nombre, data.Empresa, data.Ubicacion, data.LogoUrl, data.LogoEnviado, data.Activa,
            data.ComisionTarjeta, data.ComisionPedidosYa, data.ModalidadCaja, data.ExtrasJson);
        await db.SaveChangesAsync(ct); return true;
    }
    public async Task<bool> EliminarAsync(string id, CancellationToken ct)
    {
        var entity = await db.Sucursales.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null) return false;
        db.Sucursales.Remove(entity); await db.SaveChangesAsync(ct); return true;
    }
}
