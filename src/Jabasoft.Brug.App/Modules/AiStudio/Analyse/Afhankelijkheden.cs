using System.Xml.Linq;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>Een pakket dat een project van NuGet haalt.</summary>
public sealed record Pakket(string Naam, string Versie);

/// <summary>
/// Eén project uit de oplossing, met waar het op leunt.
///
/// <see cref="Projecten"/> bevat volledige paden naar andere .csproj's -
/// ook naar projecten buiten de oplossing, want een verwijzing over de
/// repogrens heen is net zo goed een afhankelijkheid.
/// </summary>
public sealed class Projectknoop(string naam, string pad)
{
    public string Naam { get; } = naam;

    public string Pad { get; } = pad;

    public List<string> Projecten { get; } = [];

    public List<Pakket> Pakketten { get; } = [];

    /// <summary>Hoe diep dit project in de stapel zit: 0 is onderop (leunt nergens op).</summary>
    public int Laag { get; set; }
}

/// <summary>
/// Leest de afhankelijkheden RECHTSTREEKS uit de projectbestanden: welk
/// project verwijst naar welk project, en welke NuGet-pakketten eraan
/// hangen.
///
/// Bewust zonder AI. Dit staat exact in de bestanden, dus er valt niets
/// te raden - en aan een getekende grafiek kun je niet zien of hij klopt.
/// Het model komt er pas bij te pas om er iets ZINNIGS over te zeggen,
/// met deze lijst als bron.
///
/// MSBuild wordt niet aangeroepen: dat vraagt een SDK-omgeving en duurt
/// seconden per project. Een csproj is XML, en de twee elementen die we
/// nodig hebben staan er letterlijk in.
/// </summary>
public static class Afhankelijkheden
{
    /// <summary>Een vangrail tegen een verkeerd aangewezen map: honderden projecten tekent toch niemand meer uit.</summary>
    private const int MaxProjecten = 200;

    /// <summary>
    /// Alle projecten die bij dit bestand horen. Wijs je een .sln of
    /// .slnx aan, dan zijn dat de projecten van die oplossing plus alles
    /// waar zij naar verwijzen; wijs je één .csproj aan, dan begint het
    /// daar.
    ///
    /// Een verwijzing naar een project buiten de oplossing wordt
    /// MEEGENOMEN en ook zelf uitgelezen: zo zie je bij de Brug bijvoorbeeld ook
    /// projecten uit een andere repo staan, want daar leunt het
    /// echt op.
    /// </summary>
    public static IReadOnlyList<Projectknoop> Lees(string pad)
    {
        if (string.IsNullOrWhiteSpace(pad) || !File.Exists(pad))
        {
            return [];
        }

        var teDoen = new Queue<string>();
        var gezien = new Dictionary<string, Projectknoop>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in Startpunten(pad))
        {
            teDoen.Enqueue(project);
        }

        while (teDoen.Count > 0 && gezien.Count < MaxProjecten)
        {
            var projectPad = Path.GetFullPath(teDoen.Dequeue());

            if (gezien.ContainsKey(projectPad) || !File.Exists(projectPad))
            {
                continue;
            }

            var knoop = LeesProject(projectPad);
            gezien[projectPad] = knoop;

            foreach (var verwijzing in knoop.Projecten)
            {
                if (!gezien.ContainsKey(verwijzing))
                {
                    teDoen.Enqueue(verwijzing);
                }
            }
        }

