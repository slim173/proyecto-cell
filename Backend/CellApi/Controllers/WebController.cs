using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using CellApi.DTOs;
using CellApi.Repositories;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CellApi.Controllers;

/// <summary>
/// Página pública de la tienda: trabajos, equipo, actividad, citas y mensajes. Sin datos de clientes.
/// </summary>
[ApiController]
[Route("api/web")]
[AllowAnonymous]
public class WebController(
    IWebRepository repo,
    IConfiguracionRepository config,
    IEmailService email,
    IWebImagenRepository imagenes,
    ILogger<WebController> log) : ControllerBase
{
    public static readonly string[] Servicios = ["diagnostico", "pantalla", "bateria", "datos", "entrega", "otro"];
    public static readonly string[] Asuntos   = ["presupuesto", "consulta", "otro"];
    private const int MaxTrabajos = 24;

    [HttpGet("inicio")]
    public async Task<ActionResult<ApiResponse<InicioWebDto>>> Inicio()
    {
        var cfg    = await config.GetAllAsync();
        var agenda = AgendaWeb.Desde(cfg);
        var logo   = cfg.GetValueOrDefault("empresa_logo", "");
        var aspecto = AparienciaWeb.Publica(cfg, AgendaWeb.Ahora());

        var dto = new InicioWebDto
        {
            Empresa = new EmpresaWebDto
            {
                Nombre       = cfg.GetValueOrDefault("empresa_nombre", ""),
                Telefono     = cfg.GetValueOrDefault("empresa_telefono", ""),
                Email        = cfg.GetValueOrDefault("empresa_email", ""),
                Direccion    = cfg.GetValueOrDefault("empresa_direccion", ""),
                Ciudad       = cfg.GetValueOrDefault("empresa_ciudad", ""),
                CodigoPostal = cfg.GetValueOrDefault("empresa_cp", ""),
                Web          = cfg.GetValueOrDefault("empresa_web", ""),
                Horario      = agenda.Horario,
                LogoUrl      = string.IsNullOrEmpty(logo) ? null : "/" + logo,
                Idioma       = Textos.Normalizar(cfg.GetValueOrDefault("idioma")),
                Portada      = PortadaWeb.Leer(cfg).Select(PortadaWeb.Url).ToList(),
            },
            Estadisticas = await repo.GetEstadisticasAsync(AgendaWeb.Ahora()),
            Equipo       = aspecto.VerEquipo   ? await repo.GetEquipoAsync() : [],
            Trabajos     = aspecto.VerTrabajos ? await repo.GetTrabajosAsync(MaxTrabajos) : [],
            Apariencia   = aspecto,
            Agenda       = new AgendaPublicaDto
            {
                Activa = agenda.Activa, Dias = agenda.Dias.ToList(), DiasVista = AgendaWeb.DiasVista,
                Franjas       = agenda.Franjas.Select(f => AgendaWeb.Texto([f])).ToList(),
                FranjasSabado = agenda.FranjasSabado.Select(f => AgendaWeb.Texto([f])).ToList(),
                FranjasVerano = agenda.FranjasVerano.Select(f => AgendaWeb.Texto([f])).ToList(),
                EsVerano      = AgendaWeb.EsVerano(AgendaWeb.Ahora()),
            },
        };
        return Ok(ApiResponse<InicioWebDto>.Ok(dto));
    }

    /// <summary>Título, descripción y foto para Google y al compartir el enlace (va en el HTML inicial de la página).</summary>
    [HttpGet("seo")]
    public async Task<ActionResult<ApiResponse<SeoWebDto>>> Seo()
    {
        var cfg  = await config.GetAllAsync();
        var a    = AparienciaWeb.Desde(cfg);
        var logo = cfg.GetValueOrDefault("empresa_logo", "");
        return Ok(ApiResponse<SeoWebDto>.Ok(new SeoWebDto
        {
            Titulo      = a.SeoTitulo != "" ? a.SeoTitulo : cfg.GetValueOrDefault("empresa_nombre", ""),
            Descripcion = a.SeoDescripcion,
            Imagen      = a.SeoImagen != "" ? a.SeoImagen : string.IsNullOrEmpty(logo) ? "" : "/" + logo,
        }));
    }

    /// <summary>Foto de la portada o de una oferta. <paramref name="e"/>: empresa, si no es la principal.</summary>
    [HttpGet("imagen/{id:int}")]
    public async Task<IActionResult> Imagen(int id, [FromQuery] string? e)
    {
        var schema = string.IsNullOrEmpty(e) ? Data.ContextoPeticion.SchemaRaiz : e;
        if (!Data.ContextoPeticion.EsSchemaValido(schema)) return NotFound();
        try
        {
            // Una imagen no cambia nunca (si se sustituye, es otra con otro número)
            if (await imagenes.ObtenerAsync(schema, id) is not { } img) return NotFound();
            Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return File(img.Contenido, img.Tipo);
        }
        catch (Npgsql.PostgresException) { return NotFound(); }
    }

    /// <summary>Actividad del taller, para refrescar el contador "en directo".</summary>
    [HttpGet("actividad")]
    public async Task<ActionResult<ApiResponse<EstadisticasWebDto>>> Actividad() =>
        Ok(ApiResponse<EstadisticasWebDto>.Ok(await repo.GetEstadisticasAsync(AgendaWeb.Ahora())));

    /// <summary>Horas libres de un día ("HH:mm").</summary>
    [HttpGet("citas/huecos")]
    public async Task<ActionResult<ApiResponse<List<string>>>> Huecos([FromQuery] DateTime fecha)
    {
        var agenda = AgendaWeb.Desde(await config.GetAllAsync());
        if (!agenda.Activa) return Ok(ApiResponse<List<string>>.Ok([]));
        var ocupadas = await repo.GetHorasOcupadasAsync(fecha.Date);
        var libres = agenda.Huecos(fecha.Date).Where(h => !ocupadas.Contains(h)).Select(AgendaWeb.Hora).ToList();
        return Ok(ApiResponse<List<string>>.Ok(libres));
    }

    [HttpPost("cita")]
    [EnableRateLimiting("web-publica")]
    public async Task<ActionResult<ApiResponse<string>>> PedirCita([FromBody] CitaWebDto dto)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse<string>.Fail(Errores()));
        // Un robot que rellena el campo oculto: se le contesta bien y no se guarda nada
        if (!string.IsNullOrEmpty(dto.Web)) return Ok(ApiResponse<string>.Ok("", "Cita solicitada."));

        dto.Nombre   = dto.Nombre.Trim();
        dto.Telefono = dto.Telefono.Trim();
        dto.Email    = Limpiar(dto.Email);
        dto.Notas    = Limpiar(dto.Notas);
        // Los servicios los puede cambiar la tienda (Personalizar página web): se guarda tal como ella los escribió
        var cfgCita  = await config.GetAllAsync();
        var valores  = AparienciaWeb.ValoresCita(AparienciaWeb.Desde(cfgCita));
        dto.Servicio = valores.FirstOrDefault(v => v.Equals((dto.Servicio ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";

        var errores = new List<string>();
        if (dto.Nombre.Length < 2)                    errores.Add("Escribe tu nombre.");
        if (!TelefonoValido(dto.Telefono))            errores.Add("El teléfono no es válido.");
        if (dto.Email != null && !EmailValido(dto.Email)) errores.Add("El email no es válido.");
        if (dto.Servicio == "")                       errores.Add("Servicio no válido.");
        if (!dto.Acepta)                              errores.Add("Tienes que aceptar que usemos tus datos para gestionar la cita.");
        if (!TimeSpan.TryParseExact(dto.Hora, @"hh\:mm", CultureInfo.InvariantCulture, out var hora))
                                                      errores.Add("Elige una hora.");
        if (errores.Count > 0) return BadRequest(ApiResponse<string>.Fail(errores));

        var agenda = AgendaWeb.Desde(cfgCita);
        if (!agenda.Activa)
            return BadRequest(ApiResponse<string>.Fail("Ahora mismo no se pueden pedir citas por la web. Llámanos o escríbenos."));
        var fechaHora = dto.Fecha.Date + hora;
        if (!agenda.EsHueco(fechaHora))
            return BadRequest(ApiResponse<string>.Fail("Esa hora no está disponible. Elige otra."));

        var numero = await repo.CrearCitaAsync(dto, fechaHora);
        if (numero == null)
            return Conflict(ApiResponse<string>.Fail("Alguien acaba de reservar esa hora. Elige otra."));

        await AvisarTiendaAsync($"Nueva cita web {numero}",
            $"<p><b>{Html(dto.Nombre)}</b> ha pedido cita para el <b>{fechaHora:dd/MM/yyyy HH:mm}</b> ({Html(dto.Servicio)}).</p>" +
            $"<p>Teléfono: {Html(dto.Telefono)}<br>Email: {Html(dto.Email ?? "—")}</p>" +
            (dto.Notas != null ? $"<p>{Html(dto.Notas)}</p>" : "") +
            "<p>Confírmala desde el apartado Citas de CellShop.</p>");

        return Ok(ApiResponse<string>.Ok(numero, "Cita solicitada."));
    }

    [HttpPost("mensaje")]
    [EnableRateLimiting("web-publica")]
    public async Task<ActionResult<ApiResponse>> EnviarMensaje([FromBody] MensajeWebDto dto)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse.Fail(Errores()));
        if (!string.IsNullOrEmpty(dto.Web)) return Ok(ApiResponse.Ok("Mensaje enviado."));

        dto.Nombre   = dto.Nombre.Trim();
        dto.Telefono = Limpiar(dto.Telefono);
        dto.Email    = Limpiar(dto.Email);
        dto.Mensaje  = dto.Mensaje.Trim();
        dto.Asunto   = (dto.Asunto ?? "").Trim().ToLowerInvariant();

        var errores = new List<string>();
        if (dto.Nombre.Length < 2)                          errores.Add("Escribe tu nombre.");
        if (dto.Telefono == null && dto.Email == null)      errores.Add("Déjanos un teléfono o un email para poder contestarte.");
        if (dto.Telefono != null && !TelefonoValido(dto.Telefono)) errores.Add("El teléfono no es válido.");
        if (dto.Email != null && !EmailValido(dto.Email))   errores.Add("El email no es válido.");
        if (dto.Mensaje.Length < 5)                         errores.Add("Escribe tu mensaje.");
        if (!Asuntos.Contains(dto.Asunto))                  errores.Add("Asunto no válido.");
        if (!dto.Acepta)                                    errores.Add("Tienes que aceptar que usemos tus datos para contestarte.");
        if (errores.Count > 0) return BadRequest(ApiResponse.Fail(errores));

        var id = await repo.CrearMensajeAsync(dto);
        await AvisarTiendaAsync($"Nuevo mensaje web de {dto.Nombre}",
            $"<p><b>{Html(dto.Nombre)}</b> ({Html(dto.Asunto)}) ha escrito desde la página web:</p>" +
            $"<blockquote>{Html(dto.Mensaje).Replace("\n", "<br>")}</blockquote>" +
            $"<p>Teléfono: {Html(dto.Telefono ?? "—")}<br>Email: {Html(dto.Email ?? "—")}</p>", id);
        return Ok(ApiResponse.Ok("Mensaje enviado."));
    }

    /// <summary>Aviso por email a la tienda, si tiene el correo configurado. Si falla, no molesta al cliente.</summary>
    private async Task AvisarTiendaAsync(string asunto, string cuerpo, int referencia = 0)
    {
        try
        {
            var destino = (await config.GetAllAsync()).GetValueOrDefault("empresa_email", "").Trim();
            if (!EmailValido(destino)) return;
            var error = await email.SendAsync(destino, asunto, cuerpo, "aviso_web", "web", referencia);
            if (error != null) log.LogInformation("[Web] Aviso a la tienda no enviado: {Error}", error);
        }
        catch (Exception ex) { log.LogWarning(ex, "[Web] Aviso a la tienda no enviado"); }
    }

    private List<string> Errores() =>
        ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Where(e => e.Length > 0).Distinct().ToList();

    private static string? Limpiar(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Html(string s) => WebUtility.HtmlEncode(s);

    public static bool EmailValido(string? s) =>
        !string.IsNullOrWhiteSpace(s) && Regex.IsMatch(s, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");

    public static bool TelefonoValido(string s) =>
        Regex.IsMatch(s, @"^\+?[\d\s().-]{6,20}$") && s.Count(char.IsDigit) is >= 6 and <= 15;
}

/// <summary>Mensajes y citas que llegan desde la página pública.</summary>
[ApiController]
[Route("api/mensajes-web")]
[Microsoft.AspNetCore.Authorization.Authorize]
public class MensajesWebController(IWebRepository repo) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<MensajeWebAdminDto>>>> GetAll() =>
        Ok(ApiResponse<IEnumerable<MensajeWebAdminDto>>.Ok(await repo.GetMensajesAsync()));

    /// <summary>Mensajes sin leer y citas web pendientes, para el aviso del menú.</summary>
    [HttpGet("avisos")]
    public async Task<ActionResult<ApiResponse<AvisosWebDto>>> Avisos() =>
        Ok(ApiResponse<AvisosWebDto>.Ok(await repo.GetAvisosAsync()));

    [HttpPatch("{id:int}/leido")]
    public async Task<ActionResult<ApiResponse>> MarcarLeido(int id, [FromBody] bool leido) =>
        await repo.MarcarLeidoAsync(id, leido)
            ? Ok(ApiResponse.Ok("Hecho."))
            : NotFound(ApiResponse.Fail("Mensaje no encontrado."));

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResponse>> Delete(int id) =>
        await repo.DeleteMensajeAsync(id)
            ? Ok(ApiResponse.Ok("Mensaje borrado."))
            : NotFound(ApiResponse.Fail("Mensaje no encontrado."));
}
