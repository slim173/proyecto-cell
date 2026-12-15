namespace CellApi.DTOs;

public class EnviarPdfDto
{
    public string Destinatario { get; set; } = string.Empty;
}

public class ApiResponse<T>
{
    public bool Success { get; set; }
    public T? Data { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();

    public static ApiResponse<T> Ok(T data, string message = "") =>
        new() { Success = true, Data = data, Message = message };

    // El frontend muestra Message, así que en los errores también debe ir relleno
    public static ApiResponse<T> Fail(string error) => Fail(new List<string> { error });

    public static ApiResponse<T> Fail(List<string> errors) =>
        new() { Success = false, Message = string.Join(" ", errors), Errors = errors };
}

public class ApiResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();

    public static ApiResponse Ok(string message = "") =>
        new() { Success = true, Message = message };

    public static ApiResponse Fail(string error) => Fail(new List<string> { error });

    public static ApiResponse Fail(List<string> errors) =>
        new() { Success = false, Message = string.Join(" ", errors), Errors = errors };
}
