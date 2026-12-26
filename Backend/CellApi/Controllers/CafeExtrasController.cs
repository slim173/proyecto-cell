using System.Security.Claims;
using CellApi.DTOs;
using CellApi.Repositories;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CellApi.Controllers;

/// <summary>
/// Mesas y cuentas abiertas, cocina, opciones de los productos, tarjeta de fidelidad, ingredientes
/// y la carta pública del QR. Atender mesas y la cocina: cualquier empleado; configurar: el encargado.
/// </summary>
[Authorize]
[ApiController]
[Route("api/cafe")]
public class CafeExtrasController : ControllerBase
{
    private readonly CafeExtrasRepository     _extras;
    private readonly CafeRepository           _repo;
    private readonly CafeCobroService         _cobro;
    private readonly IConfiguracionRepository _config;
    private readonly ICajaRepository          _caja;
    private readonly IPdfService              _pdf;

    public CafeExtrasController(CafeExtrasRepository extras, CafeRepository repo, CafeCobroService cobro,
                                IConfiguracionRepository config, ICajaRepository caja, IPdfService pdf)
    {
        _extras = extras; _repo = repo; _cobro = cobro; _config = config; _caja = caja; _pdf = pdf;
    }

    private string Usuario   => User.FindFirstValue(ClaimTypes.Name) ?? "sistema";
    private bool   Encargado => User.IsInRole("admin");
    private static IActionResult Mal(string msg) => new BadRequestObjectResult(ApiResponse.Fail(msg));

    // ══════════ Opciones de los productos ══════════

    [Authorize(Roles = "admin")]
    [HttpPost("opciones")]
    public async Task<IActionResult> GuardarGrupo([FromBody] CafeOpcionGrupoDto dto)
    {
        dto.Nombre = (dto.Nombre ?? "").Trim();
        if (dto.Nombre.Length is 0 or > 60) return Mal("El nombre del grupo es obligatorio (máx. 60 caracteres).");
        dto.Opciones = (dto.Opciones ?? new()).Where(o => !string.IsNullOrWhiteSpace(o.Nombre)).ToList();
        if (dto.Opciones.Count == 0) return Mal("Añade al menos una opción.");
        if (dto.Opciones.Count > 50) return Mal("Demasiadas opciones.");
        foreach (var o in dto.Opciones)
        {
            o.Nombre = o.Nombre.Trim();
            if (o.Nombre.Length > 60 || o.Precio is < 0 or > 9999) return Mal("Alguna opción no es válida.");
            o.Precio = Math.Round(o.Precio, 2);
        }
        var id = await _extras.GuardarGrupoAsync(dto);
        return id == 0 ? NotFound(ApiResponse.Fail("Grupo no encontrado.")) : Ok(ApiResponse<int>.Ok(id, "Opciones guardadas."));
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("opciones/{id:int}")]
    public async Task<IActionResult> BorrarGrupo(int id) =>
        await _extras.BorrarGrupoAsync(id) ? Ok(ApiResponse.Ok("Grupo borrado.")) : NotFound(ApiResponse.Fail("Grupo no encontrado."));

    // ══════════ Mesas ══════════

    [HttpGet("mesas")]
    public async Task<IActionResult> GetMesas([FromQuery] bool todas = false) =>
        Ok(ApiResponse<List<CafeMesaDto>>.Ok(await _extras.GetMesasAsync(soloActivas: !(todas && Encargado))));

    [Authorize(Roles = "admin")]
    [HttpPost("mesas")]
    public async Task<IActionResult> GuardarMesa([FromBody] CafeMesaDto dto)
    {
        dto.Nombre = (dto.Nombre ?? "").Trim();
        dto.Zona   = string.IsNullOrWhiteSpace(dto.Zona) ? null : dto.Zona.Trim();
        if (dto.Nombre.Length is 0 or > 40 || dto.Zona?.Length > 40) return Mal("El nombre de la mesa es obligatorio (máx. 40 caracteres).");
        var id = await _extras.GuardarMesaAsync(dto);
        return id == 0 ? NotFound(ApiResponse.Fail("Mesa no encontrada.")) : Ok(ApiResponse<int>.Ok(id, "Mesa guardada."));
    }

