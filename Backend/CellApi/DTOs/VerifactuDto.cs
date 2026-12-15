namespace CellApi.DTOs;

public class VerifactuEstadoDto
{
    public bool Activo { get; set; }
    public string Entorno { get; set; } = "pruebas";
    public string Nif { get; set; } = string.Empty;
    public bool NifValido { get; set; }
    public bool TieneCertificado { get; set; }
    public string? CertificadoInfo { get; set; }
    public int Pendientes { get; set; }
    public int Correctos { get; set; }
    public int AceptadosErrores { get; set; }
    public int Incorrectos { get; set; }
    public string? UltimoErrorEnvio { get; set; }
    public DateTime? SiguienteEnvio { get; set; }
}

public class VerifactuConfigDto
{
    public bool Activo { get; set; }
    public string Entorno { get; set; } = "pruebas";
}

public class VerifactuRegistroDto
{
    public int Id { get; set; }
    public int FacturaId { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public string NumSerieFactura { get; set; } = string.Empty;
    public DateTime FechaExpedicion { get; set; }
    public string? TipoFactura { get; set; }
    public decimal? ImporteTotal { get; set; }
    public string Huella { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public string? Csv { get; set; }
    public string? CodigoError { get; set; }
    public string? DescripcionError { get; set; }
    public int Intentos { get; set; }
    public DateTime? FechaEnvio { get; set; }
    public DateTime FechaCreacion { get; set; }
}
