using System.IO.Compression;
using System.Text;
using ControlOperativo.Application.Abstractions;
using ControlOperativo.Domain.Entities;
using ControlOperativo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

internal static class CargaInventarioChecks
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("OK: " + message);
    }

    public static async Task RunUnitAsync()
    {
        SucursalOpcion[] branches = [new("s1", "Sucursal 1"), new("s2", "Sucursal 2")];
        var super = new ActorInventario("u-sa", "super", "superadmin", null, null);
        var adminS1 = new ActorInventario("u-a1", "admin1", "admin", "s1", null);

        Check(ReglasCargaInventario.ResolverSucursal("all", super, branches) == "s1",
            "CARGA regla: superadmin con sucursal 'all' resuelve a sucursal activa");
        Check(ReglasCargaInventario.ResolverSucursal("", adminS1, branches) == "s1",
            "CARGA regla: admin opera en su propia sucursal");

        var forbidden = false;
        try { ReglasCargaInventario.ResolverSucursal("s2", adminS1, branches); }
        catch (UnauthorizedAccessException) { forbidden = true; }
        Check(forbidden, "CARGA regla: admin bloqueado al solicitar otra sucursal");

        CargaInventarioProductoOpcion[] catalog =
        [
            new("p1", "ELOTE EN VASO", "ELO-1", "7501001", "UNIDAD", "NoTransformado", 5m, 10m),
            new("p2", "QUESO RALLADO", "", "7501002", "LB", "Insumo", 0m, 25m),
            new("p3", "ACEITE VEGETAL", "ACE-1", "", "LITRO", "Insumo", 8m, 15m)
        ];

        var opId = Guid.NewGuid().ToString("D");
        var resRepos = ReglasCargaInventario.ValidarFilas(
            "Reposicion",
            opId,
            [
                new("ELO-1", "2.5", "11.50"),
                new("7501002", "3", "")
            ],
            catalog);
        Check(resRepos.EsConfirmable && resRepos.FilasValidas.Count == 2
              && resRepos.FilasValidas[0].ExistenciaResultante == 7.5m
              && resRepos.FilasValidas[0].ActualizarCosto
              && resRepos.FilasValidas[1].ProductoId == "p2"
              && resRepos.FilasValidas[1].ExistenciaResultante == 3m,
            "CARGA regla: reposición valida código, código de barras, suma decimales y costo");

        var resInitZero = ReglasCargaInventario.ValidarFilas(
            "Inicial",
            opId,
            [
                new("p2", "0", ""),
                new("ACEITE VEGETAL", "3", "")
            ],
            catalog);
        Check(resInitZero.EsConfirmable && resInitZero.FilasValidas.Count == 2
              && resInitZero.FilasValidas[0].Diferencia == 0m
              && resInitZero.FilasValidas[1].Diferencia == -5m,
            "CARGA regla: carga inicial permite 0 -> 0 y reducciones por conteo");

        var resErrors = ReglasCargaInventario.ValidarFilas(
            "Reposicion",
            opId,
            [
                new("ELO-1", "0", ""),
                new("ELO-1", "2", ""),
                new("NO-EXISTE", "1", ""),
                new("ACE-1", "1.1234", "-5"),
                new("", "5", ""),
                new("7501002", "", "12.345")
            ],
            catalog);
        Check(!resErrors.EsConfirmable && resErrors.Errores.Count >= 7,
            "CARGA regla: detecta cantidad vacía/0 en reposición, duplicado, inexistente, sin producto y decimales/costo inválidos");

        Check(ReglasCargaInventario.NormalizarPestana("historial") == "historial"
              && ReglasCargaInventario.NormalizarPestana("importar") == "importar"
              && ReglasCargaInventario.NormalizarPestana("desconocida") == "manual",
            "CARGA regla: normaliza pestañas de la pantalla de carga");

        var qpOk = ReglasCargaInventario.ValidarProductoRapido(new CrearProductoRapidoCargaDatos(
            "s1", "  agua pura  500 ml ", "NoTransformado", "unidad", "Bebidas", " agu-1 ", " 75010 ", 8.50m, 4.25m, true));
        Check(qpOk.Nombre == "AGUA PURA 500 ML" && qpOk.Unidad == "UNIDAD" && qpOk.Codigo == "AGU-1"
              && qpOk.Categoria == "BEBIDAS" && qpOk.Vendible && qpOk.PrecioVenta == 8.50m,
            "CARGA producto rápido: normaliza mayúsculas, unidad válida y datos de venta");

        var qpInsumo = ReglasCargaInventario.ValidarProductoRapido(new CrearProductoRapidoCargaDatos(
            "s1", "Azúcar blanca", "Insumo", "Libra", "", "", "", 99m, 5.50m, true));
        Check(!qpInsumo.Vendible && qpInsumo.PrecioVenta == 0m && qpInsumo.Unidad == "LIBRA",
            "CARGA producto rápido: insumo desactiva venta en caja y fija precio 0");

        var qpRechazaPrecio = false;
        try
        {
            ReglasCargaInventario.ValidarProductoRapido(new CrearProductoRapidoCargaDatos(
                "s1", "Refresco", "NoTransformado", "Unidad", "", "", "", 0m, 2m, true));
        }
        catch (InvalidOperationException) { qpRechazaPrecio = true; }
        Check(qpRechazaPrecio, "CARGA producto rápido: exige precio > 0 si es vendible en caja");

        // CSV con BOM, comillas con coma interna y delimitador ';'
        var csvComma = "\uFEFFcodigo_o_sku,cantidad,costo_unitario\r\n\"ELOTE, GRANDE\",2.5,12.25\r\n7501002,4\r\n";
        await using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(csvComma)))
        {
            var rows = await ReglasCargaInventario.LeerArchivoAsync(ms, "carga.csv", ms.Length, default);
            Check(rows.Count == 2 && rows[0].Producto == "ELOTE, GRANDE" && rows[0].Costo == "12.25" && rows[1].Costo == "",
                "CARGA archivo: CSV soporta BOM, comillas con coma y costo opcional");
        }

        var csvSemi = "codigo_o_sku;cantidad;costo_unitario\nELO-1;3;9.50\n";
        await using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(csvSemi)))
        {
            var rows = await ReglasCargaInventario.LeerArchivoAsync(ms, "carga.csv", ms.Length, default);
            Check(rows.Count == 1 && rows[0].Producto == "ELO-1" && rows[0].Cantidad == "3",
                "CARGA archivo: CSV soporta delimitador ';' de Excel en español");
        }

        // Plantilla XLSX válida + prueba de columna AA que no debe confundirse con A
        var xlsxBytes = BuildTestXlsx();
        await using (var ms = new MemoryStream(xlsxBytes))
        {
            var rows = await ReglasCargaInventario.LeerArchivoAsync(ms, "carga.xlsx", ms.Length, default);
            Check(rows.Count == 1 && rows[0].Producto == "ELO-1" && rows[0].Cantidad == "4.25" && rows[0].Costo == "12.00",
                "CARGA archivo: XLSX lee columnas exactas A/B/C ignorando AA");
        }

        var plantillaXlsx = ReglasCargaInventario.GenerarPlantillaXlsx(["Bebidas", "Antojitos"]);
        Check(plantillaXlsx.Length > 500 && plantillaXlsx[0] == (byte)'P' && plantillaXlsx[1] == (byte)'K',
            "CARGA archivo: plantilla XLSX generada como archivo ZIP válido");

        // Verificar que la plantilla incluye hojas CargaInventario + Instrucciones + estilos y excluye fila 2 de ejemplo
        await using (var ms = new MemoryStream(plantillaXlsx))
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: true))
        {
            Check(zip.GetEntry("xl/styles.xml") is not null
                  && zip.GetEntry("xl/worksheets/sheet1.xml") is not null
                  && zip.GetEntry("xl/worksheets/sheet2.xml") is not null,
                "CARGA plantilla: incluye estilos, hoja CargaInventario y hoja Instrucciones");
            using var wbReader = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open());
            var wbXml = await wbReader.ReadToEndAsync();
            Check(wbXml.Contains("CargaInventario") && wbXml.Contains("Instrucciones"),
                "CARGA plantilla: nombres de hojas CargaInventario e Instrucciones presentes");
        }

        // Análisis detallado de plantilla oficial de 6 columnas:
        // fila 2 ejemplo excluida, fila 4 vacía omitida, fila 3 válida, filas 5..7 con múltiples errores y duplicado
        CargaInventarioProductoOpcion[] catalogConCat =
        [
            new("p1", "ELOTE EN VASO", "ELO-1", "7501001", "Unidad", "NoTransformado", 5m, 10m, "Antojitos"),
            new("p2", "QUESO RALLADO", "", "7501002", "Libra", "Insumo", 0m, 25m, "Insumos"),
            new("p3", "ACEITE VEGETAL", "ACE-1", "", "Litro", "Insumo", 8m, 15m, "Insumos")
        ];
        var xlsxCompleto = BuildOfficial6ColTestXlsx();
        await using (var ms = new MemoryStream(xlsxCompleto))
        {
            var analisis = await ReglasCargaInventario.AnalizarArchivoAsync(
                ms, "mi-carga.xlsx", ms.Length, "Reposicion", catalogConCat, ["Antojitos", "Insumos", "Bebidas"], default);
            Check(analisis.FilaEjemploExcluida
                  && analisis.FilasVaciasOmitidas == 1
                  && analisis.TotalRegistrosEncontrados == 4
                  && analisis.RegistrosValidos == 1
                  && analisis.RegistrosConErrores == 3
                  && analisis.RegistrosDuplicados == 1
                  && !analisis.EsConfirmable
                  && analisis.ErroresDetallados.Any(e => e.Fila == 5 && e.ColumnaLetra == "C" && e.ColumnaNumero == 3 && e.Motivo.Contains("negativas"))
                  && analisis.ErroresDetallados.Any(e => e.Fila == 5 && e.ColumnaLetra == "D" && e.ColumnaNumero == 4 && e.Motivo.Contains("Unidad"))
                  && analisis.ErroresDetallados.Any(e => e.Fila == 5 && e.ColumnaLetra == "E" && e.ColumnaNumero == 5 && e.Motivo.Contains("Categoría"))
                  && analisis.ErroresDetallados.Any(e => e.Fila == 6 && e.ColumnaLetra == "B" && e.ColumnaNumero == 2 && e.Valor == "Vacío")
                  && analisis.ErroresDetallados.Any(e => e.Fila == 7 && e.Motivo.Contains("duplicado")),
                "CARGA análisis Excel: excluye fila ejemplo, omite vacías y reporta todos los errores exactos con fila/columna");

            var reporteErr = ReglasCargaInventario.GenerarReporteErroresXlsx(analisis.ErroresDetallados, analisis.NombreArchivo);
            Check(reporteErr.Length > 300 && reporteErr[0] == (byte)'P' && reporteErr[1] == (byte)'K',
                "CARGA archivo: genera reporte descargable de errores en Excel (.xlsx)");
        }
    }

    public static async Task RunPostgresAsync(string connection)
    {
        var cs = new NpgsqlConnectionStringBuilder(connection);
        if (cs.Database?.EndsWith("_carga_test", StringComparison.Ordinal) != true || cs.Host is not ("localhost" or "127.0.0.1"))
            throw new InvalidOperationException("Solo una base local aislada terminada en _carga_test.");

        var options = new DbContextOptionsBuilder<ControlOperativoDbContext>().UseNpgsql(connection).Options;
        ControlOperativoDbContext Context() => new(options);

        await using (var db = Context())
        {
            if (!await db.Database.EnsureCreatedAsync())
                throw new InvalidOperationException("La base de prueba debe ser nueva y vacía.");

            // Aplicar 059 dos veces para comprobar idempotencia y constraints SQL reales
            await db.Database.ExecuteSqlRawAsync("""
                DROP TABLE IF EXISTS inventario_carga_items;
                ALTER TABLE inventario_movimientos DROP COLUMN IF EXISTS carga_id;
                DROP TABLE IF EXISTS inventario_cargas;
                """);
            // Asegurar constraint real CHECK (cantidad <> 0) como en producción (028_inventario_pos.sql)
            await db.Database.ExecuteSqlRawAsync("""
                DO $$ BEGIN
                  IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'inventario_movimientos_cantidad_check') THEN
                    ALTER TABLE inventario_movimientos ADD CONSTRAINT inventario_movimientos_cantidad_check CHECK (cantidad <> 0);
                  END IF;
                END $$;
                """);
            var sql = await File.ReadAllTextAsync("backend/db/migrations/059_cargas_inventario.sql");
            await db.Database.ExecuteSqlRawAsync(sql);
            await db.Database.ExecuteSqlRawAsync(sql);

            db.Sucursales.Add(Sucursal.Crear("s1", "Sucursal Norte", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Sucursales.Add(Sucursal.Crear("s2", "Sucursal Sur", "", "", null, true, 0, 0, "turnos", "{}"));
            db.Usuarios.Add(new UsuarioCuenta { Uid = "u-admin", Username = "AdminNorte", Role = "admin", SucursalId = "s1" });
            db.Usuarios.Add(new UsuarioCuenta { Uid = "u-admin2", Username = "AdminSur", Role = "admin", SucursalId = "s2" });
            db.Productos.AddRange(
                new Producto { Id = "p-a", Nombre = "HARINA DE MAIZ", Unidad = "LB", Activo = true, Vendible = false, Tipo = "Insumo", Codigo = "HAR-1", CostoUnitario = 4m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "p-b", Nombre = "ACEITE COCINA", Unidad = "LITRO", Activo = true, Vendible = false, Tipo = "Insumo", Codigo = "", CodigoBarras = "750999", CostoUnitario = 12m, UpdatedAt = DateTime.UtcNow },
                new Producto { Id = "p-c", Nombre = "SAL FINA", Unidad = "LB", Activo = true, Vendible = false, Tipo = "Insumo", Codigo = "SAL-1", CostoUnitario = 2m, UpdatedAt = DateTime.UtcNow }
            );
            await db.SaveChangesAsync();

            db.ExistenciasInventario.Add(new InventarioExistencia { SucursalId = "s1", ProductoId = "p-b", Cantidad = 8m, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        var admin1 = new ActorInventario("u-admin", "AdminNorte", "admin", "s1", "127.0.0.1");
        var admin2 = new ActorInventario("u-admin2", "AdminSur", "admin", "s2", "127.0.0.1");

        // 1. Carga Inicial con aumento (0 -> 10), reducción (8 -> 3) y sin cambio (0 -> 0)
        var opInicial = Guid.NewGuid().ToString("D");
        ConfirmarCargaInventarioResultado resInicial;
        await using (var db = Context())
        {
            var repo = new CargaInventarioRepository(db);
            resInicial = await repo.ConfirmarAsync(
                new ConfirmarCargaInventarioDatos("s1", "Inicial", opInicial,
                [
                    new("HAR-1", "10", "4.50", "0"),
                    new("750999", "3", "", "8"),
                    new("SAL-1", "0", "", "0")
                ]),
                admin1, default);
        }
        Check(!resInicial.Repetida && resInicial.CantidadProductos == 3 && resInicial.MovimientosKardex == 2,
            "CARGA PG: carga inicial aplica 0->10, 8->3 y 0->0 sin violar CHECK(cantidad<>0)");

        await using (var db = Context())
        {
            var sA = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "s1" && x.ProductoId == "p-a");
            var sB = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "s1" && x.ProductoId == "p-b");
            var sC = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "s1" && x.ProductoId == "p-c");
            var pA = await db.Productos.SingleAsync(x => x.Id == "p-a");
            var moves = await db.MovimientosInventario.Where(m => m.CargaId == opInicial).ToListAsync();
            var audit = await db.Bitacora.AnyAsync(b => b.Entidad == "InventarioCarga" && b.EntidadId == opInicial);
            Check(sA.Cantidad == 10m && sB.Cantidad == 3m && sC.Cantidad == 0m && pA.CostoUnitario == 4.50m
                  && moves.Count == 2 && audit,
                "CARGA PG: existencias, costo unitario, Kardex vinculado y bitácora persistidos");

            var detalle = await new CargaInventarioRepository(db).ObtenerDetalleAsync(opInicial, admin1, default);
            Check(detalle is not null && detalle.Items.Count == 3 && detalle.Items.Count(i => i.MovimientoId is null) == 1,
                "CARGA PG: detalle muestra los 3 productos incluyendo fila sin variación");

            var blocked = false;
            try { await new CargaInventarioRepository(db).ObtenerDetalleAsync(opInicial, admin2, default); }
            catch (UnauthorizedAccessException) { blocked = true; }
            Check(blocked, "CARGA PG: admin de otra sucursal bloqueado al consultar detalle");
        }

        // 2. Idempotencia: reenviar mismo OperacionId no duplica existencias ni Kardex
        await using (var db = Context())
        {
            var dup = await new CargaInventarioRepository(db).ConfirmarAsync(
                new ConfirmarCargaInventarioDatos("s1", "Inicial", opInicial,
                [
                    new("HAR-1", "10", "4.50", "0"),
                    new("750999", "3", "", "8"),
                    new("SAL-1", "0", "", "0")
                ]),
                admin1, default);
            Check(dup.Repetida && dup.CargaId == opInicial, "CARGA PG: idempotencia impide duplicar el mismo lote");
        }

        // 3. Reposición suma cantidades sin reemplazar
        var opRepos = Guid.NewGuid().ToString("D");
        await using (var db = Context())
        {
            var resRepos = await new CargaInventarioRepository(db).ConfirmarAsync(
                new ConfirmarCargaInventarioDatos("s1", "Reposicion", opRepos,
                [
                    new("HAR-1", "5.5", "", "10"),
                    new("SAL-1", "2", "", "0")
                ]),
                admin1, default);
            var sA = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "s1" && x.ProductoId == "p-a");
            var sC = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "s1" && x.ProductoId == "p-c");
            Check(!resRepos.Repetida && resRepos.MovimientosKardex == 2 && sA.Cantidad == 15.5m && sC.Cantidad == 2m,
                "CARGA PG: reposición suma sobre existencias previas y genera Kardex");
        }

        // 4. Concurrencia: si un saldo cambia tras la vista previa, se cancela TODO el lote sin cambios parciales
        var opConcurrent = Guid.NewGuid().ToString("D");
        var concurrentRejected = false;
        await using (var db = Context())
        {
            try
            {
                await new CargaInventarioRepository(db).ConfirmarAsync(
                    new ConfirmarCargaInventarioDatos("s1", "Reposicion", opConcurrent,
                    [
                        new("HAR-1", "1", "", "15.5"),
                        new("750999", "4", "", "99") // saldo real es 3, no 99 -> simula venta/cambio concurrente
                    ]),
                    admin1, default);
            }
            catch (InvalidOperationException) { concurrentRejected = true; }
        }
        await using (var db = Context())
        {
            var sA = await db.ExistenciasInventario.SingleAsync(x => x.SucursalId == "s1" && x.ProductoId == "p-a");
            var existsHeader = await db.CargasInventario.AnyAsync(c => c.Id == opConcurrent);
            Check(concurrentRejected && sA.Cantidad == 15.5m && !existsHeader,
                "CARGA PG: cambio concurrente revierte todo el lote sin actualizaciones parciales");
        }
    }

    private static byte[] BuildTestXlsx()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Add("xl/sharedStrings.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?><sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>CODIGO_O_SKU</t></si><si><t>CANTIDAD</t></si><si><t>COSTO_UNITARIO</t></si><si><t>ELO-1</t></si></sst>");
            Add("xl/worksheets/sheet1.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"s\"><v>2</v></c></row>" +
                "<row r=\"2\"><c r=\"AA2\" t=\"inlineStr\"><is><t>IGNORAR</t></is></c><c r=\"A2\" t=\"s\"><v>3</v></c><c r=\"B2\"><v>4.25</v></c><c r=\"C2\"><v>12.00</v></c></row>" +
                "</sheetData></worksheet>");
        }
        return ms.ToArray();
    }

    private static byte[] BuildOfficial6ColTestXlsx()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Add("xl/workbook.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"CargaInventario\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Add("xl/worksheets/sheet1.xml",
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>codigo_o_sku</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>producto</t></is></c><c r=\"C1\" t=\"inlineStr\"><is><t>cantidad</t></is></c><c r=\"D1\" t=\"inlineStr\"><is><t>unidad_medida</t></is></c><c r=\"E1\" t=\"inlineStr\"><is><t>categoria</t></is></c><c r=\"F1\" t=\"inlineStr\"><is><t>costo_unitario</t></is></c></row>" +
                "<row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>EJEMPLO-NO-IMPORTAR</t></is></c><c r=\"B2\" t=\"inlineStr\"><is><t>ELOTE EN VASO 12 OZ (FILA DE EJEMPLO)</t></is></c><c r=\"C2\"><v>10.5</v></c><c r=\"D2\" t=\"inlineStr\"><is><t>Unidad</t></is></c><c r=\"E2\" t=\"inlineStr\"><is><t>Antojitos</t></is></c><c r=\"F2\"><v>15.00</v></c></row>" +
                "<row r=\"3\"><c r=\"A3\" t=\"inlineStr\"><is><t>ELO-1</t></is></c><c r=\"B3\" t=\"inlineStr\"><is><t>ELOTE EN VASO</t></is></c><c r=\"C3\"><v>4</v></c><c r=\"D3\" t=\"inlineStr\"><is><t>Unidad</t></is></c><c r=\"E3\" t=\"inlineStr\"><is><t>Antojitos</t></is></c><c r=\"F3\"><v>11.50</v></c></row>" +
                // Fila 4 omitida (vacía)
                "<row r=\"5\"><c r=\"A5\" t=\"inlineStr\"><is><t>ACE-1</t></is></c><c r=\"B5\" t=\"inlineStr\"><is><t>ACEITE VEGETAL</t></is></c><c r=\"C5\"><v>-10</v></c><c r=\"D5\" t=\"inlineStr\"><is><t>ABC</t></is></c><c r=\"E5\" t=\"inlineStr\"><is><t>INEXISTENTE</t></is></c><c r=\"F5\"><v>12.00</v></c></row>" +
                "<row r=\"6\"><c r=\"A6\" t=\"inlineStr\"><is><t></t></is></c><c r=\"B6\" t=\"inlineStr\"><is><t></t></is></c><c r=\"C6\"><v>5</v></c></row>" +
                "<row r=\"7\"><c r=\"A7\" t=\"inlineStr\"><is><t>ELO-1</t></is></c><c r=\"B7\" t=\"inlineStr\"><is><t>ELOTE EN VASO</t></is></c><c r=\"C7\"><v>2</v></c></row>" +
                "</sheetData></worksheet>");
        }
        return ms.ToArray();
    }
}
