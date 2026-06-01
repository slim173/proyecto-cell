using CellApi.Data;
using CellApi.Models;
using Dapper;

namespace CellApi.Repositories;

public interface ICitaRepository
{
    Task<IEnumerable<Cita>> GetAllAsync(int? clienteId = null);
    Task<IEnumerable<Cita>> GetByMesAsync(int anio, int mes);
    Task<Cita?> GetByIdAsync(int id);
    Task<int>   CreateAsync(Cita cita);
    Task UpdateEstadoAsync(int id, string estado);
    Task DeleteAsync(int id);
    Task<int> CountAnioAsync(int anio);
}

public class CitaRepository : ICitaRepository
{
    private readonly DbConnectionFactory _db;
    public CitaRepository(DbConnectionFactory db) => _db = db;

    private const string SelectJoin = @"
        SELECT c.*, cl.nombre AS cliente_nombre, cl.apellidos AS cliente_apellidos,
               cl.telefono AS cliente_telefono
        FROM citas c
        JOIN clientes cl ON cl.id = c.cliente_id";

    public async Task<IEnumerable<Cita>> GetAllAsync(int? clienteId = null)
    {
        using var conn = _db.CreateConnection();
        var where = clienteId.HasValue ? "WHERE c.cliente_id = @ClienteId" : "";
        return await conn.QueryAsync<Cita>(
            SelectJoin + " " + where + " ORDER BY c.fecha_hora DESC",
            new { ClienteId = clienteId });
    }

    public async Task<IEnumerable<Cita>> GetByMesAsync(int anio, int mes)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryAsync<Cita>(
            SelectJoin + @"
            WHERE EXTRACT(YEAR  FROM c.fecha_hora) = @Anio
              AND EXTRACT(MONTH FROM c.fecha_hora) = @Mes
            ORDER BY c.fecha_hora ASC",
            new { Anio = anio, Mes = mes });
    }

    public async Task<Cita?> GetByIdAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<Cita>(
            SelectJoin + " WHERE c.id = @Id", new { Id = id });
    }

    public async Task<int> CreateAsync(Cita c)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<int>(@"
            INSERT INTO citas
                (numero_cita, cliente_id, fecha_hora, servicio, notas, notas_internas, estado, fecha_creacion)
            VALUES
                (@NumeroCita, @ClienteId, @FechaHora, @Servicio, @Notas, @NotasInternas, @Estado, @FechaCreacion)
            RETURNING id", c);
    }

    public async Task UpdateEstadoAsync(int id, string estado)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE citas SET estado = @Estado WHERE id = @Id",
            new { Id = id, Estado = estado });
    }

    public async Task DeleteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("DELETE FROM citas WHERE id = @Id", new { Id = id });
    }

    public async Task<int> CountAnioAsync(int anio)
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM citas WHERE EXTRACT(YEAR FROM fecha_creacion) = @Anio",
            new { Anio = anio });
    }
}
