using System.Net;
using System.Net.Http.Json;
using CellApp.Models;

namespace CellApp.Services;

/// <summary>Página pública (sin sesión) y bandeja de mensajes/citas que llegan desde ella.</summary>
public class WebApiService(HttpClient http)
{
    // ── Público ─────────────────────────────────────────────────────
    public async Task<InicioWebDto?> GetInicioAsync()
    {
        try { return (await http.GetFromJsonAsync<ApiResponse<InicioWebDto>>("api/web/inicio"))?.Data; }
        catch { return null; }
    }

    // Se pide en cada visita a la página pública (va en el HTML inicial): un minuto en memoria
    static (DateTime Hasta, SeoWebDto Datos)? _seo;

    public async Task<SeoWebDto?> GetSeoAsync()
    {
        if (_seo is { } c && c.Hasta > DateTime.UtcNow) return c.Datos;
        try
        {
            var d = (await http.GetFromJsonAsync<ApiResponse<SeoWebDto>>("api/web/seo"))?.Data;
            if (d != null) _seo = (DateTime.UtcNow.AddMinutes(1), d);
            return d;
        }
        catch { return null; }
    }

    public async Task<EstadisticasWebDto?> GetActividadAsync()
    {
        try { return (await http.GetFromJsonAsync<ApiResponse<EstadisticasWebDto>>("api/web/actividad"))?.Data; }
        catch { return null; }
    }

    public async Task<List<string>?> GetHuecosAsync(DateTime dia)
    {
        try
        {
            return (await http.GetFromJsonAsync<ApiResponse<List<string>>>(
                $"api/web/citas/huecos?fecha={dia:yyyy-MM-dd}"))?.Data ?? new();
        }
        catch { return null; }
    }

    /// <summary>Devuelve el número de cita, o los errores (uno por línea, para traducirlos por separado).</summary>
    public Task<(bool ok, List<string> errores, string? numero)> PedirCitaAsync(CitaWebDto dto) =>
        EnviarAsync<string>("api/web/cita", dto);

    public async Task<(bool ok, List<string> errores)> EnviarMensajeAsync(MensajeWebDto dto)
    {
        var (ok, errores, _) = await EnviarAsync<object>("api/web/mensaje", dto);
        return (ok, errores);
    }

    private async Task<(bool ok, List<string> errores, T? data)> EnviarAsync<T>(string url, object dto)
    {
        try
        {
            using var resp = await http.PostAsJsonAsync(url, dto);
            ApiResponse<T>? r = null;
            try { r = await resp.Content.ReadFromJsonAsync<ApiResponse<T>>(); } catch { /* respuesta sin JSON */ }
            if (r?.Success == true) return (true, new(), r.Data);
            if (r?.Errors.Count > 0) return (false, r.Errors, default);
            if (!string.IsNullOrWhiteSpace(r?.Message)) return (false, new() { r.Message }, default);
            return (false, new()
            {
                resp.StatusCode == HttpStatusCode.TooManyRequests
                    ? "Has enviado demasiadas solicitudes. Inténtalo más tarde o llámanos."
                    : "No se pudo enviar. Inténtalo de nuevo o llámanos."
            }, default);
        }
        catch
        {
            return (false, new() { "No hay conexión con el servidor." }, default);
        }
    }

    // ── Para el personal ────────────────────────────────────────────
    public async Task<List<MensajeWebAdminDto>> GetMensajesAsync()
    {
        var (_, _, data) = await RespuestaApi.LeerAsync<List<MensajeWebAdminDto>>(() => http.GetAsync("api/mensajes-web"));
        return data ?? new();
    }

    public async Task<AvisosWebDto?> GetAvisosAsync()
    {
        try { return (await http.GetFromJsonAsync<ApiResponse<AvisosWebDto>>("api/mensajes-web/avisos"))?.Data; }
        catch { return null; }
    }

    public async Task<(bool ok, string msg)> MarcarLeidoAsync(int id, bool leido)
    {
        var (ok, msg, _) = await RespuestaApi.LeerAsync<object>(() => http.PatchAsJsonAsync($"api/mensajes-web/{id}/leido", leido));
        return (ok, msg);
    }

    public async Task<(bool ok, string msg)> BorrarMensajeAsync(int id)
    {
        var (ok, msg, _) = await RespuestaApi.LeerAsync<object>(() => http.DeleteAsync($"api/mensajes-web/{id}"));
        return (ok, msg);
    }
}
