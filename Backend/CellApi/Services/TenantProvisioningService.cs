using CellApi.Data;
using CellApi.DTOs;
using CellApi.Models;
using CellApi.Repositories;
using Dapper;

namespace CellApi.Services;

public interface ITenantProvisioningService
{
    Task<(bool ok, string msg, EmpresaTenantDto? empresa)> CrearEmpresaAsync(CreateEmpresaTenantDto dto);
}

public class TenantProvisioningService : ITenantProvisioningService
{
    private readonly DbConnectionFactory        _db;
    private readonly IEmpresaTenantRepository   _empresaRepo;
    private readonly ILogger<TenantProvisioningService> _log;

    public TenantProvisioningService(
        DbConnectionFactory db,
        IEmpresaTenantRepository empresaRepo,
        ILogger<TenantProvisioningService> log)
    {
        _db          = db;
        _empresaRepo = empresaRepo;
        _log         = log;
    }

    public async Task<(bool ok, string msg, EmpresaTenantDto? empresa)> CrearEmpresaAsync(CreateEmpresaTenantDto dto)
    {
        // Generar schema name único a partir del nombre (alfanumérico, minúsculas)
        var schemaBase = GenerarSchemaName(dto.Nombre);
        var schema     = await EnsureUniqueSchemaAsync(schemaBase);

        using var conn = _db.CreateMasterConnection();

        try
        {
            // 1. Crear schema en PostgreSQL
            await conn.ExecuteAsync($"CREATE SCHEMA IF NOT EXISTS \"{schema}\"");
            _log.LogInformation("[Tenant] Schema '{Schema}' creado", schema);

            // 2. Ejecutar migraciones de tablas en el nuevo schema
            await conn.ExecuteAsync($"SET search_path = \"{schema}\", public");
            await DbMigrator.RunTenantTablesAsync(conn, _log);
            await DbMigrator.SeedConfigDefaultAsync(conn, dto.Nombre, _log);
            _log.LogInformation("[Tenant] Tablas migradas en schema '{Schema}'", schema);

            // 3. Volver a public para operaciones maestras
            await conn.ExecuteAsync("SET search_path = public");

            // 4. Registrar empresa en tabla maestra
            var empresa = new EmpresaTenant
            {
                Nombre        = dto.Nombre,
                SchemaName    = schema,
                EmailContacto = dto.EmailContacto,
                Activa        = true,
                FechaCreacion = DateTime.UtcNow,
            };
            empresa.Id = await _empresaRepo.CreateAsync(empresa);
            _log.LogInformation("[Tenant] Empresa '{Nombre}' registrada con id={Id}", dto.Nombre, empresa.Id);

            // 5. Crear usuario administrador ligado a esta empresa
            var hash = BCrypt.Net.BCrypt.HashPassword(dto.AdminPassword);
            await conn.ExecuteAsync(@"
                INSERT INTO public.usuarios
                    (nombre, username, email, password_hash, rol, activo, empresa_id, schema_name, fecha_creacion)
                VALUES
                    (@Nombre, @Username, @Email, @Hash, 'admin', true, @EmpresaId, @Schema, NOW())",
                new
                {
                    Nombre    = dto.Nombre,
                    Username  = dto.AdminUsername,
                    Email     = dto.AdminEmail,
                    Hash      = hash,
                    EmpresaId = empresa.Id,
                    Schema    = schema,
                });
            _log.LogInformation("[Tenant] Admin '{Username}' creado para empresa {Id}", dto.AdminUsername, empresa.Id);

            var dto2 = new EmpresaTenantDto
            {
                Id            = empresa.Id,
                Nombre        = empresa.Nombre,
                SchemaName    = empresa.SchemaName,
                EmailContacto = empresa.EmailContacto,
                Activa        = empresa.Activa,
                FechaCreacion = empresa.FechaCreacion,
            };
            return (true, "Empresa creada correctamente.", dto2);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "[Tenant] Error creando empresa '{Nombre}'", dto.Nombre);

            // Intentar limpiar schema en caso de error
            try { await conn.ExecuteAsync($"SET search_path = public; DROP SCHEMA IF EXISTS \"{schema}\" CASCADE"); }
            catch { }

            return (false, $"Error al crear la empresa: {ex.Message}", null);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────
    private static string GenerarSchemaName(string nombre)
    {
        var normalized = new string(nombre
            .ToLowerInvariant()
            .Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => c < 128 && (char.IsLetterOrDigit(c) || c == ' '))
            .ToArray())
            .Replace(' ', '_')
            .Trim('_');

        if (normalized.Length == 0 || !char.IsLetter(normalized[0]))
            normalized = "emp_" + normalized;

        return "emp_" + normalized[..Math.Min(normalized.Length, 40)];
    }

    private async Task<string> EnsureUniqueSchemaAsync(string schemaBase)
    {
        var todas = await _empresaRepo.GetAllAsync();
        var schemas = todas.Select(e => e.SchemaName).ToHashSet();

        var schema = schemaBase;
        var i = 2;
        while (schemas.Contains(schema))
            schema = $"{schemaBase}_{i++}";

        return schema;
    }
}
