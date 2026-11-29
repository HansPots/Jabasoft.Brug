using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>
/// Eén namespace binnen een project, met welke andere namespaces van datzelfde project hij gebruikt. In een
/// gewoon .NET-project is een namespace vrijwel altijd een map (Modules\AiStudio, Paginas\Broker, Diensten).
/// </summary>
public sealed class Namespaceknoop(string naam, string korteNaam)
{
    /// <summary>De volledige namespace, zoals in de code.</summary>
    public string Naam { get; } = naam;

    /// <summary>De namespace zonder de hoofdnamespace van het project ervoor; "(hoofdmap)" voor de hoofdnamespace zelf.</summary>
    public string KorteNaam { get; } = korteNaam;

    /// <summary>De map (ten opzichte van het project) waar de meeste bestanden van deze namespace staan.</summary>
    public string Map { get; set; } = "";

    public int Bestanden { get; set; }

    public int Regels { get; set; }

    /// <summary>Waar deze namespace op leunt: andere namespace → in hoeveel van zijn bestanden.</summary>
    public Dictionary<string, int> LeuntOp { get; } = new(StringComparer.Ordinal);

    /// <summary>Hoe diep in de stapel: 0 is onderop (leunt op niets in het project).</summary>
    public int Laag { get; set; }

    /// <summary>Zit in een kring: A gebruikt (via via) B en B gebruikt A. Mag in C#, maar maakt lagen vaag.</summary>
    public bool InKring { get; set; }
}

/// <summary>De binnenkant van één project: zijn namespaces en hoe die op elkaar leunen.</summary>
public sealed record Binnenkantbeeld(string Project, string Pad, string Hoofdnamespace, IReadOnlyList<Namespaceknoop> Knopen)
{
    public int Verbindingen => Knopen.Sum(k => k.LeuntOp.Count);
}

/// <summary>
/// Leest uit de broncode van één project welke namespace welke andere gebruikt. Net als
/// <see cref="Afhankelijkheden"/> zonder AI en zonder MSBuild: per bestand de namespace, de using's en de
/// type-namen die erin voorkomen, en per namespace welke typen hij zelf declareert. Een type-naam telt als
/// gebruik van de namespace die hem declareert, als die namespace in dat bestand zichtbaar is (eigen namespace,
/// een ouder ervan, of een using); bestaat de naam maar in één namespace, dan telt hij ook volledig uitgeschreven.
/// XAML telt mee via xmlns:x="using:..." en x:Class. Commentaar en tekst tussen aanhalingstekens tellen niet.
/// Exact genoeg om de bouw van een project te zien, niet zo exact als de compiler.
/// </summary>
public static partial class Binnenkant
{
    public const string Hoofdmap = "(hoofdmap)";

    private const long MaxGrootte = 512 * 1024;

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex NamespaceRegel();

