using System.Globalization;
using System.Text;
using CellApi.Data;
using CellApi.DTOs;
using CellApi.Mappings;
using CellApi.Repositories;
using CellApi.Security;
using CellApi.Services;
using CellApi.Settings;
using Dapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using QuestPDF.Infrastructure;

// Fijar directorio de trabajo al del exe (necesario para Windows Service)
Environment.CurrentDirectory = AppContext.BaseDirectory;

// ── Garantizar que wwwroot existe ANTES de builder.Build() ──────
var webRootPreBuild = Path.Combine(AppContext.BaseDirectory, "wwwroot");
Directory.CreateDirectory(webRootPreBuild);

// Importes y fechas en formato español también en los contenedores Linux, que arrancan sin idioma
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("es-ES");

Console.WriteLine("[Startup] Iniciando CellApi...");

// garantiza WebRootPath != null
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = webRootPreBuild });
if (OperatingSystem.IsWindows())
    builder.Host.UseWindowsService();

// ── DataProtection: usar /tmp para evitar cuelgue en containers ─
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo("/tmp/dp-keys"));

// ── Dapper: mapeo automático snake_case → PascalCase ────────────
DefaultTypeMap.MatchNamesWithUnderscores = true;

// ── QuestPDF: licencia Community (gratuita) ──────────────────────
QuestPDF.Settings.License = LicenseType.Community;
// Fuente con letras árabes para los documentos en árabe (los contenedores Linux no traen fuentes)
foreach (var ttf in Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Fonts"))
             ? Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fonts"), "*.ttf") : [])
    using (var f = File.OpenRead(ttf)) QuestPDF.Drawing.FontManager.RegisterFont(f);

// ── Configuración local (fuera de git): contraseña de la BD en desarrollo ──
builder.Configuration
    .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json"), optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

// ── Esperar a PostgreSQL (al encender el equipo puede ir por detrás) ──
await EsperaBaseDatos.EsperarAsync(builder.Configuration.GetConnectionString("DefaultConnection")!);

// ── JWT Authentication ───────────────────────────────────────────
var jwtKey = await ClaveJwt.ResolverAsync(
    builder.Configuration["Jwt:Key"], builder.Configuration.GetConnectionString("DefaultConnection")!);
builder.Configuration["Jwt:Key"] = jwtKey;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer           = true,
            ValidateAudience         = true,
            ValidateLifetime         = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer              = builder.Configuration["Jwt:Issuer"],
            ValidAudience            = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew                = TimeSpan.Zero
        };
        // Un usuario o empresa desactivados pierden el acceso enseguida, sin esperar a que caduque su token
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async ctx =>
            {
                var username = ctx.Principal?.Identity?.Name ?? "";
                var cache    = ctx.HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
                var usuario  = await cache.GetOrCreateAsync("sesion:" + username, e =>
                {
                    e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
                    return ctx.HttpContext.RequestServices.GetRequiredService<IUsuarioRepository>()
                        .GetByUsernameAsync(username);
                });
                if (usuario == null
                    || !ctx.Principal!.IsInRole(usuario.Rol)
                    || ctx.Principal.FindFirst("schema")?.Value != usuario.SchemaName)
                    ctx.Fail("La sesión ya no es válida.");
            }
        };
    });

builder.Services.AddAuthorization();

// ── Controllers + Swagger ────────────────────────────────────────
// Los errores de validación llegan al frontend con el mismo formato que los demás
builder.Services.AddControllers().ConfigureApiBehaviorOptions(o =>
    o.InvalidModelStateResponseFactory = ctx => new BadRequestObjectResult(ApiResponse.Fail(
        ctx.ModelState.Values.SelectMany(v => v.Errors)
            .Select(e => string.IsNullOrEmpty(e.ErrorMessage) ? "Datos no válidos." : e.ErrorMessage).ToList())));
// Página pública: pocas citas y mensajes por hora desde una misma dirección (contra spam y robots)
builder.Services.AddRateLimiter(o =>
{
    var porHora = builder.Configuration.GetValue("WebPublica:EnviosPorHora", 10);
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("web-publica", ctx => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        IpCliente(ctx),
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
        {
            PermitLimit = porHora, Window = TimeSpan.FromHours(1), QueueLimit = 0
        }));
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(
            ApiResponse.Fail("Has enviado demasiadas solicitudes. Inténtalo más tarde o llámanos."), ct);
    };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title       = "CellShop ERP API",
        Version     = "v1",
        Description = "API REST para el sistema ERP de tienda de reparación de celulares (España)"
    });

    // JWT en Swagger
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name         = "Authorization",
        Type         = SecuritySchemeType.Http,
        Scheme       = "bearer",
        BearerFormat = "JWT",
        In           = ParameterLocation.Header,
        Description  = "Ingresa el token JWT. Ejemplo: Bearer {token}"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// ── CORS (permite cualquier origen — JWT protege los endpoints) ──
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
        policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

// ── Configuración tipada ─────────────────────────────────────────
builder.Services.Configure<EmailSettings>(
    builder.Configuration.GetSection("EmailSettings"));

// ── Seguridad: enlaces firmados y límite de intentos de login ────
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<EnlacesPublicos>();
builder.Services.AddSingleton<LimiteLogin>();

// ── Infraestructura de datos ─────────────────────────────────────
builder.Services.AddSingleton<DbConnectionFactory>();

// ── Mapeo modelo ↔ DTO ───────────────────────────────────────────
builder.Services.AddSingleton<IMapper, Mapeador>();

