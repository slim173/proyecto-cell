using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using CellApi.DTOs;
using CellApi.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace CellApi.Services;

public class AuthService : IAuthService
{
    private readonly IUsuarioRepository _repo;
    private readonly IConfiguration _config;

    public AuthService(IUsuarioRepository repo, IConfiguration config)
    {
        _repo   = repo;
        _config = config;
    }

    public async Task<AuthResponseDto?> LoginAsync(LoginDto dto)
    {
        var usuario = await _repo.GetParaLoginAsync(dto.Username);
        if (usuario == null) return null;

        if (!BCrypt.Net.BCrypt.Verify(dto.Password, usuario.PasswordHash)) return null;

        var expiracion = DateTime.UtcNow.AddHours(
            _config.GetValue<int>("Jwt:ExpirationHours", 10));

        var schema = string.IsNullOrEmpty(usuario.SchemaName) ? "public" : usuario.SchemaName;

        return new AuthResponseDto
        {
            Token      = GenerarJwt(usuario.Username, usuario.Nombre, usuario.Rol, schema),
            Username   = usuario.Username,
            Nombre     = usuario.Nombre,
            Rol        = usuario.Rol,
            Expiration = expiracion,
            Schema     = schema,
            EmpresaId  = usuario.EmpresaId,
            Idioma        = string.IsNullOrEmpty(usuario.Idioma) ? null : Textos.Normalizar(usuario.Idioma),
            IdiomaEmpresa = Textos.Normalizar(await _repo.GetIdiomaEmpresaAsync(schema)),
            TipoEmpresa   = await _repo.GetTipoEmpresaAsync(schema),
        };
    }

    private string GenerarJwt(string username, string nombre, string rol, string schema)
    {
        var key   = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var exp   = DateTime.UtcNow.AddHours(_config.GetValue<int>("Jwt:ExpirationHours", 10));

        var claims = new[]
        {
            new Claim(ClaimTypes.Name,    username),
            new Claim("nombre",           nombre),
            new Claim(ClaimTypes.Role,    rol),
            new Claim("schema",           schema),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        var token = new JwtSecurityToken(
            issuer:             _config["Jwt:Issuer"],
            audience:           _config["Jwt:Audience"],
            claims:             claims,
            expires:            exp,
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
