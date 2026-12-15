using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CellApi.Verifactu;

/// <summary>
/// Formatos y huella (hash) según el documento de la AEAT "Detalle de las especificaciones técnicas
/// para la generación de la huella o hash de los registros de facturación".
/// Los mismos textos se usan en la huella y en el XML: si no coinciden, la AEAT rechaza el registro.
/// </summary>
public static class VerifactuFormato
{
    public const string Version   = "1.0";
    public const string TipoHuella = "01"; // SHA-256

    private static readonly TimeZoneInfo ZonaEspana = BuscarZona();

    private static TimeZoneInfo BuscarZona()
    {
        foreach (var id in new[] { "Europe/Madrid", "Romance Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* probar la siguiente */ }
        return TimeZoneInfo.Local;
    }

    public static string Fecha(DateTime fecha) => fecha.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    public static string Importe(decimal valor) => valor.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Fecha y hora actual de España con su huso horario: 2026-12-15T10:20:30+01:00.</summary>
    public static string AhoraConHuso()
    {
        var utc   = DateTime.UtcNow;
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, ZonaEspana);
        var dto   = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), ZonaEspana.GetUtcOffset(utc));
        return dto.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    public static string HuellaAlta(VerifactuRegistro r) => Sha256(
        $"IDEmisorFactura={r.NifEmisor.Trim()}" +
        $"&NumSerieFactura={r.NumSerieFactura.Trim()}" +
        $"&FechaExpedicionFactura={Fecha(r.FechaExpedicion)}" +
        $"&TipoFactura={r.TipoFactura}" +
        $"&CuotaTotal={Importe(r.CuotaTotal ?? 0)}" +
        $"&ImporteTotal={Importe(r.ImporteTotal ?? 0)}" +
        $"&Huella={r.HuellaAnterior ?? ""}" +
        $"&FechaHoraHusoGenRegistro={r.FechaHoraHusoGen}");

    public static string HuellaAnulacion(VerifactuRegistro r) => Sha256(
        $"IDEmisorFacturaAnulada={r.NifEmisor.Trim()}" +
        $"&NumSerieFacturaAnulada={r.NumSerieFactura.Trim()}" +
        $"&FechaExpedicionFacturaAnulada={Fecha(r.FechaExpedicion)}" +
        $"&Huella={r.HuellaAnterior ?? ""}" +
        $"&FechaHoraHusoGenRegistro={r.FechaHoraHusoGen}");

    private static string Sha256(string texto) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto))); // mayúsculas

    // ── QR tributario (art. 21 Orden HAC/1177/2024) ──────────────────
    public static string UrlQr(bool produccion, string nif, string numSerie, DateTime fecha, decimal importeTotal)
    {
        var host = produccion ? "https://www2.agenciatributaria.gob.es" : "https://prewww2.aeat.es";
        return $"{host}/wlpl/TIKE-CONT/ValidarQR" +
               $"?nif={Uri.EscapeDataString(nif.Trim())}" +
               $"&numserie={Uri.EscapeDataString(numSerie.Trim())}" +
               $"&fecha={Fecha(fecha)}" +
               $"&importe={Importe(importeTotal)}";
    }

    public static string UrlServicio(bool produccion) => produccion
        ? "https://www1.agenciatributaria.gob.es/wlpl/TIKE-CONT/ws/SistemaFacturacion/VerifactuSOAP"
        : "https://prewww1.aeat.es/wlpl/TIKE-CONT/ws/SistemaFacturacion/VerifactuSOAP";

    /// <summary>Validación básica de formato de NIF/CIF/NIE español (9 caracteres).</summary>
    public static bool NifValido(string? nif) =>
        !string.IsNullOrWhiteSpace(nif)
        && System.Text.RegularExpressions.Regex.IsMatch(nif.Trim().ToUpperInvariant(), "^[0-9A-Z][0-9]{7}[0-9A-Z]$");
}
