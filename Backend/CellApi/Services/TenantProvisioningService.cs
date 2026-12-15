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
    private readonly DbConnectionFactory       _db;
    private readonly IEmpresaTenantRepository  _empresaRepo;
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
        var schemaBase = GenerarSchemaName(dto.Nombre);
        var schema     = await EnsureUniqueSchemaAsync(schemaBase);
        var username   = dto.AdminUsername.Trim().ToLower();
        var creado     = false;

        try
        {
            // ── 1. Crear schema ───────────────────────────────────
            using var connSchema = _db.CreateMasterConnection();
            if (await connSchema.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM public.usuarios WHERE username = @Username)", new { Username = username }))
                return (false, "Ese nombre de usuario ya existe. Elige otro para el administrador.", null);

            await connSchema.ExecuteAsync($"CREATE SCHEMA \"{schema}\"");
            creado = true;
            _log.LogInformation("[Tenant] Schema '{Schema}' creado", schema);

            // ── 2. Crear tablas en el nuevo schema ────────────────
            // Usamos una NUEVA conexión con search_path ya ajustado
            using var connTenant = _db.CreateConnectionForSchema(schema);
            await DbMigrator.RunTenantTablesAsync(connTenant, _log, abortarSiFalla: true);
            await DbMigrator.SeedConfigDefaultAsync(connTenant, dto.Nombre, _log);
            _log.LogInformation("[Tenant] Tablas migradas en schema '{Schema}'", schema);

            // ── 3. Registrar empresa en tabla maestra (public) ────
            using var connMaster = _db.CreateMasterConnection();

            var empresa = new EmpresaTenant
            {
                Nombre        = dto.Nombre,
                SchemaName    = schema,
                EmailContacto = dto.EmailContacto,
                Activa        = true,
                FechaCreacion = DateTime.UtcNow,
            };
            empresa.Id = await _empresaRepo.CreateAsync(empresa);
            _log.LogInformation("[Tenant] Empresa '{Nombre}' registrada id={Id}", dto.Nombre, empresa.Id);

            // ── 4. Crear usuario administrador ────────────────────
            var hash = BCrypt.Net.BCrypt.HashPassword(dto.AdminPassword);
            await connMaster.ExecuteAsync(@"
                INSERT INTO public.usuarios
                    (nombre, username, email, password_hash, rol, activo, empresa_id, schema_name, fecha_creacion)
                VALUES
                    (@Nombre, @Username, @Email, @Hash, 'admin', true, @EmpresaId, @Schema, NOW())",
                new
                {
                    Nombre    = dto.Nombre,
                    Username  = username,
                    Email     = dto.AdminEmail,
                    Hash      = hash,
                    EmpresaId = empresa.Id,
                    Schema    = schema,
                });
            _log.LogInformation("[Tenant] Admin '{Username}' creado para empresa {Id}", username, empresa.Id);

            return (true, "Empresa creada correctamente.", new EmpresaTenantDto
            {
                Id            = empresa.Id,
                Nombre        = empresa.Nombre,
                SchemaName    = empresa.SchemaName,
                EmailContacto = empresa.EmailContacto,
                Activa        = empresa.Activa,
                FechaCreacion = empresa.FechaCreacion,
            });
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "[Tenant] Error creando empresa '{Nombre}'", dto.Nombre);

            // Deshacer lo creado a medias (solo si el schema lo hemos creado nosotros)
            if (creado) try
            {
                using var connClean = _db.CreateMasterConnection();
                await connClean.ExecuteAsync(
                    "DELETE FROM public.empresas_tenant WHERE schema_name = @Schema", new { Schema = schema });
                await connClean.ExecuteAsync($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE");
            }
            catch (Exception cleanEx)
            {
                _log.LogWarning(cleanEx, "[Tenant] No se pudo limpiar schema '{Schema}'", schema);
            }

            return (false, "No se pudo crear la empresa. Revisa el registro del servidor.", null);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────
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
        var todas   = await _empresaRepo.GetAllAsync();
        var schemas = todas.Select(e => e.SchemaName).ToHashSet();

        var schema = schemaBase;
        var i = 2;
        while (schemas.Contains(schema))
            schema = $"{schemaBase}_{i++}";

        return schema;
    }
}
