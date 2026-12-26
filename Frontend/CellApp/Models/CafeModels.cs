namespace CellApp.Models;

// ── Carta ─────────────────────────────────────────────────────────

public class CafeCategoriaDto
{
    public int     Id     { get; set; }
    public string  Nombre { get; set; } = "";
    /// <summary>Nombre en árabe (Marruecos: la carta en francés y árabe).</summary>
    public string? NombreAr { get; set; }
    public string? Color  { get; set; }
    public int     Orden  { get; set; }
    public bool    Activo { get; set; } = true;
    public string? Icono    { get; set; }
    public int?    ImagenId { get; set; }
    /// <summary>Dirección de la foto (la rellena la API).</summary>
    public string? Imagen   { get; set; }
}

public class CafeProductoDto
{
    public int     Id          { get; set; }
    public string  Nombre      { get; set; } = "";
    /// <summary>Nombre en árabe: el TPV lo enseña a quien lo use en árabe y la carta del QR, debajo.</summary>
    public string? NombreAr    { get; set; }
    public int?    CategoriaId { get; set; }
    /// <summary>Precio de la carta, con IVA incluido.</summary>
    public decimal Precio      { get; set; }
    public int     Orden       { get; set; }
    public bool    Activo      { get; set; } = true;
    /// <summary>Emoji que se ve en el botón si no tiene foto.</summary>
    public string? Icono       { get; set; }
    public int?    ImagenId    { get; set; }
    /// <summary>Dirección de la foto, relativa a la API (sin foto: null).</summary>
    public string? Imagen      { get; set; }
    /// <summary>Al pedirlo sale una comanda en la pantalla de cocina.</summary>
    public bool    ACocina     { get; set; }
    /// <summary>Suma un sello en la tarjeta de fidelidad.</summary>
    public bool    Sella       { get; set; }
    /// <summary>Grupos de opciones que se preguntan al pedirlo (leche, tamaño…).</summary>
    public List<int> Grupos    { get; set; } = new();
    /// <summary>Coste de los ingredientes según su receta (null: sin receta).</summary>
    public decimal? Coste      { get; set; }
}

/// <summary>Lista de precios (terraza, happy hour…). Lo que no tenga precio propio se cobra al de la carta.</summary>
public class CafeTarifaDto
{
    public int     Id     { get; set; }
    public string  Nombre { get; set; } = "";
    public string? Color  { get; set; }
    public int     Orden  { get; set; }
    public bool    Activo { get; set; } = true;
    /// <summary>Precio propio de cada producto (id → precio con IVA).</summary>
    public Dictionary<int, decimal> Precios { get; set; } = new();
    /// <summary>Horario en que se aplica sola («HH:mm»; null: solo a mano).</summary>
    public string? HoraDesde { get; set; }
    public string? HoraHasta { get; set; }
    /// <summary>Días de la semana del horario: bit 0 = lunes … bit 6 = domingo.</summary>
    public int     Dias      { get; set; } = 127;
}

public class CafeTarifaPrecioDto
{
    public int      ProductoId { get; set; }
    /// <summary>null: se cobra al precio de la carta.</summary>
    public decimal? Precio     { get; set; }
}

/// <summary>Subir o bajar a la vez los precios de la carta (sin tarifa) o de una tarifa.</summary>
public class CafeAjustePreciosDto
{
    public int?    TarifaId   { get; set; }
    /// <summary>+10 = un 10 % más caro; -5 = un 5 % más barato.</summary>
    public decimal Porcentaje { get; set; }
    /// <summary>Redondeo del precio resultante: 0.01, 0.05, 0.10, 0.50 o 1.</summary>
    public decimal Redondeo   { get; set; } = 0.05m;
    /// <summary>Solo para tarifas: calcula desde el precio de la carta (true) o desde el de la tarifa.</summary>
    public bool    DesdeCarta { get; set; }
    public int?    CategoriaId { get; set; }
}

