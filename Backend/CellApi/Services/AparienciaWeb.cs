using System.Text.Json;
using System.Text.RegularExpressions;
using CellApi.Controllers;
using CellApi.Data;
using CellApi.DTOs;

namespace CellApi.Services;

/// <summary>
/// Aspecto y contenido de la página pública guardados en la configuración (claves <c>web_*</c>).
/// Las listas van como JSON; sus fotos, en la tabla <c>web_imagenes</c>.
/// </summary>
public static partial class AparienciaWeb
{
    public const int MaxOfertas = 12;
    public const int MaxPrecios = 1000;

    public static readonly string[] TiposAviso   = ["info", "aviso", "oferta"];
    public static readonly string[] ModosNavidad = ["auto", "si", "no"];
    public static readonly string[] Botones      = ["info", "cita", "whatsapp", "enlace", "ninguno"];
    /// <summary>Secciones que se pueden ordenar, en su orden de siempre.</summary>
    public static readonly string[] Secciones =
        ["ofertas", "servicios", "precios", "trabajos", "opiniones", "equipo", "marcas", "preguntas", "cita", "contacto"];

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ── Lectura ────────────────────────────────────────────────────
    public static AparienciaWebDto Desde(IReadOnlyDictionary<string, string> cfg)
    {
        string V(string k) => cfg.GetValueOrDefault(k) ?? "";
        bool B(string k) => V(k) != "0";
        T J<T>(string k) where T : new()
        {
            try { return V(k) is { Length: > 0 } j ? JsonSerializer.Deserialize<T>(j, Json) ?? new T() : new T(); }
            catch (JsonException) { return new T(); }
        }

        return new AparienciaWebDto
        {
            Etiqueta        = V("web_etiqueta"),
            Titulo          = V("web_titulo"),
            Subtitulo       = V("web_subtitulo"),
            Aviso           = V("web_aviso"),
            AvisoTipo       = TiposAviso.Contains(V("web_aviso_tipo")) ? V("web_aviso_tipo") : "info",
            Color1          = V("web_color1"),
            Color2          = V("web_color2"),
            Navidad         = ModosNavidad.Contains(V("web_navidad")) ? V("web_navidad") : "auto",
            NavidadTexto    = V("web_navidad_texto"),
            FotosTaller     = B("web_fotos_taller"),
            VerTrabajos     = B("web_ver_trabajos"),
            VerEquipo       = B("web_ver_equipo"),
            OfertasTitulo   = V("web_ofertas_titulo"),
            Ofertas         = J<List<OfertaWebDto>>("web_ofertas"),
            Servicios       = J<List<ServicioWebItemDto>>("web_servicios"),
            AccesoriosTexto = V("web_accesorios_texto"),
            Accesorios      = J<List<FotoTextoWebDto>>("web_accesorios"),
            Extras          = J<List<ExtraWebDto>>("web_extras"),
            ServiciosCita   = J<List<ServicioCitaWebDto>>("web_servicios_cita"),
            PieTexto        = V("web_pie"),
            VerTienda       = B("web_ver_tienda"),
            VerSim          = B("web_ver_sim"),
            VerMapa         = B("web_ver_mapa"),
            Redes           = J<RedesWebDto>("web_redes"),
            Precios         = J<List<PrecioWebDto>>("web_precios"),
            PreciosNota     = V("web_precios_nota"),
            Opiniones       = J<List<OpinionWebDto>>("web_opiniones"),
            Preguntas       = J<List<PreguntaWebDto>>("web_preguntas"),
            Marcas          = J<List<MarcaWebDto>>("web_marcas"),
            Popup           = J<PopupWebDto>("web_popup"),
            SeoTitulo       = V("web_seo_titulo"),
            SeoDescripcion  = V("web_seo_descripcion"),
            SeoImagen       = V("web_seo_imagen"),
            Orden           = V("web_orden").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
        };
    }

    /// <summary>Lo que ve el cliente: solo las ofertas activas y en fecha, y la ventana si toca.</summary>
    public static AparienciaWebDto Publica(IReadOnlyDictionary<string, string> cfg, DateTime hoy)
    {
        var a = Desde(cfg);
        a.Ofertas = a.Ofertas.Where(o => EsVigente(o, hoy)).ToList();
        var p = a.Popup;
        if (!p.Activo || (p.Desde != null && p.Desde.Value.Date > hoy.Date) || (p.Hasta != null && p.Hasta.Value.Date < hoy.Date))
            a.Popup = new PopupWebDto();
        return a;
    }

    public static bool EsVigente(OfertaWebDto o, DateTime hoy) =>
        o.Activa && (o.Desde == null || o.Desde.Value.Date <= hoy.Date) && (o.Hasta == null || o.Hasta.Value.Date >= hoy.Date);

