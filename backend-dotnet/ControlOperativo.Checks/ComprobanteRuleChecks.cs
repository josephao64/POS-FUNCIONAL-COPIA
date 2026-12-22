using ControlOperativo.Domain.Entities;

public static class ComprobanteRuleChecks
{
    public static void Run()
    {
        static void Check(bool condition,string message)
        {
            if(!condition)throw new Exception(message);
            Console.WriteLine("OK: "+message);
        }

        var monday=new DateTime(2026,11,16,10,0,0);
        var general=new ComprobanteRegla {Metodo="General",Activa=true,Modalidad="Ticket",Prioridad=0};
        var cash=new ComprobanteRegla {Metodo="Efectivo",Activa=true,Modalidad="Mixto",Patron="Ticket,Ticket,Ticket,FEL",Prioridad=100,Contador=0};
        var card=new ComprobanteRegla {Metodo="Tarjeta",Activa=true,Modalidad="FEL",Prioridad=100};
        var rules=new[] {general,cash,card};
        Check(ReferenceEquals(ComprobanteResolver.Elegir(rules,"Efectivo","Efectivo",monday),cash),"Regla de efectivo prevalece sobre la general");
        Check(ReferenceEquals(ComprobanteResolver.Elegir(rules,"Tarjeta","Tarjeta",monday),card),"Tarjeta tiene regla propia");
        Check(ReferenceEquals(ComprobanteResolver.Elegir(rules,"PedidosYa","PedidosYa",monday),general),"PedidosYa cae en la regla general");
        Check(Enumerable.Range(0,8).Select(i=>{cash.Contador=i;return ComprobanteResolver.Tipo(cash,"");})
            .SequenceEqual(new[]{"Ticket","Ticket","Ticket","FEL","Ticket","Ticket","Ticket","FEL"}),"Patrón mixto se repite en su contador");
        Check(card.Contador==0,"El contador de tarjeta permanece independiente");
        cash.DiasSemana="2";
        Check(ReferenceEquals(ComprobanteResolver.Elegir(rules,"Efectivo","Efectivo",monday),general),"La regla fuera de día cede al valor general");
        cash.DiasSemana="1";cash.HoraInicio=new TimeOnly(11,0);cash.HoraFin=new TimeOnly(14,0);
        Check(ReferenceEquals(ComprobanteResolver.Elegir(rules,"Efectivo","Efectivo",monday),general),"La regla fuera de horario no aplica");
        cash.HoraInicio=new TimeOnly(9,0);cash.HoraFin=new TimeOnly(14,0);general.Prioridad=101;
        Check(ReferenceEquals(ComprobanteResolver.Elegir(rules,"Efectivo","Efectivo",monday),general),"La prioridad administrativa puede prevalecer");
        general.Prioridad=100;
        Check(ReferenceEquals(ComprobanteResolver.Elegir(rules,"Efectivo","Efectivo",monday),cash),"En empate prevalece el método específico");
        cash.Modalidad="Manual";
        Check(ComprobanteResolver.Tipo(cash,"FEL")=="FEL","La selección manual respeta FEL");
        try{ComprobanteResolver.Tipo(cash,"");throw new Exception("Se aceptó selección manual vacía");}
        catch(InvalidOperationException){Console.WriteLine("OK: La selección manual exige un tipo");}
    }
}
