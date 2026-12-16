namespace CellApi.Models;

public class Usuario
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public string Rol { get; set; } = "empleado";
    public bool     Activo        { get; set; } = true;
    public DateTime FechaCreacion { get; set; }
    // Multi-tenant
    public int?     EmpresaId     { get; set; }
    public string   SchemaName    { get; set; } = "public";
    /// <summary>Idioma elegido por el usuario; null = el de su empresa.</summary>
    public string?  Idioma        { get; set; }
    // Página pública: el técnico sale en "Nuestro equipo"
    public string?  Especialidad  { get; set; }
    public bool     MostrarEnWeb  { get; set; }
}
