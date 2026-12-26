namespace CellApp.Models;

// ── Auth ────────────────────────────────────────────────────────
public class LoginDto
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class AuthResponseDto
{
    public string   Token      { get; set; } = string.Empty;
    public string   Username   { get; set; } = string.Empty;
    public string   Nombre     { get; set; } = string.Empty;
    public string   Rol        { get; set; } = "empleado";
    public DateTime Expiration { get; set; }
    public string   Schema     { get; set; } = "public";
    public int?     EmpresaId  { get; set; }
    public string?  Idioma        { get; set; }
    public string   IdiomaEmpresa { get; set; } = "es";
    /// <summary>"taller" o "cafeteria".</summary>
    public string   TipoEmpresa   { get; set; } = "taller";
}

public class UsuarioAdminDto
{
    public int     Id            { get; set; }
    public string  Username      { get; set; } = string.Empty;
    public string  Nombre        { get; set; } = string.Empty;
    public string? Email         { get; set; }
    public string  Rol           { get; set; } = "empleado";
    public bool    Activo        { get; set; }
    public DateTime FechaCreacion { get; set; }
    public string? Especialidad  { get; set; }
    public bool    MostrarEnWeb  { get; set; }
}

public class CreateUsuarioDto
{
    public string  Username  { get; set; } = string.Empty;
    public string  Nombre    { get; set; } = string.Empty;
    public string  Password  { get; set; } = string.Empty;
    public string? Email     { get; set; }
    public string  Rol       { get; set; } = "empleado";
}

public class UpdateUsuarioAdminDto
{
    public string  Nombre       { get; set; } = string.Empty;
    public string? Email        { get; set; }
    public string  Rol          { get; set; } = "empleado";
    public bool    Activo       { get; set; } = true;
    public string? PasswordNueva { get; set; }
    public string? Especialidad { get; set; }
    public bool    MostrarEnWeb { get; set; }
}

public class PerfilDto
{
    public string  Username          { get; set; } = string.Empty;
    public string  Nombre            { get; set; } = string.Empty;
    public string? Email             { get; set; }
    public bool    TieneSmtpPassword { get; set; }
    public string? Idioma            { get; set; }
}

public class UpdatePerfilDto
{
    public string  Nombre             { get; set; } = string.Empty;
    public string? Email              { get; set; }
    public string? PasswordActual     { get; set; }
    public string? PasswordNueva      { get; set; }
    public string? SmtpPasswordNueva  { get; set; }
}

// ── Empresa / Configuración ─────────────────────────────────────
public class EmpresaDto
{
    public string  Nombre            { get; set; } = string.Empty;
    public string? Cif               { get; set; }
    public string? Direccion         { get; set; }
    public string? Ciudad            { get; set; }
    public string? CodigoPostal      { get; set; }
    public string? Telefono          { get; set; }
    public string? Email             { get; set; }
    public string? Web               { get; set; }
    public string? PieFactura        { get; set; }
    public decimal IvaPorcentaje     { get; set; } = 21;
    public string? SmtpHost          { get; set; }
    public int     SmtpPuerto        { get; set; } = 587;
    public bool    SmtpSsl           { get; set; } = true;
    public string? SmtpUsuario       { get; set; }
    public string? SmtpFromName      { get; set; }
    public string? SmtpFromEmail     { get; set; }
    public bool    TieneSmtpPassword { get; set; }
    public string? WaMsgEntrada      { get; set; }
    public string? WaMsgListo        { get; set; }
    public string? WaMsgRecordatorio { get; set; }
    // WhatsApp API / Twilio
    public bool    WhatsappActivo        { get; set; }
    public string? TwilioAccountSid     { get; set; }
    public bool    TieneTwilioAuthToken  { get; set; }
    public string? TwilioWhatsappFrom    { get; set; }
    public string? TwilioContentSid      { get; set; }
    public bool    RecordatorioActivo    { get; set; }
    public int     RecordatorioDias    { get; set; } = 3;
    // Print settings
    public string  TicketFormato      { get; set; } = "a4";
    public string? ClausulaReparacion { get; set; }
    public string? ClausulaRecogida   { get; set; }
    public bool    TicketMostrarQr    { get; set; } = true;
    public string? LogoUrl            { get; set; }
    public List<string> Portada       { get; set; } = new();
    public string? UrlPublica         { get; set; }
    public string  Idioma            { get; set; } = "es";
    public string? Pais              { get; set; }
    public string? UrlPortal          { get; set; }
    // Página pública y citas por la web
    public string? Horario           { get; set; }
    public string? CitaFranjas       { get; set; } = "10:00-14:00,17:00-20:30";
    public string? CitaDias          { get; set; } = "1,2,3,4,5,6";
    public string? CitaFranjasSabado { get; set; }
    public string? CitaFranjasVerano { get; set; }
    public int     CitaMinutos       { get; set; } = 30;
    public bool    CitasWeb          { get; set; } = true;
}

