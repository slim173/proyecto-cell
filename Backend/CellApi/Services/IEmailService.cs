namespace CellApi.Services;

public interface IEmailService
{
    /// <summary>Envía el correo. Devuelve null si se envió, o el motivo por el que no salió.</summary>
    Task<string?> SendAsync(
        string destinatario,
        string asunto,
        string cuerpo,
        string tipo,
        string referenciaTipo,
        int referenciaId,
        byte[]? adjuntoPdf = null,
        string? nombreAdjunto = null);
}
