namespace CellApp.Services;

public class AuthStateService
{
    public bool    IsAuthenticated { get; private set; }
    public string? Username        { get; private set; }
    public string? Nombre          { get; private set; }
    public string? Token           { get; private set; }
    public string? Rol             { get; private set; }
    public string  Schema          { get; private set; } = "public";
    public int?    EmpresaId       { get; private set; }
    /// <summary>Idioma elegido por el usuario (null = el de la empresa).</summary>
    public string? IdiomaUsuario   { get; private set; }
    public string  IdiomaEmpresa   { get; private set; } = "es";

    public bool IsAdmin      => Rol == "admin";
    public bool IsSuperAdmin => IsAdmin && Schema == "public";

    public event Action? OnChange;

    public void SetUser(string username, string nombre, string token,
                        string rol = "empleado", string schema = "public", int? empresaId = null)
    {
        IsAuthenticated = true;
        Username        = username;
        Nombre          = nombre;
        Token           = token;
        Rol             = rol;
        Schema          = schema;
        EmpresaId       = empresaId;
        OnChange?.Invoke();
    }

    public void SetIdiomas(string? usuario, string empresa)
    {
        IdiomaUsuario = string.IsNullOrWhiteSpace(usuario) ? null : usuario;
        IdiomaEmpresa = string.IsNullOrWhiteSpace(empresa) ? "es" : empresa;
    }

    public void CambiarNombre(string nombre)
    {
        Nombre = nombre;
        OnChange?.Invoke();
    }

    public void Clear()
    {
        IsAuthenticated = false;
        Username        = null;
        Nombre          = null;
        Token           = null;
        Rol             = null;
        Schema          = "public";
        EmpresaId       = null;
        OnChange?.Invoke();
    }
}
