using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace CellApi.Services;

/// <summary>
/// Traducción de los textos que ve el cliente (PDF, emails, WhatsApp, portal) al idioma de la empresa.
/// Ficheros i18n/xx.txt con "0001|texto": es.txt da el original y cada idioma su traducción.
/// La clave es el texto en español; las claves con {0}, {1}… traducen también textos ya montados.
/// El idioma se fija por petición o tarea con <see cref="Usar(IDictionary{string,string})"/>.
/// </summary>
public static class Textos
{
    public const string PorDefecto = "es";
    public static readonly string[] Disponibles = ["es", "en", "fr", "it", "ar"];

    private static readonly AsyncLocal<string?> _idioma = new();
    private static readonly Lazy<Catalogo> _catalogo = new(() => new Catalogo());

    /// <summary>Idioma de los documentos que se están generando ahora.</summary>
    public static string Idioma => _idioma.Value ?? PorDefecto;

    public static bool Rtl => Idioma == "ar";

    public static string Normalizar(string? codigo)
    {
        var c = (codigo ?? "").Trim().ToLowerInvariant();
        if (c.Length > 2) c = c[..2];
        return Disponibles.Contains(c) ? c : PorDefecto;
    }

    /// <summary>Usa el idioma configurado en la empresa (clave "idioma") para lo que se genere a continuación.</summary>
    public static void Usar(IDictionary<string, string> config) =>
        Usar(config.TryGetValue("idioma", out var i) ? i : null);

    public static void Usar(string? codigo)
    {
        _idioma.Value = Normalizar(codigo);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Cultura(_idioma.Value);
    }

    private static readonly ConcurrentDictionary<string, CultureInfo> _culturas = new();

    /// <summary>Formato de números y fechas del idioma, siempre con euros y calendario gregoriano.</summary>
    public static CultureInfo Cultura(string codigo) => _culturas.GetOrAdd(Normalizar(codigo), c =>
    {
        var nombre = c switch { "en" => "en-IE", "fr" => "fr-FR", "it" => "it-IT", "ar" => "ar-MA", _ => "es-ES" };
        var ci = (CultureInfo)CultureInfo.GetCultureInfo(nombre).Clone();
        ci.NumberFormat.CurrencySymbol = "€";
        if (ci.DateTimeFormat.Calendar is not GregorianCalendar)
            ci.DateTimeFormat.Calendar = new GregorianCalendar();
        return CultureInfo.ReadOnly(ci);
    });

    /// <summary>
    /// Idioma configurado en la empresa actual (ContextoPeticion.Schema), con caché de 1 minuto.
    /// Devuelve el código: quien llama hace Textos.Usar(...) para que se aplique en su flujo.
    /// </summary>
    public static async Task<string> IdiomaDeEmpresaAsync(IServiceProvider sp)
    {
        var cache = sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
        var clave = "idioma:" + CellApi.Data.ContextoPeticion.Schema;
        if (cache.TryGetValue(clave, out string? idioma) && idioma != null) return idioma;
        try
        {
            idioma = Normalizar(await sp.GetRequiredService<CellApi.Repositories.IConfiguracionRepository>().GetValorAsync("idioma"));
        }
        catch { idioma = PorDefecto; }   // empresa recién creada o BD no disponible: no romper la petición
        cache.Set(clave, idioma, TimeSpan.FromMinutes(1));
        return idioma;
    }

    public static void OlvidarIdiomaDeEmpresa(IServiceProvider sp) =>
        sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()
          .Remove("idioma:" + CellApi.Data.ContextoPeticion.Schema);

    /// <summary>Traduce un texto escrito en español al idioma actual.</summary>
    public static string T(string? texto) =>
        texto == null ? "" : _catalogo.Value.Traducir(Idioma, texto) ?? texto;

    /// <summary>Traduce una plantilla con {0}, {1}… y la rellena.</summary>
    public static string F(string plantilla, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(plantilla), args);

