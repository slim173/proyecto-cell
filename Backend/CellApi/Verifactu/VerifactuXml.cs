using System.Xml.Linq;

namespace CellApi.Verifactu;

/// <summary>Datos del sistema informático (bloque &lt;SistemaInformatico&gt;), de appsettings → "Verifactu".</summary>
public class VerifactuSistemaOptions
{
    public string NombreRazon { get; set; } = string.Empty;
    public string Nif { get; set; } = string.Empty;
    public string NombreSistema { get; set; } = "CellShop";
    public string IdSistema { get; set; } = "CS";
    public string Version { get; set; } = "1.0";
}

/// <summary>
/// Mensaje SOAP RegFactuSistemaFacturacion (esquemas SuministroLR.xsd / SuministroInformacion.xsd)
/// y lectura de la respuesta (RespuestaSuministro.xsd).
/// </summary>
public static class VerifactuXml
{
    private const string Base = "https://www2.agenciatributaria.gob.es/static_files/common/internet/dep/aplicaciones/es/aeat/tike/cont/ws/";
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Sum  = Base + "SuministroLR.xsd";
    private static readonly XNamespace Sum1 = Base + "SuministroInformacion.xsd";

    public static string CrearEnvio(string nifObligado, string nombreObligado,
        IEnumerable<VerifactuRegistro> registros, VerifactuSistemaOptions sistema)
    {
        var cuerpo = new XElement(Sum + "RegFactuSistemaFacturacion",
            new XElement(Sum + "Cabecera",
                new XElement(Sum1 + "ObligadoEmision",
                    new XElement(Sum1 + "NombreRazon", nombreObligado),
                    new XElement(Sum1 + "NIF", nifObligado))),
            registros.Select(r => new XElement(Sum + "RegistroFactura",
                r.Tipo == "anulacion" ? Anulacion(r, sistema) : Alta(r, sistema))));

        var doc = new XDocument(
            new XElement(Soap + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soapenv", Soap),
                new XAttribute(XNamespace.Xmlns + "sum", Sum),
                new XAttribute(XNamespace.Xmlns + "sum1", Sum1),
                new XElement(Soap + "Header"),
                new XElement(Soap + "Body", cuerpo)));
        return doc.Declaration + doc.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement Alta(VerifactuRegistro r, VerifactuSistemaOptions s)
    {
        var detalle = new XElement(Sum1 + "DetalleDesglose",
            new XElement(Sum1 + "Impuesto", "01"),        // IVA
            new XElement(Sum1 + "ClaveRegimen", "01"));   // régimen general
        if ((r.PorcentajeIva ?? 0) > 0)
            detalle.Add(
                new XElement(Sum1 + "CalificacionOperacion", "S1"),
                new XElement(Sum1 + "TipoImpositivo", VerifactuFormato.Importe(r.PorcentajeIva!.Value)),
                new XElement(Sum1 + "BaseImponibleOimporteNoSujeto", VerifactuFormato.Importe(r.BaseImponible ?? 0)),
                new XElement(Sum1 + "CuotaRepercutida", VerifactuFormato.Importe(r.CuotaTotal ?? 0)));
        else
            detalle.Add(
                new XElement(Sum1 + "OperacionExenta", "E1"),
                new XElement(Sum1 + "BaseImponibleOimporteNoSujeto", VerifactuFormato.Importe(r.BaseImponible ?? 0)));

        var alta = new XElement(Sum1 + "RegistroAlta",
            new XElement(Sum1 + "IDVersion", VerifactuFormato.Version),
            new XElement(Sum1 + "IDFactura",
                new XElement(Sum1 + "IDEmisorFactura", r.NifEmisor),
                new XElement(Sum1 + "NumSerieFactura", r.NumSerieFactura),
                new XElement(Sum1 + "FechaExpedicionFactura", VerifactuFormato.Fecha(r.FechaExpedicion))),
            new XElement(Sum1 + "NombreRazonEmisor", r.NombreEmisor),
            new XElement(Sum1 + "TipoFactura", r.TipoFactura),
            new XElement(Sum1 + "DescripcionOperacion", r.DescripcionOperacion ?? "Venta"));

        if (r.TipoFactura == "F1" && !string.IsNullOrEmpty(r.DestinatarioNif))
            alta.Add(new XElement(Sum1 + "Destinatarios",
                new XElement(Sum1 + "IDDestinatario",
                    new XElement(Sum1 + "NombreRazon", string.IsNullOrWhiteSpace(r.DestinatarioNombre) ? r.DestinatarioNif : r.DestinatarioNombre),
                    new XElement(Sum1 + "NIF", r.DestinatarioNif))));

        alta.Add(
            new XElement(Sum1 + "Desglose", detalle),
            new XElement(Sum1 + "CuotaTotal", VerifactuFormato.Importe(r.CuotaTotal ?? 0)),
            new XElement(Sum1 + "ImporteTotal", VerifactuFormato.Importe(r.ImporteTotal ?? 0)),
            Encadenamiento(r),
            Sistema(r, s),
            new XElement(Sum1 + "FechaHoraHusoGenRegistro", r.FechaHoraHusoGen),
            new XElement(Sum1 + "TipoHuella", VerifactuFormato.TipoHuella),
            new XElement(Sum1 + "Huella", r.Huella));
        return alta;
    }

    private static XElement Anulacion(VerifactuRegistro r, VerifactuSistemaOptions s) =>
        new(Sum1 + "RegistroAnulacion",
            new XElement(Sum1 + "IDVersion", VerifactuFormato.Version),
            new XElement(Sum1 + "IDFactura",
                new XElement(Sum1 + "IDEmisorFacturaAnulada", r.NifEmisor),
                new XElement(Sum1 + "NumSerieFacturaAnulada", r.NumSerieFactura),
                new XElement(Sum1 + "FechaExpedicionFacturaAnulada", VerifactuFormato.Fecha(r.FechaExpedicion))),
            Encadenamiento(r),
            Sistema(r, s),
            new XElement(Sum1 + "FechaHoraHusoGenRegistro", r.FechaHoraHusoGen),
            new XElement(Sum1 + "TipoHuella", VerifactuFormato.TipoHuella),
            new XElement(Sum1 + "Huella", r.Huella));

    private static XElement Encadenamiento(VerifactuRegistro r) =>
        string.IsNullOrEmpty(r.HuellaAnterior)
            ? new XElement(Sum1 + "Encadenamiento", new XElement(Sum1 + "PrimerRegistro", "S"))
            : new XElement(Sum1 + "Encadenamiento",
                new XElement(Sum1 + "RegistroAnterior",
                    new XElement(Sum1 + "IDEmisorFactura", r.AnteriorNifEmisor),
                    new XElement(Sum1 + "NumSerieFactura", r.AnteriorNumSerie),
                    new XElement(Sum1 + "FechaExpedicionFactura", VerifactuFormato.Fecha(r.AnteriorFechaExpedicion ?? r.FechaExpedicion)),
                    new XElement(Sum1 + "Huella", r.HuellaAnterior)));

    private static XElement Sistema(VerifactuRegistro r, VerifactuSistemaOptions s)
    {
        // Si no se ha configurado el productor del software, se usan los datos del propio emisor
        var nombre = string.IsNullOrWhiteSpace(s.NombreRazon) ? r.NombreEmisor : s.NombreRazon;
        var nif    = string.IsNullOrWhiteSpace(s.Nif) ? r.NifEmisor : s.Nif;
        return new XElement(Sum1 + "SistemaInformatico",
            new XElement(Sum1 + "NombreRazon", nombre),
            new XElement(Sum1 + "NIF", nif),
            new XElement(Sum1 + "NombreSistemaInformatico", s.NombreSistema),
            new XElement(Sum1 + "IdSistemaInformatico", s.IdSistema),
            new XElement(Sum1 + "Version", s.Version),
            new XElement(Sum1 + "NumeroInstalacion", r.NumeroInstalacion),
            new XElement(Sum1 + "TipoUsoPosibleSoloVerifactu", "S"),
            new XElement(Sum1 + "TipoUsoPosibleMultiOT", "S"),
            new XElement(Sum1 + "IndicadorMultiplesOT", "S"));
    }

    // ── Respuesta ───────────────────────────────────────────────────

    public record LineaRespuesta(string NumSerie, bool EsAnulacion, string Estado, string? Codigo, string? Descripcion);
    public record Respuesta(string? Csv, string? EstadoEnvio, int EsperaSegundos, string? Fallo, List<LineaRespuesta> Lineas);

    public static Respuesta LeerRespuesta(string xml)
    {
        var doc = XDocument.Parse(xml);
        string? Valor(XElement e, string nombre) => e.Descendants().FirstOrDefault(d => d.Name.LocalName == nombre)?.Value;

        var raiz = doc.Root!;
        var fallo = raiz.Descendants().FirstOrDefault(d => d.Name.LocalName == "Fault");
        if (fallo != null)
            return new Respuesta(null, null, 60, Valor(fallo, "faultstring") ?? fallo.Value, new());

        var espera = int.TryParse(Valor(raiz, "TiempoEsperaEnvio"), out var s) ? s : 60;
        var lineas = raiz.Descendants().Where(d => d.Name.LocalName == "RespuestaLinea").Select(l => new LineaRespuesta(
            NumSerie:    Valor(l, "NumSerieFactura") ?? Valor(l, "NumSerieFacturaAnulada") ?? "",
            EsAnulacion: (Valor(l, "TipoOperacion") ?? "").Equals("Anulacion", StringComparison.OrdinalIgnoreCase),
            Estado:      Valor(l, "EstadoRegistro") ?? "",
            Codigo:      Valor(l, "CodigoErrorRegistro"),
            Descripcion: Valor(l, "DescripcionErrorRegistro"))).ToList();

        return new Respuesta(Valor(raiz, "CSV"), Valor(raiz, "EstadoEnvio"), espera, null, lineas);
    }
}
