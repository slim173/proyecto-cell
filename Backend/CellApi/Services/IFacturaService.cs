using CellApi.DTOs;

namespace CellApi.Services;

public interface IFacturaService
{
    Task<IEnumerable<FacturaDto>> GetAllAsync();
    Task<FacturaDto?> GetByIdAsync(int id);
    Task<byte[]> DescargarPdfAsync(int id, string? formato = null);
    /// <summary>La factura con sus líneas (las reconstruye si no se guardaron), para imprimirla.</summary>
    Task<FacturaDto> GetConLineasAsync(int id);
    Task AnularAsync(int id, string motivo);
    Task<CrearFacturaResponseDto> CreateManualAsync(CreateFacturaDto dto);
}
