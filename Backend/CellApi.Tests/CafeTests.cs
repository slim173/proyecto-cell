using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CellApi.Tests;

/// <summary>TPV de cafetería: alta de la empresa, cobro en mostrador, carta, fichajes, permisos e informe.</summary>
public class CafeTests(ApiFixture f) : IClassFixture<ApiFixture>
{
    private async Task<HttpClient> CafeteriaAsync()
    {
        if (await f.SqlAsync<bool>("SELECT EXISTS (SELECT 1 FROM empresas_tenant WHERE nombre = 'Café Prueba')"))
            return await f.LoginAsync("cafe1", ApiFixture.AdminPassword);

        var e = await f.Raiz.PostAsJsonAsync("api/empresas-tenant", new
        {
            Nombre = "Café Prueba", AdminUsername = "cafe1", ApiFixture.AdminPassword, Tipo = "cafeteria", Pais = "ES",
        }).DatosAsync();
        Assert.Equal("cafeteria", e.GetProperty("tipo").GetString());
        var api = await f.LoginAsync("cafe1", ApiFixture.AdminPassword);
        await api.PostAsJsonAsync("api/usuarios",
            new { Username = "camarero1", Nombre = "Luis", Password = "secreto1", Rol = "empleado" }).DatosAsync();
        await api.PostAsJsonAsync("api/caja/abrir", new { EfectivoApertura = 50m }).DatosAsync();
        return api;
    }

    private static int Producto(JsonElement carta, string nombre) =>
        carta.GetProperty("productos").EnumerateArray()
             .First(p => p.GetProperty("nombre").GetString() == nombre).GetProperty("id").GetInt32();

    [Fact]
    public async Task Una_cafeteria_nueva_entra_como_cafeteria_con_su_carta_e_IVA_de_hosteleria()
    {
        await CafeteriaAsync();
        var login = await f.Anonimo.PostAsJsonAsync("api/auth/login",
            new { Username = "cafe1", Password = ApiFixture.AdminPassword }).DatosAsync();
        Assert.Equal("cafeteria", login.GetProperty("tipoEmpresa").GetString());

        var taller = await f.Anonimo.PostAsJsonAsync("api/auth/login",
            new { Username = "admin", Password = ApiFixture.AdminPassword }).DatosAsync();
        Assert.Equal("taller", taller.GetProperty("tipoEmpresa").GetString());

        var carta = await (await CafeteriaAsync()).DatosAsync("api/cafe/carta");
        Assert.Equal(10m, carta.Dec("iva"));
        Assert.True(carta.GetProperty("categorias").GetArrayLength() >= 4);
        Assert.Contains(carta.GetProperty("tarifas").EnumerateArray(), t => t.GetProperty("nombre").GetString() == "Terraza");
        Assert.True(carta.GetProperty("productos").GetArrayLength() > 10);

        var r = await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Mal tipo", AdminUsername = "maltipo", ApiFixture.AdminPassword, Tipo = "panaderia" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Cobrar_en_mostrador_usa_los_precios_de_la_carta_con_IVA_incluido_y_no_toca_el_stock()
    {
        var api   = await CafeteriaAsync();
        var carta = await api.DatosAsync("api/cafe/carta");
        int cafe = Producto(carta, "Café solo"), tostada = Producto(carta, "Tostada");

        var cobro = await api.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new[] { new { ProductoId = cafe, Cantidad = 1 }, new { ProductoId = tostada, Cantidad = 1 },
                             new { ProductoId = cafe, Cantidad = 1 } },
            MetodoPago = "efectivo", Entregado = 5m,
        }).DatosAsync();
        Assert.Equal(4.20m, cobro.Dec("total"));       // 2 × 1,20 + 1,80
        Assert.Equal(0.80m, cobro.Dec("cambio"));

        var id    = cobro.GetProperty("id").GetInt32();
        var venta = await api.DatosAsync($"api/ventas/{id}");
        Assert.Equal(3.82m, venta.Dec("baseImponible"));
        Assert.Equal(0.38m, venta.Dec("importeIva"));
        Assert.Equal(2, venta.GetProperty("detalles").GetArrayLength());   // los dos cafés en una línea
        Assert.Equal(3.82m, venta.GetProperty("detalles").EnumerateArray().Sum(d => d.Dec("subtotal")));
        Assert.Equal(4.20m, venta.GetProperty("detalles").EnumerateArray().Sum(d => d.Dec("importeConIva")));
        Assert.False(string.IsNullOrEmpty(venta.GetProperty("numeroFactura").GetString()));

        Assert.Equal("cafe1", await f.SqlAsync<string>($"SELECT usuario FROM emp_cafe_prueba.ventas WHERE id = {id}"));
        Assert.Equal(0, await f.SqlAsync<int>($"SELECT stock FROM emp_cafe_prueba.productos WHERE id = {cafe}"));
        Assert.True(await f.SqlAsync<decimal>(
            "SELECT total_efectivo FROM emp_cafe_prueba.caja_sesiones WHERE estado = 'abierta'") >= 4.20m);

