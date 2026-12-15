using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace CellApp.Services;

/// <summary>Idioma de trabajo disponible en CellShop.</summary>
public sealed record Idioma(string Codigo, string Nombre, string Bandera, bool Rtl, string Cultura);

public static class Idiomas
{
    public const string PorDefecto = "es";

    public static readonly IReadOnlyList<Idioma> Todos =
    [
        new("es", "Español",  "🇪🇸", false, "es-ES"),
        new("en", "English",  "🇬🇧", false, "en-IE"),   // en-IE: inglés con euro y fechas día/mes
        new("fr", "Français", "🇫🇷", false, "fr-FR"),
        new("it", "Italiano", "🇮🇹", false, "it-IT"),
        new("ar", "العربية",  "🇲🇦", true,  "ar-MA"),   // ar-MA: calendario gregoriano y cifras latinas
    ];

    public static Idioma Obtener(string? codigo) =>
        Todos.FirstOrDefault(i => i.Codigo == Normalizar(codigo)) ?? Todos[0];

    public static string Normalizar(string? codigo)
    {
        var c = (codigo ?? "").Trim().ToLowerInvariant();
        if (c.Length > 2) c = c[..2];
        return Todos.Any(i => i.Codigo == c) ? c : PorDefecto;
    }

    private static readonly ConcurrentDictionary<string, CultureInfo> _culturas = new();

    /// <summary>Formato de fechas y números del idioma, siempre con el euro como moneda.</summary>
    public static CultureInfo Cultura(string codigo) => _culturas.GetOrAdd(Normalizar(codigo), c =>
    {
        var ci = (CultureInfo)CultureInfo.GetCultureInfo(Obtener(c).Cultura).Clone();
        ci.NumberFormat.CurrencySymbol = "€";
        if (ci.DateTimeFormat.Calendar is not GregorianCalendar)
            ci.DateTimeFormat.Calendar = new GregorianCalendar();
        return CultureInfo.ReadOnly(ci);
    });

    /// <summary>País → idioma con el que se trabaja allí (para sugerirlo al crear una empresa).</summary>
    public static readonly IReadOnlyList<(string Codigo, string Nombre, string Idioma)> Paises =
    [
        ("ES", "España", "es"), ("AD", "Andorra", "es"), ("MX", "México", "es"), ("AR", "Argentina", "es"),
        ("CO", "Colombia", "es"), ("CL", "Chile", "es"), ("PE", "Perú", "es"), ("VE", "Venezuela", "es"),
        ("EC", "Ecuador", "es"), ("UY", "Uruguay", "es"), ("BO", "Bolivia", "es"), ("PY", "Paraguay", "es"),
        ("DO", "República Dominicana", "es"), ("CU", "Cuba", "es"),
        ("GB", "Reino Unido", "en"), ("IE", "Irlanda", "en"), ("US", "Estados Unidos", "en"), ("MT", "Malta", "en"),
        ("FR", "Francia", "fr"), ("BE", "Bélgica", "fr"), ("LU", "Luxemburgo", "fr"), ("CH", "Suiza", "fr"),
        ("MC", "Mónaco", "fr"), ("SN", "Senegal", "fr"),
        ("IT", "Italia", "it"), ("SM", "San Marino", "it"),
        ("MA", "Marruecos", "ar"), ("DZ", "Argelia", "ar"), ("TN", "Túnez", "ar"), ("EG", "Egipto", "ar"),
        ("SA", "Arabia Saudí", "ar"), ("AE", "Emiratos Árabes Unidos", "ar"), ("QA", "Catar", "ar"),
        ("KW", "Kuwait", "ar"), ("JO", "Jordania", "ar"), ("LB", "Líbano", "ar"), ("MR", "Mauritania", "ar"),
        ("PT", "Portugal", "es"), ("DE", "Alemania", "en"), ("NL", "Países Bajos", "en"),
    ];

    public static string IdiomaDePais(string? pais) =>
        Paises.FirstOrDefault(p => p.Codigo == (pais ?? "").ToUpperInvariant()).Idioma ?? PorDefecto;
}

/// <summary>
/// Textos traducidos. Los ficheros i18n/xx.txt tienen una línea por texto: "0001|texto";
/// es.txt da el original en español y cada idioma su traducción con el mismo número.
/// La clave de búsqueda es el texto en español. Las claves con {0}, {1}… sirven además
/// de plantilla para traducir textos que ya llegan montados ("Factura F-12 anulada").
/// </summary>
public sealed class Traducciones
{
    private readonly Dictionary<string, Dictionary<string, string>> _textos = new();
    private readonly Dictionary<string, List<(Regex patron, string clave)>> _plantillas = new();
    private readonly ConcurrentDictionary<(string, string), string?> _cache = new();

