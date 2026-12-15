using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CellApi.Data;
using CellApi.Repositories;
using Microsoft.Extensions.Options;

namespace CellApi.Verifactu;

/// <summary>Envía a la AEAT los registros pendientes de la empresa actual (un lote como máximo).</summary>
public class VerifactuEnvio
{
    public const int MaxPorEnvio = 1000;

    // La AEAT fija una espera entre envíos (TiempoEsperaEnvio): se respeta por empresa
    private static readonly ConcurrentDictionary<string, DateTime> _siguienteEnvio = new();

    private readonly VerifactuRepository      _repo;
    private readonly IConfiguracionRepository _config;
    private readonly VerifactuSistemaOptions  _sistema;
    private readonly ILogger<VerifactuEnvio>  _log;

    public VerifactuEnvio(VerifactuRepository repo, IConfiguracionRepository config,
        IOptions<VerifactuSistemaOptions> sistema, ILogger<VerifactuEnvio> log)
    {
        _repo    = repo;
        _config  = config;
        _sistema = sistema.Value;
        _log     = log;
    }

    public static DateTime? SiguienteEnvio(string schema) =>
        _siguienteEnvio.TryGetValue(schema, out var t) && t > DateTime.UtcNow ? t : null;

    /// <summary>Devuelve un texto con el resultado, o null si no había nada que enviar.</summary>
    public async Task<string?> EnviarPendientesAsync(bool ignorarEspera = false, CancellationToken ct = default)
    {
        var cfg = await _config.GetAllAsync();
        if (!VerifactuRepository.EstaActivo(cfg)) return null;

        var schema = ContextoPeticion.Schema;
        var pendientes = await _repo.GetPendientesAsync(MaxPorEnvio);
        if (pendientes.Count == 0) return null;

        if (!ignorarEspera && pendientes.Count < MaxPorEnvio && SiguienteEnvio(schema) != null)
            return null;

        using var cert = CargarCertificado(cfg);
        if (cert == null)
            return "Falta el certificado digital: los registros quedan pendientes de envío.";

        var produccion = VerifactuRepository.EsProduccion(cfg);
        var nif    = pendientes[0].NifEmisor;
        var nombre = pendientes[0].NombreEmisor;
        var xml    = VerifactuXml.CrearEnvio(nif, nombre, pendientes, _sistema);

        string respuestaXml;
        try
        {
            using var handler = new HttpClientHandler();
            handler.ClientCertificates.Add(cert);
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
            using var contenido = new StringContent(xml, Encoding.UTF8, "text/xml");
            using var resp = await http.PostAsync(VerifactuFormato.UrlServicio(produccion), contenido, ct);
            respuestaXml = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode && !respuestaXml.Contains("Envelope"))
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                       or System.Security.Authentication.AuthenticationException)
        {
            _log.LogWarning(ex, "[VeriFactu] {Schema}: error de comunicación con la AEAT", schema);
            await _repo.GuardarFalloEnvioAsync(pendientes.Select(p => p.Id), $"Sin conexión con la AEAT: {ex.Message}");
            _siguienteEnvio[schema] = DateTime.UtcNow.AddSeconds(60);
            return $"Error de comunicación con la AEAT: {ex.Message}";
        }

        VerifactuXml.Respuesta r;
        try { r = VerifactuXml.LeerRespuesta(respuestaXml); }
        catch (Exception ex)
        {
            _log.LogError(ex, "[VeriFactu] {Schema}: respuesta no válida: {Xml}", schema, respuestaXml);
            await _repo.GuardarFalloEnvioAsync(pendientes.Select(p => p.Id), "Respuesta de la AEAT no válida.");
            _siguienteEnvio[schema] = DateTime.UtcNow.AddSeconds(60);
            return "Respuesta de la AEAT no válida.";
        }

        _siguienteEnvio[schema] = DateTime.UtcNow.AddSeconds(Math.Max(r.EsperaSegundos, 1));

