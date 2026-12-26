using System.Globalization;
using System.Text;
using CellApi.DTOs;
using CellApi.Repositories;
using static CellApi.Services.Textos;

namespace CellApi.Services;

/// <summary>
/// Tickets en ESC/POS para imprimir directamente en la ticketera (sin PDF ni diálogo de impresión):
/// cabecera con los datos de la empresa, título, líneas, totales y código de barras Code128 con el número.
/// Se codifican en la página de códigos 858 (la 850 con el símbolo €), la que llevan casi todas las ticketeras.
/// </summary>
public class EscPosService
{
    private readonly IConfiguracionRepository _configRepo;

    public EscPosService(IConfiguracionRepository configRepo) => _configRepo = configRepo;

    static EscPosService() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    // ── Tickets ─────────────────────────────────────────────────────

    /// <summary>Ticket de venta (o factura simplificada si la venta tiene factura).</summary>
    public async Task<byte[]> TicketVentaAsync(VentaDto v)
    {
        var (cfg, t) = await EmpezarAsync();
        var conFactura = !string.IsNullOrEmpty(v.NumeroFactura);
        t.Titulo(conFactura ? T("FACTURA SIMPLIFICADA") : T("TICKET DE VENTA"));
        t.Par(F("Nº {0}", v.NumeroVenta), v.Fecha.ToString("dd/MM/yyyy HH:mm"));
        if (conFactura) t.Linea(F("Factura: {0}", v.NumeroFactura));

        // El cliente genérico del mostrador no se imprime
        var mostrador = cfg.GetValueOrDefault("cliente_mostrador_id", "") == v.ClienteId.ToString();
        if (!mostrador && !string.IsNullOrWhiteSpace(v.ClienteNombreCompleto))
        {
            t.Linea(T("CLIENTE") + ": " + v.ClienteNombreCompleto);
            if (!string.IsNullOrWhiteSpace(v.ClienteNif)) t.Linea(F("NIF: {0}", v.ClienteNif));
        }
        t.Separador();

        foreach (var d in v.Detalles)
        {
            var total = d.ImporteConIva ?? d.Subtotal;
            t.Par($"{d.Cantidad} x {d.Descripcion}", t.Dinero(total));
            if (d.Cantidad > 1)
                t.Linea("   " + F("{0} / ud.", t.Dinero(d.Cantidad == 0 ? 0 : Math.Round(total / d.Cantidad, 2))));
        }
        t.Separador();

        if (v.Descuento > 0) t.Par(T("Descuento:"), "-" + t.Dinero(v.Descuento));
        t.Par(T("Base imponible:"), t.Dinero(v.BaseImponible));
        t.Par(F("IVA {0}%:", v.PorcentajeIva.ToString("0.##", CultureInfo.CurrentCulture)), t.Dinero(v.ImporteIva));
        t.Total(T("TOTAL:"), t.Dinero(v.Total));
        if ((v.Propina ?? 0) > 0) t.Par(T("Propina (sin IVA)"), t.Dinero(v.Propina!.Value));

        if (!string.IsNullOrWhiteSpace(v.MetodoPago))
        {
            t.Linea(F("Pago: {0}", T(v.MetodoPago)));
            if (!string.IsNullOrWhiteSpace(v.ReferenciaPago)) t.Linea(F("Ref. tarjeta: {0}", v.ReferenciaPago));
        }
        if (v.Entregado is decimal ent)
        {
            t.Par(F("Entregado {0}", ""), t.Dinero(ent));
            t.Par(F("Cambio {0}", ""), t.Dinero(ent - v.Total - (v.Propina ?? 0)));
        }

        return Terminar(cfg, t, v.NumeroVenta);
    }

