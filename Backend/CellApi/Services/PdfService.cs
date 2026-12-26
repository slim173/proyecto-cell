using static CellApi.Services.Textos;
using CellApi.Models;
using CellApi.DTOs;
using CellApi.Repositories;
using CellApi.Security;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SkiaSharp;
using ZXing;
using ZXing.QrCode;
using ZXing.Rendering;

namespace CellApi.Services;

public class PdfService : IPdfService
{
    private readonly IWebHostEnvironment      _env;
    private readonly IConfiguracionRepository _configRepo;
    private readonly EnlacesPublicos          _enlaces;

    public PdfService(
        IWebHostEnvironment      env,
        IConfiguracionRepository configRepo,
        EnlacesPublicos          enlaces)
    {
        _env        = env;
        _configRepo = configRepo;
        _enlaces    = enlaces;
    }

    // ════════════════════════════════════════════════════════════════
    // FACTURA
    // ════════════════════════════════════════════════════════════════

    public async Task<byte[]> GenerarFacturaPdfBytesAsync(FacturaDto factura, string? formatoOverride = null)
    {
        var config  = await GetConfigAsync();
        Textos.Usar(config);   // textos y formato en el idioma de la empresa
        var formato = formatoOverride ?? config.GetValueOrDefault("ticket_formato", "a4");
        var logo    = await GetLogoAsync(config);
        var pie     = config.GetValueOrDefault("factura_pie_texto", "");
        return formato switch
        {
            "ticket_80mm" => GenerarFacturaTermica(config, factura, 80f, pie, logo),
            "ticket_58mm" => GenerarFacturaTermica(config, factura, 58f, pie, logo),
            _             => GenerarFacturaA4(config, factura, pie, logo)
        };
    }

