using System.Data;
using CellApi.Data;
using CellApi.Models;
using Dapper;

namespace CellApi.Verifactu;

/// <summary>
/// Registros VeriFactu de la empresa actual. Las altas y anulaciones se crean DENTRO de la
/// transacción que emite o anula la factura: si falla el registro, no se emite la factura.
/// </summary>
public class VerifactuRepository
{
    private readonly DbConnectionFactory _db;
    public VerifactuRepository(DbConnectionFactory db) => _db = db;

    public static class Claves
    {
        public const string Activo         = "verifactu_activo";
        public const string Entorno        = "verifactu_entorno";        // pruebas | produccion
        public const string Certificado    = "verifactu_cert";           // .pfx en base64
        public const string CertPassword   = "verifactu_cert_password";
        public const string CertInfo       = "verifactu_cert_info";      // titular y caducidad, para mostrar
    }

    private const string SelectConAnterior = @"
        SELECT r.*,
               a.nif_emisor        AS anterior_nif_emisor,
               a.num_serie_factura AS anterior_num_serie,
               a.fecha_expedicion  AS anterior_fecha_expedicion
        FROM verifactu_registros r
        LEFT JOIN verifactu_registros a ON a.id = r.registro_anterior_id";

    // ── Creación (en la transacción de la factura) ───────────────────

    public static async Task RegistrarAltaAsync(IDbConnection conn, IDbTransaction tx, int facturaId)
    {
        var cfg = await LeerConfigAsync(conn, tx);
        if (!EstaActivo(cfg)) return;

        var nif = cfg.GetValueOrDefault("empresa_cif", "").Trim().ToUpperInvariant();
        if (!VerifactuFormato.NifValido(nif))
            throw new InvalidOperationException(
                "VeriFactu está activado pero el NIF/CIF de la empresa no es válido. Corrígelo en Configuración → Empresa.");

        var f = await conn.QuerySingleAsync<Factura>("SELECT * FROM facturas WHERE id = @Id", new { Id = facturaId }, tx);
        var lineas = (await conn.QueryAsync<string>(
            "SELECT descripcion FROM factura_lineas WHERE factura_id = @Id ORDER BY id", new { Id = facturaId }, tx)).ToList();

        var nifCliente = f.ClienteNif?.Trim().ToUpperInvariant();
        var completa   = VerifactuFormato.NifValido(nifCliente);

        var r = new VerifactuRegistro
        {
            FacturaId            = f.Id,
            Tipo                 = "alta",
            NifEmisor            = nif,
            NombreEmisor         = Recortar(string.IsNullOrWhiteSpace(cfg.GetValueOrDefault("empresa_nombre")) ? nif : cfg["empresa_nombre"].Trim(), 120)!,
            NumSerieFactura      = f.NumeroFactura,
            FechaExpedicion      = f.FechaEmision.Date,
            TipoFactura          = completa ? "F1" : "F2",
            DescripcionOperacion = Recortar(lineas.Count > 0 ? string.Join("; ", lineas) : "Venta / prestación de servicios", 500),
            DestinatarioNombre   = completa ? Recortar($"{f.ClienteNombre} {f.ClienteApellidos}".Trim(), 120) : null,
            DestinatarioNif      = completa ? nifCliente : null,
            PorcentajeIva        = f.PorcentajeIva,
            BaseImponible        = f.BaseImponible,
            CuotaTotal           = f.ImporteIva,
            ImporteTotal         = f.Total,
        };
        await EncadenarEInsertarAsync(conn, tx, r, VerifactuFormato.HuellaAlta);
    }

