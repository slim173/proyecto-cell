using CellApi.DTOs;
using CellApi.Security;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CellApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class AuthController : ControllerBase
{
    private readonly IAuthService _service;
    private readonly LimiteLogin  _limite;

    public AuthController(IAuthService service, LimiteLogin limite)
    {
        _service = service;
        _limite  = limite;
    }

    [HttpPost("login")]
    public async Task<ActionResult<ApiResponse<AuthResponseDto>>> Login([FromBody] LoginDto dto)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<AuthResponseDto>.Fail(
                ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList()));

        if (_limite.Bloqueado(dto.Username))
            return StatusCode(429, ApiResponse<AuthResponseDto>.Fail(
                "Demasiados intentos fallidos. Espera 10 minutos y vuelve a probar."));

        var result = await _service.LoginAsync(dto);
        if (result == null)
        {
            _limite.RegistrarFallo(dto.Username);
            return Unauthorized(ApiResponse<AuthResponseDto>.Fail("Usuario o contraseña incorrectos."));
        }

        _limite.Limpiar(dto.Username);
        return Ok(ApiResponse<AuthResponseDto>.Ok(result, "Bienvenido/a al sistema."));
    }
}
