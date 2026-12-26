using Npgsql;
using System.Data;
using CellApi.Services;

namespace CellApi.Data;

/// <summary>Todas las conexiones se devuelven YA ABIERTAS.</summary>
public class DbConnectionFactory
{
    private readonly string _connectionString;

    public DbConnectionFactory(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
        CellApi.Services.HoraEmpresa.Cargar = schema => CreateConnectionForSchema(schema).Dispose();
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
            // La zona horaria de la empresa (si tiene): NOW(), LOCALTIMESTAMP y CURRENT_DATE en su hora.
            // Solo zonas de la lista blanca, así que se puede escribir dentro del SQL.
            var zona = HoraEmpresa.EnCache(schema);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"SET search_path = \"{schema}\"; "
                    + (string.IsNullOrEmpty(zona) ? "RESET TIME ZONE" : $"SET TIME ZONE '{zona}'");
                cmd.ExecuteNonQuery();
            }
            if (zona == null) LeerZona(conn, schema);
            return conn;
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    /// <summary>Primera conexión a un schema: lee su zona horaria, la recuerda y la aplica.</summary>
    private static void LeerZona(NpgsqlConnection conn, string schema)
    {
        string? zona;
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT valor FROM configuracion WHERE clave = '{HoraEmpresa.Clave}'";
            zona = cmd.ExecuteScalar() as string;
        }
        catch (PostgresException) { return; }   // schema a medio crear: se mirará en la próxima conexión
        HoraEmpresa.Recordar(schema, zona);
        if (HoraEmpresa.Valida(zona))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SET TIME ZONE '{zona}'";
            cmd.ExecuteNonQuery();
        }
    }
}