    public Traducciones(IWebHostEnvironment env, ILogger<Traducciones> log)
    {
        var carpeta = Path.Combine(AppContext.BaseDirectory, "i18n");
        if (!Directory.Exists(carpeta)) carpeta = Path.Combine(env.ContentRootPath, "i18n");
        var origen = Leer(Path.Combine(carpeta, "es.txt"));

        foreach (var idioma in Idiomas.Todos.Where(i => i.Codigo != Idiomas.PorDefecto))
        {
            var destino = Leer(Path.Combine(carpeta, idioma.Codigo + ".txt"));
            var mapa    = new Dictionary<string, string>(StringComparer.Ordinal);
            var faltan  = 0;
            foreach (var (num, es) in origen)
            {
                if (destino.TryGetValue(num, out var trad) && trad.Length > 0) mapa[es] = trad;
                else faltan++;
            }
            _textos[idioma.Codigo] = mapa;
            _plantillas[idioma.Codigo] = mapa.Keys
                .Where(k => k.Contains("{0}") && Regex.Replace(k, @"\{\d+\}", "").Count(char.IsLetter) >= 3)
                .OrderByDescending(k => Regex.Replace(k, @"\{\d+\}", "").Length)   // la más concreta primero
                .Select(k => (Patron(k), k))
                .ToList();
            if (faltan > 0) log.LogWarning("[i18n] {Idioma}: faltan {N} traducciones", idioma.Codigo, faltan);
        }
        log.LogInformation("[i18n] {N} textos cargados", origen.Count);
    }

    /// <summary>Traducción de un texto en español, o null si no la hay.</summary>
    public string? Traducir(string idioma, string texto)
    {
        if (idioma == Idiomas.PorDefecto || string.IsNullOrWhiteSpace(texto)) return null;
        if (!_textos.TryGetValue(idioma, out var mapa)) return null;
        if (mapa.TryGetValue(texto, out var t)) return t;

        // Espacios sobrantes alrededor ("  Guardar ") conservando los originales
        var recortado = texto.Trim();
        if (recortado.Length != texto.Length && mapa.TryGetValue(recortado, out t))
            return texto[..texto.IndexOf(recortado[0])] + t + texto[(texto.IndexOf(recortado[0]) + recortado.Length)..];

        if (texto.Length > 400) return null;
        return _cache.GetOrAdd((idioma, texto), k => PorPlantilla(k.Item1, k.Item2));
    }

    private string? PorPlantilla(string idioma, string texto)
    {
        foreach (var (patron, clave) in _plantillas[idioma])
        {
            var m = patron.Match(texto);
            if (!m.Success) continue;
            var resultado = _textos[idioma][clave];
            for (var i = 1; i < m.Groups.Count; i++)
            {
                // Los trozos variables también pueden ser textos conocidos ("Estado: Pendiente")
                var valor = m.Groups[i].Value;
                var trad  = _textos[idioma].GetValueOrDefault(valor) ?? valor;
                resultado = resultado.Replace("{" + (i - 1) + "}", trad);
            }
            return resultado;
        }
        return null;
    }

    private static Regex Patron(string clave)
    {
        var partes = Regex.Split(clave, @"\{\d+\}");
        return new Regex("^" + string.Join("(.+?)", partes.Select(Regex.Escape)) + "$",
                         RegexOptions.Singleline | RegexOptions.CultureInvariant);
    }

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

/// <summary>Idioma de la sesión actual (un circuito de Blazor = una pestaña con sesión).</summary>
public sealed class IdiomaService
{
    private readonly Traducciones _t;
    public IdiomaService(Traducciones t) => _t = t;

    public Idioma Actual { get; private set; } = Idiomas.Obtener(Idiomas.PorDefecto);
    public string Codigo => Actual.Codigo;
    public bool   Rtl    => Actual.Rtl;
    public CultureInfo Cultura => Idiomas.Cultura(Actual.Codigo);

    public event Action? Cambiado;

    public void Cambiar(string? codigo)
    {
        var nuevo = Idiomas.Obtener(codigo);
        if (nuevo == Actual) return;
        Actual = nuevo;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Cultura;
        Cambiado?.Invoke();
    }

    /// <summary>Traduce un texto escrito en español.</summary>
    public string this[string? texto] =>
        texto == null ? "" : _t.Traducir(Actual.Codigo, texto) ?? texto;

    /// <summary>Traduce una plantilla con {0}, {1}… y la rellena: L.F("{0} clientes", n).</summary>
    public string F(string plantilla, params object?[] args) =>
        string.Format(Cultura, this[plantilla], args);

    /// <summary>
    /// Para lo que se muestra en pantalla: si es un texto lo traduce; cualquier otra cosa
    /// (números, fechas, MarkupString, fragmentos) se devuelve tal cual, con su mismo tipo.
    /// </summary>
    public TValor T<TValor>(TValor valor) =>
        valor is string s ? (TValor)(object)this[s] : valor;
}

/// <summary>Aplica el formato de fechas y números del idioma de la sesión en cada evento del circuito.</summary>
public sealed class CulturaCircuitHandler(IdiomaService idioma) : CircuitHandler
{
    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next) => ctx =>
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = idioma.Cultura;
        return next(ctx);
    };
}