    /// <summary>Valores que acepta una cita: los de la tienda o, si no ha puesto ninguno, los de siempre.</summary>
    public static List<string> ValoresCita(AparienciaWebDto a) =>
        a.ServiciosCita.Count > 0 ? a.ServiciosCita.Select(s => s.Valor).ToList() : WebController.Servicios.ToList();

    // ── Comprobación ───────────────────────────────────────────────
    static string T(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }

    /// <summary>Limpia los textos y comprueba el contenido. Devuelve los errores (vacío = correcto).</summary>
    public static List<string> Normalizar(AparienciaWebDto a)
    {
        var e = new List<string>();
        void Error(string mensaje) { if (!e.Contains(mensaje)) e.Add(mensaje); }

        a.Etiqueta        = T(a.Etiqueta, 60);
        a.Titulo          = T(a.Titulo, 80);
        a.Subtitulo       = T(a.Subtitulo, 300);
        a.Aviso           = T(a.Aviso, 200);
        a.NavidadTexto    = T(a.NavidadTexto, 300);
        a.OfertasTitulo   = T(a.OfertasTitulo, 60);
        a.AccesoriosTexto = T(a.AccesoriosTexto, 300);
        a.PieTexto        = T(a.PieTexto, 200);
        a.PreciosNota     = T(a.PreciosNota, 300);
        a.SeoTitulo       = T(a.SeoTitulo, 70);
        a.SeoDescripcion  = T(a.SeoDescripcion, 200);
        a.SeoImagen       = T(a.SeoImagen, 200);
        a.AvisoTipo       = TiposAviso.Contains(a.AvisoTipo) ? a.AvisoTipo : "info";
        a.Navidad         = ModosNavidad.Contains(a.Navidad) ? a.Navidad : "auto";
        a.Color1          = T(a.Color1, 7).ToLowerInvariant();
        a.Color2          = T(a.Color2, 7).ToLowerInvariant();
        if (a.Color1 != "" && !Color().IsMatch(a.Color1)) Error("El color principal no es válido.");
        if (a.Color2 != "" && !Color().IsMatch(a.Color2)) Error("El color secundario no es válido.");
        if (a.SeoImagen != "" && IdImagen(a.SeoImagen) == null) Error("La foto para compartir no es válida.");

        // Ofertas
        a.Ofertas ??= [];
        if (a.Ofertas.Count > MaxOfertas) Error("Como mucho 12 ofertas.");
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
            if (o.Titulo == "" && o.Imagen == "") Error("Cada oferta necesita un título o una foto.");
            if (o.Imagen != "" && IdImagen(o.Imagen) == null) Error("La foto de una oferta no es válida.");
            if (o.Boton == "enlace" && !EnlaceValido(o.Enlace)) Error("El enlace de una oferta debe empezar por https://");
            if (o.Desde != null && o.Hasta != null && o.Hasta < o.Desde) Error("Una oferta termina antes de empezar: revisa las fechas.");
        }
        if (a.Ofertas.Select(o => o.Id).Distinct().Count() != a.Ofertas.Count) Error("Hay ofertas repetidas.");

        // Servicios para pedir cita (antes que los servicios, que apuntan a ellos)
        a.ServiciosCita = (a.ServiciosCita ?? []).Take(10).ToList();
        foreach (var s in a.ServiciosCita)
        {
            s.Texto = T(s.Texto, 50);
            s.Emoji = T(s.Emoji, 8);
            s.Valor = T(string.IsNullOrWhiteSpace(s.Valor) ? s.Texto : s.Valor, 50);
            if (s.Texto == "") Error("Cada servicio de la cita necesita un nombre.");
        }
        if (a.ServiciosCita.Select(s => s.Valor.ToLowerInvariant()).Distinct().Count() != a.ServiciosCita.Count)
            Error("Hay servicios de la cita repetidos.");
        var valoresCita = ValoresCita(a);

        a.Servicios = (a.Servicios ?? []).Take(12).ToList();
        foreach (var s in a.Servicios)
        {
            s.Titulo = T(s.Titulo, 60);
            s.Texto  = T(s.Texto, 200);
            s.Precio = T(s.Precio, 30);
            s.Icono  = IconoValido(s.Icono) ? s.Icono.Trim() : "fas fa-tools";
            if (!valoresCita.Contains(s.Cita)) s.Cita = valoresCita.FirstOrDefault() ?? "diagnostico";
            if (s.Titulo == "") Error("Cada servicio necesita un título.");
        }

        a.Accesorios = (a.Accesorios ?? []).Take(12).ToList();
        foreach (var f in a.Accesorios)
        {
            f.Imagen = T(f.Imagen, 200);
            f.Texto  = T(f.Texto, 120);
            if (!ImagenValida(f.Imagen, obligatoria: true)) Error("Cada foto de la tienda necesita una imagen válida.");
        }

