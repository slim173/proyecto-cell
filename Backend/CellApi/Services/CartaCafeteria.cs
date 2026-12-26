using System.Data;
using Dapper;

namespace CellApi.Services;

/// <summary>
/// Carta de ejemplo de una cafetería nueva, para que el TPV se pueda usar desde el primer momento.
/// El encargado la cambia después (nombres, precios, categorías) desde «Carta y precios».
/// </summary>
public static class CartaCafeteria
{
    // (nombre por idioma es|en|fr|ar, color, icono, productos: (nombre es|en|fr|ar, precio, icono))
    private static readonly (string Nombre, string Color, string Icono, (string Nombre, decimal Precio, string Icono)[] Productos)[] Carta =
    [
        ("Cafés|Coffee|Cafés|قهوة", "#8b5a2b", "☕",
        [
            ("Café solo|Espresso|Expresso|إسبريسو", 1.20m, "☕"),
            ("Café cortado|Cortado|Noisette|كورتادو", 1.30m, "☕"),
            ("Café con leche|Latte|Café au lait|قهوة بالحليب", 1.50m, "🥛"),
            ("Capuchino|Cappuccino|Cappuccino|كابتشينو", 1.80m, "☕"),
            ("Té / infusión|Tea|Thé / infusion|شاي", 1.40m, "🍵"),
            ("Cacao|Hot chocolate|Chocolat chaud|شوكولاتة ساخنة", 1.80m, "🍫"),
        ]),
        ("Bebidas|Drinks|Boissons|مشروبات", "#0ea5e9", "🧃",
        [
            ("Agua|Water|Eau|ماء", 1.00m, "💧"),
            ("Refresco|Soft drink|Soda|مشروب غازي", 2.00m, "🥤"),
            ("Zumo natural|Fresh juice|Jus frais|عصير طبيعي", 2.50m, "🍊"),
            ("Cerveza|Beer|Bière|بيرة", 2.00m, "🍺"),
        ]),
        ("Desayunos|Breakfast|Petit-déjeuner|فطور", "#f59e0b", "🥐",
        [
            ("Tostada|Toast|Tartine|خبز محمص", 1.80m, "🍞"),
            ("Tostada con tomate|Toast with tomato|Tartine à la tomate|خبز محمص بالطماطم", 2.20m, "🍅"),
            ("Croissant|Croissant|Croissant|كرواسون", 1.50m, "🥐"),
            ("Magdalena|Muffin|Madeleine|مادلين", 1.20m, "🧁"),
        ]),
        ("Comida|Food|Repas|طعام", "#16a34a", "🥪",
        [
            ("Bocadillo|Sandwich|Sandwich|ساندويتش", 3.50m, "🥖"),
            ("Sándwich mixto|Ham and cheese toastie|Croque-monsieur|ساندويتش جبن", 3.00m, "🥪"),
            ("Tapa del día|Tapa of the day|Tapa du jour|طبق اليوم", 2.50m, "🍢"),
        ]),
    ];

    private static string En(string textos, string idioma)
    {
        var partes = textos.Split('|');
        var i = idioma switch { "en" => 1, "fr" => 2, "ar" => 3, _ => 0 };
        return partes[Math.Min(i, partes.Length - 1)];
    }

    /// <summary>
    /// Prepara una cafetería nueva según su país (Marruecos si no se dice otro): moneda, IVA/TVA, hora,
    /// formas de pago y una carta de ejemplo (solo si la empresa aún no tiene productos).
    /// </summary>
    public static async Task SembrarAsync(IDbConnection conn, string? pais = null)
    {
        var perfil = PerfilPais.DeCafeteria(pais);
        await conn.ExecuteAsync(@"
            INSERT INTO configuracion (clave, valor, descripcion) VALUES
                ('iva_porcentaje', @Iva,     'IVA por defecto (%)'),
                ('moneda',         @Moneda,  'Moneda'),
                ('zona_horaria',   @Zona,    'Zona horaria'),
                ('cafe_metodos',   @Metodos, 'Formas de pago del TPV'),
                ('empresa_pais',   @Pais,    'País'),
                ('ticket_formato', 'ticket_80mm', 'Formato de impresión')
            ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor",
            new
            {
                Iva     = perfil.Iva.ToString(System.Globalization.CultureInfo.InvariantCulture),
                perfil.Moneda, Zona = perfil.ZonaHoraria, Metodos = string.Join(",", perfil.Metodos), perfil.Pais,
            });

        if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM productos)")) return;
        if (perfil == PerfilPais.Marruecos)
        {
            await SembrarMarruecosAsync(conn);
            return;
        }
        var idioma = await conn.ExecuteScalarAsync<string?>("SELECT valor FROM configuracion WHERE clave = 'idioma'") ?? "es";