public class UpdateEmpresaDto
{
    public string  Nombre          { get; set; } = string.Empty;
    public string? Cif             { get; set; }
    public string? Direccion       { get; set; }
    public string? Ciudad          { get; set; }
    public string? CodigoPostal    { get; set; }
    public string? Telefono        { get; set; }
    public string? Email           { get; set; }
    public string? Web             { get; set; }
    public string? PieFactura      { get; set; }
    public decimal IvaPorcentaje   { get; set; } = 21;
    public string? SmtpHost        { get; set; }
    public int     SmtpPuerto      { get; set; } = 587;
    public bool    SmtpSsl         { get; set; } = true;
    public string? SmtpUsuario     { get; set; }
    public string? SmtpPassword    { get; set; }  // null = no cambiar
    public string? SmtpFromName    { get; set; }
    public string? SmtpFromEmail   { get; set; }
    public string? WaMsgEntrada      { get; set; }
    public string? WaMsgListo        { get; set; }
    public string? WaMsgRecordatorio { get; set; }
    // WhatsApp API / Twilio
    public bool    WhatsappActivo        { get; set; }
    public string? TwilioAccountSid     { get; set; }
    public string? TwilioAuthToken      { get; set; }
    public string? TwilioWhatsappFrom   { get; set; }
    public string? TwilioContentSid     { get; set; }
    public bool    RecordatorioActivo   { get; set; }
    public int     RecordatorioDias    { get; set; } = 3;
    // Print settings
    public string  TicketFormato      { get; set; } = "a4";
    public string? ClausulaReparacion { get; set; }
    public string? ClausulaRecogida   { get; set; }
    public bool    TicketMostrarQr    { get; set; } = true;
    public string? UrlPublica         { get; set; }
    public string  Idioma            { get; set; } = "es";
    public string? Pais              { get; set; }
    public string? UrlPortal          { get; set; }
    // Página pública y citas por la web
    public string? Horario           { get; set; }
    public string? CitaFranjas       { get; set; } = "10:00-14:00,17:00-20:30";
    public string? CitaDias          { get; set; } = "1,2,3,4,5,6";
    public string? CitaFranjasSabado { get; set; }
    public string? CitaFranjasVerano { get; set; }
    public int     CitaMinutos       { get; set; } = 30;
    public bool    CitasWeb          { get; set; } = true;
}

// ── Respuesta estándar API ──────────────────────────────────────
public class ApiResponse<T>
{
    public bool Success { get; set; }
    public T?   Data    { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();
}

// ── Clientes ────────────────────────────────────────────────────
public class ClienteDto
{
    public int Id { get; set; }
    public string Nombre   { get; set; } = string.Empty;
    public string? Apellidos { get; set; }
    public string NombreCompleto => $"{Nombre} {Apellidos}".Trim();
    public string Email    { get; set; } = string.Empty;
    public string? Telefono { get; set; }
    public string? Direccion { get; set; }
    public string? Ciudad { get; set; }
    public string? CodigoPostal { get; set; }
    public string? Nif { get; set; }
    public bool Activo { get; set; }
    public string? Observaciones { get; set; }
    public DateTime FechaCreacion { get; set; }
}

public class CreateClienteDto
{
    public string Nombre    { get; set; } = string.Empty;
    public string? Apellidos { get; set; }
    public string? Email    { get; set; }
    public string? Telefono { get; set; }
    public string? Direccion { get; set; }
    public string? Ciudad { get; set; }
    public string? CodigoPostal { get; set; }
    public string? Nif { get; set; }
    public string? Observaciones { get; set; }
}

public class UpdateClienteDto : CreateClienteDto
{
    public bool Activo { get; set; } = true;
}

// ── Categorías ──────────────────────────────────────────────────
public class CategoriaDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public bool Activo { get; set; }
}

// ── Productos ───────────────────────────────────────────────────
public class ProductoDto
{
    public int Id { get; set; }
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int? CategoriaId { get; set; }
    public string? CategoriaNombre { get; set; }
    public decimal PrecioVenta { get; set; }
    public decimal Costo { get; set; }
    public int Stock { get; set; }
    public int StockMinimo { get; set; }
    public bool StockBajo => Stock <= StockMinimo;
    public string UnidadMedida { get; set; } = "unidad";
    public bool Activo { get; set; }
    public DateTime FechaCreacion { get; set; }
}

public class CreateProductoDto
{
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public int? CategoriaId { get; set; }
    public decimal PrecioVenta { get; set; }
    public decimal Costo { get; set; }
    public int Stock { get; set; }
    public int StockMinimo { get; set; }
    public string UnidadMedida { get; set; } = "unidad";
}

public class UpdateProductoDto : CreateProductoDto
{
    public bool Activo { get; set; } = true;
}

public class AjusteStockDto
{
    public int ProductoId { get; set; }
    public int NuevoStock { get; set; }
    public string? Observaciones { get; set; }
}

// ── Ventas ──────────────────────────────────────────────────────
public class VentaDto
{
    public int Id { get; set; }
    public string NumeroVenta { get; set; } = string.Empty;
    public int ClienteId { get; set; }
    public string? ClienteNombre { get; set; }
    public string? ClienteApellidos { get; set; }
    public string? ClienteNombreCompleto => $"{ClienteNombre} {ClienteApellidos}".Trim();
    public string? ClienteEmail { get; set; }
    public string? ClienteTelefono { get; set; }
    public string? ClienteNif { get; set; }
    public DateTime Fecha { get; set; }
    public decimal BaseImponible  { get; set; }
    public decimal PorcentajeIva  { get; set; }
    public decimal ImporteIva     { get; set; }
    public decimal Descuento      { get; set; }
    public string  TipoDescuento  { get; set; } = "importe";
    public decimal Total          { get; set; }
    public string Estado { get; set; } = string.Empty;
    public string? MetodoPago { get; set; }
    public string? Observaciones { get; set; }
    public bool FacturaEnviada { get; set; }
    public string? NumeroFactura { get; set; }
    public string? TokenPublico { get; set; }
    public List<VentaDetalleDto> Detalles { get; set; } = new();
}

