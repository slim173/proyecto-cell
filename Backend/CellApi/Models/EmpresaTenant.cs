namespace CellApi.Models;

public class EmpresaTenant
{
    public int      Id             { get; set; }
    public string   Nombre         { get; set; } = "";
    public string   SchemaName     { get; set; } = "";
    public string?  EmailContacto  { get; set; }
    public bool     Activa         { get; set; } = true;
    public DateTime FechaCreacion  { get; set; }
    public string   Tipo           { get; set; } = "taller";
}