    /// <summary>Resguardo de depósito del SAT: cliente, equipo, IMEI, avería y presupuesto.</summary>
    public async Task<byte[]> ResguardoReparacionAsync(ReparacionDto r)
    {
        var (cfg, t) = await EmpezarAsync();
        t.Titulo(T("RESGUARDO DE DEPÓSITO"));
        t.Par(F("Nº {0}", r.NumeroOrden), r.FechaRecepcion.ToString("dd/MM/yyyy HH:mm"));
        t.Separador();

        t.Negrita(T("CLIENTE"));
        t.Linea(r.ClienteNombreCompleto ?? "");
        if (!string.IsNullOrWhiteSpace(r.ClienteTelefono)) t.Linea(F("Tel: {0}", r.ClienteTelefono));
        t.Separador();

        t.Negrita(T("DISPOSITIVO"));
        var equipo = string.Join(" ", new[] { r.Marca, r.Modelo }.Where(x => !string.IsNullOrWhiteSpace(x)));
        t.Linea(equipo.Length > 0 ? $"{equipo} ({r.Dispositivo})" : r.Dispositivo);
        if (!string.IsNullOrWhiteSpace(r.Imei)) t.Linea(F("IMEI/S/N: {0}", r.Imei));
        t.Separador();

        t.Negrita(T("DESCRIPCIÓN DE LA FALLA"));
        t.Linea(r.DescripcionFalla);
        t.Separador();

        if (r.PrecioEstimado is decimal pe && pe > 0)
            t.Total(T("PRESUPUESTO:"), t.Dinero(pe));
        else
            t.Par(T("PRESUPUESTO:"), T("Pendiente de diagnóstico"));
        t.Par(T("Entrega estimada"), r.FechaEstimadaEntrega?.ToString("dd/MM/yyyy") ?? T("Por confirmar"));
        t.Separador();
        t.Centrado(T("Conserva este resguardo: lo necesitarás para recoger tu equipo."));

        var clausula = cfg.GetValueOrDefault("ticket_clausula_reparacion", "").Trim();
        if (clausula.Length > 0) { t.Salto(); t.Linea(clausula); }

        return Terminar(cfg, t, r.NumeroOrden);
    }

    /// <summary>
    /// Factura en ticket: de reparación (con la orden de origen), normal o anulada (con el motivo).
    /// Si está registrada en VeriFactu lleva su QR tributario.
    /// </summary>
    public async Task<byte[]> FacturaAsync(FacturaDto f, string? numeroOrden)
    {
        var (cfg, t) = await EmpezarAsync();
        if (f.Anulada)
            t.Titulo(T("FACTURA ANULADA"));
        else
            t.Titulo(f.ReparacionId != null ? T("FACTURA SIMPLIFICADA - REPARACIÓN") : T("FACTURA SIMPLIFICADA"));
        t.Par(F("Nº {0}", f.NumeroFactura), f.FechaEmision.ToString("dd/MM/yyyy"));
        if (!string.IsNullOrWhiteSpace(numeroOrden)) t.Linea(F("Orden de origen: {0}", numeroOrden));
        if (f.Anulada && !string.IsNullOrWhiteSpace(f.MotivoAnulacion)) t.Linea(F("Motivo: {0}", f.MotivoAnulacion));

        if (!string.IsNullOrWhiteSpace(f.ClienteNombreCompleto))
        {
            t.Linea(T("CLIENTE") + ": " + f.ClienteNombreCompleto);
            if (!string.IsNullOrWhiteSpace(f.ClienteNif)) t.Linea(F("NIF: {0}", f.ClienteNif));
        }
        t.Separador();

        var ivaFactor = 1m + f.PorcentajeIva / 100m;
        foreach (var l in f.Lineas)
        {
            t.Par($"{l.Cantidad} x {l.Descripcion}", t.Dinero(Math.Round(l.Subtotal * ivaFactor, 2)));
            if (l.Cantidad > 1)
                t.Linea("   " + F("{0} / ud.", t.Dinero(Math.Round(l.PrecioUnitario * ivaFactor, 2))));
        }
        t.Separador();

        t.Par(T("Base imponible:"), t.Dinero(f.BaseImponible));
        t.Par(F("IVA {0}%:", f.PorcentajeIva.ToString("0.##", CultureInfo.CurrentCulture)), t.Dinero(f.ImporteIva));
        t.Total(T("TOTAL:"), t.Dinero(f.Total));

        var qr = PdfService.UrlQrVerifactu(cfg, f);
        if (qr != null)
        {
            t.Salto();
            t.Centrado(T("QR tributario:"));
            t.Qr(qr);
            t.Negrita(T("VERI*FACTU"), centrado: true);
        }

        return Terminar(cfg, t, f.NumeroFactura);
    }

    // ── Comunes ─────────────────────────────────────────────────────