    public sealed class VariasMesasDto { public int Cuantas { get; set; } public string? Prefijo { get; set; } public string? Zona { get; set; } }

    [Authorize(Roles = "admin")]
    [HttpPost("mesas/varias")]
    public async Task<IActionResult> CrearMesas([FromBody] VariasMesasDto dto)
    {
        var prefijo = string.IsNullOrWhiteSpace(dto.Prefijo) ? "Mesa" : dto.Prefijo.Trim();
        var zona    = string.IsNullOrWhiteSpace(dto.Zona) ? null : dto.Zona.Trim();
        if (dto.Cuantas is < 1 or > 100 || prefijo.Length > 30 || zona?.Length > 40) return Mal("Datos no válidos.");
        await _extras.CrearMesasAsync(dto.Cuantas, prefijo, zona);
        return Ok(ApiResponse.Ok("Mesas creadas."));
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("mesas/{id:int}")]
    public async Task<IActionResult> BorrarMesa(int id) => await _extras.BorrarMesaAsync(id) switch
    {
        null  => NotFound(ApiResponse.Fail("Mesa no encontrada.")),
        false => Mal("La mesa tiene una cuenta abierta: cóbrala antes."),
        true  => Ok(ApiResponse.Ok("Mesa borrada.")),
    };

    /// <summary>Código QR (PNG) con la dirección de la carta de una mesa, para imprimirlo.</summary>
    [Authorize(Roles = "admin")]
    [HttpGet("qr")]
    public IActionResult Qr([FromQuery] string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto) || texto.Length > 400 ||
            !Uri.TryCreate(texto, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            return Mal("Dirección no válida.");
        return File(_pdf.GenerarQrPng(texto, 480), "image/png");
    }

    // ══════════ Cuentas abiertas ══════════

    [HttpGet("cuentas")]
    public async Task<IActionResult> GetCuentas() =>
        Ok(ApiResponse<List<CafeCuentaDto>>.Ok(await _extras.GetCuentasAbiertasAsync()));

    [HttpGet("cuentas/{id:int}")]
    public async Task<IActionResult> GetCuenta(int id) =>
        await CuentaConPrecios(id) is { } c ? Ok(ApiResponse<CafeCuentaDto>.Ok(c)) : NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta."));

    /// <summary>La cuenta con el precio de cada línea (según su tarifa).</summary>
    private async Task<CafeCuentaDto?> CuentaConPrecios(int id)
    {
        var c = await _extras.GetCuentaAsync(id);
        if (c == null || c.Lineas.Count == 0) return c;
        var tarifa = c.TarifaId is int t && await _repo.GetTarifaActivaAsync(t) != null ? c.TarifaId : null;
        var (error, precios) = await _cobro.PreciarAsync(
            c.Lineas.Select(l => new CafeCobroService.LineaPedido(l.ProductoId, l.Cantidad, l.Opciones.ToArray(), l.Nota)).ToList(),
            tarifa, exigirObligatorias: false);
        if (error != null)
        {
            // Algo ya no está en la carta: se enseña igualmente para que se pueda quitar
            foreach (var l in c.Lineas) l.Descripcion = $"#{l.ProductoId}";
            return c;
        }
        for (var i = 0; i < c.Lineas.Count; i++)
        {
            var l = c.Lineas[i]; var p = precios[i];
            l.Descripcion    = p.Descripcion;
            l.PrecioUnitario = p.Unitario;
            l.Total          = Math.Round(p.Unitario * l.Cantidad, 2);
            l.ACocina        = p.Producto.ACocina;
            l.Sella          = p.Producto.Sella;
        }
        c.Total = c.Lineas.Sum(l => l.Total);
        return c;
    }

