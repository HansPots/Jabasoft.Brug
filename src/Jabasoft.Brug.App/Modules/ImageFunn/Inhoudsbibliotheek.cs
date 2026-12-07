using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jabasoft.Brug.App.Paginas;

namespace Jabasoft.Brug.App.Modules.ImageFunn;

/// <summary>
/// Alles wat ImageFunn gemaakt heeft, rechtstreeks van schijf gelezen (de beeldservice hoeft niet te draaien): per
/// opdrachtmap in de uitvoermap het eindresultaat (meta.json met beeld, video of film) en de filmonderdelen
/// (cast\cast_*.png, scenes\sleutel_*.png en scenes\scene_*.mp4). Tussenbestanden en voorvertoningen tellen niet apart
/// mee; een map zonder eindresultaat staat er daarom ook als geheel bij (werkmap), met zijn grootte.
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
                Inhoudsitem? resultaat = null;
                try
                {
                    resultaat = Resultaat(uitvoer, map);
                }
                catch (JsonException)
                {
                    // Een kapotte meta.json: de map is dan een werkmap en blijft zo te verwijderen.
                }

                lijst.Add(resultaat ?? Werkmap(uitvoer, map));

                // Filmonderdelen zijn gemaakt met de modellen van hun film.
                var beeldmodel = resultaat?.Beeldmodel ?? "";
                var videomodel = resultaat?.Videomodel ?? "";
                Filmdelen(lijst, uitvoer, Path.Combine(map, "cast"), "cast_*.png", Inhoudsoort.Castbeeld, beeldmodel);
                Filmdelen(lijst, uitvoer, Path.Combine(map, "scenes"), "sleutel_*.png", Inhoudsoort.Sleutelbeeld, beeldmodel);
                Filmdelen(lijst, uitvoer, Path.Combine(map, "scenes"), "scene_*.mp4", Inhoudsoort.Scene, videomodel);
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
        var beeldmodel = Tekst(wortel, "beeldmodel");
        var videomodel = Tekst(wortel, "videomodel");
        var model = soort == Inhoudsoort.Beeld ? beeldmodel : videomodel;

        var eigenschappen = new List<string>();
        void Voeg(string naam, string? waarde)
        {
            if (!string.IsNullOrWhiteSpace(waarde))
            {
                eigenschappen.Add($"{naam}: {waarde}");
            }
        }

        if (soort == Inhoudsoort.Beeld)
        {
            Voeg("Model", beeldmodel);
        }
        else
        {
            Voeg("Videomodel", videomodel);
            Voeg("Beeldmodel", beeldmodel);
        }

        if (Getal(wortel, "breedte") is { } breedte && Getal(wortel, "hoogte") is { } hoogte)
        {
            Voeg("Formaat", $"{breedte} × {hoogte}");
        }

        Voeg("Seed", Getal(wortel, "seed")?.ToString(CultureInfo.InvariantCulture));
        if (soort != Inhoudsoort.Beeld)
        {
            Voeg("Kwaliteit", Tekst(wortel, "kwaliteit"));
            Voeg("Beelden", Getal(wortel, "frames")?.ToString(CultureInfo.InvariantCulture));
        }

        Voeg("Stappen", Getal(wortel, "stappen")?.ToString(CultureInfo.InvariantCulture));
        if (soort == Inhoudsoort.Film)
        {
            Voeg("Modus", Tekst(wortel, "modus"));
            Voeg("Overgang", Tekst(wortel, "overgang"));
        }

        Voeg("Stijl", Tekst(wortel, "stijl"));
        Voeg("Bron", Tekst(wortel, "bron_beeld") is { Length: > 0 } bron ? Path.GetFileName(bron) : null);
        Voeg("Opdracht", Tekst(wortel, "job_id"));

        return new Inhoudsitem(Path.GetRelativePath(uitvoer, bestand), bestand, soort, Kop(prompt, Inhoudsitem.Naam(soort)))
        {
            Prompt = prompt,
            Model = model,
            Beeldmodel = beeldmodel,
            Videomodel = videomodel,
            Eigenschappen = eigenschappen,
            Gemaakt = DateTimeOffset.TryParse(Tekst(wortel, "gemaakt_op"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var op)
                ? op
                : File.GetLastWriteTimeUtc(bestand),
        };
    }

    /// <summary>
    /// Een opdrachtmap zonder eindresultaat als geheel. Dat is niet vanzelf rommel: cast, sleutelbeelden en
    /// voorvertoningen krijgen nooit een meta.json, en een filmverhaal kan ernaar verwijzen.
    /// </summary>
    private static Inhoudsitem Werkmap(string uitvoer, string map)
    {
        var bestanden = new DirectoryInfo(map).GetFiles("*", SearchOption.AllDirectories);
        var namen = bestanden.Select(b => b.Name).ToList();
        bool Heeft(params string[] begin) => namen.Any(n => begin.Any(b => n.StartsWith(b, StringComparison.OrdinalIgnoreCase)));

        var wat = bestanden.Length == 0 ? "Lege map"
            : Heeft("scene_", "voorvertoning_", "tussenstand_", "bron_") ? "Film zonder eindresultaat"
            : Heeft("sleutel_") ? "Sleutelbeelden"
            : Heeft("cast_") ? "Cast"
            : "Zonder eindresultaat";
        var bytes = bestanden.Sum(b => b.Length);
        var grootte = bytes >= 100_000
            ? $"{(bytes / 1_048_576.0).ToString("0.0", Bouw.Nl)} MB"
            : $"{Math.Ceiling(bytes / 1024.0).ToString("0", Bouw.Nl)} kB";

        // De sleutel eindigt op een backslash: zo vergeet de database bij verwijderen alles onder deze map.
        return new Inhoudsitem(Path.GetFileName(map) + "\\", map, Inhoudsoort.Werkmap, $"{wat} · {grootte}")
        {
            Gemaakt = new DateTimeOffset(Directory.GetCreationTimeUtc(map)),
            Eigenschappen =
            [
                $"Inhoud: {wat}",
                $"Grootte: {grootte}",
                $"Bestanden: {bestanden.Length}",
                $"Opdracht: {Path.GetFileName(map)}",
            ],
        };
    }

    private static void Filmdelen(List<Inhoudsitem> lijst,string uitvoer, string map, string patroon, Inhoudsoort soort, string model)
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
                Model = model,
                Eigenschappen = model.Length > 0 ? [$"Model: {model}", "Onderdeel van een film"] : ["Onderdeel van een film"],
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
