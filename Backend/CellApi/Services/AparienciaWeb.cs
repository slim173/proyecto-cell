using System.Text.Json;
using System.Text.RegularExpressions;
using CellApi.Data;
using CellApi.DTOs;

namespace CellApi.Services;

/// <summary>
/// Aspecto de la página pública guardado en la configuración (claves <c>web_*</c>).
/// Las ofertas van en <c>web_ofertas</c> como JSON; sus fotos, en la tabla <c>web_imagenes</c>.
/// </summary>
public static partial class AparienciaWeb
{
    public const int MaxOfertas = 12;

    public static readonly string[] TiposAviso = ["info", "aviso", "oferta"];
    public static readonly string[] ModosNavidad = ["auto", "si", "no"];
    public static readonly string[] Botones = ["info", "cita", "whatsapp", "enlace", "ninguno"];

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static AparienciaWebDto Desde(IReadOnlyDictionary<string, string> cfg)
    {
        string V(string k) => cfg.GetValueOrDefault(k) ?? "";
        bool B(string k) => V(k) != "0";
        List<OfertaWebDto> ofertas;
        try { ofertas = JsonSerializer.Deserialize<List<OfertaWebDto>>(V("web_ofertas") is { Length: > 0 } j ? j : "[]", Json) ?? []; }
        catch (JsonException) { ofertas = []; }

        return new AparienciaWebDto
        {
            Etiqueta      = V("web_etiqueta"),
            Titulo        = V("web_titulo"),
            Subtitulo     = V("web_subtitulo"),
            Aviso         = V("web_aviso"),
            AvisoTipo     = TiposAviso.Contains(V("web_aviso_tipo")) ? V("web_aviso_tipo") : "info",
            Color1        = V("web_color1"),
            Color2        = V("web_color2"),
            Navidad       = ModosNavidad.Contains(V("web_navidad")) ? V("web_navidad") : "auto",
            NavidadTexto  = V("web_navidad_texto"),
            FotosTaller   = B("web_fotos_taller"),
            VerTrabajos   = B("web_ver_trabajos"),
            VerEquipo     = B("web_ver_equipo"),
            OfertasTitulo = V("web_ofertas_titulo"),
            Ofertas       = ofertas,
        };
    }

    /// <summary>Lo que ve el cliente: solo las ofertas activas y en fecha.</summary>
    public static AparienciaWebDto Publica(IReadOnlyDictionary<string, string> cfg, DateTime hoy)
    {
        var a = Desde(cfg);
        a.Ofertas = a.Ofertas.Where(o => EsVigente(o, hoy)).ToList();
        return a;
    }

    public static bool EsVigente(OfertaWebDto o, DateTime hoy) =>
        o.Activa && (o.Desde == null || o.Desde.Value.Date <= hoy.Date) && (o.Hasta == null || o.Hasta.Value.Date >= hoy.Date);