    /// <summary>Traduce un texto a un idioma concreto, sin cambiar el idioma actual.</summary>
    public static string En(string? idioma, string texto) =>
        _catalogo.Value.Traducir(Normalizar(idioma), texto) ?? texto;

    /// <summary>
    /// Textos de ejemplo que se guardan al crear una empresa (pie de factura y mensajes de WhatsApp).
    /// Si al cambiar el idioma de la empresa siguen sin tocar, se pasan al idioma nuevo.
    /// </summary>
    public static Dictionary<string, string> TextosDeEjemplo(string? idioma, string nombreEmpresa) => new()
    {
        ["factura_pie_texto"]   = string.Format(En(idioma, "Gracias por confiar en {0}"), nombreEmpresa),
        ["wa_msg_entrada"]      = En(idioma, "¡Hola {nombre}! Hemos recibido tu {dispositivo}. Orden #{orden}.\n🔗 Estado: {link_portal}"),
        ["wa_msg_listo"]        = En(idioma, "¡Hola {nombre}! Tu {dispositivo} está listo. Orden #{orden} · {precio}€.\n🔗 Ver estado: {link_portal}"),
        ["wa_msg_recordatorio"] = En(idioma, "Hola {nombre}, tu {dispositivo} (Orden #{orden}) pendiente. Importe: {precio}€.\n🔗 Ver estado: {link_portal}"),
    };

    private sealed class Catalogo
    {
        private readonly Dictionary<string, Dictionary<string, string>> _textos = new();
        private readonly Dictionary<string, List<(Regex patron, string clave)>> _plantillas = new();
        private readonly ConcurrentDictionary<(string, string), string?> _cache = new();

        public Catalogo()
        {
            var carpeta = Path.Combine(AppContext.BaseDirectory, "i18n");
            var origen  = Leer(Path.Combine(carpeta, "es.txt"));
            foreach (var idioma in Disponibles.Where(i => i != PorDefecto))
            {
                var destino = Leer(Path.Combine(carpeta, idioma + ".txt"));
                var mapa    = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (num, es) in origen)
                    if (destino.TryGetValue(num, out var trad) && trad.Length > 0) mapa[es] = trad;
                _textos[idioma] = mapa;
                _plantillas[idioma] = mapa.Keys
                    .Where(k => k.Contains("{0}") && Regex.Replace(k, @"\{\d+\}", "").Count(char.IsLetter) >= 3)
                    .OrderByDescending(k => Regex.Replace(k, @"\{\d+\}", "").Length)
                    .Select(k => (Patron(k), k))
                    .ToList();
            }
        }

        public string? Traducir(string idioma, string texto)
        {
            if (idioma == PorDefecto || string.IsNullOrWhiteSpace(texto)) return null;
            if (!_textos.TryGetValue(idioma, out var mapa)) return null;
            if (mapa.TryGetValue(texto, out var t)) return t;
            if (texto.Length > 400) return null;
            return _cache.GetOrAdd((idioma, texto), k =>
            {
                foreach (var (patron, clave) in _plantillas[k.Item1])
                {
                    var m = patron.Match(k.Item2);
                    if (!m.Success) continue;
                    var r = _textos[k.Item1][clave];
                    for (var i = 1; i < m.Groups.Count; i++)
                        r = r.Replace("{" + (i - 1) + "}", _textos[k.Item1].GetValueOrDefault(m.Groups[i].Value) ?? m.Groups[i].Value);
                    return r;
                }
                return null;
            });
        }

        private static Regex Patron(string clave) =>
            new("^" + string.Join("(.+?)", Regex.Split(clave, @"\{\d+\}").Select(Regex.Escape)) + "$",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static Dictionary<string, string> Leer(string ruta)
        {
            var d = new Dictionary<string, string>();
            if (!File.Exists(ruta)) return d;
            foreach (var linea in File.ReadLines(ruta))
            {
                var sep = linea.IndexOf('|');
                if (sep <= 0 || linea.StartsWith('#')) continue;
                d[linea[..sep].Trim()] = linea[(sep + 1)..].Replace("\\n", "\n");
            }
            return d;
        }
    }
}
