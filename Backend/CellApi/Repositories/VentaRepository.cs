using CellApi.Data;
using CellApi.Models;
using Dapper;
using System.Data;

namespace CellApi.Repositories;

public class VentaRepository : IVentaRepository
{
    private readonly DbConnectionFactory _db;

    public VentaRepository(DbConnectionFactory db) => _db = db;

    public async Task<IEnumerable<Venta>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        const string sql = @"
            SELECT v.*,
                   c.nombre          AS cliente_nombre,
                   c.apellidos       AS cliente_apellidos,
                   c.email           AS cliente_email,
                   c.nif             AS cliente_nif,
                   c.telefono        AS cliente_telefono,
                   f.numero_factura
            FROM ventas v
            JOIN clientes c ON c.id = v.cliente_id
            LEFT JOIN facturas f ON f.venta_id = v.id AND NOT f.anulada
            ORDER BY v.fecha DESC";
        return await conn.QueryAsync<Venta>(sql);
    }

    public async Task<Venta?> GetByIdAsync(int id)
    {
        using var conn = _db.CreateConnection();
        const string sqlVenta = @"
            SELECT v.*,
                   c.nombre          AS cliente_nombre,
                   c.apellidos       AS cliente_apellidos,
                   c.email           AS cliente_email,
                   c.nif             AS cliente_nif,
                   f.numero_factura
            FROM ventas v
            JOIN clientes c ON c.id = v.cliente_id
            LEFT JOIN facturas f ON f.venta_id = v.id AND NOT f.anulada
            WHERE v.id = @Id";

        var venta = await conn.QuerySingleOrDefaultAsync<Venta>(sqlVenta, new { Id = id });
        if (venta == null) return null;

        var detalles = await conn.QueryAsync<VentaDetalle>(
            @"SELECT d.*, p.nombre AS producto_nombre
              FROM venta_detalles d LEFT JOIN productos p ON p.id = d.producto_id
              WHERE d.venta_id = @VentaId ORDER BY d.id",
            new { VentaId = id });

        venta.Detalles = detalles.ToList();
        return venta;
    }

    /// <summary>
    /// Registra venta, líneas, stock, factura y caja en una sola transacción: o se guarda todo o nada.
    /// </summary>
    public async Task<Venta> CreateAsync(Venta venta, List<VentaDetalle> detalles)
    {
        using var conn = _db.CreateConnection();
        using var tx   = conn.BeginTransaction();

        venta.NumeroVenta = (await conn.ExecuteScalarAsync<string>(
            "SELECT generar_numero_venta()", transaction: tx))!;

        var creada = await conn.QuerySingleAsync<(int Id, DateTime Fecha)>(@"
            INSERT INTO ventas
                (numero_venta, cliente_id, base_imponible, porcentaje_iva, importe_iva, total,
                 descuento, tipo_descuento, estado, metodo_pago, observaciones, usuario)
            VALUES
                (@NumeroVenta, @ClienteId, @BaseImponible, @PorcentajeIva, @ImporteIva, @Total,
                 @Descuento, @TipoDescuento, @Estado, @MetodoPago, @Observaciones, @Usuario)
            RETURNING id, fecha",
            new
            {
                venta.NumeroVenta, venta.ClienteId, venta.BaseImponible, venta.PorcentajeIva, venta.ImporteIva,
                venta.Total, venta.Descuento, venta.TipoDescuento, venta.Estado, venta.MetodoPago,
                venta.Observaciones, Usuario = ContextoPeticion.Usuario,
            }, tx);
        (venta.Id, venta.Fecha) = creada;
        venta.Detalles = detalles;

        foreach (var d in detalles)
        {
            d.VentaId = venta.Id;
            d.Id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO venta_detalles
                    (venta_id, producto_id, descripcion, cantidad, precio_unitario, subtotal, importe_con_iva)
                VALUES
                    (@VentaId, @ProductoId, @Descripcion, @Cantidad, @PrecioUnitario, @Subtotal, @ImporteConIva)
                RETURNING id", d, tx);

            if (d.ProductoId.HasValue)
                await StockHelper.MoverAsync(conn, tx, d.ProductoId.Value, -d.Cantidad,
                    "venta", venta.Id, $"Venta {venta.NumeroVenta}");
        }

        var factura = venta.CrearFactura();
        await FacturaRepository.InsertarAsync(conn, tx, factura);
        venta.NumeroFactura = factura.NumeroFactura;

        if (venta.Estado == "cobrada")
            await CajaRepository.RegistrarCobroVentaAsync(conn, tx, venta);

        tx.Commit();
        return venta;
    }

    public async Task MarcarCobradaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        using var tx   = conn.BeginTransaction();
        var venta = await BloquearAsync(conn, tx, id);
        if (venta.Estado != "pendiente")
            throw new InvalidOperationException($"La venta está {venta.Estado} y no se puede marcar como cobrada.");

        await CambiarEstadoAsync(conn, tx, id, "cobrada");
        await CajaRepository.RegistrarCobroVentaAsync(conn, tx, venta);
        tx.Commit();
    }

    /// <summary>Anula la venta: devuelve el stock, anula su factura y saca el importe de la caja.</summary>
    public async Task AnularAsync(int id)
    {
        using var conn = _db.CreateConnection();
        using var tx   = conn.BeginTransaction();
        var venta = await BloquearAsync(conn, tx, id);
        if (venta.Estado == "anulada")
            throw new InvalidOperationException("La venta ya está anulada.");

        await CambiarEstadoAsync(conn, tx, id, "anulada");

        var lineas = await conn.QueryAsync<VentaDetalle>(
            "SELECT * FROM venta_detalles WHERE venta_id = @Id AND producto_id IS NOT NULL", new { Id = id }, tx);
        foreach (var d in lineas)
            await StockHelper.MoverAsync(conn, tx, d.ProductoId!.Value, d.Cantidad,
                "venta", id, $"Anulación venta {venta.NumeroVenta}");

        var facturasAnuladas = await conn.QueryAsync<int>(@"
            UPDATE facturas SET anulada = true, motivo_anulacion = @Motivo
            WHERE venta_id = @Id AND NOT anulada
            RETURNING id",
            new { Id = id, Motivo = $"Anulación de la venta {venta.NumeroVenta}" }, tx);
        foreach (var facturaId in facturasAnuladas)
            await Verifactu.VerifactuRepository.RegistrarAnulacionAsync(conn, tx, facturaId);

        if (venta.Estado == "cobrada")
            await CajaRepository.RegistrarDevolucionVentaAsync(conn, tx, venta);
        tx.Commit();
    }

    private static async Task<Venta> BloquearAsync(IDbConnection conn, IDbTransaction tx, int id) =>
        await conn.QuerySingleOrDefaultAsync<Venta>(
            "SELECT * FROM ventas WHERE id = @Id FOR UPDATE", new { Id = id }, tx)
        ?? throw new KeyNotFoundException($"Venta {id} no encontrada.");

    private static Task CambiarEstadoAsync(IDbConnection conn, IDbTransaction tx, int id, string estado) =>
        conn.ExecuteAsync(
            "UPDATE ventas SET estado = @Estado, fecha_modificacion = NOW() WHERE id = @Id",
            new { Estado = estado, Id = id }, tx);

    public async Task MarcarFacturaEnviadaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE ventas SET factura_enviada = true, fecha_modificacion = NOW() WHERE id = @Id",
            new { Id = id });
    }
}
