using CellApi.Services;
using Xunit;

namespace CellApi.Tests;

/// <summary>Horario de la tienda: entre semana, sábado y horario de verano.</summary>
public class AgendaWebTests
{
    static AgendaWeb Agenda() => AgendaWeb.Desde(new Dictionary<string, string>
    {
        ["cita_franjas"]        = "10:30-14:00,17:00-20:30",
        ["cita_franjas_sabado"] = "10:30-14:00",
        ["cita_franjas_verano"] = "10:30-14:00,17:00-21:30",
        ["cita_dias"]           = "1,2,3,4,5,6",
    });

    static TimeSpan Cierre(AgendaWeb a, DateTime fecha) => a.FranjasDe(fecha)[^1].Hasta;

    [Fact]
    public void Invierno_entre_semana_cierra_a_las_20_30()
    {
        var miercoles = new DateTime(2027, 1, 13);
        Assert.False(AgendaWeb.EsVerano(miercoles));
        Assert.Equal(new TimeSpan(20, 30, 0), Cierre(Agenda(), miercoles));
    }

    [Fact]
    public void Verano_entre_semana_cierra_a_las_21_30()
    {
        var miercoles = new DateTime(2027, 7, 14);
        Assert.True(AgendaWeb.EsVerano(miercoles));
        Assert.Equal(new TimeSpan(21, 30, 0), Cierre(Agenda(), miercoles));
    }

    [Fact]
    public void El_cambio_de_hora_marca_el_verano()
    {
        // 2027: cambio el domingo 28 de marzo y vuelta el domingo 31 de octubre
        Assert.False(AgendaWeb.EsVerano(new DateTime(2027, 3, 26)));
        Assert.True(AgendaWeb.EsVerano(new DateTime(2027, 3, 29)));
        Assert.True(AgendaWeb.EsVerano(new DateTime(2027, 10, 29)));
        Assert.False(AgendaWeb.EsVerano(new DateTime(2027, 11, 1)));
    }

    [Fact]
    public void Sabado_solo_por_la_manana_tambien_en_verano()
    {
        foreach (var sabado in new[] { new DateTime(2027, 1, 16), new DateTime(2027, 7, 17) })
        {
            var franjas = Agenda().FranjasDe(sabado);
            Assert.Single(franjas);
            Assert.Equal(new TimeSpan(14, 0, 0), franjas[0].Hasta);
        }
    }

    [Fact]
    public void Sin_horario_de_verano_se_usa_el_de_siempre()
    {
        var a = AgendaWeb.Desde(new Dictionary<string, string> { ["cita_franjas"] = "10:00-14:00,17:00-20:30" });
        Assert.Equal(new TimeSpan(20, 30, 0), Cierre(a, new DateTime(2027, 7, 14)));
    }
}
