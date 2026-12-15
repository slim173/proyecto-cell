using System.Globalization;

namespace CellApi.Repositories;

public static class ConfiguracionExtensions
{
    public const decimal IvaPorDefecto = 21m;

    /// <summary>Porcentaje de IVA configurado por la empresa.</summary>
    public static async Task<decimal> GetIvaAsync(this IConfiguracionRepository repo) =>
        LeerIva(await repo.GetValorAsync("iva_porcentaje"));

    // Acepta "21", "21.0" y "21,0": en Windows en español se llegó a guardar con coma
    public static decimal LeerIva(string? valor) =>
        decimal.TryParse(valor?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var iva)
        && iva is >= 0 and <= 100 ? iva : IvaPorDefecto;
}
