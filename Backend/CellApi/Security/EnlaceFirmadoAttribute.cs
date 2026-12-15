using CellApi.Data;
using CellApi.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CellApi.Security;

/// <summary>
/// Protege una acción [AllowAnonymous] con parámetro de ruta "id": exige sesión iniciada
/// o un token de <see cref="EnlacesPublicos"/> en ?t=, y fija la empresa que indica el token.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EnlaceFirmadoAttribute(string tipo) : Attribute, IAsyncActionFilter
{
    /// <summary>Permite abrir sin token los documentos de la empresa raíz (QR impresos antiguos).</summary>
    public bool PermitirSinToken { get; set; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http  = context.HttpContext;
        var token = http.Request.Query["t"].ToString();

        if (token.Length > 0)
        {
            var enlaces = http.RequestServices.GetRequiredService<EnlacesPublicos>();
            var id      = Convert.ToInt32(context.RouteData.Values["id"]);
            var schema  = enlaces.Validar(tipo, id, token);
            if (schema == null) { context.Result = new NotFoundResult(); return; }
            ContextoPeticion.Schema = schema;
            Textos.Usar(await Textos.IdiomaDeEmpresaAsync(http.RequestServices));
        }
        else if (!PermitirSinToken && http.User.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        await next();
    }
}
