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
    Task<int> CreateAsync(Factura factura);
    Task AnularAsync(int id, string motivo);
}