    [HttpPost("cuentas")]
    public async Task<IActionResult> AbrirCuenta([FromBody] CafeCuentaNuevaDto dto)
    {
        string nombre;
        if (dto.MesaId is int m)
        {
            if (await _extras.NombreMesaAsync(m) is not { } mesa) return NotFound(ApiResponse.Fail("Mesa no encontrada."));
            nombre = mesa;
        }
        else
        {
            nombre = (dto.Nombre ?? "").Trim();
            if (nombre.Length is 0 or > 60) return Mal("Pon un nombre a la cuenta (máx. 60 caracteres).");
        }
        if (dto.TarifaId is int t && await _repo.GetTarifaActivaAsync(t) == null)
            return Mal("Esa tarifa ya no está disponible. Recarga la página.");
        var id = await _extras.AbrirCuentaAsync(dto.MesaId, nombre, dto.TarifaId, Usuario);
        return Ok(ApiResponse<int>.Ok(id, "Cuenta abierta."));
    }

    [HttpPut("cuentas/{id:int}")]
    public async Task<IActionResult> CambiarCuenta(int id, [FromBody] CafeCuentaCambioDto dto)
    {
        var actual = await _extras.GetCuentaAsync(id);
        if (actual == null) return NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta."));
        var nombre = (dto.Nombre ?? actual.Nombre).Trim();
        if (dto.MesaId is int m && m != actual.MesaId)
        {
            if (await _extras.NombreMesaAsync(m) is not { } mesa) return NotFound(ApiResponse.Fail("Mesa no encontrada."));
            if (dto.Nombre == null) nombre = mesa;
        }
        if (nombre.Length is 0 or > 60) return Mal("Pon un nombre a la cuenta (máx. 60 caracteres).");
        if (dto.TarifaId is int t && await _repo.GetTarifaActivaAsync(t) == null)
            return Mal("Esa tarifa ya no está disponible. Recarga la página.");
        return await _extras.CambiarCuentaAsync(id, nombre, dto.MesaId, dto.TarifaId) switch
        {
            null  => Mal("Esa mesa ya tiene una cuenta abierta."),
            false => NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta.")),
            true  => Ok(ApiResponse.Ok("Cuenta cambiada.")),
        };
    }

    [HttpPost("cuentas/{id:int}/lineas")]
    public async Task<IActionResult> AnadirLinea(int id, [FromBody] CafeLineaDto dto)
    {
        if (dto.Cantidad is < 1 or > CafeCobroService.MaxCantidad) return Mal("Cantidad no válida.");
        var opciones = (dto.Opciones ?? new()).Distinct().ToArray();
        var (error, lineas) = await _cobro.PreciarAsync([new(dto.ProductoId, dto.Cantidad, opciones, dto.Nota)], null);
        if (error != null) return Mal(error);
        return await _extras.AnadirLineaAsync(id, dto.ProductoId, dto.Cantidad, lineas[0].Opciones, lineas[0].Nota, Usuario)
            ? Ok(ApiResponse.Ok("Añadido."))
            : NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta."));
    }

    [HttpPut("cuentas/{id:int}/lineas/{linea:int}")]
    public async Task<IActionResult> CantidadLinea(int id, int linea, [FromBody] CafeCantidadDto dto)
    {
        if (dto.Cantidad is < 0 or > CafeCobroService.MaxCantidad) return Mal("Cantidad no válida.");
        return await _extras.CantidadLineaAsync(id, linea, dto.Cantidad)
            ? Ok(ApiResponse.Ok("Cambiado."))
            : NotFound(ApiResponse.Fail("Esa línea ya no está en la cuenta."));
    }

    [HttpPost("cuentas/{id:int}/cocina")]
    public async Task<IActionResult> EnviarCocina(int id)
    {
        var n = await _extras.EnviarCocinaAsync(id, Usuario, Describir);
        return n < 0 ? NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta."))
             : n == 0 ? Ok(ApiResponse<int>.Ok(0, "No hay nada nuevo para la cocina."))
             : Ok(ApiResponse<int>.Ok(n, "Enviado a cocina."));
    }

    /// <summary>Nombre con opciones de cada producto pedido, para la comanda.</summary>
    private async Task<Dictionary<(int, string), string>> Describir(IEnumerable<(int ProductoId, int[] Opciones)> lineas)
    {
        var lista = lineas.Select(l => new CafeCobroService.LineaPedido(l.ProductoId, 1, l.Opciones, null)).ToList();
        var (error, precios) = await _cobro.PreciarAsync(lista, null, exigirObligatorias: false);
        var r = new Dictionary<(int, string), string>();
        if (error != null) return r;
        for (var i = 0; i < lista.Count; i++)
            r[(lista[i].ProductoId, CafeExtrasRepository.Clave(lista[i].Opciones))] = precios[i].Descripcion;
        return r;
    }

