using System.Net.Http.Json;
using CellApp.Models;

namespace CellApp.Services;

/// <summary>TPV de cafetería: carta, cobro, ventas del día, fichajes e informe.</summary>
public class CafeApiService
{
    private readonly HttpClient _http;
    public CafeApiService(HttpClient http) => _http = http;

    private static string Fecha(DateTime d) => d.ToString("yyyy-MM-dd");

    // ── Carta ─────────────────────────────────────────────────────

    public Task<(bool ok, string msg, CafeCartaDto? data)> GetCartaAsync(bool todo = false) =>
        RespuestaApi.LeerAsync<CafeCartaDto>(() => _http.GetAsync($"api/cafe/carta?todo={(todo ? "true" : "false")}"));

    public Task<(bool ok, string msg, int data)> GuardarCategoriaAsync(CafeCategoriaDto c) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/categorias", c));

    public Task<(bool ok, string msg, object? data)> BorrarCategoriaAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/categorias/{id}"));

    public Task<(bool ok, string msg, int data)> GuardarProductoAsync(CafeProductoDto p) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/productos", p));

    public Task<(bool ok, string msg, object? data)> BorrarProductoAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/productos/{id}"));

    public Task<(bool ok, string msg, object? data)> GuardarOrdenAsync(string tabla, List<int> ids) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync($"api/cafe/orden/{tabla}", ids));

    /// <summary>Sube la foto de un producto (o de una categoría con <paramref name="categoria"/>).</summary>
    public async Task<(bool ok, string msg, string? data)> SubirImagenAsync(int id, Stream stream, string nombre, bool categoria = false)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new StreamContent(stream), "archivo", nombre);
        return await RespuestaApi.LeerAsync<string>(() => _http.PostAsync($"api/cafe/{Tabla(categoria)}/{id}/imagen", content));
    }

    public Task<(bool ok, string msg, object? data)> QuitarImagenAsync(int id, bool categoria = false) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/{Tabla(categoria)}/{id}/imagen"));

    private static string Tabla(bool categoria) => categoria ? "categorias" : "productos";

    // ── Tarifas, precios y ajustes ────────────────────────────────

    public Task<(bool ok, string msg, int data)> GuardarTarifaAsync(CafeTarifaDto t) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/tarifas", t));

    public Task<(bool ok, string msg, object? data)> BorrarTarifaAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/tarifas/{id}"));

    public Task<(bool ok, string msg, object? data)> GuardarPreciosTarifaAsync(int id, List<CafeTarifaPrecioDto> precios) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync($"api/cafe/tarifas/{id}/precios", precios));

    public Task<(bool ok, string msg, int data)> AjustarPreciosAsync(CafeAjustePreciosDto dto) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/precios/ajustar", dto));

    public Task<(bool ok, string msg, CafeAjustesDto? data)> GetAjustesAsync() =>
        RespuestaApi.LeerAsync<CafeAjustesDto>(() => _http.GetAsync("api/cafe/ajustes"));

    public Task<(bool ok, string msg, object? data)> GuardarAjustesAsync(CafeAjustesDto dto) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync("api/cafe/ajustes", dto));

    public Task<(bool ok, string msg, CafeImportarResultadoDto? data)> ImportarAsync(string csv, bool previsualizar) =>
        RespuestaApi.LeerAsync<CafeImportarResultadoDto>(() =>
            _http.PostAsJsonAsync("api/cafe/importar", new CafeImportarDto { Csv = csv, Previsualizar = previsualizar }));

    // ── Cobro y ventas ────────────────────────────────────────────

    public Task<(bool ok, string msg, CafeCobroResultadoDto? data)> CobrarAsync(CafeCobroDto dto) =>
        RespuestaApi.LeerAsync<CafeCobroResultadoDto>(() => _http.PostAsJsonAsync("api/cafe/cobrar", dto));

    public Task<(bool ok, string msg, List<CafeVentaResumenDto>? data)> GetVentasAsync(DateTime? dia = null, int limite = 50) =>
        RespuestaApi.LeerAsync<List<CafeVentaResumenDto>>(() =>
            _http.GetAsync($"api/cafe/ventas?limite={limite}" + (dia is DateTime d ? $"&dia={Fecha(d)}" : "")));

    public Task<(bool ok, string msg, object? data)> AnularAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.PostAsync($"api/cafe/ventas/{id}/anular", null));

    // ── Fichajes ──────────────────────────────────────────────────

    public Task<(bool ok, string msg, FichajeEstadoDto? data)> GetFichajeAsync() =>
        RespuestaApi.LeerAsync<FichajeEstadoDto>(() => _http.GetAsync("api/cafe/fichaje"));

    public Task<(bool ok, string msg, FichajeDto? data)> FicharAsync(bool entrada) =>
        RespuestaApi.LeerAsync<FichajeDto>(() => _http.PostAsync($"api/cafe/fichaje/{(entrada ? "entrada" : "salida")}", null));

    public Task<(bool ok, string msg, List<FichajeDto>? data)> GetFichajesAsync(DateTime desde, DateTime hasta, string? usuario = null) =>
        RespuestaApi.LeerAsync<List<FichajeDto>>(() => _http.GetAsync(
            $"api/cafe/fichajes?desde={Fecha(desde)}&hasta={Fecha(hasta)}" +
            (string.IsNullOrEmpty(usuario) ? "" : "&usuario=" + Uri.EscapeDataString(usuario))));

    public Task<(bool ok, string msg, object? data)> EditarFichajeAsync(int id, FichajeEditDto dto) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync($"api/cafe/fichajes/{id}", dto));

    // ── Informe ───────────────────────────────────────────────────

    public Task<(bool ok, string msg, CafeInformeDto? data)> GetInformeAsync(DateTime desde, DateTime hasta) =>
        RespuestaApi.LeerAsync<CafeInformeDto>(() =>
            _http.GetAsync($"api/cafe/informe?desde={Fecha(desde)}&hasta={Fecha(hasta)}"));

    // ── Opciones de los productos ─────────────────────────────────

    public Task<(bool ok, string msg, int data)> GuardarGrupoAsync(CafeOpcionGrupoDto g) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/opciones", g));

    public Task<(bool ok, string msg, object? data)> BorrarGrupoAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/opciones/{id}"));

    // ── Mesas y cuentas ───────────────────────────────────────────

    public Task<(bool ok, string msg, List<CafeMesaDto>? data)> GetMesasAsync(bool todas = false) =>
        RespuestaApi.LeerAsync<List<CafeMesaDto>>(() => _http.GetAsync($"api/cafe/mesas?todas={(todas ? "true" : "false")}"));

    public Task<(bool ok, string msg, int data)> GuardarMesaAsync(CafeMesaDto m) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/mesas", m));

    public Task<(bool ok, string msg, object? data)> CrearMesasAsync(int cuantas, string prefijo, string? zona) =>
        RespuestaApi.LeerAsync<object>(() => _http.PostAsJsonAsync("api/cafe/mesas/varias", new { Cuantas = cuantas, Prefijo = prefijo, Zona = zona }));

    public Task<(bool ok, string msg, object? data)> BorrarMesaAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/mesas/{id}"));

    /// <summary>Código QR en PNG (para enseñarlo como imagen data:).</summary>
    public async Task<byte[]?> QrAsync(string texto)
    {
        try
        {
            var r = await _http.GetAsync("api/cafe/qr?texto=" + Uri.EscapeDataString(texto));
            return r.IsSuccessStatusCode ? await r.Content.ReadAsByteArrayAsync() : null;
        }
        catch { return null; }
    }

    public Task<(bool ok, string msg, List<CafeCuentaDto>? data)> GetCuentasAsync() =>
        RespuestaApi.LeerAsync<List<CafeCuentaDto>>(() => _http.GetAsync("api/cafe/cuentas"));

    public Task<(bool ok, string msg, CafeCuentaDto? data)> GetCuentaAsync(int id) =>
        RespuestaApi.LeerAsync<CafeCuentaDto>(() => _http.GetAsync($"api/cafe/cuentas/{id}"));

    public Task<(bool ok, string msg, int data)> AbrirCuentaAsync(CafeCuentaNuevaDto dto) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/cuentas", dto));

    public Task<(bool ok, string msg, object? data)> CambiarCuentaAsync(int id, CafeCuentaCambioDto dto) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync($"api/cafe/cuentas/{id}", dto));

    public Task<(bool ok, string msg, object? data)> AnadirLineaAsync(int cuenta, CafeLineaDto linea) =>
        RespuestaApi.LeerAsync<object>(() => _http.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/lineas", linea));

    public Task<(bool ok, string msg, object? data)> CantidadLineaAsync(int cuenta, int linea, int cantidad) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync($"api/cafe/cuentas/{cuenta}/lineas/{linea}", new CafeCantidadDto { Cantidad = cantidad }));

    public Task<(bool ok, string msg, int data)> EnviarCocinaAsync(int cuenta) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsync($"api/cafe/cuentas/{cuenta}/cocina", null));

    public Task<(bool ok, string msg, CafeCobroResultadoDto? data)> CobrarCuentaAsync(int cuenta, CafeCobroDto dto) =>
        RespuestaApi.LeerAsync<CafeCobroResultadoDto>(() => _http.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/cobrar", dto));

    public Task<(bool ok, string msg, object? data)> AnularCuentaAsync(int cuenta) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/cuentas/{cuenta}"));

    public Task<(bool ok, string msg, decimal data)> PropinasCajaAsync() =>
        RespuestaApi.LeerAsync<decimal>(() => _http.GetAsync("api/cafe/propinas/caja"));

    // ── Cocina ────────────────────────────────────────────────────

    public Task<(bool ok, string msg, List<CafeComandaDto>? data)> GetComandasAsync() =>
        RespuestaApi.LeerAsync<List<CafeComandaDto>>(() => _http.GetAsync("api/cafe/cocina"));

    public Task<(bool ok, string msg, object? data)> EstadoComandaAsync(int id, string estado) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync($"api/cafe/cocina/{id}", new { Estado = estado }));

    // ── Fidelidad ─────────────────────────────────────────────────

    public Task<(bool ok, string msg, List<CafeClienteDto>? data)> BuscarClientesAsync(string? q, int limite = 20) =>
        RespuestaApi.LeerAsync<List<CafeClienteDto>>(() =>
            _http.GetAsync($"api/cafe/clientes?limite={limite}&q={Uri.EscapeDataString(q ?? "")}"));

    public Task<(bool ok, string msg, int data)> GuardarClienteAsync(CafeClienteDto c) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/clientes", c));

    public Task<(bool ok, string msg, object? data)> BorrarClienteAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/clientes/{id}"));

    // ── Ingredientes ──────────────────────────────────────────────

    public Task<(bool ok, string msg, List<CafeIngredienteDto>? data)> GetIngredientesAsync() =>
        RespuestaApi.LeerAsync<List<CafeIngredienteDto>>(() => _http.GetAsync("api/cafe/ingredientes"));

    public Task<(bool ok, string msg, int data)> GuardarIngredienteAsync(CafeIngredienteDto i) =>
        RespuestaApi.LeerAsync<int>(() => _http.PostAsJsonAsync("api/cafe/ingredientes", i));

    public Task<(bool ok, string msg, object? data)> BorrarIngredienteAsync(int id) =>
        RespuestaApi.LeerAsync<object>(() => _http.DeleteAsync($"api/cafe/ingredientes/{id}"));

    public Task<(bool ok, string msg, object? data)> MovimientoStockAsync(CafeStockMovDto m) =>
        RespuestaApi.LeerAsync<object>(() => _http.PostAsJsonAsync("api/cafe/ingredientes/movimiento", m));

    public Task<(bool ok, string msg, List<CafeStockMovFilaDto>? data)> GetMovimientosAsync(int? ingrediente = null, int limite = 100) =>
        RespuestaApi.LeerAsync<List<CafeStockMovFilaDto>>(() =>
            _http.GetAsync($"api/cafe/ingredientes/movimientos?limite={limite}" + (ingrediente is int i ? $"&ingrediente={i}" : "")));

    public Task<(bool ok, string msg, List<CafeRecetaDto>? data)> GetRecetaAsync(int producto) =>
        RespuestaApi.LeerAsync<List<CafeRecetaDto>>(() => _http.GetAsync($"api/cafe/productos/{producto}/receta"));

    public Task<(bool ok, string msg, object? data)> GuardarRecetaAsync(int producto, List<CafeRecetaDto> receta) =>
        RespuestaApi.LeerAsync<object>(() => _http.PutAsJsonAsync($"api/cafe/productos/{producto}/receta", receta));

    // ── Carta pública ─────────────────────────────────────────────

    public Task<(bool ok, string msg, CafeCartaPublicaDto? data)> GetCartaPublicaAsync(string empresa) =>
        RespuestaApi.LeerAsync<CafeCartaPublicaDto>(() => _http.GetAsync($"api/cafe/publica/{Uri.EscapeDataString(empresa)}"));
}
