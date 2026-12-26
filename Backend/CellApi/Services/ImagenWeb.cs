using SkiaSharp;

namespace CellApi.Services;

/// <summary>
/// Prepara las fotos que se suben para la página web: las endereza según la orientación de la cámara
/// y las reduce a un tamaño razonable para que la página cargue rápido.
/// </summary>
public static class ImagenWeb
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const int  LadoMax  = 1600;
    /// <summary>Por debajo de esto y sin tener que girarla ni reducirla, se guarda tal cual.</summary>
    const long BytesSinTocar = 600 * 1024;

    /// <summary>Tipo MIME según los primeros bytes; null si no es JPG, PNG o WebP.</summary>
    public static string? Tipo(ReadOnlySpan<byte> c) => PortadaWeb.ExtensionReal(c) switch
    {
        ".jpg"  => "image/jpeg",
        ".png"  => "image/png",
        ".webp" => "image/webp",
        _       => null,
    };

    /// <summary>Devuelve la imagen lista para guardar, o null si no es una imagen válida.</summary>
    public static (byte[] Datos, string Tipo)? Preparar(byte[] original) => Preparar(original, LadoMax, BytesSinTocar);

    /// <summary>Igual, con otro tamaño máximo (las fotos de la carta son pequeñas).</summary>
    public static (byte[] Datos, string Tipo)? Preparar(byte[] original, int ladoMax, long bytesSinTocar)
    {
        if (Tipo(original) is not { } tipo) return null;
        try
        {
            using var codec = SKCodec.Create(new SKMemoryStream(original));
            if (codec == null) return null;
            var origen  = codec.EncodedOrigin;
            var lado    = Math.Max(codec.Info.Width, codec.Info.Height);
            if (lado <= 0) return null;
            if (origen == SKEncodedOrigin.TopLeft && lado <= ladoMax && original.Length <= bytesSinTocar)
                return (original, tipo);

            using var leida = SKBitmap.Decode(codec);
            if (leida == null) return null;
            using var derecha = Orientar(leida, origen);
            var escala = Math.Min(1.0, (double)ladoMax / Math.Max(derecha.Width, derecha.Height));
            var ancho  = Math.Max(1, (int)Math.Round(derecha.Width * escala));
            var alto   = Math.Max(1, (int)Math.Round(derecha.Height * escala));
            using var final = escala < 1.0
                ? derecha.Resize(new SKImageInfo(ancho, alto), SKFilterQuality.High)
                : derecha.Copy();
            if (final == null) return null;

            // Las PNG pueden llevar transparencias (logos, montajes): se quedan en PNG
            var png = tipo == "image/png";
            using var img  = SKImage.FromBitmap(final);
            using var data = img.Encode(png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 85);
            if (data == null) return null;
            var bytes = data.ToArray();
            // Si al recomprimir pesa más y no hacía falta girarla ni reducirla, mejor la original
            if (bytes.Length >= original.Length && origen == SKEncodedOrigin.TopLeft && escala >= 1.0)
                return (original, tipo);
            return (bytes, png ? "image/png" : "image/jpeg");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Aplica la orientación EXIF (las fotos del móvil suelen venir "tumbadas").</summary>
    static SKBitmap Orientar(SKBitmap b, SKEncodedOrigin o)
    {
        if (o == SKEncodedOrigin.TopLeft) return b.Copy();
        var gira = o is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
                     or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var r = new SKBitmap(gira ? b.Height : b.Width, gira ? b.Width : b.Height);
        using var c = new SKCanvas(r);
        float w = r.Width, h = r.Height;
        switch (o)
        {
            case SKEncodedOrigin.TopRight:    c.Translate(w, 0); c.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: c.Translate(w, h); c.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft:  c.Translate(0, h); c.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop:     c.RotateDegrees(90); c.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop:    c.Translate(w, 0); c.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: c.Translate(w, h); c.RotateDegrees(-90); c.Scale(1, -1); break;
            case SKEncodedOrigin.LeftBottom:  c.Translate(0, h); c.RotateDegrees(-90); break;
        }
        c.DrawBitmap(b, 0, 0);
        return r;
    }
}
