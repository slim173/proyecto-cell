using Npgsql;
using System.Data;
using System.Security.Claims;

namespace CellApi.Data;

public class DbConnectionFactory
{
    private readonly string _connectionString;
    private readonly IHttpContextAccessor _http;

    public DbConnectionFactory(IConfiguration configuration, IHttpContextAccessor http)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
        _http = http;
    }

    /// <summary>
    /// Conexión con search_path ajustado al schema del usuario autenticado (multi-tenant).
    /// </summary>
    public IDbConnection CreateConnection()
    {
        var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        var schema = ObtenerSchema();
        if (!string.IsNullOrEmpty(schema) && schema != "public")
        {
            using var cmd = conn.CreateCommand();
            // search_path: primero el schema del tenant, luego public (para tablas maestras)
            cmd.CommandText = $"SET search_path = \"{schema}\", public";
            cmd.ExecuteNonQuery();
        }

        return conn;
    }

    /// <summary>
    /// Conexión directa al schema public, sin search_path. Para operaciones sobre tablas maestras.
    /// </summary>
    public IDbConnection CreateMasterConnection()
    {
        var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        return conn;
    }

    /// <summary>
    /// Conexión con search_path fijo a un schema concreto (para provisioning de nuevos tenants).
    /// </summary>
    public IDbConnection CreateConnectionForSchema(string schema)
    {
        var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SET search_path = \"{schema}\", public";
        cmd.ExecuteNonQuery();
        return conn;
    }

    private string? ObtenerSchema()
    {
        return _http.HttpContext?.User?.FindFirst("schema")?.Value;
    }
}
