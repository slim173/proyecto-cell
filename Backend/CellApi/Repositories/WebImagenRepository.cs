using CellApi.Data;
using Dapper;

namespace CellApi.Repositories;

/// <summary>Fotos de la página web (portada y ofertas) guardadas en la tabla <c>web_imagenes</c>.</summary>
public interface IWebImagenRepository
{
    Task<int> GuardarAsync(byte[] contenido, string tipo);
    /// <summary>Imagen de una empresa concreta (la página pública no lleva sesión).</summary>
    Task<(byte[] Contenido, string Tipo)?> ObtenerAsync(string schema, int id);
    /// <summary>Borra las imágenes que ya no se usan. Las recién subidas se respetan un día,
    /// porque pueden estar en una oferta que aún no se ha guardado.</summary>
    Task<int> BorrarNoUsadasAsync(IEnumerable<int> usadas);
    Task BorrarAsync(int id);
}

public class WebImagenRepository(DbConnectionFactory db) : IWebImagenRepository
{
    public async Task<int> GuardarAsync(byte[] contenido, string tipo)
    {
        using var conn = db.CreateConnection();
        return await conn.ExecuteScalarAsync<int>(
            "INSERT INTO web_imagenes (tipo, contenido) VALUES (@Tipo, @Contenido) RETURNING id",
            new { Tipo = tipo, Contenido = contenido });
    }

    public async Task<(byte[] Contenido, string Tipo)?> ObtenerAsync(string schema, int id)
    {
        using var conn = db.CreateConnectionForSchema(schema);
        var fila = await conn.QuerySingleOrDefaultAsync<Fila>(
            "SELECT contenido, tipo FROM web_imagenes WHERE id = @Id", new { Id = id });
        return fila == null ? null : (fila.Contenido, fila.Tipo);
    }

    public async Task BorrarAsync(int id)
    {
        using var conn = db.CreateConnection();
        await conn.ExecuteAsync("DELETE FROM web_imagenes WHERE id = @Id", new { Id = id });
    }

    private sealed class Fila
    {
        public byte[] Contenido { get; set; } = [];
        public string Tipo      { get; set; } = "";
    }

    public async Task<int> BorrarNoUsadasAsync(IEnumerable<int> usadas)
    {
        using var conn = db.CreateConnection();
        return await conn.ExecuteAsync(
            "DELETE FROM web_imagenes WHERE NOT (id = ANY(@Usadas)) AND fecha < NOW() - INTERVAL '1 day'",
            new { Usadas = usadas.ToArray() });
    }
}