public class VentaDetalleDto
{
    public int Id { get; set; }
    public int? ProductoId { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal Subtotal { get; set; }
}

public class CreateVentaDto
{
    public int ClienteId { get; set; }
    public string MetodoPago { get; set; } = "efectivo";
    public string? Observaciones { get; set; }
    public decimal Descuento { get; set; }
    public string TipoDescuento { get; set; } = "importe";
    public List<CreateVentaDetalleDto> Detalles { get; set; } = new();
}

public class CreateVentaDetalleDto
{
    public int? ProductoId { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; } = 1;
    public decimal PrecioUnitario { get; set; }
    public decimal Subtotal => Math.Round(Cantidad * PrecioUnitario, 2);
}

// ── Reparaciones ────────────────────────────────────────────────
public class ReparacionDto
{
    public int Id { get; set; }
    public string NumeroOrden { get; set; } = string.Empty;
    public int ClienteId { get; set; }
    public string? ClienteNombre { get; set; }
    public string? ClienteApellidos { get; set; }
    public string? ClienteNombreCompleto => $"{ClienteNombre} {ClienteApellidos}".Trim();
    public string? ClienteEmail { get; set; }
    public string? ClienteTelefono { get; set; }
    public string Dispositivo { get; set; } = string.Empty;
    public string? Marca { get; set; }
    public string? Modelo { get; set; }
    public string? Imei { get; set; }
    public string? CodigoDesbloqueo { get; set; }
    public string? PatronDesbloqueo { get; set; }
    public EstadoEntrada EstadoEntrada { get; set; } = new();
    public string DescripcionFalla { get; set; } = string.Empty;
    public string? ObservacionesTecnico { get; set; }
    public string? Solucion { get; set; }
    public string Estado { get; set; } = string.Empty;
    public string Prioridad { get; set; } = string.Empty;
    public decimal? PrecioEstimado { get; set; }
    public decimal? PrecioFinal { get; set; }
    public decimal? BaseImponible { get; set; }
    public decimal PorcentajeIva { get; set; }
    public decimal? ImporteIva { get; set; }
    public decimal? Total { get; set; }
    public string? TecnicoAsignado { get; set; }
    public DateTime FechaRecepcion { get; set; }
    public DateTime? FechaEstimadaEntrega { get; set; }
    public DateTime? FechaEntregaReal { get; set; }
    public bool FacturaEnviada { get; set; }
    public string? TokenPublico { get; set; }
    public List<ReparacionDetalleDto> Detalles { get; set; } = new();
    public List<ReparacionImagenDto>  Imagenes { get; set; } = new();
}

public class ReparacionImagenDto
{
    public int Id { get; set; }
    public int ReparacionId { get; set; }
    public string RutaImagen { get; set; } = string.Empty;
    public string? NombreArchivo { get; set; }
    public DateTime Fecha { get; set; }
    /// <summary>Se ve en la página pública.</summary>
    public bool Publica { get; set; }
    /// <summary>"antes", "despues" o null.</summary>
    public string? Etiqueta { get; set; }
}

public class ReparacionDetalleDto
{
    public int Id { get; set; }
    public int? ProductoId { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    public decimal Subtotal { get; set; }
}

public class CreateReparacionDto
{
    public int ClienteId { get; set; }
    public string Dispositivo { get; set; } = string.Empty;
    public string? Marca { get; set; }
    public string? Modelo { get; set; }
    public string? Imei { get; set; }
    public string? CodigoDesbloqueo { get; set; }
    public string? PatronDesbloqueo { get; set; }
    public EstadoEntrada EstadoEntrada { get; set; } = new();
    public string DescripcionFalla { get; set; } = string.Empty;
    public string Prioridad { get; set; } = "normal";
    public decimal? PrecioEstimado { get; set; }
    public string? TecnicoAsignado { get; set; }
    public DateTime? FechaEstimadaEntrega { get; set; }
}

public class UpdateReparacionDto
{
    public int ClienteId { get; set; }
    public string Dispositivo { get; set; } = string.Empty;
    public string? Marca { get; set; }
    public string? Modelo { get; set; }
    public string? Imei { get; set; }
    public string? CodigoDesbloqueo { get; set; }
    public string? PatronDesbloqueo { get; set; }
    public EstadoEntrada EstadoEntrada { get; set; } = new();
    public string DescripcionFalla { get; set; } = string.Empty;
    public string Prioridad { get; set; } = "normal";
    public decimal? PrecioEstimado { get; set; }
    public string? TecnicoAsignado { get; set; }
    public DateTime? FechaEstimadaEntrega { get; set; }
}

public class UpdateReparacionEstadoDto
{
    public string Estado { get; set; } = string.Empty;
    public string? ObservacionesTecnico { get; set; }
    public string? Solucion { get; set; }
    public decimal? PrecioEstimado { get; set; }
    public decimal? PrecioFinal { get; set; }
    public string? TecnicoAsignado { get; set; }
    public DateTime? FechaEstimadaEntrega { get; set; }
}

public class HistorialEquipoDto
{
    public int      Id              { get; set; }
    public string   NumeroOrden     { get; set; } = string.Empty;
    public string   Estado          { get; set; } = string.Empty;
    public DateTime FechaRecepcion  { get; set; }
    public DateTime? FechaEntregaReal { get; set; }
    public string   DescripcionFalla { get; set; } = string.Empty;
    public string?  Solucion        { get; set; }
    public string?  TecnicoAsignado { get; set; }
    public decimal? Total           { get; set; }
}

public class AddReparacionDetalleDto
{
    public int? ProductoId { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; } = 1;
    public decimal PrecioUnitario { get; set; }
}

// ── Proveedores + Compras ────────────────────────────────────────
public class ProveedorDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Telefono { get; set; }
    public string? Direccion { get; set; }
    public string? Ciudad { get; set; }
    public string? Cif { get; set; }
    public bool Activo { get; set; }
}

public class CreateProveedorDto
{
    public string Nombre { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Telefono { get; set; }
    public string? Direccion { get; set; }
    public string? Ciudad { get; set; }
    public string? Cif { get; set; }
    public string? Observaciones { get; set; }
}

public class CompraDto
{
    public int Id { get; set; }
    public string NumeroCompra { get; set; } = string.Empty;
    public int ProveedorId { get; set; }
    public string? ProveedorNombre { get; set; }
    public string? ProveedorTelefono { get; set; }
    public string? ProveedorEmail { get; set; }
    public DateTime Fecha { get; set; }
    public decimal Total { get; set; }
    public string Estado { get; set; } = string.Empty;
    public string? Observaciones { get; set; }
    public string? TokenPublico { get; set; }
    public List<CompraDetalleDto> Detalles { get; set; } = new();
}

public class CompraDetalleDto
{
    public int Id { get; set; }
    public int ProductoId { get; set; }
    public string? ProductoNombre { get; set; }
    public int Cantidad { get; set; }
    public decimal CostoUnitario { get; set; }
    public decimal Subtotal { get; set; }
}

public class CreateCompraDto
{
    public int ProveedorId { get; set; }
    public string? Observaciones { get; set; }
    public List<CreateCompraDetalleDto> Detalles { get; set; } = new();
}

public class CreateCompraDetalleDto
{
    public int ProductoId { get; set; }
    public string? ProductoNombre { get; set; }
    public int Cantidad { get; set; } = 1;
    public decimal CostoUnitario { get; set; }
    public decimal Subtotal => Math.Round(Cantidad * CostoUnitario, 2);
}

// ── Facturas ────────────────────────────────────────────────────
public class FacturaDto
{
    public int Id { get; set; }
    public string NumeroFactura { get; set; } = string.Empty;
    public int? VentaId { get; set; }
    public int? ReparacionId { get; set; }
    public int ClienteId { get; set; }
    public string? ClienteNombre { get; set; }
    public string? ClienteApellidos { get; set; }
    public string? ClienteNombreCompleto => $"{ClienteNombre} {ClienteApellidos}".Trim();
    public string? ClienteEmail { get; set; }
    public string? ClienteNif { get; set; }
    public DateTime FechaEmision { get; set; }
    public decimal BaseImponible { get; set; }
    public decimal PorcentajeIva { get; set; }
    public decimal ImporteIva { get; set; }
    public decimal Total { get; set; }
    public string? PdfPath { get; set; }
    public bool Anulada { get; set; }
    public string? MotivoAnulacion { get; set; }
    public string? Observaciones { get; set; }
    public DateTime FechaCreacion { get; set; }
    public string? TokenPublico { get; set; }
    public string? VerifactuEstado { get; set; }
    public string? VerifactuError { get; set; }
}

public class CreateFacturaDto
{
    /// <summary>0 = cliente nuevo, se da de alta con los datos escritos.</summary>
    public int ClienteId { get; set; }
    public DateTime FechaEmision { get; set; } = DateTime.Today;
    public List<CreateFacturaLineaDto> Lineas { get; set; } = new();
    public string? ClienteNombre { get; set; }
    public string? ClienteApellidos { get; set; }
    public string? ClienteNif { get; set; }
    public string? ClienteDireccion { get; set; }
    public string? ClienteEmail { get; set; }
    public string? ClienteTelefono { get; set; }
    public decimal? PorcentajeIva { get; set; }
    public string? Observaciones { get; set; }
}

public class CreateFacturaLineaDto
{
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; } = 1;
    public decimal PrecioUnitario { get; set; }
    public decimal Subtotal => Cantidad * PrecioUnitario;
}

public class CrearFacturaResponse
{
    public int Id { get; set; }
    public string NumeroFactura { get; set; } = string.Empty;
}

// ── Inventario ──────────────────────────────────────────────────
public class InventarioMovimientoDto
{
    public int Id { get; set; }
    public int ProductoId { get; set; }
    public string? ProductoCodigo { get; set; }
    public string? ProductoNombre { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public int Cantidad { get; set; }
    public int StockAnterior { get; set; }
    public int StockPosterior { get; set; }
    public string? ReferenciaTipo { get; set; }
    public int? ReferenciaId { get; set; }
    public string? Observaciones { get; set; }
    public string? Usuario { get; set; }
    public DateTime Fecha { get; set; }
}

public class ProductoStockBajoDto
{
    public int Id { get; set; }
    public string? Codigo { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int Stock { get; set; }
    public int StockMinimo { get; set; }
    public int UnidadesFaltantes { get; set; }
    public string? Categoria { get; set; }
}

// ── Dashboard ───────────────────────────────────────────────────
public class DashboardDto
{
    public ResumenVentasDto VentasHoy   { get; set; } = new();
    public ResumenVentasDto VentasMes   { get; set; } = new();
    public ResumenVentasDto VentasAnio  { get; set; } = new();
    public int ReparacionesAbiertas       { get; set; }
    public int ReparacionesEntregadasHoy  { get; set; }
    public int ProductosStockBajo         { get; set; }
    public List<VentaResumenDto>        UltimasVentas       { get; set; } = new();
    public List<ReparacionResumenDto>   UltimasReparaciones { get; set; } = new();
    public List<ProductoStockBajoDto>   AlertasStock        { get; set; } = new();
    public List<DiaVentasDto>           VentasUltimos7Dias  { get; set; } = new();
    public List<EstadoReparacionDto>    ReparacionesPorEstado { get; set; } = new();
}

public class DiaVentasDto
{
    public string  Fecha    { get; set; } = string.Empty;
    public decimal Total    { get; set; }
    public int     Cantidad { get; set; }
}

public class EstadoReparacionDto
{
    public string Estado    { get; set; } = string.Empty;
    public int    Cantidad  { get; set; }
}

public class ResumenVentasDto
{
    public int TotalVentas   { get; set; }
    public decimal ImporteTotal { get; set; }
    public decimal IvaTotal  { get; set; }
    public decimal TicketMedio { get; set; }
}

public class VentaResumenDto
{
    public int Id { get; set; }
    public string NumeroVenta { get; set; } = string.Empty;
    public string? ClienteNombre { get; set; }
    public DateTime Fecha { get; set; }
    public decimal Total { get; set; }
    public string Estado { get; set; } = string.Empty;
    public string? MetodoPago { get; set; }
}

// ── Descuento en VentaDto ────────────────────────────────────────
// (añadido a la clase VentaDto existente via partial — ver abajo)

public class VentaConDescuentoExt
{
    public decimal Descuento     { get; set; }
    public string  TipoDescuento { get; set; } = "importe";
}

public class ReparacionResumenDto
{
    public int Id { get; set; }
    public string NumeroOrden { get; set; } = string.Empty;
    public string? ClienteNombre { get; set; }
    public string Dispositivo { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public string Prioridad { get; set; } = string.Empty;
    public DateTime FechaRecepcion { get; set; }
}

// ════════════════════════════════════════════════════════════════
// GARANTÍAS
// ════════════════════════════════════════════════════════════════
public class GarantiaDto
{
    public int      Id                    { get; set; }
    public string?  NumeroGarantia        { get; set; }
    public string   Tipo                  { get; set; } = "";
    public int      ReferenciaId          { get; set; }
    public int      ClienteId             { get; set; }
    public string?  ClienteNombreCompleto { get; set; }
    public string?  ClienteTelefono       { get; set; }
    public string   ProductoDescripcion   { get; set; } = "";
    public DateTime FechaInicio           { get; set; }
    public DateTime FechaFin              { get; set; }
    public int      Meses                 { get; set; }
    public string   Estado                { get; set; } = "";
    public string?  Observaciones         { get; set; }
    public DateTime FechaCreacion         { get; set; }
    public bool     Vencida               => DateTime.UtcNow > FechaFin;
    public int      DiasRestantes         => (int)(FechaFin - DateTime.UtcNow).TotalDays;
}

public class CreateGarantiaDto
{
    public string   Tipo                { get; set; } = "venta";
    public int      ReferenciaId        { get; set; }
    public int      ClienteId           { get; set; }
    public string   ProductoDescripcion { get; set; } = "";
    public DateTime FechaInicio         { get; set; } = DateTime.Today;
    public int      Meses               { get; set; } = 12;
    public string?  Observaciones       { get; set; }
}

// ════════════════════════════════════════════════════════════════
// CITAS
// ════════════════════════════════════════════════════════════════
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
    public string   Estado                { get; set; } = "pendiente";
    public DateTime FechaCreacion         { get; set; }
    /// <summary>"tienda" o "web".</summary>
    public string   Origen                { get; set; } = "tienda";
}

public class CreateCitaDto
{
    public int      ClienteId     { get; set; }
    public DateTime FechaHora     { get; set; } = DateTime.Today.AddHours(10);
    public string   Servicio      { get; set; } = "diagnostico";
    public string?  Notas         { get; set; }
    public string?  NotasInternas { get; set; }
}

// ════════════════════════════════════════════════════════════════
// CAJA / TPV
// ════════════════════════════════════════════════════════════════
public class CajaSesionDto
{
    public int       Id               { get; set; }
    public string?   NumeroSesion     { get; set; }
    public DateTime  FechaApertura    { get; set; }
    public DateTime? FechaCierre      { get; set; }
    public decimal   EfectivoApertura { get; set; }
    public decimal?  EfectivoCierre   { get; set; }
    public decimal   TotalEfectivo    { get; set; }
    public decimal   TotalTarjeta     { get; set; }
    public decimal   TotalOtros       { get; set; }
    public decimal?  Diferencia       { get; set; }
    public string    Estado           { get; set; } = "";
    public string?   UsuarioApertura  { get; set; }
    public string?   UsuarioCierre    { get; set; }
    public string?   Observaciones    { get; set; }
    public DateTime  FechaCreacion    { get; set; }
    public List<CajaMovimientoDto> Movimientos { get; set; } = new();
    public decimal TotalVentas => TotalEfectivo + TotalTarjeta + TotalOtros;
}

public class CajaMovimientoDto
{
    public int      Id             { get; set; }
    public int      SesionId       { get; set; }
    public string   Tipo           { get; set; } = "";
    public string   Concepto       { get; set; } = "";
    public decimal  Importe        { get; set; }
    public string?  MetodoPago     { get; set; }
    public string?  ReferenciaTipo { get; set; }
    public int?     ReferenciaId   { get; set; }
    public string?  Usuario        { get; set; }
    public DateTime Fecha          { get; set; }
}

// ════════════════════════════════════════════════════════════════
// WHATSAPP
// ════════════════════════════════════════════════════════════════
public class EnviarWhatsAppDto
{
    public int    ClienteId { get; set; }
    public string Mensaje   { get; set; } = string.Empty;
}

public class EnviarWhatsAppMasivoDto
{
    public List<int> ClienteIds { get; set; } = new();
    public string    Mensaje    { get; set; } = string.Empty;
}

public class WhatsAppResultadoDto
{
    public int    ClienteId     { get; set; }
    public string ClienteNombre { get; set; } = string.Empty;
    public string Telefono      { get; set; } = string.Empty;
    public bool   Ok            { get; set; }
    public string Mensaje       { get; set; } = string.Empty;
}

public class WhatsAppLogDto
{
    public int      Id             { get; set; }
    public string   Destinatario   { get; set; } = string.Empty;
    public int?     ClienteId      { get; set; }
    public string   MensajeResumen { get; set; } = string.Empty;
    public string   Estado         { get; set; } = string.Empty;
    public DateTime FechaCreacion  { get; set; }
}

// ════════════════════════════════════════════════════════════════
// MULTI-TENANT — EMPRESAS
// ════════════════════════════════════════════════════════════════
public class EmpresaTenantDto
{
    public int      Id            { get; set; }
    public string   Nombre        { get; set; } = "";
    public string   SchemaName    { get; set; } = "";
    public string?  EmailContacto { get; set; }
    public bool     Activa        { get; set; }
    public DateTime FechaCreacion { get; set; }
    public int      NumUsuarios   { get; set; }
    public string   Tipo          { get; set; } = "taller";
}

public class CreateEmpresaTenantDto
{
    /// <summary>"taller" o "cafeteria".</summary>
    public string  Tipo          { get; set; } = "taller";
    public string? Pais          { get; set; } = "ES";
    public string  Idioma        { get; set; } = "es";
    public string  Nombre        { get; set; } = "";
    public string  AdminUsername { get; set; } = "";
    public string  AdminPassword { get; set; } = "";
    public string? AdminEmail    { get; set; }
    public string? EmailContacto { get; set; }
}

public class UpdateEmpresaTenantDto
{
    public string  Nombre        { get; set; } = "";
    public string? EmailContacto { get; set; }
}

public class UsuarioEmpresaDto
{
    public int      Id            { get; set; }
    public string   Username      { get; set; } = "";
    public string   Nombre        { get; set; } = "";
    public string?  Email         { get; set; }
    public string   Rol           { get; set; } = "";
    public bool     Activo        { get; set; }
    public DateTime FechaCreacion { get; set; }
}

// ── VeriFactu ───────────────────────────────────────────────────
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

// ── Estado del equipo a la entrada (reparaciones) ───────────────
public class EstadoEntrada
{
    /// <summary>prueba → "ok" / "ko" / "nc"; "mojado" → "si" / "no" / "nc".</summary>
    public Dictionary<string, string> Checklist { get; set; } = new();
    public List<string> Danos { get; set; } = new();
    public string? DanosNota { get; set; }
    public List<string> Accesorios { get; set; } = new();
    public string? AccesoriosNota { get; set; }

