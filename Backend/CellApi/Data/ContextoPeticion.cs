using System.Text.RegularExpressions;

namespace CellApi.Data;

/// <summary>
/// Empresa (schema) y usuario en cuyo nombre se ejecuta el código actual.
/// Usa AsyncLocal para que también lo conserven las tareas lanzadas en segundo plano
/// (p. ej. emails), que siguen vivas cuando la petición HTTP ya ha terminado.
/// </summary>
public static partial class ContextoPeticion
{
    public const string SchemaRaiz = "public";

    private static readonly AsyncLocal<string?> _schema  = new();
    private static readonly AsyncLocal<string?> _usuario = new();

    public static string Schema
    {
        get => _schema.Value ?? SchemaRaiz;
        set => _schema.Value = EsSchemaValido(value)
            ? value
            : throw new InvalidOperationException("Nombre de schema no válido.");
    }

    public static string Usuario
    {
        get => _usuario.Value ?? "sistema";
        set => _usuario.Value = value;
    }

    public static bool EsSchemaValido(string? schema) =>
        schema != null && SchemaRegex().IsMatch(schema);

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex SchemaRegex();
}
