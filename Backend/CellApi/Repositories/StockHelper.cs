using System.Data;
using CellApi.Data;
using Dapper;

namespace CellApi.Repositories;

internal static class StockHelper
{
    /// <summary>
    /// Suma (delta &gt; 0) o resta (delta &lt; 0) stock y lo anota en el kardex, bloqueando el producto
    /// dentro de la transacción para que dos operaciones simultáneas no se pisen.
    /// </summary>
    internal static async Task MoverAsync(IDbConnection conn, IDbTransaction tx,
        int productoId, int delta, string refTipo, int refId, string observaciones)
    {
        var p = await conn.QuerySingleOrDefaultAsync<(string Nombre, int Stock, bool ControlaStock)?>(
            "SELECT nombre, stock, controla_stock FROM productos WHERE id = @Id FOR UPDATE", new { Id = productoId }, tx)
            ?? throw new KeyNotFoundException($"Producto {productoId} no encontrado.");
        if (!p.ControlaStock) return;   // p. ej. un café: no tiene existencias

        var nuevo = p.Stock + delta;
        if (delta < 0 && nuevo < 0)
            throw new InvalidOperationException(
                $"Stock insuficiente para '{p.Nombre}'. Disponible: {p.Stock}, solicitado: {-delta}.");

        await conn.ExecuteAsync(
            "UPDATE productos SET stock = @Stock, fecha_modificacion = NOW() WHERE id = @Id",
            new { Stock = nuevo, Id = productoId }, tx);

        await conn.ExecuteAsync(@"
            INSERT INTO inventario_movimientos
                (producto_id, tipo, cantidad, stock_anterior, stock_posterior,
                 referencia_tipo, referencia_id, observaciones, usuario)
            VALUES
                (@ProductoId, @Tipo, @Cantidad, @Anterior, @Posterior, @RefTipo, @RefId, @Obs, @Usuario)",
            new
            {
                ProductoId = productoId,
                Tipo       = delta < 0 ? "salida" : "entrada",
                Cantidad   = Math.Abs(delta),
                Anterior   = p.Stock,
                Posterior  = nuevo,
                RefTipo    = refTipo,
                RefId      = refId,
                Obs        = observaciones,
                Usuario    = ContextoPeticion.Usuario
            }, tx);
    }
}