    /// <summary>Cobra la cuenta entera o las líneas elegidas (para pagar por separado).</summary>
    [HttpPost("cuentas/{id:int}/cobrar")]
    public async Task<IActionResult> CobrarCuenta(int id, [FromBody] CafeCobroDto dto)
    {
        var cuenta = await _extras.GetCuentaAsync(id);
        if (cuenta == null) return NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta."));
        if (cuenta.Lineas.Count == 0) return Mal("La cuenta está vacía.");
        if (await _caja.GetSesionAbiertaAsync() == null) return Mal("La caja está cerrada. Ábrela antes de cobrar.");

        var lineas = await _extras.RetirarLineasAsync(id, dto.LineaIds);
        if (lineas == null) return NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta."));
        if (lineas.Count == 0) return Mal("Esas líneas ya se han cobrado. Recarga la cuenta.");

        var tarifa = cuenta.TarifaId is int t && await _repo.GetTarifaActivaAsync(t) != null ? cuenta.TarifaId : null;
        (string? Error, CafeCobroResultadoDto? Resultado) r;
        try
        {
            r = await _cobro.CobrarAsync(new CafeCobroService.Peticion
            {
                Lineas    = lineas.Select(l => new CafeCobroService.LineaPedido(l.ProductoId, l.Cantidad, l.Opciones, l.Nota, l.Enviada)).ToList(),
                Metodo    = dto.MetodoPago,
                Entregado = dto.Entregado,
                TarifaId  = tarifa,
                Propina   = dto.Propina,
                ClienteId = dto.ClienteId,
                Regalos   = dto.Regalos ?? new(),
                Origen    = cuenta.Nombre,
                Usuario   = Usuario,
                Consumo   = cuenta.MesaId != null ? "mesa" : dto.ParaLlevar ? "llevar" : "barra",
                Referencia = dto.Referencia,
                Mesa      = cuenta.Nombre,
            });
        }
        catch
        {
            await _extras.DevolverLineasAsync(id, lineas);
            throw;
        }
        if (r.Error != null)
        {
            await _extras.DevolverLineasAsync(id, lineas);
            return Mal(r.Error);
        }
        r.Resultado!.CuentaCerrada = await _extras.CerrarSiVaciaAsync(id);
        return Ok(ApiResponse<CafeCobroResultadoDto>.Ok(r.Resultado, "Cobrado."));
    }

    /// <summary>Quita una cuenta sin cobrarla: vacía la puede quitar cualquiera; con algo apuntado, el encargado.</summary>
    [HttpDelete("cuentas/{id:int}")]
    public async Task<IActionResult> AnularCuenta(int id)
    {
        var c = await _extras.GetCuentaAsync(id);
        if (c == null) return NotFound(ApiResponse.Fail("Esa cuenta ya no está abierta."));
        if (c.Lineas.Count > 0 && !Encargado) return StatusCode(403, ApiResponse.Fail("Solo el encargado puede anular una cuenta con consumiciones."));
        await _extras.AnularCuentaAsync(id);
        return Ok(ApiResponse.Ok(c.Lineas.Count > 0 ? "Cuenta anulada." : "Cuenta cerrada."));
    }

    /// <summary>Propinas en efectivo desde que se abrió la caja (no forman parte del efectivo de las ventas).</summary>
    [HttpGet("propinas/caja")]
    public async Task<IActionResult> PropinasCaja()
    {
        var sesion = await _caja.GetSesionAbiertaAsync();
        return Ok(ApiResponse<decimal>.Ok(sesion == null ? 0 : await _extras.PropinasSesionAsync(sesion.FechaApertura)));
    }

    // ══════════ Cocina ══════════

    [HttpGet("cocina")]
    public async Task<IActionResult> GetComandas() =>
        Ok(ApiResponse<List<CafeComandaDto>>.Ok(await _extras.GetComandasAsync()));

