using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

// Cada ApiFixture arranca la API con su propia base de datos, pero la conexión se pasa por variables de
// entorno del proceso: dos clases de pruebas a la vez se pisarían.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CellApi.Tests;

/// <summary>
/// Arranca la API contra una base de datos temporal, creada vacía y borrada al terminar.
/// Requiere la variable TEST_PG con una conexión a un servidor PostgreSQL, por ejemplo:
/// Host=localhost;Username=postgres;Password=...
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string AdminPassword = "clave-de-prueba";

    private readonly string _bd = "cellshop_test_" + Guid.NewGuid().ToString("N")[..12];
    private string _servidor = "";
    private WebApplicationFactory<Program> _app = null!;

    public HttpClient Anonimo { get; private set; } = null!;
    public HttpClient Raiz    { get; private set; } = null!;
    /// <summary>Administrador de una segunda empresa.</summary>
    public HttpClient Otra    { get; private set; } = null!;

    public string Conexion => new NpgsqlConnectionStringBuilder(_servidor) { Database = _bd }.ConnectionString;

    public async Task InitializeAsync()
    {
        _servidor = Environment.GetEnvironmentVariable("TEST_PG")
            ?? throw new InvalidOperationException("Define TEST_PG con la conexión a un PostgreSQL de pruebas.");
        await using (var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_servidor) { Database = "postgres" }.ConnectionString))
            await c.ExecuteAsync($"CREATE DATABASE {_bd}");

        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", Conexion);
        Environment.SetEnvironmentVariable("ADMIN_PASSWORD", AdminPassword);

        _app    = new WebApplicationFactory<Program>();
        Anonimo = _app.CreateClient();
        Raiz    = await LoginAsync("admin", AdminPassword);

        var r = await Raiz.PostAsJsonAsync("api/empresas-tenant", new
        {
            Nombre = "Móviles Ñandú", AdminUsername = "Jefe2", AdminPassword, AdminEmail = "jefe2@example.com"
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        Otra = await LoginAsync("jefe2", AdminPassword);
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_servidor) { Database = "postgres" }.ConnectionString);
        await c.ExecuteAsync($"DROP DATABASE IF EXISTS {_bd} WITH (FORCE)");
    }

    public async Task<HttpClient> LoginAsync(string usuario, string password)
    {
        var datos  = await Anonimo.PostAsJsonAsync("api/auth/login", new { Username = usuario, Password = password }).DatosAsync();
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", datos.GetProperty("token").GetString());
        return client;
    }

    public async Task<T?> SqlAsync<T>(string sql)
    {
        await using var c = new NpgsqlConnection(Conexion);
        return await c.ExecuteScalarAsync<T>(sql);
    }

    public async Task<int> CrearClienteAsync(HttpClient api, string nombre = "Ana") =>
        (await api.PostAsJsonAsync("api/clientes",
            new { Nombre = nombre, Apellidos = "Pérez", Nif = "12345678Z", Email = $"{Guid.NewGuid():N}@example.com" })
            .DatosAsync()).GetProperty("id").GetInt32();

    public async Task<int> CrearProductoAsync(HttpClient api, int stock, decimal precio = 10m) =>
        (await api.PostAsJsonAsync("api/productos",
            new { Codigo = Guid.NewGuid().ToString("N")[..10], Nombre = "Funda", PrecioVenta = precio, Costo = 1, Stock = stock })
            .DatosAsync()).GetProperty("id").GetInt32();

    public async Task<int> StockAsync(HttpClient api, int producto) =>
        (await api.DatosAsync($"api/productos/{producto}")).GetProperty("stock").GetInt32();

    public Task<HttpResponseMessage> VenderAsync(HttpClient api, int cliente, int producto, int cantidad, decimal descuento = 0) =>
        api.PostAsJsonAsync("api/ventas", new
        {
            ClienteId = cliente, MetodoPago = "efectivo", Descuento = descuento,
            Detalles  = new[] { new { ProductoId = producto, Descripcion = "Funda", Cantidad = cantidad, PrecioUnitario = 10m } }
        });
}

public static class HttpExtensions
{
    public static async Task<JsonElement> DatosAsync(this Task<HttpResponseMessage> peticion)
    {
        var r     = await peticion;
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {texto}");
        return JsonDocument.Parse(texto).RootElement.GetProperty("data");
    }

    public static Task<JsonElement> DatosAsync(this HttpClient api, string url) => api.GetAsync(url).DatosAsync();

    public static decimal Dec(this JsonElement e, string campo) => e.GetProperty(campo).GetDecimal();
}
