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
    /// <summary>"taller" o "cafeteria".</summary>
    public string   Tipo          { get; set; } = "taller";
}

public class CreateEmpresaTenantDto
{
    [Required(ErrorMessage = "El nombre de la empresa es obligatorio."), MaxLength(200)]
    public string  Nombre         { get; set; } = "";

    [Required(ErrorMessage = "El usuario administrador es obligatorio."), MaxLength(50)]
    public string  AdminUsername  { get; set; } = "";

    [Required(ErrorMessage = "La contraseña es obligatoria."),
     MinLength(6, ErrorMessage = "La contraseña debe tener al menos 6 caracteres.")]
    public string  AdminPassword  { get; set; } = "";

    // Los emails se validan en el servicio: un campo vacío llega como "" y no debe dar error
    [MaxLength(150)]
    public string? AdminEmail     { get; set; }

    [MaxLength(200)]
    public string? EmailContacto  { get; set; }

    /// <summary>País (ISO, p. ej. ES, FR, MA). Sugiere el idioma.</summary>
    [MaxLength(2)]
    public string? Pais           { get; set; }

    /// <summary>Idioma de la empresa: es, en, fr, it o ar.</summary>
    [MaxLength(5)]
    public string? Idioma         { get; set; }

    /// <summary>Tipo de negocio: "taller" (por defecto) o "cafeteria".</summary>
    [MaxLength(20)]
    public string? Tipo           { get; set; }
}

public class UpdateEmpresaTenantDto
{
    [Required(ErrorMessage = "El nombre de la empresa es obligatorio."), MaxLength(200)]
    public string  Nombre        { get; set; } = "";

    [MaxLength(200)]
    public string? EmailContacto { get; set; }
}

/// <summary>Usuario de una empresa, tal como lo ve el administrador general.</summary>
public class UsuarioEmpresaDto
{
    public int       Id            { get; set; }
    public string    Username      { get; set; } = "";
    public string    Nombre        { get; set; } = "";
    public string?   Email         { get; set; }
    public string    Rol           { get; set; } = "";
    public bool      Activo        { get; set; }
    public DateTime  FechaCreacion { get; set; }
}

public class ResetPasswordEmpresaDto
{
    [Required, MinLength(6, ErrorMessage = "La contraseña debe tener al menos 6 caracteres.")]
    public string PasswordNueva { get; set; } = "";
}
