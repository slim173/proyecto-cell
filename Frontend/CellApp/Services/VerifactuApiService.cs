using CellApp.Models;
using System.Net.Http.Json;

namespace CellApp.Services;

public class VerifactuApiService
{
    private readonly HttpClient _http;
    public VerifactuApiService(HttpClient http) => _http = http;

    public Task<(bool ok, string msg, VerifactuEstadoDto? data)> GetEstadoAsync() =>
        RespuestaApi.LeerAsync<VerifactuEstadoDto>(() => _http.GetAsync("api/verifactu/estado"));

    public Task<(bool ok, string msg, object? data)> GuardarConfigAsync(VerifactuConfigDto dto) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync("api/verifactu/config", dto));

    public Task<(bool ok, string msg, string? data)> SubirCertificadoAsync(Stream stream, string fileName, string password) =>
        RespuestaApi.LeerAsync<string>(() =>
        {
            var content = new MultipartFormDataContent
            {
                { new StreamContent(stream), "archivo", fileName },
                { new StringContent(password), "password" }
            };
            return _http.PostAsync("api/verifactu/certificado", content);
        });

    public Task<(bool ok, string msg, object? data)> EliminarCertificadoAsync() =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync("api/verifactu/certificado"));

    public Task<(bool ok, string msg, List<VerifactuRegistroDto>? data)> GetRegistrosAsync(string? estado) =>
        RespuestaApi.LeerAsync<List<VerifactuRegistroDto>>(() =>
            _http.GetAsync("api/verifactu/registros" + (string.IsNullOrEmpty(estado) ? "" : $"?estado={estado}")));

    public Task<(bool ok, string msg, object? data)> EnviarAhoraAsync() =>
        RespuestaApi.LeerAsync<object>(() => _http.PostAsync("api/verifactu/enviar", null));
}
