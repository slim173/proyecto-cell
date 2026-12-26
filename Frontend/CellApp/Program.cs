using System.Globalization;
using CellApp.Handlers;
using CellApp.Services;
using Microsoft.AspNetCore.DataProtection;

// Fijar directorio de trabajo al del exe (necesario para Windows Service)
Environment.CurrentDirectory = AppContext.BaseDirectory;

// Importes y fechas en formato español también en los contenedores Linux, que arrancan sin idioma
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("es-ES");

Console.WriteLine($"[Startup] PORT={Environment.GetEnvironmentVariable("PORT")} | HTTP_PORTS={Environment.GetEnvironmentVariable("HTTP_PORTS")} | ASPNETCORE_URLS={Environment.GetEnvironmentVariable("ASPNETCORE_URLS")}");

var builder = WebApplication.CreateBuilder(args);
if (OperatingSystem.IsWindows())
    builder.Host.UseWindowsService();

// ── DataProtection: usar /tmp para evitar cuelgue en containers ─
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo("/tmp/dp-keys"));

// ── Blazor Server ────────────────────────────────────────────────
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// ── Auth State (scoped por circuit Blazor) ───────────────────────
builder.Services.AddScoped<AuthStateService>();

// ── Idiomas: textos traducidos (compartidos) e idioma de cada sesión ─
builder.Services.AddSingleton<Traducciones>();
builder.Services.AddScoped<IdiomaService>();
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, CulturaCircuitHandler>();

// ── Auth Header Handler (agrega JWT a peticiones HTTP) ───────────
builder.Services.AddScoped<AuthHeaderHandler>();

// ── HttpClient con handler de autenticación ──────────────────────
var apiBase = builder.Configuration["ApiBaseUrl"] ?? "http://localhost:5000";
builder.Services.AddScoped(sp =>
{
    var authHandler     = sp.GetRequiredService<AuthHeaderHandler>();
    authHandler.InnerHandler = new HttpClientHandler();
    return new HttpClient(authHandler)
    {
        BaseAddress = new Uri(apiBase)
    };
});

// ── Servicios de la aplicación ───────────────────────────────────
builder.Services.AddScoped<AuthApiService>();
builder.Services.AddScoped<WebApiService>();
builder.Services.AddScoped<ClienteApiService>();
builder.Services.AddScoped<ProductoApiService>();
builder.Services.AddScoped<VentaApiService>();
builder.Services.AddScoped<ReparacionApiService>();
builder.Services.AddScoped<CompraApiService>();
builder.Services.AddScoped<InventarioApiService>();
builder.Services.AddScoped<FacturaApiService>();
builder.Services.AddScoped<DashboardApiService>();
builder.Services.AddScoped<NotificacionService>();
builder.Services.AddScoped<UsuarioApiService>();
builder.Services.AddScoped<EmpresaApiService>();
builder.Services.AddScoped<VerifactuApiService>();
builder.Services.AddScoped<GarantiaApiService>();
builder.Services.AddScoped<CajaApiService>();
builder.Services.AddScoped<CafeApiService>();
builder.Services.AddScoped<CitaApiService>();
builder.Services.AddScoped<EmpresaTenantApiService>();
builder.Services.AddScoped<AppStateService>();
builder.Services.AddScoped<WhatsAppApiService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.UseAntiforgery();

app.MapGet("/health", () => "OK");

app.MapRazorComponents<CellApp.Components.App>()
    .AddInteractiveServerRenderMode();

app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine("[READY] App escuchando y lista."));
app.Lifetime.ApplicationStopping.Register(() =>
    Console.WriteLine("[STOPPING] App recibió señal de parada."));

try
{
    app.Run();
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[FATAL] {ex}");
    throw;
}
