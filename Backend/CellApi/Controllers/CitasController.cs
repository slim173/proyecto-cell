using CellApi.DTOs;
using CellApi.Models;
using CellApi.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CellApi.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class CitasController : ControllerBase
{
    private readonly ICitaRepository _repo;
    public CitasController(ICitaRepository repo) => _repo = repo;

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? clienteId = null)
    {
        var items = await _repo.GetAllAsync(clienteId);
        return Ok(ApiResponse<IEnumerable<CitaDto>>.Ok(items.Select(MapDto)));
    }

    [HttpGet("mes")]
    public async Task<IActionResult> GetMes([FromQuery] int anio, [FromQuery] int mes)
    {
        var items = await _repo.GetByMesAsync(anio, mes);
        return Ok(ApiResponse<IEnumerable<CitaDto>>.Ok(items.Select(MapDto)));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var c = await _repo.GetByIdAsync(id);
        if (c == null) return NotFound(ApiResponse.Fail("Cita no encontrada."));
        return Ok(ApiResponse<CitaDto>.Ok(MapDto(c)));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateCitaDto dto)
    {
        var anio = DateTime.UtcNow.Year;
        var seq  = await _repo.CountAnioAsync(anio) + 1;

        var cita = new Cita
        {
            NumeroCita    = $"C-{anio}{seq:D4}",
            ClienteId     = dto.ClienteId,
            FechaHora     = dto.FechaHora,
            Servicio      = dto.Servicio,
            Notas         = dto.Notas,
            NotasInternas = dto.NotasInternas,
            Estado        = "pendiente",
            FechaCreacion = DateTime.UtcNow,
        };

        var id = await _repo.CreateAsync(cita);
        var created = await _repo.GetByIdAsync(id);
        return Ok(ApiResponse<CitaDto>.Ok(MapDto(created!), "Cita creada correctamente."));
    }

    [HttpPatch("{id:int}/estado")]
    public async Task<IActionResult> UpdateEstado(int id, [FromBody] UpdateCitaEstadoDto dto)
    {
        var c = await _repo.GetByIdAsync(id);
        if (c == null) return NotFound(ApiResponse.Fail("Cita no encontrada."));
        await _repo.UpdateEstadoAsync(id, dto.Estado);
        return Ok(ApiResponse.Ok("Estado actualizado."));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var c = await _repo.GetByIdAsync(id);
        if (c == null) return NotFound(ApiResponse.Fail("Cita no encontrada."));
        await _repo.DeleteAsync(id);
        return Ok(ApiResponse.Ok("Cita eliminada."));
    }

    private static CitaDto MapDto(Cita c) => new()
    {
        Id                    = c.Id,
        NumeroCita            = c.NumeroCita,
        ClienteId             = c.ClienteId,
        ClienteNombreCompleto = $"{c.ClienteNombre} {c.ClienteApellidos}".Trim(),
        ClienteTelefono       = c.ClienteTelefono,
        FechaHora             = c.FechaHora,
        Servicio              = c.Servicio,
        Notas                 = c.Notas,
        NotasInternas         = c.NotasInternas,
        Estado                = c.Estado,
        FechaCreacion         = c.FechaCreacion,
        Origen                = c.Origen,
    };
}
