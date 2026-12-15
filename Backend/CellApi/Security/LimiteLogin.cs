using Microsoft.Extensions.Caching.Memory;

namespace CellApi.Security;

/// <summary>
/// Bloquea temporalmente un usuario tras varios fallos seguidos. Se limita por usuario y no por IP
/// porque todos los logins llegan desde la IP del servidor Blazor.
/// </summary>
public class LimiteLogin(IMemoryCache cache)
{
    private const int MaxFallos = 8;
    private static readonly TimeSpan Ventana = TimeSpan.FromMinutes(10);

    private sealed class Contador { public int Fallos; }

    private static string Clave(string username) => "login:" + username.Trim().ToLowerInvariant();

    public bool Bloqueado(string username) =>
        cache.TryGetValue(Clave(username), out Contador? c) && Volatile.Read(ref c!.Fallos) >= MaxFallos;

    public void RegistrarFallo(string username)
    {
        var c = cache.GetOrCreate(Clave(username), e =>
        {
            e.AbsoluteExpirationRelativeToNow = Ventana;
            return new Contador();
        })!;
        Interlocked.Increment(ref c.Fallos);
    }

    public void Limpiar(string username) => cache.Remove(Clave(username));
}
