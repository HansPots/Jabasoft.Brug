using System.IO;
using System.Xml.Linq;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>Iets wat in een oplossing staat: een map, een project of een los bestand - zie <see cref="Oplossing"/>.</summary>
public abstract record Oplossingsdeel(string Naam);

/// <summary>Een map in de oplossing (een "solution folder" in VS). Bestaat alleen in het oplossingsbestand, niet op schijf.</summary>
public sealed record Oplossingsmap(string Naam, IReadOnlyList<Oplossingsdeel> Inhoud) : Oplossingsdeel(Naam);

/// <summary>Een project in de oplossing, met het volledige pad naar zijn projectbestand. Dat bestand kan ontbreken.</summary>
public sealed record Oplossingsproject(string Naam, string Pad) : Oplossingsdeel(Naam);

/// <summary>Een los bestand in een map van de oplossing ("solution item" in VS), zoals een README.</summary>
public sealed record Oplossingsbestand(string Naam, string Pad) : Oplossingsdeel(Naam);

/// <summary>
/// Leest hoe een oplossing in elkaar zit, zoals de Solution Explorer van
/// Visual Studio hem laat zien: mappen, projecten en losse bestanden, in de
/// volgorde en nesting van het oplossingsbestand.
///
/// Waarom niet gewoon de map op schijf: een oplossing kan projecten uit
/// heel andere mappen bevatten (Jabasoft.slnx haalt ze uit de repo's
/// ernaast), en de mappen in een oplossing bestaan helemaal niet op schijf.
///
/// Drie vormen: .slnx (XML), .sln (platte tekst) en een los .csproj - dat
/// laatste is een "oplossing" met precies dat ene project.
/// </summary>
public static class Oplossing
{
    /// <summary>Het type-id waarmee een .sln een map aanduidt in plaats van een project.</summary>
    private const string MapTypeId = "{2150E333-8FDC-42A3-9474-1A3956D46DE8}";

