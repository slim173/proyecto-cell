using System.Globalization;
using System.Text.RegularExpressions;

namespace CellApi.Services;

/// <summary>
/// Horario de la tienda y huecos para pedir cita desde la página pública.
/// Se guarda en configuración:
///   web_horario   texto libre que ve el cliente ("Lun–Vie 10:00–14:00 y 17:00–20:30")
///   cita_franjas  "10:00-14:00,17:00-20:30"
///   cita_franjas_sabado "10:00-14:00" (vacío = el mismo horario que entre semana)
///   cita_franjas_verano "10:00-14:00,17:00-21:30" (entre semana con el horario de verano oficial; vacío = el mismo)
///   cita_dias     "1,2,3,4,5,6"  (1 = lunes … 7 = domingo)
///   cita_minutos  "30"           (duración de cada hueco)
///   citas_web     "true"/"false" (se puede pedir cita desde la web)
/// </summary>
public sealed class AgendaWeb
{
    public const string FranjasPorDefecto = "10:00-14:00,17:00-20:30";
    public const string DiasPorDefecto    = "1,2,3,4,5,6";
    public const int    MinutosPorDefecto = 30;
    /// <summary>Hasta cuántos días por delante se puede pedir cita.</summary>
    public const int    DiasVista         = 30;
    /// <summary>Margen mínimo entre ahora y la cita.</summary>
    public static readonly TimeSpan Antelacion = TimeSpan.FromHours(1);

    public bool   Activa  { get; private init; } = true;
    public string Horario { get; private init; } = "";
    public int    Minutos { get; private init; } = MinutosPorDefecto;
    public IReadOnlyList<(TimeSpan Desde, TimeSpan Hasta)> Franjas { get; private init; } = [];
    /// <summary>Horario propio del sábado; vacío = el mismo que entre semana.</summary>
    public IReadOnlyList<(TimeSpan Desde, TimeSpan Hasta)> FranjasSabado { get; private init; } = [];
    /// <summary>Horario de entre semana mientras dura el horario de verano oficial; vacío = el mismo.</summary>
    public IReadOnlyList<(TimeSpan Desde, TimeSpan Hasta)> FranjasVerano { get; private init; } = [];
    /// <summary>Días abiertos, 1 = lunes … 7 = domingo.</summary>
    public IReadOnlyCollection<int> Dias { get; private init; } = [];

    private static readonly TimeZoneInfo Zona = BuscarZona();