// ── Repositories ─────────────────────────────────────────────────
builder.Services.AddScoped<IClienteRepository,       ClienteRepository>();
builder.Services.AddScoped<IProductoRepository,      ProductoRepository>();
builder.Services.AddScoped<IVentaRepository,         VentaRepository>();
builder.Services.AddScoped<IReparacionRepository,    ReparacionRepository>();
builder.Services.AddScoped<ICompraRepository,        CompraRepository>();
builder.Services.AddScoped<IInventarioRepository,    InventarioRepository>();
builder.Services.AddScoped<IFacturaRepository,       FacturaRepository>();
builder.Services.AddScoped<IEmailLogRepository,      EmailLogRepository>();
builder.Services.AddScoped<IConfiguracionRepository, ConfiguracionRepository>();
builder.Services.AddScoped<IUsuarioRepository,       UsuarioRepository>();
builder.Services.AddScoped<IGarantiaRepository,      GarantiaRepository>();
builder.Services.AddScoped<ICajaRepository,          CajaRepository>();
builder.Services.AddScoped<ICitaRepository,          CitaRepository>();
builder.Services.AddScoped<IEmpresaTenantRepository, EmpresaTenantRepository>();
builder.Services.AddScoped<IWebRepository,          WebRepository>();
builder.Services.AddScoped<IWebImagenRepository,    WebImagenRepository>();
builder.Services.AddScoped<CafeRepository>();
builder.Services.AddScoped<CafeExtrasRepository>();
builder.Services.AddScoped<CellApi.Services.CafeCobroService>();

// ── Services ─────────────────────────────────────────────────────
builder.Services.AddScoped<IClienteService,    ClienteService>();
builder.Services.AddScoped<IProductoService,   ProductoService>();
builder.Services.AddScoped<IVentaService,      VentaService>();
builder.Services.AddScoped<IReparacionService, ReparacionService>();
builder.Services.AddScoped<ICompraService,     CompraService>();
builder.Services.AddScoped<IInventarioService, InventarioService>();
builder.Services.AddScoped<IFacturaService,    FacturaService>();
builder.Services.AddScoped<IEmailService,      EmailService>();
builder.Services.AddScoped<IPdfService,        PdfService>();
builder.Services.AddScoped<EscPosService>();
builder.Services.AddScoped<IDashboardService,  DashboardService>();
builder.Services.AddScoped<IAuthService,              AuthService>();
builder.Services.AddScoped<IWhatsAppService,          WhatsAppService>();
builder.Services.AddScoped<ITenantProvisioningService, TenantProvisioningService>();

// ── HttpClient para Twilio (WhatsApp) ────────────────────────────
builder.Services.AddHttpClient("twilio");

// ── Hosted Services ──────────────────────────────────────────────
builder.Services.AddHostedService<RecordatorioHostedService>();

// VeriFactu: registros encadenados y envío a la AEAT
builder.Services.Configure<CellApi.Verifactu.VerifactuSistemaOptions>(builder.Configuration.GetSection("Verifactu"));
builder.Services.AddScoped<CellApi.Verifactu.VerifactuRepository>();
builder.Services.AddScoped<CellApi.Verifactu.VerifactuEnvio>();
builder.Services.AddHostedService<CellApi.Verifactu.VerifactuEnvioHostedService>();

// ── Logging ──────────────────────────────────────────────────────
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

var app = builder.Build();

// ── Crear directorios necesarios ─────────────────────────────────
var wwwroot = app.Environment.WebRootPath!;  // garantizado no-null gracias a UseWebRoot()
Directory.CreateDirectory(Path.Combine(wwwroot, "reparaciones"));
Directory.CreateDirectory(Path.Combine(wwwroot, "logos"));

// ── Middleware pipeline ──────────────────────────────────────────
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "CellShop ERP API v1");
        c.RoutePrefix = "swagger";
    });
}

// ── Migraciones automáticas de BD ───────────────────────────────
await DbMigrator.RunAsync(
    app.Services.GetRequiredService<DbConnectionFactory>(),
    app.Services.GetRequiredService<ILogger<Program>>());

app.UseCors("AllowAll");

// Los PDF de facturas antiguos siguen en wwwroot/facturas con nombres previsibles: no se sirven
app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/facturas"),
    rama => rama.Run(ctx => { ctx.Response.StatusCode = 404; return Task.CompletedTask; }));
app.UseStaticFiles();
app.UseAuthentication();
// Fija la empresa y el usuario de la petición para las consultas a BD
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true)
    {
        ContextoPeticion.Schema  = ctx.User.FindFirst("schema")?.Value ?? ContextoPeticion.SchemaRaiz;
        ContextoPeticion.Usuario = ctx.User.Identity.Name ?? "sistema";
    }
    // Documentos y emails en el idioma de la empresa
    Textos.Usar(await Textos.IdiomaDeEmpresaAsync(ctx.RequestServices));
    await next();
});
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();

try
{
    app.Run();
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[FATAL] {ex}");
    throw;
}

/// <summary>
/// IP del visitante. En Railway la petición llega por un proxy que añade la IP real al final de
/// X-Forwarded-For (lo anterior lo puede escribir el propio cliente).
/// </summary>
static string IpCliente(HttpContext ctx)
{
    var reenviada = ctx.Request.Headers["X-Forwarded-For"].ToString();
    if (!string.IsNullOrWhiteSpace(reenviada))
        return reenviada.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "?";
    return ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
}

public partial class Program;