        a.Extras = (a.Extras ?? []).Take(6).ToList();
        foreach (var x in a.Extras)
        {
            x.Titulo = T(x.Titulo, 60);
            x.Texto  = T(x.Texto, 300);
            x.Imagen = T(x.Imagen, 200);
            x.Puntos = string.Join("\n", (x.Puntos ?? "").Split('\n').Select(p => T(p, 80)).Where(p => p != "").Take(6));
            x.Icono  = IconoValido(x.Icono) ? x.Icono.Trim() : "fas fa-star";
            if (x.Titulo == "") Error("Cada tarjeta de SIM y fibra necesita un título.");
            if (!ImagenValida(x.Imagen, obligatoria: false)) Error("La foto de una tarjeta de SIM y fibra no es válida.");
        }

        // Redes: solo enlaces https
        a.Redes ??= new();
        a.Redes.Instagram = T(a.Redes.Instagram, 200);
        a.Redes.Facebook  = T(a.Redes.Facebook, 200);
        a.Redes.TikTok    = T(a.Redes.TikTok, 200);
        a.Redes.YouTube   = T(a.Redes.YouTube, 200);
        a.Redes.Google    = T(a.Redes.Google, 300);
        foreach (var r in new[] { a.Redes.Instagram, a.Redes.Facebook, a.Redes.TikTok, a.Redes.YouTube, a.Redes.Google })
            if (r != "" && !EnlaceValido(r)) Error("Los enlaces de las redes sociales deben empezar por https://");

