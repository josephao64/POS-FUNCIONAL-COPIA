using ControlOperativo.Domain.Entities;

public static class RecetaReglasChecks
{
    public static void Run()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine("OK: " + message);
        }

        Check(RecetaReglas.Modo(true, "venta") == "produccion", "Una subreceta se guarda con consumo al producir");
        Check(RecetaReglas.Modo(false, "venta") == "venta", "Una receta de venta conserva su modo");
        try { RecetaReglas.Modo(false, "otro"); throw new Exception("Se aceptó un modo inválido"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Modo de consumo inválido rechazado"); }

        var insumo = new RecetaReglas.Ingrediente("Insumo", false, false, false, RecetaReglas.ModalidadInsumo);
        var subActivaComoInsumo = new RecetaReglas.Ingrediente("Insumo", true, true, true, RecetaReglas.ModalidadInsumo);
        var subActivaMomento = new RecetaReglas.Ingrediente("Insumo", true, true, true, RecetaReglas.ModalidadSubrecetaMomento);
        var subInactiva = new RecetaReglas.Ingrediente("Insumo", true, true, false, RecetaReglas.ModalidadInsumo);
        var preparadoActivo = new RecetaReglas.Ingrediente("Transformado", true, false, true, RecetaReglas.ModalidadInsumo);
        var preparadoSinReceta = new RecetaReglas.Ingrediente("Transformado", false, false, false, RecetaReglas.ModalidadInsumo);
        var preparadoInactivo = new RecetaReglas.Ingrediente("Transformado", true, false, false, RecetaReglas.ModalidadInsumo);
        var preparadoComoMomento = new RecetaReglas.Ingrediente("Transformado", true, false, true, RecetaReglas.ModalidadSubrecetaMomento);

        RecetaReglas.ValidarIngredientes(false, new[] { insumo, subActivaComoInsumo, subActivaMomento, preparadoActivo });
        Console.WriteLine("OK: Una receta de producto acepta insumos base, insumos elaborados activos y subrecetas activas al momento");
        try { RecetaReglas.ValidarIngredientes(false, new[] { subInactiva }); throw new Exception("Se aceptó una subreceta inactiva"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Una subreceta inactiva no entra en otra receta"); }
        try { RecetaReglas.ValidarIngredientes(false, new[] { preparadoSinReceta }); throw new Exception("Se aceptó un producto preparado sin receta"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Un producto preparado sin receta activa no entra como ingrediente"); }
        try { RecetaReglas.ValidarIngredientes(false, new[] { preparadoInactivo }); throw new Exception("Se aceptó un producto preparado con receta inactiva"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Un producto preparado con receta inactiva no entra como ingrediente"); }
        try { RecetaReglas.ValidarIngredientes(false, new[] { preparadoComoMomento }); throw new Exception("Se aceptó un producto preparado como subreceta al momento"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Solo una subreceta activa puede usarse en modalidad de preparación al momento"); }
        try { RecetaReglas.ValidarIngredientes(true, new[] { subActivaComoInsumo }); throw new Exception("Se anidó una subreceta"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Una subreceta solo acepta insumos base"); }
        try { RecetaReglas.ValidarIngredientes(true, new[] { preparadoActivo }); throw new Exception("Se agregó un elaborado dentro de una subreceta"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Una subreceta rechaza insumos elaborados con receta propia"); }
        RecetaReglas.ValidarIngredientes(true, new[] { insumo });
        Console.WriteLine("OK: Una subreceta guarda insumos base");

        RecetaReglas.ValidarCambio(true, true, true, true);
        Console.WriteLine("OK: Una subreceta usada por otra receta puede seguir activa");
        RecetaReglas.ValidarCambio(false, false, true, true);
        Console.WriteLine("OK: Un insumo elaborado con receta de producto activa usada en otra receta puede editarse mientras siga activo");
        try { RecetaReglas.ValidarCambio(false, false, false, true); throw new Exception("Se desactivó un insumo elaborado en uso"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: No se desactiva una receta de producto usada como insumo elaborado"); }
        try { RecetaReglas.ValidarCambio(true, false, true, true); throw new Exception("Se convirtió una subreceta en uso"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: No se convierte en producto una subreceta que ya es ingrediente"); }
        try { RecetaReglas.ValidarCambio(true, true, false, true); throw new Exception("Se desactivó una subreceta en uso"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: No se desactiva una subreceta que ya es ingrediente"); }

        try { RecetaReglas.ValidarCambio(false, true, true, true); throw new Exception("Se convirtio en subreceta un insumo ya usado"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: No se convierte en subreceta un insumo que ya es ingrediente"); }
        try { RecetaReglas.ValidarCambio(false, false, true, true, usadaEnSubreceta: true); throw new Exception("Un insumo usado en subreceta obtuvo receta"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Un insumo usado en una subreceta no puede convertirse en receta propia"); }
        RecetaReglas.ValidarCambio(false, false, true, false);
        RecetaReglas.ValidarCambio(true, true, false, false);
        Console.WriteLine("OK: Sin uso como ingrediente se puede convertir o desactivar");

        try { RecetaReglas.ValidarOrden("venta", false); throw new Exception("Se planificó una receta de venta"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Una receta de venta no genera orden de producción"); }
        RecetaReglas.ValidarOrden("produccion", false);
        RecetaReglas.ValidarOrden("venta", true);
        Console.WriteLine("OK: Producción y subreceta sí se pueden planificar");

        Check(RecetaReglas.Consumo(8, 10, 2) == 1.600m, "El consumo sigue la cantidad producida y tres decimales");
        Check(RecetaReglas.Consumo(10, 3, 1) == 3.333m, "El redondeo de consumo se aleja de cero");
        try { RecetaReglas.Consumo(1, 100, 0.01m); throw new Exception("Se acepto un consumo que redondea a cero"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Un consumo que redondea a cero se rechaza"); }
        try { RecetaReglas.Consumo(1, 0, 1); throw new Exception("Se consumió con rendimiento cero"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: Rendimiento inválido no calcula consumo"); }

        var recetaFrappe = new (string ProductoId, string Nombre, bool EsOpcional)[]
        {
            ("vaso-12", "VASO 12 OZ", false),
            ("crema", "CREMA BATIDA", true),
            ("sirope", "SIROPE", true)
        };
        RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, null);
        RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, Array.Empty<string>());
        RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, ["crema"]);
        RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, ["crema", "sirope"]);
        Console.WriteLine("OK: ValidarExclusiones permite excluir ingredientes configurados como opcionales");

        try { RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, ["vaso-12"]); throw new Exception("Se permitió retirar un ingrediente obligatorio"); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("obligatorio", StringComparison.OrdinalIgnoreCase))
        { Console.WriteLine("OK: ValidarExclusiones rechaza retirar un ingrediente obligatorio"); }

        try { RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, ["crema", "vaso-12"]); throw new Exception("Se permitió retirar un obligatorio junto con un opcional"); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("obligatorio", StringComparison.OrdinalIgnoreCase))
        { Console.WriteLine("OK: ValidarExclusiones rechaza combinaciones que incluyen un ingrediente obligatorio"); }

        try { RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, ["desconocido"]); throw new Exception("Se permitió excluir un ingrediente inexistente"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: ValidarExclusiones rechaza ingredientes que no pertenecen a la receta"); }

        try { RecetaReglas.ValidarExclusiones("FRAPPÉ 12 OZ", recetaFrappe, ["crema", "crema"]); throw new Exception("Se permitieron exclusiones duplicadas"); }
        catch (InvalidOperationException) { Console.WriteLine("OK: ValidarExclusiones rechaza exclusiones duplicadas"); }
    }
}
