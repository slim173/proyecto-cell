using CellApi.Data;
using CellApi.DTOs;
using CellApi.Models;
using CellApi.Repositories;
using System.Text.RegularExpressions;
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
        // ── 0. Validar y normalizar ──────────────────────────────
        var nombre       = (dto.Nombre ?? "").Trim();
        var username     = (dto.AdminUsername ?? "").Trim().ToLowerInvariant();
        var adminEmail   = Limpiar(dto.AdminEmail);
        var emailEmpresa = Limpiar(dto.EmailContacto);

        if (nombre.Length == 0)
            return (false, "El nombre de la empresa es obligatorio.", null);
        if (!Regex.IsMatch(username, @"^[\p{L}\p{N}._@-]{3,50}$"))
            return (false, "El usuario administrador debe tener entre 3 y 50 caracteres, sin espacios (letras, números, punto, guion).", null);
        if ((dto.AdminPassword ?? "").Length < 6)
            return (false, "La contraseña debe tener al menos 6 caracteres.", null);
        if (!EmailValido(adminEmail))
            return (false, "El email del administrador no es válido.", null);
        if (!EmailValido(emailEmpresa))
            return (false, "El email de contacto no es válido.", null);
        var pais   = string.IsNullOrWhiteSpace(dto.Pais) ? null : dto.Pais.Trim().ToUpperInvariant();
        var idioma = string.IsNullOrWhiteSpace(dto.Idioma) ? Textos.PorDefecto : dto.Idioma.Trim().ToLowerInvariant();
        if (pais != null && !Regex.IsMatch(pais, "^[A-Z]{2}$"))
            return (false, "País no válido.", null);
        if (!Textos.Disponibles.Contains(idioma))
            return (false, "Idioma no disponible.", null);
        var tipo = string.IsNullOrWhiteSpace(dto.Tipo) ? "taller" : dto.Tipo.Trim().ToLowerInvariant();
        if (tipo is not ("taller" or "cafeteria"))
            return (false, "Tipo de negocio no válido.", null);
        // El TPV de cafetería está pensado para Marruecos: si no se dice el país, es Marruecos (y en francés)
        if (tipo == "cafeteria" && pais == null)
        {
            pais = PerfilPais.Marruecos.Pais;
            if (string.IsNullOrWhiteSpace(dto.Idioma)) idioma = "fr";
        }
        if (await _empresaRepo.ExisteNombreAsync(nombre))
            return (false, $"Ya existe una empresa llamada «{nombre}».", null);

        using (var connCheck = _db.CreateMasterConnection())
            if (await connCheck.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM public.usuarios WHERE LOWER(username) = @Username)", new { Username = username }))
                return (false, "Ese nombre de usuario ya existe. Elige otro para el administrador.", null);

        var schema = await EnsureUniqueSchemaAsync(GenerarSchemaName(nombre));
        var creado = false;

        try
        {
            // ── 1. Crear schema ───────────────────────────────────
            using var connSchema = _db.CreateMasterConnection();
            await connSchema.ExecuteAsync($"CREATE SCHEMA \"{schema}\"");
            creado = true;
            _log.LogInformation("[Tenant] Schema '{Schema}' creado", schema);

            // ── 2. Crear tablas en el nuevo schema ────────────────
            // Usamos una NUEVA conexión con search_path ya ajustado
            using var connTenant = _db.CreateConnectionForSchema(schema);
            await DbMigrator.RunTenantTablesAsync(connTenant, _log, abortarSiFalla: true);
            await DbMigrator.SeedConfigDefaultAsync(connTenant, nombre, _log, idioma, pais);
            if (emailEmpresa != null)
                await connTenant.ExecuteAsync(
                    "UPDATE configuracion SET valor = @Email WHERE clave = 'empresa_email' AND COALESCE(valor, '') = ''",
                    new { Email = emailEmpresa });
            if (tipo == "cafeteria")
                await CartaCafeteria.SembrarAsync(connTenant, pais);
            _log.LogInformation("[Tenant] Tablas migradas en schema '{Schema}'", schema);

            // ── 3. Registrar empresa en tabla maestra (public) ────
            using var connMaster = _db.CreateMasterConnection();

            var empresa = new EmpresaTenant
            {
                Nombre        = nombre,
                SchemaName    = schema,
                EmailContacto = emailEmpresa,
                Activa        = true,
                FechaCreacion = DateTime.UtcNow,
                Tipo          = tipo,
            };
            empresa.Id = await _empresaRepo.CreateAsync(empresa);
            _log.LogInformation("[Tenant] Empresa '{Nombre}' registrada id={Id}", nombre, empresa.Id);

            // ── 4. Crear usuario administrador ────────────────────
            var hash = BCrypt.Net.BCrypt.HashPassword(dto.AdminPassword, 12);
            await connMaster.ExecuteAsync(@"
                INSERT INTO public.usuarios
                    (nombre, username, email, password_hash, rol, activo, empresa_id, schema_name, fecha_creacion)
                VALUES
                    (@Nombre, @Username, @Email, @Hash, 'admin', true, @EmpresaId, @Schema, NOW())",
                new
                {
                    // usuarios.nombre admite 100 caracteres; el de la empresa, 200
                    Nombre    = idioma switch
                    {
                        "fr" => "Administrateur ", "en" => "Administrator ", "it" => "Amministratore ", "ar" => "مدير ",
                        _    => "Administrador ",
                    } + (nombre.Length > 84 ? nombre[..84] : nombre),
                    Username  = username,
                    Email     = adminEmail,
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
                Tipo          = empresa.Tipo,
            });
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "[Tenant] Error creando empresa '{Nombre}'", nombre);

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

            // Otro alta simultánea pudo coger el mismo usuario entre la comprobación y el INSERT
            if (ex is Npgsql.PostgresException { SqlState: "23505" } pg && pg.ConstraintName?.Contains("username") == true)
                return (false, "Ese nombre de usuario ya existe. Elige otro para el administrador.", null);
            return (false, "No se pudo crear la empresa. Revisa el registro del servidor.", null);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────
    private static string? Limpiar(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool EmailValido(string? email) =>
        email == null || Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");

    /// <summary>"Móviles Ñandú, S.L." → "emp_moviles_nandu_sl" (máx. 63 caracteres, válido para PostgreSQL).</summary>
    internal static string GenerarSchemaName(string nombre)
    {
        var limpio = new string(nombre
            .ToLowerInvariant()
            .Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => c < 128 && (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_'))
            .Select(c => char.IsLetterOrDigit(c) ? c : '_')
            .ToArray());
        limpio = Regex.Replace(limpio, "_+", "_").Trim('_');
        if (limpio.Length > 40) limpio = limpio[..40].TrimEnd('_');

        return limpio.Length == 0 ? "emp_empresa" : "emp_" + limpio;
    }

    private async Task<string> EnsureUniqueSchemaAsync(string schemaBase)
    {
        var schema = schemaBase;
        var i = 2;
        while (await _empresaRepo.ExisteSchemaAsync(schema))
            schema = $"{schemaBase}_{i++}";

        return schema;
    }
}
