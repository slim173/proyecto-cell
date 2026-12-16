using CellApi.Data;
using CellApi.DTOs;
using Dapper;

namespace CellApi.Repositories;

public interface IWebRepository
{
    Task<EstadisticasWebDto> GetEstadisticasAsync(DateTime ahora);
    Task<List<TrabajoWebDto>> GetTrabajosAsync(int maximo);
    Task<List<TecnicoWebDto>> GetEquipoAsync();
    Task<HashSet<DateTime>> GetHorasOcupadasAsync(DateTime dia);
    /// <summary>Crea la cita (y el cliente si es nuevo). Devuelve el número, o null si el hueco ya está cogido.</summary>
    Task<string?> CrearCitaAsync(CitaWebDto dto, DateTime fechaHora);
    Task<int> CrearMensajeAsync(MensajeWebDto dto);

    Task<IEnumerable<MensajeWebAdminDto>> GetMensajesAsync();
    Task<bool> MarcarLeidoAsync(int id, bool leido);
    Task<bool> DeleteMensajeAsync(int id);
    Task<AvisosWebDto> GetAvisosAsync();
}

public class WebRepository(DbConnectionFactory db) : IWebRepository
{
    public async Task<EstadisticasWebDto> GetEstadisticasAsync(DateTime ahora)
    {
        using var conn = db.CreateConnection();
        var inicioMes = new DateTime(ahora.Year, ahora.Month, 1);
        var e = await conn.QuerySingleAsync<EstadisticasWebDto>(@"
            SELECT
                COUNT(*) FILTER (WHERE estado IN ('recibido','diagnosticado','en_reparacion'))::int          AS en_curso,
                COUNT(*) FILTER (WHERE estado IN ('reparado','entregado')
                                   AND COALESCE(fecha_entrega_real, fecha_modificacion) >= @InicioMes)::int AS terminadas_mes,
                COUNT(*) FILTER (WHERE estado IN ('reparado','entregado'))::int                             AS total,
                ROUND(AVG(EXTRACT(EPOCH FROM (fecha_entrega_real - fecha_recepcion)) / 86400.0)
                      FILTER (WHERE fecha_entrega_real IS NOT NULL
                                AND fecha_entrega_real >= @Desde
                                AND fecha_entrega_real >= fecha_recepcion)::numeric, 1)                     AS dias_medios
            FROM reparaciones",
            new { InicioMes = inicioMes, Desde = ahora.AddDays(-90) });
        e.Actualizado = ahora;
        return e;
    }

    public async Task<List<TrabajoWebDto>> GetTrabajosAsync(int maximo)
    {
        using var conn = db.CreateConnection();
        // Solo el aparato y las fotos que la tienda ha marcado: nada del cliente
        var filas = await conn.QueryAsync<(int Rep, string? Marca, string? Modelo, string? Dispositivo, DateTime Fecha,
                                           string Url, string? Etiqueta)>(@"
            WITH ultimas AS (
                SELECT r.id, MAX(i.fecha) AS ultima
                FROM reparaciones r JOIN reparacion_imagenes i ON i.reparacion_id = r.id AND i.publica
                GROUP BY r.id ORDER BY ultima DESC LIMIT @Max)
            SELECT r.id, r.marca, r.modelo, r.dispositivo, u.ultima, i.ruta_imagen, i.etiqueta
            FROM ultimas u
            JOIN reparaciones r        ON r.id = u.id
            JOIN reparacion_imagenes i ON i.reparacion_id = r.id AND i.publica
            ORDER BY u.ultima DESC, CASE i.etiqueta WHEN 'antes' THEN 0 WHEN 'despues' THEN 2 ELSE 1 END, i.fecha",
            new { Max = maximo });

        return filas.GroupBy(f => f.Rep).Select(g =>
        {
            var f = g.First();
            var nombre = string.Join(' ', new[] { f.Marca, f.Modelo }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
            return new TrabajoWebDto
            {
                Dispositivo = string.IsNullOrWhiteSpace(nombre) ? (f.Dispositivo ?? "").Trim() : nombre,
                Tipo        = f.Dispositivo,
                Fecha       = f.Fecha,
                Fotos       = g.Select(x => new FotoWebDto { Url = x.Url, Etiqueta = x.Etiqueta }).ToList()
            };
        }).ToList();
    }

    public async Task<List<TecnicoWebDto>> GetEquipoAsync()
    {
        List<TecnicoWebDto> equipo;
        using (var master = db.CreateMasterConnection())
            equipo = (await master.QueryAsync<TecnicoWebDto>(@"
                SELECT nombre, especialidad FROM public.usuarios
                WHERE schema_name = @Schema AND activo AND mostrar_en_web
                ORDER BY fecha_creacion",
                new { ContextoPeticion.Schema })).ToList();
        if (equipo.Count == 0) return equipo;

        // Las reparaciones guardan el técnico como texto: se cuentan por nombre
        using var conn = db.CreateConnection();
        var cuentas = (await conn.QueryAsync<(string Nombre, int Total)>(@"
            SELECT LOWER(TRIM(tecnico_asignado)), COUNT(*)::int FROM reparaciones
            WHERE estado IN ('reparado','entregado') AND tecnico_asignado IS NOT NULL
            GROUP BY LOWER(TRIM(tecnico_asignado))"))
            .ToDictionary(c => c.Nombre, c => c.Total);
        foreach (var t in equipo)
            t.Reparaciones = cuentas.GetValueOrDefault(t.Nombre.Trim().ToLowerInvariant());
        return equipo;
    }

    public async Task<HashSet<DateTime>> GetHorasOcupadasAsync(DateTime dia)
    {
        using var conn = db.CreateConnection();
        var horas = await conn.QueryAsync<DateTime>(
            "SELECT fecha_hora FROM citas WHERE fecha_hora >= @Desde AND fecha_hora < @Hasta AND estado <> 'cancelada'",
            new { Desde = dia.Date, Hasta = dia.Date.AddDays(1) });
        return horas.ToHashSet();
    }

    public async Task<string?> CrearCitaAsync(CitaWebDto dto, DateTime fechaHora)
    {
        using var conn = db.CreateConnection();
        using var tx   = conn.BeginTransaction();
        // Una petición cada vez: dos clientes no pueden quedarse con el mismo hueco
        await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext(current_schema() || ':citas_web'))", transaction: tx);

        var ocupado = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM citas WHERE fecha_hora = @F AND estado <> 'cancelada')",
            new { F = fechaHora }, tx);
        if (ocupado) return null;

        // Cliente: el que ya tenga ese teléfono, o uno nuevo
        var digitos = new string(dto.Telefono.Where(char.IsDigit).ToArray());
        var clienteId = await conn.ExecuteScalarAsync<int?>(@"
            SELECT id FROM clientes
            WHERE activo AND telefono IS NOT NULL
              AND RIGHT(regexp_replace(telefono, '\D', '', 'g'), 9) = RIGHT(@Digitos, 9)
            ORDER BY fecha_creacion DESC LIMIT 1",
            new { Digitos = digitos }, tx);
        if (clienteId == null)
            clienteId = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO clientes (nombre, email, telefono, activo, observaciones)
                VALUES (@Nombre, @Email, @Telefono, true, 'Alta desde la página web al pedir cita')
                RETURNING id",
                new { dto.Nombre, dto.Email, dto.Telefono }, tx);
        else if (!string.IsNullOrWhiteSpace(dto.Email))
            await conn.ExecuteAsync(
                "UPDATE clientes SET email = @Email WHERE id = @Id AND (email IS NULL OR email = '')",
                new { dto.Email, Id = clienteId }, tx);

