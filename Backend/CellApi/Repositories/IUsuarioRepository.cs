using CellApi.Models;

namespace CellApi.Repositories;

public interface IUsuarioRepository
{
    Task<Usuario?> GetByUsernameAsync(string username);
    /// <summary>Como <see cref="GetByUsernameAsync"/>, pero sin distinguir mayúsculas.</summary>
    Task<Usuario?> GetParaLoginAsync(string username);
    Task<bool> ExisteUsernameAsync(string username);
    Task UpdatePerfilAsync(string username, string nombre, string? email, string? passwordHash);
    Task<IEnumerable<Usuario>> GetAllAsync();
    Task<Usuario?> GetByIdAsync(int id);
    Task<int> CreateAsync(Usuario usuario);
    Task UpdateAdminAsync(Usuario usuario);
    Task SetIdiomaAsync(string username, string? idioma);
    Task<string> GetIdiomaEmpresaAsync(string schema);
    Task<string> GetTipoEmpresaAsync(string schema);
}
