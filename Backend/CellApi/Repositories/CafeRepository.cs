using System.Data;
using CellApi.Data;
using CellApi.DTOs;
using CellApi.Services;
using Dapper;

namespace CellApi.Repositories;

/// <summary>Carta, fichajes e informes del TPV de cafetería (las ventas van por <see cref="VentaRepository"/>).</summary>
public class CafeRepository
{
    private readonly DbConnectionFactory _db;
    public CafeRepository(DbConnectionFactory db) => _db = db;

    // ── Carta ─────────────────────────────────────────────────────

    public async Task<(List<CafeCategoriaDto> Categorias, List<CafeProductoDto> Productos)> GetCartaAsync(bool soloActivos)
    {
        using var conn = _db.CreateConnection();
        var filtro = soloActivos ? "WHERE activo" : "";
        var cats = await conn.QueryAsync<CafeCategoriaDto>(
            $"SELECT id, nombre, nombre_ar, color, orden, activo, icono, imagen_id FROM categorias {filtro} ORDER BY orden, nombre");
        var prods = await conn.QueryAsync<CafeProductoDto>($@"
            SELECT id, nombre, nombre_ar, categoria_id, precio_venta AS precio, orden, activo, icono, imagen_id
            FROM productos {filtro} ORDER BY orden, nombre");
        return (cats.ToList(), prods.ToList());
    }

    public async Task<List<CafeTarifaDto>> GetTarifasAsync(bool soloActivas)
    {
        using var conn = _db.CreateConnection();
        var tarifas = (await conn.QueryAsync<CafeTarifaDto>(
            $@"SELECT id, nombre, color, orden, activo, to_char(hora_desde, 'HH24:MI') AS hora_desde,
                      to_char(hora_hasta, 'HH24:MI') AS hora_hasta, dias
               FROM tarifas {(soloActivas ? "WHERE activo" : "")} ORDER BY orden, id")).ToList();
        if (tarifas.Count == 0) return tarifas;
        var precios = await conn.QueryAsync<(int TarifaId, int ProductoId, decimal Precio)>(
            "SELECT tarifa_id, producto_id, precio FROM tarifa_precios WHERE tarifa_id = ANY(@Ids)",
            new { Ids = tarifas.Select(t => t.Id).ToArray() });
        var porId = tarifas.ToDictionary(t => t.Id);
        foreach (var p in precios) porId[p.TarifaId].Precios[p.ProductoId] = p.Precio;
        return tarifas;
    }

    public async Task<int> GuardarCategoriaAsync(CafeCategoriaDto c)
    {
        using var conn = _db.CreateConnection();
        if (c.Id == 0)
            return await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO categorias (nombre, nombre_ar, color, orden, activo, icono)
                VALUES (@Nombre, @NombreAr, @Color, COALESCE((SELECT MAX(orden) FROM categorias), 0) + 1, @Activo, @Icono)
                RETURNING id", c);
        var n = await conn.ExecuteAsync(
            "UPDATE categorias SET nombre = @Nombre, nombre_ar = @NombreAr, color = @Color, orden = @Orden, activo = @Activo, icono = @Icono WHERE id = @Id", c);
        return n == 0 ? 0 : c.Id;
    }

    /// <summary>Borra la categoría si está vacía; devuelve false si aún tiene productos.</summary>
    public async Task<bool?> BorrarCategoriaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        if (!await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM categorias WHERE id = @Id)", new { Id = id }))
            return null;
        if (await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM productos WHERE categoria_id = @Id AND activo)", new { Id = id }))
            return false;
        using var tx = conn.BeginTransaction();
        var borrada = await conn.QueryFirstOrDefaultAsync<ProdImagen>(
            "DELETE FROM categorias WHERE id = @Id RETURNING id, imagen_id", new { Id = id }, tx);
        if (borrada?.ImagenId is int img)
            await conn.ExecuteAsync("DELETE FROM cafe_imagenes WHERE id = @Id", new { Id = img }, tx);
        tx.Commit();
        return true;
    }

    public async Task<bool> ExisteCategoriaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM categorias WHERE id = @Id)", new { Id = id });
    }

