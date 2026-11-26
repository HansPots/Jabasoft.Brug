using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Jabasoft.Brug.App.Modules.AiStudio.Analyse;

/// <summary>
/// Hoe een voorstel er na proefbouw en herstel voor staat: de (mogelijk
/// herstelde) bestanden, of het bouwt, de fouten die er nog over zijn, en
/// hoeveel herstelrondes het codemodel nodig had.
/// </summary>
public sealed record Bouwbaarheid(IReadOnlyList<Codevoorstelbestand> Voorstellen, BouwUitslagType Type, string Fouten, int Herstelrondes);

/// <summary>Eén compilerfout uit de bouwuitvoer. <paramref name="Pad"/> is leeg bij een fout zonder bestand (bijv. over het project zelf).</summary>
public sealed record Bouwfout(string Pad, int Regel, int Kolom, string Code, string Melding, string Volledig);

/// <summary>Eén voorgesteld bestand: waar het staat, wat er stond en wat er komt; IsNieuw als het nog niet bestaat.</summary>
public sealed record Codevoorstelbestand(string RelatiefPad, string VolledigPad, string OudeInhoud, string NieuweInhoud, bool IsNieuw = false);

/// <summary>De tekst bij een Bouwbaarheid, voor de melding in het gesprek en de statusregel op het scherm Codevoorstel.</summary>
public static class Bouwstatus
{
    public static string Tekst(Bouwbaarheid uitslag) => uitslag.Type switch
    {
        BouwUitslagType.Geslaagd when uitslag.Herstelrondes == 0 => "Proefbouw: bouwt ✓",
        BouwUitslagType.Geslaagd => $"Proefbouw: bouwt ✓ (hersteld in {uitslag.Herstelrondes} ronde(s))",
        BouwUitslagType.Mislukt when Proefbouw.Fouten(uitslag.Fouten) is { Count: > 0 } fouten =>
            $"Proefbouw: bouwt NIET: {fouten.Count} fout(en) in {fouten.Select(fout => fout.Pad).Distinct(StringComparer.OrdinalIgnoreCase).Count()} bestand(en), na {uitslag.Herstelrondes} herstelronde(s).",

        // Mislukt zonder herkenbare compilerfout (restore, SDK, ...): dan de ruwe uitvoer, want er is geen overzicht per bestand van te maken.
        BouwUitslagType.Mislukt => $"Proefbouw: bouwt NIET:\n{uitslag.Fouten}",
        BouwUitslagType.Timeout => "Proefbouw duurde te lang: niet gecontroleerd of het bouwt.",
        _ => $"Proefbouw niet uitgevoerd: {uitslag.Fouten}",
    };
}

/// <summary>
/// Bouwt een codevoorstel VOORDAT de gebruiker het ziet, in een tijdelijke
/// kopie van het project - de echte bestanden worden daarbij nooit
/// aangeraakt. Zo kan Projectgesprek een voorstel dat niet bouwt eerst
/// door het codemodel laten herstellen (zie Projectgesprek.MaakBouwbaarAsync),
/// in plaats van dat de gebruiker er pas bij TOEPASSEN achter komt.
///
/// De kopie spiegelt het volledige pad (D:\Goose\X wordt
/// %TEMP%\...\D\Goose\X): zo blijven relatieve verwijzingen kloppen -
/// ProjectReferences naar een map ernaast, en Directory.Build.props,
/// Directory.Packages.props, global.json en NuGet.config hoger in de boom,
/// die op hun eigen gespiegelde plek mee gekopieerd worden.
/// </summary>
public static partial class Proefbouw
{
    /// <summary>Bestanden die msbuild/dotnet hoger in de mappenboom opzoekt - die horen mee, anders bouwt de kopie anders dan het origineel.</summary>
    private static readonly string[] BoomBestanden =
    [
        "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", "NuGet.config", "nuget.config",
    ];