    public static async Task RegistrarAnulacionAsync(IDbConnection conn, IDbTransaction tx, int facturaId)
    {
        // Solo si la factura se registró en VeriFactu (las anteriores a la activación no)
        var alta = await conn.QueryFirstOrDefaultAsync<VerifactuRegistro>(
            "SELECT * FROM verifactu_registros WHERE factura_id = @Id AND tipo = 'alta' ORDER BY id DESC LIMIT 1",
            new { Id = facturaId }, tx);
        if (alta == null) return;

        var yaAnulada = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM verifactu_registros WHERE factura_id = @Id AND tipo = 'anulacion')",
            new { Id = facturaId }, tx);
        if (yaAnulada) return;

        var r = new VerifactuRegistro
        {
            FacturaId       = facturaId,
            Tipo            = "anulacion",
            NifEmisor       = alta.NifEmisor,
            NombreEmisor    = alta.NombreEmisor,
            NumSerieFactura = alta.NumSerieFactura,
            FechaExpedicion = alta.FechaExpedicion,
        };
        await EncadenarEInsertarAsync(conn, tx, r, VerifactuFormato.HuellaAnulacion);
    }

    private static async Task EncadenarEInsertarAsync(
        IDbConnection conn, IDbTransaction tx, VerifactuRegistro r, Func<VerifactuRegistro, string> huella)
    {
        // Un registro cada vez por empresa: la cadena de huellas no admite dos "siguientes" del mismo anterior
        await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext(current_schema() || ':verifactu'))", transaction: tx);

        var anterior = await conn.QueryFirstOrDefaultAsync<VerifactuRegistro>(
            "SELECT id, huella FROM verifactu_registros ORDER BY id DESC LIMIT 1", transaction: tx);

        r.RegistroAnteriorId = anterior?.Id;
        r.HuellaAnterior     = anterior?.Huella;
        r.FechaHoraHusoGen   = VerifactuFormato.AhoraConHuso();
        r.NumeroInstalacion  = await conn.ExecuteScalarAsync<string>("SELECT current_schema()", transaction: tx) ?? "public";
        r.Huella             = huella(r);

        r.Id = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO verifactu_registros
                (factura_id, tipo, nif_emisor, nombre_emisor, num_serie_factura, fecha_expedicion,
                 tipo_factura, descripcion_operacion, destinatario_nombre, destinatario_nif,
                 porcentaje_iva, base_imponible, cuota_total, importe_total,
                 registro_anterior_id, huella_anterior, fecha_hora_huso_gen, huella, numero_instalacion)
            VALUES
                (@FacturaId, @Tipo, @NifEmisor, @NombreEmisor, @NumSerieFactura, @FechaExpedicion,
                 @TipoFactura, @DescripcionOperacion, @DestinatarioNombre, @DestinatarioNif,
                 @PorcentajeIva, @BaseImponible, @CuotaTotal, @ImporteTotal,
                 @RegistroAnteriorId, @HuellaAnterior, @FechaHoraHusoGen, @Huella, @NumeroInstalacion)
            RETURNING id", r, tx);
    }

    // ── Envío ───────────────────────────────────────────────────────

    public async Task<List<VerifactuRegistro>> GetPendientesAsync(int maximo)
    {
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<VerifactuRegistro>(
            $"{SelectConAnterior} WHERE r.estado = 'pendiente' ORDER BY r.id LIMIT @Max", new { Max = maximo })).ToList();
    }

    public async Task GuardarResultadoAsync(int id, string estado, string? csv, string? codigo, string? descripcion)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE verifactu_registros
            SET estado = @Estado, csv = COALESCE(@Csv, csv), codigo_error = @Codigo,
                descripcion_error = @Descripcion, intentos = intentos + 1, fecha_envio = NOW()
            WHERE id = @Id",
            new { Id = id, Estado = estado, Csv = csv, Codigo = codigo, Descripcion = Recortar(descripcion, 2000) });
    }

    /// <summary>Fallo de comunicación: el registro sigue pendiente y se reintenta.</summary>
    public async Task GuardarFalloEnvioAsync(IEnumerable<int> ids, string error)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE verifactu_registros
            SET descripcion_error = @Error, intentos = intentos + 1, fecha_envio = NOW()
            WHERE id = ANY(@Ids)", new { Ids = ids.ToArray(), Error = Recortar(error, 2000) });
    }

    // ── Consulta ────────────────────────────────────────────────────

    public async Task<List<VerifactuRegistro>> GetUltimosAsync(int maximo, string? estado)
    {
        using var conn = _db.CreateConnection();
        var filtro = string.IsNullOrEmpty(estado) ? "" : "WHERE r.estado = @Estado";
        return (await conn.QueryAsync<VerifactuRegistro>(
            $"{SelectConAnterior} {filtro} ORDER BY r.id DESC LIMIT @Max", new { Max = maximo, Estado = estado })).ToList();
    }

    public async Task<Dictionary<string, int>> ContarPorEstadoAsync()
    {
        using var conn = _db.CreateConnection();
        var filas = await conn.QueryAsync<(string Estado, int Total)>(
            "SELECT estado, COUNT(*)::int FROM verifactu_registros GROUP BY estado");
        return filas.ToDictionary(f => f.Estado, f => f.Total);
    }

    // ── Configuración ───────────────────────────────────────────────

    public static bool EstaActivo(IReadOnlyDictionary<string, string> cfg) =>
        cfg.GetValueOrDefault(Claves.Activo, "false").Equals("true", StringComparison.OrdinalIgnoreCase);

    public static bool EsProduccion(IReadOnlyDictionary<string, string> cfg) =>
        cfg.GetValueOrDefault(Claves.Entorno, "pruebas") == "produccion";

    private static async Task<Dictionary<string, string>> LeerConfigAsync(IDbConnection conn, IDbTransaction tx)
    {
        var filas = await conn.QueryAsync<(string Clave, string? Valor)>(
            "SELECT clave, valor FROM configuracion WHERE clave = ANY(@Claves)",
            new { Claves = new[] { Claves.Activo, "empresa_cif", "empresa_nombre" } }, tx);
        return filas.ToDictionary(f => f.Clave, f => f.Valor ?? "");
    }

    private static string? Recortar(string? s, int max) =>
        s == null ? null : s.Length <= max ? s : s[..max];
}
