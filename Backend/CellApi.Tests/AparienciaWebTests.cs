using CellApi.DTOs;
using CellApi.Services;
using SkiaSharp;

namespace CellApi.Tests;

/// <summary>Imágenes de verdad para las pruebas: mitad izquierda roja y mitad derecha azul.</summary>
public static class Imagenes
{
    public static byte[] Crear(SKEncodedImageFormat formato, int ancho = 40, int alto = 30)
    {
        using var bmp = new SKBitmap(ancho, alto);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Blue);
            using var rojo = new SKPaint { Color = SKColors.Red };
            c.DrawRect(0, 0, ancho / 2f, alto, rojo);
        }
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(formato, 95).ToArray();
    }

    /// <summary>Mete en un JPG la orientación EXIF que ponen las cámaras de los móviles.</summary>
    public static byte[] ConOrientacion(byte[] jpg, ushort orientacion)
    {
        byte[] tiff =
        [
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,         // cabecera TIFF (big endian), IFD en 8
            0, 1,                                            // 1 entrada
            0x01, 0x12, 0, 3, 0, 0, 0, 1,                    // 0x0112 Orientation, SHORT, 1 valor
            (byte)(orientacion >> 8), (byte)orientacion, 0, 0,
            0, 0, 0, 0,                                      // no hay más IFD
        ];
        var app1 = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var largo = app1.Length + 2;
        return jpg.Take(2)                                   // SOI
            .Concat(new byte[] { 0xFF, 0xE1, (byte)(largo >> 8), (byte)largo })
            .Concat(app1)
            .Concat(jpg.Skip(2))
            .ToArray();
    }
}

public class AparienciaWebTests
{
    [Fact]
    public void Una_foto_del_movil_tumbada_se_endereza()
    {
        // Orientación 6: la cámara la guardó girada; hay que rotarla 90° a la derecha
        var original = Imagenes.ConOrientacion(Imagenes.Crear(SKEncodedImageFormat.Jpeg), 6);
        var lista = ImagenWeb.Preparar(original);
        Assert.NotNull(lista);
        using var bmp = SKBitmap.Decode(lista.Value.Datos);
        Assert.Equal(30, bmp.Width);
        Assert.Equal(40, bmp.Height);
        // La mitad izquierda (roja) queda arriba
        Assert.True(bmp.GetPixel(15, 3).Red > 200 && bmp.GetPixel(15, 3).Blue < 60);
        Assert.True(bmp.GetPixel(15, 36).Blue > 200 && bmp.GetPixel(15, 36).Red < 60);
    }

    [Fact]
    public void Una_foto_pequena_se_guarda_tal_cual_y_lo_que_no_es_imagen_se_rechaza()
    {
        var png = Imagenes.Crear(SKEncodedImageFormat.Png);
        var r = ImagenWeb.Preparar(png);
        Assert.NotNull(r);
        Assert.Equal(png, r.Value.Datos);
        Assert.Equal("image/png", r.Value.Tipo);

        Assert.Null(ImagenWeb.Preparar("<svg onload=alert(1)>"u8.ToArray()));
        Assert.Null(ImagenWeb.Preparar([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2]));
    }

    [Fact]
    public void Las_ofertas_se_ven_solo_activas_y_en_fecha()
    {
        var hoy = new DateTime(2027, 3, 10);
        Assert.True(AparienciaWeb.EsVigente(new OfertaWebDto(), hoy));
        Assert.True(AparienciaWeb.EsVigente(new OfertaWebDto { Desde = hoy, Hasta = hoy }, hoy.AddHours(20)));
        Assert.False(AparienciaWeb.EsVigente(new OfertaWebDto { Activa = false }, hoy));
        Assert.False(AparienciaWeb.EsVigente(new OfertaWebDto { Hasta = hoy.AddDays(-1) }, hoy));
        Assert.False(AparienciaWeb.EsVigente(new OfertaWebDto { Desde = hoy.AddDays(1) }, hoy));
    }

    [Fact]
    public void Se_comprueban_colores_enlaces_fechas_y_fotos()
    {
        var bien = new AparienciaWebDto
        {
            Titulo = "  Hola  ", Color1 = "#ABCDEF", AvisoTipo = "raro", Navidad = "quizas",
            Ofertas = [new OfertaWebDto { Titulo = "Funda", Boton = "otro", Imagen = "/api/web/imagen/7" }],
        };
        Assert.Empty(AparienciaWeb.Normalizar(bien));
        Assert.Equal("Hola", bien.Titulo);
        Assert.Equal("#abcdef", bien.Color1);
        Assert.Equal("info", bien.AvisoTipo);
        Assert.Equal("auto", bien.Navidad);
        Assert.Equal("info", bien.Ofertas[0].Boton);
        Assert.NotEmpty(bien.Ofertas[0].Id);

        static List<string> Errores(OfertaWebDto o) => AparienciaWeb.Normalizar(new AparienciaWebDto { Ofertas = [o] });
        Assert.NotEmpty(Errores(new OfertaWebDto()));                                                    // sin título ni foto
        Assert.NotEmpty(Errores(new OfertaWebDto { Imagen = "https://otro.sitio/a.jpg" }));              // foto de fuera
        Assert.NotEmpty(Errores(new OfertaWebDto { Titulo = "x", Boton = "enlace", Enlace = "javascript:alert(1)" }));
        Assert.Empty(Errores(new OfertaWebDto { Titulo = "x", Boton = "enlace", Enlace = "https://doctormovil.es" }));
        Assert.NotEmpty(Errores(new OfertaWebDto { Titulo = "x", Desde = new DateTime(2027, 2, 1), Hasta = new DateTime(2027, 1, 1) }));
        Assert.NotEmpty(AparienciaWeb.Normalizar(new AparienciaWebDto { Color2 = "red" }));
        Assert.NotEmpty(AparienciaWeb.Normalizar(new AparienciaWebDto
            { Ofertas = Enumerable.Range(0, 13).Select(i => new OfertaWebDto { Titulo = $"o{i}" }).ToList() }));

        Assert.Equal(7, AparienciaWeb.IdImagen("/api/web/imagen/7"));
        Assert.Equal(7, AparienciaWeb.IdImagen("api/web/imagen/7?e=tienda2"));
        Assert.Null(AparienciaWeb.IdImagen("/api/web/imagen/7/../../x"));
    }

    [Fact]
    public void Se_lee_lo_guardado_y_sin_nada_queda_como_siempre()
    {
        var vacio = AparienciaWeb.Desde(new Dictionary<string, string>());
        Assert.True(vacio.FotosTaller && vacio.VerTrabajos && vacio.VerEquipo);
        Assert.Equal("auto", vacio.Navidad);
        Assert.Empty(vacio.Ofertas);

        var a = new AparienciaWebDto { FotosTaller = false, Aviso = "Hola", Ofertas = [new OfertaWebDto { Titulo = "Funda" }] };
        AparienciaWeb.Normalizar(a);
        var leido = AparienciaWeb.Desde(AparienciaWeb.AConfig(a));
        Assert.False(leido.FotosTaller);
        Assert.Equal("Hola", leido.Aviso);
        Assert.Equal("Funda", Assert.Single(leido.Ofertas).Titulo);

        // Un JSON roto no tumba la página
        Assert.Empty(AparienciaWeb.Desde(new Dictionary<string, string> { ["web_ofertas"] = "{roto" }).Ofertas);
    }
}
