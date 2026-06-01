using System.Net.Http.Json;
using CellApp.Models;

namespace CellApp.Services;

public class CitaApiService
{
    private readonly HttpClient _http;
    public CitaApiService(HttpClient http) => _http = http;

    public async Task<List<CitaDto>> GetAllAsync(int? clienteId = null)
    {
        var url = clienteId.HasValue ? $"api/citas?clienteId={clienteId}" : "api/citas";
        var resp = await _http.GetFromJsonAsync<ApiResponse<List<CitaDto>>>(url);
        return resp?.Data ?? new();
    }

    public async Task<List<CitaDto>> GetByMesAsync(int anio, int mes)
    {
        var resp = await _http.GetFromJsonAsync<ApiResponse<List<CitaDto>>>(
            $"api/citas/mes?anio={anio}&mes={mes}");
        return resp?.Data ?? new();
    }

    public async Task<(bool ok, string msg)> CreateAsync(CreateCitaDto dto)
    {
        var resp = await _http.PostAsJsonAsync("api/citas", dto);
        var body = await resp.Content.ReadFromJsonAsync<ApiResponse<CitaDto>>();
        return (resp.IsSuccessStatusCode, body?.Message ?? "Error al crear la cita.");
    }

    public async Task<bool> UpdateEstadoAsync(int id, string estado)
    {
        var resp = await _http.PatchAsJsonAsync($"api/citas/{id}/estado", new { Estado = estado });
        return resp.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var resp = await _http.DeleteAsync($"api/citas/{id}");
        return resp.IsSuccessStatusCode;
    }
}