    public sealed class EstadoDto { public string Estado { get; set; } = ""; }

    [HttpPut("cocina/{id:int}")]
    public async Task<IActionResult> EstadoComanda(int id, [FromBody] EstadoDto dto)
    {
        if (dto.Estado is not ("pendiente" or "listo" or "entregado")) return Mal("Estado no válido.");
        return await _extras.EstadoComandaAsync(id, dto.Estado)
            ? Ok(ApiResponse.Ok("Comanda actualizada."))
            : NotFound(ApiResponse.Fail("Comanda no encontrada."));
    }

    // ══════════ Tarjeta de fidelidad ══════════

    [HttpGet("clientes")]
    public async Task<IActionResult> BuscarClientes([FromQuery] string? q, [FromQuery] int limite = 20) =>
        Ok(ApiResponse<List<CafeClienteDto>>.Ok(await _extras.BuscarClientesAsync(q, Math.Clamp(limite, 1, 500))));

    /// <summary>Alta rápida desde el TPV (cualquier empleado) o edición (el encargado puede corregir los sellos).</summary>
    [HttpPost("clientes")]
    public async Task<IActionResult> GuardarCliente([FromBody] CafeClienteDto dto)
    {
        dto.Nombre   = (dto.Nombre ?? "").Trim();
        dto.Telefono = CafeExtrasRepository.SoloDigitos(dto.Telefono ?? "");
        if (dto.Nombre.Length is 0 or > 100) return Mal("El nombre del cliente es obligatorio.");
        if (dto.Telefono.Length is < 6 or > 20) return Mal("El teléfono no es válido.");
        if (dto.Id != 0 && !Encargado) return StatusCode(403, ApiResponse.Fail("Solo el encargado puede cambiar los datos de un cliente."));
        if (dto.Sellos is < 0 or > 10000) return Mal("Los sellos no son válidos.");
        if (dto.Id == 0 && !Encargado) dto.Sellos = 0;
        var id = await _extras.GuardarClienteAsync(dto, cambiarSellos: Encargado);
        return id switch
        {
            null => Mal("Ya hay un cliente con ese teléfono."),
            0    => NotFound(ApiResponse.Fail("Cliente no encontrado.")),
            _    => Ok(ApiResponse<int>.Ok(id.Value, "Cliente guardado.")),
        };
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("clientes/{id:int}")]
    public async Task<IActionResult> BorrarCliente(int id) =>
        await _extras.BorrarClienteAsync(id) ? Ok(ApiResponse.Ok("Cliente borrado.")) : NotFound(ApiResponse.Fail("Cliente no encontrado."));

    // ══════════ Ingredientes y recetas ══════════

    [Authorize(Roles = "admin")]
    [HttpGet("ingredientes")]
    public async Task<IActionResult> GetIngredientes() =>
        Ok(ApiResponse<List<CafeIngredienteDto>>.Ok(await _extras.GetIngredientesAsync()));

    [Authorize(Roles = "admin")]
    [HttpPost("ingredientes")]
    public async Task<IActionResult> GuardarIngrediente([FromBody] CafeIngredienteDto dto)
    {
        dto.Nombre = (dto.Nombre ?? "").Trim();
        dto.Unidad = string.IsNullOrWhiteSpace(dto.Unidad) ? "ud" : dto.Unidad.Trim();
        if (dto.Nombre.Length is 0 or > 80 || dto.Unidad.Length > 10) return Mal("El nombre del ingrediente es obligatorio.");
        if (dto.Minimo is < 0 or > 1_000_000 || dto.Coste is < 0 or > 100_000 || dto.Stock is < -1_000_000 or > 1_000_000)
            return Mal("Algún número no es válido.");
        var id = await _extras.GuardarIngredienteAsync(dto, Usuario);
        return id == 0 ? NotFound(ApiResponse.Fail("Ingrediente no encontrado.")) : Ok(ApiResponse<int>.Ok(id, "Ingrediente guardado."));
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("ingredientes/{id:int}")]
    public async Task<IActionResult> BorrarIngrediente(int id) =>
        await _extras.BorrarIngredienteAsync(id) ? Ok(ApiResponse.Ok("Ingrediente borrado.")) : NotFound(ApiResponse.Fail("Ingrediente no encontrado."));

