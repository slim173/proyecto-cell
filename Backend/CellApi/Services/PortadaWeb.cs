using CellApi.Data;

namespace CellApi.Services;

/// <summary>
/// Fotos de portada de la página pública: rutas relativas a wwwroot guardadas en
/// la clave de configuración <c>web_portada</c>, separadas por comas y en orden.
/// </summary>
public static class PortadaWeb
{
    public const string Clave   = "web_portada";
    public const int    Maximo  = 6;
    public const long   MaxBytes = 10 * 1024 * 1024;

    public static List<string> Leer(IReadOnlyDictionary<string, string> cfg) =>
        (cfg.GetValueOrDefault(Clave) ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(Maximo)
            .ToList();

    public static string Guardar(IEnumerable<string> rutas) => string.Join(",", rutas);

    /// <summary>Ruta pública (con barra inicial) de una ruta relativa guardada.</summary>
    public static string Url(string relativa) => "/" + relativa.TrimStart('/');

    /// <summary>Carpeta (relativa a wwwroot) de la empresa actual.</summary>
    public static string Carpeta() =>
        ContextoPeticion.Schema == ContextoPeticion.SchemaRaiz ? "web/portada" : $"web/{ContextoPeticion.Schema}/portada";

    /// <summary>Extensión real según los primeros bytes (JPG, PNG o WebP); null si no es una imagen admitida.</summary>
    public static string? ExtensionReal(ReadOnlySpan<byte> c)
    {
        if (c.Length >= 3 && c[0] == 0xFF && c[1] == 0xD8 && c[2] == 0xFF) return ".jpg";
        if (c.Length >= 8 && c[0] == 0x89 && c[1] == 0x50 && c[2] == 0x4E && c[3] == 0x47) return ".png";
        if (c.Length >= 12 && c[0] == 'R' && c[1] == 'I' && c[2] == 'F' && c[3] == 'F'
                           && c[8] == 'W' && c[9] == 'E' && c[10] == 'B' && c[11] == 'P') return ".webp";
        return null;
    }
}
