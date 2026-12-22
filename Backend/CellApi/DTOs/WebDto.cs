using System.ComponentModel.DataAnnotations;

namespace CellApi.DTOs;

// ── Página pública ────────────────────────────────────────────────────

public class CitaWebDto
{
    [Required(ErrorMessage = "Escribe tu nombre."), MaxLength(100, ErrorMessage = "El nombre es demasiado largo.")]
    public string  Nombre   { get; set; } = "";
    [Required(ErrorMessage = "Escribe tu teléfono."), MaxLength(20, ErrorMessage = "El teléfono es demasiado largo.")]
    public string  Telefono { get; set; } = "";
    [MaxLength(150, ErrorMessage = "El email es demasiado largo.")]
    public string? Email    { get; set; }
    [Required, MaxLength(50)]
    public string  Servicio { get; set; } = "diagnostico";
    /// <summary>Día de la cita (la hora se ignora).</summary>
    public DateTime Fecha   { get; set; }
    /// <summary>"HH:mm"</summary>
    [Required(ErrorMessage = "Elige una hora.")]
    public string  Hora     { get; set; } = "";
    [MaxLength(500, ErrorMessage = "El comentario es demasiado largo (máximo 500 caracteres).")]
    public string? Notas    { get; set; }
    /// <summary>Campo trampa: las personas no lo ven y lo dejan vacío; los robots lo rellenan.</summary>
    public string? Web      { get; set; }
    public bool    Acepta   { get; set; }
}

public class MensajeWebDto
{
    [Required(ErrorMessage = "Escribe tu nombre."), MaxLength(100, ErrorMessage = "El nombre es demasiado largo.")]
    public string  Nombre   { get; set; } = "";
    [MaxLength(20, ErrorMessage = "El teléfono es demasiado largo.")]
    public string? Telefono { get; set; }
    [MaxLength(150, ErrorMessage = "El email es demasiado largo.")]
    public string? Email    { get; set; }
    [MaxLength(20)]
    public string  Asunto   { get; set; } = "consulta";
    [Required(ErrorMessage = "Escribe tu mensaje."), MaxLength(2000, ErrorMessage = "El mensaje es demasiado largo (máximo 2000 caracteres).")]
    public string  Mensaje  { get; set; } = "";
    public string? Web      { get; set; }
    public bool    Acepta   { get; set; }
}

public class InicioWebDto
{
    public EmpresaWebDto           Empresa     { get; set; } = new();
    public EstadisticasWebDto      Estadisticas { get; set; } = new();
    public List<TecnicoWebDto>     Equipo      { get; set; } = [];
    public List<TrabajoWebDto>     Trabajos    { get; set; } = [];
    public AgendaPublicaDto        Agenda      { get; set; } = new();
    /// <summary>Solo las ofertas activas y en fecha.</summary>
    public AparienciaWebDto        Apariencia  { get; set; } = new();
}

public class EmpresaWebDto
{
    public string Nombre    { get; set; } = "";
    public string Telefono  { get; set; } = "";
    public string Email     { get; set; } = "";
    public string Direccion { get; set; } = "";
    public string Ciudad    { get; set; } = "";
    public string CodigoPostal { get; set; } = "";
    public string Web       { get; set; } = "";
    public string Horario   { get; set; } = "";
    public string? LogoUrl  { get; set; }
    public string Idioma    { get; set; } = "es";
    public List<string> Portada { get; set; } = [];
}

public class EstadisticasWebDto
{
    public int      EnCurso        { get; set; }
    public int      TerminadasMes  { get; set; }
    public int      Total          { get; set; }
    /// <summary>Días de media entre la entrada y la entrega (últimos 90 días); null si no hay datos.</summary>
    public decimal? DiasMedios     { get; set; }
    public DateTime Actualizado    { get; set; }
}

public class TecnicoWebDto
{
    public string  Nombre        { get; set; } = "";
    public string? Especialidad  { get; set; }
    public int     Reparaciones  { get; set; }
}

public class TrabajoWebDto
{
    public string  Dispositivo { get; set; } = "";
    public string? Tipo        { get; set; }
    public DateTime Fecha      { get; set; }
    public List<FotoWebDto> Fotos { get; set; } = [];
}

public class FotoWebDto
{
    public string  Url      { get; set; } = "";
    public string? Etiqueta { get; set; }
}

