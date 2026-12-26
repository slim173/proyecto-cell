using System.Net;
using System.Net.Http.Json;
using CellApi.Security;

namespace CellApi.Tests;

public class ApiTests(ApiFixture f) : IClassFixture<ApiFixture>
{
    // ── Aislamiento entre empresas ────────────────────────────────

    [Fact]
    public async Task Un_admin_solo_ve_y_edita_usuarios_de_su_empresa()
    {
        var nombres = (await f.Otra.DatosAsync("api/usuarios")).EnumerateArray()
            .Select(u => u.GetProperty("username").GetString()).ToList();
        Assert.Contains("jefe2", nombres);
        Assert.DoesNotContain("admin", nombres);

        var idRaiz = await f.SqlAsync<int>("SELECT id FROM usuarios WHERE username = 'admin'");
        var r = await f.Otra.PutAsJsonAsync($"api/usuarios/{idRaiz}",
            new { Nombre = "x", Rol = "admin", Activo = true, PasswordNueva = "robada123" });
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        await f.LoginAsync("admin", ApiFixture.AdminPassword);
    }

    [Fact]
    public async Task Un_usuario_creado_por_otra_empresa_trabaja_con_los_datos_de_esa_empresa()
    {
        await f.CrearClienteAsync(f.Raiz, "SoloRaiz");
        await f.Otra.PostAsJsonAsync("api/usuarios",
            new { Username = "empleado2", Nombre = "Empleado", Password = "secreto1", Rol = "empleado" }).DatosAsync();

        var api     = await f.LoginAsync("empleado2", "secreto1");
        var nombres = (await api.DatosAsync("api/clientes")).EnumerateArray().Select(c => c.GetProperty("nombre").GetString());
        Assert.DoesNotContain("SoloRaiz", nombres);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Otra.GetAsync("api/empresas-tenant")).StatusCode);
    }

    [Fact]
    public async Task Al_desactivar_una_empresa_sus_usuarios_no_pueden_entrar()
    {
        await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Cerrada", AdminUsername = "cerrada", ApiFixture.AdminPassword, AdminEmail = "c@example.com" }).DatosAsync();
        var id = await f.SqlAsync<int>("SELECT id FROM empresas_tenant WHERE nombre = 'Cerrada'");
        (await f.Raiz.PatchAsJsonAsync($"api/empresas-tenant/{id}/activa", false)).EnsureSuccessStatusCode();

        var r = await f.Anonimo.PostAsJsonAsync("api/auth/login", new { Username = "cerrada", Password = ApiFixture.AdminPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Al_desactivar_una_empresa_las_sesiones_abiertas_se_cortan_al_momento()
    {
        await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Abierta", AdminUsername = "abierta", ApiFixture.AdminPassword }).DatosAsync();
        var api = await f.LoginAsync("abierta", ApiFixture.AdminPassword);
        Assert.True((await api.GetAsync("api/clientes")).IsSuccessStatusCode);   // la sesión queda en caché

        var id = await f.SqlAsync<int>("SELECT id FROM empresas_tenant WHERE nombre = 'Abierta'");
        (await f.Raiz.PatchAsJsonAsync($"api/empresas-tenant/{id}/activa", false)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetAsync("api/clientes")).StatusCode);
    }

    [Fact]
    public async Task El_alta_de_empresa_valida_los_datos_y_genera_un_schema_limpio()
    {
        Assert.Equal("emp_moviles_nandu",
            await f.SqlAsync<string>("SELECT schema_name FROM empresas_tenant WHERE nombre = 'Móviles Ñandú'"));

        async Task<string> Fallo(object dto)
        {
            var r = await f.Raiz.PostAsJsonAsync("api/empresas-tenant", dto);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            return await r.Content.ReadAsStringAsync();
        }
        // Mismo nombre (sin distinguir mayúsculas), usuario repetido en otra caja, usuario con espacios, email mal escrito
        Assert.Contains("Ya existe", await Fallo(new { Nombre = " móviles ñandú ", AdminUsername = "otro1", ApiFixture.AdminPassword }));
        Assert.Contains("usuario ya existe", await Fallo(new { Nombre = "Nueva1", AdminUsername = "JEFE2", ApiFixture.AdminPassword }));
        Assert.Contains("sin espacios", await Fallo(new { Nombre = "Nueva2", AdminUsername = "con espacio", ApiFixture.AdminPassword }));
        Assert.Contains("email", await Fallo(new { Nombre = "Nueva3", AdminUsername = "nueva3", ApiFixture.AdminPassword, EmailContacto = "sin-arroba" }));

        // Los campos opcionales vacíos ("" en el formulario) no dan error
        await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Vacía", AdminUsername = "vacia", ApiFixture.AdminPassword, AdminEmail = "", EmailContacto = "" }).DatosAsync();
        Assert.Equal(0, await f.SqlAsync<int>("SELECT COUNT(*) FROM pg_namespace WHERE nspname LIKE 'emp_nueva%'"));
    }

    [Fact]
    public async Task Los_datos_de_la_empresa_se_validan_y_se_normalizan_al_guardar()
    {
        var actual = await f.Otra.DatosAsync("api/configuracion/empresa");
        object Con(Action<Dictionary<string, object?>> cambio)
        {
            var d = actual.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
            cambio(d);
            return d;
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await f.Otra.PutAsJsonAsync("api/configuracion/empresa",
            Con(d => d["ivaPorcentaje"] = 500))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Otra.PutAsJsonAsync("api/configuracion/empresa",
            Con(d => d["nombre"] = "  "))).StatusCode);

        (await f.Otra.PutAsJsonAsync("api/configuracion/empresa",
            Con(d => { d["cif"] = "b-1234 5678"; d["urlPortal"] = "doctormovil.es/"; }))).EnsureSuccessStatusCode();
        var guardado = await f.Otra.DatosAsync("api/configuracion/empresa");
        Assert.Equal("B12345678", guardado.GetProperty("cif").GetString());
        Assert.Equal("https://doctormovil.es", guardado.GetProperty("urlPortal").GetString());
    }

    [Fact]
    public async Task El_admin_principal_edita_empresas_y_cambia_contrasenas_de_sus_usuarios()
    {
        await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Editable", AdminUsername = "editable", ApiFixture.AdminPassword }).DatosAsync();
        var id = await f.SqlAsync<int>("SELECT id FROM empresas_tenant WHERE nombre = 'Editable'");

        (await f.Raiz.PutAsJsonAsync($"api/empresas-tenant/{id}",
            new { Nombre = "Editada S.L.", EmailContacto = "hola@editada.es" })).EnsureSuccessStatusCode();
        Assert.Equal("hola@editada.es", await f.SqlAsync<string>($"SELECT email_contacto FROM empresas_tenant WHERE id = {id}"));
        Assert.Equal(HttpStatusCode.Conflict, (await f.Raiz.PutAsJsonAsync($"api/empresas-tenant/{id}",
            new { Nombre = "Móviles Ñandú" })).StatusCode);

        var usuarios = (await f.Raiz.DatosAsync($"api/empresas-tenant/{id}/usuarios")).EnumerateArray().ToList();
        var admin    = Assert.Single(usuarios);
        Assert.Equal("editable", admin.GetProperty("username").GetString());

        (await f.Raiz.PostAsJsonAsync($"api/empresas-tenant/{id}/usuarios/{admin.GetProperty("id").GetInt32()}/password",
            new { PasswordNueva = "nueva-clave" })).EnsureSuccessStatusCode();
        await f.LoginAsync("editable", "nueva-clave");

        // No se puede cambiar por esta vía la contraseña de un usuario de otra empresa
        var idRaiz = await f.SqlAsync<int>("SELECT id FROM usuarios WHERE username = 'admin'");
        Assert.Equal(HttpStatusCode.NotFound, (await f.Raiz.PostAsJsonAsync($"api/empresas-tenant/{id}/usuarios/{idRaiz}/password",
            new { PasswordNueva = "robada123" })).StatusCode);

        // Y el admin de otra empresa no puede usar nada de esto
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Otra.GetAsync($"api/empresas-tenant/{id}/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Otra.PutAsJsonAsync($"api/empresas-tenant/{id}",
            new { Nombre = "Hackeada" })).StatusCode);
    }

    [Fact]
    public async Task Cada_empresa_y_cada_usuario_trabajan_en_su_idioma()
    {
        await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Taller Rabat", AdminUsername = "rabat", ApiFixture.AdminPassword, Pais = "MA", Idioma = "ar" }).DatosAsync();
        var schema = await f.SqlAsync<string>("SELECT schema_name FROM empresas_tenant WHERE nombre = 'Taller Rabat'");
        Task<string?> Config(string clave) => f.SqlAsync<string>($"SELECT valor FROM \"{schema}\".configuracion WHERE clave = '{clave}'");

        // La configuración nace en el idioma elegido, con los textos de ejemplo traducidos
        Assert.Equal("ar", await Config("idioma"));
        Assert.Equal("MA", await Config("empresa_pais"));
        Assert.Contains("Taller Rabat", await Config("factura_pie_texto"));
        Assert.DoesNotContain("Gracias", await Config("factura_pie_texto"));
        Assert.Contains("{nombre}", await Config("wa_msg_listo"));

        // Idioma o país que no existen
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Mal1", AdminUsername = "mal1", ApiFixture.AdminPassword, Idioma = "xx" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PostAsJsonAsync("api/empresas-tenant",
            new { Nombre = "Mal2", AdminUsername = "mal2", ApiFixture.AdminPassword, Pais = "ZZZ" })).StatusCode);

        // El login dice el idioma de la empresa; el usuario aún no ha elegido el suyo
        async Task<System.Text.Json.JsonElement> Login() => await f.Anonimo.PostAsJsonAsync("api/auth/login",
            new { Username = "rabat", Password = ApiFixture.AdminPassword }).DatosAsync();
        var login = await Login();
        Assert.Equal("ar", login.GetProperty("idiomaEmpresa").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, login.GetProperty("idioma").ValueKind);

        // El usuario elige francés; vacío vuelve al de la empresa; uno inexistente se rechaza
        var api = await f.LoginAsync("rabat", ApiFixture.AdminPassword);
        (await api.PutAsJsonAsync("api/usuarios/perfil/idioma", new { Idioma = "fr" })).EnsureSuccessStatusCode();
        Assert.Equal("fr", (await Login()).GetProperty("idioma").GetString());
        Assert.Equal("fr", (await api.DatosAsync("api/usuarios/perfil")).GetProperty("idioma").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PutAsJsonAsync("api/usuarios/perfil/idioma", new { Idioma = "de" })).StatusCode);
        (await api.PutAsJsonAsync("api/usuarios/perfil/idioma", new { Idioma = "" })).EnsureSuccessStatusCode();
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await Login()).GetProperty("idioma").ValueKind);

        // Los documentos salen en árabe (y con letra árabe); los de la otra empresa siguen en español
        var cliente  = await f.CrearClienteAsync(api, "Youssef");
        var producto = await f.CrearProductoAsync(api, 5);
        var venta    = await f.VenderAsync(api, cliente, producto, 1).DatosAsync();
        var t        = (await api.DatosAsync($"api/ventas/{venta.GetProperty("id").GetInt32()}")).GetProperty("tokenPublico").GetString();
        var pdf      = await f.Anonimo.GetAsync($"api/ventas/{venta.GetProperty("id").GetInt32()}/pdf?t={t}");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        var bytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.Contains("Tajawal", System.Text.Encoding.Latin1.GetString(bytes));
        var salida = Environment.GetEnvironmentVariable("TEST_PDF_DIR");
        if (!string.IsNullOrEmpty(salida)) await File.WriteAllBytesAsync(Path.Combine(salida, "venta-ar.pdf"), bytes);

        // El portal del cliente (enlace firmado) se abre en el idioma de la empresa, y su PDF también
        var rep  = await api.PostAsJsonAsync("api/reparaciones",
            new { ClienteId = cliente, Dispositivo = "Móvil", DescripcionFalla = "Pantalla" }).DatosAsync();
        var idR  = rep.GetProperty("id").GetInt32();
        var tR   = rep.GetProperty("tokenPublico").GetString();
        Assert.Contains("\"idioma\":\"ar\"", await f.Anonimo.GetStringAsync($"api/portal/reparacion/{idR}?t={tR}"));
        var pdfR = await f.Anonimo.GetByteArrayAsync($"api/reparaciones/{idR}/pdf?t={tR}");
        if (!string.IsNullOrEmpty(salida)) await File.WriteAllBytesAsync(Path.Combine(salida, "orden-ar.pdf"), pdfR);

        // Cambiar el idioma en los datos de la empresa se nota al momento en los documentos
        var actual = await api.DatosAsync("api/configuracion/empresa");
        var datos  = actual.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        datos["idioma"] = "it";
        (await api.PutAsJsonAsync("api/configuracion/empresa", datos)).EnsureSuccessStatusCode();
        Assert.Equal("it", (await Login()).GetProperty("idiomaEmpresa").GetString());
        var pdfIt = await f.Anonimo.GetByteArrayAsync($"api/ventas/{venta.GetProperty("id").GetInt32()}/pdf?t={t}");
        if (!string.IsNullOrEmpty(salida)) await File.WriteAllBytesAsync(Path.Combine(salida, "venta-it.pdf"), pdfIt);
        // El pie y los mensajes de ejemplo, que no se habían tocado, pasan también al italiano
        Assert.Equal("Grazie per aver scelto Taller Rabat", await Config("factura_pie_texto"));
        Assert.DoesNotContain("Tajawal", System.Text.Encoding.Latin1.GetString(pdfIt));
        Assert.StartsWith("Ciao {nombre}", await Config("wa_msg_listo"));

        // Un texto propio no se pisa al cambiar de idioma
        datos = (await api.DatosAsync("api/configuracion/empresa")).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        datos["idioma"] = "en"; datos["pieFactura"] = "Il mio pie";
        (await api.PutAsJsonAsync("api/configuracion/empresa", datos)).EnsureSuccessStatusCode();
        Assert.Equal("Il mio pie", await Config("factura_pie_texto"));
    }

    [Fact]
    public async Task Todas_las_secciones_funcionan_en_una_empresa_nueva()
    {
        foreach (var ruta in new[] { "dashboard", "clientes", "productos", "productos/categorias", "productos/stock-bajo",
                     "ventas", "reparaciones", "compras", "compras/proveedores", "facturas", "garantias", "citas",
                     "caja/sesion-actual", "caja/historial", "inventario/kardex",
                     "inventario/kardex?productoId=1&desde=2026-01-01T00:00:00&hasta=2026-12-31T23:59:59", "inventario/stock-bajo",
                     "configuracion/empresa", "whatsapp/historial", "usuarios", "usuarios/perfil" })
        {
            var r = await f.Otra.GetAsync("api/" + ruta);
            Assert.True(r.IsSuccessStatusCode, $"{ruta}: {(int)r.StatusCode}");
        }
    }

    // ── Página pública ────────────────────────────────────────────

    [Fact]
    public async Task La_pagina_publica_solo_ensena_las_fotos_y_tecnicos_que_elige_la_tienda()
    {
        var idAdmin     = await f.SqlAsync<int>("SELECT id FROM usuarios WHERE username = 'admin'");
        var nombreAdmin = await f.SqlAsync<string>("SELECT nombre FROM usuarios WHERE username = 'admin'");
        var cliente = await f.CrearClienteAsync(f.Raiz, "Privado");
        var rep = await f.Raiz.PostAsJsonAsync("api/reparaciones",
            new { ClienteId = cliente, Dispositivo = "Móvil", Marca = "Apple", Modelo = "iPhone 13", DescripcionFalla = "Pantalla",
                  TecnicoAsignado = nombreAdmin }).DatosAsync();
        var id = rep.GetProperty("id").GetInt32();

        // Dos fotos: una se publica como "antes", la otra no
        using var form = new MultipartFormDataContent();
        foreach (var n in new[] { "a.png", "b.png" })
            form.Add(new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]), "archivos", n);
        var fotos = (await f.Raiz.PostAsync($"api/reparaciones/{id}/imagenes", form).DatosAsync()).EnumerateArray().ToList();
        Assert.Equal(2, fotos.Count);
        var publica = fotos[0].GetProperty("id").GetInt32();
        var privada = fotos[1].GetProperty("rutaImagen").GetString()!;
        (await f.Raiz.PatchAsJsonAsync($"api/reparaciones/{id}/imagenes/{publica}/web",
            new { Publica = true, Etiqueta = "antes" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PatchAsJsonAsync($"api/reparaciones/{id}/imagenes/{publica}/web",
            new { Publica = true, Etiqueta = "durante" })).StatusCode);
        // Una foto de otra reparación no se puede tocar con este id
        Assert.Equal(HttpStatusCode.NotFound, (await f.Raiz.PatchAsJsonAsync($"api/reparaciones/{id + 999}/imagenes/{publica}/web",
            new { Publica = true })).StatusCode);

        // El técnico sale en la web solo si se marca
        Assert.DoesNotContain(nombreAdmin!, await f.Anonimo.GetStringAsync("api/web/inicio"));
        (await f.Raiz.PutAsJsonAsync($"api/usuarios/{idAdmin}", new
        {
            Nombre = nombreAdmin, Rol = "admin", Activo = true, Especialidad = "Microsoldadura", MostrarEnWeb = true
        })).EnsureSuccessStatusCode();
        await f.Raiz.PatchAsJsonAsync($"api/reparaciones/{id}/estado", new { Estado = "reparado", PrecioFinal = 50m }).DatosAsync();

        var texto  = await f.Anonimo.GetStringAsync("api/web/inicio");
        var inicio = System.Text.Json.JsonDocument.Parse(texto).RootElement.GetProperty("data");
        var trabajo = inicio.GetProperty("trabajos").EnumerateArray()
            .Single(t => t.GetProperty("dispositivo").GetString() == "Apple iPhone 13");
        var foto = Assert.Single(trabajo.GetProperty("fotos").EnumerateArray());
        Assert.Equal("antes", foto.GetProperty("etiqueta").GetString());
        Assert.DoesNotContain(privada, texto);
        Assert.DoesNotContain("Privado", texto);       // nada del cliente
        Assert.DoesNotContain("Pantalla", texto);      // ni la avería que contó

        var tecnico = inicio.GetProperty("equipo").EnumerateArray().Single(t => t.GetProperty("nombre").GetString() == nombreAdmin);
        Assert.Equal("Microsoldadura", tecnico.GetProperty("especialidad").GetString());
        Assert.True(tecnico.GetProperty("reparaciones").GetInt32() >= 1);
        Assert.True(inicio.GetProperty("estadisticas").GetProperty("total").GetInt32() >= 1);
    }

    [Fact]
    public async Task Las_fotos_de_portada_se_suben_ordenan_y_borran()
    {
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(Imagenes.Crear(SkiaSharp.SKEncodedImageFormat.Png)), "archivos", "uno.png");
            form.Add(new ByteArrayContent(Imagenes.Crear(SkiaSharp.SKEncodedImageFormat.Jpeg)), "archivos", "dos.jpg");
            form.Add(new ByteArrayContent("<script>"u8.ToArray()), "archivos", "falsa.jpg"); // no es una imagen
            form.Add(new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]), "archivos", "rota.jpg"); // cabecera de JPG, pero rota
            var resp = await f.Raiz.PostAsync("api/configuracion/portada", form);
            resp.EnsureSuccessStatusCode();
        }
        var empresa = await f.Raiz.DatosAsync("api/configuracion/empresa");
        var urls = empresa.GetProperty("portada").EnumerateArray().Select(u => u.GetString()!).ToList();
        Assert.Equal(2, urls.Count);
        // Se guardan en la base de datos (en Railway el disco se borra en cada despliegue)
        Assert.All(urls, u => Assert.StartsWith("/api/web/imagen/", u));
        var primera = await f.Anonimo.GetAsync(urls[0].TrimStart('/'));
        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        Assert.Equal("image/png", primera.Content.Headers.ContentType?.MediaType);
        Assert.Equal("image/jpeg", (await f.Anonimo.GetAsync(urls[1].TrimStart('/'))).Content.Headers.ContentType?.MediaType);

        // Solo el administrador puede tocarlas
        using (var anon = new MultipartFormDataContent())
        {
            anon.Add(new ByteArrayContent(Imagenes.Crear(SkiaSharp.SKEncodedImageFormat.Png)), "archivos", "x.png");
            Assert.Equal(HttpStatusCode.Unauthorized, (await f.Anonimo.PostAsync("api/configuracion/portada", anon)).StatusCode);
        }

        // Salen en la página pública, en orden
        var inicio = await f.Anonimo.DatosAsync("api/web/inicio");
        Assert.Equal(urls, inicio.GetProperty("empresa").GetProperty("portada").EnumerateArray().Select(u => u.GetString()!).ToList());

        // Se cambia el orden y se quita la primera: su imagen se borra
        var orden = await f.Raiz.PutAsJsonAsync("api/configuracion/portada", new[] { urls[1] }).DatosAsync();
        Assert.Equal(new[] { urls[1] }, orden.EnumerateArray().Select(u => u.GetString()!).ToArray());
        Assert.Equal(HttpStatusCode.NotFound, (await f.Anonimo.GetAsync(urls[0].TrimStart('/'))).StatusCode);

        // No se puede colar una ruta que no sea de la portada
        Assert.Equal(HttpStatusCode.BadRequest,
            (await f.Raiz.PutAsJsonAsync("api/configuracion/portada", new[] { "/logos/logo.png" })).StatusCode);

        await f.Raiz.PutAsJsonAsync("api/configuracion/portada", Array.Empty<string>()).DatosAsync();
    }

    [Fact]
    public async Task La_pagina_web_se_personaliza_con_textos_aviso_colores_y_ofertas()
    {
        // Foto grande: se reduce al subirla
        string foto;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(Imagenes.Crear(SkiaSharp.SKEncodedImageFormat.Jpeg, 3000, 2000)), "archivo", "grande.jpg");
            foto = (await f.Raiz.PostAsync("api/configuracion/pagina-web/imagen", form).DatosAsync()).GetString()!;
        }
        var bytes = await f.Anonimo.GetByteArrayAsync(foto.TrimStart('/'));
        using (var bmp = SkiaSharp.SKBitmap.Decode(bytes))
        {
            Assert.Equal(1600, bmp.Width);
            Assert.Equal(1067, bmp.Height);
        }
        using (var falsa = new MultipartFormDataContent())
        {
            falsa.Add(new ByteArrayContent("hola"u8.ToArray()), "archivo", "x.jpg");
            Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PostAsync("api/configuracion/pagina-web/imagen", falsa)).StatusCode);
        }

        var hoy = DateTime.Today;
        object Oferta(string titulo, bool activa = true, DateTime? desde = null, DateTime? hasta = null, string imagen = "") =>
            new { Titulo = titulo, Texto = "Texto", Precio = "39,90 €", PrecioAntes = "59 €", Imagen = imagen, Boton = "cita", Activa = activa, Desde = desde, Hasta = hasta };
        var aspecto = new
        {
            Etiqueta = "  Tienda de confianza ", Titulo = "Reparamos en el día", Subtitulo = "Ven a vernos",
            Aviso = "Cerrado el 24 por la tarde", AvisoTipo = "aviso",
            Color1 = "#DC2626", Color2 = "#ea580c", Navidad = "no", NavidadTexto = "",
            FotosTaller = false, VerTrabajos = true, VerEquipo = false, OfertasTitulo = "Chollos",
            Ofertas = new[]
            {
                Oferta("Batería iPhone", imagen: foto, hasta: hoy),
                Oferta("Oculta", activa: false),
                Oferta("Caducada", hasta: hoy.AddDays(-1)),
                Oferta("Futura", desde: hoy.AddDays(1)),
            },
        };

        // Solo el administrador
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Anonimo.PutAsJsonAsync("api/configuracion/pagina-web", aspecto)).StatusCode);

        var guardado = await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web", aspecto).DatosAsync();
        Assert.Equal("Tienda de confianza", guardado.GetProperty("etiqueta").GetString());
        Assert.Equal("#dc2626", guardado.GetProperty("color1").GetString());
        Assert.Equal(4, guardado.GetProperty("ofertas").GetArrayLength());
        Assert.All(guardado.GetProperty("ofertas").EnumerateArray(), o => Assert.False(string.IsNullOrEmpty(o.GetProperty("id").GetString())));

        // El cliente solo ve la oferta activa y en fecha
        var inicio = await f.Anonimo.DatosAsync("api/web/inicio");
        var pub = inicio.GetProperty("apariencia");
        Assert.Equal("Reparamos en el día", pub.GetProperty("titulo").GetString());
        Assert.Equal("aviso", pub.GetProperty("avisoTipo").GetString());
        Assert.Equal("no", pub.GetProperty("navidad").GetString());
        Assert.False(pub.GetProperty("fotosTaller").GetBoolean());
        var ofertas = pub.GetProperty("ofertas").EnumerateArray().ToList();
        Assert.Single(ofertas);
        Assert.Equal("Batería iPhone", ofertas[0].GetProperty("titulo").GetString());
        Assert.Equal(foto, ofertas[0].GetProperty("imagen").GetString());
        Assert.Equal(0, inicio.GetProperty("equipo").GetArrayLength());

        // Datos que no valen
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web",
            new { Color1 = "red", Ofertas = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web",
            new { Ofertas = new[] { new { Titulo = "X", Imagen = "https://otro.sitio/foto.jpg" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web",
            new { Ofertas = new[] { new { Titulo = "X", Boton = "enlace", Enlace = "javascript:alert(1)" } } })).StatusCode);

        // Vuelta a como estaba
        var vacio = await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web", new { }).DatosAsync();
        Assert.Equal("auto", vacio.GetProperty("navidad").GetString());
        Assert.True(vacio.GetProperty("fotosTaller").GetBoolean());
        Assert.Equal(0, vacio.GetProperty("ofertas").GetArrayLength());
        // La foto que ya no se usa se borra pasado un día (por si estaba en una oferta sin guardar)
        await f.SqlAsync<int>("UPDATE web_imagenes SET fecha = NOW() - INTERVAL '2 days'");
        await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web", new { }).DatosAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await f.Anonimo.GetAsync(foto.TrimStart('/'))).StatusCode);
    }

    [Fact]
    public async Task Las_marcas_y_modelos_usados_se_sugieren_agrupados()
    {
        var cliente = await f.CrearClienteAsync(f.Raiz, "Marcas");
        foreach (var (marca, modelo) in new[] { ("Fairphone", "Fairphone 5"), ("fairphone ", "fairphone 5"), ("Fairphone", "Fairphone 4") })
            await f.Raiz.PostAsJsonAsync("api/reparaciones",
                new { ClienteId = cliente, Dispositivo = "Smartphone", Marca = marca, Modelo = modelo, DescripcionFalla = "Pantalla" }).DatosAsync();

        var lista = (await f.Raiz.DatosAsync("api/reparaciones/marcas-modelos")).EnumerateArray()
            .Where(x => x.GetProperty("marca").GetString()!.Trim().Equals("Fairphone", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(2, lista.Count);                                   // mayúsculas y espacios no duplican
        Assert.Equal(2, lista.Single(x => x.GetProperty("modelo").GetString()!.EndsWith("5")).GetProperty("veces").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Anonimo.GetAsync("api/reparaciones/marcas-modelos")).StatusCode);
    }

    [Fact]
    public async Task La_pagina_web_lleva_precios_opiniones_preguntas_marcas_redes_ventana_y_orden()
    {
        var hoy = DateTime.Today;
        var datos = new
        {
            Servicios = new[] { new { Titulo = "Microsoldadura", Texto = "Placas base", Icono = "fas fa-microchip", Precio = "desde 49 €", Cita = "Reparar consola" },
                                new { Titulo = "Iconos raros", Texto = "", Icono = "<script>", Precio = "", Cita = "no-existe" } },
            ServiciosCita = new[] { new { Valor = "", Emoji = "🎮", Texto = "Reparar consola" }, new { Valor = "pantalla", Emoji = "📱", Texto = "Pantalla" } },
            Accesorios = new[] { new { Imagen = "img/web/accesorios/accesorio1.jpg", Texto = "Fundas" } },
            Extras = new[] { new { Titulo = "SIM", Texto = "Altas", Imagen = "", Icono = "fas fa-sim-card", Puntos = "Uno\n\nDos\n" } },
            Precios = new[] { new { Marca = "Apple", Modelo = "iPhone 13", Reparacion = "Pantalla", Precio = "89 €" },
                              new { Marca = "", Modelo = "", Reparacion = "", Precio = "" } },      // fila vacía: se quita
            Opiniones = new[] { new { Nombre = "Ana", Texto = "Genial", Estrellas = 9 } },
            Preguntas = new[] { new { Pregunta = "¿Garantía?", Respuesta = "6 meses" } },
            Marcas = new[] { new { Nombre = "Samsung", Imagen = "" } },
            Redes = new { Instagram = "https://instagram.com/doctormovil", Google = "https://g.page/r/x" },
            Popup = new { Activo = true, Titulo = "Rebajas", Boton = "cita", Hasta = hoy.AddDays(-1) },   // ya pasó
            SeoTitulo = "Doctor Móvil San Javier", SeoDescripcion = "Reparamos en el día",
            Orden = new[] { "precios", "nada", "ofertas", "precios" },
            VerMapa = false, PieTexto = "Tu tienda",
        };
        var g = await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web", datos).DatosAsync();
        Assert.Equal("Reparar consola", g.GetProperty("serviciosCita")[0].GetProperty("valor").GetString());
        Assert.Equal("fas fa-tools", g.GetProperty("servicios")[1].GetProperty("icono").GetString());     // icono no válido
        Assert.Equal("Reparar consola", g.GetProperty("servicios")[1].GetProperty("cita").GetString());   // cita que no existe → la primera
        Assert.Equal("Uno\nDos", g.GetProperty("extras")[0].GetProperty("puntos").GetString());
        Assert.Equal(1, g.GetProperty("precios").GetArrayLength());
        Assert.Equal(5, g.GetProperty("opiniones")[0].GetProperty("estrellas").GetInt32());
        var orden = g.GetProperty("orden").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Equal(["precios", "ofertas", "servicios", "trabajos"], orden.Take(4));
        Assert.Equal(10, orden.Count);

        var pub = (await f.Anonimo.DatosAsync("api/web/inicio")).GetProperty("apariencia");
        Assert.False(pub.GetProperty("popup").GetProperty("activo").GetBoolean());                     // fuera de fecha
        Assert.Equal("Doctor Móvil San Javier", pub.GetProperty("seoTitulo").GetString());
        Assert.False(pub.GetProperty("verMapa").GetBoolean());

        // Con la ventana en fecha, sí sale
        var conVentana = await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web",
            new { Popup = new { Activo = true, Titulo = "Rebajas", Boton = "cita", Desde = hoy, Hasta = hoy } }).DatosAsync();
        Assert.True((await f.Anonimo.DatosAsync("api/web/inicio")).GetProperty("apariencia").GetProperty("popup").GetProperty("activo").GetBoolean());

        // Lo que no vale
        async Task Mal(object o) => Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web", o)).StatusCode);
        await Mal(new { Redes = new { Facebook = "javascript:alert(1)" } });
        await Mal(new { Accesorios = new[] { new { Imagen = "img/web/../../appsettings.json", Texto = "x" } } });
        await Mal(new { Accesorios = new[] { new { Imagen = "https://otro.sitio/x.jpg", Texto = "x" } } });
        await Mal(new { Marcas = new[] { new { Nombre = "X", Imagen = "https://otro.sitio/logo.png" } } });
        await Mal(new { Popup = new { Activo = true, Titulo = "", Imagen = "" } });
        await Mal(new { Precios = Enumerable.Range(0, 1001).Select(i => new { Modelo = $"m{i}", Precio = "1 €" }) });

        // Cita con una opción propia de la tienda; las de siempre ya no valen si la tienda puso las suyas
        await f.SqlAsync<int>(@"
            INSERT INTO configuracion (clave, valor) VALUES ('cita_dias','1,2,3,4,5,6,7'), ('cita_franjas','10:00-12:00'), ('cita_minutos','30'),
                ('cita_franjas_sabado',''), ('cita_franjas_verano',''), ('web_servicios_cita', '[{""valor"":""Reparar consola"",""emoji"":""🎮"",""texto"":""Reparar consola""}]')
            ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor; SELECT 1");
        var dia = CellApi.Services.AgendaWeb.Ahora().Date.AddDays(2);
        object Cita(string servicio, string hora) => new { Nombre = "Mario", Telefono = "622334455", Servicio = servicio, Fecha = dia, Hora = hora, Acepta = true };
        (await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("reparar CONSOLA", "10:00"))).EnsureSuccessStatusCode();
        Assert.Equal("Reparar consola", await f.SqlAsync<string>("SELECT servicio FROM citas ORDER BY id DESC LIMIT 1"));
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("pantalla", "10:30"))).StatusCode);

        var vacio = await f.Raiz.PutAsJsonAsync("api/configuracion/pagina-web", new { }).DatosAsync();
        Assert.Equal(0, vacio.GetProperty("serviciosCita").GetArrayLength());
        Assert.Equal(0, vacio.GetProperty("orden").GetArrayLength());
    }

    [Fact]
    public async Task Desde_la_web_se_pide_cita_en_un_hueco_libre_y_se_avisa_a_la_tienda()
    {
        // Todos los días abiertos de 10 a 12, citas de 30 minutos
        await f.SqlAsync<int>(@"
            INSERT INTO configuracion (clave, valor) VALUES ('cita_dias','1,2,3,4,5,6,7'), ('cita_franjas','10:00-12:00'), ('cita_minutos','30'),
                ('cita_franjas_sabado',''), ('cita_franjas_verano','')
            ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor; SELECT 1");
        var manana = CellApi.Services.AgendaWeb.Ahora().Date.AddDays(1);
        var fecha  = manana.ToString("yyyy-MM-dd");
        async Task<List<string?>> Huecos() =>
            (await f.Anonimo.DatosAsync($"api/web/citas/huecos?fecha={fecha}")).EnumerateArray().Select(h => h.GetString()).ToList();

        Assert.Equal(["10:00", "10:30", "11:00", "11:30"], await Huecos());
        Assert.Empty((await f.Anonimo.DatosAsync($"api/web/citas/huecos?fecha={manana.AddDays(-3):yyyy-MM-dd}")).EnumerateArray());

        object Cita(string hora, string telefono = "+34 600 11 22 33", bool acepta = true, string? web = null) => new
        {
            Nombre = "Lucía Web", Telefono = telefono, Email = "lucia@example.com", Servicio = "pantalla",
            Fecha = manana, Hora = hora, Notas = "Se le ha roto el cristal", Acepta = acepta, Web = web
        };
        var numero = (await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("10:30")).DatosAsync()).GetString();
        Assert.StartsWith("C-", numero);
        Assert.DoesNotContain("10:30", await Huecos());

        // La misma hora otra vez, una hora fuera del horario y sin aceptar el uso de datos
        Assert.Equal(HttpStatusCode.Conflict,   (await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("10:30", "611 00 00 00"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("10:15"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("11:00", acepta: false))).StatusCode);

        // Un robot (rellena el campo oculto) no deja nada
        (await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("11:00", web: "http://spam"))).EnsureSuccessStatusCode();
        Assert.Contains("11:00", await Huecos());

        // Con el mismo teléfono (escrito de otra forma) se reutiliza el cliente
        await f.Anonimo.PostAsJsonAsync("api/web/cita", Cita("11:30", "600112233")).DatosAsync();
        Assert.Equal(1, await f.SqlAsync<long>("SELECT COUNT(*) FROM clientes WHERE nombre = 'Lucía Web'"));
        Assert.Equal(2, await f.SqlAsync<long>("SELECT COUNT(*) FROM citas WHERE origen = 'web' AND estado = 'pendiente'"));

        var avisos = await f.Raiz.DatosAsync("api/mensajes-web/avisos");
        Assert.Equal(2, avisos.GetProperty("citas").GetInt32());
        var cita = (await f.Raiz.DatosAsync("api/citas")).EnumerateArray().First(c => c.GetProperty("numeroCita").GetString() == numero);
        Assert.Equal("web", cita.GetProperty("origen").GetString());
    }

    [Fact]
    public async Task Los_mensajes_de_la_web_llegan_al_personal()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Anonimo.PostAsJsonAsync("api/web/mensaje",
            new { Nombre = "Sin contacto", Mensaje = "¿Cuánto cuesta?", Asunto = "presupuesto", Acepta = true })).StatusCode);
        (await f.Anonimo.PostAsJsonAsync("api/web/mensaje",
            new { Nombre = "Pedro", Telefono = "612345678", Mensaje = "¿Cuánto cuesta la pantalla de un S23?", Asunto = "presupuesto", Acepta = true }))
            .EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Anonimo.GetAsync("api/mensajes-web")).StatusCode);
        var mensaje = (await f.Raiz.DatosAsync("api/mensajes-web")).EnumerateArray().Single(m => m.GetProperty("nombre").GetString() == "Pedro");
        Assert.False(mensaje.GetProperty("leido").GetBoolean());
        var antes = (await f.Raiz.DatosAsync("api/mensajes-web/avisos")).GetProperty("mensajes").GetInt32();
        (await f.Raiz.PatchAsJsonAsync($"api/mensajes-web/{mensaje.GetProperty("id").GetInt32()}/leido", true)).EnsureSuccessStatusCode();
        Assert.Equal(antes - 1, (await f.Raiz.DatosAsync("api/mensajes-web/avisos")).GetProperty("mensajes").GetInt32());

        // Cada empresa ve solo los suyos
        Assert.DoesNotContain((await f.Otra.DatosAsync("api/mensajes-web")).EnumerateArray(), m => m.GetProperty("nombre").GetString() == "Pedro");
    }

    [Fact]
    public async Task El_horario_de_citas_se_valida_al_guardar_la_empresa()
    {
        var actual = await f.Otra.DatosAsync("api/configuracion/empresa");
        Dictionary<string, object?> Con(string clave, object valor)
        {
            var d = actual.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
            d[clave] = valor;
            return d;
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Otra.PutAsJsonAsync("api/configuracion/empresa", Con("citaFranjas", "14:00-10:00"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Otra.PutAsJsonAsync("api/configuracion/empresa", Con("citaFranjas", "10:00-14:00,13:00-15:00"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Otra.PutAsJsonAsync("api/configuracion/empresa", Con("citaDias", "0,8"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Otra.PutAsJsonAsync("api/configuracion/empresa", Con("citaMinutos", 5))).StatusCode);

        (await f.Otra.PutAsJsonAsync("api/configuracion/empresa", Con("citaFranjas", " 17:00 - 20:30 ; 9:00-13:00"))).EnsureSuccessStatusCode();
        Assert.Equal("09:00-13:00,17:00-20:30", (await f.Otra.DatosAsync("api/configuracion/empresa")).GetProperty("citaFranjas").GetString());
    }

    // ── Enlaces públicos ──────────────────────────────────────────

    [Fact]
    public async Task Los_pdf_exigen_un_enlace_firmado_del_mismo_documento_y_empresa()
    {
        var cliente  = await f.CrearClienteAsync(f.Otra);
        var producto = await f.CrearProductoAsync(f.Otra, 10);
        var id1 = (await f.VenderAsync(f.Otra, cliente, producto, 1).DatosAsync()).GetProperty("id").GetInt32();
        var id2 = (await f.VenderAsync(f.Otra, cliente, producto, 1).DatosAsync()).GetProperty("id").GetInt32();
        var t   = (await f.Otra.DatosAsync($"api/ventas/{id1}")).GetProperty("tokenPublico").GetString();

        Assert.Equal(HttpStatusCode.Unauthorized, (await f.Anonimo.GetAsync($"api/ventas/{id1}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,     (await f.Anonimo.GetAsync($"api/ventas/{id2}/pdf?t={t}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,     (await f.Anonimo.GetAsync($"api/facturas/{id1}/pdf?t={t}")).StatusCode);

        var ok = await f.Anonimo.GetAsync($"api/ventas/{id1}/pdf?t={t}");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("application/pdf", ok.Content.Headers.ContentType?.MediaType);
    }

    // ── Ventas, stock, facturas y caja ────────────────────────────

    [Fact]
    public async Task Vender_y_anular_cuadra_stock_factura_y_caja()
    {
        var sesion   = (await f.Raiz.PostAsJsonAsync("api/caja/abrir", new { EfectivoApertura = 50m }).DatosAsync()).GetProperty("id").GetInt32();
        var cliente  = await f.CrearClienteAsync(f.Raiz);
        var producto = await f.CrearProductoAsync(f.Raiz, 5);

        var venta = await f.VenderAsync(f.Raiz, cliente, producto, 2, descuento: 5).DatosAsync();
        var id    = venta.GetProperty("id").GetInt32();
        Assert.Equal(15m,    venta.Dec("baseImponible"));
        Assert.Equal(18.15m, venta.Dec("total"));
        Assert.Equal(3, await f.StockAsync(f.Raiz, producto));
        Assert.Equal(18.15m, (await f.Raiz.DatosAsync($"api/caja/{sesion}")).Dec("totalEfectivo"));
        Assert.Equal(15m, await f.SqlAsync<decimal>(
            $"SELECT SUM(l.subtotal) FROM factura_lineas l JOIN facturas x ON x.id = l.factura_id WHERE x.venta_id = {id}"));

        // Ticket ESC/POS para la ticketera: empieza con ESC @, lleva el total y el Code128 con el número
        var ticket = await f.Raiz.GetByteArrayAsync($"api/ventas/{id}/escpos");
        var texto  = System.Text.Encoding.Latin1.GetString(ticket);
        Assert.Equal(new byte[] { 0x1B, 0x40 }, ticket[..2]);
        Assert.Contains("18,15", texto);
        Assert.Contains("\x1Dk\x49", texto);
        Assert.Contains("{B" + venta.GetProperty("numeroVenta").GetString(), texto);
        Assert.Equal(new byte[] { 0x1D, 0x56, 0x42, 0 }, ticket[^4..]);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await f.Raiz.GetAsync("api/ventas/999999/escpos")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await f.Anonimo.GetAsync($"api/ventas/{id}/escpos")).StatusCode);

        var anular = () => f.Raiz.PatchAsJsonAsync($"api/ventas/{id}/estado", new { Estado = "anulada" });
        (await anular()).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await anular()).StatusCode);

        Assert.Equal(5, await f.StockAsync(f.Raiz, producto));
        Assert.Equal(0m, (await f.Raiz.DatosAsync($"api/caja/{sesion}")).Dec("totalEfectivo"));
        Assert.True(await f.SqlAsync<bool>($"SELECT anulada FROM facturas WHERE venta_id = {id}"));
    }

    [Fact]
    public async Task Una_venta_rechazada_no_deja_rastro_ni_huecos_en_la_numeracion()
    {
        var cliente  = await f.CrearClienteAsync(f.Otra);
        var producto = await f.CrearProductoAsync(f.Otra, 1);
        const string estado = "SELECT (SELECT COUNT(*) FROM {0}.ventas) || '/' || COALESCE((SELECT ultimo FROM {0}.numeracion_secuencias WHERE tipo='factura'), 0)";
        var schema = await f.SqlAsync<string>("SELECT schema_name FROM usuarios WHERE username = 'jefe2'");
        var antes  = await f.SqlAsync<string>(string.Format(estado, schema));

        Assert.Equal(HttpStatusCode.BadRequest, (await f.VenderAsync(f.Otra, cliente, producto, 2)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.VenderAsync(f.Otra, cliente, producto, 1, descuento: 99)).StatusCode);

        Assert.Equal(1, await f.StockAsync(f.Otra, producto));
        Assert.Equal(antes, await f.SqlAsync<string>(string.Format(estado, schema)));
    }

    [Fact]
    public async Task La_factura_manual_conserva_lineas_y_datos_del_cliente()
    {
        var cliente = await f.CrearClienteAsync(f.Raiz, "Original");
        var id = (await f.Raiz.PostAsJsonAsync("api/facturas", new
        {
            ClienteId = cliente, FechaEmision = DateTime.Today,
            Lineas = new[] { new { Descripcion = "Pantalla", Cantidad = 2, PrecioUnitario = 30m } }
        }).DatosAsync()).GetProperty("id").GetInt32();

        (await f.Raiz.PutAsJsonAsync($"api/clientes/{cliente}",
            new { Nombre = "Cambiado", Email = $"{Guid.NewGuid():N}@example.com", Activo = true })).EnsureSuccessStatusCode();

        var factura = await f.Raiz.DatosAsync($"api/facturas/{id}");
        Assert.Equal("Original", factura.GetProperty("clienteNombre").GetString());
        Assert.Equal("Pantalla", factura.GetProperty("lineas")[0].GetProperty("descripcion").GetString());
        Assert.Equal(HttpStatusCode.OK, (await f.Raiz.GetAsync($"api/facturas/{id}/pdf")).StatusCode);
    }

    [Fact]
    public async Task La_factura_manual_admite_datos_escritos_a_mano_y_cliente_nuevo()
    {
        // Cliente existente con datos retocados solo para esta factura
        var cliente = await f.CrearClienteAsync(f.Raiz, "Ficha");
        var id1 = (await f.Raiz.PostAsJsonAsync("api/facturas", new
        {
            ClienteId = cliente, FechaEmision = DateTime.Today, PorcentajeIva = 10m,
            ClienteNombre = "Taller Pérez SL", ClienteNif = "b12345678", ClienteDireccion = "Calle Mayor 1, 30730 San Javier",
            Observaciones = "Pago por transferencia",
            Lineas = new[] { new { Descripcion = "Mano de obra", Cantidad = 1, PrecioUnitario = 100m } }
        }).DatosAsync()).GetProperty("id").GetInt32();
        var f1 = await f.Raiz.DatosAsync($"api/facturas/{id1}");
        Assert.Equal("Taller Pérez SL", f1.GetProperty("clienteNombre").GetString());
        Assert.Equal("B12345678", f1.GetProperty("clienteNif").GetString());
        Assert.Equal("Pago por transferencia", f1.GetProperty("observaciones").GetString());
        Assert.Equal(110m, f1.Dec("total"));
        Assert.Equal("Ficha", (await f.Raiz.DatosAsync($"api/clientes/{cliente}")).GetProperty("nombre").GetString());

        // Cliente nuevo: se da de alta con la factura
        var id2 = (await f.Raiz.PostAsJsonAsync("api/facturas", new
        {
            ClienteId = 0, FechaEmision = DateTime.Today,
            ClienteNombre = "Nuevo", ClienteApellidos = "Cliente", ClienteNif = "12345678Z",
            Lineas = new[] { new { Descripcion = "Funda", Cantidad = 1, PrecioUnitario = 10m } }
        }).DatosAsync()).GetProperty("id").GetInt32();
        var f2 = await f.Raiz.DatosAsync($"api/facturas/{id2}");
        var nuevo = f2.GetProperty("clienteId").GetInt32();
        Assert.True(nuevo > 0 && nuevo != cliente);
        Assert.Equal("Nuevo", (await f.Raiz.DatosAsync($"api/clientes/{nuevo}")).GetProperty("nombre").GetString());
        Assert.Equal(HttpStatusCode.OK, (await f.Raiz.GetAsync($"api/facturas/{id2}/pdf")).StatusCode);

        // Sin cliente ni nombre: rechazada
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Raiz.PostAsJsonAsync("api/facturas", new
        {
            ClienteId = 0, FechaEmision = DateTime.Today,
            Lineas = new[] { new { Descripcion = "X", Cantidad = 1, PrecioUnitario = 1m } }
        })).StatusCode);
    }

    // ── Reparaciones y compras ────────────────────────────────────

    [Fact]
    public async Task Reparacion_devuelve_piezas_y_no_modifica_facturas_emitidas()
    {
        var cliente  = await f.CrearClienteAsync(f.Raiz);
        var producto = await f.CrearProductoAsync(f.Raiz, 4);
        var rep      = await f.Raiz.PostAsJsonAsync("api/reparaciones",
            new { ClienteId = cliente, Dispositivo = "Móvil", DescripcionFalla = "Pantalla <b>rota</b>" }).DatosAsync();
        var id       = rep.GetProperty("id").GetInt32();

        var pieza = () => f.Raiz.PostAsJsonAsync($"api/reparaciones/{id}/detalles",
            new { ProductoId = producto, Descripcion = "Pieza", Cantidad = 3, PrecioUnitario = 10m }).DatosAsync();
        var detalle = (await pieza()).GetProperty("id").GetInt32();
        Assert.Equal(1, await f.StockAsync(f.Raiz, producto));
        (await f.Raiz.DeleteAsync($"api/reparaciones/{id}/detalles/{detalle}")).EnsureSuccessStatusCode();
        Assert.Equal(4, await f.StockAsync(f.Raiz, producto));
        await pieza();

        Task<HttpResponseMessage> Estado(string estado, decimal? precio) =>
            f.Raiz.PatchAsJsonAsync($"api/reparaciones/{id}/estado", new { Estado = estado, PrecioFinal = precio });

        await Estado("reparado", 121m).DatosAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await Estado("entregado", 200m)).StatusCode);
        await Estado("entregado", null).DatosAsync();

        var facturaId = (await f.Raiz.DatosAsync($"api/reparaciones/{id}/factura-id")).GetInt32();
        Assert.Equal(121m, (await f.Raiz.DatosAsync($"api/facturas/{facturaId}")).Dec("total"));
        Assert.Equal(100m, await f.SqlAsync<decimal>($"SELECT SUM(subtotal) FROM factura_lineas WHERE factura_id = {facturaId}"));

        // Anulada la factura, sí se puede cambiar el precio y se emite otra
        (await f.Raiz.PostAsJsonAsync($"api/facturas/{facturaId}/anular", new { MotivoAnulacion = "Precio" })).EnsureSuccessStatusCode();
        await Estado("entregado", 242m).DatosAsync();
        Assert.NotEqual(facturaId, (await f.Raiz.DatosAsync($"api/reparaciones/{id}/factura-id")).GetInt32());

        var t = rep.GetProperty("tokenPublico").GetString();
        foreach (var doc in new[] { "pdf", "etiqueta", "pdf?formato=ticket_80mm" })
            Assert.Equal(HttpStatusCode.OK, (await f.Anonimo.GetAsync(
                $"api/reparaciones/{id}/{doc}{(doc.Contains('?') ? '&' : '?')}t={t}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Anonimo.GetAsync($"portal/reparacion/{id}?t={t}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Anonimo.GetAsync($"api/portal/reparacion/{id}?t={t}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Anonimo.GetAsync(
            $"api/reparaciones/seguimiento?numero={rep.GetProperty("numeroOrden").GetString()}")).StatusCode);
    }

    [Fact]
    public async Task Al_marcar_reparado_se_factura_sola()
    {
        var cliente = await f.CrearClienteAsync(f.Raiz);
        async Task<int> Nueva(decimal? estimado) => (await f.Raiz.PostAsJsonAsync("api/reparaciones",
            new { ClienteId = cliente, Dispositivo = "Móvil", DescripcionFalla = "Batería", PrecioEstimado = estimado })
            .DatosAsync()).GetProperty("id").GetInt32();
        Task<HttpResponseMessage> Estado(int id, string estado, decimal? precio = null) =>
            f.Raiz.PatchAsJsonAsync($"api/reparaciones/{id}/estado", new { Estado = estado, PrecioFinal = precio });
        Task<long> Facturas(int id) => f.SqlAsync<long>($"SELECT COUNT(*) FROM facturas WHERE reparacion_id = {id}");

        // Sin precio final se usa el estimado, y al entregar no se factura otra vez
        var conEstimado = await Nueva(60.50m);
        await Estado(conEstimado, "en_reparacion").DatosAsync();
        Assert.Equal(0, await Facturas(conEstimado));
        Assert.Equal(60.50m, (await Estado(conEstimado, "reparado").DatosAsync()).Dec("precioFinal"));
        await Estado(conEstimado, "entregado").DatosAsync();
        Assert.Equal(1, await Facturas(conEstimado));
        Assert.Equal(60.50m, await f.SqlAsync<decimal>($"SELECT total FROM facturas WHERE reparacion_id = {conEstimado}"));

        // Sin ningún precio se avisa y el estado no cambia; con 0 (garantía) se cierra sin factura
        var sinPrecio = await Nueva(null);
        Assert.Equal(HttpStatusCode.BadRequest, (await Estado(sinPrecio, "reparado")).StatusCode);
        Assert.Equal("recibido", await f.SqlAsync<string>($"SELECT estado FROM reparaciones WHERE id = {sinPrecio}"));
        await Estado(sinPrecio, "reparado", 0m).DatosAsync();
        Assert.Equal(0, await Facturas(sinPrecio));
    }

    [Fact]
    public async Task Comprar_suma_stock()
    {
        var producto  = await f.CrearProductoAsync(f.Otra, 1);
        var proveedor = (await f.Otra.PostAsJsonAsync("api/compras/proveedores", new { Nombre = "Mayorista" }).DatosAsync()).GetProperty("id").GetInt32();
        await f.Otra.PostAsJsonAsync("api/compras", new
        {
            ProveedorId = proveedor, Detalles = new[] { new { ProductoId = producto, Cantidad = 9, CostoUnitario = 2.5m } }
        }).DatosAsync();
        Assert.Equal(10, await f.StockAsync(f.Otra, producto));
    }

    // ── Login ─────────────────────────────────────────────────────

    [Fact]
    public async Task Tras_varios_fallos_el_login_se_bloquea()
    {
        var codigos = new List<HttpStatusCode>();
        for (var i = 0; i < 9; i++)
            codigos.Add((await f.Anonimo.PostAsJsonAsync("api/auth/login", new { Username = "victima", Password = "mal" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, codigos[0]);
        Assert.Equal(HttpStatusCode.TooManyRequests, codigos[^1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("corta")]
    public void Se_rechazan_claves_jwt_inseguras(string? clave) => Assert.False(ClaveJwt.EsSegura(clave));

    // ── Facturas y usuarios ───────────────────────────────────────

    [Fact]
    public async Task Un_email_que_no_sale_no_se_da_por_enviado()
    {
        var cliente = await f.CrearClienteAsync(f.Raiz);
        var id      = await CrearFacturaAsync(cliente, DateTime.Today);

        var r = await f.Raiz.PostAsJsonAsync($"api/facturas/{id}/enviar-email", new { Destinatario = "a@example.com" });
        Assert.False(r.IsSuccessStatusCode); // en las pruebas no hay SMTP configurado
        Assert.Contains("SMTP no configurado", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task La_factura_manual_exige_una_fecha_del_ejercicio_actual()
    {
        var cliente = await f.CrearClienteAsync(f.Raiz);
        foreach (var fecha in new[] { DateTime.Today.AddDays(1), DateTime.Today.AddYears(-1) })
            Assert.Equal(HttpStatusCode.BadRequest, (await PostFacturaAsync(cliente, fecha)).StatusCode);
    }

    [Fact]
    public async Task El_pdf_de_una_factura_anulada_se_puede_abrir_y_es_distinto()
    {
        var id    = await CrearFacturaAsync(await f.CrearClienteAsync(f.Raiz), DateTime.Today);
        foreach (var formato in new[] { "a4", "ticket_80mm", "ticket_58mm" })
            (await f.Raiz.GetAsync($"api/facturas/{id}/pdf?formato={formato}")).EnsureSuccessStatusCode();
        var antes = (await f.Raiz.GetByteArrayAsync($"api/facturas/{id}/pdf?formato=a4")).Length;
        (await f.Raiz.PostAsJsonAsync($"api/facturas/{id}/anular", new { MotivoAnulacion = "Error" })).EnsureSuccessStatusCode();
        foreach (var formato in new[] { "a4", "ticket_80mm", "ticket_58mm" })
            (await f.Raiz.GetAsync($"api/facturas/{id}/pdf?formato={formato}")).EnsureSuccessStatusCode();
        Assert.NotEqual(antes, (await f.Raiz.GetByteArrayAsync($"api/facturas/{id}/pdf?formato=a4")).Length);
    }

    [Fact]
    public async Task El_login_no_distingue_mayusculas_ni_permite_usuarios_repetidos()
    {
        (await CrearUsuarioAsync("  Marta.Lopez ")).EnsureSuccessStatusCode();
        await f.LoginAsync("MARTA.lopez", ApiFixture.AdminPassword);
        Assert.Equal(HttpStatusCode.Conflict, (await CrearUsuarioAsync("marta.LOPEZ")).StatusCode);
    }

    [Theory]
    [InlineData("con espacios", "Ana", null)]
    [InlineData("ab", "Ana", null)]
    [InlineData("valido1", " ", null)]
    [InlineData("valido2", "Ana", "no-es-email")]
    public async Task Los_datos_de_usuario_no_validos_devuelven_un_mensaje(string usuario, string nombre, string? email)
    {
        var r = await CrearUsuarioAsync(usuario, nombre, email);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var json = System.Text.Json.JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.NotEqual("", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Un_admin_no_puede_desactivarse_ni_quitarse_el_rol()
    {
        (await CrearUsuarioAsync("admin.dos", rol: "admin")).EnsureSuccessStatusCode();
        var api = await f.LoginAsync("admin.dos", ApiFixture.AdminPassword);
        var id  = await f.SqlAsync<int>("SELECT id FROM usuarios WHERE username = 'admin.dos'");

        Task<HttpResponseMessage> Editar(string rol, bool activo) =>
            api.PutAsJsonAsync($"api/usuarios/{id}", new { Nombre = "Dos", Rol = rol, Activo = activo });
        Assert.Equal(HttpStatusCode.BadRequest, (await Editar("empleado", true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Editar("admin", false)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,         (await Editar("admin", true)).StatusCode);
    }

    private Task<HttpResponseMessage> CrearUsuarioAsync(string usuario, string nombre = "Ana", string? email = null, string rol = "empleado") =>
        f.Raiz.PostAsJsonAsync("api/usuarios", new { Username = usuario, Nombre = nombre, Email = email, Password = ApiFixture.AdminPassword, Rol = rol });

    private Task<HttpResponseMessage> PostFacturaAsync(int cliente, DateTime fecha) =>
        f.Raiz.PostAsJsonAsync("api/facturas", new
        {
            ClienteId = cliente, FechaEmision = fecha,
            Lineas = new[] { new { Descripcion = "Pantalla", Cantidad = 1, PrecioUnitario = 50m } }
        });

    private async Task<int> CrearFacturaAsync(int cliente, DateTime fecha) =>
        (await PostFacturaAsync(cliente, fecha).DatosAsync()).GetProperty("id").GetInt32();

    [Fact]
    public async Task El_resguardo_y_las_facturas_salen_en_ESC_POS_con_su_codigo_de_barras()
    {
        var cliente = await f.CrearClienteAsync(f.Raiz, "Ticketera");
        var rep = await f.Raiz.PostAsJsonAsync("api/reparaciones",
            new { ClienteId = cliente, Dispositivo = "Móvil", Marca = "Apple", Modelo = "iPhone 13", Imei = "356789012345678",
                  DescripcionFalla = "Pantalla rota, no da imagen", PrecioEstimado = 89.9m }).DatosAsync();
        var repId  = rep.GetProperty("id").GetInt32();
        var numero = rep.GetProperty("numeroOrden").GetString()!;

        var resguardo = await f.Raiz.GetByteArrayAsync($"api/reparaciones/{repId}/escpos");
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var cp858 = System.Text.Encoding.GetEncoding(858);
        var texto = cp858.GetString(resguardo);
        Assert.Equal(new byte[] { 0x1B, 0x40 }, resguardo[..2]);
        Assert.Contains("RESGUARDO DE DEPÓSITO", texto);
        Assert.Contains("356789012345678", texto);
        Assert.Contains("Pantalla rota", texto);
        Assert.Contains("89,90", texto);
        Assert.Contains("{B" + numero, texto);
        // Ninguna línea pasa de las 42 columnas del papel de 80 mm
        var lineas = texto.Split('\n').Where(l => !l.Contains('\x1B') && !l.Contains('\x1D')).ToList();
        Assert.True(lineas.Count > 15);
        Assert.All(lineas, l => Assert.True(l.Length <= 42, l));
        Assert.Contains(texto.Split('\n'), l => l.Replace("\x1B" + "E\x01", "").Length == 42 && l.EndsWith("89,90 €"));   // total en negrita, a la derecha

        // Factura manual y después anulada, con el motivo
        var facId = (await f.Raiz.PostAsJsonAsync("api/facturas", new
        {
            ClienteId = cliente, FechaEmision = DateTime.Today,
            Lineas = new[] { new { Descripcion = "Cambio de pantalla", Cantidad = 1, PrecioUnitario = 100m } }
        }).DatosAsync()).GetProperty("id").GetInt32();
        var numFac = (await f.Raiz.DatosAsync($"api/facturas/{facId}")).GetProperty("numeroFactura").GetString()!;
        var fac = cp858.GetString(await f.Raiz.GetByteArrayAsync($"api/facturas/{facId}/escpos"));
        Assert.Contains("FACTURA SIMPLIFICADA", fac);
        Assert.Contains("Cambio de pantalla", fac);
        Assert.Contains("121,00", fac);
        Assert.Contains("{B" + numFac, fac);

        (await f.Raiz.PostAsJsonAsync($"api/facturas/{facId}/anular", new { MotivoAnulacion = "Error en el precio" })).EnsureSuccessStatusCode();
        var anulada = cp858.GetString(await f.Raiz.GetByteArrayAsync($"api/facturas/{facId}/escpos"));
        Assert.Contains("FACTURA ANULADA", anulada);
        Assert.Contains("Error en el precio", anulada);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Raiz.GetAsync("api/facturas/999999/escpos")).StatusCode);
    }
}
