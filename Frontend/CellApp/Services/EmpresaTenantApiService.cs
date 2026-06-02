using System.Net.Http.Json;
using CellApp.Models;

namespace CellApp.Services;

public class EmpresaTenantApiService
{
    private readonly HttpClient _http;
    public EmpresaTenantApiService(HttpClient http) => _http = http;

    public async Task<List<EmpresaTenantDto>> GetAllAsync()
    {
        try
        {
            var resp = await _http.GetFromJsonAsync<ApiResponse<List<EmpresaTenantDto>>>("api/empresas-tenant");
            return resp?.Data ?? new();
        }
        catch { return new(); }
    }

    public async Task<(bool ok, string msg, EmpresaTenantDto? empresa)> CreateAsync(CreateEmpresaTenantDto dto)
    {
        try
        {
            var resp = await _http.PostAsJsonAsync("api/empresas-tenant", dto);
            var body = await resp.Content.ReadFromJsonAsync<ApiResponse<EmpresaTenantDto>>();
            return (resp.IsSuccessStatusCode, body?.Message ?? "Error al crear la empresa.", body?.Data);
        }
        catch (Exception ex)
        {
            return (false, $"Error de conexión: {ex.Message}", null);
        }
    }

    public async Task<bool> SetActivaAsync(int id, bool activa)
    {
        try
        {
            var resp = await _http.PatchAsJsonAsync($"api/empresas-tenant/{id}/activa", activa);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }
}
