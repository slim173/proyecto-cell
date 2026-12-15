using CellApi.Models;

namespace CellApi.Repositories;

public interface IFacturaRepository
{
    Task<IEnumerable<Factura>> GetAllAsync();
    Task<Factura?> GetByIdAsync(int id);
    /// <summary>Factura vigente (no anulada) de la venta.</summary>
    Task<Factura?> GetByVentaIdAsync(int ventaId);
    /// <summary>Factura vigente (no anulada) de la reparación.</summary>
    Task<Factura?> GetByReparacionIdAsync(int reparacionId);
    /// <summary>Crea la factura con sus líneas y una copia de los datos fiscales del cliente.</summary>
    /// <param name="clienteNuevo">Si se indica, se da de alta en la misma transacción y la factura es suya.</param>
    Task<int> CreateAsync(Factura factura, Cliente? clienteNuevo = null);
    Task AnularAsync(int id, string motivo);
}