    private async Task<(Dictionary<string, string> Cfg, Ticket T)> EmpezarAsync()
    {
        var cfg = await _configRepo.GetAllAsync();
        Textos.Usar(cfg);
        // Las ticketeras no tienen letras árabes en su página de códigos: el ticket sale en francés
        if (Textos.Idioma == "ar") Textos.Usar("fr");

        var ancho = cfg.GetValueOrDefault("ticket_formato", "") == "ticket_58mm" ? 32 : 42;
        var t = new Ticket(ancho, Monedas.De(cfg).Simbolo);

        // Cabecera con los datos de cada empresa
        var nombre = cfg.GetValueOrDefault("empresa_nombre", "CellShop").Trim();
        var nif    = cfg.GetValueOrDefault("empresa_cif", "").Trim();
        var etiq   = PerfilPais.EtiquetaFiscal(cfg.GetValueOrDefault("empresa_pais"));
        var direc  = cfg.GetValueOrDefault("empresa_direccion", "").Trim();
        var ciudad = cfg.GetValueOrDefault("empresa_ciudad", "").Trim();
        var tel    = cfg.GetValueOrDefault("empresa_telefono", "").Trim();
        var otros  = PerfilPais.OtrosIdentificadores(cfg);

        t.Cabecera(nombre);
        if (nif.Length > 0) t.Centrado($"{etiq}: {nif}");
        if (otros.Length > 0) t.Centrado(otros);
        if (direc.Length > 0) t.Centrado(direc);
        if (ciudad.Length > 0) t.Centrado(ciudad);
        if (tel.Length > 0) t.Centrado(F("Tel.: {0}", tel));
        t.Separador();
        return (cfg, t);
    }

    private static byte[] Terminar(Dictionary<string, string> cfg, Ticket t, string codigo)
    {
        t.Salto();
        t.Code128(codigo);
        var pie = cfg.GetValueOrDefault("factura_pie_texto", "").Trim();
        t.Salto();
        t.Centrado(pie.Length > 0 ? pie : T("Gracias por su visita"));
        return t.Cortar();
    }

    // ── Constructor de comandos ─────────────────────────────────────

    /// <summary>Texto y comandos ESC/POS de un ticket, con el ancho del papel en columnas (42 en 80 mm, 32 en 58 mm).</summary>
    public sealed class Ticket
    {
        public static readonly byte[] Init        = [0x1B, 0x40];          // ESC @
        public static readonly byte[] PaginaPc858 = [0x1B, 0x74, 19];      // ESC t 19 (CP858: 850 con €)
        public static readonly byte[] Izquierda   = [0x1B, 0x61, 0];
        public static readonly byte[] Centro      = [0x1B, 0x61, 1];
        public static readonly byte[] NegritaOn   = [0x1B, 0x45, 1];
        public static readonly byte[] NegritaOff  = [0x1B, 0x45, 0];
        public static readonly byte[] DobleAlto   = [0x1D, 0x21, 0x01];    // GS ! (alto x2)
        public static readonly byte[] Normal      = [0x1D, 0x21, 0x00];
        public static readonly byte[] Corte       = [0x1D, 0x56, 0x42, 0]; // GS V B 0: avanza y corta

        private static readonly Encoding Cp858 = Encoding.GetEncoding(858);
        private readonly MemoryStream _b = new();
        private readonly string _moneda;
        public int Ancho { get; }

        public Ticket(int ancho, string moneda)
        {
            Ancho = ancho;
            _moneda = moneda;
            Escribir(Init);
            Escribir(PaginaPc858);
        }

        public string Dinero(decimal d) => $"{d.ToString("N2", CultureInfo.CurrentCulture)} {_moneda}";

        public void Escribir(byte[] bytes) => _b.Write(bytes);

        /// <summary>Texto en CP858 tal cual (ya limpio); lo que no existe en esa página (árabe, emojis…) sale como «?».</summary>
        private void Texto(string s) => Escribir(Cp858.GetBytes(s));

        public void Linea(string s)
        {
            foreach (var trozo in Partir(s, Ancho)) Texto(trozo + "\n");
        }

        public void Salto() => Texto("\n");

        public void Separador() => Texto(new string('-', Ancho) + "\n");

        public void Centrado(string s)
        {
            Escribir(Centro);
            Linea(s);
            Escribir(Izquierda);
        }

        public void Negrita(string s, bool centrado = false)
        {
            if (centrado) Escribir(Centro);
            Escribir(NegritaOn);
            Linea(s);
            Escribir(NegritaOff);
            if (centrado) Escribir(Izquierda);
        }