    [GeneratedRegex(@"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:(\w+)\s*=\s*)?([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex UsingRegel();

    /// <summary>Een typedeclaratie met zijn modifiers: private/protected/file-typen zijn van binnen en tellen niet mee.</summary>
    [GeneratedRegex(@"((?:\b(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|file|ref|unsafe|new)\s+)*)\b(?:class|struct|interface|enum|record(?:\s+struct|\s+class)?)\s+([A-Za-z_]\w*)")]
    private static partial Regex Typedeclaratie();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Woord();

    /// <summary>Commentaar en tekstletterlijken, zodat een naam in een melding of uitleg niet als gebruik telt.</summary>
    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/|"""""".*?""""""|@""(?:""""|[^""])*""|""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])'", RegexOptions.Singleline)]
    private static partial Regex Ruis();

    [GeneratedRegex(@"xmlns:(\w+)\s*=\s*""using:([\w.]+)""")]
    private static partial Regex XamlNamespace();

    [GeneratedRegex(@"x:Class\s*=\s*""([\w.]+)""")]
    private static partial Regex XamlKlasse();

    [GeneratedRegex(@"\b(\w+):([A-Za-z_]\w*)")]
    private static partial Regex XamlType();

    private sealed record Bestand(string Pad, string Namespace, int Regels, HashSet<string> Zichtbaar, HashSet<string> Woorden, HashSet<string> RechtstreeksNaar);

    /// <summary>De binnenkant van het project op <paramref name="projectPad"/> (een .csproj).</summary>
    public static Binnenkantbeeld Lees(string projectPad)
    {
        var projectmap = Path.GetDirectoryName(projectPad) ?? "";
        var hoofd = Hoofdnamespace(projectPad);
        var bestanden = new List<Bestand>();
        var typen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var globaal = new HashSet<string>(StringComparer.Ordinal);

        foreach (var pad in Projectbestanden.Paden(projectPad))
        {
            var soort = Path.GetExtension(pad);
            if (!soort.Equals(".cs", StringComparison.OrdinalIgnoreCase) && !soort.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string tekst;
            try
            {
                if (new FileInfo(pad).Length > MaxGrootte)
                {
                    continue;
                }

                tekst = File.ReadAllText(pad);
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var bestand = soort.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                ? LeesCs(pad, tekst, hoofd, typen, globaal)
                : LeesXaml(pad, tekst, hoofd);
            if (bestand is not null)
            {
                bestanden.Add(bestand);
            }
        }

        var knopen = new Dictionary<string, Namespaceknoop>(StringComparer.Ordinal);
        var mappen = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        foreach (var bestand in bestanden)
        {
            var knoop = Knoop(knopen, bestand.Namespace, hoofd);
            knoop.Bestanden++;
            knoop.Regels += bestand.Regels;
            var map = Path.GetRelativePath(projectmap, Path.GetDirectoryName(bestand.Pad) ?? projectmap);
            map = map == "." ? "" : map;
            var telling = mappen.TryGetValue(bestand.Namespace, out var t) ? t : mappen[bestand.Namespace] = new(StringComparer.OrdinalIgnoreCase);
            telling[map] = telling.GetValueOrDefault(map) + 1;
        }

        foreach (var (naam, telling) in mappen)
        {
            knopen[naam].Map = telling.OrderByDescending(p => p.Value).First().Key;
        }

        foreach (var bestand in bestanden)
        {
            var doelen = new HashSet<string>(bestand.RechtstreeksNaar, StringComparer.Ordinal);
            var zichtbaar = new HashSet<string>(bestand.Zichtbaar, StringComparer.Ordinal);
            zichtbaar.UnionWith(globaal);
            foreach (var woord in bestand.Woorden)
            {
                if (!typen.TryGetValue(woord, out var waar))
                {
                    continue;
                }

                if (waar.Contains(bestand.Namespace))
                {
                    continue;  // een eigen type gaat voor: dezelfde naam elders is dan niet bedoeld
                }

                var kandidaten = waar.Where(zichtbaar.Contains).ToList();
                if (kandidaten.Count == 0 && waar.Count == 1)
                {
                    kandidaten = [.. waar];  // volledig uitgeschreven, zoals new Modules.AiStudio.ProjectScherm()
                }

                if (kandidaten.Count == 1)
                {
                    doelen.Add(kandidaten[0]);
                }
            }

            doelen.Remove(bestand.Namespace);
            var van = knopen[bestand.Namespace];
            foreach (var doel in doelen.Where(knopen.ContainsKey))
            {
                van.LeuntOp[doel] = van.LeuntOp.GetValueOrDefault(doel) + 1;
            }
        }

        var lijst = knopen.Values.OrderBy(k => k.Naam, StringComparer.OrdinalIgnoreCase).ToList();
        ZetLagen(lijst, knopen);
        return new Binnenkantbeeld(Path.GetFileNameWithoutExtension(projectPad), projectPad, hoofd, lijst);
    }

    /// <summary>De graaf als platte tekst voor het chatmodel: alleen wat uit de code gelezen is.</summary>
    public static string Beschrijf(Binnenkantbeeld beeld)
    {
        ArgumentNullException.ThrowIfNull(beeld);
        var regels = new List<string> { $"Project {beeld.Project}, hoofdnamespace {beeld.Hoofdnamespace}." };
        foreach (var knoop in beeld.Knopen.OrderBy(k => k.Laag).ThenBy(k => k.KorteNaam, StringComparer.OrdinalIgnoreCase))
        {
            var op = knoop.LeuntOp
                .OrderByDescending(p => p.Value)
                .Select(p => $"{Kort(beeld, p.Key)} ({p.Value})")
                .ToList();
            regels.Add($"{knoop.KorteNaam} (laag {knoop.Laag}, {knoop.Bestanden} bestanden, {knoop.Regels} regels{(knoop.InKring ? ", in een kring" : "")}) "
                       + $"gebruikt: {(op.Count == 0 ? "niets" : string.Join(", ", op))}");
        }

        return string.Join('\n', regels);
    }

    /// <summary>De korte naam van een namespace uit dit beeld.</summary>
    public static string Kort(Binnenkantbeeld beeld, string naam) =>
        beeld.Knopen.FirstOrDefault(k => k.Naam == naam)?.KorteNaam ?? naam;

    private static Bestand? LeesCs(string pad, string tekst, string hoofd, Dictionary<string, HashSet<string>> typen, HashSet<string> globaal)
    {
        var schoon = Ruis().Replace(tekst, " ");
        var ns = NamespaceRegel().Match(schoon) is { Success: true } m ? m.Groups[1].Value : hoofd;
        if (ns.EndsWith("_XamlTypeInfo", StringComparison.Ordinal))
        {
            return null;
        }

        var zichtbaar = Ouders(ns);
        var rechtstreeks = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match u in UsingRegel().Matches(schoon))
        {
            var doel = u.Groups[2].Value;
            if (u.Groups[1].Success)
            {
                // using Alias = Ns.Type; of = Ns: het gebruik van de alias is gebruik van dat Ns.
                var punt = doel.LastIndexOf('.');
                rechtstreeks.Add(doel);
                if (punt > 0)
                {
                    rechtstreeks.Add(doel[..punt]);
                }
            }
            else if (u.Value.TrimStart().StartsWith("global", StringComparison.Ordinal))
            {
                globaal.Add(doel);
            }
            else
            {
                zichtbaar.Add(doel);
            }
        }

        foreach (Match d in Typedeclaratie().Matches(schoon))
        {
            var modifiers = d.Groups[1].Value;
            if (modifiers.Contains("private", StringComparison.Ordinal) || modifiers.Contains("protected", StringComparison.Ordinal)
                || modifiers.Contains("file", StringComparison.Ordinal))
            {
                continue;
            }

            var naam = d.Groups[2].Value;
            (typen.TryGetValue(naam, out var waar) ? waar : typen[naam] = new(StringComparer.Ordinal)).Add(ns);
        }

        // Alleen namespaces die echt in het project bestaan tellen straks; een using van System doet niets.
        rechtstreeks.RemoveWhere(r => !r.StartsWith(hoofd, StringComparison.Ordinal));
        var woorden = Woord().Matches(schoon).Select(w => w.Value).ToHashSet(StringComparer.Ordinal);
        return new Bestand(pad, ns, Regeltelling(tekst), zichtbaar, woorden, rechtstreeks);
    }

    private static Bestand? LeesXaml(string pad, string tekst, string hoofd)
    {
        if (XamlKlasse().Match(tekst) is not { Success: true } klasse)
        {
            return null;  // een resourcebestand zonder code: hoort bij geen namespace
        }

        var volledig = klasse.Groups[1].Value;
        var punt = volledig.LastIndexOf('.');
        var ns = punt > 0 ? volledig[..punt] : hoofd;
        var voorvoegsels = XamlNamespace().Matches(tekst).ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value, StringComparer.Ordinal);
        var naar = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match t in XamlType().Matches(tekst))
        {
            if (voorvoegsels.TryGetValue(t.Groups[1].Value, out var doel))
            {
                naar.Add(doel);
            }
        }

        return new Bestand(pad, ns, Regeltelling(tekst), Ouders(ns), [], naar);
    }

