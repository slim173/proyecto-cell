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
