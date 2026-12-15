using CellApi.Models;

namespace CellApi.Repositories;

public interface IVentaRepository
{
    Task<IEnumerable<Venta>> GetAllAsync();
    Task<Venta?> GetByIdAsync(int id);
    Task<Venta> CreateAsync(Venta venta, List<VentaDetalle> detalles);
    Task MarcarCobradaAsync(int id);
    Task AnularAsync(int id);
    Task MarcarFacturaEnviadaAsync(int id);
}
