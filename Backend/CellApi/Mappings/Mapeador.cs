using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace CellApi.Mappings;

public interface IMapper
{
    TDestino Map<TDestino>(object origen);
    void Map(object origen, object destino);
}

/// <summary>
/// Copia propiedades con el mismo nombre entre modelos y DTOs (sustituye a AutoMapper 13, que tiene
/// una vulnerabilidad sin parche en su versión gratuita). Admite listas y objetos anidados.
/// </summary>
public class Mapeador : IMapper
{
    private static readonly ConcurrentDictionary<(Type, Type), (PropertyInfo Origen, PropertyInfo Destino)[]> _cache = new();

    public TDestino Map<TDestino>(object origen) => (TDestino)Convertir(origen, typeof(TDestino))!;

    public void Map(object origen, object destino)
    {
        foreach (var (po, pd) in Pares(origen.GetType(), destino.GetType()))
            pd.SetValue(destino, Convertir(po.GetValue(origen), pd.PropertyType));
    }

    private static (PropertyInfo, PropertyInfo)[] Pares(Type origen, Type destino) =>
        _cache.GetOrAdd((origen, destino), k =>
            (from pd in k.Item2.GetProperties(BindingFlags.Public | BindingFlags.Instance)
             where pd.SetMethod is { IsPublic: true }
             let po = k.Item1.GetProperty(pd.Name)
             where po is { CanRead: true }
             select (po, pd)).ToArray());

    private object? Convertir(object? valor, Type tipo)
    {
        // null hacia un tipo de valor no anulable → su valor por defecto (0, false…)
        if (valor == null)
            return tipo.IsValueType && Nullable.GetUnderlyingType(tipo) == null ? Activator.CreateInstance(tipo) : null;

        var elemento = tipo.IsGenericType && typeof(IEnumerable).IsAssignableFrom(tipo)
            ? tipo.GetGenericArguments()[0] : null;
        if (elemento != null && valor is IEnumerable lista)
        {
            var resultado = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elemento))!;
            foreach (var item in lista) resultado.Add(Convertir(item, elemento));
            return resultado;
        }

        if (tipo.IsInstanceOfType(valor)) return valor;

        var destino = Activator.CreateInstance(tipo)!;
        Map(valor, destino);
        return destino;
    }
}