        if (r.Fallo != null)
        {
            // Rechazo de todo el envío (certificado no autorizado, XML mal formado…): siguen pendientes
            _log.LogWarning("[VeriFactu] {Schema}: envío rechazado: {Fallo}", schema, r.Fallo);
            await _repo.GuardarFalloEnvioAsync(pendientes.Select(p => p.Id), $"AEAT: {r.Fallo}");
            return $"La AEAT rechazó el envío: {r.Fallo}";
        }

        int ok = 0, errores = 0;
        foreach (var p in pendientes)
        {
            var linea = r.Lineas.FirstOrDefault(l => l.NumSerie == p.NumSerieFactura && l.EsAnulacion == (p.Tipo == "anulacion"))
                     ?? r.Lineas.FirstOrDefault(l => l.NumSerie == p.NumSerieFactura);
            if (linea == null)
            {
                await _repo.GuardarFalloEnvioAsync([p.Id], "La AEAT no devolvió resultado para este registro.");
                continue;
            }

            // 3000 = registro duplicado: ya estaba en la AEAT (p. ej. un reenvío tras perder la respuesta)
            var estado = linea.Estado switch
            {
                "Correcto"          => "correcto",
                "AceptadoConErrores"=> "aceptado_errores",
                _ when linea.Codigo == "3000" => "correcto",
                _                   => "incorrecto",
            };
            if (estado == "incorrecto") errores++; else ok++;
            await _repo.GuardarResultadoAsync(p.Id, estado, r.Csv, linea.Codigo, linea.Descripcion);
        }

        _log.LogInformation("[VeriFactu] {Schema}: enviados {Ok} correctos, {Err} con error (CSV {Csv})",
            schema, ok, errores, r.Csv);
        return $"Enviados {ok + errores} registros: {ok} aceptados, {errores} rechazados.";
    }

    public static X509Certificate2? CargarCertificado(IReadOnlyDictionary<string, string> cfg)
    {
        var b64 = cfg.GetValueOrDefault(VerifactuRepository.Claves.Certificado, "");
        if (string.IsNullOrWhiteSpace(b64)) return null;
        return CargarCertificado(Convert.FromBase64String(b64), cfg.GetValueOrDefault(VerifactuRepository.Claves.CertPassword, ""));
    }

    public static X509Certificate2 CargarCertificado(byte[] pfx, string password)
    {
        // En Linux la clave puede vivir solo en memoria; en Windows el canal TLS necesita un almacén de claves
        var flags = OperatingSystem.IsWindows()
            ? X509KeyStorageFlags.UserKeySet
            : X509KeyStorageFlags.EphemeralKeySet;
        return new X509Certificate2(pfx, password, flags);
    }
}

/// <summary>Cada minuto, envía los registros pendientes de todas las empresas con VeriFactu activado.</summary>
public class VerifactuEnvioHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<VerifactuEnvioHostedService> _log;

    public VerifactuEnvioHostedService(IServiceScopeFactory scopes, ILogger<VerifactuEnvioHostedService> log)
    {
        _scopes = scopes;
        _log    = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                List<string> schemas;
                using (var scope = _scopes.CreateScope())
                    schemas = (await scope.ServiceProvider.GetRequiredService<IEmpresaTenantRepository>().GetAllAsync())
                        .Where(e => e.Activa).Select(e => e.SchemaName).ToList();

                foreach (var schema in schemas)
                {
                    ContextoPeticion.Schema = schema;
                    try
                    {
                        using var scope = _scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<VerifactuEnvio>().EnviarPendientesAsync(ct: ct);
                    }
                    catch (Exception ex) { _log.LogError(ex, "[VeriFactu] Error enviando los registros de {Schema}", schema); }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _log.LogError(ex, "[VeriFactu] Error en el envío periódico");
            }
            await Task.Delay(TimeSpan.FromSeconds(60), ct);
        }
    }
}