public class AgendaPublicaDto
{
    public bool      Activa   { get; set; }
    public List<int> Dias     { get; set; } = [];
    public int       DiasVista { get; set; }
    /// <summary>Horario de apertura: "10:30-14:00", "17:00-20:30"…</summary>
    public List<string> Franjas       { get; set; } = [];
    /// <summary>Horario del sábado si es distinto (vacío = el mismo).</summary>
    public List<string> FranjasSabado { get; set; } = [];
    /// <summary>Entre semana con el horario de verano oficial (vacío = el mismo).</summary>
    public List<string> FranjasVerano { get; set; } = [];
    /// <summary>Si hoy está en vigor el horario de verano.</summary>
    public bool EsVerano { get; set; }
}

// ── Para el personal ──────────────────────────────────────────────────

public class MensajeWebAdminDto
{
    public int      Id       { get; set; }
    public string   Nombre   { get; set; } = "";
    public string?  Telefono { get; set; }
    public string?  Email    { get; set; }
    public string   Asunto   { get; set; } = "";
    public string   Mensaje  { get; set; } = "";
    public bool     Leido    { get; set; }
    public DateTime Fecha    { get; set; }
}

public class AvisosWebDto
{
    public int Mensajes { get; set; }
    public int Citas    { get; set; }
}

/// <summary>Aspecto de la página pública que la tienda cambia desde "Personalizar página web".</summary>
public class AparienciaWebDto
{
    /// <summary>Textos de la portada; vacíos = los de siempre (traducidos).</summary>
    public string Etiqueta      { get; set; } = "";
    public string Titulo        { get; set; } = "";
    public string Subtitulo     { get; set; } = "";
    /// <summary>Cinta de aviso arriba del todo; vacío = sin aviso.</summary>
    public string Aviso         { get; set; } = "";
    /// <summary>info | aviso | oferta</summary>
    public string AvisoTipo     { get; set; } = "info";
    /// <summary>Colores "#rrggbb"; vacío = los de siempre.</summary>
    public string Color1        { get; set; } = "";
    public string Color2        { get; set; } = "";
    /// <summary>auto (1 dic – 6 ene) | si | no</summary>
    public string Navidad       { get; set; } = "auto";
    public string NavidadTexto  { get; set; } = "";
    /// <summary>Fotos del taller que trae la web, delante de las fotos subidas.</summary>
    public bool   FotosTaller   { get; set; } = true;
    public bool   VerTrabajos   { get; set; } = true;
    public bool   VerEquipo     { get; set; } = true;
    public string OfertasTitulo { get; set; } = "";
    public List<OfertaWebDto> Ofertas { get; set; } = [];

    // ── Contenido que antes venía fijo en la página (listas vacías = lo de siempre) ──
    public List<ServicioWebItemDto> Servicios     { get; set; } = [];
    public string                   AccesoriosTexto { get; set; } = "";
    public List<FotoTextoWebDto>    Accesorios    { get; set; } = [];
    /// <summary>Tarjetas de la pestaña "SIM y fibra".</summary>
    public List<ExtraWebDto>        Extras        { get; set; } = [];
    /// <summary>Opciones del paso 1 de "Pide tu cita".</summary>
    public List<ServicioCitaWebDto> ServiciosCita { get; set; } = [];
    public string PieTexto  { get; set; } = "";
    public bool   VerTienda { get; set; } = true;
    public bool   VerSim    { get; set; } = true;
    public bool   VerMapa   { get; set; } = true;

    // ── Secciones nuevas (vacías = no se ven) ──
    public RedesWebDto           Redes       { get; set; } = new();
    public List<PrecioWebDto>    Precios     { get; set; } = [];
    public string                PreciosNota { get; set; } = "";
    public List<OpinionWebDto>   Opiniones   { get; set; } = [];
    public List<PreguntaWebDto>  Preguntas   { get; set; } = [];
    public List<MarcaWebDto>     Marcas      { get; set; } = [];
    public PopupWebDto           Popup       { get; set; } = new();

    // ── Google y redes al compartir el enlace ──
    public string SeoTitulo      { get; set; } = "";
    public string SeoDescripcion { get; set; } = "";
    public string SeoImagen      { get; set; } = "";