        var anio  = fechaHora.Year;
        var prefijo = $"C-{anio}";
        var ultimo = await conn.ExecuteScalarAsync<int>(@"
            SELECT COALESCE(MAX(CAST(SUBSTRING(numero_cita FROM 7) AS INTEGER)), 0) FROM citas
            WHERE numero_cita LIKE @Prefijo || '%' AND SUBSTRING(numero_cita FROM 7) ~ '^\d+$'",
            new { Prefijo = prefijo }, tx);
        var numero = $"{prefijo}{ultimo + 1:D4}";

        await conn.ExecuteAsync(@"
            INSERT INTO citas (numero_cita, cliente_id, fecha_hora, servicio, notas, estado, origen)
            VALUES (@Numero, @Cliente, @FechaHora, @Servicio, @Notas, 'pendiente', 'web')",
            new { Numero = numero, Cliente = clienteId, FechaHora = fechaHora, dto.Servicio, dto.Notas }, tx);
        tx.Commit();
        return numero;
    }

    public async Task<int> CrearMensajeAsync(MensajeWebDto dto)
    {
        using var conn = db.CreateConnection();
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO mensajes_web (nombre, telefono, email, asunto, mensaje)
            VALUES (@Nombre, @Telefono, @Email, @Asunto, @Mensaje) RETURNING id", dto);
    }

    public async Task<IEnumerable<MensajeWebAdminDto>> GetMensajesAsync()
    {
        using var conn = db.CreateConnection();
        return await conn.QueryAsync<MensajeWebAdminDto>(
            "SELECT * FROM mensajes_web ORDER BY leido, fecha DESC LIMIT 500");
    }

    public async Task<bool> MarcarLeidoAsync(int id, bool leido)
    {
        using var conn = db.CreateConnection();
        return await conn.ExecuteAsync("UPDATE mensajes_web SET leido = @Leido WHERE id = @Id", new { Id = id, Leido = leido }) > 0;
    }

    public async Task<bool> DeleteMensajeAsync(int id)
    {
        using var conn = db.CreateConnection();
        return await conn.ExecuteAsync("DELETE FROM mensajes_web WHERE id = @Id", new { Id = id }) > 0;
    }

    public async Task<AvisosWebDto> GetAvisosAsync()
    {
        using var conn = db.CreateConnection();
        return await conn.QuerySingleAsync<AvisosWebDto>(@"
            SELECT (SELECT COUNT(*) FROM mensajes_web WHERE NOT leido)::int                                   AS mensajes,
                   (SELECT COUNT(*) FROM citas WHERE origen = 'web' AND estado = 'pendiente'
                                                 AND fecha_hora >= CURRENT_DATE)::int                         AS citas");
    }
}
