using CellApp.Models;
using System.Net.Http.Json;

namespace CellApp.Services;

public class EmpresaApiService
{
    private readonly HttpClient _http;
    public EmpresaApiService(HttpClient http) => _http = http;

    public async Task<EmpresaDto?> GetAsync()
    {
        try
        {
            var r = await _http.GetFromJsonAsync<ApiResponse<EmpresaDto>>("api/configuracion/empresa");
            return r?.Data;
        }
        catch { return null; }
    }

    public async Task<(bool ok, string msg)> UpdateAsync(UpdateEmpresaDto dto)
    {
        try
        {
            var resp = await _http.PutAsJsonAsync("api/configuracion/empresa", dto);
            if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                return (false, "Solo un administrador puede cambiar los datos de la empresa.");
            ApiResponse<EmpresaDto>? r = null;
            try { r = await resp.Content.ReadFromJsonAsync<ApiResponse<EmpresaDto>>(); } catch { /* sin cuerpo JSON */ }
            if (resp.IsSuccessStatusCode) return (true, r?.Message ?? "");
            var msg = r?.Message;
            if (string.IsNullOrWhiteSpace(msg)) msg = r?.Errors.FirstOrDefault();
            return (false, string.IsNullOrWhiteSpace(msg) ? $"Error al guardar ({(int)resp.StatusCode})." : msg);
        }
        catch (Exception ex)
        {
            return (false, "Error: " + ex.Message);
        }
    }

    public async Task<(bool ok, string msg, string? logoUrl)> SubirLogoAsync(Stream stream, string fileName)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            using var sc      = new StreamContent(stream);
            content.Add(sc, "archivo", fileName);

            var resp = await _http.PostAsync("api/configuracion/logo", content);
            var r    = await resp.Content.ReadFromJsonAsync<ApiResponse<string>>();
            return (r?.Success ?? false, r?.Message ?? "Error", r?.Data);
        }
        catch (Exception ex)
        {
            return (false, "Error: " + ex.Message, null);
        }
    }

    public async Task<(bool ok, string msg)> EliminarLogoAsync()
    {
        try
        {
            var resp = await _http.DeleteAsync("api/configuracion/logo");
            var r    = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            return (r?.Success ?? false, r?.Message ?? "Error");
        }
        catch (Exception ex)
        {
            return (false, "Error: " + ex.Message);
        }
    }

    public async Task<(bool ok, string msg, List<string>? portada)> SubirPortadaAsync(IEnumerable<(Stream Stream, string Nombre)> fotos)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            foreach (var (stream, nombre) in fotos)
                content.Add(new StreamContent(stream), "archivos", nombre);
            var resp = await _http.PostAsync("api/configuracion/portada", content);
            if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                return (false, "Solo un administrador puede cambiar las fotos de la página web.", null);
            var r = await resp.Content.ReadFromJsonAsync<ApiResponse<List<string>>>();
            return (r?.Success ?? false, r?.Message ?? "Error", r?.Data);
        }
        catch (Exception ex) { return (false, "Error: " + ex.Message, null); }
    }

    public async Task<(bool ok, string msg, List<string>? portada)> OrdenarPortadaAsync(List<string> urls)
    {
        try
        {
            var resp = await _http.PutAsJsonAsync("api/configuracion/portada", urls);
            if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                return (false, "Solo un administrador puede cambiar las fotos de la página web.", null);
            var r = await resp.Content.ReadFromJsonAsync<ApiResponse<List<string>>>();
            return (r?.Success ?? false, r?.Message ?? "Error", r?.Data);
        }
        catch (Exception ex) { return (false, "Error: " + ex.Message, null); }
    }

    // ── Personalizar página web ─────────────────────────────────────
    public async Task<AparienciaWebDto?> GetPaginaWebAsync()
    {
        try { return (await _http.GetFromJsonAsync<ApiResponse<AparienciaWebDto>>("api/configuracion/pagina-web"))?.Data; }
        catch { return null; }
    }

    public async Task<(bool ok, string msg, AparienciaWebDto? datos)> GuardarPaginaWebAsync(AparienciaWebDto dto)
    {
        try
        {
            var resp = await _http.PutAsJsonAsync("api/configuracion/pagina-web", dto);
            if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                return (false, "Solo un administrador puede cambiar la página web.", null);
            ApiResponse<AparienciaWebDto>? r = null;
            try { r = await resp.Content.ReadFromJsonAsync<ApiResponse<AparienciaWebDto>>(); } catch { /* sin cuerpo JSON */ }
            if (resp.IsSuccessStatusCode) return (true, r?.Message ?? "", r?.Data);
            var msg = r?.Errors is { Count: > 0 } errs ? string.Join(" ", errs) : r?.Message;
            return (false, string.IsNullOrWhiteSpace(msg) ? $"Error al guardar ({(int)resp.StatusCode})." : msg, null);
        }
        catch (Exception ex) { return (false, "Error: " + ex.Message, null); }
    }

    public async Task<(bool ok, string msg, string? url)> SubirImagenWebAsync(Stream stream, string nombre)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            content.Add(new StreamContent(stream), "archivo", nombre);
            var resp = await _http.PostAsync("api/configuracion/pagina-web/imagen", content);
            if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                return (false, "Solo un administrador puede cambiar la página web.", null);
            ApiResponse<string>? r = null;
            try { r = await resp.Content.ReadFromJsonAsync<ApiResponse<string>>(); } catch { /* sin cuerpo JSON */ }
            var msg = r?.Errors is { Count: > 0 } errs ? string.Join(" ", errs) : r?.Message;
            return (r?.Success ?? false, msg ?? "Error", r?.Data);
        }
        catch (Exception ex) { return (false, "Error: " + ex.Message, null); }
    }
}