    public static readonly (string Clave, string Texto, string Icono)[] Pruebas =
    [
        ("pantalla", "Pantalla", "fa-mobile-alt"), ("tactil", "Táctil", "fa-hand-pointer"),
        ("camaras", "Cámaras", "fa-camera"), ("altavoz", "Altavoz", "fa-volume-up"),
        ("microfono", "Micrófono", "fa-microphone"), ("carga", "Carga", "fa-charging-station"),
        ("botones", "Botones", "fa-circle"), ("biometria", "Face ID / huella", "fa-fingerprint"),
        ("conectividad", "WiFi / datos", "fa-wifi"),
    ];

    public static readonly (string Clave, string Texto)[] TiposDano =
        [("golpes", "Golpes"), ("aranazos", "Arañazos"), ("cristal_roto", "Cristal roto"), ("chasis_doblado", "Chasis doblado")];

    public static readonly (string Clave, string Texto)[] TiposAccesorio =
        [("funda", "Funda"), ("cargador", "Cargador"), ("sim", "Tarjeta SIM"), ("sd", "Tarjeta SD"), ("caja", "Caja")];

    public const string ClaveMojado = "mojado";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool EstaVacio =>
        Checklist.Count == 0 && Danos.Count == 0 && Accesorios.Count == 0
        && string.IsNullOrWhiteSpace(DanosNota) && string.IsNullOrWhiteSpace(AccesoriosNota);