    [Authorize(Roles = "admin")]
    [HttpPost("ingredientes/movimiento")]
    public async Task<IActionResult> Movimiento([FromBody] CafeStockMovDto dto)
    {
        if (dto.Motivo is not ("compra" or "merma" or "recuento")) return Mal("Movimiento no válido.");
        if (dto.Cantidad is < 0 or > 1_000_000 || (dto.Motivo != "recuento" && dto.Cantidad == 0)) return Mal("La cantidad no es válida.");
        if (dto.Coste is < 0 or > 100_000) return Mal("El coste no es válido.");
        dto.Nota = string.IsNullOrWhiteSpace(dto.Nota) ? null : dto.Nota.Trim() is var n && n.Length > 200 ? n[..200] : dto.Nota.Trim();
        return await _extras.MovimientoAsync(dto, Usuario)
            ? Ok(ApiResponse.Ok("Stock actualizado."))
            : NotFound(ApiResponse.Fail("Ingrediente no encontrado."));
    }

    [Authorize(Roles = "admin")]
    [HttpGet("ingredientes/movimientos")]
    public async Task<IActionResult> GetMovimientos([FromQuery] int? ingrediente, [FromQuery] int limite = 100) =>
        Ok(ApiResponse<List<CafeStockMovFilaDto>>.Ok(await _extras.GetMovimientosAsync(ingrediente, Math.Clamp(limite, 1, 1000))));

    [Authorize(Roles = "admin")]
    [HttpGet("productos/{id:int}/receta")]
    public async Task<IActionResult> GetReceta(int id) =>
        Ok(ApiResponse<List<CafeRecetaDto>>.Ok(await _extras.GetRecetaAsync(id)));

    [Authorize(Roles = "admin")]
    [HttpPut("productos/{id:int}/receta")]
    public async Task<IActionResult> GuardarReceta(int id, [FromBody] List<CafeRecetaDto> receta)
    {
        if ((receta ?? new()).Count > 50 || receta!.Any(r => r.Cantidad is < 0 or > 100_000)) return Mal("La receta no es válida.");
        await _extras.GuardarRecetaAsync(id, receta);
        return Ok(ApiResponse.Ok("Receta guardada."));
    }

    // ══════════ Carta pública (QR de las mesas) ══════════

    /// <summary>La carta que ve el cliente al escanear el QR: sin precios de coste ni nada interno.</summary>
    [AllowAnonymous]
    [HttpGet("publica/{empresa}")]
    public async Task<IActionResult> CartaPublica(string empresa)
    {
        if (!Data.ContextoPeticion.EsSchemaValido(empresa) || empresa == Data.ContextoPeticion.SchemaRaiz)
            return NotFound(ApiResponse.Fail("Carta no encontrada."));
        var nombre = await _extras.CafeteriaPublicaAsync(empresa);
        if (nombre == null) return NotFound(ApiResponse.Fail("Carta no encontrada."));

        Data.ContextoPeticion.Schema = empresa;
        var (cats, prods) = await _repo.GetCartaAsync(soloActivos: true);
        foreach (var p in prods) p.Imagen = p.ImagenId is int i ? $"/api/cafe/imagen/{i}?e={empresa}" : null;
        foreach (var c in cats)  c.Imagen = c.ImagenId is int i ? $"/api/cafe/imagen/{i}?e={empresa}" : null;
        await _extras.CompletarProductosAsync(prods);
        foreach (var p in prods) p.Coste = null;
        var cfg = await _config.GetAllAsync();
        return Ok(ApiResponse<CafeCartaPublicaDto>.Ok(new CafeCartaPublicaDto
        {
            Empresa    = cfg.GetValueOrDefault("empresa_nombre") is { Length: > 0 } n ? n : nombre,
            Simbolo    = Monedas.De(cfg).Simbolo,
            Categorias = cats,
            Productos  = prods,
            Grupos     = await _extras.GetGruposAsync(soloActivas: true),
        }));
    }
}