    /// <summary>Grens aan wat er gekopieerd wordt: een proefbouw mag niet minutenlang kopiëren. Daarboven wordt er niet proefgebouwd.</summary>
    private const int MaxBestanden = 20_000;

    private const long MaxBytes = 300L * 1024 * 1024;

    /// <summary>
    /// Bouwt <paramref name="projectPad"/> (.csproj/.sln/.slnx) met de
    /// voorgestelde inhoud erin. Paden in de uitvoer wijzen naar de ECHTE
    /// bestanden, niet naar de tijdelijke kopie.
    /// </summary>
    public static async Task<BouwUitslag> BouwAsync(string projectPad, IReadOnlyList<Codevoorstelbestand> voorstellen)
    {
        if (string.IsNullOrWhiteSpace(projectPad) || !File.Exists(projectPad))
        {
            return new BouwUitslag(BouwUitslagType.NietUitgevoerd, "Geen project om te bouwen.");
        }

        var wortel = BepaalWortel(projectPad);
        var tijdelijk = Path.Combine(Path.GetTempPath(), "Jabasoft.Brug-proefbouw", Guid.NewGuid().ToString("N"));

        try
        {
            if (!KopieerMap(wortel, Spiegel(tijdelijk, wortel)))
            {
                return new BouwUitslag(BouwUitslagType.NietUitgevoerd, "Project te groot om proef te bouwen.");
            }

            KopieerBoomBestanden(wortel, tijdelijk);

            foreach (var voorstel in voorstellen)
            {
                var doel = Spiegel(tijdelijk, voorstel.VolledigPad);
                Directory.CreateDirectory(Path.GetDirectoryName(doel)!);
                await File.WriteAllTextAsync(doel, voorstel.NieuweInhoud);
            }

            var uitslag = await Bouwcontrole.BouwAsync(Spiegel(tijdelijk, projectPad), maxUitvoer: int.MaxValue);

            return uitslag with { Uitvoer = Terugvertalen(uitslag.Uitvoer, tijdelijk) };
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
        {
            return new BouwUitslag(BouwUitslagType.NietUitgevoerd, fout.Message);
        }
        finally
        {
            try
            {
                Directory.Delete(tijdelijk, recursive: true);
            }
            catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
            {
                // Een achtergebleven dotnet-proces kan nog iets vasthouden -
                // %TEMP% ruimt het dan later wel op.
            }
        }
    }

    /// <summary>
    /// Alleen de echte foutregels uit bouwuitvoer, zonder waarschuwingen en
    /// zonder de herhaling in de samenvatting - dat is wat het codemodel nodig
    /// heeft, de rest is ruis die de prompt alleen langer maakt.
    /// </summary>
    public static string Foutregels(string uitvoer) =>
        string.Join(
            Environment.NewLine,
            (uitvoer ?? string.Empty)
                .Split('\n')
                .Select(regel => ProjectAchtervoegsel().Replace(regel.Trim(), string.Empty))
                // "…" is het begin van uitvoer die door Bouwcontrole is
                // afgekapt - die regel is half en zou als aparte (kapotte)
                // fout naast zijn volledige herhaling verderop staan.
                .Where(regel => !regel.StartsWith('…') && FoutRegel().IsMatch(regel))
                .Distinct(StringComparer.Ordinal));

    [GeneratedRegex(@"\berror\s+[A-Z]+\d+\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex FoutRegel();

    /// <summary>
    /// De foutregels als losse fouten met bestand en regelnummer - voor het
    /// overzicht per bestand en de markeringen in de editor. Een fout zonder
    /// plaats (een msbuild-fout over het project zelf) krijgt een leeg Pad.
    /// </summary>
    public static IReadOnlyList<Bouwfout> Fouten(string uitvoer) =>
        Foutregels(uitvoer)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(regel =>
            {
                var match = FoutMetPlaats().Match(regel);

                return match.Success
                    ? new Bouwfout(
                        match.Groups["pad"].Value.Trim(),
                        int.Parse(match.Groups["regel"].Value, System.Globalization.CultureInfo.InvariantCulture),
                        int.Parse(match.Groups["kolom"].Value, System.Globalization.CultureInfo.InvariantCulture),
                        match.Groups["code"].Value,
                        match.Groups["melding"].Value.Trim(),
                        regel)
                    : new Bouwfout(string.Empty, 0, 0, string.Empty, regel, regel);
            })
            .ToList();

    [GeneratedRegex(@"^(?<pad>.+?)\((?<regel>\d+),(?<kolom>\d+)(?:,\d+,\d+)?\)\s*:\s*error\s+(?<code>[A-Z]+\d+)\s*:\s*(?<melding>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex FoutMetPlaats();

    /// <summary>
    /// Het bestand dat bij WPF onlosmakelijk bij dit bestand hoort:
    /// X.xaml bij X.xaml.cs en omgekeerd. Een ontbrekende Click-handler is
    /// een fout IN de .xaml, maar de oplossing zit meestal in de .xaml.cs.
    /// </summary>
    public static string? Partner(string pad)
    {
        if (pad.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase))
        {
            return pad[..^3];
        }

        return pad.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ? pad + ".cs" : null;
    }

    /// <summary>Is deze fout over dit bestand?</summary>
    public static bool Over(Bouwfout fout, string volledigPad)
    {
        if (fout.Pad.Length == 0)
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(fout.Pad), Path.GetFullPath(volledigPad), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(fout.Pad, volledigPad, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Het " [pad\naar\project.csproj]" dat msbuild achter elke regel zet.</summary>
    [GeneratedRegex(@"\s*\[[^\]]+\.(csproj|vbproj|fsproj)\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ProjectAchtervoegsel();

    /// <summary>
    /// De map vanaf waar gekopieerd wordt: de map van het project, verbreed
    /// tot de gemeenschappelijke bovenmap van alle projecten waar het (ook
    /// indirect) naar verwijst - een ProjectReference naar ../Jabasoft.Base
    /// moet in de kopie ook bestaan.
    /// </summary>
    private static string BepaalWortel(string projectPad)
    {
        var mappen = new List<string> { Path.GetDirectoryName(Path.GetFullPath(projectPad))! };
        var bezocht = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var teDoen = new Queue<string>(ProjectenIn(projectPad));

        while (teDoen.Count > 0)
        {
            var project = teDoen.Dequeue();

            if (!bezocht.Add(project) || !File.Exists(project))
            {
                continue;
            }

            mappen.Add(Path.GetDirectoryName(project)!);

            foreach (var verwijzing in Verwijzingen(project))
            {
                teDoen.Enqueue(verwijzing);
            }
        }

        var wortel = mappen[0];

        foreach (var map in mappen.Skip(1))
        {
            while (!IsBinnen(map, wortel))
            {
                wortel = Path.GetDirectoryName(wortel) ?? wortel;
            }
        }

        return wortel;
    }

    /// <summary>De projecten waar het te bouwen bestand zelf voor staat: een .csproj is dat zelf, een oplossing noemt ze.</summary>
    private static IEnumerable<string> ProjectenIn(string projectPad)
    {
        var map = Path.GetDirectoryName(Path.GetFullPath(projectPad))!;

        if (projectPad.EndsWith("proj", StringComparison.OrdinalIgnoreCase))
        {
            return [Path.GetFullPath(projectPad)];
        }

        try
        {
            var tekst = File.ReadAllText(projectPad);

            return OplossingProject().Matches(tekst)
                .Select(match => Path.GetFullPath(Path.Combine(map, match.Groups["pad"].Value.Replace('\\', Path.DirectorySeparatorChar))))
                .ToList();
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Projectpaden in een .sln ("x\y.csproj") of .slnx (Path="x/y.csproj").</summary>
    [GeneratedRegex(@"[""'](?<pad>[^""']+\.(csproj|vbproj|fsproj))[""']", RegexOptions.IgnoreCase)]
    private static partial Regex OplossingProject();

    private static IEnumerable<string> Verwijzingen(string project)
    {
        try
        {
            var map = Path.GetDirectoryName(project)!;

            return XDocument.Load(project)
                .Descendants()
                .Where(element => element.Name.LocalName == "ProjectReference")
                .Select(element => element.Attribute("Include")?.Value)
                .Where(pad => !string.IsNullOrWhiteSpace(pad))
                .Select(pad => Path.GetFullPath(Path.Combine(map, pad!.Replace('\\', Path.DirectorySeparatorChar))))
                .ToList();
        }
        catch (Exception fout) when (fout is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return [];
        }
    }

    private static bool IsBinnen(string map, string wortel)
    {
        var w = wortel.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var m = map.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return m.StartsWith(w, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Het gespiegelde pad in de tijdelijke map: D:\Goose\X wordt tijdelijk\D\Goose\X.</summary>
    private static string Spiegel(string tijdelijk, string echtPad)
    {
        var volledig = Path.GetFullPath(echtPad);
        var schijf = Path.GetPathRoot(volledig) ?? string.Empty;
        var naam = schijf.Replace(":", string.Empty).Trim(Path.DirectorySeparatorChar, '/');

        return Path.Combine(tijdelijk, naam, volledig[schijf.Length..]);
    }

    /// <summary>Zet paden in de bouwuitvoer terug van de tijdelijke kopie naar de echte bestanden.</summary>
    private static string Terugvertalen(string uitvoer, string tijdelijk)
    {
        if (string.IsNullOrEmpty(uitvoer))
        {
            return uitvoer;
        }

        // tijdelijk\D\Goose\X -> D:\Goose\X
        return Regex.Replace(
            uitvoer,
            Regex.Escape(tijdelijk + Path.DirectorySeparatorChar) + @"(?<schijf>[A-Za-z])\\",
            match => match.Groups["schijf"].Value + @":\",
            RegexOptions.IgnoreCase);
    }

    /// <summary>Kopieert de projectmap zonder bin/obj/.git en dergelijke. False als het project boven de grens uitkomt.</summary>
    private static bool KopieerMap(string bron, string doel)
    {
        var aantal = 0;
        long bytes = 0;
        var teDoen = new Stack<(string Bron, string Doel)>();
        teDoen.Push((bron, doel));

        while (teDoen.Count > 0)
        {
            var (van, naar) = teDoen.Pop();
            Directory.CreateDirectory(naar);

            foreach (var bestand in Directory.EnumerateFiles(van))
            {
                var grootte = new FileInfo(bestand).Length;

                if (++aantal > MaxBestanden || (bytes += grootte) > MaxBytes)
                {
                    return false;
                }

                File.Copy(bestand, Path.Combine(naar, Path.GetFileName(bestand)), overwrite: true);
            }

            foreach (var map in Directory.EnumerateDirectories(van))
            {
                var naam = Path.GetFileName(map);

                if (!Projectbestanden.OvergeslagenMappen.Contains(naam))
                {
                    teDoen.Push((map, Path.Combine(naar, naam)));
                }
            }
        }

        return true;
    }

    /// <summary>Directory.Build.props en dergelijke uit de mappen BOVEN de wortel, elk op zijn gespiegelde plek.</summary>
    private static void KopieerBoomBestanden(string wortel, string tijdelijk)
    {
        for (var map = Path.GetDirectoryName(wortel); !string.IsNullOrEmpty(map); map = Path.GetDirectoryName(map))
        {
            foreach (var naam in BoomBestanden)
            {
                var bestand = Path.Combine(map, naam);

                if (File.Exists(bestand))
                {
                    var doel = Spiegel(tijdelijk, bestand);
                    Directory.CreateDirectory(Path.GetDirectoryName(doel)!);
                    File.Copy(bestand, doel, overwrite: true);
                }
            }
        }
    }
}
