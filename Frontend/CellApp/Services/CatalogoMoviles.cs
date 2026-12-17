namespace CellApp.Services;

/// <summary>
/// Marcas y modelos habituales en el mercado, para sugerirlos al dar de alta una reparación.
/// Es solo una ayuda: se puede escribir cualquier otra marca o modelo, y los que ya se han
/// reparado en la tienda se añaden solos a las sugerencias.
/// </summary>
public static class CatalogoMoviles
{
    // Marcas por tipo de aparato, de más a menos habitual en tienda
    private static readonly Dictionary<string, string[]> MarcasPorTipo = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Smartphone"] = ["Apple", "Samsung", "Xiaomi", "Redmi", "POCO", "OPPO", "realme", "Motorola", "Google",
                          "Honor", "Huawei", "OnePlus", "vivo", "Nothing", "CMF", "Sony", "TCL", "ZTE", "nubia",
                          "HMD", "Nokia", "Alcatel", "Fairphone", "Asus", "Doro", "Blackview", "Ulefone", "Oukitel"],
        ["Tablet"]     = ["Apple", "Samsung", "Xiaomi", "Redmi", "Lenovo", "Huawei", "Honor", "OnePlus", "Amazon",
                          "Microsoft", "TCL", "Teclast", "Alcatel"],
        ["Portátil"]   = ["Apple", "HP", "Lenovo", "Asus", "Acer", "Dell", "MSI", "Microsoft", "Huawei", "Samsung",
                          "LG", "Medion", "Dynabook", "Razer", "Gigabyte", "Chuwi"],
        ["Smartwatch"] = ["Apple", "Samsung", "Xiaomi", "Redmi", "Huawei", "Garmin", "Amazfit", "Google", "Honor",
                          "OnePlus", "Polar", "Suunto", "Fitbit"],
        ["Consola"]    = ["Sony", "Nintendo", "Microsoft", "Valve", "Asus", "Lenovo", "MSI"],
    };

    // Modelos recientes y muy reparados (de más nuevo a más antiguo)
    private static readonly Dictionary<string, string[]> ModelosPorMarca = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Apple"] = [
            "iPhone 17 Pro Max", "iPhone 17 Pro", "iPhone Air", "iPhone 17", "iPhone 16e",
            "iPhone 16 Pro Max", "iPhone 16 Pro", "iPhone 16 Plus", "iPhone 16",
            "iPhone 15 Pro Max", "iPhone 15 Pro", "iPhone 15 Plus", "iPhone 15",
            "iPhone 14 Pro Max", "iPhone 14 Pro", "iPhone 14 Plus", "iPhone 14",
            "iPhone 13 Pro Max", "iPhone 13 Pro", "iPhone 13", "iPhone 13 mini",
            "iPhone 12 Pro Max", "iPhone 12 Pro", "iPhone 12", "iPhone 12 mini",
            "iPhone 11 Pro Max", "iPhone 11 Pro", "iPhone 11", "iPhone SE (2022)", "iPhone SE (2020)",
            "iPhone XS Max", "iPhone XS", "iPhone XR", "iPhone X", "iPhone 8 Plus", "iPhone 8",
            "iPad Pro M5", "iPad Pro M4", "iPad Air M3", "iPad Air M2", "iPad (A16)", "iPad 10ª gen", "iPad 9ª gen",
            "iPad mini (A17 Pro)", "iPad mini 6",
            "MacBook Air M4", "MacBook Air M3", "MacBook Air M2", "MacBook Air M1",
            "MacBook Pro M5", "MacBook Pro M4", "MacBook Pro M3", "MacBook Pro M2", "MacBook Pro M1",
            "Apple Watch Series 11", "Apple Watch Ultra 3", "Apple Watch SE 3", "Apple Watch Series 10",
            "Apple Watch Ultra 2", "Apple Watch Series 9", "Apple Watch SE"],
        ["Samsung"] = [
            "Galaxy S26 Ultra", "Galaxy S26+", "Galaxy S26",
            "Galaxy S25 Ultra", "Galaxy S25+", "Galaxy S25", "Galaxy S25 Edge", "Galaxy S25 FE",
            "Galaxy S24 Ultra", "Galaxy S24+", "Galaxy S24", "Galaxy S24 FE",
            "Galaxy S23 Ultra", "Galaxy S23+", "Galaxy S23", "Galaxy S23 FE",
            "Galaxy S22 Ultra", "Galaxy S22+", "Galaxy S22", "Galaxy S21 FE", "Galaxy S21",
            "Galaxy Z Fold7", "Galaxy Z Flip7", "Galaxy Z Flip7 FE", "Galaxy Z Fold6", "Galaxy Z Flip6",
            "Galaxy Z Fold5", "Galaxy Z Flip5",
            "Galaxy A56", "Galaxy A36", "Galaxy A26", "Galaxy A17", "Galaxy A16",
            "Galaxy A55", "Galaxy A35", "Galaxy A25", "Galaxy A15",
            "Galaxy A54", "Galaxy A34", "Galaxy A14", "Galaxy A53", "Galaxy A13", "Galaxy A05s",
            "Galaxy Tab S11 Ultra", "Galaxy Tab S11", "Galaxy Tab S10 Ultra", "Galaxy Tab S10+", "Galaxy Tab S10 FE",
            "Galaxy Tab S9", "Galaxy Tab S9 FE", "Galaxy Tab A9+", "Galaxy Tab A9",
            "Galaxy Watch8", "Galaxy Watch8 Classic", "Galaxy Watch Ultra", "Galaxy Watch7", "Galaxy Watch6"],
        ["Xiaomi"] = [
            "Xiaomi 15T Pro", "Xiaomi 15T", "Xiaomi 15 Ultra", "Xiaomi 15",
            "Xiaomi 14T Pro", "Xiaomi 14T", "Xiaomi 14 Ultra", "Xiaomi 14",
            "Xiaomi 13T Pro", "Xiaomi 13T", "Xiaomi 13", "Xiaomi 12T", "Xiaomi 12",
            "Xiaomi Pad 7 Pro", "Xiaomi Pad 7", "Xiaomi Pad 6", "Xiaomi Watch S4"],
        ["Redmi"] = [
            "Redmi Note 15 Pro+ 5G", "Redmi Note 15 Pro 5G", "Redmi Note 15",
            "Redmi Note 14 Pro+ 5G", "Redmi Note 14 Pro 5G", "Redmi Note 14 Pro", "Redmi Note 14 5G", "Redmi Note 14",
            "Redmi Note 13 Pro+ 5G", "Redmi Note 13 Pro", "Redmi Note 13", "Redmi Note 12 Pro", "Redmi Note 12",
            "Redmi 15", "Redmi 15C", "Redmi 14C", "Redmi 13", "Redmi 13C", "Redmi 12", "Redmi A5", "Redmi A3",
            "Redmi Pad 2", "Redmi Pad Pro", "Redmi Pad SE", "Redmi Watch 5"],
        ["POCO"] = [
            "POCO F7 Ultra", "POCO F7 Pro", "POCO F7", "POCO X7 Pro", "POCO X7", "POCO M7 Pro",
            "POCO F6 Pro", "POCO F6", "POCO X6 Pro", "POCO X6", "POCO M6 Pro", "POCO C75", "POCO C65"],
        ["OPPO"] = [
            "Find X9 Pro", "Find X9", "Find X8 Pro", "Find X8", "Reno14 Pro", "Reno14", "Reno13 Pro", "Reno13",
            "Reno12 Pro", "Reno12", "A5 Pro", "A80", "A60", "A79", "A40", "A38"],
        ["realme"] = [
            "GT 7 Pro", "GT 7", "GT 6", "14 Pro+", "14 Pro", "14", "12 Pro+", "12", "C75", "C67", "C61", "Note 60"],
        ["Motorola"] = [
            "edge 60 Pro", "edge 60", "edge 60 fusion", "edge 50 Pro", "edge 50 fusion",
            "razr 60 ultra", "razr 60", "razr 50 ultra", "razr 50",
            "moto g86", "moto g85", "moto g56", "moto g55", "moto g35", "moto g24", "moto g15", "moto e15", "moto e14"],
        ["Google"] = [
            "Pixel 10 Pro XL", "Pixel 10 Pro", "Pixel 10", "Pixel 10 Pro Fold",
            "Pixel 9a", "Pixel 9 Pro XL", "Pixel 9 Pro", "Pixel 9", "Pixel 9 Pro Fold",
            "Pixel 8a", "Pixel 8 Pro", "Pixel 8", "Pixel 7a", "Pixel 7 Pro", "Pixel 7",
            "Pixel Watch 4", "Pixel Watch 3"],
        ["Honor"] = [
            "Magic7 Pro", "Magic7 Lite", "Magic V5", "Magic6 Pro", "400 Pro", "400", "200 Pro", "200",
            "X9c", "X8c", "X7c", "X6c"],
        ["Huawei"] = [
            "Pura 80 Pro", "Pura 70 Pro", "Pura 70", "nova 13", "nova 12", "Mate X6", "P60 Pro", "P30 Pro", "P30 lite",
            "MatePad 11.5", "MatePad Pro", "Watch GT 5", "Watch 5"],
        ["OnePlus"] = [
            "OnePlus 15", "OnePlus 13", "OnePlus 13R", "OnePlus 12", "OnePlus 12R",
            "Nord 5", "Nord CE5", "Nord 4", "Nord CE4", "Nord CE4 Lite", "OnePlus Pad 3", "OnePlus Pad 2"],
        ["vivo"] = ["X200 Pro", "X200 FE", "V50", "V40", "Y29", "Y28"],
        ["Nothing"] = ["Phone (3)", "Phone (3a) Pro", "Phone (3a)", "Phone (2a)", "Phone (2)", "Phone (1)"],
        ["CMF"] = ["CMF Phone 2 Pro", "CMF Phone 1"],
        ["Sony"] = [
            "Xperia 1 VII", "Xperia 10 VII", "Xperia 1 VI", "Xperia 10 VI", "Xperia 5 V",
            "PlayStation 5 Pro", "PlayStation 5 Slim", "PlayStation 5", "PlayStation 4 Pro", "PlayStation 4", "PlayStation Portal"],
        ["Fairphone"] = ["Fairphone 6", "Fairphone 5", "Fairphone 4"],
        ["HMD"] = ["HMD Pulse", "HMD Skyline", "HMD Fusion"],
        ["Nokia"] = ["Nokia G42", "Nokia G22", "Nokia 105"],
        ["Lenovo"] = ["Idea Tab Pro", "Tab P12", "Tab M11", "Tab M10", "Legion Go", "IdeaPad", "ThinkPad", "Yoga", "Legion"],
        ["Amazon"] = ["Fire HD 10", "Fire HD 8", "Fire 7"],
        ["Microsoft"] = ["Surface Pro", "Surface Laptop", "Xbox Series X", "Xbox Series S", "Xbox One"],
        ["Nintendo"] = ["Switch 2", "Switch OLED", "Switch", "Switch Lite"],
        ["Valve"] = ["Steam Deck OLED", "Steam Deck"],
        ["Asus"] = ["ROG Ally X", "ROG Ally", "Zenbook", "Vivobook", "TUF Gaming", "ROG Strix"],
        ["HP"] = ["Pavilion", "Victus", "Omen", "EliteBook", "ProBook", "Envy", "HP 15"],
        ["Acer"] = ["Aspire", "Swift", "Nitro", "Predator"],
        ["Dell"] = ["Inspiron", "Latitude", "XPS", "Vostro", "Alienware"],
        ["Garmin"] = ["Forerunner", "Fenix", "Venu", "Vivoactive", "Instinct"],
        ["Amazfit"] = ["Balance", "Active", "GTR", "GTS", "T-Rex", "Bip"],
    };

    // Palabras con las que suele empezar el modelo y la marca que indican
    private static readonly (string Prefijo, string Marca)[] Pistas =
    [
        ("iphone", "Apple"), ("ipad", "Apple"), ("macbook", "Apple"), ("imac", "Apple"), ("apple watch", "Apple"), ("airpods", "Apple"),
        ("galaxy", "Samsung"), ("redmi", "Redmi"), ("poco", "POCO"), ("mi ", "Xiaomi"), ("xiaomi", "Xiaomi"),
        ("pixel", "Google"), ("xperia", "Sony"), ("playstation", "Sony"), ("ps5", "Sony"), ("ps4", "Sony"),
        ("find x", "OPPO"), ("reno", "OPPO"), ("nord", "OnePlus"), ("oneplus", "OnePlus"),
        ("moto ", "Motorola"), ("razr", "Motorola"), ("edge ", "Motorola"),
        ("magic", "Honor"), ("pura", "Huawei"), ("mate", "Huawei"), ("nova", "Huawei"), ("matepad", "Huawei"),
        ("nothing", "Nothing"), ("cmf", "CMF"), ("switch", "Nintendo"), ("xbox", "Microsoft"), ("surface", "Microsoft"),
        ("steam deck", "Valve"), ("rog ", "Asus"), ("zenbook", "Asus"), ("vivobook", "Asus"), ("legion", "Lenovo"),
        ("thinkpad", "Lenovo"), ("ideapad", "Lenovo"), ("fire ", "Amazon"), ("fairphone", "Fairphone"),
    ];

    private static readonly string[] TodasLasMarcas =
        MarcasPorTipo.Values.SelectMany(m => m).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static readonly Dictionary<string, string> MarcaDeModelo =
        ModelosPorMarca.SelectMany(kv => kv.Value.Select(m => (Modelo: m, Marca: kv.Key)))
                       .GroupBy(x => x.Modelo, StringComparer.OrdinalIgnoreCase)
                       .ToDictionary(g => g.Key, g => g.First().Marca, StringComparer.OrdinalIgnoreCase);

    /// <summary>Marcas para un tipo de aparato (todas si el tipo no se conoce).</summary>
    public static IReadOnlyList<string> Marcas(string? tipo) =>
        tipo != null && MarcasPorTipo.TryGetValue(tipo, out var m) ? m : TodasLasMarcas;

    public static IReadOnlyList<string> Modelos(string? marca) =>
        marca != null && ModelosPorMarca.TryGetValue(marca.Trim(), out var m) ? m : [];

    /// <summary>Escribe la marca como se conoce ("samsung" → "Samsung"); si no está en la lista la deja igual.</summary>
    public static string Normalizar(string marca)
    {
        var limpia = marca.Trim();
        return TodasLasMarcas.FirstOrDefault(m => m.Equals(limpia, StringComparison.OrdinalIgnoreCase)) ?? limpia;
    }

    /// <summary>Adivina la marca a partir del modelo escrito ("iPhone 15" → Apple); null si no hay pista.</summary>
    public static string? MarcaPorModelo(string? modelo)
    {
        if (string.IsNullOrWhiteSpace(modelo)) return null;
        var m = modelo.Trim();
        if (MarcaDeModelo.TryGetValue(m, out var exacta)) return exacta;
        var min = m.ToLowerInvariant() + " ";
        return Pistas.FirstOrDefault(p => min.StartsWith(p.Prefijo, StringComparison.Ordinal)).Marca;
    }
}