    public EstadoEntrada Copia() => new()
    {
        Checklist = new(Checklist), Danos = new(Danos), DanosNota = DanosNota,
        Accesorios = new(Accesorios), AccesoriosNota = AccesoriosNota,
    };
}

// ════════════════════════════════════════════════════════════════
// PÁGINA PÚBLICA
// ════════════════════════════════════════════════════════════════
public class InicioWebDto
{
    public EmpresaWebDto       Empresa      { get; set; } = new();
    public EstadisticasWebDto  Estadisticas { get; set; } = new();
    public List<TecnicoWebDto> Equipo       { get; set; } = new();
    public List<TrabajoWebDto> Trabajos     { get; set; } = new();
    public AgendaPublicaDto    Agenda       { get; set; } = new();
    public AparienciaWebDto    Apariencia   { get; set; } = new();
}

public class EmpresaWebDto
{
    public string  Nombre       { get; set; } = "";
    public string  Telefono     { get; set; } = "";
    public string  Email        { get; set; } = "";
    public string  Direccion    { get; set; } = "";
    public string  Ciudad       { get; set; } = "";
    public string  CodigoPostal { get; set; } = "";
    public string  Web          { get; set; } = "";
    public string  Horario      { get; set; } = "";
    public string? LogoUrl      { get; set; }
    public string  Idioma       { get; set; } = "es";
    public List<string> Portada { get; set; } = new();
}

public class EstadisticasWebDto
{
    public int      EnCurso       { get; set; }
    public int      TerminadasMes { get; set; }
    public int      Total         { get; set; }
    public decimal? DiasMedios    { get; set; }
    public DateTime Actualizado   { get; set; }
}

public class TecnicoWebDto
{
    public string  Nombre       { get; set; } = "";
    public string? Especialidad { get; set; }
    public int     Reparaciones { get; set; }
}

public class TrabajoWebDto
{
    public string   Dispositivo { get; set; } = "";
    public string?  Tipo        { get; set; }
    public DateTime Fecha       { get; set; }
    public List<FotoWebDto> Fotos { get; set; } = new();
    public FotoWebDto? Antes   => Fotos.FirstOrDefault(f => f.Etiqueta == "antes");
    public FotoWebDto? Despues => Fotos.FirstOrDefault(f => f.Etiqueta == "despues");
}

public class FotoWebDto
{
    public string  Url      { get; set; } = "";
    public string? Etiqueta { get; set; }
}

public class AgendaPublicaDto
{
    public bool      Activa    { get; set; }
    public List<int> Dias      { get; set; } = new();
    public int       DiasVista { get; set; } = 30;
    public List<string> Franjas       { get; set; } = new();
    public List<string> FranjasSabado { get; set; } = new();
    public List<string> FranjasVerano { get; set; } = new();
    public bool         EsVerano      { get; set; }
}

public class CitaWebDto
{
    public string   Nombre   { get; set; } = "";
    public string   Telefono { get; set; } = "";
    public string?  Email    { get; set; }
    public string   Servicio { get; set; } = "diagnostico";
    public DateTime Fecha    { get; set; }
    public string   Hora     { get; set; } = "";
    public string?  Notas    { get; set; }
    public string?  Web      { get; set; }
    public bool     Acepta   { get; set; }
}

public class MensajeWebDto
{
    public string  Nombre   { get; set; } = "";
    public string? Telefono { get; set; }
    public string? Email    { get; set; }
    public string  Asunto   { get; set; } = "consulta";
    public string  Mensaje  { get; set; } = "";
    public string? Web      { get; set; }
    public bool    Acepta   { get; set; }
}

public class MensajeWebAdminDto
{
    public int      Id       { get; set; }
    public string   Nombre   { get; set; } = "";
    public string?  Telefono { get; set; }
    public string?  Email    { get; set; }
    public string   Asunto   { get; set; } = "";
    public string   Mensaje  { get; set; } = "";
    public bool     Leido    { get; set; }
    public DateTime Fecha    { get; set; }
}

public class AvisosWebDto
{
    public int Mensajes { get; set; }
    public int Citas    { get; set; }
    public int Total    => Mensajes + Citas;
}

public class MarcaModeloUsadoDto
{
    public string  Marca  { get; set; } = "";
    public string? Modelo { get; set; }
    public int     Veces  { get; set; }
}

/// <summary>Aspecto de la página pública (Empresa → Personalizar página web).</summary>
public class AparienciaWebDto
{
    public string Etiqueta      { get; set; } = "";
    public string Titulo        { get; set; } = "";
    public string Subtitulo     { get; set; } = "";
    public string Aviso         { get; set; } = "";
    /// <summary>info | aviso | oferta</summary>
    public string AvisoTipo     { get; set; } = "info";
    public string Color1        { get; set; } = "";
    public string Color2        { get; set; } = "";
    /// <summary>auto | si | no</summary>
    public string Navidad       { get; set; } = "auto";
    public string NavidadTexto  { get; set; } = "";
    public bool   FotosTaller   { get; set; } = true;
    public bool   VerTrabajos   { get; set; } = true;
    public bool   VerEquipo     { get; set; } = true;
    public string OfertasTitulo { get; set; } = "";
    public List<OfertaWebDto> Ofertas { get; set; } = new();

