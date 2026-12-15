using CellApp.Models;
using System.Net;
using System.Net.Http.Json;

namespace CellApp.Services;

public static class RespuestaApi
{
    /// <summary>Ejecuta la petición y devuelve el mensaje de la API, o uno comprensible si algo falla.</summary>
    public static async Task<(bool ok, string msg, T? data)> LeerAsync<T>(Func<Task<HttpResponseMessage>> peticion)
    {
        try
        {
            using var resp = await peticion();
            if (resp.StatusCode == HttpStatusCode.Unauthorized)
                return (false, "Tu sesión ha caducado. Vuelve a iniciar sesión.", default);
            if (resp.StatusCode == HttpStatusCode.Forbidden)
                return (false, "No tienes permiso para hacer esto.", default);

            var r = await resp.Content.ReadFromJsonAsync<ApiResponse<T>>();
            var ok = r?.Success ?? false;
            return (ok, !string.IsNullOrWhiteSpace(r?.Message) ? r.Message : ok ? "" : "No se pudo completar la operación.", r == null ? default : r.Data);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, "No hay conexión con el servidor.", default);
        }
        catch (System.Text.Json.JsonException)
        {
            return (false, "El servidor ha devuelto un error inesperado.", default);
        }
    }
}
