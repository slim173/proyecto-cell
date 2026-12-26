using System.Data;
using CellApi.Data;
using CellApi.DTOs;
using Dapper;

namespace CellApi.Repositories;

/// <summary>Opciones de los productos, mesas y cuentas, cocina, fidelidad, ingredientes y propinas de la cafetería.</summary>
public class CafeExtrasRepository
{
    private readonly DbConnectionFactory _db;
    public CafeExtrasRepository(DbConnectionFactory db) => _db = db;

    // ══════════ Opciones ══════════

    public async Task<List<CafeOpcionGrupoDto>> GetGruposAsync(bool soloActivas = false)
    {
        using var conn = _db.CreateConnection();
        var grupos = (await conn.QueryAsync<CafeOpcionGrupoDto>(
            "SELECT id, nombre, obligatorio, multiple, orden FROM cafe_opcion_grupos ORDER BY orden, id")).ToList();
        if (grupos.Count == 0) return grupos;
        var porId = grupos.ToDictionary(g => g.Id);
        foreach (var o in await conn.QueryAsync<CafeOpcionDto>($@"
                SELECT id, grupo_id, nombre, precio, orden, activo FROM cafe_opciones
                {(soloActivas ? "WHERE activo" : "")} ORDER BY orden, id"))
            if (porId.TryGetValue(o.GrupoId, out var g)) g.Opciones.Add(o);
        foreach (var pg in await conn.QueryAsync<ProductoGrupo>("SELECT producto_id, grupo_id FROM cafe_producto_grupos"))
            if (porId.TryGetValue(pg.GrupoId, out var g)) g.Productos.Add(pg.ProductoId);
        return grupos;
    }

    public async Task<int> GuardarGrupoAsync(CafeOpcionGrupoDto g)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        int id;
        if (g.Id == 0)
            id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO cafe_opcion_grupos (nombre, obligatorio, multiple, orden)
                VALUES (@Nombre, @Obligatorio, @Multiple, COALESCE((SELECT MAX(orden) FROM cafe_opcion_grupos), 0) + 1)
                RETURNING id", g, tx);
        else
        {
            if (await conn.ExecuteAsync(
                    "UPDATE cafe_opcion_grupos SET nombre = @Nombre, obligatorio = @Obligatorio, multiple = @Multiple WHERE id = @Id",
                    g, tx) == 0) return 0;
            id = g.Id;
        }

        // Opciones: se actualizan las que vienen con id, se crean las nuevas y las que faltan se desactivan
        // (no se borran porque las cuentas abiertas pueden tenerlas apuntadas)
        var orden = 0;
        var vivas = new List<int>();
        foreach (var o in g.Opciones)
        {
            var p = new { Id = o.Id, Grupo = id, o.Nombre, o.Precio, Orden = ++orden, o.Activo };
            if (o.Id != 0 && await conn.ExecuteAsync(@"
                    UPDATE cafe_opciones SET nombre = @Nombre, precio = @Precio, orden = @Orden, activo = @Activo
                    WHERE id = @Id AND grupo_id = @Grupo", p, tx) > 0)
                vivas.Add(o.Id);
            else
                vivas.Add(await conn.ExecuteScalarAsync<int>(@"
                    INSERT INTO cafe_opciones (grupo_id, nombre, precio, orden, activo)
                    VALUES (@Grupo, @Nombre, @Precio, @Orden, @Activo) RETURNING id", p, tx));
        }
        await conn.ExecuteAsync("UPDATE cafe_opciones SET activo = false WHERE grupo_id = @Grupo AND NOT (id = ANY(@Vivas))",
            new { Grupo = id, Vivas = vivas.ToArray() }, tx);

        await conn.ExecuteAsync("DELETE FROM cafe_producto_grupos WHERE grupo_id = @Grupo", new { Grupo = id }, tx);
        await conn.ExecuteAsync(@"
            INSERT INTO cafe_producto_grupos (producto_id, grupo_id)
            SELECT p.id, @Grupo FROM productos p WHERE p.id = ANY(@Ids)",
            new { Grupo = id, Ids = g.Productos.Distinct().ToArray() }, tx);
        tx.Commit();
        return id;
    }

    public async Task<bool> BorrarGrupoAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteAsync("DELETE FROM cafe_opcion_grupos WHERE id = @Id", new { Id = id }) > 0;
    }

    /// <summary>Grupos que pregunta un producto (se guarda desde la ficha del producto).</summary>
    public async Task GuardarGruposProductoAsync(int productoId, IEnumerable<int> grupos)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("DELETE FROM cafe_producto_grupos WHERE producto_id = @Id", new { Id = productoId }, tx);
        await conn.ExecuteAsync(@"
            INSERT INTO cafe_producto_grupos (producto_id, grupo_id)
            SELECT @Id, g.id FROM cafe_opcion_grupos g WHERE g.id = ANY(@Grupos)",
            new { Id = productoId, Grupos = grupos.Distinct().ToArray() }, tx);
        tx.Commit();
    }

    /// <summary>Completa los productos de la carta: opciones, cocina, sellos y coste de la receta.</summary>
    public async Task CompletarProductosAsync(IEnumerable<CafeProductoDto> productos)
    {
        var porId = productos.ToDictionary(p => p.Id);
        if (porId.Count == 0) return;
        using var conn = _db.CreateConnection();
        var ids = porId.Keys.ToArray();
        foreach (var f in await conn.QueryAsync<FlagsProducto>(
                     "SELECT id, a_cocina, sella FROM productos WHERE id = ANY(@Ids)", new { Ids = ids }))
        {
            porId[f.Id].ACocina = f.ACocina;
            porId[f.Id].Sella   = f.Sella;
        }
        foreach (var pg in await conn.QueryAsync<ProductoGrupo>(
                     "SELECT producto_id, grupo_id FROM cafe_producto_grupos WHERE producto_id = ANY(@Ids)", new { Ids = ids }))
            porId[pg.ProductoId].Grupos.Add(pg.GrupoId);
        foreach (var c in await conn.QueryAsync<CosteProducto>(@"
                SELECT r.producto_id, SUM(r.cantidad * i.coste) AS coste
                FROM cafe_recetas r JOIN cafe_ingredientes i ON i.id = r.ingrediente_id
                WHERE r.producto_id = ANY(@Ids) GROUP BY r.producto_id", new { Ids = ids }))
            porId[c.ProductoId].Coste = Math.Round(c.Coste, 4);
    }

    public async Task GuardarFlagsProductoAsync(int id, bool aCocina, bool sella)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE productos SET a_cocina = @ACocina, sella = @Sella WHERE id = @Id",
            new { Id = id, ACocina = aCocina, Sella = sella });
    }

    // ══════════ Datos para cobrar ══════════

    /// <summary>Productos a la venta con su precio (de la tarifa si la hay) y sus grupos de opciones.</summary>
    public async Task<Dictionary<int, ProductoVenta>> GetProductosVentaAsync(IEnumerable<int> ids, int? tarifaId)
    {
        using var conn = _db.CreateConnection();
        var lista = (await conn.QueryAsync<ProductoVenta>(@"
            SELECT p.id, p.nombre, COALESCE(tp.precio, p.precio_venta) AS precio, p.a_cocina, p.sella,
                   COALESCE((SELECT array_agg(pg.grupo_id) FROM cafe_producto_grupos pg WHERE pg.producto_id = p.id), '{}') AS grupos
            FROM productos p
            LEFT JOIN tarifa_precios tp ON tp.producto_id = p.id AND tp.tarifa_id = @T
            WHERE p.activo AND p.id = ANY(@Ids)", new { Ids = ids.Distinct().ToArray(), T = tarifaId })).ToList();
        return lista.ToDictionary(p => p.Id);
    }

    public async Task<Dictionary<int, OpcionVenta>> GetOpcionesVentaAsync(IEnumerable<int> ids)
    {
        var arr = ids.Distinct().ToArray();
        if (arr.Length == 0) return new();
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<OpcionVenta>(@"
            SELECT o.id, o.grupo_id, o.nombre, o.precio, o.orden, g.orden AS orden_grupo
            FROM cafe_opciones o JOIN cafe_opcion_grupos g ON g.id = o.grupo_id
            WHERE o.activo AND o.id = ANY(@Ids)", new { Ids = arr })).ToDictionary(o => o.Id);
    }

    public async Task<Dictionary<int, GrupoVenta>> GetGruposVentaAsync(IEnumerable<int> ids)
    {
        var arr = ids.Distinct().ToArray();
        if (arr.Length == 0) return new();
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<GrupoVenta>(
            "SELECT id, nombre, obligatorio, multiple FROM cafe_opcion_grupos WHERE id = ANY(@Ids)", new { Ids = arr }))
            .ToDictionary(g => g.Id);
    }

    /// <summary>Lo que se apunta tras crear la venta: propina, sellos, stock y comanda, todo junto.</summary>
    public async Task<int?> RegistrarExtrasVentaAsync(ExtrasVenta e)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        if (e.Propina > 0)
            await conn.ExecuteAsync(@"
                INSERT INTO cafe_propinas (venta_id, importe, metodo, usuario) VALUES (@Venta, @Importe, @Metodo, @Usuario)",
                new { Venta = e.VentaId, Importe = e.Propina, e.Metodo, e.Usuario }, tx);

        int? sellos = null;
        if (e.ClienteId is int cli)
        {
            sellos = await conn.ExecuteScalarAsync<int?>(@"
                UPDATE cafe_clientes SET sellos = GREATEST(0, sellos + @Delta), regalos = regalos + @Regalos
                WHERE id = @Id RETURNING sellos", new { Id = cli, Delta = e.SellosDelta, e.Regalos }, tx);
            if (sellos != null && (e.SellosDelta != 0 || e.Regalos != 0))
                await conn.ExecuteAsync(@"
                    INSERT INTO cafe_fidelidad_mov (cliente_id, venta_id, sellos, regalos) VALUES (@Id, @Venta, @Delta, @Regalos)",
                    new { Id = cli, Venta = e.VentaId, Delta = e.SellosDelta, e.Regalos }, tx);
        }

        // Ingredientes gastados según la receta de cada producto
        foreach (var (productoId, cantidad) in e.Consumos.GroupBy(c => c.ProductoId).Select(g => (g.Key, g.Sum(c => c.Cantidad))))
        {
            var receta = await conn.QueryAsync<RecetaFila>(
                "SELECT ingrediente_id, cantidad FROM cafe_recetas WHERE producto_id = @Id", new { Id = productoId }, tx);
            foreach (var r in receta)
                await MoverStockAsync(conn, tx, r.IngredienteId, -r.Cantidad * cantidad, "venta", e.VentaId, e.Usuario, null);
        }

        if (e.Comanda.Count > 0)
            await CrearComandaAsync(conn, tx, e.Origen, null, e.VentaId, e.Usuario, e.Comanda);
        tx.Commit();
        return sellos;
    }

    /// <summary>Al anular una venta: devuelve el stock, quita la propina, deshace los sellos y retira su comanda.</summary>
    public async Task RevertirVentaAsync(int ventaId, string usuario)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("UPDATE cafe_propinas SET anulada = true WHERE venta_id = @Id", new { Id = ventaId }, tx);

        foreach (var m in await conn.QueryAsync<RecetaFila>(@"
                SELECT ingrediente_id, SUM(cantidad) AS cantidad FROM cafe_stock_mov
                WHERE venta_id = @Id AND motivo = 'venta' GROUP BY ingrediente_id", new { Id = ventaId }, tx))
            await MoverStockAsync(conn, tx, m.IngredienteId, -m.Cantidad, "anulacion", ventaId, usuario, null);

        foreach (var f in await conn.QueryAsync<FidelidadMov>(
                     "SELECT cliente_id AS cliente, sellos, regalos FROM cafe_fidelidad_mov WHERE venta_id = @Id", new { Id = ventaId }, tx))
        {
            await conn.ExecuteAsync(@"
                UPDATE cafe_clientes SET sellos = GREATEST(0, sellos - @Sellos), regalos = GREATEST(0, regalos - @Regalos)
                WHERE id = @Cliente", f, tx);
            await conn.ExecuteAsync(@"
                INSERT INTO cafe_fidelidad_mov (cliente_id, venta_id, sellos, regalos) VALUES (@Cliente, NULL, -@Sellos, -@Regalos)", f, tx);
        }
        await conn.ExecuteAsync("UPDATE cafe_fidelidad_mov SET venta_id = NULL WHERE venta_id = @Id", new { Id = ventaId }, tx);
        await conn.ExecuteAsync(
            "UPDATE cafe_comandas SET estado = 'anulada' WHERE venta_id = @Id AND estado = 'pendiente'", new { Id = ventaId }, tx);
        tx.Commit();
    }

    // ══════════ Mesas ══════════

    public async Task<List<CafeMesaDto>> GetMesasAsync(bool soloActivas)
    {
        using var conn = _db.CreateConnection();
        var mesas = (await conn.QueryAsync<CafeMesaDto>($@"
            SELECT m.id, m.nombre, m.zona, m.orden, m.activo, c.id AS cuenta_id, c.usuario,
                   COALESCE(EXTRACT(EPOCH FROM (LOCALTIMESTAMP - c.apertura)) / 60, 0)::int AS minutos,
                   COALESCE((SELECT SUM(l.cantidad) FROM cafe_cuenta_lineas l WHERE l.cuenta_id = c.id), 0)::int AS unidades,
                   COALESCE((SELECT SUM(l.cantidad * (COALESCE(tp.precio, p.precio_venta)
                       + COALESCE((SELECT SUM(o.precio) FROM cafe_opciones o WHERE o.id = ANY(l.opciones)), 0)))
                     FROM cafe_cuenta_lineas l JOIN productos p ON p.id = l.producto_id
                     LEFT JOIN tarifa_precios tp ON tp.producto_id = p.id AND tp.tarifa_id = c.tarifa_id
                     WHERE l.cuenta_id = c.id), 0) AS total
            FROM cafe_mesas m
            LEFT JOIN cafe_cuentas c ON c.mesa_id = m.id AND c.estado = 'abierta'
            {(soloActivas ? "WHERE m.activo" : "")}
            ORDER BY m.orden, m.id")).ToList();
        return mesas;
    }

    public async Task<int> GuardarMesaAsync(CafeMesaDto m)
    {
        using var conn = _db.CreateConnection();
        if (m.Id == 0)
            return await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO cafe_mesas (nombre, zona, orden, activo)
                VALUES (@Nombre, @Zona, COALESCE((SELECT MAX(orden) FROM cafe_mesas), 0) + 1, @Activo) RETURNING id", m);
        return await conn.ExecuteAsync(
            "UPDATE cafe_mesas SET nombre = @Nombre, zona = @Zona, activo = @Activo WHERE id = @Id", m) == 0 ? 0 : m.Id;
    }

    /// <summary>Borra la mesa si no tiene una cuenta abierta (null: no existe; false: ocupada).</summary>
    public async Task<bool?> BorrarMesaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        if (!await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM cafe_mesas WHERE id = @Id)", new { Id = id }))
            return null;
        if (await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM cafe_cuentas WHERE mesa_id = @Id AND estado = 'abierta')", new { Id = id }))
            return false;
        await conn.ExecuteAsync("DELETE FROM cafe_mesas WHERE id = @Id", new { Id = id });
        return true;
    }

    public async Task<int> CrearMesasAsync(int cuantas, string prefijo, string? zona)
    {
        using var conn = _db.CreateConnection();
        var desde = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM cafe_mesas WHERE zona IS NOT DISTINCT FROM @Zona", new { Zona = zona });
        for (var i = 1; i <= cuantas; i++)
            await conn.ExecuteAsync(@"
                INSERT INTO cafe_mesas (nombre, zona, orden)
                VALUES (@Nombre, @Zona, COALESCE((SELECT MAX(orden) FROM cafe_mesas), 0) + 1)",
                new { Nombre = $"{prefijo} {desde + i}", Zona = zona });
        return cuantas;
    }

    // ══════════ Cuentas ══════════

    public async Task<List<CafeCuentaDto>> GetCuentasAbiertasAsync()
    {
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<CafeCuentaDto>(@"
            SELECT c.id, c.mesa_id, c.nombre, c.tarifa_id, c.usuario,
                   (EXTRACT(EPOCH FROM (LOCALTIMESTAMP - c.apertura)) / 60)::int AS minutos,
                   COALESCE((SELECT SUM(l.cantidad * (COALESCE(tp.precio, p.precio_venta)
                       + COALESCE((SELECT SUM(o.precio) FROM cafe_opciones o WHERE o.id = ANY(l.opciones)), 0)))
                     FROM cafe_cuenta_lineas l JOIN productos p ON p.id = l.producto_id
                     LEFT JOIN tarifa_precios tp ON tp.producto_id = p.id AND tp.tarifa_id = c.tarifa_id
                     WHERE l.cuenta_id = c.id), 0) AS total
            FROM cafe_cuentas c WHERE c.estado = 'abierta' ORDER BY c.apertura")).ToList();
    }

    public async Task<CafeCuentaDto?> GetCuentaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        var c = await conn.QueryFirstOrDefaultAsync<CafeCuentaDto>(@"
            SELECT c.id, c.mesa_id, c.nombre, c.tarifa_id, c.usuario,
                   (EXTRACT(EPOCH FROM (LOCALTIMESTAMP - c.apertura)) / 60)::int AS minutos
            FROM cafe_cuentas c WHERE c.id = @Id AND c.estado = 'abierta'", new { Id = id });
        if (c == null) return null;
        foreach (var l in await conn.QueryAsync<LineaCuentaFila>(@"
                SELECT l.id, l.producto_id, l.cantidad, l.opciones, l.nota, l.enviada
                FROM cafe_cuenta_lineas l WHERE l.cuenta_id = @Id ORDER BY l.id", new { Id = id }))
            c.Lineas.Add(new CafeCuentaLineaDto
            {
                Id = l.Id, ProductoId = l.ProductoId, Cantidad = l.Cantidad, Opciones = l.Opciones.ToList(),
                Nota = l.Nota, Enviada = l.Enviada,
            });
        return c;
    }

    /// <summary>Abre una cuenta; si la mesa ya tiene una abierta devuelve esa.</summary>
    public async Task<int> AbrirCuentaAsync(int? mesaId, string nombre, int? tarifaId, string usuario)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        if (mesaId is int m)
        {
            await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext('cafe_mesa_' || @M))", new { M = m }, tx);
            var abierta = await conn.ExecuteScalarAsync<int?>(
                "SELECT id FROM cafe_cuentas WHERE mesa_id = @M AND estado = 'abierta'", new { M = m }, tx);
            if (abierta is int ya) { tx.Commit(); return ya; }
        }
        var id = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO cafe_cuentas (mesa_id, nombre, tarifa_id, usuario) VALUES (@Mesa, @Nombre, @Tarifa, @Usuario) RETURNING id",
            new { Mesa = mesaId, Nombre = nombre, Tarifa = tarifaId, Usuario = usuario }, tx);
        tx.Commit();
        return id;
    }

    public async Task<string?> NombreMesaAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<string?>("SELECT nombre FROM cafe_mesas WHERE id = @Id AND activo", new { Id = id });
    }

    /// <summary>Cambia nombre, mesa o tarifa. False si la cuenta no está abierta; null si la mesa nueva está ocupada.</summary>
    public async Task<bool?> CambiarCuentaAsync(int id, string nombre, int? mesaId, int? tarifaId)
    {
        using var conn = _db.CreateConnection();
        try
        {
            return await conn.ExecuteAsync(@"
                UPDATE cafe_cuentas SET nombre = @Nombre, mesa_id = @Mesa, tarifa_id = @Tarifa
                WHERE id = @Id AND estado = 'abierta'", new { Id = id, Nombre = nombre, Mesa = mesaId, Tarifa = tarifaId }) > 0;
        }
        catch (Npgsql.PostgresException e) when (e.SqlState == "23505") { return null; }
    }

    /// <summary>Añade a la cuenta; si ya hay una línea igual sin enviar a cocina, suma la cantidad.</summary>
    public async Task<bool> AnadirLineaAsync(int cuentaId, int productoId, int cantidad, int[] opciones, string? nota, string usuario)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        if (await conn.ExecuteScalarAsync<int?>(
                "SELECT id FROM cafe_cuentas WHERE id = @Id AND estado = 'abierta' FOR UPDATE", new { Id = cuentaId }, tx) == null)
            return false;
        var p = new { Cuenta = cuentaId, Producto = productoId, Cantidad = cantidad, Opciones = opciones.OrderBy(o => o).ToArray(), Nota = nota, Usuario = usuario };
        var n = await conn.ExecuteAsync(@"
            UPDATE cafe_cuenta_lineas SET cantidad = LEAST(999, cantidad + @Cantidad)
            WHERE id = (SELECT id FROM cafe_cuenta_lineas
                        WHERE cuenta_id = @Cuenta AND producto_id = @Producto AND opciones = @Opciones
                          AND nota IS NOT DISTINCT FROM @Nota AND NOT enviada
                        ORDER BY id LIMIT 1)", p, tx);
        if (n == 0)
            await conn.ExecuteAsync(@"
                INSERT INTO cafe_cuenta_lineas (cuenta_id, producto_id, cantidad, opciones, nota, usuario)
                VALUES (@Cuenta, @Producto, @Cantidad, @Opciones, @Nota, @Usuario)", p, tx);
        tx.Commit();
        return true;
    }

    /// <summary>Cambia la cantidad de una línea (0 la quita). False si no existe.</summary>
    public async Task<bool> CantidadLineaAsync(int cuentaId, int lineaId, int cantidad)
    {
        using var conn = _db.CreateConnection();
        const string abierta = "AND cuenta_id IN (SELECT id FROM cafe_cuentas WHERE estado = 'abierta')";
        return cantidad <= 0
            ? await conn.ExecuteAsync($"DELETE FROM cafe_cuenta_lineas WHERE id = @L AND cuenta_id = @C {abierta}",
                new { L = lineaId, C = cuentaId }) > 0
            : await conn.ExecuteAsync($"UPDATE cafe_cuenta_lineas SET cantidad = @N WHERE id = @L AND cuenta_id = @C {abierta}",
                new { L = lineaId, C = cuentaId, N = Math.Min(cantidad, 999) }) > 0;
    }

    /// <summary>Manda a cocina lo que aún no se ha enviado. Devuelve cuántas líneas salieron en la comanda.</summary>
    public async Task<int> EnviarCocinaAsync(int cuentaId, string usuario, Func<IEnumerable<(int ProductoId, int[] Opciones)>, Task<Dictionary<(int, string), string>>> describir)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        var cuenta = await conn.QueryFirstOrDefaultAsync<string>(
            "SELECT nombre FROM cafe_cuentas WHERE id = @Id AND estado = 'abierta' FOR UPDATE", new { Id = cuentaId }, tx);
        if (cuenta == null) return -1;
        var pendientes = (await conn.QueryAsync<LineaCuentaFila>(@"
            UPDATE cafe_cuenta_lineas l SET enviada = true
            FROM productos p
            WHERE l.cuenta_id = @Id AND NOT l.enviada AND p.id = l.producto_id
            RETURNING l.id, l.producto_id, l.cantidad, l.opciones, l.nota, p.a_cocina", new { Id = cuentaId }, tx))
            .Where(l => l.ACocina).ToList();
        if (pendientes.Count > 0)
        {
            var nombres = await describir(pendientes.Select(l => (l.ProductoId, l.Opciones)));
            await CrearComandaAsync(conn, tx, cuenta, cuentaId, null, usuario, pendientes
                .Select(l => new CafeComandaLineaDto
                {
                    Descripcion = nombres.GetValueOrDefault((l.ProductoId, Clave(l.Opciones)), "?"),
                    Cantidad = l.Cantidad, Nota = l.Nota,
                }).ToList());
        }
        tx.Commit();
        return pendientes.Count;
    }

    public static string Clave(IEnumerable<int> opciones) => string.Join(",", opciones.OrderBy(o => o));

    /// <summary>Saca de la cuenta las líneas que se van a cobrar (para que nadie las cobre dos veces).</summary>
    public async Task<List<LineaCuentaFila>?> RetirarLineasAsync(int cuentaId, IReadOnlyCollection<int>? lineaIds)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        if (await conn.ExecuteScalarAsync<int?>(
                "SELECT id FROM cafe_cuentas WHERE id = @Id AND estado = 'abierta' FOR UPDATE", new { Id = cuentaId }, tx) == null)
            return null;
        var filas = (await conn.QueryAsync<LineaCuentaFila>(@"
            DELETE FROM cafe_cuenta_lineas l USING productos p
            WHERE l.cuenta_id = @Id AND p.id = l.producto_id AND (@Todas OR l.id = ANY(@Ids))
            RETURNING l.id, l.producto_id, l.cantidad, l.opciones, l.nota, l.enviada, l.usuario, l.fecha, p.a_cocina",
            new { Id = cuentaId, Todas = lineaIds == null, Ids = (lineaIds ?? []).ToArray() }, tx)).ToList();
        tx.Commit();
        return filas;
    }

    /// <summary>Devuelve a la cuenta las líneas si el cobro no se pudo hacer.</summary>
    public async Task DevolverLineasAsync(int cuentaId, IEnumerable<LineaCuentaFila> lineas)
    {
        using var conn = _db.CreateConnection();
        foreach (var l in lineas)
            await conn.ExecuteAsync(@"
                INSERT INTO cafe_cuenta_lineas (cuenta_id, producto_id, cantidad, opciones, nota, enviada, usuario, fecha)
                VALUES (@Cuenta, @ProductoId, @Cantidad, @Opciones, @Nota, @Enviada, @Usuario, @Fecha)",
                new { Cuenta = cuentaId, l.ProductoId, l.Cantidad, l.Opciones, l.Nota, l.Enviada, l.Usuario, l.Fecha });
    }

    /// <summary>Cierra la cuenta si ya no le queda nada. Devuelve true si la cerró.</summary>
    public async Task<bool> CerrarSiVaciaAsync(int cuentaId, string estado = "cobrada")
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteAsync(@"
            UPDATE cafe_cuentas SET estado = @Estado, cierre = LOCALTIMESTAMP
            WHERE id = @Id AND estado = 'abierta'
              AND NOT EXISTS (SELECT 1 FROM cafe_cuenta_lineas WHERE cuenta_id = @Id)", new { Id = cuentaId, Estado = estado }) > 0;
    }

    /// <summary>Anula la cuenta con todo lo que tenga apuntado.</summary>
    public async Task<bool> AnularCuentaAsync(int cuentaId)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("DELETE FROM cafe_cuenta_lineas WHERE cuenta_id = @Id", new { Id = cuentaId }, tx);
        var n = await conn.ExecuteAsync(
            "UPDATE cafe_cuentas SET estado = 'anulada', cierre = LOCALTIMESTAMP WHERE id = @Id AND estado = 'abierta'", new { Id = cuentaId }, tx);
        tx.Commit();
        return n > 0;
    }

    // ══════════ Cocina ══════════

    private static async Task CrearComandaAsync(IDbConnection conn, IDbTransaction tx, string origen, int? cuentaId, int? ventaId,
                                                string usuario, List<CafeComandaLineaDto> lineas)
    {
        var id = await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO cafe_comandas (origen, cuenta_id, venta_id, usuario) VALUES (@Origen, @Cuenta, @Venta, @Usuario) RETURNING id",
            new { Origen = Corta(origen, 80), Cuenta = cuentaId, Venta = ventaId, Usuario = usuario }, tx);
        foreach (var l in lineas)
            await conn.ExecuteAsync(@"
                INSERT INTO cafe_comanda_lineas (comanda_id, descripcion, cantidad, nota) VALUES (@Id, @Descripcion, @Cantidad, @Nota)",
                new { Id = id, Descripcion = Corta(l.Descripcion, 300), l.Cantidad, l.Nota }, tx);
    }

    private static string Corta(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>Comandas pendientes y listas, y las entregadas en la última media hora.</summary>
    public async Task<List<CafeComandaDto>> GetComandasAsync()
    {
        using var conn = _db.CreateConnection();
        var comandas = (await conn.QueryAsync<CafeComandaDto>(@"
            SELECT id, origen, usuario, estado, (EXTRACT(EPOCH FROM (LOCALTIMESTAMP - fecha)) / 60)::int AS minutos
            FROM cafe_comandas
            WHERE estado IN ('pendiente', 'listo')
               OR (estado = 'entregado' AND listo > LOCALTIMESTAMP - INTERVAL '30 minutes')
            ORDER BY fecha, id LIMIT 200")).ToList();
        if (comandas.Count == 0) return comandas;
        var porId = comandas.ToDictionary(c => c.Id);
        foreach (var l in await conn.QueryAsync<ComandaLineaFila>(
                     "SELECT comanda_id, descripcion, cantidad, nota FROM cafe_comanda_lineas WHERE comanda_id = ANY(@Ids) ORDER BY id",
                     new { Ids = porId.Keys.ToArray() }))
            porId[l.ComandaId].Lineas.Add(new CafeComandaLineaDto { Descripcion = l.Descripcion, Cantidad = l.Cantidad, Nota = l.Nota });
        return comandas;
    }

    public async Task<bool> EstadoComandaAsync(int id, string estado)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteAsync(@"
            UPDATE cafe_comandas SET estado = @Estado,
                   listo = CASE WHEN @Estado = 'pendiente' THEN NULL ELSE COALESCE(listo, LOCALTIMESTAMP) END
            WHERE id = @Id AND estado <> 'anulada'", new { Id = id, Estado = estado }) > 0;
    }

    // ══════════ Fidelidad ══════════

    public async Task<List<CafeClienteDto>> BuscarClientesAsync(string? texto, int limite)
    {
        using var conn = _db.CreateConnection();
        var t = (texto ?? "").Trim();
        return (await conn.QueryAsync<CafeClienteDto>(@"
            SELECT id, nombre, telefono, sellos, regalos, alta FROM cafe_clientes
            WHERE @T = '' OR nombre ILIKE '%' || @T || '%' OR telefono LIKE '%' || @Tel || '%'
            ORDER BY nombre LIMIT @Limite",
            new { T = t, Tel = SoloDigitos(t) is { Length: > 0 } d ? d : "\u0001", Limite = limite })).ToList();
    }

    public static string SoloDigitos(string s) => new(s.Where(char.IsDigit).ToArray());

    public async Task<CafeClienteDto?> GetClienteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<CafeClienteDto>(
            "SELECT id, nombre, telefono, sellos, regalos, alta FROM cafe_clientes WHERE id = @Id", new { Id = id });
    }

    /// <summary>Crea o actualiza el cliente. Null si el teléfono ya es de otro cliente; 0 si no existe.</summary>
    public async Task<int?> GuardarClienteAsync(CafeClienteDto c, bool cambiarSellos)
    {
        using var conn = _db.CreateConnection();
        try
        {
            if (c.Id == 0)
                return await conn.ExecuteScalarAsync<int>(
                    "INSERT INTO cafe_clientes (nombre, telefono, sellos) VALUES (@Nombre, @Telefono, @Sellos) RETURNING id", c);
            return await conn.ExecuteAsync($@"
                UPDATE cafe_clientes SET nombre = @Nombre, telefono = @Telefono {(cambiarSellos ? ", sellos = @Sellos" : "")}
                WHERE id = @Id", c) == 0 ? 0 : c.Id;
        }
        catch (Npgsql.PostgresException e) when (e.SqlState == "23505") { return null; }
    }

    public async Task<bool> BorrarClienteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteAsync("DELETE FROM cafe_clientes WHERE id = @Id", new { Id = id }) > 0;
    }

    // ══════════ Ingredientes ══════════

    public async Task<List<CafeIngredienteDto>> GetIngredientesAsync()
    {
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<CafeIngredienteDto>(@"
            SELECT id, nombre, unidad, stock, minimo, coste, (minimo > 0 AND stock <= minimo) AS bajo
            FROM cafe_ingredientes ORDER BY nombre")).ToList();
    }

    public async Task<int> ContarBajoMinimoAsync()
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM cafe_ingredientes WHERE minimo > 0 AND stock <= minimo");
    }

    public async Task<int> GuardarIngredienteAsync(CafeIngredienteDto i, string usuario)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        int id;
        if (i.Id == 0)
        {
            id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO cafe_ingredientes (nombre, unidad, stock, minimo, coste) VALUES (@Nombre, @Unidad, 0, @Minimo, @Coste)
                RETURNING id", i, tx);
            if (i.Stock != 0) await MoverStockAsync(conn, tx, id, i.Stock, "recuento", null, usuario, "Alta");
        }
        else
        {
            if (await conn.ExecuteAsync(
                    "UPDATE cafe_ingredientes SET nombre = @Nombre, unidad = @Unidad, minimo = @Minimo, coste = @Coste WHERE id = @Id",
                    i, tx) == 0) return 0;
            id = i.Id;
        }
        tx.Commit();
        return id;
    }

    public async Task<bool> BorrarIngredienteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteAsync("DELETE FROM cafe_ingredientes WHERE id = @Id", new { Id = id }) > 0;
    }

    /// <summary>Compra, merma o recuento. False si el ingrediente no existe.</summary>
    public async Task<bool> MovimientoAsync(CafeStockMovDto m, string usuario)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        var stock = await conn.ExecuteScalarAsync<decimal?>(
            "SELECT stock FROM cafe_ingredientes WHERE id = @Id FOR UPDATE", new { Id = m.IngredienteId }, tx);
        if (stock == null) return false;
        var delta = m.Motivo switch
        {
            "compra"   => m.Cantidad,
            "merma"    => -m.Cantidad,
            _          => m.Cantidad - stock.Value,   // recuento: lo contado pasa a ser el stock
        };
        if (m.Motivo == "compra" && m.Coste is decimal coste)
            await conn.ExecuteAsync("UPDATE cafe_ingredientes SET coste = @Coste WHERE id = @Id",
                new { Id = m.IngredienteId, Coste = coste }, tx);
        if (delta != 0) await MoverStockAsync(conn, tx, m.IngredienteId, delta, m.Motivo, null, usuario, m.Nota);
        tx.Commit();
        return true;
    }

    private static async Task MoverStockAsync(IDbConnection conn, IDbTransaction tx, int ingredienteId, decimal cantidad,
                                              string motivo, int? ventaId, string? usuario, string? nota)
    {
        await conn.ExecuteAsync("UPDATE cafe_ingredientes SET stock = stock + @Cantidad WHERE id = @Id",
            new { Id = ingredienteId, Cantidad = cantidad }, tx);
        await conn.ExecuteAsync(@"
            INSERT INTO cafe_stock_mov (ingrediente_id, cantidad, motivo, venta_id, usuario, nota)
            VALUES (@Id, @Cantidad, @Motivo, @Venta, @Usuario, @Nota)",
            new { Id = ingredienteId, Cantidad = cantidad, Motivo = motivo, Venta = ventaId, Usuario = usuario, Nota = nota }, tx);
    }

    public async Task<List<CafeStockMovFilaDto>> GetMovimientosAsync(int? ingredienteId, int limite)
    {
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<CafeStockMovFilaDto>(@"
            SELECT m.fecha, i.nombre AS ingrediente, i.unidad, m.cantidad, m.motivo, m.usuario, m.nota
            FROM cafe_stock_mov m JOIN cafe_ingredientes i ON i.id = m.ingrediente_id
            WHERE @Ing::int IS NULL OR m.ingrediente_id = @Ing
            ORDER BY m.id DESC LIMIT @Limite", new { Ing = ingredienteId, Limite = limite })).ToList();
    }

    public async Task<List<CafeRecetaDto>> GetRecetaAsync(int productoId)
    {
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<CafeRecetaDto>(@"
            SELECT r.ingrediente_id, r.cantidad, i.nombre, i.unidad
            FROM cafe_recetas r JOIN cafe_ingredientes i ON i.id = r.ingrediente_id
            WHERE r.producto_id = @Id ORDER BY i.nombre", new { Id = productoId })).ToList();
    }

    public async Task GuardarRecetaAsync(int productoId, IEnumerable<CafeRecetaDto> receta)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync("DELETE FROM cafe_recetas WHERE producto_id = @Id", new { Id = productoId }, tx);
        foreach (var r in receta.Where(r => r.Cantidad > 0).GroupBy(r => r.IngredienteId))
            await conn.ExecuteAsync(@"
                INSERT INTO cafe_recetas (producto_id, ingrediente_id, cantidad)
                SELECT @Producto, i.id, @Cantidad FROM cafe_ingredientes i WHERE i.id = @Ing",
                new { Producto = productoId, Ing = r.Key, Cantidad = r.Sum(x => x.Cantidad) }, tx);
        tx.Commit();
    }

    // ══════════ Propinas e informe ══════════

    public async Task CompletarInformeAsync(CafeInformeDto inf)
    {
        using var conn = _db.CreateConnection();
        var p = new { Desde = inf.Desde.Date, Hasta = inf.Hasta.Date.AddDays(1) };
        inf.PropinasPorMetodo = (await conn.QueryAsync<CafeInformeFilaDto>(@"
            SELECT metodo AS clave, COUNT(*)::int AS num, COUNT(*)::numeric AS cantidad, SUM(importe) AS total
            FROM cafe_propinas WHERE NOT anulada AND fecha >= @Desde AND fecha < @Hasta
            GROUP BY metodo ORDER BY total DESC", p)).ToList();
        inf.Propinas = inf.PropinasPorMetodo.Sum(x => x.Total);

        // Reparto según las horas fichadas en el periodo (lo justo si cada uno trabaja distinto)
        var horas = (await conn.QueryAsync<CafeRepartoDto>(@"
            SELECT usuario, MAX(nombre) AS nombre,
                   ROUND(SUM(GREATEST(0, EXTRACT(EPOCH FROM (COALESCE(salida, LOCALTIMESTAMP) - entrada)))) / 3600, 2) AS horas
            FROM fichajes WHERE entrada >= @Desde AND entrada < @Hasta
            GROUP BY usuario HAVING SUM(EXTRACT(EPOCH FROM (COALESCE(salida, LOCALTIMESTAMP) - entrada))) > 0
            ORDER BY 3 DESC", p)).ToList();
        var totalHoras = horas.Sum(h => h.Horas);
        if (totalHoras > 0 && inf.Propinas > 0)
        {
            foreach (var h in horas) h.Importe = Math.Round(inf.Propinas * h.Horas / totalHoras, 2);
            horas[0].Importe += inf.Propinas - horas.Sum(h => h.Importe);   // los céntimos sueltos, al primero
        }
        inf.Reparto = horas;

        inf.CosteIngredientes = Math.Round(await conn.ExecuteScalarAsync<decimal>(@"
            SELECT COALESCE(SUM(-m.cantidad * i.coste), 0)
            FROM cafe_stock_mov m JOIN cafe_ingredientes i ON i.id = m.ingrediente_id
            JOIN ventas v ON v.id = m.venta_id
            WHERE m.motivo IN ('venta', 'anulacion') AND v.estado <> 'anulada' AND v.fecha >= @Desde AND v.fecha < @Hasta", p), 2);
    }

    public async Task<decimal> PropinasSesionAsync(DateTime desde)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<decimal>(
            "SELECT COALESCE(SUM(importe), 0) FROM cafe_propinas WHERE NOT anulada AND metodo = 'efectivo' AND fecha >= @Desde",
            new { Desde = desde });
    }

    // ══════════ Carta pública ══════════

    /// <summary>Nombre de la cafetería si el schema es de una cafetería activa (para la carta del QR).</summary>
    public async Task<string?> CafeteriaPublicaAsync(string schema)
    {
        using var conn = _db.CreateMasterConnection();
        return await conn.ExecuteScalarAsync<string?>(
            "SELECT nombre FROM public.empresas_tenant WHERE schema_name = @S AND tipo = 'cafeteria' AND activa", new { S = schema });
    }

    // ── Filas internas ──

    private sealed class ProductoGrupo { public int ProductoId { get; set; } public int GrupoId { get; set; } }
    private sealed class FlagsProducto { public int Id { get; set; } public bool ACocina { get; set; } public bool Sella { get; set; } }
    private sealed class CosteProducto { public int ProductoId { get; set; } public decimal Coste { get; set; } }
    private sealed class RecetaFila { public int IngredienteId { get; set; } public decimal Cantidad { get; set; } }
    private sealed class FidelidadMov { public int Cliente { get; set; } public int Sellos { get; set; } public int Regalos { get; set; } }
    private sealed class ComandaLineaFila { public int ComandaId { get; set; } public string Descripcion { get; set; } = ""; public int Cantidad { get; set; } public string? Nota { get; set; } }
}

public sealed class ProductoVenta
{
    public int     Id      { get; set; }
    public string  Nombre  { get; set; } = "";
    public decimal Precio  { get; set; }
    public bool    ACocina { get; set; }
    public bool    Sella   { get; set; }
    public int[]   Grupos  { get; set; } = [];
}

public sealed class OpcionVenta
{
    public int     Id         { get; set; }
    public int     GrupoId    { get; set; }
    public string  Nombre     { get; set; } = "";
    public decimal Precio     { get; set; }
    public int     Orden      { get; set; }
    public int     OrdenGrupo { get; set; }
}

public sealed class GrupoVenta
{
    public int    Id          { get; set; }
    public string Nombre      { get; set; } = "";
    public bool   Obligatorio { get; set; }
    public bool   Multiple    { get; set; }
}

public sealed class LineaCuentaFila
{
    public int      Id         { get; set; }
    public int      ProductoId { get; set; }
    public int      Cantidad   { get; set; }
    public int[]    Opciones   { get; set; } = [];
    public string?  Nota       { get; set; }
    public bool     Enviada    { get; set; }
    public bool     ACocina    { get; set; }
    public string?  Usuario    { get; set; }
    public DateTime Fecha      { get; set; }
}

public sealed class ExtrasVenta
{
    public int     VentaId     { get; init; }
    public string  Usuario     { get; init; } = "";
    public string  Metodo      { get; init; } = "";
    public decimal Propina     { get; init; }
    public int?    ClienteId   { get; init; }
    public int     SellosDelta { get; init; }
    public int     Regalos     { get; init; }
    public List<(int ProductoId, int Cantidad)> Consumos { get; init; } = new();
    public string  Origen      { get; init; } = "";
    public List<CafeComandaLineaDto> Comanda { get; init; } = new();
}