    // ── Contenido que antes venía fijo en la página (listas vacías = lo de siempre) ──
    public List<ServicioWebItemDto> Servicios     { get; set; } = new();
    public string                   AccesoriosTexto { get; set; } = "";
    public List<FotoTextoWebDto>    Accesorios    { get; set; } = new();
    /// <summary>Tarjetas de la pestaña "SIM y fibra".</summary>
    public List<ExtraWebDto>        Extras        { get; set; } = new();
    /// <summary>Opciones del paso 1 de "Pide tu cita".</summary>
    public List<ServicioCitaWebDto> ServiciosCita { get; set; } = new();
    public string PieTexto  { get; set; } = "";
    public bool   VerTienda { get; set; } = true;
    public bool   VerSim    { get; set; } = true;
    public bool   VerMapa   { get; set; } = true;

    // ── Secciones nuevas (vacías = no se ven) ──
    public RedesWebDto           Redes       { get; set; } = new();
    public List<PrecioWebDto>    Precios     { get; set; } = new();
    public string                PreciosNota { get; set; } = "";
    public List<OpinionWebDto>   Opiniones   { get; set; } = new();
    public List<PreguntaWebDto>  Preguntas   { get; set; } = new();
    public List<MarcaWebDto>     Marcas      { get; set; } = new();
    public PopupWebDto           Popup       { get; set; } = new();