    /// <summary>
    /// De inhoud van de oplossing op <paramref name="pad"/>. Is het bestand
    /// niet te lezen (kapot, in gebruik), dan komt er een lege lijst terug -
    /// de aanroeper laat dan gewoon een lege oplossing zien.
    /// </summary>
    public static IReadOnlyList<Oplossingsdeel> Lees(string pad)
    {
        var soort = Path.GetExtension(pad);

        try
        {
            if (soort.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
            {
                return LeesSlnx(pad);
            }

            if (soort.Equals(".sln", StringComparison.OrdinalIgnoreCase))
            {
                return LeesSln(pad);
            }
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return [];
        }

        return [new Oplossingsproject(Path.GetFileNameWithoutExtension(pad), pad)];
    }

    /// <summary>Alle projecten, ook die in mappen - om ze te tellen.</summary>
    public static IEnumerable<Oplossingsproject> Projecten(IEnumerable<Oplossingsdeel> delen) =>
        delen.SelectMany(deel => deel switch
        {
            Oplossingsproject project => [project],
            Oplossingsmap map => Projecten(map.Inhoud),
            _ => [],
        });

    /// <summary>
    /// .slnx: elke &lt;Folder Name="/a/b/"&gt; staat plat in het bestand,
    /// met zijn volledige plek als naam. De nesting maken we zelf uit die
    /// naam. Projecten en bestanden staan in hun map, of los onder
    /// &lt;Solution&gt;.
    /// </summary>
    private static List<Oplossingsdeel> LeesSlnx(string pad)
    {
        var basis = Path.GetDirectoryName(pad) ?? string.Empty;
        var wortel = new Bouwmap(string.Empty);
        var mappen = new Dictionary<string, Bouwmap>(StringComparer.OrdinalIgnoreCase) { [string.Empty] = wortel };

        Bouwmap MapVoor(string naam)
        {
            var sleutel = naam.Trim('/');
            if (mappen.TryGetValue(sleutel, out var bestaand))
            {
                return bestaand;
            }

            var scheiding = sleutel.LastIndexOf('/');
            var ouder = MapVoor(scheiding < 0 ? string.Empty : sleutel[..scheiding]);
            var nieuw = new Bouwmap(scheiding < 0 ? sleutel : sleutel[(scheiding + 1)..]);
            ouder.Inhoud.Add(nieuw);
            mappen[sleutel] = nieuw;
            return nieuw;
        }

        foreach (var element in XDocument.Load(pad).Root?.Elements() ?? [])
        {
            if (element.Name.LocalName == "Folder")
            {
                var map = MapVoor(element.Attribute("Name")?.Value ?? string.Empty);
                VoegToe(map, element.Elements(), basis);
            }
            else
            {
                VoegToe(wortel, [element], basis);
            }
        }

        return wortel.Maak().Inhoud.ToList();
    }

    private static void VoegToe(Bouwmap map, IEnumerable<XElement> elementen, string basis)
    {
        foreach (var element in elementen)
        {
            var relatief = element.Attribute("Path")?.Value;
            if (string.IsNullOrWhiteSpace(relatief))
            {
                continue;
            }

            var volledig = Path.GetFullPath(Path.Combine(basis, relatief.Replace('\\', Path.DirectorySeparatorChar)));

            if (element.Name.LocalName == "Project")
            {
                map.Inhoud.Add(new Oplossingsproject(Path.GetFileNameWithoutExtension(volledig), volledig));
            }
            else if (element.Name.LocalName == "File")
            {
                map.Inhoud.Add(new Oplossingsbestand(Path.GetFileName(volledig), volledig));
            }
        }
    }

    /// <summary>
    /// .sln: elke regel Project("{type}") = "naam", "pad", "{id}" is een
    /// project of (met <see cref="MapTypeId"/>) een map. Wat in welke map
    /// zit staat apart, in de sectie NestedProjects als "{kind} = {ouder}".
    /// Losse bestanden van een map staan in zijn SolutionItems-sectie.
    /// </summary>
    private static List<Oplossingsdeel> LeesSln(string pad)
    {
        var basis = Path.GetDirectoryName(pad) ?? string.Empty;
        var wortel = new Bouwmap(string.Empty);
        var mappen = new Dictionary<string, Bouwmap>(StringComparer.OrdinalIgnoreCase);
        var delen = new List<(string Id, object Deel)>();
        var ouders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        Bouwmap? huidigeMap = null;
        var inSolutionItems = false;
        var inNesting = false;

        foreach (var ruw in File.ReadLines(pad))
        {
            var regel = ruw.Trim();

            if (regel.StartsWith("Project(", StringComparison.Ordinal))
            {
                var stukken = regel.Split('"');
                if (stukken.Length < 8)
                {
                    continue;
                }

                var (type, naam, relatief, id) = (stukken[1], stukken[3], stukken[5], stukken[7]);

                if (type.Equals(MapTypeId, StringComparison.OrdinalIgnoreCase))
                {
                    huidigeMap = new Bouwmap(naam);
                    mappen[id] = huidigeMap;
                    delen.Add((id, huidigeMap));
                }
                else
                {
                    huidigeMap = null;
                    var volledig = Path.GetFullPath(Path.Combine(basis, relatief.Replace('\\', Path.DirectorySeparatorChar)));
                    delen.Add((id, new Oplossingsproject(naam, volledig)));
                }
            }
            else if (regel.StartsWith("ProjectSection(SolutionItems)", StringComparison.Ordinal))
            {
                inSolutionItems = true;
            }
            else if (regel.StartsWith("EndProjectSection", StringComparison.Ordinal))
            {
                inSolutionItems = false;
            }
            else if (inSolutionItems && huidigeMap is not null && regel.Contains('='))
            {
                var relatief = regel[..regel.IndexOf('=')].Trim();
                var volledig = Path.GetFullPath(Path.Combine(basis, relatief.Replace('\\', Path.DirectorySeparatorChar)));
                huidigeMap.Inhoud.Add(new Oplossingsbestand(Path.GetFileName(volledig), volledig));
            }
            else if (regel.StartsWith("GlobalSection(NestedProjects)", StringComparison.Ordinal))
            {
                inNesting = true;
            }
            else if (regel.StartsWith("EndGlobalSection", StringComparison.Ordinal))
            {
                inNesting = false;
            }
            else if (inNesting && regel.Contains('='))
            {
                var kind = regel[..regel.IndexOf('=')].Trim();
                var ouder = regel[(regel.IndexOf('=') + 1)..].Trim();
                ouders[kind] = ouder;
            }
        }

        foreach (var (id, deel) in delen)
        {
            var doel = ouders.TryGetValue(id, out var ouderId) && mappen.TryGetValue(ouderId, out var ouderMap) ? ouderMap : wortel;
            doel.Inhoud.Add(deel);
        }

        return wortel.Maak().Inhoud.ToList();
    }

    /// <summary>Een map in opbouw: nog aan te vullen, pas aan het eind een vaste <see cref="Oplossingsmap"/>.</summary>
    private sealed class Bouwmap(string naam)
    {
        public List<object> Inhoud { get; } = [];

        /// <summary>Mappen eerst, dan projecten en bestanden - net als in de Solution Explorer. Binnen elke soort op naam.</summary>
        public Oplossingsmap Maak()
        {
            var delen = Inhoud
                .Select(deel => deel is Bouwmap map ? map.Maak() : (Oplossingsdeel)deel)
                .OrderBy(deel => deel is Oplossingsmap ? 0 : 1)
                .ThenBy(deel => deel.Naam, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new Oplossingsmap(naam, delen);
        }
    }
}