public class CafeMonedaDto
{
    public string    Codigo   { get; set; } = "";
    public string    Simbolo  { get; set; } = "";
    public string    Nombre   { get; set; } = "";
}

public class CafeAjustesDto
{
    public string  Moneda { get; set; } = "EUR";
    public decimal Iva    { get; set; }
    public bool    Propinas     { get; set; }
    public int     SellosRegalo { get; set; }
    /// <summary>Formas de pago. Al guardar, null = no cambiarlas (igual que la zona y el identificador fiscal).</summary>
    public List<string>? Metodos { get; set; }
    /// <summary>Zona horaria IANA («Africa/Casablanca»); vacía: la del servidor.</summary>
    public string? ZonaHoraria  { get; set; }
    /// <summary>ICE en Marruecos, NIF en España: sale en el ticket.</summary>
    public string? IdFiscal     { get; set; }
    public string  EtiquetaFiscal { get; set; } = "NIF";
    /// <summary>Marruecos: identifiant fiscal, registre de commerce y patente (salen en el ticket). null = no cambiarlos.</summary>
    public string? IdentificadorIf { get; set; }
    public string? RegistroComercio { get; set; }
    public string? Patente { get; set; }
    public List<CafeZonaDto>   Zonas   { get; set; } = new();
    public List<CafeMonedaDto> Monedas { get; set; } = new();
}

public class CafeZonaDto
{
    public string Id     { get; set; } = "";
    public string Nombre { get; set; } = "";
}

public class CafeImportarDto
{
    public string Csv          { get; set; } = "";
    /// <summary>true: solo dice lo que haría, sin guardar nada.</summary>
    public bool   Previsualizar { get; set; }
}

public class CafeImportarResultadoDto
{
    public int          Nuevos           { get; set; }
    public int          Actualizados     { get; set; }
    public int          CategoriasNuevas { get; set; }
    public int          TarifasNuevas    { get; set; }
    public List<string> Errores          { get; set; } = new();
    public bool         Guardado         { get; set; }
}

public class CafeCartaDto
{
    public List<CafeCategoriaDto> Categorias { get; set; } = new();
    public List<CafeProductoDto>  Productos  { get; set; } = new();
    public List<CafeTarifaDto>    Tarifas    { get; set; } = new();
    public decimal                Iva        { get; set; }
    public string                 Moneda     { get; set; } = "EUR";
    public string                 Simbolo    { get; set; } = "€";
    /// <summary>Billetes para el cobro rápido en efectivo.</summary>
    public List<decimal>          Billetes   { get; set; } = new();
    public List<CafeOpcionGrupoDto> Grupos   { get; set; } = new();
    /// <summary>Tarifa que toca ahora por su horario (happy hour), o null.</summary>
    public int?                   TarifaAuto { get; set; }
    /// <summary>Preguntar propina al cobrar.</summary>
    public bool                   Propinas   { get; set; }
    /// <summary>Sellos para un regalo en la tarjeta de fidelidad (0: sin tarjeta).</summary>
    public int                    SellosRegalo { get; set; }
    /// <summary>Ingredientes por debajo del mínimo (solo para el encargado).</summary>
    public int                    AvisosStock { get; set; }
    /// <summary>Formas de pago de la empresa (en Marruecos: efectivo y tarjeta).</summary>
    public List<string>           Metodos     { get; set; } = new();
}

// ── Venta de mostrador ────────────────────────────────────────────

public class CafeLineaDto
{
    public int       ProductoId { get; set; }
    public int       Cantidad   { get; set; } = 1;
    /// <summary>Opciones elegidas (ids de <see cref="CafeOpcionDto"/>).</summary>
    public List<int> Opciones   { get; set; } = new();
    /// <summary>Nota para la cocina («sin tomate»).</summary>
    public string?   Nota       { get; set; }
}

