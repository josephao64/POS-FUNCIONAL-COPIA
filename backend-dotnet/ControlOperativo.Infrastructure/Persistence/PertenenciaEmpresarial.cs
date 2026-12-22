using ControlOperativo.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ControlOperativo.Infrastructure.Persistence;

internal static class PertenenciaEmpresarial
{
    public static void Configurar(ModelBuilder builder)
    {
        builder.Entity<EmpresaOrganizacion>(entity =>
        {
            // Salvaguarda temporal: no admitir otra empresa mientras haya consultas
            // operativas globales. No constituye aislamiento multiempresa completo.
            entity.ToTable("empresas", table => table.HasCheckConstraint(
                "empresas_despliegue_actual_ck", "id = 'empresa-principal'"));
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.Nombre).HasColumnName("nombre").IsRequired();
            entity.HasData(new EmpresaOrganizacion());
        });

        Registrar<Sucursal>(builder);
        Registrar<UsuarioCuenta>(builder);
        Registrar<Producto>(builder);
        Registrar<ProductoGrupo>(builder);
        Registrar<CategoriaProducto>(builder);
        Registrar<Receta>(builder);
        Registrar<Proveedor>(builder);
        Registrar<DashboardPreferencia>(builder);
    }

    private static void Registrar<T>(ModelBuilder builder) where T : class
    {
        var entity = builder.Entity<T>();
        entity.Property<string>("EmpresaId").HasColumnName("empresa_id")
            .HasDefaultValue(EmpresaOrganizacion.PrincipalId).IsRequired();
        entity.HasIndex("EmpresaId");
        entity.HasOne<EmpresaOrganizacion>().WithMany().HasForeignKey("EmpresaId")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
