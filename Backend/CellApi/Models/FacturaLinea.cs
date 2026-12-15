namespace CellApi.Models;

public class FacturaLinea
{
    public string  Descripcion    { get; set; } = string.Empty;
    public int     Cantidad       { get; set; } = 1;
    public decimal PrecioUnitario { get; set; }
    public decimal Subtotal       { get; set; }

    /// <summary>
    /// Añade la línea que falte para que la suma coincida con la base imponible:
    /// un descuento si las líneas suman de más, o la mano de obra si suman de menos.
    /// </summary>
    public static List<FacturaLinea> Cuadrar(IEnumerable<FacturaLinea> lineas, decimal baseImponible)
    {
        var lista = lineas.ToList();
        var dif   = baseImponible - lista.Sum(l => l.Subtotal);
        if (dif != 0)
            lista.Add(new FacturaLinea
            {
                Descripcion    = dif < 0 ? "Descuento" : "Mano de obra y servicio",
                PrecioUnitario = dif,
                Subtotal       = dif
            });
        return lista;
    }
}
