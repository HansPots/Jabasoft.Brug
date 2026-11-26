using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Jabasoft.Brug.App.Modules.AiStudio;

/// <summary>
/// Een afbeelding als bijlage bij een vraag: als PNG in base64 (zo gaat hij naar het beeldmodel) en een miniatuur voor
/// op het scherm. Wat binnenkomt (klembord, bestand, slepen) is vaak bmp of jpg: alles wordt PNG, en een heel groot
/// beeld wordt verkleind tot hoogstens <see cref="MaxZijde"/> pixels aan de langste kant.
/// </summary>
public sealed class Beeldbijlage
{
    public const uint MaxZijde = 2048;

    public static readonly string[] Extensies = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];

    private Beeldbijlage(string base64, BitmapImage miniatuur)
    {
        Base64 = base64;
        Miniatuur = miniatuur;
    }

    public string Base64 { get; }

    public BitmapImage Miniatuur { get; }

    /// <summary>Uit een bestand op schijf; null als het geen leesbare afbeelding is.</summary>
    public static async Task<Beeldbijlage?> UitBestandAsync(string pad)
    {
        try
        {
            var bestand = await StorageFile.GetFileFromPathAsync(pad);
            using var stroom = await bestand.OpenReadAsync();
            return await UitStroomAsync(stroom);
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>Uit een beeldstroom (bijvoorbeeld het klembord); null als het geen leesbare afbeelding is.</summary>
    public static async Task<Beeldbijlage?> UitStroomAsync(IRandomAccessStream stroom)
    {
        try
        {
            var lezer = await BitmapDecoder.CreateAsync(stroom);
            var pixels = await lezer.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

            using var uit = new InMemoryRandomAccessStream();
            var schrijver = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, uit);
            schrijver.SetSoftwareBitmap(pixels);
            var langste = Math.Max(lezer.PixelWidth, lezer.PixelHeight);
            if (langste > MaxZijde)
            {
                var factor = (double)MaxZijde / langste;
                schrijver.BitmapTransform.ScaledWidth = (uint)(lezer.PixelWidth * factor);
                schrijver.BitmapTransform.ScaledHeight = (uint)(lezer.PixelHeight * factor);
                schrijver.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
            }

            await schrijver.FlushAsync();
            var bytes = new byte[uit.Size];
            uit.Seek(0);
            await uit.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            return new Beeldbijlage(Convert.ToBase64String(bytes), await MiniatuurAsync(bytes));
        }
        catch (Exception fout) when (fout is ArgumentException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Een miniatuur (64 pixels hoog) van een PNG in base64, bijvoorbeeld uit een bewaard voorbeeld.</summary>
    public static Task<BitmapImage> MiniatuurAsync(string base64, int hoogte = 64) => MiniatuurAsync(Convert.FromBase64String(base64), hoogte);

    private static async Task<BitmapImage> MiniatuurAsync(byte[] png, int hoogte = 64)
    {
        var beeld = new BitmapImage { DecodePixelHeight = hoogte };
        using var stroom = new InMemoryRandomAccessStream();
        await stroom.WriteAsync(png.AsBuffer());
        stroom.Seek(0);
        await beeld.SetSourceAsync(stroom);
        return beeld;
    }
}
