using System.ComponentModel.DataAnnotations;

namespace CellApi.DTOs;

public class CitaDto
{
    public int      Id                    { get; set; }
    public string?  NumeroCita            { get; set; }
    public int      ClienteId             { get; set; }
    public string?  ClienteNombreCompleto { get; set; }
    public string?  ClienteTelefono       { get; set; }
    public DateTime FechaHora             { get; set; }
    public string   Servicio              { get; set; } = "";
    public string?  Notas                 { get; set; }
    public string?  NotasInternas         { get; set; }
    public string   Estado                { get; set; } = "";
    public DateTime FechaCreacion         { get; set; }
    public string   Origen                { get; set; } = "tienda";
}

public class CreateCitaDto
{
    [Required]
    [Range(1, int.MaxValue, ErrorMessage = "Selecciona un cliente.")]
    public int      ClienteId     { get; set; }

    [Required]
    public DateTime FechaHora     { get; set; }

    [Required]
    [MaxLength(50)]
    public string   Servicio      { get; set; } = "diagnostico";

    public string?  Notas         { get; set; }
    public string?  NotasInternas { get; set; }
}

public class UpdateCitaEstadoDto
{
    [Required]
    public string Estado { get; set; } = "";
}
