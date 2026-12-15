using CellApi.DTOs;
using CellApi.Repositories;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CellApi.Controllers;

[Authorize(Roles = "admin")]
[ApiController]
[Route("api/empresas-tenant")]
public class EmpresasTenantController : ControllerBase
{
    private readonly IEmpresaTenantRepository  _repo;
    private readonly ITenantProvisioningService _svc;

    public EmpresasTenantController(
        IEmpresaTenantRepository repo,
        ITenantProvisioningService svc)
    {
        _repo = repo;
        _svc  = svc;
    }

    // Solo accesible desde el schema público (empresa principal)
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        if (!EsSuperAdmin()) return Forbid();

        var items = await _repo.GetAllAsync();
        var dtos  = new List<EmpresaTenantDto>();
        foreach (var e in items)
        {
            dtos.Add(new EmpresaTenantDto
            {
                Id            = e.Id,
                Nombre        = e.Nombre,
                SchemaName    = e.SchemaName,
                EmailContacto = e.EmailContacto,
                Activa        = e.Activa,
                FechaCreacion = e.FechaCreacion,
                NumUsuarios   = await _repo.CountUsuariosAsync(e.Id),
            });
        }
        return Ok(ApiResponse<IEnumerable<EmpresaTenantDto>>.Ok(dtos));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateEmpresaTenantDto dto)
    {
        if (!EsSuperAdmin()) return Forbid();
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse.Fail(ModelState.Values
                .SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList()));

        var (ok, msg, empresa) = await _svc.CrearEmpresaAsync(dto);
        if (!ok) return BadRequest(ApiResponse.Fail(msg));

        return Ok(ApiResponse<EmpresaTenantDto>.Ok(empresa!, msg));
    }

    [HttpPatch("{id:int}/activa")]
    public async Task<IActionResult> SetActiva(int id, [FromBody] bool activa)
    {
        if (!EsSuperAdmin()) return Forbid();
        var e = await _repo.GetByIdAsync(id);
        if (e == null) return NotFound(ApiResponse.Fail("Empresa no encontrada."));
        if (e.SchemaName == "public" && !activa)
            return BadRequest(ApiResponse.Fail("La empresa principal no se puede desactivar."));
        await _repo.SetActivaAsync(id, activa);
        return Ok(ApiResponse.Ok(activa ? "Empresa activada." : "Empresa desactivada."));
    }

    // Solo los admins del schema "public" (empresa raíz) son super-admins
    private bool EsSuperAdmin()
    {
        var schema = User.FindFirst("schema")?.Value ?? "public";
        return schema == "public";
    }
}
