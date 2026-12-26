using System.Security.Claims;
using System.Text.RegularExpressions;
using CellApi.DTOs;
using CellApi.Models;
using CellApi.Repositories;
using CellApi.Security;
using CellApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CellApi.Controllers;

/// <summary>
/// TPV de cafetería (venta en mostrador). Cobrar y fichar: cualquier empleado.
/// Carta, precios, informes, anulaciones y corrección de fichajes: solo el encargado (rol admin).
/// </summary>
[Authorize]
[ApiController]
[Route("api/cafe")]
public partial class CafeController : ControllerBase
{
    private const int LadoFoto    = 640;
    private static readonly decimal[] Redondeos = [0.01m, 0.05m, 0.10m, 0.50m, 1m];

    private readonly CafeRepository           _repo;
    private readonly IVentaRepository         _ventas;
    private readonly ICajaRepository          _caja;
    private readonly IConfiguracionRepository _config;
    private readonly EnlacesPublicos          _enlaces;
    private readonly CafeExtrasRepository     _extras;
    private readonly CafeCobroService         _cobro;

    public CafeController(CafeRepository repo, IVentaRepository ventas, ICajaRepository caja,
                          IConfiguracionRepository config, EnlacesPublicos enlaces,
                          CafeExtrasRepository extras, CafeCobroService cobro)
    {
        _extras  = extras;
        _cobro   = cobro;
        _repo    = repo;
        _ventas  = ventas;
        _caja    = caja;
        _config  = config;
        _enlaces = enlaces;
    }

    private string Usuario   => User.FindFirstValue(ClaimTypes.Name) ?? "sistema";
    private string Nombre    => User.FindFirstValue("nombre") is { Length: > 0 } n ? n : Usuario;
    private bool   Encargado => User.IsInRole("admin");

    // ══════════ Carta ══════════

    /// <summary>Carta para el TPV: solo lo que está a la venta. Con ?todo=true (encargado) también lo oculto.</summary>
    [HttpGet("carta")]
    public async Task<IActionResult> GetCarta([FromQuery] bool todo = false)
    {
        var soloActivos   = !(todo && Encargado);
        var (cats, prods) = await _repo.GetCartaAsync(soloActivos);
        foreach (var p in prods) p.Imagen = UrlImagen(p.ImagenId);
        foreach (var c in cats)  c.Imagen = UrlImagen(c.ImagenId);
        await _extras.CompletarProductosAsync(prods);
        if (!Encargado) foreach (var p in prods) p.Coste = null;
        var cfg     = await _config.GetAllAsync();
        var moneda  = Monedas.De(cfg);
        var tarifas = await _repo.GetTarifasAsync(soloActivos);
        return Ok(ApiResponse<CafeCartaDto>.Ok(new CafeCartaDto
        {
            Categorias   = cats, Productos = prods, Iva = await _config.GetIvaAsync(),
            Tarifas      = tarifas,
            Moneda       = moneda.Codigo, Simbolo = moneda.Simbolo, Billetes = moneda.Billetes.ToList(),
            Grupos       = await _extras.GetGruposAsync(soloActivas: soloActivos),
            TarifaAuto   = TarifaQueToca(tarifas, HoraEmpresa.AhoraConfigurada() ?? AgendaWeb.Ahora()),
            Propinas     = CafeCobroService.Propinas(cfg),
            SellosRegalo = CafeCobroService.SellosRegalo(cfg),
            AvisosStock  = Encargado ? await _extras.ContarBajoMinimoAsync() : 0,
            Metodos      = CafeCobroService.MetodosDe(cfg).ToList(),
        }));
    }

    /// <summary>Tarifa activa cuyo horario incluye este momento (la primera por orden).</summary>
    public static int? TarifaQueToca(IEnumerable<CafeTarifaDto> tarifas, DateTime ahora)
    {
        var dia  = ((int)ahora.DayOfWeek + 6) % 7;   // 0 = lunes
        var hora = TimeOnly.FromDateTime(ahora);
        foreach (var t in tarifas.Where(t => t.Activo))
        {
            if (!TimeOnly.TryParse(t.HoraDesde, out var d) || !TimeOnly.TryParse(t.HoraHasta, out var h)) continue;
            if ((t.Dias & (1 << dia)) == 0) continue;
            if (d <= h ? hora >= d && hora < h : hora >= d || hora < h) return t.Id;   // también franjas que pasan de medianoche
        }
        return null;
    }

