using System.ComponentModel.DataAnnotations;

namespace CellApi.DTOs;

public class EmpresaTenantDto
{
    public int      Id            { get; set; }
    public string   Nombre        { get; set; } = "";
    public string   SchemaName    { get; set; } = "";
    public string?  EmailContacto { get; set; }
    public bool     Activa        { get; set; }
    public DateTime FechaCreacion { get; set; }
    public int      NumUsuarios   { get; set; }
}

public class CreateEmpresaTenantDto
{
    [Required, MaxLength(200)]
    public string  Nombre         { get; set; } = "";

    [Required, MaxLength(100)]
    public string  AdminUsername  { get; set; } = "";

    [Required, MinLength(6)]
    public string  AdminPassword  { get; set; } = "";

    [EmailAddress, MaxLength(200)]
    public string? AdminEmail     { get; set; }

    public string? EmailContacto  { get; set; }
}