    // ── Factura A4 ──────────────────────────────────────────────────
    private byte[] GenerarFacturaA4(
        Dictionary<string, string> config, FacturaDto factura,
        string pie, byte[]? logo)
    {
        var mon = Monedas.De(config).Simbolo;
        var ivaFactor = 1m + factura.PorcentajeIva / 100m;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(PageSizes.A4);
                page.Margin(1.5f, Unit.Centimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(10));

                page.Content().Column(col =>
                {
                    if (factura.Anulada)
                        col.Item().PaddingBottom(8).Border(2).BorderColor(Colors.Red.Darken2).Padding(6)
                            .AlignCenter().Text(T("FACTURA ANULADA")).Bold().FontSize(16).FontColor(Colors.Red.Darken2);

                    CabeceraPagina(col, config, T("FACTURA"),
                        factura.NumeroFactura,
                        factura.FechaEmision.ToString("dd/MM/yyyy"),
                        logo);

                    // QR tributario VeriFactu (art. 21 Orden HAC/1177/2024): al inicio, entre 30 y 40 mm
                    var qrVf = QrVerifactu(config, factura);
                    if (qrVf != null)
                    {
                        col.Item().PaddingBottom(8).Row(r =>
                        {
                            r.ConstantItem(34, Unit.Millimetre).Column(c =>
                            {
                                c.Item().AlignCenter().Text(T("QR tributario:")).FontSize(8);
                                c.Item().Width(32, Unit.Millimetre).Image(qrVf);
                                c.Item().AlignCenter().Text(T("VERI*FACTU")).Bold().FontSize(9);
                            });
                            r.RelativeItem().PaddingLeft(8).AlignMiddle()
                                .Text(T("Factura verificable en la sede electrónica de la AEAT"))
                                .FontSize(8).FontColor(Colors.Grey.Darken2);
                        });
                    }

                    // Datos cliente
                    col.Item().Border(1).BorderColor(Colors.Grey.Lighten2)
                        .Padding(8).Column(c =>
                        {
                            c.Item().Text(T("DATOS DEL CLIENTE")).Bold().FontSize(9).FontColor(Colors.Grey.Darken2);
                            c.Item().Text(factura.ClienteNombreCompleto ?? "").Bold();
                            if (!string.IsNullOrEmpty(factura.ClienteNif))
                                c.Item().Text(T($"NIF/CIF: {factura.ClienteNif}")).FontSize(9);
                            if (!string.IsNullOrEmpty(factura.ClienteDireccion))
                                c.Item().Text(factura.ClienteDireccion).FontSize(9);
                            if (!string.IsNullOrEmpty(factura.ClienteEmail))
                                c.Item().Text(factura.ClienteEmail).FontSize(9);
                        });

                    col.Item().PaddingTop(12);

                    // Tabla de líneas — precios PVP (con IVA incluido)
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(5);
                            cols.RelativeColumn(1);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });

                        table.Header(header =>
                        {
                            static IContainer H(IContainer c) =>
                                c.Background(Colors.Blue.Darken2).Padding(6)
                                 .DefaultTextStyle(t => t.FontColor(Colors.White).Bold().FontSize(9));
                            header.Cell().Element(H).Text(T("Descripción"));
                            header.Cell().Element(H).AlignCenter().Text(T("Cant."));
                            header.Cell().Element(H).AlignRight().Text(T("Precio c/IVA"));
                            header.Cell().Element(H).AlignRight().Text(T("Total c/IVA"));
                        });

                        bool par = false;
                        foreach (var linea in factura.Lineas)
                        {
                            var bg      = par ? Colors.Grey.Lighten4 : Colors.White;
                            par         = !par;
                            var pvpUnit = Math.Round(linea.PrecioUnitario * ivaFactor, 2);
                            var pvpTot  = Math.Round(linea.Subtotal * ivaFactor, 2);
                            static IContainer R(IContainer c, string bg) => c.Background(bg).Padding(5);
                            table.Cell().Element(c => R(c, bg)).Text(linea.Descripcion);
                            table.Cell().Element(c => R(c, bg)).AlignCenter().Text(linea.Cantidad.ToString());
                            table.Cell().Element(c => R(c, bg)).AlignRight().Text($"{pvpUnit:F2} {mon}");
                            table.Cell().Element(c => R(c, bg)).AlignRight().Text($"{pvpTot:F2} {mon}");
                        }
                    });

                    // Totales
                    col.Item().PaddingTop(12).AlignRight().Width(200).Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(3); c.RelativeColumn(2); });
                        t.Cell().Padding(3).Text(T("Base imponible:")).FontSize(9);
                        t.Cell().Padding(3).AlignRight().Text($"{factura.BaseImponible:F2} {mon}").FontSize(9);
                        t.Cell().Padding(3).Text(T($"IVA ({factura.PorcentajeIva:0}%):")).FontSize(9);
                        t.Cell().Padding(3).AlignRight().Text($"{factura.ImporteIva:F2} {mon}").FontSize(9);
                        t.Cell().ColumnSpan(2).LineHorizontal(1).LineColor(Colors.Blue.Darken2);
                        t.Cell().Padding(3).Text(T("TOTAL (IVA incluido):")).Bold();
                        t.Cell().Padding(3).AlignRight().Text($"{factura.Total:F2} {mon}").Bold().FontSize(12);
                    });

                    if (!string.IsNullOrWhiteSpace(factura.Observaciones))
                    {
                        col.Item().PaddingTop(12).Border(1).BorderColor(Colors.Grey.Lighten2).Padding(8).Column(c =>
                        {
                            c.Item().Text(T("OBSERVACIONES")).Bold().FontSize(9).FontColor(Colors.Grey.Darken2);
                            c.Item().Text(factura.Observaciones).FontSize(9);
                        });
                    }

                    // QR digital (si hay URL pública configurada)
                    var urlPublicaF = config.GetValueOrDefault("empresa_url_publica", "").TrimEnd('/');
                    if (!string.IsNullOrEmpty(urlPublicaF))
                    {
                        var qrUrlF = $"{urlPublicaF}/api/facturas/{factura.Id}/pdf?t={_enlaces.Crear(EnlacesPublicos.Factura, factura.Id)}";
                        var qrPngF = GenerarQrPng(qrUrlF, 150);
                        col.Item().PaddingTop(14).Row(r =>
                        {
                            r.RelativeItem().Column(c =>
                            {
                                c.Item().Text(T("Ver factura digital")).FontSize(9).FontColor(Colors.Grey.Darken2);
                                c.Item().Text(qrUrlF).FontSize(7).FontColor(Colors.Grey.Darken1);
                            });
                            r.ConstantItem(28, Unit.Millimetre).Image(qrPngF);
                        });
                    }

                    // QR a la web de la tienda
                    var (webF, webFCorta) = WebTienda(config);
                    if (webF.Length > 0 && config.GetValueOrDefault("ticket_mostrar_qr", "true").Equals("true", StringComparison.OrdinalIgnoreCase))
                    {
                        col.Item().PaddingTop(14).ShowEntire().AlignRight().Width(92, Unit.Millimetre)
                           .Border(1).BorderColor(Colors.Grey.Lighten2).Padding(9).Row(q =>
                        {
                            q.ConstantItem(26, Unit.Millimetre).Image(GenerarQrPng(webF, 170));
                            q.ConstantItem(9);
                            q.RelativeItem().AlignMiddle().Column(c =>
                            {
                                c.Item().Text(T("Visita nuestra web")).Bold().FontSize(11).FontColor(Colors.Blue.Darken2);
                                c.Item().PaddingTop(1).Text(T("Escanea el código para ver nuestros servicios y pedir cita.")).FontSize(8.5f);
                                c.Item().PaddingTop(3).Hyperlink(webF).Text(webFCorta).FontSize(9.5f).Bold();
                            });
                        });
                    }

                    if (!string.IsNullOrEmpty(pie))
                    {
                        col.Item().PaddingTop(20).LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);
                        col.Item().PaddingTop(4).Text(pie)
                            .FontSize(8).FontColor(Colors.Grey.Darken1).Italic();
                    }
                });
            });
        }).GeneratePdf();
    }

    // ── Factura térmica ─────────────────────────────────────────────
    private byte[] GenerarFacturaTermica(
        Dictionary<string, string> config, FacturaDto factura,
        float anchoPapelMm, string pie, byte[]? logo)
    {
        var mon = Monedas.De(config).Simbolo;
        var empresaNombre = config.GetValueOrDefault("empresa_nombre",   "CellShop");
        var empresaTel    = config.GetValueOrDefault("empresa_telefono", "");
        var empresaEmail  = config.GetValueOrDefault("empresa_email",    "");
        var ivaFactor     = 1m + factura.PorcentajeIva / 100m;
        float fs    = anchoPapelMm >= 70 ? 8f : 7f;
        float fsBig = fs + 2;
        float fsMed = fs + 1;
        float fsTiny= Math.Max(6f, fs - 1);

        var urlPubFact = config.GetValueOrDefault("empresa_url_publica", "").TrimEnd('/');
        var (webFT, webFTCorta) = WebTienda(config);
        var qrWebF = webFT.Length > 0 && config.GetValueOrDefault("ticket_mostrar_qr", "true").Equals("true", StringComparison.OrdinalIgnoreCase);
        float altoFacturaMm = 45f
            + (logo != null ? 14f : 0f)
            + (!string.IsNullOrEmpty(empresaTel) ? 4f : 0f)
            + (!string.IsNullOrEmpty(empresaEmail) ? 4f : 0f)
            + (!string.IsNullOrEmpty(factura.ClienteNombreCompleto) ? 14f : 0f)
            + factura.Lineas.Count * 7f
            + 22f
            + (!string.IsNullOrEmpty(urlPubFact) ? 28f : 0f)
            + (qrWebF ? 36f : 0f)
            + (!string.IsNullOrEmpty(pie) ? 12f : 0f)
            + (factura.VerifactuNif != null ? 44f : 0f)
            + (string.IsNullOrWhiteSpace(factura.Observaciones) ? 0f : 8f + factura.Observaciones.Length / 35f * 3.5f)
            + 10f;
        var qrVfT = QrVerifactu(config, factura);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(anchoPapelMm, altoFacturaMm, Unit.Millimetre);
                page.Margin(3, Unit.Millimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(fs));

                page.Content().Column(col =>
                {
                    // Logo
                    if (logo != null)
                    {
                        col.Item().AlignCenter()
                           .Width(Math.Min(anchoPapelMm * 0.45f, 22), Unit.Millimetre)
                           .Image(logo);
                        col.Item().PaddingBottom(2);
                    }

                    col.Item().AlignCenter().Text(empresaNombre).Bold().FontSize(fsBig);
                    if (!string.IsNullOrEmpty(empresaTel))
                        col.Item().AlignCenter().Text(empresaTel).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(empresaEmail))
                        col.Item().AlignCenter().Text(empresaEmail).FontSize(fsTiny);

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);

                    col.Item().AlignCenter().Text(factura.Anulada ? T("FACTURA ANULADA") : T("FACTURA")).Bold().FontSize(factura.Anulada ? fsBig : fsMed);
                    col.Item().AlignCenter().Text(factura.NumeroFactura).Bold().FontSize(fsBig);
                    col.Item().AlignCenter().Text(factura.FechaEmision.ToString("dd/MM/yyyy")).FontSize(fsTiny);

                    if (qrVfT != null)
                    {
                        col.Item().PaddingTop(2).AlignCenter().Text(T("QR tributario:")).FontSize(fsTiny);
                        col.Item().AlignCenter().Width(32, Unit.Millimetre).Image(qrVfT);
                        col.Item().AlignCenter().Text(T("VERI*FACTU")).Bold().FontSize(fsMed);
                    }

                    // Cliente
                    if (!string.IsNullOrEmpty(factura.ClienteNombreCompleto))
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(T("CLIENTE")).Bold().FontSize(fs);
                        col.Item().Text(factura.ClienteNombreCompleto).FontSize(fs);
                        if (!string.IsNullOrEmpty(factura.ClienteNif))
                            col.Item().Text(T($"NIF: {factura.ClienteNif}")).FontSize(fsTiny);
                    }

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);

                    // Líneas — precios CON IVA (PVP)
                    foreach (var linea in factura.Lineas)
                    {
                        var pvpTot = Math.Round(linea.Subtotal * ivaFactor, 2);
                        col.Item().Row(r =>
                        {
                            r.RelativeItem().Text(linea.Descripcion).FontSize(fs);
                            r.AutoItem().AlignRight().Text($"{pvpTot:F2} {mon}").FontSize(fs);
                        });
                        if (linea.Cantidad != 1)
                        {
                            var pvpUnit = Math.Round(linea.PrecioUnitario * ivaFactor, 2);
                            col.Item().Text($"  {linea.Cantidad} × {pvpUnit:F2} {mon}")
                               .FontSize(fsTiny).FontColor(Colors.Grey.Darken1);
                        }
                    }

                    col.Item().PaddingVertical(1).LineHorizontal(0.5f).LineColor(Colors.Black);

                    // Desglose fiscal
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Text(T("Base imponible:")).FontSize(fsTiny);
                        r.AutoItem().AlignRight().Text($"{factura.BaseImponible:F2} {mon}").FontSize(fsTiny);
                    });
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Text(T($"IVA {factura.PorcentajeIva:0}%:")).FontSize(fsTiny);
                        r.AutoItem().AlignRight().Text($"{factura.ImporteIva:F2} {mon}").FontSize(fsTiny);
                    });
                    col.Item().PaddingVertical(1).LineHorizontal(0.5f).LineColor(Colors.Black);
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Text(T("TOTAL (IVA incl.):")).Bold().FontSize(fsMed);
                        r.AutoItem().AlignRight().Text($"{factura.Total:F2} {mon}").Bold().FontSize(fsMed);
                    });

                    if (!string.IsNullOrWhiteSpace(factura.Observaciones))
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(T("OBSERVACIONES")).Bold().FontSize(fsTiny);
                        col.Item().Text(factura.Observaciones).FontSize(fsTiny);
                    }

                    // QR digital (si hay URL pública configurada)
                    if (!string.IsNullOrEmpty(urlPubFact))
                    {
                        var qrUrlFT = $"{urlPubFact}/api/facturas/{factura.Id}/pdf?t={_enlaces.Crear(EnlacesPublicos.Factura, factura.Id)}";
                        var qrPngFT = GenerarQrPng(qrUrlFT, 120);
                        col.Item().PaddingTop(4).AlignCenter().Width(22, Unit.Millimetre).Image(qrPngFT);
                        col.Item().AlignCenter().Text(T("Ver factura digital")).FontSize(fsTiny);
                    }

                    // QR a la web de la tienda
                    if (qrWebF)
                    {
                        col.Item().PaddingTop(4).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().PaddingTop(3).AlignCenter().Text(T("Visita nuestra web")).Bold().FontSize(fs);
                        col.Item().PaddingTop(2).AlignCenter().Width(22, Unit.Millimetre).Image(GenerarQrPng(webFT, 120));
                        col.Item().AlignCenter().Text(webFTCorta).FontSize(fsTiny);
                    }

                    if (!string.IsNullOrEmpty(pie))
                    {
                        col.Item().PaddingTop(4).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().AlignCenter().Text(pie).FontSize(fsTiny).FontColor(Colors.Grey.Darken1).Italic();
                    }
                });
            });
        }).GeneratePdf();
    }

    // ════════════════════════════════════════════════════════════════
    // ETIQUETA REPARACIÓN (90×55 mm — sin QR)
    // Va pegada al aparato en el taller: lleva el PIN y el patrón de desbloqueo
    // para el técnico (en los documentos del cliente no aparecen).
    // ════════════════════════════════════════════════════════════════

    public async Task<byte[]> GenerarEtiquetaReparacionPdfAsync(ReparacionDto rep)
    {
        var pin    = string.IsNullOrWhiteSpace(rep.CodigoDesbloqueo) ? null : rep.CodigoDesbloqueo.Trim();
        var patron = SvgPatron(rep.PatronDesbloqueo);

        // Limitar falla a ~55 chars para evitar 3 líneas con la fuente más grande
        var falla = rep.DescripcionFalla.Length > 55
            ? rep.DescripcionFalla[..52] + "..."
            : rep.DescripcionFalla;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(90, 55, Unit.Millimetre);
                page.Margin(2.5f, Unit.Millimetre);   // 2.5 mm → área útil 85×50 mm
                page.DefaultTextStyle(x => Fuente(x).Bold());

                // Si no cabe todo, se reduce en vez de saltar a otra página
                page.Content().ScaleToFit().Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Item().Text(rep.NumeroOrden)
                            .Bold().FontSize(24).FontColor(Colors.Black);

                        col.Item().PaddingTop(1).Text(rep.ClienteNombreCompleto ?? "")
                            .Bold().FontSize(16).FontColor(Colors.Blue.Darken4);

                        if (!string.IsNullOrEmpty(rep.ClienteTelefono))
                            col.Item().PaddingTop(1).Text(rep.ClienteTelefono)
                                .Bold().FontSize(20).FontColor(Colors.Black);

                        col.Item().PaddingTop(1)
                            .Text(rep.FechaRecepcion.ToString("dd/MM/yyyy"))
                            .Bold().FontSize(11).FontColor(Colors.Grey.Darken4);

                        var precio = rep.PrecioFinal ?? rep.PrecioEstimado;
                        if (precio.HasValue)
                            col.Item().PaddingTop(1)
                                .Text($"{precio.Value:N2} €")
                                .Bold().FontSize(16).FontColor(Colors.Green.Darken4);

                        col.Item().PaddingTop(1).Text(falla)
                            .Bold().FontSize(13).FontColor(Colors.Black);
                    });

                    if (pin != null || patron != null)
                    {
                        row.ConstantItem(25, Unit.Millimetre).PaddingLeft(2, Unit.Millimetre)
                            .BorderLeft(0.8f).BorderColor(Colors.Grey.Lighten1).PaddingLeft(2, Unit.Millimetre)
                            .Column(c =>
                        {
                            c.Item().Text(T("Desbloqueo")).FontSize(8).FontColor(Colors.Grey.Darken2);
                            if (pin != null)
                            {
                                c.Item().PaddingTop(1).Text(T("PIN / contraseña")).FontSize(7).FontColor(Colors.Grey.Darken2);
                                c.Item().Text(pin).FontSize(pin.Length > 8 ? 10 : 15).FontColor(Colors.Black);
                            }
                            if (patron != null)
                            {
                                c.Item().PaddingTop(2).Text(T("Patrón")).FontSize(7).FontColor(Colors.Grey.Darken2);
                                c.Item().PaddingTop(1).Width(19, Unit.Millimetre).Height(19, Unit.Millimetre).Svg(patron);
                            }
                        });
                    }
                });
            });
        }).GeneratePdf();
    }

    /// <summary>Dibujo del patrón Android ("14789": puntos 1-9 fila a fila) para la etiqueta, o null si no hay.</summary>
    private static string? SvgPatron(string? patron)
    {
        var puntos = (patron ?? "").Where(ch => ch is >= '1' and <= '9').Select(ch => ch - '0').ToList();
        if (puntos.Count == 0) return null;
        static (int X, int Y) C(int p) => (20 + (p - 1) % 3 * 40, 20 + (p - 1) / 3 * 40);
        var sb = new System.Text.StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 120 120\">");
        sb.Append("<rect x=\"1\" y=\"1\" width=\"118\" height=\"118\" rx=\"10\" fill=\"#fff\" stroke=\"#999\" stroke-width=\"2\"/>");
        for (var i = 1; i < puntos.Count; i++)
        {
            var (x1, y1) = C(puntos[i - 1]); var (x2, y2) = C(puntos[i]);
            sb.Append($"<line x1=\"{x1}\" y1=\"{y1}\" x2=\"{x2}\" y2=\"{y2}\" stroke=\"#000\" stroke-width=\"6\" stroke-linecap=\"round\"/>");
        }
        for (var p = 1; p <= 9; p++)
        {
            var (x, y) = C(p);
            var orden = puntos.IndexOf(p);
            if (orden < 0) { sb.Append($"<circle cx=\"{x}\" cy=\"{y}\" r=\"5\" fill=\"#999\"/>"); continue; }
            // Punto de inicio: anillo grueso para saber por dónde empezar
            sb.Append($"<circle cx=\"{x}\" cy=\"{y}\" r=\"13\" fill=\"#000\"/>");
            if (orden == 0) sb.Append($"<circle cx=\"{x}\" cy=\"{y}\" r=\"17\" fill=\"none\" stroke=\"#000\" stroke-width=\"3\"/>");
            sb.Append($"<text x=\"{x}\" y=\"{y + 5}\" text-anchor=\"middle\" font-family=\"Arial\" font-size=\"15\" font-weight=\"bold\" fill=\"#fff\">{orden + 1}</text>");
        }
        return sb.Append("</svg>").ToString();
    }

    // ════════════════════════════════════════════════════════════════
    // ORDEN DE REPARACIÓN
    // ════════════════════════════════════════════════════════════════

    public async Task<byte[]> GenerarOrdenReparacionPdfAsync(ReparacionDto rep, string? formatoOverride = null)
    {
        var config    = await GetConfigAsync();
        Textos.Usar(config);   // textos y formato en el idioma de la empresa
        var formato   = formatoOverride ?? config.GetValueOrDefault("ticket_formato", "a4");
        var clausRep  = config.GetValueOrDefault("ticket_clausula_reparacion", "");
        var clausRec  = config.GetValueOrDefault("ticket_clausula_recogida",   "");
        var pie       = config.GetValueOrDefault("factura_pie_texto", "");
        var logo      = await GetLogoAsync(config);

        // El QR del resguardo lleva a la web de la tienda (Empresa → Web)
        var mostrarQr = config.GetValueOrDefault("ticket_mostrar_qr", "true").Equals("true", StringComparison.OrdinalIgnoreCase);
        return formato switch
        {
            "ticket_80mm" => GenerarOrdenReparacionTermica(config, rep, 80f, clausRep, clausRec, mostrarQr, pie, logo),
            "ticket_58mm" => GenerarOrdenReparacionTermica(config, rep, 58f, clausRep, clausRec, mostrarQr, pie, logo),
            _             => GenerarOrdenReparacionA4(config, rep, clausRep, clausRec, mostrarQr, pie, logo)
        };
    }

    private byte[] GenerarOrdenReparacionA4(
        Dictionary<string, string> config, ReparacionDto rep,
        string clausRep, string clausRec, bool mostrarQr, string pie, byte[]? logo)
    {
        // Resguardo que se lleva el cliente: lo importante (número, equipo, fechas y precio) se ve de un vistazo.
        // Prioridad, técnico, PIN y patrón son internos y no salen aquí. El QR lleva a la web de la tienda.
        var marca  = Colors.Blue.Darken2;
        var suave  = Colors.Blue.Lighten5;
        var borde  = Colors.Grey.Lighten2;
        var gris   = Colors.Grey.Darken1;

        var nombre = config.GetValueOrDefault("empresa_nombre",    "CellShop");
        var cif    = config.GetValueOrDefault("empresa_cif",       "");
        var direc  = config.GetValueOrDefault("empresa_direccion", "");
        var cp     = config.GetValueOrDefault("empresa_cp",        "");
        var ciudad = config.GetValueOrDefault("empresa_ciudad",    "");
        var tel    = config.GetValueOrDefault("empresa_telefono",  "");
        var email  = config.GetValueOrDefault("empresa_email",     "");
        var lineaDireccion = string.Join(" · ", new[] { direc, $"{cp} {ciudad}".Trim() }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var lineaTel       = string.IsNullOrEmpty(tel) ? "" : T($"Tel: {tel}");
        var lineaContacto  = string.Join(" · ", new[]
        {
            email, string.IsNullOrEmpty(cif) ? "" : EtiquetaCif(config, cif)
        }.Where(x => !string.IsNullOrWhiteSpace(x)));

        var equipo = $"{rep.Marca} {rep.Modelo}".Trim();
        var conDetalles = rep.Detalles.Any();
        // Mientras la orden no se cierra no hay total guardado: se suman los repuestos y servicios
        var totalDetalles = rep.Total ?? (conDetalles ? rep.Detalles.Sum(d => d.Subtotal) : (decimal?)null);

        // Web de la tienda (Empresa → Web): sale en el pie, junto al teléfono
        var (web, webCorta) = WebTienda(config);

        IContainer Tarjeta(IContainer c) => c.Border(1).BorderColor(borde).Padding(10);
        void Titulo(ColumnDescriptor c, string texto) =>
            c.Item().PaddingBottom(4).Text(texto).Bold().FontSize(10).FontColor(marca).LetterSpacing(0.04f);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(PageSizes.A4);
                page.Margin(1.1f, Unit.Centimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(11).FontColor(Colors.Grey.Darken4));

                // ── Cabecera: tienda a un lado, número de orden destacado al otro ──
                page.Header().Column(h =>
                {
                    h.Item().Row(row =>
                    {
                        if (logo != null)
                        {
                            row.ConstantItem(38, Unit.Millimetre).Height(25, Unit.Millimetre).AlignMiddle().Image(logo).FitArea();
                            row.ConstantItem(10);
                        }
                        row.RelativeItem().AlignMiddle().Column(c =>
                        {
                            c.Item().Text(nombre).Bold().FontSize(22).FontColor(marca);
                            if (lineaDireccion.Length > 0) c.Item().Text(lineaDireccion).FontSize(9.5f).FontColor(gris);
                            if (lineaTel.Length > 0)       c.Item().Text(lineaTel).FontSize(10.5f).Bold().FontColor(Colors.Grey.Darken3);
                            if (lineaContacto.Length > 0)  c.Item().Text(lineaContacto).FontSize(9.5f).FontColor(gris);
                        });
                        row.ConstantItem(72, Unit.Millimetre).Background(marca).PaddingVertical(10).PaddingHorizontal(12).Column(c =>
                        {
                            c.Item().Text(T("ORDEN DE REPARACIÓN")).Bold().FontSize(10).FontColor(Colors.White).LetterSpacing(0.05f);
                            c.Item().Text(rep.NumeroOrden).Bold().FontSize(26).FontColor(Colors.White);
                            c.Item().Text(T($"Fecha: {rep.FechaRecepcion:dd/MM/yyyy}")).FontSize(10.5f).FontColor(Colors.Blue.Lighten4);
                        });
                    });
                    h.Item().PaddingTop(10).PaddingBottom(10).LineHorizontal(1.5f).LineColor(marca);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(8);

                    // ── Cliente y equipo, uno al lado del otro ──
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Element(Tarjeta).Column(c =>
                        {
                            Titulo(c, T("CLIENTE"));
                            c.Item().Text(rep.ClienteNombreCompleto ?? "").Bold().FontSize(14.5f);
                            if (!string.IsNullOrEmpty(rep.ClienteTelefono)) c.Item().Text(T($"Tel: {rep.ClienteTelefono}"));
                            if (!string.IsNullOrEmpty(rep.ClienteEmail))    c.Item().Text(rep.ClienteEmail).FontColor(gris);
                        });
                        r.ConstantItem(14);
                        r.RelativeItem().Element(Tarjeta).Column(c =>
                        {
                            Titulo(c, T("DISPOSITIVO"));
                            c.Item().Text(equipo.Length > 0 ? equipo : T(rep.Dispositivo)).Bold().FontSize(14.5f);
                            if (equipo.Length > 0) c.Item().Text(T(rep.Dispositivo));
                            if (!string.IsNullOrEmpty(rep.Imei)) c.Item().Text(T($"IMEI/S/N: {rep.Imei}")).FontColor(gris);
                        });
                    });

                    // ── Lo que más le importa al cliente: fechas y precio ──
                    col.Item().Background(suave).Padding(11).Row(r =>
                    {
                        void Dato(RowDescriptor row, string etiqueta, string valor, bool destacado = false) =>
                            row.RelativeItem().Column(c =>
                            {
                                c.Item().Text(etiqueta).FontSize(10).FontColor(gris);
                                c.Item().Text(valor).Bold().FontSize(destacado ? 20 : 15.5f).FontColor(destacado ? marca : Colors.Grey.Darken4);
                            });

                        Dato(r, T("Fecha de entrada"), rep.FechaRecepcion.ToString("dd/MM/yyyy"));
                        Dato(r, T("Entrega estimada"), rep.FechaEstimadaEntrega?.ToString("dd/MM/yyyy") ?? T("Por confirmar"));
                        if (conDetalles && totalDetalles.HasValue)
                            Dato(r, T("TOTAL (IVA incl.):").TrimEnd(':'), $"{totalDetalles:N2} €", true);
                        else if (rep.PrecioEstimado.HasValue)
                            Dato(r, T("Presupuesto estimado:").TrimEnd(':'), $"{rep.PrecioEstimado:N2} €", true);
                        else
                            Dato(r, T("Presupuesto estimado:").TrimEnd(':'), T("Pendiente de diagnóstico"));
                    });

                    // ── Avería indicada por el cliente ──
                    col.Item().Element(Tarjeta).Column(c =>
                    {
                        Titulo(c, T("DESCRIPCIÓN DE LA FALLA"));
                        c.Item().Text(rep.DescripcionFalla).FontSize(13);
                        if (!string.IsNullOrEmpty(rep.ObservacionesTecnico))
                        {
                            c.Item().PaddingTop(8);
                            Titulo(c, T("OBSERVACIONES DEL TÉCNICO"));
                            c.Item().Text(rep.ObservacionesTecnico);
                        }
                    });

                    // ── Cómo llega el equipo: comprobaciones en fichas, daños y accesorios ──
                    if (!rep.EstadoEntrada.EstaVacio)
                    {
                        var ee = rep.EstadoEntrada;
                        col.Item().Element(Tarjeta).Column(c =>
                        {
                            Titulo(c, T("ESTADO DEL EQUIPO A LA ENTRADA"));
                            var fichas = EstadoEntrada.Pruebas
                                .Where(pr => ee.Checklist.ContainsKey(pr.Clave))
                                .Select(pr => (Texto: T(pr.Texto), Clave: pr.Clave, Valor: ee.Checklist[pr.Clave]))
                                .ToList();
                            if (ee.Checklist.TryGetValue(EstadoEntrada.ClaveMojado, out var moj))
                                fichas.Add((T("¿Mojado?"), EstadoEntrada.ClaveMojado, moj));

                            if (fichas.Count > 0)
                            {
                                c.Item().Table(t =>
                                {
                                    t.ColumnsDefinition(cd => { cd.RelativeColumn(); cd.RelativeColumn(); cd.RelativeColumn(); });
                                    foreach (var f in fichas)
                                    {
                                        // Mojado: "sí" es lo malo
                                        var malo  = f.Clave == EstadoEntrada.ClaveMojado ? f.Valor == "si" : f.Valor == "ko";
                                        var bueno = f.Clave == EstadoEntrada.ClaveMojado ? f.Valor == "no" : f.Valor == "ok";
                                        var (fondo, color) = malo ? (Colors.Red.Lighten5, Colors.Red.Darken3)
                                                           : bueno ? (Colors.Green.Lighten5, Colors.Green.Darken3)
                                                           : (Colors.Grey.Lighten4, Colors.Grey.Darken2);
                                        t.Cell().Padding(2).Background(fondo).PaddingVertical(3).PaddingHorizontal(7).Row(fr =>
                                        {
                                            fr.RelativeItem().Text(f.Texto).FontSize(10);
                                            fr.AutoItem().Text(T(EstadoEntrada.TextoResultado(f.Clave, f.Valor))).Bold().FontSize(10).FontColor(color);
                                        });
                                    }
                                });
                            }
                            else
                                c.Item().Text(T("No realizadas")).FontSize(10.5f).FontColor(gris);

                            c.Item().PaddingTop(8).Row(rr =>
                            {
                                rr.RelativeItem().Text(tx =>
                                {
                                    tx.Span(T("Daños previos") + ": ").Bold().FontSize(10.5f);
                                    tx.Span(TextoDanos(ee)).FontSize(10.5f);
                                });
                                rr.ConstantItem(10);
                                rr.RelativeItem().Text(tx =>
                                {
                                    tx.Span(T("Accesorios entregados") + ": ").Bold().FontSize(10.5f);
                                    tx.Span(TextoAccesorios(ee)).FontSize(10.5f);
                                });
                            });
                        });
                    }

                    // ── Repuestos y servicios con importes (el total sale grande en la banda de arriba) ──
                    if (conDetalles)
                    {
                        col.Item().Column(c =>
                        {
                            c.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.RelativeColumn(5); cols.RelativeColumn(1);
                                    cols.RelativeColumn(2); cols.RelativeColumn(2);
                                });
                                table.Header(header =>
                                {
                                    IContainer H(IContainer x) => x.Background(marca).PaddingVertical(7).PaddingHorizontal(8)
                                        .DefaultTextStyle(st => st.FontColor(Colors.White).Bold().FontSize(10.5f));
                                    header.Cell().Element(H).Text(T("Repuesto / Servicio"));
                                    header.Cell().Element(H).AlignCenter().Text(T("Cant."));
                                    header.Cell().Element(H).AlignRight().Text(T("Precio unit."));
                                    header.Cell().Element(H).AlignRight().Text(T("Subtotal"));
                                });
                                var par = false;
                                foreach (var d in rep.Detalles)
                                {
                                    var bg = par ? Colors.Grey.Lighten4 : Colors.White;
                                    par = !par;
                                    IContainer R(IContainer x) => x.Background(bg).PaddingVertical(4).PaddingHorizontal(8);
                                    table.Cell().Element(R).Text(d.Descripcion);
                                    table.Cell().Element(R).AlignCenter().Text(d.Cantidad.ToString());
                                    table.Cell().Element(R).AlignRight().Text($"{d.PrecioUnitario:N2} €");
                                    table.Cell().Element(R).AlignRight().Text($"{d.Subtotal:N2} €");
                                }
                            });
                            if (rep.BaseImponible.HasValue)
                                c.Item().PaddingTop(4).AlignRight().Text(tx =>
                                {
                                    tx.Span(T("Base imponible:") + $" {rep.BaseImponible:N2} €   ").FontSize(10.5f).FontColor(gris);
                                    tx.Span(T($"IVA ({rep.PorcentajeIva:0}%):") + $" {rep.ImporteIva:N2} €").FontSize(10.5f).FontColor(gris);
                                });
                        });
                    }

                    // ── QR a la web y firmas: siempre juntos en la misma página ──
                    col.Item().PaddingTop(2).ShowEntire().Row(r =>
                    {
                        if (mostrarQr && web.Length > 0)
                        {
                            r.ConstantItem(84, Unit.Millimetre).Border(1).BorderColor(borde).Padding(5).Row(q =>
                            {
                                q.ConstantItem(20, Unit.Millimetre).Image(GenerarQrPng(web, 170));
                                q.ConstantItem(8);
                                q.RelativeItem().AlignMiddle().Column(c =>
                                {
                                    c.Item().Text(T("Visita nuestra web")).Bold().FontSize(11).FontColor(marca);
                                    c.Item().PaddingTop(1).Text(T("Escanea el código para ver nuestros servicios y pedir cita.")).FontSize(9);
                                    c.Item().PaddingTop(3).Hyperlink(web).Text(webCorta).FontSize(9.5f).Bold();
                                });
                            });
                            r.ConstantItem(14);
                        }
                        r.RelativeItem().AlignBottom().Column(c =>
                        {
                            c.Item().Text(T("Conserva este resguardo: lo necesitarás para recoger tu equipo.")).FontSize(10.5f).FontColor(gris);
                            c.Item().PaddingTop(28).Row(f =>
                            {
                                f.RelativeItem().Column(x =>
                                {
                                    x.Item().LineHorizontal(0.6f).LineColor(Colors.Grey.Medium);
                                    x.Item().AlignCenter().Text(T("Firma del cliente")).FontSize(10).FontColor(gris);
                                });
                                f.ConstantItem(30);
                                f.RelativeItem().Column(x =>
                                {
                                    x.Item().LineHorizontal(0.6f).LineColor(Colors.Grey.Medium);
                                    x.Item().AlignCenter().Text(T("Firma del técnico")).FontSize(10).FontColor(gris);
                                });
                            });
                        });
                    });

                    // ── Condiciones en letra pequeña ──
                    if (!string.IsNullOrEmpty(clausRep) || !string.IsNullOrEmpty(clausRec))
                    {
                        col.Item().ShowEntire().Background(Colors.Grey.Lighten4).Padding(9).Column(c =>
                        {
                            if (!string.IsNullOrEmpty(clausRep))
                            {
                                c.Item().Text(T("CLÁUSULA DE REPARACIÓN")).Bold().FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                                c.Item().PaddingTop(1).Text(clausRep).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                            }
                            if (!string.IsNullOrEmpty(clausRec))
                            {
                                c.Item().PaddingTop(6).Text(T("CONDICIONES DE RECOGIDA")).Bold().FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                                c.Item().PaddingTop(1).Text(clausRec).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                            }
                        });
                    }
                });

                // ── Pie: mensaje de la tienda (con su teléfono) y, al lado, la web ──
                if (!string.IsNullOrEmpty(pie) || webCorta.Length > 0)
                    page.Footer().PaddingTop(8).BorderTop(0.5f).BorderColor(borde).PaddingTop(4).AlignCenter().Text(tx =>
                    {
                        if (!string.IsNullOrEmpty(pie)) tx.Span(pie).FontSize(10.5f).FontColor(gris).Italic();
                        if (!string.IsNullOrEmpty(pie) && webCorta.Length > 0) tx.Span("   ·   ").FontSize(10.5f).FontColor(gris);
                        if (webCorta.Length > 0) tx.Hyperlink(webCorta, web).FontSize(10.5f).Bold().FontColor(marca);
                    });
            });
        }).GeneratePdf();
    }

    private byte[] GenerarOrdenReparacionTermica(
        Dictionary<string, string> config, ReparacionDto rep, float anchoPapelMm,
        string clausRep, string clausRec, bool mostrarQr, string pie, byte[]? logo)
    {
        var empresaNombre = config.GetValueOrDefault("empresa_nombre",   "CellShop");
        var empresaTel    = config.GetValueOrDefault("empresa_telefono", "");
        var empresaEmail  = config.GetValueOrDefault("empresa_email",    "");
        float fs    = anchoPapelMm >= 70 ? 8f : 7f;
        float fsBig = fs + 2;
        float fsMed = fs + 1;
        float fsTiny= Math.Max(6f, fs - 1);
        var urlPublicaRT = config.GetValueOrDefault("empresa_url_publica", "").TrimEnd('/');
        var (webRT, webRTCorta) = WebTienda(config);
        // El QR lleva a la web de la tienda; sin web, al seguimiento o al número de orden
        var qrContentRT  = webRT.Length > 0 ? webRT
            : !string.IsNullOrEmpty(urlPublicaRT)
                ? $"{urlPublicaRT}/portal/reparacion/{rep.Id}?t={_enlaces.Crear(EnlacesPublicos.Reparacion, rep.Id)}"
                : rep.NumeroOrden;
        byte[]? qrPng = mostrarQr ? GenerarQrPng(qrContentRT, 160) : null;

        float altoRepMm = 95f
            + (logo != null ? 14f : 0f)
            + (!string.IsNullOrEmpty(empresaTel) ? 4f : 0f)
            + (!string.IsNullOrEmpty(empresaEmail) ? 4f : 0f)
            + (!string.IsNullOrEmpty(rep.Imei) ? 4f : 0f)
            + (!string.IsNullOrEmpty(rep.TecnicoAsignado) ? 4f : 0f)
            + (rep.FechaEstimadaEntrega.HasValue ? 4f : 0f)
            + (!string.IsNullOrEmpty(rep.ObservacionesTecnico) ? 12f : 0f)
            + (rep.EstadoEntrada.EstaVacio ? 0f
                : 14f + LineasChecklist(rep.EstadoEntrada).Count() * 3.5f
                  + (TextoDanos(rep.EstadoEntrada).Length + TextoAccesorios(rep.EstadoEntrada).Length) / 40f * 3.5f)
            + rep.Detalles.Count * 7f
            + 22f
            + (mostrarQr ? 35f : 0f)
            + (!string.IsNullOrEmpty(clausRep) ? Math.Min(clausRep.Length / 45f * 4f, 60f) : 0f)
            + (!string.IsNullOrEmpty(clausRec) ? Math.Min(clausRec.Length / 45f * 4f, 60f) : 0f)
            + (!string.IsNullOrEmpty(pie) ? 12f : 0f)
            + 12f;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(anchoPapelMm, altoRepMm, Unit.Millimetre);
                page.Margin(3, Unit.Millimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(fs));

                page.Content().Column(col =>
                {
                    // Logo
                    if (logo != null)
                    {
                        col.Item().AlignCenter()
                           .Width(Math.Min(anchoPapelMm * 0.4f, 22), Unit.Millimetre)
                           .Image(logo);
                        col.Item().PaddingBottom(2);
                    }

                    col.Item().AlignCenter().Text(empresaNombre).Bold().FontSize(fsBig);
                    if (!string.IsNullOrEmpty(empresaTel))
                        col.Item().AlignCenter().Text(empresaTel).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(empresaEmail))
                        col.Item().AlignCenter().Text(empresaEmail).FontSize(fsTiny);

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                    col.Item().AlignCenter().Text(T("ORDEN DE REPARACIÓN")).Bold().FontSize(fsMed);
                    col.Item().AlignCenter().Text(rep.NumeroOrden).Bold().FontSize(fsBig);
                    col.Item().AlignCenter().Text(rep.FechaRecepcion.ToString("dd/MM/yyyy  HH:mm")).FontSize(fsTiny);

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                    col.Item().Text(T("CLIENTE")).Bold().FontSize(fs);
                    col.Item().Text(rep.ClienteNombreCompleto ?? "").FontSize(fs);
                    if (!string.IsNullOrEmpty(rep.ClienteTelefono))
                        col.Item().Text(T($"Tel: {rep.ClienteTelefono}")).FontSize(fsTiny).FontColor(Colors.Grey.Darken1);
                    if (!string.IsNullOrEmpty(rep.ClienteEmail))
                        col.Item().Text(rep.ClienteEmail).FontSize(fsTiny).FontColor(Colors.Grey.Darken1);

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                    col.Item().Text(T("DISPOSITIVO")).Bold().FontSize(fs);
                    col.Item().Text($"{rep.Dispositivo} {rep.Marca} {rep.Modelo}".Trim()).FontSize(fs);
                    if (!string.IsNullOrEmpty(rep.Imei))
                        col.Item().Text(T($"IMEI/S/N: {rep.Imei}")).FontSize(fsTiny);
                    col.Item().Text(T($"Estado: {EstadoLabel(rep.Estado)}  |  Prio: {PrioridadLabel(rep.Prioridad)}")).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(rep.TecnicoAsignado))
                        col.Item().Text(T($"Técnico: {rep.TecnicoAsignado}")).FontSize(fsTiny);
                    if (rep.FechaEstimadaEntrega.HasValue)
                        col.Item().Text(T($"Entrega est.: {rep.FechaEstimadaEntrega:dd/MM/yyyy}")).FontSize(fsTiny);

                    if (!rep.EstadoEntrada.EstaVacio)
                    {
                        var ee = rep.EstadoEntrada;
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(T("ESTADO A LA ENTRADA")).Bold().FontSize(fs);
                        foreach (var linea in LineasChecklist(ee))
                            col.Item().Text(linea).FontSize(fsTiny);
                        col.Item().Text(T($"Daños: {TextoDanos(ee)}")).FontSize(fsTiny);
                        col.Item().Text(T($"Accesorios: {TextoAccesorios(ee)}")).FontSize(fsTiny);
                    }

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                    col.Item().Text(T("DESCRIPCIÓN")).Bold().FontSize(fs);
                    col.Item().Text(rep.DescripcionFalla).FontSize(fs);
                    if (!string.IsNullOrEmpty(rep.ObservacionesTecnico))
                    {
                        col.Item().PaddingTop(2).Text(T("OBS. TÉCNICO")).Bold().FontSize(fsTiny);
                        col.Item().Text(rep.ObservacionesTecnico).FontSize(fsTiny);
                    }

                    // Repuestos
                    if (rep.Detalles.Any())
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(T("REPUESTOS / SERVICIOS")).Bold().FontSize(fs);
                        foreach (var d in rep.Detalles)
                        {
                            col.Item().Row(r =>
                            {
                                r.RelativeItem().Text($"{d.Descripcion} ×{d.Cantidad}").FontSize(fsTiny);
                                r.AutoItem().AlignRight().Text($"{d.Subtotal:F2} €").FontSize(fsTiny);
                            });
                        }
                        col.Item().PaddingVertical(1).LineHorizontal(0.5f).LineColor(Colors.Black);
                        if (rep.BaseImponible.HasValue)
                        {
                            col.Item().Row(r =>
                            {
                                r.RelativeItem().Text(T("Base:")).FontSize(fsTiny);
                                r.AutoItem().AlignRight().Text($"{rep.BaseImponible:F2} €").FontSize(fsTiny);
                            });
                            col.Item().Row(r =>
                            {
                                r.RelativeItem().Text(T($"IVA {rep.PorcentajeIva:0}%:")).FontSize(fsTiny);
                                r.AutoItem().AlignRight().Text($"{rep.ImporteIva:F2} €").FontSize(fsTiny);
                            });
                        }
                        col.Item().Row(r =>
                        {
                            r.RelativeItem().Text(T("TOTAL:")).Bold().FontSize(fsMed);
                            r.AutoItem().AlignRight().Text($"{(rep.Total ?? rep.Detalles.Sum(d => d.Subtotal)):F2} €").Bold().FontSize(fsMed);
                        });
                    }

                    // Precio / presupuesto (siempre visible si hay valor)
                    if (rep.PrecioEstimado.HasValue && !rep.BaseImponible.HasValue)
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Row(r =>
                        {
                            r.RelativeItem().Text(T("PRESUPUESTO:")).Bold().FontSize(fsMed);
                            r.AutoItem().AlignRight().Text($"{rep.PrecioEstimado:F2} €").Bold().FontSize(fsMed);
                        });
                    }

                    // Firmas
                    col.Item().PaddingTop(10).Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
                            c.Item().AlignCenter().Text(T("Firma cliente")).FontSize(fsTiny).FontColor(Colors.Grey.Darken1);
                        });
                        r.ConstantItem(5, Unit.Millimetre);
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
                            c.Item().AlignCenter().Text(T("Firma técnico")).FontSize(fsTiny).FontColor(Colors.Grey.Darken1);
                        });
                    });

                    // QR
                    if (qrPng != null)
                    {
                        if (webRT.Length > 0) col.Item().PaddingTop(4).AlignCenter().Text(T("Visita nuestra web")).Bold().FontSize(fs);
                        col.Item().PaddingTop(webRT.Length > 0 ? 2 : 5).AlignCenter().Width(22, Unit.Millimetre).Image(qrPng);
                        col.Item().AlignCenter().Text(webRT.Length > 0 ? webRTCorta : rep.NumeroOrden).FontSize(fsTiny);
                    }

                    // Cláusulas
                    if (!string.IsNullOrEmpty(clausRep))
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(clausRep).FontSize(fsTiny).FontColor(Colors.Grey.Darken1).Italic();
                    }
                    if (!string.IsNullOrEmpty(clausRec))
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(clausRec).FontSize(fsTiny).FontColor(Colors.Grey.Darken1).Italic();
                    }
                    if (!string.IsNullOrEmpty(pie))
                    {
                        col.Item().PaddingTop(3).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().AlignCenter().Text(pie).FontSize(fsTiny).FontColor(Colors.Grey.Darken1).Italic();
                    }
                });
            });
        }).GeneratePdf();
    }

    // ════════════════════════════════════════════════════════════════
    // TICKET DE VENTA
    // ════════════════════════════════════════════════════════════════

    public async Task<byte[]> GenerarTicketVentaPdfAsync(VentaDto venta, string? formatoOverride = null)
    {
        var config  = await GetConfigAsync();
        Textos.Usar(config);   // textos y formato en el idioma de la empresa
        var formato = formatoOverride ?? config.GetValueOrDefault("ticket_formato", "a4");
        var pie     = config.GetValueOrDefault("factura_pie_texto", "");
        var logo    = await GetLogoAsync(config);

        // Ventas de mostrador (cafetería): el cliente genérico no se imprime
        if (config.GetValueOrDefault("cliente_mostrador_id", "") == venta.ClienteId.ToString())
        {
            venta.ClienteNombre    = null;
            venta.ClienteApellidos = null;
        }

        // Ventas del TPV de cafetería: ticket con el diseño del TPV (servicio, desglose de TVA, propina, cobro y cambio)
        var esCafe = !string.IsNullOrEmpty(venta.Consumo);
        return formato switch
        {
            "ticket_80mm" when esCafe => GenerarTicketCafeTermica(config, venta, 80f, pie, logo),
            "ticket_58mm" when esCafe => GenerarTicketCafeTermica(config, venta, 58f, pie, logo),
            "ticket_80mm" => GenerarTicketVentaTermica(config, venta, 80f, pie, logo),
            "ticket_58mm" => GenerarTicketVentaTermica(config, venta, 58f, pie, logo),
            _             => GenerarTicketVentaA4(config, venta, pie, logo)
        };
    }

    /// <summary>
    /// Ticket térmico del TPV de cafetería, igual que el de la app: cabecera con los identificadores fiscales,
    /// nº y hora, dónde se sirve, líneas (opciones debajo), tabla de TVA, total, propina aparte y cobro con el cambio.
    /// </summary>
    private byte[] GenerarTicketCafeTermica(Dictionary<string, string> config, VentaDto venta,
        float anchoPapelMm, string pie, byte[]? logo)
    {
        var mon     = Monedas.De(config).Simbolo;
        string D(decimal d) => Textos.Rtl ? $"\u2066{d:N2} {mon}\u2069" : $"{d:N2} {mon}";
        var nombre  = config.GetValueOrDefault("empresa_nombre", "CellShop");
        var direc   = config.GetValueOrDefault("empresa_direccion", "").Trim();
        var ciudad  = config.GetValueOrDefault("empresa_ciudad", "").Trim();
        var tel     = config.GetValueOrDefault("empresa_telefono", "").Trim();
        var nif     = config.GetValueOrDefault("empresa_cif", "").Trim();
        var etiq    = PerfilPais.EtiquetaFiscal(config.GetValueOrDefault("empresa_pais"));
        var ids     = string.Join(" · ", new[] { nif.Length > 0 ? $"{etiq}: {nif}" : "", PerfilPais.OtrosIdentificadores(config) }.Where(x => x.Length > 0));
        var servido = venta.Consumo switch
        {
            "llevar" => T("Para llevar"),
            "mesa"   => string.IsNullOrWhiteSpace(venta.Mesa) ? T("En mesa") : venta.Mesa!,
            _        => string.IsNullOrWhiteSpace(venta.Mesa) ? T("En la barra") : venta.Mesa!,
        };
        var propina = venta.Propina ?? 0;
        var metodo  = string.IsNullOrWhiteSpace(venta.MetodoPago) ? "" : T(venta.MetodoPago);
        if (metodo.Length > 0) metodo = char.ToUpper(metodo[0]) + metodo[1..];
        var cambio  = venta.Entregado is decimal ent ? ent - venta.Total - propina : 0;

        float fs = anchoPapelMm >= 70 ? 8.5f : 7.5f, fsP = fs - 1.5f, fsG = fs + 3.5f;
        var gris = Colors.Grey.Darken2;

        // «Café crème (Avoine, Peu sucré)» → nombre arriba y opciones debajo (si el nombre del producto ya lleva paréntesis, se respeta)
        static (string Nombre, string? Opciones) Partir(VentaDetalleDto l)
        {
            var d = l.Descripcion;
            var n = l.ProductoNombre;
            if (!string.IsNullOrEmpty(n) && d.Length > n.Length + 3 && d.StartsWith(n + " (", StringComparison.Ordinal) && d.EndsWith(')'))
                return (n, d[(n.Length + 2)..^1]);
            return (d, null);
        }

        var urlPub = config.GetValueOrDefault("empresa_url_publica", "").TrimEnd('/');
        float alto = 50f + (logo != null ? 16f : 0f) + (direc.Length > 0 || ciudad.Length > 0 ? 4f : 0f) + (tel.Length > 0 ? 4f : 0f)
                   + (ids.Length > 0 ? 8f : 0f) + venta.Detalles.Sum(d => Partir(d).Opciones != null ? 8.5f : 5f)
                   + (propina > 0 ? 5f : 0f) + (venta.Entregado != null ? 4.5f : 0f) + (venta.NumeroFactura != null ? 4f : 0f)
                   + (urlPub.Length > 0 ? 30f : 0f) + 10f;

        void Raya(ColumnDescriptor c) => c.Item().PaddingVertical(2).LineHorizontal(0.6f).LineColor(Colors.Grey.Medium);
        void Fila(ColumnDescriptor c, string izq, string der, float tam, bool negrita = false, string? color = null)
        {
            c.Item().Row(r =>
            {
                var a = r.RelativeItem().Text(izq).FontSize(tam);
                var b = r.AutoItem().AlignRight().Text(der).FontSize(tam);
                if (negrita) { a.Bold(); b.Bold(); }
                if (color != null) { a.FontColor(color); b.FontColor(color); }
            });
        }

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(anchoPapelMm, alto, Unit.Millimetre);
                page.Margin(3.5f, Unit.Millimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(fs));

                page.Content().Column(col =>
                {
                    if (logo != null)
                        col.Item().PaddingBottom(2).AlignCenter().Width(Math.Min(anchoPapelMm * 0.35f, 20), Unit.Millimetre).Image(logo);
                    col.Item().AlignCenter().Text(nombre).Bold().FontSize(fsG);
                    if (direc.Length > 0 || ciudad.Length > 0)
                        col.Item().AlignCenter().Text(string.Join(", ", new[] { direc, ciudad }.Where(x => x.Length > 0))).FontSize(fsP);
                    if (tel.Length > 0) col.Item().AlignCenter().Text(Textos.F("Tel.: {0}", tel)).FontSize(fsP);
                    if (ids.Length > 0) col.Item().AlignCenter().Text(ids).FontSize(fsP);

                    Raya(col);
                    Fila(col, Textos.F("Nº {0}", venta.NumeroVenta), venta.Fecha.ToString("dd/MM/yyyy HH:mm"), fs);
                    Fila(col, T("Servido"), servido, fs, negrita: true);
                    Raya(col);

                    foreach (var d in venta.Detalles)
                    {
                        var (n, ops) = Partir(d);
                        var importe = d.ImporteConIva ?? Math.Round(d.Subtotal * (1 + venta.PorcentajeIva / 100), 2);
                        Fila(col, $"{d.Cantidad:0.##} × {n}", D(importe), fs);
                        if (ops != null) col.Item().PaddingLeft(4, Unit.Millimetre).Text(ops).FontSize(fsP).FontColor(gris);
                    }

                    Raya(col);
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(0.8f); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); });
                        foreach (var h in new[] { T("Tipo IVA"), T("Base"), T("IVA"), "TTC" })
                            t.Cell().AlignRight().Text(h).FontSize(fsP).Bold();
                        t.Cell().AlignRight().Text($"{venta.PorcentajeIva:0.##} %").FontSize(fsP);
                        t.Cell().AlignRight().Text(D(venta.BaseImponible)).FontSize(fsP);
                        t.Cell().AlignRight().Text(D(venta.ImporteIva)).FontSize(fsP);
                        t.Cell().AlignRight().Text(D(venta.Total)).FontSize(fsP);
                    });
                    col.Item().PaddingTop(2);
                    Fila(col, T("Total sin IVA"), D(venta.BaseImponible), fs, color: gris);
                    Fila(col, T("IVA"), D(venta.ImporteIva), fs, color: gris);
                    col.Item().PaddingTop(1);
                    Fila(col, T("TOTAL CON IVA"), D(venta.Total), fsG - 1, negrita: true);
                    if (propina > 0) Fila(col, T("Propina (sin IVA)"), D(propina), fs);

                    Raya(col);
                    if (metodo.Length > 0)
                        Fila(col, metodo + (string.IsNullOrEmpty(venta.ReferenciaPago) ? "" : " · " + venta.ReferenciaPago), D(venta.Total + propina), fs, negrita: true);
                    if (venta.Entregado is decimal entregado)
                        Fila(col, Textos.F("Entregado {0}", D(entregado)), Textos.F("Cambio {0}", D(Math.Max(0, cambio))), fsP, color: gris);
                    if (!string.IsNullOrEmpty(venta.NumeroFactura))
                        col.Item().Text(Textos.F("Factura: {0}", venta.NumeroFactura)).FontSize(fsP).FontColor(gris);

                    Raya(col);
                    col.Item().AlignCenter().Text(string.IsNullOrWhiteSpace(pie) ? T("Gracias por su visita") : pie).FontSize(fsP).Italic();

                    if (urlPub.Length > 0)
                    {
                        var qr = $"{urlPub}/api/ventas/{venta.Id}/pdf?t={_enlaces.Crear(EnlacesPublicos.Venta, venta.Id)}";
                        col.Item().PaddingTop(3).AlignCenter().Width(20, Unit.Millimetre).Image(GenerarQrPng(qr, 120));
                        col.Item().AlignCenter().Text(T("Ver ticket digital")).FontSize(fsP);
                    }
                });
            });
        }).GeneratePdf();
    }

    /// <summary>Web de la tienda (Empresa → Web) con https:// delante y una versión corta para imprimir.</summary>
    private static (string Web, string Corta) WebTienda(Dictionary<string, string> config)
    {
        var web = config.GetValueOrDefault("empresa_web", "").Trim();
        if (web.Length > 0 && !web.Contains("://")) web = "https://" + web;
        var corta = web.Length == 0 ? "" : web[(web.IndexOf("://") + 3)..].TrimEnd('/');
        return (web, corta);
    }

    private byte[] GenerarTicketVentaA4(
        Dictionary<string, string> config, VentaDto venta, string pie, byte[]? logo)
    {
        var mon = Monedas.De(config).Simbolo;
        // Mismo estilo que el resguardo de reparación: número y total se ven de un vistazo,
        // y un QR lleva a la web de la tienda.
        var marca = Colors.Blue.Darken2;
        var suave = Colors.Blue.Lighten5;
        var borde = Colors.Grey.Lighten2;
        var gris  = Colors.Grey.Darken1;

        var nombre = config.GetValueOrDefault("empresa_nombre",    "CellShop");
        var cif    = config.GetValueOrDefault("empresa_cif",       "");
        var direc  = config.GetValueOrDefault("empresa_direccion", "");
        var cp     = config.GetValueOrDefault("empresa_cp",        "");
        var ciudad = config.GetValueOrDefault("empresa_ciudad",    "");
        var tel    = config.GetValueOrDefault("empresa_telefono",  "");
        var email  = config.GetValueOrDefault("empresa_email",     "");
        var lineaDireccion = string.Join(" · ", new[] { direc, $"{cp} {ciudad}".Trim() }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var lineaTel       = string.IsNullOrEmpty(tel) ? "" : T($"Tel: {tel}");
        var lineaContacto  = string.Join(" · ", new[] { email, string.IsNullOrEmpty(cif) ? "" : EtiquetaCif(config, cif) }
                                .Where(x => !string.IsNullOrWhiteSpace(x)));

        var (web, webCorta) = WebTienda(config);
        var mostrarQr = config.GetValueOrDefault("ticket_mostrar_qr", "true").Equals("true", StringComparison.OrdinalIgnoreCase);
        var conQrWeb  = mostrarQr && web.Length > 0;
        var urlPublica = config.GetValueOrDefault("empresa_url_publica", "").TrimEnd('/');
        var urlDigital = string.IsNullOrEmpty(urlPublica) ? null
            : $"{urlPublica}/api/ventas/{venta.Id}/pdf?t={_enlaces.Crear(EnlacesPublicos.Venta, venta.Id)}";

        IContainer Tarjeta(IContainer c) => c.Border(1).BorderColor(borde).Padding(10);
        void Titulo(ColumnDescriptor c, string texto) =>
            c.Item().PaddingBottom(4).Text(texto).Bold().FontSize(10).FontColor(marca).LetterSpacing(0.04f);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(PageSizes.A4);
                page.Margin(1.2f, Unit.Centimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(11).FontColor(Colors.Grey.Darken4));

                // ── Cabecera: tienda a un lado, número de ticket destacado al otro ──
                page.Header().Column(h =>
                {
                    h.Item().Row(row =>
                    {
                        if (logo != null)
                        {
                            row.ConstantItem(38, Unit.Millimetre).Height(25, Unit.Millimetre).AlignMiddle().Image(logo).FitArea();
                            row.ConstantItem(10);
                        }
                        row.RelativeItem().AlignMiddle().Column(c =>
                        {
                            c.Item().Text(nombre).Bold().FontSize(22).FontColor(marca);
                            if (lineaDireccion.Length > 0) c.Item().Text(lineaDireccion).FontSize(9.5f).FontColor(gris);
                            if (lineaTel.Length > 0)       c.Item().Text(lineaTel).FontSize(10.5f).Bold().FontColor(Colors.Grey.Darken3);
                            if (lineaContacto.Length > 0)  c.Item().Text(lineaContacto).FontSize(9.5f).FontColor(gris);
                        });
                        row.ConstantItem(72, Unit.Millimetre).Background(marca).PaddingVertical(10).PaddingHorizontal(12).Column(c =>
                        {
                            c.Item().Text(T("TICKET DE VENTA")).Bold().FontSize(10).FontColor(Colors.White).LetterSpacing(0.05f);
                            c.Item().Text(venta.NumeroVenta).Bold().FontSize(24).FontColor(Colors.White);
                            c.Item().Text(T($"Fecha: {venta.Fecha:dd/MM/yyyy HH:mm}")).FontSize(10.5f).FontColor(Colors.Blue.Lighten4);
                        });
                    });
                    h.Item().PaddingTop(10).PaddingBottom(10).LineHorizontal(1.5f).LineColor(marca);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(11);

                    // ── Cliente y pago ──
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Element(Tarjeta).Column(c =>
                        {
                            Titulo(c, T("CLIENTE"));
                            c.Item().Text(string.IsNullOrWhiteSpace(venta.ClienteNombreCompleto) ? "—" : venta.ClienteNombreCompleto).Bold().FontSize(13.5f);
                            if (!string.IsNullOrEmpty(venta.ClienteNif))   c.Item().Text(T($"NIF: {venta.ClienteNif}"));
                            if (!string.IsNullOrEmpty(venta.ClienteEmail)) c.Item().Text(venta.ClienteEmail).FontColor(gris);
                        });
                        r.ConstantItem(14);
                        r.RelativeItem().Element(Tarjeta).Column(c =>
                        {
                            Titulo(c, T("Método de pago:").TrimEnd(':').ToUpperInvariant());
                            var pago = T(string.IsNullOrWhiteSpace(venta.MetodoPago) ? "—" : venta.MetodoPago);
                            c.Item().Text(char.ToUpper(pago[0]) + pago[1..]).Bold().FontSize(13.5f);
                            if (!string.IsNullOrEmpty(venta.NumeroFactura)) c.Item().Text(T($"Factura: {venta.NumeroFactura}"));
                        });
                    });

                    // ── Artículos ──
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(5); cols.RelativeColumn(1);
                            cols.RelativeColumn(2); cols.RelativeColumn(2);
                        });
                        table.Header(header =>
                        {
                            IContainer H(IContainer x) => x.Background(marca).PaddingVertical(7).PaddingHorizontal(8)
                                .DefaultTextStyle(st => st.FontColor(Colors.White).Bold().FontSize(10.5f));
                            header.Cell().Element(H).Text(T("Descripción"));
                            header.Cell().Element(H).AlignCenter().Text(T("Cant."));
                            header.Cell().Element(H).AlignRight().Text(T("Precio unit."));
                            header.Cell().Element(H).AlignRight().Text(T("Subtotal"));
                        });
                        var par = false;
                        foreach (var d in venta.Detalles)
                        {
                            var bg = par ? Colors.Grey.Lighten4 : Colors.White;
                            par = !par;
                            IContainer R(IContainer x) => x.Background(bg).BorderBottom(0.5f).BorderColor(borde).PaddingVertical(6).PaddingHorizontal(8);
                            table.Cell().Element(R).Text(d.Descripcion);
                            table.Cell().Element(R).AlignCenter().Text(d.Cantidad.ToString());
                            table.Cell().Element(R).AlignRight().Text($"{d.PrecioUnitario:N2} {mon}");
                            table.Cell().Element(R).AlignRight().Text($"{d.Subtotal:N2} {mon}").Bold();
                        }
                    });

                    // ── Totales: desglose y total grande ──
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().AlignBottom().Column(c =>
                        {
                            if (!string.IsNullOrEmpty(venta.Observaciones))
                                c.Item().Text(T($"Observaciones: {venta.Observaciones}")).FontSize(10).FontColor(gris).Italic();
                        });
                        r.ConstantItem(14);
                        r.ConstantItem(82, Unit.Millimetre).Column(c =>
                        {
                            void Linea(string etiqueta, string valor) => c.Item().PaddingVertical(2).PaddingHorizontal(10).Row(l =>
                            {
                                l.RelativeItem().Text(etiqueta).FontColor(gris);
                                l.AutoItem().Text(valor);
                            });
                            if (venta.Descuento > 0) Linea(T("Descuento:"), $"-{venta.Descuento:N2} {mon}");
                            Linea(T("Base imponible:"), $"{venta.BaseImponible:N2} {mon}");
                            Linea(T($"IVA ({venta.PorcentajeIva:0}%):"), $"{venta.ImporteIva:N2} {mon}");
                            c.Item().PaddingTop(4).Background(suave).PaddingVertical(8).PaddingHorizontal(10).Row(l =>
                            {
                                l.RelativeItem().AlignMiddle().Text(T("TOTAL (IVA incl.):").TrimEnd(':')).Bold().FontSize(12);
                                l.AutoItem().Text($"{venta.Total:N2} {mon}").Bold().FontSize(20).FontColor(marca);
                            });
                        });
                    });

                    // ── Despedida y QR a la web de la tienda (y, si existe, al ticket digital) ──
                    col.Item().PaddingTop(10).ShowEntire().Row(r =>
                    {
                        r.RelativeItem().AlignMiddle().Column(c =>
                        {
                            c.Item().Text(T("Gracias por su compra.")).Bold().FontSize(15).FontColor(marca);
                            if (urlDigital != null)
                            {
                                c.Item().PaddingTop(8).Row(d =>
                                {
                                    d.ConstantItem(20, Unit.Millimetre).Image(GenerarQrPng(urlDigital, 140));
                                    d.ConstantItem(8);
                                    d.RelativeItem().AlignMiddle().Text(T("Ver ticket digital")).FontSize(10).FontColor(gris);
                                });
                            }
                        });
                        if (conQrWeb)
                        {
                            r.ConstantItem(14);
                            r.ConstantItem(92, Unit.Millimetre).Border(1).BorderColor(borde).Padding(10).Row(q =>
                            {
                                q.ConstantItem(30, Unit.Millimetre).Image(GenerarQrPng(web, 180));
                                q.ConstantItem(10);
                                q.RelativeItem().AlignMiddle().Column(c =>
                                {
                                    c.Item().Text(T("Visita nuestra web")).Bold().FontSize(12).FontColor(marca);
                                    c.Item().PaddingTop(2).Text(T("Escanea el código para ver nuestros servicios y pedir cita.")).FontSize(9.5f);
                                    c.Item().PaddingTop(4).Hyperlink(web).Text(webCorta).FontSize(10).Bold();
                                });
                            });
                        }
                    });
                });

                // ── Pie: mensaje de la tienda (con su teléfono) y, al lado, la web ──
                if (!string.IsNullOrEmpty(pie) || webCorta.Length > 0)
                    page.Footer().PaddingTop(8).BorderTop(0.5f).BorderColor(borde).PaddingTop(4).AlignCenter().Text(tx =>
                    {
                        if (!string.IsNullOrEmpty(pie)) tx.Span(pie).FontSize(10.5f).FontColor(gris).Italic();
                        if (!string.IsNullOrEmpty(pie) && webCorta.Length > 0) tx.Span("   ·   ").FontSize(10.5f).FontColor(gris);
                        if (webCorta.Length > 0) tx.Hyperlink(webCorta, web).FontSize(10.5f).Bold().FontColor(marca);
                    });
            });
        }).GeneratePdf();
    }

    /// <summary>Identificador fiscal de la empresa: «ICE: …» en Marruecos, «CIF: …» (traducido) en el resto.</summary>
    private static string EtiquetaCif(Dictionary<string, string> config, string cif) =>
        PerfilPais.EtiquetaFiscal(config.GetValueOrDefault("empresa_pais")) == "ICE" ? $"ICE: {cif}" : T($"CIF: {cif}");

    private byte[] GenerarTicketVentaTermica(
        Dictionary<string, string> config, VentaDto venta,
        float anchoPapelMm, string pie, byte[]? logo)
    {
        var mon = Monedas.De(config).Simbolo;
        var empresaNombre = config.GetValueOrDefault("empresa_nombre",   "CellShop");
        var empresaTel    = config.GetValueOrDefault("empresa_telefono", "");
        var empresaEmail  = config.GetValueOrDefault("empresa_email",    "");
        // El NIF del emisor es obligatorio en la factura simplificada
        var empresaNif    = config.GetValueOrDefault("empresa_cif",      "").Trim();
        // En Marruecos el identificador que va en el ticket es el ICE
        var etiquetaNif   = PerfilPais.EtiquetaFiscal(config.GetValueOrDefault("empresa_pais"));
        var otrosIds      = PerfilPais.OtrosIdentificadores(config);   // IF · RC · TP
        var consumo       = venta.Consumo switch { "llevar" => T("Para llevar"), "mesa" => T("En mesa"), "barra" => T("En la barra"), _ => "" };
        float fs    = anchoPapelMm >= 70 ? 8f : 7f;
        float fsBig = fs + 2;
        float fsMed = fs + 1;
        float fsTiny= Math.Max(6f, fs - 1);

        var urlPubVenta = config.GetValueOrDefault("empresa_url_publica", "").TrimEnd('/');
        var (webV, webVCorta) = WebTienda(config);
        var qrWebV = webV.Length > 0 && config.GetValueOrDefault("ticket_mostrar_qr", "true").Equals("true", StringComparison.OrdinalIgnoreCase);
        float altoVentaMm = 42f
            + (venta.Descuento > 0 ? 4f : 0f)
            + (logo != null ? 14f : 0f)
            + (!string.IsNullOrEmpty(empresaTel) ? 4f : 0f)
            + (!string.IsNullOrEmpty(empresaNif) ? 4f : 0f)
            + (otrosIds.Length > 0 ? 8f : 0f)
            + (consumo.Length > 0 ? 5f : 0f)
            + (!string.IsNullOrEmpty(venta.ReferenciaPago) ? 4f : 0f)
            + (!string.IsNullOrEmpty(empresaEmail) ? 4f : 0f)
            + (!string.IsNullOrEmpty(venta.ClienteNombreCompleto) ? 14f : 0f)
            + venta.Detalles.Count * 7f
            + 22f
            + (!string.IsNullOrEmpty(venta.MetodoPago) ? 4f : 0f)
            + (!string.IsNullOrEmpty(venta.NumeroFactura) ? 4f : 0f)
            + (!string.IsNullOrEmpty(venta.Observaciones) ? 8f : 0f)
            + (!string.IsNullOrEmpty(urlPubVenta) ? 28f : 0f)
            + (qrWebV ? 36f : 0f)
            + (!string.IsNullOrEmpty(pie) ? 12f : 0f)
            + 10f;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(anchoPapelMm, altoVentaMm, Unit.Millimetre);
                page.Margin(3, Unit.Millimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(fs));

                page.Content().Column(col =>
                {
                    if (logo != null)
                    {
                        col.Item().AlignCenter()
                           .Width(Math.Min(anchoPapelMm * 0.4f, 22), Unit.Millimetre)
                           .Image(logo);
                        col.Item().PaddingBottom(2);
                    }

                    col.Item().AlignCenter().Text(empresaNombre).Bold().FontSize(fsBig);
                    if (!string.IsNullOrEmpty(empresaNif))
                        col.Item().AlignCenter().Text($"{etiquetaNif}: {empresaNif}").FontSize(fsTiny);
                    if (otrosIds.Length > 0)
                        col.Item().AlignCenter().Text(otrosIds).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(empresaTel))
                        col.Item().AlignCenter().Text(empresaTel).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(empresaEmail))
                        col.Item().AlignCenter().Text(empresaEmail).FontSize(fsTiny);

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                    col.Item().AlignCenter().Text(T("TICKET DE VENTA")).Bold().FontSize(fsMed);
                    col.Item().AlignCenter().Text(venta.NumeroVenta).Bold().FontSize(fsBig);
                    col.Item().AlignCenter().Text(venta.Fecha.ToString("dd/MM/yyyy  HH:mm")).FontSize(fsTiny);
                    if (consumo.Length > 0)
                        col.Item().AlignCenter().Text(consumo.ToUpper()).Bold().FontSize(fs);

                    if (!string.IsNullOrEmpty(venta.ClienteNombreCompleto))
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(T("CLIENTE")).Bold().FontSize(fs);
                        col.Item().Text(venta.ClienteNombreCompleto).FontSize(fs);
                        if (!string.IsNullOrEmpty(venta.ClienteNif))
                            col.Item().Text(T($"NIF: {venta.ClienteNif}")).FontSize(fsTiny);
                    }

                    col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                    foreach (var d in venta.Detalles)
                    {
                        col.Item().Row(r =>
                        {
                            r.RelativeItem().Text(d.Descripcion).FontSize(fs);
                            r.AutoItem().AlignRight().Text($"{d.ImporteConIva ?? d.Subtotal:F2} {mon}").FontSize(fs);
                        });
                        // Con IVA incluido (cafetería) el precio por unidad es el de la carta
                        var unidad = d.ImporteConIva is decimal conIva && d.Cantidad != 0
                            ? Math.Round(conIva / d.Cantidad, 2) : d.PrecioUnitario;
                        if (d.Cantidad != 1)
                            col.Item().Text($"  {d.Cantidad} × {unidad:F2} {mon}")
                               .FontSize(fsTiny).FontColor(Colors.Grey.Darken1);
                    }

                    col.Item().PaddingVertical(1).LineHorizontal(0.5f).LineColor(Colors.Black);
                    if (venta.Descuento > 0)
                        col.Item().Row(r =>
                        {
                            r.RelativeItem().Text(T("Descuento:")).FontSize(fsTiny);
                            r.AutoItem().AlignRight().Text($"-{venta.Descuento:F2} {mon}").FontSize(fsTiny);
                        });
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Text(T("Base imponible:")).FontSize(fsTiny);
                        r.AutoItem().AlignRight().Text($"{venta.BaseImponible:F2} {mon}").FontSize(fsTiny);
                    });
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Text(T($"IVA {venta.PorcentajeIva:0}%:")).FontSize(fsTiny);
                        r.AutoItem().AlignRight().Text($"{venta.ImporteIva:F2} {mon}").FontSize(fsTiny);
                    });
                    col.Item().PaddingVertical(1).LineHorizontal(0.5f).LineColor(Colors.Black);
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Text(T("TOTAL:")).Bold().FontSize(fsMed);
                        r.AutoItem().AlignRight().Text($"{venta.Total:F2} {mon}").Bold().FontSize(fsMed);
                    });

                    if (!string.IsNullOrEmpty(venta.MetodoPago))
                        col.Item().Text(Textos.F("Pago: {0}", T(venta.MetodoPago))).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(venta.ReferenciaPago))
                        col.Item().Text(Textos.F("Ref. tarjeta: {0}", venta.ReferenciaPago)).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(venta.NumeroFactura))
                        col.Item().Text(T($"Factura: {venta.NumeroFactura}")).FontSize(fsTiny);
                    if (!string.IsNullOrEmpty(venta.Observaciones))
                    {
                        col.Item().PaddingVertical(2).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().Text(venta.Observaciones).FontSize(fsTiny).FontColor(Colors.Grey.Darken1).Italic();
                    }

                    // QR digital (si hay URL pública configurada)
                    if (!string.IsNullOrEmpty(urlPubVenta))
                    {
                        var qrUrlVT = $"{urlPubVenta}/api/ventas/{venta.Id}/pdf?t={_enlaces.Crear(EnlacesPublicos.Venta, venta.Id)}";
                        var qrPngVT = GenerarQrPng(qrUrlVT, 120);
                        col.Item().PaddingTop(4).AlignCenter().Width(22, Unit.Millimetre).Image(qrPngVT);
                        col.Item().AlignCenter().Text(T("Ver ticket digital")).FontSize(fsTiny);
                    }

                    // QR a la web de la tienda
                    if (qrWebV)
                    {
                        col.Item().PaddingTop(4).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().PaddingTop(3).AlignCenter().Text(T("Visita nuestra web")).Bold().FontSize(fs);
                        col.Item().PaddingTop(2).AlignCenter().Width(22, Unit.Millimetre).Image(GenerarQrPng(webV, 120));
                        col.Item().AlignCenter().Text(webVCorta).FontSize(fsTiny);
                    }

                    if (!string.IsNullOrEmpty(pie))
                    {
                        col.Item().PaddingTop(3).LineHorizontal(0.5f).LineColor(Colors.Black);
                        col.Item().AlignCenter().Text(pie).FontSize(fsTiny).FontColor(Colors.Grey.Darken1).Italic();
                    }
                });
            });
        }).GeneratePdf();
    }

    // ════════════════════════════════════════════════════════════════
    // ORDEN DE COMPRA (siempre A4)
    // ════════════════════════════════════════════════════════════════

    public async Task<byte[]> GenerarOrdenCompraPdfAsync(CompraDto compra)
    {
        var config = await GetConfigAsync();
        Textos.Usar(config);   // textos y formato en el idioma de la empresa
        var pie    = config.GetValueOrDefault("factura_pie_texto", "");
        var logo   = await GetLogoAsync(config);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(PageSizes.A4);
                page.Margin(1.5f, Unit.Centimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(10));

                page.Content().Column(col =>
                {
                    CabeceraPagina(col, config, T("ORDEN DE COMPRA"),
                        compra.NumeroCompra,
                        compra.Fecha.ToString("dd/MM/yyyy"),
                        logo);

                    col.Item().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(8).Column(c =>
                    {
                        c.Item().Text(T("PROVEEDOR")).Bold().FontSize(9).FontColor(Colors.Grey.Darken2);
                        c.Item().Text(compra.ProveedorNombre ?? "").Bold();
                    });

                    if (!string.IsNullOrEmpty(compra.Observaciones))
                    {
                        col.Item().PaddingTop(4).Text(T($"Observaciones: {compra.Observaciones}"))
                            .FontSize(9).FontColor(Colors.Grey.Darken1).Italic();
                    }

                    col.Item().PaddingTop(10);
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(5); cols.RelativeColumn(1);
                            cols.RelativeColumn(2); cols.RelativeColumn(2);
                        });
                        table.Header(header =>
                        {
                            static IContainer H(IContainer c) =>
                                c.Background(Colors.Blue.Darken2).Padding(5)
                                 .DefaultTextStyle(t => t.FontColor(Colors.White).Bold().FontSize(9));
                            header.Cell().Element(H).Text(T("Producto"));
                            header.Cell().Element(H).AlignCenter().Text(T("Cant."));
                            header.Cell().Element(H).AlignRight().Text(T("Costo unit."));
                            header.Cell().Element(H).AlignRight().Text(T("Subtotal"));
                        });
                        bool par = false;
                        foreach (var d in compra.Detalles)
                        {
                            var bg = par ? Colors.Grey.Lighten4 : Colors.White;
                            par = !par;
                            static IContainer R(IContainer c, string bg) => c.Background(bg).Padding(5);
                            table.Cell().Element(c => R(c, bg)).Text(d.ProductoNombre ?? "");
                            table.Cell().Element(c => R(c, bg)).AlignCenter().Text(d.Cantidad.ToString());
                            table.Cell().Element(c => R(c, bg)).AlignRight().Text($"{d.CostoUnitario:F2} €");
                            table.Cell().Element(c => R(c, bg)).AlignRight().Text($"{d.Subtotal:F2} €");
                        }
                    });

                    col.Item().PaddingTop(8).AlignRight().Width(220).Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(3); c.RelativeColumn(2); });
                        t.Cell().ColumnSpan(2).LineHorizontal(1).LineColor(Colors.Blue.Darken2);
                        t.Cell().Padding(3).Text(T("TOTAL:")).Bold();
                        t.Cell().Padding(3).AlignRight().Text($"{compra.Total:F2} €").Bold();
                    });

                    if (!string.IsNullOrEmpty(pie))
                    {
                        col.Item().PaddingTop(16).LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);
                        col.Item().PaddingTop(4).Text(pie).FontSize(8).FontColor(Colors.Grey.Darken1).Italic();
                    }
                });
            });
        }).GeneratePdf();
    }

    // ════════════════════════════════════════════════════════════════
    // HELPERS PRIVADOS
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// Cabecera estándar A4: logo (opcional) + datos empresa + título/número/fecha
    /// </summary>
    private static void CabeceraPagina(
        ColumnDescriptor col,
        Dictionary<string, string> config,
        string titulo,
        string numero,
        string fecha,
        byte[]? logo = null)
    {
        var empresaNombre = config.GetValueOrDefault("empresa_nombre",    "CellShop");
        var empresaCif    = config.GetValueOrDefault("empresa_cif",       "");
        var empresaDirec  = config.GetValueOrDefault("empresa_direccion", "");
        var empresaCp     = config.GetValueOrDefault("empresa_cp",        "");
        var empresaCiudad = config.GetValueOrDefault("empresa_ciudad",    "");
        var empresaTel    = config.GetValueOrDefault("empresa_telefono",  "");
        var empresaEmail  = config.GetValueOrDefault("empresa_email",     "");

        col.Item().Row(row =>
        {
            // ── Logo (izquierda, si existe) ──────────────────────
            if (logo != null)
            {
                row.ConstantItem(38, Unit.Millimetre)
                   .AlignMiddle()
                   .Image(logo);
                row.ConstantItem(6);
            }

            // ── Datos empresa ────────────────────────────────────
            row.RelativeItem().Column(c =>
            {
                c.Item().Text(empresaNombre).Bold().FontSize(18).FontColor(Colors.Blue.Darken2);
                if (!string.IsNullOrEmpty(empresaCif))
                    c.Item().Text(EtiquetaCif(config, empresaCif)).FontSize(9);
                if (!string.IsNullOrEmpty(empresaDirec))
                    c.Item().Text(empresaDirec).FontSize(9);
                if (!string.IsNullOrEmpty(empresaCp) || !string.IsNullOrEmpty(empresaCiudad))
                    c.Item().Text($"{empresaCp} {empresaCiudad}".Trim()).FontSize(9);
                if (!string.IsNullOrEmpty(empresaTel))
                    c.Item().Text(T($"Tel: {empresaTel}")).FontSize(9);
                if (!string.IsNullOrEmpty(empresaEmail))
                    c.Item().Text(empresaEmail).FontSize(9);
            });

            // ── Título / número / fecha ──────────────────────────
            row.RelativeItem().Column(c =>
            {
                c.Item().AlignRight().Text(titulo)
                    .Bold().FontSize(16).FontColor(Colors.Grey.Darken2);
                c.Item().AlignRight().Text(numero).Bold().FontSize(14);
                c.Item().AlignRight().Text(T($"Fecha: {fecha}"));
            });
        });

        col.Item().PaddingVertical(8).LineHorizontal(1).LineColor(Colors.Blue.Darken2);
    }

    /// <summary>
    /// Carga los bytes del logo desde wwwroot según la ruta guardada en config.
    /// Devuelve null si no hay logo configurado o el archivo no existe.
    /// </summary>
    private async Task<byte[]?> GetLogoAsync(Dictionary<string, string> config)
    {
        var logoRel = config.GetValueOrDefault("empresa_logo", "");
        if (string.IsNullOrEmpty(logoRel)) return null;

        var webRoot = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        var path    = Path.Combine(webRoot,
            logoRel.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

        if (!File.Exists(path)) return null;

        try   { return await File.ReadAllBytesAsync(path); }
        catch { return null; }
    }

    // ── Estado de entrada (checklist, daños, accesorios) ─────────────
    private static IEnumerable<string> LineasChecklist(EstadoEntrada e)
    {
        foreach (var (clave, texto) in EstadoEntrada.Pruebas)
            if (e.Checklist.TryGetValue(clave, out var v))
                yield return $"{T(texto)}: {T(EstadoEntrada.TextoResultado(clave, v))}";
        if (e.Checklist.TryGetValue(EstadoEntrada.ClaveMojado, out var m))
            yield return $"{T("¿Mojado?")}: {T(EstadoEntrada.TextoResultado(EstadoEntrada.ClaveMojado, m))}";
    }

    private static string TextoDanos(EstadoEntrada e) => ListaConNota(
        EstadoEntrada.TiposDano.Where(d => e.Danos.Contains(d.Clave)).Select(d => T(d.Texto)), e.DanosNota, T("Sin daños visibles"));

    private static string TextoAccesorios(EstadoEntrada e) => ListaConNota(
        EstadoEntrada.TiposAccesorio.Where(a => e.Accesorios.Contains(a.Clave)).Select(a => T(a.Texto)), e.AccesoriosNota, T("Ninguno"));

    private static string ListaConNota(IEnumerable<string> items, string? nota, string vacio)
    {
        var texto = string.Join(", ", items);
        if (!string.IsNullOrWhiteSpace(nota)) texto = texto.Length > 0 ? $"{texto}. {nota}" : nota;
        return texto.Length > 0 ? texto : vacio;
    }

    /// <summary>QR de cotejo en la AEAT, solo para facturas registradas en VeriFactu.</summary>
    private byte[]? QrVerifactu(Dictionary<string, string> config, FacturaDto f) =>
        UrlQrVerifactu(config, f) is { } url ? GenerarQrPng(url, 300) : null;

    /// <summary>Dirección de cotejo del QR tributario (null si la factura no está en VeriFactu).</summary>
    public static string? UrlQrVerifactu(Dictionary<string, string> config, FacturaDto f) =>
        string.IsNullOrEmpty(f.VerifactuNif) ? null : CellApi.Verifactu.VerifactuFormato.UrlQr(
            CellApi.Verifactu.VerifactuRepository.EsProduccion(config),
            f.VerifactuNif, f.NumeroFactura, f.FechaEmision, f.Total);

    public byte[] GenerarQrPng(string contenido, int px)
    {
        var writer = new BarcodeWriterPixelData
        {
            Format  = BarcodeFormat.QR_CODE,
            Options = new QrCodeEncodingOptions
            {
                Width  = px, Height = px, Margin = 1,
                ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M
            }
        };
        var pixelData = writer.Write(contenido);
        var info   = new SKImageInfo(pixelData.Width, pixelData.Height, SKColorType.Bgra8888);
        using var bmp  = new SKBitmap(info);
        System.Runtime.InteropServices.Marshal.Copy(
            pixelData.Pixels, 0, bmp.GetPixels(), pixelData.Pixels.Length);
        using var image = SKImage.FromBitmap(bmp);
        using var data  = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private async Task<Dictionary<string, string>> GetConfigAsync() =>
        await _configRepo.GetAllAsync();

    // Lato (la de QuestPDF) y Tajawal para el árabe: cada letra sale de la primera fuente que la tenga
    private static TextStyle Fuente(TextStyle x) => x.FontFamily(Fonts.Lato, "Tajawal");

    private static string PrioridadLabel(string? p) => (p ?? "").ToLowerInvariant() switch
    {
        "baja"    => T("Baja"),
        "normal"  => T("Normal"),
        "alta"    => T("Alta"),
        "urgente" => T("Urgente"),
        _         => p ?? ""
    };

    private static string EstadoLabel(string e) => e switch
    {
        "recibido"      => T("Recibido"),
        "diagnosticado" => T("Diagnosticado"),
        "en_reparacion" => T("En reparación"),
        "reparado"      => T("Reparado"),
        "entregado"     => T("Entregado"),
        "no_reparable"  => T("No reparable"),
        _               => e
    };

    // ════════════════════════════════════════════════════════════════
    // ETIQUETAS DE PRECIO
    // ════════════════════════════════════════════════════════════════
    public Task<byte[]> GenerarEtiquetasPrecioPdfAsync(
        IEnumerable<ProductoDto> productos, string formato = "50x30")
    {
        var lista = productos.ToList();
        // Dimensiones según formato (mm)
        var (anchoMm, altoMm) = formato switch {
            "40x20" => (40f, 20f),
            "30x20" => (30f, 20f),
            _       => (50f, 30f)   // 50x30 por defecto
        };

        var pdf = Document.Create(container =>
        {
            container.Page(page =>
            {
                if (Textos.Rtl) page.ContentFromRightToLeft();
                page.Size(PageSizes.A4);
                page.Margin(5, Unit.Millimetre);
                page.DefaultTextStyle(x => Fuente(x).FontSize(7));

                int cols = (int)(190f / anchoMm);
                page.Content().Column(mainCol =>
                {
                    for (int i = 0; i < lista.Count; i += cols)
                    {
                        mainCol.Item().Row(row =>
                        {
                            for (int j = i; j < Math.Min(i + cols, lista.Count); j++)
                            {
                                var p  = lista[j];
                                var qr = GenerarQrPng(p.Codigo ?? p.Nombre, 80);
                                row.ConstantItem(anchoMm, Unit.Millimetre)
                                   .Border(0.5f).Padding(1, Unit.Millimetre)
                                   .Height(altoMm, Unit.Millimetre)
                                   .Column(col =>
                                   {
                                       col.Item().Text(p.Nombre)
                                          .FontSize(altoMm >= 30 ? 7f : 6f)
                                          .Bold().LineHeight(1.1f);
                                       if (!string.IsNullOrEmpty(p.Codigo))
                                           col.Item().Text(p.Codigo).FontSize(5)
                                              .FontColor(Colors.Grey.Darken1);
                                       col.Item().Row(r =>
                                       {
                                           r.RelativeItem().AlignLeft()
                                            .Text($"{p.PrecioVenta:F2} €")
                                            .FontSize(altoMm >= 30 ? 9f : 7f).Bold();
                                           r.ConstantItem(altoMm >= 30 ? 14f : 10f, Unit.Millimetre)
                                            .Image(qr);
                                       });
                                   });
                            }
                        });
                    }
                });
            });
        }).GeneratePdf();

        return Task.FromResult(pdf);
    }
}