public class CafeCobroDto
{
    public List<CafeLineaDto> Lineas     { get; set; } = new();
    /// <summary>efectivo, tarjeta o bizum.</summary>
    public string             MetodoPago { get; set; } = "efectivo";
    /// <summary>Dinero que entrega el cliente (solo en efectivo), para calcular el cambio.</summary>
    public decimal?           Entregado  { get; set; }
    /// <summary>Tarifa con la que se cobra (null: precios de la carta).</summary>
    public int?               TarifaId   { get; set; }
    /// <summary>Propina aparte (no lleva IVA ni sale en la factura).</summary>
    public decimal            Propina    { get; set; }
    /// <summary>Cliente de la tarjeta de fidelidad.</summary>
    public int?               ClienteId  { get; set; }
    /// <summary>Productos que se regalan con los sellos (una unidad por cada id).</summary>
    public List<int>          Regalos    { get; set; } = new();
    /// <summary>Al cobrar una cuenta: las líneas que se pagan (null: todas).</summary>
    public List<int>?         LineaIds   { get; set; }
    /// <summary>Venta de barra para llevar (À emporter).</summary>
    public bool               ParaLlevar { get; set; }
    /// <summary>Nº de autorización del datáfono o referencia de la transferencia.</summary>
    public string?            Referencia { get; set; }
}

public class CafeCobroResultadoDto
{
    public int     Id           { get; set; }
    public string  NumeroVenta  { get; set; } = "";
    public decimal Total        { get; set; }
    public decimal Cambio       { get; set; }
    public string  TokenPublico { get; set; } = "";
    public decimal Propina      { get; set; }
    /// <summary>Sellos del cliente después de la venta (null: sin tarjeta).</summary>
    public int?    Sellos       { get; set; }
    /// <summary>Al cobrar una cuenta: true si ya no le queda nada por pagar.</summary>
    public bool    CuentaCerrada { get; set; }
}

public class CafeVentaResumenDto
{
    public int      Id          { get; set; }
    public string   NumeroVenta { get; set; } = "";
    public DateTime Fecha       { get; set; }
    public decimal  Total       { get; set; }
    public string?  MetodoPago  { get; set; }
    public string?  Usuario     { get; set; }
    public string   Estado      { get; set; } = "";
    /// <summary>Resumen de lo vendido: «2× Café con leche, 1× Tostada».</summary>
    public string   Lineas      { get; set; } = "";
    public string?  TokenPublico { get; set; }
    /// <summary>barra, llevar o mesa.</summary>
    public string?  Consumo     { get; set; }
    public string?  ReferenciaPago { get; set; }
}

// ── Fichajes ──────────────────────────────────────────────────────

public class FichajeDto
{
    public int       Id            { get; set; }
    public string    Usuario       { get; set; } = "";
    public string    Nombre        { get; set; } = "";
    public DateTime  Entrada       { get; set; }
    public DateTime? Salida        { get; set; }
    public string?   Nota          { get; set; }
    public string?   ModificadoPor { get; set; }
    /// <summary>Minutos trabajados (hasta ahora si sigue dentro).</summary>
    public int       Minutos       { get; set; }
}

public class FichajeEstadoDto
{
    public bool          Dentro  { get; set; }
    public FichajeDto?   Abierto { get; set; }
    /// <summary>Minutos trabajados hoy, contando el fichaje abierto.</summary>
    public int           MinutosHoy { get; set; }
}

public class FichajeEditDto
{
    public DateTime  Entrada { get; set; }
    public DateTime? Salida  { get; set; }
    public string?   Nota    { get; set; }
}

// ── Informe ───────────────────────────────────────────────────────

public class CafeInformeFilaDto
{
    public string  Clave    { get; set; } = "";
    public int     Num      { get; set; }
    public decimal Cantidad { get; set; }
    public decimal Total    { get; set; }
}