        var knopen = gezien.Values.ToList();
        ZetLagen(knopen, gezien);
        return knopen;
    }

    /// <summary>
    /// Waar we beginnen: bij een oplossing zijn dat haar projecten, bij
    /// een los projectbestand dat bestand zelf.
    ///
    /// De twee oplossingsvormen verschillen: .slnx is XML met
    /// &lt;Project Path="..." /&gt;, de oude .sln is platte tekst waarin
    /// elke projectregel het pad als tweede waarde tussen aanhalingstekens
    /// heeft.
    /// </summary>
    private static IEnumerable<string> Startpunten(string pad)
    {
        var map = Path.GetDirectoryName(pad) ?? string.Empty;
        var soort = Path.GetExtension(pad);

        if (soort.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return [pad];
        }

        if (soort.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return XDocument.Load(pad).Descendants("Project")
                    .Select(element => element.Attribute("Path")?.Value)
                    .Where(waarde => !string.IsNullOrWhiteSpace(waarde))
                    .Select(waarde => Path.GetFullPath(Path.Combine(map, waarde!.Replace('\\', Path.DirectorySeparatorChar))))
                    .ToList();
            }
            catch (Exception fout) when (fout is IOException or System.Xml.XmlException)
            {
                return [];
            }
        }

        if (soort.Equals(".sln", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var paden = new List<string>();

                foreach (var regel in File.ReadLines(pad).Where(r => r.StartsWith("Project(", StringComparison.Ordinal)))
                {
                    var delen = regel.Split('"');

                    // Vorm: Project("{type}") = "naam", "pad", "{id}"
                    // De aanhalingstekens delen de regel op; het pad is het
                    // zesde stuk. Een mapje in de oplossing heeft daar geen
                    // .csproj staan en valt er vanzelf uit.
                    if (delen.Length > 5 && delen[5].EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    {
                        paden.Add(Path.GetFullPath(Path.Combine(map, delen[5].Replace('\\', Path.DirectorySeparatorChar))));
                    }
                }

                return paden;
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        return [];
    }

    private static Projectknoop LeesProject(string projectPad)
    {
        var knoop = new Projectknoop(Path.GetFileNameWithoutExtension(projectPad), projectPad);
        var map = Path.GetDirectoryName(projectPad) ?? string.Empty;

        try
        {
            var document = XDocument.Load(projectPad);

            foreach (var element in document.Descendants("ProjectReference"))
            {
                var verwijzing = element.Attribute("Include")?.Value;

                if (string.IsNullOrWhiteSpace(verwijzing))
                {
                    continue;
                }

                knoop.Projecten.Add(Path.GetFullPath(Path.Combine(map, verwijzing.Replace('\\', Path.DirectorySeparatorChar))));
            }

            foreach (var element in document.Descendants("PackageReference"))
            {
                var naam = element.Attribute("Include")?.Value;

                if (string.IsNullOrWhiteSpace(naam))
                {
                    continue;
                }

                knoop.Pakketten.Add(new Pakket(naam, element.Attribute("Version")?.Value ?? string.Empty));
            }
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            // Een project dat we niet kunnen lezen blijft als los blokje
            // staan. Beter een gat in de grafiek dan geen grafiek.
        }

        return knoop;
    }

    /// <summary>
    /// Deelt de projecten in lagen in: onderop wat nergens op leunt,
    /// daarboven wat daar weer op leunt. Zo loopt elke pijl in de tekening
    /// dezelfde kant op en zie je in één oogopslag wat het fundament is.
    ///
    /// Een kringverwijzing (A leunt op B en B op A) kan in .NET niet, maar
    /// een stukgelopen of half gelezen project zou er wel een kunnen
    /// SUGGEREREN. Daarom een teller die de ronde begrenst in plaats van
    /// een berekening die eeuwig door kan draaien.
    /// </summary>
    private static void ZetLagen(List<Projectknoop> knopen, Dictionary<string, Projectknoop> opPad)
    {
        for (var ronde = 0; ronde < knopen.Count + 1; ronde++)
        {
            var veranderd = false;

            foreach (var knoop in knopen)
            {
                foreach (var verwijzing in knoop.Projecten)
                {
                    if (!opPad.TryGetValue(Path.GetFullPath(verwijzing), out var onder))
                    {
                        continue;
                    }

                    if (knoop.Laag <= onder.Laag)
                    {
                        knoop.Laag = onder.Laag + 1;
                        veranderd = true;
                    }
                }
            }

            if (!veranderd)
            {
                return;
            }
        }
    }

    /// <summary>
    /// De grafiek als platte tekst, om aan het model te geven. Alleen wat
    /// in de bestanden staat - het model krijgt dus feiten en hoeft niets
    /// te verzinnen; het mag er alleen iets over zeggen.
    /// </summary>
    public static string Beschrijf(IReadOnlyList<Projectknoop> knopen)
    {
        ArgumentNullException.ThrowIfNull(knopen);

        var regels = new List<string>();

        foreach (var knoop in knopen.OrderBy(k => k.Laag).ThenBy(k => k.Naam, StringComparer.OrdinalIgnoreCase))
        {
            var verwijst = knoop.Projecten
                .Select(Path.GetFileNameWithoutExtension)
                .Where(naam => !string.IsNullOrWhiteSpace(naam))
                .ToList();

            regels.Add($"{knoop.Naam} (laag {knoop.Laag}) verwijst naar: {(verwijst.Count == 0 ? "niets" : string.Join(", ", verwijst))}");

            if (knoop.Pakketten.Count > 0)
            {
                regels.Add($"  pakketten: {string.Join(", ", knoop.Pakketten.Select(p => p.Versie.Length > 0 ? $"{p.Naam} {p.Versie}" : p.Naam))}");
            }
        }

        return string.Join('\n', regels);
    }
}