    /// <summary>Las fotos de la carta son públicas (como un menú en la puerta) y nunca cambian:
    /// al sustituir una foto, la nueva tiene otro número.</summary>
    private static string? UrlImagen(int? id) =>
        id is int i ? $"/api/cafe/imagen/{i}?e={Data.ContextoPeticion.Schema}" : null;

    [AllowAnonymous]
    [HttpGet("imagen/{id:int}")]
    public async Task<IActionResult> Imagen(int id, [FromQuery] string? e)
    {
        var schema = string.IsNullOrEmpty(e) ? Data.ContextoPeticion.SchemaRaiz : e;
        if (!Data.ContextoPeticion.EsSchemaValido(schema)) return NotFound();
        try
        {
            if (await _repo.ObtenerImagenAsync(schema, id) is not { } img) return NotFound();
            Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return File(img.Contenido, img.Tipo);
        }
        catch (Npgsql.PostgresException) { return NotFound(); }
    }

    [Authorize(Roles = "admin")]
    [HttpPost("productos/{id:int}/imagen")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public Task<IActionResult> SubirImagen(int id, IFormFile? archivo) =>
        SubirFoto(id, archivo, CafeRepository.Productos, "Producto no encontrado.");

    [Authorize(Roles = "admin")]
    [HttpPost("categorias/{id:int}/imagen")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public Task<IActionResult> SubirImagenCategoria(int id, IFormFile? archivo) =>
        SubirFoto(id, archivo, CafeRepository.Categorias, "Categoría no encontrada.");

    [Authorize(Roles = "admin")]
    [HttpDelete("categorias/{id:int}/imagen")]
    public async Task<IActionResult> QuitarImagenCategoria(int id) =>
        await _repo.QuitarImagenAsync(id, CafeRepository.Categorias)
            ? Ok(ApiResponse.Ok("Foto quitada."))
            : NotFound(ApiResponse.Fail("Categoría no encontrada."));

    private async Task<IActionResult> SubirFoto(int id, IFormFile? archivo, string tabla, string noExiste)
    {
        if (archivo == null || archivo.Length == 0)
            return BadRequest(ApiResponse.Fail("No se recibió ningún archivo."));
        if (archivo.Length > ImagenWeb.MaxBytes)
            return BadRequest(ApiResponse.Fail("La foto supera los 10 MB."));
        using var ms = new MemoryStream();
        await using (var lectura = archivo.OpenReadStream()) await lectura.CopyToAsync(ms);
        if (ImagenWeb.Preparar(ms.ToArray(), LadoFoto, 200 * 1024) is not { } img)
            return BadRequest(ApiResponse.Fail("Usa una imagen JPG, PNG o WebP."));
        var nueva = await _repo.PonerImagenAsync(id, img.Datos, img.Tipo, tabla);
        return nueva == null
            ? NotFound(ApiResponse.Fail(noExiste))
            : Ok(ApiResponse<string>.Ok(UrlImagen(nueva)!, "Foto guardada."));
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("productos/{id:int}/imagen")]
    public async Task<IActionResult> QuitarImagen(int id) =>
        await _repo.QuitarImagenAsync(id)
            ? Ok(ApiResponse.Ok("Foto quitada."))
            : NotFound(ApiResponse.Fail("Producto no encontrado."));

    // ══════════ Tarifas ══════════

    [Authorize(Roles = "admin")]
    [HttpPost("tarifas")]
    public async Task<IActionResult> GuardarTarifa([FromBody] CafeTarifaDto dto)
    {
        dto.Nombre = (dto.Nombre ?? "").Trim();
        if (dto.Nombre.Length is 0 or > 60)
            return BadRequest(ApiResponse.Fail("El nombre de la tarifa es obligatorio (máx. 60 caracteres)."));
        dto.Color = string.IsNullOrWhiteSpace(dto.Color) ? null : dto.Color.Trim().ToLowerInvariant();
        if (dto.Color != null && !ColorRegex().IsMatch(dto.Color))
            return BadRequest(ApiResponse.Fail("Color no válido."));
        if (await _repo.ExisteNombreTarifaAsync(dto.Nombre, dto.Id))
            return BadRequest(ApiResponse.Fail("Ya hay una tarifa con ese nombre."));
        if (string.IsNullOrWhiteSpace(dto.HoraDesde) && string.IsNullOrWhiteSpace(dto.HoraHasta))
            dto.HoraDesde = dto.HoraHasta = null;
        else if (!TimeOnly.TryParse(dto.HoraDesde, out var hd) || !TimeOnly.TryParse(dto.HoraHasta, out var hh) || hd == hh)
            return BadRequest(ApiResponse.Fail("El horario de la tarifa no es válido."));
        else { dto.HoraDesde = hd.ToString("HH:mm"); dto.HoraHasta = hh.ToString("HH:mm"); }
        if (dto.Dias is < 1 or > 127) return BadRequest(ApiResponse.Fail("Elige al menos un día."));
        var id = await _repo.GuardarTarifaAsync(dto);
        if (id == 0) return NotFound(ApiResponse.Fail("Tarifa no encontrada."));
        return Ok(ApiResponse<int>.Ok(id, "Tarifa guardada."));
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("tarifas/{id:int}")]
    public async Task<IActionResult> BorrarTarifa(int id) =>
        await _repo.BorrarTarifaAsync(id)
            ? Ok(ApiResponse.Ok("Tarifa borrada."))
            : NotFound(ApiResponse.Fail("Tarifa no encontrada."));

    /// <summary>Precios propios de la tarifa. Un precio vacío vuelve al de la carta.</summary>
    [Authorize(Roles = "admin")]
    [HttpPut("tarifas/{id:int}/precios")]
    public async Task<IActionResult> GuardarPreciosTarifa(int id, [FromBody] List<CafeTarifaPrecioDto> precios)
    {
        if (precios == null || precios.Count > 2000 || precios.Any(p => p.Precio is < 0 or > 99999))
            return BadRequest(ApiResponse.Fail("El precio no es válido."));
        foreach (var p in precios) if (p.Precio is decimal d) p.Precio = Math.Round(d, 2);
        return await _repo.GuardarPreciosTarifaAsync(id, precios)
            ? Ok(ApiResponse.Ok("Precios guardados."))
            : NotFound(ApiResponse.Fail("Tarifa no encontrada."));
    }

    /// <summary>Sube o baja a la vez los precios de la carta o de una tarifa.</summary>
    [Authorize(Roles = "admin")]
    [HttpPost("precios/ajustar")]
    public async Task<IActionResult> AjustarPrecios([FromBody] CafeAjustePreciosDto dto)
    {
        if (dto.Porcentaje is < -90 or > 500 || dto.Porcentaje == 0)
            return BadRequest(ApiResponse.Fail("El porcentaje no es válido (entre -90 % y +500 %)."));
        if (!Redondeos.Contains(dto.Redondeo))
            return BadRequest(ApiResponse.Fail("Redondeo no válido."));
        if (dto.TarifaId is int t && !(await _repo.GetTarifasAsync(false)).Any(x => x.Id == t))
            return NotFound(ApiResponse.Fail("Tarifa no encontrada."));
        var n = await _repo.AjustarPreciosAsync(dto);
        return Ok(ApiResponse<int>.Ok(n, "Precios cambiados."));
    }

    // ══════════ Ajustes: moneda e IVA ══════════

    [HttpGet("ajustes")]
    public async Task<IActionResult> GetAjustes()
    {
        var cfg = await _config.GetAllAsync();
        return Ok(ApiResponse<CafeAjustesDto>.Ok(new CafeAjustesDto
        {
            Moneda  = Monedas.De(cfg).Codigo,
            Iva     = await _config.GetIvaAsync(),
            Propinas     = CafeCobroService.Propinas(cfg),
            SellosRegalo = CafeCobroService.SellosRegalo(cfg),
            Metodos      = CafeCobroService.MetodosDe(cfg).ToList(),
            ZonaHoraria  = cfg.GetValueOrDefault(HoraEmpresa.Clave, ""),
            Zonas        = HoraEmpresa.Zonas.Select(z => new CafeZonaDto { Id = z.Id, Nombre = z.Nombre }).ToList(),
            IdFiscal       = cfg.GetValueOrDefault("empresa_cif", ""),
            EtiquetaFiscal = PerfilPais.EtiquetaFiscal(cfg.GetValueOrDefault("empresa_pais")),
            IdentificadorIf  = cfg.GetValueOrDefault(PerfilPais.ClaveIf, ""),
            RegistroComercio = cfg.GetValueOrDefault(PerfilPais.ClaveRc, ""),
            Patente          = cfg.GetValueOrDefault(PerfilPais.ClavePatente, ""),
            Monedas = Monedas.Lista.Select(m => new CafeMonedaDto { Codigo = m.Codigo, Simbolo = m.Simbolo, Nombre = m.Nombre }).ToList(),
        }));
    }

    [Authorize(Roles = "admin")]
    [HttpPut("ajustes")]
    public async Task<IActionResult> GuardarAjustes([FromBody] CafeAjustesDto dto)
    {
        var codigo = (dto.Moneda ?? "").Trim().ToUpperInvariant();
        if (!Monedas.Existe(codigo))
            return BadRequest(ApiResponse.Fail("Moneda no válida."));
        if (dto.Iva is < 0 or > 30)
            return BadRequest(ApiResponse.Fail("El IVA tiene que estar entre 0 y 30 %."));
        if (dto.SellosRegalo is < 0 or > 100)
            return BadRequest(ApiResponse.Fail("Los sellos para un regalo tienen que estar entre 0 y 100."));
        var metodos = dto.Metodos?.Select(m => (m ?? "").Trim().ToLowerInvariant()).Distinct().ToList();
        if (metodos != null && (metodos.Count == 0 || metodos.Any(m => !CafeCobroService.Metodos.Contains(m))))
            return BadRequest(ApiResponse.Fail("Elige al menos una forma de pago."));
        var zona = dto.ZonaHoraria?.Trim();
        if (!string.IsNullOrEmpty(zona) && !HoraEmpresa.Valida(zona))
            return BadRequest(ApiResponse.Fail("Zona horaria no válida."));
        var idFiscal = dto.IdFiscal?.Trim();
        if (idFiscal?.Length > 30)
            return BadRequest(ApiResponse.Fail("El identificador fiscal es demasiado largo."));
        var otrosIds = new[] { (PerfilPais.ClaveIf, dto.IdentificadorIf), (PerfilPais.ClaveRc, dto.RegistroComercio), (PerfilPais.ClavePatente, dto.Patente) }
            .Where(x => x.Item2 != null).Select(x => (Clave: x.Item1, Valor: x.Item2!.Trim())).ToList();
        if (otrosIds.Any(x => x.Valor.Length > 30))
            return BadRequest(ApiResponse.Fail("El identificador fiscal es demasiado largo."));
        await _config.SetValorAsync(Monedas.Clave, codigo);
        if (metodos != null)
            await _config.SetValorAsync(CafeCobroService.ClaveMetodos, string.Join(",", CafeCobroService.Metodos.Where(metodos.Contains)));
        if (zona != null)
        {
            await _config.SetValorAsync(HoraEmpresa.Clave, zona);
            HoraEmpresa.Olvidar(Data.ContextoPeticion.Schema);
        }
        if (idFiscal != null) await _config.SetValorAsync("empresa_cif", idFiscal);
        foreach (var (clave, valor) in otrosIds) await _config.SetValorAsync(clave, valor);
        await _config.SetValorAsync(CafeCobroService.ClavePropinas, dto.Propinas ? "1" : "0");
        await _config.SetValorAsync(CafeCobroService.ClaveSellos, dto.SellosRegalo.ToString());
        await _config.SetValorAsync("iva_porcentaje", Math.Round(dto.Iva, 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Ok(ApiResponse.Ok("Ajustes guardados."));
    }

    // ══════════ Importar carta ══════════

    [Authorize(Roles = "admin")]
    [HttpPost("importar")]
    [RequestSizeLimit(4 * 1024 * 1024)]
    public async Task<IActionResult> Importar([FromBody] CafeImportarDto dto)
    {
        var (filas, errores) = ImportadorCarta.Leer(dto.Csv);
        if (filas.Count == 0)
            return BadRequest(ApiResponse.Fail(errores.FirstOrDefault() ?? "El archivo está vacío."));
        var r = await _repo.ImportarAsync(filas, guardar: !dto.Previsualizar);
        r.Errores = errores;
        return Ok(ApiResponse<CafeImportarResultadoDto>.Ok(r, r.Guardado ? "Carta importada." : "Revisa lo que se va a importar."));
    }

    [Authorize(Roles = "admin")]
    [HttpPost("categorias")]
    public async Task<IActionResult> GuardarCategoria([FromBody] CafeCategoriaDto dto)
    {
        dto.Nombre = (dto.Nombre ?? "").Trim();
        if (dto.Nombre.Length is 0 or > 100)
            return BadRequest(ApiResponse.Fail("El nombre de la categoría es obligatorio (máx. 100 caracteres)."));
        dto.NombreAr = string.IsNullOrWhiteSpace(dto.NombreAr) ? null : dto.NombreAr.Trim();
        if (dto.NombreAr?.Length > 100)
            return BadRequest(ApiResponse.Fail("El nombre en árabe es demasiado largo."));
        dto.Color = string.IsNullOrWhiteSpace(dto.Color) ? null : dto.Color.Trim().ToLowerInvariant();
        if (dto.Color != null && !ColorRegex().IsMatch(dto.Color))
            return BadRequest(ApiResponse.Fail("Color no válido."));
        dto.Icono = string.IsNullOrWhiteSpace(dto.Icono) ? null : dto.Icono.Trim();
        if (dto.Icono?.Length > 16)
            return BadRequest(ApiResponse.Fail("El icono no es válido."));

        var id = await _repo.GuardarCategoriaAsync(dto);
        if (id == 0) return NotFound(ApiResponse.Fail("Categoría no encontrada."));
        return Ok(ApiResponse<int>.Ok(id, "Categoría guardada."));
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("categorias/{id:int}")]
    public async Task<IActionResult> BorrarCategoria(int id) => await _repo.BorrarCategoriaAsync(id) switch
    {
        null  => NotFound(ApiResponse.Fail("Categoría no encontrada.")),
        false => BadRequest(ApiResponse.Fail("La categoría todavía tiene productos: bórralos o muévelos a otra antes.")),
        true  => Ok(ApiResponse.Ok("Categoría borrada.")),
    };

    [Authorize(Roles = "admin")]
    [HttpPost("productos")]
    public async Task<IActionResult> GuardarProducto([FromBody] CafeProductoDto dto)
    {
        dto.Nombre = (dto.Nombre ?? "").Trim();
        if (dto.Nombre.Length is 0 or > 200)
            return BadRequest(ApiResponse.Fail("El nombre del producto es obligatorio (máx. 200 caracteres)."));
        dto.NombreAr = string.IsNullOrWhiteSpace(dto.NombreAr) ? null : dto.NombreAr.Trim();
        if (dto.NombreAr?.Length > 200)
            return BadRequest(ApiResponse.Fail("El nombre en árabe es demasiado largo."));
        if (dto.Precio is < 0 or > 99999)
            return BadRequest(ApiResponse.Fail("El precio no es válido."));
        dto.Precio = Math.Round(dto.Precio, 2);
        dto.Icono = string.IsNullOrWhiteSpace(dto.Icono) ? null : dto.Icono.Trim();
        if (dto.Icono?.Length > 16)
            return BadRequest(ApiResponse.Fail("El icono no es válido."));
        if (dto.CategoriaId is int cat && !await _repo.ExisteCategoriaAsync(cat))
            return BadRequest(ApiResponse.Fail("Categoría no encontrada."));

        var id = await _repo.GuardarProductoAsync(dto);
        if (id == 0) return NotFound(ApiResponse.Fail("Producto no encontrado."));
        await _extras.GuardarFlagsProductoAsync(id, dto.ACocina, dto.Sella);
        await _extras.GuardarGruposProductoAsync(id, dto.Grupos ?? []);
        return Ok(ApiResponse<int>.Ok(id, "Producto guardado."));
    }

    [Authorize(Roles = "admin")]
    [HttpDelete("productos/{id:int}")]
    public async Task<IActionResult> BorrarProducto(int id) =>
        await _repo.BorrarProductoAsync(id)
            ? Ok(ApiResponse.Ok("Producto quitado de la carta."))
            : NotFound(ApiResponse.Fail("Producto no encontrado."));

    /// <summary>Nuevo orden de categorías o de productos (lista de ids en el orden deseado).</summary>
    [Authorize(Roles = "admin")]
    [HttpPut("orden/{tabla}")]
    public async Task<IActionResult> GuardarOrden(string tabla, [FromBody] List<int> ids)
    {
        if (tabla is not ("categorias" or "productos") || ids.Count > 2000)
            return BadRequest(ApiResponse.Fail("Datos no válidos."));
        await _repo.GuardarOrdenAsync(tabla, ids);
        return Ok(ApiResponse.Ok("Orden guardado."));
    }

    // ══════════ Cobro ══════════

    [HttpPost("cobrar")]
    public async Task<IActionResult> Cobrar([FromBody] CafeCobroDto dto)
    {
        var (error, r) = await _cobro.CobrarAsync(new CafeCobroService.Peticion
        {
            Lineas    = (dto.Lineas ?? new()).Where(l => l.Cantidad != 0)
                        .Select(l => new CafeCobroService.LineaPedido(l.ProductoId, l.Cantidad, (l.Opciones ?? new()).ToArray(), l.Nota))
                        .ToList(),
            Metodo    = dto.MetodoPago,
            Entregado = dto.Entregado,
            TarifaId  = dto.TarifaId,
            Propina   = dto.Propina,
            ClienteId = dto.ClienteId,
            Regalos   = dto.Regalos ?? new(),
            Origen    = dto.ParaLlevar ? "Para llevar" : "Barra",
            Usuario   = Usuario,
            Consumo   = dto.ParaLlevar ? "llevar" : "barra",
            Referencia = dto.Referencia,
        });
        return error != null
            ? BadRequest(ApiResponse.Fail(error))
            : Ok(ApiResponse<CafeCobroResultadoDto>.Ok(r!, "Cobrado."));
    }

    /// <summary>Ventas de un día (hoy por defecto). Un camarero ve solo las suyas.</summary>
    [HttpGet("ventas")]
    public async Task<IActionResult> GetVentas([FromQuery] DateTime? dia, [FromQuery] int limite = 50)
    {
        var lista = await _repo.GetVentasAsync(dia ?? HoraEmpresa.Hoy(), Encargado ? null : Usuario, Math.Clamp(limite, 1, 500));
        foreach (var v in lista) v.TokenPublico = _enlaces.Crear(EnlacesPublicos.Venta, v.Id);
        return Ok(ApiResponse<List<CafeVentaResumenDto>>.Ok(lista));
    }

    [Authorize(Roles = "admin")]
    [HttpPost("ventas/{id:int}/anular")]
    public async Task<IActionResult> Anular(int id)
    {
        try
        {
            await _ventas.AnularAsync(id);
            await _extras.RevertirVentaAsync(id, Usuario);
            return Ok(ApiResponse.Ok("Venta anulada."));
        }
        catch (KeyNotFoundException) { return NotFound(ApiResponse.Fail("Venta no encontrada.")); }
        catch (InvalidOperationException e) { return BadRequest(ApiResponse.Fail(e.Message)); }
    }

    // ══════════ Fichajes ══════════

    [HttpGet("fichaje")]
    public async Task<IActionResult> GetEstadoFichaje() =>
        Ok(ApiResponse<FichajeEstadoDto>.Ok(await _repo.GetEstadoAsync(Usuario)));

    [HttpPost("fichaje/entrada")]
    public async Task<IActionResult> FicharEntrada()
    {
        var f = await _repo.EntrarAsync(Usuario, Nombre, null);
        return f == null
            ? BadRequest(ApiResponse.Fail("Ya has fichado la entrada."))
            : Ok(ApiResponse<FichajeDto>.Ok(f, "Entrada fichada."));
    }

    [HttpPost("fichaje/salida")]
    public async Task<IActionResult> FicharSalida()
    {
        var f = await _repo.SalirAsync(Usuario);
        return f == null
            ? BadRequest(ApiResponse.Fail("No has fichado la entrada."))
            : Ok(ApiResponse<FichajeDto>.Ok(f, "Salida fichada."));
    }

    /// <summary>Fichajes entre dos fechas. Un camarero solo ve los suyos.</summary>
    [HttpGet("fichajes")]
    public async Task<IActionResult> GetFichajes([FromQuery] DateTime? desde, [FromQuery] DateTime? hasta, [FromQuery] string? usuario)
    {
        var h = (hasta ?? HoraEmpresa.Hoy()).Date;
        var d = (desde ?? h.AddDays(-30)).Date;
        if (d > h || (h - d).TotalDays > 400)
            return BadRequest(ApiResponse.Fail("Rango de fechas no válido."));
        var quien = Encargado ? (string.IsNullOrWhiteSpace(usuario) ? null : usuario.Trim()) : Usuario;
        return Ok(ApiResponse<List<FichajeDto>>.Ok(await _repo.GetFichajesAsync(d, h, quien)));
    }

    [Authorize(Roles = "admin")]
    [HttpPut("fichajes/{id:int}")]
    public async Task<IActionResult> EditarFichaje(int id, [FromBody] FichajeEditDto dto)
    {
        if (dto.Salida is DateTime s && s < dto.Entrada)
            return BadRequest(ApiResponse.Fail("La salida no puede ser anterior a la entrada."));
        if (dto.Entrada > HoraEmpresa.Ahora().AddMinutes(5) || dto.Salida > HoraEmpresa.Ahora().AddMinutes(5))
            return BadRequest(ApiResponse.Fail("No se puede fichar en el futuro."));
        dto.Nota = string.IsNullOrWhiteSpace(dto.Nota) ? null : dto.Nota.Trim();
        if (dto.Nota?.Length > 300)
            return BadRequest(ApiResponse.Fail("La nota es demasiado larga (máx. 300 caracteres)."));

        return await _repo.EditarFichajeAsync(id, dto, Usuario) switch
        {
            null  => BadRequest(ApiResponse.Fail("Ese empleado ya tiene otro fichaje sin salida.")),
            false => NotFound(ApiResponse.Fail("Fichaje no encontrado.")),
            true  => Ok(ApiResponse.Ok("Fichaje corregido.")),
        };
    }

    // ══════════ Informe ══════════

    [Authorize(Roles = "admin")]
    [HttpGet("informe")]
    public async Task<IActionResult> GetInforme([FromQuery] DateTime? desde, [FromQuery] DateTime? hasta)
    {
        var h = (hasta ?? HoraEmpresa.Hoy()).Date;
        var d = (desde ?? h).Date;
        if (d > h || (h - d).TotalDays > 400)
            return BadRequest(ApiResponse.Fail("Rango de fechas no válido."));
        var inf = await _repo.GetInformeAsync(d, h);
        await _extras.CompletarInformeAsync(inf);
        inf.Simbolo = Monedas.De(await _config.GetAllAsync()).Simbolo;
        return Ok(ApiResponse<CafeInformeDto>.Ok(inf));
    }

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex ColorRegex();
}
