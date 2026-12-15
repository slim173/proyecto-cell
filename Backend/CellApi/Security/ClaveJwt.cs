using System.Security.Cryptography;
using System.Text;
using Dapper;
using Npgsql;

namespace CellApi.Security;

/// <summary>
/// Obtiene la clave con la que se firman los tokens. Si no hay una clave segura en la
/// configuración (Jwt__Key), genera una aleatoria por instalación y la guarda en la BD.
/// </summary>
public static class ClaveJwt
{
    // SHA-256 de la clave que estuvo publicada en el repositorio: nunca debe aceptarse.
    private const string HashClaveFiltrada =
        "b18af302cff74bf4f67f765e485c0a3ff40a1ddd22098cce705d1f7ccbe56ca6";

    public static bool EsSegura(string? clave) =>
        !string.IsNullOrWhiteSpace(clave)
        && Encoding.UTF8.GetByteCount(clave) >= 32
        && !Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clave)))
                   .Equals(HashClaveFiltrada, StringComparison.OrdinalIgnoreCase);

    public static async Task<string> ResolverAsync(string? configurada, string connectionString)
    {
        if (EsSegura(configurada)) return configurada!;

        if (!string.IsNullOrWhiteSpace(configurada))
            Console.WriteLine("[Seguridad] Jwt:Key es insegura o estuvo publicada: se ignora.");

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync(@"
            CREATE TABLE IF NOT EXISTS public.app_secretos (
                clave VARCHAR(100) PRIMARY KEY,
                valor TEXT NOT NULL
            )");
        await conn.ExecuteAsync(
            "INSERT INTO public.app_secretos (clave, valor) VALUES ('jwt_key', @Valor) ON CONFLICT (clave) DO NOTHING",
            new { Valor = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)) });
        return (await conn.ExecuteScalarAsync<string>(
            "SELECT valor FROM public.app_secretos WHERE clave = 'jwt_key'"))!;
    }
}
