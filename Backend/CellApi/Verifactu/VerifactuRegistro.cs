namespace CellApi.Verifactu;

/// <summary>
/// Registro de facturación VeriFactu (RD 1007/2023, Orden HAC/1177/2024). Inmutable una vez creado:
/// solo cambian los campos del envío a la AEAT (estado, csv, error, intentos, fecha_envio).
/// </summary>
public class VerifactuRegistro
{
    public int Id { get; set; }
    public int FacturaId { get; set; }
    /// <summary>"alta" o "anulacion".</summary>
    public string Tipo { get; set; } = "alta";
    public string NifEmisor { get; set; } = string.Empty;
    public string NombreEmisor { get; set; } = string.Empty;
    public string NumSerieFactura { get; set; } = string.Empty;
    public DateTime FechaExpedicion { get; set; }
    /// <summary>F1 (completa) o F2 (simplificada). Solo en altas.</summary>
    public string? TipoFactura { get; set; }
    public string? DescripcionOperacion { get; set; }
    public string? DestinatarioNombre { get; set; }
    public string? DestinatarioNif { get; set; }
    public decimal? PorcentajeIva { get; set; }
    public decimal? BaseImponible { get; set; }
    public decimal? CuotaTotal { get; set; }
    public decimal? ImporteTotal { get; set; }
    public int? RegistroAnteriorId { get; set; }
    public string? HuellaAnterior { get; set; }
    /// <summary>Texto exacto usado en la huella, p. ej. 2026-12-15T10:20:30+01:00.</summary>
    public string FechaHoraHusoGen { get; set; } = string.Empty;
    public string Huella { get; set; } = string.Empty;
    public string NumeroInstalacion { get; set; } = string.Empty;
    /// <summary>pendiente · correcto · aceptado_errores · incorrecto</summary>
    public string Estado { get; set; } = "pendiente";
    public string? Csv { get; set; }
    public string? CodigoError { get; set; }
    public string? DescripcionError { get; set; }
    public int Intentos { get; set; }
    public DateTime? FechaEnvio { get; set; }
    public DateTime FechaCreacion { get; set; }

    // Datos del registro anterior para el bloque <Encadenamiento> (se rellenan al leer)
    public string? AnteriorNifEmisor { get; set; }
    public string? AnteriorNumSerie { get; set; }
    public DateTime? AnteriorFechaExpedicion { get; set; }
}
