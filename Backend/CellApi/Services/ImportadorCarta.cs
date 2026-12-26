using System.Globalization;
using System.Text;

namespace CellApi.Services;

/// <summary>
/// Lee una carta en CSV (guardada desde Excel o escrita a mano). La primera fila son los títulos:
/// <c>Categoría;Producto;Precio;Icono</c> y, si se quiere, una columna más por cada tarifa
/// (p. ej. <c>Terraza</c>) con su precio. Separador: punto y coma, tabulador o coma.
/// </summary>
public static class ImportadorCarta
{
    public const int MaxFilas = 2000;

    public record Fila(int Linea, string? Categoria, string Producto, decimal Precio, string? Icono,
                       Dictionary<string, decimal> Tarifas, string? NombreAr = null);

    private static readonly string[] ColCategoria = ["categoria", "category", "categorie", "الفئة", "فئة"];
    private static readonly string[] ColProducto  = ["producto", "nombre", "product", "name", "produit", "nom", "المنتج", "منتج", "الاسم"];
    private static readonly string[] ColPrecio    = ["precio", "price", "prix", "pvp", "السعر", "سعر"];
    private static readonly string[] ColIcono     = ["icono", "icon", "icone", "emoji"];
    private static readonly string[] ColArabe     = ["nombre arabe", "nombre en arabe", "arabe", "nom arabe", "nom en arabe", "arabic",
                                                      "arabic name", "عربي", "بالعربية", "الاسم بالعربية"];

    public static (List<Fila> Filas, List<string> Errores) Leer(string? texto)
    {
        var filas   = new List<Fila>();
        var errores = new List<string>();
        var lineas  = (texto ?? "").TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var primera = Array.FindIndex(lineas, l => l.Trim().Length > 0);
        if (primera < 0) { errores.Add("El archivo está vacío."); return (filas, errores); }

        var cab = lineas[primera];
        var sep = new[] { ';', '\t', ',' }.OrderByDescending(c => cab.Count(x => x == c)).First();
        var titulos = Campos(cab, sep).Select(Normalizar).ToList();

        int iCat = Buscar(titulos, ColCategoria), iProd = Buscar(titulos, ColProducto),
            iPrec = Buscar(titulos, ColPrecio),   iIco  = Buscar(titulos, ColIcono), iAr = Buscar(titulos, ColArabe);
        if (iProd < 0 || iPrec < 0)
        {
            errores.Add("La primera fila tiene que llevar los títulos de las columnas: Categoría;Producto;Precio.");
            return (filas, errores);
        }
        var originales = Campos(cab, sep);
        var tarifas = Enumerable.Range(0, titulos.Count)
            .Where(i => i != iCat && i != iProd && i != iPrec && i != iIco && i != iAr && titulos[i].Length > 0)
            .Select(i => (Col: i, Nombre: originales[i].Trim()))
            .ToList();
        foreach (var t in tarifas.Where(t => t.Nombre.Length > 60))
            errores.Add($"El nombre de la tarifa «{t.Nombre[..20]}…» es demasiado largo (máx. 60 caracteres).");

        for (var n = primera + 1; n < lineas.Length; n++)
        {
            if (lineas[n].Trim().Length == 0) continue;
            if (filas.Count >= MaxFilas) { errores.Add($"Como mucho {MaxFilas} productos por archivo."); break; }
            var c = Campos(lineas[n], sep);
            string Celda(int i) => i >= 0 && i < c.Count ? c[i].Trim() : "";
            var linea = n + 1;

            var nombre = Celda(iProd);
            if (nombre.Length == 0) { errores.Add($"Línea {linea}: falta el nombre del producto."); continue; }
            if (nombre.Length > 200) { errores.Add($"Línea {linea}: el nombre es demasiado largo (máx. 200)."); continue; }
            if (Precio(Celda(iPrec)) is not decimal precio)
            {
                errores.Add($"Línea {linea} ({nombre}): el precio «{Celda(iPrec)}» no es válido.");
                continue;
            }
            var cat = Celda(iCat);
            if (cat.Length > 100) { errores.Add($"Línea {linea}: la categoría es demasiado larga (máx. 100)."); continue; }
            var ico = Celda(iIco);
            if (ico.Length > 16) ico = "";
            var ar = Celda(iAr);
            if (ar.Length > 200) ar = ar[..200];

            var precios = new Dictionary<string, decimal>();
            foreach (var (col, tNombre) in tarifas)
            {
                var v = Celda(col);
                if (v.Length == 0 || tNombre.Length > 60) continue;
                if (Precio(v) is decimal p) precios[tNombre] = p;
                else errores.Add($"Línea {linea} ({nombre}): el precio «{v}» de {tNombre} no es válido.");
            }
            filas.Add(new Fila(linea, cat.Length == 0 ? null : cat, nombre, precio, ico.Length == 0 ? null : ico, precios,
                               ar.Length == 0 ? null : ar));
        }
        if (filas.Count == 0 && errores.Count == 0) errores.Add("No hay ningún producto debajo de los títulos.");
        return (filas, errores);
    }

    /// <summary>Precio escrito a mano: «1,20», «1.20», «1,20 €», «12 DH», «1.234,50»…</summary>
    public static decimal? Precio(string? s)
    {
        var t = new string((s ?? "").Where(ch => char.IsDigit(ch) || ch is ',' or '.' or '-').ToArray());
        if (t.Length == 0) return null;
        if (t.Contains(',') && t.Contains('.'))
            t = t.LastIndexOf(',') > t.LastIndexOf('.') ? t.Replace(".", "").Replace(',', '.') : t.Replace(",", "");
        else
            t = t.Replace(',', '.');
        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                              CultureInfo.InvariantCulture, out var d)) return null;
        return d is < 0 or > 99999 ? null : Math.Round(d, 2);
    }

    /// <summary>Separa una línea respetando las comillas («"Café, leche";1,50»).</summary>
    private static List<string> Campos(string linea, char sep)
    {
        var r = new List<string>();
        var sb = new StringBuilder();
        var comillas = false;
        for (var i = 0; i < linea.Length; i++)
        {
            var ch = linea[i];
            if (comillas)
            {
                if (ch == '"' && i + 1 < linea.Length && linea[i + 1] == '"') { sb.Append('"'); i++; }
                else if (ch == '"') comillas = false;
                else sb.Append(ch);
            }
            else if (ch == '"') comillas = true;
            else if (ch == sep) { r.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        r.Add(sb.ToString());
        return r;
    }

    private static int Buscar(List<string> titulos, string[] nombres) => titulos.FindIndex(nombres.Contains);

    private static string Normalizar(string s) =>
        new string(s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
}
