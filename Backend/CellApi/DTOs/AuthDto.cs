using System.ComponentModel.DataAnnotations;

namespace CellApi.DTOs;

public class LoginDto
{
    [Required(ErrorMessage = "El username es obligatorio")]
    [MaxLength(50)]
    public string Username { get; set; } = string.Empty;

    [Required(ErrorMessage = "La contraseña es obligatoria")]
    public string Password { get; set; } = string.Empty;
}

public class AuthResponseDto
{
    public string   Token      { get; set; } = string.Empty;
    public string   Username   { get; set; } = string.Empty;
    public string   Nombre     { get; set; } = string.Empty;
    public string   Rol        { get; set; } = "empleado";
    public DateTime Expiration { get; set; }
    // Multi-tenant
    public string   Schema     { get; set; } = "public";
    public int?     EmpresaId  { get; set; }
    // Idiomas: el del usuario (null = el de la empresa) y el de su empresa
    public string?  Idioma        { get; set; }
    public string   IdiomaEmpresa { get; set; } = "es";
    /// <summary>Tipo de negocio de su empresa: "taller" o "cafeteria".</summary>
    public string   TipoEmpresa   { get; set; } = "taller";
}

public class UsuarioAdminDto
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string Rol { get; set; } = "empleado";
    public bool Activo { get; set; }
    public DateTime FechaCreacion { get; set; }
    public string? Especialidad { get; set; }
    public bool MostrarEnWeb { get; set; }
}

public class CreateUsuarioDto
{
    [Required(ErrorMessage = "El nombre de usuario es obligatorio.")]
    public string Username { get; set; } = string.Empty;
    [Required(ErrorMessage = "El nombre es obligatorio."), MaxLength(100, ErrorMessage = "El nombre es demasiado largo.")]
    public string Nombre { get; set; } = string.Empty;
    [Required(ErrorMessage = "La contraseña es obligatoria")]
    public string Password { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string Rol { get; set; } = "empleado";
}

public class UpdateUsuarioAdminDto
{
    [Required(ErrorMessage = "El nombre es obligatorio."), MaxLength(100, ErrorMessage = "El nombre es demasiado largo.")]
    public string Nombre { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string Rol { get; set; } = "empleado";
    public bool Activo { get; set; } = true;
    public string? PasswordNueva { get; set; }
    [MaxLength(100, ErrorMessage = "La especialidad es demasiado larga.")]
    public string? Especialidad { get; set; }
    public bool MostrarEnWeb { get; set; }
}

public class PerfilDto
{
    public string  Username          { get; set; } = string.Empty;
    public string  Nombre            { get; set; } = string.Empty;
    public string? Email             { get; set; }
    public bool    TieneSmtpPassword { get; set; }
    public string? Idioma            { get; set; }
}

public class IdiomaUsuarioDto
{
    /// <summary>es, en, fr, it, ar; vacío o null = usar el de la empresa.</summary>
    public string? Idioma { get; set; }
}

public class UpdatePerfilDto
{
    [Required(ErrorMessage = "El nombre es obligatorio."), MaxLength(100, ErrorMessage = "El nombre es demasiado largo.")]
    public string  Nombre           { get; set; } = string.Empty;
    public string? Email            { get; set; }
    public string? PasswordActual   { get; set; }
    public string? PasswordNueva    { get; set; }
    // Contraseña de correo saliente (smtp_password en configuracion)
    public string? SmtpPasswordNueva { get; set; }
}