    private static TimeZoneInfo BuscarZona()
    {
        foreach (var id in new[] { "Europe/Madrid", "Romance Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* probar la siguiente */ }
        return TimeZoneInfo.Local;
    }

    /// <summary>Hora actual de la tienda (el servidor de Railway está en UTC).</summary>
    public static DateTime Ahora() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zona);

    public static AgendaWeb Desde(Dictionary<string, string> cfg)
    {
        TryLeerFranjas(cfg.GetValueOrDefault("cita_franjas", ""), out var franjas);
        if (franjas.Count == 0) TryLeerFranjas(FranjasPorDefecto, out franjas);
        TryLeerFranjas(cfg.GetValueOrDefault("cita_franjas_sabado", ""), out var sabado);
        TryLeerFranjas(cfg.GetValueOrDefault("cita_franjas_verano", ""), out var verano);
        TryLeerDias(cfg.GetValueOrDefault("cita_dias", ""), out var dias);
        if (dias.Count == 0) TryLeerDias(DiasPorDefecto, out dias);
        var minutos = int.TryParse(cfg.GetValueOrDefault("cita_minutos", ""), out var m) && MinutosValidos(m) ? m : MinutosPorDefecto;

        return new AgendaWeb
        {
            Activa  = !cfg.GetValueOrDefault("citas_web", "true").Equals("false", StringComparison.OrdinalIgnoreCase),
            Horario = cfg.GetValueOrDefault("web_horario", "").Trim(),
            Minutos = minutos,
            Franjas = franjas,
            FranjasSabado = sabado,
            FranjasVerano = verano,
            Dias    = dias,
        };
    }

    public static bool MinutosValidos(int minutos) => minutos is >= 10 and <= 240;

    /// <summary>"10:00-14:00, 17:00-20:30" → franjas ordenadas. Falso si hay alguna mal escrita o solapada.</summary>
    public static bool TryLeerFranjas(string? texto, out List<(TimeSpan Desde, TimeSpan Hasta)> franjas)
    {
        franjas = [];
        if (string.IsNullOrWhiteSpace(texto)) return false;
        foreach (var parte in texto.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = Regex.Match(parte, @"^(\d{1,2}):(\d{2})\s*[-–]\s*(\d{1,2}):(\d{2})$");
            if (!m.Success) { franjas.Clear(); return false; }
            var desde = new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0);
            var hasta = new TimeSpan(int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), 0);
            if (desde.TotalHours >= 24 || hasta.TotalHours > 24 || m.Groups[2].Value.CompareTo("59") > 0
                || m.Groups[4].Value.CompareTo("59") > 0 || hasta <= desde)
            { franjas.Clear(); return false; }
            franjas.Add((desde, hasta));
        }
        franjas.Sort((a, b) => a.Desde.CompareTo(b.Desde));
        for (var i = 1; i < franjas.Count; i++)
            if (franjas[i].Desde < franjas[i - 1].Hasta) { franjas.Clear(); return false; }
        return franjas.Count > 0;
    }

    /// <summary>"1,2,3,4,5,6" → días de la semana (1 = lunes … 7 = domingo).</summary>
    public static bool TryLeerDias(string? texto, out List<int> dias)
    {
        dias = [];
        if (string.IsNullOrWhiteSpace(texto)) return false;
        foreach (var parte in texto.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(parte, out var d) || d is < 1 or > 7) { dias.Clear(); return false; }
            if (!dias.Contains(d)) dias.Add(d);
        }
        dias.Sort();
        return dias.Count > 0;
    }

    public static int DiaIso(DateTime fecha) => fecha.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)fecha.DayOfWeek;

    public bool AbreEl(DateTime fecha) => Dias.Contains(DiaIso(fecha));

    /// <summary>¿Está en vigor el horario de verano oficial (último domingo de marzo – último de octubre)?</summary>
    public static bool EsVerano(DateTime fecha) => Zona.IsDaylightSavingTime(fecha.Date.AddHours(12));

    /// <summary>Franjas de entre semana para esa fecha (las de verano si están puestas y toca).</summary>
    public IReadOnlyList<(TimeSpan Desde, TimeSpan Hasta)> FranjasSemana(DateTime fecha) =>
        FranjasVerano.Count > 0 && EsVerano(fecha) ? FranjasVerano : Franjas;

    /// <summary>Franjas de un día: el sábado puede tener las suyas y entre semana cambia en verano.</summary>
    public IReadOnlyList<(TimeSpan Desde, TimeSpan Hasta)> FranjasDe(DateTime fecha) =>
        DiaIso(fecha) == 6 && FranjasSabado.Count > 0 ? FranjasSabado : FranjasSemana(fecha);

    public static string Texto(IEnumerable<(TimeSpan Desde, TimeSpan Hasta)> franjas) =>
        string.Join(",", franjas.Select(f => $@"{f.Desde:hh\:mm}-{f.Hasta:hh\:mm}"));

    /// <summary>Todos los huecos de un día (sin mirar los ocupados), a partir de ahora + antelación.</summary>
    public IEnumerable<DateTime> Huecos(DateTime fecha)
    {
        var dia = fecha.Date;
        var ahora = Ahora();
        if (!AbreEl(dia) || dia < ahora.Date || dia > ahora.Date.AddDays(DiasVista)) yield break;
        foreach (var (desde, hasta) in FranjasDe(dia))
            for (var h = desde; h + TimeSpan.FromMinutes(Minutos) <= hasta; h += TimeSpan.FromMinutes(Minutos))
            {
                var momento = dia + h;
                if (momento >= ahora + Antelacion) yield return momento;
            }
    }

    public bool EsHueco(DateTime fechaHora) => Huecos(fechaHora.Date).Contains(fechaHora);

    public static string Hora(DateTime d) => d.ToString("HH:mm", CultureInfo.InvariantCulture);
}
