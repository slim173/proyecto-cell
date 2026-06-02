using System.Net.Http.Json;
using CellApp.Models;

namespace CellApp.Services;

public class EmpresaTenantApiService
{
    private readonly HttpClient _http;
    public EmpresaTenantApiService(HttpClient http) => _http = http;

    public async Task<List<EmpresaTenantDto>> GetAllAsync()
    {
        var resp = await _http.GetFromJsonAsync<ApiResponse<List<EmpresaTenantDto>>>("api/empresas-tenant");
        return resp?.Data ?? new();
    }

    public async Task<(bool ok, string msg, EmpresaTenantDto? empresa)> CreateAsync(CreateEmpresaTenantDto dto)
    {
        var resp = await _http.PostAsJsonAsync("api/empresas-tenant", dto);
        var body = await resp.Content.ReadFromJsonAsync<ApiResponse<EmpresaTenantDto>>();
        return (resp.IsSuccessStatusCode, body?.Message ?? "Error", body?.Data);
    }

    public async Task<bool> SetActivaAsync(int id, bool activa)
    {
        var resp = await _http.PatchAsJsonAsync($"api/empresas-tenant/{id}/activa", activa);
        return resp.IsSuccessStatusCode;
    }
}
