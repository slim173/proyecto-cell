using CellApi.Data;
using CellApi.Models;
using Dapper;

namespace CellApi.Repositories;

public class UsuarioRepository : IUsuarioRepository
{
    private readonly DbConnectionFactory _db;
    public UsuarioRepository(DbConnectionFactory db) => _db = db;

    // La tabla usuarios es única y vive en public. Salvo el login, toda consulta debe filtrar
    // por la empresa actual: si no, un administrador vería y editaría usuarios de otras empresas.
    private const string DeMiEmpresa = "COALESCE(schema_name, 'public') = @Schema";

    /// <summary>Usuario activo de una empresa activa. Se usa para el login y para el perfil propio.</summary>
    public async Task<Usuario?> GetByUsernameAsync(string username)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.QuerySingleOrDefaultAsync<Usuario>(@"
            SELECT u.* FROM public.usuarios u
            LEFT JOIN public.empresas_tenant e ON e.schema_name = COALESCE(u.schema_name, 'public')
            WHERE u.username = @Username AND u.activo AND COALESCE(e.activa, true)",
            new { Username = username });
    }

    public async Task<Usuario?> GetParaLoginAsync(string username)
    {
        using var conn = _db.CreateMasterConnection();
        // Si hubiera dos que solo difieren en mayúsculas, gana el escrito exactamente igual
        var real = await conn.QueryFirstOrDefaultAsync<string>(@"
            SELECT username FROM public.usuarios WHERE LOWER(username) = LOWER(@Username)
            ORDER BY (username = @Username) DESC, id LIMIT 1", new { Username = username.Trim() });
        return real == null ? null : await GetByUsernameAsync(real);
    }

    public async Task<bool> ExisteUsernameAsync(string username)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM public.usuarios WHERE LOWER(username) = LOWER(@Username))",
            new { Username = username });
    }

    public async Task<IEnumerable<Usuario>> GetAllAsync()
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.QueryAsync<Usuario>(
            $"SELECT * FROM public.usuarios WHERE {DeMiEmpresa} ORDER BY fecha_creacion",
            new { ContextoPeticion.Schema });
    }

    public async Task<Usuario?> GetByIdAsync(int id)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.QuerySingleOrDefaultAsync<Usuario>(
            $"SELECT * FROM public.usuarios WHERE id = @Id AND {DeMiEmpresa}",
            new { Id = id, ContextoPeticion.Schema });
    }

    public async Task<int> CreateAsync(Usuario u)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO public.usuarios
                (nombre, username, password_hash, email, rol, activo, schema_name, empresa_id)
            VALUES
                (@Nombre, @Username, @PasswordHash, @Email, @Rol, @Activo, @Schema,
                 (SELECT id FROM public.empresas_tenant WHERE schema_name = @Schema))
            RETURNING id",
            new { u.Nombre, u.Username, u.PasswordHash, u.Email, u.Rol, u.Activo, ContextoPeticion.Schema });
    }

    public async Task UpdateAdminAsync(Usuario u)
    {
        using var conn = _db.CreateMasterConnection();
        await conn.ExecuteAsync($@"
            UPDATE public.usuarios SET nombre = @Nombre, email = @Email, rol = @Rol, activo = @Activo,
                especialidad = @Especialidad, mostrar_en_web = @MostrarEnWeb,
                password_hash = COALESCE(NULLIF(@PasswordHash, ''), password_hash)
            WHERE id = @Id AND {DeMiEmpresa}",
            new { u.Id, u.Nombre, u.Email, u.Rol, u.Activo, u.PasswordHash, u.Especialidad, u.MostrarEnWeb, ContextoPeticion.Schema });
    }

    public async Task SetIdiomaAsync(string username, string? idioma)
    {
        using var conn = _db.CreateMasterConnection();
        await conn.ExecuteAsync("UPDATE public.usuarios SET idioma = @Idioma WHERE username = @Username",
            new { Idioma = idioma, Username = username });
    }

    /// <summary>Idioma configurado en una empresa (clave "idioma" de su configuración).</summary>
    public async Task<string> GetTipoEmpresaAsync(string schema)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<string?>(
            "SELECT tipo FROM public.empresas_tenant WHERE schema_name = @Schema", new { Schema = schema }) ?? "taller";
    }

    public async Task<string> GetIdiomaEmpresaAsync(string schema)
    {
        if (!ContextoPeticion.EsSchemaValido(schema)) return "es";
        using var conn = _db.CreateMasterConnection();
        try
        {
            return await conn.ExecuteScalarAsync<string?>(
                $"SELECT valor FROM \"{schema}\".configuracion WHERE clave = 'idioma'") ?? "es";
        }
        catch { return "es"; }
    }

    public async Task UpdatePerfilAsync(string username, string nombre, string? email, string? passwordHash)
    {
        using var conn = _db.CreateMasterConnection();
        if (passwordHash != null)
        {
            await conn.ExecuteAsync(
                "UPDATE public.usuarios SET nombre = @Nombre, email = @Email, password_hash = @PasswordHash WHERE username = @Username",
                new { Nombre = nombre, Email = email, PasswordHash = passwordHash, Username = username });
        }
        else
        {
            await conn.ExecuteAsync(
                "UPDATE public.usuarios SET nombre = @Nombre, email = @Email WHERE username = @Username",
                new { Nombre = nombre, Email = email, Username = username });
        }
    }
}
