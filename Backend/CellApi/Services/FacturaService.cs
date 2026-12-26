using CellApi.Mappings;
using CellApi.DTOs;
using CellApi.Models;
using CellApi.Repositories;
using CellApi.Security;

namespace CellApi.Services;

public class FacturaService : IFacturaService
{
    private readonly IFacturaRepository     _repo;
    private readonly IVentaRepository       _ventaRepo;
    private readonly IReparacionRepository  _repRepo;
    private readonly IPdfService            _pdfService;
    private readonly IConfiguracionRepository _config;
    private readonly EnlacesPublicos        _enlaces;
    private readonly IMapper                _mapper;

    public FacturaService(
        IFacturaRepository    repo,
        IVentaRepository      ventaRepo,
        IReparacionRepository repRepo,
        IPdfService           pdfService,
        IConfiguracionRepository config,
        EnlacesPublicos       enlaces,
        IMapper               mapper)
    {
        _repo       = repo;
        _ventaRepo  = ventaRepo;
        _repRepo    = repRepo;
        _pdfService = pdfService;
        _config     = config;
        _enlaces    = enlaces;
        _mapper     = mapper;
    }

    public async Task<IEnumerable<FacturaDto>> GetAllAsync()
    {
        var facturas = await _repo.GetAllAsync();
        return facturas.Select(MapConToken).ToList();
    }

    public async Task<FacturaDto?> GetByIdAsync(int id)
    {
        var factura = await _repo.GetByIdAsync(id);
        return factura == null ? null : MapConToken(factura);
    }

    private FacturaDto MapConToken(Factura factura)
    {
        var dto = _mapper.Map<FacturaDto>(factura);
        dto.TokenPublico = _enlaces.Crear(EnlacesPublicos.Factura, factura.Id);
        return dto;
    }

    public async Task<FacturaDto> GetConLineasAsync(int id)
    {
        var factura = await _repo.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Factura {id} no encontrada.");
        if (factura.Lineas.Count == 0) factura.Lineas = await ReconstruirLineasAsync(factura);
        return _mapper.Map<FacturaDto>(factura);
    }

    public async Task<byte[]> DescargarPdfAsync(int id, string? formato = null)
    {
        var factura = await _repo.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Factura {id} no encontrada.");

        if (factura.Lineas.Count == 0)
        {
            // Las facturas manuales antiguas no guardaron sus líneas: si queda el PDF original, es el bueno
            if (factura.VentaId == null && factura.ReparacionId == null && File.Exists(factura.PdfPath))
                return await File.ReadAllBytesAsync(factura.PdfPath);
            factura.Lineas = await ReconstruirLineasAsync(factura);
        }

        return await _pdfService.GenerarFacturaPdfBytesAsync(_mapper.Map<FacturaDto>(factura), formato);
    }

    public async Task AnularAsync(int id, string motivo)
    {
        var factura = await _repo.GetByIdAsync(id)
            ?? throw new KeyNotFoundException($"Factura {id} no encontrada.");
        if (factura.Anulada)
            throw new InvalidOperationException("La factura ya está anulada.");
        if (string.IsNullOrWhiteSpace(motivo))
            throw new InvalidOperationException("Indica el motivo de la anulación.");

        await _repo.AnularAsync(id, motivo);
    }

    public async Task<CrearFacturaResponseDto> CreateManualAsync(CreateFacturaDto dto)
    {
        var lineas = dto.Lineas.Select(l => new FacturaLinea
        {
            Descripcion    = l.Descripcion,
            Cantidad       = l.Cantidad,
            PrecioUnitario = l.PrecioUnitario,
            Subtotal       = Math.Round(l.Cantidad * l.PrecioUnitario, 2)
        }).ToList();

        var pct     = dto.PorcentajeIva ?? await _config.GetIvaAsync();
        var baseImp = lineas.Sum(l => l.Subtotal);
        var iva     = Math.Round(baseImp * pct / 100, 2);

        static string? T(string? s, int max) =>
            string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();

        var factura = new Factura
        {
            ClienteId            = dto.ClienteId,
            FechaEmision         = dto.FechaEmision.Date,
            BaseImponible        = baseImp,
            PorcentajeIva        = pct,
            ImporteIva           = iva,
            Total                = baseImp + iva,
            Lineas               = lineas,
            Observaciones        = T(dto.Observaciones, 2000),
            // Sin nombre escrito: se copian los datos de la ficha del cliente
            DatosClienteManuales = !string.IsNullOrWhiteSpace(dto.ClienteNombre),
            ClienteNombre        = T(dto.ClienteNombre, 200),
            ClienteApellidos     = T(dto.ClienteApellidos, 200),
            ClienteNif           = T(dto.ClienteNif, 20)?.ToUpperInvariant(),
            ClienteDireccion     = T(dto.ClienteDireccion, 500),
        };

        var clienteNuevo = dto.ClienteId > 0 ? null : new Cliente
        {
            Nombre    = factura.ClienteNombre!,
            Apellidos = factura.ClienteApellidos,
            Nif       = factura.ClienteNif,
            Direccion = factura.ClienteDireccion,
            Email     = T(dto.ClienteEmail, 200),
            Telefono  = T(dto.ClienteTelefono, 20),
        };
        var id = await _repo.CreateAsync(factura, clienteNuevo);
        return new CrearFacturaResponseDto { Id = id, NumeroFactura = factura.NumeroFactura };
    }

    /// <summary>
    /// Para facturas anteriores a la tabla factura_lineas: deduce las líneas del documento de origen.
    /// </summary>
    private async Task<List<FacturaLinea>> ReconstruirLineasAsync(Factura factura)
    {
        if (factura.VentaId.HasValue
            && await _ventaRepo.GetByIdAsync(factura.VentaId.Value) is { Detalles.Count: > 0 } venta)
            return FacturaLinea.Cuadrar(venta.LineasFactura(), factura.BaseImponible);

        if (factura.ReparacionId.HasValue
            && await _repRepo.GetByIdAsync(factura.ReparacionId.Value) is { } rep)
            return rep.LineasFactura(factura.BaseImponible);

        return
        [
            new FacturaLinea
            {
                Descripcion    = "Servicio",
                PrecioUnitario = factura.BaseImponible,
                Subtotal       = factura.BaseImponible
            }
        ];
    }
}