    /// <summary>Orden de las secciones (ids de <see cref="Services.AparienciaWeb.Secciones"/>); vacío = el de siempre.</summary>
    public List<string> Orden { get; set; } = [];
}

public class ServicioWebItemDto
{
    public string Titulo { get; set; } = "";
    public string Texto  { get; set; } = "";
    /// <summary>Icono de Font Awesome, p. ej. "fas fa-mobile-alt".</summary>
    public string Icono  { get; set; } = "fas fa-tools";
    /// <summary>Precio orientativo: "desde 29 €".</summary>
    public string Precio { get; set; } = "";
    /// <summary>Servicio que se marca al pulsar "Pedir cita".</summary>
    public string Cita   { get; set; } = "diagnostico";
}

public class FotoTextoWebDto
{
    /// <summary>/api/web/imagen/N o una imagen de la propia web (img/web/...).</summary>
    public string Imagen { get; set; } = "";
    public string Texto  { get; set; } = "";
}

public class ExtraWebDto
{
    public string Titulo { get; set; } = "";
    public string Texto  { get; set; } = "";
    public string Imagen { get; set; } = "";
    public string Icono  { get; set; } = "fas fa-star";
    /// <summary>Puntos destacados, uno por línea.</summary>
    public string Puntos { get; set; } = "";
}

public class ServicioCitaWebDto
{
    /// <summary>Lo que se guarda en la cita. Los de siempre usan su clave ("pantalla"…); los nuevos, su texto.</summary>
    public string Valor { get; set; } = "";
    public string Emoji { get; set; } = "";
    public string Texto { get; set; } = "";
}

public class RedesWebDto
{
    public string Instagram { get; set; } = "";
    public string Facebook  { get; set; } = "";
    public string TikTok    { get; set; } = "";
    public string YouTube   { get; set; } = "";
    /// <summary>Ficha de Google (para dejar una reseña).</summary>
    public string Google    { get; set; } = "";
}

public class PrecioWebDto
{
    public string Marca      { get; set; } = "";
    public string Modelo     { get; set; } = "";
    public string Reparacion { get; set; } = "";
    public string Precio     { get; set; } = "";
}

public class OpinionWebDto
{
    public string Nombre    { get; set; } = "";
    public string Texto     { get; set; } = "";
    public int    Estrellas { get; set; } = 5;
}

public class PreguntaWebDto
{
    public string Pregunta  { get; set; } = "";
    public string Respuesta { get; set; } = "";
}

public class MarcaWebDto
{
    public string Nombre { get; set; } = "";
    public string Imagen { get; set; } = "";
}

/// <summary>Ventana que sale una vez al entrar en la página.</summary>
public class PopupWebDto
{
    public bool      Activo { get; set; }
    public string    Titulo { get; set; } = "";
    public string    Texto  { get; set; } = "";
    public string    Imagen { get; set; } = "";
    /// <summary>info | cita | whatsapp | enlace | ninguno</summary>
    public string    Boton  { get; set; } = "cita";
    public string    Enlace { get; set; } = "";
    public DateTime? Desde  { get; set; }
    public DateTime? Hasta  { get; set; }
}

public class OfertaWebDto
{
    public string    Id          { get; set; } = "";
    public string    Titulo      { get; set; } = "";
    public string    Texto       { get; set; } = "";
    /// <summary>Precio o etiqueta destacada: "29,90 €", "-20 %", "2x1"…</summary>
    public string    Precio      { get; set; } = "";
    /// <summary>Precio de antes, tachado.</summary>
    public string    PrecioAntes { get; set; } = "";
    /// <summary>URL de una imagen subida (/api/web/imagen/N); vacío = sin foto.</summary>
    public string    Imagen      { get; set; } = "";
    /// <summary>info | cita | whatsapp | enlace | ninguno</summary>
    public string    Boton       { get; set; } = "info";
    public string    Enlace      { get; set; } = "";
    public DateTime? Desde       { get; set; }
    public DateTime? Hasta       { get; set; }
    public bool      Activa      { get; set; } = true;
}

public class SeoWebDto
{
    public string Titulo      { get; set; } = "";
    public string Descripcion { get; set; } = "";
    /// <summary>Ruta de la foto en la API (/api/web/imagen/N o /logos/...); vacío = sin foto.</summary>
    public string Imagen      { get; set; } = "";
}
