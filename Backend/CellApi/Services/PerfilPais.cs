namespace CellApi.Services;

/// <summary>
/// Cómo nace una cafetería según su país: moneda, IVA/TVA, hora, formas de pago y cómo se llama el
/// identificador fiscal en el ticket. El TPV está pensado para Marruecos: es lo que sale si no se dice otro país.
/// </summary>
public static class PerfilPais
{
    public record Perfil(string Pais, string Moneda, decimal Iva, string ZonaHoraria, string[] Metodos, string EtiquetaFiscal);

    /// <summary>Marruecos: dírham, TVA de restauración del 10 %, hora de Casablanca, efectivo y tarjeta, ICE en el ticket.</summary>
    public static readonly Perfil Marruecos = new("MA", "MAD", 10m, "Africa/Casablanca", ["efectivo", "tarjeta"], "ICE");

    /// <summary>España: euro, IVA de hostelería del 10 %, hora peninsular, también Bizum, NIF en el ticket.</summary>
    public static readonly Perfil Espana = new("ES", "EUR", 10m, "Europe/Madrid", ["efectivo", "tarjeta", "bizum"], "NIF");

    public static Perfil DeCafeteria(string? pais) => (pais ?? "").Trim().ToUpperInvariant() == "ES" ? Espana : Marruecos;

    /// <summary>Nombre del identificador fiscal de la empresa en sus tickets.</summary>
    public static string EtiquetaFiscal(string? pais) => (pais ?? "").Trim().ToUpperInvariant() switch
    {
        "MA" => "ICE",
        _    => "NIF",
    };

    // Marruecos: además del ICE, el ticket lleva IF, RC y patente (TP)
    public const string ClaveIf      = "empresa_if";
    public const string ClaveRc      = "empresa_rc";
    public const string ClavePatente = "empresa_patente";

    /// <summary>Línea «IF: … · RC: … · TP: …» con los que estén rellenos (vacía si ninguno o si no es Marruecos).</summary>
    public static string OtrosIdentificadores(Dictionary<string, string> cfg)
    {
        if (EtiquetaFiscal(cfg.GetValueOrDefault("empresa_pais")) != "ICE") return "";
        var partes = new[] { ("IF", ClaveIf), ("RC", ClaveRc), ("TP", ClavePatente) }
            .Select(x => (x.Item1, Valor: cfg.GetValueOrDefault(x.Item2, "").Trim()))
            .Where(x => x.Valor.Length > 0)
            .Select(x => $"{x.Item1}: {x.Valor}");
        return string.Join(" · ", partes);
    }
}
