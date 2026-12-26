using CellApi.DTOs;
using CellApi.Models;
using CellApi.Repositories;
using CellApi.Security;

namespace CellApi.Services;

/// <summary>
/// Pone precio a lo pedido (carta o tarifa + suplementos de las opciones) y cobra:
/// crea la venta y apunta propina, sellos de fidelidad, gasto de ingredientes y comanda de cocina.
/// Lo usan la venta de barra y el cobro de las cuentas de las mesas.
/// </summary>
public class CafeCobroService
{
    /// <summary>Todas las formas de pago que conoce el TPV (cada empresa elige las suyas en los ajustes).</summary>
    public static readonly string[] Metodos = ["efectivo", "tarjeta", "bizum"];
    public const string ClaveMetodos = "cafe_metodos";

    /// <summary>Formas de pago de la empresa. Sin ajuste guardado, todas (como antes).</summary>
    public static string[] MetodosDe(Dictionary<string, string> cfg)
    {
        var elegidos = (cfg.GetValueOrDefault(ClaveMetodos) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var r = Metodos.Where(elegidos.Contains).ToArray();
        return r.Length > 0 ? r : Metodos;
    }
    public const int     MaxLineas   = 100;
    public const int     MaxCantidad = 999;
    public const decimal MaxPropina  = 500;
    public const string  ClaveSellos   = "cafe_sellos_regalo";
    public const string  ClavePropinas = "cafe_propinas";

    private readonly CafeRepository           _repo;
    private readonly CafeExtrasRepository     _extras;
    private readonly IVentaRepository         _ventas;
    private readonly ICajaRepository          _caja;
    private readonly IConfiguracionRepository _config;
    private readonly EnlacesPublicos          _enlaces;

    public CafeCobroService(CafeRepository repo, CafeExtrasRepository extras, IVentaRepository ventas,
                            ICajaRepository caja, IConfiguracionRepository config, EnlacesPublicos enlaces)
    {
        _repo = repo; _extras = extras; _ventas = ventas; _caja = caja; _config = config; _enlaces = enlaces;
    }

    public sealed record LineaPedido(int ProductoId, int Cantidad, int[] Opciones, string? Nota, bool YaEnCocina = false);

    public sealed class LineaPrecio
    {
        public required ProductoVenta Producto { get; init; }
        public int      Cantidad    { get; set; }
        public int[]    Opciones    { get; init; } = [];
        public string?  Nota        { get; init; }
        public decimal  Unitario    { get; set; }
        public string   Descripcion { get; set; } = "";
        public bool     Regalo      { get; set; }
        public bool     YaEnCocina  { get; init; }
    }

    public static int SellosRegalo(Dictionary<string, string> cfg) =>
        int.TryParse(cfg.GetValueOrDefault(ClaveSellos), out var n) && n is > 0 and <= 100 ? n : 0;

    public static bool Propinas(Dictionary<string, string> cfg) => cfg.GetValueOrDefault(ClavePropinas) == "1";

    public static string? NotaLimpia(string? nota) =>
        string.IsNullOrWhiteSpace(nota) ? null : nota.Trim() is var t && t.Length > 120 ? t[..120] : nota.Trim();

    /// <summary>Comprueba las opciones y pone precio y nombre a cada línea.</summary>
    public async Task<(string? Error, List<LineaPrecio> Lineas)> PreciarAsync(IReadOnlyCollection<LineaPedido> pedido, int? tarifaId,
                                                                             bool exigirObligatorias = true)
    {
        var productos = await _extras.GetProductosVentaAsync(pedido.Select(l => l.ProductoId), tarifaId);
        if (pedido.Any(l => !productos.ContainsKey(l.ProductoId)))
            return ("Algún producto ya no está en la carta. Recarga la página.", []);
        var opciones = await _extras.GetOpcionesVentaAsync(pedido.SelectMany(l => l.Opciones));
        var grupos   = await _extras.GetGruposVentaAsync(productos.Values.SelectMany(p => p.Grupos));

        var lista = new List<LineaPrecio>();
        foreach (var l in pedido)
        {
            var prod = productos[l.ProductoId];
            var elegidas = new List<OpcionVenta>();
            foreach (var id in l.Opciones.Distinct())
            {
                if (!opciones.TryGetValue(id, out var o) || !prod.Grupos.Contains(o.GrupoId))
                    return ("Alguna opción ya no está disponible. Recarga la página.", []);
                elegidas.Add(o);
            }
            foreach (var gid in prod.Grupos)
            {
                if (!grupos.TryGetValue(gid, out var g)) continue;
                var n = elegidas.Count(o => o.GrupoId == gid);
                if (!g.Multiple && n > 1) return ("Solo se puede elegir una opción de cada grupo.", []);
                if (g.Obligatorio && n == 0 && exigirObligatorias) return ("Faltan opciones por elegir.", []);
            }
            elegidas = elegidas.OrderBy(o => o.OrdenGrupo).ThenBy(o => o.Orden).ToList();
            lista.Add(new LineaPrecio
            {
                Producto    = prod,
                Cantidad    = l.Cantidad,
                Opciones    = elegidas.Select(o => o.Id).OrderBy(i => i).ToArray(),
                Nota        = NotaLimpia(l.Nota),
                Unitario    = prod.Precio + elegidas.Sum(o => o.Precio),
                Descripcion = elegidas.Count == 0 ? prod.Nombre : $"{prod.Nombre} ({string.Join(", ", elegidas.Select(o => o.Nombre))})",
                YaEnCocina  = l.YaEnCocina,
            });
        }
        return (null, lista);
    }

    public sealed class Peticion
    {
        public List<LineaPedido> Lineas    { get; init; } = new();
        public string   Metodo    { get; init; } = "efectivo";
        public decimal? Entregado { get; init; }
        public int?     TarifaId  { get; init; }
        public decimal  Propina   { get; init; }
        public int?     ClienteId { get; init; }
        public List<int> Regalos  { get; init; } = new();
        public string   Origen    { get; init; } = "Barra";
        public string   Usuario   { get; init; } = "";
        /// <summary>barra, llevar o mesa.</summary>
        public string   Consumo   { get; init; } = "barra";
        /// <summary>Nº de autorización del datáfono (tarjeta) o referencia de la transferencia.</summary>
        public string?  Referencia { get; init; }
        /// <summary>Mesa o cuenta que se cobra (sale en el ticket).</summary>
        public string?  Mesa       { get; init; }
    }

    /// <summary>Dónde se consume: en la barra, para llevar o en una mesa.</summary>
    public static readonly string[] Consumos = ["barra", "llevar", "mesa"];
    public const int MaxReferencia = 40;

    public async Task<(string? Error, CafeCobroResultadoDto? Resultado)> CobrarAsync(Peticion p)
    {
        var cfg = await _config.GetAllAsync();
        var metodo = (p.Metodo ?? "").Trim().ToLowerInvariant();
        if (!MetodosDe(cfg).Contains(metodo)) return ("Forma de pago no válida.", null);
        if (p.Lineas.Count == 0) return ("El ticket está vacío.", null);
        if (p.Lineas.Count > MaxLineas || p.Lineas.Any(l => l.Cantidad is < 1 or > MaxCantidad))
            return ("Cantidad no válida.", null);
        if (p.Propina is < 0 or > MaxPropina) return ("La propina no es válida.", null);
        var propina = Math.Round(p.Propina, 2);
        var consumo = Consumos.Contains(p.Consumo) ? p.Consumo : "barra";
        // El nº de autorización del datáfono solo tiene sentido si no se paga en efectivo
        var referencia = metodo == "efectivo" || string.IsNullOrWhiteSpace(p.Referencia) ? null : p.Referencia.Trim();
        if (referencia is { Length: > MaxReferencia }) return ("La referencia del pago es demasiado larga.", null);

        if (await _caja.GetSesionAbiertaAsync() == null)
            return ("La caja está cerrada. Ábrela antes de cobrar.", null);

        string? tarifa = null;
        if (p.TarifaId is int tId && (tarifa = await _repo.GetTarifaActivaAsync(tId)) == null)
            return ("Esa tarifa ya no está disponible. Recarga la página.", null);

        // Los precios salen siempre de la carta (o de la tarifa), nunca de lo que mande el navegador
        var (error, lineas) = await PreciarAsync(p.Lineas, p.TarifaId);
        if (error != null) return (error, null);

        // Tarjeta de fidelidad: regalos con los sellos acumulados
        var porRegalo = SellosRegalo(cfg);
        CafeClienteDto? cliente = null;
        if (p.ClienteId is int cId && (cliente = await _extras.GetClienteAsync(cId)) == null)
            return ("Cliente de la tarjeta no encontrado.", null);
        if (p.Regalos.Count > 0)
        {
            if (cliente == null || porRegalo == 0) return ("Elige el cliente de la tarjeta para regalar.", null);
            if (cliente.Sellos < porRegalo * p.Regalos.Count) return ("El cliente no tiene sellos suficientes.", null);
            foreach (var pid in p.Regalos)
            {
                var l = lineas.FirstOrDefault(x => x.Producto.Id == pid && x.Producto.Sella && !x.Regalo);
                if (l == null) return ("Ese producto no se puede regalar con la tarjeta.", null);
                if (l.Cantidad == 1) { l.Regalo = true; l.Unitario = 0; l.Descripcion += " · Regalo"; }
                else
                {
                    l.Cantidad--;
                    lineas.Add(new LineaPrecio
                    {
                        Producto = l.Producto, Cantidad = 1, Opciones = l.Opciones, Nota = l.Nota, YaEnCocina = l.YaEnCocina,
                        Unitario = 0, Descripcion = l.Descripcion + " · Regalo", Regalo = true,
                    });
                }
            }
        }

        // Líneas iguales → una sola
        lineas = lineas
            .GroupBy(l => (l.Producto.Id, CafeExtrasRepository.Clave(l.Opciones), l.Nota, l.Regalo, l.YaEnCocina))
            .Select(g => { var f = g.First(); f.Cantidad = g.Sum(x => x.Cantidad); return f; })
            .ToList();

        var iva     = await _config.GetIvaAsync();
        var factor  = 1 + iva / 100;
        var conIva  = lineas.Select(l => Math.Round(l.Unitario * l.Cantidad, 2)).ToList();
        var total   = conIva.Sum();
        var baseImp = Math.Round(total / factor, 2);

        var detalles = lineas.Select((l, i) => new VentaDetalle
        {
            ProductoId     = l.Producto.Id,
            Descripcion    = l.Descripcion.Length > 300 ? l.Descripcion[..300] : l.Descripcion,
            Cantidad       = l.Cantidad,
            PrecioUnitario = Math.Round(l.Unitario / factor, 2),
            Subtotal       = Math.Round(conIva[i] / factor, 2),
            ImporteConIva  = conIva[i],
        }).ToList();
        // Las bases de las líneas tienen que sumar exactamente la base de la venta
        detalles[^1].Subtotal += baseImp - detalles.Sum(d => d.Subtotal);

        decimal cambio = 0;
        if (metodo == "efectivo" && p.Entregado is decimal entregado)
        {
            if (entregado < total + propina) return ("El dinero entregado no llega al total.", null);
            cambio = entregado - total - propina;
        }

        var venta = await _ventas.CreateAsync(new Venta
        {
            ClienteId     = await _repo.ClienteMostradorAsync(),
            BaseImponible = baseImp,
            PorcentajeIva = iva,
            ImporteIva    = total - baseImp,
            Total         = total,
            Estado        = "cobrada",
            MetodoPago    = metodo,
        }, detalles);
        await _repo.MarcarVentaAsync(venta.Id, tarifa, consumo, referencia, p.Mesa,
                                     metodo == "efectivo" ? p.Entregado : null, propina);

        var ganados = porRegalo == 0 ? 0 : lineas.Where(l => l.Producto.Sella && !l.Regalo).Sum(l => l.Cantidad);
        var sellos = await _extras.RegistrarExtrasVentaAsync(new ExtrasVenta
        {
            VentaId     = venta.Id,
            Usuario     = p.Usuario,
            Metodo      = metodo,
            Propina     = propina,
            ClienteId   = cliente?.Id,
            SellosDelta = ganados - porRegalo * p.Regalos.Count,
            Regalos     = p.Regalos.Count,
            Consumos    = lineas.Select(l => (l.Producto.Id, l.Cantidad)).ToList(),
            Origen      = $"{p.Origen} · {venta.NumeroVenta}",
            Comanda     = lineas.Where(l => l.Producto.ACocina && !l.YaEnCocina)
                                .Select(l => new CafeComandaLineaDto { Descripcion = l.Descripcion, Cantidad = l.Cantidad, Nota = l.Nota })
                                .ToList(),
        });

        return (null, new CafeCobroResultadoDto
        {
            Id           = venta.Id,
            NumeroVenta  = venta.NumeroVenta,
            Total        = total,
            Cambio       = cambio,
            Propina      = propina,
            Sellos       = sellos,
            TokenPublico = _enlaces.Crear(EnlacesPublicos.Venta, venta.Id),
        });
    }
}
