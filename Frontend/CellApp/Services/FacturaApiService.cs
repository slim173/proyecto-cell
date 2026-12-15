using CellApp.Models;
using System.Net.Http.Json;

namespace CellApp.Services;

public class FacturaApiService
{
    private readonly HttpClient _http;
    public FacturaApiService(HttpClient http) => _http = http;

    public async Task<(bool ok, string msg, List<FacturaDto> data)> GetAllAsync()
    {
        var (ok, msg, data) = await RespuestaApi.LeerAsync<List<FacturaDto>>(() => _http.GetAsync("api/facturas"));
        return (ok, msg, data ?? new());
    }

    public async Task<FacturaDto?> GetByIdAsync(int id) =>
        (await RespuestaApi.LeerAsync<FacturaDto>(() => _http.GetAsync($"api/facturas/{id}"))).data;

    public async Task<(bool ok, string msg)> AnularAsync(int id, string motivo)
    {
        var (ok, msg, _) = await RespuestaApi.LeerAsync<object>(() =>
            _http.PostAsJsonAsync($"api/facturas/{id}/anular", new { MotivoAnulacion = motivo }));
        return (ok, msg);
    }

    public async Task<(bool ok, int id, string msg)> CreateAsync(CreateFacturaDto dto)
    {
        var (ok, msg, data) = await RespuestaApi.LeerAsync<CrearFacturaResponse>(() =>
            _http.PostAsJsonAsync("api/facturas", dto));
        return (ok, data?.Id ?? 0, msg);
    }

    public async Task<(bool ok, string msg)> EnviarEmailAsync(int id, string destinatario)
    {
        var (ok, msg, _) = await RespuestaApi.LeerAsync<object>(() =>
            _http.PostAsJsonAsync($"api/facturas/{id}/enviar-email", new { Destinatario = destinatario }));
        return (ok, msg);
    }
}