        public void Cabecera(string nombre)
        {
            Escribir(Centro); Escribir(NegritaOn); Escribir(DobleAlto);
            Linea(nombre);
            Escribir(Normal); Escribir(NegritaOff); Escribir(Izquierda);
        }

        public void Titulo(string s) => Negrita(s, centrado: true);

        /// <summary>Texto a la izquierda y valor a la derecha; si no caben, el texto pasa a varias líneas.</summary>
        public void Par(string izq, string der)
        {
            izq = Limpiar(izq).Trim();
            der = Limpiar(der).Trim();
            var hueco = Ancho - der.Length - 1;
            if (hueco < 8) { Linea(izq); Texto(der.PadLeft(Ancho) + "\n"); return; }
            var trozos = Partir(izq, hueco).ToList();
            for (var i = 0; i < trozos.Count - 1; i++) Texto(trozos[i] + "\n");
            var ultimo = trozos.Count > 0 ? trozos[^1] : "";
            Texto(ultimo.PadRight(Ancho - der.Length) + der + "\n");
        }

        public void Total(string izq, string der)
        {
            Escribir(NegritaOn);
            Par(izq, der);
            Escribir(NegritaOff);
        }

        /// <summary>Code128 juego B (GS k 73), centrado y con el texto debajo.</summary>
        public void Code128(string codigo)
        {
            var datos = Encoding.ASCII.GetBytes("{B" + new string(codigo.Where(c => c >= 32 && c < 127 && c != '{').ToArray()));
            if (datos.Length <= 2) return;
            Escribir(Centro);
            Escribir([0x1D, 0x68, 0x3C]);     // GS h: alto 60 puntos
            Escribir([0x1D, 0x77, 0x02]);     // GS w: ancho del módulo 2
            Escribir([0x1D, 0x48, 0x02]);     // GS H: texto debajo
            Escribir([0x1D, 0x6B, 0x49, (byte)datos.Length]);
            Escribir(datos);
            Texto("\n");
            Escribir(Izquierda);
        }

        /// <summary>QR (modelo 2, GS ( k) centrado.</summary>
        public void Qr(string contenido)
        {
            var datos = Encoding.UTF8.GetBytes(contenido);
            var n = datos.Length + 3;
            Escribir(Centro);
            Escribir([0x1D, 0x28, 0x6B, 4, 0, 0x31, 0x41, 0x32, 0]);          // modelo 2
            Escribir([0x1D, 0x28, 0x6B, 3, 0, 0x31, 0x43, 5]);                // tamaño del módulo
            Escribir([0x1D, 0x28, 0x6B, 3, 0, 0x31, 0x45, 0x31]);             // corrección M
            Escribir([0x1D, 0x28, 0x6B, (byte)(n % 256), (byte)(n / 256), 0x31, 0x50, 0x30]);
            Escribir(datos);
            Escribir([0x1D, 0x28, 0x6B, 3, 0, 0x31, 0x51, 0x30]);             // imprimir
            Texto("\n");
            Escribir(Izquierda);
        }

        /// <summary>Tres saltos de línea y corte del papel.</summary>
        public byte[] Cortar()
        {
            Texto("\n\n\n");
            Escribir(Corte);
            return _b.ToArray();
        }

        // Quita caracteres de control y las marcas de dirección (las ticketeras no las entienden)
        private static string Limpiar(string? s) => new((s ?? "")
            .Replace("\r\n", " ").Replace('\n', ' ').Replace('\t', ' ')
            .Where(c => !char.IsControl(c) && c is not ('\u2066' or '\u2067' or '\u2068' or '\u2069' or '\u200e' or '\u200f'))
            .ToArray());

        /// <summary>Corta el texto por palabras para que quepa en el ancho.</summary>
        private static IEnumerable<string> Partir(string s, int ancho)
        {
            s = Limpiar(s);
            if (s.Length == 0) { yield return ""; yield break; }
            var linea = new StringBuilder();
            foreach (var palabra in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = palabra;
                while (p.Length > ancho)
                {
                    if (linea.Length > 0) { yield return linea.ToString(); linea.Clear(); }
                    yield return p[..ancho];
                    p = p[ancho..];
                }
                if (linea.Length > 0 && linea.Length + 1 + p.Length > ancho) { yield return linea.ToString(); linea.Clear(); }
                if (linea.Length > 0) linea.Append(' ');
                linea.Append(p);
            }
            if (linea.Length > 0) yield return linea.ToString();
        }
    }
}
