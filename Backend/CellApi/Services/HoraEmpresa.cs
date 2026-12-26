using System.Collections.Concurrent;
using CellApi.Data;

namespace CellApi.Services;

/// <summary>
/// Hora local de cada empresa (clave de configuración <c>zona_horaria</c>, nombre IANA como «Africa/Casablanca»).
/// Si la empresa la tiene, cada conexión a su schema hace <c>SET TIME ZONE</c>: así NOW(), LOCALTIMESTAMP y
/// CURRENT_DATE dan su hora aunque el servidor esté en UTC. Sin zona, todo sigue como antes (hora del servidor).
/// </summary>
public static class HoraEmpresa
{
    public const string Clave = "zona_horaria";

    /// <summary>Zonas que se pueden elegir (solo estas: el nombre va dentro del SQL).</summary>
    public static readonly (string Id, string Nombre)[] Zonas =
    [
        ("Africa/Casablanca",   "Marruecos"),
        ("Europe/Madrid",       "España (península)"),
        ("Atlantic/Canary",     "Canarias"),
        ("Europe/Paris",        "Francia / Bélgica"),
        ("Europe/London",       "Reino Unido"),
        ("Africa/Algiers",      "Argelia"),
        ("Africa/Tunis",        "Túnez"),
        ("Africa/Cairo",        "Egipto"),
        ("Asia/Riyadh",         "Arabia Saudí"),
        ("Asia/Dubai",          "Emiratos"),
        ("America/Mexico_City", "México"),
    ];

    public static bool Valida(string? zona) => zona != null && Zonas.Any(z => z.Id == zona);

    // schema → zona ("" = la empresa no tiene zona propia)
    private static readonly ConcurrentDictionary<string, string> _zonas = new();

    /// <summary>Abre (y cierra) una conexión al schema, lo que deja su zona en la caché. Lo pone la fábrica de conexiones.</summary>
    internal static Action<string>? Cargar { get; set; }

    /// <summary>null si aún no se ha leído de la base de datos.</summary>
    internal static string? EnCache(string schema) => _zonas.TryGetValue(schema, out var z) ? z : null;

    internal static void Recordar(string schema, string? zona) => _zonas[schema] = Valida(zona) ? zona! : "";

    /// <summary>Tras cambiar la zona en los ajustes.</summary>
    public static void Olvidar(string schema) => _zonas.TryRemove(schema, out _);

    /// <summary>Zona de la empresa actual, o null si no tiene.</summary>
    public static string? ZonaActual()
    {
        var schema = ContextoPeticion.Schema;
        var z = EnCache(schema);
        if (z == null && Cargar != null)
        {
            try { Cargar(schema); } catch { /* sin base de datos: hora del servidor */ }
            z = EnCache(schema);
        }
        return string.IsNullOrEmpty(z) ? null : z;
    }

    private static readonly ConcurrentDictionary<string, TimeZoneInfo?> _info = new();

    private static TimeZoneInfo? Info(string id) => _info.GetOrAdd(id, i =>
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(i); } catch { return null; }
    });

    /// <summary>La hora de la empresa si tiene zona propia; si no, null.</summary>
    public static DateTime? AhoraConfigurada() =>
        ZonaActual() is string z && Info(z) is TimeZoneInfo tz
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz)
            : null;

    /// <summary>Hora local de la empresa (o la del servidor si no tiene zona).</summary>
    public static DateTime Ahora() => AhoraConfigurada() ?? DateTime.Now;

    public static DateTime Hoy() => Ahora().Date;
}
