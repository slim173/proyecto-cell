using System.Security.Cryptography;
using System.Text;
using CellApi.Data;
using Microsoft.AspNetCore.WebUtilities;

namespace CellApi.Security;

/// <summary>
/// Firma los enlaces que se abren sin iniciar sesión (PDF, QR, WhatsApp). El token identifica la
/// empresa y solo vale para un documento concreto, así que cambiar el número de la URL no sirve.
/// </summary>
public class EnlacesPublicos
{
    public const string Venta      = "venta";
    public const string Compra     = "compra";
    public const string Factura    = "factura";
    public const string Reparacion = "reparacion";

    private readonly byte[] _clave;

    public EnlacesPublicos(IConfiguration config) =>
        _clave = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(config["Jwt:Key"]!), Encoding.UTF8.GetBytes("enlaces-publicos-v1"));

    /// <summary>Token para un documento de la empresa actual.</summary>
    public string Crear(string tipo, int id)
    {
        var schema = ContextoPeticion.Schema;
        return $"{WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(schema))}.{Firmar(schema, tipo, id)}";
    }

    /// <summary>Devuelve el schema de la empresa si el token es válido para ese documento; si no, null.</summary>
    public string? Validar(string tipo, int id, string token)
    {
        var partes = token.Split('.');
        if (partes.Length != 2) return null;

        string schema;
        try { schema = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(partes[0])); }
        catch (FormatException) { return null; }

        var valido = CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Firmar(schema, tipo, id)), Encoding.ASCII.GetBytes(partes[1]));
        return valido && ContextoPeticion.EsSchemaValido(schema) ? schema : null;
    }

    private string Firmar(string schema, string tipo, int id) =>
        WebEncoders.Base64UrlEncode(
            HMACSHA256.HashData(_clave, Encoding.UTF8.GetBytes($"{schema}|{tipo}|{id}")).AsSpan(0, 18).ToArray());
}
