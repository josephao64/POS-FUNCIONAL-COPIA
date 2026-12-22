using System.Globalization;
using System.Text.Json;

namespace ControlOperativo.Web.Presentation;

public sealed record AuditoriaCambioPresentado(string Campo, string? Antes, string? Despues, bool EsCambio);

/// <summary>Converts stored audit payloads into concise, user-facing descriptions without changing the audit record.</summary>
public static class AuditoriaPresentacion
{
    private static readonly HashSet<string> Identifiers = new(StringComparer.OrdinalIgnoreCase)
    { "id", "uid", "usuarioUid", "sucursalId", "productoId", "recetaId", "solicitudId", "liquidacionId", "aperturaId", "cierreId", "ventaId", "itemId", "envioId", "comandaId" };

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ventasEfectivo"] = "Ventas en efectivo", ["ventasTarjeta"] = "Ventas con tarjeta", ["ventasPedidosYa"] = "Ventas PedidosYa",
        ["efectivo"] = "Efectivo", ["tarjeta"] = "Tarjeta", ["pedidosYa"] = "PedidosYa", ["totalFel"] = "Total FEL",
        ["dejaEnCaja"] = "Fondo dejado en caja", ["totalGeneral"] = "Total general", ["monto"] = "Monto",
        ["motivo"] = "Motivo", ["comentario"] = "Comentario", ["cantidad"] = "Cantidad de elementos",
        ["total"] = "Total", ["tipo"] = "Tipo de movimiento", ["role"] = "Rol", ["disabled"] = "Cuenta deshabilitada",
        ["debeCambiarContrasena"] = "Debe cambiar contraseña", ["sesionesCerradas"] = "Sesiones anteriores cerradas",
        ["areaPreparacionId"] = "Área de preparación", ["nombre"] = "Nombre", ["username"] = "Usuario",
        ["precioAnterior"] = "Precio anterior", ["precioNuevo"] = "Precio nuevo", ["subtotalAnterior"] = "Subtotal anterior",
        ["subtotalNuevo"] = "Subtotal nuevo", ["ProductoNombre"] = "Producto", ["Cantidad"] = "Cantidad",
        ["Subtotal"] = "Subtotal", ["accionConsumo"] = "Consumo", ["estadoComanda"] = "Estado de comanda",
        ["items"] = "Productos", ["incidencias"] = "Incidencias", ["directos"] = "Productos directos",
        ["cocina"] = "Productos enviados a cocina", ["enviadosCancelados"] = "Envíos cancelados",
        ["pendientesCancelados"] = "Productos pendientes cancelados", ["tipoPago"] = "Forma de pago",
        ["descuentoMonto"] = "Descuento", ["descuentoPorcentaje"] = "Porcentaje de descuento", ["esCortesia"] = "Cortesía"
    };

    private static readonly HashSet<string> MoneyFields = new(StringComparer.OrdinalIgnoreCase)
    { "ventasEfectivo", "ventasTarjeta", "ventasPedidosYa", "efectivo", "tarjeta", "totalFel", "dejaEnCaja", "totalGeneral", "monto", "total", "subtotal", "Subtotal", "precioAnterior", "precioNuevo", "subtotalAnterior", "subtotalNuevo", "descuentoMonto" };

    public static string Accion(string value) => value switch
    {
        "cerrado" => "Cierre registrado", "sistema_registrado" => "Verificación del sistema actualizada",
        "correccion_solicitada" => "Corrección solicitada", "correccion_aprobada" => "Corrección autorizada",
        "correccion_rechazada" => "Corrección rechazada", "correccion_guardada" => "Cierre corregido",
        "liquidacion_registrada" => "Movimiento de efectivo registrado", "liquidacion_anulada" => "Movimiento de efectivo anulado",
        "instrucciones_actualizadas" => "Instrucciones de liquidación actualizadas", "instruccion_no_realizada" => "Instrucción marcada como no realizada",
        "creado" => "Cuenta creada", "usuario_modificado" => "Cuenta actualizada", "rol_cambiado" => "Rol actualizado",
        "sucursal_cambiada" => "Sucursal actualizada", "area_preparacion_cambiada" => "Área de preparación actualizada",
        "contrasena_restablecida" => "Contraseña restablecida", "deshabilitado" => "Cuenta deshabilitada",
        "habilitado" => "Cuenta habilitada", "desbloqueado" => "Cuenta desbloqueada",
        _ => Humanize(value)
    };

    public static IReadOnlyList<AuditoriaCambioPresentado> Detalle(string accion, string? json)
    {
        if (!TryObject(json, out var root)) return [];
        if (TryProperty(root, "anterior", out var before) && TryProperty(root, "nuevo", out var after))
            return Compare(before, after);
        if (TryProperty(root, "cambios", out var changes) && TryProperty(changes, "anterior", out before) && TryProperty(changes, "nuevo", out after))
            return Compare(before, after);

        var result = new List<AuditoriaCambioPresentado>();
        Flatten(root, "", result);
        if (result.Count == 0 && accion == "sistema_registrado")
            return [new("Verificación del sistema", "", "Datos registrados", false)];
        return result;
    }

    public static IReadOnlyList<AuditoriaCambioPresentado> Comparar(string? beforeJson, string? afterJson)
    {
        var before = FlattenToDictionary(beforeJson);
        var after = FlattenToDictionary(afterJson);
        var keys = before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).ToArray();
        return keys.Where(k => !IsIdentifier(k) && !StringComparer.Ordinal.Equals(before.GetValueOrDefault(k), after.GetValueOrDefault(k)))
            .Select(k => new AuditoriaCambioPresentado(Label(k), before.GetValueOrDefault(k), after.GetValueOrDefault(k), true)).ToArray();
    }

    public static IReadOnlyList<AuditoriaCambioPresentado> DetalleUsuario(string? json) => Detalle("", json);

    private static IReadOnlyList<AuditoriaCambioPresentado> Compare(JsonElement before, JsonElement after)
    {
        var left = Flatten(before); var right = Flatten(after);
        var keys = left.Keys.Union(right.Keys, StringComparer.OrdinalIgnoreCase);
        return keys.Where(k => !IsIdentifier(k) && !StringComparer.Ordinal.Equals(left.GetValueOrDefault(k), right.GetValueOrDefault(k)))
            .Select(k => new AuditoriaCambioPresentado(Label(k), left.GetValueOrDefault(k), right.GetValueOrDefault(k), true)).ToArray();
    }

    private static void Flatten(JsonElement element, string prefix, List<AuditoriaCambioPresentado> result)
    {
        if (element.ValueKind != JsonValueKind.Object) return;
        foreach (var property in element.EnumerateObject())
        {
            var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";
            if (IsIdentifier(property.Name)) continue;
            if (property.Value.ValueKind == JsonValueKind.Object) { Flatten(property.Value, key, result); continue; }
            if (property.Value.ValueKind == JsonValueKind.Array) continue;
            var value = Format(property.Name, property.Value);
            if (value is not null) result.Add(new(Label(key), null, value, false));
        }
    }

    private static Dictionary<string, string?> Flatten(JsonElement element)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Add(element, "", result);
        return result;
    }

    private static void Add(JsonElement element, string prefix, Dictionary<string, string?> result)
    {
        if (element.ValueKind != JsonValueKind.Object) return;
        foreach (var property in element.EnumerateObject())
        {
            if (IsIdentifier(property.Name)) continue;
            var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";
            if (property.Value.ValueKind == JsonValueKind.Object) Add(property.Value, key, result);
            else if (property.Value.ValueKind != JsonValueKind.Array) result[key] = Format(property.Name, property.Value);
        }
    }

    private static Dictionary<string, string?> FlattenToDictionary(string? json) => TryObject(json, out var root) ? Flatten(root) : new(StringComparer.OrdinalIgnoreCase);
    private static bool TryObject(string? json, out JsonElement root)
    {
        root = default;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { using var doc = JsonDocument.Parse(json); if (doc.RootElement.ValueKind != JsonValueKind.Object) return false; root = doc.RootElement.Clone(); return true; }
        catch (JsonException) { return false; }
    }
    private static bool TryProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value)) return true;
        value = default;
        return false;
    }
    private static bool IsIdentifier(string key) => Identifiers.Contains(key) || key.EndsWith("Id", StringComparison.OrdinalIgnoreCase) || key.EndsWith("Uid", StringComparison.OrdinalIgnoreCase);
    private static string? Format(string key, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Undefined) return null;
        if (value.ValueKind == JsonValueKind.True) return "Sí";
        if (value.ValueKind == JsonValueKind.False) return "No";
        if (IsMoneyField(key) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var amount))
            return $"Q {amount.ToString("N2", CultureInfo.GetCultureInfo("es-GT"))}";
        if ((key.Contains("fecha", StringComparison.OrdinalIgnoreCase) || key.EndsWith("At", StringComparison.OrdinalIgnoreCase))
            && value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp))
            return timestamp.ToOffset(TimeSpan.FromHours(-6)).ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("es-GT"));
        if (key.Equals("role", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.String)
            return Role(value.GetString() ?? "");
        if (key.Equals("tipo", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.String)
            return value.GetString() switch { "deposito" => "Depósito bancario", "duena" => "Entrega de efectivo", "proveedor" => "Pago a proveedor", "otro" => "Otro pago autorizado", "caja_fuerte" => "Caja fuerte", "reserva" => "Reserva para próxima apertura", _ => Humanize(value.GetString() ?? "") };
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        return value.ToString();
    }
    private static bool IsMoneyField(string key) => MoneyFields.Contains(key)
        || new[] { "venta", "compra", "gasto", "efectivo", "tarjeta", "monto", "precio", "subtotal", "diferencia", "faltante", "sobrante", "importe", "costo" }
            .Any(token => key.Contains(token, StringComparison.OrdinalIgnoreCase));
    private static string Role(string role) => role switch { "superadmin" => "Superadministrador", "admin" => "Administrador", "viewer" => "Usuario de sucursal", "cocina" => "Cocina", "inventario" => "Bodega", "abastecimiento" => "Abastecimiento", _ => Humanize(role) };
    private static string Label(string key) => Labels.TryGetValue(key, out var label) ? label : Humanize(key.Split('.').Last());
    private static string Humanize(string value) => string.Join(' ', value.Replace('_', ' ').Split('.', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Length == 0 ? x : char.ToUpperInvariant(x[0]) + x[1..]));
}