    public async Task<int> GuardarProductoAsync(CafeProductoDto p)
    {
        using var conn = _db.CreateConnection();
        if (p.Id == 0)
            return await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO productos (nombre, nombre_ar, categoria_id, precio_venta, controla_stock, orden, activo, icono)
                VALUES (@Nombre, @NombreAr, @CategoriaId, @Precio, false,
                        COALESCE((SELECT MAX(orden) FROM productos WHERE categoria_id IS NOT DISTINCT FROM @CategoriaId), 0) + 1,
                        @Activo, @Icono)
                RETURNING id", p);
        var n = await conn.ExecuteAsync(@"
            UPDATE productos SET nombre = @Nombre, nombre_ar = @NombreAr, categoria_id = @CategoriaId, precio_venta = @Precio,
                   orden = @Orden, activo = @Activo, icono = @Icono, fecha_modificacion = NOW()
            WHERE id = @Id", p);
        return n == 0 ? 0 : p.Id;
    }

    /// <summary>Borra el producto; si ya se vendió alguna vez solo lo quita de la carta (las ventas lo nombran).</summary>
    public async Task<bool> BorrarProductoAsync(int id)
    {
        using var conn = _db.CreateConnection();
        var usado = await conn.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (SELECT 1 FROM venta_detalles WHERE producto_id = @Id)
                OR EXISTS (SELECT 1 FROM inventario_movimientos WHERE producto_id = @Id)", new { Id = id });
        if (usado)
            return await conn.ExecuteAsync(
                "UPDATE productos SET activo = false, fecha_modificacion = NOW() WHERE id = @Id", new { Id = id }) > 0;

        using var tx = conn.BeginTransaction();
        var borrado = await conn.QueryFirstOrDefaultAsync<ProdImagen>(
            "DELETE FROM productos WHERE id = @Id RETURNING id, imagen_id", new { Id = id }, tx);
        if (borrado?.ImagenId is int img)
            await conn.ExecuteAsync("DELETE FROM cafe_imagenes WHERE id = @Id", new { Id = img }, tx);
        tx.Commit();
        return borrado != null;
    }

    // ── Fotos de los productos ────────────────────────────────────

    /// <summary>Tablas que pueden tener foto: los productos y las categorías de la carta.</summary>
    public const string Productos = "productos", Categorias = "categorias";

    private static string TablaFoto(string tabla) =>
        tabla is Productos or Categorias ? tabla : throw new ArgumentException("Tabla no válida.");

    /// <summary>Pone (o cambia) la foto del producto o la categoría y borra la anterior. Null si no existe.</summary>
    public async Task<int?> PonerImagenAsync(int id, byte[] datos, string tipo, string tabla = Productos)
    {
        var t = TablaFoto(tabla);
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        var actual = await conn.QueryFirstOrDefaultAsync<ProdImagen>(
            $"SELECT id, imagen_id FROM {t} WHERE id = @Id FOR UPDATE", new { Id = id }, tx);
        if (actual == null) return null;
        var nueva = await conn.ExecuteScalarAsync<int>(
            "INSERT INTO cafe_imagenes (tipo, contenido) VALUES (@Tipo, @Contenido) RETURNING id",
            new { Tipo = tipo, Contenido = datos }, tx);
        await conn.ExecuteAsync(
            t == Productos ? "UPDATE productos SET imagen_id = @Img, fecha_modificacion = NOW() WHERE id = @Id"
                           : "UPDATE categorias SET imagen_id = @Img WHERE id = @Id",
            new { Img = nueva, Id = id }, tx);
        if (actual.ImagenId is int vieja)
            await conn.ExecuteAsync("DELETE FROM cafe_imagenes WHERE id = @Id", new { Id = vieja }, tx);
        tx.Commit();
        return nueva;
    }

    /// <summary>Quita la foto del producto o la categoría. False si no existe.</summary>
    public async Task<bool> QuitarImagenAsync(int id, string tabla = Productos)
    {
        var t = TablaFoto(tabla);
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        var actual = await conn.QueryFirstOrDefaultAsync<ProdImagen>(
            $"SELECT id, imagen_id FROM {t} WHERE id = @Id FOR UPDATE", new { Id = id }, tx);
        if (actual == null) return false;
        if (actual.ImagenId is int vieja)
        {
            await conn.ExecuteAsync($"UPDATE {t} SET imagen_id = NULL WHERE id = @Id", new { Id = id }, tx);
            await conn.ExecuteAsync("DELETE FROM cafe_imagenes WHERE id = @Id", new { Id = vieja }, tx);
        }
        tx.Commit();
        return true;
    }

    public async Task<(byte[] Contenido, string Tipo)?> ObtenerImagenAsync(string schema, int id)
    {
        using var conn = _db.CreateConnectionForSchema(schema);
        var fila = await conn.QueryFirstOrDefaultAsync<ImagenFila>(
            "SELECT contenido, tipo FROM cafe_imagenes WHERE id = @Id", new { Id = id });
        return fila == null ? null : (fila.Contenido, fila.Tipo);
    }

    private sealed class ProdImagen { public int Id { get; set; } public int? ImagenId { get; set; } }
    private sealed class ImagenFila { public byte[] Contenido { get; set; } = []; public string Tipo { get; set; } = ""; }

    // ── Tarifas ───────────────────────────────────────────────────

    public async Task<int> GuardarTarifaAsync(CafeTarifaDto t)
    {
        using var conn = _db.CreateConnection();
        if (t.Id == 0)
            return await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO tarifas (nombre, color, orden, activo, hora_desde, hora_hasta, dias)
                VALUES (@Nombre, @Color, COALESCE((SELECT MAX(orden) FROM tarifas), 0) + 1, @Activo,
                        @HoraDesde::time, @HoraHasta::time, @Dias)
                RETURNING id", t);
        var n = await conn.ExecuteAsync(
            @"UPDATE tarifas SET nombre = @Nombre, color = @Color, activo = @Activo,
                     hora_desde = @HoraDesde::time, hora_hasta = @HoraHasta::time, dias = @Dias WHERE id = @Id", t);
        return n == 0 ? 0 : t.Id;
    }

    public async Task<bool> BorrarTarifaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteAsync("DELETE FROM tarifas WHERE id = @Id", new { Id = id }) > 0;
    }

    public async Task<bool> ExisteNombreTarifaAsync(string nombre, int salvoId)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM tarifas WHERE lower(nombre) = lower(@Nombre) AND id <> @Id)",
            new { Nombre = nombre, Id = salvoId });
    }

    /// <summary>Nombre de la tarifa si existe y está activa.</summary>
    public async Task<string?> GetTarifaActivaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<string?>("SELECT nombre FROM tarifas WHERE id = @Id AND activo", new { Id = id });
    }

    /// <summary>Precios propios de una tarifa: con precio se guarda, sin precio vuelve al de la carta.</summary>
    public async Task<bool> GuardarPreciosTarifaAsync(int tarifaId, List<CafeTarifaPrecioDto> precios)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        if (!await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM tarifas WHERE id = @Id)", new { Id = tarifaId }, tx))
            return false;
        foreach (var p in precios)
        {
            if (p.Precio is decimal precio)
                await conn.ExecuteAsync(@"
                    INSERT INTO tarifa_precios (tarifa_id, producto_id, precio)
                    SELECT @T, id, @Precio FROM productos WHERE id = @P
                    ON CONFLICT (tarifa_id, producto_id) DO UPDATE SET precio = EXCLUDED.precio",
                    new { T = tarifaId, P = p.ProductoId, Precio = precio }, tx);
            else
                await conn.ExecuteAsync("DELETE FROM tarifa_precios WHERE tarifa_id = @T AND producto_id = @P",
                    new { T = tarifaId, P = p.ProductoId }, tx);
        }
        tx.Commit();
        return true;
    }

    /// <summary>Sube o baja un porcentaje los precios de la carta o de una tarifa. Devuelve cuántos cambió.</summary>
    public async Task<int> AjustarPreciosAsync(CafeAjustePreciosDto a)
    {
        using var conn = _db.CreateConnection();
        var p = new { F = 1 + a.Porcentaje / 100, R = a.Redondeo, T = a.TarifaId, Cat = a.CategoriaId };
        const string nuevo = "GREATEST(0, ROUND({0} * @F / @R) * @R)";
        const string cat   = "(@Cat::int IS NULL OR p.categoria_id = @Cat)";
        if (a.TarifaId == null)
            return await conn.ExecuteAsync($@"
                UPDATE productos p SET precio_venta = {string.Format(nuevo, "p.precio_venta")}, fecha_modificacion = NOW()
                WHERE {cat}", p);
        if (a.DesdeCarta)
            return await conn.ExecuteAsync($@"
                INSERT INTO tarifa_precios (tarifa_id, producto_id, precio)
                SELECT @T, p.id, {string.Format(nuevo, "p.precio_venta")} FROM productos p WHERE {cat}
                ON CONFLICT (tarifa_id, producto_id) DO UPDATE SET precio = EXCLUDED.precio", p);
        return await conn.ExecuteAsync($@"
            UPDATE tarifa_precios tp SET precio = {string.Format(nuevo, "tp.precio")}
            FROM productos p WHERE p.id = tp.producto_id AND tp.tarifa_id = @T AND {cat}", p);
    }

    // ── Importar carta ────────────────────────────────────────────

    /// <summary>
    /// Da de alta o actualiza los productos del archivo (se buscan por nombre). Con <paramref name="guardar"/>
    /// en false hace lo mismo y lo deshace, para enseñar antes lo que va a pasar.
    /// </summary>
    public async Task<CafeImportarResultadoDto> ImportarAsync(List<ImportadorCarta.Fila> filas, bool guardar)
    {
        var r = new CafeImportarResultadoDto();
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext('cafe_importar'))", transaction: tx);

        var cats = (await conn.QueryAsync<(int Id, string Nombre)>("SELECT id, nombre FROM categorias", transaction: tx))
            .GroupBy(c => c.Nombre.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        var prods = (await conn.QueryAsync<(int Id, string Nombre, bool Activo)>(
                "SELECT id, nombre, activo FROM productos ORDER BY activo DESC, id", transaction: tx))
            .GroupBy(p => p.Nombre.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        var tarifas = (await conn.QueryAsync<(int Id, string Nombre)>("SELECT id, nombre FROM tarifas", transaction: tx))
            .GroupBy(t => t.Nombre.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        var tocados = new HashSet<int>();

        foreach (var f in filas)
        {
            int? catId = null;
            if (f.Categoria is { } cn)
            {
                if (!cats.TryGetValue(cn.ToLowerInvariant(), out var id))
                {
                    id = await conn.ExecuteScalarAsync<int>(@"
                        INSERT INTO categorias (nombre, orden) VALUES (@Nombre, COALESCE((SELECT MAX(orden) FROM categorias), 0) + 1)
                        RETURNING id", new { Nombre = cn }, tx);
                    cats[cn.ToLowerInvariant()] = id;
                    r.CategoriasNuevas++;
                }
                catId = id;
            }

            var clave = f.Producto.ToLowerInvariant();
            if (prods.TryGetValue(clave, out var prodId))
            {
                await conn.ExecuteAsync(@"
                    UPDATE productos SET precio_venta = @Precio, categoria_id = COALESCE(@Cat, categoria_id),
                           icono = COALESCE(@Icono, icono), nombre_ar = COALESCE(@Ar, nombre_ar), activo = true, fecha_modificacion = NOW()
                    WHERE id = @Id", new { Precio = f.Precio, Cat = catId, f.Icono, Ar = f.NombreAr, Id = prodId }, tx);
                if (tocados.Add(prodId)) r.Actualizados++;
            }
            else
            {
                prodId = await conn.ExecuteScalarAsync<int>(@"
                    INSERT INTO productos (nombre, nombre_ar, categoria_id, precio_venta, controla_stock, orden, activo, icono)
                    VALUES (@Nombre, @Ar, @Cat, @Precio, false,
                            COALESCE((SELECT MAX(orden) FROM productos WHERE categoria_id IS NOT DISTINCT FROM @Cat), 0) + 1,
                            true, @Icono)
                    RETURNING id", new { Nombre = f.Producto, Ar = f.NombreAr, Cat = catId, f.Precio, f.Icono }, tx);
                prods[clave] = prodId;
                tocados.Add(prodId);
                r.Nuevos++;
            }

            foreach (var (tNombre, precio) in f.Tarifas)
            {
                if (!tarifas.TryGetValue(tNombre.ToLowerInvariant(), out var tId))
                {
                    tId = await conn.ExecuteScalarAsync<int>(@"
                        INSERT INTO tarifas (nombre, orden) VALUES (@Nombre, COALESCE((SELECT MAX(orden) FROM tarifas), 0) + 1)
                        RETURNING id", new { Nombre = tNombre }, tx);
                    tarifas[tNombre.ToLowerInvariant()] = tId;
                    r.TarifasNuevas++;
                }
                await conn.ExecuteAsync(@"
                    INSERT INTO tarifa_precios (tarifa_id, producto_id, precio) VALUES (@T, @P, @Precio)
                    ON CONFLICT (tarifa_id, producto_id) DO UPDATE SET precio = EXCLUDED.precio",
                    new { T = tId, P = prodId, Precio = precio }, tx);
            }
        }

        if (guardar) { tx.Commit(); r.Guardado = true; }
        else tx.Rollback();
        return r;
    }

    public async Task GuardarOrdenAsync(string tabla, List<int> ids)
    {
        if (tabla is not ("categorias" or "productos")) throw new ArgumentException("Tabla no válida.");
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        for (var i = 0; i < ids.Count; i++)
            await conn.ExecuteAsync($"UPDATE {tabla} SET orden = @Orden WHERE id = @Id", new { Orden = i + 1, Id = ids[i] }, tx);
        tx.Commit();
    }

    /// <summary>Productos de la carta que se pueden vender, por id, al precio de la tarifa (o de la carta).</summary>
    public async Task<Dictionary<int, (string Nombre, decimal Precio)>> GetVendiblesAsync(IEnumerable<int> ids, int? tarifaId = null)
    {
        using var conn = _db.CreateConnection();
        var filas = await conn.QueryAsync<(int Id, string Nombre, decimal Precio)>(@"
            SELECT p.id, p.nombre, COALESCE(tp.precio, p.precio_venta)
            FROM productos p
            LEFT JOIN tarifa_precios tp ON tp.producto_id = p.id AND tp.tarifa_id = @T
            WHERE p.activo AND p.id = ANY(@Ids)", new { Ids = ids.Distinct().ToArray(), T = tarifaId });
        return filas.ToDictionary(f => f.Id, f => (f.Nombre, f.Precio));
    }

    /// <summary>Datos de cafetería de la venta: tarifa, barra / para llevar / mesa y nº de autorización del datáfono.</summary>
    public async Task MarcarVentaAsync(int ventaId, string? tarifa, string consumo, string? referencia,
                                       string? mesa = null, decimal? entregado = null, decimal propina = 0)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE ventas SET tarifa = @Tarifa, consumo = @Consumo, referencia_pago = @Referencia,
                              mesa = @Mesa, entregado = @Entregado, propina = @Propina
            WHERE id = @Id",
            new { Id = ventaId, Tarifa = tarifa, Consumo = consumo, Referencia = referencia,
                  Mesa = mesa is { Length: > 60 } ? mesa[..60] : mesa, Entregado = entregado, Propina = propina });
    }

    /// <summary>Cliente genérico de las ventas de mostrador (se crea la primera vez).</summary>
    public async Task<int> ClienteMostradorAsync()
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        // Evita que dos cobros simultáneos creen dos clientes genéricos
        await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext('cliente_mostrador'))", transaction: tx);

        var guardado = await conn.ExecuteScalarAsync<string?>(
            "SELECT valor FROM configuracion WHERE clave = 'cliente_mostrador_id'", transaction: tx);
        if (int.TryParse(guardado, out var id) &&
            await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM clientes WHERE id = @Id)", new { Id = id }, tx))
        {
            tx.Commit();
            return id;
        }

        id = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO clientes (nombre, observaciones)
            VALUES ('Cliente de mostrador', 'Ventas del TPV sin datos del cliente')
            RETURNING id", transaction: tx);
        await conn.ExecuteAsync(@"
            INSERT INTO configuracion (clave, valor, descripcion)
            VALUES ('cliente_mostrador_id', @Valor, 'Cliente genérico de las ventas de mostrador')
            ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor", new { Valor = id.ToString() }, tx);
        tx.Commit();
        return id;
    }

    // ── Ventas del día ────────────────────────────────────────────

    public async Task<List<CafeVentaResumenDto>> GetVentasAsync(DateTime dia, string? usuario, int limite)
    {
        using var conn = _db.CreateConnection();
        var filas = await conn.QueryAsync<CafeVentaResumenDto>(@"
            SELECT v.id, v.numero_venta, v.fecha, v.total, v.metodo_pago, v.usuario, v.estado, v.consumo, v.referencia_pago,
                   COALESCE((SELECT string_agg(d.cantidad || '× ' || d.descripcion, ', ' ORDER BY d.id)
                             FROM venta_detalles d WHERE d.venta_id = v.id), '') AS lineas
            FROM ventas v
            WHERE DATE(v.fecha) = @Dia AND (@Usuario::text IS NULL OR v.usuario = @Usuario)
            ORDER BY v.fecha DESC, v.id DESC
            LIMIT @Limite", new { Dia = dia.Date, Usuario = usuario, Limite = limite });
        return filas.ToList();
    }

    public async Task<string?> GetUsuarioVentaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<string?>("SELECT usuario FROM ventas WHERE id = @Id", new { Id = id });
    }

    // ── Fichajes ──────────────────────────────────────────────────

    private const string ColsFichaje = @"
        id, usuario, nombre, entrada, salida, nota, modificado_por,
        GREATEST(0, EXTRACT(EPOCH FROM (COALESCE(salida, LOCALTIMESTAMP) - entrada)) / 60)::int AS minutos";

    public async Task<FichajeEstadoDto> GetEstadoAsync(string usuario)
    {
        using var conn = _db.CreateConnection();
        var abierto = await conn.QueryFirstOrDefaultAsync<FichajeDto>(
            $"SELECT {ColsFichaje} FROM fichajes WHERE usuario = @Usuario AND salida IS NULL", new { Usuario = usuario });
        // Lo trabajado hoy: cada fichaje cuenta solo su parte dentro del día de hoy
        var minutosHoy = await conn.ExecuteScalarAsync<int>(@"
            SELECT COALESCE(SUM(GREATEST(0, EXTRACT(EPOCH FROM
                       (LEAST(COALESCE(salida, LOCALTIMESTAMP), CURRENT_DATE + 1) - GREATEST(entrada, CURRENT_DATE::timestamp))) / 60)), 0)::int
            FROM fichajes
            WHERE usuario = @Usuario AND entrada < CURRENT_DATE + 1 AND COALESCE(salida, LOCALTIMESTAMP) > CURRENT_DATE",
            new { Usuario = usuario });
        return new FichajeEstadoDto { Dentro = abierto != null, Abierto = abierto, MinutosHoy = minutosHoy };
    }

    /// <summary>Ficha la entrada; null si ya estaba dentro.</summary>
    public async Task<FichajeDto?> EntrarAsync(string usuario, string nombre, string? nota)
    {
        using var conn = _db.CreateConnection();
        try
        {
            return await conn.QuerySingleAsync<FichajeDto>($@"
                INSERT INTO fichajes (usuario, nombre, entrada, nota)
                VALUES (@Usuario, @Nombre, date_trunc('minute', LOCALTIMESTAMP), @Nota)
                RETURNING {ColsFichaje}", new { Usuario = usuario, Nombre = nombre, Nota = nota });
        }
        catch (Npgsql.PostgresException e) when (e.SqlState == "23505")
        {
            return null;   // ya tenía un fichaje abierto
        }
    }

    /// <summary>Ficha la salida; null si no estaba dentro.</summary>
    public async Task<FichajeDto?> SalirAsync(string usuario)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<FichajeDto>($@"
            UPDATE fichajes SET salida = GREATEST(entrada, date_trunc('minute', LOCALTIMESTAMP))
            WHERE usuario = @Usuario AND salida IS NULL
            RETURNING {ColsFichaje}", new { Usuario = usuario });
    }

    public async Task<List<FichajeDto>> GetFichajesAsync(DateTime desde, DateTime hasta, string? usuario)
    {
        using var conn = _db.CreateConnection();
        var filas = await conn.QueryAsync<FichajeDto>($@"
            SELECT {ColsFichaje} FROM fichajes
            WHERE entrada >= @Desde AND entrada < @Hasta AND (@Usuario::text IS NULL OR usuario = @Usuario)
            ORDER BY entrada DESC", new { Desde = desde.Date, Hasta = hasta.Date.AddDays(1), Usuario = usuario });
        return filas.ToList();
    }

    /// <summary>Corrección del encargado. Devuelve false si no existe o si dejaría dos fichajes abiertos.</summary>
    public async Task<bool?> EditarFichajeAsync(int id, FichajeEditDto dto, string modificadoPor)
    {
        using var conn = _db.CreateConnection();
        try
        {
            var n = await conn.ExecuteAsync(@"
                UPDATE fichajes SET entrada = @Entrada, salida = @Salida, nota = @Nota,
                       modificado_por = @Por, fecha_modificacion = LOCALTIMESTAMP
                WHERE id = @Id",
                new { Id = id, dto.Entrada, dto.Salida, dto.Nota, Por = modificadoPor });
            return n > 0;
        }
        catch (Npgsql.PostgresException e) when (e.SqlState == "23505")
        {
            return null;
        }
    }

    // ── Informe ───────────────────────────────────────────────────

    public async Task<CafeInformeDto> GetInformeAsync(DateTime desde, DateTime hasta)
    {
        using var conn = _db.CreateConnection();
        var p = new { Desde = desde.Date, Hasta = hasta.Date.AddDays(1) };
        const string rango = "v.fecha >= @Desde AND v.fecha < @Hasta";

        var r = await conn.QuerySingleAsync<CafeInformeDto>($@"
            SELECT COUNT(*) FILTER (WHERE estado <> 'anulada')::int                 AS num_ventas,
                   COALESCE(SUM(total)          FILTER (WHERE estado <> 'anulada'), 0) AS total,
                   COALESCE(SUM(base_imponible) FILTER (WHERE estado <> 'anulada'), 0) AS base,
                   COALESCE(SUM(importe_iva)    FILTER (WHERE estado <> 'anulada'), 0) AS iva,
                   COUNT(*) FILTER (WHERE estado = 'anulada')::int                   AS anuladas
            FROM ventas v WHERE {rango}", p);
        r.Desde = desde.Date;
        r.Hasta = hasta.Date;
        r.TicketMedio = r.NumVentas == 0 ? 0 : Math.Round(r.Total / r.NumVentas, 2);

        async Task<List<CafeInformeFilaDto>> Filas(string sql) =>
            (await conn.QueryAsync<CafeInformeFilaDto>(sql, p)).ToList();

        r.PorMetodo = await Filas($@"
            SELECT COALESCE(metodo_pago, 'efectivo') AS clave, COUNT(*)::int AS num, COUNT(*)::numeric AS cantidad, SUM(total) AS total
            FROM ventas v WHERE {rango} AND estado <> 'anulada'
            GROUP BY 1 ORDER BY total DESC");
        r.PorProducto = await Filas($@"
            SELECT d.descripcion AS clave, COUNT(DISTINCT v.id)::int AS num, SUM(d.cantidad)::numeric AS cantidad,
                   SUM(COALESCE(d.importe_con_iva, d.subtotal * (1 + v.porcentaje_iva / 100))) AS total
            FROM venta_detalles d JOIN ventas v ON v.id = d.venta_id
            WHERE {rango} AND v.estado <> 'anulada'
            GROUP BY d.descripcion ORDER BY cantidad DESC, total DESC");
        r.PorEmpleado = await Filas($@"
            SELECT COALESCE(v.usuario, '—') AS clave, COUNT(*)::int AS num, COUNT(*)::numeric AS cantidad, SUM(total) AS total
            FROM ventas v WHERE {rango} AND estado <> 'anulada'
            GROUP BY 1 ORDER BY total DESC");
        r.PorHora = await Filas($@"
            SELECT LPAD(EXTRACT(HOUR FROM v.fecha)::int::text, 2, '0') AS clave, COUNT(*)::int AS num,
                   COUNT(*)::numeric AS cantidad, SUM(total) AS total
            FROM ventas v WHERE {rango} AND estado <> 'anulada'
            GROUP BY 1 ORDER BY 1");
        r.PorTarifa = await Filas($@"
            SELECT COALESCE(v.tarifa, '') AS clave, COUNT(*)::int AS num, COUNT(*)::numeric AS cantidad, SUM(total) AS total
            FROM ventas v WHERE {rango} AND estado <> 'anulada'
            GROUP BY 1 ORDER BY total DESC");
        r.PorConsumo = await Filas($@"
            SELECT COALESCE(v.consumo, 'barra') AS clave, COUNT(*)::int AS num, COUNT(*)::numeric AS cantidad, SUM(total) AS total
            FROM ventas v WHERE {rango} AND estado <> 'anulada'
            GROUP BY 1 ORDER BY total DESC");
        r.PorDia = await Filas($@"
            SELECT TO_CHAR(DATE(v.fecha), 'YYYY-MM-DD') AS clave, COUNT(*)::int AS num,
                   COUNT(*)::numeric AS cantidad, SUM(total) AS total
            FROM ventas v WHERE {rango} AND estado <> 'anulada'
            GROUP BY 1 ORDER BY 1");
        return r;
    }
}
