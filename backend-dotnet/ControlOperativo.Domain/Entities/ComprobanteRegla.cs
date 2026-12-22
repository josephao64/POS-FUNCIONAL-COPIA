namespace ControlOperativo.Domain.Entities;

public sealed class ComprobanteRegla
{
    public string SucursalId { get; set; } = "";
    public string Metodo { get; set; } = "General";
    public bool Activa { get; set; }
    public string Modalidad { get; set; } = "Ticket";
    public string Patron { get; set; } = "Ticket";
    public long Contador { get; set; }
    public bool ImpresionAutomatica { get; set; }
    public string DiasSemana { get; set; } = "";
    public TimeOnly? HoraInicio { get; set; }
    public TimeOnly? HoraFin { get; set; }
    public int Prioridad { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public static class ComprobanteResolver
{
    public static ComprobanteRegla? Elegir(IEnumerable<ComprobanteRegla> rules,string metodo,string metodoBase,DateTime localNow)
    {
        return rules.Where(x=>(x.Metodo==metodo||x.Metodo==metodoBase||x.Metodo=="General")&&x.Activa&&Aplica(x,localNow))
            .OrderByDescending(x=>x.Prioridad)
            .ThenByDescending(x=>x.Metodo==metodo?2:x.Metodo==metodoBase?1:0)
            .FirstOrDefault();
    }

    public static bool Aplica(ComprobanteRegla rule,DateTime localNow)
    {
        if(rule.DiasSemana.Length>0)
        {
            var day=localNow.DayOfWeek==DayOfWeek.Sunday?7:(int)localNow.DayOfWeek;
            if(!rule.DiasSemana.Split(',').Contains(day.ToString()))return false;
        }
        if(rule.HoraInicio is not TimeOnly start || rule.HoraFin is not TimeOnly end)return true;
        var current=TimeOnly.FromDateTime(localNow);
        return start<=end?current>=start&&current<=end:current>=start||current<=end;
    }

    public static string Tipo(ComprobanteRegla? rule,string solicitado)
    {
        if(rule is null)return "Ticket";
        if(rule.Modalidad=="FEL")return "FEL";
        if(rule.Modalidad=="Manual")
        {
            if(solicitado is not("Ticket" or "FEL"))throw new InvalidOperationException("Selecciona Ticket o FEL para esta venta.");
            return solicitado;
        }
        if(rule.Modalidad!="Mixto")return "Ticket";
        var pattern=rule.Patron.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(pattern.Length==0)return "Ticket";
        return pattern[(int)(rule.Contador%pattern.Length)];
    }
}