    /// <summary>Limpia los textos y comprueba el contenido. Devuelve los errores (vacío = correcto).</summary>
    public static List<string> Normalizar(AparienciaWebDto a)
    {
        var e = new List<string>();
        static string T(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }

        a.Etiqueta      = T(a.Etiqueta, 60);
        a.Titulo        = T(a.Titulo, 80);
        a.Subtitulo     = T(a.Subtitulo, 300);
        a.Aviso         = T(a.Aviso, 200);
        a.NavidadTexto  = T(a.NavidadTexto, 300);
        a.OfertasTitulo = T(a.OfertasTitulo, 60);
        a.AvisoTipo     = TiposAviso.Contains(a.AvisoTipo) ? a.AvisoTipo : "info";
        a.Navidad       = ModosNavidad.Contains(a.Navidad) ? a.Navidad : "auto";
        a.Color1        = T(a.Color1, 7).ToLowerInvariant();
        a.Color2        = T(a.Color2, 7).ToLowerInvariant();
        if (a.Color1 != "" && !Color().IsMatch(a.Color1)) e.Add("El color principal no es válido.");
        if (a.Color2 != "" && !Color().IsMatch(a.Color2)) e.Add("El color secundario no es válido.");

        a.Ofertas ??= [];
        if (a.Ofertas.Count > MaxOfertas) e.Add("Como mucho 12 ofertas.");
        foreach (var o in a.Ofertas)
        {
            o.Id          = string.IsNullOrWhiteSpace(o.Id) ? Guid.NewGuid().ToString("N")[..12] : T(o.Id, 40);
            o.Titulo      = T(o.Titulo, 80);
            o.Texto       = T(o.Texto, 300);
            o.Precio      = T(o.Precio, 30);
            o.PrecioAntes = T(o.PrecioAntes, 30);
            o.Imagen      = T(o.Imagen, 200);
            o.Enlace      = T(o.Enlace, 300);
            o.Boton       = Botones.Contains(o.Boton) ? o.Boton : "info";
            o.Desde       = o.Desde?.Date;
            o.Hasta       = o.Hasta?.Date;
            if (o.Titulo == "" && o.Imagen == "") e.Add("Cada oferta necesita un título o una foto.");
            if (o.Imagen != "" && IdImagen(o.Imagen) == null) e.Add("La foto de una oferta no es válida.");
            if (o.Boton == "enlace" && !EnlaceValido(o.Enlace)) e.Add("El enlace de una oferta debe empezar por https://");
            if (o.Desde != null && o.Hasta != null && o.Hasta < o.Desde) e.Add("Una oferta termina antes de empezar: revisa las fechas.");
        }
        if (a.Ofertas.Select(o => o.Id).Distinct().Count() != a.Ofertas.Count) e.Add("Hay ofertas repetidas.");
        return e;
    }

    /// <summary>Valores a guardar en la configuración.</summary>
    public static Dictionary<string, string> AConfig(AparienciaWebDto a) => new()
    {
        ["web_etiqueta"]       = a.Etiqueta,
        ["web_titulo"]         = a.Titulo,
        ["web_subtitulo"]      = a.Subtitulo,
        ["web_aviso"]          = a.Aviso,
        ["web_aviso_tipo"]     = a.AvisoTipo,
        ["web_color1"]         = a.Color1,
        ["web_color2"]         = a.Color2,
        ["web_navidad"]        = a.Navidad,
        ["web_navidad_texto"]  = a.NavidadTexto,
        ["web_fotos_taller"]   = a.FotosTaller ? "1" : "0",
        ["web_ver_trabajos"]   = a.VerTrabajos ? "1" : "0",
        ["web_ver_equipo"]     = a.VerEquipo ? "1" : "0",
        ["web_ofertas_titulo"] = a.OfertasTitulo,
        ["web_ofertas"]        = JsonSerializer.Serialize(a.Ofertas, Json),
    };

    public static bool EnlaceValido(string s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    // ── Imágenes guardadas en la base de datos ─────────────────────
    /// <summary>URL pública de una imagen de la empresa actual.</summary>
    public static string UrlImagen(int id) =>
        ContextoPeticion.Schema == ContextoPeticion.SchemaRaiz
            ? $"/api/web/imagen/{id}"
            : $"/api/web/imagen/{id}?e={ContextoPeticion.Schema}";

    /// <summary>Id de una URL de <see cref="UrlImagen"/>; null si no es una de ellas.</summary>
    public static int? IdImagen(string? url) =>
        url != null && ImagenUrl().Match(url) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var id) ? id : null;

    /// <summary>Imágenes en uso: las de la portada y las de las ofertas.</summary>
    public static HashSet<int> ImagenesUsadas(IReadOnlyDictionary<string, string> cfg) =>
        PortadaWeb.Leer(cfg).Select(IdImagen)
            .Concat(Desde(cfg).Ofertas.Select(o => IdImagen(o.Imagen)))
            .OfType<int>().ToHashSet();

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex Color();

    [GeneratedRegex(@"^/?api/web/imagen/(\d+)(\?e=[a-z0-9_]+)?$")]
    private static partial Regex ImagenUrl();
}
