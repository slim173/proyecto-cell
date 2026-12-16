namespace CellApi.Models;

public class Cita
{
    public int      Id             { get; set; }
    public string?  NumeroCita     { get; set; }
    public int      ClienteId      { get; set; }
    public DateTime FechaHora      { get; set; }
    public string   Servicio       { get; set; } = "diagnostico";
    public string?  Notas          { get; set; }
    public string?  NotasInternas  { get; set; }
    public string   Estado         { get; set; } = "pendiente";
    public DateTime FechaCreacion  { get; set; }
    /// <summary>"tienda" o "web" (pedida por el cliente desde la página pública).</summary>
    public string   Origen         { get; set; } = "tienda";
    // Navegación (JOIN)
    public string?  ClienteNombre    { get; set; }
    public string?  ClienteApellidos { get; set; }
    public string?  ClienteTelefono  { get; set; }
}
