namespace CellApi.Models;

public class Venta
{
    public int Id { get; set; }
    public string NumeroVenta { get; set; } = string.Empty;
    public int ClienteId { get; set; }
    public string? ClienteNombre { get; set; }
    public string? ClienteApellidos { get; set; }
    public string? ClienteEmail { get; set; }
    public string? ClienteTelefono { get; set; }
    public string? ClienteNif { get; set; }
    public DateTime Fecha { get; set; }
    public decimal BaseImponible  { get; set; }
    public decimal PorcentajeIva  { get; set; } = 21;
    public decimal ImporteIva     { get; set; }
    public decimal Descuento      { get; set; }
    public string  TipoDescuento  { get; set; } = "importe";
    public decimal Total          { get; set; }
    public string Estado { get; set; } = "pendiente";
    public string? MetodoPago { get; set; }
    public string? Observaciones { get; set; }
    /// <summary>Cafetería: barra, llevar o mesa.</summary>
    public string? Consumo { get; set; }
    /// <summary>Nº de autorización del datáfono (pago con tarjeta).</summary>
    public string? ReferenciaPago { get; set; }
    /// <summary>Cafetería: mesa o cuenta, dinero entregado (efectivo) y propina.</summary>
    public string? Mesa { get; set; }
    public decimal? Entregado { get; set; }
    public decimal? Propina { get; set; }
    public bool FacturaEnviada { get; set; }
    public DateTime FechaCreacion { get; set; }
    public DateTime? FechaModificacion { get; set; }
    public string? NumeroFactura { get; set; }
    public List<VentaDetalle> Detalles { get; set; } = new();

    public Factura CrearFactura() => new()
    {
        VentaId       = Id,
        ClienteId     = ClienteId,
        FechaEmision  = DateTime.Today,
        BaseImponible = BaseImponible,
        PorcentajeIva = PorcentajeIva,
        ImporteIva    = ImporteIva,
        Total         = Total,
        Lineas        = LineasFactura()
    };

    public List<FacturaLinea> LineasFactura() => FacturaLinea.Cuadrar(
        Detalles.Select(d => new FacturaLinea
        {
            Descripcion    = d.Descripcion,
            Cantidad       = d.Cantidad,
            PrecioUnitario = d.PrecioUnitario,
            Subtotal       = d.Subtotal
        }), BaseImponible);
}
