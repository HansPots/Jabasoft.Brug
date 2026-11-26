using System.IO;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>Eén bestand zoals van schijf gelezen: het pad en de inhoud.</summary>
public sealed record Projectbestand(string Pad, string Inhoud);

/// <summary>
/// Loopt de bestanden van een project af - gebruikt door Zoeken
/// (keyword en, om te indexeren, semantisch) en door de boom op
/// Projectselectie, die dezelfde mappen overslaat.
/// </summary>
public static class Projectbestanden
{
    /// <summary>
    /// Mappen die nooit meetellen: gebouwde rommel en gereedschapsmappen.
    /// Zelfde lijst als de boom op Projectselectie gebruikt - hier staat
    /// hij nu maar op één plek.
    /// </summary>
    public static readonly HashSet<string> OvergeslagenMappen = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".vs", ".git", ".idea", "node_modules", "packages", "TestResults", ".svn",
    };

    /// <summary>
    /// Extensies die we als leesbare tekst durven behandelen. Een bestand
    /// buiten deze lijst (een plaatje, een dll, een database) levert bij
    /// zoeken alleen ruis op, en zou bij semantisch indexeren de
    /// embeddings vervuilen met binaire rommel.
    /// </summary>
    private static readonly HashSet<string> TekstExtensies = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".xaml", ".xml", ".json", ".md", ".txt", ".yml", ".yaml", ".config",
        ".csproj", ".slnx", ".sln", ".razor", ".cshtml", ".html", ".htm", ".css",
        ".js", ".ts", ".sql", ".py", ".ps1",
    };

    /// <summary>Zelfde soort grens als CodeEditor.MaxLeesbareGrootte - groter is bijna zeker geen broncode.</summary>
    private const long MaxLeesbareGrootte = 512 * 1024;

    /// <summary>
    /// Alle tekstbestanden rond <paramref name="projectPad"/> (de map van
    /// dat .sln/.slnx/.csproj-bestand), met hun inhoud. Een map of bestand
    /// dat niet gelezen mag worden (rechten, in gebruik) wordt gewoon
    /// overgeslagen - dat is geen reden om te stoppen met de rest.
    /// </summary>
    public static IEnumerable<Projectbestand> Lees(string projectPad)
    {
        var map = Path.GetDirectoryName(projectPad);

        if (map is null || !Directory.Exists(map))
        {
            yield break;
        }

        foreach (var bestand in Wandel(map))
        {
            yield return bestand;
        }
    }

    /// <summary>
    /// De paden van alle tekstbestanden rond <paramref name="projectPad"/>,
    /// zonder er één te lezen - voor wie alleen de NAMEN nodig heeft (zie
    /// Projectassistent: welke bestanden noemt de vraag?). Zelfde
    /// uitsluitingen als <see cref="Lees"/>: overgeslagen mappen, alleen
    /// tekstextensies, niets boven de leesgrens.
    /// </summary>
    public static IEnumerable<string> Paden(string projectPad)
    {
        var map = Path.GetDirectoryName(projectPad);

        if (map is null || !Directory.Exists(map))
        {
            yield break;
        }

        var open = new Stack<string>();
        open.Push(map);

        while (open.Count > 0)
        {
            var huidig = open.Pop();
            List<string> submappen;
            List<string> bestanden;

            try
            {
                submappen = Directory.EnumerateDirectories(huidig)
                    .Where(sub => !OvergeslagenMappen.Contains(Path.GetFileName(sub)))
                    .ToList();
                bestanden = Directory.EnumerateFiles(huidig).ToList();
            }
            catch (Exception fout) when (fout is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var submap in submappen)
            {
                open.Push(submap);
            }

            foreach (var bestand in bestanden)
            {
                if (!TekstExtensies.Contains(Path.GetExtension(bestand)))
                {
                    continue;
                }

                long lengte;

                try
                {
                    lengte = new FileInfo(bestand).Length;
                }
                catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if (lengte <= MaxLeesbareGrootte)
                {
                    yield return bestand;
                }
            }
        }
    }

    /// <summary>
    /// Zoekt ÉÉN bestand op zijn (bestands)naam, zonder onderweg iets te
    /// lezen - gebruikt door Projectassistent wanneer het model gericht om
    /// een bestand vraagt (zie Controls/Projectassistent.cs,
    /// MEER CONTEXT NODIG met een bestandsnaam erachter) in plaats van de
    /// semantische ranglijst verder af te lopen. Match op de bestandsnaam
    /// zelf, niet het hele pad: "Schrijfvangnet.cs" vindt
    /// Analyse/Schrijfvangnet.cs. Komt de naam vaker voor, dan wint de
    /// eerste treffer - zeldzaam genoeg om geen lijst met keuzes waard te
    /// zijn.
    /// </summary>
    public static string? Vind(string projectPad, string bestandsnaam)
    {
        var map = Path.GetDirectoryName(projectPad);

        if (string.IsNullOrWhiteSpace(bestandsnaam) || map is null || !Directory.Exists(map))
        {
            return null;
        }

        return VindInMap(map, bestandsnaam);
    }

    private static string? VindInMap(string map, string bestandsnaam)
    {
        List<string> submappen;
        List<string> bestanden;

        try
        {
            bestanden = Directory.EnumerateFiles(map).ToList();
            submappen = Directory.EnumerateDirectories(map)
                .Where(sub => !OvergeslagenMappen.Contains(Path.GetFileName(sub)))
                .ToList();
        }
        catch (Exception fout) when (fout is UnauthorizedAccessException or IOException)
        {
            return null;
        }

        var treffer = bestanden.FirstOrDefault(bestand => string.Equals(Path.GetFileName(bestand), bestandsnaam, StringComparison.OrdinalIgnoreCase));

        if (treffer is not null)
        {
            return treffer;
        }

        foreach (var submap in submappen)
        {
            var gevonden = VindInMap(submap, bestandsnaam);

            if (gevonden is not null)
            {
                return gevonden;
            }
        }

        return null;
    }

    private static IEnumerable<Projectbestand> Wandel(string map)
    {
        List<string> submappen;
        List<string> bestanden;

        try
        {
            submappen = Directory.EnumerateDirectories(map)
                .Where(sub => !OvergeslagenMappen.Contains(Path.GetFileName(sub)))
                .ToList();
            bestanden = Directory.EnumerateFiles(map).ToList();
        }
        catch (Exception fout) when (fout is UnauthorizedAccessException or IOException)
        {
            yield break;
        }

        foreach (var bestand in bestanden)
        {
            if (!TekstExtensies.Contains(Path.GetExtension(bestand)))
            {
                continue;
            }

            string inhoud;

            try
            {
                if (new FileInfo(bestand).Length > MaxLeesbareGrootte)
                {
                    continue;
                }

                inhoud = File.ReadAllText(bestand);
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            yield return new Projectbestand(bestand, inhoud);
        }

        foreach (var submap in submappen)
        {
            foreach (var bestand in Wandel(submap))
            {
                yield return bestand;
            }
        }
    }
}
