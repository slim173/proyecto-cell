namespace CellApi.Services;

/// <summary>
/// Moneda de la empresa (clave de configuración <c>moneda</c>, código ISO). Por defecto, euro.
/// Los importes se escriben siempre «12,50 DH»: número y símbolo detrás.
/// </summary>
public static class Monedas
{
    public const string Clave = "moneda";

    public record Moneda(string Codigo, string Simbolo, string Nombre, decimal[] Billetes);

    public static readonly Moneda[] Lista =
    [
        new("EUR", "€",   "Euro",                    [5, 10, 20, 50, 100]),
        new("MAD", "DH",  "Dirham marroquí",         [20, 50, 100, 200]),
        new("USD", "$",   "Dólar estadounidense",    [1, 5, 10, 20, 50, 100]),
        new("GBP", "£",   "Libra esterlina",         [5, 10, 20, 50]),
        new("CHF", "CHF", "Franco suizo",            [10, 20, 50, 100]),
        new("DZD", "DA",  "Dinar argelino",          [200, 500, 1000, 2000]),
        new("TND", "DT",  "Dinar tunecino",          [10, 20, 50]),
        new("EGP", "E£",  "Libra egipcia",           [10, 20, 50, 100, 200]),
        new("SAR", "SAR", "Riyal saudí",             [5, 10, 50, 100]),
        new("AED", "AED", "Dírham de los Emiratos",  [5, 10, 20, 50, 100]),
        new("XOF", "CFA", "Franco CFA",              [500, 1000, 2000, 5000]),
        new("MXN", "MX$", "Peso mexicano",           [20, 50, 100, 200, 500]),
    ];

    public static Moneda Buscar(string? codigo) =>
        Lista.FirstOrDefault(m => m.Codigo == (codigo ?? "").Trim().ToUpperInvariant()) ?? Lista[0];

    public static Moneda De(IReadOnlyDictionary<string, string> config) =>
        Buscar(config.GetValueOrDefault(Clave));

    public static bool Existe(string? codigo) => Lista.Any(m => m.Codigo == codigo);
}
