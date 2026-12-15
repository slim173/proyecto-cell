using System.Net.Http.Json;
using CellApp.Models;

namespace CellApp.Services;

public class EmpresaTenantApiService
{
    private readonly HttpClient _http;
    public EmpresaTenantApiService(HttpClient http) => _http = http;

    /// <summary>Devuelve null si no se pudo cargar (para no confundir un error con "no hay empresas").</summary>
    public async Task<(List<EmpresaTenantDto>? empresas, string msg)> GetAllAsync()
    {
        try
        {
            var resp = await _http.GetAsync("api/empresas-tenant");
            if (!resp.IsSuccessStatusCode)
                return (null, await MensajeAsync(resp, "No se pudieron cargar las empresas."));
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<List<EmpresaTenantDto>>>();
            return (body?.Data ?? new(), "");
        }
        catch (Exception ex) { return (null, $"Error de conexión: {ex.Message}"); }
    }

    public async Task<(bool ok, string msg, EmpresaTenantDto? empresa)> CreateAsync(CreateEmpresaTenantDto dto)
    {
        try
        {
            var resp = await _http.PostAsJsonAsync("api/empresas-tenant", dto);
            if (!resp.IsSuccessStatusCode)
                return (false, await MensajeAsync(resp, "Error al crear la empresa."), null);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<EmpresaTenantDto>>();
            return (true, body?.Message ?? "", body?.Data);
        }
        catch (Exception ex) { return (false, $"Error de conexión: {ex.Message}", null); }
    }

    public Task<(bool ok, string msg)> UpdateAsync(int id, UpdateEmpresaTenantDto dto) =>
        EnviarAsync(() => _http.PutAsJsonAsync($"api/empresas-tenant/{id}", dto), "Error al guardar la empresa.");

    public Task<(bool ok, string msg)> SetActivaAsync(int id, bool activa) =>
        EnviarAsync(() => _http.PatchAsJsonAsync($"api/empresas-tenant/{id}/activa", activa), "No se pudo cambiar el estado.");

    public async Task<(List<UsuarioEmpresaDto>? usuarios, string msg)> GetUsuariosAsync(int id)
    {
        try
        {
            var resp = await _http.GetAsync($"api/empresas-tenant/{id}/usuarios");
            if (!resp.IsSuccessStatusCode)
                return (null, await MensajeAsync(resp, "No se pudieron cargar los usuarios."));
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<List<UsuarioEmpresaDto>>>();
            return (body?.Data ?? new(), "");
        }
        catch (Exception ex) { return (null, $"Error de conexión: {ex.Message}"); }
    }

    public Task<(bool ok, string msg)> ResetPasswordAsync(int empresaId, int usuarioId, string passwordNueva) =>
        EnviarAsync(() => _http.PostAsJsonAsync($"api/empresas-tenant/{empresaId}/usuarios/{usuarioId}/password",
                                                new { PasswordNueva = passwordNueva }),
                    "No se pudo cambiar la contraseña.");

    // ── Helpers ──────────────────────────────────────────────────
    private static async Task<(bool ok, string msg)> EnviarAsync(Func<Task<HttpResponseMessage>> llamada, string porDefecto)
    {
        try
        {
            var resp = await llamada();
            return (resp.IsSuccessStatusCode, await MensajeAsync(resp, resp.IsSuccessStatusCode ? "" : porDefecto));
        }
        catch (Exception ex) { return (false, $"Error de conexión: {ex.Message}"); }
    }

    private static async Task<string> MensajeAsync(HttpResponseMessage resp, string porDefecto)
    {
        if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
            return "Solo el administrador de la empresa principal puede gestionar empresas.";
        try
        {
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            if (!string.IsNullOrWhiteSpace(body?.Message)) return body.Message;
        }
        catch { /* respuesta sin cuerpo JSON */ }
        return porDefecto;
    }
}
