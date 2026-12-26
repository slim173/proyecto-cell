using CellApi.Data;
using CellApi.DTOs;
using CellApi.Models;
using Dapper;

namespace CellApi.Repositories;

public interface IEmpresaTenantRepository
{
    Task<IEnumerable<EmpresaTenant>> GetAllAsync();
    Task<List<EmpresaTenantDto>> GetAllConUsuariosAsync();
    Task<EmpresaTenant?> GetByIdAsync(int id);
    Task<EmpresaTenant?> GetBySchemaAsync(string schema);
    Task<bool> ExisteNombreAsync(string nombre, int? excluirId = null);
    Task<bool> ExisteSchemaAsync(string schema);
    Task<int>  CreateAsync(EmpresaTenant e);
    Task UpdateAsync(int id, string nombre, string? emailContacto);
    Task SetActivaAsync(int id, bool activa);
    Task<List<UsuarioEmpresaDto>> GetUsuariosAsync(string schema);
    Task<bool> CambiarPasswordUsuarioAsync(string schema, int usuarioId, string passwordHash);
}

public class EmpresaTenantRepository : IEmpresaTenantRepository
{
    private readonly DbConnectionFactory _db;
    public EmpresaTenantRepository(DbConnectionFactory db) => _db = db;

    // Los usuarios pertenecen a una empresa por su schema (empresa_id puede faltar en los antiguos)
    private const string DeLaEmpresa = "COALESCE(u.schema_name, 'public') = @Schema";

    // Siempre usa conexión master (public schema) para las tablas maestras
    public async Task<IEnumerable<EmpresaTenant>> GetAllAsync()
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.QueryAsync<EmpresaTenant>(
            "SELECT * FROM public.empresas_tenant ORDER BY fecha_creacion");
    }

    /// <summary>Todas las empresas con su número de usuarios activos, en una sola consulta.</summary>
    public async Task<List<EmpresaTenantDto>> GetAllConUsuariosAsync()
    {
        using var conn = _db.CreateMasterConnection();
        var filas = await conn.QueryAsync<EmpresaTenantDto>(@"
            SELECT e.id, e.nombre, e.schema_name, e.email_contacto, e.activa, e.fecha_creacion, e.tipo,
                   (SELECT COUNT(*) FROM public.usuarios u
                     WHERE COALESCE(u.schema_name, 'public') = e.schema_name AND u.activo)::int AS num_usuarios
            FROM public.empresas_tenant e
            ORDER BY (e.schema_name = 'public') DESC, e.fecha_creacion");
        return filas.ToList();
    }

    public async Task<EmpresaTenant?> GetByIdAsync(int id)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.QueryFirstOrDefaultAsync<EmpresaTenant>(
            "SELECT * FROM public.empresas_tenant WHERE id = @Id", new { Id = id });
    }

    public async Task<EmpresaTenant?> GetBySchemaAsync(string schema)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.QueryFirstOrDefaultAsync<EmpresaTenant>(
            "SELECT * FROM public.empresas_tenant WHERE schema_name = @Schema", new { Schema = schema });
    }

    public async Task<bool> ExisteNombreAsync(string nombre, int? excluirId = null)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (SELECT 1 FROM public.empresas_tenant
                           WHERE LOWER(TRIM(nombre)) = LOWER(TRIM(@Nombre)) AND id <> COALESCE(@Excluir, -1))",
            new { Nombre = nombre, Excluir = excluirId });
    }

    /// <summary>
    /// True si el schema ya existe en PostgreSQL, aunque no esté registrado
    /// (por ejemplo, restos de un alta que no se pudo deshacer).
    /// </summary>
    public async Task<bool> ExisteSchemaAsync(string schema)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = @Schema)
                OR EXISTS (SELECT 1 FROM public.empresas_tenant WHERE schema_name = @Schema)",
            new { Schema = schema });
    }

    public async Task<int> CreateAsync(EmpresaTenant e)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO public.empresas_tenant (nombre, schema_name, email_contacto, activa, fecha_creacion, tipo)
            VALUES (@Nombre, @SchemaName, @EmailContacto, @Activa, @FechaCreacion, @Tipo)
            RETURNING id", e);
    }

    public async Task UpdateAsync(int id, string nombre, string? emailContacto)
    {
        using var conn = _db.CreateMasterConnection();
        await conn.ExecuteAsync(
            "UPDATE public.empresas_tenant SET nombre = @Nombre, email_contacto = @Email WHERE id = @Id",
            new { Id = id, Nombre = nombre, Email = emailContacto });
    }

    public async Task SetActivaAsync(int id, bool activa)
    {
        using var conn = _db.CreateMasterConnection();
        await conn.ExecuteAsync(
            "UPDATE public.empresas_tenant SET activa = @Activa WHERE id = @Id",
            new { Id = id, Activa = activa });
    }

    public async Task<List<UsuarioEmpresaDto>> GetUsuariosAsync(string schema)
    {
        using var conn = _db.CreateMasterConnection();
        var filas = await conn.QueryAsync<UsuarioEmpresaDto>($@"
            SELECT u.id, u.username, u.nombre, u.email, u.rol, u.activo, u.fecha_creacion
            FROM public.usuarios u
            WHERE {DeLaEmpresa}
            ORDER BY (u.rol = 'admin') DESC, u.username",
            new { Schema = schema });
        return filas.ToList();
    }

    public async Task<bool> CambiarPasswordUsuarioAsync(string schema, int usuarioId, string passwordHash)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteAsync($@"
            UPDATE public.usuarios u SET password_hash = @Hash
            WHERE u.id = @Id AND {DeLaEmpresa}",
            new { Id = usuarioId, Hash = passwordHash, Schema = schema }) > 0;
    }
}
