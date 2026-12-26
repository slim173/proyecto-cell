using Npgsql;
using System.Data;

namespace CellApi.Data;

/// <summary>Todas las conexiones se devuelven YA ABIERTAS.</summary>
public class DbConnectionFactory
{
    private readonly string _connectionString;

    public DbConnectionFactory(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    }

    /// <summary>Conexión al schema de la empresa actual (ver <see cref="ContextoPeticion"/>).</summary>
    public IDbConnection CreateConnection() => CreateConnectionForSchema(ContextoPeticion.Schema);

    /// <summary>Conexión al schema public, para las tablas maestras (usuarios, empresas_tenant).</summary>
    public IDbConnection CreateMasterConnection() => CreateConnectionForSchema(ContextoPeticion.SchemaRaiz);

    /// <summary>
    /// Conexión a un schema concreto. El search_path NO incluye public: si a una empresa le faltara
    /// una tabla, la consulta debe fallar en vez de leer los datos de la empresa raíz.
    /// </summary>
    public IDbConnection CreateConnectionForSchema(string schema)
    {
        if (!ContextoPeticion.EsSchemaValido(schema))
            throw new InvalidOperationException("Nombre de schema no válido.");

        var conn = new NpgsqlConnection(_connectionString);
        try
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SET search_path = \"{schema}\"";
            cmd.ExecuteNonQuery();
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }
}
