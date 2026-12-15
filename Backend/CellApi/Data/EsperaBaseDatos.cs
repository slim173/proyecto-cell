using Npgsql;

namespace CellApi.Data;

/// <summary>
/// Al encender el equipo, el servicio de la API puede arrancar antes de que PostgreSQL acepte
/// conexiones ("el sistema de base de datos está iniciándose"). Se reintenta unos segundos
/// en vez de terminar el proceso. El límite queda por debajo de los 45 s que Windows espera
/// a que un servicio arranque.
/// </summary>
public static class EsperaBaseDatos
{
    public static async Task EsperarAsync(string connectionString, TimeSpan? maximo = null)
    {
        var limite = DateTime.UtcNow + (maximo ?? TimeSpan.FromSeconds(30));
        for (var intento = 1; ; intento++)
        {
            try
            {
                await using var conn = new NpgsqlConnection(connectionString);
                await conn.OpenAsync();
                return;
            }
            catch (Exception ex) when (EsTransitorio(ex) && DateTime.UtcNow < limite)
            {
                Console.WriteLine($"[Arranque] La base de datos aún no está lista (intento {intento}): {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }
    }

    private static bool EsTransitorio(Exception ex) => ex switch
    {
        PostgresException pg => pg.SqlState is "57P03" or "57P01" or "53300", // iniciándose, apagándose, demasiadas conexiones
        NpgsqlException      => true,                                         // conexión rechazada, sin red…
        TimeoutException     => true,
        _                    => false,
    };
}
