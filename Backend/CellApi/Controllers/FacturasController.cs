using static CellApi.Services.Textos;
using CellApi.DTOs;
using CellApi.Security;
using CellApi.Repositories;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CellApi.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class FacturasController : ControllerBase
{
    private readonly IFacturaService _service;
    private readonly IEmailService   _email;
    private readonly ILogger<FacturasController> _log;

    public FacturasController(IFacturaService service, IEmailService email, ILogger<FacturasController> log)
    {
        _service = service;
        _email   = email;
        _log     = log;
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<CrearFacturaResponseDto>>> Create([FromBody] CreateFacturaDto dto)
    {
        if (dto.ClienteId <= 0 && string.IsNullOrWhiteSpace(dto.ClienteNombre))
            return BadRequest(ApiResponse<CrearFacturaResponseDto>.Fail("Selecciona un cliente o escribe el nombre o razón social del nuevo."));
        if (dto.PorcentajeIva is < 0 or > 100)
            return BadRequest(ApiResponse<CrearFacturaResponseDto>.Fail("El porcentaje de IVA no es válido."));
        if (dto.Lineas.Count == 0)
            return BadRequest(ApiResponse<CrearFacturaResponseDto>.Fail("La factura debe tener al menos una línea."));
        if (dto.Lineas.Any(l => string.IsNullOrWhiteSpace(l.Descripcion)))
            return BadRequest(ApiResponse<CrearFacturaResponseDto>.Fail("Todas las líneas deben tener descripción."));
        if (dto.Lineas.Any(l => l.Cantidad <= 0 || l.PrecioUnitario <= 0))
            return BadRequest(ApiResponse<CrearFacturaResponseDto>.Fail("Cantidad y precio unitario deben ser mayores que 0."));

        // El número lleva el año actual: la fecha no puede ser de otro ejercicio ni futura
        if (dto.FechaEmision.Date > DateTime.Today || dto.FechaEmision.Year != DateTime.Today.Year)
            return BadRequest(ApiResponse<CrearFacturaResponseDto>.Fail(
                "La fecha de emisión debe ser del año en curso y no puede ser futura."));

        try
        {
            var result = await _service.CreateManualAsync(dto);
            return Ok(ApiResponse<CrearFacturaResponseDto>.Ok(result,
                $"Factura {result.NumeroFactura} creada correctamente."));
        }
        catch (KeyNotFoundException ex) { return NotFound(ApiResponse<CrearFacturaResponseDto>.Fail(ex.Message)); }
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<FacturaDto>>>> GetAll()
    {
        var data = await _service.GetAllAsync();
        return Ok(ApiResponse<IEnumerable<FacturaDto>>.Ok(data));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<FacturaDto>>> GetById(int id)
    {
        var data = await _service.GetByIdAsync(id);
        if (data == null) return NotFound(ApiResponse<FacturaDto>.Fail($"Factura {id} no encontrada."));
        return Ok(ApiResponse<FacturaDto>.Ok(data));
    }

    [AllowAnonymous]
    [HttpGet("{id:int}/pdf")]
    [EnlaceFirmado(EnlacesPublicos.Factura)]
    public async Task<IActionResult> DescargarPdf(int id, [FromQuery] string? formato = null)
    {
        try
        {
            var factura = await _service.GetByIdAsync(id);
            if (factura == null) return NotFound(ApiResponse.Fail($"Factura {id} no encontrada."));

            var fmtValido = formato is "a4" or "ticket_80mm" or "ticket_58mm" ? formato : null;
            var bytes  = await _service.DescargarPdfAsync(id, fmtValido);
            var nombre = $"Factura_{factura.NumeroFactura.Replace("/", "-")}.pdf";
            Response.Headers.Append("Content-Disposition", $"inline; filename=\"{nombre}\"");
            return File(bytes, "application/pdf");
        }
        catch (KeyNotFoundException ex) { return NotFound(ApiResponse.Fail(ex.Message)); }
        catch (Exception ex)
        {
            _log.LogError(ex, "Error generando el PDF de la factura {Id}", id);
            return StatusCode(500, "No se pudo generar el PDF.");
        }
    }

    /// <summary>Ticket ESC/POS para imprimir directamente en la ticketera.</summary>
    [HttpGet("{id:int}/escpos")]
    public async Task<IActionResult> Escpos(int id, [FromServices] EscPosService escpos, [FromServices] IReparacionRepository reparaciones)
    {
        try
        {
            var factura = await _service.GetConLineasAsync(id);
            var orden   = factura.ReparacionId is int rid ? (await reparaciones.GetByIdAsync(rid))?.NumeroOrden : null;
            return File(await escpos.FacturaAsync(factura, orden), "application/octet-stream");
        }
        catch (KeyNotFoundException ex) { return NotFound(ApiResponse.Fail(ex.Message)); }
    }

    [HttpPost("{id:int}/enviar-email")]
    public async Task<ActionResult<ApiResponse>> EnviarEmail(int id, [FromBody] EnviarPdfDto dto)
    {
        var factura = await _service.GetByIdAsync(id);
        if (factura == null) return NotFound(ApiResponse.Fail($"Factura {id} no encontrada."));
        if (factura.Anulada) return BadRequest(ApiResponse.Fail("No se puede enviar una factura anulada."));

        var dest = !string.IsNullOrWhiteSpace(dto.Destinatario)
            ? dto.Destinatario
            : factura.ClienteEmail;

        if (string.IsNullOrWhiteSpace(dest))
            return BadRequest(ApiResponse.Fail("El cliente no tiene email registrado."));

        byte[] pdfBytes;
        try { pdfBytes = await _service.DescargarPdfAsync(id); }
        catch { return BadRequest(ApiResponse.Fail("El PDF de esta factura no está disponible todavía.")); }

        var nombre = $"Factura_{factura.NumeroFactura.Replace("/", "-")}.pdf";
        // En el idioma de la empresa (lo fija el middleware de Program.cs)
        var asunto = F("Factura {0}", factura.NumeroFactura);
        var cuerpo = $@"
            <p>{F("Estimado/a {0},", factura.ClienteNombreCompleto)}</p>
            <p>{F("Adjunto encontrará la factura {0} de fecha {1}.", $"<strong>{factura.NumeroFactura}</strong>", factura.FechaEmision.ToString("dd/MM/yyyy"))}</p>
            <p><strong>{T("Total:")}</strong> {F("{0} € (IVA {1}% incluido)", factura.Total.ToString("F2"), factura.PorcentajeIva.ToString("0"))}</p>
            <p>{T("Quedo a su disposición para cualquier consulta.")}</p>";

        if (await _email.SendAsync(dest, asunto, cuerpo, "factura", "factura", id, pdfBytes, nombre) is { } error)
            return StatusCode(502, ApiResponse.Fail($"Email no enviado. {error}"));
        return Ok(ApiResponse.Ok($"Factura enviada a {dest}"));
    }

    [HttpPost("{id:int}/anular")]
    public async Task<ActionResult<ApiResponse>> Anular(int id, [FromBody] AnularFacturaDto dto)
    {
        try
        {
            await _service.AnularAsync(id, dto.MotivoAnulacion);
            return Ok(ApiResponse.Ok("Factura anulada correctamente."));
        }
        catch (InvalidOperationException ex) { return BadRequest(ApiResponse.Fail(ex.Message)); }
        catch (KeyNotFoundException ex) { return NotFound(ApiResponse.Fail(ex.Message)); }
    }
}