    private static HashSet<string> Ouders(string ns)
    {
        var zichtbaar = new HashSet<string>(StringComparer.Ordinal);
        for (var deel = ns; deel.Length > 0; deel = deel.LastIndexOf('.') is var i and > 0 ? deel[..i] : "")
        {
            zichtbaar.Add(deel);
        }

        return zichtbaar;
    }

    private static int Regeltelling(string tekst) => tekst.Length == 0 ? 0 : tekst.Count(c => c == '\n') + 1;

    private static Namespaceknoop Knoop(Dictionary<string, Namespaceknoop> knopen, string ns, string hoofd)
    {
        if (knopen.TryGetValue(ns, out var knoop))
        {
            return knoop;
        }

        var kort = ns == hoofd ? Hoofdmap : ns.StartsWith(hoofd + ".", StringComparison.Ordinal) ? ns[(hoofd.Length + 1)..] : ns;
        return knopen[ns] = new Namespaceknoop(ns, kort);
    }

    /// <summary>RootNamespace uit het projectbestand, anders de naam van het projectbestand (zoals de SDK doet).</summary>
    private static string Hoofdnamespace(string projectPad)
    {
        try
        {
            var waarde = XDocument.Load(projectPad).Descendants("RootNamespace").Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);
            if (waarde is not null)
            {
                return waarde;
            }
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
        }