public class CafeInformeDto
{
    public DateTime Desde       { get; set; }
    public DateTime Hasta       { get; set; }
    public int      NumVentas   { get; set; }
    public decimal  Total       { get; set; }
    public decimal  Base        { get; set; }
    public decimal  Iva         { get; set; }
    public decimal  TicketMedio { get; set; }
    public int      Anuladas    { get; set; }
    public string   Simbolo     { get; set; } = "€";
    public List<CafeInformeFilaDto> PorTarifa   { get; set; } = new();
    /// <summary>Barra, para llevar o mesa.</summary>
    public List<CafeInformeFilaDto> PorConsumo  { get; set; } = new();
    public decimal  Propinas    { get; set; }
    public List<CafeInformeFilaDto> PropinasPorMetodo { get; set; } = new();
    /// <summary>Reparto de las propinas según las horas fichadas.</summary>
    public List<CafeRepartoDto>     Reparto    { get; set; } = new();
    /// <summary>Coste de los ingredientes de lo vendido (solo productos con receta).</summary>
    public decimal  CosteIngredientes { get; set; }
    public List<CafeInformeFilaDto> PorMetodo   { get; set; } = new();
    public List<CafeInformeFilaDto> PorProducto { get; set; } = new();
    public List<CafeInformeFilaDto> PorEmpleado { get; set; } = new();
    public List<CafeInformeFilaDto> PorHora     { get; set; } = new();
    public List<CafeInformeFilaDto> PorDia      { get; set; } = new();
}

public class CafeRepartoDto
{
    public string  Usuario { get; set; } = "";
    public string  Nombre  { get; set; } = "";
    public decimal Horas   { get; set; }
    public decimal Importe { get; set; }
}

// ── Opciones de los productos ─────────────────────────────────────

public class CafeOpcionDto
{
    public int     Id      { get; set; }
    public int     GrupoId { get; set; }
    public string  Nombre  { get; set; } = "";
    /// <summary>Suplemento con IVA (0: sin coste).</summary>
    public decimal Precio  { get; set; }
    public int     Orden   { get; set; }
    public bool    Activo  { get; set; } = true;
}

public class CafeOpcionGrupoDto
{
    public int     Id          { get; set; }
    public string  Nombre      { get; set; } = "";
    /// <summary>Hay que elegir al menos una.</summary>
    public bool    Obligatorio { get; set; }
    /// <summary>Se pueden elegir varias (extras); si no, solo una.</summary>
    public bool    Multiple    { get; set; }
    public int     Orden       { get; set; }
    public List<CafeOpcionDto> Opciones  { get; set; } = new();
    /// <summary>Productos que lo preguntan.</summary>
    public List<int>           Productos { get; set; } = new();
}

// ── Mesas y cuentas ───────────────────────────────────────────────

public class CafeMesaDto
{
    public int       Id       { get; set; }
    public string    Nombre   { get; set; } = "";
    public string?   Zona     { get; set; }
    public int       Orden    { get; set; }
    public bool      Activo   { get; set; } = true;
    /// <summary>Cuenta abierta en la mesa (null: libre).</summary>
    public int?      CuentaId { get; set; }
    public decimal   Total    { get; set; }
    public int       Unidades { get; set; }
    public int       Minutos  { get; set; }
    public string?   Usuario  { get; set; }
}

public class CafeCuentaLineaDto
{
    public int       Id             { get; set; }
    public int       ProductoId     { get; set; }
    public string    Descripcion    { get; set; } = "";
    public int       Cantidad       { get; set; }
    public List<int> Opciones       { get; set; } = new();
    public string?   Nota           { get; set; }
    public bool      Enviada        { get; set; }
    public bool      ACocina        { get; set; }
    public bool      Sella          { get; set; }
    public decimal   PrecioUnitario { get; set; }
    public decimal   Total          { get; set; }
}

public class CafeCuentaDto
{
    public int       Id       { get; set; }
    public int?      MesaId   { get; set; }
    public string    Nombre   { get; set; } = "";
    public int?      TarifaId { get; set; }
    public string?   Usuario  { get; set; }
    public int       Minutos  { get; set; }
    public decimal   Total    { get; set; }
    public List<CafeCuentaLineaDto> Lineas { get; set; } = new();
}

public class CafeCuentaNuevaDto
{
    public int?    MesaId   { get; set; }
    public string? Nombre   { get; set; }
    public int?    TarifaId { get; set; }
}

