using System.Data;
using CellApi.Data;
using CellApi.Models;
using CellApi.Verifactu;
using Dapper;

namespace CellApi.Repositories;

public class FacturaRepository : IFacturaRepository
{
    private readonly DbConnectionFactory _db;

    public FacturaRepository(DbConnectionFactory db) => _db = db;

    // Nombre, NIF y dirección salen de la propia factura (copia congelada al emitirla), no del
    // cliente actual. El email sí es el actual: solo se usa para enviarla.
    private const string SelectBase = @"
        SELECT f.*, c.email AS cliente_email,
               vf.estado AS verifactu_estado, vf.descripcion_error AS verifactu_error, vf.nif_emisor AS verifactu_nif
        FROM facturas f
        JOIN clientes c ON c.id = f.cliente_id
        LEFT JOIN LATERAL (
            SELECT v.estado, v.descripcion_error, v.nif_emisor
            FROM verifactu_registros v WHERE v.factura_id = f.id
            ORDER BY v.id DESC LIMIT 1) vf ON true";

    public async Task<IEnumerable<Factura>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryAsync<Factura>($"{SelectBase} ORDER BY f.fecha_emision DESC, f.numero_factura DESC");
    }

    public async Task<Factura?> GetByIdAsync(int id)
    {
        using var conn = _db.CreateConnection();
        var factura = await conn.QuerySingleOrDefaultAsync<Factura>(
            $"{SelectBase} WHERE f.id = @Id", new { Id = id });
        if (factura != null)
            factura.Lineas = (await conn.QueryAsync<FacturaLinea>(
                "SELECT * FROM factura_lineas WHERE factura_id = @Id ORDER BY id", new { Id = id })).ToList();
        return factura;
    }

    public async Task<Factura?> GetByVentaIdAsync(int ventaId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<Factura>(
            $"{SelectBase} WHERE f.venta_id = @VentaId AND NOT f.anulada ORDER BY f.id DESC", new { VentaId = ventaId });
    }

    public async Task<Factura?> GetByReparacionIdAsync(int reparacionId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<Factura>(
            $"{SelectBase} WHERE f.reparacion_id = @ReparacionId AND NOT f.anulada ORDER BY f.id DESC",
            new { ReparacionId = reparacionId });
    }

    public async Task<int> CreateAsync(Factura f, Cliente? clienteNuevo = null)
    {
        using var conn = _db.CreateConnection();
        using var tx   = conn.BeginTransaction();
        if (clienteNuevo != null)
            f.ClienteId = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO clientes (nombre, apellidos, email, telefono, direccion, nif, activo)
                VALUES (@Nombre, @Apellidos, @Email, @Telefono, @Direccion, @Nif, true)
                RETURNING id", clienteNuevo, tx);
        await InsertarAsync(conn, tx, f);
        tx.Commit();
        return f.Id;
    }

    /// <summary>
    /// Inserta dentro de una transacción ajena. El número se reserva en la misma transacción,
    /// de modo que un error no deja huecos en la numeración.
    /// </summary>
    internal static async Task InsertarAsync(IDbConnection conn, IDbTransaction tx, Factura f)
    {
        f.NumeroFactura = (await conn.ExecuteScalarAsync<string>("SELECT generar_numero_factura()", transaction: tx))!;

        var id = await conn.ExecuteScalarAsync<int?>(@"
            INSERT INTO facturas
                (numero_factura, venta_id, reparacion_id, cliente_id,
                 cliente_nombre, cliente_apellidos, cliente_nif, cliente_direccion,
                 fecha_emision, base_imponible, porcentaje_iva, importe_iva, total, observaciones)
            SELECT @NumeroFactura, @VentaId, @ReparacionId, c.id,
                   CASE WHEN @Manual THEN @ClienteNombre    ELSE c.nombre    END,
                   CASE WHEN @Manual THEN @ClienteApellidos ELSE c.apellidos END,
                   CASE WHEN @Manual THEN @ClienteNif       ELSE c.nif       END,
                   CASE WHEN @Manual THEN @ClienteDireccion
                        ELSE NULLIF(CONCAT_WS(', ', NULLIF(c.direccion, ''), NULLIF(TRIM(CONCAT_WS(' ', c.codigo_postal, c.ciudad)), '')), '') END,
                   @FechaEmision, @BaseImponible, @PorcentajeIva, @ImporteIva, @Total, @Observaciones
            FROM clientes c WHERE c.id = @ClienteId
            RETURNING id", new
        {
            f.NumeroFactura, f.VentaId, f.ReparacionId, f.ClienteId,
            Manual = f.DatosClienteManuales,
            f.ClienteNombre, f.ClienteApellidos, f.ClienteNif, f.ClienteDireccion,
            FechaEmision = f.FechaEmision.Date,
            f.BaseImponible, f.PorcentajeIva, f.ImporteIva, f.Total, f.Observaciones
        }, tx);

        f.Id = id ?? throw new KeyNotFoundException($"Cliente {f.ClienteId} no encontrado.");

        await conn.ExecuteAsync(@"
            INSERT INTO factura_lineas (factura_id, descripcion, cantidad, precio_unitario, subtotal)
            VALUES (@FacturaId, @Descripcion, @Cantidad, @PrecioUnitario, @Subtotal)",
            f.Lineas.Select(l => new { FacturaId = f.Id, l.Descripcion, l.Cantidad, l.PrecioUnitario, l.Subtotal }), tx);

        await VerifactuRepository.RegistrarAltaAsync(conn, tx, f.Id);
    }

    public async Task AnularAsync(int id, string motivo)
    {
        using var conn = _db.CreateConnection();
        using var tx   = conn.BeginTransaction();
        var filas = await conn.ExecuteAsync(
            "UPDATE facturas SET anulada = true, motivo_anulacion = @Motivo WHERE id = @Id AND NOT anulada",
            new { Motivo = motivo, Id = id }, tx);
        if (filas > 0)
            await VerifactuRepository.RegistrarAnulacionAsync(conn, tx, id);
        tx.Commit();
    }
}