        return Path.GetFileNameWithoutExtension(projectPad).Replace(' ', '_');
    }

    /// <summary>
    /// Lagen zoals bij projecten, maar namespaces mogen elkaar over en weer gebruiken. Daarom eerst de kringen
    /// opzoeken (Tarjan): alles in één kring krijgt dezelfde laag en wordt gemarkeerd; daarboven telt de
    /// langste weg naar de bodem.
    /// </summary>
    private static void ZetLagen(List<Namespaceknoop> lijst, Dictionary<string, Namespaceknoop> opNaam)
    {
        var index = 0;
        var nummers = new Dictionary<string, int>(StringComparer.Ordinal);
        var laagste = new Dictionary<string, int>(StringComparer.Ordinal);
        var stapel = new Stack<string>();
        var opStapel = new HashSet<string>(StringComparer.Ordinal);
        var groepVan = new Dictionary<string, int>(StringComparer.Ordinal);
        var groepen = new List<List<string>>();

        void Bezoek(string v)
        {
            nummers[v] = laagste[v] = index++;
            stapel.Push(v);
            opStapel.Add(v);
            foreach (var w in opNaam[v].LeuntOp.Keys)
            {
                if (!nummers.ContainsKey(w))
                {
                    Bezoek(w);
                    laagste[v] = Math.Min(laagste[v], laagste[w]);
                }
                else if (opStapel.Contains(w))
                {
                    laagste[v] = Math.Min(laagste[v], nummers[w]);
                }
            }

            if (laagste[v] == nummers[v])
            {
                var groep = new List<string>();
                string w;
                do
                {
                    w = stapel.Pop();
                    opStapel.Remove(w);
                    groepVan[w] = groepen.Count;
                    groep.Add(w);
                }
                while (w != v);
                groepen.Add(groep);
            }
        }

        foreach (var knoop in lijst.Where(k => !nummers.ContainsKey(k.Naam)))
        {
            Bezoek(knoop.Naam);
        }

        // Tarjan levert de groepen op in omgekeerde volgorde: wat onderop ligt komt eerst. Dus in die volgorde de lagen zetten.
        var groepLaag = new int[groepen.Count];
        for (var g = 0; g < groepen.Count; g++)
        {
            var laag = 0;
            foreach (var naam in groepen[g])
            {
                foreach (var doel in opNaam[naam].LeuntOp.Keys)
                {
                    if (groepVan[doel] != g)
                    {
                        laag = Math.Max(laag, groepLaag[groepVan[doel]] + 1);
                    }
                }
            }

            groepLaag[g] = laag;
            foreach (var naam in groepen[g])
            {
                opNaam[naam].Laag = laag;
                opNaam[naam].InKring = groepen[g].Count > 1;
            }
        }
    }
}
