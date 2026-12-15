using System.Security.Cryptography;
using CellApi.Data;
using CellApi.DTOs;
using CellApi.Repositories;
using CellApi.Verifactu;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static CellApi.Verifactu.VerifactuRepository;

namespace CellApi.Controllers;

[Authorize(Roles = "admin")]
[ApiController]
[Route("api/[controller]")]
public class VerifactuController : ControllerBase
{
    private readonly IConfiguracionRepository _config;
    private readonly VerifactuRepository      _repo;
    private readonly VerifactuEnvio           _envio;

    public VerifactuController(IConfiguracionRepository config, VerifactuRepository repo, VerifactuEnvio envio)
    {
        _config = config;
        _repo   = repo;
        _envio  = envio;
    }

    [HttpGet("estado")]
    public async Task<ActionResult<ApiResponse<VerifactuEstadoDto>>> GetEstado()
    {
        var cfg    = await _config.GetAllAsync();
        var cuenta = await _repo.ContarPorEstadoAsync();
        var ultimoError = (await _repo.GetUltimosAsync(1, "pendiente")).FirstOrDefault()?.DescripcionError;

        return Ok(ApiResponse<VerifactuEstadoDto>.Ok(new VerifactuEstadoDto
        {
            Activo           = EstaActivo(cfg),
            Entorno          = EsProduccion(cfg) ? "produccion" : "pruebas",
            Nif              = cfg.GetValueOrDefault("empresa_cif", ""),
            NifValido        = VerifactuFormato.NifValido(cfg.GetValueOrDefault("empresa_cif", "")),
            TieneCertificado = !string.IsNullOrWhiteSpace(cfg.GetValueOrDefault(Claves.Certificado, "")),
            CertificadoInfo  = cfg.GetValueOrDefault(Claves.CertInfo, ""),
            Pendientes       = cuenta.GetValueOrDefault("pendiente"),
            Correctos        = cuenta.GetValueOrDefault("correcto"),
            AceptadosErrores = cuenta.GetValueOrDefault("aceptado_errores"),
            Incorrectos      = cuenta.GetValueOrDefault("incorrecto"),
            UltimoErrorEnvio = ultimoError,
            SiguienteEnvio   = VerifactuEnvio.SiguienteEnvio(ContextoPeticion.Schema),
        }));
    }

    [HttpPut("config")]
    public async Task<ActionResult<ApiResponse>> GuardarConfig([FromBody] VerifactuConfigDto dto)
    {
        if (dto.Entorno is not ("pruebas" or "produccion"))
            return BadRequest(ApiResponse.Fail("Entorno no válido."));

        var cfg = await _config.GetAllAsync();
        if (dto.Activo && !VerifactuFormato.NifValido(cfg.GetValueOrDefault("empresa_cif", "")))
            return BadRequest(ApiResponse.Fail(
                "Antes de activar VeriFactu pon un NIF/CIF válido en los datos de la empresa."));

        await _config.SetMultipleAsync(new Dictionary<string, string>
        {
            [Claves.Activo]  = dto.Activo ? "true" : "false",
            [Claves.Entorno] = dto.Entorno,
        });
        return Ok(ApiResponse.Ok(dto.Activo
            ? "VeriFactu activado: las facturas nuevas se registrarán y enviarán a la AEAT."
            : "VeriFactu desactivado."));
    }

    [HttpPost("certificado")]
    [RequestSizeLimit(1_048_576)]
    public async Task<ActionResult<ApiResponse<string>>> SubirCertificado([FromForm] IFormFile archivo, [FromForm] string? password)
    {
        if (archivo == null || archivo.Length == 0)
            return BadRequest(ApiResponse<string>.Fail("No se recibió ningún archivo."));

        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms);
        var bytes = ms.ToArray();

        string info;
        try
        {
            using var cert = VerifactuEnvio.CargarCertificado(bytes, password ?? "");
            if (!cert.HasPrivateKey)
                return BadRequest(ApiResponse<string>.Fail("El archivo no contiene la clave privada. Exporta el certificado como .pfx/.p12 con clave privada."));
            if (cert.NotAfter < DateTime.Now)
                return BadRequest(ApiResponse<string>.Fail($"El certificado caducó el {cert.NotAfter:dd/MM/yyyy}."));
            info = $"{cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false)} · caduca el {cert.NotAfter:dd/MM/yyyy}";
        }
        catch (CryptographicException)
        {
            return BadRequest(ApiResponse<string>.Fail("No se pudo abrir el certificado: comprueba el archivo y la contraseña."));
        }

        await _config.SetMultipleAsync(new Dictionary<string, string>
        {
            [Claves.Certificado]  = Convert.ToBase64String(bytes),
            [Claves.CertPassword] = password ?? "",
            [Claves.CertInfo]     = info,
        });
        return Ok(ApiResponse<string>.Ok(info, "Certificado guardado."));
    }

    [HttpDelete("certificado")]
    public async Task<ActionResult<ApiResponse>> EliminarCertificado()
    {
        await _config.SetMultipleAsync(new Dictionary<string, string>
        {
            [Claves.Certificado]  = "",
            [Claves.CertPassword] = "",
            [Claves.CertInfo]     = "",
        });
        return Ok(ApiResponse.Ok("Certificado eliminado."));
    }

    [HttpGet("registros")]
    public async Task<ActionResult<ApiResponse<List<VerifactuRegistroDto>>>> GetRegistros([FromQuery] string? estado = null)
    {
        var regs = await _repo.GetUltimosAsync(200, estado);
        return Ok(ApiResponse<List<VerifactuRegistroDto>>.Ok(regs.Select(r => new VerifactuRegistroDto
        {
            Id               = r.Id,
            FacturaId        = r.FacturaId,
            Tipo             = r.Tipo,
            NumSerieFactura  = r.NumSerieFactura,
            FechaExpedicion  = r.FechaExpedicion,
            TipoFactura      = r.TipoFactura,
            ImporteTotal     = r.ImporteTotal,
            Huella           = r.Huella,
            Estado           = r.Estado,
            Csv              = r.Csv,
            CodigoError      = r.CodigoError,
            DescripcionError = r.DescripcionError,
            Intentos         = r.Intentos,
            FechaEnvio       = r.FechaEnvio,
            FechaCreacion    = r.FechaCreacion,
        }).ToList()));
    }

    /// <summary>Envía ya los pendientes, sin esperar al envío automático de cada minuto.</summary>
    [HttpPost("enviar")]
    public async Task<ActionResult<ApiResponse>> EnviarAhora(CancellationToken ct)
    {
        var espera = VerifactuEnvio.SiguienteEnvio(ContextoPeticion.Schema);
        if (espera != null)
            return Ok(ApiResponse.Ok($"La AEAT pide esperar entre envíos: se enviarán automáticamente en {(int)(espera.Value - DateTime.UtcNow).TotalSeconds + 1} s."));

        var resultado = await _envio.EnviarPendientesAsync(ignorarEspera: true, ct: ct);
        return Ok(ApiResponse.Ok(resultado ?? "No hay registros pendientes de envío."));
    }
}
