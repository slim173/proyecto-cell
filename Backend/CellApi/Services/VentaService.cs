using CellApi.Mappings;
using CellApi.DTOs;
using CellApi.Models;
using CellApi.Repositories;
using CellApi.Security;

namespace CellApi.Services;

public class VentaService : IVentaService
{
    private readonly IVentaRepository         _ventaRepo;
    private readonly IClienteRepository       _clienteRepo;
    private readonly IFacturaRepository       _facturaRepo;
    private readonly IFacturaService          _facturas;
    private readonly IEmailService            _emailService;
    private readonly IConfiguracionRepository _config;
    private readonly EnlacesPublicos          _enlaces;
    private readonly IMapper                  _mapper;

    public VentaService(
        IVentaRepository ventaRepo,
        IClienteRepository clienteRepo,
        IFacturaRepository facturaRepo,
        IFacturaService facturas,
        IEmailService emailService,
        IConfiguracionRepository config,
        EnlacesPublicos enlaces,
        IMapper mapper)
    {
        _ventaRepo    = ventaRepo;
        _clienteRepo  = clienteRepo;
        _facturaRepo  = facturaRepo;
        _facturas     = facturas;
        _emailService = emailService;
        _config       = config;
        _enlaces      = enlaces;
        _mapper       = mapper;
    }

    public async Task<IEnumerable<VentaDto>> GetAllAsync()
    {
        var ventas = await _ventaRepo.GetAllAsync();
        return _mapper.Map<IEnumerable<VentaDto>>(ventas);
    }

    public async Task<VentaDto?> GetByIdAsync(int id)
    {
        var venta = await _ventaRepo.GetByIdAsync(id);
        if (venta == null) return null;
        var dto = _mapper.Map<VentaDto>(venta);
        dto.TokenPublico = _enlaces.Crear(EnlacesPublicos.Venta, id);
        return dto;
    }

    public async Task<VentaDto> CreateAsync(CreateVentaDto dto)
    {
        _ = await _clienteRepo.GetByIdAsync(dto.ClienteId)
            ?? throw new KeyNotFoundException($"Cliente {dto.ClienteId} no encontrado.");

        var porcentajeIva = await _config.GetIvaAsync();
        var detalles = dto.Detalles.Select(item => new VentaDetalle
        {
            ProductoId     = item.ProductoId,
            Descripcion    = item.Descripcion,
            Cantidad       = item.Cantidad,
            PrecioUnitario = item.PrecioUnitario,
            Subtotal       = Math.Round(item.Cantidad * item.PrecioUnitario, 2)
        }).ToList();

        var subtotalLineas = detalles.Sum(d => d.Subtotal);
        var descuento      = Math.Max(dto.Descuento, 0m);
        var descuentoReal  = dto.TipoDescuento == "porcentaje"
            ? Math.Round(subtotalLineas * descuento / 100, 2)
            : Math.Round(descuento, 2);
        if (descuentoReal > subtotalLineas)
            throw new InvalidOperationException("El descuento no puede ser mayor que el importe de la venta.");

        var baseImponible = subtotalLineas - descuentoReal;
        var importeIva    = Math.Round(baseImponible * porcentajeIva / 100, 2);

        // Venta, stock, factura y caja se guardan en una única transacción
        var venta = await _ventaRepo.CreateAsync(new Venta
        {
            ClienteId      = dto.ClienteId,
            BaseImponible  = baseImponible,
            PorcentajeIva  = porcentajeIva,
            ImporteIva     = importeIva,
            Descuento      = descuentoReal,
            TipoDescuento  = dto.TipoDescuento,
            Estado         = "cobrada",
            MetodoPago     = dto.MetodoPago,
            Observaciones  = dto.Observaciones,
            Total          = baseImponible + importeIva
        }, detalles);

        return _mapper.Map<VentaDto>(venta);
    }

    public Task UpdateEstadoAsync(int id, string estado) => estado switch
    {
        "cobrada" => _ventaRepo.MarcarCobradaAsync(id),
        "anulada" => _ventaRepo.AnularAsync(id),
        _         => throw new ArgumentException($"No se puede cambiar una venta al estado '{estado}'.")
    };

    public async Task EnviarFacturaAsync(int id)
    {
        var venta = await _ventaRepo.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Venta {id} no encontrada.");

        var factura = await _facturaRepo.GetByVentaIdAsync(id)
            ?? throw new InvalidOperationException($"No existe factura para la venta {id}.");

        if (string.IsNullOrWhiteSpace(venta.ClienteEmail))
            throw new InvalidOperationException("El cliente no tiene email registrado.");

        var pdfBytes  = await _facturas.DescargarPdfAsync(factura.Id);
        var nombrePdf = $"Factura_{factura.NumeroFactura}.pdf";

        var asunto = $"Factura {factura.NumeroFactura} - CellShop";
        var cuerpo = $@"
            <h2>Gracias por su compra, {venta.ClienteNombre}</h2>
            <p>Adjuntamos la factura <strong>{factura.NumeroFactura}</strong> correspondiente a su compra del {venta.Fecha:dd/MM/yyyy}.</p>
            <table>
                <tr><td><strong>Base imponible:</strong></td><td>{factura.BaseImponible:F2} €</td></tr>
                <tr><td><strong>IVA ({factura.PorcentajeIva}%):</strong></td><td>{factura.ImporteIva:F2} €</td></tr>
                <tr><td><strong>Total:</strong></td><td><strong>{factura.Total:F2} €</strong></td></tr>
            </table>
            <p>Un saludo,<br/>CellShop</p>";

        var error = await _emailService.SendAsync(
            venta.ClienteEmail,
            asunto,
            cuerpo,
            "factura_venta",
            "venta",
            id,
            pdfBytes,
            nombrePdf);
        if (error != null) throw new InvalidOperationException($"Email no enviado. {error}");

        await _ventaRepo.MarcarFacturaEnviadaAsync(id);
    }

    public async Task GenerarFacturaPendienteAsync(int id)
    {
        var venta = await _ventaRepo.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Venta {id} no encontrada.");

        if (venta.Estado == "anulada")
            throw new InvalidOperationException("No se puede facturar una venta anulada.");
        if (await _facturaRepo.GetByVentaIdAsync(id) != null)
            throw new InvalidOperationException("Esta venta ya tiene una factura generada.");

        await _facturaRepo.CreateAsync(venta.CrearFactura());
    }
}
