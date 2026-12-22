using CellApp.Models;

namespace CellApp.Services;

/// <summary>
/// Contenido de siempre de la página pública. Se usa cuando la tienda no ha puesto el suyo en
/// Empresa → Personalizar página web, y como punto de partida al personalizarlo.
/// Los textos están en español y se traducen al mostrarlos (si la tienda no los cambia, siguen traduciéndose).
/// </summary>
public static class WebPorDefecto
{
    public static List<ServicioWebItemDto> Servicios() => new()
    {
        new() { Cita = "pantalla",    Icono = "fas fa-mobile-alt",   Titulo = "Pantallas rotas",       Texto = "Sustitución de pantallas originales para todos los modelos" },
        new() { Cita = "bateria",     Icono = "fas fa-battery-full", Titulo = "Cambio de batería",     Texto = "Baterías de alta capacidad con instalación incluida" },
        new() { Cita = "diagnostico", Icono = "fas fa-camera",       Titulo = "Cámaras y sensores",    Texto = "Cámaras traseras, frontales y módulo flash" },
        new() { Cita = "diagnostico", Icono = "fas fa-laptop",       Titulo = "Portátiles y tablets",  Texto = "Diagnóstico, formateo, placas base y conectores" },
        new() { Cita = "diagnostico", Icono = "fas fa-tint",         Titulo = "Daños por agua",        Texto = "Limpieza ultrasónica y recuperación de datos" },
        new() { Cita = "datos",       Icono = "fas fa-hdd",          Titulo = "Recuperación de datos", Texto = "Fotos, contactos y archivos importantes" },
    };

    public const string AccesoriosTexto = "Fundas, protectores, cargadores y auriculares para tu modelo.";

    public static List<FotoTextoWebDto> Accesorios() => new (int N, string Texto)[]
    {
        (1, "Fundas, correas y soportes para tu móvil y tu reloj"),
        (2, "Baterías externas, soportes y cargadores para el coche"),
        (3, "Auriculares inalámbricos"),
        (4, "Cargadores rápidos y cables USB-C"),
        (5, "Fundas para tu modelo en todos los colores"),
        (6, "Protectores de pantalla de cristal templado"),
    }.Select(f => new FotoTextoWebDto { Imagen = $"img/web/accesorios/accesorio{f.N}.jpg", Texto = f.Texto }).ToList();

    public static List<ExtraWebDto> Extras() => new()
    {
        new() { Imagen = "img/web/sim.svg", Icono = "fas fa-sim-card", Titulo = "Tarjetas SIM",
                Texto = "Altas, portabilidad y duplicados de tarjeta SIM en el momento.",
                Puntos = "Prepago y contrato\nPortabilidad conservando tu número\nDuplicados y eSIM" },
        new() { Imagen = "img/web/fibra.svg", Icono = "fas fa-wifi", Titulo = "Fibra y móvil",
                Texto = "Te ayudamos a contratar fibra y tarifas móviles al mejor precio.",
                Puntos = "Fibra para casa y negocio\nTarifas móviles y packs\nTe lo gestionamos en la tienda" },
    };

    public static List<ServicioCitaWebDto> ServiciosCita() => new()
    {
        new() { Valor = "diagnostico", Emoji = "🔍", Texto = "Diagnóstico gratuito" },
        new() { Valor = "pantalla",    Emoji = "📱", Texto = "Reparación pantalla" },
        new() { Valor = "bateria",     Emoji = "🔋", Texto = "Cambio batería" },
        new() { Valor = "datos",       Emoji = "💾", Texto = "Recuperación datos" },
        new() { Valor = "entrega",     Emoji = "📦", Texto = "Recoger mi reparación" },
        new() { Valor = "otro",        Emoji = "⚙️", Texto = "Otro" },
    };

    public const string PieTexto = "Tu tienda de confianza para móviles y reparaciones";

    /// <summary>Secciones que se pueden ordenar, en su orden de siempre, con su nombre en pantalla.</summary>
    public static readonly (string Id, string Nombre)[] Secciones =
    {
        ("ofertas",   "Ofertas"),
        ("servicios", "Servicios y tienda"),
        ("precios",   "Precios"),
        ("trabajos",  "Nuestros trabajos"),
        ("opiniones", "Opiniones"),
        ("equipo",    "Nuestro equipo"),
        ("marcas",    "Marcas"),
        ("preguntas", "Preguntas frecuentes"),
        ("cita",      "Pide tu cita"),
        ("contacto",  "Contacto"),
    };

    /// <summary>Iconos para elegir en servicios y tarjetas.</summary>
    public static readonly string[] Iconos =
    {
        "fas fa-mobile-alt", "fas fa-battery-full", "fas fa-camera", "fas fa-laptop", "fas fa-tablet-alt", "fas fa-tint",
        "fas fa-hdd", "fas fa-microchip", "fas fa-plug", "fas fa-volume-up", "fas fa-wifi", "fas fa-sim-card",
        "fas fa-headphones", "fas fa-gamepad", "fas fa-clock", "fas fa-unlock", "fas fa-shield-alt", "fas fa-tools",
        "fas fa-bolt", "fas fa-sync-alt", "fas fa-truck", "fas fa-gift", "fas fa-star", "fas fa-desktop",
    };

    /// <summary>Las fotos de la web con versión pequeña (-960) para móviles.</summary>
    public static string? SrcSet(string imagen) =>
        imagen.StartsWith("img/web/") && imagen.EndsWith(".jpg") && !imagen.EndsWith(".svg")
            && (imagen.Contains("/accesorios/") || imagen.Contains("/taller/"))
            ? $"{imagen[..^4]}-960.jpg 960w, {imagen} 2048w" : null;
}