    // ── Google y redes al compartir el enlace ──
    public string SeoTitulo      { get; set; } = "";
    public string SeoDescripcion { get; set; } = "";
    public string SeoImagen      { get; set; } = "";

    /// <summary>Orden de las secciones (ids de AparienciaWeb.Secciones (API)); vacío = el de siempre.</summary>
    public List<string> Orden { get; set; } = new();
}

public class OfertaWebDto
{
    public string    Id          { get; set; } = "";
    public string    Titulo      { get; set; } = "";
    public string    Texto       { get; set; } = "";
    public string    Precio      { get; set; } = "";
    public string    PrecioAntes { get; set; } = "";
    public string    Imagen      { get; set; } = "";
    /// <summary>info | cita | whatsapp | enlace | ninguno</summary>
    public string    Boton       { get; set; } = "info";
    public string    Enlace      { get; set; } = "";
    public DateTime? Desde       { get; set; }
    public DateTime? Hasta       { get; set; }
    public bool      Activa      { get; set; } = true;
}

public class ServicioWebItemDto
{
    public string Titulo { get; set; } = "";
    public string Texto  { get; set; } = "";
    /// <summary>Icono de Font Awesome, p. ej. "fas fa-mobile-alt".</summary>
    public string Icono  { get; set; } = "fas fa-tools";
    /// <summary>Precio orientativo: "desde 29 €".</summary>
    public string Precio { get; set; } = "";
    /// <summary>Servicio que se marca al pulsar "Pedir cita".</summary>
    public string Cita   { get; set; } = "diagnostico";
}

public class FotoTextoWebDto
{
    /// <summary>/api/web/imagen/N o una imagen de la propia web (img/web/...).</summary>
    public string Imagen { get; set; } = "";
    public string Texto  { get; set; } = "";
}

public class ExtraWebDto
{
    public string Titulo { get; set; } = "";
    public string Texto  { get; set; } = "";
    public string Imagen { get; set; } = "";
    public string Icono  { get; set; } = "fas fa-star";
    /// <summary>Puntos destacados, uno por línea.</summary>
    public string Puntos { get; set; } = "";
}

public class ServicioCitaWebDto
{
    /// <summary>Lo que se guarda en la cita. Los de siempre usan su clave ("pantalla"…); los nuevos, su texto.</summary>
    public string Valor { get; set; } = "";
    public string Emoji { get; set; } = "";
    public string Texto { get; set; } = "";
}

public class RedesWebDto
{
    public string Instagram { get; set; } = "";
    public string Facebook  { get; set; } = "";
    public string TikTok    { get; set; } = "";
    public string YouTube   { get; set; } = "";
    /// <summary>Ficha de Google (para dejar una reseña).</summary>
    public string Google    { get; set; } = "";
}

public class PrecioWebDto
{
    public string Marca      { get; set; } = "";
    public string Modelo     { get; set; } = "";
    public string Reparacion { get; set; } = "";
    public string Precio     { get; set; } = "";
}

public class OpinionWebDto
{
    public string Nombre    { get; set; } = "";
    public string Texto     { get; set; } = "";
    public int    Estrellas { get; set; } = 5;
}

public class PreguntaWebDto
{
    public string Pregunta  { get; set; } = "";
    public string Respuesta { get; set; } = "";
}

public class MarcaWebDto
{
    public string Nombre { get; set; } = "";
    public string Imagen { get; set; } = "";
}

/// <summary>Ventana que sale una vez al entrar en la página.</summary>
public class PopupWebDto
{
    public bool      Activo { get; set; }
    public string    Titulo { get; set; } = "";
    public string    Texto  { get; set; } = "";
    public string    Imagen { get; set; } = "";
    /// <summary>info | cita | whatsapp | enlace | ninguno</summary>
    public string    Boton  { get; set; } = "cita";
    public string    Enlace { get; set; } = "";
    public DateTime? Desde  { get; set; }
    public DateTime? Hasta  { get; set; }
}

public class SeoWebDto
{
    public string Titulo      { get; set; } = "";
    public string Descripcion { get; set; } = "";
    /// <summary>Ruta de la foto en la API (/api/web/imagen/N o /logos/...); vacío = sin foto.</summary>
    public string Imagen      { get; set; } = "";
}
