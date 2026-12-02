using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Alles wat ImageFunn gemaakt heeft, rechtstreeks van schijf gelezen (de beeldservice hoeft niet te draaien): per
/// opdrachtmap in de uitvoermap het eindresultaat (meta.json met beeld, video of film) en de filmonderdelen
/// (cast\cast_*.png, scenes\sleutel_*.png en scenes\scene_*.mp4). Tussenbestanden en voorvertoningen tellen niet mee.
/// </summary>
public static partial class Inhoudsbibliotheek
{
    public static List<Inhoudsitem> Zoek()
    {
        var lijst = new List<Inhoudsitem>();
        var uitvoer = Beeldservice.Uitvoermap;
        if (!Directory.Exists(uitvoer))
        {
            return lijst;
        }

        foreach (var map in Directory.EnumerateDirectories(uitvoer))
        {
            try
            {
                if (Resultaat(uitvoer, map) is { } resultaat)
                {
                    lijst.Add(resultaat);
                }

                Filmdelen(lijst, uitvoer, Path.Combine(map, "cast"), "cast_*.png", Inhoudsoort.Castbeeld);
                Filmdelen(lijst, uitvoer, Path.Combine(map, "scenes"), "sleutel_*.png", Inhoudsoort.Sleutelbeeld);
                Filmdelen(lijst, uitvoer, Path.Combine(map, "scenes"), "scene_*.mp4", Inhoudsoort.Scene);
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException or JsonException)
            {
                // Een kapotte of net verdwijnende map mag de rest van de lijst niet blokkeren.
            }
        }

        return lijst;
    }

    private static Inhoudsitem? Resultaat(string uitvoer, string map)
    {
        var meta = Path.Combine(map, "meta.json");
        if (!File.Exists(meta))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(meta));
        var wortel = doc.RootElement;
        var (soort, standaard) = Tekst(wortel, "soort") switch
        {
            "video" => (Inhoudsoort.Video, "video.mp4"),
            "film" => (Inhoudsoort.Film, "film.mp4"),
            _ => (Inhoudsoort.Beeld, "beeld.png"),
        };

        // Het pad in meta.json kan van vóór een verhuizing zijn: alleen de bestandsnaam telt.
        var naam = Path.GetFileName(Tekst(wortel, "bestand"));
        var bestand = Path.Combine(map, naam.Length > 0 ? naam : standaard);
        if (!File.Exists(bestand))
        {
            return null;
        }

        var prompt = Tekst(wortel, "prompt");
        var details = new List<string>();
        if (Getal(wortel, "breedte") is { } breedte && Getal(wortel, "hoogte") is { } hoogte)
        {
            details.Add($"{breedte} × {hoogte}");
        }

        var model = soort == Inhoudsoort.Beeld ? Tekst(wortel, "beeldmodel") : Tekst(wortel, "videomodel");
        if (model.Length > 0)
        {
            details.Add(model);
        }

        if (Getal(wortel, "seed") is { } seed)
        {
            details.Add($"seed {seed}");
        }

        return new Inhoudsitem(Path.GetRelativePath(uitvoer, bestand), bestand, soort, Kop(prompt, Inhoudsitem.Naam(soort)))
        {
            Prompt = prompt,
            Details = string.Join(" · ", details),
            Gemaakt = DateTimeOffset.TryParse(Tekst(wortel, "gemaakt_op"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var op)
                ? op
                : File.GetLastWriteTimeUtc(bestand),
        };
    }

    private static void Filmdelen(List<Inhoudsitem> lijst, string uitvoer, string map, string patroon, Inhoudsoort soort)
    {
        if (!Directory.Exists(map))
        {
            return;
        }

        foreach (var bestand in Directory.EnumerateFiles(map, patroon))
        {
            // De naam is soort_nummer(_tijdstip in milliseconden); het nummer telt vanaf 0.
            var treffer = Naamdelen().Match(Path.GetFileNameWithoutExtension(bestand));
            var nummer = treffer.Success ? $" {int.Parse(treffer.Groups[1].Value, CultureInfo.InvariantCulture) + 1}" : "";
            var gemaakt = treffer.Groups[2].Success && long.TryParse(treffer.Groups[2].Value, out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
                : new DateTimeOffset(File.GetLastWriteTimeUtc(bestand));

            lijst.Add(new Inhoudsitem(Path.GetRelativePath(uitvoer, bestand), bestand, soort, Inhoudsitem.Naam(soort) + nummer)
            {
                Gemaakt = gemaakt,
            });
        }
    }

    private static string Kop(string prompt, string anders) =>
        prompt.Length == 0 ? anders : Onderdelen.Kort(prompt.ReplaceLineEndings(" "), 60);

    private static string Tekst(JsonElement wortel, string naam) =>
        wortel.TryGetProperty(naam, out var waarde) && waarde.ValueKind == JsonValueKind.String ? waarde.GetString() ?? "" : "";

    private static long? Getal(JsonElement wortel, string naam) =>
        wortel.TryGetProperty(naam, out var waarde) && waarde.ValueKind == JsonValueKind.Number && waarde.TryGetInt64(out var getal) ? getal : null;

    [GeneratedRegex(@"^[a-z]+_(\d{1,4})(?:_(\d{12,14}))?$")]
    private static partial Regex Naamdelen();
}
