using CellApp.Models;
using System.Net.Http.Json;

namespace CellApp.Services;

public class UsuarioApiService
{
    private readonly HttpClient _http;
    public UsuarioApiService(HttpClient http) => _http = http;

    public async Task<PerfilDto?> GetPerfilAsync() =>
        (await RespuestaApi.LeerAsync<PerfilDto>(() => _http.GetAsync("api/usuarios/perfil"))).data;

    /// <summary>Guarda el idioma del usuario; null = usar el de la empresa.</summary>
    public async Task<bool> SetIdiomaAsync(string? idioma)
    {
        try { return (await _http.PutAsJsonAsync("api/usuarios/perfil/idioma", new { Idioma = idioma })).IsSuccessStatusCode; }
        catch { return false; }
    }

    public async Task<(bool ok, string msg)> UpdatePerfilAsync(UpdatePerfilDto dto)
    {
        var (ok, msg, _) = await RespuestaApi.LeerAsync<PerfilDto>(() => _http.PutAsJsonAsync("api/usuarios/perfil", dto));
        return (ok, msg);
    }

    // ── Admin ────────────────────────────────────────────────────────────────

    public async Task<(bool ok, string msg, List<UsuarioAdminDto> data)> GetAllAsync()
    {
        var (ok, msg, data) = await RespuestaApi.LeerAsync<List<UsuarioAdminDto>>(() => _http.GetAsync("api/usuarios"));
        return (ok, msg, data ?? []);
    }

    public async Task<(bool ok, string msg)> CreateAsync(CreateUsuarioDto dto)
    {
        var (ok, msg, _) = await RespuestaApi.LeerAsync<UsuarioAdminDto>(() => _http.PostAsJsonAsync("api/usuarios", dto));
        return (ok, msg);
    }

    public async Task<(bool ok, string msg)> UpdateAsync(int id, UpdateUsuarioAdminDto dto)
    {
        var (ok, msg, _) = await RespuestaApi.LeerAsync<UsuarioAdminDto>(() => _http.PutAsJsonAsync($"api/usuarios/{id}", dto));
        return (ok, msg);
    }
}