        var ordenCat = 0;
        var ids  = new Dictionary<string, int>();
        var cats = new Dictionary<string, int>();
        foreach (var (nombre, color, iconoCat, productos) in Carta)
        {
            var catId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO categorias (nombre, color, orden, icono) VALUES (@Nombre, @Color, @Orden, @Icono) RETURNING id",
                new { Nombre = En(nombre, idioma), Color = color, Orden = ++ordenCat, Icono = iconoCat });
            var orden = 0;
            foreach (var (prod, precio, icono) in productos)
                ids[prod.Split('|')[0]] = await conn.ExecuteScalarAsync<int>(@"
                    INSERT INTO productos (nombre, categoria_id, precio_venta, controla_stock, orden, icono, a_cocina, sella)
                    VALUES (@Nombre, @CatId, @Precio, false, @Orden, @Icono, @Cocina, @Sella) RETURNING id",
                    new { Nombre = En(prod, idioma), CatId = catId, Precio = precio, Orden = ++orden, Icono = icono,
                          Cocina = ACocina.Contains(icono), Sella = ordenCat == 1 });
            cats[nombre.Split('|')[0]] = catId;
        }

        // Tarifa de ejemplo: en la terraza todo un 10 % más caro (redondeado a 5 céntimos)
        var terraza = await conn.ExecuteScalarAsync<int>(
            "INSERT INTO tarifas (nombre, color, orden) VALUES (@Nombre, '#0d9488', 1) RETURNING id",
            new { Nombre = En("Terraza|Terrace|Terrasse|التراس", idioma) });
        await conn.ExecuteAsync(@"
            INSERT INTO tarifa_precios (tarifa_id, producto_id, precio)
            SELECT @T, id, ROUND(precio_venta * 1.10 / 0.05) * 0.05 FROM productos", new { T = terraza });

        await SembrarExtrasAsync(conn, idioma, ids, cats);
    }

    /// <summary>Lo que se prepara en cocina (tostadas, bocadillos, tapas…).</summary>
    private static readonly HashSet<string> ACocina = ["🍞", "🍅", "🥖", "🥪", "🍢"];

    /// <summary>Opciones, un menú, happy hour, mesas, ingredientes y la tarjeta de fidelidad de ejemplo.</summary>
    private static async Task SembrarExtrasAsync(IDbConnection conn, string idioma, Dictionary<string, int> ids, Dictionary<string, int> cats)
    {
        async Task<int> Grupo(string nombre, bool obligatorio, bool multiple, int orden, (string Nombre, decimal Precio)[] opciones, params string[] productos)
        {
            var g = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO cafe_opcion_grupos (nombre, obligatorio, multiple, orden) VALUES (@N, @O, @M, @Orden) RETURNING id",
                new { N = En(nombre, idioma), O = obligatorio, M = multiple, Orden = orden });
            var i = 0;
            foreach (var (n, precio) in opciones)
                await conn.ExecuteAsync("INSERT INTO cafe_opciones (grupo_id, nombre, precio, orden) VALUES (@G, @N, @P, @O)",
                    new { G = g, N = En(n, idioma), P = precio, O = ++i });
            foreach (var prod in productos)
                if (ids.TryGetValue(prod, out var pid))
                    await conn.ExecuteAsync("INSERT INTO cafe_producto_grupos (producto_id, grupo_id) VALUES (@P, @G)", new { P = pid, G = g });
            return g;
        }

        await Grupo("Leche|Milk|Lait|حليب", false, false, 1,
            [("Entera|Whole|Entier|كامل", 0), ("Desnatada|Skimmed|Écrémé|خالي الدسم", 0), ("Sin lactosa|Lactose-free|Sans lactose|بدون لاكتوز", 0), ("Avena|Oat|Avoine|شوفان", 0.30m)],
            "Café cortado", "Café con leche", "Capuchino", "Cacao");
        await Grupo("Tamaño|Size|Taille|الحجم", false, false, 2,
            [("Normal|Regular|Normal|عادي", 0), ("Grande|Large|Grand|كبير", 0.50m)],
            "Café con leche", "Capuchino", "Cacao", "Té / infusión");
        await Grupo("Extras|Extras|Suppléments|إضافات", false, true, 3,
            [("Doble de café|Extra shot|Double café|جرعة إضافية", 0.40m), ("Nata|Whipped cream|Chantilly|كريمة", 0.30m), ("Sacarina|Sweetener|Édulcorant|مُحلّي", 0)],
            "Café solo", "Café cortado", "Café con leche", "Capuchino", "Cacao");
        await Grupo("Tostada|Toast|Tartine|خبز محمص", false, false, 4,
            [("Aceite|Olive oil|Huile d'olive|زيت زيتون", 0), ("Mantequilla y mermelada|Butter and jam|Beurre et confiture|زبدة ومربى", 0), ("Jamón|Ham|Jambon|لحم", 1.00m)],
            "Tostada");

        // Un menú: es un producto más, con opciones obligatorias para elegir lo que lleva
        if (cats.TryGetValue("Desayunos", out var desayunos))
        {
            ids["Desayuno completo"] = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO productos (nombre, categoria_id, precio_venta, controla_stock, orden, icono, a_cocina)
                VALUES (@N, @C, 3.50, false, 0, '🍳', true) RETURNING id",
                new { N = En("Menú desayuno|Breakfast deal|Formule petit-déj|عرض الفطور", idioma), C = desayunos });
            await Grupo("Bebida del menú|Deal drink|Boisson de la formule|مشروب العرض", true, false, 5,
                [("Café con leche|Latte|Café au lait|قهوة بالحليب", 0), ("Café solo|Espresso|Expresso|إسبريسو", 0), ("Té / infusión|Tea|Thé|شاي", 0), ("Zumo natural|Fresh juice|Jus frais|عصير طبيعي", 0.50m)],
                "Desayuno completo");
            await Grupo("Tostada del menú|Deal toast|Tartine de la formule|خبز العرض", true, false, 6,
                [("Tomate y aceite|Tomato and oil|Tomate et huile|طماطم وزيت", 0), ("Mantequilla y mermelada|Butter and jam|Beurre et confiture|زبدة ومربى", 0), ("Croissant|Croissant|Croissant|كرواسون", 0)],
                "Desayuno completo");
        }

        // Happy hour: de lunes a viernes de 17:00 a 19:00, cerveza y refrescos más baratos
        var happy = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO tarifas (nombre, color, orden, hora_desde, hora_hasta, dias) VALUES (@N, '#db2777', 2, '17:00', '19:00', 31) RETURNING id",
            new { N = En("Happy hour|Happy hour|Happy hour|ساعة سعيدة", idioma) });
        foreach (var (prod, precio) in new[] { ("Cerveza", 1.50m), ("Refresco", 1.50m) })
            if (ids.TryGetValue(prod, out var pid))
                await conn.ExecuteAsync("INSERT INTO tarifa_precios (tarifa_id, producto_id, precio) VALUES (@T, @P, @Precio)",
                    new { T = happy, P = pid, Precio = precio });

        // Mesas de la sala y de la terraza
        var mesa = En("Mesa|Table|Table|طاولة", idioma);
        var terraza = En("Terraza|Terrace|Terrasse|التراس", idioma);
        var sala = En("Sala|Indoors|Salle|الصالة", idioma);
        for (var i = 1; i <= 10; i++)
            await conn.ExecuteAsync("INSERT INTO cafe_mesas (nombre, zona, orden) VALUES (@N, @Z, @O)",
                new { N = i <= 6 ? $"{mesa} {i}" : $"{terraza} {i - 6}", Z = i <= 6 ? sala : terraza, O = i });

        // Ingredientes con su receta (para el stock y el coste de cada producto)
        async Task<int> Ingrediente(string nombre, string unidad, decimal stock, decimal minimo, decimal coste) =>
            await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO cafe_ingredientes (nombre, unidad, stock, minimo, coste) VALUES (@N, @U, @S, @M, @C) RETURNING id",
                new { N = En(nombre, idioma), U = unidad, S = stock, M = minimo, C = coste });
        var cafe  = await Ingrediente("Café en grano|Coffee beans|Café en grains|حبوب القهوة", "kg", 5, 1, 18);
        var leche = await Ingrediente("Leche|Milk|Lait|حليب", "l", 24, 6, 0.95m);
        var pan   = await Ingrediente("Pan|Bread|Pain|خبز", "ud", 40, 10, 0.30m);
        var tom   = await Ingrediente("Tomate triturado|Crushed tomato|Tomate concassée|طماطم مهروسة", "kg", 3, 0.5m, 2.40m);
        foreach (var (prod, ing, cant) in new[]
                 {
                     ("Café solo", cafe, 0.008m), ("Café cortado", cafe, 0.008m), ("Café cortado", leche, 0.03m),
                     ("Café con leche", cafe, 0.008m), ("Café con leche", leche, 0.15m), ("Capuchino", cafe, 0.008m),
                     ("Capuchino", leche, 0.12m), ("Cacao", leche, 0.2m), ("Tostada", pan, 1m), ("Tostada con tomate", pan, 1m),
                     ("Tostada con tomate", tom, 0.05m), ("Bocadillo", pan, 1m), ("Desayuno completo", cafe, 0.008m),
                     ("Desayuno completo", leche, 0.15m), ("Desayuno completo", pan, 1m),
                 })
            if (ids.TryGetValue(prod, out var pid))
                await conn.ExecuteAsync("INSERT INTO cafe_recetas (producto_id, ingrediente_id, cantidad) VALUES (@P, @I, @C)",
                    new { P = pid, I = ing, C = cant });

        // Tarjeta de fidelidad (10 cafés = 1 gratis) y propinas al cobrar
        await conn.ExecuteAsync(@"
            INSERT INTO configuracion (clave, valor, descripcion) VALUES
                ('cafe_sellos_regalo', '10', 'Sellos de la tarjeta de fidelidad para un regalo'),
                ('cafe_propinas', '1', 'Preguntar propina al cobrar')
            ON CONFLICT (clave) DO NOTHING");
    }

    // ══════════════════ Marruecos ══════════════════
    // Carta típica de un café marroquí, en francés (nombre) y árabe (nombre_ar), con precios en dírhams.

    private static readonly (string Fr, string Ar, string Color, string Icono, (string Fr, string Ar, decimal Precio, string Icono)[] Productos)[] CartaMarruecos =
    [
        ("Cafés et thés", "القهوة والشاي", "#8b5a2b", "☕",
        [
            ("Café noir",               "قهوة سوداء",        10m, "☕"),
            ("Café crème",              "قهوة كريمة",        12m, "☕"),
            ("Nous-nous",               "نص نص",             12m, "🥛"),
            ("Café au lait",            "قهوة بالحليب",      12m, "🥛"),
            ("Thé à la menthe (verre)", "كأس أتاي بالنعناع", 8m,  "🍵"),
            ("Théière de thé à la menthe", "براد أتاي بالنعناع", 20m, "🍵"),
            ("Chocolat chaud",          "شوكولاتة ساخنة",    15m, "🍫"),
        ]),
        ("Jus et boissons", "العصائر والمشروبات", "#0ea5e9", "🧃",
        [
            ("Jus d'orange",            "عصير البرتقال",     12m, "🍊"),
            ("Jus d'avocat",            "عصير الأفوكادو",    18m, "🥑"),
            ("Panaché",                 "باناشي",            18m, "🍹"),
            ("Eau minérale",            "ماء معدني",         6m,  "💧"),
            ("Eau gazeuse",             "ماء غازي",          8m,  "💧"),
            ("Soda",                    "مشروب غازي",        10m, "🥤"),
        ]),
        ("Petit-déjeuner", "الفطور", "#f59e0b", "🥐",
        [
            ("Msemen",                  "مسمن",              5m,  "🥙"),
            ("Baghrir",                 "بغرير",             5m,  "🥞"),
            ("Harcha",                  "حرشة",              5m,  "🍪"),
            ("Croissant",               "كرواسون",           5m,  "🥐"),
            ("Pain au chocolat",        "خبز بالشوكولاتة",   6m,  "🥐"),
            ("Omelette",                "أومليت",            20m, "🍳"),
        ]),
        ("Snack", "سناك", "#16a34a", "🥪",
        [
            ("Harira",                  "حريرة",             10m, "🍲"),
            ("Salade marocaine",        "سلطة مغربية",       15m, "🥗"),
            ("Sandwich thon",           "ساندويتش التونة",   20m, "🥖"),
            ("Panini poulet",           "بانيني بالدجاج",    25m, "🥪"),
        ]),
    ];

    /// <summary>Lo que se prepara en cocina en un café marroquí.</summary>
    private static readonly HashSet<string> ACocinaMarruecos = ["🥙", "🥞", "🍪", "🍳", "🍲", "🥗", "🥖", "🥪"];

    private static async Task SembrarMarruecosAsync(IDbConnection conn)
    {
        var ids  = new Dictionary<string, int>();
        var cats = new Dictionary<string, int>();
        var ordenCat = 0;
        foreach (var (fr, ar, color, iconoCat, productos) in CartaMarruecos)
        {
            var catId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO categorias (nombre, nombre_ar, color, orden, icono) VALUES (@Fr, @Ar, @Color, @Orden, @Icono) RETURNING id",
                new { Fr = fr, Ar = ar, Color = color, Orden = ++ordenCat, Icono = iconoCat });
            cats[fr] = catId;
            var orden = 0;
            foreach (var (pfr, par, precio, icono) in productos)
                ids[pfr] = await conn.ExecuteScalarAsync<int>(@"
                    INSERT INTO productos (nombre, nombre_ar, categoria_id, precio_venta, controla_stock, orden, icono, a_cocina, sella)
                    VALUES (@Fr, @Ar, @CatId, @Precio, false, @Orden, @Icono, @Cocina, @Sella) RETURNING id",
                    new { Fr = pfr, Ar = par, CatId = catId, Precio = precio, Orden = ++orden, Icono = icono,
                          Cocina = ACocinaMarruecos.Contains(icono), Sella = ordenCat == 1 });
        }

        // Formules: productos con opciones obligatorias. La del ftour, apagada: se enciende en Ramadán.
        async Task<int> Formula(string fr, string ar, string cat, decimal precio, string icono, bool activo) =>
            ids[fr] = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO productos (nombre, nombre_ar, categoria_id, precio_venta, controla_stock, orden, activo, icono, a_cocina)
                VALUES (@Fr, @Ar, @C, @P, false, 0, @Activo, @Icono, true) RETURNING id",
                new { Fr = fr, Ar = ar, C = cats[cat], P = precio, Activo = activo, Icono = icono });
        await Formula("Petit-déjeuner marocain", "فطور مغربي", "Petit-déjeuner", 30m, "🍳", true);
        await Formula("Ftour Ramadan", "فطور رمضان", "Snack", 45m, "🌙", false);

        async Task Grupo(string nombre, bool obligatorio, bool multiple, int orden, (string Nombre, decimal Precio)[] opciones, params string[] productos)
        {
            var g = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO cafe_opcion_grupos (nombre, obligatorio, multiple, orden) VALUES (@N, @O, @M, @Orden) RETURNING id",
                new { N = nombre, O = obligatorio, M = multiple, Orden = orden });
            var i = 0;
            foreach (var (n, precio) in opciones)
                await conn.ExecuteAsync("INSERT INTO cafe_opciones (grupo_id, nombre, precio, orden) VALUES (@G, @N, @P, @O)",
                    new { G = g, N = n, P = precio, O = ++i });
            foreach (var prod in productos)
                if (ids.TryGetValue(prod, out var pid))
                    await conn.ExecuteAsync("INSERT INTO cafe_producto_grupos (producto_id, grupo_id) VALUES (@P, @G)", new { P = pid, G = g });
        }

        await Grupo("Sucre", false, false, 1,
            [("Normal", 0), ("Peu de sucre", 0), ("Sans sucre", 0)],
            "Café noir", "Café crème", "Nous-nous", "Café au lait", "Thé à la menthe (verre)", "Théière de thé à la menthe",
            "Jus d'orange", "Jus d'avocat", "Panaché");
        await Grupo("Café", false, false, 2,
            [("Normal", 0), ("Serré", 0), ("Allongé", 0)],
            "Café noir", "Café crème");
        await Grupo("Herbes du thé", false, true, 3,
            [("Menthe", 0), ("Absinthe (chiba)", 0), ("Verveine (louiza)", 0)],
            "Thé à la menthe (verre)", "Théière de thé à la menthe");
        await Grupo("Garniture", false, true, 4,
            [("Miel", 2m), ("Amlou", 5m), ("Fromage", 3m), ("Beurre et confiture", 2m), ("Huile d'olive", 0)],
            "Msemen", "Baghrir", "Harcha");
        await Grupo("Boisson chaude", true, false, 5,
            [("Café noir", 0), ("Café crème", 0), ("Nous-nous", 0), ("Thé à la menthe", 0)],
            "Petit-déjeuner marocain");
        await Grupo("Jus", true, false, 6,
            [("Jus d'orange", 0), ("Jus d'avocat", 5m)],
            "Petit-déjeuner marocain");
        await Grupo("Accompagnement", true, false, 7,
            [("Msemen", 0), ("Baghrir", 0), ("Harcha", 0), ("Croissant", 0)],
            "Petit-déjeuner marocain");

        // Terrasse: un poco más cara (redondeado a medio dírham)
        var terrasse = await conn.ExecuteScalarAsync<int>(
            "INSERT INTO tarifas (nombre, color, orden) VALUES ('Terrasse', '#0d9488', 1) RETURNING id");
        await conn.ExecuteAsync(@"
            INSERT INTO tarifa_precios (tarifa_id, producto_id, precio)
            SELECT @T, id, ROUND(precio_venta * 1.10 / 0.5) * 0.5 FROM productos", new { T = terrasse });

        // Happy hour de zumos, de lunes a viernes de 16:00 a 18:00
        var happy = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO tarifas (nombre, color, orden, hora_desde, hora_hasta, dias) VALUES ('Happy hour jus', '#db2777', 2, '16:00', '18:00', 31) RETURNING id");
        foreach (var (prod, precio) in new[] { ("Jus d'orange", 10m), ("Panaché", 15m), ("Jus d'avocat", 15m) })
            await conn.ExecuteAsync("INSERT INTO tarifa_precios (tarifa_id, producto_id, precio) VALUES (@T, @P, @Precio)",
                new { T = happy, P = ids[prod], Precio = precio });

        // Salle y terrasse (la terraza es lo más importante en un café marroquí)
        for (var i = 1; i <= 14; i++)
            await conn.ExecuteAsync("INSERT INTO cafe_mesas (nombre, zona, orden) VALUES (@N, @Z, @O)",
                new { N = i <= 6 ? $"Table {i}" : $"Terrasse {i - 6}", Z = i <= 6 ? "Salle" : "Terrasse", O = i });

        async Task<int> Ingrediente(string nombre, string unidad, decimal stock, decimal minimo, decimal coste) =>
            await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO cafe_ingredientes (nombre, unidad, stock, minimo, coste) VALUES (@N, @U, @S, @M, @C) RETURNING id",
                new { N = nombre, U = unidad, S = stock, M = minimo, C = coste });
        var cafe    = await Ingrediente("Café en grains", "kg", 5, 1, 120m);
        var lait    = await Ingrediente("Lait", "l", 20, 5, 7m);
        var the     = await Ingrediente("Thé vert", "kg", 2, 0.5m, 90m);
        var menthe  = await Ingrediente("Menthe", "botte", 20, 5, 3m);
        var sucre   = await Ingrediente("Sucre", "kg", 10, 2, 7m);
        var orange  = await Ingrediente("Oranges", "kg", 20, 5, 6m);
        var farine  = await Ingrediente("Farine", "kg", 10, 2, 8m);
        foreach (var (prod, ing, cant) in new[]
                 {
                     ("Café noir", cafe, 0.008m), ("Café crème", cafe, 0.008m), ("Café crème", lait, 0.05m),
                     ("Nous-nous", cafe, 0.006m), ("Nous-nous", lait, 0.08m), ("Café au lait", cafe, 0.006m), ("Café au lait", lait, 0.15m),
                     ("Thé à la menthe (verre)", the, 0.003m), ("Thé à la menthe (verre)", menthe, 0.1m), ("Thé à la menthe (verre)", sucre, 0.02m),
                     ("Théière de thé à la menthe", the, 0.012m), ("Théière de thé à la menthe", menthe, 0.4m), ("Théière de thé à la menthe", sucre, 0.08m),
                     ("Chocolat chaud", lait, 0.2m), ("Jus d'orange", orange, 0.5m), ("Msemen", farine, 0.08m), ("Harcha", farine, 0.06m),
                     ("Baghrir", farine, 0.05m), ("Petit-déjeuner marocain", orange, 0.5m), ("Petit-déjeuner marocain", farine, 0.08m),
                 })
            await conn.ExecuteAsync("INSERT INTO cafe_recetas (producto_id, ingrediente_id, cantidad) VALUES (@P, @I, @C)",
                new { P = ids[prod], I = ing, C = cant });

        await conn.ExecuteAsync(@"
            INSERT INTO configuracion (clave, valor, descripcion) VALUES
                ('cafe_sellos_regalo', '10', 'Sellos de la tarjeta de fidelidad para un regalo'),
                ('cafe_propinas', '1', 'Preguntar propina al cobrar')
            ON CONFLICT (clave) DO NOTHING");
    }
}
