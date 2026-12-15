using System.Data;
using CellApi.Data;
using CellApi.Models;
using Dapper;

namespace CellApi.Repositories;

public interface ICajaRepository
{
    Task<CajaSesion?> GetSesionAbiertaAsync();
    Task<CajaSesion?> GetByIdAsync(int id);
    Task<IEnumerable<CajaSesion>> GetHistorialAsync(int limit = 30);
    Task<int> AbrirSesionAsync(CajaSesion sesion);
    Task CerrarSesionAsync(int id, decimal efectivoCierre, decimal diferencia, string? obs, string? usuario);
    Task<int> AddMovimientoAsync(CajaMovimiento mov);
}

public class CajaRepository : ICajaRepository
{
    private readonly DbConnectionFactory _db;
    public CajaRepository(DbConnectionFactory db) => _db = db;

    public async Task<CajaSesion?> GetSesionAbiertaAsync()
    {
        using var conn = _db.CreateConnection();
        var sesion = await conn.QueryFirstOrDefaultAsync<CajaSesion>(
            "SELECT * FROM caja_sesiones WHERE estado = 'abierta' ORDER BY fecha_apertura DESC LIMIT 1");
        if (sesion != null)
            sesion.Movimientos = (await conn.QueryAsync<CajaMovimiento>(
                "SELECT * FROM caja_movimientos WHERE sesion_id = @Id ORDER BY fecha",
                new { sesion.Id })).ToList();
        return sesion;
    }

    public async Task<CajaSesion?> GetByIdAsync(int id)
    {
        using var conn = _db.CreateConnection();
        var sesion = await conn.QueryFirstOrDefaultAsync<CajaSesion>(
            "SELECT * FROM caja_sesiones WHERE id = @Id", new { Id = id });
        if (sesion != null)
            sesion.Movimientos = (await conn.QueryAsync<CajaMovimiento>(
                "SELECT * FROM caja_movimientos WHERE sesion_id = @Id ORDER BY fecha",
                new { sesion.Id })).ToList();
        return sesion;
    }

    public async Task<IEnumerable<CajaSesion>> GetHistorialAsync(int limit = 30)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryAsync<CajaSesion>(
            "SELECT * FROM caja_sesiones ORDER BY fecha_apertura DESC LIMIT @Limit",
            new { Limit = limit });
    }

    public async Task<int> AbrirSesionAsync(CajaSesion s)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO caja_sesiones
                (numero_sesion, efectivo_apertura, estado, usuario_apertura)
            VALUES
                (generar_numero_sesion_caja(), @EfectivoApertura, 'abierta', @UsuarioApertura)
            RETURNING id", s);
    }

    public async Task CerrarSesionAsync(int id, decimal efectivoCierre, decimal diferencia,
        string? obs, string? usuario)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE caja_sesiones SET
                fecha_cierre    = NOW(),
                efectivo_cierre = @EfectivoCierre,
                diferencia      = @Diferencia,
                estado          = 'cerrada',
                observaciones   = @Obs,
                usuario_cierre  = @Usuario
            WHERE id = @Id",
            new { Id = id, EfectivoCierre = efectivoCierre, Diferencia = diferencia,
                  Obs = obs, Usuario = usuario });
    }

    public async Task<int> AddMovimientoAsync(CajaMovimiento m)
    {
        using var conn = _db.CreateConnection();
        using var tx   = conn.BeginTransaction();
        var id = await InsertarMovimientoAsync(conn, tx, m);
        tx.Commit();
        return id;
    }

    /// <summary>Anota el cobro en la caja abierta. Si no hay caja abierta no hace nada.</summary>
    internal static async Task RegistrarCobroVentaAsync(IDbConnection conn, IDbTransaction tx, Venta v)
    {
        if (await SesionAbiertaIdAsync(conn, tx) is not int sesionId) return;
        await InsertarMovimientoAsync(conn, tx, MovimientoVenta(sesionId, v, "venta", $"Venta {v.NumeroVenta}"));
    }

    /// <summary>
    /// Anota la devolución, solo si el cobro llegó a apuntarse en alguna caja:
    /// si no, la caja quedaría descuadrada por un dinero que nunca constó.
    /// </summary>
    internal static async Task RegistrarDevolucionVentaAsync(IDbConnection conn, IDbTransaction tx, Venta v)
    {
        var apuntada = await conn.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (SELECT 1 FROM caja_movimientos
                           WHERE referencia_tipo = 'venta' AND referencia_id = @Id AND tipo = 'venta')",
            new { v.Id }, tx);
        if (!apuntada || await SesionAbiertaIdAsync(conn, tx) is not int sesionId) return;
        await InsertarMovimientoAsync(conn, tx,
            MovimientoVenta(sesionId, v, "devolucion", $"Anulación venta {v.NumeroVenta}"));
    }

    private static Task<int?> SesionAbiertaIdAsync(IDbConnection conn, IDbTransaction tx) =>
        conn.ExecuteScalarAsync<int?>(
            "SELECT id FROM caja_sesiones WHERE estado = 'abierta' ORDER BY fecha_apertura DESC LIMIT 1 FOR UPDATE",
            transaction: tx);

    private static CajaMovimiento MovimientoVenta(int sesionId, Venta v, string tipo, string concepto) => new()
    {
        SesionId       = sesionId,
        Tipo           = tipo,
        Concepto       = concepto,
        Importe        = v.Total,
        MetodoPago     = v.MetodoPago,
        ReferenciaTipo = "venta",
        ReferenciaId   = v.Id,
        Usuario        = ContextoPeticion.Usuario
    };

    private static async Task<int> InsertarMovimientoAsync(IDbConnection conn, IDbTransaction tx, CajaMovimiento m)
    {
        var id = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO caja_movimientos
                (sesion_id, tipo, concepto, importe, metodo_pago,
                 referencia_tipo, referencia_id, usuario)
            VALUES
                (@SesionId, @Tipo, @Concepto, @Importe, @MetodoPago,
                 @ReferenciaTipo, @ReferenciaId, @Usuario)
            RETURNING id", m, tx);
        await ActualizarTotalesAsync(conn, tx, m.SesionId);
        return id;
    }

    // Entradas y ventas suman; salidas y devoluciones restan, sea cual sea el método de pago
    private static Task ActualizarTotalesAsync(IDbConnection conn, IDbTransaction tx, int sesionId) =>
        conn.ExecuteAsync(@"
            UPDATE caja_sesiones s SET
                total_efectivo = t.efectivo,
                total_tarjeta  = t.tarjeta,
                total_otros    = t.otros
            FROM (
                SELECT COALESCE(SUM(imp) FILTER (WHERE metodo = 'efectivo'), 0)                  AS efectivo,
                       COALESCE(SUM(imp) FILTER (WHERE metodo = 'tarjeta'), 0)                   AS tarjeta,
                       COALESCE(SUM(imp) FILTER (WHERE metodo NOT IN ('efectivo','tarjeta')), 0) AS otros
                FROM (SELECT COALESCE(metodo_pago, 'efectivo') AS metodo,
                             CASE WHEN tipo IN ('salida','devolucion') THEN -importe ELSE importe END AS imp
                      FROM caja_movimientos WHERE sesion_id = @Id) m
            ) t
            WHERE s.id = @Id", new { Id = sesionId }, tx);
}
