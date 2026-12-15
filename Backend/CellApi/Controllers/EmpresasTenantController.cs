using System.Text.RegularExpressions;
using CellApi.Data;
using CellApi.DTOs;
using CellApi.Repositories;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace CellApi.Controllers;

/// <summary>
/// Gestión de empresas (tenants). Solo para los administradores de la empresa principal
/// (schema "public"): los de las demás empresas reciben 403.
/// </summary>
[Authorize(Roles = "admin")]
[ApiController]
[Route("api/empresas-tenant")]
public class EmpresasTenantController : ControllerBase
{
    private readonly IEmpresaTenantRepository   _repo;
    private readonly ITenantProvisioningService _svc;
    private readonly IMemoryCache               _cache;
    private readonly ILogger<EmpresasTenantController> _log;

    public EmpresasTenantController(
        IEmpresaTenantRepository repo,
        ITenantProvisioningService svc,
        IMemoryCache cache,
        ILogger<EmpresasTenantController> log)
    {
        _repo  = repo;
        _svc   = svc;
        _cache = cache;
        _log   = log;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        if (!EsSuperAdmin()) return Forbid();
        return Ok(ApiResponse<IEnumerable<EmpresaTenantDto>>.Ok(await _repo.GetAllConUsuariosAsync()));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateEmpresaTenantDto dto)
    {
        if (!EsSuperAdmin()) return Forbid();

        var (ok, msg, empresa) = await _svc.CrearEmpresaAsync(dto);
        if (!ok) return BadRequest(ApiResponse.Fail(msg));

        _log.LogInformation("[Empresas] {Usuario} creó la empresa '{Nombre}' ({Schema})",
            User.Identity?.Name, empresa!.Nombre, empresa.SchemaName);
        return Ok(ApiResponse<EmpresaTenantDto>.Ok(empresa, msg));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateEmpresaTenantDto dto)
    {
        if (!EsSuperAdmin()) return Forbid();

        var e = await _repo.GetByIdAsync(id);
        if (e == null) return NotFound(ApiResponse.Fail("Empresa no encontrada."));

        var nombre = (dto.Nombre ?? "").Trim();
        var email  = string.IsNullOrWhiteSpace(dto.EmailContacto) ? null : dto.EmailContacto.Trim();
        if (nombre.Length == 0)
            return BadRequest(ApiResponse.Fail("El nombre de la empresa es obligatorio."));
        if (email != null && !Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            return BadRequest(ApiResponse.Fail("El email de contacto no es válido."));
        if (await _repo.ExisteNombreAsync(nombre, id))
            return Conflict(ApiResponse.Fail($"Ya existe otra empresa llamada «{nombre}»."));

        await _repo.UpdateAsync(id, nombre, email);
        return Ok(ApiResponse.Ok("Empresa actualizada."));
    }

    [HttpPatch("{id:int}/activa")]
    public async Task<IActionResult> SetActiva(int id, [FromBody] bool activa)
    {
        if (!EsSuperAdmin()) return Forbid();
        var e = await _repo.GetByIdAsync(id);
        if (e == null) return NotFound(ApiResponse.Fail("Empresa no encontrada."));
        if (e.SchemaName == ContextoPeticion.SchemaRaiz && !activa)
            return BadRequest(ApiResponse.Fail("La empresa principal no se puede desactivar."));

        await _repo.SetActivaAsync(id, activa);
        await OlvidarSesionesAsync(e.SchemaName);

        _log.LogInformation("[Empresas] {Usuario} {Accion} la empresa '{Nombre}'",
            User.Identity?.Name, activa ? "activó" : "desactivó", e.Nombre);
        return Ok(ApiResponse.Ok(activa ? "Empresa activada." : "Empresa desactivada."));
    }

    [HttpGet("{id:int}/usuarios")]
    public async Task<IActionResult> GetUsuarios(int id)
    {
        if (!EsSuperAdmin()) return Forbid();
        var e = await _repo.GetByIdAsync(id);
        if (e == null) return NotFound(ApiResponse.Fail("Empresa no encontrada."));
        return Ok(ApiResponse<IEnumerable<UsuarioEmpresaDto>>.Ok(await _repo.GetUsuariosAsync(e.SchemaName)));
    }

    /// <summary>Para cuando el administrador de una empresa olvida su contraseña.</summary>
    [HttpPost("{id:int}/usuarios/{usuarioId:int}/password")]
    public async Task<IActionResult> ResetPassword(int id, int usuarioId, [FromBody] ResetPasswordEmpresaDto dto)
    {
        if (!EsSuperAdmin()) return Forbid();
        if ((dto.PasswordNueva ?? "").Length < 6)
            return BadRequest(ApiResponse.Fail("La contraseña debe tener al menos 6 caracteres."));

        var e = await _repo.GetByIdAsync(id);
        if (e == null) return NotFound(ApiResponse.Fail("Empresa no encontrada."));

        var hash = BCrypt.Net.BCrypt.HashPassword(dto.PasswordNueva, 12);
        if (!await _repo.CambiarPasswordUsuarioAsync(e.SchemaName, usuarioId, hash))
            return NotFound(ApiResponse.Fail("Ese usuario no pertenece a la empresa."));

        _log.LogInformation("[Empresas] {Usuario} cambió la contraseña del usuario {Id} de '{Nombre}'",
            User.Identity?.Name, usuarioId, e.Nombre);
        return Ok(ApiResponse.Ok("Contraseña cambiada."));
    }

    // Solo los admins del schema "public" (empresa raíz) son super-admins
    private bool EsSuperAdmin() =>
        (User.FindFirst("schema")?.Value ?? ContextoPeticion.SchemaRaiz) == ContextoPeticion.SchemaRaiz;

    // Las sesiones se guardan 30 s en caché (Program.cs): así el cambio se aplica en la siguiente petición
    private async Task OlvidarSesionesAsync(string schema)
    {
        foreach (var u in await _repo.GetUsuariosAsync(schema))
            _cache.Remove("sesion:" + u.Username);
    }
}