        // El ticket de 80 mm se abre con el enlace firmado
        var pdf = await f.Anonimo.GetAsync($"api/ventas/{id}/pdf?t={cobro.GetProperty("tokenPublico").GetString()}&formato=ticket_80mm");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);

        // Dinero insuficiente, pago raro, ticket vacío o cantidades imposibles
        async Task Falla(object dto) =>
            Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsJsonAsync("api/cafe/cobrar", dto)).StatusCode);
        await Falla(new { Lineas = new[] { new { ProductoId = cafe, Cantidad = 1 } }, MetodoPago = "efectivo", Entregado = 1m });
        await Falla(new { Lineas = new[] { new { ProductoId = cafe, Cantidad = 1 } }, MetodoPago = "cheque" });
        await Falla(new { Lineas = Array.Empty<object>(), MetodoPago = "tarjeta" });
        await Falla(new { Lineas = new[] { new { ProductoId = cafe, Cantidad = -3 } }, MetodoPago = "tarjeta" });
        await Falla(new { Lineas = new[] { new { ProductoId = 999999, Cantidad = 1 } }, MetodoPago = "tarjeta" });
    }

    [Fact]
    public async Task El_encargado_cambia_precios_y_un_producto_quitado_ya_no_se_vende()
    {
        var api   = await CafeteriaAsync();
        var carta = await api.DatosAsync("api/cafe/carta");
        var catId = carta.GetProperty("categorias")[0].GetProperty("id").GetInt32();

        var id = (await api.PostAsJsonAsync("api/cafe/productos",
            new { Nombre = "Batido", CategoriaId = catId, Precio = 3.456m, Activo = true }).DatosAsync()).GetInt32();
        Assert.Equal(3.46m, await f.SqlAsync<decimal>($"SELECT precio_venta FROM emp_cafe_prueba.productos WHERE id = {id}"));

        await api.PostAsJsonAsync("api/cafe/productos",
            new { Id = id, Nombre = "Batido", CategoriaId = catId, Precio = 4m, Activo = true }).DatosAsync();
        var cobro = await api.PostAsJsonAsync("api/cafe/cobrar",
            new { Lineas = new[] { new { ProductoId = id, Cantidad = 2 } }, MetodoPago = "tarjeta" }).DatosAsync();
        Assert.Equal(8m, cobro.Dec("total"));

        // Ya vendido: al borrarlo solo se oculta, y deja de poder cobrarse
        (await api.DeleteAsync($"api/cafe/productos/{id}")).EnsureSuccessStatusCode();
        Assert.False(await f.SqlAsync<bool>($"SELECT activo FROM emp_cafe_prueba.productos WHERE id = {id}"));
        var r = await api.PostAsJsonAsync("api/cafe/cobrar",
            new { Lineas = new[] { new { ProductoId = id, Cantidad = 1 } }, MetodoPago = "tarjeta" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);

        // Una categoría con productos no se borra
        Assert.Equal(HttpStatusCode.BadRequest, (await api.DeleteAsync($"api/cafe/categorias/{catId}")).StatusCode);
    }

    [Fact]
    public async Task El_camarero_cobra_y_ficha_pero_no_toca_la_carta_ni_ve_el_informe_ni_las_ventas_de_otros()
    {
        var jefe     = await CafeteriaAsync();
        var camarero = await f.LoginAsync("camarero1", "secreto1");
        var cafe     = Producto(await camarero.DatosAsync("api/cafe/carta"), "Café con leche");

        Assert.Equal(HttpStatusCode.Forbidden, (await camarero.PostAsJsonAsync("api/cafe/productos",
            new { Id = cafe, Nombre = "Gratis", Precio = 0m, Activo = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await camarero.GetAsync("api/cafe/informe")).StatusCode);

        var suya = (await camarero.PostAsJsonAsync("api/cafe/cobrar",
            new { Lineas = new[] { new { ProductoId = cafe, Cantidad = 1 } }, MetodoPago = "bizum" }).DatosAsync())
            .GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.Forbidden, (await camarero.PostAsync($"api/cafe/ventas/{suya}/anular", null)).StatusCode);

        var vistas = (await camarero.DatosAsync("api/cafe/ventas")).EnumerateArray().ToList();
        Assert.NotEmpty(vistas);
        Assert.All(vistas, v => Assert.Equal("camarero1", v.GetProperty("usuario").GetString()));

        // Fichaje: no se puede entrar dos veces ni salir sin entrar
        await camarero.PostAsync("api/cafe/fichaje/entrada", null).DatosAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await camarero.PostAsync("api/cafe/fichaje/entrada", null)).StatusCode);
        Assert.True((await camarero.DatosAsync("api/cafe/fichaje")).GetProperty("dentro").GetBoolean());
        await camarero.PostAsync("api/cafe/fichaje/salida", null).DatosAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await camarero.PostAsync("api/cafe/fichaje/salida", null)).StatusCode);

        await jefe.PostAsync("api/cafe/fichaje/entrada", null).DatosAsync();
        var propios = (await camarero.DatosAsync("api/cafe/fichajes?usuario=cafe1")).EnumerateArray().ToList();
        Assert.All(propios, x => Assert.Equal("camarero1", x.GetProperty("usuario").GetString()));
        var todos = (await jefe.DatosAsync("api/cafe/fichajes")).EnumerateArray()
            .Select(x => x.GetProperty("usuario").GetString()).Distinct().ToList();
        Assert.Contains("camarero1", todos);
        Assert.Contains("cafe1", todos);
        await jefe.PostAsync("api/cafe/fichaje/salida", null).DatosAsync();

        // El encargado corrige un fichaje y queda anotado
        var fichaje = propios[0].GetProperty("id").GetInt32();
        var entrada = DateTime.Today.AddDays(-1).AddHours(8);
        (await jefe.PutAsJsonAsync($"api/cafe/fichajes/{fichaje}",
            new { Entrada = entrada, Salida = entrada.AddHours(4), Nota = "Olvidó fichar" })).EnsureSuccessStatusCode();
        Assert.Equal("cafe1", await f.SqlAsync<string>($"SELECT modificado_por FROM emp_cafe_prueba.fichajes WHERE id = {fichaje}"));
        Assert.Equal(HttpStatusCode.BadRequest, (await jefe.PutAsJsonAsync($"api/cafe/fichajes/{fichaje}",
            new { Entrada = entrada, Salida = entrada.AddHours(-1) })).StatusCode);

        // Anula el encargado: la venta deja de contar en el informe
        var antes = await jefe.DatosAsync("api/cafe/informe");
        (await jefe.PostAsync($"api/cafe/ventas/{suya}/anular", null)).EnsureSuccessStatusCode();
        var despues = await jefe.DatosAsync("api/cafe/informe");
        Assert.Equal(antes.Dec("total") - 1.50m, despues.Dec("total"));
        Assert.Equal(antes.GetProperty("anuladas").GetInt32() + 1, despues.GetProperty("anuladas").GetInt32());
        Assert.DoesNotContain(despues.GetProperty("porProducto").EnumerateArray(), p => p.GetProperty("clave").GetString() == "Café con leche");
    }

    [Fact]
    public async Task Sin_caja_abierta_no_se_cobra()
    {
        var api = await CafeteriaAsync();
        var cafe = Producto(await api.DatosAsync("api/cafe/carta"), "Agua");
        await f.SqlAsync<int>("UPDATE emp_cafe_prueba.caja_sesiones SET estado = 'cerrada', fecha_cierre = NOW() WHERE estado = 'abierta' RETURNING 1");
        try
        {
            var r = await api.PostAsJsonAsync("api/cafe/cobrar",
                new { Lineas = new[] { new { ProductoId = cafe, Cantidad = 1 } }, MetodoPago = "tarjeta" });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("caja", await r.Content.ReadAsStringAsync());
        }
        finally
        {
            await api.PostAsJsonAsync("api/caja/abrir", new { EfectivoApertura = 50m }).DatosAsync();
        }
    }

    private static int Tarifa(JsonElement carta, string nombre) =>
        carta.GetProperty("tarifas").EnumerateArray()
             .First(t => t.GetProperty("nombre").GetString() == nombre).GetProperty("id").GetInt32();

    [Fact]
    public async Task Con_la_tarifa_de_terraza_se_cobra_a_su_precio_y_lo_que_no_tiene_precio_va_al_de_la_carta()
    {
        var api   = await CafeteriaAsync();
        var carta = await api.DatosAsync("api/cafe/carta");
        int terraza = Tarifa(carta, "Terraza"), cafe = Producto(carta, "Café solo"), agua = Producto(carta, "Agua");
        Assert.Equal(1.30m, carta.GetProperty("tarifas").EnumerateArray().First(t => t.GetProperty("id").GetInt32() == terraza)
                                 .GetProperty("precios").GetProperty(cafe.ToString()).GetDecimal());   // 1,20 + 10 % → 1,30

        // El agua vuelve al precio de la carta; el café en terraza pasa a 1,50
        (await api.PutAsJsonAsync($"api/cafe/tarifas/{terraza}/precios", new object[]
        {
            new { ProductoId = agua, Precio = (decimal?)null }, new { ProductoId = cafe, Precio = (decimal?)1.5m },
        })).EnsureSuccessStatusCode();

        var cobro = await api.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new[] { new { ProductoId = cafe, Cantidad = 2 }, new { ProductoId = agua, Cantidad = 1 } },
            MetodoPago = "tarjeta", TarifaId = terraza,
        }).DatosAsync();
        Assert.Equal(4.00m, cobro.Dec("total"));   // 2 × 1,50 + 1,00
        var id = cobro.GetProperty("id").GetInt32();
        Assert.Equal("Terraza", await f.SqlAsync<string>($"SELECT tarifa FROM emp_cafe_prueba.ventas WHERE id = {id}"));

        var hoy = DateTime.Today.ToString("yyyy-MM-dd");
        var inf = await api.DatosAsync($"api/cafe/informe?desde={hoy}&hasta={hoy}");
        Assert.Contains(inf.GetProperty("porTarifa").EnumerateArray(), x => x.GetProperty("clave").GetString() == "Terraza");

        // Una tarifa desactivada ya no se puede usar en el TPV
        (await api.PostAsJsonAsync("api/cafe/tarifas", new { Id = terraza, Nombre = "Terraza", Color = "#0d9488", Activo = false }))
            .EnsureSuccessStatusCode();
        var r = await api.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new[] { new { ProductoId = cafe, Cantidad = 1 } }, MetodoPago = "tarjeta", TarifaId = terraza,
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.DoesNotContain((await api.DatosAsync("api/cafe/carta")).GetProperty("tarifas").EnumerateArray(),
                              t => t.GetProperty("id").GetInt32() == terraza);
        (await api.PostAsJsonAsync("api/cafe/tarifas", new { Id = terraza, Nombre = "Terraza", Color = "#0d9488", Activo = true }))
            .EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PostAsJsonAsync("api/cafe/tarifas", new { Nombre = "terraza", Activo = true })).StatusCode);   // repetida
        var camarero = await f.LoginAsync("camarero1", "secreto1");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await camarero.PutAsJsonAsync($"api/cafe/tarifas/{terraza}/precios", new[] { new { ProductoId = cafe, Precio = 0m } })).StatusCode);
    }

    [Fact]
    public async Task La_moneda_se_puede_cambiar_a_dirham_y_sale_en_la_carta_y_en_el_ticket()
    {
        var api = await CafeteriaAsync();
        try
        {
            (await api.PutAsJsonAsync("api/cafe/ajustes", new { Moneda = "MAD", Iva = 10m })).EnsureSuccessStatusCode();
            var carta = await api.DatosAsync("api/cafe/carta");
            Assert.Equal("MAD", carta.GetProperty("moneda").GetString());
            Assert.Equal("DH", carta.GetProperty("simbolo").GetString());
            Assert.Contains(200m, carta.GetProperty("billetes").EnumerateArray().Select(b => b.GetDecimal()));

            var cobro = await api.PostAsJsonAsync("api/cafe/cobrar", new
            {
                Lineas = new[] { new { ProductoId = Producto(carta, "Agua"), Cantidad = 1 } }, MetodoPago = "efectivo",
            }).DatosAsync();
            var pdf = await f.Anonimo.GetAsync($"api/ventas/{cobro.GetProperty("id").GetInt32()}/pdf?t={cobro.GetProperty("tokenPublico").GetString()}&formato=ticket_80mm");
            Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);

            Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsJsonAsync("api/cafe/ajustes", new { Moneda = "XXX", Iva = 10m })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsJsonAsync("api/cafe/ajustes", new { Moneda = "EUR", Iva = 50m })).StatusCode);
            var camarero = await f.LoginAsync("camarero1", "secreto1");
            Assert.Equal(HttpStatusCode.Forbidden, (await camarero.PutAsJsonAsync("api/cafe/ajustes", new { Moneda = "EUR", Iva = 10m })).StatusCode);
            Assert.Equal("MAD", (await camarero.DatosAsync("api/cafe/ajustes")).GetProperty("moneda").GetString());
        }
        finally
        {
            await api.PutAsJsonAsync("api/cafe/ajustes", new { Moneda = "EUR", Iva = 10m });
        }
    }

    private static byte[] Png(int ancho, int alto)
    {
        using var bmp = new SkiaSharp.SKBitmap(ancho, alto);
        bmp.Erase(SkiaSharp.SKColors.OrangeRed);
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        return img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray();
    }

    private static MultipartFormDataContent Archivo(byte[] datos, string nombre = "foto.png")
    {
        var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(datos), "archivo", nombre);
        return form;
    }

    [Fact]
    public async Task El_encargado_sube_cambia_y_quita_la_foto_de_un_producto_y_cualquiera_puede_verla()
    {
        var api   = await CafeteriaAsync();
        var carta = await api.DatosAsync("api/cafe/carta");
        var id    = Producto(carta, "Croissant");

        var url1 = (await api.PostAsync($"api/cafe/productos/{id}/imagen", Archivo(Png(1200, 900))).DatosAsync()).GetString()!;
        var foto = await f.Anonimo.GetAsync(url1.TrimStart('/'));
        Assert.Equal(HttpStatusCode.OK, foto.StatusCode);
        using (var leida = SkiaSharp.SKBitmap.Decode(await foto.Content.ReadAsByteArrayAsync()))
            Assert.Equal(640, leida.Width);   // se reduce para que el TPV cargue rápido

        var enCarta = (await api.DatosAsync("api/cafe/carta")).GetProperty("productos").EnumerateArray()
            .First(p => p.GetProperty("id").GetInt32() == id).GetProperty("imagen").GetString();
        Assert.Equal(url1, enCarta);

        // Al cambiarla, la anterior desaparece
        var url2 = (await api.PostAsync($"api/cafe/productos/{id}/imagen", Archivo(Png(300, 300))).DatosAsync()).GetString()!;
        Assert.NotEqual(url1, url2);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Anonimo.GetAsync(url1.TrimStart('/'))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PostAsync($"api/cafe/productos/{id}/imagen", Archivo("no soy una foto"u8.ToArray(), "a.png"))).StatusCode);
        var camarero = await f.LoginAsync("camarero1", "secreto1");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await camarero.PostAsync($"api/cafe/productos/{id}/imagen", Archivo(Png(10, 10)))).StatusCode);

        (await api.DeleteAsync($"api/cafe/productos/{id}/imagen")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await f.Anonimo.GetAsync(url2.TrimStart('/'))).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await api.DatosAsync("api/cafe/carta")).GetProperty("productos").EnumerateArray()
            .First(p => p.GetProperty("id").GetInt32() == id).GetProperty("imagen").ValueKind);
    }

    [Fact]
    public async Task Las_categorias_tienen_icono_y_el_encargado_les_pone_y_quita_foto()
    {
        var api  = await CafeteriaAsync();
        JsonElement Cafes(JsonElement carta) => carta.GetProperty("categorias").EnumerateArray()
            .First(c => c.GetProperty("nombre").GetString() == "Cafés");
        var cat = Cafes(await api.DatosAsync("api/cafe/carta"));
        var id  = cat.GetProperty("id").GetInt32();
        Assert.Equal("☕", cat.GetProperty("icono").GetString());   // la carta de ejemplo trae iconos

        var url = (await api.PostAsync($"api/cafe/categorias/{id}/imagen", Archivo(Png(800, 800))).DatosAsync()).GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await f.Anonimo.GetAsync(url.TrimStart('/'))).StatusCode);
        Assert.Equal(url, Cafes(await api.DatosAsync("api/cafe/carta")).GetProperty("imagen").GetString());

        var camarero = await f.LoginAsync("camarero1", "secreto1");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await camarero.PostAsync($"api/cafe/categorias/{id}/imagen", Archivo(Png(10, 10)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await api.PostAsync("api/cafe/categorias/999999/imagen", Archivo(Png(10, 10)))).StatusCode);

        // Cambiar el icono no toca la foto
        (await api.PostAsJsonAsync("api/cafe/categorias", new
        {
            Id = id, Nombre = "Cafés", Color = cat.GetProperty("color").GetString(),
            Orden = cat.GetProperty("orden").GetInt32(), Activo = true, Icono = "🧋",
        })).EnsureSuccessStatusCode();
        var tras = Cafes(await api.DatosAsync("api/cafe/carta"));
        Assert.Equal("🧋", tras.GetProperty("icono").GetString());
        Assert.Equal(url, tras.GetProperty("imagen").GetString());

        (await api.DeleteAsync($"api/cafe/categorias/{id}/imagen")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await f.Anonimo.GetAsync(url.TrimStart('/'))).StatusCode);
        Assert.Equal(JsonValueKind.Null, Cafes(await api.DatosAsync("api/cafe/carta")).GetProperty("imagen").ValueKind);
    }

    [Fact]
    public async Task Importar_la_carta_desde_un_csv_crea_y_actualiza_productos_categorias_y_tarifas()
    {
        var api = await CafeteriaAsync();
        const string csv = "Categoría;Producto;Precio;Icono;Happy hour\n" +
                           "Cócteles;Mojito;6,50;🍹;4,50\n" +
                           "Cócteles;Piña colada;7 €;;\n" +
                           "Cócteles;Margarita;siete;;\n";

        var vista = await api.PostAsJsonAsync("api/cafe/importar", new { Csv = csv, Previsualizar = true }).DatosAsync();
        Assert.Equal(2, vista.GetProperty("nuevos").GetInt32());
        Assert.False(vista.GetProperty("guardado").GetBoolean());
        Assert.Single(vista.GetProperty("errores").EnumerateArray());   // Margarita: precio no válido
        Assert.DoesNotContain((await api.DatosAsync("api/cafe/carta")).GetProperty("productos").EnumerateArray(),
                              p => p.GetProperty("nombre").GetString() == "Mojito");

        var hecho = await api.PostAsJsonAsync("api/cafe/importar", new { Csv = csv }).DatosAsync();
        Assert.True(hecho.GetProperty("guardado").GetBoolean());
        var carta  = await api.DatosAsync("api/cafe/carta");
        var mojito = carta.GetProperty("productos").EnumerateArray().First(p => p.GetProperty("nombre").GetString() == "Mojito");
        Assert.Equal(6.50m, mojito.Dec("precio"));
        Assert.Equal("🍹", mojito.GetProperty("icono").GetString());
        var happy = Tarifa(carta, "Happy hour");
        Assert.Equal(4.50m, carta.GetProperty("tarifas").EnumerateArray().First(t => t.GetProperty("id").GetInt32() == happy)
                                 .GetProperty("precios").GetProperty(mojito.GetProperty("id").GetInt32().ToString()).GetDecimal());

        // Otra vez con otro precio: se actualiza, no se duplica
        var otra = await api.PostAsJsonAsync("api/cafe/importar",
            new { Csv = "producto,precio\nmojito,\"6,80\"\n" }).DatosAsync();
        Assert.Equal(1, otra.GetProperty("actualizados").GetInt32());
        Assert.Equal(0, otra.GetProperty("nuevos").GetInt32());
        carta = await api.DatosAsync("api/cafe/carta");
        Assert.Single(carta.GetProperty("productos").EnumerateArray(), p => p.GetProperty("nombre").GetString() == "Mojito");

        // Subir un 10 % los cócteles, redondeando a 0,50
        var cocteles = carta.GetProperty("categorias").EnumerateArray()
            .First(c => c.GetProperty("nombre").GetString() == "Cócteles").GetProperty("id").GetInt32();
        (await api.PostAsJsonAsync("api/cafe/precios/ajustar", new { Porcentaje = 10m, Redondeo = 0.5m, CategoriaId = cocteles }))
            .EnsureSuccessStatusCode();
        carta = await api.DatosAsync("api/cafe/carta");
        Assert.Equal(7.50m, carta.GetProperty("productos").EnumerateArray().First(p => p.GetProperty("nombre").GetString() == "Mojito").Dec("precio"));   // 6,80 × 1,1 = 7,48
        Assert.Equal(7.50m, carta.GetProperty("productos").EnumerateArray().First(p => p.GetProperty("nombre").GetString() == "Piña colada").Dec("precio")); // 7,70 → 7,50
        Assert.Equal(1.20m, carta.GetProperty("productos").EnumerateArray().First(p => p.GetProperty("nombre").GetString() == "Café solo").Dec("precio"));   // otra categoría

        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PostAsJsonAsync("api/cafe/importar", new { Csv = "hola;adiós\n1;2" })).StatusCode);
    }

    [Theory]
    [InlineData("1,20", 1.20)]
    [InlineData("1.20", 1.20)]
    [InlineData("12 DH", 12)]
    [InlineData("1.234,50 €", 1234.50)]
    [InlineData("1,234.50", 1234.50)]
    public void Los_precios_escritos_a_mano_se_entienden(string texto, double esperado) =>
        Assert.Equal((decimal)esperado, CellApi.Services.ImportadorCarta.Precio(texto));

    // ══════════ Opciones, mesas, cocina, fidelidad, stock, propinas y carta pública ══════════

    private async Task<HttpClient> CafeteriaConExtrasAsync()
    {
        var api = await CafeteriaAsync();
        (await api.PutAsJsonAsync("api/cafe/ajustes", new { Moneda = "EUR", Iva = 10m, Propinas = true, SellosRegalo = 10 }))
            .EnsureSuccessStatusCode();
        return api;
    }

    private static int Opcion(JsonElement carta, string grupo, string opcion) =>
        carta.GetProperty("grupos").EnumerateArray().First(g => g.GetProperty("nombre").GetString() == grupo)
             .GetProperty("opciones").EnumerateArray().First(o => o.GetProperty("nombre").GetString() == opcion)
             .GetProperty("id").GetInt32();

    [Fact]
    public async Task Las_opciones_suman_su_suplemento_y_los_menus_obligan_a_elegir()
    {
        var api   = await CafeteriaConExtrasAsync();
        var carta = await api.DatosAsync("api/cafe/carta");
        int conLeche = Producto(carta, "Café con leche"), menu = Producto(carta, "Menú desayuno"), solo = Producto(carta, "Café solo");
        int avena = Opcion(carta, "Leche", "Avena"), grande = Opcion(carta, "Tamaño", "Grande"), normal = Opcion(carta, "Tamaño", "Normal");
        int zumo = Opcion(carta, "Bebida del menú", "Zumo natural"), tomate = Opcion(carta, "Tostada del menú", "Tomate y aceite");

        var cobro = await api.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new object[]
            {
                new { ProductoId = conLeche, Cantidad = 2, Opciones = new[] { avena, grande } },
                new { ProductoId = menu, Cantidad = 1, Opciones = new[] { zumo, tomate }, Nota = "tostada poco hecha" },
            },
            MetodoPago = "tarjeta",
        }).DatosAsync();
        Assert.Equal(2 * 2.30m + 4.00m, cobro.Dec("total"));   // (1,50 + 0,30 + 0,50) × 2 + 3,50 + 0,50
        var venta = await api.DatosAsync($"api/ventas/{cobro.GetProperty("id").GetInt32()}");
        Assert.Contains(venta.GetProperty("detalles").EnumerateArray(),
            d => d.GetProperty("descripcion").GetString() == "Café con leche (Avena, Grande)");

        // El menú va a cocina con su nota
        var comandas = await api.DatosAsync("api/cafe/cocina");
        Assert.Contains(comandas.EnumerateArray(), c => c.GetProperty("lineas").EnumerateArray()
            .Any(l => l.GetProperty("nota").GetString() == "tostada poco hecha"));

        async Task<HttpStatusCode> Probar(int producto, params int[] opciones) => (await api.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new[] { new { ProductoId = producto, Cantidad = 1, Opciones = opciones } }, MetodoPago = "tarjeta",
        })).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Probar(menu, zumo));             // falta la tostada
        Assert.Equal(HttpStatusCode.BadRequest, await Probar(conLeche, normal, grande)); // dos tamaños
        Assert.Equal(HttpStatusCode.BadRequest, await Probar(solo, avena));             // el café solo no pregunta la leche
    }

    [Fact]
    public async Task Para_llevar_y_la_referencia_del_datafono_se_guardan_en_la_venta_y_salen_en_el_informe()
    {
        var api   = await CafeteriaConExtrasAsync();
        var carta = await api.DatosAsync("api/cafe/carta");
        int cafe = Producto(carta, "Café solo");
        var linea = new[] { new { ProductoId = cafe, Cantidad = 1 } };

        // Para llevar, con tarjeta y nº de autorización del datáfono
        var llevar = await api.PostAsJsonAsync("api/cafe/cobrar",
            new { Lineas = linea, MetodoPago = "tarjeta", ParaLlevar = true, Referencia = "  AUT-55321 " }).DatosAsync();
        var id = llevar.GetProperty("id").GetInt32();
        var venta = await api.DatosAsync($"api/ventas/{id}");
        Assert.Equal("llevar", venta.GetProperty("consumo").GetString());
        Assert.Equal("AUT-55321", venta.GetProperty("referenciaPago").GetString());
        var lista = (await api.DatosAsync("api/cafe/ventas")).EnumerateArray().First(v => v.GetProperty("id").GetInt32() == id);
        Assert.Equal("llevar", lista.GetProperty("consumo").GetString());
        var pdf = await f.Anonimo.GetAsync($"api/ventas/{id}/pdf?t={llevar.GetProperty("tokenPublico").GetString()}&formato=ticket_80mm");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);

        // En efectivo la referencia no se guarda; en la barra queda «barra»
        var barra = await api.PostAsJsonAsync("api/cafe/cobrar",
            new { Lineas = linea, MetodoPago = "efectivo", Referencia = "no-vale", Entregado = 20m }).DatosAsync();
        Assert.Equal("barra", await f.SqlAsync<string>($"SELECT consumo FROM emp_cafe_prueba.ventas WHERE id = {barra.GetProperty("id").GetInt32()}"));
        Assert.Null(await f.SqlAsync<string?>($"SELECT referencia_pago FROM emp_cafe_prueba.ventas WHERE id = {barra.GetProperty("id").GetInt32()}"));
        Assert.Equal(20m, await f.SqlAsync<decimal>($"SELECT entregado FROM emp_cafe_prueba.ventas WHERE id = {barra.GetProperty("id").GetInt32()}"));
        // El ticket de cafetería (diseño del TPV) se genera también en 58 mm
        var pdf58 = await f.Anonimo.GetAsync($"api/ventas/{barra.GetProperty("id").GetInt32()}/pdf?t={barra.GetProperty("tokenPublico").GetString()}&formato=ticket_58mm");
        Assert.Equal(HttpStatusCode.OK, pdf58.StatusCode);

        // Una referencia demasiado larga no se acepta
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsJsonAsync("api/cafe/cobrar",
            new { Lineas = linea, MetodoPago = "tarjeta", Referencia = new string('9', 41) })).StatusCode);

        // La cuenta de una mesa se cobra como «mesa» aunque pidan para llevar
        var mesa = (await api.DatosAsync("api/cafe/mesas")).EnumerateArray()
            .First(m => m.GetProperty("cuentaId").ValueKind == JsonValueKind.Null).GetProperty("id").GetInt32();
        var cuenta = (await api.PostAsJsonAsync("api/cafe/cuentas", new { MesaId = mesa }).DatosAsync()).GetInt32();
        (await api.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/lineas", new { ProductoId = cafe })).EnsureSuccessStatusCode();
        var pMesa = await api.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/cobrar", new { MetodoPago = "tarjeta", ParaLlevar = true }).DatosAsync();
        Assert.Equal("mesa", await f.SqlAsync<string>($"SELECT consumo FROM emp_cafe_prueba.ventas WHERE id = {pMesa.GetProperty("id").GetInt32()}"));
        Assert.False(string.IsNullOrEmpty(await f.SqlAsync<string>($"SELECT mesa FROM emp_cafe_prueba.ventas WHERE id = {pMesa.GetProperty("id").GetInt32()}")));

        var inf = await api.DatosAsync("api/cafe/informe");
        var porConsumo = inf.GetProperty("porConsumo").EnumerateArray().Select(x => x.GetProperty("clave").GetString()).ToList();
        Assert.Contains("llevar", porConsumo);
        Assert.Contains("mesa", porConsumo);
        Assert.Contains("barra", porConsumo);
    }

    [Fact]
    public async Task El_IF_el_RC_y_la_patente_se_guardan_en_los_ajustes_y_null_no_los_toca()
    {
        var api = await CafeteriaConExtrasAsync();
        var aj  = await api.DatosAsync("api/cafe/ajustes");
        object Ajustes(string? @if, string? rc, string? tp) => new
        {
            Moneda = aj.GetProperty("moneda").GetString(), Iva = aj.Dec("iva"),
            Propinas = aj.GetProperty("propinas").GetBoolean(), SellosRegalo = aj.GetProperty("sellosRegalo").GetInt32(),
            IdentificadorIf = @if, RegistroComercio = rc, Patente = tp,
        };
        (await api.PutAsJsonAsync("api/cafe/ajustes", Ajustes(" 12345678 ", "45678", "50412345"))).EnsureSuccessStatusCode();
        (await api.PutAsJsonAsync("api/cafe/ajustes", Ajustes(null, null, null))).EnsureSuccessStatusCode();
        var leidos = await api.DatosAsync("api/cafe/ajustes");
        Assert.Equal("12345678", leidos.GetProperty("identificadorIf").GetString());
        Assert.Equal("45678", leidos.GetProperty("registroComercio").GetString());
        Assert.Equal("50412345", leidos.GetProperty("patente").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsJsonAsync("api/cafe/ajustes", Ajustes(new string('1', 31), null, null))).StatusCode);
        (await api.PutAsJsonAsync("api/cafe/ajustes", Ajustes("", "", ""))).EnsureSuccessStatusCode();

        // En el ticket solo salen en Marruecos, y solo los rellenos
        var cfg = new Dictionary<string, string> { ["empresa_pais"] = "MA", ["empresa_if"] = "12345678", ["empresa_patente"] = "50412345" };
        Assert.Equal("IF: 12345678 · TP: 50412345", CellApi.Services.PerfilPais.OtrosIdentificadores(cfg));
        cfg["empresa_pais"] = "ES";
        Assert.Equal("", CellApi.Services.PerfilPais.OtrosIdentificadores(cfg));
    }

    [Fact]
    public async Task Una_mesa_acumula_su_cuenta_manda_a_cocina_una_vez_y_se_puede_pagar_por_partes()
    {
        var api      = await CafeteriaConExtrasAsync();
        var camarero = await f.LoginAsync("camarero1", "secreto1");
        var carta    = await api.DatosAsync("api/cafe/carta");
        int cafe = Producto(carta, "Café solo"), bocata = Producto(carta, "Bocadillo");
        var mesa = (await camarero.DatosAsync("api/cafe/mesas")).EnumerateArray()
            .First(m => m.GetProperty("nombre").GetString() == "Mesa 3").GetProperty("id").GetInt32();

        var cuenta = (await camarero.PostAsJsonAsync("api/cafe/cuentas", new { MesaId = mesa }).DatosAsync()).GetInt32();
        Assert.Equal(cuenta, (await api.PostAsJsonAsync("api/cafe/cuentas", new { MesaId = mesa }).DatosAsync()).GetInt32());

        (await camarero.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/lineas", new { ProductoId = bocata, Nota = "sin tomate" })).EnsureSuccessStatusCode();
        (await camarero.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/lineas", new { ProductoId = cafe })).EnsureSuccessStatusCode();
        (await camarero.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/lineas", new { ProductoId = cafe })).EnsureSuccessStatusCode();
        var c = await camarero.DatosAsync($"api/cafe/cuentas/{cuenta}");
        Assert.Equal(2, c.GetProperty("lineas").GetArrayLength());   // los dos cafés en una línea
        Assert.Equal(3.50m + 2.40m, c.Dec("total"));
        var enMesas = (await camarero.DatosAsync("api/cafe/mesas")).EnumerateArray().First(m => m.GetProperty("id").GetInt32() == mesa);
        Assert.Equal(cuenta, enMesas.GetProperty("cuentaId").GetInt32());
        Assert.Equal(5.90m, enMesas.Dec("total"));

        Assert.Equal(1, (await camarero.PostAsync($"api/cafe/cuentas/{cuenta}/cocina", null).DatosAsync()).GetInt32());
        Assert.Equal(0, (await camarero.PostAsync($"api/cafe/cuentas/{cuenta}/cocina", null).DatosAsync()).GetInt32());
        var comanda = (await camarero.DatosAsync("api/cafe/cocina")).EnumerateArray().Last(x => x.GetProperty("origen").GetString() == "Mesa 3");
        Assert.Equal("sin tomate", comanda.GetProperty("lineas")[0].GetProperty("nota").GetString());
        (await camarero.PutAsJsonAsync($"api/cafe/cocina/{comanda.GetProperty("id").GetInt32()}", new { Estado = "listo" })).EnsureSuccessStatusCode();

        // Uno paga sus cafés y el otro el bocadillo
        var lineaCafe = c.GetProperty("lineas").EnumerateArray().First(l => l.GetProperty("productoId").GetInt32() == cafe).GetProperty("id").GetInt32();
        var p1 = await camarero.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/cobrar", new { MetodoPago = "bizum", LineaIds = new[] { lineaCafe } }).DatosAsync();
        Assert.Equal(2.40m, p1.Dec("total"));
        Assert.False(p1.GetProperty("cuentaCerrada").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await camarero.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/cobrar", new { MetodoPago = "bizum", LineaIds = new[] { lineaCafe } })).StatusCode);
        var p2 = await camarero.PostAsJsonAsync($"api/cafe/cuentas/{cuenta}/cobrar", new { MetodoPago = "efectivo", Entregado = 5m }).DatosAsync();
        Assert.Equal(3.50m, p2.Dec("total"));
        Assert.True(p2.GetProperty("cuentaCerrada").GetBoolean());
        Assert.Equal(JsonValueKind.Null, (await camarero.DatosAsync("api/cafe/mesas")).EnumerateArray()
            .First(m => m.GetProperty("id").GetInt32() == mesa).GetProperty("cuentaId").ValueKind);
        // El bocadillo ya estaba en cocina: al cobrar no se manda otra vez
        Assert.Equal(1, await f.SqlAsync<int>($"SELECT COUNT(*)::int FROM emp_cafe_prueba.cafe_comandas WHERE cuenta_id = {cuenta} OR origen LIKE 'Mesa 3 · %'"));

        // Cuenta sin mesa: el camarero no puede anularla con consumiciones, el encargado sí
        var barra = (await camarero.PostAsJsonAsync("api/cafe/cuentas", new { Nombre = "Juan (barra)" }).DatosAsync()).GetInt32();
        (await camarero.PostAsJsonAsync($"api/cafe/cuentas/{barra}/lineas", new { ProductoId = cafe })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await camarero.DeleteAsync($"api/cafe/cuentas/{barra}")).StatusCode);
        (await api.DeleteAsync($"api/cafe/cuentas/{barra}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await camarero.GetAsync($"api/cafe/cuentas/{barra}")).StatusCode);
    }

    [Fact]
    public async Task La_tarjeta_de_fidelidad_suma_sellos_regala_el_decimo_y_la_anulacion_lo_deshace()
    {
        var api      = await CafeteriaConExtrasAsync();
        var camarero = await f.LoginAsync("camarero1", "secreto1");
        var carta    = await api.DatosAsync("api/cafe/carta");
        Assert.Equal(10, carta.GetProperty("sellosRegalo").GetInt32());
        int cafe = Producto(carta, "Café solo"), agua = Producto(carta, "Agua");

        var tel = "6" + Random.Shared.Next(10000000, 99999999);
        var cliente = (await camarero.PostAsJsonAsync("api/cafe/clientes", new { Nombre = "Marta", Telefono = tel, Sellos = 50 }).DatosAsync()).GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await camarero.PostAsJsonAsync("api/cafe/clientes", new { Nombre = "Otra", Telefono = tel })).StatusCode);
        Assert.Equal(0, (await camarero.DatosAsync($"api/cafe/clientes?q={tel[^4..]}"))[0].GetProperty("sellos").GetInt32());   // el camarero no regala sellos

        Task<HttpResponseMessage> Cobrar(int cafes, int[] regalos) => camarero.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new[] { new { ProductoId = cafe, Cantidad = cafes }, new { ProductoId = agua, Cantidad = 1 } },
            MetodoPago = "tarjeta", ClienteId = cliente, Regalos = regalos,
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await Cobrar(1, [cafe])).StatusCode);   // aún no tiene sellos
        var r1 = await Cobrar(10, []).DatosAsync();
        Assert.Equal(10, r1.GetProperty("sellos").GetInt32());                         // el agua no sella
        Assert.Equal(HttpStatusCode.BadRequest, (await Cobrar(1, [agua])).StatusCode);    // el agua no se regala

        var r2 = await Cobrar(2, [cafe]).DatosAsync();
        Assert.Equal(1.20m + 1.00m, r2.Dec("total"));                                  // uno de los dos cafés, gratis
        Assert.Equal(1, r2.GetProperty("sellos").GetInt32());                          // 10 − 10 + 1
        (await api.PostAsync($"api/cafe/ventas/{r2.GetProperty("id").GetInt32()}/anular", null)).EnsureSuccessStatusCode();
        var m = (await api.DatosAsync($"api/cafe/clientes?q={tel}"))[0];
        Assert.Equal(10, m.GetProperty("sellos").GetInt32());
        Assert.Equal(0, m.GetProperty("regalos").GetInt32());
    }

    [Fact]
    public async Task Los_ingredientes_se_gastan_al_vender_y_las_propinas_van_aparte_y_se_reparten()
    {
        var api      = await CafeteriaConExtrasAsync();
        var camarero = await f.LoginAsync("camarero1", "secreto1");
        var carta    = await api.DatosAsync("api/cafe/carta");
        var conLeche = Producto(carta, "Café con leche");
        Assert.True(carta.GetProperty("productos").EnumerateArray().First(p => p.GetProperty("id").GetInt32() == conLeche).Dec("coste") > 0);
        Assert.Equal(JsonValueKind.Null, (await camarero.DatosAsync("api/cafe/carta")).GetProperty("productos").EnumerateArray()
            .First(p => p.GetProperty("id").GetInt32() == conLeche).GetProperty("coste").ValueKind);

        async Task<decimal> Leche() => (await api.DatosAsync("api/cafe/ingredientes")).EnumerateArray()
            .First(i => i.GetProperty("nombre").GetString() == "Leche").Dec("stock");
        var antes = await Leche();
        var r = await camarero.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new[] { new { ProductoId = conLeche, Cantidad = 2 } }, MetodoPago = "efectivo", Entregado = 3.50m, Propina = 0.50m,
        }).DatosAsync();
        Assert.Equal(3.00m, r.Dec("total"));                // la propina no entra en la venta
        Assert.Equal(0m, r.Dec("cambio"));
        Assert.Equal(antes - 0.30m, await Leche());
        Assert.Equal(HttpStatusCode.BadRequest, (await camarero.PostAsJsonAsync("api/cafe/cobrar", new
        {
            Lineas = new[] { new { ProductoId = conLeche, Cantidad = 1 } }, MetodoPago = "efectivo", Entregado = 1.60m, Propina = 0.50m,
        })).StatusCode);                                      // no llega para la propina

        var hoy = DateTime.Today.ToString("yyyy-MM-dd");
        var inf = await api.DatosAsync($"api/cafe/informe?desde={hoy}&hasta={hoy}");
        Assert.True(inf.Dec("propinas") >= 0.50m);
        Assert.True(inf.Dec("costeIngredientes") > 0);

        (await api.PostAsync($"api/cafe/ventas/{r.GetProperty("id").GetInt32()}/anular", null)).EnsureSuccessStatusCode();
        Assert.Equal(antes, await Leche());
        Assert.Equal(inf.Dec("propinas") - 0.50m, (await api.DatosAsync($"api/cafe/informe?desde={hoy}&hasta={hoy}")).Dec("propinas"));

        // Compra y recuento
        var leche = (await api.DatosAsync("api/cafe/ingredientes")).EnumerateArray().First(i => i.GetProperty("nombre").GetString() == "Leche").GetProperty("id").GetInt32();
        (await api.PostAsJsonAsync("api/cafe/ingredientes/movimiento", new { IngredienteId = leche, Motivo = "compra", Cantidad = 12m, Coste = 1.05m })).EnsureSuccessStatusCode();
        Assert.Equal(antes + 12m, await Leche());
        (await api.PostAsJsonAsync("api/cafe/ingredientes/movimiento", new { IngredienteId = leche, Motivo = "recuento", Cantidad = 3m })).EnsureSuccessStatusCode();
        var l = (await api.DatosAsync("api/cafe/ingredientes")).EnumerateArray().First(i => i.GetProperty("id").GetInt32() == leche);
        Assert.Equal(3m, l.Dec("stock"));
        Assert.True(l.GetProperty("bajo").GetBoolean());     // por debajo del mínimo (6)
        Assert.Equal(1.05m, l.Dec("coste"));
        Assert.True((await api.DatosAsync("api/cafe/carta")).GetProperty("avisosStock").GetInt32() >= 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await camarero.GetAsync("api/cafe/ingredientes")).StatusCode);
    }

    [Fact]
    public async Task La_carta_del_QR_es_publica_solo_para_cafeterias_y_sin_costes()
    {
        await CafeteriaConExtrasAsync();
        var carta = await f.Anonimo.GetAsync("api/cafe/publica/emp_cafe_prueba").DatosAsync();
        Assert.True(carta.GetProperty("productos").GetArrayLength() > 10);
        Assert.All(carta.GetProperty("productos").EnumerateArray(), p => Assert.Equal(JsonValueKind.Null, p.GetProperty("coste").ValueKind));
        Assert.Contains(carta.GetProperty("grupos").EnumerateArray(), g => g.GetProperty("nombre").GetString() == "Leche");
        Assert.Equal(HttpStatusCode.NotFound, (await f.Anonimo.GetAsync("api/cafe/publica/public")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Anonimo.GetAsync("api/cafe/publica/no_existe")).StatusCode);
    }

    [Fact]
    public async Task Una_cafeteria_sin_pais_nace_marroqui_en_dirhams_hora_de_Casablanca_y_carta_en_frances_y_arabe()
    {
        if (!await f.SqlAsync<bool>("SELECT EXISTS (SELECT 1 FROM empresas_tenant WHERE nombre = 'Café Atlas Prueba')"))
            await f.Raiz.PostAsJsonAsync("api/empresas-tenant", new
            {
                Nombre = "Café Atlas Prueba", AdminUsername = "atlas1", ApiFixture.AdminPassword, Tipo = "cafeteria",
            }).DatosAsync();
        var api = await f.LoginAsync("atlas1", ApiFixture.AdminPassword);

        var carta = await api.DatosAsync("api/cafe/carta");
        Assert.Equal("MAD", carta.GetProperty("moneda").GetString());
        Assert.Equal("DH", carta.GetProperty("simbolo").GetString());
        Assert.Equal(10m, carta.Dec("iva"));
        Assert.Equal(["efectivo", "tarjeta"], carta.GetProperty("metodos").EnumerateArray().Select(m => m.GetString()));
        var te = carta.GetProperty("productos").EnumerateArray().First(p => p.GetProperty("nombre").GetString() == "Thé à la menthe (verre)");
        Assert.Equal("كأس أتاي بالنعناع", te.GetProperty("nombreAr").GetString());
        Assert.Equal(8m, te.Dec("precio"));
        Assert.Contains(carta.GetProperty("grupos").EnumerateArray(), g => g.GetProperty("nombre").GetString() == "Sucre");
        // La formule del ftour nace apagada: se enciende en Ramadán
        Assert.DoesNotContain(carta.GetProperty("productos").EnumerateArray(), p => p.GetProperty("nombre").GetString() == "Ftour Ramadan");
        Assert.Contains((await api.DatosAsync("api/cafe/carta?todo=true")).GetProperty("productos").EnumerateArray(),
            p => p.GetProperty("nombre").GetString() == "Ftour Ramadan");

        var aj = await api.DatosAsync("api/cafe/ajustes");
        Assert.Equal("Africa/Casablanca", aj.GetProperty("zonaHoraria").GetString());
        Assert.Equal("ICE", aj.GetProperty("etiquetaFiscal").GetString());

        // Sin Bizum en Marruecos
        await api.PostAsJsonAsync("api/caja/abrir", new { EfectivoApertura = 200m });
        var lineas = new[] { new { ProductoId = te.GetProperty("id").GetInt32(), Cantidad = 2 } };
        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PostAsJsonAsync("api/cafe/cobrar", new { Lineas = lineas, MetodoPago = "bizum" })).StatusCode);
        var cobro = await api.PostAsJsonAsync("api/cafe/cobrar", new { Lineas = lineas, MetodoPago = "tarjeta" }).DatosAsync();
        Assert.Equal(16m, cobro.Dec("total"));

        // Ajustes: el ICE va al ticket; formas de pago y zona, solo válidas
        var ajustes = new
        {
            Moneda = "MAD", Iva = 10m, Propinas = true, SellosRegalo = 10, Metodos = new[] { "efectivo", "tarjeta" },
            ZonaHoraria = "Africa/Casablanca", IdFiscal = "001234567000089",
        };
        Assert.Equal(HttpStatusCode.OK, (await api.PutAsJsonAsync("api/cafe/ajustes", ajustes)).StatusCode);
        Assert.Equal("001234567000089", (await api.DatosAsync("api/cafe/ajustes")).GetProperty("idFiscal").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PutAsJsonAsync("api/cafe/ajustes", new { ajustes.Moneda, ajustes.Iva, Metodos = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.PutAsJsonAsync("api/cafe/ajustes", new { ajustes.Moneda, ajustes.Iva, ajustes.Metodos, ZonaHoraria = "Luna/Base" })).StatusCode);

        // Cada conexión usa la hora de la empresa: con Dubái (+3 h respecto a Marruecos) la venta se guarda en su hora
        static DateTime HoraDe(string zona) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zona));
        foreach (var zona in new[] { "Asia/Dubai", "Africa/Casablanca" })
        {
            Assert.Equal(HttpStatusCode.OK, (await api.PutAsJsonAsync("api/cafe/ajustes", ajustes with { ZonaHoraria = zona })).StatusCode);
            var venta = await api.PostAsJsonAsync("api/cafe/cobrar", new { Lineas = lineas, MetodoPago = "efectivo", Entregado = 20m }).DatosAsync();
            var hoy   = HoraDe(zona).ToString("yyyy-MM-dd");
            var fila  = (await api.DatosAsync($"api/cafe/ventas?dia={hoy}")).EnumerateArray()
                .First(v => v.GetProperty("id").GetInt32() == venta.GetProperty("id").GetInt32());
            Assert.InRange((HoraDe(zona) - fila.GetProperty("fecha").GetDateTime()).TotalMinutes, -2, 2);
        }

        // La carta del QR lleva el nombre en árabe
        var publica = await f.Anonimo.GetAsync("api/cafe/publica/emp_cafe_atlas_prueba").DatosAsync();
        Assert.Contains(publica.GetProperty("productos").EnumerateArray(), p => p.GetProperty("nombreAr").GetString() == "نص نص");
    }

    [Theory]
    [InlineData("2026-12-21 17:30", true)]    // lunes por la tarde
    [InlineData("2026-12-21 19:00", false)]   // ya terminó
    [InlineData("2026-12-26 17:30", false)]   // sábado: no entra en los días
    [InlineData("2026-12-21 23:30", true)]    // franja que pasa de medianoche
    [InlineData("2026-12-22 01:30", true)]
    public void La_tarifa_con_horario_se_aplica_sola(string momento, bool toca)
    {
        var tarifas = new[]
        {
            new CellApi.DTOs.CafeTarifaDto { Id = 1, HoraDesde = "17:00", HoraHasta = "19:00", Dias = 31 },
            new CellApi.DTOs.CafeTarifaDto { Id = 2, HoraDesde = "23:00", HoraHasta = "02:00", Dias = 127 },
            new CellApi.DTOs.CafeTarifaDto { Id = 3, Activo = true },
        };
        var r = CellApi.Controllers.CafeController.TarifaQueToca(tarifas, DateTime.Parse(momento));
        Assert.Equal(toca, r != null);
    }
}
