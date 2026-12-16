namespace CellApi.Models;

public class ReparacionImagen
{
    public int Id { get; set; }
    public int ReparacionId { get; set; }
    public string RutaImagen { get; set; } = string.Empty;
    public string? NombreArchivo { get; set; }
    public DateTime Fecha { get; set; }
    /// <summary>La tienda la enseña en la página pública.</summary>
    public bool Publica { get; set; }
    /// <summary>"antes", "despues" o null.</summary>
    public string? Etiqueta { get; set; }
}