        // Precios
        a.Precios = (a.Precios ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Modelo) || !string.IsNullOrWhiteSpace(p.Reparacion)).ToList();
        if (a.Precios.Count > MaxPrecios) Error("Como mucho 1000 precios.");
        foreach (var p in a.Precios)
        {
            p.Marca      = T(p.Marca, 40);
            p.Modelo     = T(p.Modelo, 60);
            p.Reparacion = T(p.Reparacion, 60);
            p.Precio     = T(p.Precio, 30);
        }

        a.Opiniones = (a.Opiniones ?? []).Where(o => !string.IsNullOrWhiteSpace(o.Texto)).Take(30).ToList();
        foreach (var o in a.Opiniones)
        {
            o.Nombre    = T(o.Nombre, 60);
            o.Texto     = T(o.Texto, 500);
            o.Estrellas = Math.Clamp(o.Estrellas, 1, 5);
        }

        a.Preguntas = (a.Preguntas ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Pregunta)).Take(30).ToList();
        foreach (var p in a.Preguntas)
        {
            p.Pregunta  = T(p.Pregunta, 200);
            p.Respuesta = T(p.Respuesta, 1000);
        }

        a.Marcas = (a.Marcas ?? []).Where(m => !string.IsNullOrWhiteSpace(m.Nombre) || !string.IsNullOrWhiteSpace(m.Imagen)).Take(30).ToList();
        foreach (var m in a.Marcas)
        {
            m.Nombre = T(m.Nombre, 40);
            m.Imagen = T(m.Imagen, 200);
            if (m.Imagen != "" && IdImagen(m.Imagen) == null) Error("El logo de una marca no es válido.");
        }

        a.Popup ??= new();
        var w = a.Popup;
        w.Titulo = T(w.Titulo, 80);
        w.Texto  = T(w.Texto, 400);
        w.Imagen = T(w.Imagen, 200);
        w.Enlace = T(w.Enlace, 300);
        w.Boton  = Botones.Contains(w.Boton) ? w.Boton : "cita";
        w.Desde  = w.Desde?.Date;
        w.Hasta  = w.Hasta?.Date;
        if (w.Activo && w.Titulo == "" && w.Imagen == "") Error("La ventana de bienvenida necesita un título o una foto.");
        if (w.Imagen != "" && IdImagen(w.Imagen) == null) Error("La foto de la ventana de bienvenida no es válida.");
        if (w.Activo && w.Boton == "enlace" && !EnlaceValido(w.Enlace)) Error("El enlace de la ventana de bienvenida debe empezar por https://");
        if (w.Desde != null && w.Hasta != null && w.Hasta < w.Desde) Error("La ventana de bienvenida termina antes de empezar: revisa las fechas.");

        // Orden: solo ids conocidos, sin repetir, y los que falten al final
        a.Orden = (a.Orden ?? []).Select(o => o.Trim()).Where(Secciones.Contains).Distinct().ToList();
        if (a.Orden.Count > 0) a.Orden.AddRange(Secciones.Except(a.Orden));
        if (a.Orden.SequenceEqual(Secciones)) a.Orden = [];

        return e;
    }

    /// <summary>Valores a guardar en la configuración.</summary>
    public static Dictionary<string, string> AConfig(AparienciaWebDto a) => new()
    {
        ["web_etiqueta"]         = a.Etiqueta,
        ["web_titulo"]           = a.Titulo,
        ["web_subtitulo"]        = a.Subtitulo,
        ["web_aviso"]            = a.Aviso,
        ["web_aviso_tipo"]       = a.AvisoTipo,
        ["web_color1"]           = a.Color1,
        ["web_color2"]           = a.Color2,
        ["web_navidad"]          = a.Navidad,
        ["web_navidad_texto"]    = a.NavidadTexto,
        ["web_fotos_taller"]     = a.FotosTaller ? "1" : "0",
        ["web_ver_trabajos"]     = a.VerTrabajos ? "1" : "0",
        ["web_ver_equipo"]       = a.VerEquipo ? "1" : "0",
        ["web_ofertas_titulo"]   = a.OfertasTitulo,
        ["web_ofertas"]          = JsonSerializer.Serialize(a.Ofertas, Json),
        ["web_servicios"]        = JsonSerializer.Serialize(a.Servicios, Json),
        ["web_accesorios_texto"] = a.AccesoriosTexto,
        ["web_accesorios"]       = JsonSerializer.Serialize(a.Accesorios, Json),
        ["web_extras"]           = JsonSerializer.Serialize(a.Extras, Json),
        ["web_servicios_cita"]   = JsonSerializer.Serialize(a.ServiciosCita, Json),
        ["web_pie"]              = a.PieTexto,
        ["web_ver_tienda"]       = a.VerTienda ? "1" : "0",
        ["web_ver_sim"]          = a.VerSim ? "1" : "0",
        ["web_ver_mapa"]         = a.VerMapa ? "1" : "0",
        ["web_redes"]            = JsonSerializer.Serialize(a.Redes, Json),
        ["web_precios"]          = JsonSerializer.Serialize(a.Precios, Json),
        ["web_precios_nota"]     = a.PreciosNota,
        ["web_opiniones"]        = JsonSerializer.Serialize(a.Opiniones, Json),
        ["web_preguntas"]        = JsonSerializer.Serialize(a.Preguntas, Json),
        ["web_marcas"]           = JsonSerializer.Serialize(a.Marcas, Json),
        ["web_popup"]            = JsonSerializer.Serialize(a.Popup, Json),
        ["web_seo_titulo"]       = a.SeoTitulo,
        ["web_seo_descripcion"]  = a.SeoDescripcion,
        ["web_seo_imagen"]       = a.SeoImagen,
        ["web_orden"]            = string.Join(",", a.Orden),
    };

    public static bool EnlaceValido(string s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    static bool IconoValido(string? s) => s != null && Icono().IsMatch(s.Trim());

    /// <summary>Una imagen subida (/api/web/imagen/N) o una de las que trae la web (img/web/...).</summary>
    static bool ImagenValida(string s, bool obligatoria) =>
        s == "" ? !obligatoria : IdImagen(s) != null || (ImagenPropia().IsMatch(s) && !s.Contains(".."));

    // ── Imágenes guardadas en la base de datos ─────────────────────
    /// <summary>URL pública de una imagen de la empresa actual.</summary>
    public static string UrlImagen(int id) =>
        ContextoPeticion.Schema == ContextoPeticion.SchemaRaiz
            ? $"/api/web/imagen/{id}"
            : $"/api/web/imagen/{id}?e={ContextoPeticion.Schema}";

    /// <summary>Id de una URL de <see cref="UrlImagen"/>; null si no es una de ellas.</summary>
    public static int? IdImagen(string? url) =>
        url != null && ImagenUrl().Match(url) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var id) ? id : null;

    /// <summary>Imágenes en uso: todas las que aparezcan en la configuración de la página web.</summary>
    public static HashSet<int> ImagenesUsadas(IReadOnlyDictionary<string, string> cfg) =>
        cfg.Where(kv => kv.Key.StartsWith("web_"))
           .SelectMany(kv => ImagenEnTexto().Matches(kv.Value ?? "").Select(m => int.Parse(m.Groups[1].Value)))
           .ToHashSet();

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex Color();

    [GeneratedRegex(@"^fa[srb] fa-[a-z0-9-]{1,40}$")]
    private static partial Regex Icono();

    [GeneratedRegex(@"^img/web/[a-z0-9/_.-]{1,120}\.(jpg|jpeg|png|webp|svg)$")]
    private static partial Regex ImagenPropia();

    [GeneratedRegex(@"^/?api/web/imagen/(\d+)(\?e=[a-z0-9_]+)?$")]
    private static partial Regex ImagenUrl();

    [GeneratedRegex(@"api/web/imagen/(\d+)")]
    private static partial Regex ImagenEnTexto();
}
