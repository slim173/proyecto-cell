using CellApi.Data;
using CellApi.Models;
using Dapper;

namespace CellApi.Repositories;

public interface IEmpresaTenantRepository
{
    Task<IEnumerable<EmpresaTenant>> GetAllAsync();
    Task<EmpresaTenant?> GetByIdAsync(int id);
    Task<EmpresaTenant?> GetBySchemaAsync(string schema);
    Task<int>  CreateAsync(EmpresaTenant e);
    Task SetActivaAsync(int id, bool activa);
    Task<int>  CountUsuariosAsync(int empresaId);
}

public class EmpresaTenantRepository : IEmpresaTenantRepository
{
    private readonly DbConnectionFactory _db;
    public EmpresaTenantRepository(DbConnectionFactory db) => _db = db;

    // Siempre usa conexión master (public schema) para las tablas maestras
    public async Task<IEnumerable<EmpresaTenant>> GetAllAsync()
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.QueryAsync<EmpresaTenant>(
            "SELECT * FROM public.empresas_tenant ORDER BY fecha_creacion");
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

    public async Task<int> CreateAsync(EmpresaTenant e)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO public.empresas_tenant (nombre, schema_name, email_contacto, activa, fecha_creacion)
            VALUES (@Nombre, @SchemaName, @EmailContacto, @Activa, @FechaCreacion)
            RETURNING id", e);
    }

    public async Task SetActivaAsync(int id, bool activa)
    {
        using var conn = _db.CreateMasterConnection();
        await conn.ExecuteAsync(
            "UPDATE public.empresas_tenant SET activa = @Activa WHERE id = @Id",
            new { Id = id, Activa = activa });
    }

    public async Task<int> CountUsuariosAsync(int empresaId)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM public.usuarios WHERE empresa_id = @EmpresaId AND activo = true",
            new { EmpresaId = empresaId });
    }
}