public class CafeCuentaCambioDto
{
    public string? Nombre   { get; set; }
    public int?    MesaId   { get; set; }
    public int?    TarifaId { get; set; }
}

public class CafeCantidadDto
{
    public int Cantidad { get; set; }
}

// ── Cocina ────────────────────────────────────────────────────────

public class CafeComandaLineaDto
{
    public string  Descripcion { get; set; } = "";
    public int     Cantidad    { get; set; }
    public string? Nota        { get; set; }
}

public class CafeComandaDto
{
    public int     Id      { get; set; }
    public string  Origen  { get; set; } = "";
    public string? Usuario { get; set; }
    /// <summary>pendiente, listo o entregado.</summary>
    public string  Estado  { get; set; } = "";
    public int     Minutos { get; set; }
    public List<CafeComandaLineaDto> Lineas { get; set; } = new();
}

// ── Tarjeta de fidelidad ──────────────────────────────────────────

public class CafeClienteDto
{
    public int      Id       { get; set; }
    public string   Nombre   { get; set; } = "";
    public string   Telefono { get; set; } = "";
    public int      Sellos   { get; set; }
    public int      Regalos  { get; set; }
    public DateTime Alta     { get; set; }
}

// ── Ingredientes y stock ──────────────────────────────────────────

public class CafeIngredienteDto
{
    public int     Id     { get; set; }
    public string  Nombre { get; set; } = "";
    /// <summary>ud, kg, g, l, ml…</summary>
    public string  Unidad { get; set; } = "ud";
    public decimal Stock  { get; set; }
    public decimal Minimo { get; set; }
    /// <summary>Coste por unidad (sin IVA).</summary>
    public decimal Coste  { get; set; }
    public bool    Bajo   { get; set; }
}

public class CafeRecetaDto
{
    public int     IngredienteId { get; set; }
    public decimal Cantidad      { get; set; }
    public string  Nombre        { get; set; } = "";
    public string  Unidad        { get; set; } = "";
}

public class CafeStockMovDto
{
    public int     IngredienteId { get; set; }
    /// <summary>compra (suma), merma (resta) o recuento (fija el stock).</summary>
    public string  Motivo        { get; set; } = "compra";
    public decimal Cantidad      { get; set; }
    /// <summary>En las compras: nuevo coste por unidad (opcional).</summary>
    public decimal? Coste        { get; set; }
    public string? Nota          { get; set; }
}

public class CafeStockMovFilaDto
{
    public DateTime Fecha       { get; set; }
    public string   Ingrediente { get; set; } = "";
    public string   Unidad      { get; set; } = "";
    public decimal  Cantidad    { get; set; }
    public string   Motivo      { get; set; } = "";
    public string?  Usuario     { get; set; }
    public string?  Nota        { get; set; }
}

// ── Carta pública (QR) ────────────────────────────────────────────

public class CafeCartaPublicaDto
{
    public string Empresa  { get; set; } = "";
    public string Simbolo  { get; set; } = "€";
    public string? Logo    { get; set; }
    public List<CafeCategoriaDto>   Categorias { get; set; } = new();
    public List<CafeProductoDto>    Productos  { get; set; } = new();
    public List<CafeOpcionGrupoDto> Grupos     { get; set; } = new();
}

/// <summary>Iconos para los productos y categorías que no tienen foto.</summary>
public static class CafeIconos
{
    public static readonly string[] Todos =
        ["☕", "🥛", "🍵", "🧉", "🍫", "🧋", "💧", "🥤", "🧃", "🍊", "🍋", "🍓", "🍺", "🍷", "🥃", "🍹", "🧊",
         "🍞", "🥐", "🥯", "🧁", "🍰", "🍩", "🍪", "🍮", "🥖", "🥪", "🍔", "🍕", "🌮", "🥗", "🍳", "🥞",
         "🍢", "🍟", "🍦", "🍨", "🍌", "🥑", "🍽️", "⭐"];
}
