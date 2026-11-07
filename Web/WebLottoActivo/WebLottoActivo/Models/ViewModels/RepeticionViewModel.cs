using System.Collections.Generic;
using System.Linq;

namespace WebLottoActivo.Models.ViewModels
{
    public class RepeticionViewModel
    {
        public string Fecha { get; set; }
        public string FechaOrigen { get; set; }
        public int Desfase { get; set; }
        // Días hacia atrás que se usan para las estadísticas (7, 15, 30, 45 o 60)
        public int Ventana { get; set; }

        // % histórico de animalitos del día origen que vuelven a salir "Desfase" días después
        public double TasaHistorica { get; set; }
        // % de referencia: lo mismo pero comparando contra días lejanos (15 a 30 días), sin relación entre sí
        public double TasaBase { get; set; }
        public int DiasAnalizados { get; set; }

        public List<RepeticionCandidato> Candidatos { get; set; } = new List<RepeticionCandidato>();
        public List<RepeticionHora> PorHoraDestino { get; set; } = new List<RepeticionHora>();
        public List<RepeticionHora> PorHoraOrigen { get; set; } = new List<RepeticionHora>();

        public List<string> HorasSorteo { get; set; } = new List<string>();
        public List<RepeticionPatron> Patrones { get; set; } = new List<RepeticionPatron>();

        public RepeticionPronostico Pronostico { get; set; } = new RepeticionPronostico();

        public RepeticionRitmo Ritmo { get; set; } = new RepeticionRitmo();

        public RepeticionD2 D2 { get; set; } = new RepeticionD2();
    }

    // Jugada D-2 filtrada: animalitos que salieron una sola vez hace 2 días y no salieron ayer.
    // Primero los que tampoco salieron hace 3 ni 4 días; luego por hora en el día origen.
    // Es la única regla que en el histórico superó al azar todos los meses.
    public class RepeticionD2
    {
        public string FechaOrigen { get; set; }
        public string FechaAyer { get; set; }
        // Ayer todavía no tiene los 12 sorteos: la lista puede cambiar
        public bool AyerIncompleto { get; set; }
        public int Sorteos { get; set; }
        // HorasOrigen = hora en D-2; YaSalio / HoraHoy = si ya salió en los primeros "Sorteos" sorteos del día
        public List<RepeticionCandidato> Candidatos { get; set; } = new List<RepeticionCandidato>();
        // Candidatos que también salieron hace 3 o 4 días (van al final de la lista)
        public HashSet<int> SalieronD3D4 { get; set; } = new HashSet<int>();
        public List<RepeticionCandidato> Pareja => Candidatos.Take(2).ToList();
        public List<RepeticionCandidato> Trio => Candidatos.Take(3).ToList();

        // Prueba histórica en los días anteriores a la fecha consultada
        public int Pruebas { get; set; }
        public double ParejaDos { get; set; }
        public double ParejaUno { get; set; }
        public double TrioTres { get; set; }
        public double TrioDos { get; set; }
        // Lo mismo eligiendo al azar (calculado con los días reales)
        public double AzarParejaDos { get; set; }
        public double AzarParejaUno { get; set; }
        public double AzarTrioTres { get; set; }
        public double AzarTrioDos { get; set; }
        // Últimos 30 días: pareja completa
        public int Pruebas30 { get; set; }
        public int ParejaDos30 { get; set; }
        // Días seguidos sin acertar la pareja completa (hasta el día anterior a la fecha consultada) y la peor racha
        public int RachaActual { get; set; }
        public int RachaMaxima { get; set; }

        public List<RepeticionD2Dia> Ultimos { get; set; } = new List<RepeticionD2Dia>();
    }

    public class RepeticionD2Dia
    {
        public string Fecha { get; set; }
        // YaSalio / HoraHoy = si salió en los primeros sorteos de ese día
        public List<RepeticionCandidato> Pareja { get; set; } = new List<RepeticionCandidato>();
        // Otros candidatos de la lista que sí salieron
        public List<RepeticionCandidato> OtrosSalieron { get; set; } = new List<RepeticionCandidato>();
        public int Candidatos { get; set; }
        public int Aciertos => Pareja.Count(p => p.YaSalio);
    }

    // Ritmo por animalito: cuántas veces, en los últimos "Ventana" días, volvió a salir "Dias" días después de salir
    public class RepeticionRitmo
    {
        public int Dias { get; set; }
        public int Ventana { get; set; }
        // Día del que salen los candidatos (fecha consultada - Dias)
        public string FechaOrigen { get; set; }
        // Días que se muestran en la grilla de apariciones (ventana + fecha consultada)
        public List<string> DiasGrilla { get; set; } = new List<string>();
        public List<RepeticionRitmoFila> Filas { get; set; } = new List<RepeticionRitmoFila>();
        public List<RepeticionRitmoFila> Jugada => Filas.Where(f => f.Candidato).Take(3).ToList();

