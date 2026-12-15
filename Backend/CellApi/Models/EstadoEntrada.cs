using System.Text.Json;

namespace CellApi.Models;

/// <summary>
/// Cómo llega el equipo al taller: pruebas de funcionamiento, daños previos y accesorios entregados.
/// Se guarda como JSON en reparaciones.estado_entrada_json.
/// </summary>
public class EstadoEntrada
{
    /// <summary>Clave de <see cref="Pruebas"/> → "ok" (funciona), "ko" (no funciona) o "nc" (no se puede comprobar).
    /// "mojado" → "si", "no" o "nc".</summary>
    public Dictionary<string, string> Checklist { get; set; } = new();
    public List<string> Danos { get; set; } = new();
    public string? DanosNota { get; set; }
    public List<string> Accesorios { get; set; } = new();
    public string? AccesoriosNota { get; set; }

    public static readonly (string Clave, string Texto)[] Pruebas =
    [
        ("pantalla", "Pantalla"), ("tactil", "Táctil"), ("camaras", "Cámaras"), ("altavoz", "Altavoz"),
        ("microfono", "Micrófono"), ("carga", "Carga"), ("botones", "Botones"),
        ("biometria", "Face ID / huella"), ("conectividad", "WiFi / datos"),
    ];

    public static readonly (string Clave, string Texto)[] TiposDano =
    [
        ("golpes", "Golpes"), ("aranazos", "Arañazos"), ("cristal_roto", "Cristal roto"), ("chasis_doblado", "Chasis doblado"),
    ];

    public static readonly (string Clave, string Texto)[] TiposAccesorio =
    [
        ("funda", "Funda"), ("cargador", "Cargador"), ("sim", "Tarjeta SIM"), ("sd", "Tarjeta SD"), ("caja", "Caja"),
    ];

    public const string ClaveMojado = "mojado";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool EstaVacio =>
        Checklist.Count == 0 && Danos.Count == 0 && Accesorios.Count == 0
        && string.IsNullOrWhiteSpace(DanosNota) && string.IsNullOrWhiteSpace(AccesoriosNota);

    public static string TextoResultado(string clave, string valor) => clave == ClaveMojado
        ? valor switch { "si" => "Sí", "no" => "No", _ => "No se sabe" }
        : valor switch { "ok" => "Funciona", "ko" => "No funciona", _ => "No comprobable" };

    /// <summary>Descarta claves y valores desconocidos y recorta las notas.</summary>
    public EstadoEntrada Limpio()
    {
        var pruebas = Pruebas.Select(p => p.Clave).ToHashSet();
        return new EstadoEntrada
        {
            Checklist = Checklist
                .Where(kv => (pruebas.Contains(kv.Key) && kv.Value is "ok" or "ko" or "nc")
                          || (kv.Key == ClaveMojado && kv.Value is "si" or "no" or "nc"))
                .ToDictionary(kv => kv.Key, kv => kv.Value),
            Danos          = Danos.Intersect(TiposDano.Select(d => d.Clave)).ToList(),
            DanosNota      = Nota(DanosNota),
            Accesorios     = Accesorios.Intersect(TiposAccesorio.Select(a => a.Clave)).ToList(),
            AccesoriosNota = Nota(AccesoriosNota),
        };
    }

    private static string? Nota(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > 500 ? s.Trim()[..500] : s.Trim();

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? Serializar(EstadoEntrada? e)
    {
        var limpio = (e ?? new()).Limpio();
        return limpio.EstaVacio ? null : JsonSerializer.Serialize(limpio, Json);
    }

    public static EstadoEntrada Deserializar(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<EstadoEntrada>(json, Json) ?? new(); }
        catch (JsonException) { return new(); }
    }
}
