using CellApi.Data;
using CellApi.DTOs;
using CellApi.Repositories;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CellApi.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ConfiguracionController : ControllerBase
{
    private readonly IConfiguracionRepository _repo;
    private readonly IWebHostEnvironment       _env;
    private readonly IPdfService               _pdf;
    private readonly IWebImagenRepository      _imagenes;

    public ConfiguracionController(IConfiguracionRepository repo, IWebHostEnvironment env, IPdfService pdf,
                                   IWebImagenRepository imagenes)
    {
        _repo     = repo;
        _env      = env;
        _pdf      = pdf;
        _imagenes = imagenes;
    }

    // Claves que se exponen (smtp_password NO se devuelve por seguridad)
    private static readonly string[] ClavesEmpresa =
    [
        "empresa_nombre", "empresa_cif", "empresa_direccion", "empresa_ciudad",
        "empresa_cp", "empresa_telefono", "empresa_email", "empresa_web",
        "factura_pie_texto", "iva_porcentaje",
        "smtp_host", "smtp_puerto", "smtp_ssl", "smtp_usuario",
        "smtp_from_name", "smtp_from_email",
        "wa_msg_entrada", "wa_msg_listo", "wa_msg_recordatorio",
        "whatsapp_activo", "twilio_account_sid", "twilio_whatsapp_from", "twilio_content_sid",
        "recordatorio_activo", "recordatorio_dias",
        "ticket_formato", "ticket_clausula_reparacion", "ticket_clausula_recogida", "ticket_mostrar_qr",
        "empresa_logo",
        "empresa_url_publica",
        "empresa_url_portal"
    ];

    [HttpGet("empresa")]
    public async Task<ActionResult<ApiResponse<EmpresaDto>>> GetEmpresa()
    {
        var cfg = await _repo.GetAllAsync();
        return Ok(ApiResponse<EmpresaDto>.Ok(MapToDto(cfg)));
    }

    [HttpPut("empresa")]
    [Authorize(Roles = "admin")]
    public async Task<ActionResult<ApiResponse<EmpresaDto>>> UpdateEmpresa([FromBody] UpdateEmpresaDto dto)
    {
        // Textos sin espacios sobrantes; los vacíos se guardan como ""
        static string? L(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        dto.Nombre        = (dto.Nombre ?? "").Trim();
        dto.Cif           = L(dto.Cif)?.ToUpperInvariant().Replace(" ", "").Replace("-", "");
        dto.Email         = L(dto.Email);
        dto.Idioma        = L(dto.Idioma)?.ToLowerInvariant() ?? Textos.PorDefecto;
        dto.Pais          = L(dto.Pais)?.ToUpperInvariant();
        dto.SmtpUsuario   = L(dto.SmtpUsuario);
        dto.SmtpFromName  = L(dto.SmtpFromName);
        dto.SmtpFromEmail = L(dto.SmtpFromEmail);
        // "doctormovil.es" → "https://doctormovil.es"
        static string? Url(string? s) => L(s) is { } u ? (u.Contains("://") ? u : "https://" + u).TrimEnd('/') : null;
        dto.UrlPublica    = Url(dto.UrlPublica);
        dto.UrlPortal     = Url(dto.UrlPortal);

        var errores = new List<string>();
        if (dto.Nombre.Length == 0)                         errores.Add("El nombre de la empresa es obligatorio.");
        if (dto.IvaPorcentaje is < 0 or > 100)              errores.Add("El IVA debe estar entre 0 y 100.");
        if (dto.SmtpPuerto is < 1 or > 65535)               errores.Add("El puerto SMTP no es válido (normalmente 587 o 465).");
        if (dto.RecordatorioDias is < 1 or > 365)           errores.Add("Los días del recordatorio deben estar entre 1 y 365.");
        if (!Textos.Disponibles.Contains(dto.Idioma ?? ""))    errores.Add("Idioma no disponible.");
        if (dto.Pais != null && !System.Text.RegularExpressions.Regex.IsMatch(dto.Pais, "^[A-Z]{2}$"))
                                                            errores.Add("País no válido.");
        dto.Horario     = L(dto.Horario);
        dto.CitaFranjas = L(dto.CitaFranjas) ?? AgendaWeb.FranjasPorDefecto;
        dto.CitaDias    = L(dto.CitaDias)    ?? AgendaWeb.DiasPorDefecto;
        if (!AgendaWeb.TryLeerFranjas(dto.CitaFranjas, out var franjas))
            errores.Add("El horario de citas no es válido (por ejemplo 10:00-14:00, 17:00-20:30).");
        else dto.CitaFranjas = string.Join(",", franjas.Select(f => $@"{f.Desde:hh\:mm}-{f.Hasta:hh\:mm}"));
        dto.CitaFranjasSabado = L(dto.CitaFranjasSabado);
        if (dto.CitaFranjasSabado != null)
        {
            if (!AgendaWeb.TryLeerFranjas(dto.CitaFranjasSabado, out var franjasSab))
                errores.Add("El horario del sábado no es válido (por ejemplo 10:00-14:00).");
            else dto.CitaFranjasSabado = AgendaWeb.Texto(franjasSab);
        }
        dto.CitaFranjasVerano = L(dto.CitaFranjasVerano);
        if (dto.CitaFranjasVerano != null)
        {
            if (!AgendaWeb.TryLeerFranjas(dto.CitaFranjasVerano, out var franjasVer))
                errores.Add("El horario de verano no es válido (por ejemplo 10:00-14:00, 17:00-21:30).");
            else dto.CitaFranjasVerano = AgendaWeb.Texto(franjasVer);
        }
        if (!AgendaWeb.TryLeerDias(dto.CitaDias, out var dias)) errores.Add("Elige al menos un día para las citas.");
        else dto.CitaDias = string.Join(",", dias);
        if (!AgendaWeb.MinutosValidos(dto.CitaMinutos))     errores.Add("La duración de cada cita debe estar entre 10 y 240 minutos.");
        if (dto.Horario?.Length > 300)                      errores.Add("El horario es demasiado largo (máximo 300 caracteres).");
        if (dto.TicketFormato is not ("a4" or "ticket_80mm" or "ticket_58mm"))
                                                            errores.Add("Formato de impresión no válido.");
        // El usuario SMTP no se valida: algunos servidores usan un nombre que no es un email
        foreach (var (campo, valor) in new[] { ("de empresa", dto.Email), ("remitente", dto.SmtpFromEmail) })
            if (valor != null && !System.Text.RegularExpressions.Regex.IsMatch(valor, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
                errores.Add($"El email {campo} no es válido.");
        foreach (var (campo, valor) in new[] { ("portal cliente", dto.UrlPortal), ("backend", dto.UrlPublica) })
            if (valor != null && !(Uri.TryCreate(valor, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")))
                errores.Add($"La URL {campo} no es válida (por ejemplo https://doctormovil.es).");
        if (errores.Count > 0) return BadRequest(ApiResponse<EmpresaDto>.Fail(errores));

        var valores = new Dictionary<string, string>
        {
            ["empresa_nombre"]    = dto.Nombre,
            ["empresa_cif"]       = dto.Cif         ?? "",
            ["empresa_direccion"] = dto.Direccion    ?? "",
            ["empresa_ciudad"]    = dto.Ciudad       ?? "",
            ["empresa_cp"]        = dto.CodigoPostal ?? "",
            ["empresa_telefono"]  = dto.Telefono     ?? "",
            ["empresa_email"]     = dto.Email        ?? "",
            ["empresa_web"]       = dto.Web          ?? "",
            ["factura_pie_texto"] = dto.PieFactura   ?? "",
            ["iva_porcentaje"]    = dto.IvaPorcentaje.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["smtp_host"]         = dto.SmtpHost?.Trim() ?? "",
            ["smtp_puerto"]       = dto.SmtpPuerto.ToString(),
            ["smtp_ssl"]          = dto.SmtpSsl.ToString().ToLower(),
            ["smtp_usuario"]      = dto.SmtpUsuario  ?? "",
            ["smtp_from_name"]    = dto.SmtpFromName  ?? dto.Nombre,
            ["smtp_from_email"]   = dto.SmtpFromEmail ?? dto.SmtpUsuario ?? "",
            ["wa_msg_entrada"]             = dto.WaMsgEntrada        ?? "",
            ["wa_msg_listo"]              = dto.WaMsgListo           ?? "",
            ["wa_msg_recordatorio"]       = dto.WaMsgRecordatorio    ?? "",
            ["whatsapp_activo"]           = dto.WhatsappActivo.ToString().ToLower(),
            ["twilio_account_sid"]        = dto.TwilioAccountSid     ?? "",
            ["twilio_whatsapp_from"]      = dto.TwilioWhatsappFrom   ?? "",
            ["twilio_content_sid"]        = dto.TwilioContentSid     ?? "",
            ["recordatorio_activo"]       = dto.RecordatorioActivo.ToString().ToLower(),
            ["recordatorio_dias"]         = dto.RecordatorioDias.ToString(),
            ["ticket_formato"]            = dto.TicketFormato        ?? "a4",
            ["ticket_clausula_reparacion"]= dto.ClausulaReparacion   ?? "",
            ["ticket_clausula_recogida"]  = dto.ClausulaRecogida     ?? "",
            ["ticket_mostrar_qr"]         = dto.TicketMostrarQr.ToString().ToLower(),
            ["empresa_url_publica"]       = dto.UrlPublica       ?? "",
            ["empresa_url_portal"]        = dto.UrlPortal        ?? "",
            ["idioma"]                    = dto.Idioma!,
            ["empresa_pais"]              = dto.Pais             ?? "",
            ["web_horario"]               = dto.Horario          ?? "",
            ["cita_franjas"]              = dto.CitaFranjas!,
            ["cita_dias"]                 = dto.CitaDias!,
            ["cita_franjas_sabado"]       = dto.CitaFranjasSabado ?? "",
            ["cita_franjas_verano"]       = dto.CitaFranjasVerano ?? "",
            ["cita_minutos"]              = dto.CitaMinutos.ToString(),
            ["citas_web"]                 = dto.CitasWeb.ToString().ToLower(),
        };

        // Al cambiar de idioma, los textos de ejemplo que nadie ha tocado pasan al idioma nuevo
        var anterior       = await _repo.GetAllAsync();
        var idiomaAnterior = Textos.Normalizar(anterior.GetValueOrDefault("idioma"));
        if (idiomaAnterior != dto.Idioma)
        {
            static string Igualar(string s) => s.Replace("\r\n", "\n").Trim();
            var viejos = Textos.TextosDeEjemplo(idiomaAnterior, anterior.GetValueOrDefault("empresa_nombre", dto.Nombre));
            var nuevos = Textos.TextosDeEjemplo(dto.Idioma, dto.Nombre);
            foreach (var (clave, viejo) in viejos)
                if (valores.TryGetValue(clave, out var actual) && Igualar(actual) == Igualar(viejo))
                    valores[clave] = nuevos[clave];
        }

        if (!string.IsNullOrWhiteSpace(dto.SmtpPassword))
            valores["smtp_password"] = dto.SmtpPassword;
        if (!string.IsNullOrWhiteSpace(dto.TwilioAuthToken))
            valores["twilio_auth_token"] = dto.TwilioAuthToken;

        await _repo.SetMultipleAsync(valores);
        Textos.OlvidarIdiomaDeEmpresa(HttpContext.RequestServices);
        var cfg = await _repo.GetAllAsync();
        return Ok(ApiResponse<EmpresaDto>.Ok(MapToDto(cfg), "Configuración guardada correctamente."));
    }

    // ── Fotos de portada de la página web ──────────────────────────
    [HttpPost("portada")]
    [Authorize(Roles = "admin")]
    [RequestSizeLimit(64 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<List<string>>>> SubirPortada([FromForm] IFormFileCollection archivos)
    {
        if (archivos == null || archivos.Count == 0)
            return BadRequest(ApiResponse<List<string>>.Fail("No se recibió ningún archivo."));

        var cfg    = await _repo.GetAllAsync();
        var rutas  = PortadaWeb.Leer(cfg);
        var libres = PortadaWeb.Maximo - rutas.Count;
        if (libres <= 0)
            return BadRequest(ApiResponse<List<string>>.Fail("Ya tienes 6 fotos de portada. Quita alguna para subir otra."));

        // Se guardan en la base de datos (en Railway los archivos subidos se pierden al desplegar)
        int rechazadas = 0;
        foreach (var archivo in archivos)
        {
            if (libres == 0) { rechazadas++; continue; }
            if (archivo.Length == 0 || archivo.Length > PortadaWeb.MaxBytes) { rechazadas++; continue; }

            using var ms = new MemoryStream();
            await using (var lectura = archivo.OpenReadStream()) await lectura.CopyToAsync(ms);
            if (ImagenWeb.Preparar(ms.ToArray()) is not { } img) { rechazadas++; continue; }
            var id = await _imagenes.GuardarAsync(img.Datos, img.Tipo);
            rutas.Add(AparienciaWeb.UrlImagen(id).TrimStart('/'));
            libres--;
        }

        if (rechazadas == archivos.Count)
            return BadRequest(ApiResponse<List<string>>.Fail("Ninguna foto se pudo subir. Usa imágenes JPG, PNG o WebP de hasta 10 MB."));

        await _repo.SetMultipleAsync(new Dictionary<string, string> { [PortadaWeb.Clave] = PortadaWeb.Guardar(rutas) });
        var mensaje = rechazadas == 0
            ? "Fotos subidas."
            : $"Se subieron {archivos.Count - rechazadas} fotos; {rechazadas} no (máximo 6 fotos, JPG, PNG o WebP de hasta 10 MB).";
        return Ok(ApiResponse<List<string>>.Ok(rutas.Select(PortadaWeb.Url).ToList(), mensaje));
    }

    /// <summary>Guarda el orden de las fotos de portada; las que no vengan en la lista se borran.</summary>
    [HttpPut("portada")]
    [Authorize(Roles = "admin")]
    public async Task<ActionResult<ApiResponse<List<string>>>> OrdenarPortada([FromBody] List<string> urls)
    {
        var cfg    = await _repo.GetAllAsync();
        var rutas  = PortadaWeb.Leer(cfg);
        var nuevas = new List<string>();
        foreach (var url in urls ?? [])
        {
            var rel = url.TrimStart('/');
            if (!rutas.Contains(rel))
                return BadRequest(ApiResponse<List<string>>.Fail("Esa foto no es de la portada."));
            if (!nuevas.Contains(rel)) nuevas.Add(rel);
        }

        var webRoot = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        foreach (var quitada in rutas.Except(nuevas))
        {
            if (AparienciaWeb.IdImagen(quitada) is { } idImagen) { await _imagenes.BorrarAsync(idImagen); continue; }
            var fisica = Path.Combine(webRoot, quitada.Replace('/', Path.DirectorySeparatorChar));
            if (System.IO.File.Exists(fisica)) System.IO.File.Delete(fisica);
        }

        await _repo.SetMultipleAsync(new Dictionary<string, string> { [PortadaWeb.Clave] = PortadaWeb.Guardar(nuevas) });
        return Ok(ApiResponse<List<string>>.Ok(nuevas.Select(PortadaWeb.Url).ToList(), "Hecho."));
    }

    // ── Aspecto de la página web (textos, aviso, colores, ofertas) ──
    [HttpGet("pagina-web")]
    public async Task<ActionResult<ApiResponse<AparienciaWebDto>>> GetPaginaWeb() =>
        Ok(ApiResponse<AparienciaWebDto>.Ok(AparienciaWeb.Desde(await _repo.GetAllAsync())));

    [HttpPut("pagina-web")]
    [Authorize(Roles = "admin")]
    public async Task<ActionResult<ApiResponse<AparienciaWebDto>>> GuardarPaginaWeb([FromBody] AparienciaWebDto dto)
    {
        if (dto == null) return BadRequest(ApiResponse<AparienciaWebDto>.Fail("Faltan los datos."));
        var errores = AparienciaWeb.Normalizar(dto);
        if (errores.Count > 0) return BadRequest(ApiResponse<AparienciaWebDto>.Fail(errores));

        await _repo.SetMultipleAsync(AparienciaWeb.AConfig(dto));
        var cfg = await _repo.GetAllAsync();
        await _imagenes.BorrarNoUsadasAsync(AparienciaWeb.ImagenesUsadas(cfg));
        return Ok(ApiResponse<AparienciaWebDto>.Ok(AparienciaWeb.Desde(cfg), "Página web guardada."));
    }

    /// <summary>Sube una foto para una oferta. Devuelve su URL; se queda en la oferta al guardar.</summary>
    [HttpPost("pagina-web/imagen")]
    [Authorize(Roles = "admin")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<string>>> SubirImagenWeb([FromForm] IFormFile archivo)
    {
        if (archivo == null || archivo.Length == 0)
            return BadRequest(ApiResponse<string>.Fail("No se recibió ningún archivo."));
        if (archivo.Length > ImagenWeb.MaxBytes)
            return BadRequest(ApiResponse<string>.Fail("La foto supera los 10 MB."));

        using var ms = new MemoryStream();
        await using (var lectura = archivo.OpenReadStream()) await lectura.CopyToAsync(ms);
        if (ImagenWeb.Preparar(ms.ToArray()) is not { } img)
            return BadRequest(ApiResponse<string>.Fail("Usa una imagen JPG, PNG o WebP."));
        var id = await _imagenes.GuardarAsync(img.Datos, img.Tipo);
        return Ok(ApiResponse<string>.Ok(AparienciaWeb.UrlImagen(id), "Foto subida."));
    }

    // ── Logo ────────────────────────────────────────────────────────
    [HttpPost("logo")]
    [Authorize(Roles = "admin")]
    [RequestSizeLimit(5_242_880)] // 5 MB máximo
    public async Task<ActionResult<ApiResponse<string>>> SubirLogo([FromForm] IFormFile archivo)
    {
        if (archivo == null || archivo.Length == 0)
            return BadRequest(ApiResponse<string>.Fail("No se recibió ningún archivo."));

        var ext = Path.GetExtension(archivo.FileName).ToLowerInvariant();
        var permitidas = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
        if (!permitidas.Contains(ext))
            return BadRequest(ApiResponse<string>.Fail("Formato no permitido. Use JPG, PNG o WebP."));

        // Siempre se sobreescribe con el mismo nombre para simplificar caché
        var webRoot = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        // Cada empresa en su carpeta, para que una no borre el logo de otra
        var carpeta = ContextoPeticion.Schema == ContextoPeticion.SchemaRaiz ? "logos" : $"logos/{ContextoPeticion.Schema}";
        var logoDir = Path.Combine(webRoot, carpeta);
        Directory.CreateDirectory(logoDir);

        // Borra logos anteriores de cualquier extensión
        foreach (var old in Directory.GetFiles(logoDir, "logo.*"))
            System.IO.File.Delete(old);

        var fileName   = $"logo{ext}";
        var rutaFisica = Path.Combine(logoDir, fileName);
        await using var stream = System.IO.File.Create(rutaFisica);
        await archivo.CopyToAsync(stream);

        var rutaRelativa = $"{carpeta}/{fileName}";
        await _repo.SetMultipleAsync(new Dictionary<string, string>
        {
            ["empresa_logo"] = rutaRelativa
        });

        return Ok(ApiResponse<string>.Ok($"/{rutaRelativa}", "Logo subido correctamente."));
    }

    [HttpDelete("logo")]
    [Authorize(Roles = "admin")]
    public async Task<ActionResult<ApiResponse>> EliminarLogo()
    {
        var cfg      = await _repo.GetAllAsync();
        var logoPath = cfg.GetValueOrDefault("empresa_logo", "");
        if (!string.IsNullOrEmpty(logoPath))
        {
            var webRoot   = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            var rutaFisica = Path.Combine(webRoot, logoPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (System.IO.File.Exists(rutaFisica))
                System.IO.File.Delete(rutaFisica);
        }

        await _repo.SetMultipleAsync(new Dictionary<string, string> { ["empresa_logo"] = "" });
        return Ok(ApiResponse.Ok("Logo eliminado correctamente."));
    }

    // ── Info pública de la empresa (sin datos sensibles) ─────────────
    [AllowAnonymous]
    [HttpGet("empresa-publica")]
    public async Task<IActionResult> EmpresaPublica()
    {
        var cfg = await _repo.GetAllAsync();
        return Ok(ApiResponse<object>.Ok(new
        {
            nombre   = cfg.GetValueOrDefault("empresa_nombre",   ""),
            telefono = cfg.GetValueOrDefault("empresa_telefono", ""),
            email    = cfg.GetValueOrDefault("empresa_email",    ""),
            web      = cfg.GetValueOrDefault("empresa_web",      ""),
            ciudad   = cfg.GetValueOrDefault("empresa_ciudad",   ""),
            logoUrl  = cfg.GetValueOrDefault("empresa_logo",     ""),
            idioma   = Textos.Normalizar(cfg.GetValueOrDefault("idioma"))
        }));
    }

    // ── QR de contacto WhatsApp ─────────────────────────────────────
    [AllowAnonymous]
    [HttpGet("qr-contacto")]
    public async Task<IActionResult> QrContacto()
    {
        var cfg = await _repo.GetAllAsync();
        var tel = cfg.GetValueOrDefault("empresa_telefono", "").Trim();
        if (string.IsNullOrEmpty(tel))
            return NotFound("No hay teléfono configurado.");

        // Construir URL WhatsApp (solo dígitos, sin espacios ni guiones)
        var telLimpio = new string(tel.Where(c => char.IsDigit(c) || c == '+').ToArray())
                            .TrimStart('+');
        if (telLimpio.Length < 7)
            return BadRequest("Número de teléfono demasiado corto.");

        var contenido = $"https://wa.me/{telLimpio}";
        var png = _pdf.GenerarQrPng(contenido, 400);

        Response.Headers.Append("Cache-Control", "public, max-age=300");
        return File(png, "image/png");
    }

    // ── Helper ──────────────────────────────────────────────────────
    private static EmpresaDto MapToDto(Dictionary<string, string> cfg)
    {
        var logoRel = cfg.GetValueOrDefault("empresa_logo", "");
        var agenda  = AgendaWeb.Desde(cfg);
        return new EmpresaDto
        {
            Nombre           = cfg.GetValueOrDefault("empresa_nombre",    "CellShop"),
            Idioma           = Textos.Normalizar(cfg.GetValueOrDefault("idioma")),
            Pais             = cfg.GetValueOrDefault("empresa_pais", ""),
            Cif              = cfg.GetValueOrDefault("empresa_cif",       ""),
            Direccion        = cfg.GetValueOrDefault("empresa_direccion", ""),
            Ciudad           = cfg.GetValueOrDefault("empresa_ciudad",    ""),
            CodigoPostal     = cfg.GetValueOrDefault("empresa_cp",        ""),
            Telefono         = cfg.GetValueOrDefault("empresa_telefono",  ""),
            Email            = cfg.GetValueOrDefault("empresa_email",     ""),
            Web              = cfg.GetValueOrDefault("empresa_web",       ""),
            PieFactura       = cfg.GetValueOrDefault("factura_pie_texto", ""),
            IvaPorcentaje    = ConfiguracionExtensions.LeerIva(cfg.GetValueOrDefault("iva_porcentaje")),
            SmtpHost         = cfg.GetValueOrDefault("smtp_host",         "smtp.gmail.com"),
            SmtpPuerto       = int.TryParse(cfg.GetValueOrDefault("smtp_puerto","587"), out var pt) ? pt : 587,
            SmtpSsl          = cfg.GetValueOrDefault("smtp_ssl","true").Equals("true", StringComparison.OrdinalIgnoreCase),
            SmtpUsuario      = cfg.GetValueOrDefault("smtp_usuario",      ""),
            SmtpFromName     = cfg.GetValueOrDefault("smtp_from_name",    "CellShop"),
            SmtpFromEmail    = cfg.GetValueOrDefault("smtp_from_email",   ""),
            TieneSmtpPassword= cfg.ContainsKey("smtp_password") && !string.IsNullOrWhiteSpace(cfg["smtp_password"]),
            WaMsgEntrada      = cfg.GetValueOrDefault("wa_msg_entrada",      "¡Hola {nombre}! Hemos recibido tu {dispositivo} en {tienda}. Orden #{orden}. Te avisaremos cuando esté listo. 🔧"),
            WaMsgListo        = cfg.GetValueOrDefault("wa_msg_listo",        "¡Hola {nombre}! ✅ Tu {dispositivo} ya está listo. Pasa a recogerlo cuando quieras. Orden #{orden} · Total: {total}€"),
            WaMsgRecordatorio = cfg.GetValueOrDefault("wa_msg_recordatorio", "Hola {nombre}, te recordamos que tienes el {dispositivo} (Orden #{orden}) pendiente de recoger en {tienda}. 📱"),
            WhatsappActivo       = cfg.GetValueOrDefault("whatsapp_activo","false").Equals("true", StringComparison.OrdinalIgnoreCase),
            TwilioAccountSid    = cfg.GetValueOrDefault("twilio_account_sid",   ""),
            TieneTwilioAuthToken= cfg.ContainsKey("twilio_auth_token") && !string.IsNullOrWhiteSpace(cfg["twilio_auth_token"]),
            TwilioWhatsappFrom  = cfg.GetValueOrDefault("twilio_whatsapp_from", ""),
            TwilioContentSid    = cfg.GetValueOrDefault("twilio_content_sid",   ""),
            RecordatorioActivo  = cfg.GetValueOrDefault("recordatorio_activo","false").Equals("true", StringComparison.OrdinalIgnoreCase),
            RecordatorioDias    = int.TryParse(cfg.GetValueOrDefault("recordatorio_dias","3"), out var rd) ? rd : 3,
            TicketFormato      = cfg.GetValueOrDefault("ticket_formato",               "a4"),
            ClausulaReparacion = cfg.GetValueOrDefault("ticket_clausula_reparacion",   ""),
            ClausulaRecogida   = cfg.GetValueOrDefault("ticket_clausula_recogida",     ""),
            TicketMostrarQr    = cfg.GetValueOrDefault("ticket_mostrar_qr","true").Equals("true", StringComparison.OrdinalIgnoreCase),
            LogoUrl            = string.IsNullOrEmpty(logoRel) ? null : $"/{logoRel}",
            UrlPublica         = cfg.GetValueOrDefault("empresa_url_publica", ""),
            UrlPortal          = cfg.GetValueOrDefault("empresa_url_portal",  ""),
            Horario            = agenda.Horario,
            CitaFranjas        = string.Join(",", agenda.Franjas.Select(f => $@"{f.Desde:hh\:mm}-{f.Hasta:hh\:mm}")),
            CitaDias           = string.Join(",", agenda.Dias),
            CitaFranjasSabado  = AgendaWeb.Texto(agenda.FranjasSabado),
            CitaFranjasVerano  = AgendaWeb.Texto(agenda.FranjasVerano),
            CitaMinutos        = agenda.Minutos,
            CitasWeb           = agenda.Activa,
            Portada            = PortadaWeb.Leer(cfg).Select(PortadaWeb.Url).ToList(),
        };
    }
}

// ── DTOs ─────────────────────────────────────────────────────────────────────
public class EmpresaDto
{
    public List<string> Portada   { get; set; } = [];
    public string  Nombre         { get; set; } = string.Empty;
    public string? Cif            { get; set; }
    public string? Direccion      { get; set; }
    public string? Ciudad         { get; set; }
    public string? CodigoPostal   { get; set; }
    public string? Telefono       { get; set; }
    public string? Email          { get; set; }
    public string? Web            { get; set; }
    public string? PieFactura     { get; set; }
    public decimal IvaPorcentaje  { get; set; } = 21;
    public string? SmtpHost       { get; set; }
    public int     SmtpPuerto     { get; set; } = 587;
    public bool    SmtpSsl        { get; set; } = true;
    public string? SmtpUsuario    { get; set; }
    public string? SmtpFromName   { get; set; }
    public string? SmtpFromEmail  { get; set; }
    public bool    TieneSmtpPassword { get; set; }
    public string? WaMsgEntrada      { get; set; }
    public string? WaMsgListo        { get; set; }
    public string? WaMsgRecordatorio { get; set; }
    public bool    WhatsappActivo       { get; set; }
    public string? TwilioAccountSid     { get; set; }
    public bool    TieneTwilioAuthToken { get; set; }
    public string? TwilioWhatsappFrom   { get; set; }
    public string? TwilioContentSid     { get; set; }
    public bool    RecordatorioActivo   { get; set; }
    public int     RecordatorioDias    { get; set; } = 3;
    public string  TicketFormato      { get; set; } = "a4";
    public string? ClausulaReparacion { get; set; }
    public string? ClausulaRecogida   { get; set; }
    public bool    TicketMostrarQr    { get; set; } = true;
    public string? LogoUrl            { get; set; }
    public string? UrlPublica         { get; set; }
    public string? UrlPortal          { get; set; }
    /// <summary>Idioma de los documentos y del portal del cliente, y el inicial de los usuarios.</summary>
    public string? Idioma             { get; set; } = "es";
    /// <summary>Código ISO del país (ES, FR, MA…).</summary>
    public string? Pais               { get; set; }

    // Página pública y citas por la web
    public string? Horario            { get; set; }
    public string? CitaFranjas        { get; set; } = AgendaWeb.FranjasPorDefecto;
    public string? CitaDias           { get; set; } = AgendaWeb.DiasPorDefecto;
    public string? CitaFranjasSabado  { get; set; }
    public string? CitaFranjasVerano  { get; set; }
    public int     CitaMinutos        { get; set; } = AgendaWeb.MinutosPorDefecto;
    public bool    CitasWeb           { get; set; } = true;
}

public class UpdateEmpresaDto
{
    public string  Nombre         { get; set; } = string.Empty;
    public string? Cif            { get; set; }
    public string? Direccion      { get; set; }
    public string? Ciudad         { get; set; }
    public string? CodigoPostal   { get; set; }
    public string? Telefono       { get; set; }
    public string? Email          { get; set; }
    public string? Web            { get; set; }
    public string? PieFactura     { get; set; }
    public decimal IvaPorcentaje  { get; set; } = 21;
    public string? SmtpHost       { get; set; }
    public int     SmtpPuerto     { get; set; } = 587;
    public bool    SmtpSsl        { get; set; } = true;
    public string? SmtpUsuario    { get; set; }
    public string? SmtpPassword   { get; set; }
    public string? SmtpFromName   { get; set; }
    public string? SmtpFromEmail  { get; set; }
    public string? WaMsgEntrada      { get; set; }
    public string? WaMsgListo        { get; set; }
    public string? WaMsgRecordatorio { get; set; }
    public bool    WhatsappActivo       { get; set; }
    public string? TwilioAccountSid    { get; set; }
    public string? TwilioAuthToken     { get; set; }
    public string? TwilioWhatsappFrom  { get; set; }
    public string? TwilioContentSid    { get; set; }
    public bool    RecordatorioActivo  { get; set; }
    public int     RecordatorioDias    { get; set; } = 3;
    public string  TicketFormato      { get; set; } = "a4";
    public string? ClausulaReparacion { get; set; }
    public string? ClausulaRecogida   { get; set; }
    public bool    TicketMostrarQr    { get; set; } = true;
    public string? UrlPublica         { get; set; }
    public string? UrlPortal          { get; set; }
    /// <summary>Idioma de los documentos y del portal del cliente, y el inicial de los usuarios.</summary>
    public string? Idioma             { get; set; } = "es";
    /// <summary>Código ISO del país (ES, FR, MA…).</summary>
    public string? Pais               { get; set; }

    // Página pública y citas por la web
    public string? Horario            { get; set; }
    public string? CitaFranjas        { get; set; } = AgendaWeb.FranjasPorDefecto;
    public string? CitaDias           { get; set; } = AgendaWeb.DiasPorDefecto;
    public string? CitaFranjasSabado  { get; set; }
    public string? CitaFranjasVerano  { get; set; }
    public int     CitaMinutos        { get; set; } = AgendaWeb.MinutosPorDefecto;
    public bool    CitasWeb           { get; set; } = true;
}