        // Prueba histórica de la jugada (los 3 primeros) en los 11 sorteos desde el inicio de cada día
        public int Sorteos { get; set; }
        public int Pruebas { get; set; }
        public double TasaTres { get; set; }
        public double TasaDos { get; set; }
        // Lo mismo con 3 animalitos al azar
        public double AzarTres { get; set; }
        public double AzarDos { get; set; }
    }

    public class RepeticionRitmoFila
    {
        // HorasOrigen = horas en el día origen; YaSalio / HoraHoy = si salió en la fecha consultada
        public RepeticionCandidato Animal { get; set; }
        // Horas en que salió cada día de la grilla (null = no salió)
        public List<string> Apariciones { get; set; } = new List<string>();
        // Salió en el día origen (los demás animalitos se muestran solo como referencia)
        public bool Candidato { get; set; }
        // Veces que volvió a salir "Dias" días después / veces que pudo hacerlo
        public int Veces { get; set; }
        public int Oportunidades { get; set; }
        public double Porcentaje => Oportunidades == 0 ? 0 : (double)Veces / Oportunidades;
        // Veces que salió en el mes de la fecha consultada, incluidos los sorteos de ese día
        public int Mes { get; set; }
    }

    // Listas de 3 animalitos para los próximos N sorteos (una jugada vale por 11 sorteos seguidos)
    public class RepeticionPronostico
    {
        public int Sorteos { get; set; }
        // Último sorteo usado para el pronóstico ("yyyy-MM-dd hh:mmtt")
        public string Desde { get; set; }
        // % de veces que 3 animalitos al azar aciertan al menos uno en N sorteos
        public double TasaAzar { get; set; }
        public List<RepeticionPronosticoLista> Listas { get; set; } = new List<RepeticionPronosticoLista>();
        // Los más atrasados: históricamente salen menos que el azar
        public List<RepeticionCandidato> Evitar { get; set; } = new List<RepeticionCandidato>();
    }

    public class RepeticionPronosticoLista
    {
        public string Nombre { get; set; }
        public string Descripcion { get; set; }
        // HorasOrigen = motivo (ej. "4 en 7 días")
        public List<RepeticionCandidato> Animalitos { get; set; } = new List<RepeticionCandidato>();
        // % de pronósticos con al menos un acierto en los N sorteos siguientes
        public double TasaHistorica { get; set; }
        public double TasaSemana { get; set; }
        // Lista que se hizo N sorteos antes y cómo le fue (YaSalio / HoraHoy = cuándo salió)
        public string AnteriorDesde { get; set; }
        public List<RepeticionCandidato> Anterior { get; set; } = new List<RepeticionCandidato>();
        public int AnteriorAciertos => Anterior.Count(a => a.YaSalio);
    }

    public class RepeticionPatron
    {
        public int Id { get; set; }
        public string Codigo { get; set; }
        public List<string> Horas { get; set; } = new List<string>();
        // Veces que salieron todos sus animalitos dentro de la ventana de días
        public int Veces { get; set; }
        // Veces que salió en todo el histórico anterior a la fecha consultada
        public int VecesTotal { get; set; }
        // Días entre la fecha consultada y la última vez que salió (null = nunca)
        public int? DiasSinSalir { get; set; }
        public string UltimaFecha { get; set; }
        // Animalitos que marca el patrón para la fecha consultada (salieron en el día origen a esas horas)
        public List<RepeticionCandidato> Animalitos { get; set; } = new List<RepeticionCandidato>();
        public int Salieron => Animalitos.Count(a => a.YaSalio);
    }

    public class RepeticionHistorialFila
    {
        public string FechaOrigen { get; set; }
        // Día en que se completó el patrón
        public string Fecha { get; set; }
        // Días desde la vez anterior que salió (null = primera vez)
        public int? Dias { get; set; }
        // HorasOrigen = hora en el día origen, HoraHoy = hora(s) en que volvió a salir
        public List<RepeticionCandidato> Animalitos { get; set; } = new List<RepeticionCandidato>();
    }

    public class RepeticionCandidato
    {
        public int AnimalId { get; set; }
        public string Nombre { get; set; }
        public string ImageB64 { get; set; }
        public string HorasOrigen { get; set; }
        public bool YaSalio { get; set; }
        public string HoraHoy { get; set; }
    }

    public class RepeticionHora
    {
        public string Hora { get; set; }
        public int Total { get; set; }
        public int Aciertos { get; set; }
        public double Porcentaje => Total == 0 ? 0 : (double)Aciertos / Total;
    }
}
