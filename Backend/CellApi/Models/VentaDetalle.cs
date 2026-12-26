namespace CellApi.Models;

public class VentaDetalle
{
    public int Id { get; set; }
    public int VentaId { get; set; }
    public int? ProductoId { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal Subtotal { get; set; }
    /// <summary>Importe de la línea con IVA incluido (ventas de la cafetería, cuyos precios ya llevan IVA).</summary>
    public decimal? ImporteConIva { get; set; }
    /// <summary>Nombre actual del producto (solo lectura; para separar las opciones en el ticket).</summary>
    public string? ProductoNombre { get; set; }
}
