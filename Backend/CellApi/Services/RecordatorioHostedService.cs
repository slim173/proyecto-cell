using static CellApi.Services.Textos;
using CellApi.Data;
using CellApi.Repositories;
using CellApi.Security;

namespace CellApi.Services;

public class RecordatorioHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<RecordatorioHostedService> _log;

    public RecordatorioHostedService(IServiceScopeFactory scopes,
        ILogger<RecordatorioHostedService> log)
    {
        _scopes = scopes;
        _log    = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var schema in await EmpresasActivasAsync())
                {
                    ContextoPeticion.Schema = schema;
                    try { await ProcesarRecordatorios(); }
                    catch (Exception ex) { _log.LogError(ex, "Error en los recordatorios de {Schema}", schema); }
                }
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Error en RecordatorioHostedService");
            }
            // Revisar cada 6 horas
            await Task.Delay(TimeSpan.FromHours(6), ct);
        }
    }

    private async Task<List<string>> EmpresasActivasAsync()
    {
        using var scope = _scopes.CreateScope();
        var empresas = await scope.ServiceProvider.GetRequiredService<IEmpresaTenantRepository>().GetAllAsync();
        return empresas.Where(e => e.Activa).Select(e => e.SchemaName).ToList();
    }

    private async Task ProcesarRecordatorios()
    {
        using var scope = _scopes.CreateScope();
        var enlaces = scope.ServiceProvider.GetRequiredService<EnlacesPublicos>();
        var repo    = scope.ServiceProvider.GetRequiredService<IReparacionRepository>();
        var email   = scope.ServiceProvider.GetRequiredService<IEmailService>();
        var wa      = scope.ServiceProvider.GetRequiredService<IWhatsAppService>();
        var config  = scope.ServiceProvider.GetRequiredService<IConfiguracionRepository>();
        var cliente = scope.ServiceProvider.GetRequiredService<IClienteRepository>();

        var cfg = await config.GetAllAsync();
        Textos.Usar(cfg);   // emails y WhatsApp en el idioma de la empresa
        if (!bool.TryParse(cfg.GetValueOrDefault("recordatorio_activo", "true"), out var activo) || !activo)
            return;

        if (!int.TryParse(cfg.GetValueOrDefault("recordatorio_dias", "3"), out var dias))
            dias = 3;

        var empresa    = cfg.GetValueOrDefault("empresa_nombre",   "CellShop");
        var tel        = cfg.GetValueOrDefault("empresa_telefono", "");
        var urlPublica = cfg.GetValueOrDefault("empresa_url_publica", "").TrimEnd('/');

        var pendientes = await repo.GetReparadasSinRecogerAsync(dias);
        foreach (var rep in pendientes)
        {
            try
            {
                var cl = await cliente.GetByIdAsync(rep.ClienteId);
                if (cl == null) continue;

                var asunto = F("Su reparación {0} está lista para recoger — {1}", rep.NumeroOrden, empresa);
                var cuerpo = $@"
                    <h2>{F("Su dispositivo está listo, {0}", cl.Nombre)}</h2>
                    <p>{F("Su reparación {0} ha sido completada y está esperando ser recogida en nuestra tienda.", $"<strong>{rep.NumeroOrden}</strong>")}</p>
                    <p><strong>{T("Dispositivo:")}</strong> {T(rep.Dispositivo)} {rep.Marca} {rep.Modelo}</p>
                    {(rep.Total.HasValue ? $"<p><strong>{T("Importe a pagar:")}</strong> {rep.Total:F2} €</p>" : "")}
                    <p>{T("Nuestro horario: lunes a viernes 10:00–14:00 y 16:00–20:00")}</p>
                    {(string.IsNullOrEmpty(tel) ? "" : $"<p>{T("Teléfono:")} {tel}</p>")}
                    <p>{T("Un saludo,")}<br/>{empresa}</p>";

                if (!string.IsNullOrEmpty(cl.Email))
                    await email.SendAsync(cl.Email, asunto, cuerpo,
                        "recordatorio_recogida", "reparacion", rep.Id);

                var importeWa = rep.Total.HasValue      ? ". " + F("Total: {0}€", rep.Total.Value.ToString("F2"))
                             : rep.PrecioEstimado.HasValue ? ". " + F("Presupuesto: {0}€", rep.PrecioEstimado.Value.ToString("F2"))
                             : "";
                var linkPortal = string.IsNullOrEmpty(urlPublica) ? "" : "\n🔗 " + T("Ver estado:") + $" {urlPublica}/portal/reparacion/{rep.Id}?t={enlaces.Crear(EnlacesPublicos.Reparacion, rep.Id)}";
                var msg = F("Hola {0}, su {1} {2} está listo para recoger (Orden: {3})", cl.Nombre, T(rep.Dispositivo), rep.Marca, rep.NumeroOrden) +
                          $"{importeWa}." +
                          $" — {empresa}" +
                          (string.IsNullOrEmpty(tel) ? "" : $" {tel}") +
                          linkPortal;

                if (!string.IsNullOrEmpty(cl.Telefono))
                    await wa.SendAsync(cl.Telefono, msg);

                await repo.MarcarRecordatorioEnviadoAsync(rep.Id);
                _log.LogInformation("Recordatorio enviado para reparación {NumeroOrden}", rep.NumeroOrden);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Error enviando recordatorio para reparación {Id}", rep.Id);
            }
        }
    }
}
